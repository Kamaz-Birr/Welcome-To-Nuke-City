using UnityEngine;
using UnityEngine.InputSystem;

namespace NukeCity.Input
{
    /// <summary>
    /// The game's input actions and their keyboard and pad bindings, defined in
    /// code so they are the same in the game, the Editor and the tests.
    ///
    /// Pad bindings follow an Xbox 360 pad (XInput): RT/LT are separate analog
    /// triggers, A/X are the digital throttle and brake (the PlayStation GT
    /// layout's X and Square), LB backs the car up, and the right stick looks
    /// around. Start is left free for a pause menu.
    ///
    /// Deadzones are per binding and rescale past the deadzone, so a stick just
    /// outside it reads just above 0, not a jump. The Input System's own
    /// default stick deadzone is turned off so it doesn't apply twice.
    /// </summary>
    public static class DrivingActions
    {
        const string PedalDeadzone = "axisDeadzone(min=0.05,max=1)";
        const string SteerDeadzone = "axisDeadzone(min=0.15,max=1)";
        const string LookDeadzone = "axisDeadzone(min=0.25,max=1)";

        static InputActionMap _map;
        static int _resetPresses;

        public static InputActionMap Map
        {
            get
            {
                if (_map == null)
                    Create();
                return _map;
            }
        }

        /// <summary>
        /// The project enters Play mode without reloading scripts (Enter Play
        /// Mode Options), so statics outlive a Play session, and the Input
        /// System tears down every action map's state when Play mode stops.
        /// The map left from the last session is dead: let it go, and the
        /// first read builds a live one.
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            _map = null;
            _resetPresses = 0;
        }

        public static InputAction Throttle => Map["Throttle"];
        public static InputAction Brake => Map["Brake"];
        public static InputAction Reverse => Map["Reverse"];
        public static InputAction Steer => Map["Steer"];
        public static InputAction Handbrake => Map["Handbrake"];
        public static InputAction ResetCar => Map["ResetCar"];
        public static InputAction ToggleTelemetry => Map["ToggleTelemetry"];
        public static InputAction Look => Map["Look"];
        public static InputAction LookBack => Map["LookBack"];
        public static InputAction ToggleFullscreen => Map["ToggleFullscreen"];
        public static InputAction Pause => Map["Pause"];

        /// <summary>
        /// How many times reset has been pressed since the actions were made.
        /// Counted from the action's callback rather than polled, so a press is
        /// never lost between physics steps.
        /// </summary>
        public static int ResetPresses
        {
            get
            {
                _ = Map;
                return _resetPresses;
            }
        }

        /// <summary>
        /// (Re)builds and enables the actions. Called on first use; tests call
        /// it again after giving the Input System a fresh state.
        /// </summary>
        public static void Create()
        {
            Dispose();
            InputSystem.settings.defaultDeadzoneMin = 0f;
            InputSystem.settings.defaultDeadzoneMax = 1f;

            var m = new InputActionMap("Driving");

            var throttle = m.AddAction("Throttle", InputActionType.Value, expectedControlLayout: "Axis");
            throttle.AddBinding("<Keyboard>/w");
            throttle.AddBinding("<Keyboard>/upArrow");
            throttle.AddBinding("<Gamepad>/rightTrigger", processors: PedalDeadzone);
            throttle.AddBinding("<Gamepad>/buttonSouth");

            var brake = m.AddAction("Brake", InputActionType.Value, expectedControlLayout: "Axis");
            brake.AddBinding("<Keyboard>/s");
            brake.AddBinding("<Keyboard>/downArrow");
            brake.AddBinding("<Gamepad>/leftTrigger", processors: PedalDeadzone);
            brake.AddBinding("<Gamepad>/buttonWest");

            var reverse = m.AddAction("Reverse", InputActionType.Value, expectedControlLayout: "Axis");
            reverse.AddBinding("<Keyboard>/q");
            reverse.AddBinding("<Gamepad>/leftShoulder");

            var steer = m.AddAction("Steer", InputActionType.Value, expectedControlLayout: "Axis");
            steer.AddCompositeBinding("1DAxis").With("Negative", "<Keyboard>/a").With("Positive", "<Keyboard>/d");
            steer.AddCompositeBinding("1DAxis").With("Negative", "<Keyboard>/leftArrow").With("Positive", "<Keyboard>/rightArrow");
            steer.AddBinding("<Gamepad>/leftStick/x", processors: SteerDeadzone);

            var handbrake = m.AddAction("Handbrake", InputActionType.Value, expectedControlLayout: "Axis");
            handbrake.AddBinding("<Keyboard>/space");
            handbrake.AddBinding("<Gamepad>/buttonEast");

            var reset = m.AddAction("ResetCar", InputActionType.Button);
            reset.AddBinding("<Keyboard>/r");
            reset.AddBinding("<Gamepad>/buttonNorth");
            reset.performed += _ => _resetPresses++;

            var telemetry = m.AddAction("ToggleTelemetry", InputActionType.Button);
            telemetry.AddBinding("<Keyboard>/f1");
            telemetry.AddBinding("<Gamepad>/select");

            var look = m.AddAction("Look", InputActionType.Value, expectedControlLayout: "Axis");
            look.AddBinding("<Gamepad>/rightStick/x", processors: LookDeadzone);

            var lookBack = m.AddAction("LookBack", InputActionType.Button);
            lookBack.AddBinding("<Keyboard>/c");
            lookBack.AddBinding("<Gamepad>/rightStickPress");

            var fullscreen = m.AddAction("ToggleFullscreen", InputActionType.Button);
            fullscreen.AddCompositeBinding("OneModifier").With("Modifier", "<Keyboard>/alt").With("Binding", "<Keyboard>/enter");
            fullscreen.AddCompositeBinding("OneModifier").With("Modifier", "<Keyboard>/alt").With("Binding", "<Keyboard>/numpadEnter");

            var pause = m.AddAction("Pause", InputActionType.Button);
            pause.AddBinding("<Keyboard>/escape");
            pause.AddBinding("<Gamepad>/start");

            m.Enable();
            _map = m;
        }

        public static void Dispose()
        {
            if (_map == null)
                return;
            _map.Disable();
            _map.Dispose();
            _map = null;
        }
    }
}
