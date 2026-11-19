"""The painted road network as a graph, and the search for the circuit.

Used by build_track.py; run on its own to try the circuit search:

    python tools/osm/road_network.py data/osm/lagos_island.json data/tracks/lagos_island/network.json [overlay.png]

Graph nodes are OSM nodes where painted roads meet or stop; edges are the
chains of road between them. Junctions whose nodes sit close together (a dual
carriageway crossing is four OSM nodes) are grouped, so the circuit can pass
through each junction only once and never crosses itself at street level.
"""
import heapq
import json
import math
import random
import sys
from collections import defaultdict

import numpy as np

R_EARTH = 6371008.8
LAYER_HEIGHT = 6.0
GRADE = 0.045
MIN_BRIDGE = 60.0

CLUSTER_GAP = 40.0       # junction nodes joined by a road this short (and level) are one junction
MAX_TURN = 135.0         # degrees: sharper than this at a junction is no turn for a car
SCENERY_ROADS = {"motorway", "trunk", "primary", "secondary", "tertiary", "unclassified", "residential",
                 "motorway_link", "trunk_link", "primary_link", "secondary_link", "tertiary_link",
                 "living_street", "service", "road"}
RAIL = {"rail", "subway", "light_rail", "narrow_gauge", "disused", "construction"}


def num(v, default=None):
    try:
        return float(str(v).split(";")[0].split()[0].replace(",", "."))
    except (ValueError, IndexError):
        return default


def bridge_layer(tags, length):
    if tags.get("bridge") in (None, "no") or length < MIN_BRIDGE:
        return 0.0
    return max(1.0, num(tags.get("layer"), 1.0))


def oneway_dir(tags):
    """+1 legal only along the way, -1 only against it, 0 both ways."""
    ow = tags.get("oneway", "")
    if ow in ("yes", "true", "1"):
        return 1
    if ow == "-1":
        return -1
    if ow == "no":
        return 0
    if tags.get("highway") == "motorway" or tags.get("junction") in ("roundabout", "circular"):
        return 1
    return 0


class Network:
    """Painted roads as a graph. Coordinates are (east, north) metres from (lat0, lon0)."""

    def __init__(self, osm, painted, lat0, lon0):
        self.lat0, self.lon0 = lat0, lon0
        self.kx = math.radians(1) * R_EARTH * math.cos(math.radians(lat0))
        self.ky = math.radians(1) * R_EARTH
        self.ways = {e["id"]: e for e in osm["elements"] if e["type"] == "way" and "geometry" in e}
        self.node_ll = {}
        for e in self.ways.values():
            for nid, g in zip(e["nodes"], e["geometry"]):
                self.node_ll[nid] = (g["lat"], g["lon"])
        self._heights()
        self._build(painted)

    def en(self, lat, lon):
        return np.array([(lon - self.lon0) * self.kx, (lat - self.lat0) * self.ky])

    def latlon(self, p):
        return self.lat0 + p[1] / self.ky, self.lon0 + p[0] / self.kx

    # ------------------------------------------------------------------ heights
    def _heights(self):
        """Bridges stand LAYER_HEIGHT per OSM layer; ramps fall away from them at
        GRADE along every road (painted or not), so flyovers come down properly."""
        adj = defaultdict(list)
        target = defaultdict(float)
        for wid, e in self.ways.items():
            t = e.get("tags", {})
            if t.get("highway") not in SCENERY_ROADS and t.get("railway") not in RAIL:
                continue
            pts = [self.en(g["lat"], g["lon"]) for g in e["geometry"]]
            length = sum(float(np.hypot(*(b - a))) for a, b in zip(pts, pts[1:]))
            lay = bridge_layer(t, length)
            for nid in e["nodes"]:
                if lay:
                    target[nid] = max(target[nid], lay * LAYER_HEIGHT)
            for (a, pa), (b, pb) in zip(zip(e["nodes"], pts), zip(e["nodes"][1:], pts[1:])):
                d = float(np.hypot(*(pb - pa)))
                adj[a].append((b, d))
                adj[b].append((a, d))
        h = {}
        heap = [(-v, n) for n, v in target.items()]
        heapq.heapify(heap)
        while heap:
            negh, n = heapq.heappop(heap)
            if n in h:
                continue
            h[n] = -negh
            for nb, d in adj[n]:
                hn = -negh - GRADE * d
                if hn > 0.05 and nb not in h:
                    heapq.heappush(heap, (-hn, nb))
        self.node_h = h

    # ------------------------------------------------------------------ graph
    def _build(self, painted):
        """Chains of painted road between junctions and road ends."""
        seg_owner = {}
        points = {}                 # key -> (x, y, h)
        nbrs = defaultdict(list)    # key -> [(key, way, d0, d1)]
        for pc in painted["pieces"]:
            wid, d0, d1 = pc["way"], pc["from"], pc["to"]
            e = self.ways[wid]
            poly = np.array([self.en(g["lat"], g["lon"]) for g in e["geometry"]])
            cum = np.concatenate([[0.0], np.cumsum(np.hypot(*np.diff(poly, axis=0).T))])
            keys, ds = [], []
            for j, nid in enumerate(e["nodes"]):
                if d0 - 0.5 < cum[j] < d1 + 0.5:
                    keys.append(nid)
                    ds.append(cum[j])
            # cut ends that aren't OSM nodes
            if not ds or ds[0] > d0 + 0.5:
                keys.insert(0, f"cut:{wid}:{d0:.1f}")
                ds.insert(0, d0)
            if ds[-1] < d1 - 0.5:
                keys.append(f"cut:{wid}:{d1:.1f}")
                ds.append(d1)
            for k, d in zip(keys, ds):
                if k not in points:
                    i = min(max(int(np.searchsorted(cum, d, side="right")) - 1, 0), len(poly) - 2)
                    f = (d - cum[i]) / max(cum[i + 1] - cum[i], 1e-9)
                    p = poly[i] + (poly[i + 1] - poly[i]) * f
                    if isinstance(k, str):
                        a, b = e["nodes"][i], e["nodes"][i + 1]
                        hh = self.node_h.get(a, 0.0) * (1 - f) + self.node_h.get(b, 0.0) * f
                    else:
                        hh = self.node_h.get(k, 0.0)
                    points[k] = (p[0], p[1], hh)
            for (ka, da), (kb, db) in zip(zip(keys, ds), zip(keys[1:], ds[1:])):
                nbrs[ka].append((kb, wid, da, db))
                nbrs[kb].append((ka, wid, db, da))
        self.points = points
        deg = {k: len(v) for k, v in nbrs.items()}
        is_node = {k for k, d in deg.items() if d != 2}
        # also break where the way changes, so each edge has one set of tags at each end
        self.edges = []            # dict(a, b, keys, ways(per segment), dirs(per segment))
        used = set()
        for start in sorted(is_node, key=str):          # str keys hash differently per run
            for first in nbrs[start]:
                seg_id = (start, first[0], first[1])
                if seg_id in used:
                    continue
                keys = [start]
                segs = []
                prev, cur = start, first
                while True:
                    used.add((prev, cur[0], cur[1]))
                    used.add((cur[0], prev, cur[1]))
                    segs.append(cur)
                    keys.append(cur[0])
                    if cur[0] in is_node:
                        break
                    nxt = [n for n in nbrs[cur[0]] if not (n[0] == prev and n[1] == cur[1])]
                    if not nxt:
                        break
                    prev, cur = cur[0], nxt[0]
                self._add_edge(keys, segs)
        # loops with no junction at all can't happen in a connected network with ends
        self._cluster()
        self._alongside()

    def _alongside(self, reach=32.0):
        """conflict[i]: edges that run beside edge i (the other carriageway of the
        same road, or a road along it under a flyover). A circuit uses one of them."""
        samples, owner, tang, from_a, from_b = [], [], [], [], []
        for i, e in enumerate(self.edges):
            pts = e["pts"]
            seg = np.hypot(*np.diff(pts, axis=0).T)
            run = 0.0
            for k in range(len(pts) - 1):
                n = max(1, int(seg[k] // 5.0))
                for f in np.arange(n) / n:
                    samples.append(pts[k] + (pts[k + 1] - pts[k]) * f)
                    owner.append(i)
                    tang.append((pts[k + 1] - pts[k]) / max(seg[k], 1e-9))
                    from_a.append(run + seg[k] * f)
                    from_b.append(e["length"] - run - seg[k] * f)
                run += seg[k]
        samples, owner, tang = np.array(samples), np.array(owner), np.array(tang)
        end_cl = [(self.cluster[e["a"]], self.cluster[e["b"]]) for e in self.edges]
        FORK = 80.0      # roads that fork from (or merge at) a shared junction run close for a while
        cell = reach
        buckets = defaultdict(list)
        for j, q in enumerate(np.floor(samples / cell).astype(int)):
            buckets[(q[0], q[1])].append(j)
        buckets = {k: np.array(v) for k, v in buckets.items()}
        overlap = defaultdict(float)
        for j, q in enumerate(samples):
            kx, ky = int(q[0] // cell), int(q[1] // cell)
            hits = set()
            for gx in (kx - 1, kx, kx + 1):
                for gy in (ky - 1, ky, ky + 1):
                    b = buckets.get((gx, gy))
                    if b is None:
                        continue
                    d = np.hypot(*(samples[b] - q).T)
                    par = np.abs((tang[b] * tang[j]).sum(1)) > 0.85
                    for o in set(owner[b[(d < reach) & par]].tolist()):
                        if o != owner[j]:
                            hits.add(o)
            i = owner[j]
            for o in hits:
                # next to a junction the two roads share, being close is just the fork
                if from_a[j] < FORK and end_cl[i][0] in end_cl[o]:
                    continue
                if from_b[j] < FORK and end_cl[i][1] in end_cl[o]:
                    continue
                overlap[(i, o)] += 5.0
        self.conflict = defaultdict(set)
        for (i, o), m in overlap.items():
            m = min(m, overlap.get((o, i), 0.0))
            shorter = min(self.edges[i]["length"], self.edges[o]["length"])
            if m > 100.0 or (shorter > 40.0 and m > 0.5 * shorter):
                self.conflict[i].add(o)
                self.conflict[o].add(i)

    def _add_edge(self, keys, segs):
        pts = []
        way_of_pt = []
        node_of_pt = []
        legal_fwd, legal_bwd = True, True
        for (kb, wid, da, db), ka in zip(segs, keys):
            e = self.ways[wid]
            poly = np.array([self.en(g["lat"], g["lon"]) for g in e["geometry"]])
            cum = np.concatenate([[0.0], np.cumsum(np.hypot(*np.diff(poly, axis=0).T))])
            lo, hi = min(da, db), max(da, db)
            inner = [j for j in range(len(cum)) if lo + 0.5 < cum[j] < hi - 0.5]
            if da > db:
                inner = inner[::-1]
            pa = np.array(self.points[ka][:2])
            if not pts:
                pts.append(pa)
                way_of_pt.append(wid)
                node_of_pt.append(ka)
            for j in inner:
                pts.append(poly[j])
                way_of_pt.append(wid)
                node_of_pt.append(e["nodes"][j])
            pts.append(np.array(self.points[kb][:2]))
            way_of_pt.append(wid)
            node_of_pt.append(kb)
            ow = oneway_dir(e.get("tags", {}))
            along = 1 if db > da else -1
            if ow * along < 0:
                legal_fwd = False
            if ow * along > 0:
                legal_bwd = False
        pts = np.array(pts)
        length = float(np.hypot(*np.diff(pts, axis=0).T).sum())
        heights = np.array([self.points[k][2] if k in self.points else self.node_h.get(k, 0.0) for k in node_of_pt])
        self.edges.append(dict(a=keys[0], b=keys[-1], keys=keys, segs=segs, pts=pts, way_of_pt=way_of_pt,
                               node_of_pt=node_of_pt, h=heights, length=length, fwd=legal_fwd, bwd=legal_bwd))

    def _cluster(self):
        """Group junction nodes joined by short level edges into one junction."""
        parent = {}

        def find(x):
            while parent.get(x, x) != x:
                parent[x] = parent.get(parent[x], parent[x])
                x = parent[x]
            return x

        for e in self.edges:
            ha, hb = self.points[e["a"]][2], self.points[e["b"]][2]
            if e["length"] < CLUSTER_GAP and abs(ha - hb) < 2.0 and e["a"] != e["b"]:
                ra, rb = find(e["a"]), find(e["b"])
                if ra != rb:
                    parent[ra] = rb
        self.cluster = {}
        for e in self.edges:
            for k in (e["a"], e["b"]):
                self.cluster[k] = find(k)

    # ------------------------------------------------------------------ helpers
    def direction_at(self, e, at_start, forward, reach=15.0):
        """Unit (east, north) heading of edge e near one end, in travel direction."""
        pts = e["pts"]
        if not at_start:
            pts = pts[::-1]
        acc, i = 0.0, 1
        while i < len(pts) - 1 and acc + np.hypot(*(pts[i] - pts[i - 1])) < reach:
            acc += np.hypot(*(pts[i] - pts[i - 1]))
            i += 1
        v = pts[i] - pts[0]
        v = v / max(np.linalg.norm(v), 1e-9)
        # v points away from the node into the edge
        return v if forward else -v


# ====================================================================== circuit search
class CircuitSearch:
    """Longest loop through the network: legal directions, no junction twice,
    every turn drivable. Score is length plus a bonus for corners and climbs."""

    def __init__(self, net, corner_bonus=30.0, climb_bonus=2.0, seed=7, wrong_way=None):
        """wrong_way: None keeps to legal directions; a number lets the loop run
        against one-way roads (the roads are closed for the race) at that
        fraction of the road's length as a penalty."""
        self.net = net
        self.wrong_way = wrong_way
        self.rng = random.Random(seed)
        self.corner_bonus = corner_bonus
        self.climb_bonus = climb_bonus
        # directed arcs: (edge index, forward?) from node u to node v
        self.out = defaultdict(list)
        for i, e in enumerate(net.edges):
            if e["a"] == e["b"]:
                continue
            if e["fwd"] or wrong_way is not None:
                self.out[e["a"]].append((i, True))
            if e["bwd"] or wrong_way is not None:
                self.out[e["b"]].append((i, False))

    def arc_nodes(self, arc):
        e = self.net.edges[arc[0]]
        return (e["a"], e["b"]) if arc[1] else (e["b"], e["a"])

    def turn(self, arc_in, arc_out):
        """Deflection in degrees going from arc_in into arc_out at their shared node."""
        ein, eout = self.net.edges[arc_in[0]], self.net.edges[arc_out[0]]
        # heading arriving: direction into the node = -(direction away from node into edge at its end)
        arrive = -self.net.direction_at(ein, at_start=not arc_in[1], forward=True)
        leave = self.net.direction_at(eout, at_start=arc_out[1], forward=True)
        c = float(np.clip(arrive @ leave, -1.0, 1.0))
        return math.degrees(math.acos(c))

    def arc_score(self, arc):
        e = self.net.edges[arc[0]]
        ha, hb = self.net.points[e["a"]][2], self.net.points[e["b"]][2]
        s = e["length"] + self.climb_bonus * abs(ha - hb)
        legal = e["fwd"] if arc[1] else e["bwd"]
        if not legal:
            s -= (self.wrong_way or 0.0) * e["length"]
        return s

    def cycle_score(self, cyc):
        s = sum(self.arc_score(a) for a in cyc)
        for i in range(len(cyc)):
            t = self.turn(cyc[i - 1], cyc[i])
            if t > 40:
                s += self.corner_bonus * (2.0 if t > 75 else 1.0)
        return s

    def valid(self, cyc):
        clusters = []
        for i, arc in enumerate(cyc):
            u, v = self.arc_nodes(arc)
            pu, _ = self.arc_nodes(cyc[i - 1])
            if self.arc_nodes(cyc[i - 1])[1] != u:
                return False
            if self.turn(cyc[i - 1], arc) > MAX_TURN:
                return False
            clusters.append(self.net.cluster[u])
        # each junction visited in one go: consecutive repeats are fine (inside a cluster)
        seen, last = set(), None
        runs = []
        for c in clusters:
            if c != last:
                runs.append(c)
                last = c
        if len(runs) > 1 and runs[0] == runs[-1]:
            runs = runs[:-1]
        if len(runs) != len(set(runs)):
            return False
        edges = {a[0] for a in cyc}
        if len(edges) != len(cyc):
            return False
        return not any(self.net.conflict[i] & edges for i in edges)

    def random_cycle(self, start_arc, limit=4000):
        """Random walk that stops when it closes on its start, avoiding junctions used."""
        path = [start_arc]
        used = {self.net.cluster[self.arc_nodes(start_arc)[0]]}
        blocked = set(self.net.conflict[start_arc[0]])
        for _ in range(limit):
            u, v = self.arc_nodes(path[-1])
            cv = self.net.cluster[v]
            options = [a for a in self.out[v] if self.turn(path[-1], a) <= MAX_TURN and a[0] != path[-1][0]]
            closing = [a for a in options if a == path[0]]
            if closing and len(path) > 3:
                return path
            if cv in used and cv != self.net.cluster[u]:
                return None
            used.add(cv)
            home = self.net.cluster[self.arc_nodes(path[0])[0]]
            options = [a for a in options if (self.net.cluster[self.arc_nodes(a)[1]] not in used
                       or self.net.cluster[self.arc_nodes(a)[1]] in (cv, home)) and a[0] not in blocked]
            if not options:
                return None
            # prefer going on to longer roads, a little
            weights = [1.0 + self.net.edges[a[0]]["length"] / 200.0 for a in options]
            path.append(self.rng.choices(options, weights)[0])
            blocked |= self.net.conflict[path[-1][0]]
            if path[-1] == path[0]:
                return path[:-1]
        return None

    def improve(self, cyc, budget=30000):
        """Replace stretches of the loop with longer detours through unused junctions."""
        best = list(cyc)
        best_s = self.cycle_score(best)
        improved = True
        tries = 0
        while improved and tries < budget:
            improved = False
            n = len(best)
            order = list(range(n))
            self.rng.shuffle(order)
            for i in order:
                for span in (1, 2, 3, 4, 5, 6):
                    tries += 1
                    j = (i + span) % n
                    # replace arcs i+1 .. j-1 (between node end of arc i and start of arc j)
                    keep = [best[(j + k) % n] for k in range(n - span + 1)]   # from j round to i
                    u = self.arc_nodes(best[i])[1]
                    v = self.arc_nodes(best[j])[0]
                    used = set()
                    for arc in keep:
                        a_, b_ = self.arc_nodes(arc)
                        used.add(self.net.cluster[a_])
                        used.add(self.net.cluster[b_])
                    used.discard(self.net.cluster[u])
                    used.discard(self.net.cluster[v])
                    blocked = set()
                    for arc in keep:
                        blocked |= self.net.conflict[arc[0]]
                        blocked.add(arc[0])
                    old = [best[(i + 1 + k) % n] for k in range(span - 1)]
                    old_len = sum(self.arc_score(a) for a in old)
                    det = self.detour(best[i], u, v, best[j], used, old_len, blocked)
                    if det is None:
                        continue
                    cand = keep[:-1] + [best[i]] + det
                    # rotate so it starts at a fixed arc for comparisons
                    if self.valid(cand):
                        s = self.cycle_score(cand)
                        if s > best_s + 1.0:
                            best, best_s = cand, s
                            improved = True
                            break
                if improved:
                    break
        return best, best_s

    def detour(self, arc_in, u, v, arc_out, banned, beat, blocked=frozenset(), max_arcs=14):
        """A path of arcs from node u to node v, entering after arc_in and leaving
        into arc_out, through junctions not in banned, longer than beat."""
        best = [None, beat]
        target_c = self.net.cluster[v]

        def dfs(path, node, length, seen, taken):
            if len(path) > max_arcs:
                return
            last = path[-1] if path else arc_in
            for a in self.out[node]:
                if a[0] == last[0] or a[0] in blocked or a[0] in taken:
                    continue
                if self.turn(last, a) > MAX_TURN:
                    continue
                _, w = self.arc_nodes(a)
                cw = self.net.cluster[w]
                L = length + self.arc_score(a)
                if w == v:
                    if self.turn(a, arc_out) <= MAX_TURN and L > best[1]:
                        best[0], best[1] = path + [a], L
                    continue
                if cw in banned or cw in seen or cw == target_c:
                    continue
                dfs(path + [a], w, L, seen | {cw}, taken | self.net.conflict[a[0]] | {a[0]})

        dfs([], u, 0.0, {self.net.cluster[u]}, frozenset())
        return best[0]

    def search(self, restarts=60):
        arcs = [(i, f) for i, e in enumerate(self.net.edges) for f in (True, False)
                if ((e["fwd"] if f else e["bwd"]) or self.wrong_way is not None) and e["a"] != e["b"]]
        arcs.sort(key=lambda a: -self.net.edges[a[0]]["length"])
        best, best_s = None, -1.0
        starts = arcs[:40]
        for r in range(restarts):
            start = self.rng.choice(starts)
            cyc = None
            for _ in range(3000):
                cyc = self.random_cycle(start)
                if cyc and self.valid(cyc):
                    break
                cyc = None
            if not cyc:
                continue
            cyc, s = self.improve(cyc)
            if s > best_s:
                best, best_s = cyc, s
                L = sum(self.net.edges[a[0]]["length"] for a in cyc)
                print(f"  restart {r}: loop of {L / 1000:.2f} km through {len(cyc)} roads (score {s:.0f})")
        return best, best_s


def exhaustive(cs, seconds=240.0, starts=12, report=print):
    """Depth-first search over every loop through the longest roads, keeping the
    best score. The network is small enough that this finishes."""
    import time
    t0 = time.time()
    best = [-1.0, None]
    steps = [0]

    def dfs(path, used, blocked, score):
        steps[0] += 1
        if time.time() - t0 > seconds:
            return
        last = path[-1]
        u, v = cs.arc_nodes(last)
        home = cs.net.cluster[cs.arc_nodes(path[0])[0]]
        cv = cs.net.cluster[v]
        opts = []
        for a in cs.out[v]:
            if a[0] == last[0]:
                continue
            t = cs.turn(last, a)
            if t > MAX_TURN:
                continue
            bonus = cs.corner_bonus * (2.0 if t > 75 else 1.0) if t > 40 else 0.0
            if a == path[0]:
                total = score + bonus
                if total > best[0] and cs.valid(path):
                    best[0], best[1] = total, list(path)
                    L = sum(cs.net.edges[x[0]]["length"] for x in path)
                    report(f"  {time.time() - t0:5.1f}s: {L / 1000:.2f} km through {len(path)} roads (score {total:.0f})")
                continue
            if a[0] in blocked:
                continue
            cw = cs.net.cluster[cs.arc_nodes(a)[1]]
            if cw in used and cw not in (cv, home):
                continue
            opts.append((a, bonus))
        opts.sort(key=lambda ab: -cs.net.edges[ab[0][0]]["length"])
        for a, bonus in opts:
            dfs(path + [a], used | {cv}, blocked | cs.net.conflict[a[0]] | {a[0]}, score + cs.arc_score(a) + bonus)

    sys.setrecursionlimit(20000)
    arcs = sorted(((i, f) for i, e in enumerate(cs.net.edges) for f in (True, False)
                   if (cs.wrong_way is not None or (e["fwd"] if f else e["bwd"])) and e["a"] != e["b"]),
                  key=lambda a: -cs.net.edges[a[0]]["length"])
    for st in arcs[:starts]:
        if time.time() - t0 > seconds:
            break
        dfs([st], {cs.net.cluster[cs.arc_nodes(st)[0]]}, cs.net.conflict[st[0]] | {st[0]}, cs.arc_score(st))
    report(f"  searched {steps[0]} partial loops in {time.time() - t0:.0f} s")
    return best[1], best[0]


def loop_points(net, cyc):
    """The loop as OSM geometry: [(east, north), way id] in driving order."""
    pts, wids, hs = [], [], []
    for a in cyc:
        e = net.edges[a[0]]
        p_, w_, h_ = list(e["pts"]), list(e["way_of_pt"]), list(e["h"])
        if not a[1]:
            p_, w_, h_ = p_[::-1], w_[::-1], h_[::-1]
            # way ids label the point at the end of each segment; keep them on the right segment
            w_ = w_[1:] + w_[-1:]
        for q, w, hh in zip(p_[:-1], w_[:-1], h_[:-1]):
            if pts and np.hypot(*(q - pts[-1])) < 0.3:
                continue
            pts.append(q)
            wids.append(w)
            hs.append(hh)
    return np.array(pts), wids, hs


def pick_start(pts, grid_back=260.0, ahead=160.0):
    """Start/finish where the road is straightest from grid_back behind the line to ahead of it."""
    seg = np.hypot(*(np.roll(pts, -1, 0) - pts).T)
    cum = np.concatenate([[0.0], np.cumsum(seg)])
    total = cum[-1]
    head = np.arctan2(*(np.roll(pts, -1, 0) - pts).T[::-1])
    best, best_k = 1e9, 0
    for k in range(len(pts)):
        lo, hi = cum[k] - grid_back, cum[k] + ahead
        idx = [j for j in range(len(pts)) if lo <= cum[j] <= hi or lo <= cum[j] - total <= hi or lo <= cum[j] + total <= hi]
        if len(idx) < 3:
            continue
        h = np.unwrap(head[idx])
        bend = float(np.ptp(h))
        if bend < best:
            best, best_k = bend, k
    return best_k, best


def corners(search, cyc):
    return sum(1 for i in range(len(cyc)) if search.turn(cyc[i - 1], cyc[i]) > 40)


if __name__ == "__main__":
    flags = [a for a in sys.argv[1:] if a.startswith("--")]
    args = [a for a in sys.argv[1:] if not a.startswith("--")]
    sys.argv = [sys.argv[0]] + args + flags
    osm = json.load(open(args[0], encoding="utf-8"))
    painted = json.load(open(args[1], encoding="utf-8"))
    net = Network(osm, painted, 6.4500, 3.3950)
    nclus = len(set(net.cluster.values()))
    print(f"network: {len(net.edges)} roads between {len({e['a'] for e in net.edges} | {e['b'] for e in net.edges})} "
          f"junctions/ends ({nclus} junctions once close ones are grouped), "
          f"{sum(e['length'] for e in net.edges) / 1000:.2f} km")
    ww = float(args[4]) if len(args) > 4 else None
    cs = CircuitSearch(net, wrong_way=ww)
    cyc, score = exhaustive(cs, seconds=float(args[3]) if len(args) > 3 else 240.0)
    wrong = sum(net.edges[a[0]]["length"] for a in cyc if not (net.edges[a[0]]["fwd"] if a[1] else net.edges[a[0]]["bwd"]))
    print(f"against one-way roads: {wrong / 1000:.2f} km")
    L = sum(net.edges[a[0]]["length"] for a in cyc)
    print(f"best loop: {L / 1000:.2f} km, {len(cyc)} roads, {corners(cs, cyc)} corners at junctions")
    names = []
    for a in cyc:
        e = net.edges[a[0]]
        nm = net.ways[e["way_of_pt"][len(e["way_of_pt"]) // 2]]["tags"].get("name") or \
            net.ways[e["way_of_pt"][0]]["tags"]["highway"]
        if not names or names[-1] != nm:
            names.append(nm)
    print("  " + " -> ".join(names))
    route_out = next((a.split("=", 1)[1] for a in sys.argv if a.startswith("--route=")), None)
    if route_out:
        pts, wids, hs = loop_points(net, cyc)
        k0, bend = pick_start(pts)
        pts = np.concatenate([pts[k0:], pts[:k0]])
        wids = wids[k0:] + wids[:k0]
        hs = hs[k0:] + hs[:k0]
        L = float(np.hypot(*(np.roll(pts, -1, 0) - pts).T).sum())
        area = 0.5 * float(np.sum(pts[:, 0] * np.roll(pts[:, 1], -1) - np.roll(pts[:, 0], -1) * pts[:, 1]))
        out = {
            "name": "Lagos Island",
            "direction": "anticlockwise" if area > 0 else "clockwise",
            "length_m": round(L, 1),
            "made_up_links": [],
            "source": "Circuit chosen as the longest, twistiest loop through the roads the user painted; "
                      "geometry is OpenStreetMap (ODbL).",
            "edges": [[int(a[0]), bool(a[1])] for a in cyc],
            "points": [[round(la, 7), round(lo, 7), int(w), round(float(hh), 2)] for (la, lo), w, hh in
                       zip((net.latlon(q) for q in pts), wids, hs)],
        }
        json.dump(out, open(route_out, "w"), separators=(",", ":"))
        print(f"wrote {route_out}: {L / 1000:.3f} km {out['direction']}, start where the road bends "
              f"{math.degrees(bend):.0f} deg over the grid and first straight")
    if len(args) > 2 and args[2] != "-":
        from PIL import Image, ImageDraw
        fit = None
        W_, H_ = 1600, 1100
        allp = np.concatenate([e["pts"] for e in net.edges])
        lo, hi = allp.min(0) - 50, allp.max(0) + 50
        sc = min(W_ / (hi[0] - lo[0]), H_ / (hi[1] - lo[1]))

        def tp(p):
            return [((q[0] - lo[0]) * sc, (hi[1] - q[1]) * sc) for q in p]
        im = Image.new("RGB", (W_, H_), (250, 250, 250))
        dr = ImageDraw.Draw(im)
        for e in net.edges:
            dr.line(tp(e["pts"]), fill=(170, 170, 170), width=2)
        for k, a in enumerate(cyc):
            e = net.edges[a[0]]
            col = (220, 30, 30)
            dr.line(tp(e["pts"]), fill=col, width=4)
            pts = e["pts"] if a[1] else e["pts"][::-1]
            m = len(pts) // 2
            if len(pts) > 2:
                p0, p1 = tp([pts[m - 1], pts[m]])
                dr.line([p0, p1], fill=(0, 0, 0), width=7)
        im.save(args[2])
