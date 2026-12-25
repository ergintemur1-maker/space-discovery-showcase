using System;

namespace StarDiscovery.Core
{
    /// <summary>
    /// The night sky's own brightness by direction, in units of the natural zenith (NaturalZenithSqm, 21.8 mag/arcsec2:
    /// airglow + zodiacal light + faint starlight at a dark site). Engine-free; the SkyDome shader mirrors it.
    ///
    /// Zenith: the total is fixed by the location's BaseNelm (SkyBrightness.SqmFromNelm), so the picture and the
    /// naked-eye limit agree. It splits into natural (1, or the whole total if the site is darker than 21.8) and
    /// artificial (the rest). Beyoglu (NELM 3.0, SQM 16.9): 92 units, all but one artificial. Alqueva (NELM 6.4,
    /// SQM 21.5): 1.28 units, 0.28 artificial.
    ///
    /// Natural part toward the horizon: 1 + NaturalRise (1 - sin h)^3 (airglow seen through a longer path, van Rhijn,
    /// partly undone by extinction; about 2x near the horizon in real dark-site surveys).
    /// Artificial part (Garstang-style, relative to its zenith value):
    ///   A(h, az) = 1 + HorizonRise (1 - sin h)^3 + sum over domes of Strength exp(-h / HeightDeg) cos h exp(-dAz^2 / (2 WidthDeg^2))
    /// so the uniform glow rises toward the horizon (HorizonRise + 1 times the zenith) and each town adds a dome on its
    /// azimuth that fades with altitude. The cos h makes every dome exactly 0 at the zenith, so A(90) = 1 and the zenith
    /// stays the one the NELM says.
    /// The limit rules use only the zenith (EffectiveNelm); the shape is what the picture shows. Deliberate (fix wave
    /// 2026-11-23): light domes and the horizon rise do NOT lower the limiting magnitude by direction. In Beyoglu the
    /// glow near the roofs is several times the zenith; a direction-dependent limit would make the low city sky
    /// unplayable. Only extinction (Extinction.ApparentMag) makes low objects harder.
    /// </summary>
    public static class SkyGlow
    {
        public const double NaturalZenithSqm = 21.8;
        public const double NaturalRise = 1.2;
        /// <summary>Used when a location has no SkyGlow entry.</summary>
        public const double DefaultHorizonRise = 2.0;

        /// <summary>Zenith brightness of the location at night without the Moon, natural-zenith units.</summary>
        public static double ZenithTotal(Location loc) => FromSqm(SkyBrightness.SqmFromNelm(loc.BaseNelm));

        /// <summary>(natural, artificial) zenith brightness, natural-zenith units; they add up to ZenithTotal.</summary>
        public static (double natural, double artificial) ZenithSplit(Location loc)
        {
            double total = ZenithTotal(loc);
            return total <= 1.0 ? (total, 0.0) : (1.0, total - 1.0);
        }

        /// <summary>Surface brightness (mag/arcsec2) to natural-zenith units.</summary>
        public static double FromSqm(double sqm) => Math.Pow(10.0, 0.4 * (NaturalZenithSqm - sqm));

        /// <summary>Natural-zenith units to surface brightness, mag/arcsec2.</summary>
        public static double ToSqm(double units) => NaturalZenithSqm - 2.5 * Math.Log10(units);

        private static double Low(double altDeg)
        {
            double s = Math.Sin(Math.Max(0.0, Math.Min(90.0, altDeg)) * Math.PI / 180.0);
            double l = 1.0 - s;
            return l * l * l;
        }

        /// <summary>Natural sky brightness at altitude altDeg relative to its zenith.</summary>
        public static double NaturalRelative(double altDeg) => 1.0 + NaturalRise * Low(altDeg);

        /// <summary>Artificial glow at (altDeg, azDeg) relative to its zenith value (1 at the zenith).</summary>
        public static double ArtificialRelative(Location loc, double altDeg, double azDeg)
        {
            var g = loc.SkyGlow;
            double rise = g != null ? g.HorizonRise : DefaultHorizonRise;
            double h = Math.Max(0.0, Math.Min(90.0, altDeg));
            double a = 1.0 + rise * Low(h);
            if (g?.Domes == null) return a;
            double cosH = Math.Cos(h * Math.PI / 180.0);
            foreach (var d in g.Domes)
            {
                double dAz = Math.Abs(Coords.Norm360(azDeg - d.AzDeg));
                if (dAz > 180.0) dAz = 360.0 - dAz;
                double w = Math.Max(1.0, d.WidthDeg), ht = Math.Max(0.5, d.HeightDeg);
                a += d.Strength * Math.Exp(-h / ht) * cosH * Math.Exp(-0.5 * (dAz / w) * (dAz / w));
            }
            return a;
        }

        /// <summary>Night sky brightness (no Moon, no twilight) at (altDeg, azDeg), natural-zenith units.</summary>
        public static double Total(Location loc, double altDeg, double azDeg)
        {
            var (n, a) = ZenithSplit(loc);
            return n * NaturalRelative(altDeg) + a * ArtificialRelative(loc, altDeg, azDeg);
        }
    }
}
