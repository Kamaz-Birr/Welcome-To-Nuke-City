"""Build a circuit's track and scenery data from OpenStreetMap.

    python tools/osm/build_track.py data/osm/lagos_island.json data/tracks/lagos_island/route.json data/tracks/lagos_island

Writes into the output folder:

  track.json    the racing line: centre every 2 m, width, height, kerbs,
                road names, bridge spans, and where lamps and palms stand
  scenery.json  buildings (footprint + height + colour), every other road
                and the rail lines (with heights, so flyovers fly), trees
  ground.png    a colour map of the ground: lagoon, parks, pitches, land use

All geometry is OpenStreetMap (ODbL). Coordinates are metres in Godot's
frame: x east, y up, z south, with the origin on the start/finish line.

How the numbers are chosen:
  width   lanes x 3.5 m plus shoulders; untagged roads get typical lane
          counts for their class (motorway 3, primary 2, slip road 1)
  height  bridges stand 6 m per OSM layer; ramps are graded at 4.5 % or
          less; bridges shorter than 60 m (culverts, canal crossings) stay flat
"""
import json
import math
import sys
import zlib
from collections import defaultdict

import numpy as np
from PIL import Image, ImageDraw

OSM_PATH, ROUTE_PATH, OUT_DIR = sys.argv[1:4]

R_EARTH = 6371008.8
LANE = 3.5
LAYER_HEIGHT = 6.0
GRADE = 0.045
MIN_BRIDGE = 60.0
STEP = 2.0

DEFAULT_LANES = {"motorway": 3, "trunk": 3, "primary": 2, "secondary": 2, "tertiary": 2,
                 "motorway_link": 1, "trunk_link": 1, "primary_link": 1, "secondary_link": 1,
                 "tertiary_link": 1, "unclassified": 2, "residential": 2, "living_street": 1, "service": 1}
SHOULDERS = {"motorway": 2.0, "trunk": 1.6, "primary": 1.0, "secondary": 0.8, "motorway_link": 1.5,
             "trunk_link": 1.2, "primary_link": 1.0}
SCENERY_ROADS = set(DEFAULT_LANES) | {"road"}
RAIL = {"rail", "subway", "light_rail", "narrow_gauge", "disused", "construction"}

osm = json.load(open(OSM_PATH, encoding="utf-8"))
route = json.load(open(ROUTE_PATH, encoding="utf-8"))
elements = osm["elements"]
ways = {e["id"]: e for e in elements if e["type"] == "way" and "geometry" in e}

LAT0, LON0 = route["points"][0][0], route["points"][0][1]
KX = math.radians(1) * R_EARTH * math.cos(math.radians(LAT0))
KY = math.radians(1) * R_EARTH


def en(lat, lon):
    """(east, north) metres from the start/finish line."""
    return np.array([(lon - LON0) * KX, (lat - LAT0) * KY])


def num(v, default=None):
    try:
        return float(str(v).split(";")[0].split()[0].replace(",", "."))
    except (ValueError, IndexError):
        return default


def road_width(tags):
    hw = tags.get("highway", "residential")
    w = num(tags.get("width"))
    if w and 2.0 < w < 40.0:
        return w
    lanes = num(tags.get("lanes"))
    oneway = tags.get("oneway") in ("yes", "-1", "true", "1") or hw == "motorway" or tags.get("junction") == "roundabout"
    if not lanes:
        lanes = DEFAULT_LANES.get(hw, 2)
    elif not oneway and lanes > 1:
        lanes = lanes   # two-way: lanes already counts both directions
    if not oneway and not num(tags.get("lanes")) and hw not in ("service", "living_street"):
        lanes = max(lanes, 2)
    if hw == "service":
        return 4.0
    return lanes * LANE + SHOULDERS.get(hw, 0.6)


def bridge_layer(tags, length):
    if tags.get("bridge") in (None, "no") or length < MIN_BRIDGE:
        return 0.0
    return max(1.0, num(tags.get("layer"), 1.0))


def way_length(e):
    pts = [en(g["lat"], g["lon"]) for g in e["geometry"]]
    return float(sum(np.hypot(*(b - a)) for a, b in zip(pts, pts[1:])))


WAY_LEN = {wid: way_length(e) for wid, e in ways.items()}

# ===================================================================== route
rp = np.array([en(p[0], p[1]) for p in route["points"]])
rway = [p[2] for p in route["points"]]
n0 = len(rp)


def catmull_rom_closed(pts, per_metre=1.0):
    """Centripetal Catmull-Rom through a closed polygon, sampled densely."""
    out, src = [], []
    n = len(pts)
    for i in range(n):
        p0, p1, p2, p3 = pts[i - 1], pts[i], pts[(i + 1) % n], pts[(i + 2) % n]

        def tj(ti, a, b):
            return ti + max(np.hypot(*(b - a)), 1e-6) ** 0.5
        t0 = 0.0; t1 = tj(t0, p0, p1); t2 = tj(t1, p1, p2); t3 = tj(t2, p2, p3)
        seg = np.hypot(*(p2 - p1))
        k = max(2, int(seg * per_metre))
        for t in np.linspace(t1, t2, k, endpoint=False):
            a1 = (t1 - t) / (t1 - t0) * p0 + (t - t0) / (t1 - t0) * p1
            a2 = (t2 - t) / (t2 - t1) * p1 + (t - t1) / (t2 - t1) * p2
            a3 = (t3 - t) / (t3 - t2) * p2 + (t - t2) / (t3 - t2) * p3
            b1 = (t2 - t) / (t2 - t0) * a1 + (t - t0) / (t2 - t0) * a2
            b2 = (t3 - t) / (t3 - t1) * a2 + (t - t1) / (t3 - t1) * a3
            out.append((t2 - t) / (t2 - t1) * b1 + (t - t1) / (t2 - t1) * b2)
            src.append(i + (t - t1) / (t2 - t1))
    return np.array(out), np.array(src)


def resample_closed(pts, src, step):
    seg = np.hypot(*(np.roll(pts, -1, 0) - pts).T)
    cum = np.concatenate([[0.0], np.cumsum(seg)])
    total = cum[-1]
    n = int(round(total / step))
    s = np.linspace(0.0, total, n, endpoint=False)
    i = np.searchsorted(cum, s, side="right") - 1
    f = (s - cum[i]) / np.maximum(seg[i], 1e-9)
    j = (i + 1) % len(pts)
    out = pts[i] + (pts[j] - pts[i]) * f[:, None]
    srcv = src[i] + (np.where(j == 0, src[i] + 1, src[j]) - src[i]) * f   # source polyline parameter
    return out, srcv, total


def smooth_closed(v, half_window, passes=1):
    v = np.asarray(v, float)
    k = 2 * half_window + 1
    for _ in range(passes):
        pad = np.concatenate([v[-half_window:], v, v[:half_window]])
        c = np.cumsum(np.concatenate([np.zeros((1,) + v.shape[1:]), pad]), axis=0)
        v = (c[k:] - c[:-k]) / k
    return v


dense, dsrc = catmull_rom_closed(rp, per_metre=2.0)
centre, src, raw_len = resample_closed(dense, dsrc, STEP)
centre = smooth_closed(centre, 6, passes=3)            # irons out the kinks where OSM ways meet (~25 m)
seg = np.hypot(*(np.roll(centre, -1, 0) - centre).T)
LENGTH = float(seg.sum())
N = len(centre)
s_of = np.concatenate([[0.0], np.cumsum(seg)])[:-1]
src_idx = np.floor(src).astype(int) % n0
print(f"route: OSM polyline {route['length_m'] / 1000:.3f} km -> smoothed centre {LENGTH / 1000:.3f} km, {N} samples")

# per-sample attributes from the OSM way each sample came from
w_raw = np.empty(N); lanes = np.empty(N); layer = np.zeros(N); names = []
for i in range(N):
    wid = rway[src_idx[i]]
    tags = ways[wid]["tags"] if wid in ways else {"highway": "primary", "lanes": "2", "name": "Ebute Ero link"}
    w_raw[i] = road_width(tags)
    lanes[i] = num(tags.get("lanes"), DEFAULT_LANES.get(tags.get("highway"), 2))
    layer[i] = bridge_layer(tags, WAY_LEN.get(wid, 0.0))
    names.append(tags.get("name") or {"motorway_link": "Ring Road slip road", "motorway": "Ring Road"}.get(tags.get("highway"), "Lagos Island"))
width = smooth_closed(w_raw, 10, passes=2)              # tapers over ~40 m

# heights: cones down from every bridge sample (graded ramps), then rounded
target = layer * LAYER_HEIGHT
d_ring = np.abs(s_of[:, None] - s_of[None, :])
d_ring = np.minimum(d_ring, LENGTH - d_ring)
bridge_i = np.nonzero(target > 0)[0]
height = np.zeros(N)
for chunk in np.array_split(bridge_i, max(1, len(bridge_i) // 400)):
    if len(chunk):
        height = np.maximum(height, (target[chunk][None, :] - GRADE * d_ring[:, chunk]).max(1))
height = np.maximum(height, 0.0)
height = smooth_closed(height, 12, passes=2)            # vertical curves ~50 m
del d_ring

# Godot frame: x east, z south
X = centre[:, 0]; Z = -centre[:, 1]; Y = height
tang = np.stack([np.roll(X, -1) - np.roll(X, 1), np.roll(Z, -1) - np.roll(Z, 1)], 1)
tang /= np.linalg.norm(tang, axis=1, keepdims=True)
right = np.stack([-tang[:, 1], tang[:, 0]], 1)         # (x, z) to the driver's right
heading = np.arctan2(tang[:, 0], tang[:, 1])
dpsi = np.angle(np.exp(1j * (np.roll(heading, -1) - heading)))
curv = smooth_closed(dpsi / STEP, 3)                    # 1/m, positive = turning left
radius = np.where(np.abs(curv) > 1e-6, 1.0 / np.maximum(np.abs(curv), 1e-6), 1e6)
print(f"tightest corner radius {radius.min():.0f} m at {s_of[radius.argmin()]:.0f} m; "
      f"width {width.min():.1f}-{width.max():.1f} m; highest point {Y.max():.1f} m; "
      f"steepest grade {np.abs(np.diff(Y) / STEP).max() * 100:.1f} %")

# kerbs on the inside of corners tighter than 150 m
kerb = np.zeros(N)
tight = radius < 150.0
kerb[tight] = np.where(curv[tight] > 0, -1.0, 1.0)      # -1 left side, +1 right side
kerb = np.round(smooth_closed(kerb, 5))                 # extend each kerb ~10 m either side

# sections (road names) and bridge spans
sections = []
for i, nm in enumerate(names):
    if not sections or sections[-1]["name"] != nm:
        sections.append({"from": round(s_of[i], 1), "name": nm})
spans = []
on = target > 0
for i in range(N):
    if on[i] and not on[i - 1]:
        spans.append([round(s_of[i], 1), None])
    if spans and spans[-1][1] is None and on[i] and not on[(i + 1) % N]:
        spans[-1][1] = round(s_of[i], 1)
spans = [s for s in spans if s[1] is not None]

# ===================================================================== scenery
# road network heights: graded cones out from every bridge, along the roads
nodes_xy = {}
adj = defaultdict(list)
node_target = defaultdict(float)
for wid, e in ways.items():
    t = e["tags"]
    if t.get("highway") not in SCENERY_ROADS and t.get("railway") not in RAIL:
        continue
    pts = [en(g["lat"], g["lon"]) for g in e["geometry"]]
    lay = bridge_layer(t, WAY_LEN[wid])
    for k, nid in enumerate(e["nodes"]):
        nodes_xy[nid] = pts[k]
        if lay and 0 < k < len(e["nodes"]) - 1:
            node_target[nid] = max(node_target[nid], lay * LAYER_HEIGHT)
        elif lay:
            node_target[nid] = max(node_target[nid], lay * LAYER_HEIGHT)
    for a, b in zip(e["nodes"], e["nodes"][1:]):
        d = float(np.hypot(*(nodes_xy[b] - nodes_xy[a])))
        adj[a].append((b, d)); adj[b].append((a, d))
import heapq
node_h = {}
heap = [(-h, nid) for nid, h in node_target.items()]
heapq.heapify(heap)
while heap:
    negh, nid = heapq.heappop(heap)
    h = -negh
    if nid in node_h:
        continue
    node_h[nid] = h
    for nb, d in adj[nid]:
        hn = h - GRADE * d
        if hn > 0.05 and nb not in node_h:
            heapq.heappush(heap, (-hn, nb))

# a grid over the racing line, to keep scenery off the circuit
CELL = 25.0
grid = defaultdict(list)
for i in range(N):
    grid[(int(X[i] // CELL), int(Z[i] // CELL))].append(i)


def near_track(x, z, margin):
    """Distance-to-centre test: True if (x, z) is within half width + margin."""
    cx, cz = int(x // CELL), int(z // CELL)
    for gx in (cx - 1, cx, cx + 1):
        for gz in (cz - 1, cz, cz + 1):
            for i in grid.get((gx, gz), ()):
                if (X[i] - x) ** 2 + (Z[i] - z) ** 2 < (width[i] * 0.5 + margin) ** 2:
                    return True
    return False


# Other roads and rail must not cut into the circuit. Where one would (a slip
# road merging, a parallel carriageway, a junction, a flyover too low over the
# track), its edge is pulled back to the circuit's barrier, or the piece is
# dropped where it lies on the circuit itself. Pillars that would stand on the
# circuit or pierce its deck are left out.
BARRIER_REACH = 0.25 + 0.45      # barrier gap + thickness, past the road edge (see track.gd)
HEADROOM = 4.8                   # a deck lower than this over the circuit is in the way
PILLAR_EVERY = 30.0
PILLAR_HALF = 0.65


def track_sample(x, z):
    """Nearest racing-line sample to (x, z): (index, distance)."""
    best_i, best_d = -1, 1e18
    cx, cz = int(x // CELL), int(z // CELL)
    for gx in (cx - 1, cx, cx + 1):
        for gz in (cz - 1, cz, cz + 1):
            for i in grid.get((gx, gz), ()):
                d = (X[i] - x) ** 2 + (Z[i] - z) ** 2
                if d < best_d:
                    best_i, best_d = i, d
    return best_i, math.sqrt(best_d)


def clashes(x, y, z, margin=0.0):
    """True if a point at height y over (x, z) is inside the circuit's road and
    barriers (plus margin) at a height that would get in its way."""
    i, d = track_sample(x, z)
    if i < 0 or d > width[i] * 0.5 + BARRIER_REACH + margin:
        return False
    return Y[i] - 1.5 < y < Y[i] + HEADROOM


route_ways = set(rway)
roads_out, rail_out, pillars_out = [], [], []
ROAD_KIND = {"motorway": 0, "trunk": 0, "primary": 1, "secondary": 1, "tertiary": 2, "service": 3}
trimmed = dropped_pts = skipped_pillars = 0
for wid, e in ways.items():
    t = e["tags"]
    hw, rw = t.get("highway"), t.get("railway")
    if hw not in SCENERY_ROADS and rw not in RAIL:
        continue
    pts = []
    for nid, g in zip(e["nodes"], e["geometry"]):
        p = en(g["lat"], g["lon"])
        pts.append((p[0], node_h.get(nid, 0.0), -p[1]))
    # densify so heights ramp smoothly between far-apart nodes
    dense_pts = [pts[0]]
    for a, b in zip(pts, pts[1:]):
        L = math.dist((a[0], a[2]), (b[0], b[2]))
        k = max(1, int(L // 15))
        for j in range(1, k + 1):
            f = j / k
            dense_pts.append(tuple(a[q] + (b[q] - a[q]) * f for q in range(3)))
    half = (road_width(t) if hw else (3.2 if rw != "disused" else 2.6)) * 0.5
    n = len(dense_pts)
    runs, cur = [], []
    for k, (x, y, z) in enumerate(dense_pts):
        a = dense_pts[max(k - 1, 0)]
        b = dense_pts[min(k + 1, n - 1)]
        tx, tz = b[0] - a[0], b[2] - a[2]
        tl = math.hypot(tx, tz) or 1.0
        sx, sz = -tz / tl, tx / tl                     # unit vector across the road
        if clashes(x, y, z) or (hw and wid in route_ways and track_sample(x, z)[1] < 2.0):
            dropped_pts += 1
            if cur:
                runs.append(cur); cur = []
            continue
        edges = []
        for sign in (-1.0, 1.0):
            reach = half
            if clashes(x + sx * sign * reach, y, z + sz * sign * reach):
                lo, hi = 0.0, reach                    # pull this edge back to the barrier
                for _ in range(8):
                    mid = (lo + hi) / 2
                    if clashes(x + sx * sign * mid, y, z + sz * sign * mid):
                        hi = mid
                    else:
                        lo = mid
                reach = lo
                trimmed += 1
            edges.append(reach)
        if edges[0] + edges[1] < 1.0:
            dropped_pts += 1
            if cur:
                runs.append(cur); cur = []
            continue
        cur.append((x, y, z, edges[0], edges[1]))
    if cur:
        runs.append(cur)
    for r in runs:
        if len(r) < 2:
            continue
        flat = [round(c, 2) for q in r for c in q]
        if hw:
            roads_out.append({"k": ROAD_KIND.get(hw.replace("_link", ""), 2), "p": flat})
        else:
            rail_out.append({"k": 9, "p": flat})
        # pillars under the raised parts, never on the circuit
        since = 0.0
        for a, b in zip(r, r[1:]):
            if min(a[1], b[1]) <= 1.2:
                continue
            since += math.dist((a[0], a[2]), (b[0], b[2]))
            if since > PILLAR_EVERY and a[1] > 3.0:
                since = 0.0
                top = a[1] - 1.0
                i, d = track_sample(a[0], a[2])
                if i >= 0 and d < width[i] * 0.5 + BARRIER_REACH + PILLAR_HALF + 0.3 and top > Y[i] - 1.3:
                    skipped_pillars += 1
                    continue
                pillars_out.append([round(a[0], 2), round(a[2], 2), round(top, 2)])
print(f"other roads kept clear of the circuit: {trimmed} edges pulled back, {dropped_pts} points dropped, "
      f"{skipped_pillars} pillars left out, {len(pillars_out)} pillars placed")

# buildings
PALETTE_LOW = 10    # colour indices 0..9 are everyday buildings, 10..13 towers
buildings_out = []
skipped = 0


def ring_area(pts):
    a = 0.0
    for (x1, y1), (x2, y2) in zip(pts, pts[1:] + pts[:1]):
        a += x1 * y2 - x2 * y1
    return a / 2.0


for e in elements:
    t = e.get("tags", {})
    if "building" not in t and "building:part" not in t:
        continue
    if e["type"] == "way" and "geometry" in e:
        rings = [e["geometry"]]
    elif e["type"] == "relation":
        rings = [m["geometry"] for m in e.get("members", []) if m.get("role") == "outer" and "geometry" in m]
    else:
        continue
    for g in rings:
        pts = [tuple(en(p["lat"], p["lon"])) for p in g]
        if len(pts) > 1 and pts[0] == pts[-1]:
            pts = pts[:-1]
        if len(pts) < 3:
            continue
        area = ring_area(pts)
        if abs(area) < 8.0:
            continue
        if area < 0:
            pts = pts[::-1]                 # counter-clockwise (east, north)
        if any(near_track(x, -y, 1.5) for x, y in pts) or near_track(sum(p[0] for p in pts) / len(pts), -sum(p[1] for p in pts) / len(pts), 1.5):
            skipped += 1
            continue
        h = num(t.get("height"))
        lv = num(t.get("building:levels"))
        rnd = (zlib.crc32(str(e["id"]).encode()) % 1000) / 1000.0
        kind = t.get("building", "yes")
        if not h:
            if lv:
                h = lv * 3.2 + 1.0
            elif kind in ("roof", "carport"):
                h = 4.0
            elif kind in ("construction",):
                h = 3.2 + rnd * 6.0
            elif kind in ("house", "detached", "hut", "shed", "garage"):
                h = 3.6 + rnd * 3.6
            else:
                big = abs(area) > 1500
                h = (4 + int(rnd * 5)) * 3.2 if big else (2 + int(rnd * 3.3)) * 3.2
        h = float(min(max(h, 3.0), 200.0))
        colour = (10 + int(rnd * 4)) if h > 36 else int(rnd * PALETTE_LOW)
        buildings_out.append({"h": round(h, 1), "c": colour,
                              "p": [round(c, 1) for x, y in pts for c in (x, -y)]})
print(f"scenery: {len(buildings_out)} buildings ({skipped} on the circuit dropped), "
      f"{len(roads_out)} road pieces, {len(rail_out)} rail lines")

# trees: palms scattered through parks and lawns
trees = []
rng = np.random.default_rng(234)
park_polys = []
for e in elements:
    t = e.get("tags", {})
    if t.get("leisure") in ("park", "garden") or t.get("landuse") in ("grass", "recreation_ground", "cemetery") \
            or t.get("natural") in ("wood", "scrub"):
        if e["type"] == "way" and "geometry" in e:
            park_polys.append([tuple(en(p["lat"], p["lon"])) for p in e["geometry"]])


def inside(pt, poly):
    x, y = pt; c = False
    for (x1, y1), (x2, y2) in zip(poly, poly[1:] + poly[:1]):
        if (y1 > y) != (y2 > y) and x < (x2 - x1) * (y - y1) / (y2 - y1 + 1e-12) + x1:
            c = not c
    return c


for poly in park_polys:
    a = abs(ring_area(poly))
    if a < 150:
        continue
    xs = [p[0] for p in poly]; ys = [p[1] for p in poly]
    want = min(int(a / 260.0), 400)
    tries = 0
    while want > 0 and tries < want * 6:
        tries += 1
        p = (rng.uniform(min(xs), max(xs)), rng.uniform(min(ys), max(ys)))
        if inside(p, poly) and not near_track(p[0], -p[1], 4.0):
            trees.append([round(p[0], 1), round(-p[1], 1), round(float(rng.uniform(0, 6.283)), 2), round(float(rng.uniform(0.8, 1.25)), 2)])
            want -= 1

# ===================================================================== ground map
bb = osm["nuke_city"]["bbox"]          # south west north east
sw = en(bb[0], bb[1]); ne = en(bb[2], bb[3])
GW = 4096
mpp = max(ne[0] - sw[0], ne[1] - sw[1]) / GW
GH = int(round((ne[1] - sw[1]) / mpp)); GW = int(round((ne[0] - sw[0]) / mpp))


def to_px(p):
    return ((p[0] - sw[0]) / mpp, (ne[1] - p[1]) / mpp)


LAND = (134, 125, 112)                 # dusty urban ground
COLOURS = {
    "water": (40, 70, 68), "grass": (92, 118, 64), "park": (84, 114, 58), "pitch": (78, 122, 56),
    "wood": (60, 88, 48), "wetland": (88, 98, 66), "sand": (196, 182, 146), "industrial": (138, 134, 128),
    "commercial": (152, 144, 134), "military": (112, 116, 90), "cemetery": (96, 110, 78), "parking": (88, 88, 90),
    "pier": (128, 120, 108), "rail": (112, 102, 90),
}
img = Image.new("RGBA", (GW, GH), LAND + (255,))
dr = ImageDraw.Draw(img)


def assemble(member_geoms):
    """Join multipolygon member ways into closed rings."""
    segs = [[(round(p["lat"], 7), round(p["lon"], 7)) for p in g] for g in member_geoms if len(g) > 1]
    rings = []
    while segs:
        ring = segs.pop()
        changed = True
        while ring[0] != ring[-1] and changed:
            changed = False
            for k, sgm in enumerate(segs):
                if sgm[0] == ring[-1]:
                    ring += sgm[1:]
                elif sgm[-1] == ring[-1]:
                    ring += sgm[::-1][1:]
                elif sgm[-1] == ring[0]:
                    ring = sgm[:-1] + ring
                elif sgm[0] == ring[0]:
                    ring = sgm[::-1][:-1] + ring
                else:
                    continue
                segs.pop(k); changed = True
                break
        rings.append(ring)
    return rings


def poly_px(ring):
    return [to_px(en(lat, lon)) for lat, lon in ring]


water_rel = [e for e in elements if e["type"] == "relation" and e.get("tags", {}).get("natural") == "water"]
for e in water_rel:
    outers = assemble([m["geometry"] for m in e["members"] if m.get("role") == "outer" and "geometry" in m])
    for r in outers:
        if len(r) > 2:
            dr.polygon(poly_px(r), fill=COLOURS["water"] + (0,))
for e in water_rel:
    inners = assemble([m["geometry"] for m in e["members"] if m.get("role") == "inner" and "geometry" in m])
    for r in inners:
        if len(r) > 2:
            dr.polygon(poly_px(r), fill=LAND + (255,))


def draw_way(e, colour, alpha=255):
    pts = [to_px(en(p["lat"], p["lon"])) for p in e["geometry"]]
    if len(pts) > 2 and e["geometry"][0] == e["geometry"][-1]:
        dr.polygon(pts, fill=colour + (alpha,))


order = []
for e in elements:
    if e["type"] != "way" or "geometry" not in e:
        continue
    t = e.get("tags", {})
    lu, le, na, mm = t.get("landuse"), t.get("leisure"), t.get("natural"), t.get("man_made")
    if na == "water" or t.get("water") or t.get("waterway") in ("riverbank", "dock", "canal") and t.get("area") != "no":
        order.append((1, e, COLOURS["water"], 0))
    elif lu in ("industrial", "railway", "port", "brownfield", "construction"):
        order.append((2, e, COLOURS["industrial"] if lu != "railway" else COLOURS["rail"], 255))
    elif lu in ("commercial", "retail"):
        order.append((2, e, COLOURS["commercial"], 255))
    elif lu == "military":
        order.append((2, e, COLOURS["military"], 255))
    elif lu == "cemetery":
        order.append((3, e, COLOURS["cemetery"], 255))
    elif lu in ("grass", "recreation_ground") or le in ("park", "garden", "golf_course"):
        order.append((3, e, COLOURS["park"] if le else COLOURS["grass"], 255))
    elif na in ("wood", "scrub", "grassland"):
        order.append((3, e, COLOURS["wood"] if na != "grassland" else COLOURS["grass"], 255))
    elif na == "wetland":
        order.append((3, e, COLOURS["wetland"], 255))
    elif na in ("sand", "beach"):
        order.append((3, e, COLOURS["sand"], 255))
    elif le in ("pitch", "stadium", "track", "sports_centre"):
        order.append((4, e, COLOURS["pitch"], 255))
    elif t.get("amenity") == "parking":
        order.append((4, e, COLOURS["parking"], 255))
    elif mm in ("pier", "breakwater"):
        order.append((5, e, COLOURS["pier"], 255))
for _, e, col, alpha in sorted(order, key=lambda o: o[0]):
    draw_way(e, col, alpha)
    if e["tags"].get("man_made") in ("pier", "breakwater") and e["geometry"][0] != e["geometry"][-1]:
        dr.line([to_px(en(p["lat"], p["lon"])) for p in e["geometry"]], fill=COLOURS["pier"] + (255,), width=max(2, int(4 / mpp)))
img.save(f"{OUT_DIR}/ground.png", optimize=True)
print(f"ground map {GW}x{GH} at {mpp:.2f} m/px")

# ===================================================================== lamps and palms along the circuit
lamps, palms = [], []
for i in range(0, N, int(42 / STEP)):
    # lamps on the driver's left (the median on the dual carriageways)
    off = width[i] * 0.5 + 0.9
    lamps.append([round(X[i] - right[i, 0] * off, 2), round(Y[i], 2), round(Z[i] - right[i, 1] * off, 2), round(float(heading[i]), 3)])
for i in range(0, N, int(26 / STEP)):
    if Y[i] > 0.5:
        continue                       # nothing grows on a flyover
    off = width[i] * 0.5 + 3.2
    px_, pz_ = X[i] + right[i, 0] * off, Z[i] + right[i, 1] * off
    if near_track(px_, pz_, 2.5):
        continue
    gx, gy = to_px((px_, -pz_))
    if 0 <= gx < GW and 0 <= gy < GH and img.getpixel((int(gx), int(gy)))[3] == 0:
        continue                       # in the water
    palms.append([round(px_, 2), 0.0, round(pz_, 2), round(float(rng.uniform(0, 6.283)), 2), round(float(rng.uniform(0.85, 1.2)), 2)])

# keep palms off buildings and other roads (coarse check against road pieces)
road_grid = defaultdict(list)
for r in roads_out:
    p = r["p"]
    for j in range(0, len(p), 5):
        road_grid[(int(p[j] // CELL), int(p[j + 2] // CELL))].append((p[j], p[j + 2], 2.0 * max(p[j + 3], p[j + 4])))


def on_road(x, z):
    cx, cz = int(x // CELL), int(z // CELL)
    for gx in (cx - 1, cx, cx + 1):
        for gz in (cz - 1, cz, cz + 1):
            for rx, rz, w in road_grid.get((gx, gz), ()):
                if (rx - x) ** 2 + (rz - z) ** 2 < (w * 0.5 + 1.5) ** 2:
                    return True
    return False


palms = [p for p in palms if not on_road(p[0], p[2])]
trees = [t for t in trees if not on_road(t[0], t[1])]

# ===================================================================== write
def r2(a, d=2):
    return [round(float(v), d) for v in a]


track = {
    "name": route["name"],
    "attribution": "Map data (c) OpenStreetMap contributors, ODbL",
    "origin": {"lat": LAT0, "lon": LON0},
    "direction": route["direction"],
    "length": round(LENGTH, 1),
    "osm_length": route["length_m"],
    "step": STEP,
    "x": r2(X), "y": r2(Y), "z": r2(Z),
    "width": r2(width),
    "lanes": [int(v) for v in lanes],
    "kerb": [int(v) for v in kerb],
    "sections": sections,
    "bridges": spans,
    "lamps": lamps,
    "palms": palms,
    "ground": {"image": "ground.png", "min_x": round(float(sw[0]), 1), "max_x": round(float(ne[0]), 1),
               "min_z": round(float(-ne[1]), 1), "max_z": round(float(-sw[1]), 1)},
}
json.dump(track, open(f"{OUT_DIR}/track.json", "w"), separators=(",", ":"))
json.dump({"attribution": track["attribution"], "buildings": buildings_out, "roads": roads_out, "rail": rail_out,
           "pillars": pillars_out, "trees": trees}, open(f"{OUT_DIR}/scenery.json", "w"), separators=(",", ":"))
import os
for f in ("track.json", "scenery.json", "ground.png"):
    print(f"  {f}: {os.path.getsize(f'{OUT_DIR}/{f}') / 1e6:.2f} MB")
print(f"{len(lamps)} lamps, {len(palms)} roadside palms, {len(trees)} park trees; "
      f"{len(sections)} named sections, {len(spans)} bridge spans")
