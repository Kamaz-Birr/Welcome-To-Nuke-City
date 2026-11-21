"""Download the OpenStreetMap data a track is built from.

    python tools/osm/fetch_osm.py data/osm/lagos_island.json --bbox 6.425 3.365 6.478 3.425

The bbox is south west north east, in degrees. Everything comes from
OpenStreetMap through the Overpass API: roads, buildings, water and
coastline, parks, trees, and named landmarks. The data is ODbL: credit
"(c) OpenStreetMap contributors" wherever the game shows it.

The raw file sits in data/osm/, outside Unity's Assets folder;
tools/osm/build_track.py turns it into the track files the game loads.
"""
import argparse
import json
import sys
import time
import urllib.parse
import urllib.request

ENDPOINTS = [
    "https://overpass-api.de/api/interpreter",
    "https://overpass.kumi.systems/api/interpreter",
    "https://maps.mail.ru/osm/tools/overpass/api/interpreter",
    "https://overpass.private.coffee/api/interpreter",
]
USER_AGENT = "nuke-city-track-builder/0.1 (game track generator)"

QUERY = """
[out:json][timeout:240];
(
  way["highway"]({bbox});
  way["building"]({bbox});
  relation["building"]({bbox});
  way["building:part"]({bbox});
  way["natural"]({bbox});
  relation["natural"]({bbox});
  way["water"]({bbox});
  way["waterway"]({bbox});
  way["landuse"]({bbox});
  relation["landuse"]({bbox});
  way["leisure"]({bbox});
  relation["leisure"]({bbox});
  way["place"~"island|islet"]({bbox});
  relation["place"~"island|islet"]({bbox});
  way["railway"]({bbox});
  way["man_made"]({bbox});
  way["amenity"="parking"]({bbox});
  node["natural"="tree"]({bbox});
  node["highway"~"traffic_signals|street_lamp|bus_stop"]({bbox});
  nwr["name"]["tourism"]({bbox});
  nwr["name"]["historic"]({bbox});
  nwr["name"]["amenity"~"hospital|marketplace|bus_station|ferry_terminal|place_of_worship|townhall"]({bbox});
  nwr["name"]["leisure"]({bbox});
);
out body geom qt;
"""


def fetch(bbox: str) -> dict:
    body = urllib.parse.urlencode({"data": QUERY.format(bbox=bbox)}).encode()
    last_error = None
    for url in ENDPOINTS:
        for attempt in range(2):
            try:
                print(f"asking {url} ...", file=sys.stderr)
                req = urllib.request.Request(url, data=body, headers={"User-Agent": USER_AGENT})
                with urllib.request.urlopen(req, timeout=300) as resp:
                    data = json.load(resp)
                if data.get("remark", "").startswith("runtime error"):
                    raise RuntimeError(data["remark"])
                return data
            except Exception as e:  # try the next mirror
                last_error = e
                print(f"  failed: {e}", file=sys.stderr)
                time.sleep(3)
    raise SystemExit(f"every Overpass endpoint failed; last error: {last_error}")


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("out")
    ap.add_argument("--bbox", nargs=4, type=float, required=True, metavar=("S", "W", "N", "E"))
    args = ap.parse_args()
    bbox = ",".join(str(v) for v in args.bbox)
    data = fetch(bbox)
    data["nuke_city"] = {"bbox": args.bbox, "fetched": time.strftime("%Y-%m-%dT%H:%M:%SZ", time.gmtime()),
                         "attribution": "(c) OpenStreetMap contributors, ODbL"}
    with open(args.out, "w", encoding="utf-8") as f:
        json.dump(data, f, separators=(",", ":"))
    kinds = {}
    for el in data["elements"]:
        tags = el.get("tags", {})
        key = next((k for k in ("highway", "building", "natural", "landuse", "leisure", "waterway", "railway", "place") if k in tags), "other")
        kinds[f'{el["type"]}:{key}'] = kinds.get(f'{el["type"]}:{key}', 0) + 1
    print(f"{len(data['elements'])} elements written to {args.out}")
    for k in sorted(kinds, key=kinds.get, reverse=True):
        print(f"  {kinds[k]:6d}  {k}")


if __name__ == "__main__":
    main()
