using System;

namespace StarDiscovery.Core
{
    /// <summary>Low-accuracy Sun, Meeus ch. 25 (about 0.01 degree).</summary>
    public static class SunEphemeris
    {
        private const double D2R = Math.PI / 180.0;

        /// <summary>Apparent geocentric ecliptic longitude (of date), latitude 0, distance in AU.</summary>
        public static Ecliptic Geocentric(double jdTT)
        {
            double t = AstroTime.CenturiesSinceJ2000(jdTT);
            double l0 = 280.46646 + t * (36000.76983 + t * 0.0003032);
            double m = 357.52911 + t * (35999.05029 - t * 0.0001537);
            double e = 0.016708634 - t * (0.000042037 + t * 0.0000001267);
            double mr = m * D2R;
            double c = (1.914602 - t * (0.004817 + t * 0.000014)) * Math.Sin(mr)
                     + (0.019993 - 0.000101 * t) * Math.Sin(2 * mr)
                     + 0.000289 * Math.Sin(3 * mr);
            double trueLon = l0 + c;
            double v = m + c;
            double r = 1.000001018 * (1 - e * e) / (1 + e * Math.Cos(v * D2R));
            double omega = 125.04 - 1934.136 * t;
            double apparent = trueLon - 0.00569 - 0.00478 * Math.Sin(omega * D2R);
            return new Ecliptic(Coords.Norm360(apparent), 0.0, r);
        }

        /// <summary>Apparent equatorial position, using the obliquity corrected per ch. 25.</summary>
        public static Equatorial Position(double jdTT)
        {
            var ec = Geocentric(jdTT);
            double t = AstroTime.CenturiesSinceJ2000(jdTT);
            double omega = 125.04 - 1934.136 * t;
            double obl = Coords.MeanObliquityDeg(jdTT) + 0.00256 * Math.Cos(omega * D2R);
            return Coords.EclipticToEquatorial(ec.LonDeg, 0.0, obl);
        }

        public static double AngularDiameterArcsec(double distanceAU) => 1919.26 / distanceAU;
    }
}
