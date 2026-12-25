using System;
using System.Collections.Generic;
using System.Globalization;
using StarDiscovery.Core;

namespace StarDiscovery.Game.UI
{
    /// <summary>The words of the game UI, kept pure so EditMode tests can check them.</summary>
    public static class UiText
    {
        public const string NoName = "No name";
        public const string TomorrowNight = "Try again tomorrow night.";
        public const string Minus = "−"; // true minus sign, as in the brief

        /// <summary>The verdict line. Wrong and partial reports cost nothing, so no money is mentioned.</summary>
        public static string Verdict(ReportResult r)
        {
            switch (r.Verdict)
            {
                case Core.Verdict.Wrong: return r.TriesLeft == 0 ? TomorrowNight : "Not quite. Try again.";
                case Core.Verdict.Partial: return r.TriesLeft == 0 ? TomorrowNight : "Right kind, wrong name. Try again.";
                case Core.Verdict.NoTriesLeft: return TomorrowNight;
                case Core.Verdict.NotEnoughEvidence: return "Not enough evidence yet.";
                case Core.Verdict.AlreadyKnown: return "Already known.";
                case Core.Verdict.Logged: return "A star. Logged.";
                default: return null; // NewWord and Correct get the congrats card
            }
        }

        public static bool ShowsCard(ReportResult r) => r.Verdict == Core.Verdict.NewWord || r.Verdict == Core.Verdict.Correct;

        /// <summary>A sky event in the logbook: "Total lunar eclipse  31 Dec 2028  19:30" (local time where it was seen).</summary>
        public static string EventLine(EventSighting ev, ContentDb c, Location fallback)
        {
            var loc = TimeLocation(ev.LocationId, c, fallback);
            return loc != null ? ev.Title + "  " + DateStamp(loc.JdUtToLocal(ev.JdUt)) : ev.Title;
        }

        /// <summary>
        /// The location whose clock shows a time seen at locationId: the career location, or for Live sky the PC's clock
        /// (LiveSkyController.ClockLocation, as the HUD); fallback when unknown.
        /// </summary>
        public static Location TimeLocation(string locationId, ContentDb c, Location fallback)
        {
            var loc = c?.Location(locationId);
            if (loc != null) return loc;
            if (locationId == Core.LiveSky.LocationId)
            {
                var live = GameRoot.Instance != null ? GameRoot.Instance.Live : null;
                if (live != null) return live.ClockLocation();
                return new Location { Id = locationId, UtcOffsetHours = System.TimeZoneInfo.Local.GetUtcOffset(System.DateTime.UtcNow).TotalHours };
            }
            return fallback;
        }

        /// <summary>The encyclopedia article behind a card, or null.</summary>
        public static string ArticleFor(ReportResult r, ContentDb c)
        {
            if (r.Verdict == Core.Verdict.NewWord && r.NewWord != null) return c.Kind(r.NewWord)?.ArticleId;
            if (r.DiscoveredId != null) return c.Curated(r.DiscoveredId)?.ArticleId;
            return null;
        }

        /// <summary>
        /// Word choices: the words the player knows (sorted), then "Unknown". Never anything else, and never an event
        /// word (Eclipse): those name something seen, not an object to report.
        /// </summary>
        public static List<string> Words(PlayerProgress p)
        {
            var l = new List<string>();
            foreach (var w in p.KnownWords) if (!EventWords.IsEvent(w)) l.Add(w);
            l.Sort(StringComparer.OrdinalIgnoreCase);
            l.Add(Report.Unknown);
            return l;
        }

        /// <summary>Name choices: the names the player knows (sorted), then "No name". Never a name they have not learned.</summary>
        public static List<string> Names(PlayerProgress p)
        {
            var l = new List<string>(p.KnownNames);
            l.Sort(StringComparer.OrdinalIgnoreCase);
            l.Add(NoName);
            return l;
        }

        public static bool NamesVisible(string word) => word != Report.Unknown;

        public static Report BuildReport(int entry, string word, string nameChoice)
        {
            bool unknown = word == Report.Unknown;
            return new Report
            {
                EntryNumber = entry,
                Word = word,
                Name = unknown || string.IsNullOrEmpty(nameChoice) || nameChoice == NoName ? null : nameChoice,
            };
        }

        /// <summary>"Object #3", or "Object #3 - Moon" once that body is discovered. Never the true name before.</summary>
        public static string EntryTitle(LogEntry e, PlayerProgress p, ContentDb c)
        {
            string t = "Object #" + e.Number;
            if (e.BodyId != null && p.Discovered.Contains(e.BodyId))
            {
                var cur = c.Curated(e.BodyId);
                if (cur != null) t += " — " + cur.Name;
            }
            return t;
        }

        /// <summary>
        /// The name the player knows for a body id, or null: a curated object's name (or the Sun, Moon or a planet's own
        /// name) once it is in KnownNames or the body is discovered. Saved spots are named with this, so a spot never
        /// gives away a name not yet learned.
        /// </summary>
        public static string KnownBodyName(string bodyId, PlayerProgress p, ContentDb c) => BodyNames.Known(bodyId, p, c);

        // ---- Wait until... (Plan 4 Task 2) ----

        public const string WaitTitle = "Wait until…";

        /// <summary>
        /// A "Wait until..." line: "Dark", "Moonrise", "Moonset", "Saturn rises" (a planet whose name is known; else "A
        /// planet rises" once the word Planet is known, else "Bright star rises"), "Dawn", "Next event", "Daytime".
        /// </summary>
        public static string WaitLabel(WaitEntry e, PlayerProgress p, ContentDb c)
        {
            switch (e.Kind)
            {
                case WaitKind.Dark: return "Dark";
                case WaitKind.Moonrise: return "Moonrise";
                case WaitKind.Moonset: return "Moonset";
                case WaitKind.Dawn: return "Dawn";
                case WaitKind.NextEvent: return "Next event";
                case WaitKind.Daytime: return "Daytime";
                case WaitKind.PlanetRise:
                {
                    var n = KnownBodyName(e.PlanetId, p, c);
                    if (n != null) return n + " rises";
                    return p != null && p.KnownWords.Contains("Planet") ? "A planet rises" : "Bright star rises";
                }
                default: return e.Kind.ToString();
            }
        }

        /// <summary>When a "Wait until..." line happens, local time: "Tue 06:12".</summary>
        public static string WaitWhen(double jdUt, Location loc) =>
            loc != null ? loc.JdUtToLocal(jdUt).ToString("ddd HH:mm", CultureInfo.InvariantCulture) : "";

        /// <summary>"Tue 15 Dec 21:00".</summary>
        public static string LocalStamp(DateTime local) => local.ToString("ddd d MMM HH:mm", CultureInfo.InvariantCulture);

        /// <summary>
        /// The HUD's date and time: "15 Dec 2026  21:00". Rounded to the second first, so 21:00 + 4 x 1 h (00:59:59.9999
        /// after the Julian-day sums) reads 01:00.
        /// </summary>
        public static string DateStamp(DateTime local) =>
            ToSecond(local).ToString("d MMM yyyy  HH:mm", CultureInfo.InvariantCulture);

        /// <summary>"19:42" (rounded to the second first, as DateStamp).</summary>
        public static string ClockTime(DateTime local) => ToSecond(local).ToString("HH:mm", CultureInfo.InvariantCulture);

        /// <summary>"7 Sep" (rounded to the second first, as DateStamp).</summary>
        public static string DayMonth(DateTime local) => ToSecond(local).ToString("d MMM", CultureInfo.InvariantCulture);

        /// <summary>"7 Sep, 19:42" (rounded to the second first, as DateStamp).</summary>
        public static string DayMonthClock(DateTime local) => ToSecond(local).ToString("d MMM, HH:mm", CultureInfo.InvariantCulture);

        private static DateTime ToSecond(DateTime local)
        {
            long t = (local.Ticks + TimeSpan.TicksPerSecond / 2) / TimeSpan.TicksPerSecond * TimeSpan.TicksPerSecond;
            return new DateTime(t, local.Kind);
        }

        public static string Gear(Observation o, ContentDb c)
        {
            if (o.TelescopeId == null) return "Naked eye";
            string mag = o.Magnification.ToString("0.#", CultureInfo.InvariantCulture) + "x";
            string g;
            if (o.EyepieceId == "finder") g = "Finder " + mag;
            else
            {
                var ep = o.EyepieceId != null ? c.Eyepiece(o.EyepieceId) : null;
                g = (ep != null ? ep.Name : "Eyepiece") + " " + mag;
            }
            return o.SolarFilter ? g + ", filter" : g;
        }

        public const string Eye = "Eye";
        public const string Finder = "Finder";

        /// <summary>The gear in a word or two: "Eye", "Finder", or the telescope's aperture ("80 mm").</summary>
        public static string GearShort(Observation o, ContentDb c)
        {
            if (o.TelescopeId == null) return Eye;
            if (o.EyepieceId == "finder") return Finder;
            var scope = c?.Telescope(o.TelescopeId);
            return scope != null ? Aperture(scope.ApertureMm) : "Telescope";
        }

        /// <summary>
        /// The biggest telescope an entry was seen through ("80 mm"); "Finder" when only through a finder, "Eye" when
        /// never through a telescope.
        /// </summary>
        public static string BestGear(LogEntry e, ContentDb c)
        {
            double best = 0;
            bool finder = false;
            foreach (var o in e.Observations)
            {
                if (o == null || o.TelescopeId == null) continue;
                if (o.EyepieceId == "finder") { finder = true; continue; }
                var scope = c?.Telescope(o.TelescopeId);
                if (scope != null && scope.ApertureMm > best) best = scope.ApertureMm;
            }
            return best > 0 ? Aperture(best) : finder ? Finder : Eye;
        }

        private static string Aperture(double mm) => mm.ToString("0", CultureInfo.InvariantCulture) + " mm";

        /// <summary>"Brightness 3.4": the magnitude the sky had when it was logged; null when none was kept.</summary>
        public static string Brightness(Observation o) =>
            o == null || !o.Magnitude.HasValue ? null : "Brightness " + ResearchText.Mag(o.Magnitude.Value);

        public static string Colour(ColorClue? v) => Label(JudgePanel.Colours, v);
        public static string Twinkle(TwinkleClue? v) => Label(JudgePanel.Twinkles, v);
        public static string Shape(ShapeSeen? v) =>
            v == ShapeSeen.Dot ? "Dot" : v == ShapeSeen.Ball ? "Ball" : JudgePanel.None;

        /// <summary>The judged clues of one look, as the logbook shows them.</summary>
        public static string ClueLine(Observation o) =>
            "Colour " + Colour(o.JudgedColor) + "   Twinkle " + Twinkle(o.JudgedTwinkle) + "   Shape " + Shape(o.JudgedShape);

        private static string Label<T>((string Label, T? Value)[] options, T? v) where T : struct
        {
            foreach (var o in options) if (Nullable.Equals(o.Value, v)) return o.Label;
            return JudgePanel.None;
        }

        public static string Moved(LogEntry e)
        {
            switch (Logbook.Moved(e))
            {
                case MovedClue.Yes: return "Yes";
                case MovedClue.No: return "No";
                default: return "Unknown";
            }
        }

        /// <summary>
        /// The chart line of a logbook entry: the marked spot (the click that matched, J2000 like the planet tables),
        /// "Nothing catalogued" when the chart has nothing there, or "Not checked".
        /// </summary>
        public static string Chart(LogEntry e)
        {
            if (e.ChartNothingCatalogued && !e.ChartPosition.HasValue) return "Nothing catalogued";
            if (!e.ChartPosition.HasValue) return "Not checked";
            string pos = ResearchText.Position(e.ChartPosition.Value);
            return e.ChartNothingCatalogued ? pos + " (no star)" : pos;
        }
    }
}
