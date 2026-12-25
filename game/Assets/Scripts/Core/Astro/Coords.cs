using System;

namespace StarDiscovery.Core
{
    public static class Coords
    {
        private const double D2R = Math.PI / 180.0;
        private const double R2D = 180.0 / Math.PI;

        /// <summary>Obliquity of the ecliptic at J2000.0 (IAU 1976, Meeus 22.2 at T = 0): the one J2000 ecliptic frame.</summary>
        public const double J2000ObliquityDeg = 23.4392911;

        public static double Norm360(double deg)
        {
            double r = deg % 360.0;
            return r < 0 ? r + 360.0 : r;
        }

        /// <summary>Mean obliquity of the ecliptic, Meeus 22.2.</summary>
        public static double MeanObliquityDeg(double jdTT)
        {
            double t = AstroTime.CenturiesSinceJ2000(jdTT);
            double arcsec = 21.448 - t * (46.8150 + t * (0.00059 - t * 0.001813));
            return 23.0 + 26.0 / 60.0 + arcsec / 3600.0;
        }

        public static Equatorial EclipticToEquatorial(double lonDeg, double latDeg, double oblDeg)
        {
            double l = lonDeg * D2R, b = latDeg * D2R, e = oblDeg * D2R;
            double ra = Math.Atan2(Math.Sin(l) * Math.Cos(e) - Math.Tan(b) * Math.Sin(e), Math.Cos(l));
            double sinDec = Math.Sin(b) * Math.Cos(e) + Math.Cos(b) * Math.Sin(e) * Math.Sin(l);
            return new Equatorial(Norm360(ra * R2D), Math.Asin(Clamp1(sinDec)) * R2D);
        }

        /// <summary>Azimuth returned from North through East (Meeus measures from South).</summary>
        public static Horizontal FromHourAngle(double haDeg, double decDeg, double latDeg)
        {
            double h = haDeg * D2R, d = decDeg * D2R, p = latDeg * D2R;
            double sinAlt = Math.Sin(p) * Math.Sin(d) + Math.Cos(p) * Math.Cos(d) * Math.Cos(h);
            double azSouth = Math.Atan2(Math.Sin(h), Math.Cos(h) * Math.Sin(p) - Math.Tan(d) * Math.Cos(p));
            return new Horizontal(Math.Asin(Clamp1(sinAlt)) * R2D, Norm360(azSouth * R2D + 180.0));
        }

        public static Horizontal ToHorizontal(Equatorial eq, double jdUt, double latDeg, double lonDegEast)
        {
            double ha = AstroTime.LstDeg(jdUt, lonDegEast) - eq.RaDeg;
            return FromHourAngle(ha, eq.DecDeg, latDeg);
        }

        /// <summary>
        /// Refraction in degrees for a TRUE altitude (Saemundsson, Meeus 16.4: R = 1.02/tan(h + 10.3/(h+5.11)) arcmin); 0 below -1 degree.
        /// The brief named Bennett, but Bennett takes apparent altitude and gives 0.575 deg at the horizon; the brief's own expected 0.48 matches this.
        /// </summary>
        public static double RefractionDeg(double trueAltDeg)
        {
            if (trueAltDeg < -1.0) return 0.0;
            double arcmin = 1.02 / Math.Tan((trueAltDeg + 10.3 / (trueAltDeg + 5.11)) * D2R);
            return arcmin / 60.0;
        }

        /// <summary>
        /// Where a horizontal direction points, as J2000 RA/Dec: alt/az to hour angle and declination, RA = LST - HA
        /// (of date), then precessed back to J2000. Refraction is ignored (under half a degree).
        /// </summary>
        public static Equatorial HorizontalToJ2000(Horizontal h, double jdUt, double latDeg, double lonDegEast)
        {
            double alt = h.AltDeg * D2R, az = h.AzDeg * D2R, phi = latDeg * D2R;
            double sinDec = Math.Sin(phi) * Math.Sin(alt) + Math.Cos(phi) * Math.Cos(alt) * Math.Cos(az);
            double dec = Math.Asin(Clamp1(sinDec));
            double sinH = -Math.Sin(az) * Math.Cos(alt);
            double cosH = Math.Sin(alt) * Math.Cos(phi) - Math.Cos(alt) * Math.Sin(phi) * Math.Cos(az);
            double haDeg = Math.Atan2(sinH, cosH) * R2D;
            double ra = Norm360(AstroTime.LstDeg(jdUt, lonDegEast) - haDeg);
            return Precession.DateToJ2000(new Equatorial(ra, dec * R2D), AstroTime.TT(jdUt));
        }

        public static Equatorial HorizontalToJ2000(Horizontal h, double jdUt, Location loc) =>
            HorizontalToJ2000(h, jdUt, loc.LatDeg, loc.LonDegEast);

        public static double SeparationDeg(Equatorial a, Equatorial b) =>
            AngleBetween(a.RaDeg, a.DecDeg, b.RaDeg, b.DecDeg);

        public static double SeparationDeg(Horizontal a, Horizontal b) =>
            AngleBetween(a.AzDeg, a.AltDeg, b.AzDeg, b.AltDeg);

        /// <summary>x = East, y = Up, z = North.</summary>
        public static Vec3d ToVector(Horizontal h)
        {
            double alt = h.AltDeg * D2R, az = h.AzDeg * D2R;
            return new Vec3d(Math.Cos(alt) * Math.Sin(az), Math.Sin(alt), Math.Cos(alt) * Math.Cos(az));
        }

        // Haversine-form angular distance; stable for small and near-antipodal angles.
        private static double AngleBetween(double lon1, double lat1, double lon2, double lat2)
        {
            double p1 = lat1 * D2R, p2 = lat2 * D2R, dl = (lon2 - lon1) * D2R;
            double y = Math.Sqrt(Sq(Math.Cos(p2) * Math.Sin(dl)) + Sq(Math.Cos(p1) * Math.Sin(p2) - Math.Sin(p1) * Math.Cos(p2) * Math.Cos(dl)));
            double x = Math.Sin(p1) * Math.Sin(p2) + Math.Cos(p1) * Math.Cos(p2) * Math.Cos(dl);
            return Math.Atan2(y, x) * R2D;
        }

        private static double Sq(double v) => v * v;
        private static double Clamp1(double v) => v < -1 ? -1 : (v > 1 ? 1 : v);
    }
}
