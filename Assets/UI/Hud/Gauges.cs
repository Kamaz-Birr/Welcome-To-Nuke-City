using System.Text;
using NukeCity.App;
using NukeCity.Input;
using NukeCity.Vehicles;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.TextCore.Text;
using UnityEngine.UIElements;

namespace NukeCity.UI
{
    /// <summary>
    /// Drives the HUD document: tachometer, speed and gear in the bottom-right
    /// corner, a telemetry readout of what each tyre is doing (toggle with F1 /
    /// Back), connect and disconnect messages, and the controls hint along the
    /// bottom, which follows whatever was touched last: keyboard keys, or Xbox
    /// pad buttons in their own colours.
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public class Gauges : MonoBehaviour
    {
        const float ToastSeconds = 3f;

        /// <summary>[glyph, what it does]. One-letter glyphs are drawn as coloured face buttons.</summary>
        static readonly string[,] KeyHint =
        {
            { "W/S", "throttle · brake" }, { "Q", "reverse" }, { "A/D", "steer" }, { "Space", "handbrake" },
            { "R", "reset" }, { "C", "look back" }, { "F1", "telemetry" },
        };
        static readonly string[,] PadHint =
        {
            { "RT", "throttle" }, { "LT", "brake" }, { "LB", "reverse" }, { "LS", "steer" }, { "B", "handbrake" },
            { "Y", "reset" }, { "RS", "look · click to look back" }, { "Back", "telemetry" },
        };

        public Vehicle vehicle;
        public bool showTelemetry;

        VisualElement _telemetry;
        Label _telemetryText;
        Label _toast;
        VisualElement _hintBar;
        TachDial _tach;
        Label _speed;
        Label _gear;
        Label _assist;

        float _toastLeft;
        int _hintsShown = -1;   // 0 keyboard, 1 pad, 2 keyboard while fullscreen
        readonly StringBuilder _text = new StringBuilder(512);

        void OnEnable()
        {
            VisualElement root = GetComponent<UIDocument>().rootVisualElement;
            _telemetry = root.Q("telemetry");
            _telemetryText = root.Q<Label>("telemetryText");
            _toast = root.Q<Label>("toast");
            _hintBar = root.Q("hintBar");
            _tach = root.Q<TachDial>("tach");
            _speed = root.Q<Label>("speed");
            _gear = root.Q<Label>("gear");
            _assist = root.Q<Label>("assist");
            SetMonospace(_telemetryText);
            _hintsShown = -1;
            Controllers.Message += OnMessage;
        }

        void OnDisable()
        {
            Controllers.Message -= OnMessage;
        }

        void OnMessage(string text)
        {
            _toast.text = text;
            _toastLeft = ToastSeconds;
        }

        void Update()
        {
            if (_tach == null)
                return;
            if (DrivingActions.ToggleTelemetry.WasPressedThisFrame())
                showTelemetry = !showTelemetry;
            _toastLeft = Mathf.Max(_toastLeft - Time.unscaledDeltaTime, 0f);
            _toast.EnableInClassList("hidden", _toastLeft <= 0f);
            _toast.style.opacity = Mathf.Clamp01(_toastLeft / 0.4f);

            bool haveCar = vehicle != null;
            _tach.EnableInClassList("hidden", !haveCar);
            _telemetry.EnableInClassList("hidden", !(haveCar && showTelemetry));
            _hintBar.EnableInClassList("hidden", !haveCar || showTelemetry);
            if (!haveCar)
                return;

            _tach.Redline = vehicle.redlineRpm;
            // the dial's scale fits the car: 8 for most, 10 for the Okada R9
            _tach.maxRpm = Mathf.Max(8000f, Mathf.Ceil((vehicle.limiterRpm + 300f) / 1000f) * 1000f);
            _tach.Rpm = vehicle.engineRpm;
            _speed.text = Mathf.RoundToInt(vehicle.SpeedKmh).ToString();
            _gear.text = vehicle.GearLabel;
            _assist.text = vehicle.tractionCut > 0.05f ? "TCS" : vehicle.AnyAbsActive ? "ABS" : "";

            if (showTelemetry)
                _telemetryText.text = Telemetry();
            else
                UpdateHints();
        }

        // ------------------------------------------------------------------
        // Controls hint

        void UpdateHints()
        {
            int want = Controllers.UsingPad ? 1 : ScreenMode.IsFullscreen ? 2 : 0;
            if (want == _hintsShown)
                return;
            _hintsShown = want;
            _hintBar.Clear();
            string[,] items = want == 1 ? PadHint : KeyHint;
            for (int i = 0; i < items.GetLength(0); i++)
                _hintBar.Add(HintItem(items[i, 0], items[i, 1]));
            if (want != 1 && !Application.isEditor)
                _hintBar.Add(HintItem("Alt+Enter", want == 2 ? "window" : "fullscreen"));
        }

        static VisualElement HintItem(string glyph, string action)
        {
            var item = new VisualElement { pickingMode = PickingMode.Ignore };
            item.AddToClassList("hint-item");
            var cap = new Label(glyph) { pickingMode = PickingMode.Ignore };
            if (glyph.Length == 1 && "ABXY".Contains(glyph))
            {
                cap.AddToClassList("face-button");
                cap.AddToClassList("face-" + glyph.ToLowerInvariant());
            }
            else
            {
                cap.AddToClassList("key-cap");
            }
            var text = new Label(action) { pickingMode = PickingMode.Ignore };
            text.AddToClassList("hint-text");
            item.Add(cap);
            item.Add(text);
            return item;
        }

        // ------------------------------------------------------------------
        // Telemetry

        string Telemetry()
        {
            Vehicle v = vehicle;
            _text.Clear();
            _text.AppendFormat("speed {0,6:F1} km/h   gear {1}   rpm {2,5}\n", v.SpeedKmh, v.GearLabel, Mathf.RoundToInt(v.engineRpm));
            _text.AppendFormat("throttle {0:F2}  brake {1:F2}  reverse {2:F2}  steer {3:+0.00;-0.00}  hand {4:F2}\n",
                v.throttleInput, v.brakeInput, v.reverseInput, v.steerInput, v.handbrakeInput);
            _text.AppendFormat("lateral {0:+0.00;-0.00} g   longitudinal {1:+0.00;-0.00} g   TCS cut {2,3}%\n",
                v.LateralG, v.LongitudinalG, Mathf.RoundToInt(v.tractionCut * 100f));
            _text.Append(PadLine()).Append("\n\n");
            _text.Append("wheel   load N   slip ratio  slip angle  omega\n");
            foreach (var w in v.wheels)
            {
                _text.AppendFormat("{0,-5}  {1,6}   {2,9:+0.000;-0.000}   {3,8:+0.0;-0.0}°  {4,6:F1} {5}\n",
                    w.name.Replace("Wheel_", ""), Mathf.RoundToInt(w.normalLoad), w.slipRatio,
                    Mathf.Rad2Deg * w.slipAngle, w.omega, w.grounded ? "" : "AIR");
            }
            return _text.ToString().TrimEnd('\n');
        }

        /// <summary>
        /// Stick and trigger readings next to what the car gets, for checking a
        /// pad's deadzone and drift.
        /// </summary>
        static string PadLine()
        {
            Controllers pads = Controllers.Instance;
            Gamepad pad = pads != null ? pads.activePad : null;
            if (pad == null)
                return "pad  none connected";
            return string.Format("pad {0} {1}  LX {2:+0.000;-0.000}  LT {3:F2} RT {4:F2}  rumble L {5:F2} R {6:F2}",
                Controllers.PadName(pad), Controllers.UsingPad ? "in use" : "idle  ",
                pad.leftStick.x.ReadValue(), pad.leftTrigger.ReadValue(), pad.rightTrigger.ReadValue(),
                pads.RumbleStrong, pads.RumbleWeak);
        }

        static FontAsset _mono;

        /// <summary>The telemetry lines up in columns, so it wants a fixed-width system font.</summary>
        static void SetMonospace(Label label)
        {
            if (label == null)
                return;
            if (_mono == null)
            {
                foreach (string family in new[] { "Consolas", "Cascadia Mono", "Courier New" })
                {
                    _mono = FontAsset.CreateFontAsset(family, "Regular");
                    if (_mono != null)
                        break;
                }
            }
            if (_mono != null)
                label.style.unityFontDefinition = FontDefinition.FromSDFFont(_mono);
        }
    }
}
