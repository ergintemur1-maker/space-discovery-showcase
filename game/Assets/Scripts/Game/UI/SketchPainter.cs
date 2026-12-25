using StarDiscovery.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace StarDiscovery.Game.UI
{
    /// <summary>
    /// A look's sketch: the star pattern round the object (a crosshair in the middle), East left, as the star chart
    /// draws it beside the map. The logbook draws it in place of a picture an old look does not have.
    /// </summary>
    public static class SketchPainter
    {
        /// <summary>The sky round the object a look keeps (ObservationFactory): fitted into the rect when no scale is given.</summary>
        public const double FitRadiusDeg = 5.0;

        public static readonly Color StarColour = new Color(0.93f, 0.93f, 0.95f);
        private static readonly Color CrossColour = new Color(0.7f, 0.7f, 0.7f, 0.5f);

        /// <summary>
        /// Draws o's sketch in rect (the crosshair alone when o is null). pxPerDeg: the scale (the chart passes its own);
        /// 0 or less fits FitRadiusDeg into half the rect's smaller side.
        /// </summary>
        public static void Paint(MeshGenerationContext ctx, Rect rect, Observation o, float pxPerDeg = 0f)
        {
            if (rect.width < 2) return;
            var p = ctx.painter2D;
            float cx = rect.width / 2f, cy = rect.height / 2f;
            p.strokeColor = CrossColour;
            p.lineWidth = 1f;
            p.BeginPath();
            p.MoveTo(new Vector2(cx - 12, cy)); p.LineTo(new Vector2(cx - 4, cy));
            p.MoveTo(new Vector2(cx + 4, cy)); p.LineTo(new Vector2(cx + 12, cy));
            p.MoveTo(new Vector2(cx, cy - 12)); p.LineTo(new Vector2(cx, cy - 4));
            p.MoveTo(new Vector2(cx, cy + 4)); p.LineTo(new Vector2(cx, cy + 12));
            p.Stroke();
            if (o == null || o.Sketch == null) return;
            if (pxPerDeg <= 0f) pxPerDeg = (float)(Mathf.Min(rect.width, rect.height) / 2f / FitRadiusDeg);
            p.fillColor = StarColour;
            foreach (var s in o.Sketch)
            {
                if (s == null) continue;
                float x = cx - (float)s.DxDeg * pxPerDeg, y = cy - (float)s.DyDeg * pxPerDeg;
                if (x < 0 || y < 0 || x > rect.width || y > rect.height) continue;
                float r = ChartMath.StarRadius(s.Mag);
                p.BeginPath();
                Poly(p, x, y, r, r < 1.8f ? 4 : 10);
                p.Fill();
            }
        }

        /// <summary>A small filled polygon (a star dot) round (cx, cy); the caller begins the path and fills it.</summary>
        public static void Poly(Painter2D p, float cx, float cy, float r, int n)
        {
            for (int i = 0; i < n; i++)
            {
                float a = (i + 0.5f) / n * Mathf.PI * 2f;
                var v = new Vector2(cx + Mathf.Cos(a) * r, cy + Mathf.Sin(a) * r);
                if (i == 0) p.MoveTo(v); else p.LineTo(v);
            }
            p.ClosePath();
        }
    }
}
