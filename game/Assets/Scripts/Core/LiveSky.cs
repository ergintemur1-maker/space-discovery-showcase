using System;

namespace StarDiscovery.Core
{
    /// <summary>The player's own sky, picked once with the spot (Plan 3 §8: no light-pollution atlas).</summary>
    public enum SkyChoice { CityCentre, Suburb, Village, DarkCountryside }

    /// <summary>The player's home spot for Live sky: rounded to 0.1 deg, kept only in the save, never sent anywhere.</summary>
    public sealed class LiveSpot
    {
        public double LatDeg { get; set; }
        public double LonDegEast { get; set; }
        public SkyChoice Sky { get; set; }
    }

    /// <summary>Whether the player may pick (or move) the Live sky spot now.</summary>
    public enum SpotRule { FirstPick, MoveAllowed, Wait, Locked }

    /// <summary>
    /// Live sky (Plan 3 Task 6): the real current time at the player's own spot, only at night.
    /// - Gate: open while the Sun at the spot is below -12 deg; it closes (back to the office) when the Sun rises past it.
    /// - Spot: picked once on the map with a sky choice (NELM 3.0 / 4.5 / 5.8 / 6.6), lat/lon rounded to 0.1 deg (~10 km);
    ///   one move allowed, 30 real days after setting it; then it stays.
    /// - Rewards: knowledge only. Words, logbook lines and encyclopedia as usual; no money and no reputation now. A first
    ///   find (word, kind, shower, discovery) made in Live sky keeps its money for the first career find of the same
    ///   thing (PlayerProgress.PendingCareerRewards). Reports follow the entry (ApplyRewardRule); chart tries too
    ///   (ChartNight).
    /// - The career (Progress.JdUt, LocationId, Money) is never written by Live sky; its own state is LiveSpot,
    ///   LiveSkyNelm, LiveSpotSetUtc and LiveSpotMoves.
    /// Engine-free; the game side is LiveSkyController.
    /// </summary>
    public static class LiveSky
    {
        public const string LocationId = "live_home";
        public const double GateSunAltDeg = -12.0;
        public const double MoveAfterDays = 30.0;
        public const int MaxMoves = 1;
        public const double SearchStepDays = 5.0 / 1440.0;
        public const double SearchDays = 2.0;

        public const string MorningText = "Morning. Back to your office.";
        public const string NoMoneyText = "Live sky: no money.";
        public const string SetForGoodText = "Your spot is set for good.";
        public const string NoNightText = "No night there now.";

        public static string NightFallsText(DateTime local) => "Night falls at " + local.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);

        public static string MoveAgainText(int days) => "You can move again in " + days + (days == 1 ? " day." : " days.");

        public static double Nelm(SkyChoice c)
        {
            switch (c)
            {
                case SkyChoice.CityCentre: return 3.0;
                case SkyChoice.Suburb: return 4.5;
                case SkyChoice.Village: return 5.8;
                case SkyChoice.DarkCountryside: return 6.6;
                default: throw new ArgumentOutOfRangeException(nameof(c));
            }
        }

        public static string ChoiceName(SkyChoice c)
        {
            switch (c)
            {
                case SkyChoice.CityCentre: return "City centre";
                case SkyChoice.Suburb: return "Suburb";
                case SkyChoice.Village: return "Village";
                case SkyChoice.DarkCountryside: return "Dark countryside";
                default: throw new ArgumentOutOfRangeException(nameof(c));
            }
        }

        /// <summary>To the nearest 0.1 deg (halves away from zero).</summary>
        public static double Round01(double deg) => Math.Round(deg * 10.0, MidpointRounding.AwayFromZero) / 10.0;

        /// <summary>Longitude into [-180, 180).</summary>
        public static double WrapLon(double lon)
        {
            double x = Coords.Norm360(lon + 180.0) - 180.0;
            return x;
        }

        /// <summary>The real clock: Julian Day UT of a UTC instant (the PC clock in the game).</summary>
        public static double JdUtNow(DateTime utcNow) => AstroTime.JulianDay(DateTime.SpecifyKind(
            utcNow.Kind == DateTimeKind.Local ? utcNow.ToUniversalTime() : utcNow, DateTimeKind.Utc));

        /// <summary>Geometric Sun altitude (same rule as GameClock.SunAltDeg).</summary>
        public static double SunAltDeg(double jdUt, double latDeg, double lonDegEast)
        {
            var eq = SunEphemeris.Position(AstroTime.TT(jdUt));
            double lst = AstroTime.LstDeg(jdUt, lonDegEast);
            return Coords.FromHourAngle(lst - eq.RaDeg, eq.DecDeg, latDeg).AltDeg;
        }

        public static bool IsNight(double jdUt, Location loc) => loc != null && SunAltDeg(jdUt, loc.LatDeg, loc.LonDegEast) < GateSunAltDeg;

        /// <summary>Live sky must close: the Sun has risen past -12 deg.</summary>
        public static bool ShouldExit(double jdUt, Location loc) => !IsNight(jdUt, loc);

        /// <summary>
        /// The next moment the Sun sinks below -12 deg at loc (to the minute), jdUt itself when it is night already, or
        /// null when there is no night within two days (polar summer).
        /// </summary>
        public static double? NextNightfall(double jdUt, Location loc)
        {
            if (loc == null) return null;
            if (IsNight(jdUt, loc)) return jdUt;
            double prev = jdUt;
            for (double t = SearchStepDays; t <= SearchDays + 1e-9; t += SearchStepDays)
            {
                double jd = jdUt + t;
                if (!IsNight(jd, loc)) { prev = jd; continue; }
                double lo = prev, hi = jd;              // lo day, hi night
                while (hi - lo > 0.5 / 1440.0)
                {
                    double mid = 0.5 * (lo + hi);
                    if (IsNight(mid, loc)) hi = mid; else lo = mid;
                }
                return hi;
            }
            return null;
        }

        /// <summary>What the spot picker may do now; daysLeft is the wait in whole days (rounded up) for Wait.</summary>
        public static SpotRule Rule(PlayerProgress p, DateTime nowUtc, out int daysLeft)
        {
            daysLeft = 0;
            if (p == null) throw new ArgumentNullException(nameof(p));
            if (p.LiveSpot == null) return SpotRule.FirstPick;
            if (p.LiveSpotMoves >= MaxMoves) return SpotRule.Locked;
            var set = p.LiveSpotSetUtc ?? DateTime.MinValue;
            double left = MoveAfterDays - (ToUtc(nowUtc) - ToUtc(set)).TotalDays;
            if (left <= 0.0) return SpotRule.MoveAllowed;
            daysLeft = (int)Math.Ceiling(left);
            return SpotRule.Wait;
        }

        /// <summary>
        /// Sets (first pick) or moves the spot: lat/lon rounded to 0.1 deg (lat clamped to +-89.9, lon wrapped), the sky's
        /// NELM, the set time. Returns false (nothing changes) while the rule is Wait or Locked.
        /// </summary>
        public static bool SetSpot(PlayerProgress p, double latDeg, double lonDegEast, SkyChoice sky, DateTime nowUtc)
        {
            var rule = Rule(p, nowUtc, out _);
            if (rule == SpotRule.Wait || rule == SpotRule.Locked) return false;
            if (double.IsNaN(latDeg) || double.IsNaN(lonDegEast)) return false;
            double lat = Round01(Math.Max(-89.9, Math.Min(89.9, latDeg)));
            double lon = Round01(WrapLon(lonDegEast));
            if (lon >= 180.0) lon -= 360.0;
            if (rule == SpotRule.MoveAllowed) p.LiveSpotMoves++;
            p.LiveSpot = new LiveSpot { LatDeg = lat, LonDegEast = lon, Sky = sky };
            p.LiveSkyNelm = Nelm(sky);
            p.LiveSpotSetUtc = ToUtc(nowUtc);
            return true;
        }

        /// <summary>
        /// The Live sky location: the home view template (content LiveHome: mask, scope stand, glare) at the player's spot,
        /// with the sky choice's NELM, extinction, seeing and glow. utcOffsetHours only sets the clock shown (the PC's).
        /// Null when no spot is set.
        /// </summary>
        public static Location LocationFor(PlayerProgress p, Location template, double utcOffsetHours)
        {
            if (p?.LiveSpot == null) return null;
            var s = p.LiveSpot;
            var t = template ?? new Location();
            var (ext, red, seeing, rise, led) = SkyTable(s.Sky);
            return new Location
            {
                Id = LocationId,
                Name = string.IsNullOrEmpty(t.Name) ? "Home" : t.Name,
                Country = "",
                LatDeg = s.LatDeg,
                LonDegEast = s.LonDegEast,
                UtcOffsetHours = utcOffsetHours,
                BaseNelm = p.LiveSkyNelm > 0 ? p.LiveSkyNelm : Nelm(s.Sky),
                SeeingArcsec = seeing,
                HorizonMaskDeg = t.HorizonMaskDeg,
                StreetlightAzDeg = t.StreetlightAzDeg,
                GlarePenalty = t.GlarePenalty,
                ExtinctionV = ext,
                ReddeningBV = red,
                SkyGlow = new SkyGlowSpec { HorizonRise = rise, LedFraction = led, Note = "Live sky: " + ChoiceName(s.Sky) },
                ScopeStand = t.ScopeStand,
            };
        }

        /// <summary>Extinction (V, B-V per airmass), seeing and glow shape per sky; the city values match the Galata street.</summary>
        public static (double extV, double reddening, double seeing, double horizonRise, double led) SkyTable(SkyChoice c)
        {
            switch (c)
            {
                case SkyChoice.CityCentre: return (0.35, 0.14, 3.0, 4.0, 0.4);
                case SkyChoice.Suburb: return (0.30, 0.13, 2.5, 3.0, 0.45);
                case SkyChoice.Village: return (0.25, 0.12, 2.2, 1.6, 0.55);
                case SkyChoice.DarkCountryside: return (0.20, 0.12, 2.0, 1.0, 0.6);
                default: throw new ArgumentOutOfRangeException(nameof(c));
            }
        }

        /// <summary>Money from anything found in Live sky: none.</summary>
        public static int Money(int delta, bool liveSky) => liveSky ? 0 : delta;

        /// <summary>True when every observation of the entry was made in Live sky (no career sighting).</summary>
        public static bool OnlyLive(LogEntry e)
        {
            if (e == null || e.Observations.Count == 0) return false;
            foreach (var o in e.Observations)
                if (o.LocationId != LocationId) return false;
            return true;
        }

        public const string NotInLiveText = "Not in Live sky.";
        public static string PaidText(int money) => "Live sky reward paid: " + MoneyText.Format(money) + ".";

        // ---- deferred first-find rewards: taught in Live sky, paid at the first career find of the same thing ----

        public static string WordKey(string word) => "word:" + word;
        public static string ShowerKey(string showerId) => "shower:" + showerId;
        public static string DiscoveryKey(string bodyId) => "discover:" + bodyId;

        /// <summary>
        /// Keeps money for key at full value until the same thing is found in the career (amounts for one key add up).
        /// half: earned at the Easy rate (in Easy, or for a body the Easy line named), so it pays half whatever the mode
        /// at payout.
        /// </summary>
        public static void Defer(PlayerProgress p, string key, int money, bool half = false)
        {
            if (p == null || key == null || money <= 0) return;
            if (p.PendingCareerRewards == null) p.PendingCareerRewards = new System.Collections.Generic.Dictionary<string, int>();
            p.PendingCareerRewards[key] = (p.PendingCareerRewards.TryGetValue(key, out int m) ? m : 0) + money;
            if (half)
            {
                if (p.PendingHalfPay == null) p.PendingHalfPay = new System.Collections.Generic.HashSet<string>();
                p.PendingHalfPay.Add(key);
            }
        }

        /// <summary>
        /// Pays (and forgets) the money kept for key, through the mode rule: half when it was earned at the Easy rate
        /// (Defer's half), when the mode is Easy now, or for an Easy-named bodyId. Returns what was paid (0 when none).
        /// </summary>
        public static int PayPending(PlayerProgress p, string key, string bodyId = null)
        {
            if (p?.PendingCareerRewards == null || key == null) return 0;
            if (!p.PendingCareerRewards.TryGetValue(key, out int m)) return 0;
            p.PendingCareerRewards.Remove(key);
            bool half = p.PendingHalfPay != null && p.PendingHalfPay.Remove(key);
            return ModeRules.Pay(p, m, bodyId, half);
        }

        /// <summary>
        /// A first-find reward: in the career paid now; in Live sky kept for the first career find of the same thing.
        /// Returns the money paid now.
        /// </summary>
        public static int FirstFind(PlayerProgress p, string key, int money, bool liveSky)
        {
            if (liveSky) { Defer(p, key, money, ModeRules.HalfPay(p, null)); return 0; }
            return ModeRules.Pay(p, money);
        }

        /// <summary>
        /// A body logged in the career: pays what Live sky kept for its kind's word and for discovering it. Returns the
        /// money paid (0 when none).
        /// </summary>
        public static int PayOnCareerLog(PlayerProgress p, ContentDb c, string bodyId)
        {
            if (p?.PendingCareerRewards == null || p.PendingCareerRewards.Count == 0 || bodyId == null) return 0;
            int paid = PayPending(p, DiscoveryKey(bodyId), bodyId);
            if (c != null) paid += PayPending(p, WordKey(c.TrueWord(bodyId)), bodyId);
            return paid;
        }

        /// <summary>
        /// The reward rule on a judged report follows the ENTRY, not where the player is: an entry seen only in Live sky
        /// gives no money and no reputation now, either way (no fine); a new word or a discovery from it keeps its money
        /// for the first career find of the same thing (PayOnCareerLog). Any other entry pays as usual, wherever the
        /// report is filed. Words and discoveries are learned in both cases.
        /// </summary>
        public static void ApplyRewardRule(ReportResult r, LogEntry e, PlayerProgress p)
        {
            if (r == null || !OnlyLive(e)) return;
            if (r.MoneyDelta > 0)
            {
                bool half = ModeRules.HalfPay(p, e.BodyId); // earned in Easy or on an Easy-named body: stays at the Easy rate
                if (r.Verdict == Verdict.NewWord && r.NewWord != null) Defer(p, WordKey(r.NewWord), r.MoneyDelta, half);
                else if (r.Verdict == Verdict.Correct && r.DiscoveredId != null) Defer(p, DiscoveryKey(r.DiscoveredId), r.MoneyDelta, half);
            }
            r.MoneyDelta = 0;
            r.ReputationDelta = 0;
        }

        /// <summary>
        /// The night that counts a log entry's chart tries: an entry seen only in Live sky uses the Live night (the real
        /// clock at the spot); any other entry the career night (the career clock at the career location), wherever the
        /// chart is opened. Going to Live sky or back never gives fresh tries.
        /// </summary>
        public static int ChartNight(LogEntry e, PlayerProgress p, Location career, double liveNowJdUt, double liveUtcOffsetHours) =>
            OnlyLive(e)
                ? StarChart.NightKey(liveNowJdUt, liveUtcOffsetHours)
                : StarChart.NightKey(p.JdUt, career != null ? career.UtcOffsetHours : 0.0);

        private static DateTime ToUtc(DateTime t) =>
            t.Kind == DateTimeKind.Local ? t.ToUniversalTime() : DateTime.SpecifyKind(t, DateTimeKind.Utc);
    }
}
