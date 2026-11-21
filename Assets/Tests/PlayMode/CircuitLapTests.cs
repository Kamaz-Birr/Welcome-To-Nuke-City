using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using NukeCity.Race;
using NukeCity.Tracks;
using NukeCity.Vehicles;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace NukeCity.Tests
{
    /// <summary>
    /// A lap of the Lagos Island circuit: the autopilot drives one lap from the
    /// grid and the test checks the track and the drive. A lap is about ten
    /// minutes of simulated driving, run as fast as the physics allows.
    ///
    /// It proves the circuit is drivable end to end (no gaps, steps, kinks or
    /// crests that throw the car off), that its length matches the OSM route,
    /// and that the lap timer counts. Lap time here is the autopilot's, which is
    /// tidy rather than quick.
    /// </summary>
    public class CircuitLapTests
    {
        const float Limit = 2400f;   // seconds of simulated driving before giving up

        CircuitScene world;
        Report report;
        float timeScale;
        float maxDelta;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            world = new CircuitScene();
            yield return world.Load();
            timeScale = Time.timeScale;
            maxDelta = Time.maximumDeltaTime;
            Time.timeScale = 100f;
            Time.maximumDeltaTime = 0.5f;
            report = new Report("Circuit");
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Time.timeScale = timeScale;
            Time.maximumDeltaTime = maxDelta;
            yield return world.Unload();
        }

        [UnityTest]
        [Timeout(1800000)]
        public IEnumerator AutopilotLap()
        {
            Track track = world.track;
            Vehicle car = world.car;
            LapTimer timer = world.timer;

            report.Section("Track");
#if UNITY_EDITOR
            var route = JObject.Parse(AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Tracks/LagosIsland/route.json").text);
            // smoothing rounds off the junction corners, which takes a little off the OSM length
            report.Check("length vs OSM route", track.Length / (float)route["length_m"], 0.98f, 1.005f);
#endif
            report.Info("length", $"{track.Length / 1000f:F3} km");
            report.Info("road width", $"{track.widths.Min():F1} to {track.widths.Max():F1} m");

            var pilot = world.circuit.gameObject.AddComponent<Autopilot>();
            pilot.track = track;
            pilot.car = car;
            // every street's split: its time, and the lap clock when it was reported
            var splits = new List<float>();
            var clockAtSplit = new List<float>();
            var noTime = new List<int>();
            timer.SectorCompleted += (street, split, delta, best) =>
            {
                if (split < 0f)
                    noTime.Add(street);
                else
                {
                    splits.Add(split);
                    clockAtSplit.Add((float)timer.lapTime);
                }
            };

            float t = 0f, dt = Time.fixedDeltaTime;
            float worstEdge = float.NegativeInfinity;
            string worstEdgeAt = "";
            float air = 0f, worstAir = 0f, worstTilt = 0f, stuck = 0f, worstStuck = 0f, top = 0f;
            string stuckAt = "", airAt = "", tiltAt = "";
            int hits = 0;
            var hitAt = new List<float>();
            bool nearWall = false;
            while (t < Limit && timer.lap < 1)
            {
                yield return new WaitForFixedUpdate();
                t += dt;
                int i = pilot.index;
                if (i < 0)
                    continue;
                float edge = Mathf.Abs(track.LateralOffset(car.Body.position, i)) - track.widths[i] * 0.5f;
                if (edge > worstEdge)
                {
                    worstEdge = edge;
                    worstEdgeAt = $"{track.distances[i]:F0} m ({track.SectionName(i)})";
                }
                bool touching = edge > -0.95f;
                if (touching && !nearWall)
                {
                    hits++;
                    hitAt.Add(track.distances[i]);
                }
                nearWall = touching;
                int grounded = car.wheels.Count(w => w.grounded);
                air = grounded == 0 ? air + dt : 0f;
                if (air > worstAir)
                {
                    worstAir = air;
                    airAt = $"{track.distances[i]:F0} m ({track.SectionName(i)}), {car.SpeedKmh:F0} km/h";
                }
                float tiltNow = CircuitScene.TiltDeg(car);
                if (tiltNow > worstTilt)
                {
                    worstTilt = tiltNow;
                    tiltAt = $"{track.distances[i]:F0} m ({track.SectionName(i)}), {car.SpeedKmh:F0} km/h, {track.LateralOffset(car.Body.position, i):F1} m off centre";
                }
                top = Mathf.Max(top, car.SpeedKmh);
                if (timer.running && car.SpeedKmh < 3f)
                {
                    stuck += dt;
                    if (stuck > worstStuck && stuckAt == "" && stuck > 1f)
                        stuckAt = $"{track.distances[i]:F0} m ({track.SectionName(i)}): gear {car.GearLabel}, {car.engineRpm:F0} rpm, " +
                            $"throttle {car.throttleInput:F2}, brake {car.brakeInput:F2}, steer {car.steerInput:+0.00;-0.00}, plan {pilot.plan[i]:F1} m/s, " +
                            $"{track.LateralOffset(car.Body.position, i):F1} m off centre, height {car.Body.position.y:F1}";
                    worstStuck = Mathf.Max(worstStuck, stuck);
                }
                else
                {
                    stuck = 0f;
                }
            }

            report.Section("A lap on the autopilot");
            report.Check("laps completed", timer.lap, 1, 1);
            report.Check("lap time", timer.lap > 0 ? timer.lastLap : t, 400f, 1500f, "s");
            report.Info("lap time", LapTimer.FormatTime(timer.lastLap));
            report.Info("average speed", $"{track.Length / Mathf.Max(timer.lastLap, 1f) * 3.6f:F0} km/h");
            report.Info("top speed", $"{top:F0} km/h");
            // Parts of the lap are single-lane streets 5 m wide, 1.7 m either side
            // of the car: the autopilot touches a barrier there now and then (and
            // slides along it, as the barrier checks below show). What these catch
            // is a car thrown off by the track, which the air, tilt and stuck
            // checks back up.
            report.Check("closest to a barrier (car edge past road edge)", worstEdge + 0.83f, -2f, 0.3f, "m");
            report.Info("  where", worstEdgeAt);
            report.Check("times brushing a barrier", hits, 0, 12);
            if (hits > 0)
                report.Info("  at", string.Join(", ", hitAt.Select(v => $"{v:F0} m")));
            report.Check("longest time with all four wheels in the air", worstAir, 0f, 0.15f, "s");
            report.Info("  where", airAt);
            report.Check("most the car tilted", worstTilt, 0f, 12f, "°");
            report.Info("  where", tiltAt);
            report.Check("longest time stopped once racing", worstStuck, 0f, 1f, "s");
            report.Check("times the autopilot had to reset the car", pilot.resets, 0, 0);
            if (pilot.resets > 0)
                report.Info("  at", string.Join(", ", pilot.resetAt.Select(v => $"{v:F0} m")));
            if (stuckAt != "")
                report.Info("  stopped at", stuckAt);

            report.Section("Sectors: the streets of the lap");
            // all but the street the grid is on, which the car joined partway
            report.Check("streets timed", splits.Count, track.streets.Count - 1, track.streets.Count - 1);
            report.Check("streets with no time", noTime.Count, 0, 0);
            if (noTime.Count > 0)
                report.Info("  which", string.Join(", ", noTime.Select(k => track.streets[k].name)));
            if (splits.Count > 1)
            {
                float total = splits.Sum();
                float span = clockAtSplit[clockAtSplit.Count - 1] - (clockAtSplit[0] - splits[0]);
                report.Check("splits added up, less the time they span", total - span, -0.01f, 0.01f, "s");
                report.Info("quickest and slowest split", $"{splits.Min():F3} s, {splits.Max():F3} s");
            }

            Object.Destroy(pilot);
            yield return new WaitForFixedUpdate();
            car.playerControlled = false;
            Time.timeScale = 10f;
            report.Section("Barriers: a car that hits one slides along it");
            foreach (var (raised, label) in new[] { (false, "street level"), (true, "on the viaduct") })
            {
                float s = WallStretch(track, raised);
                Vector2 glance = Vector2.zero;
                yield return IntoWall(track, car, s, 15f, 25f, 0.6f, 0f, 3f, v => glance = v);
                report.Check($"glancing hit at 90 km/h, {label}: lowest speed after", glance.x, 15f, 30f, "m/s");
                report.Check("  ...and most it tilted", glance.y, 0f, 10f, "°");
                Vector2 ride = Vector2.zero;
                yield return IntoWall(track, car, s, 6f, 19f, 1f, 0.35f, 4f, v => ride = v);
                report.Check($"steering into the wall, {label}: lowest speed", ride.x, 10f, 30f, "m/s");
                report.Check("  ...and most it tilted", ride.y, 0f, 10f, "°");
            }
            report.AssertAllPassed();
        }

        /// <summary>A straight, two-lane-or-wider stretch with an unbroken barrier on the right for 120 m: at street level, or raised on a viaduct.</summary>
        static float WallStretch(Track track, bool raised)
        {
            int n = track.Count;
            for (int i = 0; i < n; i += 5)
            {
                bool ok = true;
                for (int k = -10; k < 50 && ok; k++)
                {
                    int j = track.WrapIndex(i + k);
                    bool high = track.points[j].y > 5f;
                    if (high != raised || track.widths[j] < 7.5f || (track.walls[j] & 2) == 0)
                        ok = false;
                    else if (Mathf.Abs(Vector3.Dot(track.tangents[j], track.rights[track.WrapIndex(i)])) > 0.12f)
                        ok = false;
                }
                if (ok)
                    return track.distances[i];
            }
            return 500f;
        }

        /// <summary>
        /// Points the car at the right-hand barrier and drives on. Reports the
        /// lowest speed once it has hit (x) and the most it tilted (y).
        /// </summary>
        IEnumerator IntoWall(Track track, Vehicle car, float s, float angle, float speed, float throttle, float steer, float seconds,
            System.Action<Vector2> result)
        {
            int i = track.IndexAt(s);
            Pose pose = track.PoseAt(s, track.widths[i] * 0.5f - 3f);
            Quaternion rot = Quaternion.AngleAxis(angle, Vector3.up) * pose.rotation;   // turned right, towards the wall
            world.Place(pose.position + Vector3.up * 0.05f, rot);
            yield return new WaitForFixedUpdate();
            car.Body.linearVelocity = rot * Vector3.forward * speed;
            car.Body.angularVelocity = Vector3.zero;
            foreach (var w in car.wheels)
                w.omega = speed / w.radius;
            car.gear = 3;
            float t = 0f, lowest = float.PositiveInfinity, tilt = 0f;
            while (t < seconds)
            {
                car.throttleInput = throttle;
                car.steerInput = steer;
                car.brakeInput = 0f;
                yield return new WaitForFixedUpdate();
                t += Time.fixedDeltaTime;
                if (t > 0.5f)
                    lowest = Mathf.Min(lowest, car.Body.linearVelocity.magnitude);
                tilt = Mathf.Max(tilt, CircuitScene.TiltDeg(car));
            }
            result(new Vector2(lowest, tilt));
        }
    }
}
