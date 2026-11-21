using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using NukeCity.App;
using NukeCity.Race;
using NukeCity.Tracks;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace NukeCity.UI
{
    /// <summary>
    /// The title screen: choose a mode (race, time trial, free drive), then a
    /// circuit, and go. Options holds the volume, graphics quality and window,
    /// and lists the controls. Works with the mouse or a pad.
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public class MainMenu : MonoBehaviour
    {
        public CircuitCatalog catalog;
        [Tooltip("The scene that races on whichever circuit is chosen")]
        public string raceScene = "LagosIsland";

        const string Controls =
            "Throttle   W / ↑   ·   RT (or A)\n" +
            "Brake   S / ↓   ·   LT (or X)\n" +
            "Steer   A D / ← →   ·   left stick\n" +
            "Handbrake   Space   ·   B\n" +
            "Reverse   Q   ·   LB (when nearly stopped)\n" +
            "Reset the car   R   ·   Y\n" +
            "Look around / back   C   ·   right stick, click to look back\n" +
            "Pause   Esc   ·   Start\n" +
            "Telemetry   F1   ·   Back\n" +
            "Fullscreen / window   Alt+Enter";

        VisualElement _main, _circuits, _options, _list;
        Label _modeTitle, _name, _info, _blurb, _loading;
        CircuitPreview _preview;
        Button _start;
        RaceMode _mode;
        int _selected;
        readonly List<Button> _circuitButtons = new List<Button>();
        readonly Dictionary<string, Vector2[]> _outlines = new Dictionary<string, Vector2[]>();

        void OnEnable()
        {
            VisualElement root = GetComponent<UIDocument>().rootVisualElement;
            _main = root.Q("mainPage");
            _circuits = root.Q("circuitPage");
            _options = root.Q("optionsPage");
            _list = root.Q("circuitList");
            _modeTitle = root.Q<Label>("modeTitle");
            _name = root.Q<Label>("circuitName");
            _info = root.Q<Label>("circuitInfo");
            _blurb = root.Q<Label>("circuitBlurb");
            _loading = root.Q<Label>("loading");
            _preview = root.Q<CircuitPreview>("preview");
            _start = root.Q<Button>("start");

            root.Q<Button>("race").clicked += () => ChooseCircuit(RaceMode.Race);
            root.Q<Button>("timeTrial").clicked += () => ChooseCircuit(RaceMode.TimeTrial);
            root.Q<Button>("freeDrive").clicked += () => ChooseCircuit(RaceMode.FreeDrive);
            root.Q<Button>("options").clicked += ShowOptions;
            root.Q<Button>("quit").clicked += Application.Quit;
            root.Q<Button>("back").clicked += ShowMain;
            root.Q<Button>("optionsBack").clicked += ShowMain;
            _start.clicked += Go;
            root.RegisterCallback<NavigationCancelEvent>(_ => ShowMain());

            var volume = root.Q<Slider>("volume");
            volume.value = GameSettings.Volume;
            volume.RegisterValueChangedCallback(e => GameSettings.Volume = e.newValue);
            var quality = root.Q<DropdownField>("quality");
            quality.choices = QualitySettings.names.ToList();
            quality.index = GameSettings.Quality;
            quality.RegisterValueChangedCallback(_ => GameSettings.Quality = quality.index);
            var fullscreen = root.Q<Toggle>("fullscreen");
            fullscreen.value = ScreenMode.IsFullscreen;
            fullscreen.RegisterValueChangedCallback(e =>
            {
                if (ScreenMode.Instance != null)
                {
                    if (e.newValue) ScreenMode.Instance.GoFullscreen(); else ScreenMode.Instance.GoWindowed();
                }
                else
                {
                    Screen.fullScreen = e.newValue;
                }
            });
            root.Q<Label>("controlsText").text = Controls;

            BuildCircuitList();
            ShowMain();
        }

        void Start()
        {
            // a mode or circuit on the command line goes straight in, once
            if (RaceSetup.TakeCommandLineStart())
            {
                if (string.IsNullOrEmpty(RaceSetup.CircuitId) && catalog != null && catalog.circuits.Length > 0)
                    RaceSetup.CircuitId = catalog.circuits[0].id;
                _loading.RemoveFromClassList("hidden");
                SceneManager.LoadSceneAsync(raceScene);
            }
        }

        void OnDisable() => GameSettings.Save();

        void BuildCircuitList()
        {
            _list.Clear();
            _circuitButtons.Clear();
            if (catalog == null)
                return;
            for (int k = 0; k < catalog.circuits.Length; k++)
            {
                int index = k;
                CircuitCatalog.Entry e = catalog.circuits[k];
                var b = new Button(() => Select(index)) { text = e.displayName.ToUpperInvariant() };
                b.AddToClassList("menu-button");
                b.AddToClassList("circuit-button");
                b.RegisterCallback<FocusInEvent>(_ => Select(index, false));
                _list.Add(b);
                _circuitButtons.Add(b);
            }
        }

        void ChooseCircuit(RaceMode mode)
        {
            _mode = mode;
            _modeTitle.text = mode switch { RaceMode.Race => "RACE", RaceMode.TimeTrial => "TIME TRIAL", _ => "FREE DRIVE" };
            _main.AddToClassList("hidden");
            _options.AddToClassList("hidden");
            _circuits.RemoveFromClassList("hidden");
            Select(_selected, false);
            if (_circuitButtons.Count > 0)
                _circuitButtons[Mathf.Clamp(_selected, 0, _circuitButtons.Count - 1)].Focus();
        }

        void Select(int index, bool andGo = true)
        {
            if (catalog == null || catalog.circuits.Length == 0)
                return;
            _selected = Mathf.Clamp(index, 0, catalog.circuits.Length - 1);
            CircuitCatalog.Entry e = catalog.circuits[_selected];
            _name.text = e.displayName;
            string laps = _mode == RaceMode.Race ? $"   ·   {e.raceLaps} {(e.raceLaps == 1 ? "lap" : "laps")}   ·   {RaceSetup.Opponents} opponents" : "";
            _info.text = $"{e.lengthKm:F1} km{laps}";
            _blurb.text = e.blurb;
            _preview.Points = Outline(e);
            for (int k = 0; k < _circuitButtons.Count; k++)
                _circuitButtons[k].EnableInClassList("primary", k == _selected);
            if (andGo)
                _start.Focus();
        }

        Vector2[] Outline(CircuitCatalog.Entry e)
        {
            if (_outlines.TryGetValue(e.id, out Vector2[] pts))
                return pts;
            var data = JObject.Parse(e.track.text);
            float[] xs = data["x"].ToObject<float[]>();
            float[] zs = data["z"].ToObject<float[]>();
            var list = new List<Vector2>();
            for (int i = 0; i < xs.Length; i += 4)
                list.Add(new Vector2(xs[i], -zs[i]));      // the data's z runs south: north is -z
            pts = list.ToArray();
            _outlines[e.id] = pts;
            return pts;
        }

        void ShowMain()
        {
            if (!_loading.ClassListContains("hidden"))
                return;
            _circuits.AddToClassList("hidden");
            _options.AddToClassList("hidden");
            _main.RemoveFromClassList("hidden");
            _main.Q<Button>("race").Focus();
        }

        void ShowOptions()
        {
            _main.AddToClassList("hidden");
            _options.RemoveFromClassList("hidden");
            _options.Q<Slider>("volume").Focus();
        }

        void Go()
        {
            if (catalog == null || catalog.circuits.Length == 0)
                return;
            RaceSetup.Mode = _mode;
            RaceSetup.CircuitId = catalog.circuits[_selected].id;
            RaceSetup.Laps = 0;
            _loading.RemoveFromClassList("hidden");
            _loading.text = "LOADING  " + catalog.circuits[_selected].displayName.ToUpperInvariant();
            _start.SetEnabled(false);
            SceneManager.LoadSceneAsync(raceScene);
        }
    }
}
