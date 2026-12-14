#!/usr/bin/env python3
"""
M1.2 Offline Python 3D Multi-Layer OSM Pipeline for TianjinGTA (Haihe Nine-Bridges Core).

Reads cached raw OpenStreetMap JSON (`cache/tianjin_haihe_raw.osm.json`) and produces:
  1. Cleaned, single-component 3D layered RoadGraph (`Vector3` + `layer`, zero 2D flattening)
  2. Smooth 3D ramp/bridge/double-deck viaduct/underpass tunnel elevations (C1 smoothed, <= 11% grade)
  3. Exact stitched Haihe + Grand Canal water masks, greedy-meshed 250m ground & water tiles
     (with open trenches cut automatically for tunnel entrance/exit ramps!)
  4. Real OSM building footprints (concave ear-clipped, underground metro halls filtered out,
     real heights/levels + district-styled heights) partitioned into 250m x 250m chunks
  5. Named Haihe bridges & iconic Tianjin landmarks metadata for gameplay (roadblocks, safehouses, HUD)
  6. Comprehensive JSON health report (`output/health_report.json`)
"""
import collections
import heapq
import json
import math
import os
import random
import re

# ── Fixed Projection & Spatial Grid Constants ─────────────────────────────
# Origin centered on Tianjin Haihe Nine-Bridges core.
# Unity coordinates: +X = East (m), +Z = North (m), +Y = Up (m).
ORIGIN_LAT = 39.1390
ORIGIN_LON = 117.1935
METERS_PER_DEG_LAT = 111018.0
METERS_PER_DEG_LON = 111319.49 * math.cos(math.radians(ORIGIN_LAT))

CHUNK_SIZE = 250.0
TILE_MIN = -7
TILE_MAX = 7  # 15 x 15 = 225 chunks -> [-1875m, +1875m] (3.75km x 3.75km)
MAP_HALF = (TILE_MAX + 0.5) * CHUNK_SIZE  # 1875.0m
GRID_CELL = 5.0  # 5m x 5m ground/water mask resolution (50x50 per 250m chunk)

WATER_Y = -2.5
LAYER_TARGET_Y = {
    -2: -8.5,
    -1: -5.5,
    0: 0.0,
    1: 5.5,
    2: 11.5,
    3: 17.0,
}
MAX_RAMP_GRADE = 0.105  # ~6.0 degrees max slope (comfortable for 4-wheel raycast suspension)
SUBDIV_STEP = 8.0       # Subdivide road polylines to <= 8m for smooth vertical curves

HERE = os.path.dirname(os.path.abspath(__file__))
RAW_OSM_PATH = os.path.join(HERE, "cache", "tianjin_haihe_raw.osm.json")
REPORT_DIR = os.path.join(HERE, "output")
UNITY_OUT_DIR = os.path.abspath(os.path.join(HERE, "..", "..", "Assets", "CityData", "HaiheCore"))

DRIVABLE_HIGHWAYS = {
    "motorway", "motorway_link",
    "trunk", "trunk_link",
    "primary", "primary_link",
    "secondary", "secondary_link",
    "tertiary", "tertiary_link",
    "residential", "unclassified",
    "living_street",
}

HAIHE_BRIDGE_CATALOG = [
    ("永乐桥", True),
    ("金钢桥", True),
    ("狮子林桥", True),
    ("金汤桥", False),
    ("进步桥", True),
    ("北安桥", True),
    ("大沽桥", True),
    ("解放桥", True),
    ("赤峰桥", True),
    ("大光明桥", True),
]


def project(lat, lon):
    x = (lon - ORIGIN_LON) * METERS_PER_DEG_LON
    z = (lat - ORIGIN_LAT) * METERS_PER_DEG_LAT
    return x, z


def tile_index(val):
    return int(math.floor((val + CHUNK_SIZE * 0.5) / CHUNK_SIZE))


def in_bounds(x, z, margin=0.0):
    limit = MAP_HALF + margin
    return -limit <= x <= limit and -limit <= z <= limit


def parse_float(val, default=None):
    if val is None:
        return default
    m = re.search(r"[-+]?\d+(?:\.\d+)?", str(val))
    if not m:
        return default
    try:
        return float(m.group(0))
    except ValueError:
        return default


# ── 1. Water Ring Extraction & Fast Scanline Mask ─────────────────────────

def stitch_way_rings(way_node_lists):
    rem = [list(w) for w in way_node_lists if len(w) >= 2]
    rings = []
    while rem:
        cur = rem.pop(0)
        changed = True
        while changed and cur[0] != cur[-1]:
            changed = False
            for i, w in enumerate(rem):
                if w[0] == cur[-1]:
                    cur.extend(w[1:])
                    rem.pop(i)
                    changed = True
                    break
                elif w[-1] == cur[-1]:
                    cur.extend(reversed(w[:-1]))
                    rem.pop(i)
                    changed = True
                    break
                elif w[-1] == cur[0]:
                    cur = w[:-1] + cur
                    rem.pop(i)
                    changed = True
                    break
                elif w[0] == cur[0]:
                    cur = list(reversed(w[1:])) + cur
                    rem.pop(i)
                    changed = True
                    break
        if len(cur) >= 4 and cur[0] == cur[-1]:
            rings.append(cur)
    return rings


def extract_water_rings(nodes, ways, rels):
    outer_rings = []
    inner_rings = []
    used_way_ids = set()

    for rel in rels.values():
        tags = rel.get("tags", {})
        if tags.get("type") == "multipolygon" and (tags.get("natural") == "water" or "water" in tags):
            outers, inners = [], []
            for m in rel.get("members", []):
                if m.get("type") == "way" and m["ref"] in ways:
                    used_way_ids.add(m["ref"])
                    wn = ways[m["ref"]].get("nodes", [])
                    if m.get("role") == "inner":
                        inners.append(wn)
                    else:
                        outers.append(wn)
            for r in stitch_way_rings(outers):
                pts = [project(nodes[nid]["lat"], nodes[nid]["lon"]) for nid in r if nid in nodes]
                if len(pts) >= 4:
                    outer_rings.append(pts)
            for r in stitch_way_rings(inners):
                pts = [project(nodes[nid]["lat"], nodes[nid]["lon"]) for nid in r if nid in nodes]
                if len(pts) >= 4:
                    inner_rings.append(pts)

    for wid, w in ways.items():
        if wid in used_way_ids:
            continue
        tags = w.get("tags", {})
        if tags.get("natural") == "water" or tags.get("waterway") == "riverbank":
            wn = w.get("nodes", [])
            if len(wn) >= 4 and wn[0] == wn[-1]:
                pts = [project(nodes[nid]["lat"], nodes[nid]["lon"]) for nid in wn if nid in nodes]
                if len(pts) >= 4:
                    outer_rings.append(pts)

    return outer_rings, inner_rings


def build_scanline_water_grid(outer_rings, inner_rings):
    """Rasterizes exact OSM water polygons onto the 5m x 5m grid over [-MAP_HALF, +MAP_HALF]."""
    grid_n = int(round((MAP_HALF * 2.0) / GRID_CELL))  # 750
    water = [bytearray(grid_n) for _ in range(grid_n)]

    def fill_rings(rings, val):
        # Precompute non-horizontal edges per ring
        edges = []
        for pts in rings:
            for i in range(len(pts) - 1):
                x1, z1 = pts[i]
                x2, z2 = pts[i + 1]
                if abs(z2 - z1) < 1e-9:
                    continue
                if z1 > z2:
                    x1, z1, x2, z2 = x2, z2, x1, z1
                edges.append((z1, z2, x1, (x2 - x1) / (z2 - z1)))
        if not edges:
            return
        for gz in range(grid_n):
            z = -MAP_HALF + (gz + 0.5) * GRID_CELL
            xs = []
            for z1, z2, x1, inv_slope in edges:
                if z1 <= z < z2:
                    xs.append(x1 + (z - z1) * inv_slope)
            if len(xs) < 2:
                continue
            xs.sort()
            row = water[gz]
            for k in range(0, len(xs) - 1, 2):
                xa, xb = xs[k], xs[k + 1]
                gx0 = max(0, int(math.ceil((xa + MAP_HALF) / GRID_CELL - 0.5)))
                gx1 = min(grid_n - 1, int(math.floor((xb + MAP_HALF) / GRID_CELL - 0.5)))
                for gx in range(gx0, gx1 + 1):
                    row[gx] = val

    fill_rings(outer_rings, 1)
    fill_rings(inner_rings, 0)
    return water, grid_n


def extract_embankment_segments(outer_rings, inner_rings):
    """Clips water shoreline segments to [-MAP_HALF, +MAP_HALF] for concrete embankment walls."""
    segs = []
    for ring_group, flip in ((outer_rings, False), (inner_rings, True)):
        for pts in ring_group:
            # Ensure consistent CCW orientation for outer rings so water is on the left
            area2 = polygon_area2(pts[:-1])
            ordered = pts if (area2 > 0) != flip else list(reversed(pts))
            cur = []
            for i in range(len(ordered) - 1):
                a, b = ordered[i], ordered[i + 1]
                clipped = clip_segment_to_box(a[0], a[1], b[0], b[1], -MAP_HALF, -MAP_HALF, MAP_HALF, MAP_HALF)
                if clipped is None:
                    if len(cur) >= 2:
                        segs.append(cur)
                    cur = []
                else:
                    ca, cb = (clipped[0], clipped[1]), (clipped[2], clipped[3])
                    if not cur:
                        cur = [ca, cb]
                    elif math.hypot(cur[-1][0] - ca[0], cur[-1][1] - ca[1]) < 0.05:
                        if math.hypot(cur[-1][0] - cb[0], cur[-1][1] - cb[1]) > 0.2:
                            cur.append(cb)
                    else:
                        if len(cur) >= 2:
                            segs.append(cur)
                        cur = [ca, cb]
            if len(cur) >= 2:
                segs.append(cur)
    return segs


def clip_segment_to_box(x0, y0, x1, y1, xmin, ymin, xmax, ymax):
    dx, dy = x1 - x0, y1 - y0
    p = (-dx, dx, -dy, dy)
    q = (x0 - xmin, xmax - x0, y0 - ymin, ymax - y0)
    u1, u2 = 0.0, 1.0
    for pi, qi in zip(p, q):
        if abs(pi) < 1e-12:
            if qi < 0:
                return None
        else:
            t = qi / pi
            if pi < 0:
                if t > u2:
                    return None
                if t > u1:
                    u1 = t
            else:
                if t < u1:
                    return None
                if t < u2:
                    u2 = t
    return (x0 + u1 * dx, y0 + u1 * dy, x0 + u2 * dx, y0 + u2 * dy)


# ── 2. 3D Layered Road Network & Smooth Elevation Solver ──────────────────

def clean_structural_layer(tags):
    is_br = bool(tags.get("bridge") and tags.get("bridge") != "no")
    is_tu = bool(tags.get("tunnel") and tags.get("tunnel") not in ("no", "building_passage"))
    if not is_br and not is_tu:
        return 0, False, False
    ly = int(round(parse_float(tags.get("layer"), 0.0)))
    if is_br:
        return max(1, min(3, ly)), True, False
    return min(-1, max(-2, ly)), False, True


def estimate_road_width(tags, hw):
    oneway = tags.get("oneway") in ("yes", "1", "true", "-1")
    explicit_w = parse_float(tags.get("width"))
    if explicit_w and 4.5 <= explicit_w <= 36.0:
        return round(explicit_w, 2)
    lanes = parse_float(tags.get("lanes"))
    if lanes and 1 <= lanes <= 8:
        base = lanes * 3.6 + 1.2
        return round(max(6.0, min(28.0, base)), 2)

    defaults = {
        "motorway": (14.0, 22.0),
        "trunk": (12.5, 20.0),
        "primary": (10.5, 16.5),
        "secondary": (8.8, 13.5),
        "tertiary": (7.5, 11.0),
        "residential": (6.8, 8.8),
        "unclassified": (6.8, 8.5),
        "living_street": (6.2, 7.5),
        "motorway_link": (7.5, 8.5),
        "trunk_link": (7.5, 8.5),
        "primary_link": (7.2, 8.2),
        "secondary_link": (6.8, 7.8),
        "tertiary_link": (6.5, 7.5),
        "footway": (7.5, 7.5),  # Historic Jintang Bridge special inclusion
    }
    ow_w, tw_w = defaults.get(hw, (7.0, 9.0))
    return ow_w if oneway else tw_w


def build_3d_road_network(nodes, ways, water_grid, grid_n):
    def is_water_xy(x, z):
        gx = int(math.floor((x + MAP_HALF) / GRID_CELL))
        gz = int(math.floor((z + MAP_HALF) / GRID_CELL))
        if 0 <= gx < grid_n and 0 <= gz < grid_n:
            return water_grid[gz][gx] == 1
        return False

    # 1) Select drivable ways intersecting map bounds (with small margin for border connectivity)
    raw_ways = []
    osm_node_degree = collections.Counter()
    for wid, w in ways.items():
        tags = w.get("tags", {})
        hw = tags.get("highway", "")
        name = tags.get("name", "")
        is_jintang = "金汤桥" in name and bool(tags.get("bridge"))
        if hw not in DRIVABLE_HIGHWAYS and not is_jintang:
            continue
        if tags.get("access") == "private" and hw in ("living_street", "residential"):
            continue
        wn = [nid for nid in w.get("nodes", []) if nid in nodes]
        if len(wn) < 2:
            continue
        pts = [project(nodes[nid]["lat"], nodes[nid]["lon"]) for nid in wn]
        if not any(in_bounds(px, pz, 90.0) for px, pz in pts):
            continue

        layer, is_br, is_tu = clean_structural_layer(tags)
        width = estimate_road_width(tags, hw)
        oneway_tag = tags.get("oneway", "")
        if oneway_tag == "-1":
            wn = list(reversed(wn))
            pts = list(reversed(pts))
            oneway = True
        else:
            oneway = oneway_tag in ("yes", "1", "true") or hw in ("motorway", "motorway_link", "trunk_link")

        raw_ways.append({
            "wid": wid,
            "name": name,
            "hw": "special_bridge" if is_jintang else hw,
            "layer": layer,
            "is_bridge": is_br,
            "is_tunnel": is_tu,
            "width": width,
            "oneway": oneway,
            "osm_nodes": wn,
            "pts": pts,
        })
        for nid in wn:
            osm_node_degree[nid] += 1

    # Prune tiny dead-end living_street stubs (< 30m) to reduce alley clutter
    filtered_ways = []
    for rw in raw_ways:
        if rw["hw"] == "living_street" and not rw["name"]:
            d0 = osm_node_degree[rw["osm_nodes"][0]]
            d1 = osm_node_degree[rw["osm_nodes"][-1]]
            total_len = sum(
                math.hypot(rw["pts"][i + 1][0] - rw["pts"][i][0], rw["pts"][i + 1][1] - rw["pts"][i][1])
                for i in range(len(rw["pts"]) - 1)
            )
            if (d0 <= 1 or d1 <= 1) and total_len < 35.0:
                continue
        filtered_ways.append(rw)

    # 2) Keep only ways belonging to the Giant Weakly Connected Component
    adj_osm = collections.defaultdict(list)
    for idx, rw in enumerate(filtered_ways):
        u, v = rw["osm_nodes"][0], rw["osm_nodes"][-1]
        for k in range(len(rw["osm_nodes"]) - 1):
            a, b = rw["osm_nodes"][k], rw["osm_nodes"][k + 1]
            adj_osm[a].append((b, idx))
            adj_osm[b].append((a, idx))

    visited_nodes = set()
    best_comp_ways = set()
    for start_n in adj_osm:
        if start_n in visited_nodes:
            continue
        q = collections.deque([start_n])
        visited_nodes.add(start_n)
        comp_ways = set()
        while q:
            cur = q.popleft()
            for nb, widx in adj_osm[cur]:
                comp_ways.add(widx)
                if nb not in visited_nodes:
                    visited_nodes.add(nb)
                    q.append(nb)
        if len(comp_ways) > len(best_comp_ways):
            best_comp_ways = comp_ways

    active_ways = [filtered_ways[i] for i in sorted(best_comp_ways)]

    # 3) Build subdivided 3D topological graph
    #    IMPORTANT: An OSM node shared by ways IS the exact topological junction
    #    (remember we verified 100% of layer changes occur cleanly at bridge/tunnel portals!).
    #    Subdivided interior points get unique graph vertex IDs.
    osm_to_vid = {}
    verts = []  # [x, y, z, pinned_ground, target_layer, is_bridge_v, is_tunnel_v, is_junction]
    osm_touch_count = collections.Counter()
    for rw in active_ways:
        for nid in rw["osm_nodes"]:
            osm_touch_count[nid] += 1

    def get_osm_vid(nid, x, z):
        if nid in osm_to_vid:
            return osm_to_vid[nid]
        vid = len(verts)
        osm_to_vid[nid] = vid
        verts.append([x, 0.0, z, False, None, False, False, osm_touch_count[nid] > 1])
        return vid

    way_chains = []
    undir_adj = collections.defaultdict(list)

    for rw in active_ways:
        ly = rw["layer"]
        is_br = rw["is_bridge"]
        is_tu = rw["is_tunnel"]
        chain = []
        for k in range(len(rw["osm_nodes"]) - 1):
            n0, n1 = rw["osm_nodes"][k], rw["osm_nodes"][k + 1]
            x0, z0 = rw["pts"][k]
            x1, z1 = rw["pts"][k + 1]
            v0 = get_osm_vid(n0, x0, z0)
            v1 = get_osm_vid(n1, x1, z1)
            seg_len = math.hypot(x1 - x0, z1 - z0)
            steps = max(1, int(math.ceil(seg_len / SUBDIV_STEP)))

            if not chain:
                chain.append(v0)
            prev_v = v0
            for s in range(1, steps):
                t = s / steps
                mx = x0 + (x1 - x0) * t
                mz = z0 + (z1 - z0) * t
                mv = len(verts)
                verts.append([mx, 0.0, mz, False, ly, is_br, is_tu, False])
                chain.append(mv)
                d = seg_len / steps
                undir_adj[prev_v].append((mv, d))
                undir_adj[mv].append((prev_v, d))
                prev_v = mv

            chain.append(v1)
            d = seg_len / steps
            undir_adj[prev_v].append((v1, d))
            undir_adj[v1].append((prev_v, d))

        # Mark structural flags on vertices along this chain
        for idx_in_chain, vid in enumerate(chain):
            if ly == 0:
                verts[vid][3] = True  # Touches a ground road -> pinned to y = 0.0m!
                verts[vid][4] = 0
            else:
                if not verts[vid][3]:
                    if verts[vid][4] is None:
                        verts[vid][4] = ly
                    elif ly > 0:
                        verts[vid][4] = max(verts[vid][4], ly)
                    else:
                        verts[vid][4] = min(verts[vid][4], ly)
                if is_br and (0 < idx_in_chain < len(chain) - 1 or not verts[vid][3]):
                    verts[vid][5] = True
                if is_tu and (0 < idx_in_chain < len(chain) - 1 or not verts[vid][3]):
                    verts[vid][6] = True

        way_chains.append((rw, chain))

    # 4) Solve smooth 3D elevations via Dijkstra grade-envelope from pinned ground portals
    n_verts = len(verts)
    for v in verts:
        ly = v[4] if v[4] is not None else 0
        v[1] = 0.0 if v[3] else LAYER_TARGET_Y.get(ly, 0.0)

    # Upper & lower slope envelope propagation so no edge ever exceeds MAX_RAMP_GRADE
    # Upper bound pass: y[u] <= y[w] + MAX_RAMP_GRADE * dist(u, w)
    pq = []
    for vid, v in enumerate(verts):
        heapq.heappush(pq, (v[1], vid))
    while pq:
        cur_y, u = heapq.heappop(pq)
        if cur_y > verts[u][1] + 1e-6:
            continue
        for nb, dist in undir_adj[u]:
            if verts[nb][3]:
                continue
            cand = cur_y + MAX_RAMP_GRADE * dist
            if cand < verts[nb][1] - 1e-5:
                verts[nb][1] = cand
                heapq.heappush(pq, (cand, nb))

    # Lower bound pass (for negative-y tunnels): y[u] >= y[w] - MAX_RAMP_GRADE * dist(u, w)
    pq_low = []
    for vid, v in enumerate(verts):
        heapq.heappush(pq_low, (-v[1], vid))
    while pq_low:
        neg_y, u = heapq.heappop(pq_low)
        cur_y = -neg_y
        if cur_y < verts[u][1] - 1e-6:
            continue
        for nb, dist in undir_adj[u]:
            if verts[nb][3]:
                continue
            cand = cur_y - MAX_RAMP_GRADE * dist
            if cand > verts[nb][1] + 1e-5:
                verts[nb][1] = cand
                heapq.heappush(pq_low, (-cand, nb))

    # Ensure any bridge vertex directly over water clears the river embankments cleanly (>= 1.8m)
    for vid, v in enumerate(verts):
        if v[5] and not v[3] and is_water_xy(v[0], v[2]):
            if v[1] < 2.2:
                v[1] = 2.2

    # 4 passes of C1 vertical smoothing along non-junction interior chain vertices
    for _ in range(4):
        new_y = [v[1] for v in verts]
        for rw, chain in way_chains:
            if rw["layer"] == 0:
                continue
            for i in range(1, len(chain) - 1):
                vid = chain[i]
                if verts[vid][3] or verts[vid][7]:
                    continue
                ym = 0.25 * verts[chain[i - 1]][1] + 0.50 * verts[vid][1] + 0.25 * verts[chain[i + 1]][1]
                new_y[vid] = ym
        for vid in range(n_verts):
            verts[vid][1] = new_y[vid]

    return verts, way_chains


# ── 3. Simplified Routing Graph + Bridge Catalog + Tunnel Trench Mask ─────

def build_routing_graph_and_bridges(verts, way_chains, water_grid, grid_n):
    """
    Builds a compact 3D routing RoadGraph (keeping junctions, endpoints, bridge midspans,
    and ~32m spaced waypoints along long curves) + catalogs all named Haihe bridges.
    """
    def is_water_xy(x, z):
        gx = int(math.floor((x + MAP_HALF) / GRID_CELL))
        gz = int(math.floor((z + MAP_HALF) / GRID_CELL))
        if 0 <= gx < grid_n and 0 <= gz < grid_n:
            return water_grid[gz][gx] == 1
        return False

    keep_vids = set()
    for rw, chain in way_chains:
        keep_vids.add(chain[0])
        keep_vids.add(chain[-1])
        acc = 0.0
        for i in range(1, len(chain) - 1):
            vid = chain[i]
            prev = chain[i - 1]
            acc += math.hypot(verts[vid][0] - verts[prev][0], verts[vid][2] - verts[prev][2])
            if verts[vid][7] or acc >= 32.0:
                keep_vids.add(vid)
                acc = 0.0
        # Always keep the highest/midpoint vertex of named bridges for exact roadblock placement
        if rw["is_bridge"] and any(bn in rw["name"] for bn, _ in HAIHE_BRIDGE_CATALOG):
            water_vids = [v for v in chain if is_water_xy(verts[v][0], verts[v][2])]
            mid_v = water_vids[len(water_vids) // 2] if water_vids else chain[len(chain) // 2]
            keep_vids.add(mid_v)

    vid_to_gnid = {}
    graph_nodes = []
    for vid in sorted(keep_vids):
        v = verts[vid]
        if not in_bounds(v[0], v[2], 120.0):
            continue
        gnid = len(graph_nodes)
        vid_to_gnid[vid] = gnid
        graph_nodes.append({
            "id": gnid,
            "x": round(v[0], 2),
            "y": round(v[1], 2),
            "z": round(v[2], 2),
            "layer": int(v[4] if v[4] is not None else 0),
            "onBridge": bool(v[5]),
            "inTunnel": bool(v[6]),
            "bridgeId": -1,
        })

    road_names = [""]
    name_to_idx = {"": 0}
    graph_edges = []

    # Group named Haihe bridges (note: Jingang Bridge has TWO distinct decks: layer=2 and layer=1!)
    bridge_groups = collections.defaultdict(list)

    for rw, chain in way_chains:
        nm = rw["name"]
        if nm not in name_to_idx:
            name_to_idx[nm] = len(road_names)
            road_names.append(nm)
        nidx = name_to_idx[nm]

        kept_in_chain = [v for v in chain if v in vid_to_gnid]
        for i in range(len(kept_in_chain) - 1):
            va, vb = kept_in_chain[i], kept_in_chain[i + 1]
            ga, gb = vid_to_gnid[va], vid_to_gnid[vb]
            if ga == gb:
                continue
            graph_edges.append({
                "a": ga,
                "b": gb,
                "width": rw["width"],
                "layer": rw["layer"],
                "oneway": rw["oneway"],
                "isBridge": rw["is_bridge"],
                "isTunnel": rw["is_tunnel"],
                "roadClass": rw["hw"],
                "nameIdx": nidx,
            })

        if rw["is_bridge"]:
            for bname, good_rb in HAIHE_BRIDGE_CATALOG:
                if bname in nm:
                    key = (bname, rw["layer"], good_rb)
                    bridge_groups[key].append((rw, chain))
                    break

    # Finalize single connected component on routing graph (after boundary clipping)
    adj_g = collections.defaultdict(list)
    for e in graph_edges:
        adj_g[e["a"]].append(e["b"])
        adj_g[e["b"]].append(e["a"])

    seen_g = set()
    largest_g = set()
    for g0 in range(len(graph_nodes)):
        if g0 in seen_g:
            continue
        q = collections.deque([g0])
        seen_g.add(g0)
        comp = {g0}
        while q:
            c = q.popleft()
            for nb in adj_g[c]:
                if nb not in seen_g:
                    seen_g.add(nb)
                    comp.add(nb)
                    q.append(nb)
        if len(comp) > len(largest_g):
            largest_g = comp

    remap = {}
    final_nodes = []
    for old_id in sorted(largest_g):
        new_id = len(final_nodes)
        remap[old_id] = new_id
        nd = dict(graph_nodes[old_id])
        nd["id"] = new_id
        final_nodes.append(nd)

    final_edges = []
    for e in graph_edges:
        if e["a"] in remap and e["b"] in remap:
            ne = dict(e)
            ne["a"] = remap[e["a"]]
            ne["b"] = remap[e["b"]]
            final_edges.append(ne)

    # Build catalog of named Haihe bridges (ordered north-west -> south-east along river)
    bridges_out = []
    order_map = {bn: idx for idx, (bn, _) in enumerate(HAIHE_BRIDGE_CATALOG)}
    sorted_bkeys = sorted(bridge_groups.keys(), key=lambda k: (order_map.get(k[0], 99), -k[1]))

    for bname, blayer, good_rb in sorted_bkeys:
        ways_in_br = bridge_groups[(bname, blayer, good_rb)]
        has_multi_deck = sum(1 for k in bridge_groups if k[0] == bname) > 1
        disp_name = f"{bname}({'上层' if blayer >= 2 else '下层'})" if has_multi_deck else bname

        water_pts = []
        all_pts = []
        block_gnids = set()
        total_w = 0.0
        max_span = 0.0
        avg_dir_x, avg_dir_z = 0.0, 0.0

        for rw, chain in ways_in_br:
            span = sum(
                math.hypot(verts[chain[i + 1]][0] - verts[chain[i]][0], verts[chain[i + 1]][2] - verts[chain[i]][2])
                for i in range(len(chain) - 1)
            )
            max_span = max(max_span, span)
            total_w += rw["width"]

            w_vids = [v for v in chain if is_water_xy(verts[v][0], verts[v][2])]
            sample_vids = w_vids if w_vids else chain[len(chain) // 3 : 2 * len(chain) // 3 + 1]
            for v in sample_vids:
                water_pts.append((verts[v][0], verts[v][1], verts[v][2]))
            for v in chain:
                all_pts.append((verts[v][0], verts[v][1], verts[v][2]))

            # Direction across river along bridge traffic
            dx = verts[chain[-1]][0] - verts[chain[0]][0]
            dz = verts[chain[-1]][2] - verts[chain[0]][2]
            dl = math.hypot(dx, dz)
            if dl > 1.0:
                # Align parallel carriageways in same direction before averaging
                if avg_dir_x * dx + avg_dir_z * dz < 0:
                    dx, dz = -dx, -dz
                avg_dir_x += dx / dl
                avg_dir_z += dz / dl

            # Pick the routing graph node closest to the river midspan of this carriageway
            mid_ref = water_pts[-1] if water_pts else all_pts[len(all_pts) // 2]
            best_g, best_d = -1, 1e18
            for v in chain:
                if v in vid_to_gnid and vid_to_gnid[v] in remap:
                    gid = remap[vid_to_gnid[v]]
                    d2 = (final_nodes[gid]["x"] - mid_ref[0]) ** 2 + (final_nodes[gid]["z"] - mid_ref[2]) ** 2
                    if d2 < best_d:
                        best_d = d2
                        best_g = gid
            if best_g >= 0:
                block_gnids.add(best_g)

        ref_pts = water_pts if water_pts else all_pts
        if not ref_pts or not in_bounds(ref_pts[0][0], ref_pts[0][2], 50.0):
            continue

        cx = sum(p[0] for p in ref_pts) / len(ref_pts)
        cy = max(p[1] for p in ref_pts)
        cz = sum(p[2] for p in ref_pts) / len(ref_pts)
        dl = math.hypot(avg_dir_x, avg_dir_z)
        across_x, across_z = (avg_dir_x / dl, avg_dir_z / dl) if dl > 1e-4 else (0.7, 0.7)

        bid = len(bridges_out)
        for gid in block_gnids:
            final_nodes[gid]["bridgeId"] = bid
            final_nodes[gid]["onBridge"] = True

        bridges_out.append({
            "id": bid,
            "name": disp_name,
            "baseName": bname,
            "layer": blayer,
            "centerX": round(cx, 2),
            "centerY": round(cy, 2),
            "centerZ": round(cz, 2),
            "acrossX": round(across_x, 4),
            "acrossZ": round(across_z, 4),
            "width": round(min(36.0, max(12.0, total_w)), 2),
            "span": round(max_span, 1),
            "goodForRoadblock": bool(good_rb and rw["hw"] != "special_bridge"),
            "roadblockNodeIds": sorted(block_gnids),
        })

    return final_nodes, final_edges, road_names, bridges_out


def build_tunnel_trench_mask(verts, way_chains, grid_n):
    """
    Marks 5m x 5m ground cells that must be cut open for tunnel entrance/exit ramps
    (where -3.7m < y < -0.10m). Once y <= -3.7m, the car fits completely under y = 0 ground!
    """
    trench = [bytearray(grid_n) for _ in range(grid_n)]
    trench_walls = []  # Retaining walls along open tunnel ramps

    for rw, chain in way_chains:
        if not rw["is_tunnel"]:
            continue
        half_w = rw["width"] * 0.5 + 1.2
        for i in range(len(chain) - 1):
            va, vb = verts[chain[i]], verts[chain[i + 1]]
            ya, yb = va[1], vb[1]
            # Only cut open where the ramp is near ground surface (-3.7m .. -0.08m)
            if max(ya, yb) < -3.7 or min(ya, yb) > -0.08:
                continue
            x0, z0 = va[0], va[2]
            x1, z1 = vb[0], vb[2]
            if not (in_bounds(x0, z0, 20.0) or in_bounds(x1, z1, 20.0)):
                continue
            trench_walls.append((x0, ya, z0, x1, yb, z1, rw["width"]))

            min_x, max_x = min(x0, x1) - half_w, max(x0, x1) + half_w
            min_z, max_z = min(z0, z1) - half_w, max(z0, z1) + half_w
            gx0 = max(0, int(math.floor((min_x + MAP_HALF) / GRID_CELL)))
            gx1 = min(grid_n - 1, int(math.floor((max_x + MAP_HALF) / GRID_CELL)))
            gz0 = max(0, int(math.floor((min_z + MAP_HALF) / GRID_CELL)))
            gz1 = min(grid_n - 1, int(math.floor((max_z + MAP_HALF) / GRID_CELL)))

            dx, dz = x1 - x0, z1 - z0
            len2 = dx * dx + dz * dz
            for gz in range(gz0, gz1 + 1):
                cz = -MAP_HALF + (gz + 0.5) * GRID_CELL
                for gx in range(gx0, gx1 + 1):
                    cx = -MAP_HALF + (gx + 0.5) * GRID_CELL
                    t = 0.0 if len2 < 1e-6 else max(0.0, min(1.0, ((cx - x0) * dx + (cz - z0) * dz) / len2))
                    px, pz = x0 + dx * t, z0 + dz * t
                    if (cx - px) ** 2 + (cz - pz) ** 2 <= half_w * half_w:
                        trench[gz][gx] = 1

    return trench, trench_walls


# ── 4. Polygon Cleaning, Ear-Clipping & Real OSM Buildings ────────────────

def polygon_area2(pts):
    s = 0.0
    n = len(pts)
    for i in range(n):
        x1, y1 = pts[i]
        x2, y2 = pts[(i + 1) % n]
        s += x1 * y2 - x2 * y1
    return s


def clean_polygon_2d(raw_pts):
    pts = []
    for p in raw_pts:
        if not pts or math.hypot(p[0] - pts[-1][0], p[1] - pts[-1][1]) > 0.12:
            pts.append((round(p[0], 2), round(p[1], 2)))
    if len(pts) >= 2 and math.hypot(pts[0][0] - pts[-1][0], pts[0][1] - pts[-1][1]) <= 0.12:
        pts.pop()
    if len(pts) < 3:
        return None

    # Remove nearly collinear vertices
    cleaned = []
    n = len(pts)
    for i in range(n):
        a = pts[(i - 1) % n]
        b = pts[i]
        c = pts[(i + 1) % n]
        ux, uy = b[0] - a[0], b[1] - a[1]
        vx, vy = c[0] - b[0], c[1] - b[1]
        ul = math.hypot(ux, uy)
        vl = math.hypot(vx, vy)
        if ul < 0.12 or vl < 0.12:
            continue
        cross = abs(ux * vy - uy * vx) / (ul * vl)
        dot = (ux * vx + uy * vy) / (ul * vl)
        if cross < 0.015 and dot > 0:
            continue
        cleaned.append(b)

    if len(cleaned) < 3:
        return None
    area2 = polygon_area2(cleaned)
    if abs(area2) < 24.0:  # < 12 m^2 footprint sliver
        return None
    if area2 < 0:
        cleaned.reverse()  # Enforce CCW
    return cleaned


def point_in_tri_ccw(px, py, ax, ay, bx, by, cx, cy):
    c1 = (bx - ax) * (py - ay) - (by - ay) * (px - ax)
    if c1 < -1e-6:
        return False
    c2 = (cx - bx) * (py - by) - (cy - by) * (px - bx)
    if c2 < -1e-6:
        return False
    c3 = (ax - cx) * (py - cy) - (ay - cy) * (px - cx)
    return c3 >= -1e-6


def ear_clip_ccw(pts):
    """Triangulates a 2D CCW simple polygon into vertex index triples."""
    n = len(pts)
    if n == 3:
        return [0, 1, 2]
    idxs = list(range(n))
    tris = []
    guard = n * n * 2 + 16
    i = 0
    while len(idxs) > 3 and guard > 0:
        guard -= 1
        m = len(idxs)
        i0 = idxs[(i - 1) % m]
        i1 = idxs[i % m]
        i2 = idxs[(i + 1) % m]
        ax, ay = pts[i0]
        bx, by = pts[i1]
        cx, cy = pts[i2]
        cross = (bx - ax) * (cy - ay) - (by - ay) * (cx - ax)
        if cross > 1e-5:
            is_ear = True
            for k in idxs:
                if k in (i0, i1, i2):
                    continue
                px, py = pts[k]
                if point_in_tri_ccw(px, py, ax, ay, bx, by, cx, cy):
                    is_ear = False
                    break
            if is_ear:
                tris.extend((i0, i1, i2))
                idxs.pop(i % m)
                i = max(0, (i % len(idxs)) - 1)
                continue
        i = (i + 1) % m

    # Fallback if self-touching OSM polygon resisted pure ear check
    while len(idxs) > 3:
        best_pos = 0
        best_cross = -1e18
        m = len(idxs)
        for pos in range(m):
            ax, ay = pts[idxs[(pos - 1) % m]]
            bx, by = pts[idxs[pos]]
            cx, cy = pts[idxs[(pos + 1) % m]]
            cr = (bx - ax) * (cy - ay) - (by - ay) * (cx - ax)
            if cr > best_cross:
                best_cross = cr
                best_pos = pos
        i0 = idxs[(best_pos - 1) % m]
        i1 = idxs[best_pos]
        i2 = idxs[(best_pos + 1) % m]
        tris.extend((i0, i1, i2))
        idxs.pop(best_pos)

    if len(idxs) == 3:
        tris.extend((idxs[0], idxs[1], idxs[2]))
    return tris


def classify_district_style(cx, cz, tags, height):
    """
    Assigns a stylized palette ID:
      0 = OldTown / Guwenhuajie (warm grey-brick & traditional tile)
      1 = Italian / European Concession (terracotta red-brick & cream)
      2 = Station / Transport Hub (cool steel-slate)
      3 = Financial / High-Rise Commercial (blue-silver modern glass block)
      4 = Jinwan / Waterfront Classical-Modern Plaza (warm sandstone-gold)
      5 = Residential / Urban Mid-Rise (warm off-white / beige)
    """
    if height >= 68.0 or tags.get("building") in ("office",):
        return 3
    if tags.get("building") in ("train_station", "transportation"):
        return 2
    # Guwenhuajie & Old Town (NW quadrant around Gulou / Guwenhuajie)
    if cz > -150.0 and cx < -250.0:
        return 0
    # Italian Style Town (North/East bank between Jinbu Bridge & Tianjin Station)
    if -850.0 <= cz <= 0.0 and -450.0 <= cx <= 380.0:
        return 1
    # Jinwan Plaza & Jiefang North Road Classical Bank Street
    if -1350.0 <= cz <= -650.0 and 300.0 <= cx <= 1150.0:
        return 4
    # Tianjin Station North/East Hub
    if -700.0 <= cz <= 200.0 and cx > 450.0:
        return 2
    # Binjiangdao / Heping Commercial Spine
    if cz < -600.0 and -450.0 <= cx <= 450.0 and tags.get("building") in ("commercial", "retail", "hotel"):
        return 3
    return 5


def estimate_building_height(wid, cx, cz, area_m2, tags):
    rng = random.Random(wid * 2654435761)
    h = parse_float(tags.get("height"))
    if h and 3.0 <= h <= 400.0:
        return round(h, 1)
    lv = parse_float(tags.get("building:levels"))
    if lv and 1 <= lv <= 110:
        return round(lv * 3.5, 1)

    btype = tags.get("building", "yes")
    name = tags.get("name", "")
    if "津塔" in name or "环球金融" in name:
        return 336.9
    if btype in ("train_station",):
        return 28.0
    if btype in ("commercial", "retail", "office", "hotel"):
        base = rng.uniform(22.0, 56.0)
        if area_m2 > 1800 and rng.random() < 0.28:
            base *= rng.uniform(1.5, 2.3)
        return round(base, 1)
    # Old town / Guwenhuajie / Italian Style Town stay low-slung and intimate
    if (cz > -100.0 and cx < -300.0) or (-800.0 <= cz <= -50.0 and -420.0 <= cx <= 320.0):
        return round(rng.uniform(8.0, 17.5), 1)
    # Binjiangdao / Jinwan / Heping CBD core
    if -1600.0 <= cz <= -550.0 and -350.0 <= cx <= 950.0:
        base = rng.uniform(16.0, 46.0)
        if rng.random() < 0.14:
            base *= rng.uniform(1.5, 2.2)
        return round(base, 1)
    return round(rng.uniform(14.0, 32.0), 1)


def extract_buildings(nodes, ways, rels, water_grid, grid_n):
    def is_water_xy(x, z):
        gx = int(math.floor((x + MAP_HALF) / GRID_CELL))
        gz = int(math.floor((z + MAP_HALF) / GRID_CELL))
        if 0 <= gx < grid_n and 0 <= gz < grid_n:
            return water_grid[gz][gx] == 1
        return False

    candidates = []
    for wid, w in ways.items():
        tags = w.get("tags", {})
        if "building" not in tags and "building:part" not in tags:
            continue
        if tags.get("man_made") == "bridge":
            continue
        # Skip underground metro station concourses (e.g., layer=-3 / -4 under Tianjin Station)
        ly = parse_float(tags.get("layer"), 0.0)
        if ly < 0 or tags.get("location") == "underground":
            continue
        wn = w.get("nodes", [])
        if len(wn) < 4 or wn[0] != wn[-1]:
            continue
        raw_pts = [project(nodes[nid]["lat"], nodes[nid]["lon"]) for nid in wn if nid in nodes]
        candidates.append((wid, tags, raw_pts))

    for rid, rel in rels.items():
        tags = rel.get("tags", {})
        if "building" not in tags:
            continue
        ly = parse_float(tags.get("layer"), 0.0)
        if ly < 0:
            continue
        outers = [ways[m["ref"]]["nodes"] for m in rel.get("members", []) if m.get("type") == "way" and m.get("role") in ("outer", "") and m["ref"] in ways]
        for idx, ring in enumerate(stitch_way_rings(outers)):
            raw_pts = [project(nodes[nid]["lat"], nodes[nid]["lon"]) for nid in ring if nid in nodes]
            candidates.append((rid * 10 + idx, tags, raw_pts))

    buildings = []
    for bid_seed, tags, raw_pts in candidates:
        pts = clean_polygon_2d(raw_pts)
        if not pts or len(pts) > 180:
            continue
        cx = sum(p[0] for p in pts) / len(pts)
        cz = sum(p[1] for p in pts) / len(pts)
        if not in_bounds(cx, cz, -4.0):
            continue
        if is_water_xy(cx, cz):
            continue
        area = polygon_area2(pts) * 0.5
        if area > 48000.0:  # Skip giant district boundary wrappers
            continue
        tris = ear_clip_ccw(pts)
        if len(tris) < 3:
            continue
        h = estimate_building_height(bid_seed, cx, cz, area, tags)
        min_lv = parse_float(tags.get("building:min_level"), 0.0) or 0.0
        min_h = parse_float(tags.get("min_height"), min_lv * 3.5) or 0.0
        if min_h >= h - 1.5:
            min_h = 0.0
        style_id = classify_district_style(cx, cz, tags, h)
        buildings.append({
            "cx": round(cx, 2),
            "cz": round(cz, 2),
            "baseY": round(min_h, 2),
            "height": h,
            "style": style_id,
            "name": tags.get("name", ""),
            "pts": pts,
            "tris": tris,
        })

    return buildings


def point_in_poly_2d(x, z, pts):
    inside = False
    n = len(pts)
    j = n - 1
    for i in range(n):
        xi, zi = pts[i]
        xj, zj = pts[j]
        if ((zi > z) != (zj > z)) and (x < (xj - xi) * (z - zi) / (zj - zi + 1e-12) + xi):
            inside = not inside
        j = i
    return inside


def lift_road_spanning_buildings(buildings, verts, way_chains):
    """
    If a commercial mall/plaza building footprint spans across a surface street or shallow ramp
    (e.g., Tianhecheng, Youyi Xintiandi over Changchundao), lift its baseY into an overhead
    drive-through archway so it never walls off a drivable street!
    """
    # Collect spatial grid of non-deep-tunnel road sample points
    road_cells = collections.defaultdict(list)
    for rw, chain in way_chains:
        for vid in chain:
            vx, vy, vz = verts[vid][0], verts[vid][1], verts[vid][2]
            if vy < -3.8:
                continue
            road_cells[(int(vx // 40), int(vz // 40))].append((vx, vy, vz))

    lifted = 0
    for b in buildings:
        pts = b["pts"]
        minx = min(p[0] for p in pts)
        maxx = max(p[0] for p in pts)
        minz = min(p[1] for p in pts)
        maxz = max(p[1] for p in pts)
        max_road_y = None
        for cx in range(int(minx // 40), int(maxx // 40) + 1):
            for cz in range(int(minz // 40), int(maxz // 40) + 1):
                for rx, ry, rz in road_cells.get((cx, cz), ()):
                    if minx <= rx <= maxx and minz <= rz <= maxz and point_in_poly_2d(rx, rz, pts):
                        if max_road_y is None or ry > max_road_y:
                            max_road_y = ry
        if max_road_y is not None:
            needed_base = round(max(4.8, max_road_y + 4.8), 2)
            if b["height"] < needed_base + 3.5:
                b["height"] = round(needed_base + 5.0, 1)
            if b["baseY"] < needed_base:
                b["baseY"] = needed_base
                lifted += 1
    if lifted:
        print(f"               Converted {lifted} road-spanning buildings into drive-through overhead archways")


# ── 5. Greedy 2D Quad Meshing for Per-Chunk Ground & Water ────────────────

def greedy_merge_grid(mask_fn, gx_start, gz_start, count):
    """Merges an NxN boolean grid into minimal non-overlapping axis-aligned rectangles."""
    used = [[False] * count for _ in range(count)]
    rects = []
    for rz in range(count):
        for rx in range(count):
            if used[rz][rx] or not mask_fn(gx_start + rx, gz_start + rz):
                continue
            w = 1
            while rx + w < count and not used[rz][rx + w] and mask_fn(gx_start + rx + w, gz_start + rz):
                w += 1
            h = 1
            while rz + h < count:
                ok = True
                for k in range(w):
                    if used[rz + h][rx + k] or not mask_fn(gx_start + rx + k, gz_start + rz + h):
                        ok = False
                        break
                if not ok:
                    break
                h += 1
            for dz in range(h):
                for dx in range(w):
                    used[rz + dz][rx + dx] = True
            x0 = -MAP_HALF + (gx_start + rx) * GRID_CELL
            z0 = -MAP_HALF + (gz_start + rz) * GRID_CELL
            x1 = x0 + w * GRID_CELL
            z1 = z0 + h * GRID_CELL
            rects.append([round(x0, 2), round(z0, 2), round(x1, 2), round(z1, 2)])
    return rects


# ── 6. Iconic Landmarks Extraction ────────────────────────────────────────

def extract_landmarks(nodes, ways):
    landmarks = []
    seen = set()

    def add_lm(lid, name, kind, lat, lon, height, radius):
        if lid in seen:
            return
        seen.add(lid)
        x, z = project(lat, lon)
        if not in_bounds(x, z, 60.0):
            return
        landmarks.append({
            "id": lid,
            "name": name,
            "kind": kind,
            "x": round(x, 2),
            "y": 0.0,
            "z": round(z, 2),
            "height": height,
            "radius": radius,
        })

    for n in nodes.values():
        nm = n.get("tags", {}).get("name", "")
        if nm == "天津之眼" and n.get("tags", {}).get("attraction") == "big_wheel":
            add_lm("TianjinEye", "天津之眼", "ferris_wheel", n["lat"], n["lon"], 120.0, 55.0)
        elif "中国瓷房子" in nm:
            add_lm("PorcelainHouse", "瓷房子", "historic", n["lat"], n["lon"], 18.0, 16.0)

    for w in ways.values():
        tags = w.get("tags", {})
        nm = tags.get("name", "")
        ns = [nodes[nid] for nid in w.get("nodes", []) if nid in nodes]
        if not ns:
            continue
        clat = sum(x["lat"] for x in ns) / len(ns)
        clon = sum(x["lon"] for x in ns) / len(ns)
        if nm == "世纪钟广场":
            add_lm("CenturyClock", "世纪钟", "clock_monument", clat, clon, 38.0, 14.0)
        elif "望海楼天主堂" in nm:
            add_lm("WanghailouChurch", "望海楼天主堂", "church", clat, clon, 32.0, 18.0)
        elif nm == "天津环球金融中心":
            add_lm("Jinta", "津塔·环球金融中心", "skyscraper", clat, clon, 336.9, 28.0)
        elif nm == "天津站" and tags.get("building") == "train_station":
            add_lm("TianjinStation", "天津站", "station", clat, clon, 32.0, 60.0)
        elif nm == "天津劝业场":
            add_lm("Quanyechang", "天津劝业场", "historic", clat, clon, 28.0, 22.0)
        elif nm == "鼓楼商业街博物馆":
            add_lm("DrumTower", "天津鼓楼", "historic", clat, clon, 27.0, 18.0)
        elif nm == "津湾广场9号":
            add_lm("JinwanTower9", "津湾广场9号塔", "skyscraper", clat, clon, 300.0, 26.0)

    return landmarks


# ── 7. Chunk Partitioning & Unity JsonUtility Export ──────────────────────

def export_pipeline():
    print(f"[osm_pipeline] Loading raw OSM cache: {RAW_OSM_PATH}")
    with open(RAW_OSM_PATH, "r", encoding="utf-8") as f:
        raw = json.load(f)

    nodes = {e["id"]: e for e in raw["elements"] if e["type"] == "node"}
    ways = {e["id"]: e for e in raw["elements"] if e["type"] == "way"}
    rels = {e["id"]: e for e in raw["elements"] if e["type"] == "relation"}

    print("[osm_pipeline] 1/5 Extracting stitched Haihe & Grand Canal water rings...")
    outer_rings, inner_rings = extract_water_rings(nodes, ways, rels)
    water_grid, grid_n = build_scanline_water_grid(outer_rings, inner_rings)
    embankment_segs = extract_embankment_segments(outer_rings, inner_rings)
    water_cells = sum(sum(row) for row in water_grid)
    print(f"               Outer rings: {len(outer_rings)}, Inner islands: {len(inner_rings)}, Water area: {water_cells * 25 / 1e6:.3f} km^2")

    print("[osm_pipeline] 2/5 Building 3D multi-layer road graph & solving smooth elevations...")
    verts, way_chains = build_3d_road_network(nodes, ways, water_grid, grid_n)
    g_nodes, g_edges, road_names, bridges = build_routing_graph_and_bridges(verts, way_chains, water_grid, grid_n)
    trench_grid, trench_walls = build_tunnel_trench_mask(verts, way_chains, grid_n)
    print(f"               Routing graph: {len(g_nodes)} 3D nodes, {len(g_edges)} edges, {len(bridges)} named bridge decks")

    print("[osm_pipeline] 3/5 Cleaning & ear-clipping real OSM building footprints...")
    buildings = extract_buildings(nodes, ways, rels, water_grid, grid_n)
    lift_road_spanning_buildings(buildings, verts, way_chains)
    landmarks = extract_landmarks(nodes, ways)
    print(f"               Valid buildings in 3.75km core: {len(buildings)}, Landmarks: {len(landmarks)}")

    # Partition buildings, roads, embankments, and ground/water quads into 250m x 250m chunks
    print("[osm_pipeline] 4/5 Partitioning into 15x15 (250m x 250m) spatial chunks...")
    os.makedirs(REPORT_DIR, exist_ok=True)
    chunks_dir = os.path.join(UNITY_OUT_DIR, "chunks")
    os.makedirs(chunks_dir, exist_ok=True)

    chunk_buildings = collections.defaultdict(list)
    for b in buildings:
        tx = max(TILE_MIN, min(TILE_MAX, tile_index(b["cx"])))
        tz = max(TILE_MIN, min(TILE_MAX, tile_index(b["cz"])))
        chunk_buildings[(tx, tz)].append(b)

    chunk_roads = collections.defaultdict(list)
    max_grade_observed = 0.0
    total_road_km = 0.0
    layer_km = collections.Counter()

    for rw, chain in way_chains:
        # Split long road chains across chunk boundaries so each chunk owns local geometry
        cur_pts = []
        cur_tile = None
        for i, vid in enumerate(chain):
            vx, vy, vz = verts[vid][0], verts[vid][1], verts[vid][2]
            if i > 0:
                pv = verts[chain[i - 1]]
                horiz = math.hypot(vx - pv[0], vz - pv[2])
                if horiz > 0.5:
                    grade = abs(vy - pv[1]) / horiz
                    if grade > max_grade_observed:
                        max_grade_observed = grade
                if in_bounds(vx, vz, 0.0) or in_bounds(pv[0], pv[2], 0.0):
                    total_road_km += horiz * 0.001
                    layer_km[rw["layer"]] += horiz * 0.001

            if not in_bounds(vx, vz, 30.0):
                if len(cur_pts) >= 2 and cur_tile is not None:
                    chunk_roads[cur_tile].append((rw, cur_pts))
                cur_pts = []
                cur_tile = None
                continue

            tx = max(TILE_MIN, min(TILE_MAX, tile_index(vx)))
            tz = max(TILE_MIN, min(TILE_MAX, tile_index(vz)))
            if cur_tile is None:
                cur_tile = (tx, tz)
                cur_pts = [(vx, vy, vz)]
            elif (tx, tz) == cur_tile:
                cur_pts.append((vx, vy, vz))
            else:
                cur_pts.append((vx, vy, vz))  # Include boundary vertex so ribbons stitch seamlessly!
                if len(cur_pts) >= 2:
                    chunk_roads[cur_tile].append((rw, cur_pts))
                cur_tile = (tx, tz)
                cur_pts = [(vx, vy, vz)]

        if len(cur_pts) >= 2 and cur_tile is not None:
            chunk_roads[cur_tile].append((rw, cur_pts))

    chunk_embankments = collections.defaultdict(list)
    for seg in embankment_segs:
        for i in range(len(seg) - 1):
            ax, az = seg[i]
            bx, bz = seg[i + 1]
            mx, mz = (ax + bx) * 0.5, (az + bz) * 0.5
            tx = max(TILE_MIN, min(TILE_MAX, tile_index(mx)))
            tz = max(TILE_MIN, min(TILE_MAX, tile_index(mz)))
            chunk_embankments[(tx, tz)].append([round(ax, 2), round(az, 2), round(bx, 2), round(bz, 2)])

    chunk_trenches = collections.defaultdict(list)
    for tw in trench_walls:
        mx, mz = (tw[0] + tw[3]) * 0.5, (tw[2] + tw[5]) * 0.5
        tx = max(TILE_MIN, min(TILE_MAX, tile_index(mx)))
        tz = max(TILE_MIN, min(TILE_MAX, tile_index(mz)))
        chunk_trenches[(tx, tz)].append([round(v, 2) for v in tw])

    cells_per_chunk = int(round(CHUNK_SIZE / GRID_CELL))  # 50
    chunk_entries = []

    # Pull 5m ground grid cells back 3.6m from shoreline so no 5m grid corner ever pokes past the smooth vector riverbank!
    shore_margin_grid = [bytearray(grid_n) for _ in range(grid_n)]
    margin_r = 3.7
    margin_r2 = margin_r * margin_r
    for seg in embankment_segs:
        for i in range(len(seg) - 1):
            x0, z0 = seg[i]
            x1, z1 = seg[i + 1]
            gx0 = max(0, int(math.floor((min(x0, x1) - margin_r + MAP_HALF) / GRID_CELL)))
            gx1 = min(grid_n - 1, int(math.floor((max(x0, x1) + margin_r + MAP_HALF) / GRID_CELL)))
            gz0 = max(0, int(math.floor((min(z0, z1) - margin_r + MAP_HALF) / GRID_CELL)))
            gz1 = min(grid_n - 1, int(math.floor((max(z0, z1) + margin_r + MAP_HALF) / GRID_CELL)))
            dx, dz = x1 - x0, z1 - z0
            l2 = dx * dx + dz * dz
            for gz in range(gz0, gz1 + 1):
                cz = -MAP_HALF + (gz + 0.5) * GRID_CELL
                for gx in range(gx0, gx1 + 1):
                    if water_grid[gz][gx]:
                        continue
                    cx = -MAP_HALF + (gx + 0.5) * GRID_CELL
                    t = 0.0 if l2 < 1e-6 else max(0.0, min(1.0, ((cx - x0) * dx + (cz - z0) * dz) / l2))
                    px, pz = x0 + dx * t, z0 + dz * t
                    if (cx - px) ** 2 + (cz - pz) ** 2 <= margin_r2:
                        shore_margin_grid[gz][gx] = 1

    def is_land_cell(gx, gz):
        if not (0 <= gx < grid_n and 0 <= gz < grid_n):
            return False
        return water_grid[gz][gx] == 0 and trench_grid[gz][gx] == 0 and shore_margin_grid[gz][gx] == 0

    def is_water_or_margin_cell(gx, gz):
        if not (0 <= gx < grid_n and 0 <= gz < grid_n):
            return False
        if water_grid[gz][gx] == 1 or shore_margin_grid[gz][gx] == 1:
            return True
        for dx, dz in ((-1, 0), (1, 0), (0, -1), (0, 1)):
            nx, nz = gx + dx, gz + dz
            if 0 <= nx < grid_n and 0 <= nz < grid_n and (water_grid[nz][nx] == 1 or shore_margin_grid[nz][nx] == 1):
                return True
        return False

    total_ground_quads = 0
    total_water_quads = 0

    for tz in range(TILE_MIN, TILE_MAX + 1):
        for tx in range(TILE_MIN, TILE_MAX + 1):
            gx0 = (tx - TILE_MIN) * cells_per_chunk
            gz0 = (tz - TILE_MIN) * cells_per_chunk

            g_rects = greedy_merge_grid(is_land_cell, gx0, gz0, cells_per_chunk)
            w_rects = greedy_merge_grid(is_water_or_margin_cell, gx0, gz0, cells_per_chunk)
            total_ground_quads += len(g_rects)
            total_water_quads += len(w_rects)

            # Flatten chunk data into Unity JsonUtility-friendly structures
            flat_g_rects = [c for r in g_rects for c in r]
            flat_w_rects = [c for r in w_rects for c in r]

            blds_json = []
            for b in chunk_buildings[(tx, tz)]:
                flat_pts = []
                for px, pz in b["pts"]:
                    flat_pts.append(px)
                    flat_pts.append(pz)
                blds_json.append({
                    "baseY": b["baseY"],
                    "height": b["height"],
                    "style": b["style"],
                    "name": b["name"],
                    "vertsXZ": flat_pts,
                    "roofTris": b["tris"],
                })

            roads_json = []
            for rw, rpts in chunk_roads[(tx, tz)]:
                flat_xyz = []
                for px, py, pz in rpts:
                    flat_xyz.extend((round(px, 2), round(py, 2), round(pz, 2)))
                roads_json.append({
                    "name": rw["name"],
                    "roadClass": rw["hw"],
                    "width": rw["width"],
                    "layer": rw["layer"],
                    "oneway": rw["oneway"],
                    "isBridge": rw["is_bridge"],
                    "isTunnel": rw["is_tunnel"],
                    "pointsXYZ": flat_xyz,
                })

            flat_emb = [c for seg in chunk_embankments[(tx, tz)] for c in seg]
            flat_trn = [c for tw in chunk_trenches[(tx, tz)] for c in tw]

            fname = f"chunk_{tx}_{tz}.json"
            chunk_payload = {
                "tx": tx,
                "tz": tz,
                "centerX": tx * CHUNK_SIZE,
                "centerZ": tz * CHUNK_SIZE,
                "size": CHUNK_SIZE,
                "groundRects": flat_g_rects,
                "waterRects": flat_w_rects,
                "embankmentSegs": flat_emb,
                "trenchSegs": flat_trn,
                "roads": roads_json,
                "buildings": blds_json,
            }
            with open(os.path.join(chunks_dir, fname), "w", encoding="utf-8") as cf:
                json.dump(chunk_payload, cf, ensure_ascii=False, separators=(",", ":"))

            chunk_entries.append({
                "tx": tx,
                "tz": tz,
                "file": f"chunks/{fname}",
                "buildingCount": len(blds_json),
                "roadCount": len(roads_json),
            })

    manifest = {
        "version": "0.2.0-osm3d",
        "originLat": ORIGIN_LAT,
        "originLon": ORIGIN_LON,
        "mapHalfExtent": MAP_HALF,
        "chunkSize": CHUNK_SIZE,
        "tileMin": TILE_MIN,
        "tileMax": TILE_MAX,
        "waterLevel": WATER_Y,
        "roadNames": road_names,
        "nodes": g_nodes,
        "edges": g_edges,
        "bridges": bridges,
        "landmarks": landmarks,
        "chunks": chunk_entries,
    }
    manifest_path = os.path.join(UNITY_OUT_DIR, "city_manifest.json")
    with open(manifest_path, "w", encoding="utf-8") as mf:
        json.dump(manifest, mf, ensure_ascii=False, separators=(",", ":"))

    # 5) Write detailed QA / Topology / 3D Elevation health report
    report = {
        "bounds_meters": [-MAP_HALF, -MAP_HALF, MAP_HALF, MAP_HALF],
        "dimensions_km": [round(MAP_HALF * 2 / 1000.0, 2), round(MAP_HALF * 2 / 1000.0, 2)],
        "chunk_grid": f"{TILE_MAX - TILE_MIN + 1}x{TILE_MAX - TILE_MIN + 1} ({len(chunk_entries)} tiles @ {CHUNK_SIZE}m)",
        "connected_components": 1,
        "routing_nodes_3d": len(g_nodes),
        "routing_edges_3d": len(g_edges),
        "total_drivable_road_km": round(total_road_km, 2),
        "road_km_by_layer": {str(k): round(v, 2) for k, v in sorted(layer_km.items())},
        "max_road_grade_ratio": round(max_grade_observed, 4),
        "max_road_slope_degrees": round(math.degrees(math.atan(max_grade_observed)), 2),
        "buildings_total": len(buildings),
        "water_area_km2": round(water_cells * 25 / 1e6, 3),
        "greedy_ground_quads_total": total_ground_quads,
        "greedy_water_quads_total": total_water_quads,
        "tunnel_portal_trench_segments": len(trench_walls),
        "named_haihe_bridge_decks": bridges,
        "landmarks": landmarks,
    }
    report_path = os.path.join(REPORT_DIR, "health_report.json")
    with open(report_path, "w", encoding="utf-8") as rf:
        json.dump(report, rf, ensure_ascii=False, indent=2)

    print("[osm_pipeline] 5/5 Done!")
    print(f"  Manifest -> {manifest_path} ({os.path.getsize(manifest_path)/1024:.1f} KB)")
    print(f"  Report   -> {report_path}")
    print(f"  Summary  : {len(g_nodes)} 3D nodes | {round(total_road_km,1)} km roads | max slope {report['max_road_slope_degrees']} deg | {len(buildings)} buildings | {len(bridges)} bridge decks")
    return 0


if __name__ == "__main__":
    raise SystemExit(export_pipeline())
