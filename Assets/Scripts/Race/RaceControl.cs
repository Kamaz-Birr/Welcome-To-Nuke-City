using System;
using System.Collections.Generic;
using NukeCity.Tracks;
using NukeCity.Vehicles;
using UnityEngine;

namespace NukeCity.Race
{
    /// <summary>
    /// A race from a standing start: the grid, the countdown, laps and positions
    /// for every car, the flag and the results. The player starts at the back;
    /// the AI drivers ahead are spread in pace, the quickest on pole.
    /// </summary>
    [DefaultExecutionOrder(-70)]
    public class RaceControl : MonoBehaviour
    {
        public enum Phase { Grid, Countdown, Racing, Finished }

        public class Entrant
        {
            public string name;
            public string carName = "";
            public Vehicle car;
            public RaceDriver driver;     // null for the player until the flag
            public bool isPlayer;
            public Color colour;
            public int index = -1;        // nearest racing-line sample
            public int lap = -1;          // laps completed; -1 on the grid, behind the line
            public bool halfway = true;   // passed halfway since the last crossing (true on the grid)
            public double lapStart;
            public double lastLap = -1, bestLap = -1;
            public bool finished;
            public double finishTime = -1;
            public int position;
            public float RaceDistance;    // metres from the start, laps included

            public override string ToString() => $"{position}. {name} lap {lap} {RaceDistance:F0} m";
        }

        /// <summary>Drivers' names for the AI field. Made up.</summary>
        static readonly string[] Names = { "Tunde Bakare", "Chioma Eze", "Emeka Obi", "Aisha Bello", "Kunle Adeyemi", "Ngozi Nwosu", "Bayo Coker" };
        static readonly Color[] Colours =
        {
            new Color(0.85f, 0.12f, 0.10f), new Color(0.10f, 0.35f, 0.85f), new Color(0.08f, 0.60f, 0.32f),
            new Color(0.95f, 0.55f, 0.05f), new Color(0.92f, 0.92f, 0.90f), new Color(0.45f, 0.15f, 0.65f),
            new Color(0.12f, 0.12f, 0.13f),
        };

        public const float GridBack = 6f;      // pole position: the car's centre this far behind the line
        public const float RowGap = 9f;        // metres between grid rows (the longest car is 4.9 m)
        public const float CountdownSeconds = 3f;
        public const float LightsUp = 1.5f;    // the grid sits this long before the lights start
        public const float WaitAfterPlayer = 20f;   // after the player's flag, the rest get this long to finish

        public Track track;
        public Vehicle player;
        [Tooltip("The pool the AI drivers' cars come from")]
        public CarCatalog cars;
        [Tooltip("Without a catalog, every AI driver races this car")]
        public GameObject carPrefab;
        [Tooltip("Shuffle the AI's cars; off for a repeatable grid (tests)")]
        public bool shuffleCars = true;
        public int laps = 2;
        public int opponents = 5;

        public Phase phase = Phase.Grid;
        public double raceTime;               // since the lights went out
        public float countdown;               // seconds of countdown left
        public readonly List<Entrant> entrants = new List<Entrant>();
        public readonly List<Entrant> order = new List<Entrant>();   // running order, leader first
        public Entrant Player { get; private set; }

        public event Action<Entrant> CarFinished;
        public event Action RaceOver;

        float _gridTimer;
        float _afterPlayer;
        int _finishers;

        /// <summary>Puts the field on the grid, the player at the back. Call once, after the track is built.</summary>
        public void Setup(Func<Pose, Pose> resetTarget)
        {
            int n = Mathf.Clamp(opponents, 0, RaceSetup.MaxOpponents) + 1;
            List<CarCatalog.Entry> aiCars = AiCars();
            var field = new List<Vehicle>();
            for (int k = 0; k < n; k++)
            {
                bool isPlayer = k == n - 1;
                CarCatalog.Entry entry = !isPlayer && aiCars.Count > 0 ? aiCars[k % aiCars.Count] : null;
                Vehicle car = isPlayer ? player : Instantiate(entry != null ? entry.prefab : carPrefab).GetComponent<Vehicle>();
                if (!isPlayer)
                {
                    car.name = $"AI {k + 1} ({Names[k % Names.Length]})";
                    car.playerControlled = false;
                    car.resetTarget = resetTarget;
                    Paint(car, Colours[k % Colours.Length]);
                }
                CarCatalog.Entry own = cars != null ? cars.Find(car.carId) : null;
                var e = new Entrant
                {
                    name = isPlayer ? "You" : Names[k % Names.Length],
                    carName = own != null ? own.displayName : "",
                    car = car,
                    isPlayer = isPlayer,
                    colour = isPlayer ? new Color(1f, 0.76f, 0f) : Colours[k % Colours.Length],
                };
                Pose pose = GridSlot(k);
                pose.position.y += 0.05f;
                car.Body.position = pose.position;
                car.Body.rotation = pose.rotation;
                car.transform.SetPositionAndRotation(pose.position, pose.rotation);
                car.Body.linearVelocity = Vector3.zero;
                car.Body.angularVelocity = Vector3.zero;
                car.held = true;
                e.index = track.Nearest(pose.position);
                entrants.Add(e);
                field.Add(car);
                if (isPlayer)
                    Player = e;
            }
            // pace from pole (quickest) back: a spread the player can race into
            for (int k = 0; k < n - 1; k++)
            {
                Entrant e = entrants[k];
                var d = e.car.gameObject.AddComponent<RaceDriver>();
                d.track = track;
                d.car = e.car;
                d.field = field;
                float pace = n > 2 ? (float)k / (n - 2) : 0f;     // 0 = pole, 1 = just ahead of the player
                // every car its own limits: the skill levels were set for the Nuke
                // Hatch's tyres (1.1); a grippier car corners and brakes harder
                float grip = e.car.PeakGrip / 1.1f;
                d.cornerG = Mathf.Lerp(0.92f, 0.80f, pace) * grip;
                d.braking = Mathf.Lerp(7.2f, 6.2f, pace) * grip;
                d.accel = Mathf.Lerp(3.4f, 3.0f, pace);
                d.topSpeed = e.car.TopSpeedEstimate * 0.97f;
                d.wheelbase = e.car.Wheelbase;
                d.lane = GridLateral(k) * 0.5f;
                e.driver = d;
            }
            UpdateOrder();
            phase = Phase.Grid;
            _gridTimer = LightsUp;
        }

        /// <summary>
        /// The AI's cars from the pool: every car but the player's first, in a
        /// shuffled order, then the player's own, so a field of five shows every
        /// other car in the pool.
        /// </summary>
        List<CarCatalog.Entry> AiCars()
        {
            var list = new List<CarCatalog.Entry>();
            if (cars == null)
                return list;
            CarCatalog.Entry playerCar = null;
            foreach (CarCatalog.Entry c in cars.cars)
            {
                if (c.prefab == null)
                    continue;
                if (player != null && c.id == player.carId)
                    playerCar = c;
                else
                    list.Add(c);
            }
            if (shuffleCars)
            {
                for (int i = list.Count - 1; i > 0; i--)
                {
                    int j = UnityEngine.Random.Range(0, i + 1);
                    (list[i], list[j]) = (list[j], list[i]);
                }
            }
            if (playerCar != null)
                list.Add(playerCar);
            // the grid as qualifying would set it: the quickest cars at the front,
            // so nobody launches into a slower car ahead
            int field = Mathf.Min(list.Count, Mathf.Clamp(opponents, 0, RaceSetup.MaxOpponents));
            List<CarCatalog.Entry> racing = list.GetRange(0, field);
            racing.Sort((a, b) => (b.powerHp / (float)b.weightKg).CompareTo(a.powerHp / (float)a.weightKg));
            list.RemoveRange(0, field);
            list.InsertRange(0, racing);
            return list;
        }

        /// <summary>Two by two, staggered, behind the line; single file where the road is narrow.</summary>
        public Pose GridSlot(int k)
        {
            float s0 = -GridBack;
            int i0 = track.IndexAt(s0);
            bool twoWide = track.widths[i0] >= 7f;
            float s = twoWide ? s0 - (k / 2) * RowGap - (k % 2) * RowGap * 0.5f : s0 - k * RowGap * 0.85f;
            return track.PoseAt(s, twoWide ? GridLateral(k) : 0f);
        }

        float GridLateral(int k)
        {
            float half = track.widths[track.IndexAt(-GridBack)] * 0.5f;
            return (k % 2 == 0 ? -1f : 1f) * Mathf.Min(half * 0.45f, 2.2f);
        }

        static void Paint(Vehicle car, Color colour)
        {
            var block = new MaterialPropertyBlock();
            foreach (Renderer r in car.GetComponentsInChildren<Renderer>())
            {
                Material[] mats = r.sharedMaterials;
                for (int m = 0; m < mats.Length; m++)
                {
                    if (mats[m] == null || !mats[m].name.StartsWith("Paint"))
                        continue;
                    r.GetPropertyBlock(block, m);
                    block.SetColor("_BaseColor", colour);
                    r.SetPropertyBlock(block, m);
                }
            }
        }

        void FixedUpdate()
        {
            if (entrants.Count == 0)
                return;
            float dt = Time.fixedDeltaTime;
            switch (phase)
            {
                case Phase.Grid:
                    _gridTimer -= dt;
                    if (_gridTimer <= 0f)
                    {
                        phase = Phase.Countdown;
                        countdown = CountdownSeconds;
                    }
                    break;
                case Phase.Countdown:
                    countdown -= dt;
                    if (countdown <= 0f)
                    {
                        countdown = 0f;
                        phase = Phase.Racing;
                        raceTime = 0;
                        foreach (Entrant e in entrants)
                        {
                            e.car.held = false;
                            e.lapStart = 0;
                        }
                    }
                    break;
                case Phase.Racing:
                case Phase.Finished:
                    raceTime += dt;
                    foreach (Entrant e in entrants)
                        Follow(e);
                    UpdateOrder();
                    if (phase == Phase.Finished)
                    {
                        _afterPlayer += dt;
                        if (_finishers == entrants.Count || _afterPlayer > WaitAfterPlayer)
                            EndRace();
                    }
                    break;
            }
        }

        void Follow(Entrant e)
        {
            int prev = e.index;
            e.index = track.Nearest(e.car.Body.position, e.index);
            float d = track.distances[e.index];
            float prevD = prev >= 0 ? track.distances[prev] : d;
            float L = track.Length;
            if (d > L * 0.4f && d < L * 0.6f)
                e.halfway = true;
            if (prevD > L - 60f && d < 60f && e.halfway)
            {
                e.lap++;
                e.halfway = false;
                if (e.lap >= 1)
                {
                    double t = raceTime - e.lapStart;
                    e.lastLap = t;
                    if (e.bestLap < 0 || t < e.bestLap)
                        e.bestLap = t;
                }
                e.lapStart = raceTime;
                if (!e.finished && e.lap >= laps && !Over)
                    Finish(e);
            }
            else if (prevD < 60f && d > L - 60f && e.lap >= 0)
            {
                e.lap--;              // backwards over the line
                e.halfway = true;
            }
            e.RaceDistance = e.lap * L + d;
        }

        void Finish(Entrant e)
        {
            e.finished = true;
            e.finishTime = raceTime;
            _finishers++;
            if (e.isPlayer)
            {
                phase = Phase.Finished;
                // the car drives itself home, gently (a test may already have a driver in it)
                var d = e.car.GetComponent<RaceDriver>();
                if (d == null)
                {
                    d = e.car.gameObject.AddComponent<RaceDriver>();
                    d.track = track;
                    d.car = e.car;
                    d.field = new List<Vehicle>();
                    foreach (Entrant o in entrants)
                        d.field.Add(o.car);
                }
                d.paceScale = 0.6f;
                e.driver = d;
            }
            else if (e.driver != null)
            {
                e.driver.paceScale = 0.75f;
            }
            CarFinished?.Invoke(e);
        }

        void EndRace()
        {
            if (phase != Phase.Finished || _afterPlayer < 0f)
                return;
            _afterPlayer = -1e9f;          // once
            // whoever hasn't finished is placed by where they are, timed by their pace so far
            foreach (Entrant e in entrants)
            {
                if (e.finished)
                    continue;
                float remaining = laps * track.Length - e.RaceDistance;
                double pace = raceTime / Math.Max(e.RaceDistance, 1f);
                e.finishTime = raceTime + remaining * pace;
            }
            UpdateOrder();
            RaceOver?.Invoke();
        }

        public bool Over => _afterPlayer < -1f;

        void UpdateOrder()
        {
            order.Clear();
            order.AddRange(entrants);
            order.Sort((a, b) =>
            {
                if (a.finished != b.finished)
                    return a.finished ? -1 : 1;
                if (a.finished)
                    return a.finishTime.CompareTo(b.finishTime);
                if (Over)
                    return a.finishTime.CompareTo(b.finishTime);
                return b.RaceDistance.CompareTo(a.RaceDistance);
            });
            for (int k = 0; k < order.Count; k++)
                order[k].position = k + 1;
        }

        /// <summary>Gap to the car in front, as "+1.234" seconds, or "+1 LAP".</summary>
        public string GapAhead(Entrant e)
        {
            int k = order.IndexOf(e);
            if (k <= 0)
                return "";
            Entrant front = order[k - 1];
            if (front.finished && e.finished)
                return "+" + (e.finishTime - front.finishTime).ToString("0.000");
            float metres = front.RaceDistance - e.RaceDistance;
            if (metres > track.Length)
                return $"+{Mathf.FloorToInt(metres / track.Length)} LAP";
            float speed = Mathf.Max(e.car.Body.linearVelocity.magnitude, 5f);
            return "+" + (metres / speed).ToString("0.0");
        }
    }
}
