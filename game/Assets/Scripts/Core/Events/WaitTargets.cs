using System;
using System.Collections.Generic;

namespace StarDiscovery.Core
{
    /// <summary>The "Wait until..." list (spec §4).</summary>
    public enum WaitKind { Dark, Moonrise, Moonset, PlanetRise, Dawn, NextEvent, Daytime }

    /// <summary>One line of the "Wait until..." list: when (null = not offered) and why not.</summary>
    public readonly struct WaitEntry
    {
        public readonly WaitKind Kind;
        /// <summary>The planet for PlanetRise ("planet:jupiter"), else null.</summary>
        public readonly string PlanetId;
        public readonly double? Jd;
        public readonly string Reason;
        public WaitEntry(WaitKind kind, string planetId, double? jd, string reason) { Kind = kind; PlanetId = planetId; Jd = jd; Reason = reason; }
    }

    /// <summary>
    /// When each "Wait until..." entry happens: the next moment after now that it STARTS, forward only. While it already
    /// holds (the Moon is up), that is the next start after this spell (the next moonrise; dawn in the evening = next
    /// morning). Rises and sets use the location's roofline (above the horizon and the mask: SkyQuery.IsVisible's rule
    /// without brightness). One that does not start within 48 h (NextEvent: 365 d) has no time and a short reason.
    /// Cost: each call scans 48 h at 5-min steps (positions computed once per moment and shared within the call);
    /// compute the list on menu open (List), never per frame.
    /// </summary>
    public static class WaitTargets
    {
        public const double HorizonDays = 2.0;
        public const int EventHorizonDays = 365;
        /// <summary>Scan step (5 min); edges are refined to a few seconds.</summary>
        public const double ScanDays = 5.0 / 1440.0;
        public const double DarkSunAltDeg = -18.0;
        public const double DawnSunAltDeg = -12.0;
        /// <summary>Next event: arrive this long before it can be logged (the Almanac's "Go").</summary>
        public const double EventLeadDays = 30.0 / 1440.0;

        public const string NotSoonText = "Not in the next 2 days.";
        public const string NeedsAlmanacText = "Needs the Almanac.";
        public const string NoEventText = "Nothing coming up.";

        private const int SunIndex = 0, MoonIndex = 1; // SkyModel.SolarSystem order

        /// <summary>The moment to jump to (always after fromJdUt), or null (see Find for the reason).</summary>
        public static double? Next(WaitKind kind, double fromJdUt, Location loc, bool almanacOwned, string planetId = null) =>
            Find(kind, fromJdUt, loc, almanacOwned, planetId).Jd;

        /// <summary>The moment to jump to, or null with a short reason ("Not in the next 2 days.", "Needs the Almanac.").</summary>
        public static (double? Jd, string Reason) Find(WaitKind kind, double fromJdUt, Location loc, bool almanacOwned, string planetId = null) =>
            Find(kind, fromJdUt, new Sky(loc), almanacOwned, planetId);

        /// <summary>
        /// The whole menu in one go (positions shared between entries): Dark, Moonrise, Moonset, each planet that
        /// rises within 48 h (in time order; one up now counts when it sets and rises again in time), Dawn, Next
        /// event, Daytime. Entries without a time keep their reason (the menu shows them disabled).
        /// </summary>
        public static List<WaitEntry> List(double fromJdUt, Location loc, bool almanacOwned)
        {
            var sky = new Sky(loc);
            var list = new List<WaitEntry>();
            void Add(WaitKind k)
            {
                var r = Find(k, fromJdUt, sky, almanacOwned, null);
                list.Add(new WaitEntry(k, null, r.Jd, r.Reason));
            }
            Add(WaitKind.Dark);
            Add(WaitKind.Moonrise);
            Add(WaitKind.Moonset);
            foreach (var (id, jd) in RisingPlanets(fromJdUt, sky)) list.Add(new WaitEntry(WaitKind.PlanetRise, id, jd, null));
            Add(WaitKind.Dawn);
            Add(WaitKind.NextEvent);
            Add(WaitKind.Daytime);
            return list;
        }

        /// <summary>Each planet that rises above the roofline within 48 h, with the moment, in time order.</summary>
        public static List<(string PlanetId, double Jd)> RisingPlanets(double fromJdUt, Location loc) =>
            RisingPlanets(fromJdUt, new Sky(loc));

        private static List<(string PlanetId, double Jd)> RisingPlanets(double fromJdUt, Sky sky)
        {
            var list = new List<(string, double)>();
            foreach (var id in PlanetIds)
            {
                var jd = Find(WaitKind.PlanetRise, fromJdUt, sky, false, id).Jd;
                if (jd.HasValue) list.Add((id, jd.Value));
            }
            list.Sort((a, b) => a.Item2.CompareTo(b.Item2));
            return list;
        }

        /// <summary>
        /// True when any of these planets rises above the roofline before the next dawn (one scan; positions shared by
        /// all the planets and the dawn). For the guide's Wait until… glow: once per game hour, never per frame.
        /// </summary>
        public static bool AnyRisesBeforeDawn(double fromJdUt, Location loc, IReadOnlyList<string> planetIds)
        {
            if (planetIds == null || planetIds.Count == 0) return false;
            var sky = new Sky(loc);
            double dawn = Find(WaitKind.Dawn, fromJdUt, sky, false, null).Jd ?? double.MaxValue;
            for (int i = 0; i < planetIds.Count; i++)
            {
                var rise = Find(WaitKind.PlanetRise, fromJdUt, sky, false, planetIds[i]).Jd;
                if (rise.HasValue && rise.Value < dawn) return true;
            }
            return false;
        }

        public static readonly string[] PlanetIds = MakePlanetIds();

        private static string[] MakePlanetIds()
        {
            var planets = (Planet[])Enum.GetValues(typeof(Planet));
            var ids = new string[planets.Length];
            for (int i = 0; i < planets.Length; i++) ids[i] = "planet:" + planets[i].ToString().ToLowerInvariant();
            return ids;
        }

        // SkyModel.SolarSystem index of a planet id (2.. in Planet order), -1 when unknown.
        private static int PlanetIndex(string id)
        {
            for (int i = 0; i < PlanetIds.Length; i++) if (PlanetIds[i] == id) return 2 + i;
            return -1;
        }

        private static (double? Jd, string Reason) Find(WaitKind kind, double from, Sky sky, bool almanacOwned, string planetId)
        {
            switch (kind)
            {
                case WaitKind.Dark: return Dark(from, sky);
                case WaitKind.Moonrise: return Onset(from, jd => sky.Up(jd, MoonIndex));
                case WaitKind.Moonset: return Onset(from, jd => !sky.Up(jd, MoonIndex));
                case WaitKind.PlanetRise:
                {
                    int i = PlanetIndex(planetId);
                    if (i < 0) throw new ArgumentException("Unknown planet: " + planetId, nameof(planetId));
                    return Onset(from, jd => sky.Up(jd, i));
                }
                case WaitKind.Dawn: return Onset(from, jd => sky.SunAlt(jd) > DawnSunAltDeg);
                case WaitKind.Daytime: return Onset(from, jd => sky.Up(jd, SunIndex));
                case WaitKind.NextEvent: return NextEvent(from, sky.Loc, almanacOwned);
                default: throw new ArgumentOutOfRangeException(nameof(kind));
            }
        }

        /// <summary>
        /// Dark: the Sun going below −18°. Where it never gets that low within 48 h (summer far north), the darkest
        /// moment of the coming night instead (the Sun's lowest point, when below the horizon).
        /// </summary>
        private static (double?, string) Dark(double from, Sky sky)
        {
            var r = Onset(from, jd => sky.SunAlt(jd) < DarkSunAltDeg);
            if (r.Item1.HasValue) return r;

            // the first minimum of the Sun's altitude after now
            int n = (int)Math.Ceiling(HorizonDays / ScanDays);
            double prev = sky.SunAlt(from), cur = sky.SunAlt(from + ScanDays);
            for (int i = 2; i <= n; i++)
            {
                double next = sky.SunAlt(from + i * ScanDays);
                if (cur <= prev && cur <= next)
                {
                    double t = Lowest(from + (i - 2) * ScanDays, from + i * ScanDays, sky);
                    if (t > from && sky.SunAlt(t) < 0.0) return (t, null);
                    return (null, NotSoonText);
                }
                prev = cur; cur = next;
            }
            return (null, NotSoonText);
        }

        // Golden-section search for the Sun's lowest point in [a, b].
        private static double Lowest(double a, double b, Sky sky)
        {
            const double g = 0.6180339887498949;
            double c = b - g * (b - a), d = a + g * (b - a);
            double fc = sky.SunAlt(c), fd = sky.SunAlt(d);
            while (b - a > 5.0 / 86400.0)
            {
                if (fc < fd) { b = d; d = c; fd = fc; c = b - g * (b - a); fc = sky.SunAlt(c); }
                else { a = c; c = d; fc = fd; d = a + g * (b - a); fd = sky.SunAlt(d); }
            }
            return 0.5 * (a + b);
        }

        private static (double?, string) NextEvent(double from, Location loc, bool almanacOwned)
        {
            if (!almanacOwned) return (null, NeedsAlmanacText);
            // eclipses and showers only: the other sources (meetings, Algol, passes) are not even asked
            foreach (var e in Almanac.Upcoming(from, loc, EventHorizonDays, s => s == MeteorShowers.AlmanacSource))
            {
                if (e.Kind != AlmanacKind.Eclipse && e.Kind != AlmanacKind.Shower) continue;
                double go = e.LogJdUt - EventLeadDays;
                if (go > from) return (go, null);
            }
            return (null, NoEventText);
        }

        /// <summary>
        /// The first moment after from (within 48 h) at which state turns from false to true, to ~5 s (the moment
        /// returned is on the true side). A spell already under way at from is skipped: its end, then the next start.
        /// </summary>
        private static (double?, string) Onset(double from, Func<double, bool> state)
        {
            int n = (int)Math.Ceiling(HorizonDays / ScanDays);
            double a = from;
            bool sa = state(from);
            for (int i = 1; i <= n; i++)
            {
                double b = from + i * ScanDays;
                bool sb = state(b);
                if (!sa && sb)
                {
                    while (b - a > 5.0 / 86400.0)
                    {
                        double m = 0.5 * (a + b);
                        if (state(m)) b = m; else a = m;
                    }
                    return (b, null);
                }
                a = b; sa = sb;
            }
            return (null, NotSoonText);
        }

        /// <summary>Sun, Moon and planets at a location, each moment computed once (shared by the entries of a call).</summary>
        private sealed class Sky
        {
            public readonly Location Loc;
            private readonly Dictionary<double, List<SkyBody>> _at = new Dictionary<double, List<SkyBody>>();

            public Sky(Location loc) { Loc = loc ?? throw new ArgumentNullException(nameof(loc)); }

            // Without the eclipse light (only the Moon's brightness depends on it; not needed here).
            private List<SkyBody> At(double jd)
            {
                if (!_at.TryGetValue(jd, out var b)) _at[jd] = b = SkyModel.SolarSystem(jd, Loc, 1.0);
                return b;
            }

            /// <summary>Above the horizon and the roofline (Almanac.Visible's rule).</summary>
            public bool Up(double jd, int index)
            {
                var h = At(jd)[index].Horizontal;
                return h.AltDeg > 0.0 && h.AltDeg > Loc.MaskAltAt(h.AzDeg);
            }

            public double SunAlt(double jd) => At(jd)[SunIndex].Horizontal.AltDeg;
        }
    }
}
