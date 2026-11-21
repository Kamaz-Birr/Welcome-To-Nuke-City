using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace NukeCity.Tracks
{
    /// <summary>One street of the lap, standing in for a sector: metres round the lap it runs from and to.</summary>
    [Serializable]
    public class Street
    {
        public string name;
        public float from;
        public float to;   // below `from` for the street over the start/finish line
    }

    /// <summary>A barricade across one of the other painted roads.</summary>
    public class Barricade
    {
        public GameObject root;
        public Vector3 at;          // where it stands
        public Vector3 along;       // which way the road runs through it
        public float width;
        public bool breakable;      // plastic water barriers a car smashes through; otherwise concrete
        public readonly List<Rigidbody> pieces = new List<Rigidbody>();
    }

    /// <summary>
    /// A circuit built from the files tools/osm/build_track.py makes out of
    /// OpenStreetMap: track.json (the racing line), roads.json (every other
    /// road the user painted, and the barricades) and scenery.json (the city).
    ///
    /// Builds the racing surface (lane lines, kerbs and the grid are painted on
    /// by the Road shader), low barriers along both edges with arrow boards at
    /// the corners, bridge decks and pillars, the other painted roads (drivable,
    /// closed off from the circuit by barricades a car can smash through, and
    /// shut for good where the paint stops), and around it every building, rail
    /// line and tree in the data, on a ground map with the lagoon.
    ///
    /// Coordinates are metres: x east, y up, z north, origin on the
    /// start/finish line. The data files keep Godot's z (south), so every z is
    /// turned round as it's read; left and right of the road are unchanged.
    /// The racing line is a closed loop sampled every `Step` metres; the lap
    /// timer and the autopilot ask this component where the car is on it.
    /// </summary>
    public partial class Track : MonoBehaviour
    {
        public const float RoadLift = 0.08f;       // the circuit sits just above the ground...
        public const float BranchLift = 0.065f;    // ...and a touch above the other painted roads where they meet it
        /// <summary>
        /// Where two of the other roads lie over each other, each is a layer
        /// lower than the one on top (build_track.py picks the layers), so the
        /// two never fight over which is drawn in front.
        /// </summary>
        public const float LayerStep = 0.012f;
        public const float WallHeight = 0.7f;      // low concrete dividers: a driver sees over them...
        /// <summary>
        /// ...but they push back up to this height. The car's body reaches a
        /// metre up, so a wall as low as it looks would let the body ride up onto
        /// it and roll the car over; this invisible lip keeps it sliding along.
        /// </summary>
        public const float WallReachUp = 1.3f;
        public const float WallGap = 0.25f;        // barrier face this far outside the road edge
        public const float WallThick = 0.45f;
        public const float MinStreet = 25f;        // m: a named stretch shorter than this is a bit of junction

        [Header("Data (from tools/osm/build_track.py)")]
        public TextAsset trackData;
        public TextAsset roadsData;
        public TextAsset sceneryData;
        public Texture2D groundMap;
        [Tooltip("Off in tests that only need the road.")]
        public bool buildScenery = true;

        [Header("Materials")]
        public Material roadMaterial;
        public Material surfaceMaterial;
        public Material buildingMaterial;
        public Material groundMaterial;
        public Material boardMaterial;

        [Header("Props")]
        public GameObject palm;
        public GameObject shadeTree;

        public float Length { get; private set; }
        public float Step { get; private set; } = 2f;
        public Vector3[] points;       // centre of the road surface
        public Vector3[] rights;       // horizontal unit vectors to the driver's right
        public Vector3[] tangents;
        public float[] widths;
        public float[] distances;      // distance from the start/finish line
        public int[] kerbs;
        public int[] lanes;
        public int[] walls;            // bit 1: barrier on the left at this sample, bit 2: on the right
        /// <summary>
        /// The lap as the streets it runs along, which stand in for sectors.
        /// Bits of junction shorter than MinStreet count as part of the street
        /// before them.
        /// </summary>
        public readonly List<Street> streets = new List<Street>();
        public readonly List<Barricade> barricades = new List<Barricade>();
        public Rect floorArea;          // x/z extent of the ground's collision
        public string TrackName { get; private set; } = "";
        public string Attribution { get; private set; } = "";
        public bool Built { get; private set; }

        readonly List<(float from, string name)> _sections = new List<(float, string)>();
        readonly List<Vector2> _bridges = new List<Vector2>();
        JObject _data;
        JObject _roads;
        JObject _scenery;

        /// <summary>
        /// Set by tests that load a circuit scene but only need the road: every
        /// Track built while it's on leaves the city out.
        /// </summary>
        public static bool SkipScenery;

        /// <summary>
        /// Statics outlive a Play session (see DrivingActions.ResetStatics): a
        /// test stopped partway must not leave the next session without a city.
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            SkipScenery = false;
        }

        void Awake()
        {
            if (SkipScenery)
                buildScenery = false;
            Build();
        }

        /// <summary>
        /// Builds this circuit instead of the one the scene was saved with. Only
        /// before the track is built: the race scene calls it from its Awake,
        /// which runs first.
        /// </summary>
        public void Use(CircuitCatalog.Entry circuit)
        {
            if (Built)
            {
                Debug.LogWarning($"track: already built, can't switch to {circuit.displayName}");
                return;
            }
            trackData = circuit.track;
            roadsData = circuit.roads;
            sceneryData = circuit.scenery;
            groundMap = circuit.ground;
        }

        /// <summary>Loads the data and builds the circuit (once; Awake calls it).</summary>
        public void Build()
        {
            if (Built)
                return;
            float t0 = Time.realtimeSinceStartup;
            Load();
            BuildRoad();
            BuildBranches();
            BuildWalls();
            BuildSupports();
            BuildStart();
            BuildFloor();
            BuildBarricades();
            BuildArrows();
            if (buildScenery)
            {
                BuildGround();
                BuildRail();
                BuildBuildings();
                BuildProps();
            }
            Built = true;
            Debug.Log($"track: {TrackName}, {Length / 1000f:F3} km, built in {(Time.realtimeSinceStartup - t0) * 1000f:F0} ms");
        }

        // ------------------------------------------------------------------
        // Queries

        public int Count => points.Length;

        public int WrapIndex(int i)
        {
            int n = points.Length;
            return ((i % n) + n) % n;
        }

        /// <summary>
        /// Index of the racing-line sample closest to pos. With a hint (the last
        /// answer) only nearby samples are searched, which is all a moving car needs.
        /// </summary>
        public int Nearest(Vector3 pos, int hint = -1)
        {
            int n = points.Length;
            int best = 0;
            float bestD = float.PositiveInfinity;
            if (hint < 0)
            {
                for (int i = 0; i < n; i += 8)
                {
                    float d = FlatDist2(points[i], pos);
                    if (d < bestD)
                    {
                        bestD = d;
                        best = i;
                    }
                }
                hint = best;
            }
            for (int k = -48; k <= 48; k++)
            {
                int i = WrapIndex(hint + k);
                float d = FlatDist2(points[i], pos);
                if (d < bestD)
                {
                    bestD = d;
                    best = i;
                }
            }
            return best;
        }

        /// <summary>Signed distance along the lap from sample a to sample b, the short way round.</summary>
        public float DistanceBetween(int a, int b)
        {
            float d = distances[b] - distances[a];
            if (d > Length * 0.5f)
                d -= Length;
            else if (d < -Length * 0.5f)
                d += Length;
            return d;
        }

        /// <summary>How far pos is from the centre line, positive to the right.</summary>
        public float LateralOffset(Vector3 pos, int i)
        {
            return Vector3.Dot(pos - points[i], rights[i]);
        }

        /// <summary>
        /// A pose on the racing line `s` metres from the start (negative is
        /// behind it), `lateral` metres right of centre, facing the way the lap runs.
        /// </summary>
        public Pose PoseAt(float s, float lateral = 0f)
        {
            int i = IndexAt(s);
            return new Pose(points[i] + rights[i] * lateral, Quaternion.LookRotation(tangents[i], Vector3.up));
        }

        /// <summary>The centre lines of the other painted roads, as (x, z) points, for maps.</summary>
        public List<Vector2[]> SideRoadLines()
        {
            var output = new List<Vector2[]>();
            foreach (JToken r in _roads["roads"])
            {
                float[] p = r["p"].ToObject<float[]>();
                int n = p.Length / 5;
                if (n < 2)
                    continue;
                var line = new Vector2[n];
                for (int k = 0; k < n; k++)
                    line[k] = new Vector2(p[k * 5], -p[k * 5 + 2]);
                output.Add(line);
            }
            return output;
        }

        /// <summary>The sample nearest `s` metres round the lap (negative is behind the line).</summary>
        public int IndexAt(float s)
        {
            float d = Mathf.Repeat(s, Length);
            int i = Array.BinarySearch(distances, d);
            if (i < 0)
                i = ~i;
            if (i >= points.Length)
                return 0;
            if (i > 0 && d - distances[i - 1] < distances[i] - d)
                i--;
            return WrapIndex(i);
        }

        /// <summary>The name of the street sample i is on.</summary>
        public string SectionName(int i)
        {
            return streets.Count > 0 ? streets[StreetAt(i)].name : "";
        }

        /// <summary>Which of `streets` sample i is on.</summary>
        public int StreetAt(int i)
        {
            float s = distances[i];
            for (int k = 0; k < streets.Count; k++)
            {
                float from = streets[k].from;
                float to = streets[k].to;
                if (from < to ? s >= from && s < to : s >= from || s < to)
                    return k;
            }
            return 0;
        }

        /// <summary>Metres from the start of street k to its end.</summary>
        public float StreetLength(int k)
        {
            float d = streets[k].to - streets[k].from;
            return d > 0f ? d : d + Length;
        }

        static float FlatDist2(Vector3 a, Vector3 b)
        {
            float dx = a.x - b.x, dz = a.z - b.z, dy = a.y - b.y;
            return dx * dx + dz * dz + 0.25f * dy * dy;
        }

        // ------------------------------------------------------------------
        // Loading

        /// <summary>A point from the data (Godot's x east, z south) in Unity's frame (z north).</summary>
        static Vector3 FromData(float x, float y, float z) => new Vector3(x, y, -z);

        /// <summary>A heading from the data, as an angle from Godot's +Z (south) towards +X, as a Unity direction.</summary>
        static Vector3 HeadingFromData(float yaw) => new Vector3(Mathf.Sin(yaw), 0f, -Mathf.Cos(yaw));

        void Load()
        {
            _data = JObject.Parse(trackData.text);
            _roads = JObject.Parse(roadsData.text);
            if (buildScenery)
                _scenery = JObject.Parse(sceneryData.text);
            TrackName = (string)_data["name"];
            Attribution = (string)_data["attribution"];
            Step = (float)_data["step"];
            _sections.Clear();
            foreach (JToken s in _data["sections"])
                _sections.Add(((float)s["from"], (string)s["name"]));
            _bridges.Clear();
            foreach (JToken b in _data["bridges"])
                _bridges.Add(new Vector2((float)b[0], (float)b[1]));

            float[] xs = _data["x"].ToObject<float[]>();
            float[] ys = _data["y"].ToObject<float[]>();
            float[] zs = _data["z"].ToObject<float[]>();
            float[] w = _data["width"].ToObject<float[]>();
            int[] kerb = _data["kerb"].ToObject<int[]>();
            int[] lane = _data["lanes"].ToObject<int[]>();
            int[] wallFlags = _data["walls"] != null ? _data["walls"].ToObject<int[]>() : Array.Empty<int>();
            int n = xs.Length;
            points = new Vector3[n];
            widths = new float[n];
            kerbs = new int[n];
            lanes = new int[n];
            walls = new int[n];
            for (int i = 0; i < n; i++)
            {
                points[i] = FromData(xs[i], ys[i] + RoadLift, zs[i]);
                widths[i] = w[i];
                kerbs[i] = kerb[i];
                lanes[i] = lane[i];
                walls[i] = i < wallFlags.Length ? wallFlags[i] : 3;
            }
            tangents = new Vector3[n];
            rights = new Vector3[n];
            distances = new float[n];
            float total = 0f;
            for (int i = 0; i < n; i++)
            {
                Vector3 t = points[(i + 1) % n] - points[(i - 1 + n) % n];
                tangents[i] = t.normalized;
                var flat = new Vector3(t.x, 0f, t.z).normalized;
                rights[i] = Vector3.Cross(Vector3.up, flat).normalized;
                distances[i] = total;
                total += Vector3.Distance(points[i], points[(i + 1) % n]);
            }
            Length = total;
            BuildStreets();
        }

        /// <summary>
        /// Joins the named sections into `streets`: the bits of junction go in
        /// with the street before them, which can then meet more of the same
        /// street, and the lap's last street runs on over the line into its first.
        /// </summary>
        void BuildStreets()
        {
            streets.Clear();
            for (int k = 0; k < _sections.Count; k++)
            {
                float from = _sections[k].from;
                float to = k + 1 < _sections.Count ? _sections[k + 1].from : Length;
                string label = _sections[k].name;
                if (streets.Count > 0 && (label == streets[streets.Count - 1].name || to - from < MinStreet))
                    streets[streets.Count - 1].to = to;
                else
                    streets.Add(new Street { name = label, from = from, to = to });
            }
            if (streets.Count > 1 && streets[streets.Count - 1].name == streets[0].name)
            {
                streets[0].from = streets[streets.Count - 1].from;
                streets.RemoveAt(streets.Count - 1);
            }
        }
    }
}
