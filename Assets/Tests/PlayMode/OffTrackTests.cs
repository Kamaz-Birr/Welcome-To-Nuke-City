using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NukeCity.Race;
using NukeCity.Tracks;
using NukeCity.UI;
using NukeCity.Vehicles;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace NukeCity.Tests
{
    /// <summary>
    /// Off the Lagos Island circuit: a car that leaves the road lands on the
    /// ground wherever it goes over the barrier, never falls out of the world,
    /// and the reset button puts it back on the track. Also the streets (the
    /// sectors), the minimap, sector timing and the barricades.
    /// </summary>
    public class OffTrackTests
    {
        const float FarOut = 1500f;   // a street-level spot at least this far from the middle

        CircuitScene world;
        Track track;
        Vehicle car;
        LapTimer timer;
        Report report;
        float timeScale;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            world = new CircuitScene();
            yield return world.Load();
            track = world.track;
            car = world.car;
            timer = world.timer;
            car.playerControlled = false;
            timeScale = Time.timeScale;
            Time.timeScale = 10f;
            report = new Report("Off track");
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Time.timeScale = timeScale;
            yield return world.Unload();
        }

        [UnityTest]
        [Timeout(900000)]
        public IEnumerator OffTheCircuitAndBack()
        {
            // a street-level stretch far out from the middle, and the highest
            // point of a viaduct, each where the open ground beside it is clear
            // of other roads (so the car lands on the ground, and reset has only
            // one road to go back to)
            int street = -1, viaduct = -1;
            for (int i = 0; i < track.Count; i++)
            {
                Vector3 p = track.points[i];
                if (!ClearBeside(i))
                    continue;
                if (street < 0 && p.y < 0.1f && Mathf.Max(Mathf.Abs(p.x), Mathf.Abs(p.z)) > FarOut)
                    street = i;
                if (p.y > 8f && (viaduct < 0 || p.y > track.points[viaduct].y))
                    viaduct = i;
            }
            report.Info("street-level spot", $"{track.distances[street]:F0} m round the lap, {FromMiddle(street):F0} m from the middle");
            report.Info("viaduct spot", $"{track.distances[viaduct]:F0} m round the lap, {track.points[viaduct].y:F1} m up, {FromMiddle(viaduct):F0} m from the middle");
            report.Info("ground reaches", $"x {track.floorArea.xMin:F0} to {track.floorArea.xMax:F0}, z {track.floorArea.yMin:F0} to {track.floorArea.yMax:F0}");

            foreach (var (i, label) in new[] { (street, "over the barrier at street level"), (viaduct, "off the viaduct") })
            {
                report.Section($"{label}, {track.distances[i]:F0} m round the lap");
                Vector3 spot = Beside(i);
                world.Drop(spot, track.PoseAt(track.distances[i]).rotation);
                float highest = 0f;
                bool landed = false;
                for (int t = 0; t < 4 * 120; t++)
                {
                    yield return new WaitForFixedUpdate();
                    landed |= car.wheels.Any(w => w.grounded);
                    if (landed)
                        highest = Mathf.Max(highest, car.Body.position.y);
                }
                report.Check("bounce after landing: highest it rose again", highest, 0f, 1f, "m");
                report.Check("height after 4 s (resting on the ground)", car.Body.position.y, -0.5f, 2f, "m");
                report.Check("falling speed after 4 s", Mathf.Abs(car.Body.linearVelocity.y), 0f, 0.5f, "m/s");
                yield return ResetAndCheck(i);
            }

            report.Section("Out of the world: the car is put back by itself");
            Vector3 under = track.points[street];
            under.y = -200f;
            world.Drop(under, Quaternion.identity);
            yield return TestWorld.Ticks(0.5f);
            report.Check("below the ground: height above the road after 0.5 s", car.Body.position.y - track.points[street].y, -0.2f, 1.5f, "m");
            report.Check("  ...distance round the lap from where it fell", Mathf.Abs(track.DistanceBetween(street, track.Nearest(car.Body.position))), 0f, 20f, "m");
            var edge = new Vector3(track.floorArea.xMax + 50f, 1f, track.floorArea.center.y);
            world.Drop(edge, Quaternion.identity);
            yield return TestWorld.Ticks(4f);
            int k = track.Nearest(car.Body.position);
            report.Check("past the edge of the ground: height above the road after 4 s", car.Body.position.y - track.points[k].y, -0.2f, 1.5f, "m");
            report.Check("  ...off the centre line", Mathf.Abs(track.LateralOffset(car.Body.position, k)), 0f, track.widths[k] * 0.5f - 1f, "m");

            report.Section("The lap timer after a reset");
            // a stale guess at where the car is, half a lap away, as after a long
            // drive through the city: after a reset the timer must find the car again
            timer.index = track.WrapIndex(street + track.Count / 2);
            world.Drop(Beside(street), track.PoseAt(track.distances[street]).rotation);
            yield return TestWorld.Ticks(1f);
            car.ResetCar();
            yield return TestWorld.Ticks(0.1f);
            report.Check("samples between the timer and the car", Mathf.Abs(track.DistanceBetween(timer.index, track.Nearest(car.Body.position))) / track.Step, 0f, 2f);

            Streets();
            yield return MinimapChecks();
            yield return SectorTiming();
            yield return Barricades();
            report.AssertAllPassed();
        }

        void Streets()
        {
            report.Section("Streets (they stand in for sectors)");
            float covered = 0f, shortest = float.PositiveInfinity;
            int gaps = 0, sameAsNext = 0;
            for (int s = 0; s < track.streets.Count; s++)
            {
                Street here = track.streets[s];
                Street next = track.streets[(s + 1) % track.streets.Count];
                covered += track.StreetLength(s);
                shortest = Mathf.Min(shortest, track.StreetLength(s));
                if (Mathf.Abs(Mathf.Repeat(next.from - here.to + 1f, track.Length) - 1f) > 0.01f)
                    gaps++;
                if (next.name == here.name)
                    sameAsNext++;
            }
            report.Check("streets round the lap", track.streets.Count, 15, 40);
            report.Check("metres the streets cover, less the lap", covered - track.Length, -0.5f, 0.5f, "m");
            report.Check("gaps or overlaps between one street and the next", gaps, 0, 0);
            report.Check("streets with the same name as the next", sameAsNext, 0, 0);
            report.Check("shortest street", shortest, Track.MinStreet, 5000f, "m");
            report.Check("the street over the line runs on into the first (1 = yes)", track.StreetAt(0) == track.StreetAt(track.Count - 1) ? 1f : 0f, 1f, 1f);
            report.Info("over the line", track.streets[track.StreetAt(0)].name);
        }

        IEnumerator MinimapChecks()
        {
            report.Section("Minimap");
            Minimap minimap = world.minimap;
            var panel = new Rect(Vector2.zero, Minimap.MapSize);
            panel.min -= Vector2.one * 0.5f;
            panel.max += Vector2.one * 0.5f;
            int outside = track.points.Count(p => !panel.Contains(minimap.ToMap(p)));
            report.Check("circuit samples drawn outside the map panel", outside, 0, 0);
            report.Check("other painted roads on the map", track.SideRoadLines().Count, 50, 1000);
            Color blue = Minimap.Circuit, green = Minimap.CurrentStreet, grey = Minimap.SideRoad;
            report.Check("the circuit is blue (blue over red and green)", Mathf.Min(blue.b - blue.r, blue.b - blue.g), 0.3f, 1f);
            report.Check("the street the car is on is green (green over red and blue)", Mathf.Min(green.g - green.r, green.g - green.b), 0.3f, 1f);
            report.Check("the other roads are grey (channel spread)", Mathf.Max(grey.r, grey.g, grey.b) - Mathf.Min(grey.r, grey.g, grey.b), 0f, 0.08f);
            // halfway round the lap, the map lights the street the car is on, from
            // its start to its end, and it's the one the lap readout names
            int mid = track.IndexAt(track.Length * 0.5f);
            int expected = track.StreetAt(mid);
            world.Drop(track.points[mid] + Vector3.up * 0.5f, track.PoseAt(track.distances[mid]).rotation);
            timer.FindCar();
            yield return TestWorld.Ticks(0.1f);
            yield return null;
            report.Info("halfway round", $"{track.streets[expected].name}, {track.StreetLength(expected):F0} m long");
            report.Check("street lit up halfway round, less the one the car is on", minimap.street - expected, 0f, 0f);
            report.Check("  ...the one the lap readout names (1 = yes)", track.SectionName(timer.index) == track.streets[minimap.street].name ? 1f : 0f, 1f, 1f);
            Vector2[] lit = minimap.StreetLine(expected);
            Vector2 litFrom = minimap.ToMap(track.points[track.IndexAt(track.streets[expected].from)]);
            Vector2 litTo = minimap.ToMap(track.points[track.IndexAt(track.streets[expected].to)]);
            report.Check("  ...green starts where the street does, px", Vector2.Distance(lit[0], litFrom), 0f, 0.5f);
            report.Check("  ...and ends where it does, px", Vector2.Distance(lit[lit.Length - 1], litTo), 0f, 0.5f);
            world.Drop(track.points[0] + Vector3.up * 0.5f, track.PoseAt(0f).rotation);
            timer.FindCar();
            yield return TestWorld.Ticks(0.1f);
            yield return null;
            report.Check("on the start line, the street over it is lit (1 = yes)", minimap.street == track.StreetAt(track.Count - 1) ? 1f : 0f, 1f, 1f);
            // the marker follows the car: 100 m east should move it 100 m worth of map to the right
            Vector3 at = track.points[0] + Vector3.up * 0.5f;
            Vector2 here = minimap.ToMap(at);
            Vector2 east = minimap.ToMap(at + new Vector3(100f, 0f, 0f));
            report.Check("marker on the start line: px from where the line is drawn", Vector2.Distance(here, minimap.ToMap(track.points[0])), 0f, 0.5f);
            report.Check("100 m east moves the marker right, px", east.x - here.x, 4f, 30f);
            report.Check("  ...and not up or down, px", Mathf.Abs(east.y - here.y), 0f, 0.01f);
            Vector2 north = minimap.ToMap(at + new Vector3(0f, 0f, 100f));
            report.Check("100 m north moves it up the map, px", here.y - north.y, 4f, 30f);
        }

        IEnumerator SectorTiming()
        {
            report.Section("Sector timing: each street is timed");
            RaceHud hud = world.raceHud;
            const int st = 1;
            float stFrom = track.streets[st].from;
            float stLen = track.StreetLength(st);
            float stEnd = stFrom + stLen;
            report.Info("timed street", $"sector {st + 1}, {track.streets[st].name}, {stLen:F0} m");
            var reports = new List<(int street, float time, float delta, bool best)>();
            timer.SectorCompleted += (street, time, delta, best) => reports.Add((street, time, delta, best));

            yield return Glide(stFrom - 12f, stEnd + 12f, 25f);
            var first = ReportFor(reports, st);
            report.Check("first time through at 25 m/s: time, less length / speed", first.time - stLen / 25f, -0.12f, 0.12f, "s");
            report.Check("  ...a best (1 = yes)", first.best ? 1f : 0f, 1f, 1f);
            report.Check("  ...split says BEST (1 = yes)", hud.SplitNote() == "BEST" ? 1f : 0f, 1f, 1f);
            report.Check("street joined partway: splits it reported", reports.Count(r => r.street == 0), 0, 0);
            report.Check("ideal lap before every street has a best", timer.IdealLap(), -1f, -1f, "s");
            reports.Clear();
            yield return Glide(stFrom - 12f, stEnd + 12f, 30f);
            var quicker = ReportFor(reports, st);
            report.Check("again at 30 m/s: against the best, less what it should be", quicker.delta - (stLen / 30f - stLen / 25f), -0.12f, 0.12f, "s");
            report.Check("  ...a new best (1 = yes)", quicker.best ? 1f : 0f, 1f, 1f);
            report.Check("  ...the street's best is now this time, less it", timer.bestSectors[st] - quicker.time, 0f, 0f, "s");
            report.Check("  ...split shows it quicker (1 = starts with -)", hud.SplitNote().StartsWith("-") ? 1f : 0f, 1f, 1f);
            reports.Clear();
            yield return Glide(stFrom - 12f, stEnd + 12f, 20f);
            var slower = ReportFor(reports, st);
            report.Check("at 20 m/s: seconds off the best", slower.delta, 0.5f, 10f, "s");
            report.Check("  ...not a best (1 = yes)", slower.best ? 0f : 1f, 1f, 1f);
            report.Check("  ...the best stays the 30 m/s one, less it", timer.bestSectors[st] - quicker.time, 0f, 0f, "s");
            report.Check("  ...split shows it slower (1 = starts with +)", hud.SplitNote().StartsWith("+") ? 1f : 0f, 1f, 1f);
            reports.Clear();
            yield return Glide(stFrom - 12f, stEnd + 12f, 30f, stFrom + stLen * 0.4f, stFrom + stLen * 0.6f);
            report.Check("off the road partway: time (-1 is no time)", ReportFor(reports, st).time, -1f, -1f, "s");
            report.Check("  ...split says NO TIME (1 = yes)", hud.SplitNote() == "NO TIME" ? 1f : 0f, 1f, 1f);
            reports.Clear();
            yield return Glide(stFrom - 12f, stEnd + 12f, 30f, float.PositiveInfinity, float.NegativeInfinity, stFrom + stLen * 0.5f);
            report.Check("reset partway: time (-1 is no time)", ReportFor(reports, st).time, -1f, -1f, "s");
            reports.Clear();
            yield return Glide(stFrom - 12f, stEnd + 12f, 30f);
            report.Check("clean again after that: time, less length / speed", ReportFor(reports, st).time - stLen / 30f, -0.12f, 0.12f, "s");
            float[] kept = (float[])timer.bestSectors.Clone();
            for (int s = 0; s < timer.bestSectors.Length; s++)
                timer.bestSectors[s] = 10f;
            report.Check("ideal lap with every street at 10 s, less 10 s each", timer.IdealLap() - 10f * track.streets.Count, 0f, 0.001f, "s");
            timer.bestSectors = kept;
        }

        IEnumerator Barricades()
        {
            report.Section("Barricades");
            report.Check("barrier height (low dividers)", Track.WallHeight, 0.5f, 0.8f, "m");
            List<Barricade> breakable = track.barricades.Where(b => b.breakable).ToList();
            List<Barricade> fixedOnes = track.barricades.Where(b => !b.breakable).ToList();
            report.Check("breakable barricades closing roads off the circuit", breakable.Count, 10, 200);
            report.Check("fixed barricades where the paint stops", fixedOnes.Count, 5, 60);
            Vector2 through = Vector2.zero;
            yield return IntoBarricade(breakable[0], 14f, 0.6f, v => through = v);
            report.Check("into a breakable one at 50 km/h: metres past it after 3 s", through.x, 8f, 100f, "m");
            report.Check("  ...speed after", through.y, 4f, 40f, "m/s");
            Vector2 stopped = Vector2.zero;
            yield return IntoBarricade(fixedOnes[0], 14f, 0.6f, v => stopped = v);
            report.Check("into a fixed one at 50 km/h: metres past it after 3 s", stopped.x, -10f, 0f, "m");
        }

        /// <summary>Presses reset and checks the car ends up on the road where it went off, facing round the lap, settled on all four wheels.</summary>
        IEnumerator ResetAndCheck(int i)
        {
            car.ResetCar();
            yield return TestWorld.Ticks(2f);
            int j = track.Nearest(car.Body.position);
            int grounded = car.wheels.Count(w => w.grounded);
            report.Check("after reset: distance round the lap from where it went off", Mathf.Abs(track.DistanceBetween(i, j)), 0f, 20f, "m");
            report.Check($"  ...off the centre line (half the road is {track.widths[j] * 0.5f:F1} m)", Mathf.Abs(track.LateralOffset(car.Body.position, j)), 0f, track.widths[j] * 0.5f - 1f, "m");
            report.Check("  ...height above the road", car.Body.position.y - track.points[j].y, -0.2f, 1f, "m");
            report.Check("  ...facing round the lap (cosine)", Vector3.Dot(car.Body.rotation * Vector3.forward, track.tangents[j]), 0.95f, 1f);
            report.Check("  ...wheels on the road", grounded, 4, 4);
            report.Check("  ...speed", car.Body.linearVelocity.magnitude, 0f, 0.5f, "m/s");
        }

        /// <summary>
        /// Drives at a barricade from 16 m short of it along the road through it,
        /// for 3 s. Reports how far past its line the car got (x) and its speed then (y).
        /// </summary>
        IEnumerator IntoBarricade(Barricade b, float speed, float throttle, System.Action<Vector2> result)
        {
            Vector3 start = b.at - b.along * 16f + Vector3.up * 0.3f;
            if (b.breakable)
            {
                // from the circuit, as a driver comes at it: the run-up starts where
                // the line back from the barricade crosses the circuit's centre line
                // (any further back is the far side of the circuit, behind its barrier)
                float best = float.PositiveInfinity;
                for (int k = 0; k < 61; k++)
                {
                    Vector3 q = b.at - b.along * (k * 0.5f);
                    int i = track.Nearest(q);
                    float off = Mathf.Abs(track.LateralOffset(q, i));
                    if (off < best)
                    {
                        best = off;
                        start = new Vector3(q.x, track.points[i].y + 0.3f, q.z);
                    }
                }
            }
            Quaternion facing = Quaternion.LookRotation(b.along, Vector3.up);
            world.Place(start, facing);
            yield return new WaitForFixedUpdate();
            car.Body.linearVelocity = b.along * speed;
            car.Body.angularVelocity = Vector3.zero;
            foreach (var w in car.wheels)
                w.omega = speed / w.radius;
            car.gear = 3;
            int n = Mathf.RoundToInt(3f / Time.fixedDeltaTime);
            for (int k = 0; k < n; k++)
            {
                car.throttleInput = throttle;
                car.brakeInput = 0f;
                car.handbrakeInput = 0f;
                car.steerInput = 0f;
                yield return new WaitForFixedUpdate();
            }
            result(new Vector2(Vector3.Dot(car.Body.position - b.at, b.along), car.Body.linearVelocity.magnitude));
        }

        /// <summary>25 m out from the road edge, on the right, a metre above the road's height.</summary>
        Vector3 Beside(int i)
        {
            Vector3 spot = track.points[i] + track.rights[i] * (track.widths[i] * 0.5f + 25f);
            spot.y = track.points[i].y + 1f;
            return spot;
        }

        /// <summary>The spot beside sample i is open ground: nothing but the ground below it, and no other part of the circuit nearer to it.</summary>
        bool ClearBeside(int i)
        {
            Vector3 spot = Beside(i);
            if (Mathf.Abs(track.DistanceBetween(i, track.Nearest(spot))) > 12f)
                return false;
            foreach (float dx in new[] { -6f, 0f, 6f })
            {
                foreach (float dz in new[] { -6f, 0f, 6f })
                {
                    Vector3 from = spot + new Vector3(dx, 60f, dz);
                    if (!Physics.Raycast(from, Vector3.down, out RaycastHit hit, 120f, Layers.WorldMask, QueryTriggerInteraction.Ignore)
                        || hit.collider.name != "GroundBody")
                        return false;
                }
            }
            return true;
        }

        /// <summary>
        /// Carries the car along the racing line from s0 to s1 metres round the
        /// lap at `speed`, a tick at a time, as if it were driven there. Between
        /// offFrom and offTo it runs well off to the right of the road; at resetAt
        /// it gets what a reset gives the lap timer.
        /// </summary>
        IEnumerator Glide(float s0, float s1, float speed, float offFrom = float.PositiveInfinity, float offTo = float.NegativeInfinity,
            float resetAt = float.PositiveInfinity)
        {
            car.throttleInput = 0f;
            car.brakeInput = 0f;
            timer.FindCar();
            float s = s0;
            bool wasReset = false;
            while (s < s1)
            {
                int i = track.IndexAt(s);
                float lateral = s >= offFrom && s <= offTo ? track.widths[i] * 0.5f + LapTimer.OffRoad + 2f : 0f;
                Pose pose = track.PoseAt(s, lateral);
                world.Place(pose.position + Vector3.up * 0.4f, pose.rotation);
                if (s >= resetAt && !wasReset)
                {
                    timer.FindCar();
                    wasReset = true;
                }
                yield return new WaitForFixedUpdate();
                s += speed * Time.fixedDeltaTime;
            }
        }

        /// <summary>The split reported for street k, or a time of -2 if it reported none.</summary>
        static (int street, float time, float delta, bool best) ReportFor(List<(int street, float time, float delta, bool best)> reports, int k)
        {
            foreach (var r in reports)
                if (r.street == k)
                    return r;
            return (k, -2f, 0f, false);
        }

        float FromMiddle(int i) => new Vector2(track.points[i].x, track.points[i].z).magnitude;
    }
}
