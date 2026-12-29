using UnityEngine;
using UnityEngine.UIElements;

namespace NukeCity.UI
{
    /// <summary>
    /// The tachometer: a dark disc, a 260° scale from 0 to maxRpm (in thousands
    /// of rpm) with the red zone from the redline up, the revs filled in, and
    /// the needle. Speed and gear are Labels laid over it by the HUD's USS.
    /// </summary>
    [UxmlElement]
    public partial class TachDial : VisualElement
    {
        static readonly Color Panel = new Color(0.06f, 0.05f, 0.09f, 0.82f);
        static readonly Color Accent = new Color(1f, 0.76f, 0f);
        const float StartDeg = 140f;
        const float SweepDeg = 260f;

        float _rpm;
        float _redline = 6800f;
        float _maxRpm = 8000f;

        [UxmlAttribute]
        public float maxRpm
        {
            get => _maxRpm;
            set
            {
                if (Mathf.Approximately(value, _maxRpm))
                    return;
                _maxRpm = value;
                MarkDirtyRepaint();
            }
        }

        public float Rpm
        {
            get => _rpm;
            set
            {
                if (Mathf.Abs(value - _rpm) < 1f)
                    return;
                _rpm = value;
                MarkDirtyRepaint();
            }
        }

        public float Redline
        {
            get => _redline;
            set
            {
                _redline = value;
                MarkDirtyRepaint();
            }
        }

        public TachDial()
        {
            generateVisualContent += Draw;
        }

        void Draw(MeshGenerationContext ctx)
        {
            float w = contentRect.width;
            float h = contentRect.height;
            if (w < 1f || h < 1f)
                return;
            var c = new Vector2(w * 0.5f, h * 0.5f);
            float r = Mathf.Min(w, h) * 0.5f - 20f;
            Painter2D p = ctx.painter2D;

            p.fillColor = Panel;
            p.BeginPath();
            p.Arc(c, r + 20f, Angle.Degrees(0f), Angle.Degrees(360f));
            p.Fill();

            p.lineWidth = 12f;
            p.lineCap = LineCap.Butt;
            StrokeArc(p, c, r, StartDeg, StartDeg + SweepDeg, new Color(1f, 1f, 1f, 0.16f));
            float red = StartDeg + SweepDeg * _redline / maxRpm;
            StrokeArc(p, c, r, red, StartDeg + SweepDeg, new Color(1f, 0.25f, 0.2f, 0.95f));
            float fill = StartDeg + SweepDeg * Mathf.Clamp01(_rpm / maxRpm);
            StrokeArc(p, c, r, StartDeg, fill, new Color(Accent.r, Accent.g, Accent.b, 0.55f));

            p.lineWidth = 3f;
            p.strokeColor = Color.white;
            var numeral = new Color(1f, 1f, 1f, 0.85f);
            int marks = Mathf.Max(1, Mathf.RoundToInt(maxRpm / 1000f));
            for (int i = 0; i <= marks; i++)
            {
                float a = (StartDeg + SweepDeg * i / marks) * Mathf.Deg2Rad;
                var d = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
                p.BeginPath();
                p.MoveTo(c + d * (r - 20f));
                p.LineTo(c + d * (r - 6f));
                p.Stroke();
                ctx.DrawText(i.ToString(), c + d * (r - 38f) + new Vector2(-5f, -11f), 18f, numeral, null);
            }

            float na = fill * Mathf.Deg2Rad;
            var needle = new Vector2(Mathf.Cos(na), Mathf.Sin(na));
            p.lineWidth = 5f;
            p.lineCap = LineCap.Round;
            p.strokeColor = Accent;
            p.BeginPath();
            p.MoveTo(c - needle * 14f);
            p.LineTo(c + needle * (r - 12f));
            p.Stroke();
            p.fillColor = Accent;
            p.BeginPath();
            p.Arc(c, 9f, Angle.Degrees(0f), Angle.Degrees(360f));
            p.Fill();
        }

        static void StrokeArc(Painter2D p, Vector2 c, float r, float fromDeg, float toDeg, Color color)
        {
            if (toDeg - fromDeg < 0.1f)
                return;
            p.strokeColor = color;
            p.BeginPath();
            p.Arc(c, r, Angle.Degrees(fromDeg), Angle.Degrees(toDeg));
            p.Stroke();
        }
    }
}
