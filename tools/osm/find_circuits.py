"""Short circuits through the painted network.

    python tools/osm/find_circuits.py data/osm/lagos_island.json Assets/Tracks/LagosIsland/network.json \
        --min-km=3 --max-km=5.5 --wrong-way=0.15 --count=6 --seconds=120 \
        --preview=circuits.png --out=data/circuits

The full circuit (road_network.py) is the longest loop the network allows: a
16.4 km lap takes ten minutes. A race or a first impression wants something
shorter. This lists every loop whose length falls in a band, under the same
rules as the full circuit (each junction once, every turn drivable, against
one-way roads only at a penalty), scores each for its corners, its climbs
and the variety of roads it uses, and keeps a handful that differ from one
another: no two share more than --overlap of their length.

Writes a route file per circuit (the same format as road_network.py's
--route, which build_track.py reads) and a sheet of small maps to choose from.
"""
import json
import math
import os
import sys
import time

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from road_network import CircuitSearch, Network, loop_points, pick_start  # noqa: E402

CORNER = 40.0        # degrees: a turn at a junction sharper than this is a corner
HAIRPIN = 75.0


def opt(name, default):
    for a in sys.argv:
        if a.startswith(f"--{name}="):
            return type(default)(a.split("=", 1)[1]) if default is not None else a.split("=", 1)[1]
    return default


def road_name(net, e):
    tags = net.ways[e["way_of_pt"][len(e["way_of_pt"]) // 2]]["tags"]
    return tags.get("name") or tags["highway"].replace("_", " ")


def enumerate_loops(cs, lo, hi, seconds):
    """Every valid loop with length in [lo, hi], as tuples of arcs starting at
    their lowest arc (so the same loop found from two starts counts once)."""
    t0 = time.time()
    found = {}
    edges = cs.net.edges
    arcs = sorted(((i, f) for i, e in enumerate(edges) for f in (True, False)
                   if (cs.wrong_way is not None or (e["fwd"] if f else e["bwd"])) and e["a"] != e["b"]),
                  key=lambda a: -edges[a[0]]["length"])

    def dfs(path, used, blocked, length):
        if time.time() - t0 > seconds:
            return
        last = path[-1]
        u, v = cs.arc_nodes(last)
        home = cs.net.cluster[cs.arc_nodes(path[0])[0]]
        cv = cs.net.cluster[v]
        for a in cs.out[v]:
            if a[0] == last[0] or cs.turn(last, a) > 135.0:
                continue
            if a == path[0]:
                if length >= lo and cs.valid(path):
                    k = min(range(len(path)), key=lambda j: path[j])
                    key = tuple(path[k:] + path[:k])
                    found.setdefault(key, length)
                continue
            if a[0] in blocked:
                continue
            L = length + edges[a[0]]["length"]
            if L > hi:
                continue
            cw = cs.net.cluster[cs.arc_nodes(a)[1]]
            if cw in used and cw not in (cv, home):
                continue
            dfs(path + [a], used | {cv}, blocked | cs.net.conflict[a[0]] | {a[0]}, L)

    sys.setrecursionlimit(20000)
    for st in arcs:
        if time.time() - t0 > seconds:
            break
        if edges[st[0]]["length"] > hi:
            continue
        dfs([st], {cs.net.cluster[cs.arc_nodes(st)[0]]}, cs.net.conflict[st[0]] | {st[0]}, edges[st[0]]["length"])
    return found, time.time() - t0


def describe(cs, cyc):
    net = cs.net
    edges = net.edges
    length = sum(edges[a[0]]["length"] for a in cyc)
    turns = [cs.turn(cyc[i - 1], cyc[i]) for i in range(len(cyc))]
    corners = sum(1 for t in turns if t > CORNER)
    hairpins = sum(1 for t in turns if t > HAIRPIN)
    hs = np.concatenate([np.asarray(edges[a[0]]["h"]) for a in cyc])
    climb = float(np.sum(np.abs(np.diff(hs))))
    by_name = {}
    for a in cyc:
        e = edges[a[0]]
        by_name[road_name(net, e)] = by_name.get(road_name(net, e), 0.0) + e["length"]
    wrong = sum(edges[a[0]]["length"] for a in cyc if not (edges[a[0]]["fwd"] if a[1] else edges[a[0]]["bwd"]))
    names = sorted(by_name, key=lambda n: -by_name[n])
    return dict(length=length, corners=corners, hairpins=hairpins, climb=climb, top=float(hs.max()),
                wrong=wrong, roads=names, edges={a[0] for a in cyc})


def score(d, lo, hi):
    """Corners per km and climbing make a circuit; a share of named roads makes
    it a place; staying near the middle of the band keeps races a sensible length."""
    km = d["length"] / 1000.0
    mid = (lo + hi) / 2000.0
    return (d["corners"] / km * 2.0 + d["hairpins"] * 0.5 + min(d["climb"], 60.0) / 10.0
            + min(len([n for n in d["roads"] if n[0].isupper()]), 6) * 0.6
            - abs(km - mid) * 1.5 - d["wrong"] / 1000.0 * 2.0)


def main():
    args = [a for a in sys.argv[1:] if not a.startswith("--")]
    osm = json.load(open(args[0], encoding="utf-8"))
    painted = json.load(open(args[1], encoding="utf-8"))
    lo, hi = opt("min-km", 3.0) * 1000.0, opt("max-km", 5.5) * 1000.0
    ww = opt("wrong-way", None)
    ww = float(ww) if ww is not None else None
    count, seconds, overlap = opt("count", 6), opt("seconds", 120.0), opt("overlap", 0.35)
    net = Network(osm, painted, 6.4500, 3.3950)
    cs = CircuitSearch(net, wrong_way=ww)
    loops, took = enumerate_loops(cs, lo, hi, seconds)
    print(f"{len(loops)} loops of {lo / 1000:.1f}-{hi / 1000:.1f} km in {took:.0f} s")
    rated = []
    for cyc in loops:
        d = describe(cs, list(cyc))
        rated.append((score(d, lo, hi), list(cyc), d))
    rated.sort(key=lambda r: -r[0])
    chosen = []
    for s, cyc, d in rated:
        shared = [sum(net.edges[i]["length"] for i in d["edges"] & c[2]["edges"]) / min(d["length"], c[2]["length"])
                  for c in chosen]
        if all(x <= overlap for x in shared):
            chosen.append((s, cyc, d))
        if len(chosen) >= count:
            break
    out_dir = opt("out", None)
    if out_dir:
        os.makedirs(out_dir, exist_ok=True)
    summary = []
    for n, (s, cyc, d) in enumerate(chosen, 1):
        print(f"{n}. {d['length'] / 1000:.2f} km, {d['corners']} corners ({d['hairpins']} hairpins), "
              f"climbs {d['climb']:.0f} m to {d['top']:.0f} m up, {d['wrong'] / 1000:.2f} km against one-way, "
              f"score {s:.1f}: " + ", ".join(d["roads"][:5]))
        summary.append(dict(n=n, length_m=round(d["length"]), corners=d["corners"], hairpins=d["hairpins"],
                            climb_m=round(d["climb"]), top_m=round(d["top"]), roads=d["roads"],
                            edges=[[int(a[0]), bool(a[1])] for a in cyc]))
        if out_dir:
            pts, wids, hs = loop_points(net, cyc)
            k0, bend = pick_start(pts, grid_back=120.0, ahead=100.0)
            pts = np.concatenate([pts[k0:], pts[:k0]])
            wids, hs = wids[k0:] + wids[:k0], hs[k0:] + hs[:k0]
            L = float(np.hypot(*(np.roll(pts, -1, 0) - pts).T).sum())
            area = 0.5 * float(np.sum(pts[:, 0] * np.roll(pts[:, 1], -1) - np.roll(pts[:, 0], -1) * pts[:, 1]))
            route = {
                "name": f"Circuit {n}",
                "direction": "anticlockwise" if area > 0 else "clockwise",
                "length_m": round(L, 1),
                "made_up_links": [],
                "source": "Short circuit chosen by find_circuits.py from the roads the user painted; "
                          "geometry is OpenStreetMap (ODbL).",
                "edges": [[int(a[0]), bool(a[1])] for a in cyc],
                "points": [[round(la, 7), round(lo_, 7), int(w), round(float(hh), 2)] for (la, lo_), w, hh in
                           zip((net.latlon(q) for q in pts), wids, hs)],
            }
            json.dump(route, open(os.path.join(out_dir, f"circuit_{n}.route.json"), "w"), separators=(",", ":"))
    if out_dir:
        json.dump(summary, open(os.path.join(out_dir, "circuits.json"), "w"), indent=1)
    preview = opt("preview", None)
    if preview and chosen:
        from PIL import Image, ImageDraw
        cols = 3
        rows = (len(chosen) + cols - 1) // cols
        W_, H_ = 560, 460
        allp = np.concatenate([e["pts"] for e in net.edges])
        lo_p, hi_p = allp.min(0) - 50, allp.max(0) + 50
        sc = min(W_ / (hi_p[0] - lo_p[0]), (H_ - 60) / (hi_p[1] - lo_p[1]))
        sheet = Image.new("RGB", (W_ * cols, H_ * rows), (255, 255, 255))
        for n, (s, cyc, d) in enumerate(chosen):
            im = Image.new("RGB", (W_, H_), (250, 250, 248))
            dr = ImageDraw.Draw(im)

            def tp(p):
                return [((q[0] - lo_p[0]) * sc, 60 + (hi_p[1] - q[1]) * sc) for q in p]
            for e in net.edges:
                dr.line(tp(e["pts"]), fill=(185, 185, 185), width=2)
            for a in cyc:
                dr.line(tp(net.edges[a[0]]["pts"]), fill=(220, 30, 30), width=5)
            pts, _, _ = loop_points(net, cyc)
            k0, _ = pick_start(pts, grid_back=120.0, ahead=100.0)
            sx, sy = tp([pts[k0]])[0]
            dr.ellipse([sx - 7, sy - 7, sx + 7, sy + 7], fill=(20, 20, 20))
            dr.text((10, 8), f"{n + 1}.  {d['length'] / 1000:.2f} km   {d['corners']} corners   up to {d['top']:.0f} m",
                    fill=(0, 0, 0))
            dr.text((10, 28), ", ".join(d["roads"][:4])[:90], fill=(60, 60, 60))
            dr.rectangle([0, 0, W_ - 1, H_ - 1], outline=(200, 200, 200))
            sheet.paste(im, ((n % cols) * W_, (n // cols) * H_))
        sheet.save(preview)
        print("preview:", preview)


if __name__ == "__main__":
    main()
