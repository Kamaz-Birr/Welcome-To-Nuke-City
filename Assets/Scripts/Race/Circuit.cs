using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using NukeCity.CameraRig;
using NukeCity.Input;
using NukeCity.Tracks;
using NukeCity.UI;
using NukeCity.Vehicles;
using UnityEngine;

namespace NukeCity.Race
{
    /// <summary>
    /// A circuit: the track, the car on the grid, the chase camera and the HUD.
    ///
    /// Command-line options for a built player:
    ///   --demo                  the autopilot drives
    ///   --at=metres             start that far round the lap instead of on the grid
    ///   --shot=file.png         save a screenshot and quit
    ///   --shot-frame=n          frame to capture (default 240)
    ///   --aerial=metres         a fixed camera that high over the circuit, looking down
    ///   --cam=x,y,z,tx,ty,tz    a fixed camera at x,y,z looking at tx,ty,tz
    /// </summary>
    [DefaultExecutionOrder(-80)]
    public class Circuit : MonoBehaviour
    {
        public const float GridBack = 6f;      // pole position: the car's centre this far behind the line
        public const float FallLimit = -30f;   // a car this far below the ground has left the world: reset it

        public Track track;
        public Vehicle car;
        public ChaseCamera chaseCamera;
        public Gauges gauges;
        public RaceHud raceHud;
        public Minimap minimap;
        public PadRumble rumble;
        public LapTimer timer;
        [Tooltip("The circuits the menu can choose from")]
        public CircuitCatalog catalog;
        [Tooltip("The cars: the player's choice, and the pool the AI drivers race in")]
        public CarCatalog cars;
        [Tooltip("The car the AI drivers race in when there is no catalog")]
        public GameObject opponentPrefab;

        /// <summary>The race, in race mode (null otherwise).</summary>
        public RaceControl Race { get; private set; }
        /// <summary>The catalog entry being driven, if the menu chose one.</summary>
        public CircuitCatalog.Entry Entry { get; private set; }
        public RaceMode Mode => RaceSetup.Mode;

        readonly Dictionary<string, string> _args = new Dictionary<string, string>();

        void Awake()
        {
            // before the track's own Awake builds it (this script runs first)
            if (catalog != null && !string.IsNullOrEmpty(RaceSetup.CircuitId))
            {
                Entry = catalog.Find(RaceSetup.CircuitId);
                if (Entry != null)
                    track.Use(Entry);
                else
                    Debug.LogWarning($"circuit: no circuit '{RaceSetup.CircuitId}' in the catalog");
            }
            UseChosenCar();
        }

        /// <summary>
        /// Swaps the scene's car for the one the menu chose, in the same place.
        /// The rest of the scene picks the car up from here in Start.
        /// </summary>
        void UseChosenCar()
        {
            if (cars == null || car == null || string.IsNullOrEmpty(RaceSetup.CarId) || car.carId == RaceSetup.CarId)
                return;
            CarCatalog.Entry entry = cars.Find(RaceSetup.CarId);
            if (entry == null || entry.prefab == null)
            {
                Debug.LogWarning($"circuit: no car '{RaceSetup.CarId}' in the catalog");
                return;
            }
            GameObject old = car.gameObject;
            old.SetActive(false);
            var chosen = Instantiate(entry.prefab, old.transform.position, old.transform.rotation);
            chosen.name = entry.id;
            car = chosen.GetComponent<Vehicle>();
            car.playerControlled = true;
            Destroy(old);
        }

        void Start()
        {
            ParseArgs();
            track.Build();
            if (RaceSetup.Mode == RaceMode.Race && (cars != null || opponentPrefab != null))
            {
                Race = gameObject.AddComponent<RaceControl>();
                Race.track = track;
                Race.player = car;
                Race.cars = cars;
                Race.carPrefab = opponentPrefab;
                Race.laps = RaceSetup.Laps > 0 ? RaceSetup.Laps : Entry != null ? Entry.raceLaps : 2;
                Race.opponents = RaceSetup.Opponents;
                Race.Setup(BackOnTrack);
                chaseCamera.Snap();
            }
            else if (_args.TryGetValue("at", out string at))
            {
                PlaceCar(float.Parse(at, CultureInfo.InvariantCulture), 0f);
            }
            else
            {
                int i = track.WrapIndex(Mathf.RoundToInt(-GridBack / track.Step));
                PlaceCar(-GridBack, track.widths[i] * 0.5f * 0.45f);
            }
            chaseCamera.Target = car;
            car.resetTarget = BackOnTrack;
            car.WasReset += timer.FindCar;
            gauges.vehicle = car;
            rumble.vehicle = car;
            timer.track = track;
            timer.car = car;
            raceHud.timer = timer;
            raceHud.track = track;
            raceHud.race = Race;
            if (Race != null)
                Race.CarFinished += raceHud.OnCarFinished;
            minimap.track = track;
            minimap.car = car;
            minimap.timer = timer;
            timer.LapCompleted += raceHud.OnLap;
            timer.SectorCompleted += raceHud.OnSector;

            if (_args.TryGetValue("aerial", out string aerial))
            {
                Vector3 centre = Vector3.zero;
                foreach (Vector3 p in track.points)
                    centre += p;
                centre /= track.Count;
                float h = float.Parse(aerial, CultureInfo.InvariantCulture);
                chaseCamera.Target = null;
                RenderSettings.fog = false;   // haze would hide it all from up here
                chaseCamera.transform.position = centre + new Vector3(0f, h, -h * 0.75f);
                chaseCamera.transform.LookAt(centre, Vector3.up);
            }
            if (_args.TryGetValue("cam", out string cam))
            {
                string[] c = cam.Split(',');
                if (c.Length == 6)
                {
                    float F(int k) => float.Parse(c[k], CultureInfo.InvariantCulture);
                    chaseCamera.Target = null;
                    chaseCamera.transform.position = new Vector3(F(0), F(1), F(2));
                    chaseCamera.transform.LookAt(new Vector3(F(3), F(4), F(5)), Vector3.up);
                }
            }
            if (_args.ContainsKey("demo"))
            {
                var pilot = gameObject.AddComponent<Autopilot>();
                pilot.track = track;
                pilot.car = car;
            }
            if (_args.TryGetValue("shot", out string shot))
                StartCoroutine(Screenshot(shot, int.Parse(_args.GetValueOrDefault("shot-frame", "240"))));
        }

        /// <summary>Puts the car on the racing line, s metres round the lap, facing forward.</summary>
        public void PlaceCar(float s, float lateral)
        {
            Pose pose = track.PoseAt(s, lateral);
            pose.position.y += 0.05f;
            car.Body.position = pose.position;
            car.Body.rotation = pose.rotation;
            car.transform.SetPositionAndRotation(pose.position, pose.rotation);
            car.Body.linearVelocity = Vector3.zero;
            car.Body.angularVelocity = Vector3.zero;
            chaseCamera.Snap();
            if (timer != null)
                timer.FindCar();   // it wasn't driven there: look for it afresh
        }

        /// <summary>
        /// Reset puts the car back on the racing line where it is, facing round
        /// the lap, keeping its place across the road but clear of the barriers.
        /// </summary>
        Pose BackOnTrack(Pose current)
        {
            int i = track.Nearest(current.position);
            float room = Mathf.Max(track.widths[i] * 0.5f - 1.6f, 0f);
            float lateral = Mathf.Clamp(track.LateralOffset(current.position, i), -room, room);
            Pose pose = track.PoseAt(track.distances[i], lateral);
            pose.position.y += 0.6f;
            return pose;
        }

        /// <summary>
        /// The ground reaches kilometres past the map, but a car that still finds
        /// a way out of the world (off the far edge, or through the floor) is put
        /// back on the track rather than left to fall.
        /// </summary>
        void FixedUpdate()
        {
            if (car != null && car.Body.position.y < FallLimit)
                car.ResetCar();
        }

        IEnumerator Screenshot(string path, int frame)
        {
            // frame times over the run, skipping the first 60 (loading settles)
            var times = new List<float>();
            for (int i = 0; i < frame; i++)
            {
                yield return null;
                if (i >= 60)
                    times.Add(Time.unscaledDeltaTime);
            }
            if (times.Count > 0)
            {
                times.Sort();
                float avg = 0f;
                foreach (float t in times)
                    avg += t;
                avg /= times.Count;
                float low1 = times[Mathf.Min(times.Count - 1, Mathf.FloorToInt(times.Count * 0.99f))];
                Debug.Log($"frames: {times.Count}, average {1f / avg:F0} fps ({avg * 1000f:F1} ms), " +
                          $"1% low {1f / low1:F0} fps, worst {times[times.Count - 1] * 1000f:F0} ms, " +
                          $"at {Screen.width}x{Screen.height}, quality '{QualitySettings.names[QualitySettings.GetQualityLevel()]}'");
            }
            yield return new WaitForEndOfFrame();
            ScreenCapture.CaptureScreenshot(path);
            Debug.Log("screenshot: " + path);
            yield return null;
            yield return null;
            Application.Quit();
        }

        void ParseArgs()
        {
            foreach (string arg in Environment.GetCommandLineArgs())
            {
                if (!arg.StartsWith("--"))
                    continue;
                string s = arg.Substring(2);
                int eq = s.IndexOf('=');
                if (eq >= 0)
                    _args[s.Substring(0, eq)] = s.Substring(eq + 1);
                else
                    _args[s] = "";
            }
        }
    }
}
