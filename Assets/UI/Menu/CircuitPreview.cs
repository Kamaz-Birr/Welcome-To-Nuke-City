using UnityEngine;
using UnityEngine.UIElements;

namespace NukeCity.UI
{
    /// <summary>
    /// A circuit's outline, north up, fitted to the element: the lap in yellow
    /// over a darker shadow, and the start line as a white bar.
    /// </summary>
    [UxmlElement]
    public partial class CircuitPreview : VisualElement
    {
        static readonly Color Line = new Color(1f, 0.76f, 0f);
        static readonly Color Shadow = new Color(0f, 0f, 0f, 0.55f);

        Vector2[] _points;     // x east, y north, metres

        public CircuitPreview()
        {
            generateVisualContent += Draw;
        }

        /// <summary>The lap's centre line (x east, y north), every few metres.</summary>
        public Vector2[] Points
        {
            get => _points;
            set
            {
                _points = value;
                MarkDirtyRepaint();
            }
        }

        void Draw(MeshGenerationContext ctx)
        {
            if (_points == null || _points.Length < 3)
                return;
            Rect r = contentRect;
            Vector2 min = _points[0], max = _points[0];
            foreach (Vector2 p in _points)
            {
                min = Vector2.Min(min, p);
                max = Vector2.Max(max, p);
            }
            float pad = 18f;
            float scale = Mathf.Min((r.width - 2f * pad) / Mathf.Max(max.x - min.x, 1f), (r.height - 2f * pad) / Mathf.Max(max.y - min.y, 1f));
            Vector2 size = (max - min) * scale;
            Vector2 origin = new Vector2(r.x + (r.width - size.x) * 0.5f, r.y + (r.height - size.y) * 0.5f);
            Vector2 ToUi(Vector2 p) => new Vector2(origin.x + (p.x - min.x) * scale, origin.y + (max.y - p.y) * scale);

            Painter2D painter = ctx.painter2D;
            painter.lineJoin = LineJoin.Round;
            painter.lineCap = LineCap.Round;
            foreach (var (colour, width) in new[] { (Shadow, 9f), (Line, 4.5f) })
            {
                painter.strokeColor = colour;
                painter.lineWidth = width;
                painter.BeginPath();
                painter.MoveTo(ToUi(_points[0]));
                for (int i = 1; i < _points.Length; i++)
                    painter.LineTo(ToUi(_points[i]));
                painter.ClosePath();
                painter.Stroke();
            }
            // the start line, across the lap
            Vector2 a = ToUi(_points[0]), b = ToUi(_points[1]);
            Vector2 dir = (b - a).normalized;
            Vector2 across = new Vector2(-dir.y, dir.x) * 9f;
            painter.strokeColor = Color.white;
            painter.lineWidth = 4f;
            painter.BeginPath();
            painter.MoveTo(a - across);
            painter.LineTo(a + across);
            painter.Stroke();
        }
    }
}
