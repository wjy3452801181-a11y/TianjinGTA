#!/usr/bin/env python3
"""
Fetch and cache raw OpenStreetMap vector data for Tianjin's Haihe Nine-Bridges core
(Yongle Bridge / Tianjin Eye -> Chifeng Bridge / Tianjin Station / Jinwan Plaza + Heping Core).
"""
import gzip
import json
import os
import sys
import urllib.parse
import urllib.request

# Generous fetch bbox (~4.4km x 4.5km) covering all 9 Haihe bridges, Sanchahekou,
# Tianjin Eye, Guwenhuajie, Italian Style Town, Tianjin Station, Jinwan Plaza,
# Binjiangdao, Heping Road, Old Town (Laochengxiang), and northern Wudadao edge.
BBOX = (39.1180, 117.1680, 39.1580, 117.2200)  # (south, west, north, east)

OVERPASS_ENDPOINTS = [
    "https://overpass-api.de/api/interpreter",
    "https://overpass.private.coffee/api/interpreter",
    "https://maps.mail.ru/osm/tools/overpass/api/interpreter",
]

HERE = os.path.dirname(os.path.abspath(__file__))
CACHE_DIR = os.path.join(HERE, "cache")
OUT_PATH = os.path.join(CACHE_DIR, "tianjin_haihe_raw.osm.json")


def build_query(bbox):
    s, w, n, e = bbox
    b = f"({s},{w},{n},{e})"
    return f"""
[out:json][timeout:90];
(
  way["highway"]{b};
  way["building"]{b};
  relation["building"]{b};
  way["building:part"]{b};
  way["waterway"]{b};
  way["natural"="water"]{b};
  relation["natural"="water"]{b};
  relation["waterway"]{b};
  way["man_made"="bridge"]{b};
  relation["man_made"="bridge"]{b};
  node["tourism"]{b};
  way["tourism"]{b};
  node["historic"]{b};
  way["historic"]{b};
  way["leisure"="park"]{b};
  way["place"="square"]{b};
);
(._;>;);
out body;
""".strip()


def fetch():
    os.makedirs(CACHE_DIR, exist_ok=True)
    if os.path.exists(OUT_PATH) and os.path.getsize(OUT_PATH) > 100_000:
        print(f"[fetch_osm] Cached OSM data already exists: {OUT_PATH} ({os.path.getsize(OUT_PATH) / (1024*1024):.2f} MB)")
        return 0

    query = build_query(BBOX)
    body = urllib.parse.urlencode({"data": query}).encode("utf-8")

    last_err = None
    for url in OVERPASS_ENDPOINTS:
        print(f"[fetch_osm] Querying {url} for bbox {BBOX} ...")
        req = urllib.request.Request(
            url,
            data=body,
            headers={
                "User-Agent": "TianjinGTA-OSMPipeline/0.1",
                "Accept-Encoding": "gzip",
            },
        )
        try:
            with urllib.request.urlopen(req, timeout=95) as resp:
                raw = resp.read()
                if resp.headers.get("Content-Encoding") == "gzip" or raw[:2] == b"\x1f\x8b":
                    raw = gzip.decompress(raw)
            parsed = json.loads(raw.decode("utf-8"))
            elements = parsed.get("elements", [])
            if len(elements) < 500:
                raise RuntimeError(f"Unexpectedly few OSM elements ({len(elements)})")
            with open(OUT_PATH, "wb") as f:
                f.write(raw)
            print(f"[fetch_osm] Saved {len(elements)} OSM elements ({len(raw)/(1024*1024):.2f} MB) -> {OUT_PATH}")
            return 0
        except Exception as exc:
            print(f"[fetch_osm] Endpoint failed ({url}): {exc}", file=sys.stderr)
            last_err = exc

    print(f"[fetch_osm] All Overpass endpoints failed: {last_err}", file=sys.stderr)
    return 1


if __name__ == "__main__":
    raise SystemExit(fetch())
