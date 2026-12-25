using System;

namespace StarDiscovery.Core
{
    /// <summary>
    /// Moon, Meeus ch. 47 with the full Tables 47.A (periodic terms for longitude and distance) and 47.B (latitude).
    /// Table source: mechanically converted (script, not hand-typed) from the open-source "astronomia" package by Sonia Keys / commenthol (MIT),
    /// src/moonposition.js (https://github.com/commenthol/astronomia), checked against Meeus example 47.a.
    /// No nutation is applied to Geocentric.
    /// </summary>
    public static class MoonEphemeris
    {
        private const double D2R = Math.PI / 180.0;
        private const double R2D = 180.0 / Math.PI;
        private const double AuKm = 149597870.7;

        // Table 47.A rows: D, M, M', F, sum l (1e-6 deg), sum r (1e-3 km)
        private static readonly int[,] TableA =
        {
            { 0, 0, 1, 0, 6288774, -20905355 },
            { 2, 0, -1, 0, 1274027, -3699111 },
            { 2, 0, 0, 0, 658314, -2955968 },
            { 0, 0, 2, 0, 213618, -569925 },
            { 0, 1, 0, 0, -185116, 48888 },
            { 0, 0, 0, 2, -114332, -3149 },
            { 2, 0, -2, 0, 58793, 246158 },
            { 2, -1, -1, 0, 57066, -152138 },
            { 2, 0, 1, 0, 53322, -170733 },
            { 2, -1, 0, 0, 45758, -204586 },
            { 0, 1, -1, 0, -40923, -129620 },
            { 1, 0, 0, 0, -34720, 108743 },
            { 0, 1, 1, 0, -30383, 104755 },
            { 2, 0, 0, -2, 15327, 10321 },
            { 0, 0, 1, 2, -12528, 0 },
            { 0, 0, 1, -2, 10980, 79661 },
            { 4, 0, -1, 0, 10675, -34782 },
            { 0, 0, 3, 0, 10034, -23210 },
            { 4, 0, -2, 0, 8548, -21636 },
            { 2, 1, -1, 0, -7888, 24208 },
            { 2, 1, 0, 0, -6766, 30824 },
            { 1, 0, -1, 0, -5163, -8379 },
            { 1, 1, 0, 0, 4987, -16675 },
            { 2, -1, 1, 0, 4036, -12831 },
            { 2, 0, 2, 0, 3994, -10445 },
            { 4, 0, 0, 0, 3861, -11650 },
            { 2, 0, -3, 0, 3665, 14403 },
            { 0, 1, -2, 0, -2689, -7003 },
            { 2, 0, -1, 2, -2602, 0 },
            { 2, -1, -2, 0, 2390, 10056 },
            { 1, 0, 1, 0, -2348, 6322 },
            { 2, -2, 0, 0, 2236, -9884 },
            { 0, 1, 2, 0, -2120, 5751 },
            { 0, 2, 0, 0, -2069, 0 },
            { 2, -2, -1, 0, 2048, -4950 },
            { 2, 0, 1, -2, -1773, 4130 },
            { 2, 0, 0, 2, -1595, 0 },
            { 4, -1, -1, 0, 1215, -3958 },
            { 0, 0, 2, 2, -1110, 0 },
            { 3, 0, -1, 0, -892, 3258 },
            { 2, 1, 1, 0, -810, 2616 },
            { 4, -1, -2, 0, 759, -1897 },
            { 0, 2, -1, 0, -713, -2117 },
            { 2, 2, -1, 0, -700, 2354 },
            { 2, 1, -2, 0, 691, 0 },
            { 2, -1, 0, -2, 596, 0 },
            { 4, 0, 1, 0, 549, -1423 },
            { 0, 0, 4, 0, 537, -1117 },
            { 4, -1, 0, 0, 520, -1571 },
            { 1, 0, -2, 0, -487, -1739 },
            { 2, 1, 0, -2, -399, 0 },
            { 0, 0, 2, -2, -381, -4421 },
            { 1, 1, 1, 0, 351, 0 },
            { 3, 0, -2, 0, -340, 0 },
            { 4, 0, -3, 0, 330, 0 },
            { 2, -1, 2, 0, 327, 0 },
            { 0, 2, 1, 0, -323, 1165 },
            { 1, 1, -1, 0, 299, 0 },
            { 2, 0, 3, 0, 294, 0 },
            { 2, 0, -1, -2, 0, 8752 },
        };

        // Table 47.B rows: D, M, M', F, sum b (1e-6 deg)
        private static readonly int[,] TableB =
        {
            { 0, 0, 0, 1, 5128122 },
            { 0, 0, 1, 1, 280602 },
            { 0, 0, 1, -1, 277693 },
            { 2, 0, 0, -1, 173237 },
            { 2, 0, -1, 1, 55413 },
            { 2, 0, -1, -1, 46271 },
            { 2, 0, 0, 1, 32573 },
            { 0, 0, 2, 1, 17198 },
            { 2, 0, 1, -1, 9266 },
            { 0, 0, 2, -1, 8822 },
            { 2, -1, 0, -1, 8216 },
            { 2, 0, -2, -1, 4324 },
            { 2, 0, 1, 1, 4200 },
            { 2, 1, 0, -1, -3359 },
            { 2, -1, -1, 1, 2463 },
            { 2, -1, 0, 1, 2211 },
            { 2, -1, -1, -1, 2065 },
            { 0, 1, -1, -1, -1870 },
            { 4, 0, -1, -1, 1828 },
            { 0, 1, 0, 1, -1794 },
            { 0, 0, 0, 3, -1749 },
            { 0, 1, -1, 1, -1565 },
            { 1, 0, 0, 1, -1491 },
            { 0, 1, 1, 1, -1475 },
            { 0, 1, 1, -1, -1410 },
            { 0, 1, 0, -1, -1344 },
            { 1, 0, 0, -1, -1335 },
            { 0, 0, 3, 1, 1107 },
            { 4, 0, 0, -1, 1021 },
            { 4, 0, -1, 1, 833 },
            { 0, 0, 1, -3, 777 },
            { 4, 0, -2, 1, 671 },
            { 2, 0, 0, -3, 607 },
            { 2, 0, 2, -1, 596 },
            { 2, -1, 1, -1, 491 },
            { 2, 0, -2, 1, -451 },
            { 0, 0, 3, -1, 439 },
            { 2, 0, 2, 1, 422 },
            { 2, 0, -3, -1, 421 },
            { 2, 1, -1, 1, -366 },
            { 2, 1, 0, 1, -351 },
            { 4, 0, 0, 1, 331 },
            { 2, -1, 1, 1, 315 },
            { 2, -2, 0, -1, 302 },
            { 0, 0, 1, 3, -283 },
            { 2, 1, 1, -1, -229 },
            { 1, 1, 0, -1, 223 },
            { 1, 1, 0, 1, 223 },
            { 0, 1, -2, -1, -220 },
            { 2, 1, -1, -1, -220 },
            { 1, 0, 1, 1, -185 },
            { 2, -1, -2, -1, 181 },
            { 0, 1, 2, 1, -177 },
            { 4, 0, -2, -1, 176 },
            { 4, -1, -1, -1, 166 },
            { 1, 0, 1, -1, -164 },
            { 4, 0, 1, -1, 132 },
            { 1, 0, -1, -1, -119 },
            { 4, -1, 0, -1, 115 },
            { 2, -2, 0, 1, 107 },
        };

        /// <summary>Geocentric ecliptic position, mean equinox of date, no nutation. Distance in km.</summary>
        public static Ecliptic Geocentric(double jdTT)
        {
            double t = AstroTime.CenturiesSinceJ2000(jdTT);
            double lp = Coords.Norm360(218.3164477 + t * (481267.88123421 + t * (-0.0015786 + t * (1.0 / 538841 - t / 65194000))));
            double d = (297.8501921 + t * (445267.1114034 + t * (-0.0018819 + t * (1.0 / 545868 - t / 113065000)))) * D2R;
            double m = (357.5291092 + t * (35999.0502909 + t * (-0.0001536 + t / 24490000))) * D2R;
            double mp = (134.9633964 + t * (477198.8675055 + t * (0.0087414 + t * (1.0 / 69699 - t / 14712000)))) * D2R;
            double f = (93.272095 + t * (483202.0175233 + t * (-0.0036539 + t * (-1.0 / 3526000 + t / 863310000)))) * D2R;
            double a1 = (119.75 + 131.849 * t) * D2R;
            double a2 = (53.09 + 479264.290 * t) * D2R;
            double a3 = (313.45 + 481266.484 * t) * D2R;
            double e = 1 - t * (0.002516 + t * 0.0000074);
            double lpr = lp * D2R;

            double sl = 0, sr = 0, sb = 0;
            for (int i = 0; i < TableA.GetLength(0); i++)
            {
                int cm = TableA[i, 1];
                double arg = TableA[i, 0] * d + cm * m + TableA[i, 2] * mp + TableA[i, 3] * f;
                double ef = EFactor(cm, e);
                sl += TableA[i, 4] * ef * Math.Sin(arg);
                sr += TableA[i, 5] * ef * Math.Cos(arg);
            }
            for (int i = 0; i < TableB.GetLength(0); i++)
            {
                int cm = TableB[i, 1];
                double arg = TableB[i, 0] * d + cm * m + TableB[i, 2] * mp + TableB[i, 3] * f;
                sb += TableB[i, 4] * EFactor(cm, e) * Math.Sin(arg);
            }
            // Additive terms (Meeus p. 338).
            sl += 3958 * Math.Sin(a1) + 1962 * Math.Sin(lpr - f) + 318 * Math.Sin(a2);
            sb += -2235 * Math.Sin(lpr) + 382 * Math.Sin(a3) + 175 * Math.Sin(a1 - f) + 175 * Math.Sin(a1 + f)
                + 127 * Math.Sin(lpr - mp) - 115 * Math.Sin(lpr + mp);

            return new Ecliptic(Coords.Norm360(lp + sl / 1e6), sb / 1e6, 385000.56 + sr / 1e3);
        }

        private static double EFactor(int mMultiplier, double e)
        {
            int a = Math.Abs(mMultiplier);
            return a == 0 ? 1.0 : (a == 1 ? e : e * e);
        }

        public static Equatorial Position(double jdTT)
        {
            var ec = Geocentric(jdTT);
            return Coords.EclipticToEquatorial(ec.LonDeg, ec.LatDeg, Coords.MeanObliquityDeg(jdTT));
        }

        /// <summary>Illuminated fraction of the disc, Meeus 48.1 and 48.4.</summary>
        public static double IlluminatedFraction(double jdTT)
        {
            var moon = Geocentric(jdTT);
            var mEq = Coords.EclipticToEquatorial(moon.LonDeg, moon.LatDeg, Coords.MeanObliquityDeg(jdTT));
            var sunEc = SunEphemeris.Geocentric(jdTT);
            var sEq = SunEphemeris.Position(jdTT);
            double sunKm = sunEc.Distance * AuKm;
            double d0 = sEq.DecDeg * D2R, d = mEq.DecDeg * D2R;
            double cosPsi = Math.Sin(d0) * Math.Sin(d) + Math.Cos(d0) * Math.Cos(d) * Math.Cos((sEq.RaDeg - mEq.RaDeg) * D2R);
            double psi = Math.Acos(Math.Max(-1.0, Math.Min(1.0, cosPsi)));
            double i = Math.Atan2(sunKm * Math.Sin(psi), moon.Distance - sunKm * Math.Cos(psi));
            return (1 + Math.Cos(i)) / 2;
        }

        public static double AngularDiameterArcsec(double distanceKm) => 2 * Math.Asin(1737.4 / distanceKm) * R2D * 3600.0;

        /// <summary>Parallax in altitude, degrees; subtract from geocentric altitude.</summary>
        public static double ParallaxAltCorrectionDeg(double altDeg, double distanceKm) =>
            Math.Asin(6378.14 / distanceKm * Math.Cos(altDeg * D2R)) * R2D;
    }
}
