using System.Collections;
using System.Collections.Generic;
using NukeCity.Vehicles;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace NukeCity.Tests
{
    /// <summary>
    /// Drives every car in the pool through fixed manoeuvres on a flat floor and
    /// checks the results are physically plausible for that car. Run it after
    /// touching the vehicle model or a car's tuning: it catches the kind of bug
    /// where the car still drives but the physics has quietly gone wrong.
    ///
    /// The ranges are "plausible for this car" (its power, weight, tyres and
    /// drive, GDDs/Car Pool.md), wide on purpose: they are not targets. Tuning
    /// the feel needs a human in the seat.
    /// </summary>
    public class HandlingTests
    {
        /// <summary>What's plausible for one car.</summary>
        public class Bands
        {
            public float to100Min, to100Max;          // s
            public float brakeMin = 28f, brakeMax = 50f;   // m from 100 km/h
            public float decelMin = 0.75f, decelMax = 1.3f;   // g
            public float limitMin = 0.85f, limitMax = 1.3f;   // peak lateral g
            public float maxSlip = 15f;               // deg, lift-off turn-in at 70 km/h
            public float launchDrift = 2f;            // deg of heading under full power
            public float brakeDrift = 2f;             // deg of heading under full braking
            public float straightSlip = 4f;           // deg, full throttle down a straight with small corrections
        }

        static readonly Dictionary<string, Bands> Cars = new Dictionary<string, Bands>
        {
            ["NukeHatch"] = new Bands { to100Min = 5.5f, to100Max = 9.5f },
            ["LagoonRay"] = new Bands { to100Min = 3.5f, to100Max = 7f, brakeMax = 55f, decelMin = 0.7f, decelMax = 1.2f, limitMin = 0.75f, limitMax = 1.2f, maxSlip = 30f, launchDrift = 4f, brakeDrift = 4f },
            ["HarmattanT2"] = new Bands { to100Min = 2.8f, to100Max = 5.5f, decelMax = 1.35f },
            ["IkoyiGT"] = new Bands { to100Min = 3.5f, to100Max = 7f, brakeMax = 52f, maxSlip = 18f, launchDrift = 3f },
            ["SurulereTurbo"] = new Bands { to100Min = 3.3f, to100Max = 6.5f, brakeMax = 52f, limitMin = 0.8f, maxSlip = 20f },
            ["OkadaR9"] = new Bands { to100Min = 3f, to100Max = 6f, brakeMin = 25f, brakeMax = 46f, decelMin = 0.85f, decelMax = 1.45f, limitMin = 0.95f, limitMax = 1.45f },
        };

        public static IEnumerable<string> CarIds => Cars.Keys;

        Vehicle car;
        GameObject floor;
        Report report;
        Bands bands;
        float timeScale;
        float volume;

        [SetUp]
        public void SetUp()
        {
            timeScale = Time.timeScale;
            volume = AudioListener.volume;
            AudioListener.volume = 0f;   // ten engines at ten times speed: not for listening
            Time.timeScale = 10f;   // the same physics steps, ten times faster
            floor = TestWorld.Floor();
        }

        [TearDown]
        public void TearDown()
        {
            Time.timeScale = timeScale;
            AudioListener.volume = volume;
            if (car != null)
                Object.Destroy(car.gameObject);
            Object.Destroy(floor);
        }

        [UnityTest]
        [Timeout(300000)]
        public IEnumerator HandlingIsPlausible([ValueSource(nameof(CarIds))] string carId)
        {
            bands = Cars[carId];
            // Not player controlled, or the (empty) keyboard would overwrite the
            // scripted controls every tick and the test would measure nothing.
            car = TestWorld.Car(new Vector3(0f, 0.05f, 0f), playerControlled: false, carId);
            report = new Report("Handling: " + carId);
            yield return Settle();
            yield return LaunchAndBrake();
            yield return StraightUnderPower();
            yield return SteadyCorner();
            yield return LimitCorner();
            yield return Reverse();
            report.AssertAllPassed();
        }

        // ------------------------------------------------------------------
        // Manoeuvres

        IEnumerator Settle()
        {
            report.Section("Settle on the springs");
            Controls();
            yield return TestWorld.Ticks(3f);
            float total = 0f, front = 0f, compression = 0f;
            foreach (var w in car.wheels)
            {
                total += w.normalLoad;
                compression += w.compression;
                if (w.isFront)
                    front += w.normalLoad;
            }
            float frontZ = car.wheels[0].restPosition.z, rearZ = car.wheels[2].restPosition.z;
            float designShare = (car.centreOfMass.z - rearZ) / (frontZ - rearZ);
            report.Check("spring load / weight", total / (car.Body.mass * TestWorld.Gravity), 0.98f, 1.02f);
            report.Check($"front weight share (designed {designShare:P0})", front / total, designShare - 0.04f, designShare + 0.04f);
            // sitting at the modelled ride height: squeezed by about the droop
            report.Check("mean compression", compression / 4f, 0.75f * car.travelDown, 1.3f * car.travelDown, "m");
            report.Check("speed at rest", car.Body.linearVelocity.magnitude, 0f, 0.02f, "m/s");
            Vector3 start = car.Body.position;
            yield return TestWorld.Ticks(2f);
            report.Check("creep over 2 s, no input", Vector3.Distance(car.Body.position, start), 0f, 0.02f, "m");
        }

        IEnumerator LaunchAndBrake()
        {
            report.Section("Full throttle from standstill, then full brake");
            float heading = TestWorld.Yaw(car);
            Controls(1f);
            float dt = Time.fixedDeltaTime;
            float t = 0f, t60 = -1f, maxDrift = 0f;
            while (car.SpeedKmh < 100f && t < 30f)
            {
                yield return new WaitForFixedUpdate();
                t += dt;
                if (t60 < 0f && car.SpeedKmh >= 60f)
                    t60 = t;
                maxDrift = Mathf.Max(maxDrift, Mathf.Abs(TestWorld.AngleDifference(heading, TestWorld.Yaw(car))));
            }
            report.Check("0-60 km/h", t60, bands.to100Min * 0.35f, bands.to100Max * 0.75f, "s");
            report.Check("0-100 km/h", t, bands.to100Min, bands.to100Max, "s");
            report.Info("gear at 100 km/h", car.GearLabel);
            report.Check("heading drift under power", Mathf.Rad2Deg * maxDrift, 0f, bands.launchDrift, "deg");

            float from = car.SpeedKmh;
            Vector3 start = car.Body.position;
            heading = TestWorld.Yaw(car);
            maxDrift = 0f;
            t = 0f;
            Controls(0f, 1f);
            while (car.Body.linearVelocity.magnitude > 0.3f && t < 15f)
            {
                yield return new WaitForFixedUpdate();
                t += dt;
                maxDrift = Mathf.Max(maxDrift, Mathf.Abs(TestWorld.AngleDifference(heading, TestWorld.Yaw(car))));
            }
            float distance = Vector3.Distance(car.Body.position, start);
            float v0 = from / 3.6f;
            report.Check($"braking distance from {Mathf.RoundToInt(from)} km/h", distance, bands.brakeMin, bands.brakeMax, "m");
            report.Check("mean deceleration", v0 * v0 / (2f * distance) / TestWorld.Gravity, bands.decelMin, bands.decelMax, "g");
            report.Check("heading drift under braking", Mathf.Rad2Deg * maxDrift, 0f, bands.brakeDrift, "deg");
            Controls();
            yield return TestWorld.Ticks(1f);
        }

        IEnumerator StraightUnderPower()
        {
            report.Section("Full throttle down a straight from 40 km/h, with small steering corrections");
            yield return HoldSpeed(40f, 0f, 6f, 0f, null);
            float dt = Time.fixedDeltaTime;
            float t = 0f, maxSlip = 0f, maxYawRate = 0f;
            while (t < 16f && car.SpeedKmh < 240f)
            {
                // A thumb on a stick: never quite centred, and a quick flick now
                // and then (a quarter of the stick's travel, after the pad's curve).
                float steer = 0.05f * Mathf.Sin(2f * Mathf.PI * 0.7f * t);
                if (t > 2f && t < 2.25f)
                    steer += 0.15f;
                if (t > 5f && t < 5.25f)
                    steer -= 0.15f;
                if (t > 9f && t < 9.25f)
                    steer += 0.15f;
                Controls(1f, 0f, steer);
                yield return new WaitForFixedUpdate();
                t += dt;
                maxSlip = Mathf.Max(maxSlip, Mathf.Abs(TestWorld.SideslipDeg(car)));
                maxYawRate = Mathf.Max(maxYawRate, Mathf.Abs(car.Body.angularVelocity.y));
            }
            report.Info("reached", $"{car.SpeedKmh:F0} km/h in {t:F1} s, gear {car.GearLabel}");
            report.Info("peak yaw rate", $"{maxYawRate:F2} rad/s");
            report.Check("peak sideslip (no tail-out)", maxSlip, 0f, bands.straightSlip, "deg");
            yield return Stop();
        }

        IEnumerator SteadyCorner()
        {
            report.Section("Steady cornering at 60 km/h, light steering");
            yield return HoldSpeed(60f, 0f, 8f, 0f, null);
            var samples = new Samples();
            yield return HoldSpeed(60f, 0.15f, 8f, 4f, samples);
            report.Check("lateral acceleration", samples.LateralG, 0.3f, 0.95f, "g");
            report.Check("sideslip", samples.maxSlip, 0f, 5f, "deg");
            report.Check("yaw rate wobble", samples.yawMax - samples.yawMin, 0f, 0.05f, "rad/s");
            yield return Stop();
        }

        IEnumerator LimitCorner()
        {
            report.Section("At the limit: 70 km/h, lift off and turn in hard");
            yield return HoldSpeed(70f, 0f, 10f, 0f, null);
            Controls(0f, 0f, 0.6f);
            float peak = 0f, maxSlip = 0f, t = 0f;
            float dt = Time.fixedDeltaTime;
            while (t < 3f)
            {
                yield return new WaitForFixedUpdate();
                t += dt;
                if (t > 0.5f)
                {
                    // Measured acceleration, not yaw rate x speed: during turn-in
                    // the car rotates faster than its path does, and that
                    // shortcut overshoots.
                    peak = Mathf.Max(peak, Mathf.Abs(car.LateralG));
                }
                maxSlip = Mathf.Max(maxSlip, Mathf.Abs(TestWorld.SideslipDeg(car)));
            }
            report.Check("peak lateral acceleration", peak, bands.limitMin, bands.limitMax, "g");
            report.Check("peak sideslip (no spin)", maxSlip, 0f, bands.maxSlip, "deg");
            yield return Stop();
        }

        IEnumerator Reverse()
        {
            report.Section("Brake and reverse are separate controls");
            Controls(0f, 1f);
            yield return TestWorld.Ticks(2f);
            report.Check("brake held at a standstill: still in first", car.gear, 1, 1);
            report.Check("brake held at a standstill: speed", car.forwardSpeed, -0.1f, 0.1f, "m/s");
            Controls(0f, 0f, 0f, 1f);
            yield return TestWorld.Ticks(3f);
            report.Info("gear", car.GearLabel);
            report.Check("reverse held 3 s: speed along heading", car.forwardSpeed, -20f, -1f, "m/s");
            Controls(0f, 1f);
            yield return TestWorld.Ticks(2f);
            report.Check("brake in reverse: speed", car.forwardSpeed, -0.1f, 0.1f, "m/s");
            report.Check("brake in reverse: still in R", car.gear, -1, -1);
            Controls(1f);
            yield return TestWorld.Ticks(1.5f);
            report.Check("throttle from R: back in first", car.gear, 1, 1);
            report.Check("throttle from R: speed along heading", car.forwardSpeed, 1f, 30f, "m/s");
            for (int i = 0; i < 15 * 120 && car.SpeedKmh < 40f; i++)
                yield return new WaitForFixedUpdate();
            float before = car.forwardSpeed;
            Controls(0f, 0f, 0f, 1f);
            yield return TestWorld.Ticks(1f);
            report.Check("reverse at 40 km/h: stays in a forward gear", car.gear, 1, car.gearRatios.Length);
            report.Check("reverse at 40 km/h: speed lost in 1 s (coasting, not braking)", before - car.forwardSpeed, 0f, 1.5f, "m/s");
            Controls();
            yield return Stop();
        }

        // ------------------------------------------------------------------
        // Helpers

        class Samples
        {
            public float lateral;
            public int n;
            public float maxSlip;
            public float yawMin = float.PositiveInfinity;
            public float yawMax = float.NegativeInfinity;
            public float LateralG => n == 0 ? 0f : Mathf.Abs(lateral / n);
        }

        /// <summary>
        /// Drive at a target speed with a simple throttle controller. If measure
        /// is positive, sample the last `measure` seconds into `samples`.
        /// </summary>
        IEnumerator HoldSpeed(float kmh, float steer, float seconds, float measure, Samples samples)
        {
            float dt = Time.fixedDeltaTime;
            float t = 0f;
            while (t < seconds)
            {
                float error = kmh / 3.6f - car.forwardSpeed;
                Controls(Mathf.Clamp01(error * 0.35f), Mathf.Clamp01(-error * 0.2f), steer);
                yield return new WaitForFixedUpdate();
                t += dt;
                if (samples != null && measure > 0f && t > seconds - measure)
                {
                    // Lateral acceleration from yaw rate and speed: exact in a
                    // steady turn and free of the noise in differentiated velocity.
                    float yawRate = car.Body.angularVelocity.y;
                    samples.lateral += yawRate * car.Body.linearVelocity.magnitude / TestWorld.Gravity;
                    samples.n++;
                    samples.maxSlip = Mathf.Max(samples.maxSlip, Mathf.Abs(TestWorld.SideslipDeg(car)));
                    samples.yawMin = Mathf.Min(samples.yawMin, yawRate);
                    samples.yawMax = Mathf.Max(samples.yawMax, yawRate);
                }
            }
        }

        IEnumerator Stop()
        {
            Controls(0f, 1f);
            for (int guard = 0; car.Body.linearVelocity.magnitude > 0.2f && guard < 2000; guard++)
                yield return new WaitForFixedUpdate();
            Controls();
            yield return TestWorld.Ticks(0.5f);
        }

        void Controls(float throttle = 0f, float brake = 0f, float steer = 0f, float reverse = 0f)
        {
            car.throttleInput = throttle;
            car.brakeInput = brake;
            car.reverseInput = reverse;
            car.steerInput = steer;
            car.handbrakeInput = 0f;
        }
    }
}
