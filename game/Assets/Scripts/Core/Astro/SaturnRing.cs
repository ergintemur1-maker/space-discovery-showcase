using System;

namespace StarDiscovery.Core
{
    /// <summary>
    /// The ring of Saturn, Meeus ch. 45 (steps 1-15), following astronomia's src/saturnring.js (MIT, Sonia Keys /
    /// commenthol). Differences from the source: heliocentric positions come from the JPL approximate elements
    /// (PlanetEphemeris, J2000 ecliptic, precessed here to the ecliptic of date) instead of VSOP87, and nutation is the
    /// low-precision series of Meeus ch. 22 (0.5" in longitude). That keeps B and P within a few hundredths of a degree.
    /// </summary>
    public static class SaturnRing
    {
        private const double D2R = Math.PI / 180.0;
        private const double R2D = 180.0 / Math.PI;

        /// <summary>
        /// B_deg: Saturnicentric latitude of the Earth referred to the ring plane (positive: the north face is seen).
        /// P_deg: geocentric position angle of the northern semi-minor axis of the ring (= of Saturn's north pole),
        /// from celestial north through east. MajorAxisArcsec / MinorAxisArcsec: apparent axes of the outer edge of the
        /// outer ring (full axes, Meeus's a and b).
        /// </summary>
        public static (double B_deg, double P_deg, double MajorAxisArcsec, double MinorAxisArcsec) Compute(double jdTT)
        {
            double t = AstroTime.CenturiesSinceJ2000(jdTT);
            // (45.1) inclination and ascending node of the ring plane, ecliptic and mean equinox of date.
            double i = (28.075216 + t * (-0.012998 + t * 0.000004)) * D2R;
            double node = (169.50847 + t * (1.394681 + t * 0.000412)) * D2R;

            // Step 2: the Earth, heliocentric, ecliptic of date.
            HelioOfDate(PlanetEphemeris.EarthHeliocentricJ2000(jdTT), jdTT, out double l0, out double b0, out double bigR);
            double sl0 = Math.Sin(l0), cl0 = Math.Cos(l0), sb0 = Math.Sin(b0);

            // Steps 3-4: Saturn, light-time corrected (two passes, as in the source).
            double delta = 9.0, l = 0, b = 0, r = 0, x = 0, y = 0, z = 0;
            for (int pass = 0; pass < 2; pass++)
            {
                double tau = 0.0057755183 * delta; // light time in days
                HelioOfDate(PlanetEphemeris.HeliocentricJ2000(Planet.Saturn, jdTT - tau), jdTT, out l, out b, out r);
                double cb = Math.Cos(b);
                x = r * cb * Math.Cos(l) - bigR * cl0;
                y = r * cb * Math.Sin(l) - bigR * sl0;
                z = r * Math.Sin(b) - bigR * sb0;
                delta = Math.Sqrt(x * x + y * y + z * z);
            }

            // Step 5: geocentric longitude and latitude.
            double lam = Math.Atan2(y, x);
            double bet = Math.Atan(z / Math.Sqrt(x * x + y * y));

            // Step 6: B, a, b.
            double si = Math.Sin(i), ci = Math.Cos(i);
            double sBet = Math.Sin(bet), cBet = Math.Cos(bet);
            double sB = si * cBet * Math.Sin(lam - node) - ci * sBet;
            double bigB = Math.Asin(sB);
            double major = 375.35 / delta;
            double minor = major * Math.Abs(sB);

            // Step 10: nutation (Meeus ch. 22, low precision) and true obliquity.
            NutationLow(t, out double dPsi, out double dEps);
            double eps = Coords.MeanObliquityDeg(jdTT) * D2R + dEps;

            // Step 11: the ring pole's ecliptic coordinates.
            double lam0 = node - Math.PI / 2.0;
            double bet0 = Math.PI / 2.0 - i;

            // Step 12: aberration of Saturn.
            double sl0l = Math.Sin(l0 - lam), cl0l = Math.Cos(l0 - lam);
            lam += 0.005693 * D2R * cl0l / cBet;
            bet += 0.005693 * D2R * sl0l * sBet;

            // Step 13: nutation in longitude.
            lam0 += dPsi;
            lam += dPsi;

            // Step 14: to equatorial.
            ToEquatorial(lam0, bet0, eps, out double a0, out double d0);
            ToEquatorial(lam, bet, eps, out double a, out double d);

            // Step 15: position angle.
            double p = Math.Atan2(Math.Cos(d0) * Math.Sin(a0 - a),
                Math.Sin(d0) * Math.Cos(d) - Math.Cos(d0) * Math.Sin(d) * Math.Cos(a0 - a));

            return (bigB * R2D, p * R2D, major, minor);
        }

        // J2000 ecliptic vector -> ecliptic and mean equinox of date: to J2000 equatorial, precess (Meeus 21.4), back to
        // the ecliptic of date. Longitude/latitude in radians, distance in AU.
        private static void HelioOfDate(Vec3d eclJ2000, double jdTT, out double lon, out double lat, out double dist)
        {
            double e0 = Coords.J2000ObliquityDeg * D2R, ce0 = Math.Cos(e0), se0 = Math.Sin(e0);
            double ex = eclJ2000.X, ey = eclJ2000.Y * ce0 - eclJ2000.Z * se0, ez = eclJ2000.Y * se0 + eclJ2000.Z * ce0;
            dist = Math.Sqrt(ex * ex + ey * ey + ez * ez);
            var eqJ2000 = new Equatorial(Math.Atan2(ey, ex) * R2D, Math.Asin(ez / dist) * R2D);
            var eqDate = new Precession.Matrix(jdTT).ToDate(eqJ2000);
            double ra = eqDate.RaDeg * D2R, dec = eqDate.DecDeg * D2R, cd = Math.Cos(dec);
            double qx = cd * Math.Cos(ra), qy = cd * Math.Sin(ra), qz = Math.Sin(dec);
            double e = Coords.MeanObliquityDeg(jdTT) * D2R, ce = Math.Cos(e), se = Math.Sin(e);
            double cx = qx, cy = qy * ce + qz * se, cz = -qy * se + qz * ce;
            lon = Math.Atan2(cy, cx);
            lat = Math.Asin(Math.Max(-1.0, Math.Min(1.0, cz)));
        }

        private static void NutationLow(double t, out double dPsi, out double dEps)
        {
            double om = (125.04452 - 1934.136261 * t) * D2R;
            double ls = (280.4665 + 36000.7698 * t) * D2R;
            double lm = (218.3165 + 481267.8813 * t) * D2R;
            dPsi = (-17.20 * Math.Sin(om) - 1.32 * Math.Sin(2 * ls) - 0.23 * Math.Sin(2 * lm) + 0.21 * Math.Sin(2 * om)) / 3600.0 * D2R;
            dEps = (9.20 * Math.Cos(om) + 0.57 * Math.Cos(2 * ls) + 0.10 * Math.Cos(2 * lm) - 0.09 * Math.Cos(2 * om)) / 3600.0 * D2R;
        }

        private static void ToEquatorial(double lam, double bet, double eps, out double ra, out double dec)
        {
            double se = Math.Sin(eps), ce = Math.Cos(eps);
            ra = Math.Atan2(Math.Sin(lam) * ce - Math.Tan(bet) * se, Math.Cos(lam));
            dec = Math.Asin(Math.Sin(bet) * ce + Math.Cos(bet) * se * Math.Sin(lam));
        }
    }
}
