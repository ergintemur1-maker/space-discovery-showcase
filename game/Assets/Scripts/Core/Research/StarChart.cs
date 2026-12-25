using System;
using System.Globalization;

namespace StarDiscovery.Core
{
    public sealed class ChartMatchResult
    {
        public bool Matched { get; set; }
        public string StarName { get; set; }
        public bool NothingCatalogued { get; set; }
        /// <summary>No tries left tonight: nothing was checked.</summary>
        public bool Blocked { get; set; }
        /// <summary>Wrong clicks still allowed tonight for this entry.</summary>
        public int TriesLeft { get; set; }
    }

    /// <summary>Desk research: the player clicks where on a star chart they think the logged object is.</summary>
    public static class StarChart
    {
        /// <summary>Non-star entries (Sun, Moon, planets): how close to the object a click must land.</summary>
        public const double MatchToleranceDeg = 2.0;
        /// <summary>Star entries: the click picks the chart star within this distance.</summary>
        public const double PickToleranceDeg = 0.5;
        public const double ChartMagLimit = 5.5;
        const double StarRadiusDeg = 0.3;
        /// <summary>Wrong clicks per entry per night; the chart must not be a free oracle.</summary>
        public const int MaxMissesPerNight = 3;

        /// <summary>The "night" of a moment: local date, rolling over at local noon (the JD integer boundary).</summary>
        public static int NightKey(double jdUt, double utcOffsetHours) => (int)Math.Floor(jdUt + utcOffsetHours / 24.0);

        public static int TriesLeft(LogEntry e, int nightKey) =>
            e.ChartMissNight == nightKey ? Math.Max(0, MaxMissesPerNight - e.ChartMisses) : MaxMissesPerNight;

        /// <summary>
        /// A chart click with the nightly limit: after 3 wrong clicks on a night the entry is blocked until the next
        /// night. "Not here." uses a try; a match (including "nothing catalogued") does not.
        /// </summary>
        public static ChartMatchResult Click(LogEntry e, Equatorial clicked, PlayerProgress p, ContentDb c, StarCatalog cat,
            double jdUt, double utcOffsetHours) => Click(e, clicked, p, c, cat, NightKey(jdUt, utcOffsetHours));

        /// <summary>A chart click counted on night (see LiveSky.ChartNight: the career or the Live night of the entry).</summary>
        public static ChartMatchResult Click(LogEntry e, Equatorial clicked, PlayerProgress p, ContentDb c, StarCatalog cat, int night)
        {
            if (TriesLeft(e, night) == 0) return new ChartMatchResult { Blocked = true, TriesLeft = 0 };
            var r = Match(e, clicked, p, c, cat);
            if (!r.Matched)
            {
                if (e.ChartMissNight != night) { e.ChartMissNight = night; e.ChartMisses = 0; }
                e.ChartMisses++;
            }
            r.TriesLeft = TriesLeft(e, night);
            return r;
        }

        /// <summary>
        /// One chart click on an entry. A star entry whose star is on the chart (V up to ChartMagLimit) must be PICKED:
        /// the chart star nearest the click within PickToleranceDeg must be the logged star itself ("Found it.", and its
        /// name if curated); any other star, or no star there, is a miss. Other entries (Sun, Moon, planets, and stars
        /// too faint for the chart) match a click within MatchToleranceDeg of the object. A match stores the CLICKED
        /// point in ChartPosition.
        /// </summary>
        public static ChartMatchResult Match(LogEntry e, Equatorial clicked, PlayerProgress p, ContentDb c, StarCatalog cat)
        {
            if (e == null) throw new ArgumentNullException(nameof(e));
            if (e.Observations == null || e.Observations.Count == 0)
                throw new ArgumentException("Entry has no observations.", nameof(e));

            var result = new ChartMatchResult();
            if (TryStarHr(e.BodyId, out int hr) && cat.TryGet(hr, out var logged) && logged.VMag <= ChartMagLimit)
            {
                if (!TryPick(clicked, cat, out var picked) || picked.Hr != logged.Hr) return result;
                result.Matched = true;
                e.ChartPosition = clicked;
                var curated = c.Curated(e.BodyId);
                if (curated != null) Learn(result, curated.Name, e, p);
                return result;
            }

            var latest = e.Observations[0];
            foreach (var o in e.Observations) if (o.JdUt > latest.JdUt) latest = o;
            var truth = latest.TruePosition;

            if (Coords.SeparationDeg(clicked, truth) > MatchToleranceDeg) return result;

            result.Matched = true;
            e.ChartPosition = clicked;
            if (TryStarHr(e.BodyId, out _))
            {
                // a star fainter than the chart shows: it is not on the chart
                result.NothingCatalogued = true;
                e.ChartNothingCatalogued = true;
                return result;
            }

            var name = NearestCuratedStarName(truth, c, cat);
            if (name != null) Learn(result, name, e, p);

            bool anyStar = false;
            foreach (var s in cat.Stars)
            {
                if (s.VMag > ChartMagLimit) continue;
                if (Coords.SeparationDeg(new Equatorial(s.RaDeg, s.DecDeg), truth) <= StarRadiusDeg) { anyStar = true; break; }
            }
            if (!anyStar)
            {
                result.NothingCatalogued = true;
                e.ChartNothingCatalogued = true;
            }
            return result;
        }

        static void Learn(ChartMatchResult result, string name, LogEntry e, PlayerProgress p)
        {
            result.StarName = name;
            LearnName(p, name, e);
        }

        /// <summary>The player now knows this name; it is also kept on the entry (when given).</summary>
        public static void LearnName(PlayerProgress p, string name, LogEntry e)
        {
            if (e != null && !e.LearnedNames.Contains(name)) e.LearnedNames.Add(name);
            p.KnownNames.Add(name);
        }

        static bool TryStarHr(string bodyId, out int hr)
        {
            hr = 0;
            return bodyId != null && bodyId.StartsWith("hr:", StringComparison.Ordinal)
                && int.TryParse(bodyId.Substring(3), NumberStyles.Integer, CultureInfo.InvariantCulture, out hr);
        }

        /// <summary>The chart star (V up to ChartMagLimit) nearest the click, within PickToleranceDeg.</summary>
        public static bool TryPick(Equatorial clicked, StarCatalog cat, out StarRecord picked)
        {
            picked = default;
            double bestSep = double.MaxValue;
            bool found = false;
            foreach (var s in cat.Stars)
            {
                if (s.VMag > ChartMagLimit) continue;
                if (Math.Abs(s.DecDeg - clicked.DecDeg) > PickToleranceDeg) continue;
                double sep = Coords.SeparationDeg(new Equatorial(s.RaDeg, s.DecDeg), clicked);
                if (sep <= PickToleranceDeg && sep < bestSep) { picked = s; bestSep = sep; found = true; }
            }
            return found;
        }

        static string NearestCuratedStarName(Equatorial truth, ContentDb c, StarCatalog cat)
        {
            string best = null;
            double bestSep = double.MaxValue;
            foreach (var o in c.Data.Objects)
            {
                if (o.BodyId == null || !o.BodyId.StartsWith("hr:", StringComparison.Ordinal)) continue;
                if (!int.TryParse(o.BodyId.Substring(3), NumberStyles.Integer, CultureInfo.InvariantCulture, out int hr)) continue;
                if (!cat.TryGet(hr, out var s)) continue;
                double sep = Coords.SeparationDeg(new Equatorial(s.RaDeg, s.DecDeg), truth);
                if (sep <= StarRadiusDeg && sep < bestSep) { best = o.Name; bestSep = sep; }
            }
            return best;
        }
    }
}
