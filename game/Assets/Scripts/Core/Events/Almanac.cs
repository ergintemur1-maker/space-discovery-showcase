using System;
using System.Collections.Generic;
using System.Globalization;

namespace StarDiscovery.Core
{
    /// <summary>What an Almanac row is about.</summary>
    public enum AlmanacKind { Eclipse, Shower, Meeting, Algol, PlanetBest, StationPass }

    /// <summary>One line of the Almanac: what, when (local, on Line) and the moment "Go" aims at.</summary>
    public sealed class AlmanacEntry
    {
        private double? _end;

        /// <summary>
        /// Stable id of the event: eclipse EclipseSighting.IdOf, "shower:&lt;id&gt;:&lt;night&gt;", "meet:&lt;a&gt;:&lt;b&gt;:&lt;night&gt;",
        /// "algol:&lt;night&gt;", "best:&lt;planetId&gt;:&lt;night&gt;", "pass:&lt;logId&gt;:&lt;start in minutes&gt;".
        /// </summary>
        public string Id { get; set; }
        /// <summary>Eclipse unless the source says otherwise.</summary>
        public AlmanacKind Kind { get; set; }
        /// <summary>The bodies it is about ("moon", "planet:mars", "hr:936", a station's log id); empty when none.</summary>
        public string[] BodyIds { get; set; } = new string[0];
        /// <summary>Where to look, azimuth degrees, at LogJdUt (showers: the radiant at the shower's best moment); NaN = unknown.</summary>
        public double AzDeg { get; set; } = double.NaN;
        /// <summary>Where it ends (station passes: the azimuth it fades at); NaN otherwise.</summary>
        public double EndAzDeg { get; set; } = double.NaN;

        /// <summary>"Total lunar eclipse".</summary>
        public string Title { get; set; }
        /// <summary>Start of the visible part (eclipses) or the peak (showers), Julian Day UT.</summary>
        public double JdUt { get; set; }
        /// <summary>End of the visible part; defaults to JdUt (a single moment).</summary>
        public double EndJdUt { get => _end ?? JdUt; set => _end = value; }
        /// <summary>One short line, local time: "28 Aug 2026  05:34–06:35".</summary>
        public string Line { get; set; }

        private double? _log;
        /// <summary>
        /// First moment it can be logged (eclipses: the Moon dimmed or the Sun bitten enough, EclipseSighting's rule,
        /// within the visible part); "Go" aims 30 min before it. Defaults to JdUt.
        /// </summary>
        public double LogJdUt { get => _log ?? JdUt; set => _log = value; }
    }

    /// <summary>
    /// The Almanac book: sky events coming up at a location. Eclipses come from Eclipses, kept only when the Sun (solar)
    /// or the Moon (lunar) is above the location's horizon and its mask at some point during them (the same rule as
    /// SkyQuery.IsVisible), and only when they can be logged there: at its deepest visible moment the Moon's light is
    /// down to EclipseSighting.SeenMoonLight (0.9) or the Sun's covered share up to SeenObscuration (a faint penumbral
    /// eclipse is not listed). Times are cut to the visible part; LogJdUt is the first loggable moment in it. Other kinds of events (meteor-shower peaks) plug in
    /// through ExtraSources without changing this class.
    /// </summary>
    public static class Almanac
    {
        public const int DefaultDays = 365;
        /// <summary>Searches start this much before "now", so an eclipse already under way is still listed.</summary>
        public const double LookBackDays = 0.5;
        /// <summary>Visibility scan step (5 min); the edges are then refined to a few seconds.</summary>
        public const double ScanDays = 5.0 / 1440.0;

        private const int SunIndex = 0, MoonIndex = 1; // SkyModel.SolarSystem order

        /// <summary>A source of extra entries for [fromJdUt, fromJdUt + days) at loc.</summary>
        public delegate IEnumerable<AlmanacEntry> Source(double fromJdUt, Location loc, int days);

        /// <summary>Extra sources (meteor-shower peaks, sky events, station passes). Use Register to avoid duplicates.</summary>
        public static readonly List<Source> ExtraSources = new List<Source>();

        // Each source's horizon in days (Register's maxDays); a source missing here has none.
        private static readonly Dictionary<Source, int> MaxDays = new Dictionary<Source, int>();

        /// <summary>Adds a source (once); one never given a horizon has none, one given one keeps it.</summary>
        public static void Register(Source source)
        {
            if (source != null && !ExtraSources.Contains(source)) ExtraSources.Add(source);
        }

        /// <summary>Adds a source (once) that is asked for, and kept to, at most maxDays ahead.</summary>
        public static void Register(Source source, int maxDays)
        {
            if (source == null) return;
            MaxDays[source] = maxDays;
            Register(source);
        }

        private static int HorizonOf(Source source) => MaxDays.TryGetValue(source, out int d) ? d : int.MaxValue;

        /// <summary>
        /// Events still to come (or under way: visible end at or after fromJdUt) that start before fromJdUt + days
        /// (or before the source's own horizon, when shorter), in time order.
        /// </summary>
        public static IReadOnlyList<AlmanacEntry> Upcoming(double fromJdUt, Location loc, int days = DefaultDays) =>
            Upcoming(fromJdUt, loc, days, null);

        /// <summary>As above, asking only the registered sources for which include holds (null: all); eclipses always.</summary>
        public static IReadOnlyList<AlmanacEntry> Upcoming(double fromJdUt, Location loc, int days, Predicate<Source> include)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));
            var list = new List<AlmanacEntry>();
            if (days <= 0) return list;
            list.AddRange(EclipseEntries(fromJdUt, loc, days));

            foreach (var source in ExtraSources.ToArray())
            {
                if (include != null && !include(source)) continue;
                int d = Math.Min(days, HorizonOf(source));
                if (d <= 0) continue;
                double end = fromJdUt + d;
                var extra = source(fromJdUt, loc, d);
                if (extra == null) continue;
                foreach (var x in extra)
                    if (x != null && x.EndJdUt >= fromJdUt && x.JdUt < end) list.Add(x);
            }

            // stable sort by time
            var order = new List<(AlmanacEntry e, int i)>(list.Count);
            for (int i = 0; i < list.Count; i++) order.Add((list[i], i));
            order.Sort((a, b) => a.e.JdUt != b.e.JdUt ? a.e.JdUt.CompareTo(b.e.JdUt) : a.i.CompareTo(b.i));
            var sorted = new List<AlmanacEntry>(order.Count);
            foreach (var o in order) sorted.Add(o.e);
            return sorted;
        }

        /// <summary>
        /// The eclipses of [fromJdUt, fromJdUt + days) seen from loc (visible part, loggable there; one under way is
        /// still listed), in the order found: lunar, then solar.
        /// </summary>
        public static List<AlmanacEntry> EclipseEntries(double fromJdUt, Location loc, int days)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));
            var list = new List<AlmanacEntry>();
            if (days <= 0) return list;
            double jd0 = fromJdUt - LookBackDays, jd1 = fromJdUt + days;
            foreach (var e in Eclipses.LunarBetween(jd0, jd1)) AddEclipse(list, e, MoonIndex, loc, fromJdUt, jd1);
            foreach (var e in Eclipses.SolarBetween(jd0, jd1, loc)) AddEclipse(list, e, SunIndex, loc, fromJdUt, jd1);
            return list;
        }

        public static string Title(EclipseKind k)
        {
            switch (k)
            {
                case EclipseKind.LunarTotal: return "Total lunar eclipse";
                case EclipseKind.LunarPartial: return "Partial lunar eclipse";
                case EclipseKind.LunarPenumbral: return "Penumbral lunar eclipse";
                case EclipseKind.SolarTotal: return "Total solar eclipse";
                case EclipseKind.SolarAnnular: return "Annular solar eclipse";
                default: return "Partial solar eclipse";
            }
        }

        /// <summary>"28 Aug 2026  05:34–06:35" in the location's local time (the end's date is not repeated).</summary>
        public static string Line(double startJdUt, double endJdUt, Location loc)
        {
            var a = loc.JdUtToLocal(startJdUt);
            var b = loc.JdUtToLocal(endJdUt);
            var ci = CultureInfo.InvariantCulture;
            return a.ToString("d MMM yyyy", ci) + "  " + a.ToString("HH:mm", ci) + "–" + b.ToString("HH:mm", ci);
        }

        /// <summary>"19:42", or "19:42–19:48" when the end is another minute, in the location's local time.</summary>
        public static string Times(double startJdUt, double endJdUt, Location loc)
        {
            var ci = CultureInfo.InvariantCulture;
            string a = loc.JdUtToLocal(startJdUt).ToString("HH:mm", ci), b = loc.JdUtToLocal(endJdUt).ToString("HH:mm", ci);
            return a == b ? a : a + "–" + b;
        }

        /// <summary>
        /// The part of [startJdUt, endJdUt] in which the body (0 Sun, 1 Moon) is above the horizon and the mask, from the
        /// first visible moment to the last; null when it never is.
        /// </summary>
        public static (double Start, double End)? VisiblePart(double startJdUt, double endJdUt, int bodyIndex, Location loc)
        {
            int n = Math.Max(1, (int)Math.Ceiling((endJdUt - startJdUt) / ScanDays));
            double step = (endJdUt - startJdUt) / n;
            int first = -1, last = -1;
            for (int i = 0; i <= n; i++)
            {
                if (!Visible(startJdUt + i * step, bodyIndex, loc)) continue;
                if (first < 0) first = i;
                last = i;
            }
            if (first < 0) return null;
            double s = first == 0 ? startJdUt : Edge(startJdUt + (first - 1) * step, startJdUt + first * step, bodyIndex, loc, true);
            double e = last == n ? endJdUt : Edge(startJdUt + last * step, startJdUt + (last + 1) * step, bodyIndex, loc, false);
            return (s, e);
        }

        /// <summary>Above the horizon and the location's mask: SkyQuery.IsVisible's rule without the brightness limit.</summary>
        public static bool Visible(double jdUt, int bodyIndex, Location loc)
        {
            var bodies = SkyModel.SolarSystem(jdUt, loc);
            var snap = new SkySnapshot { JdUt = jdUt, Location = loc, Bodies = bodies, Sun = bodies[SunIndex], Moon = bodies[MoonIndex] };
            return SkyQuery.IsVisible(snap, bodies[bodyIndex], double.PositiveInfinity);
        }

        private static void AddEclipse(List<AlmanacEntry> list, EclipseEvent e, int body, Location loc, double fromJdUt, double jd1)
        {
            var part = VisiblePart(e.StartJdUt, e.EndJdUt, body, loc);
            if (part == null) return;
            var (s, end) = part.Value;
            if (end < fromJdUt || s >= jd1) return;
            double? log = FirstLoggable(e, s, end, loc);
            if (log == null) return; // never dim (or bitten) enough to be logged here
            list.Add(new AlmanacEntry
            {
                Id = EclipseSighting.IdOf(e),
                Kind = AlmanacKind.Eclipse,
                BodyIds = new[] { body == MoonIndex ? "moon" : "sun" },
                AzDeg = SkyModel.SolarSystem(log.Value, loc)[body].Horizontal.AzDeg,
                Title = Title(e.Kind), JdUt = s, EndJdUt = end, Line = Line(s, end, loc), LogJdUt = log.Value,
            });
        }

        /// <summary>Whether eclipse e is deep enough at jdUt to be logged (EclipseSighting's rule without the altitude).</summary>
        public static bool Loggable(EclipseEvent e, double jdUt, Location loc) => e.IsLunar
            ? Eclipses.LunarLight(jdUt) <= EclipseSighting.SeenMoonLight
            : Eclipses.SolarObscuration(jdUt, loc) >= EclipseSighting.SeenObscuration;

        /// <summary>
        /// The first moment of the visible part [s, end] at which e can be logged (to ~5 s), or null when it never can:
        /// it is deepest at its maximum, so at the visible moment nearest the maximum it either is loggable or never.
        /// </summary>
        public static double? FirstLoggable(EclipseEvent e, double s, double end, Location loc)
        {
            double peak = Math.Max(s, Math.Min(end, e.MaxJdUt));
            if (!Loggable(e, peak, loc)) return null;
            if (Loggable(e, s, loc)) return s;
            double a = s, b = peak; // not yet at a, loggable at b (deepening toward the maximum)
            while (b - a > 5.0 / 86400.0)
            {
                double m = 0.5 * (a + b);
                if (Loggable(e, m, loc)) b = m; else a = m;
            }
            return b;
        }

        // Bisection to ~5 s between an invisible and a visible moment. rising: invisible at a, visible at b.
        private static double Edge(double a, double b, int body, Location loc, bool rising)
        {
            for (int i = 0; i < 6; i++)
            {
                double m = 0.5 * (a + b);
                bool v = Visible(m, body, loc);
                if (v == rising) b = m; else a = m;
            }
            return rising ? b : a;
        }
    }
}
