using System;

namespace StarDiscovery.Core
{
    public static class AstroTime
    {
        public const double DeltaTSeconds = 69.2;
        private const double J2000 = 2451545.0;

        /// <summary>Meeus 7.1, Gregorian calendar. Day may carry a fraction.</summary>
        public static double JulianDay(int year, int month, double day)
        {
            int y = year, m = month;
            if (m <= 2) { y -= 1; m += 12; }
            int a = (int)Math.Floor(y / 100.0);
            int b = 2 - a + (int)Math.Floor(a / 4.0);
            return Math.Floor(365.25 * (y + 4716)) + Math.Floor(30.6001 * (m + 1)) + day + b - 1524.5;
        }

        public static double JulianDay(DateTime utc)
        {
            utc = utc.Kind == DateTimeKind.Local ? utc.ToUniversalTime() : utc;
            double dayFrac = utc.TimeOfDay.TotalDays;
            return JulianDay(utc.Year, utc.Month, utc.Day + dayFrac);
        }

        public static DateTime ToDateTimeUtc(double jd)
        {
            var j2000 = new DateTime(2000, 1, 1, 12, 0, 0, DateTimeKind.Utc);
            return j2000.AddTicks((long)Math.Round((jd - J2000) * TimeSpan.TicksPerDay));
        }

        public static double TT(double jdUt) => jdUt + DeltaTSeconds / 86400.0;

        public static double CenturiesSinceJ2000(double jd) => (jd - J2000) / 36525.0;

        /// <summary>Greenwich mean sidereal time, Meeus 12.4, in degrees 0-360.</summary>
        public static double GmstDeg(double jdUt)
        {
            double t = CenturiesSinceJ2000(jdUt);
            double g = 280.46061837 + 360.98564736629 * (jdUt - J2000) + 0.000387933 * t * t - t * t * t / 38710000.0;
            return Coords.Norm360(g);
        }

        public static double LstDeg(double jdUt, double lonDegEast) => Coords.Norm360(GmstDeg(jdUt) + lonDegEast);
    }
}
