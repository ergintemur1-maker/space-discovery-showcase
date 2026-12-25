using System;
using System.Collections.Generic;
using System.Globalization;

namespace StarDiscovery.Core
{
    /// <summary>What a Tonight line is about, rarest first (the order the card keeps when there are too many).</summary>
    public enum TonightKind { Eclipse, Algol, Meeting, Pass, Shower, Moon, Planet }

    /// <summary>How a body's line says when: at its best moment, all night, until it sets, from when it rises.</summary>
    public enum TonightWhen { At, AllNight, Until, From }

    /// <summary>One line of Tonight's card: what, when, where, and the bonus for logging it.</summary>
    public sealed class TonightItem
    {
        /// <summary>The body id ("moon", "planet:saturn"), "meet:&lt;a&gt;:&lt;b&gt;", "pass:&lt;logId&gt;", "shower:&lt;id&gt;", "algol", "eclipse".</summary>
        public string Id { get; set; }
        public TonightKind Kind { get; set; }
        /// <summary>The bodies it is about (one, or a meeting's two: the Moon first, else the brighter); empty for passes and showers.</summary>
        public string[] BodyIds { get; set; } = new string[0];
        /// <summary>The line's time: best (bodies, showers), closest (meetings), pass start, faintest (Algol), eclipse start.</summary>
        public double JdUt { get; set; }
        /// <summary>Where the bonus counts (bodies: the stretch they are up; showers: the dark part).</summary>
        public double StartJdUt { get; set; }
        public double EndJdUt { get; set; }
        /// <summary>
        /// Where to look at the row's time, degrees (Moon / planet "from" rows: at StartJdUt; other rows at JdUt; passes:
        /// where it starts); NaN = unknown.
        /// </summary>
        public double AzDeg { get; set; } = double.NaN;
        /// <summary>Passes: where it fades, degrees; NaN otherwise.</summary>
        public double EndAzDeg { get; set; } = double.NaN;
        /// <summary>Meetings: the meeting distance for the pair (SkyEvents), degrees; NaN otherwise.</summary>
        public double LimitDeg { get; set; } = double.NaN;
        /// <summary>Showers: meteors an hour seen here at JdUt.</summary>
        public double RatePerHour { get; set; }
        /// <summary>The Moon: its lit fraction at JdUt; NaN otherwise.</summary>
        public double Illum { get; set; } = double.NaN;
        /// <summary>Magnitude of the first body at JdUt (passes: at the peak); NaN for showers and eclipses.</summary>
        public double Magnitude { get; set; } = double.NaN;
        /// <summary>Moon and planets: how the line says when.</summary>
        public TonightWhen When { get; set; }
        public string ShowerId { get; set; }
        public string SatelliteLogId { get; set; }
        /// <summary>"Total lunar eclipse" (Almanac.Title).</summary>
        public string EclipseTitle { get; set; }
        /// <summary>The bonus before ModeRules.Scale; 0 for eclipses (they keep their own reward).</summary>
        public int Bonus { get; set; }
    }

    /// <summary>
    /// Tonight's card: up to MaxItems things really visible from here tonight (one NightScan with the best telescope
    /// owned), sorted by time; shown once per night key per location after dusk; each listed thing logged that night
    /// pays its bonus once per tonight:&lt;location&gt;:&lt;night&gt;:&lt;item&gt; (ModeRules.Pay; none in Live sky).
    /// </summary>
    public static class Tonight
    {
        public const int MaxItems = 5;
        /// <summary>The card comes once the Sun is below this, degrees.</summary>
        public const double DuskSunAltDeg = -12.0;
        /// <summary>A shower is listed at this many meteors an hour or more.</summary>
        public const double MinShowerRate = 3.0;
        /// <summary>A shower is listed at this share of its peak activity or more.</summary>
        public const double MinShowerActivity = 0.5;

        public const int PlanetBonus = 10, MoonBonus = 10, MeetingBonus = 20, PassBonus = 15, ShowerBonus = 10, AlgolBonus = 25;

        /// <summary>A station counts this long before and after its listed pass.</summary>
        public const double PassGraceDays = 1.0 / 1440.0;

        public const string AlgolItemId = "algol", EclipseItemId = "eclipse";

        /// <summary>The largest aperture of the telescopes owned, mm; 0 when none.</summary>
        public static double BestApertureMm(PlayerProgress p, ContentDb c)
        {
            double best = 0;
            if (p?.Owned == null || c == null) return best;
            foreach (var id in p.Owned)
            {
                var t = c.Telescope(id);
                if (t != null && t.ApertureMm > best) best = t.ApertureMm;
            }
            return best;
        }

        /// <summary>
        /// The night of nowJdUt at loc: the Moon and planets up, close meetings, Algol's dip, the brightest pass of each
        /// station starting in the night (local noon to noon, from passes), showers at half their peak or more and
        /// MinShowerRate an hour, and an eclipse starting in the night; a pass or eclipse over before dusk (the dark
        /// part's start, when the card comes) is left out. A body in a listed meeting is not listed alone; Hard lists no Moon,
        /// planet or meeting. The top MaxItems by kind (rarest first) then magnitude, sorted by time. A night with no
        /// dark part lists nothing.
        /// </summary>
        public static List<TonightItem> Build(double nowJdUt, Location loc, PlayerProgress p, ContentDb c,
            IReadOnlyList<NamedStar> stars, IReadOnlyList<StationPass> passes)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));
            int night = MeteorShowers.NightKey(nowJdUt, loc);
            var scan = NightScan.For(night, loc, stars, BestApertureMm(p, c));
            var result = new List<TonightItem>();
            if (scan.Count == 0) return result;

            double n0 = MeteorShowers.NightStartJdUt(night, loc), n1 = n0 + 1.0;
            bool hard = p != null && p.Mode == GameMode.Hard;
            var all = new List<TonightItem>();

            // the eclipse starting tonight and not over by dusk (the earliest, if ever two)
            foreach (var e in Almanac.EclipseEntries(n0, loc, 1))
            {
                if (e.JdUt < n0 || e.JdUt >= n1 || e.EndJdUt < scan.DarkStart) continue;
                all.Add(new TonightItem
                {
                    Id = EclipseItemId, Kind = TonightKind.Eclipse, BodyIds = e.BodyIds ?? new string[0],
                    JdUt = e.JdUt, StartJdUt = e.JdUt, EndJdUt = e.EndJdUt, AzDeg = e.AzDeg, EclipseTitle = e.Title,
                });
                break;
            }

            var dip = SkyEvents.AlgolDip(scan);
            if (dip != null)
                all.Add(new TonightItem
                {
                    Id = AlgolItemId, Kind = TonightKind.Algol, BodyIds = dip.BodyIds,
                    JdUt = dip.BestJdUt, StartJdUt = dip.StartJdUt, EndJdUt = dip.EndJdUt,
                    AzDeg = dip.AzDeg, Magnitude = dip.Magnitude, Bonus = AlgolBonus,
                });

            if (!hard)
                foreach (var w in SkyEvents.Meetings(scan))
                    all.Add(new TonightItem
                    {
                        Id = "meet:" + w.BodyIds[0] + ":" + w.BodyIds[1], Kind = TonightKind.Meeting, BodyIds = w.BodyIds,
                        JdUt = w.BestJdUt, StartJdUt = w.StartJdUt, EndJdUt = w.EndJdUt,
                        AzDeg = w.AzDeg, LimitDeg = MeetLimit(w.BodyIds[0], w.BodyIds[1]), Magnitude = w.Magnitude, Bonus = MeetingBonus,
                    });

            // the brightest pass of each station starting in the night and not over by dusk (the first on a tie)
            var brightest = new Dictionary<string, StationPass>();
            var order = new List<string>();
            if (passes != null)
                foreach (var x in passes)
                {
                    if (x.LogId == null || x.StartJdUt < n0 || x.StartJdUt >= n1 || x.EndJdUt < scan.DarkStart) continue;
                    if (!brightest.TryGetValue(x.LogId, out var had)) { brightest[x.LogId] = x; order.Add(x.LogId); }
                    else if (x.PeakMag < had.PeakMag) brightest[x.LogId] = x;
                }
            foreach (var id in order)
            {
                var x = brightest[id];
                all.Add(new TonightItem
                {
                    Id = "pass:" + x.LogId, Kind = TonightKind.Pass, SatelliteLogId = x.LogId,
                    JdUt = x.StartJdUt, StartJdUt = x.StartJdUt, EndJdUt = x.EndJdUt,
                    AzDeg = x.StartAzDeg, EndAzDeg = x.EndAzDeg, Magnitude = x.PeakMag, Bonus = PassBonus,
                });
            }

            foreach (var s in MeteorShowers.All)
            {
                if (!MayBeActive(s, scan.DarkStart, scan.DarkEnd)) continue;
                var best = MeteorShowers.BestMoment(s, night, loc);
                if (MeteorShowers.Activity(s, best.JdUt) < MinShowerActivity || best.Rate < MinShowerRate) continue;
                all.Add(new TonightItem
                {
                    Id = "shower:" + s.Id, Kind = TonightKind.Shower, ShowerId = s.Id,
                    JdUt = best.JdUt, StartJdUt = scan.DarkStart, EndJdUt = scan.DarkEnd,
                    AzDeg = best.AzDeg, RatePerHour = best.Rate, Bonus = ShowerBonus,
                });
            }

            if (!hard)
                foreach (var w in SkyEvents.BodiesUp(scan))
                {
                    string id = w.BodyIds[0];
                    bool moon = id == "moon";
                    int i = SampleOf(scan, w.BestJdUt);
                    var when = w.UpAtStart && w.UpAtEnd ? TonightWhen.AllNight : w.UpAtStart ? TonightWhen.Until
                        : w.UpAtEnd ? TonightWhen.From : TonightWhen.At;
                    // where to look at the row's own time: a "from" row at its start, the others at the best moment
                    double az = when == TonightWhen.From ? AzOf(scan, SampleOf(scan, w.StartJdUt), id, w.AzDeg) : w.AzDeg;
                    all.Add(new TonightItem
                    {
                        Id = id, Kind = moon ? TonightKind.Moon : TonightKind.Planet, BodyIds = new[] { id },
                        JdUt = w.BestJdUt, StartJdUt = w.StartJdUt, EndJdUt = w.EndJdUt, AzDeg = az, Magnitude = w.Magnitude,
                        Illum = moon ? scan.Solar(i)[1].IlluminatedFraction : double.NaN,
                        When = when,
                        Bonus = moon ? MoonBonus : PlanetBonus,
                    });
                }

            // rarest first, then brightest (showers: the busiest); a body already in a kept meeting or eclipse (the Moon
            // on a lunar-eclipse night) is not kept alone
            var ranked = StableSort(all, (a, b) =>
            {
                int k = a.Kind.CompareTo(b.Kind);
                return k != 0 ? k : Rank(a).CompareTo(Rank(b));
            });
            var inMeeting = new HashSet<string>();
            foreach (var it in ranked)
            {
                if (result.Count >= MaxItems) break;
                if ((it.Kind == TonightKind.Moon || it.Kind == TonightKind.Planet) && inMeeting.Contains(it.Id)) continue;
                if (it.Kind == TonightKind.Meeting || it.Kind == TonightKind.Eclipse) foreach (var b in it.BodyIds) inMeeting.Add(b);
                result.Add(it);
            }
            return StableSort(result, (a, b) => a.JdUt.CompareTo(b.JdUt));
        }

        // ---------------- the card ----------------

        /// <summary>"&lt;location&gt;:&lt;night&gt;".</summary>
        public static string SeenKey(string locationId, int nightKey) => locationId + ":" + nightKey.ToString(CultureInfo.InvariantCulture);

        /// <summary>The card is due: the Sun is below DuskSunAltDeg and it was not yet shown this night at this place.</summary>
        public static bool ShouldShow(PlayerProgress p, double jdUt, Location loc)
        {
            if (p == null || loc == null) return false;
            if (MeteorShowers.SunAltDeg(jdUt, loc) >= DuskSunAltDeg) return false;
            return p.TonightSeen == null || !p.TonightSeen.Contains(SeenKey(loc.Id, MeteorShowers.NightKey(jdUt, loc)));
        }

        /// <summary>
        /// Marks the card shown this night at this place, and drops the keys of nights before the last one on the same
        /// clock (career places, or Live sky: the real clock), so the set stays small.
        /// </summary>
        public static void MarkShown(PlayerProgress p, double jdUt, Location loc)
        {
            if (p == null || loc == null) return;
            int night = MeteorShowers.NightKey(jdUt, loc);
            if (p.TonightSeen == null) p.TonightSeen = new HashSet<string>();
            bool live = loc.Id == LiveSky.LocationId;
            p.TonightSeen.RemoveWhere(k =>
            {
                int at = k?.LastIndexOf(':') ?? -1;
                if (at < 0 || !int.TryParse(k.Substring(at + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out int n)) return true;
                return (k.Substring(0, at) == LiveSky.LocationId) == live && n < night - 1;
            });
            p.TonightSeen.Add(SeenKey(loc.Id, night));
        }

        // ---------------- the bonus ----------------

        /// <summary>"tonight:&lt;location&gt;:&lt;night&gt;:&lt;item&gt;".</summary>
        public static string PaidKey(string locationId, int nightKey, string itemId) =>
            "tonight:" + locationId + ":" + nightKey.ToString(CultureInfo.InvariantCulture) + ":" + itemId;

        public static bool IsPaid(PlayerProgress p, string locationId, int nightKey, string itemId) =>
            p?.TonightPaid != null && p.TonightPaid.Contains(PaidKey(locationId, nightKey, itemId));

        /// <summary>
        /// A body logged at jdUt: its Moon / planet item; the meetings holding it with jdUt in their window; Algol within
        /// SkyEvents.AlgolWindowHours of its faintest. Only on the items' night; each item once. Returns the money paid
        /// (Live sky: 0, nothing stored).
        /// </summary>
        public static int OnBodyLogged(PlayerProgress p, IReadOnlyList<TonightItem> items, Location loc, string bodyId, double jdUt, bool liveSky)
        {
            if (bodyId == null) return 0;
            return PayMatching(p, items, loc, jdUt, liveSky, bodyId, it =>
            {
                switch (it.Kind)
                {
                    case TonightKind.Moon:
                    case TonightKind.Planet: return Holds(it, bodyId);
                    case TonightKind.Meeting: return Holds(it, bodyId) && jdUt >= it.StartJdUt && jdUt <= it.EndJdUt;
                    case TonightKind.Algol: return Holds(it, bodyId) && Math.Abs(jdUt - it.JdUt) <= SkyEvents.AlgolWindowHours / 24.0;
                    default: return false;
                }
            });
        }

        /// <summary>A station logged at jdUt: the Pass item of that log id, jdUt within its pass (PassGraceDays either side).</summary>
        public static int OnSatelliteLogged(PlayerProgress p, IReadOnlyList<TonightItem> items, Location loc, string logId, double jdUt, bool liveSky)
        {
            if (logId == null) return 0;
            return PayMatching(p, items, loc, jdUt, liveSky, logId, it =>
                it.Kind == TonightKind.Pass && it.SatelliteLogId == logId
                && jdUt >= it.StartJdUt - PassGraceDays && jdUt <= it.EndJdUt + PassGraceDays);
        }

        /// <summary>A meteor noted at jdUt: every Shower item of that night, once.</summary>
        public static int OnMeteorNoted(PlayerProgress p, IReadOnlyList<TonightItem> items, Location loc, double jdUt, bool liveSky) =>
            PayMatching(p, items, loc, jdUt, liveSky, null, it => it.Kind == TonightKind.Shower);

        private static int PayMatching(PlayerProgress p, IReadOnlyList<TonightItem> items, Location loc, double jdUt, bool liveSky,
            string bodyId, Func<TonightItem, bool> match)
        {
            if (liveSky || p == null || items == null || loc == null) return 0;
            int night = MeteorShowers.NightKey(jdUt, loc), paid = 0;
            foreach (var it in items)
            {
                if (it == null || it.Bonus <= 0 || MeteorShowers.NightKey(it.JdUt, loc) != night || !match(it)) continue;
                if (HiddenIn(p.Mode, it.Kind)) continue; // a list built in another mode
                if (p.TonightPaid == null) p.TonightPaid = new HashSet<string>();
                if (!p.TonightPaid.Add(PaidKey(loc.Id, night, it.Id))) continue;
                paid += ModeRules.Pay(p, it.Bonus, bodyId, MeetingHalf(p, it));
            }
            return paid;
        }

        /// <summary>
        /// What logging item it pays now (before Live sky's rule): ModeRules.Scale of its Bonus; the Moon, a planet or
        /// Algol by its body; a meeting half when either body is half-pay (Easy, or Easy-named); 0 for eclipses.
        /// </summary>
        public static int BonusFor(PlayerProgress p, TonightItem it)
        {
            if (p == null || it == null || it.Bonus <= 0) return 0;
            string body = it.Kind == TonightKind.Moon || it.Kind == TonightKind.Planet || it.Kind == TonightKind.Algol
                ? (it.BodyIds != null && it.BodyIds.Length > 0 ? it.BodyIds[0] : null) : null;
            return ModeRules.Scale(p, it.Bonus, body, MeetingHalf(p, it));
        }

        // A meeting pays half when any of its bodies is half-pay (ModeRules.HalfPay).
        private static bool MeetingHalf(PlayerProgress p, TonightItem it)
        {
            if (it.Kind != TonightKind.Meeting || it.BodyIds == null) return false;
            foreach (var b in it.BodyIds) if (ModeRules.HalfPay(p, b)) return true;
            return false;
        }

        // ---------------- helpers ----------------

        /// <summary>Hard lists no Moon, planet or meeting (and so pays none).</summary>
        public static bool HiddenIn(GameMode m, TonightKind k) =>
            m == GameMode.Hard && (k == TonightKind.Moon || k == TonightKind.Planet || k == TonightKind.Meeting);

        private static int SampleOf(NightScan s, double jd) =>
            Math.Max(0, Math.Min(s.Count - 1, (int)Math.Round((jd - s.DarkStart) / NightScan.StepDays)));

        // Azimuth of the Moon or a planet at sample i; fallback when the id is not among the scan's bodies.
        private static double AzOf(NightScan s, int i, string id, double fallback)
        {
            foreach (var b in s.Solar(i)) if (b.Id == id) return b.Horizontal.AzDeg;
            return fallback;
        }

        private static bool Holds(TonightItem it, string bodyId) => it.BodyIds != null && Array.IndexOf(it.BodyIds, bodyId) >= 0;

        private static double MeetLimit(string a, string b)
        {
            bool aPlanet = a.StartsWith("planet:", StringComparison.Ordinal), bPlanet = b.StartsWith("planet:", StringComparison.Ordinal);
            if (a == "moon" || b == "moon") return SkyEvents.MoonMeetDeg;
            return aPlanet && bPlanet ? SkyEvents.PlanetMeetDeg : SkyEvents.PlanetStarDeg;
        }

        // Within a kind: brighter first; showers busier first; no magnitude last.
        private static double Rank(TonightItem it)
        {
            if (it.Kind == TonightKind.Shower) return -it.RatePerHour;
            return double.IsNaN(it.Magnitude) ? double.MaxValue : it.Magnitude;
        }

        // Activity is one bump around the peak: it reaches MinShowerActivity in [a, b] only if it does at an end or the peak is inside.
        private static bool MayBeActive(MeteorShower s, double a, double b)
        {
            if (MeteorShowers.Activity(s, a) >= MinShowerActivity || MeteorShowers.Activity(s, b) >= MinShowerActivity) return true;
            double peak = MeteorShowers.PeakNear(s, 0.5 * (a + b));
            return peak >= a && peak <= b;
        }

        private static List<TonightItem> StableSort(List<TonightItem> list, Comparison<TonightItem> by)
        {
            var order = new List<(TonightItem it, int i)>(list.Count);
            for (int i = 0; i < list.Count; i++) order.Add((list[i], i));
            order.Sort((x, y) => { int c = by(x.it, y.it); return c != 0 ? c : x.i.CompareTo(y.i); });
            var sorted = new List<TonightItem>(order.Count);
            foreach (var o in order) sorted.Add(o.it);
            return sorted;
        }
    }
}
