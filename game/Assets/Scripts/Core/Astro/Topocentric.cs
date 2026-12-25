using System;

namespace StarDiscovery.Core
{
    /// <summary>
    /// The Sun and the Moon as seen from one place: observer-to-body vectors in km, true equator and equinox of date.
    /// </summary>
    public readonly struct SunMoonView
    {
        public readonly Vec3d Sun, Moon;
        /// <summary>Local zenith, north (on the horizon) and east, same frame.</summary>
        public readonly Vec3d Zenith, North, East;

        public SunMoonView(Vec3d sun, Vec3d moon, Vec3d zenith, Vec3d north, Vec3d east)
        {
            Sun = sun; Moon = moon; Zenith = zenith; North = north; East = east;
        }
    }

    /// <summary>
    /// One geometry for the Sun and the Moon in the sky and in the eclipses (Eclipses.SolarObscuration uses the same
    /// vectors, so the bite drawn on the Sun is the computed one): the apparent Sun (Meeus ch. 25, aberration and
    /// nutation), the Moon (ch. 47) given the same nutation in longitude, both turned to the true equator by the true
    /// obliquity, seen from the observer on the reference ellipsoid (ch. 11, sea level) at the apparent sidereal time:
    /// full vector parallax for both.
    /// </summary>
    public static class Topocentric
    {
        private const double D2R = Math.PI / 180.0;
        private const double R2D = 180.0 / Math.PI;
        public const double EarthRadiusKm = 6378.14;
        public const double AuKm = 149597870.7;

        public static SunMoonView SunMoon(double jdUt, Location loc)
        {
            double jdTT = AstroTime.TT(jdUt);
            double t = AstroTime.CenturiesSinceJ2000(jdTT);
            double omega = (125.04 - 1934.136 * t) * D2R;
            double dPsi = -0.00478 * Math.Sin(omega);                                        // nutation in longitude, degrees
            double eps = (Coords.MeanObliquityDeg(jdTT) + 0.00256 * Math.Cos(omega)) * D2R; // true obliquity

            var sun = SunEphemeris.Geocentric(jdTT);   // apparent: aberration and nutation included
            var moon = MoonEphemeris.Geocentric(jdTT); // geometric, mean equinox: add the same nutation
            var s = EclToEq(Unit(sun.LonDeg, 0.0), eps) * (sun.Distance * AuKm);
            var m = EclToEq(Unit(moon.LonDeg + dPsi, moon.LatDeg), eps) * moon.Distance;

            double phi = loc.LatDeg * D2R;
            double u = Math.Atan(0.99664719 * Math.Tan(phi));
            double rhoSin = 0.99664719 * Math.Sin(u), rhoCos = Math.Cos(u);
            double theta = (AstroTime.LstDeg(jdUt, loc.LonDegEast) + dPsi * Math.Cos(eps)) * D2R;
            var obs = new Vec3d(rhoCos * Math.Cos(theta), rhoCos * Math.Sin(theta), rhoSin) * EarthRadiusKm;
            double cp = Math.Cos(phi), sp = Math.Sin(phi), ct = Math.Cos(theta), st = Math.Sin(theta);
            var zenith = new Vec3d(cp * ct, cp * st, sp);
            var north = new Vec3d(-sp * ct, -sp * st, cp);
            var east = new Vec3d(-st, ct, 0.0);
            return new SunMoonView(s - obs, m - obs, zenith, north, east);
        }

        /// <summary>Unrefracted altitude and azimuth (from north through east) of direction v.</summary>
        public static Horizontal ToHorizontal(Vec3d v, in SunMoonView view)
        {
            double len = v.Length;
            double alt = Math.Asin(Math.Max(-1.0, Math.Min(1.0, v.Dot(view.Zenith) / len))) * R2D;
            double az = Math.Atan2(v.Dot(view.East), v.Dot(view.North)) * R2D;
            return new Horizontal(alt, Coords.Norm360(az));
        }

        private static Vec3d Unit(double lonDeg, double latDeg)
        {
            double l = lonDeg * D2R, b = latDeg * D2R;
            return new Vec3d(Math.Cos(b) * Math.Cos(l), Math.Cos(b) * Math.Sin(l), Math.Sin(b));
        }

        private static Vec3d EclToEq(Vec3d v, double eps) =>
            new Vec3d(v.X, v.Y * Math.Cos(eps) - v.Z * Math.Sin(eps), v.Y * Math.Sin(eps) + v.Z * Math.Cos(eps));
    }
}
