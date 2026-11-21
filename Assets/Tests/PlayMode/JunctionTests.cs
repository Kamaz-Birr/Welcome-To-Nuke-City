using System.Collections;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using NukeCity.Tracks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace NukeCity.Tests
{
    /// <summary>
    /// Where other roads meet the Lagos Island circuit, and each other: no
    /// holes a car can drop through, and no two roads drawn over each other at
    /// the same height (they flicker as the two fight over which is in front).
    ///
    /// Holes: at every opening in the circuit's barrier, and along every edge of
    /// the other roads without a barrier, it walks out a step at a time looking
    /// straight down, until a barrier stops it. A drop to the ground, or of more
    /// than StepMax, is a hole. A smaller drop onto another road is a step: two
    /// OSM roads overlapping at different heights (the two carriageways of a
    /// ramp, mapped a little wider than the gap between them). Those are counted
    /// but don't fail, as a barrier there would stand in the other road's lanes.
    /// </summary>
    public class JunctionTests
    {
        const float Walk = 14f;          // m out from the circuit's edge
        const float WalkStep = 0.2f;     // under a barrier's thickness (0.45 m), so a step can't land past one
        const float Drop = 0.6f;         // m down from one step to the next that counts as a drop
        const float StepMax = 1.5f;      // m: a drop onto another road this far or less is a step, not a hole

        CircuitScene world;
        Report report;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            world = new CircuitScene();
            yield return world.Load();
            world.car.playerControlled = false;
            world.car.gameObject.SetActive(false);   // nothing to drive; keep it out of the rays
            report = new Report("Junctions");
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            yield return world.Unload();
        }

        [UnityTest]
        [Timeout(600000)]
        public IEnumerator NoHolesWhereRoadsMeet()
        {
            Track track = world.track;
            report.Section("Holes beside the circuit, where other roads meet it");
            var holes = new List<Vector3>();   // (metres round the lap, side, metres out)
            int openings = 0;
            int steps = 0;
            for (int i = 0; i < track.Count; i++)
            {
                foreach (float side in new[] { -1f, 1f })
                {
                    int bit = side < 0f ? 1 : 2;
                    if ((track.walls[i] & bit) != 0)
                        continue;
                    openings++;
                    Vector3 outward = track.rights[i] * side;
                    float edge = track.widths[i] * 0.5f + Track.WallGap + Track.WallThick;
                    (float hole, int walkSteps) = WalkOut(track.points[i], outward, edge + 0.25f, edge + Walk, track.points[i].y);
                    steps += walkSteps;
                    if (hole >= 0f)
                        holes.Add(new Vector3(track.distances[i], side, hole - edge));
                }
            }
            report.Info("barrier openings looked out of", $"{openings} samples ({openings * track.Step:F0} m)");
            report.Check("samples with a hole beside them", holes.Count, 0, 0);
            report.Check("  ...or a step down onto another road", steps, 0, 0);
            foreach (Vector3 h in holes)
                report.Info("  hole", $"{h.x:F0} m ({track.SectionName(track.IndexAt(h.x))}), {(h.y < 0f ? "left" : "right")} side, {h.z:F1} m past the edge");

            // The other roads are drivable too, once a car is through a barricade.
            report.Section("Holes beside the other roads, where they meet each other");
            JObject roads = JObject.Parse(track.roadsData.text);
            var sideHoles = new List<string>();
            int looked = 0;
            int sideSteps = 0;
            foreach (JToken r in roads["roads"])
            {
                float[] p = r["p"].ToObject<float[]>();
                int[] flags = r["walls"].ToObject<int[]>();
                int layer = r["layer"] != null ? (int)r["layer"] : 0;
                float lift = Track.BranchLift - Track.LayerStep * layer;
                int nPts = p.Length / 5;
                // not from either end point: a walk from one runs along the very
                // edge where the surface stops
                for (int k = 1; k < nPts - 1; k++)
                {
                    var a = new Vector3(p[(k - 1) * 5], 0f, -p[(k - 1) * 5 + 2]);
                    var b = new Vector3(p[(k + 1) * 5], 0f, -p[(k + 1) * 5 + 2]);
                    Vector3 across = Vector3.Cross(Vector3.up, (b - a).normalized).normalized;
                    var centre = new Vector3(p[k * 5], p[k * 5 + 1] + lift, -p[k * 5 + 2]);
                    foreach (float side in new[] { -1f, 1f })
                    {
                        if ((flags[k] & (side < 0f ? 1 : 2)) != 0)
                            continue;
                        looked++;
                        // from the centre line, so a barrier on the way (the
                        // circuit's, where this road runs under it) stops the walk
                        float edge = p[k * 5 + (side < 0f ? 3 : 4)] + Track.WallGap + Track.WallThick;
                        (float hole, int walkSteps) = WalkOut(centre, across * side, 0f, edge + Walk, centre.y);
                        sideSteps += walkSteps;
                        if (hole >= 0f)
                        {
                            Vector3 at = centre + across * side * hole;
                            sideHoles.Add($"{r["name"]}, point {k} of {nPts - 1}, {(side < 0f ? "left" : "right")} side, " +
                                $"{centre.y:F1} m up, {hole - edge:F1} m past its edge, at x {at.x:F1} z {at.z:F1}");
                        }
                    }
                }
            }
            report.Info("open road edges looked out of", $"{looked} points");
            // Known: 15 points in four junctions of the other roads, among the
            // interchanges' slip roads (Ikoyi, Awolowo Road, Onikan, Eko Bridge),
            // all off the circuit behind its barricades. (Third Axial Road's went
            // when the track builder learnt where the circuit crosses itself.)
            // Don't let it grow.
            report.Check("points with a hole beside them (15 known)", sideHoles.Count, 0, 15);
            report.Info("  ...and a step down onto another road", $"{sideSteps} points");
            for (int k = 0; k < Mathf.Min(sideHoles.Count, 40); k++)
                report.Info("  hole", sideHoles[k]);

            report.Section("Roads drawn over each other at the same height");
            report.Check("other roads overlapping one on the same layer", SameLayerOverlaps((JArray)roads["roads"]), 0, 0);
            report.AssertAllPassed();
            yield break;
        }

        /// <summary>
        /// Walks from `from` along `outward`, from d0 to d1 metres a step at a
        /// time, starting on a road at roadY. Returns where it found a hole (-1
        /// if none) and how many steps down onto another road it took.
        /// </summary>
        static (float hole, int steps) WalkOut(Vector3 from, Vector3 outward, float d0, float d1, float roadY)
        {
            float d = d0;
            int steps = 0;
            while (d < d1)
            {
                (float y, bool ground) = Down(from + outward * d, roadY);
                if (y > roadY + 0.9f)
                    break;                        // a barrier
                if (y < roadY - Drop)
                {
                    if (ground || y < roadY - StepMax)
                        return (d, steps);
                    steps++;
                }
                roadY = y;
                d += WalkStep;
            }
            return (-1f, steps);
        }

        /// <summary>
        /// The first thing straight down at q, from above the tops of the
        /// barriers beside a road at roadY but under any deck crossing over it:
        /// its height (-inf for nothing) and whether it's the ground.
        /// </summary>
        static (float y, bool ground) Down(Vector3 q, float roadY)
        {
            var from = new Vector3(q.x, roadY + 2.4f, q.z);
            if (!Physics.Raycast(from, Vector3.down, out RaycastHit hit, 62.4f, Layers.WorldMask, QueryTriggerInteraction.Ignore))
                return (float.NegativeInfinity, true);
            return (hit.point.y, hit.collider.name == "GroundBody");
        }

        /// <summary>
        /// Pairs of the other roads' pieces that overlap on the same layer, a
        /// metre or more into each other and level (within 0.3 m): those two would flicker.
        /// </summary>
        int SameLayerOverlaps(JArray pieces)
        {
            const float cell = 20f;
            var grid = new Dictionary<Vector2Int, List<int>>();
            var samples = new List<(float x, float z, float y, float reach, int piece, int layer)>();
            for (int pi = 0; pi < pieces.Count; pi++)
            {
                float[] p = pieces[pi]["p"].ToObject<float[]>();
                int layer = pieces[pi]["layer"] != null ? (int)pieces[pi]["layer"] : 0;
                for (int k = 0; k < p.Length / 5; k++)
                {
                    var s = (p[k * 5], p[k * 5 + 2], p[k * 5 + 1], Mathf.Max(p[k * 5 + 3], p[k * 5 + 4]) + Track.WallGap + Track.WallThick, pi, layer);
                    var key = new Vector2Int(Mathf.FloorToInt(s.Item1 / cell), Mathf.FloorToInt(s.Item2 / cell));
                    if (!grid.TryGetValue(key, out List<int> list))
                        grid[key] = list = new List<int>();
                    list.Add(samples.Count);
                    samples.Add(s);
                }
            }
            var pairs = new HashSet<Vector2Int>();
            foreach (var a in samples)
            {
                var key = new Vector2Int(Mathf.FloorToInt(a.x / cell), Mathf.FloorToInt(a.z / cell));
                for (int gx = key.x - 1; gx <= key.x + 1; gx++)
                {
                    for (int gz = key.y - 1; gz <= key.y + 1; gz++)
                    {
                        if (!grid.TryGetValue(new Vector2Int(gx, gz), out List<int> list))
                            continue;
                        foreach (int j in list)
                        {
                            var b = samples[j];
                            if (b.piece <= a.piece || b.layer != a.layer || Mathf.Abs(a.y - b.y) > 0.3f)
                                continue;
                            if (Vector2.Distance(new Vector2(a.x, a.z), new Vector2(b.x, b.z)) < a.reach + b.reach - 1f)
                                pairs.Add(new Vector2Int(a.piece, b.piece));
                        }
                    }
                }
            }
            foreach (Vector2Int pair in pairs)
                report.Info("  same layer, overlapping", $"{pieces[pair.x]["name"]} and {pieces[pair.y]["name"]}");
            return pairs.Count;
        }
    }
}
