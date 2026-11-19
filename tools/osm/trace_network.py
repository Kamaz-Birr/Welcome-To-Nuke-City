"""Turn the red roads painted on a map screenshot into an OSM road network.

    python tools/osm/trace_network.py <screenshot> data/osm/lagos_island.json data/tracks/lagos_island/network.json [overlay.png]

The screenshot only decides *which* roads exist in the game. Its pixels are
georeferenced (landmarks first, then fitted onto the OSM roads themselves),
then every OSM road the paint runs along is picked out, carriageway by
carriageway. Only OSM way ids and cut points go into the project; the
screenshot stays out of it.

With an overlay path it also writes overlay.png (what it picked, in blue,
over the screenshot), overlay_fit.png (every OSM road over it, to check the
fit) and overlay_ends.png (loose ends before the clean-up). Add
--zoom=x0,y0,x1,y1 for a 4x close-up of that part of the screenshot.

Writes network.json:
  pieces    [{way, from, to}]: the stretch of each OSM way that is painted,
            as distances in metres along the way
  ends      [{lat, lon, way}]: where the paint stops on a road that carries
            on (a permanent barricade goes there)
"""
import json
import math
import sys
from collections import defaultdict, deque

import numpy as np
from PIL import Image, ImageDraw

_pos = [a for a in sys.argv[1:] if not a.startswith("--")]
SHOT, OSM_PATH, OUT = _pos[:3]
OVERLAY = _pos[3] if len(_pos) > 3 else None

LAT0, LON0 = 6.4500, 3.3950
R_EARTH = 6371008.8
KX = math.radians(1) * R_EARTH * math.cos(math.radians(LAT0))
KY = math.radians(1) * R_EARTH

# Service lanes, car parks and the like run alongside the big roads, inside
# the painted strokes, so they would be picked up by mistake: streets only.
DRIVABLE = {"motorway", "trunk", "primary", "secondary", "tertiary", "unclassified", "residential",
            "motorway_link", "trunk_link", "primary_link", "secondary_link", "tertiary_link"}


def to_xy(lat, lon):
    return np.array([(lon - LON0) * KX, (lat - LAT0) * KY])


def to_latlon(x, y):
    return LAT0 + y / KY, LON0 + x / KX


# =========================================================================== paint
img = Image.open(SHOT).convert("RGB")
a = np.asarray(img).astype(int)
R, G, B = a[..., 0], a[..., 1], a[..., 2]
mask = (R > 150) & (R - G > 80) & (R - B > 60)
H, W = mask.shape


def components(m):
    """4-connected components: label image and sizes."""
    lab = np.zeros(m.shape, np.int32)
    sizes = [0]
    ys, xs = np.nonzero(m)
    for y0, x0 in zip(ys, xs):
        if lab[y0, x0]:
            continue
        k = len(sizes)
        lab[y0, x0] = k
        q = deque([(y0, x0)])
        n = 0
        while q:
            y, x = q.popleft()
            n += 1
            for dy, dx in ((1, 0), (-1, 0), (0, 1), (0, -1)):
                yy, xx = y + dy, x + dx
                if 0 <= yy < H and 0 <= xx < W and m[yy, xx] and not lab[yy, xx]:
                    lab[yy, xx] = k
                    q.append((yy, xx))
        sizes.append(n)
    return lab, np.array(sizes)


lab, sizes = components(mask)
keep = sizes > 2000
keep[0] = False
mask = keep[lab]
print(f"paint: {mask.sum()} px in {int(keep.sum())} stroke group(s); {int((sizes[1:] <= 2000).sum())} specks dropped")


def close(m, r):
    """Dilate then erode with a (2r+1) square, to fill pinholes in the strokes."""
    d = m.copy()
    for dy in range(-r, r + 1):
        for dx in range(-r, r + 1):
            d |= np.roll(np.roll(m, dy, 0), dx, 1)
    e = d.copy()
    for dy in range(-r, r + 1):
        for dx in range(-r, r + 1):
            e &= np.roll(np.roll(d, dy, 0), dx, 1)
    return e


# Bus-stop icons printed over the paint punch holes in it: where a yellow
# icon (and the glyph inside it) sits in a stroke, count it as paint.
yellow = (R > 190) & (G > 130) & (B < 130) & (R - B > 90)
icon = yellow.copy()
for dy in range(-4, 5):
    for dx in range(-4, 5):
        icon |= np.roll(np.roll(yellow, dy, 0), dx, 1)
mask = close(mask, 2)
near_paint = mask.copy()
for dy in range(-6, 7):
    for dx in range(-6, 7):
        near_paint |= np.roll(np.roll(mask, dy, 0), dx, 1)
mask |= close(mask | (icon & near_paint), 3) & icon & near_paint


def thin(m):
    """Zhang-Suen thinning to one-pixel centre lines."""
    s = np.pad(m.astype(np.uint8), 1)
    while True:
        changed = False
        for step in (0, 1):
            p2 = s[:-2, 1:-1]; p3 = s[:-2, 2:]; p4 = s[1:-1, 2:]; p5 = s[2:, 2:]
            p6 = s[2:, 1:-1]; p7 = s[2:, :-2]; p8 = s[1:-1, :-2]; p9 = s[:-2, :-2]
            nb = [p2, p3, p4, p5, p6, p7, p8, p9]
            bsum = sum(x.astype(int) for x in nb)
            seq = nb + [p2]
            asum = sum(((seq[i] == 0) & (seq[i + 1] == 1)).astype(int) for i in range(8))
            c = s[1:-1, 1:-1] == 1
            if step == 0:
                cond = (p2 * p4 * p6 == 0) & (p4 * p6 * p8 == 0)
            else:
                cond = (p2 * p4 * p8 == 0) & (p2 * p6 * p8 == 0)
            rm = c & (bsum >= 2) & (bsum <= 6) & (asum == 1) & cond
            if rm.any():
                s[1:-1, 1:-1][rm] = 0
                changed = True
        if not changed:
            return s[1:-1, 1:-1].astype(bool)


skel = thin(mask)
sk_px = np.argwhere(skel)[:, ::-1].astype(float)        # (x, y) pixels
print(f"centre lines: {len(sk_px)} px")


def stroke_ends(sk, m):
    """Where strokes really end. Candidates are centre-line end pixels; one
    counts if, on a ring round it twice the stroke's width across, the paint
    only leaves in one direction (in the middle of a stroke, or at a corner
    whisker the thinning left behind, it leaves in two or more)."""
    padded = np.pad(sk, 1)
    nbr = sum(np.roll(np.roll(padded, dy, 0), dx, 1) for dy in (-1, 0, 1) for dx in (-1, 0, 1)
              if dy or dx)[1:-1, 1:-1] * sk
    found = []
    angles = np.linspace(0, 2 * math.pi, 96, endpoint=False)
    for y, x in np.argwhere(sk & (nbr == 1)):
        for r in (14.0, 20.0):
            xs = np.clip(np.round(x + r * np.cos(angles)).astype(int), 0, W - 1)
            ys = np.clip(np.round(y + r * np.sin(angles)).astype(int), 0, H - 1)
            ring = m[ys, xs]
            arcs = int((ring & ~np.roll(ring, 1)).sum())
            if arcs != 1:
                break
        else:
            found.append((x, y))
    # one end per stroke: merge candidates close together
    merged = []
    for q in found:
        if all(math.dist(q, o) > 25 for o in merged):
            merged.append(q)
    return np.array(merged, float).reshape(-1, 2)


STROKE_ENDS = stroke_ends(skel, mask)
print(f"strokes end at {len(STROKE_ENDS)} place(s): " + ", ".join(f"({x:.0f},{y:.0f})" for x, y in STROKE_ENDS))

# stroke half-width in pixels at each centre-line pixel (distance to the edge)
edge = mask & ~(np.roll(mask, 1, 0) & np.roll(mask, -1, 0) & np.roll(mask, 1, 1) & np.roll(mask, -1, 1))
edge_px = np.argwhere(edge)[:, ::-1].astype(float)


class Grid:
    """Nearest-neighbour lookups on 2-D points through a uniform hash grid."""

    def __init__(self, pts, cell):
        self.pts = np.asarray(pts, float)
        self.cell = cell
        self.buckets = defaultdict(list)
        keys = np.floor(self.pts / cell).astype(int)
        for i, (kx, ky) in enumerate(keys):
            self.buckets[(kx, ky)].append(i)
        self.buckets = {k: np.array(v) for k, v in self.buckets.items()}

    def nearest(self, q, reach=1):
        q = np.asarray(q, float)
        out_d = np.full(len(q), np.inf)
        out_i = np.full(len(q), -1)
        keys = np.floor(q / self.cell).astype(int)
        for j, (kx, ky) in enumerate(keys):
            best, bi = np.inf, -1
            for gx in range(kx - reach, kx + reach + 1):
                for gy in range(ky - reach, ky + reach + 1):
                    idx = self.buckets.get((gx, gy))
                    if idx is None:
                        continue
                    d = ((self.pts[idx] - q[j]) ** 2).sum(1)
                    k = int(d.argmin())
                    if d[k] < best:
                        best, bi = d[k], idx[k]
            out_d[j], out_i[j] = math.sqrt(best), bi
        return out_d, out_i


edge_grid = Grid(edge_px, 16.0)
half_px, _ = edge_grid.nearest(sk_px, reach=2)
print(f"stroke half-width: median {np.median(half_px):.1f} px")

# centre-line direction at each skeleton pixel (principal axis of neighbours)
sk_grid = Grid(sk_px, 8.0)
sk_dir = np.zeros((len(sk_px), 2))
for i, p in enumerate(sk_px):
    idx = []
    kx, ky = int(p[0] // 8), int(p[1] // 8)
    for gx in (kx - 1, kx, kx + 1):
        for gy in (ky - 1, ky, ky + 1):
            b = sk_grid.buckets.get((gx, gy))
            if b is not None:
                idx.extend(b.tolist())
    nb = sk_px[idx]
    nb = nb[((nb - p) ** 2).sum(1) < 7.0 ** 2]
    if len(nb) >= 3:
        c = nb - nb.mean(0)
        w, v = np.linalg.eigh(c.T @ c)
        sk_dir[i] = v[:, 1]
        # how line-like: near junctions the neighbours spread both ways
        if w[0] > 0.25 * w[1]:
            sk_dir[i] = 0.0

# =========================================================================== georeference
# (pixel of the landmark on the screenshot) -> its position in OSM
CONTROL = [
    ((700, 566), (6.45382, 3.38942), "Tinubu Square"),
    ((1010, 767), (6.44872, 3.39660), "Freedom Park"),
    ((1038, 826), (6.44748, 3.39663), "General Hospital"),
    ((1236, 835), (6.44720, 3.40145), "Tafawa Balewa Square"),
    ((1305, 975), (6.44432, 3.40332), "National Museum"),
    ((716, 767), (6.44915, 3.38980), "Marina/CMS ferry terminal"),
    ((402, 177), (6.46274, 3.38248), "Ebute Ero ferry terminal"),
    ((735, 672), (6.45087, 3.39017), "Cathedral Church of Christ"),
    ((1347, 528), (6.45434, 3.40477), "Sura Complex"),
    ((1595, 1008), (6.44314, 3.40996), "Lagos Motor Boat Club"),
]
U = np.array([p for p, _, _ in CONTROL], float)
Wm = np.array([to_xy(*ll) for _, ll, _ in CONTROL])


def fit_similarity(src, dst, weights=None):
    """Least-squares x' = s R x + t (rotation allowed), returns 2x2 M and t."""
    w = np.ones(len(src)) if weights is None else weights
    ws = w / w.sum()
    ms, md = (src * ws[:, None]).sum(0), (dst * ws[:, None]).sum(0)
    a, b = src - ms, dst - md
    # complex-number form: b = z a with z = s e^{i theta}
    ac = a[:, 0] + 1j * a[:, 1]
    bc = b[:, 0] + 1j * b[:, 1]
    z = (ws * np.conj(ac) * bc).sum() / (ws * np.abs(ac) ** 2).sum()
    M = np.array([[z.real, -z.imag], [z.imag, z.real]])
    return M, md - M @ ms


# pixels have y down; flip to y up before fitting so the map is not mirrored
def flip(p):
    return np.stack([p[..., 0], -p[..., 1]], -1)


M, t = fit_similarity(flip(U), Wm)
res = flip(U) @ M.T + t - Wm
scale = math.sqrt(abs(np.linalg.det(M)))
print(f"landmarks: {scale:.3f} m/px, rotation {math.degrees(math.atan2(M[1, 0], M[0, 0])):.2f} deg, "
      f"residual median {np.median(np.hypot(*res.T)):.0f} m, max {np.hypot(*res.T).max():.0f} m")


def px_to_xy(p):
    return flip(np.asarray(p, float)) @ M.T + t


def xy_to_px(q):
    return flip((np.asarray(q, float) - t) @ np.linalg.inv(M).T)


# ---------------------------------------------------------------- OSM roads
osm = json.load(open(OSM_PATH, encoding="utf-8"))
ways = {}
for e in osm["elements"]:
    tg = e.get("tags", {})
    if e["type"] == "way" and tg.get("highway") in DRIVABLE and "geometry" in e:
        ways[e["id"]] = e
way_xy = {wid: np.array([to_xy(g["lat"], g["lon"]) for g in e["geometry"]]) for wid, e in ways.items()}


def sample(poly, step):
    seg = np.hypot(*np.diff(poly, axis=0).T)
    cum = np.concatenate([[0.0], np.cumsum(seg)])
    d = np.arange(0.0, cum[-1] + 1e-9, step)
    if cum[-1] - d[-1] > 0.5:
        d = np.append(d, cum[-1])
    i = np.clip(np.searchsorted(cum, d, side="right") - 1, 0, len(seg) - 1)
    f = (d - cum[i]) / np.maximum(seg[i], 1e-9)
    pts = poly[i] + (poly[i + 1] - poly[i]) * f[:, None]
    tang = (poly[i + 1] - poly[i]) / np.maximum(seg[i], 1e-9)[:, None]
    return pts, tang, d


road_pts, road_way = [], []
for wid, poly in way_xy.items():
    if ways[wid]["tags"]["highway"] in ("service", "living_street", "road"):
        continue
    p, _, _ = sample(poly, 6.0)
    road_pts.append(p)
    road_way.extend([wid] * len(p))
road_pts = np.concatenate(road_pts)
road_grid = Grid(road_pts, 40.0)

# ICP: centre-line pixels onto the nearest OSM road, trimming outliers
src_all = flip(sk_px)
for it in range(150):
    q = src_all @ M.T + t
    d, idx = road_grid.nearest(q, reach=1)
    ok = np.isfinite(d)
    cut = np.percentile(d[ok], 70)
    sel = ok & (d <= cut)
    M_new, t_new = fit_similarity(src_all[sel], road_pts[idx[sel]])
    shift = np.hypot(*((src_all[sel] @ M_new.T + t_new) - q[sel]).T).mean()
    M, t = M_new, t_new
    if it % 20 == 0 or shift < 0.02:
        print(f"  fit {it}: median distance {np.median(d[ok]):.1f} m, 70th pct {cut:.1f} m, moved {shift:.2f} m")
    if shift < 0.02:
        break
scale = math.sqrt(abs(np.linalg.det(M)))
res = flip(U) @ M.T + t - Wm
print(f"fitted: {scale:.3f} m/px, rotation {math.degrees(math.atan2(M[1, 0], M[0, 0])):.2f} deg; "
      f"landmark pins now off by median {np.median(np.hypot(*res.T)):.0f} m")
corners = px_to_xy(np.array([[0, 0], [W, 0], [W, H], [0, H]], float))
ll = [to_latlon(*c) for c in corners]
print("screenshot covers lat %.4f..%.4f lon %.4f..%.4f" % (min(p[0] for p in ll), max(p[0] for p in ll),
                                                          min(p[1] for p in ll), max(p[1] for p in ll)))

FIT = dict(M=M.tolist(), t=t.tolist(), scale=scale)


# =========================================================================== painted roads
# A road sample counts as painted when it lies inside a stroke and runs along
# it (a side street crossing a stroke is inside it too, but at an angle).
# Near stroke junctions the direction is unclear, so there inside is enough.
STEP = 2.0
COS_ALONG = math.cos(math.radians(35))
GAP_FILL = 30.0       # metres bridged inside a painted run where the paint carries on
PINHOLE = 8.0         # ...and where it doesn't (a label or icon printed over the stroke)
MIN_SPUR = 30.0       # dangling pieces shorter than this are stroke spill, not roads
px_m = scale


SLACK = 5            # px: hand-drawn strokes wander this far off the road they follow
loose_mask = mask.copy()
for dy in range(-SLACK, SLACK + 1):
    for dx in range(-SLACK, SLACK + 1):
        if dx * dx + dy * dy <= SLACK * SLACK:
            loose_mask |= np.roll(np.roll(mask, dy, 0), dx, 1)


def inside(px):
    xi = np.clip(np.round(px[:, 0]).astype(int), 0, W - 1)
    yi = np.clip(np.round(px[:, 1]).astype(int), 0, H - 1)
    on_img = (px[:, 0] >= 0) & (px[:, 0] < W) & (px[:, 1] >= 0) & (px[:, 1] < H)
    return loose_mask[yi, xi] & on_img, on_img


way_samples = {}
for wid, poly in way_xy.items():
    pts, tang, d = sample(poly, STEP)
    px = xy_to_px(pts)
    ins, on_img = inside(px)
    if not ins.any():
        continue
    tpx = flip(tang @ np.linalg.inv(M).T)
    tpx /= np.maximum(np.linalg.norm(tpx, axis=1, keepdims=True), 1e-9)
    # Along a stroke if any stroke centre line within reach runs the same way
    # (where strokes cross, the nearest one may be the other road).
    along = np.zeros(len(d), bool)
    unclear = np.zeros(len(d), bool)
    for j in np.nonzero(ins)[0]:
        q = px[j]
        kx, ky = int(q[0] // 8), int(q[1] // 8)
        idx = [b for gx in range(kx - 2, kx + 3) for gy in range(ky - 2, ky + 3)
               if (b := sk_grid.buckets.get((gx, gy))) is not None]
        if not idx:
            continue
        idx = np.concatenate(idx)
        r = half_px[idx] + 2.5 + SLACK
        m = ((sk_px[idx] - q) ** 2).sum(1) <= r * r
        if not m.any():
            continue
        sd = sk_dir[idx[m]]
        if (np.linalg.norm(sd, axis=1) < 0.5).any():
            unclear[j] = True
        if (np.abs(sd @ tpx[j]) > COS_ALONG).any():
            along[j] = True
    painted = ins & (along | unclear)
    # bridge short gaps: longer ones while the paint carries on under them
    idxs = np.nonzero(painted)[0]
    for a_, b_ in zip(idxs, idxs[1:]):
        if b_ - a_ > 1:
            gap = (b_ - a_ - 1) * STEP
            if gap <= PINHOLE or (gap <= GAP_FILL and ins[a_ + 1:b_].all()):
                painted[a_:b_] = True
    way_samples[wid] = dict(d=d, painted=painted, aligned=painted & along, ins=ins, on_img=on_img, pts=pts)

# Per OSM segment (consecutive nodes): painted if most of it is. The first and
# last painted segments of a run may be painted only part way: cut there.
pieces = []            # (way, from_m, to_m)
for wid, ws in way_samples.items():
    poly = way_xy[wid]
    cum = np.concatenate([[0.0], np.cumsum(np.hypot(*np.diff(poly, axis=0).T))])
    d, painted = ws["d"], ws["painted"]
    runs = []
    k = 0
    n = len(d)
    while k < n:
        if not painted[k]:
            k += 1
            continue
        j = k
        while j + 1 < n and painted[j + 1]:
            j += 1
        runs.append((d[k], d[j], ws["aligned"][k:j + 1].sum() * STEP))
        k = j + 1
    for d0, d1, aligned_m in runs:
        # snap run ends to OSM nodes within 12 m, so junctions connect
        for nd in cum:
            if abs(nd - d0) < 12.0:
                d0 = nd
            if abs(nd - d1) < 12.0:
                d1 = nd
        if d1 - d0 < 1.0:
            continue
        pieces.append([wid, float(d0), float(d1), float(aligned_m)])
print(f"painted: {len(pieces)} pieces on {len({p[0] for p in pieces})} OSM ways, "
      f"{sum(p[2] - p[1] for p in pieces) / 1000:.2f} km of road")


# ---------------------------------------------------------------- connect and prune
def node_key(wid, dist):
    """OSM node id at that distance along the way, or a cut-point key."""
    poly = way_xy[wid]
    cum = np.concatenate([[0.0], np.cumsum(np.hypot(*np.diff(poly, axis=0).T))])
    j = int(np.argmin(np.abs(cum - dist)))
    if abs(cum[j] - dist) < 0.5:
        return ways[wid]["nodes"][j]
    return f"cut:{wid}:{dist:.1f}"


def piece_nodes(pc):
    """The OSM nodes a piece passes through, ends included."""
    wid, d0, d1 = pc[0], pc[1], pc[2]
    poly = way_xy[wid]
    cum = np.concatenate([[0.0], np.cumsum(np.hypot(*np.diff(poly, axis=0).T))])
    inner = [ways[wid]["nodes"][j] for j in range(len(cum)) if d0 + 0.5 < cum[j] < d1 - 0.5]
    return [node_key(wid, d0)] + inner + [node_key(wid, d1)]


def degree_map(pcs):
    deg = defaultdict(int)
    for pc in pcs:
        ns = piece_nodes(pc)
        for a_, b_ in zip(ns, ns[1:]):
            deg[a_] += 1
            deg[b_] += 1
    return deg


changed = True
rounds = 0
while changed:
    changed = False
    rounds += 1
    deg = degree_map(pieces)
    keep_p = []
    for pc in pieces:
        ns = piece_nodes(pc)
        length = pc[2] - pc[1]
        dangling = deg[ns[0]] == 1 or deg[ns[-1]] == 1
        if dangling and (length < MIN_SPUR or pc[3] < 0.5 * length):
            changed = True
            continue
        keep_p.append(pc)
    pieces = keep_p
deg = degree_map(pieces)
print(f"after pruning stroke spill ({rounds} rounds): {len(pieces)} pieces, "
      f"{sum(p[2] - p[1] for p in pieces) / 1000:.2f} km")

# ---------------------------------------------------------------- repair gaps
# Where a run stops short of a junction (crossing strokes confuse the
# direction test), join it to the rest of the network along OSM roads,
# but only through paint, and only over a short distance.
REPAIR = 140.0
BORDER = 20           # px: the screenshot's frame; paint this close to the edge runs off it
OFF_PAINT = 45.0      # metres of a repair path allowed outside the strokes (corners drawn sharper than built)


def real_end(px_pos):
    """True where the network may stop: a stroke ends there, or it leaves the screenshot."""
    x, y = px_pos
    if x < BORDER or y < BORDER or x > W - 1 - BORDER or y > H - 1 - BORDER:
        return True
    return len(STROKE_ENDS) > 0 and float(np.hypot(*(STROKE_ENDS - px_pos).T).min()) < 30.0
seg_graph = defaultdict(list)          # osm node -> [(node, way, d0, d1)]
for wid, e in ways.items():
    poly = way_xy[wid]
    cum = np.concatenate([[0.0], np.cumsum(np.hypot(*np.diff(poly, axis=0).T))])
    ns = e["nodes"]
    for j in range(len(ns) - 1):
        seg_graph[ns[j]].append((ns[j + 1], wid, cum[j], cum[j + 1]))
        seg_graph[ns[j + 1]].append((ns[j], wid, cum[j + 1], cum[j]))


def stretch_in_paint(wid, d0, d1):
    """Fraction of a stretch of way that lies in the paint."""
    lo, hi = min(d0, d1), max(d0, d1)
    ws = way_samples.get(wid)
    if ws is None:
        return 0.0
    sel = (ws["d"] >= lo - 1e-6) & (ws["d"] <= hi + 1e-6)
    if not sel.any():
        return 0.0
    return float(ws["ins"][sel].mean())


def network_nodes(pcs):
    out = defaultdict(set)
    for i, pc in enumerate(pcs):
        for nd in piece_nodes(pc):
            out[nd].add(i)
    return out


def way_pos(wid, dist):
    poly = way_xy[wid]
    cum = np.concatenate([[0.0], np.cumsum(np.hypot(*np.diff(poly, axis=0).T))])
    i = min(max(int(np.searchsorted(cum, dist, side="right")) - 1, 0), len(poly) - 2)
    f = (dist - cum[i]) / max(cum[i + 1] - cum[i], 1e-9)
    return poly[i] + (poly[i + 1] - poly[i]) * f


import heapq
added = 0
for _ in range(4):
    deg = degree_map(pieces)
    owner = network_nodes(pieces)
    new = []
    for i, pc in enumerate(pieces):
        wid = pc[0]
        cum = np.concatenate([[0.0], np.cumsum(np.hypot(*np.diff(way_xy[wid], axis=0).T))])
        for at_end in (False, True):
            dist = pc[2] if at_end else pc[1]
            key = node_key(wid, dist)
            if deg[key] != 1:
                continue
            q = xy_to_px(way_pos(wid, dist)[None])[0]
            if real_end(q):
                continue
            # start: from a cut point, carry on along the same way to its next node
            starts = []
            if isinstance(key, str):
                nxt = [j for j in range(len(cum)) if (cum[j] > dist + 0.5 if at_end else cum[j] < dist - 0.5)]
                if not nxt:
                    continue
                j = nxt[0] if at_end else nxt[-1]
                L0 = abs(cum[j] - dist)
                off0 = L0 * (1.0 - stretch_in_paint(wid, dist, cum[j]))
                if off0 > OFF_PAINT:
                    continue
                starts.append((L0 + 2.0 * off0, ways[wid]["nodes"][j], [(wid, dist, cum[j])], L0, off0))
            else:
                starts.append((0.0, key, [], 0.0, 0.0))
            # Dijkstra through painted OSM segments to any other network node
            best = None
            heap = [(c, str(n), n, path, L, off) for c, n, path, L, off in starts]
            seen = {}
            while heap:
                c, _, n, path, length_so_far, off_so_far = heapq.heappop(heap)
                if n in seen and seen[n] <= c:
                    continue
                seen[n] = c
                if path and n in owner and not (owner[n] <= {i}):
                    best = path
                    break
                for nb, w2, a0, a1 in seg_graph[n]:
                    if w2 == wid and not path and not isinstance(key, str):
                        # don't double back along the piece we came from
                        if (a1 - a0) * (1 if at_end else -1) < 0:
                            continue
                    L = abs(a1 - a0)
                    off = L * (1.0 - stretch_in_paint(w2, a0, a1))
                    if length_so_far + L > REPAIR or off_so_far + off > OFF_PAINT:
                        continue
                    heapq.heappush(heap, (c + L + 2.0 * off, str(nb), nb, path + [(w2, a0, a1)],
                                          length_so_far + L, off_so_far + off))
            if best:
                for w2, a0, a1 in best:
                    new.append([w2, float(min(a0, a1)), float(max(a0, a1)), abs(a1 - a0)])
    if not new:
        break
    added += len(new)
    pieces.extend(new)
# merge overlapping pieces on the same way
by_way = defaultdict(list)
for pc in pieces:
    by_way[pc[0]].append(pc)
merged = []
for wid, pcs in by_way.items():
    pcs.sort(key=lambda p: p[1])
    cur = list(pcs[0])
    for pc in pcs[1:]:
        if pc[1] <= cur[2] + 0.5:
            cur[2] = max(cur[2], pc[2]); cur[3] += pc[3]
        else:
            merged.append(cur); cur = list(pc)
    merged.append(cur)
pieces = merged
deg = degree_map(pieces)
print(f"gaps repaired through the paint: {added} stretches added; now {len(pieces)} pieces, "
      f"{sum(p[2] - p[1] for p in pieces) / 1000:.2f} km")

if OVERLAY:
    dbg = Image.blend(img, Image.new("RGB", img.size, (255, 255, 255)), 0.55)
    dd = ImageDraw.Draw(dbg)
    deg = degree_map(pieces)
    for pc in pieces:
        pts_, _, d_ = sample(way_xy[pc[0]], 2.0)
        sel = (d_ >= pc[1] - 1e-6) & (d_ <= pc[2] + 1e-6)
        pp = xy_to_px(pts_[sel])
        if len(pp) > 1:
            dd.line([tuple(v) for v in pp], fill=(0, 70, 255), width=3)
        for dist in (pc[1], pc[2]):
            if deg[node_key(pc[0], dist)] == 1:
                q = xy_to_px(way_pos(pc[0], dist)[None])[0]
                col = (0, 160, 0) if real_end(q) else (255, 0, 0)
                dd.ellipse([q[0] - 8, q[1] - 8, q[0] + 8, q[1] + 8], outline=col, width=3)
    for q in STROKE_ENDS:
        dd.rectangle([q[0] - 12, q[1] - 12, q[0] + 12, q[1] + 12], outline=(0, 160, 0), width=2)
    dbg.save(OVERLAY.replace(".png", "_ends.png"))

# Loose ends that are neither a stroke's end nor joinable: if the piece runs
# alongside roads already in the network for most of its length, it is a side
# road caught inside a wide stroke and goes. Otherwise it stays (and is
# reported), so one unjoined gap can't take a whole road with it.
def piece_samples(pc, step=4.0):
    pts_, tang_, d_ = sample(way_xy[pc[0]], step)
    sel = (d_ >= pc[1] - 1e-6) & (d_ <= pc[2] + 1e-6)
    return pts_[sel], tang_[sel]


SHORT_STUB = 120.0    # a loose piece this short is never a road the paint meant
RANK = {"motorway": 0, "trunk": 1, "primary": 2, "secondary": 3, "tertiary": 4, "unclassified": 5, "residential": 6}


def rank(wid):
    return RANK.get(ways[wid]["tags"]["highway"].replace("_link", ""), 6)


dropped_pieces = []


def drop_loose(pieces):
    dropped = 0.0
    for _ in range(12):
        deg = degree_map(pieces)
        loose = []
        for i, pc in enumerate(pieces):
            for dist in (pc[1], pc[2]):
                if deg[node_key(pc[0], dist)] == 1 and not real_end(xy_to_px(way_pos(pc[0], dist)[None])[0]):
                    loose.append(i)
                    break
        if not loose:
            break
        drop = set()
        for i in loose:
            pts_i, tan_i = piece_samples(pieces[i])
            if not len(pts_i):
                drop.add(i)
                continue
            others = [j for j in range(len(pieces)) if j != i and j not in drop]
            o_pts, o_tan = [], []
            for j in others:
                a_, b_ = piece_samples(pieces[j], 6.0)
                o_pts.append(a_); o_tan.append(b_)
            o_pts = np.concatenate(o_pts); o_tan = np.concatenate(o_tan)
            g = Grid(o_pts, 30.0)
            dd, ii = g.nearest(pts_i, reach=1)
            parallel = (dd < 30.0) & (np.abs((o_tan[np.clip(ii, 0, len(o_tan) - 1)] * tan_i).sum(1)) > 0.8)
            if parallel.mean() > 0.7 or len(pts_i) * 4.0 < SHORT_STUB:
                drop.add(i)
        if not drop:
            break
        dropped += sum(pieces[i][2] - pieces[i][1] for i in drop)
        dropped_pieces.extend(pieces[i] for i in drop)
        pieces = [pc for i, pc in enumerate(pieces) if i not in drop]
    return pieces, dropped


pieces, dropped_m = drop_loose(pieces)

# Minor streets shadowing a bigger painted road (inside the slack either side
# of a stroke) make little boxes and detours: drop them.
shadow_m = 0.0
for _ in range(3):
    drop = set()
    for i, pc in enumerate(pieces):
        pts_i, tan_i = piece_samples(pc)
        if not len(pts_i):
            continue
        if rank(pc[0]) < 5 or (pc[2] - pc[1]) > 250.0:
            continue                                   # only short minor streets
        bigger = [j for j, o in enumerate(pieces) if j != i and rank(o[0]) < rank(pc[0]) and j not in drop]
        if not bigger:
            continue
        o_pts, o_tan = [], []
        for j in bigger:
            a_, b_ = piece_samples(pieces[j], 6.0)
            o_pts.append(a_); o_tan.append(b_)
        o_pts = np.concatenate(o_pts); o_tan = np.concatenate(o_tan)
        dd, ii = Grid(o_pts, 30.0).nearest(pts_i, reach=1)
        alongside = (dd < 20.0) & (np.abs((o_tan[np.clip(ii, 0, len(o_tan) - 1)] * tan_i).sum(1)) > 0.85)
        if alongside.mean() > 0.6:
            drop.add(i)
    if not drop:
        break
    shadow_m += sum(pieces[i][2] - pieces[i][1] for i in drop)
    dropped_pieces.extend(pieces[i] for i in drop)
    pieces = [pc for i, pc in enumerate(pieces) if i not in drop]
pieces, more = drop_loose(pieces)
dropped_m += more
print(f"minor streets shadowing bigger painted roads dropped: {shadow_m:.0f} m")

# Minor streets that only touch the paint through the slack or an icon (a
# lane beside a stroke, a loop round a block next to one) go too.
def strict_paint(pc):
    pts_, _, d_ = sample(way_xy[pc[0]], 2.0)
    sel = (d_ >= pc[1] - 1e-6) & (d_ <= pc[2] + 1e-6)
    px_ = xy_to_px(pts_[sel])
    xi = np.clip(np.round(px_[:, 0]).astype(int), 0, W - 1)
    yi = np.clip(np.round(px_[:, 1]).astype(int), 0, H - 1)
    return float(mask[yi, xi].mean()) if len(px_) else 0.0


faint = [i for i, pc in enumerate(pieces) if rank(pc[0]) >= 4 and strict_paint(pc) < 0.4]
if faint:
    faint_m = sum(pieces[i][2] - pieces[i][1] for i in faint)
    dropped_pieces.extend(pieces[i] for i in faint)
    pieces = [pc for i, pc in enumerate(pieces) if i not in set(faint)]
    pieces, more = drop_loose(pieces)
    print(f"minor streets barely under the paint dropped: {faint_m + more:.0f} m")

# Last: a loose end that overshoots a junction (the run carried on a little
# where the paint turned) or stops just short of one is moved to it.
SNAP = 40.0
for _ in range(3):
    deg = degree_map(pieces)
    owner = network_nodes(pieces)
    moved = 0
    for i, pc in enumerate(pieces):
        cum = np.concatenate([[0.0], np.cumsum(np.hypot(*np.diff(way_xy[pc[0]], axis=0).T))])
        for side in (1, 2):
            key = node_key(pc[0], pc[side])
            if deg[key] != 1 or real_end(xy_to_px(way_pos(pc[0], pc[side])[None])[0]):
                continue
            best = None
            for j, nd in enumerate(ways[pc[0]]["nodes"]):
                if nd == key or abs(cum[j] - pc[side]) > SNAP:
                    continue
                others = owner.get(nd, set()) - {i}
                if not others:
                    continue
                if best is None or abs(cum[j] - pc[side]) < abs(best - pc[side]):
                    best = cum[j]
            if best is not None:
                pc[side] = float(best)
                moved += 1
        if pc[2] < pc[1]:
            pc[1], pc[2] = pc[2], pc[1]
    pieces = [pc for pc in pieces if pc[2] - pc[1] > 0.5]
    if not moved:
        break

deg = degree_map(pieces)
loose_left = []
for pc in pieces:
    for dist in (pc[1], pc[2]):
        q = xy_to_px(way_pos(pc[0], dist)[None])[0]
        if deg[node_key(pc[0], dist)] == 1 and not real_end(q):
            loose_left.append((q, ways[pc[0]]["tags"].get("name", ways[pc[0]]["tags"]["highway"])))
print(f"side roads caught in strokes dropped: {dropped_m:.0f} m; network now {len(pieces)} pieces, "
      f"{sum(p[2] - p[1] for p in pieces) / 1000:.2f} km; {len(loose_left)} loose end(s) left: " +
      ", ".join(f"{n} ({q[0]:.0f},{q[1]:.0f})" for q, n in loose_left))

# where the paint stops on a road that carries on
node_pos = {}
for pc in pieces:
    for key, dist in ((node_key(pc[0], pc[1]), pc[1]), (node_key(pc[0], pc[2]), pc[2])):
        poly = way_xy[pc[0]]
        p_, _, _ = sample(poly, max(dist, 1e-3) if dist > 0 else 1e9)
        cum = np.concatenate([[0.0], np.cumsum(np.hypot(*np.diff(poly, axis=0).T))])
        i = min(int(np.searchsorted(cum, dist, side="right")) - 1, len(poly) - 2)
        f = (dist - cum[i]) / max(cum[i + 1] - cum[i], 1e-9)
        node_pos[key] = poly[i] + (poly[i + 1] - poly[i]) * f
ends = [k for k, v in deg.items() if v == 1]
print(f"{len(ends)} places where the paint stops")

# one connected network?
adj = defaultdict(set)
for pc in pieces:
    ns = piece_nodes(pc)
    for a_, b_ in zip(ns, ns[1:]):
        adj[a_].add(b_); adj[b_].add(a_)
seen_c, comps = set(), []
for start_n in adj:
    if start_n in seen_c:
        continue
    stack, comp = [start_n], 0
    seen_c.add(start_n)
    while stack:
        u = stack.pop(); comp += 1
        for v in adj[u]:
            if v not in seen_c:
                seen_c.add(v); stack.append(v)
    comps.append(comp)
print(f"connected parts: {len(comps)} (node counts {sorted(comps, reverse=True)[:6]})")
if len(comps) > 1:
    # keep the main network: islands (a scrap of road caught in the paint on its own) go
    main = set()
    best_start = max(adj, key=lambda n: 0)
    sizes_by_start = {}
    seen_c = set()
    for start_n in adj:
        if start_n in seen_c:
            continue
        comp, stack = {start_n}, [start_n]
        seen_c.add(start_n)
        while stack:
            u = stack.pop()
            for v in adj[u]:
                if v not in seen_c:
                    seen_c.add(v); comp.add(v); stack.append(v)
        if len(comp) > len(main):
            main = comp
    before = len(pieces)
    pieces = [pc for pc in pieces if piece_nodes(pc)[0] in main]
    deg = degree_map(pieces)
    ends = [k for k, v in deg.items() if v == 1]
    print(f"  kept the main network: {before - len(pieces)} stray piece(s) dropped, {len(ends)} road ends")

out = {
    "source": "Roads picked by the user on a map screenshot (red paint); geometry is OpenStreetMap (ODbL).",
    "osm": OSM_PATH.replace("\\", "/"),
    "pieces": [{"way": int(pc[0]), "from": round(pc[1], 1), "to": round(pc[2], 1),
                "name": ways[pc[0]]["tags"].get("name", ""), "highway": ways[pc[0]]["tags"]["highway"]}
               for pc in sorted(pieces, key=lambda q: (q[0], q[1]))],
    "ends": [dict(zip(("lat", "lon"), [round(v, 7) for v in to_latlon(*node_pos[k])])) for k in ends],
    "length_m": round(sum(pc[2] - pc[1] for pc in pieces), 1),
}
with open(OUT, "w", encoding="utf-8") as f:
    json.dump(out, f, indent=1)
print(f"wrote {OUT}: {len(out['pieces'])} pieces, {out['length_m'] / 1000:.2f} km, {len(out['ends'])} road ends")

if OVERLAY:
    base = Image.blend(img, Image.new("RGB", img.size, (255, 255, 255)), 0.55)
    dr = ImageDraw.Draw(base)
    for pc in dropped_pieces:
        pts, _, d = sample(way_xy[pc[0]], 2.0)
        sel = (d >= pc[1] - 1e-6) & (d <= pc[2] + 1e-6)
        pp = xy_to_px(pts[sel])
        if len(pp) > 1:
            dr.line([tuple(v) for v in pp], fill=(255, 140, 0), width=3)
    for pc in pieces:
        poly = way_xy[pc[0]]
        pts, _, d = sample(poly, 2.0)
        sel = (d >= pc[1] - 1e-6) & (d <= pc[2] + 1e-6)
        pp = xy_to_px(pts[sel])
        if len(pp) > 1:
            dr.line([tuple(v) for v in pp], fill=(0, 70, 255), width=3)
    for k in ends:
        q = xy_to_px(node_pos[k][None])[0]
        dr.ellipse([q[0] - 9, q[1] - 9, q[0] + 9, q[1] + 9], outline=(0, 0, 0), width=3)
    base.save(OVERLAY)

ZOOM = next((a.split("=", 1)[1] for a in sys.argv if a.startswith("--zoom=")), None)
if ZOOM and OVERLAY:
    x0, y0, x1, y1 = [int(v) for v in ZOOM.split(",")]
    k = 4
    z = img.crop((x0, y0, x1, y1)).resize(((x1 - x0) * k, (y1 - y0) * k), Image.LANCZOS)
    zm = Image.fromarray((mask[y0:y1, x0:x1] * 255).astype(np.uint8)).resize(z.size)
    z = Image.composite(Image.blend(z, Image.new("RGB", z.size, (255, 200, 200)), 0.3), Image.blend(z, Image.new("RGB", z.size, (255, 255, 255)), 0.5), zm)
    dz = ImageDraw.Draw(z)
    def zp(pp):
        return [((u - x0) * k, (v - y0) * k) for u, v in pp]
    for wid, poly in way_xy.items():
        pp = xy_to_px(poly)
        if ((pp[:, 0] > x0 - 50) & (pp[:, 0] < x1 + 50) & (pp[:, 1] > y0 - 50) & (pp[:, 1] < y1 + 50)).any():
            dz.line(zp(pp), fill=(90, 90, 90), width=1)
            mid = pp[len(pp) // 2]
            dz.text(((mid[0] - x0) * k, (mid[1] - y0) * k), str(wid), fill=(0, 0, 0))
    for pc in pieces:
        pts_, _, d_ = sample(way_xy[pc[0]], 2.0)
        sel = (d_ >= pc[1] - 1e-6) & (d_ <= pc[2] + 1e-6)
        if sel.sum() > 1:
            dz.line(zp(xy_to_px(pts_[sel])), fill=(0, 70, 255), width=4)
    z.save(OVERLAY.replace(".png", "_zoom.png"))
