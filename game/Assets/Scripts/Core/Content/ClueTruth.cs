using System.Collections.Generic;

namespace StarDiscovery.Core
{
    public static class ClueTruth
    {
        private const double ColorMargin = 0.15;
        private const double LowPlanetAltDeg = 15.0;

        public static ColorClue ColorBand(double bv)
        {
            if (bv < 0.0) return ColorClue.Blue;
            if (bv < 0.3) return ColorClue.White;
            if (bv < 0.8) return ColorClue.Yellow;
            if (bv < 1.4) return ColorClue.Orange;
            return ColorClue.Red;
        }

        public static ISet<ColorClue> AcceptedColors(double bv) =>
            new HashSet<ColorClue> { ColorBand(bv), ColorBand(bv - ColorMargin), ColorBand(bv + ColorMargin) };

        public static bool ColorOk(ContentDb c, string bodyId, double bv, ColorClue judged)
        {
            var cur = c?.Curated(bodyId);
            if (cur != null && cur.AcceptedColors != null && cur.AcceptedColors.Length > 0)
                return System.Array.IndexOf(cur.AcceptedColors, judged) >= 0;
            return AcceptedColors(bv).Contains(judged);
        }

        public static bool TwinkleOk(Observation o, BodyType t, TwinkleClue judged)
        {
            if (t == BodyType.Planet && o.AltDeg < LowPlanetAltDeg) return true;
            return judged == (o.TrueTwinkles ? TwinkleClue.Yes : TwinkleClue.No);
        }

        /// <summary>A disc drawn smaller than this many pixels reads as a point on screen.</summary>
        public const double ResolvedDiscPx = 4.0;

        private static bool DrawnAsDot(Observation o) =>
            o.TrueShape == VisibleShape.Point || (o.TrueShape == VisibleShape.SmallDisc && o.RenderedDiscPx < ResolvedDiscPx);

        /// <summary>
        /// The shape the judgement stands for: a dot is a point; a ball keeps the measured size (large only when
        /// measured large, otherwise small).
        /// </summary>
        public static VisibleShape Seen(Observation o, ShapeSeen judged)
        {
            if (judged == ShapeSeen.Dot) return VisibleShape.Point;
            return o.TrueShape == VisibleShape.LargeDisc ? VisibleShape.LargeDisc : VisibleShape.SmallDisc;
        }

        /// <summary>
        /// A ball is right for any disc. A dot is right for a point, or for a small disc that was drawn under
        /// ResolvedDiscPx on screen (the player can only judge what the view shows).
        /// </summary>
        public static bool ShapeOk(Observation o, ShapeSeen judged) =>
            judged == ShapeSeen.Ball ? o.TrueShape != VisibleShape.Point : DrawnAsDot(o);

        /// <summary>The honest judgement of what the view showed.</summary>
        public static ShapeSeen TrueSeen(Observation o) => DrawnAsDot(o) ? ShapeSeen.Dot : ShapeSeen.Ball;
    }
}
