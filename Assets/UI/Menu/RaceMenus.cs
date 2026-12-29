using NukeCity.Input;
using NukeCity.Race;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace NukeCity.UI
{
    /// <summary>
    /// The screens over a race: pause (Esc or Start) and, after the flag, the
    /// results. Both work with the mouse, the keys or a pad: UI Toolkit reads
    /// the Input System's UI actions itself (there is no EventSystem).
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public class RaceMenus : MonoBehaviour
    {
        public const string MenuScene = "Menu";

        public Circuit circuit;

        VisualElement _overlay, _pause, _results, _table;
        Label _pauseSub, _resultsTitle, _resultsSub;
        Button _resume, _again;
        bool _paused;
        bool _showingResults;
        bool _subscribed;

        public bool Paused => _paused;
        public bool ShowingResults => _showingResults;

        void OnEnable()
        {
            VisualElement root = GetComponent<UIDocument>().rootVisualElement;
            _overlay = root.Q("overlay");
            _pause = root.Q("pausePanel");
            _results = root.Q("resultsPanel");
            _table = root.Q("resultsTable");
            _pauseSub = root.Q<Label>("pauseSub");
            _resultsTitle = root.Q<Label>("resultsTitle");
            _resultsSub = root.Q<Label>("resultsSub");
            _resume = root.Q<Button>("resume");
            _again = root.Q<Button>("again");
            _resume.clicked += Resume;
            root.Q<Button>("restart").clicked += Restart;
            root.Q<Button>("quit").clicked += QuitToMenu;
            _again.clicked += Restart;
            root.Q<Button>("toMenu").clicked += QuitToMenu;
        }

        void OnDisable()
        {
            if (_paused)
                SetPaused(false);
        }

        void Update()
        {
            if (!_subscribed && circuit != null && circuit.Race != null)
            {
                circuit.Race.RaceOver += ShowResults;
                _subscribed = true;
            }
            if (DrivingActions.Pause.WasPressedThisFrame() && !_showingResults)
                SetPaused(!_paused);
        }

        public void SetPaused(bool paused)
        {
            _paused = paused;
            Time.timeScale = paused ? 0f : 1f;
            AudioListener.pause = paused;
            _overlay.EnableInClassList("hidden", !paused && !_showingResults);
            _pause.EnableInClassList("hidden", !paused);
            if (paused)
            {
                string name = circuit != null && circuit.track != null ? circuit.track.TrackName : "";
                string mode = RaceSetup.Mode switch { RaceMode.Race => "Race", RaceMode.TimeTrial => "Time trial", _ => "Free drive" };
                _pauseSub.text = $"{mode}  ·  {name}";
                _resume.Focus();
            }
            else
            {
                // let go of the hidden button: A is the throttle as well as "select"
                _resume.Blur();
            }
        }

        void Resume() => SetPaused(false);

        void Restart()
        {
            Time.timeScale = 1f;
            AudioListener.pause = false;
            SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex >= 0
                ? SceneManager.GetActiveScene().buildIndex : 0);
        }

        void QuitToMenu()
        {
            Time.timeScale = 1f;
            AudioListener.pause = false;
            if (Application.CanStreamedLevelBeLoaded(MenuScene))
                SceneManager.LoadScene(MenuScene);
            else
                Restart();
        }

        void ShowResults()
        {
            RaceControl race = circuit.Race;
            _showingResults = true;
            if (_paused)
                SetPaused(false);
            _overlay.EnableInClassList("hidden", false);
            _results.EnableInClassList("hidden", false);
            _resultsTitle.text = $"RESULTS  ·  {RaceHud.Ordinal(race.Player.position).ToUpperInvariant()}";
            _resultsSub.text = $"{circuit.track.TrackName}  ·  {race.laps} {(race.laps == 1 ? "lap" : "laps")}  ·  {circuit.track.Length / 1000f:F1} km";
            _table.Clear();
            _table.Add(Row("POS", null, "DRIVER", "TIME", "BEST LAP", false, true));
            double winner = race.order.Count > 0 ? race.order[0].finishTime : 0;
            for (int k = 0; k < race.order.Count; k++)
            {
                RaceControl.Entrant e = race.order[k];
                string time = k == 0 ? LapTimer.FormatTime(e.finishTime) : "+" + (e.finishTime - winner).ToString("0.000");
                if (!e.finished)
                    time += " *";
                string who = string.IsNullOrEmpty(e.carName) ? e.name : $"{e.name}  ·  {e.carName}";
                _table.Add(Row(e.position.ToString(), e.colour, who, time, LapTimer.FormatTime(e.bestLap), e.isPlayer, false));
            }
            _again.Focus();
        }

        static VisualElement Row(string pos, Color? colour, string name, string time, string best, bool you, bool head)
        {
            var row = new VisualElement();
            row.AddToClassList("result-row");
            if (head)
                row.AddToClassList("result-head");
            if (you)
                row.AddToClassList("result-you");
            row.Add(Cell(pos, "result-pos"));
            var swatch = new VisualElement();
            swatch.AddToClassList("result-swatch");
            if (colour.HasValue)
                swatch.style.backgroundColor = colour.Value;
            row.Add(swatch);
            row.Add(Cell(name, "result-name"));
            row.Add(Cell(time, "result-time"));
            row.Add(Cell(best, "result-best"));
            return row;
        }

        static Label Cell(string text, string cls)
        {
            var l = new Label(text);
            l.AddToClassList(cls);
            return l;
        }
    }
}
