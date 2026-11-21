using System.Collections.Generic;
using NukeCity.Race;
using NukeCity.Tracks;
using NukeCity.Vehicles;
using UnityEngine;
using UnityEngine.UIElements;

namespace NukeCity.UI
{
    /// <summary>
    /// The course map, top right: the circuit in blue with the street the car
    /// is on lit up green (the streets stand in for a circuit's sectors), the
    /// other painted roads in grey, the start/finish line, and the car as an
    /// arrow pointing the way it's heading.
    ///
    /// North is up. The map is fitted to the circuit, so the other roads that
    /// run on past it (the bridges off the island) are cut at the panel's edge.
    /// The roads are drawn once and the green street when the car turns into
    /// the next one; only the car marker redraws each frame.
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public class Minimap : MonoBehaviour
    {
        public static readonly Color Circuit = new Color32(0x3a, 0x8d, 0xff, 0xff);
        public static readonly Color CurrentStreet = new Color32(0x3d, 0xdc, 0x65, 0xff);
        static readonly Color Accent = new Color(1f, 0.76f, 0f);
        static readonly Color RoadEdge = new Color(0.02f, 0.04f, 0.10f, 0.9f);
        public static readonly Color SideRoad = new Color(0.60f, 0.62f, 0.65f, 0.9f);
        public static readonly Vector2 MapSize = new Vector2(300f, 230f);
        const float Pad = 12f;           // between the panel's edge and the circuit
        const int SampleEvery = 3;       // circuit samples per map point (6 m)

        public Track track;
        public Vehicle car;
        [Tooltip("Where the car is round the lap. Without one the map finds the car itself.")]
        public LapTimer timer;
        /// <summary>The one of track.streets lit up green, -1 before the car is found.</summary>
        public int street = -1;

        float _scale = 1f;
        Vector2 _centre;
        int _hint = -1;
        VisualElement _panel;
        Layer _roads;
        Layer _street;
        Layer _marker;
        Vector2[] _circuit = System.Array.Empty<Vector2>();
        readonly List<Vector2[]> _sideRoads = new List<Vector2[]>();
        readonly List<Vector2[]> _streetLines = new List<Vector2[]>();
        Vector2[] _startLine = System.Array.Empty<Vector2>();

        /// <summary>A map layer that draws with whatever callback it's given.</summary>
        class Layer : VisualElement
        {
            public Layer(System.Action<Painter2D, Vector2> draw)
            {
                AddToClassList("map-layer");
                pickingMode = PickingMode.Ignore;
                generateVisualContent += ctx =>
                {
                    if (contentRect.width >= 1f)
                        draw(ctx.painter2D, contentRect.size);
                };
            }
        }

        void OnEnable()
        {
            VisualElement root = GetComponent<UIDocument>().rootVisualElement;
            _panel = root.Q("minimap");
            if (_panel == null)
                return;
            _panel.Clear();
            _roads = new Layer(DrawRoads);
            _street = new Layer(DrawStreet);
            _marker = new Layer(DrawMarker);
            _panel.Add(_roads);
            _panel.Add(_street);
            _panel.Add(_marker);
            var accent = new VisualElement { pickingMode = PickingMode.Ignore };
            accent.AddToClassList("map-accent");
            _panel.Add(accent);
            _circuit = System.Array.Empty<Vector2>();
        }

        void Update()
        {
            if (_panel == null)
                return;
            bool live = track != null && track.Built;
            _panel.EnableInClassList("hidden", !live);
            if (!live)
                return;
            if (_circuit.Length == 0 && track.Count > 0)
                Fit();
            if (car != null && _streetLines.Count > 0)
            {
                int k = track.StreetAt(CarIndex());
                if (k != street)
                {
                    street = k;
                    _street.MarkDirtyRepaint();
                }
            }
            _marker.MarkDirtyRepaint();
        }

        /// <summary>A point in the world (metres) on the map (pixels from the panel's corner, north up).</summary>
        public Vector2 ToMap(Vector3 world)
        {
            return (new Vector2(world.x, -world.z) - _centre) * _scale + MapSize * 0.5f;
        }

        /// <summary>Street k as it's drawn on the map, from where it starts to where it ends.</summary>
        public Vector2[] StreetLine(int k)
        {
            return k >= 0 && k < _streetLines.Count ? _streetLines[k] : System.Array.Empty<Vector2>();
        }

        /// <summary>The racing-line sample the car is nearest: the lap timer's, so the map lights the street the lap readout names.</summary>
        int CarIndex()
        {
            if (timer != null && timer.index >= 0)
                return timer.index;
            _hint = track.Nearest(car.transform.position, _hint);
            return _hint;
        }

        void Fit()
        {
            var lo = new Vector2(float.PositiveInfinity, float.PositiveInfinity);
            var hi = new Vector2(float.NegativeInfinity, float.NegativeInfinity);
            foreach (Vector3 p in track.points)
            {
                var q = new Vector2(p.x, -p.z);
                lo = Vector2.Min(lo, q);
                hi = Vector2.Max(hi, q);
            }
            Vector2 span = Vector2.Max(hi - lo, Vector2.one);
            _scale = Mathf.Min((MapSize.x - 2f * Pad) / span.x, (MapSize.y - 2f * Pad) / span.y);
            _centre = (lo + hi) * 0.5f;
            var circuit = new List<Vector2>();
            for (int i = 0; i < track.Count; i += SampleEvery)
                circuit.Add(ToMap(track.points[i]));
            circuit.Add(circuit[0]);
            _circuit = circuit.ToArray();
            _sideRoads.Clear();
            foreach (Vector2[] line in track.SideRoadLines())
            {
                var pts = new Vector2[line.Length];
                for (int k = 0; k < line.Length; k++)
                    pts[k] = ToMap(new Vector3(line[k].x, 0f, line[k].y));
                _sideRoads.Add(pts);
            }
            // the start/finish line, across the circuit
            _startLine = new[] { ToMap(track.points[0] - track.rights[0] * 70f), ToMap(track.points[0] + track.rights[0] * 70f) };
            _streetLines.Clear();
            for (int k = 0; k < track.streets.Count; k++)
                _streetLines.Add(StreetPoints(k));
            _roads.MarkDirtyRepaint();
            _street.MarkDirtyRepaint();
        }

        Vector2[] StreetPoints(int k)
        {
            int first = track.IndexAt(track.streets[k].from);
            int last = track.IndexAt(track.streets[k].to);
            int span = ((last - first) % track.Count + track.Count) % track.Count;
            var pts = new List<Vector2>();
            for (int j = 0; j < span; j += SampleEvery)
                pts.Add(ToMap(track.points[track.WrapIndex(first + j)]));
            pts.Add(ToMap(track.points[last]));
            return pts.ToArray();
        }

        static void Polyline(Painter2D p, Vector2[] pts, Color colour, float width)
        {
            if (pts.Length < 2)
                return;
            p.strokeColor = colour;
            p.lineWidth = width;
            p.lineJoin = LineJoin.Round;
            p.lineCap = LineCap.Round;
            p.BeginPath();
            p.MoveTo(pts[0]);
            for (int k = 1; k < pts.Length; k++)
                p.LineTo(pts[k]);
            p.Stroke();
        }

        /// <summary>The roads: grey side roads under the blue circuit, drawn once.</summary>
        void DrawRoads(Painter2D p, Vector2 size)
        {
            foreach (Vector2[] line in _sideRoads)
                Polyline(p, line, SideRoad, 1.5f);
            Polyline(p, _circuit, RoadEdge, 5.5f);
            Polyline(p, _circuit, Circuit, 3f);
        }

        /// <summary>The street the car is on, in green over the blue, with the start/finish line on top.</summary>
        void DrawStreet(Painter2D p, Vector2 size)
        {
            Vector2[] line = StreetLine(street);
            Polyline(p, line, RoadEdge, 6.5f);
            Polyline(p, line, CurrentStreet, 3.5f);
            Polyline(p, _startLine, Color.white, 2f);
        }

        /// <summary>The car: an arrow pointing the way it's heading, kept on the map at its edge if the car is off it.</summary>
        void DrawMarker(Painter2D p, Vector2 size)
        {
            if (car == null || track == null || _circuit.Length == 0)
                return;
            Vector2 at = ToMap(car.transform.position);
            at = new Vector2(Mathf.Clamp(at.x, 6f, size.x - 6f), Mathf.Clamp(at.y, 6f, size.y - 6f));
            Vector3 f3 = car.transform.forward;
            var fwd = new Vector2(f3.x, -f3.z);
            fwd = fwd.magnitude > 0.01f ? fwd.normalized : Vector2.down;
            var side = new Vector2(-fwd.y, fwd.x);
            Vector2 tip = at + fwd * 12f;
            Vector2 backL = at - fwd * 8f + side * 8.5f;
            Vector2 backR = at - fwd * 8f - side * 8.5f;
            Vector2 notch = at - fwd * 3.5f;
            var halo = new Color(0.05f, 0.04f, 0.07f, 0.55f);   // a dark halo, so it stands off the map's colours
            p.fillColor = halo;
            p.BeginPath();
            p.Arc(at, 13f, Angle.Degrees(0f), Angle.Degrees(360f));
            p.Fill();
            p.fillColor = Accent;
            p.strokeColor = new Color(0.05f, 0.04f, 0.07f);
            p.lineWidth = 2f;
            p.lineJoin = LineJoin.Round;
            p.BeginPath();
            p.MoveTo(tip);
            p.LineTo(backL);
            p.LineTo(notch);
            p.LineTo(backR);
            p.ClosePath();
            p.Fill();
            p.Stroke();
        }
    }
}
