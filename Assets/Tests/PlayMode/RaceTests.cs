using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NukeCity.Race;
using NukeCity.Tracks;
using NukeCity.Vehicles;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace NukeCity.Tests
{
    /// <summary>
    /// A race on the Obalende Loop: six cars from the grid, two laps, the
    /// player's car driven by an AI driver too, run as fast as the physics
    /// allows. It checks what a player would notice first:
    /// - the lights hold every car, then let them go;
    /// - every car finishes, none stuck or reset, none off the world;
    /// - positions and laps count, and the results come up.
    /// </summary>
    public class RaceTests
    {
        const string CircuitId = "ObalendeLoop";
        const float Limit = 900f;    // seconds of simulated racing before giving up

        CircuitScene world;
        Report report;
        float timeScale;
        float maxDelta;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            RaceSetup.Mode = RaceMode.Race;
            RaceSetup.CircuitId = CircuitId;
            RaceSetup.Laps = 2;
            RaceSetup.Opponents = 5;
            world = new CircuitScene();
            yield return world.Load();
            timeScale = Time.timeScale;
            maxDelta = Time.maximumDeltaTime;
            Time.timeScale = 20f;
            Time.maximumDeltaTime = 0.5f;
            report = new Report("Race");
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Time.timeScale = timeScale;
            Time.maximumDeltaTime = maxDelta;
            RaceSetup.Mode = RaceMode.FreeDrive;
            RaceSetup.CircuitId = null;
            RaceSetup.Laps = 0;
            yield return world.Unload();
        }

        [UnityTest]
        [Timeout(900000)]
        public IEnumerator SixCarsTwoLaps()
        {
            RaceControl race = world.circuit.Race;
            Track track = world.track;
            Assert.IsNotNull(race, "race mode set up no race");
            report.Info("circuit", $"{track.TrackName}, {track.Length / 1000f:F2} km, {race.laps} laps");
            report.Check("cars on the grid", race.entrants.Count, 6, 6);

            // the player's car races too, driven like the others
            var field = race.entrants.Select(e => e.car).ToList();
            var me = world.circuit.car.gameObject.AddComponent<RaceDriver>();
            me.track = track;
            me.car = world.circuit.car;
            me.field = field;
            me.cornerG = 0.86f;

            bool over = false;
            race.RaceOver += () => over = true;

            // the lights: everyone held until they go out
            float heldMoved = 0f;
            var gridSpots = race.entrants.Select(e => e.car.Body.position).ToList();
            while (race.phase != RaceControl.Phase.Racing)
            {
                yield return new WaitForFixedUpdate();
                for (int k = 0; k < race.entrants.Count; k++)
                    heldMoved = Mathf.Max(heldMoved, Vector3.Distance(race.entrants[k].car.Body.position, gridSpots[k]));
            }
            report.Check("most a car crept on the grid before the start", heldMoved, 0f, 0.3f, "m");

            float maxTilt = 0f;
            string tiltWhere = "";
            float lowest = float.MaxValue;
            var log = new List<string>();
            foreach (RaceControl.Entrant e in race.entrants)
            {
                var c = e.car.gameObject.AddComponent<Contacts>();
                c.race = race;
                c.entrant = e;
                c.log = log;
            }
            float t = 0f;
            while (!over && t < Limit)
            {
                yield return new WaitForFixedUpdate();
                t += Time.fixedDeltaTime;
                foreach (RaceControl.Entrant e in race.entrants)
                {
                    float tilt = CircuitScene.TiltDeg(e.car);
                    if (tilt > maxTilt)
                    {
                        maxTilt = tilt;
                        tiltWhere = $"{e.name} at {track.distances[Mathf.Max(e.index, 0)]:F0} m, lap {e.lap + 1}, {e.car.SpeedKmh:F0} km/h";
                    }
                    lowest = Mathf.Min(lowest, e.car.Body.position.y);
                }
            }
            report.Info("most tilt", tiltWhere);
            foreach (RaceControl.Entrant e in race.entrants)
            {
                RaceDriver d = e.isPlayer ? me : e.driver;
                if (d != null && d.resets > 0)
                    report.Info($"  {e.name} ({e.carName}) reset at", string.Join(", ", d.resetAt.Select(m => $"{m:F0} m")));
                if (!e.finished)
                    report.Info($"  {e.name} unfinished", $"lap {e.lap + 1}, {track.distances[Mathf.Max(e.index, 0)]:F0} m, {e.car.SpeedKmh:F0} km/h");
            }
            report.Info("contacts (first 25)", log.Count);
            foreach (string line in log.Take(25))
                report.Info("  ", line);

            report.Section("The race");
            report.Expect("the results came up", over);
            int finished = race.entrants.Count(e => e.finished);
            report.Check("cars that finished", finished, 6, 6);
            int resets = race.entrants.Sum(e => e.driver != null ? e.driver.resets : 0) + me.resets;
            report.Check("times a car had to be reset (stuck or spun)", resets, 0, 1);
            report.Check("most any car tilted", maxTilt, 0f, 25f, "°");
            report.Check("lowest any car went (below the world is -30 m)", lowest, -1f, 20f, "m");
            RaceControl.Entrant winner = race.order[0];
            float avg = (float)(race.laps * track.Length / winner.finishTime) * 3.6f;
            report.Check("winner's average speed", avg, 50f, 160f, "km/h");
            report.Info("winner", $"{winner.name}, {LapTimer.FormatTime(winner.finishTime)}, best lap {LapTimer.FormatTime(winner.bestLap)}");
            var positions = race.order.Select(e => e.position).ToList();
            report.Expect("positions are 1 to 6, once each", positions.SequenceEqual(Enumerable.Range(1, 6)));
            report.Expect("laps counted: every finisher completed both", race.entrants.Where(e => e.finished).All(e => e.lap >= race.laps));
            for (int k = 0; k < race.order.Count; k++)
            {
                RaceControl.Entrant e = race.order[k];
                report.Info($"  {e.position}. {e.name} ({e.carName})", $"{LapTimer.FormatTime(e.finishTime)}  best {LapTimer.FormatTime(e.bestLap)}");
            }
            float spread = (float)(race.order[race.order.Count - 1].finishTime - winner.finishTime);
            report.Check("first to last at the flag", spread, 0.5f, 60f, "s");

            Debug.Log(report);
            report.AssertAllPassed();
        }

        /// <summary>Notes each time a car hits another car or the scenery hard: who, what, where.</summary>
        class Contacts : MonoBehaviour
        {
            public RaceControl race;
            [System.NonSerialized] public RaceControl.Entrant entrant;
            [System.NonSerialized] public List<string> log;

            void OnCollisionEnter(Collision c)
            {
                float hit = c.relativeVelocity.magnitude;
                var other = c.collider.GetComponentInParent<Vehicle>();
                if (other == null && hit < 4f)
                    return;
                string what = other != null ? race.entrants.FirstOrDefault(e => e.car == other)?.name ?? other.name : c.collider.name;
                log.Add($"{race.raceTime:F1} s {entrant.name} ({entrant.carName}) hit {what} at {hit * 3.6f:F0} km/h, {race.track.distances[Mathf.Max(entrant.index, 0)]:F0} m");
            }
        }
    }
}
