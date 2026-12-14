#!/usr/bin/env python3
"""
Pure-Python stdlib diagnostic PNG renderer for M1.2 exported Tianjin 3D OSM chunks.
Renders `Docs/osm_3d_diagnostic.png` color-coding:
  - Deep river blue: greedy water quads (Haihe + Grand Canal)
  - Dark slate: greedy land ground quads (note tunnel ramp portal cutouts!)
  - District-tinted footprints: 3,350 real OSM buildings
  - Grey lines: layer=0 surface streets (240.8 km)
  - Glowing cyan lines: layer=-1/-2 underpass tunnels (5.3 km)
  - Bright amber lines: layer=+1 bridges & overpasses (11.7 km)
  - Vivid coral-red lines: layer=+2/+3 upper-deck viaducts like Jingang Upper Deck & Jinbu Bridge (4.4 km)
  - White/Gold markers: 9 iconic Tianjin landmarks
"""
import glob
import json
import math
import os
import struct
import zlib

HERE = os.path.dirname(os.path.abspath(__file__))
DATA_DIR = os.path.abspath(os.path.join(HERE, "..", "..", "Assets", "CityData", "HaiheCore"))
OUT_PNG = os.path.abspath(os.path.join(HERE, "..", "..", "Docs", "osm_3d_diagnostic.png"))
MINIMAP_PNG = os.path.abspath(os.path.join(HERE, "..", "..", "Assets", "Resources", "HaiheMinimap.png"))

IMG_SIZE = 1500
MINIMAP_SIZE = 1024


def write_png(path, width, height, rgb_bytes):
    def chunk(tag, data):
        return struct.pack("!I", len(data)) + tag + data + struct.pack("!I", zlib.crc32(tag + data) & 0xFFFFFFFF)

    raw_rows = bytearray()
    stride = width * 3
    for y in range(height):
        raw_rows.append(0)  # Filter type 0
        start = y * stride
        raw_rows.extend(rgb_bytes[start : start + stride])

    ihdr = struct.pack("!IIBBBBB", width, height, 8, 2, 0, 0, 0)
    png = b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", ihdr) + chunk(b"IDAT", zlib.compress(bytes(raw_rows), 6)) + chunk(b"IEND", b"")
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "wb") as f:
        f.write(png)


def render():
    with open(os.path.join(DATA_DIR, "city_manifest.json"), "r", encoding="utf-8") as f:
        manifest = json.load(f)

    half = manifest["mapHalfExtent"]
    scale = IMG_SIZE / (half * 2.0)

    def to_px(x, z):
        px = int((x + half) * scale)
        py = int((half - z) * scale)  # +Z = North = top of image!
        return px, py

    buf = bytearray(IMG_SIZE * IMG_SIZE * 3)
    # Background void color
    for i in range(0, len(buf), 3):
        buf[i], buf[i + 1], buf[i + 2] = 16, 18, 22

    def fill_rect(x0, z0, x1, z1, r, g, b):
        px0, py1 = to_px(x0, z0)
        px1, py0 = to_px(x1, z1)
        if px0 > px1:
            px0, px1 = px1, px0
        if py0 > py1:
            py0, py1 = py1, py0
        px0, px1 = max(0, px0), min(IMG_SIZE - 1, px1)
        py0, py1 = max(0, py0), min(IMG_SIZE - 1, py1)
        for py in range(py0, py1 + 1):
            row_off = py * IMG_SIZE * 3
            for px in range(px0, px1 + 1):
                idx = row_off + px * 3
                buf[idx], buf[idx + 1], buf[idx + 2] = r, g, b

    def draw_line(x0, z0, x1, z1, r, g, b, thickness=1):
        px0, py0 = to_px(x0, z0)
        px1, py1 = to_px(x1, z1)
        steps = max(abs(px1 - px0), abs(py1 - py0), 1)
        for s in range(steps + 1):
            px = px0 + (px1 - px0) * s // steps
            py = py0 + (py1 - py0) * s // steps
            for dy in range(-thickness + 1, thickness):
                yy = py + dy
                if not (0 <= yy < IMG_SIZE):
                    continue
                row_off = yy * IMG_SIZE * 3
                for dx in range(-thickness + 1, thickness):
                    xx = px + dx
                    if 0 <= xx < IMG_SIZE:
                        idx = row_off + xx * 3
                        buf[idx], buf[idx + 1], buf[idx + 2] = r, g, b

    style_colors = {
        0: (145, 134, 118),  # OldTown / Guwenhuajie
        1: (186, 102, 86),   # Italian Style Town terracotta
        2: (130, 140, 154),  # Tianjin Station hub
        3: (118, 162, 205),  # High-rise CBD towers
        4: (196, 174, 128),  # Jinwan Plaza classical sandstone
        5: (152, 150, 146),  # Urban residential
    }

    chunk_files = sorted(glob.glob(os.path.join(DATA_DIR, "chunks", "chunk_*.json")))
    all_roads_by_layer = []

    # Pass 1: Water & Ground quads
    chunks = []
    for cf in chunk_files:
        with open(cf, "r", encoding="utf-8") as f:
            c = json.load(f)
            chunks.append(c)

    for c in chunks:
        wr = c["waterRects"]
        for i in range(0, len(wr), 4):
            fill_rect(wr[i], wr[i + 1], wr[i + 2], wr[i + 3], 34, 86, 128)

    for c in chunks:
        gr = c["groundRects"]
        for i in range(0, len(gr), 4):
            fill_rect(gr[i], gr[i + 1], gr[i + 2], gr[i + 3], 44, 47, 52)

    # Pass 2: Buildings
    for c in chunks:
        for b in c["buildings"]:
            v = b["vertsXZ"]
            tris = b["roofTris"]
            base_c = style_colors.get(b["style"], (150, 150, 150))
            boost = min(55, int(b["height"] * 0.45))
            rc = min(255, base_c[0] + boost)
            gc = min(255, base_c[1] + boost)
            bc = min(255, base_c[2] + boost)
            # Quick bounding-box / triangle fill in pixel space
            pts_px = [to_px(v[k], v[k + 1]) for k in range(0, len(v), 2)]
            for t in range(0, len(tris), 3):
                ax, ay = pts_px[tris[t]]
                bx, by = pts_px[tris[t + 1]]
                cx_p, cy_p = pts_px[tris[t + 2]]
                minx, maxx = max(0, min(ax, bx, cx_p)), min(IMG_SIZE - 1, max(ax, bx, cx_p))
                miny, maxy = max(0, min(ay, by, cy_p)), min(IMG_SIZE - 1, max(ay, by, cy_p))
                denom = (by - cy_p) * (ax - cx_p) + (cx_p - bx) * (ay - cy_p)
                if denom == 0:
                    continue
                for py in range(miny, maxy + 1):
                    row_off = py * IMG_SIZE * 3
                    for px in range(minx, maxx + 1):
                        w1 = ((by - cy_p) * (px - cx_p) + (cx_p - bx) * (py - cy_p)) / denom
                        w2 = ((cy_p - ay) * (px - cx_p) + (ax - cx_p) * (py - cy_p)) / denom
                        w3 = 1.0 - w1 - w2
                        if w1 >= -0.01 and w2 >= -0.01 and w3 >= -0.01:
                            idx = row_off + px * 3
                            buf[idx], buf[idx + 1], buf[idx + 2] = rc, gc, bc

        for rd in c["roads"]:
            all_roads_by_layer.append(rd)

    # Pass 3: Roads sorted by layer (surface -> tunnels -> layer 1 bridges -> layer 2+ viaducts)
    order_key = lambda r: (0 if r["layer"] == 0 else (1 if r["layer"] < 0 else r["layer"] + 1))
    for rd in sorted(all_roads_by_layer, key=order_key):
        ly = rd["layer"]
        pts = rd["pointsXYZ"]
        if ly < 0:
            col = (0, 225, 255)      # Tunnels: bright cyan
            th = 2
        elif ly == 0:
            col = (90, 95, 104)      # Surface roads: clean asphalt grey
            th = 1 if rd["width"] < 11 else 2
        elif ly == 1:
            col = (255, 196, 45)     # Layer 1 bridges: bright gold
            th = 2
        else:
            col = (255, 78, 56)      # Layer 2+ upper viaducts (Jingang Upper / Jinbu): vivid coral-red
            th = 3

        for i in range(0, len(pts) - 3, 3):
            draw_line(pts[i], pts[i + 2], pts[i + 3], pts[i + 5], col[0], col[1], col[2], th)

    # Pass 4: Shoreline embankments
    for c in chunks:
        emb = c["embankmentSegs"]
        for i in range(0, len(emb), 4):
            draw_line(emb[i], emb[i + 1], emb[i + 2], emb[i + 3], 75, 130, 175, 1)

    # Pass 5: Landmarks
    for lm in manifest["landmarks"]:
        fill_rect(lm["x"] - 14, lm["z"] - 14, lm["x"] + 14, lm["z"] + 14, 255, 255, 255)
        fill_rect(lm["x"] - 9, lm["z"] - 9, lm["x"] + 9, lm["z"] + 9, 255, 215, 0)

    write_png(OUT_PNG, IMG_SIZE, IMG_SIZE, buf)
    print(f"[render_diagnostics] Wrote {OUT_PNG} ({os.path.getsize(OUT_PNG)/1024:.1f} KB)")

    # Also render a clean 1024x1024 dark tactical GTA minimap texture into Assets/Resources/HaiheMinimap.png
    render_tactical_minimap(manifest, chunks, all_roads_by_layer)


def render_tactical_minimap(manifest, chunks, all_roads):
    half = manifest["mapHalfExtent"]
    scale = MINIMAP_SIZE / (half * 2.0)

    def to_px(x, z):
        px = int((x + half) * scale)
        py = int((half - z) * scale)
        return px, py

    buf = bytearray(MINIMAP_SIZE * MINIMAP_SIZE * 3)
    for i in range(0, len(buf), 3):
        buf[i], buf[i + 1], buf[i + 2] = 22, 26, 32

    def fill_rect(x0, z0, x1, z1, r, g, b):
        px0, py1 = to_px(x0, z0)
        px1, py0 = to_px(x1, z1)
        if px0 > px1: px0, px1 = px1, px0
        if py0 > py1: py0, py1 = py1, py0
        px0, px1 = max(0, px0), min(MINIMAP_SIZE - 1, px1)
        py0, py1 = max(0, py0), min(MINIMAP_SIZE - 1, py1)
        for py in range(py0, py1 + 1):
            row_off = py * MINIMAP_SIZE * 3
            for px in range(px0, px1 + 1):
                idx = row_off + px * 3
                buf[idx], buf[idx + 1], buf[idx + 2] = r, g, b

    def draw_line(x0, z0, x1, z1, r, g, b, thickness=1):
        px0, py0 = to_px(x0, z0)
        px1, py1 = to_px(x1, z1)
        steps = max(abs(px1 - px0), abs(py1 - py0), 1)
        for s in range(steps + 1):
            px = px0 + (px1 - px0) * s // steps
            py = py0 + (py1 - py0) * s // steps
            for dy in range(-thickness + 1, thickness):
                yy = py + dy
                if not (0 <= yy < MINIMAP_SIZE): continue
                row_off = yy * MINIMAP_SIZE * 3
                for dx in range(-thickness + 1, thickness):
                    xx = px + dx
                    if 0 <= xx < MINIMAP_SIZE:
                        idx = row_off + xx * 3
                        buf[idx], buf[idx + 1], buf[idx + 2] = r, g, b

    for c in chunks:
        wr = c["waterRects"]
        for i in range(0, len(wr), 4):
            fill_rect(wr[i], wr[i + 1], wr[i + 2], wr[i + 3], 24, 92, 148)
    for c in chunks:
        gr = c["groundRects"]
        for i in range(0, len(gr), 4):
            fill_rect(gr[i], gr[i + 1], gr[i + 2], gr[i + 3], 34, 39, 46)

    for c in chunks:
        for b in c["buildings"]:
            v = b["vertsXZ"]
            tris = b["roofTris"]
            pts_px = [to_px(v[k], v[k + 1]) for k in range(0, len(v), 2)]
            for t in range(0, len(tris), 3):
                ax, ay = pts_px[tris[t]]
                bx, by = pts_px[tris[t + 1]]
                cx_p, cy_p = pts_px[tris[t + 2]]
                minx, maxx = max(0, min(ax, bx, cx_p)), min(MINIMAP_SIZE - 1, max(ax, bx, cx_p))
                miny, maxy = max(0, min(ay, by, cy_p)), min(MINIMAP_SIZE - 1, max(ay, by, cy_p))
                denom = (by - cy_p) * (ax - cx_p) + (cx_p - bx) * (ay - cy_p)
                if denom == 0: continue
                for py in range(miny, maxy + 1):
                    row_off = py * MINIMAP_SIZE * 3
                    for px in range(minx, maxx + 1):
                        w1 = ((by - cy_p) * (px - cx_p) + (cx_p - bx) * (py - cy_p)) / denom
                        w2 = ((cy_p - ay) * (px - cx_p) + (ax - cx_p) * (py - cy_p)) / denom
                        w3 = 1.0 - w1 - w2
                        if w1 >= -0.01 and w2 >= -0.01 and w3 >= -0.01:
                            idx = row_off + px * 3
                            buf[idx], buf[idx + 1], buf[idx + 2] = 56, 63, 74

    order_key = lambda r: (0 if r["layer"] < 0 else (1 if r["layer"] == 0 else r["layer"] + 1))
    for rd in sorted(all_roads, key=order_key):
        ly = rd["layer"]
        pts = rd["pointsXYZ"]
        if ly < 0:
            col, th = (48, 155, 185), 1
        elif ly == 0:
            major = rd["roadClass"] in ("trunk", "primary", "secondary")
            col = (145, 154, 168) if major else (105, 112, 124)
            th = 2 if major else 1
        elif ly == 1:
            col, th = (218, 188, 110), 2
        else:
            col, th = (238, 146, 86), 2

        for i in range(0, len(pts) - 3, 3):
            draw_line(pts[i], pts[i + 2], pts[i + 3], pts[i + 5], col[0], col[1], col[2], th)

    write_png(MINIMAP_PNG, MINIMAP_SIZE, MINIMAP_SIZE, buf)
    print(f"[render_diagnostics] Wrote tactical minimap {MINIMAP_PNG} ({os.path.getsize(MINIMAP_PNG)/1024:.1f} KB)")


if __name__ == "__main__":
    render()
