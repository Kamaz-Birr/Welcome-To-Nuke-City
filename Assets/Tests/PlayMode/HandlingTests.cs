using System.Collections;
using NukeCity.Vehicles;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace NukeCity.Tests
{
    /// <summary>
    /// Drives the car through fixed manoeuvres on a flat floor and checks the
    /// results are physically plausible. Run it after touching the vehicle model
    /// or the car's tuning: it catches the kind of bug where the car still
    /// drives but the physics has quietly gone wrong.
    ///
    /// The ranges are deliberately "plausible for a 1.2 t, ~125 hp hatchback on
    /// road tyres", not targets. Tuning the feel needs a human in the seat.
    /// They are the Godot version's ranges, unchanged.
    /// </summary>
    public class HandlingTests
    {
        Vehicle car;
        GameObject floor;
        Report report;
        float timeScale;

        [SetUp]
        public void SetUp()
        {
            timeScale = Time.timeScale;
            Time.timeScale = 10f;   // the same physics steps, ten times faster
            floor = TestWorld.Floor();
            // Not player controlled, or the (empty) keyboard would overwrite the
            // scripted controls every tick and the test would measure nothing.
            car = TestWorld.Car(new Vector3(0f, 0.05f, 0f), playerControlled: false);
            report = new Report("Handling");
        }

        [TearDown]
        public void TearDown()
        {
            Time.timeScale = timeScale;
            Object.Destroy(car.gameObject);
            Object.Destroy(floor);
        }

        [UnityTest]
        [Timeout(300000)]
        public IEnumerator HandlingIsPlausible()
        {
            yield return Settle();
            yield return LaunchAndBrake();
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
            report.Check("spring load / weight", total / (car.Body.mass * TestWorld.Gravity), 0.98f, 1.02f);
            report.Check("front weight share", front / total, 0.50f, 0.60f);
            report.Check("mean compression", compression / 4f, 0.06f, 0.13f, "m");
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
            report.Check("0-60 km/h", t60, 3f, 7.5f, "s");
            report.Check("0-100 km/h", t, 7f, 14f, "s");
            report.Info("gear at 100 km/h", car.GearLabel);
            report.Check("heading drift under power", Mathf.Rad2Deg * maxDrift, 0f, 2f, "deg");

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
            report.Check($"braking distance from {Mathf.RoundToInt(from)} km/h", distance, 30f, 50f, "m");
            report.Check("mean deceleration", v0 * v0 / (2f * distance) / TestWorld.Gravity, 0.75f, 1.25f, "g");
            report.Check("heading drift under braking", Mathf.Rad2Deg * maxDrift, 0f, 2f, "deg");
            Controls();
            yield return TestWorld.Ticks(1f);
        }

        IEnumerator SteadyCorner()
        {
            report.Section("Steady cornering at 60 km/h, light steering");
            yield return HoldSpeed(60f, 0f, 8f, 0f, null);
            var samples = new Samples();
            yield return HoldSpeed(60f, 0.15f, 8f, 4f, samples);
            report.Check("lateral acceleration", samples.LateralG, 0.35f, 0.85f, "g");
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
            report.Check("peak lateral acceleration", peak, 0.85f, 1.25f, "g");
            report.Check("peak sideslip (no spin)", maxSlip, 0f, 15f, "deg");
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
            report.Check("reverse at 40 km/h: stays in a forward gear", car.gear, 1, 5);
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
