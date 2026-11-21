using NukeCity.Race;
using NukeCity.Tracks;
using UnityEngine;
using UnityEngine.UIElements;

namespace NukeCity.UI
{
    /// <summary>
    /// Lap number, lap times and the road the car is on, top left, and the
    /// split for each street (sector) as the car finishes it.
    ///
    /// The panel shows the sector the car is on (its street's place in the
    /// lap), the best time driven on that street, and the ideal lap: every
    /// street's best added up, once each has one. The split card under it shows
    /// the street just finished: its time, and how far it was off that street's
    /// best, green when it's a new best and red when it's slower.
    ///
    /// The map credit shows as a card when the circuit loads, rather than
    /// staying on screen. OSM's attribution guidelines allow that for games: a
    /// splash on startup, legible, up long enough to read, with no need for the
    /// player to do anything, and the openstreetmap.org/copyright link with it.
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public class RaceHud : MonoBehaviour
    {
        public const float CreditSeconds = 7f;   // fully readable for the first 5.5 s, then it fades
        public const float SplitSeconds = 5f;    // the split card stays up this long, the last second fading

        public LapTimer timer;
        public Track track;
        /// <summary>The race, in race mode: position, running order, lights.</summary>
        public RaceControl race;

        float _flash;
        float _goShown;
        VisualElement _racePos, _standings, _startLights;
        Label _posNumber, _posOf, _startText;
        readonly System.Collections.Generic.List<VisualElement> _lights = new System.Collections.Generic.List<VisualElement>();
        readonly System.Collections.Generic.List<(VisualElement row, Label pos, VisualElement swatch, Label name, Label gap)> _rows =
            new System.Collections.Generic.List<(VisualElement, Label, VisualElement, Label, Label)>();
        float _creditLeft = CreditSeconds;
        float _splitLeft;
        int _splitStreet = -1;
        float _splitTime = -1f;
        float _splitDelta;
        bool _splitBest;

        VisualElement _race;
        Label _lapLabel, _sectorLabel, _lapTime, _lastLap, _bestLap, _idealLap, _sectorBest, _where;
        VisualElement _split;
        Label _splitTitle, _splitTimeLabel, _splitNote;
        Label _flashLabel;
        VisualElement _creditRow;

        public bool CreditShowing => _creditLeft > 0f;
        public bool SplitShowing => _splitLeft > 0f && _splitStreet >= 0;
        public string SplitTitle => _splitTitle?.text ?? "";

        void OnEnable()
        {
            VisualElement root = GetComponent<UIDocument>().rootVisualElement;
            _race = root.Q("race");
            _lapLabel = root.Q<Label>("lapLabel");
            _sectorLabel = root.Q<Label>("sectorLabel");
            _lapTime = root.Q<Label>("lapTime");
            _lastLap = root.Q<Label>("lastLap");
            _bestLap = root.Q<Label>("bestLap");
            _idealLap = root.Q<Label>("idealLap");
            _sectorBest = root.Q<Label>("sectorBest");
            _where = root.Q<Label>("where");
            _split = root.Q("split");
            _splitTitle = root.Q<Label>("splitTitle");
            _splitTimeLabel = root.Q<Label>("splitTime");
            _splitNote = root.Q<Label>("splitNote");
            _flashLabel = root.Q<Label>("flash");
            _creditRow = root.Q("creditRow");
            _racePos = root.Q("racePos");
            _posNumber = root.Q<Label>("posNumber");
            _posOf = root.Q<Label>("posOf");
            _standings = root.Q("standings");
            _startLights = root.Q("startLights");
            _startText = root.Q<Label>("startText");
            _lights.Clear();
            root.Q("lightsRow")?.Query(className: "light").ForEach(_lights.Add);
        }

        public static string Ordinal(int n)
        {
            int t = n % 100;
            string s = t >= 11 && t <= 13 ? "th" : (n % 10) switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" };
            return n + s;
        }

        /// <summary>A car took the flag: the player's own finish gets the flash.</summary>
        public void OnCarFinished(RaceControl.Entrant e)
        {
            if (!e.isPlayer)
                return;
            _flash = 6f;
            _flashLabel.text = $"FINISHED  {Ordinal(e.position)}";
        }

        void UpdateRace()
        {
            bool racing = race != null && race.entrants.Count > 0;
            _racePos?.EnableInClassList("hidden", !racing);
            _standings?.EnableInClassList("hidden", !racing || race.Over);   // the results take over
            if (!racing)
            {
                _startLights?.EnableInClassList("hidden", true);
                return;
            }
            RaceControl.Entrant me = race.Player;
            _posNumber.text = me.position.ToString();
            _posOf.text = "/" + race.entrants.Count;
            _lapLabel.text = me.finished ? "FINISHED" : race.phase == RaceControl.Phase.Racing
                ? $"LAP {Mathf.Clamp(me.lap + 1, 1, race.laps)} / {race.laps}" : $"{race.laps} {(race.laps == 1 ? "LAP" : "LAPS")}";

            // running order
            while (_rows.Count < race.order.Count)
            {
                var row = new VisualElement { pickingMode = PickingMode.Ignore };
                row.AddToClassList("standing-row");
                var pos = new Label { pickingMode = PickingMode.Ignore };
                pos.AddToClassList("standing-pos");
                var swatch = new VisualElement { pickingMode = PickingMode.Ignore };
                swatch.AddToClassList("standing-swatch");
                var name = new Label { pickingMode = PickingMode.Ignore };
                name.AddToClassList("standing-name");
                var gap = new Label { pickingMode = PickingMode.Ignore };
                gap.AddToClassList("standing-gap");
                row.Add(pos);
                row.Add(swatch);
                row.Add(name);
                row.Add(gap);
                _standings.Add(row);
                _rows.Add((row, pos, swatch, name, gap));
            }
            for (int k = 0; k < race.order.Count; k++)
            {
                RaceControl.Entrant e = race.order[k];
                var r = _rows[k];
                r.pos.text = (k + 1).ToString();
                r.swatch.style.backgroundColor = e.colour;
                r.name.text = e.name;
                r.gap.text = e.finished ? (k == 0 ? LapTimer.FormatTime(e.finishTime) : race.GapAhead(e)) : race.phase == RaceControl.Phase.Grid || race.phase == RaceControl.Phase.Countdown ? "" : race.GapAhead(e);
                r.row.EnableInClassList("standing-you", e.isPlayer);
            }

            // start lights: one on every 0.6 s, then all out, and GO
            bool counting = race.phase == RaceControl.Phase.Countdown;
            if (race.phase == RaceControl.Phase.Racing && race.raceTime < 0.05)
                _goShown = 1.4f;
            _goShown = Mathf.Max(_goShown - Time.deltaTime, 0f);
            _startLights.EnableInClassList("hidden", !counting && race.phase != RaceControl.Phase.Grid && _goShown <= 0f);
            int lit = counting ? Mathf.Clamp(Mathf.FloorToInt((RaceControl.CountdownSeconds - race.countdown) / (RaceControl.CountdownSeconds / _lights.Count)) + 1, 0, _lights.Count) : 0;
            for (int k = 0; k < _lights.Count; k++)
                _lights[k].EnableInClassList("light-on", k < lit);
            _startText.text = _goShown > 0f ? "GO!" : "";
        }

        public void OnLap(float lapTime, bool isBest)
        {
            _flash = 4f;
            _flashLabel.text = (isBest ? "BEST LAP  " : "LAP  ") + LapTimer.FormatTime(lapTime);
        }

        /// <summary>A street finished: put its split up. `time` is -1 if it didn't count.</summary>
        public void OnSector(int street, float time, float delta, bool isBest)
        {
            _splitLeft = SplitSeconds;
            _splitStreet = street;
            _splitTime = time;
            _splitDelta = delta;
            _splitBest = isBest;
        }

        /// <summary>
        /// What the split card says after the time: "-0.312" or "+0.312" against
        /// the street's best, "BEST" the first time it's driven, "NO TIME" if it
        /// didn't count.
        /// </summary>
        public string SplitNote()
        {
            if (_splitTime < 0f)
                return "NO TIME";
            if (_splitDelta == 0f && _splitBest)
                return "BEST";
            return _splitDelta.ToString("+0.000;-0.000;+0.000");
        }

        void Update()
        {
            float dt = Time.deltaTime;
            _flash = Mathf.Max(_flash - dt, 0f);
            _creditLeft = Mathf.Max(_creditLeft - dt, 0f);
            _splitLeft = Mathf.Max(_splitLeft - dt, 0f);
            if (_race == null)
                return;
            bool live = timer != null && track != null && track.Built;
            _race.EnableInClassList("hidden", !live);
            _creditRow.EnableInClassList("hidden", !live || _creditLeft <= 0f);
            _creditRow.style.opacity = Mathf.Clamp01(_creditLeft / 1.5f);
            _flashLabel.EnableInClassList("hidden", _flash <= 0f);
            _flashLabel.style.opacity = Mathf.Clamp01(_flash);
            if (!live)
                return;

            _lapLabel.text = timer.running ? $"LAP {timer.lap + 1}" : "TO THE LINE";
            _sectorLabel.text = timer.street >= 0 ? $"SECTOR {timer.street + 1} / {track.streets.Count}" : "";
            _lapTime.text = LapTimer.FormatTime(timer.running ? timer.lapTime : -1f);
            _lastLap.text = "LAST  " + LapTimer.FormatTime(timer.lastLap);
            _bestLap.text = "BEST  " + LapTimer.FormatTime(timer.bestLap);
            float streetBest = timer.street >= 0 && timer.street < timer.bestSectors.Length ? timer.bestSectors[timer.street] : -1f;
            _idealLap.text = "IDEAL  " + LapTimer.FormatTime(timer.IdealLap());
            _sectorBest.text = "SECTOR BEST  " + LapTimer.FormatTime(streetBest);
            string where = track.SectionName(Mathf.Max(timer.index, 0));
            _where.text = $"{where}  ·  {timer.DistanceIntoLap / 1000f:F1} / {track.Length / 1000f:F1} km";

            UpdateRace();

            bool split = SplitShowing;
            _split.EnableInClassList("hidden", !split);
            if (split)
            {
                _split.style.opacity = Mathf.Clamp01(_splitLeft);
                _split.EnableInClassList("split-faster", _splitTime >= 0f && _splitBest);
                _split.EnableInClassList("split-slower", _splitTime >= 0f && !_splitBest);
                _splitTitle.text = $"SECTOR {_splitStreet + 1}  ·  {track.streets[_splitStreet].name}";
                _splitTimeLabel.text = _splitTime >= 0f ? LapTimer.FormatTime(_splitTime) : "";
                _splitTimeLabel.EnableInClassList("hidden", _splitTime < 0f);
                _splitNote.text = SplitNote();
            }
        }
    }
}
