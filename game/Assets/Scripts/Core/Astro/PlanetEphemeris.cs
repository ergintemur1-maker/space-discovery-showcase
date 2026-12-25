using System;

namespace StarDiscovery.Core
{
    public enum Planet { Mercury, Venus, Mars, Jupiter, Saturn }

    public readonly struct PlanetState
    {
        public readonly Equatorial Position;
        public readonly double DistanceAU;
        public readonly double SunDistanceAU;
        public readonly double PhaseAngleDeg;
        public readonly double IlluminatedFraction;
        public readonly double Magnitude;
        public readonly double AngularDiameterArcsec;

        public PlanetState(Equatorial position, double distanceAU, double sunDistanceAU, double phaseAngleDeg,
            double illuminatedFraction, double magnitude, double angularDiameterArcsec)
        {
            Position = position; DistanceAU = distanceAU; SunDistanceAU = sunDistanceAU; PhaseAngleDeg = phaseAngleDeg;
            IlluminatedFraction = illuminatedFraction; Magnitude = magnitude; AngularDiameterArcsec = angularDiameterArcsec;
        }
    }

    /// <summary>
    /// Planet positions from the JPL "Approximate Positions of the Planets" Table 1 elements (1800-2050),
    /// https://ssd.jpl.nasa.gov/planets/approx_pos.html. Observer is the Earth-Moon barycentre (~4700 km from Earth's centre).
    /// Positions are referred to the J2000 equinox (no precession/nutation, no light-time).
    /// Magnitudes: Meeus ch. 41 (Astronomical Almanac 1984); Saturn's rings are ignored.
    /// </summary>
    public static class PlanetEphemeris
    {
        private const double D2R = Math.PI / 180.0;
        private const double R2D = 180.0 / Math.PI;

        // a, da, e, de, I, dI, L, dL, long.peri, dlong.peri, long.node, dlong.node  (au, rad/deg; per Julian century)
        private static readonly double[][] Elements =
        {
            new[] { 0.38709927, 0.00000037, 0.20563593, 0.00001906, 7.00497902, -0.00594749, 252.25032350, 149472.67411175, 77.45779628, 0.16047689, 48.33076593, -0.12534081 }, // Mercury
            new[] { 0.72333566, 0.00000390, 0.00677672, -0.00004107, 3.39467605, -0.00078890, 181.97909950, 58517.81538729, 131.60246718, 0.00268329, 76.67984255, -0.27769418 }, // Venus
            new[] { 1.52371034, 0.00001847, 0.09339410, 0.00007882, 1.84969142, -0.00813131, -4.55343205, 19140.30268499, -23.94362959, 0.44441088, 49.55953891, -0.29257343 }, // Mars
            new[] { 5.20288700, -0.00011607, 0.04838624, -0.00013253, 1.30439695, -0.00183714, 34.39644051, 3034.74612775, 14.72847983, 0.21252668, 100.47390909, 0.20469106 }, // Jupiter
            new[] { 9.53667594, -0.00125060, 0.05386179, -0.00050991, 2.48599187, 0.00193609, 49.95424423, 1222.49362201, 92.59887831, -0.41897216, 113.66242448, -0.28867794 }, // Saturn
        };
        private static readonly double[] EarthMoonBary =
            { 1.00000261, 0.00000562, 0.01671123, -0.00004392, -0.00001531, -0.01294668, 100.46457166, 35999.37244981, 102.93768193, 0.32327364, 0.0, 0.0 };

        private static readonly double[] DiameterAt1AU = { 6.74, 16.92, 9.36, 196.94, 165.46 };

        public static PlanetState Compute(Planet p, double jdTT)
        {
            double t = AstroTime.CenturiesSinceJ2000(jdTT);
            Vec3d earth = Heliocentric(EarthMoonBary, t);
            Vec3d planet = Heliocentric(Elements[(int)p], t);
            Vec3d geo = planet - earth;

            double delta = geo.Length, r = planet.Length, big = earth.Length;
            double lon = Coords.Norm360(Math.Atan2(geo.Y, geo.X) * R2D);
            double lat = Math.Asin(geo.Z / delta) * R2D;
            Equatorial eq = Coords.EclipticToEquatorial(lon, lat, Coords.J2000ObliquityDeg);

            double cosI = (r * r + delta * delta - big * big) / (2.0 * r * delta);
            cosI = cosI < -1 ? -1 : (cosI > 1 ? 1 : cosI);
            double i = Math.Acos(cosI) * R2D;
            double frac = (1.0 + cosI) / 2.0;

            return new PlanetState(eq, delta, r, i, frac, Magnitude(p, r, delta, i), DiameterAt1AU[(int)p] / delta);
        }

        /// <summary>Heliocentric position of planet p in the J2000 ecliptic frame, AU (same elements as Compute).</summary>
        public static Vec3d HeliocentricJ2000(Planet p, double jdTT) =>
            Heliocentric(Elements[(int)p], AstroTime.CenturiesSinceJ2000(jdTT));

        /// <summary>Heliocentric position of the Earth-Moon barycentre in the J2000 ecliptic frame, AU.</summary>
        public static Vec3d EarthHeliocentricJ2000(double jdTT) =>
            Heliocentric(EarthMoonBary, AstroTime.CenturiesSinceJ2000(jdTT));

        private static double Magnitude(Planet p, double r, double delta, double i)
        {
            double m = 5.0 * Math.Log10(r * delta);
            switch (p)
            {
                case Planet.Mercury: return -0.42 + m + 0.0380 * i - 0.000273 * i * i + 0.000002 * i * i * i;
                case Planet.Venus: return -4.40 + m + 0.0009 * i + 0.000239 * i * i - 0.00000065 * i * i * i;
                case Planet.Mars: return -1.52 + m + 0.016 * i;
                case Planet.Jupiter: return -9.40 + m + 0.005 * i;
                default: return -8.88 + m; // Saturn, rings ignored
            }
        }

        /// <summary>Heliocentric position in the J2000 ecliptic frame, JPL algorithm steps 1-5.</summary>
        private static Vec3d Heliocentric(double[] el, double t)
        {
            double a = el[0] + el[1] * t, e = el[2] + el[3] * t, inc = el[4] + el[5] * t;
            double L = el[6] + el[7] * t, peri = el[8] + el[9] * t, node = el[10] + el[11] * t;

            double omega = peri - node;
            double m = L - peri;
            m = ((m + 180.0) % 360.0 + 360.0) % 360.0 - 180.0;

            double eDeg = e * R2D;
            double ea = m + eDeg * Math.Sin(m * D2R);
            for (int k = 0; k < 50; k++)
            {
                double dM = m - (ea - eDeg * Math.Sin(ea * D2R));
                double dE = dM / (1.0 - e * Math.Cos(ea * D2R));
                ea += dE;
                if (Math.Abs(dE) <= 1e-6) break;
            }

            double xp = a * (Math.Cos(ea * D2R) - e);
            double yp = a * Math.Sqrt(1.0 - e * e) * Math.Sin(ea * D2R);

            double cw = Math.Cos(omega * D2R), sw = Math.Sin(omega * D2R);
            double cO = Math.Cos(node * D2R), sO = Math.Sin(node * D2R);
            double cI = Math.Cos(inc * D2R), sI = Math.Sin(inc * D2R);
            return new Vec3d(
                (cw * cO - sw * sO * cI) * xp + (-sw * cO - cw * sO * cI) * yp,
                (cw * sO + sw * cO * cI) * xp + (-sw * sO + cw * cO * cI) * yp,
                (sw * sI) * xp + (cw * sI) * yp);
        }
    }
}
