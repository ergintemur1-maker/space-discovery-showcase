using System;
using System.Globalization;

namespace StarDiscovery.Core
{
    /// <summary>How far away something is, told as the time its light takes to reach the player.</summary>
    public static class LightTime
    {
        const double KmPerLightSecond = 299792.458;
        const double LightSecondsPerAU = 499.004784;
        const double SecondsPerLightYear = 31557600;

        /// <summary>Light-seconds to the entry's body on the night of its newest look; null when unknown.</summary>
        public static double? Seconds(LogEntry e, ContentDb c, StarFacts facts)
        {
            if (e == null || e.BodyId == null || e.Observations == null || e.Observations.Count == 0) return null;
            double jd = double.NegativeInfinity;
            foreach (var o in e.Observations) if (o != null && o.JdUt > jd) jd = o.JdUt;
            if (double.IsNegativeInfinity(jd)) return null;
            double tt = AstroTime.TT(jd);

            string id = e.BodyId;
            if (id == "moon") return MoonEphemeris.Geocentric(tt).Distance / KmPerLightSecond;
            if (id == "sun") return PlanetEphemeris.EarthHeliocentricJ2000(tt).Length * LightSecondsPerAU;
            if (id.StartsWith("planet:", StringComparison.Ordinal)
                && Enum.TryParse(id.Substring(7), true, out Planet p) && Enum.IsDefined(typeof(Planet), p))
                return PlanetEphemeris.Compute(p, tt).DistanceAU * LightSecondsPerAU;
            if (id.StartsWith("hr:", StringComparison.Ordinal)
                && int.TryParse(id.Substring(3), NumberStyles.None, CultureInfo.InvariantCulture, out int hr)
                && facts != null && facts.TryGet(hr, out var f) && LookLines.GoodParallax(f))
                return LookLines.LightYears(f.ParallaxMas) * SecondsPerLightYear;
            return null;
        }

        /// <summary>Light-seconds for something a given height above the ground (satellites).</summary>
        public static double Seconds(double heightKm) => heightKm / KmPerLightSecond;

        public static (string Number, string Unit) Short(double seconds) =>
            Format(seconds, "light-sec", "light-min", "light-yr");

        public static (string Number, string Unit) Long(double seconds) =>
            Format(seconds, "Light-seconds", "Light-minutes", "Light-years");

        static (string, string) Format(double seconds, string sec, string min, string yr)
        {
            if (Math.Round(seconds, 1, MidpointRounding.AwayFromZero) < 60) return (OneDecimal(seconds), sec);
            if (seconds < SecondsPerLightYear) return (Scaled(seconds / 60.0), min);
            double years = seconds / SecondsPerLightYear;
            double r = Math.Round(years, 1, MidpointRounding.AwayFromZero);
            return (r < 10 ? OneDecimal(years)
                : LookLines.RoundYears(years).ToString("N0", CultureInfo.InvariantCulture), yr);
        }

        static string Scaled(double v) =>
            Math.Round(v, 1, MidpointRounding.AwayFromZero) < 10
                ? OneDecimal(v)
                : Math.Round(v, MidpointRounding.AwayFromZero).ToString("N0", CultureInfo.InvariantCulture);

        static string OneDecimal(double v) =>
            Math.Round(v, 1, MidpointRounding.AwayFromZero).ToString("0.0", CultureInfo.InvariantCulture);
    }
}
