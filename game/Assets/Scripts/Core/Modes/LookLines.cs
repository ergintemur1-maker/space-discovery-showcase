using System;
using System.Globalization;

namespace StarDiscovery.Core
{
    /// <summary>The line shown for what the player looks at: Easy names it, Normal hints, Hard says nothing.</summary>
    public static class LookLines
    {
        const double SunC = 5500;

        public static string For(GameMode mode, string bodyId, ContentDb c, StarFacts facts)
        {
            if (mode == GameMode.Hard || bodyId == null) return null;
            var o = c?.Curated(bodyId);
            if (o != null)
            {
                if (mode == GameMode.Easy)
                    return string.IsNullOrEmpty(o.WowLine) ? EasyName(o) : EasyName(o) + ". " + o.WowLine;
                return string.IsNullOrEmpty(o.HintLine) ? null : o.HintLine;
            }
            if (bodyId.StartsWith("hr:", StringComparison.Ordinal)
                && int.TryParse(bodyId.Substring(3), NumberStyles.None, CultureInfo.InvariantCulture, out int hr)
                && facts != null && facts.TryGet(hr, out var f))
                return PlainStar(mode, f);
            return null;
        }

        public static string EasyName(CuratedObject o) =>
            o.BodyId == "sun" ? "The Sun" : o.BodyId == "moon" ? "The Moon" : o.Name;

        public static string PlainStar(GameMode mode, in StarFact f)
        {
            string fact = StarFactText(mode, f);
            string dist = Distance(f);
            string body = fact == null ? dist : fact + " " + dist;
            return mode == GameMode.Easy ? "A star. " + body : body;
        }

        static string StarFactText(GameMode mode, in StarFact f)
        {
            if (f.Rank <= 100) return RankFact(mode, f.Rank);
            if (f.BvKnown) return Temperature(mode, TempC(f.Bv));
            return f.Rank <= 500 ? RankFact(mode, f.Rank) : null;
        }

        /// <summary>Easy says "stars"; Normal never shows a kind word (Ruling R13).</summary>
        public static string RankFact(GameMode mode, int rank)
        {
            foreach (int n in new[] { 10, 50, 100, 500 })
                if (rank <= n)
                    return "One of the " + n.ToString(CultureInfo.InvariantCulture)
                        + (mode == GameMode.Easy ? " brightest stars in the sky." : " brightest in the sky.");
            return null;
        }

        /// <summary>Surface temperature in degrees C from B-V (Ballesteros 2012), to the nearest 500.</summary>
        public static int TempC(double bv)
        {
            bv = Math.Max(-0.4, Math.Min(2.0, bv));
            double k = 4600 * (1 / (0.92 * bv + 1.7) + 1 / (0.92 * bv + 0.62));
            return (int)(Math.Round((k - 273.15) / 500.0, MidpointRounding.AwayFromZero) * 500);
        }

        static string Temperature(GameMode mode, int tempC)
        {
            string num = ", about " + tempC.ToString("N0", CultureInfo.InvariantCulture) + " \u00B0C.";
            bool easy = mode == GameMode.Easy;
            if (tempC > 6000) return easy ? "Hotter than the Sun" + num : "Hotter than the Sun.";
            if (tempC < 5000) return easy ? "Cooler than the Sun" + num : "Cooler than the Sun.";
            return easy ? "Like the Sun" + num : "About as hot as the Sun.";
        }

        public static double LightYears(double parallaxMas) => 3.2616 / (parallaxMas / 1000.0);

        public static int RoundYears(double ly)
        {
            if (ly < 99.5) return (int)Math.Round(ly, MidpointRounding.AwayFromZero);
            double scale = Math.Pow(10, Math.Floor(Math.Log10(ly)) - 1);
            return (int)(Math.Round(ly / scale, MidpointRounding.AwayFromZero) * scale);
        }

        /// <summary>True when the star has a parallax that is positive and good to 20 %.</summary>
        public static bool GoodParallax(in StarFact f) =>
            f.HasParallax && f.ParallaxMas > 0 && f.ParallaxErrMas <= 0.2 * f.ParallaxMas;

        public static string Distance(in StarFact f)
        {
            if (!GoodParallax(f))
                return "Its light left long ago.";
            int years = RoundYears(LightYears(f.ParallaxMas));
            return "Its light left " + years.ToString("N0", CultureInfo.InvariantCulture) + " years ago.";
        }
    }
}
