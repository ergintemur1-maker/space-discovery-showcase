using System.Collections.Generic;

namespace StarDiscovery.Core
{
    public static class SkyQuery
    {
        private const double TieDeg = 0.01;

        /// <summary>
        /// Above the horizon and the location's mask, and bright enough: the magnitude seen through the air at that
        /// altitude (Extinction.ApparentMag: catalogue V + k (X - 1)) at or below the limit. The StarField shader draws by the same rule.
        /// </summary>
        public static bool IsVisible(SkySnapshot s, SkyBody b, double limitingMag) =>
            b.Horizontal.AltDeg > 0.0 && b.Horizontal.AltDeg > s.Location.MaskAltAt(b.Horizontal.AzDeg)
            && Extinction.ApparentMag(b.Magnitude, b.Horizontal.AltDeg, s.Location) <= limitingMag;

        /// <summary>Above the horizon and the location's roofline, bright enough or not.</summary>
        public static bool AboveRoofs(SkySnapshot s, SkyBody b) =>
            b.Horizontal.AltDeg > 0.0 && b.Horizontal.AltDeg > s.Location.MaskAltAt(b.Horizontal.AzDeg);

        public static SkyBody NearestVisible(SkySnapshot s, Horizontal aim, double maxSepDeg, double limitingMag)
        {
            SkyBody best = null; double bestSep = double.MaxValue;
            var bodies = s.Bodies;
            for (int i = 0; i < bodies.Count; i++)
            {
                var b = bodies[i];
                if (!IsVisible(s, b, limitingMag)) continue;
                double sep = Coords.SeparationDeg(aim, b.Horizontal);
                if (sep > maxSepDeg) continue;
                // Within 0.01 deg of the current best, brightness decides; otherwise the closer wins.
                if (best == null || sep < bestSep - TieDeg)
                {
                    best = b; bestSep = sep;
                }
                else if (sep <= bestSep + TieDeg && b.Magnitude < best.Magnitude)
                {
                    best = b; bestSep = sep < bestSep ? sep : bestSep;
                }
            }
            return best;
        }

        public static IEnumerable<SkyBody> VisibleWithin(SkySnapshot s, Horizontal aim, double radiusDeg, double limitingMag)
        {
            var bodies = s.Bodies;
            for (int i = 0; i < bodies.Count; i++)
            {
                var b = bodies[i];
                if (IsVisible(s, b, limitingMag) && Coords.SeparationDeg(aim, b.Horizontal) <= radiusDeg) yield return b;
            }
        }
    }
}
