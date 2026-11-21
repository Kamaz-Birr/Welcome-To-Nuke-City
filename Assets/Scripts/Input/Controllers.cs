using System;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.InputSystem.Utilities;

namespace NukeCity.Input
{
    /// <summary>
    /// Which controller the player is using, whether the last input came from a
    /// pad or the keyboard (for the on-screen prompts), connect and disconnect
    /// messages, and rumble.
    ///
    /// One lives for the whole game: it creates itself when the first scene
    /// loads, the way the Godot version's autoload did.
    /// </summary>
    [DefaultExecutionOrder(-100)]
    public class Controllers : MonoBehaviour
    {
        /// <summary>
        /// A stick or trigger has to move this far before it counts as picking up
        /// the pad, so a resting stick with a little drift doesn't take the
        /// prompts off the keyboard.
        /// </summary>
        const float ActivityThreshold = 0.35f;

        public static Controllers Instance { get; private set; }
        public static bool UsingPad => Instance != null && Instance.usingPad;

        /// <summary>The prompts should switch between keyboard and pad.</summary>
        public static event Action<bool> DeviceChanged;
        /// <summary>Something to tell the player ("Controller connected: ...").</summary>
        public static event Action<string> Message;

        public bool usingPad;
        [NonSerialized] public Gamepad activePad;
        public bool rumbleEnabled = true;
        [Range(0f, 1f)] public float rumbleStrength = 1f;
        [Tooltip("Silence the motors while the game window is in the background.")]
        public bool quietWhenUnfocused = true;

        /// <summary>
        /// What the motors were last told, 0..1. "Weak" is the right-hand,
        /// high-frequency motor; "strong" the left-hand, heavy one.
        /// </summary>
        public float RumbleWeak { get; private set; }
        public float RumbleStrong { get; private set; }

        bool _focused = true;
        IDisposable _buttonWatch;

        /// <summary>Statics outlive a Play session (see DrivingActions.ResetStatics).</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            Instance = null;
            DeviceChanged = null;
            Message = null;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Spawn()
        {
            if (Instance != null)
                return;
            var go = new GameObject("Controllers");
            DontDestroyOnLoad(go);
            go.AddComponent<Controllers>();
        }

        void OnEnable()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
            InputSystem.onDeviceChange += OnDeviceChange;
            InputSystem.onEvent += OnInputEvent;
            _buttonWatch = InputSystem.onAnyButtonPress.Call(OnButtonPressed);
            if (Gamepad.all.Count > 0)
            {
                activePad = Gamepad.all[0];
                usingPad = true;
            }
        }

        void OnDisable()
        {
            if (Instance != this)
                return;
            StopRumble();
            InputSystem.onDeviceChange -= OnDeviceChange;
            InputSystem.onEvent -= OnInputEvent;
            _buttonWatch?.Dispose();
            _buttonWatch = null;
            Instance = null;
        }

        void OnApplicationFocus(bool focus)
        {
            _focused = focus;
            if (!focus && quietWhenUnfocused)
                StopRumble();
        }

        void OnApplicationQuit()
        {
            StopRumble();
        }

        /// <summary>
        /// The name the driver gives the pad ("Xbox Controller"), or the Input
        /// System's own name for its layout.
        /// </summary>
        public static string PadName(Gamepad pad)
        {
            if (pad == null)
                return "no controller";
            return string.IsNullOrEmpty(pad.description.product) ? pad.displayName : pad.description.product;
        }

        /// <summary>
        /// Ask for rumble. Call it every physics step with what the motors should
        /// be doing now; it only talks to the pad when that changes. Silent while
        /// the keyboard is in use or the window is in the background.
        /// </summary>
        public void Rumble(float weak, float strong)
        {
            bool allowed = rumbleEnabled && usingPad && activePad != null && (_focused || !quietWhenUnfocused);
            if (!allowed)
            {
                weak = 0f;
                strong = 0f;
            }
            weak = Mathf.Clamp01(weak * rumbleStrength);
            strong = Mathf.Clamp01(strong * rumbleStrength);
            bool idle = weak <= 0f && strong <= 0f;
            if (idle)
            {
                if (RumbleWeak > 0f || RumbleStrong > 0f)
                    StopRumble();
                return;
            }
            bool changed = Mathf.Abs(weak - RumbleWeak) > 0.02f || Mathf.Abs(strong - RumbleStrong) > 0.02f;
            if (!changed)
                return;
            RumbleWeak = weak;
            RumbleStrong = strong;
            activePad.SetMotorSpeeds(strong, weak);   // low-frequency (heavy) motor first
        }

        void StopRumble()
        {
            if (activePad != null && activePad.added)
                activePad.ResetHaptics();
            RumbleWeak = 0f;
            RumbleStrong = 0f;
        }

        void SetUsingPad(bool pad, Gamepad device)
        {
            if (device != activePad)
            {
                StopRumble();
                activePad = device;
            }
            if (pad == usingPad)
                return;
            if (!pad)
                StopRumble();
            usingPad = pad;
            DeviceChanged?.Invoke(usingPad);
        }

        void OnButtonPressed(InputControl control)
        {
            if (control.device is Gamepad pad)
                SetUsingPad(true, pad);
            else if (control.device is Keyboard || control.device is Mouse)
                SetUsingPad(false, activePad);
        }

        /// <summary>Sticks and triggers moved well away from rest pick up the pad.</summary>
        void OnInputEvent(InputEventPtr eventPtr, InputDevice device)
        {
            if (device is not Gamepad pad)
                return;
            if (!eventPtr.IsA<StateEvent>() && !eventPtr.IsA<DeltaStateEvent>())
                return;
            if (Moved(pad.leftStick.x, eventPtr) || Moved(pad.leftStick.y, eventPtr)
                || Moved(pad.rightStick.x, eventPtr) || Moved(pad.rightStick.y, eventPtr)
                || Moved(pad.leftTrigger, eventPtr) || Moved(pad.rightTrigger, eventPtr))
                SetUsingPad(true, pad);
        }

        static bool Moved(InputControl<float> axis, InputEventPtr eventPtr)
        {
            return axis.ReadValueFromEvent(eventPtr, out float value) && Mathf.Abs(value) > ActivityThreshold;
        }

        void OnDeviceChange(InputDevice device, InputDeviceChange change)
        {
            if (device is not Gamepad pad)
                return;
            switch (change)
            {
                case InputDeviceChange.Added:
                case InputDeviceChange.Reconnected:
                    Message?.Invoke($"Controller connected: {PadName(pad)}");
                    SetUsingPad(true, pad);
                    break;
                case InputDeviceChange.Removed:
                case InputDeviceChange.Disconnected:
                    Message?.Invoke("Controller disconnected");
                    if (pad != activePad)
                        break;
                    RumbleWeak = 0f;
                    RumbleStrong = 0f;
                    Gamepad next = null;
                    foreach (var other in Gamepad.all)
                        if (other != pad && other.added)
                            next = other;
                    if (next == null)
                    {
                        activePad = null;
                        SetUsingPad(false, null);
                    }
                    else
                    {
                        activePad = next;
                    }
                    break;
            }
        }
    }
}
