using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using NukeCity.App;
using NukeCity.Race;
using NukeCity.Tracks;
using NukeCity.Vehicles;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace NukeCity.UI
{
    /// <summary>
    /// The title screen: choose a mode (race, time trial, free drive), then a
    /// circuit, then a car, and go. Options holds the volume, graphics quality
    /// and window, and lists the controls. Works with the mouse or a pad.
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public class MainMenu : MonoBehaviour
    {
        const string LastCarKey = "car";

        public CircuitCatalog catalog;
        public CarCatalog cars;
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

        VisualElement _main, _circuits, _carPage, _options, _list, _carList, _carStats, _carPicture;
        Label _modeTitle, _name, _info, _blurb, _loading, _carName, _carInfo, _carBlurb, _carSize;
        CircuitPreview _preview;
        Button _start, _carStart;
        RaceMode _mode;
        int _selected;
        int _carSelected;
        readonly List<Button> _circuitButtons = new List<Button>();
        readonly List<Button> _carButtons = new List<Button>();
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
            _carPage = root.Q("carPage");
            _carList = root.Q("carList");
            _carStats = root.Q("carStats");
            _carPicture = root.Q("carPicture");
            _carName = root.Q<Label>("carName");
            _carInfo = root.Q<Label>("carInfo");
            _carBlurb = root.Q<Label>("carBlurb");
            _carSize = root.Q<Label>("carSize");
            _carStart = root.Q<Button>("carStart");

            root.Q<Button>("race").clicked += () => ChooseCircuit(RaceMode.Race);
            root.Q<Button>("timeTrial").clicked += () => ChooseCircuit(RaceMode.TimeTrial);
            root.Q<Button>("freeDrive").clicked += () => ChooseCircuit(RaceMode.FreeDrive);
            root.Q<Button>("options").clicked += ShowOptions;
            root.Q<Button>("quit").clicked += Application.Quit;
            root.Q<Button>("back").clicked += ShowMain;
            root.Q<Button>("optionsBack").clicked += ShowMain;
            root.Q<Button>("carBack").clicked += () => ChooseCircuit(_mode);
            _start.clicked += ChooseCar;
            _carStart.clicked += Go;
            root.RegisterCallback<NavigationCancelEvent>(_ =>
            {
                if (!_carPage.ClassListContains("hidden"))
                    ChooseCircuit(_mode);
                else
                    ShowMain();
            });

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
            BuildCarList();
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

        void BuildCarList()
        {
            _carList.Clear();
            _carButtons.Clear();
            if (cars == null)
                return;
            _carSelected = Mathf.Max(cars.IndexOf(PlayerPrefs.GetString(LastCarKey, CarCatalog.DefaultId)), 0);
            for (int k = 0; k < cars.cars.Count; k++)
            {
                int index = k;
                CarCatalog.Entry e = cars.cars[k];
                var b = new Button(() => SelectCar(index)) { text = e.displayName.ToUpperInvariant() };
                b.AddToClassList("menu-button");
                b.AddToClassList("circuit-button");
                b.RegisterCallback<FocusInEvent>(_ => SelectCar(index, false));
                _carList.Add(b);
                _carButtons.Add(b);
            }
        }

        void ChooseCar()
        {
            if (cars == null || cars.cars.Count == 0)
            {
                Go();
                return;
            }
            _circuits.AddToClassList("hidden");
            _carPage.RemoveFromClassList("hidden");
            SelectCar(_carSelected, false);
            _carButtons[Mathf.Clamp(_carSelected, 0, _carButtons.Count - 1)].Focus();
        }

        void SelectCar(int index, bool andGo = true)
        {
            if (cars == null || cars.cars.Count == 0)
                return;
            _carSelected = Mathf.Clamp(index, 0, cars.cars.Count - 1);
            CarCatalog.Entry e = cars.cars[_carSelected];
            _carName.text = e.displayName;
            _carInfo.text = $"{e.layout}   ·   {e.engine}";
            _carBlurb.text = e.blurb;
            _carSize.text = string.IsNullOrEmpty(e.sizedAfter) ? "" : $"Built to the size of the {e.sizedAfter}";
            _carPicture.style.backgroundImage = e.picture != null ? new StyleBackground(e.picture) : new StyleBackground(StyleKeyword.None);
            float maxPower = 1f, maxWeight = 1f, maxTop = 1f;
            foreach (CarCatalog.Entry c in cars.cars)
            {
                maxPower = Mathf.Max(maxPower, c.powerHp);
                maxWeight = Mathf.Max(maxWeight, c.weightKg);
                maxTop = Mathf.Max(maxTop, c.topSpeedKmh);
            }
            _carStats.Clear();
            _carStats.Add(StatRow("POWER", e.powerHp / maxPower, $"{e.powerHp} hp"));
            _carStats.Add(StatRow("WEIGHT", e.weightKg / maxWeight, $"{e.weightKg:N0} kg"));
            _carStats.Add(StatRow("POWER/WEIGHT", (e.powerHp / (float)e.weightKg) / (maxPower / 1000f), $"{e.powerHp * 1000f / e.weightKg:F0} hp/t"));
            _carStats.Add(StatRow("TOP SPEED", e.topSpeedKmh / maxTop, $"{e.topSpeedKmh} km/h"));
            for (int k = 0; k < _carButtons.Count; k++)
                _carButtons[k].EnableInClassList("primary", k == _carSelected);
            if (andGo)
                _carStart.Focus();
        }

        static VisualElement StatRow(string label, float share, string value)
        {
            var row = new VisualElement();
            row.AddToClassList("stat-row");
            var name = new Label(label);
            name.AddToClassList("stat-label");
            var track = new VisualElement();
            track.AddToClassList("stat-track");
            var fill = new VisualElement();
            fill.AddToClassList("stat-fill");
            fill.style.width = Length.Percent(Mathf.Clamp01(share) * 100f);   // the data, not the look
            track.Add(fill);
            var number = new Label(value);
            number.AddToClassList("stat-value");
            row.Add(name);
            row.Add(track);
            row.Add(number);
            return row;
        }

        void ChooseCircuit(RaceMode mode)
        {
            _mode = mode;
            _modeTitle.text = mode switch { RaceMode.Race => "RACE", RaceMode.TimeTrial => "TIME TRIAL", _ => "FREE DRIVE" };
            _main.AddToClassList("hidden");
            _options.AddToClassList("hidden");
            _carPage.AddToClassList("hidden");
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
            _carPage.AddToClassList("hidden");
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
            if (cars != null && cars.cars.Count > 0)
            {
                RaceSetup.CarId = cars.cars[_carSelected].id;
                PlayerPrefs.SetString(LastCarKey, RaceSetup.CarId);
            }
            _loading.RemoveFromClassList("hidden");
            _loading.text = "LOADING  " + catalog.circuits[_selected].displayName.ToUpperInvariant();
            _start.SetEnabled(false);
            _carStart.SetEnabled(false);
            SceneManager.LoadSceneAsync(raceScene);
        }
    }
}
