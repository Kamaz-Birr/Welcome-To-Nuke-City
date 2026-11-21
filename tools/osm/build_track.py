"""Build a circuit, the roads around it and the city from OpenStreetMap.

    python tools/osm/build_track.py data/osm/lagos_island.json Assets/Tracks/LagosIsland

Reads, from the track folder:
  network.json  the roads the user painted (tools/osm/trace_network.py)
  route.json    the circuit through them (tools/osm/road_network.py)

Writes into it:
  track.json    the racing line: centre every 2 m, width, height, kerbs, road
                names, bridge spans, which sides have a barrier, arrow boards
  roads.json    every other painted road (drivable, with its own barriers) and
                the barricades: breakable ones across each road that leaves the
                circuit, fixed ones where the paint stops
  scenery.json  buildings, the rail line, pillars and trees: only what OSM maps
  ground.png    a colour map of the ground: lagoon, parks, pitches, land use

Only painted roads exist in the game. All geometry is OpenStreetMap (ODbL).
Coordinates are metres: x east, y up, z south, with the origin on the
start/finish line. (That is the Godot version's frame. Unity's z runs north,
so the game turns every z round as it reads the files; see Track.FromData.)

How the numbers are chosen:
  width   lanes x 3.5 m plus shoulders; untagged roads get typical lane
          counts for their class (motorway 3, primary 2, slip road 1)
  height  bridges stand 6 m per OSM layer; ramps are graded at 4.5 % or
          less along every road; bridges shorter than 60 m stay flat
"""
import json
import math
import os
import sys
import zlib
from collections import defaultdict

import numpy as np
from PIL import Image, ImageDraw

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from road_network import Network, bridge_layer, num  # noqa: E402

OSM_PATH, OUT_DIR = sys.argv[1:3]

LANE = 3.5
STEP = 2.0
WALL_GAP = 0.25                 # barrier face this far outside the road edge (track.gd)
WALL_THICK = 0.45
REACH = WALL_GAP + WALL_THICK   # road surface past the edge, under the barrier
SAME_LEVEL = 2.5                # roads closer than this in height meet; further apart, one passes over
BRANCH_STEP = 3.0

DEFAULT_LANES = {"motorway": 3, "trunk": 3, "primary": 2, "secondary": 2, "tertiary": 2,
                 "motorway_link": 1, "trunk_link": 1, "primary_link": 1, "secondary_link": 1,
                 "tertiary_link": 1, "unclassified": 2, "residential": 2, "living_street": 1, "service": 1}
SHOULDERS = {"motorway": 2.0, "trunk": 1.6, "primary": 1.0, "secondary": 0.8, "motorway_link": 1.5,
             "trunk_link": 1.2, "primary_link": 1.0}
RAIL = {"rail", "subway", "light_rail", "narrow_gauge", "disused", "construction"}
RANK = {"motorway": 0, "trunk": 0, "primary": 1, "secondary": 1, "tertiary": 2}

osm = json.load(open(OSM_PATH, encoding="utf-8"))
route = json.load(open(f"{OUT_DIR}/route.json", encoding="utf-8"))
painted = json.load(open(f"{OUT_DIR}/network.json", encoding="utf-8"))
elements = osm["elements"]
ways = {e["id"]: e for e in elements if e["type"] == "way" and "geometry" in e}

LAT0, LON0 = route["points"][0][0], route["points"][0][1]
net = Network(osm, painted, LAT0, LON0)


def en(lat, lon):
    """(east, north) metres from the start/finish line."""
    return net.en(lat, lon)


def road_width(tags):
    hw = tags.get("highway", "residential")
    w = num(tags.get("width"))
    if w and 2.0 < w < 40.0:
        return w
    lanes = num(tags.get("lanes"))
    oneway = tags.get("oneway") in ("yes", "-1", "true", "1") or hw == "motorway" or tags.get("junction") == "roundabout"
    if not lanes:
        lanes = DEFAULT_LANES.get(hw, 2)
        if not oneway and hw not in ("service", "living_street"):
            lanes = max(lanes, 2)
    if hw == "service":
        return 4.0
    return lanes * LANE + SHOULDERS.get(hw, 0.6)


def lane_count(tags):
    return int(num(tags.get("lanes"), DEFAULT_LANES.get(tags.get("highway"), 2)) or 1)


def way_length(e):
    pts = [en(g["lat"], g["lon"]) for g in e["geometry"]]
    return float(sum(np.hypot(*(b - a)) for a, b in zip(pts, pts[1:])))


WAY_LEN = {wid: way_length(e) for wid, e in ways.items()}

# ===================================================================== the circuit
rp = np.array([en(p[0], p[1]) for p in route["points"]])
rway = [p[2] for p in route["points"]]
rh = np.array([p[3] for p in route["points"]])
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


def bend_radius(c, reach=4):
    """Radius of the circle through each point and the points reach samples either side."""
    a, b, d = np.roll(c, reach, 0), c, np.roll(c, -reach, 0)
    ab, bd, ad = b - a, d - b, d - a
    cross = np.abs(ab[:, 0] * bd[:, 1] - ab[:, 1] * bd[:, 0])
    return np.linalg.norm(ab, axis=1) * np.linalg.norm(bd, axis=1) * np.linalg.norm(ad, axis=1) / np.maximum(2 * cross, 1e-9)


# Where a route turns through a junction or round a small roundabout, the OSM
# lines meet at a point and the smoothed line can still bend tighter than a
# car can follow between barriers. Ease those bends out to MIN_RADIUS: the
# line moves a few metres across the junction, which is open road anyway.
MIN_RADIUS = 12.0
eased = 0
for _ in range(60):
    tight = bend_radius(centre) < MIN_RADIUS
    if not tight.any():
        break
    eased += 1
    zone = smooth_closed(tight.astype(float), 10) > 0
    centre = np.where(zone[:, None], smooth_closed(centre, 3), centre)
if eased:
    print(f"eased {eased} passes of bends tighter than {MIN_RADIUS:.0f} m; tightest now {bend_radius(centre).min():.1f} m")
# Smoothing cuts the corners, so the samples bunch up there: space them evenly again.
seg = np.hypot(*(np.roll(centre, -1, 0) - centre).T)
cum = np.concatenate([[0.0], np.cumsum(seg)])
n_even = int(round(cum[-1] / STEP))
s_even = np.linspace(0.0, cum[-1], n_even, endpoint=False)
k_ = np.searchsorted(cum, s_even, side="right") - 1
f_ = (s_even - cum[k_]) / np.maximum(seg[k_], 1e-9)
nxt = (k_ + 1) % len(centre)
centre = centre[k_] + (centre[nxt] - centre[k_]) * f_[:, None]
src_next = np.where(nxt == 0, src[0] + n0, src[nxt])
src = src[k_] + (src_next - src[k_]) * f_
seg = np.hypot(*(np.roll(centre, -1, 0) - centre).T)
LENGTH = float(seg.sum())
N = len(centre)
s_of = np.concatenate([[0.0], np.cumsum(seg)])[:-1]
src_idx = np.floor(src).astype(int) % n0
src_f = src - np.floor(src)
print(f"circuit: OSM polyline {route['length_m'] / 1000:.3f} km -> smoothed centre {LENGTH / 1000:.3f} km, {N} samples")

w_raw = np.empty(N); lanes = np.empty(N); on_bridge = np.zeros(N, bool); names = []
for i in range(N):
    wid = rway[src_idx[i]]
    tags = ways[wid]["tags"]
    w_raw[i] = road_width(tags)
    lanes[i] = lane_count(tags)
    on_bridge[i] = bridge_layer(tags, WAY_LEN.get(wid, 0.0)) > 0
    names.append(tags.get("name") or {"motorway_link": "Ring Road slip road", "motorway": "Ring Road",
                                      "trunk_link": "slip road", "primary_link": "slip road"}.get(tags.get("highway"), "Lagos Island"))
width = smooth_closed(w_raw, 10, passes=2)              # tapers over ~40 m
height = rh[src_idx] * (1 - src_f) + rh[(src_idx + 1) % n0] * src_f
height = np.maximum(smooth_closed(height, 12, passes=2), 0.0)   # vertical curves ~50 m

X = centre[:, 0]; Z = -centre[:, 1]; Y = height
tang = np.stack([np.roll(X, -1) - np.roll(X, 1), np.roll(Z, -1) - np.roll(Z, 1)], 1)
tang /= np.linalg.norm(tang, axis=1, keepdims=True)
right = np.stack([-tang[:, 1], tang[:, 0]], 1)         # (x, z) to the driver's right
heading = np.arctan2(tang[:, 0], tang[:, 1])
dpsi = np.angle(np.exp(1j * (np.roll(heading, -1) - heading)))
curv = smooth_closed(dpsi / STEP, 3)                    # 1/m, positive = turning left
radius = np.where(np.abs(curv) > 1e-6, 1.0 / np.maximum(np.abs(curv), 1e-6), 1e6)
# A tight corner is a junction or a roundabout, wider on the ground than one
# lane of its OSM line: give the car room to turn there (as street circuits do).
need = np.interp(radius, [12.0, 20.0, 35.0], [9.0, 8.0, 0.0])
k = 10
need = np.max(np.stack([np.roll(need, j) for j in range(-k, k + 1)]), axis=0)
widened = float(np.sum(smooth_closed(need, 6, 2) > width) * STEP)
width = np.maximum(width, smooth_closed(need, 6, passes=2))
print(f"widened {widened:.0f} m of road at tight corners; tightest corner radius {radius.min():.0f} m at {s_of[radius.argmin()]:.0f} m; "
      f"width {width.min():.1f}-{width.max():.1f} m; highest point {Y.max():.1f} m; "
      f"steepest grade {np.abs(np.diff(Y) / STEP).max() * 100:.1f} %")

kerb = np.zeros(N)
tight = radius < 150.0
kerb[tight] = np.where(curv[tight] > 0, -1.0, 1.0)      # -1 left side, +1 right side
kerb = np.round(smooth_closed(kerb, 5))

sections = []
for i, nm in enumerate(names):
    if not sections or sections[-1]["name"] != nm:
        sections.append({"from": round(s_of[i], 1), "name": nm})
# A bridge across the start/finish line is two spans, one ending the lap and
# one starting it (it used to be dropped, and built as solid wall to the ground).
spans = []
for i in range(N):
    if on_bridge[i] and (i == 0 or not on_bridge[i - 1]):
        spans.append([round(s_of[i], 1), None])
    if on_bridge[i] and (i == N - 1 or not on_bridge[i + 1]):
        spans[-1][1] = round(s_of[i], 1)

CELL = 25.0
LEVEL_NEAR = 8.0    # m: how much further than the nearest circuit sample one at the asked height may be...
CROSS_GAP = 4.0     # m: ...when the nearest is this far above or below it (a deck crossing over)
c_grid = defaultdict(list)
for i in range(N):
    c_grid[(int(X[i] // CELL), int(Z[i] // CELL))].append(i)


def track_sample(x, z, y=None):
    """Nearest racing-line sample to (x, z): (index, distance). Given a height
    y, the nearest at that level (within SAME_LEVEL of it) if there is one:
    where the circuit crosses over itself (the Ring Road flyover over Third
    Axial Road), the nearest of all can be the deck overhead while the
    circuit at this height runs right here. Only there: the nearest is a deck
    (CROSS_GAP or more above or below), and the circuit at this height is
    nearly as close (LEVEL_NEAR). Beside a ramp the nearest is only a little
    off this height, and the circuit at it is further along: not here."""
    best_i, best_d = -1, 1e18
    level_i, level_d = -1, 1e18
    cx, cz = int(x // CELL), int(z // CELL)
    for gx in (cx - 1, cx, cx + 1):
        for gz in (cz - 1, cz, cz + 1):
            for i in c_grid.get((gx, gz), ()):
                d = (X[i] - x) ** 2 + (Z[i] - z) ** 2
                if d < best_d:
                    best_i, best_d = i, d
                if y is not None and d < level_d and abs(Y[i] - y) < SAME_LEVEL:
                    level_i, level_d = i, d
    best_d, level_d = math.sqrt(best_d), math.sqrt(level_d)
    if level_i >= 0 and abs(Y[best_i] - y) >= CROSS_GAP and level_d < best_d + LEVEL_NEAR:
        return level_i, level_d
    return best_i, best_d


def circuit_y(x, z, i=None, y=None):
    """Height of the circuit's centre line beside (x, z), between the two
    samples either side of it rather than at the nearest one: on a ramp the
    nearest can be a few centimetres off, which is enough to put another road
    through the circuit's surface. Given y, the circuit at that level."""
    if i is None:
        i, _ = track_sample(x, z, y)
    best_y, best_d = Y[i], 1e18
    for j in ((i - 1) % N, (i + 1) % N):
        ax, az, bx, bz = X[i], Z[i], X[j], Z[j]
        L2 = (bx - ax) ** 2 + (bz - az) ** 2
        f = min(max(((x - ax) * (bx - ax) + (z - az) * (bz - az)) / max(L2, 1e-9), 0.0), 1.0)
        px, pz = ax + (bx - ax) * f, az + (bz - az) * f
        d = (x - px) ** 2 + (z - pz) ** 2
        if d < best_d:
            best_d, best_y = d, Y[i] + (Y[j] - Y[i]) * f
    return float(best_y)


def on_circuit(x, y, z, extra=REACH + 0.3):
    """Inside the circuit's road and barriers, at a height where it would meet it."""
    i, d = track_sample(x, z, y)
    return i >= 0 and d < width[i] * 0.5 + extra and abs(y - Y[i]) < SAME_LEVEL


c_arr = {k: np.array(v) for k, v in c_grid.items()}


def circuit_at(x, y, z, extra=REACH + 0.3):
    """Any of the circuit within SAME_LEVEL of height y covers (x, z): stricter
    than on_circuit, which asks about the circuit a road here would meet. A
    barricade's row keeps off this; beside a ramp the circuit can run a metre
    or two above or below the row, and pieces there would float over its road."""
    cx, cz = int(x // CELL), int(z // CELL)
    for gx in (cx - 1, cx, cx + 1):
        for gz in (cz - 1, cz, cz + 1):
            j = c_arr.get((gx, gz))
            if j is not None and np.any((np.abs(y - Y[j]) < SAME_LEVEL)
                                        & (np.hypot(X[j] - x, Z[j] - z) < width[j] * 0.5 + extra)):
                return True
    return False


# ===================================================================== the other painted roads
circuit_edges = {e for e, _ in route["edges"]}
deg = defaultdict(int)
for e in net.edges:
    deg[e["a"]] += 1
    deg[e["b"]] += 1


def densify(e):
    """Edge e as points every BRANCH_STEP m: (x, z), height, half width, lanes, way."""
    pts, h, wids = e["pts"], e["h"], e["way_of_pt"]
    P, Hh, Wd, Ln, Wy = [], [], [], [], []
    for k in range(len(pts) - 1):
        a, b = pts[k], pts[k + 1]
        L = float(np.hypot(*(b - a)))
        n = max(1, int(math.ceil(L / BRANCH_STEP)))
        tags = ways[wids[k + 1]]["tags"]
        for j in range(n):
            f = j / n
            q = a + (b - a) * f
            P.append((q[0], -q[1]))
            Hh.append(h[k] + (h[k + 1] - h[k]) * f)
            Wd.append(road_width(tags) * 0.5)
            Ln.append(lane_count(tags))
            Wy.append(wids[k + 1])
    q = pts[-1]
    P.append((q[0], -q[1])); Hh.append(h[-1]); Wd.append(Wd[-1]); Ln.append(Ln[-1]); Wy.append(Wy[-1])
    return np.array(P), np.array(Hh), np.array(Wd), np.array(Ln), Wy


branches = []
for idx, e in enumerate(net.edges):
    if idx in circuit_edges:
        continue
    P, Hh, Wd, Ln, Wy = densify(e)
    if len(P) < 2:
        continue
    # meet the circuit level: blend the height to the circuit's where they join
    for k in range(len(P)):
        i, d = track_sample(P[k, 0], P[k, 1], Hh[k])
        if i < 0 or abs(Hh[k] - Y[i]) > SAME_LEVEL:
            continue
        w = float(np.clip(1.0 - (d - width[i] * 0.5) / 25.0, 0.0, 1.0))
        Hh[k] = Hh[k] * (1 - w) + circuit_y(P[k, 0], P[k, 1], i) * w
    tags = ways[Wy[len(Wy) // 2]]["tags"]
    branches.append(dict(edge=idx, P=P, H=Hh, half=Wd, lanes=Ln, ways=Wy,
                         name=tags.get("name") or tags["highway"].replace("_", " "),
                         rank=RANK.get(tags["highway"].replace("_link", ""), 3),
                         end_a=deg[e["a"]] == 1, end_b=deg[e["b"]] == 1))

# every road centre sample, for "is this point on a road?" questions
all_x, all_z, all_y, all_half, all_id, all_mouth = [], [], [], [], [], []
for i in range(N):
    all_x.append(X[i]); all_z.append(Z[i]); all_y.append(Y[i]); all_half.append(width[i] * 0.5)
    all_id.append(-1); all_mouth.append(False)


def tangents(P):
    t = np.zeros_like(P)
    t[1:-1] = P[2:] - P[:-2]
    t[0] = P[1] - P[0]
    t[-1] = P[-1] - P[-2]
    return t / np.maximum(np.linalg.norm(t, axis=1, keepdims=True), 1e-9)


barricades = []
MOUTH_ZONE = 90.0
MIN_ROW = 2.0       # m: a barricade cut back shorter than this would not close the road
cut_rows = 0        # barricades cut back off the circuit
dropped_rows = 0    # ... and ones left out, too short to close anything
for bi, br in enumerate(branches):
    P, Hh = br["P"], br["H"]
    inside = np.array([on_circuit(P[k, 0], Hh[k], P[k, 1]) for k in range(len(P))])
    br["inside"] = inside
    T = tangents(P)
    br["T"] = T
    # mouths: where the road comes out from under the circuit's footprint
    near_mouth = np.zeros(len(P), bool)
    runs = []
    k = 0
    while k < len(P):
        if inside[k]:
            k += 1
            continue
        j = k
        while j + 1 < len(P) and not inside[j + 1]:
            j += 1
        runs.append((k, j))
        k = j + 1
    br["runs"] = runs
    cum = np.concatenate([[0.0], np.cumsum(np.hypot(*np.diff(P, axis=0).T))])

    def row_clear(m_, P=P, T=T, Hh=Hh, half=br["half"]):
        """A barricade across this road at point m_ keeps off the circuit, end to end."""
        across_ = np.array([-T[m_, 1], T[m_, 0]])
        reach_ = half[m_] + WALL_GAP + 0.3
        for f_ in (-1.0, -0.5, 0.0, 0.5, 1.0):
            q_ = P[m_] + across_ * reach_ * f_
            if circuit_at(q_[0], Hh[m_], q_[1], extra=REACH + 1.0):
                return False
        return True

    def clear_span(m_, P=P, T=T, Hh=Hh, half=br["half"]):
        """The longest stretch of a row across this road at point m_ that keeps
        off the circuit: (from, to), metres across from the road's centre line."""
        across_ = np.array([-T[m_, 1], T[m_, 0]])
        reach_ = half[m_] + WALL_GAP + 0.3
        best_, start_ = (0.0, 0.0), None
        for o_ in np.linspace(-reach_, reach_, int(math.ceil(2 * reach_ / 0.25)) + 1):
            q_ = P[m_] + across_ * o_
            if circuit_at(q_[0], Hh[m_], q_[1], extra=REACH + 1.0):
                start_ = None
                continue
            if start_ is None:
                start_ = o_
            if o_ - start_ > best_[1] - best_[0]:
                best_ = (start_, o_)
        return best_

    def place_row(m, kk, step, k0, k1, limit, P=P, T=T, half=br["half"]):
        """Walks from m along the road (by step, staying in this stretch of it,
        k0..k1) to the first point where a row right across it keeps off the
        circuit: the barricade's point, its centre and its width. A road that
        never gets clear (one running alongside the circuit, overlapping its
        edge) gets a shorter row where the most of one does, cut back off the
        circuit, or none if what is left would not close it."""
        m0 = m
        while k0 <= m + step <= k1 and not row_clear(m) and abs(m - kk) < limit:
            m += step
        if row_clear(m):
            return m, P[m], 2 * (half[m] + WALL_GAP)
        rows_ = [(c, clear_span(c)) for c in range(m0, m + step, step)]
        c, (lo_, hi_) = max(rows_, key=lambda r_: r_[1][1] - r_[1][0])
        w_ = hi_ - lo_ - 0.6                       # 0.3 m short of the clear zone at either end
        if w_ < MIN_ROW:
            return None
        across_ = np.array([-T[c, 1], T[c, 0]])
        return c, P[c] + across_ * (lo_ + hi_) * 0.5, w_

    for (k0, k1) in runs:
        for at_start, kk, step in ((True, k0, 1), (False, k1, -1)):
            if (at_start and k0 > 0) or (not at_start and k1 < len(P) - 1):
                # A mouth: the barricade goes across the road at the first point
                # where the whole row is clear of the circuit (a slip road that
                # peels off at a shallow angle needs it well back, or the end of
                # the row pokes into the circuit's lane).
                row = place_row(kk, kk, step, k0, k1, 120)
                if row is None:
                    dropped_rows += 1
                    continue
                m, at, w = row
                cut_rows += w < 2 * (br["half"][m] + WALL_GAP) - 0.01
                lo_, hi_ = min(cum[kk], cum[m]), max(cum[kk], cum[m])   # from where it leaves to its barricade
                near_mouth |= (cum > lo_ - MOUTH_ZONE) & (cum < hi_ + 30.0) if step > 0 else (cum > lo_ - 30.0) & (cum < hi_ + MOUTH_ZONE)
                t = T[m] * (1 if step > 0 else -1)
                barricades.append(dict(t=1, x=at[0], y=Hh[m], z=at[1], dx=t[0], dz=t[1], w=w, road=bi))
            elif (at_start and br["end_a"]) or (not at_start and br["end_b"]):
                # the paint stops: close the road for good, a little short of the
                # cut, back along the road off the circuit's lane
                m = min(max(kk + 2 * step, 0), len(P) - 1) if (k1 - k0) > 4 else kk
                row = place_row(m, kk, step, k0, k1, 40)
                if row is None:
                    dropped_rows += 1
                    continue
                m, at, w = row
                cut_rows += w < 2 * (br["half"][m] + WALL_GAP) - 0.01
                t = T[m] * (-1 if at_start else 1)
                barricades.append(dict(t=0, x=at[0], y=Hh[m], z=at[1], dx=t[0], dz=t[1], w=w, road=bi))
    br["near_mouth"] = near_mouth
    # two roads leaving at the same spot share one barricade
    seen_b = []
    for b in barricades:
        if all(math.hypot(b["x"] - o["x"], b["z"] - o["z"]) > 2.0 or b["t"] != o["t"] for o in seen_b):
            seen_b.append(b)
    barricades[:] = seen_b
    for k in range(len(P)):
        all_x.append(P[k, 0]); all_z.append(P[k, 1]); all_y.append(Hh[k]); all_half.append(br["half"][k])
        all_id.append(bi); all_mouth.append(bool(near_mouth[k]))

all_x, all_z, all_y = np.array(all_x), np.array(all_z), np.array(all_y)
all_half, all_id, all_mouth = np.array(all_half), np.array(all_id), np.array(all_mouth)
R_CELL = 30.0
r_grid = defaultdict(list)
for j, (x, z) in enumerate(zip(all_x, all_z)):
    r_grid[(int(x // R_CELL), int(z // R_CELL))].append(j)
r_grid = {k: np.array(v) for k, v in r_grid.items()}


def roads_at(x, z, margin):
    """Indices of road centre samples whose road covers (x, z), plus margin."""
    cx, cz = int(x // R_CELL), int(z // R_CELL)
    hits = []
    for gx in (cx - 1, cx, cx + 1):
        for gz in (cz - 1, cz, cz + 1):
            b = r_grid.get((gx, gz))
            if b is None:
                continue
            d = np.hypot(all_x[b] - x, all_z[b] - z)
            hits.append(b[d < all_half[b] + margin])
    return np.concatenate(hits) if hits else np.array([], int)


def on_any_road(x, z, margin, y=None, exclude=None):
    j = roads_at(x, z, margin)
    if exclude is not None:
        j = j[all_id[j] != exclude]
    if y is not None:
        j = j[np.abs(all_y[j] - y) < SAME_LEVEL]
    return len(j) > 0


# barriers along the other roads: everywhere but where another road meets them
def over_circuit(p, out, reach, y):
    """The point reach metres out from p lies over the circuit's surface, and
    any higher than it but too low to be a deck the car passes under (a deck
    3 m up, 1 m thick, still clears the car's 1.45 m). The other roads are
    drawn a little under the circuit (track.gd), so level with it is fine."""
    q = p + out * reach
    i, d = track_sample(q[0], q[1], y)
    if i < 0 or d > width[i] * 0.5 + REACH + 0.2:
        return False
    dy = y - circuit_y(q[0], q[1], i)
    return 0.005 < dy < 3.0


def circuit_under(p, across, half_, y):
    """The circuit's height under a cross-section of another road (centre p,
    `half_` either side along `across`): its lowest across that width. A road
    crossing a ramp at an angle meets the circuit higher at one edge than at
    its centre; level with the centre, that edge came up through the circuit's
    surface (or within a millimetre of it, and its lane lines showed through)."""
    return min(circuit_y(q[0], q[1], y=y) for q in (p, p + across * half_, p - across * half_))


def covered_by_circuit(k, P, Hh, R2, half):
    """Branch point k's whole width, out to the ends of its surface, lies on
    the circuit's surface, so the circuit's road hides it."""
    for side in (-1.0, 1.0):
        q = P[k] + R2[k] * side * (half[k] + REACH)
        if not on_circuit(q[0], Hh[k], q[1], extra=REACH - 0.1):
            return False
    return True


roads_out = []
piece_samples = []       # each piece's (x, z, height, reach) every point, for the layers below
piece_branch = []        # which branch each piece is of
trimmed_edges = 0
filled = 0
capped = 0
for bi, br in enumerate(branches):
    P, Hh, half, T = br["P"], br["H"], br["half"], br["T"]
    R2 = np.stack([-T[:, 1], T[:, 0]], 1)
    inside = br["inside"]
    # Carry the surface on into the circuit's footprint for as long as any of
    # it still reaches out past the circuit's edge, then one point further,
    # so the two roads meet. A road that peels off at a shallow angle has its
    # centre inside the footprint for a long way while its far side is
    # already out past the circuit: cut at the centre, that side was a hole.
    pieces = []
    for (k0, k1) in br["runs"]:
        a = k0
        while a > 0 and inside[a - 1] and not covered_by_circuit(a - 1, P, Hh, R2, half):
            a -= 1
        b = k1
        while b < len(P) - 1 and inside[b + 1] and not covered_by_circuit(b + 1, P, Hh, R2, half):
            b += 1
        filled += (k0 - a) + (b - k1)
        pieces.append([max(a - 1, 0), min(b + 1, len(P) - 1)])
    merged = []
    for a, b in sorted(pieces):
        if merged and a <= merged[-1][1] + 1:
            merged[-1][1] = max(merged[-1][1], b)
        else:
            merged.append([a, b])
    for a, b in merged:
        if b - a < 1:
            continue
        pts, wl, samples = [], [], []
        Hh = Hh.copy()
        for k in range(a, b + 1):
            if inside[k]:
                # in the circuit's footprint: level with it, which track.gd
                # draws just under its surface; never under the ground
                Hh[k] = max(min(Hh[k], circuit_under(P[k], R2[k], half[k], Hh[k])), 0.0)
        for k in range(a, b + 1):
            sides = []
            for side in (-1.0, 1.0):
                # The surface (which runs on under the barrier) must not lie over
                # the circuit's any higher than it: a road climbing away beside
                # the circuit would be a ramp under the car's wheels. Trim it.
                h_side = half[k]
                if over_circuit(P[k], R2[k] * side, h_side + REACH, Hh[k]):
                    lo_, hi_ = 0.0, h_side + REACH
                    for _ in range(10):
                        mid = (lo_ + hi_) / 2
                        if over_circuit(P[k], R2[k] * side, mid, Hh[k]):
                            hi_ = mid
                        else:
                            lo_ = mid
                    h_side = max(lo_ - REACH, 0.0)
                    trimmed_edges += 1
                sides.append(h_side)
            pts.extend([round(P[k, 0], 2), round(Hh[k], 3), round(P[k, 1], 2), round(sides[0], 2), round(sides[1], 2)])
            wl.append((P[k].copy(), R2[k].copy(), Hh[k], list(sides)))
            samples.append((P[k, 0], P[k, 1], Hh[k], max(sides) + REACH))
        # An end in the circuit's footprint runs on a little further under it,
        # past the end of its centre line by its half width: a road starting
        # at a node in the middle of the circuit would otherwise begin with a
        # square edge right at the node, and a road wider than the circuit
        # would leave the corners either side of that edge open.
        # The same goes for an end at a junction with the other painted roads:
        # each road's square end leaves the corners between them open.
        for k, sign, at_front in ((a, -1.0, True), (b, 1.0, False)):
            at_junction = (k == 0 and not br["end_a"]) or (k == len(P) - 1 and not br["end_b"])
            if not inside[k] and not at_junction:
                continue
            ext = max(half[k], 1.0) + REACH
            cx, cz = P[k, 0] + T[k, 0] * sign * ext, P[k, 1] + T[k, 1] * sign * ext
            # Level with the circuit where the end runs on over it: inside its
            # footprint, or where two roads meet at a node on its edge and the
            # run-on lands on it (left at the node's own height, a few
            # centimetres above the circuit's smoothed surface, it came through).
            over = inside[k] or on_circuit(cx, Hh[k], cz, extra=REACH)
            ch = max(min(Hh[k], circuit_under(np.array([cx, cz]), R2[k], half[k], Hh[k])), 0.0) if over else Hh[k]
            end_sides = pts[3:5] if at_front else pts[-2:]
            cap = [round(cx, 2), round(ch, 3), round(cz, 2)] + end_sides
            cap_flags = (np.array([cx, cz]), R2[k].copy(), ch, list(end_sides))
            if at_front:
                pts[0:0] = cap
                wl.insert(0, cap_flags)
            else:
                pts.extend(cap)
                wl.append(cap_flags)
            samples.insert(0 if at_front else len(samples), (cx, cz, ch, max(cap[3], cap[4]) + REACH))
            capped += 1
        roads_out.append({"name": br["name"], "k": br["rank"], "lanes": int(np.median(br["lanes"][a:b + 1])),
                          "p": pts, "walls": wl})
        piece_samples.append(np.array(samples))
        piece_branch.append(bi)
print(f"other painted roads: {len(roads_out)} pieces ({trimmed_edges} edges trimmed off the circuit, "
      f"{filled * BRANCH_STEP:.0f} m carried on under it to meet it, {capped} ends run on under it), "
      f"{sum(len(r['walls']) for r in roads_out) * BRANCH_STEP / 1000:.1f} km; "
      f"{sum(1 for b in barricades if b['t'] == 0)} fixed barricades where the paint stops "
      f"({cut_rows} cut back off the circuit, {dropped_rows} left out as too short to close a road)")

# Layers: where two of the other roads lie over each other at the same height
# (two carriageways a little wider than the gap between them, a slip road
# joining, every junction) the one drawn on top must not swap with the other
# from frame to frame. Each piece gets a layer, a step lower per layer
# (track.gd), and pieces that overlap get different ones. Major roads first,
# so they get the top layer.
LAYERS = 5
S_CELL = 20.0
s_grid = defaultdict(list)
for pi, smp in enumerate(piece_samples):
    for x, z, _, _ in smp:
        s_grid[(int(x // S_CELL), int(z // S_CELL))].append(pi)
neighbours = defaultdict(set)
for pi, smp in enumerate(piece_samples):
    near = set()
    for x, z, _, _ in smp:
        cx, cz = int(x // S_CELL), int(z // S_CELL)
        for gx in (cx - 1, cx, cx + 1):
            for gz in (cz - 1, cz, cz + 1):
                near.update(s_grid.get((gx, gz), ()))
    near.discard(pi)
    for pj in near:
        if pj in neighbours[pi]:
            continue
        a, b = smp, piece_samples[pj]
        d = np.hypot(a[:, None, 0] - b[None, :, 0], a[:, None, 1] - b[None, :, 1])
        dy = np.abs(a[:, None, 2] - b[None, :, 2])
        if np.any((d < a[:, None, 3] + b[None, :, 3]) & (dy < 0.5)):
            neighbours[pi].add(pj)
            neighbours[pj].add(pi)
layer = {}
clashes = 0
for pi in sorted(range(len(roads_out)), key=lambda q: (roads_out[q]["k"], -len(piece_samples[q]))):
    used = [0] * LAYERS
    for pj in neighbours[pi]:
        if pj in layer:
            used[layer[pj]] += 1
    free = [L for L in range(LAYERS) if used[L] == 0]
    layer[pi] = free[0] if free else int(np.argmin(used))
    clashes += 0 if free else 1
for pi, r in enumerate(roads_out):
    r["layer"] = layer[pi]
# a barricade stands on the layer of the road it closes
for b in barricades:
    best, b["layer"] = 1e18, 0
    for pi, smp in enumerate(piece_samples):
        if piece_branch[pi] != b["road"]:
            continue
        d = float(np.min(np.hypot(smp[:, 0] - b["x"], smp[:, 1] - b["z"])))
        if d < best:
            best, b["layer"] = d, layer[pi]
print(f"other painted roads overlapping one another: {sum(len(v) for v in neighbours.values()) // 2} pairs "
      f"in {LAYERS} layers, {clashes} pieces sharing a layer with one they overlap")

# Every quad of the other roads' surfaces as track.gd draws them, for "is
# this point on another road?" asked of the surface itself: the centre-line
# test (roads_at) takes a road at its full width, where it may have been
# trimmed back off the circuit.
Q_CELL = 10.0
q_grid = defaultdict(list)
for pi, r in enumerate(roads_out):
    p = np.array(r["p"]).reshape(-1, 5)
    xz = p[:, [0, 2]]
    n_ = len(p)
    ac = np.zeros((n_, 2))
    for k in range(n_):
        t = xz[min(k + 1, n_ - 1)] - xz[max(k - 1, 0)]
        t = t / max(np.linalg.norm(t), 1e-9)
        ac[k] = (-t[1], t[0])
    for k in range(n_ - 1):
        quad = np.array([xz[k] - ac[k] * (p[k, 3] + REACH), xz[k + 1] - ac[k + 1] * (p[k + 1, 3] + REACH),
                         xz[k + 1] + ac[k + 1] * (p[k + 1, 4] + REACH), xz[k] + ac[k] * (p[k, 4] + REACH)])
        # its lanes: a metre in from the edge lines
        lanes_ = np.array([xz[k] - ac[k] * max(p[k, 3] - 1.0, 0.3), xz[k + 1] - ac[k + 1] * max(p[k + 1, 3] - 1.0, 0.3),
                           xz[k + 1] + ac[k + 1] * max(p[k + 1, 4] - 1.0, 0.3), xz[k] + ac[k] * max(p[k, 4] - 1.0, 0.3)])
        lo, hi = quad.min(axis=0), quad.max(axis=0)
        entry = (quad, lanes_, (p[k, 1] + p[k + 1, 1]) * 0.5, pi)
        for gx in range(int(lo[0] // Q_CELL), int(hi[0] // Q_CELL) + 1):
            for gz in range(int(lo[1] // Q_CELL), int(hi[1] // Q_CELL) + 1):
                q_grid[(gx, gz)].append(entry)


def on_road_surface(x, z, y, tolerance, exclude=None, lanes=False):
    """(x, z) lies on one of the other roads' surfaces (but piece `exclude`'s),
    within `tolerance` of height y; with `lanes`, in its lanes, a metre or more
    in from its edge lines."""
    for quad_, lanes_, h, owner in q_grid.get((int(x // Q_CELL), int(z // Q_CELL)), ()):
        if owner == exclude or abs(h - y) >= tolerance:
            continue
        quad = lanes_ if lanes else quad_
        inside_ = True
        sign = 0.0
        for e in range(4):
            a, b = quad[e], quad[(e + 1) % 4]
            c = (b[0] - a[0]) * (z - a[1]) - (b[1] - a[1]) * (x - a[0])
            if c == 0.0:
                continue
            if sign == 0.0:
                sign = c
            elif (c > 0.0) != (sign > 0.0):
                inside_ = False
                break
        if inside_:
            return True
    return False


# Barriers along the other roads: everywhere but where the road runs on into
# another one. A barrier is left out where it would stand on the circuit or
# in another road's lanes (within its reach up, WALL_REACH_UP), or where
# another road's surface carries on, level, out past this one's edge. Where
# two roads only meet edge to edge (three roads at one node, all heading the
# same way), each one's barrier stands on the edge of the other's surface,
# and dropping them for that left neither road with one.
WALL_REACH_UP = 1.3         # m a barrier pushes back up to (track.gd)
RUNS_ON = (0.5, 1.2)        # m past a road's surface that another road must cover for its barrier to go
STEP_UP = 0.5               # m: two roads further apart in height than this have a barrier between them
                            # (two carriageways of a ramp mapped apart can overlap half a metre apart)
for pi, r in enumerate(roads_out):
    for k, (p_, r2_, h_, sides_) in enumerate(r["walls"]):
        flags = 0
        for bit, side, h_side in ((1, -1.0, sides_[0]), (2, 1.0, sides_[1])):
            wx, wz = p_[0] + r2_[0] * side * (h_side + WALL_GAP), p_[1] + r2_[1] * side * (h_side + WALL_GAP)
            if on_circuit(wx, h_, wz, extra=REACH + 0.1):
                continue
            if on_road_surface(wx, wz, h_, WALL_REACH_UP, exclude=pi, lanes=True):
                continue                 # never a barrier across another road's lanes
            if on_road_surface(wx, wz, h_, STEP_UP, exclude=pi) and all(
                    on_road_surface(p_[0] + r2_[0] * side * (h_side + REACH + past),
                                    p_[1] + r2_[1] * side * (h_side + REACH + past), h_, STEP_UP, exclude=pi)
                    for past in RUNS_ON):
                continue
            flags |= bit
        r["walls"][k] = flags

# Barriers along the circuit: open only where a road leaves it, and only where
# that road's surface carries on out from the circuit's, unbroken and level
# with it, for a metre or more past the barrier. Where a road reaches only a
# little past the circuit's edge, it drops its own barrier there (it would
# stand on the circuit), so the circuit's has to stay or neither road has one.
OPEN_PAST = (0.1, 0.5, 1.0)                 # m past the circuit's surface that must be another road's
OPEN_LEVEL = STEP_UP                        # m: at the circuit's height, give or take this (it blends to it)
walls = np.full(N, 3, int)                 # bit 1: left barrier, bit 2: right barrier
for i in range(N):
    for bit, side in ((1, -1.0), (2, 1.0)):
        clear = True
        for past in OPEN_PAST:
            reach = width[i] * 0.5 + REACH + past
            wx, wz = X[i] + right[i, 0] * side * reach, Z[i] + right[i, 1] * side * reach
            j = roads_at(wx, wz, 0.3)            # near a road leaving the circuit...
            j = j[(all_id[j] >= 0) & all_mouth[j] & (np.abs(all_y[j] - Y[i]) < OPEN_LEVEL)]
            if not len(j) or not on_road_surface(wx, wz, Y[i], OPEN_LEVEL):   # ...and on its surface
                clear = False
                break
        if clear:
            walls[i] &= ~bit
gaps = int(((walls & 1) == 0).sum() + ((walls & 2) == 0).sum())
print(f"circuit barriers: open for {gaps * STEP:.0f} m where {sum(1 for b in barricades if b['t'] == 1)} "
      f"roads leave it (each closed by a breakable barricade)")

# ===================================================================== arrow boards
# On the outside of every corner, facing the cars coming into it, pointing the way.
arrows = []
bend = np.abs(curv) > 1.0 / 90.0
i = 0
visited = np.zeros(N, bool)
for start in range(N):
    if not bend[start] or bend[start - 1] or visited[start]:
        continue
    j = start
    while bend[(j + 1) % N] and (j + 1) % N != start:
        j = (j + 1) % N
    # merge with the next bend if it follows within 20 m the same way
    span = list(range(start, j + 1)) if j >= start else list(range(start, N)) + list(range(0, j + 1))
    for q in span:
        visited[q] = True
    turn = float(np.sum(dpsi[span]))
    if abs(math.degrees(turn)) < 25:
        continue
    side = 1.0 if turn > 0 else -1.0          # turning left (dpsi > 0): boards on the outside, the right
    entry = span[0]
    count = 3 if abs(math.degrees(turn)) < 70 else 5
    spacing = float(np.clip(len(span) * STEP / max(count - 1, 1), 6.0, 14.0))
    approach = tang[(entry - 3) % N]
    for c in range(count):
        q = (entry + int(round(c * spacing / STEP))) % N
        bit = 1 if side < 0 else 2
        open_side = not (walls[q] & bit)
        off = width[q] * 0.5 + REACH + (1.8 if open_side else 0.5)
        ax, az = X[q] + right[q, 0] * side * off, Z[q] + right[q, 1] * side * off
        arrows.append([round(ax, 2), round(Y[q], 2), round(az, 2),
                       round(math.atan2(-approach[0], -approach[1]), 3),   # board faces back down the road
                       1 if turn < 0 else -1,                              # arrow: +1 points right, -1 left
                       1 if open_side else 0])                             # in a barricaded gap: breakable
print(f"arrow boards: {len(arrows)} ({sum(a[5] for a in arrows)} standing in barricaded openings)")

# The circuit's raised stretches off its OSM bridges (ramps, embankments) are
# built solid down to the ground (Track.Build.cs). Where another road passes
# under one's edge (its centre line, or a piece of it run on under the circuit),
# that wall would stand across the road below: make the
# stretch a deck (a bridge span) instead, with its pillars kept off the road.
DECK_PAD = 6.0      # m of deck either side of the last point over a road
over_road = np.zeros(N, bool)
for i in range(N):
    if on_bridge[i] or Y[i] < 0.4:
        continue
    for side in (-1.0, 1.0):
        reach = width[i] * 0.5 + REACH
        wx, wz = X[i] + right[i, 0] * side * reach, Z[i] + right[i, 1] * side * reach
        low = Y[i] - 1.0
        if np.any(all_y[roads_at(wx, wz, 0.0)] < low) or on_road_surface(wx, wz, (low - 1.0) * 0.5, (low + 1.0) * 0.5):
            over_road[i] = True
decks = []
for i in np.where(over_road)[0]:
    a, b = s_of[i] - DECK_PAD, s_of[i] + DECK_PAD
    if decks and a <= decks[-1][1]:
        decks[-1][1] = b
    else:
        decks.append([a, b])
spans = sorted([list(sp) for sp in spans] + [[round(a, 1), round(b, 1)] for a, b in decks])
merged_spans = []
for a, b in spans:
    if merged_spans and a <= merged_spans[-1][1]:
        merged_spans[-1][1] = max(merged_spans[-1][1], b)
    else:
        merged_spans.append([a, b])
spans = merged_spans
print(f"decks over roads: {len(decks)} raised stretches off OSM's bridges made decks, "
      f"{over_road.sum() * STEP:.0f} m of circuit over a road")


# ===================================================================== scenery
PILLAR_SIZE = 1.3           # m square, the pillars under the other roads and the rail (Track.Build.cs)


def pillar_clear(x, z, top, size):
    """A pillar standing here, from the ground up to `top`, keeps off every
    road surface lower than its top, out to that road's barriers: it never
    stands in a lane, on a barrier or through a deck. The centre lines find
    the circuit and the roads at full width; the surfaces as drawn find the
    other roads' ends, which run on past their centre lines."""
    if np.any(all_y[roads_at(x, z, REACH + size * 0.5)] < top):
        return False
    r_ = REACH + size * 0.5
    for dx_, dz_ in ((0, 0), (1, 0), (-1, 0), (0, 1), (0, -1), (0.7, 0.7), (0.7, -0.7), (-0.7, 0.7), (-0.7, -0.7)):
        if on_road_surface(x + dx_ * r_, z + dz_ * r_, (top - 1.0) * 0.5, (top + 1.0) * 0.5):
            return False                 # a surface between the ground and the pillar's top
    return True


# rail (the Blue Line runs along Marina): kept clear of every road
rail_out, pillars_out = [], []
for wid, e in ways.items():
    t = e.get("tags", {})
    if t.get("railway") not in RAIL:
        continue
    pts = []
    for nid, g in zip(e["nodes"], e["geometry"]):
        p = en(g["lat"], g["lon"])
        pts.append((p[0], net.node_h.get(nid, 0.0), -p[1]))
    dense_pts = [pts[0]]
    for a, b in zip(pts, pts[1:]):
        L = math.dist((a[0], a[2]), (b[0], b[2]))
        k = max(1, int(L // 6))
        for j in range(1, k + 1):
            f = j / k
            dense_pts.append(tuple(a[q] + (b[q] - a[q]) * f for q in range(3)))
    half = 3.2 * 0.5 if t.get("railway") != "disused" else 1.3
    runs_, cur = [], []
    for (x, y, z) in dense_pts:
        j = roads_at(x, z, half + 0.7)
        clash = len(j) and np.any((all_y[j] - 1.5 < y) & (y < all_y[j] + 4.8))
        if clash:
            if cur:
                runs_.append(cur); cur = []
            continue
        cur.append((x, y, z, half, half))
    if cur:
        runs_.append(cur)
    for r in runs_:
        if len(r) < 2:
            continue
        rail_out.append({"k": 9, "p": [round(c, 2) for q in r for c in q]})
        since = 0.0
        for a, b in zip(r, r[1:]):
            if min(a[1], b[1]) <= 1.2:
                continue
            since += math.dist((a[0], a[2]), (b[0], b[2]))
            if since > 30.0 and a[1] > 3.0:
                if on_any_road(a[0], a[2], 1.2) or not pillar_clear(a[0], a[2], a[1] - 1.0, PILLAR_SIZE):
                    continue                 # on a road: try the next point along
                since = 0.0
                pillars_out.append([round(a[0], 2), round(a[2], 2), round(a[1] - 1.0, 2)])

# pillars under the raised parts of the painted roads, never standing on a road
for r in roads_out:
    p = r["p"]
    since = 0.0
    for j in range(0, len(p) - 5, 5):
        x, y, z = p[j], p[j + 1], p[j + 2]
        since += math.dist((x, z), (p[j + 5], p[j + 7]))
        if y > 3.0 and since > 30.0:
            if not pillar_clear(x, z, y - 1.0, PILLAR_SIZE):
                continue                     # on a road below: try the next point along
            since = 0.0
            pillars_out.append([round(x, 2), round(z, 2), round(y - 1.0, 2)])

# Pillars under the circuit's own bridges: every PILLAR_EVERY m, one under a
# narrow deck or a pair under a wide one, never standing on a road below
# (where the Ring Road flyover crosses Third Axial Road, the next one along
# that is clear instead). These carry a size and a heading: [x, z, top, size, yaw].
PILLAR_EVERY = 24.0
DECK_THICK = 1.3            # the circuit's bridge decks (track.gd / Track.Build.cs)


def on_bridge_at(s):
    return any(a - 4.0 <= s <= b + 4.0 for a, b in spans)


next_pillar, moved_pillars = 0.0, 0
for i in range(N):
    if s_of[i] < next_pillar or Y[i] <= 2.0 or not on_bridge_at(s_of[i]):
        continue
    size = 1.4 if width[i] > 9.0 else 1.6
    offsets = (-0.3 * width[i], 0.3 * width[i]) if width[i] > 9.0 else (0.0,)
    feet = [(X[i] + right[i, 0] * o, Z[i] + right[i, 1] * o) for o in offsets]
    if not all(pillar_clear(x, z, Y[i] - DECK_THICK, size) for x, z in feet):
        moved_pillars += 1           # standing on a road below: try the next sample along
        continue
    next_pillar = s_of[i] + PILLAR_EVERY
    for x, z in feet:
        pillars_out.append([round(x, 2), round(z, 2), round(Y[i] - DECK_THICK, 2), size, round(float(heading[i]), 3)])
print(f"rail: {len(rail_out)} pieces; pillars: {len(pillars_out)} "
      f"(circuit bridges: {moved_pillars} samples passed over to keep a pillar off a road below)")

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
        cx = sum(p[0] for p in pts) / len(pts); cy = sum(p[1] for p in pts) / len(pts)
        if any(on_any_road(x, -y, REACH + 1.0) for x, y in pts) or on_any_road(cx, -cy, REACH + 1.0):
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
print(f"buildings: {len(buildings_out)} ({skipped} standing on a painted road dropped)")

# trees: only where OSM maps them (single trees, and woodland and scrub filled in)
trees = []
rng = np.random.default_rng(234)


def inside_poly(pt, poly):
    x, y = pt; c = False
    for (x1, y1), (x2, y2) in zip(poly, poly[1:] + poly[:1]):
        if (y1 > y) != (y2 > y) and x < (x2 - x1) * (y - y1) / (y2 - y1 + 1e-12) + x1:
            c = not c
    return c


for e in elements:
    t = e.get("tags", {})
    if e["type"] == "node" and t.get("natural") == "tree":
        p = en(e["lat"], e["lon"])
        if not on_any_road(p[0], -p[1], 2.0):
            trees.append([round(p[0], 1), round(-p[1], 1), round(float(rng.uniform(0, 6.283)), 2), 1.0])
    elif t.get("natural") in ("wood", "scrub") and e["type"] == "way" and "geometry" in e:
        poly = [tuple(en(p["lat"], p["lon"])) for p in e["geometry"]]
        a = abs(ring_area(poly))
        if a < 150:
            continue
        xs = [p[0] for p in poly]; ys = [p[1] for p in poly]
        want = min(int(a / (180.0 if t["natural"] == "wood" else 420.0)), 400)
        tries = 0
        while want > 0 and tries < want * 6:
            tries += 1
            p = (rng.uniform(min(xs), max(xs)), rng.uniform(min(ys), max(ys)))
            if inside_poly(p, poly) and not on_any_road(p[0], -p[1], 3.0):
                trees.append([round(p[0], 1), round(-p[1], 1), round(float(rng.uniform(0, 6.283)), 2),
                              round(float(rng.uniform(0.8, 1.25)), 2)])
                want -= 1
print(f"trees: {len(trees)} (OSM single trees, woodland and scrub)")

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
    for r in assemble([m["geometry"] for m in e["members"] if m.get("role") == "outer" and "geometry" in m]):
        if len(r) > 2:
            dr.polygon(poly_px(r), fill=COLOURS["water"] + (0,))
for e in water_rel:
    for r in assemble([m["geometry"] for m in e["members"] if m.get("role") == "inner" and "geometry" in m]):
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


# ===================================================================== write
def r2(a, d=2):
    return [round(float(v), d) for v in a]


attribution = "Map data (c) OpenStreetMap contributors, ODbL"
track = {
    "name": route["name"],
    "attribution": attribution,
    "origin": {"lat": LAT0, "lon": LON0},
    "direction": route["direction"],
    "length": round(LENGTH, 1),
    "osm_length": route["length_m"],
    "step": STEP,
    "x": r2(X), "y": r2(Y), "z": r2(Z),
    "width": r2(width),
    "lanes": [int(v) for v in lanes],
    "kerb": [int(v) for v in kerb],
    "walls": [int(v) for v in walls],
    "sections": sections,
    "bridges": spans,
    "arrows": arrows,
    "ground": {"image": "ground.png", "min_x": round(float(sw[0]), 1), "max_x": round(float(ne[0]), 1),
               "min_z": round(float(-ne[1]), 1), "max_z": round(float(-sw[1]), 1)},
}
json.dump(track, open(f"{OUT_DIR}/track.json", "w"), separators=(",", ":"))
json.dump({"attribution": attribution, "roads": roads_out,
           "barricades": [{"t": b["t"], "p": [round(b["x"], 2), round(b["y"], 2), round(b["z"], 2)],
                           "yaw": round(math.atan2(b["dx"], b["dz"]), 3), "w": round(b["w"], 2),
                           "layer": b["layer"]} for b in barricades]},
          open(f"{OUT_DIR}/roads.json", "w"), separators=(",", ":"))
json.dump({"attribution": attribution, "buildings": buildings_out, "rail": rail_out,
           "pillars": pillars_out, "trees": trees}, open(f"{OUT_DIR}/scenery.json", "w"), separators=(",", ":"))
for f in ("track.json", "roads.json", "scenery.json", "ground.png"):
    print(f"  {f}: {os.path.getsize(f'{OUT_DIR}/{f}') / 1e6:.2f} MB")
print(f"{len(sections)} named sections, {len(spans)} bridge spans")
