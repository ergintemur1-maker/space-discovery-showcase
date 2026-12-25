using System;

namespace StarDiscovery.Core
{
    /// <summary>
    /// What the player did, as the guide hears it. Gate events move the step on (see GuideFlow.Next). Hint events
    /// (LogbookOpened, AimedAtPlanet, Daytime, FilterOn, ChartOpened) never move it: they only tell the UI which button
    /// to light, so the order the player does things in can never strand the guide.
    /// State events (AimedAt*, TelescopeOpened, InFocus) should be sent whenever the state holds, not only when it starts.
    /// ReportedX = a report of that entry that taught the word or named it (NewWord / Correct).
    /// </summary>
    public enum GuideEvent
    {
        AimedAtMoon, TelescopeOpened, InFocus, Logged, LogbookOpened, ReportedMoon, AimedAtPlanet, NextNight,
        LoggedPlanetAgain, ReportedPlanet, BoughtFilter, Daytime, FilterOn, AimedAtSun, ReportedSun, ChartOpened,
        NamedStar, SavedSpot,
    }

    /// <summary>What the line of a step depends on right now (filled by the UI).</summary>
    public sealed class GuideContext
    {
        /// <summary>Money to show in "You have N. Buy the solar filter."</summary>
        public int Money { get; set; }
        /// <summary>The step's target (Moon, planet, Sun, star) can be seen now (SkyQuery.IsVisible).</summary>
        public bool TargetUp { get; set; } = true;
        /// <summary>The star to name: Sirius, or the brightest named star up then.</summary>
        public string StarName { get; set; } = "Sirius";
        /// <summary>That star already has a logbook entry (it can be named on the chart).</summary>
        public bool StarLogged { get; set; }
        /// <summary>The target is above the horizon and the roofs but too faint to see (a daytime crescent Moon).</summary>
        public bool AboveRoofs { get; set; }
        /// <summary>The save is in Easy (the line names the star, no chart step; the filter step says what to report).</summary>
        public bool Easy { get; set; }
        /// <summary>The star to name was already reported (the Star word learned or the star discovered): Easy's "Report it" tip is spent.</summary>
        public bool StarDiscovered { get; set; }
    }

    /// <summary>
    /// The guided first nights (spec §1): one short goal at a time; the game waits until it is done. Pure: the UI feeds
    /// events (Next) and the save (CatchUp). Never stuck: a step the save shows as done is skipped, a report step with
    /// nothing to report goes back to its log step, a filter not yet affordable puts the chart steps first (then back
    /// to the filter and the Sun), and a target that is not up turns the line into the skip that brings it up. The
    /// guide never changes rewards or rules.
    /// </summary>
    public static class GuideFlow
    {
        public const int FindMoon = 0, OpenScope = 1, Focus = 2, LogMoon = 3, ReportMoon = 4;
        public const int LogPlanet = 5, NextNightStep = 6, LogPlanetAgain = 7, ReportPlanet = 8;
        public const int BuyFilter = 9, LookAtSun = 10, LogSun = 11, ReportSun = 12;
        public const int NameStar = 13, SaveSpot = 14;
        /// <summary>The guide is over; its line is the goodbye ("You're on your own now. Good skies.").</summary>
        public const int DoneStep = 15;

        /// <summary>Solar filter price (content.json "solar_filter"; a test keeps them equal).</summary>
        public const int FilterPrice = 120;
        public const string FilterItemId = "solar_filter";

        public const string FindMoonLine = "Look up. Find the Moon.";
        public const string OpenScopeLine = "Walk up to the telescope. Press T.";
        public const string FocusLine = "Scroll until it's sharp.";
        public const string LogLine = "Press L to write down what you see.";
        public const string ReportMoonLine = "Open your logbook (B). Report it.";
        public const string LogPlanetLine = "This bright star is different. Log it.";
        public const string NextNightLine = "Skip to the next night.";
        public const string LogPlanetAgainLine = "Find it again. Log it.";
        public const string ReportLine = "Report it.";
        public const string LookAtSunLine = "Skip to daytime. Filter on (G). Look at the Sun.";
        public const string SaveSpotLine = "Save this spot.";
        public const string DoneLine = "You're on your own now. Good skies.";
        public const string SkipToTonightLine = "Skip to tonight.";
        public const string MoonDownLine = "The Moon is down. Wait until moonrise.";
        /// <summary>The planet is not up but rises later tonight (Wait until glows, not Next night).</summary>
        public const string RisesLaterLine = "It rises later. Wait until it rises.";
        /// <summary>Live sky (no time skips): the target is not up now.</summary>
        public const string NotUpLine = "It's not up now. Try later.";
        /// <summary>Live sky: the next night comes by itself.</summary>
        public const string TomorrowLine = "Come back tomorrow night.";
        /// <summary>Live sky, the Sun up: the Sun line without the skip.</summary>
        public const string LiveSunLine = "Filter on (G). Look at the Sun.";
        /// <summary>Live sky, the Sun down.</summary>
        public const string ByDayLine = "Come back by day.";

        public static string BuyFilterLine(int money) => "You have " + MoneyText.Format(money) + ". Buy the solar filter.";
        public static string NameStarLine(string star) => "Open the star chart. Name " + star + ".";
        public static string LogStarLine(string star) => "Find " + star + ". Log it.";

        /// <summary>Easy, short of the filter price: what to report for more money (star null: any new find).</summary>
        public static string EarnMoreLine(int money, string star) =>
            "You have " + MoneyText.Format(money) + ". Report " + (star ?? "a new find") + " for more.";

        /// <summary>The line for step (null outside 0..DoneStep).</summary>
        public static string Line(int step, GuideContext context = null)
        {
            var c = context ?? new GuideContext();
            string star = string.IsNullOrEmpty(c.StarName) ? "Sirius" : c.StarName;
            switch (step)
            {
                case FindMoon: return c.TargetUp ? FindMoonLine : c.AboveRoofs ? SkipToTonightLine : MoonDownLine;
                case OpenScope: return OpenScopeLine;
                case Focus: return FocusLine;
                case LogMoon: return c.TargetUp ? LogLine : c.AboveRoofs ? SkipToTonightLine : MoonDownLine;
                case ReportMoon: return ReportMoonLine;
                case LogPlanet: return c.TargetUp ? LogPlanetLine : SkipToTonightLine;
                case NextNightStep: return NextNightLine;
                case LogPlanetAgain: return c.TargetUp ? LogPlanetAgainLine : SkipToTonightLine;
                case ReportPlanet: return ReportLine;
                case BuyFilter:
                    return c.Easy && c.Money < FilterPrice
                        ? EarnMoreLine(c.Money, c.StarLogged && !c.StarDiscovered ? star : null)
                        : BuyFilterLine(c.Money);
                case LookAtSun: return LookAtSunLine;
                case LogSun: return c.TargetUp ? LogLine : LookAtSunLine;
                case ReportSun: return ReportLine;
                case NameStar:
                    if (c.Easy) return c.TargetUp ? LogStarLine(star) : SkipToTonightLine; // the line names it: no chart step
                    return c.StarLogged ? NameStarLine(star) : c.TargetUp ? LogStarLine(star) : SkipToTonightLine;
                case SaveSpot: return SaveSpotLine;
                case DoneStep: return DoneLine;
                default: return null;
            }
        }

        /// <summary>
        /// The line in Live sky, where time cannot be skipped: a line that asks for a skip becomes a neutral one ("It's
        /// not up now. Try later.", "Come back tomorrow night.", the Sun line without its skip). Others are unchanged.
        /// The Sun's line with the Sun not up: "Come back by day." at night, "not up now" when it is above the horizon
        /// but behind the roofs (sunAboveHorizon).
        /// </summary>
        public static string ForLive(string line, bool targetUp, bool sunAboveHorizon = false)
        {
            switch (line)
            {
                case SkipToTonightLine: case MoonDownLine: case RisesLaterLine: return NotUpLine;
                case NextNightLine: return TomorrowLine;
                case LookAtSunLine: return targetUp ? LiveSunLine : sunAboveHorizon ? NotUpLine : ByDayLine;
                default: return line;
            }
        }

        /// <summary>The step after event e: the next step when e is what this step waits for, else the same step.</summary>
        public static int Next(int step, GuideEvent e)
        {
            if (step < 0) step = FindMoon;
            if (step >= DoneStep) return DoneStep;
            return Gate(step, e) ? step + 1 : step;
        }

        private static bool Gate(int step, GuideEvent e)
        {
            switch (step)
            {
                case FindMoon: return e == GuideEvent.AimedAtMoon;
                case OpenScope: return e == GuideEvent.TelescopeOpened;
                case Focus: return e == GuideEvent.InFocus;
                case LogMoon: return e == GuideEvent.Logged;
                case ReportMoon: return e == GuideEvent.ReportedMoon;
                case LogPlanet: return e == GuideEvent.Logged || e == GuideEvent.LoggedPlanetAgain;
                case NextNightStep: return e == GuideEvent.NextNight;
                case LogPlanetAgain: return e == GuideEvent.LoggedPlanetAgain;
                case ReportPlanet: return e == GuideEvent.ReportedPlanet;
                case BuyFilter: return e == GuideEvent.BoughtFilter;
                case LookAtSun: return e == GuideEvent.AimedAtSun;
                case LogSun: return e == GuideEvent.Logged;
                case ReportSun: return e == GuideEvent.ReportedSun;
                case NameStar: return e == GuideEvent.NamedStar;
                case SaveSpot: return e == GuideEvent.SavedSpot;
                default: return false;
            }
        }

        /// <summary>
        /// Moves step to match the save. Forward over steps already done (a new player who did things early skips them;
        /// in a replay only over things that cannot be done twice: a report whose word is known, the bought filter).
        /// Back from a step that has nothing to work on (report the Moon with no Moon logged → log it). A filter the
        /// player cannot afford yet sends them to the star chart and the saved spot first; the guide then comes back to
        /// the filter and the Sun (DoneStep is reached only with the Sun done) and, if still short, shows the buy line
        /// and waits. Old saves: CatchUp(0, p) lands on the first step not yet done.
        /// </summary>
        public static int CatchUp(int step, PlayerProgress p)
        {
            if (step > DoneStep) step = DoneStep;
            if (p == null) return step;
            if (step < 0) step = FindMoon;
            var f = Facts.Read(p);
            Remember(p, f);
            bool replay = p.GuideReplay;
            for (int guard = 0; guard < 64; guard++)
            {
                int s = replay ? ReplayRules(step, f) : Rules(step, f);
                s = BackRules(s, f);
                if (s == step) break;
                step = s;
            }
            return step;
        }

        private static int Rules(int s, in Facts f)
        {
            if (s <= ReportMoon && f.MoonKnown) return LogPlanet;
            if (s <= LogMoon && f.MoonLogged) return ReportMoon;
            if (s == Focus && f.AnyInFocus) return LogMoon;
            if (s >= LogPlanet && s <= ReportPlanet && f.PlanetKnown) return BuyFilter;
            if (f.Easy && s >= LogPlanet && s <= LogPlanetAgain && f.PlanetLogged) return ReportPlanet; // Easy: no second night
            if (s >= LogPlanet && s <= LogPlanetAgain && f.PlanetMoved) return ReportPlanet;
            if (s >= LogPlanet && s <= NextNightStep && f.PlanetNightPassed) return LogPlanetAgain;
            if (s == LogPlanet && f.PlanetLogged) return NextNightStep;
            if (s >= BuyFilter && s <= ReportSun && f.SunDone) return NameStar;
            if (s == BuyFilter && f.FilterOwned) return LookAtSun;
            if (s == BuyFilter && f.FilterUnaffordable && !f.ChartDone) return NameStar; // the chart first, then back here
            if (s >= LookAtSun && s <= LogSun && f.SunLogged) return ReportSun;
            if (s == NameStar && f.StarNamed) return SaveSpot;
            if (s == SaveSpot && f.SpotSaved) return DoneStep;
            if (s == DoneStep && !f.SunDone) return BuyFilter; // the Sun was put off for money
            return s;
        }

        // Replay: the player watches every step again; only what cannot be done twice is skipped (a report whose word
        // is known, the bought filter, a star already named, a full spot list).
        private static int ReplayRules(int s, in Facts f)
        {
            if (s == ReportMoon && f.MoonKnown) return LogPlanet;
            if (f.Easy && (s == NextNightStep || s == LogPlanetAgain) && f.PlanetLogged) return ReportPlanet;
            if (s == ReportPlanet && f.PlanetKnown) return BuyFilter;
            if (s == BuyFilter && f.FilterOwned) return LookAtSun;
            if (s == BuyFilter && f.FilterUnaffordable && !f.ChartDone) return NameStar;
            if (s == ReportSun && f.SunDone) return NameStar;
            if (s == NameStar && f.StarNamed) return SaveSpot;
            if (s == SaveSpot && f.SpotsFull) return DoneStep;
            if (s == DoneStep && !f.SunDone) return BuyFilter;
            return s;
        }

        // A report (or "log it again") step with nothing to work on goes back to the step that makes it.
        private static int BackRules(int s, in Facts f)
        {
            if (s == ReportMoon && !f.MoonLogged && !f.MoonKnown) return LogMoon;
            if ((s == NextNightStep || s == LogPlanetAgain) && !f.PlanetLogged && !f.PlanetKnown) return LogPlanet;
            if (s == ReportPlanet && f.Easy && !f.PlanetLogged && !f.PlanetKnown) return LogPlanet;
            if (s == ReportPlanet && !f.Easy && !f.PlanetMoved && !f.PlanetKnown) return f.PlanetLogged ? NextNightStep : LogPlanet;
            if (s == ReportSun && !f.SunLogged && !f.SunDone) return LogSun;
            return s;
        }

        // Steps once done stay done after a delete (rewards already earned stay): the save keeps their facts.
        private static void Remember(PlayerProgress p, in Facts f)
        {
            if (!f.SunDone && !f.StarNamed) return;
            if (p.GuideFacts == null) p.GuideFacts = new System.Collections.Generic.HashSet<string>();
            if (f.SunDone) p.GuideFacts.Add(SunFact);
            if (f.StarNamed) p.GuideFacts.Add(StarFact);
        }

        /// <summary>GuideFacts keys: the Sun done, a star named.</summary>
        public const string SunFact = "sun", StarFact = "star";

        /// <summary>Feeds e to the save's guide (Next, then CatchUp); finishing sets GuideDone. True when the step changed.</summary>
        public static bool Advance(PlayerProgress p, GuideEvent e)
        {
            if (p == null || p.GuideDone) return false;
            return Set(p, CatchUp(Next(p.GuideStep, e), p));
        }

        /// <summary>CatchUp on the save alone (load, after a report or purchase). True when the step changed.</summary>
        public static bool Refresh(PlayerProgress p)
        {
            if (p == null || p.GuideDone) return false;
            return Set(p, CatchUp(p.GuideStep, p));
        }

        /// <summary>"Skip guide": the guide ends now.</summary>
        public static void Skip(PlayerProgress p)
        {
            if (p == null) return;
            p.GuideStep = DoneStep;
            p.GuideDone = true;
            p.GuideReplay = false;
        }

        /// <summary>"Replay guide": back to the first step; only what cannot be done twice is skipped.</summary>
        public static void Replay(PlayerProgress p)
        {
            if (p == null) return;
            p.GuideStep = FindMoon;
            p.GuideDone = false;
            p.GuideReplay = true;
        }

        private static bool Set(PlayerProgress p, int step)
        {
            bool changed = step != p.GuideStep;
            p.GuideStep = step;
            if (step >= DoneStep) { p.GuideDone = true; p.GuideReplay = false; }
            return changed;
        }

        /// <summary>The planet to find again on the next night: the planet entry logged most recently (null when none).</summary>
        public static string PlanetToFind(PlayerProgress p)
        {
            string best = null; double bestJd = double.NegativeInfinity;
            if (p?.Logbook?.Entries == null) return null;
            foreach (var e in p.Logbook.Entries)
            {
                if (!IsPlanet(e.BodyId) || e.Observations == null) continue;
                foreach (var o in e.Observations)
                    if (o.JdUt > bestJd) { bestJd = o.JdUt; best = e.BodyId; }
            }
            return best;
        }

        /// <summary>
        /// The planet whose logs show it moved (it can be reported for the word Planet): the one to find again when it
        /// moved, else any other that did; null when none did yet.
        /// </summary>
        public static string MovedPlanet(PlayerProgress p)
        {
            var entries = p?.Logbook?.Entries;
            if (entries == null) return null;
            string find = PlanetToFind(p), any = null;
            foreach (var e in entries)
            {
                if (e == null || !IsPlanet(e.BodyId) || Logbook.Moved(e) != MovedClue.Yes) continue;
                if (e.BodyId == find) return find;
                if (any == null) any = e.BodyId;
            }
            return any;
        }

        /// <summary>The body the report step asks to report now (Moon, the moved planet (Easy: the planet logged last), Sun); null at other steps or with nothing to report yet.</summary>
        public static string ReportBody(PlayerProgress p)
        {
            if (p == null || p.GuideDone) return null;
            switch (p.GuideStep)
            {
                case ReportMoon: return "moon";
                case ReportPlanet: return p.Mode == GameMode.Easy ? PlanetToFind(p) : MovedPlanet(p);
                case ReportSun: return "sun";
                default: return null;
            }
        }

        private static bool IsPlanet(string id) => id != null && id.StartsWith("planet:", StringComparison.Ordinal);

        /// <summary>The facts of the save the guide reads (discovery words, logbook, shop, focus, spots, GuideFacts).</summary>
        private readonly struct Facts
        {
            public readonly bool Easy;
            public readonly bool MoonKnown, MoonLogged, AnyInFocus;
            public readonly bool PlanetKnown, PlanetLogged, PlanetNightPassed, PlanetMoved;
            public readonly bool FilterOwned, FilterUnaffordable, SunLogged, SunDone, StarNamed, SpotSaved, SpotsFull;
            /// <summary>The star-chart steps are done (a star named and a spot saved).</summary>
            public bool ChartDone => StarNamed && SpotSaved;

            private Facts(PlayerProgress p)
            {
                Easy = p.Mode == GameMode.Easy;
                var words = p.KnownWords;
                var disc = p.Discovered;
                var entries = p.Logbook?.Entries;
                MoonKnown = Has(words, "Moon") || Has(disc, "moon");
                PlanetKnown = Has(words, "Planet");
                if (disc != null) foreach (var d in disc) if (IsPlanet(d)) PlanetKnown = true;
                FilterOwned = Has(p.Owned, FilterItemId);
                FilterUnaffordable = !FilterOwned && p.Money < FilterPrice;
                SpotSaved = p.SavedSpots != null && p.SavedSpots.Count > 0;
                SpotsFull = p.SavedSpots != null && p.SavedSpots.Count >= SavedSpots.Max;

                AnyInFocus = false;
                if (p.Focus != null) foreach (var v in p.Focus.Values) if (TelescopeOptics.InFocus(v)) AnyInFocus = true;

                MoonLogged = PlanetLogged = PlanetNightPassed = PlanetMoved = SunLogged = StarNamed = false;
                if (entries != null)
                    foreach (var e in entries)
                    {
                        if (e?.Observations == null || e.Observations.Count == 0) continue;
                        if (e.BodyId == "moon") MoonLogged = true;
                        else if (e.BodyId == "sun") SunLogged = true;
                        else if (IsPlanet(e.BodyId))
                        {
                            PlanetLogged = true;
                            if (Logbook.Moved(e) != MovedClue.Unknown) PlanetMoved = true;
                            foreach (var o in e.Observations)
                                if (p.JdUt - o.JdUt >= NightGapDays) PlanetNightPassed = true;
                        }
                        else if (e.BodyId != null && e.BodyId.StartsWith("hr:", StringComparison.Ordinal)
                                 && e.LearnedNames != null && e.LearnedNames.Count > 0) StarNamed = true;
                    }
                SunDone = Has(disc, "sun") || (Has(words, "Star") && SunLogged) || Has(p.GuideFacts, SunFact);
                StarNamed = StarNamed || Has(p.GuideFacts, StarFact);
            }

            public static Facts Read(PlayerProgress p) => new Facts(p);

            private static bool Has(System.Collections.Generic.HashSet<string> set, string s) => set != null && set.Contains(s);
        }

        /// <summary>Two logs this far apart are on different nights (Logbook's moved-clue gap, 20 h).</summary>
        public const double NightGapDays = 20.0 / 24.0;
    }
}
