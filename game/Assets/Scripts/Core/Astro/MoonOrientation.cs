using System;

namespace StarDiscovery.Core
{
    /// <summary>How the Moon's face is turned toward the Earth at one instant (geocentric, equator and equinox of date).</summary>
    public readonly struct MoonFace
    {
        /// <summary>Optical libration in longitude, degrees: selenographic longitude of the sub-Earth point (+ = east, toward Mare Crisium).</summary>
        public readonly double LibLonDeg;
        /// <summary>Optical libration in latitude, degrees: selenographic latitude of the sub-Earth point (+ = the north pole is tipped toward us).</summary>
        public readonly double LibLatDeg;
        /// <summary>Position angle of the Moon's north pole on the sky, from celestial north through east, degrees.</summary>
        public readonly double AxisPaDeg;
        /// <summary>Position angle of the midpoint of the bright limb, from celestial north through east, degrees 0-360.</summary>
        public readonly double BrightLimbDeg;
        /// <summary>Phase angle Sun-Moon-Earth, degrees (0 = full).</summary>
        public readonly double PhaseAngleDeg;
        /// <summary>Illuminated fraction of the disc (MoonEphemeris.IlluminatedFraction).</summary>
        public readonly double IlluminatedFraction;

        public MoonFace(double l, double b, double p, double chi, double i, double k)
        {
            LibLonDeg = l; LibLatDeg = b; AxisPaDeg = p; BrightLimbDeg = chi; PhaseAngleDeg = i; IlluminatedFraction = k;
        }
    }

    /// <summary>
    /// The Moon's orientation: optical libration and the position angle of the axis (Meeus ch. 53, 53.1 and the P
    /// formulas) and the position angle of the bright limb (Meeus 48.5). Geocentric, from the same Sun and Moon positions
    /// the sky uses (MoonEphemeris without nutation, so lambda - delta psi is our mean longitude and V uses Omega alone;
    /// the error is a few thousandths of a degree). Physical libration (rho, sigma, tau, at most about 0.04 degree) is
    /// left out, and so is the topocentric (diurnal) libration (up to about 1 degree, Meeus p. 375).
    /// </summary>
    public static class MoonOrientation
    {
        private const double D2R = Math.PI / 180.0;
        private const double R2D = 180.0 / Math.PI;
        /// <summary>Inclination of the mean lunar equator to the ecliptic (IAU), degrees.</summary>
        public const double InclinationDeg = 1.54242;

        public static MoonFace Compute(double jdTT)
        {
            double t = AstroTime.CenturiesSinceJ2000(jdTT);
            var moon = MoonEphemeris.Geocentric(jdTT);
            // Mean longitude of the ascending node (47.7) and argument of latitude (47.5), degrees.
            double omega = 125.0445479 + t * (-1934.1362891 + t * (0.0020754 + t * (1.0 / 467441 - t / 60616000)));
            double f = 93.272095 + t * (483202.0175233 + t * (-0.0036539 + t * (-1.0 / 3526000 + t / 863310000)));

            double inc = InclinationDeg * D2R;
            double w = (moon.LonDeg - omega) * D2R;
            double beta = moon.LatDeg * D2R;
            double a = Math.Atan2(Math.Sin(w) * Math.Cos(beta) * Math.Cos(inc) - Math.Sin(beta) * Math.Sin(inc),
                Math.Cos(w) * Math.Cos(beta));
            double l = Norm180(a * R2D - f);
            double sinB = -Math.Sin(w) * Math.Cos(beta) * Math.Sin(inc) - Math.Sin(beta) * Math.Cos(inc);
            double b = Math.Asin(Clamp1(sinB));

            // Position angle of the axis (Meeus ch. 53, rho = sigma = 0).
            double eps = Coords.MeanObliquityDeg(jdTT) * D2R;
            double v = omega * D2R;
            double x = Math.Sin(inc) * Math.Sin(v);
            double y = Math.Sin(inc) * Math.Cos(v) * Math.Cos(eps) - Math.Cos(inc) * Math.Sin(eps);
            double om = Math.Atan2(x, y);
            var mEq = Coords.EclipticToEquatorial(moon.LonDeg, moon.LatDeg, Coords.MeanObliquityDeg(jdTT));
            double p = Math.Asin(Clamp1(Math.Sqrt(x * x + y * y) * Math.Cos(mEq.RaDeg * D2R - om) / Math.Cos(b)));

            // Bright limb (48.5).
            var sEq = SunEphemeris.Position(jdTT);
            double a0 = sEq.RaDeg * D2R, d0 = sEq.DecDeg * D2R, am = mEq.RaDeg * D2R, dm = mEq.DecDeg * D2R;
            double chi = Math.Atan2(Math.Cos(d0) * Math.Sin(a0 - am),
                Math.Sin(d0) * Math.Cos(dm) - Math.Cos(d0) * Math.Sin(dm) * Math.Cos(a0 - am));

            double k = MoonEphemeris.IlluminatedFraction(jdTT);
            double i = Math.Acos(Clamp1(2.0 * k - 1.0)) * R2D;
            return new MoonFace(l, b * R2D, p * R2D, Coords.Norm360(chi * R2D), i, k);
        }

        private static double Norm180(double deg)
        {
            double r = Coords.Norm360(deg);
            return r > 180.0 ? r - 360.0 : r;
        }

        private static double Clamp1(double v) => v < -1 ? -1 : (v > 1 ? 1 : v);
    }
}
