using System;
using System.Globalization;

namespace StarDiscovery.Core
{
    /// <summary>
    /// The words of Tonight's card and the Almanac, by mode: Easy names; Normal names a curated object only once known
    /// (BodyNames.Known) and otherwise describes it by its TonightHint / Colour, with no kind word; Hard lists events
    /// only (station passes, showers, eclipses, Algol's dip). Times are local "HH:mm" (Almanac.Times).
    /// </summary>
    public static class EventLines
    {
        public const string StationTitle = "Station passes";
        public const string CardTitlePrefix = "Tonight · ";
        public const string NothingText = "Nothing special tonight.";

        private const string AlgolId = "hr:936";

        /// <summary>"The Moon", "Saturn" in Easy or once the name is known; else null.</summary>
        public static string Named(string bodyId, GameMode mode, PlayerProgress p, ContentDb c)
        {
            var o = bodyId == null ? null : c?.Curated(bodyId);
            if (o == null) return null;
            return mode == GameMode.Easy || BodyNames.Known(bodyId, p, c) != null ? LookLines.EasyName(o) : null;
        }

        /// <summary>The name when it may be shown, else the curated TonightHint ("A steady golden light"); null when neither.</summary>
        public static string Describe(string bodyId, GameMode mode, PlayerProgress p, ContentDb c)
        {
            string n = Named(bodyId, mode, p, c);
            if (n != null) return n;
            string h = bodyId == null ? null : c?.Curated(bodyId)?.TonightHint;
            return string.IsNullOrEmpty(h) ? null : h;
        }

        /// <summary>The Moon's phase word from its lit fraction (0..1).</summary>
        public static string MoonWord(double illum)
        {
            if (illum < 0.35) return "Crescent Moon";
            if (illum < 0.65) return "Half Moon";
            if (illum < 0.97) return "Nearly full Moon";
            return "Full Moon";
        }

        /// <summary>
        /// A close meeting of a and b: Hard null; both named "The Moon is next to Mars"; one named "The Moon has a red
        /// neighbour"; neither "A golden light and a red light meet". tonight adds " tonight" to the last two. Null when
        /// a body that must be described has no colour.
        /// </summary>
        public static string Meeting(string a, string b, GameMode m, PlayerProgress p, ContentDb c, bool tonight)
        {
            if (m == GameMode.Hard || a == null || b == null) return null;
            string na = Named(a, m, p, c), nb = Named(b, m, p, c);
            if (na != null && nb != null) return na + " is next to " + MidSentence(nb);
            string when = tonight ? " tonight" : "";
            if (na != null || nb != null)
            {
                string other = Colour(na != null ? b : a, c);
                if (other == null) return null;
                return (na ?? nb) + " has " + Article(other) + " " + other + " neighbour" + when;
            }
            string ca = Colour(a, c), cb = Colour(b, c);
            if (ca == null || cb == null) return null;
            return Capital(Article(ca)) + " " + ca + " light and " + Article(cb) + " " + cb + " light meet" + when;
        }

        /// <summary>"Algol dims" in Easy or once Algol's name is known, else "A light dims" (every mode).</summary>
        public static string AlgolTitle(GameMode mode, PlayerProgress p, ContentDb c)
        {
            string n = Named(AlgolId, mode, p, c);
            return n != null ? n + " dims" : "A light dims";
        }

        /// <summary>"Saturn at its best" / "A steady golden light at its best"; Hard null.</summary>
        public static string PlanetBest(string planetId, GameMode mode, PlayerProgress p, ContentDb c)
        {
            if (mode == GameMode.Hard) return null;
            string d = Describe(planetId, mode, p, c);
            return d == null ? null : d + " at its best";
        }

        /// <summary>"south", "northeast"... (SavedSpots.Direction); null when the azimuth is unknown (NaN).</summary>
        public static string Where(double azDeg) => double.IsNaN(azDeg) || double.IsInfinity(azDeg) ? null : SavedSpots.Direction(azDeg);

        /// <summary>"west to north"; one word when both ends give the same ("southwest"); null when either end is unknown.</summary>
        public static string WhereTo(double fromAzDeg, double toAzDeg)
        {
            string a = Where(fromAzDeg), b = Where(toAzDeg);
            if (a == null || b == null) return null;
            return a == b ? a : a + " to " + b;
        }

        /// <summary>The Almanac row's title for the mode now; null = hidden (Hard: meetings and planets at their best).</summary>
        public static string AlmanacTitle(AlmanacEntry e, GameMode m, PlayerProgress p, ContentDb c)
        {
            if (e == null) return null;
            var ids = e.BodyIds ?? new string[0];
            switch (e.Kind)
            {
                case AlmanacKind.Meeting: return ids.Length < 2 ? null : Meeting(ids[0], ids[1], m, p, c, false);
                case AlmanacKind.Algol: return AlgolTitle(m, p, c);
                case AlmanacKind.PlanetBest: return ids.Length < 1 ? null : PlanetBest(ids[0], m, p, c);
                default: return e.Title; // Eclipse, Shower, StationPass
            }
        }

        /// <summary>
        /// Tonight's line for item i in mode m at loc (local "HH:mm"); null when hidden (Hard: Moon, planets, meetings) or
        /// when there are no words for it:
        /// planet "{Describe} · {where} · {all night | until HH:mm | from HH:mm | HH:mm}" (the bare time is the best moment);
        /// Moon "{MoonWord} · {where} · {when}"; meeting "{Meeting(tonight)} · {where} · HH:mm";
        /// pass "Station passes · HH:mm · {WhereTo}"; shower "{name} meteors · {where} · best HH:mm · about {n} an hour"
        /// (n whole under 10, else to the nearest 5); eclipse "{title} · {where} · {Times}"; Algol "{AlgolTitle} · {where} · faintest HH:mm".
        /// A part with an unknown direction is left out.
        /// </summary>
        public static string TonightRow(TonightItem i, GameMode m, PlayerProgress p, ContentDb c, Location loc)
        {
            if (i == null || loc == null) return null;
            string first = i.BodyIds != null && i.BodyIds.Length > 0 ? i.BodyIds[0] : null;
            string where = Where(i.AzDeg);
            switch (i.Kind)
            {
                case TonightKind.Planet:
                {
                    if (m == GameMode.Hard) return null;
                    string d = Describe(first ?? i.Id, m, p, c);
                    return d == null ? null : Row(d, where, WhenText(i, loc));
                }
                case TonightKind.Moon:
                    return m == GameMode.Hard || double.IsNaN(i.Illum) ? null : Row(MoonWord(i.Illum), where, WhenText(i, loc));
                case TonightKind.Meeting:
                {
                    string line = i.BodyIds == null || i.BodyIds.Length < 2 ? null : Meeting(i.BodyIds[0], i.BodyIds[1], m, p, c, true);
                    return line == null ? null : Row(line, where, Hm(i.JdUt, loc));
                }
                case TonightKind.Pass:
                    return Row(StationTitle, Hm(i.JdUt, loc), WhereTo(i.AzDeg, i.EndAzDeg));
                case TonightKind.Shower:
                {
                    var s = MeteorShowers.Find(i.ShowerId);
                    if (s == null) return null;
                    double r = i.RatePerHour;
                    double n = r >= 10 ? 5 * Math.Round(r / 5, MidpointRounding.AwayFromZero) : Math.Round(r, MidpointRounding.AwayFromZero);
                    return Row(MeteorShowers.AlmanacTitle(s), where, "best " + Hm(i.JdUt, loc),
                        "about " + n.ToString("0", CultureInfo.InvariantCulture) + " an hour");
                }
                case TonightKind.Eclipse:
                    return string.IsNullOrEmpty(i.EclipseTitle) ? null : Row(i.EclipseTitle, where, Almanac.Times(i.StartJdUt, i.EndJdUt, loc));
                case TonightKind.Algol:
                    return Row(AlgolTitle(m, p, c), where, "faintest " + Hm(i.JdUt, loc));
                default:
                    return null;
            }
        }

        private static string WhenText(TonightItem i, Location loc)
        {
            switch (i.When)
            {
                case TonightWhen.AllNight: return "all night";
                case TonightWhen.Until: return "until " + Hm(i.EndJdUt, loc);
                case TonightWhen.From: return "from " + Hm(i.StartJdUt, loc);
                default: return Hm(i.JdUt, loc);
            }
        }

        private static string Hm(double jdUt, Location loc) => loc.JdUtToLocal(jdUt).ToString("HH:mm", CultureInfo.InvariantCulture);

        // The parts that are known, joined by " · ".
        private static string Row(params string[] parts)
        {
            var known = new System.Collections.Generic.List<string>(parts.Length);
            foreach (var x in parts) if (!string.IsNullOrEmpty(x)) known.Add(x);
            return string.Join(" · ", known);
        }

        /// <summary>"+$10".</summary>
        public static string BonusText(int amount) => "+" + MoneyText.Format(amount);

        /// <summary>"Tonight bonus: +$10."</summary>
        public static string BonusNotice(int amount) => "Tonight bonus: " + BonusText(amount) + ".";

        private static string Colour(string bodyId, ContentDb c)
        {
            string s = c?.Curated(bodyId)?.Colour;
            return string.IsNullOrEmpty(s) ? null : s;
        }

        private static string Article(string word) => "aeiou".IndexOf(char.ToLowerInvariant(word[0])) >= 0 ? "an" : "a";

        private static string Capital(string s) => char.ToUpperInvariant(s[0]) + s.Substring(1);

        // "The Moon" after "is next to" reads "the Moon".
        private static string MidSentence(string name) =>
            name.StartsWith("The ", StringComparison.Ordinal) ? "the " + name.Substring(4) : name;
    }
}
