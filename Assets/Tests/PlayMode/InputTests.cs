using System.Collections;
using NukeCity.CameraRig;
using NukeCity.Input;
using NukeCity.Vehicles;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.InputSystem.Utilities;
using UnityEngine.TestTools;

namespace NukeCity.Tests
{
    /// <summary>
    /// Plugs in a fake pad, feeds the Input System stick, trigger and button
    /// events (and a few keys), and checks what the car, the camera and the
    /// rumble make of them. That proves each control reaches the car the way
    /// it's meant to; how it feels in the hand still needs a human.
    /// </summary>
    public class InputTests : InputTestFixture
    {
        const float SteerDeadzone = 0.15f;
        const float PedalDeadzone = 0.05f;

        Vehicle car;
        ChaseCamera chase;
        PadRumble rumble;
        Controllers pads;
        GameObject floor;
        Keyboard keyboard;
        Gamepad pad;
        Report report;
        int resets;
        float timeScale;
        float volume;

        float heldThrottle, heldBrake, heldReverse, heldHandbrake;

        public override void Setup()
        {
            // The game's own Controllers listens to the real Input System, which
            // the fixture is about to swap out: retire it first, then start one
            // on the fixture's.
            if (Controllers.Instance != null)
                Object.DestroyImmediate(Controllers.Instance.gameObject);
            DrivingActions.Dispose();
            base.Setup();
            timeScale = Time.timeScale;
            Time.timeScale = 1f;   // real time: the controls are read once a frame, as in the game
            volume = AudioListener.volume;
            AudioListener.volume = 0f;   // the test car's engine runs: not for listening
            DrivingActions.Create();
            pads = new GameObject("Controllers").AddComponent<Controllers>();
            pads.quietWhenUnfocused = false;   // the Editor may not have focus during a test run
            keyboard = InputSystem.AddDevice<Keyboard>();

            floor = TestWorld.Floor();
            car = TestWorld.Car(new Vector3(0f, 0.05f, 0f), playerControlled: true);
            car.WasReset += () => resets++;
            var camGo = new GameObject("Test Camera");
            camGo.AddComponent<Camera>();
            chase = camGo.AddComponent<ChaseCamera>();
            chase.Target = car;
            rumble = new GameObject("PadRumble").AddComponent<PadRumble>();
            rumble.vehicle = car;
            report = new Report("Controller");
        }

        public override void TearDown()
        {
            Time.timeScale = timeScale;
            AudioListener.volume = volume;
            Object.DestroyImmediate(rumble.gameObject);
            Object.DestroyImmediate(chase.gameObject);
            Object.DestroyImmediate(car.gameObject);
            Object.DestroyImmediate(floor);
            Object.DestroyImmediate(pads.gameObject);
            WatchRumble(false);
            DrivingActions.Dispose();
            base.TearDown();
        }

        [UnityTest]
        [Timeout(300000)]
        public IEnumerator ControlsReachTheCar()
        {
            yield return TestWorld.Ticks(1f);
            yield return PlugIn();
            yield return Steering();
            yield return TriggersAndButtons();
            yield return KeyboardTakesOver();
            yield return Camera();
            yield return Rumble();
            yield return Unplug();
            report.AssertAllPassed();
        }

        IEnumerator PlugIn()
        {
            report.Section("Pad plugged in");
            report.Expect("no pad before", Gamepad.all.Count == 0);
            pad = InputSystem.AddDevice<Gamepad>();
            WatchRumble(true);
            yield return TestWorld.Ticks(0.05f);
            report.Expect("Controllers makes it the active pad", pads.activePad == pad);
            report.Expect("prompts switch to the pad", Controllers.UsingPad);
        }

        IEnumerator Steering()
        {
            report.Section("Left stick steering");
            Set(pad.leftStick, new Vector2(0.10f, 0f));
            yield return TestWorld.Ticks(0.3f);
            report.Check("stick 0.10 (inside deadzone)", car.steerInput, 0f, 0f);
            Set(pad.leftStick, new Vector2(1f, 0f));
            yield return TestWorld.Ticks(0.06f);
            float partway = car.steerInput;
            yield return TestWorld.Ticks(0.1f);
            report.Check("full right, 0.06 s in", partway, 0.3f, 0.7f);
            report.Check("full right, 0.16 s in", car.steerInput, 1f, 1f);
            report.Expect("front wheels turn right", car.wheels[0].steer < 0f && car.wheels[1].steer < 0f);
            Set(pad.leftStick, new Vector2(-0.6f, 0f));
            yield return TestWorld.Ticks(0.4f);
            float expected = -Mathf.Pow((0.6f - SteerDeadzone) / (1f - SteerDeadzone), 1.5f);
            report.Check("stick -0.60 (rescaled, curved)", car.steerInput, expected - 0.01f, expected + 0.01f);
            Set(pad.leftStick, Vector2.zero);
            yield return TestWorld.Ticks(0.3f);
            report.Check("released", car.steerInput, 0f, 0f);
        }

        IEnumerator TriggersAndButtons()
        {
            report.Section("Triggers and buttons");
            Set(pad.rightTrigger, 0.5f);
            yield return TestWorld.Ticks(0.2f);
            float half = (0.5f - PedalDeadzone) / (1f - PedalDeadzone);
            report.Check("RT half way: throttle", car.throttleInput, half - 0.01f, half + 0.01f);
            Set(pad.rightTrigger, 0f);
            Set(pad.leftTrigger, 1f);
            yield return TestWorld.Ticks(0.1f);
            report.Check("LT full: brake", car.brakeInput, 1f, 1f);
            report.Check("LT full: throttle let off", car.throttleInput, 0f, 0f);
            Set(pad.leftTrigger, 0f);
            yield return TestWorld.Ticks(0.1f);
            yield return Hold(pad.buttonSouth, 0.1f);
            report.Check("A: throttle", heldThrottle, 1f, 1f);
            yield return Hold(pad.buttonWest, 0.1f);
            report.Check("X: brake", heldBrake, 1f, 1f);
            report.Check("X: not reverse", heldReverse, 0f, 0f);
            yield return Hold(pad.leftShoulder, 0.1f);
            report.Check("LB: reverse", heldReverse, 1f, 1f);
            report.Check("LB: not the brake", heldBrake, 0f, 0f);
            yield return Hold(pad.buttonEast, 0.1f);
            report.Check("B: handbrake", heldHandbrake, 1f, 1f);
            yield return Hold(pad.buttonNorth, 0.05f);
            yield return TestWorld.Ticks(0.1f);
            report.Check("Y: car reset", resets, 1, 1);
            yield return TestWorld.Ticks(1.5f);
        }

        IEnumerator KeyboardTakesOver()
        {
            report.Section("Keyboard takes over, then the pad again");
            Press(keyboard.wKey);
            yield return TestWorld.Ticks(0.05f);
            report.Expect("prompts switch to the keyboard", !Controllers.UsingPad);
            float early = car.throttleInput;
            yield return TestWorld.Ticks(0.25f);
            report.Check("W: ramping in, 0.05 s", early, 0.2f, 0.4f);
            report.Check("W: full by 0.3 s", car.throttleInput, 1f, 1f);
            Release(keyboard.wKey);
            Press(keyboard.dKey);
            yield return TestWorld.Ticks(0.1f);
            report.Check("D: steering ramps (0.1 s)", car.steerInput, 0.25f, 0.45f);
            Release(keyboard.dKey);
            yield return TestWorld.Ticks(0.3f);
            Press(keyboard.qKey);
            yield return TestWorld.Ticks(0.3f);
            report.Check("Q: reverse", car.reverseInput, 1f, 1f);
            report.Check("Q: not the brake", car.brakeInput, 0f, 0f);
            Release(keyboard.qKey);
            yield return TestWorld.Ticks(0.3f);
            Set(pad.leftStick, new Vector2(0.1f, 0f));
            yield return TestWorld.Ticks(0.05f);
            report.Expect("a stick nudge inside the deadzone doesn't switch", !Controllers.UsingPad);
            Set(pad.leftStick, new Vector2(0.5f, 0f));
            yield return TestWorld.Ticks(0.05f);
            report.Expect("a real stick movement switches back", Controllers.UsingPad);
            Set(pad.leftStick, Vector2.zero);
            yield return Park();
        }

        IEnumerator Camera()
        {
            report.Section("Right stick looks around");
            Set(pad.rightStick, new Vector2(1f, 0f));
            yield return Seconds(0.6f);
            report.Check("full right stick: view angle", Mathf.Rad2Deg * chase.LookAngle, 115f, 120f, "°");
            report.Expect("camera swings out to the car's left to look right",
                car.transform.InverseTransformPoint(chase.transform.position).x < -2f);
            Set(pad.rightStick, Vector2.zero);
            yield return Seconds(0.8f);
            report.Check("let go: springs back", Mathf.Rad2Deg * chase.LookAngle, 0f, 1f, "°");
            Press(pad.rightStickButton);
            yield return Seconds(0.05f);
            report.Check("stick click: look back", Mathf.Rad2Deg * chase.LookAngle, 180f, 180f, "°");
            report.Expect("camera sits in front of the car", car.transform.InverseTransformPoint(chase.transform.position).z > 3f);
            Release(pad.rightStickButton);
            yield return Seconds(0.05f);
            report.Check("click released: straight back to normal", Mathf.Rad2Deg * chase.LookAngle, 0f, 0f, "°");
        }

        IEnumerator Rumble()
        {
            report.Section("Rumble");
            Vector2 peak = Vector2.zero;
            yield return Watch(0.5f, p => peak = p);
            report.Check("parked: light motor", peak.x, 0f, 0f);
            report.Check("parked: heavy motor", peak.y, 0f, 0f);

            // On dry tarmac this car has the grip for its power, so spin the
            // wheels on something slippery instead, with traction control off.
            float dryFront = car.tireFront.peakFriction, dryRear = car.tireRear.peakFriction;
            car.tireFront.peakFriction = 0.4f;
            car.tireRear.peakFriction = 0.4f;
            car.tractionControl = false;
            Set(pad.rightTrigger, 1f);
            Vector2 sent = Vector2.zero;
            yield return Watch(1.5f, p => peak = p, p => sent = p);
            report.Check("wheelspin on a slippery surface: light motor", peak.x, 0.15f, 0.6f);
            report.Check("wheelspin on a slippery surface: heavy motor", peak.y, 0f, 0.1f);
            report.Check("the pad received it (light motor)", sent.x, 0.15f, 0.6f);
            car.tireFront.peakFriction = dryFront;
            car.tireRear.peakFriction = dryRear;
            car.tractionControl = true;
            yield return Park();
            yield return AccelerateTo(60f);

            car.absEnabled = false;
            Set(pad.rightTrigger, 0f);
            Set(pad.leftTrigger, 1f);
            yield return Watch(1f, p => peak = p);
            Set(pad.leftTrigger, 0f);
            report.Check("lock-up from 60, ABS off: heavy motor", peak.y, 0.3f, 0.7f);
            car.absEnabled = true;
            yield return Park();

            yield return AccelerateTo(60f);
            Set(pad.rightTrigger, 0f);
            Set(pad.leftTrigger, 1f);
            yield return Watch(1f, p => peak = p);
            Set(pad.leftTrigger, 0f);
            report.Check("ABS stop from 60: light motor flutters", peak.x, 0.2f, 0.5f);
            yield return Park();

            Drop(3f);
            yield return Watch(2f, p => peak = p);
            report.Check("3 m drop: landing thump, heavy motor", peak.y, 0.3f, 1f);
            yield return Park();

            Press(keyboard.cKey);
            Release(keyboard.cKey);
            Drop(3f);
            yield return Watch(2f, p => peak = p);
            report.Check("same drop on the keyboard: silent", Mathf.Max(peak.x, peak.y), 0f, 0f);
            Set(pad.leftStick, new Vector2(0.5f, 0f));
            Set(pad.leftStick, Vector2.zero);
            yield return Park();
        }

        IEnumerator Unplug()
        {
            report.Section("Pad unplugged with the trigger held");
            Set(pad.rightTrigger, 1f);
            Set(pad.leftStick, new Vector2(0.8f, 0f));
            yield return TestWorld.Ticks(0.3f);
            report.Check("throttle held", car.throttleInput, 1f, 1f);
            InputSystem.RemoveDevice(pad);
            yield return TestWorld.Ticks(0.3f);
            report.Check("throttle let go", car.throttleInput, 0f, 0f);
            report.Check("steering let go", car.steerInput, 0f, 0f);
            report.Expect("no active pad, prompts back on the keyboard", pads.activePad == null && !Controllers.UsingPad);
            report.Check("rumble stopped", Mathf.Max(pads.RumbleWeak, pads.RumbleStrong), 0f, 0f);
        }

        // ------------------------------------------------------------------

        /// <summary>Holds a pad button, remembering the car's controls just before letting go.</summary>
        IEnumerator Hold(UnityEngine.InputSystem.Controls.ButtonControl button, float seconds)
        {
            Press(button);
            yield return TestWorld.Ticks(seconds);
            heldThrottle = car.throttleInput;
            heldBrake = car.brakeInput;
            heldHandbrake = car.handbrakeInput;
            heldReverse = car.reverseInput;
            Release(button);
            yield return TestWorld.Ticks(0.1f);
        }

        /// <summary>
        /// Peak rumble over a stretch of driving, as asked for (x light, y heavy)
        /// and as the pad was sent it.
        /// </summary>
        IEnumerator Watch(float seconds, System.Action<Vector2> asked, System.Action<Vector2> sent = null)
        {
            Vector2 peak = Vector2.zero;
            Vector2 device = Vector2.zero;
            int n = Mathf.RoundToInt(seconds / Time.fixedDeltaTime);
            for (int i = 0; i < n; i++)
            {
                yield return new WaitForFixedUpdate();
                peak = Vector2.Max(peak, new Vector2(pads.RumbleWeak, pads.RumbleStrong));
                device = Vector2.Max(device, padMotors);
            }
            asked(peak);
            sent?.Invoke(device);
        }

        /// <summary>The motor speeds the pad itself was last sent: x light (high frequency), y heavy (low frequency).</summary>
        Vector2 padMotors;

        /// <summary>
        /// The Input System's rumble command, 'RMBL': the command header, then
        /// the low-frequency (heavy) and high-frequency (light) motor speeds as
        /// floats. The struct itself is internal to the package.
        /// </summary>
        static readonly FourCC RumbleCommand = new FourCC('R', 'M', 'B', 'L');

        unsafe long? RecordRumble(InputDevice device, InputDeviceCommand* command)
        {
            if (device == pad && command->type == RumbleCommand)
            {
                const int headerBytes = 8;   // FourCC type + int size
                var speeds = (float*)((byte*)command + headerBytes);
                padMotors = new Vector2(speeds[1], speeds[0]);
            }
            return null;   // let the command through
        }

        unsafe void WatchRumble(bool on)
        {
            if (on)
                InputSystem.onDeviceCommand += RecordRumble;
            else
                InputSystem.onDeviceCommand -= RecordRumble;
        }

        IEnumerator AccelerateTo(float kmh)
        {
            Set(pad.rightTrigger, 1f);
            for (int i = 0; i < 15 * 120 && car.SpeedKmh < kmh; i++)
                yield return new WaitForFixedUpdate();
            report.Info("reached", $"{car.SpeedKmh:F0} km/h");
        }

        /// <summary>Stops the car where it is and lets it settle, with every control released.</summary>
        IEnumerator Park()
        {
            Set(pad.leftStick, Vector2.zero);
            Set(pad.rightStick, Vector2.zero);
            Set(pad.leftTrigger, 0f);
            Set(pad.rightTrigger, 0f);
            car.ResetCar();
            yield return TestWorld.Ticks(1.5f);
        }

        void Drop(float height)
        {
            car.Body.position += Vector3.up * height;
            car.Body.linearVelocity = Vector3.zero;
        }

        /// <summary>Physics time and at least one rendered frame, so the camera has caught up.</summary>
        static IEnumerator Seconds(float seconds)
        {
            yield return TestWorld.Ticks(seconds);
            yield return null;
        }
    }
}
