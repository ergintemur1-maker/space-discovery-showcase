using System;
using System.Collections.Generic;
using System.Globalization;
using StarDiscovery.Core;

namespace StarDiscovery.Game.UI
{
    /// <summary>Words and numbers of the research screens (chart, tables, shop, encyclopedia), pure for EditMode tests.</summary>
    public static class ResearchText
    {
        public const string Minus = UiText.Minus;
        public const string PickFirst = "Pick an object first.";
        public const string FoundIt = "Found it.";
        public const string NotHere = "Not here.";
        public const string NothingHere = "Nothing on the chart here.";
        public const string Bought = "Bought.";
        public const string NotEnoughMoney = "Not enough money.";
        public const string Owned = "Owned.";
        public const string CantGo = "Can't go there yet.";
        public const string TryAgainNextNight = "Try again next night.";

        public static string TriesLeft(int n) => "Tries left: " + n;

        // ---- star chart ----

        public static string ChartMessage(ChartMatchResult r)
        {
            if (r.Blocked) return TryAgainNextNight;
            if (!r.Matched) return NotHere;
            return r.NothingCatalogued ? NothingHere : FoundIt;
        }

        /// <summary>"That's Betelgeuse." or null when no name was learned.</summary>
        public static string ChartNameLine(ChartMatchResult r) =>
            r.Matched && !string.IsNullOrEmpty(r.StarName) ? "That's " + r.StarName + "." : null;

        // ---- planet tables ----

        /// <summary>RA as "21h 04m" (hours, minutes rounded; 24h wraps to 0h).</summary>
        public static string Ra(double raHours)
        {
            int totalMin = (int)Math.Round(((raHours % 24.0) + 24.0) % 24.0 * 60.0, MidpointRounding.AwayFromZero) % 1440;
            return (totalMin / 60).ToString("00", CultureInfo.InvariantCulture) + "h "
                + (totalMin % 60).ToString("00", CultureInfo.InvariantCulture) + "m";
        }

        /// <summary>Dec as "+13.1°" / "−18.9°" (true minus sign), one decimal; a value that rounds to zero has no sign.</summary>
        public static string Dec(double decDeg)
        {
            string s = Signed(decDeg, "0.0");
            return (decDeg > 0 && s != "0.0" ? "+" : "") + s + "°";
        }

        /// <summary>A chart position as the planet tables write it (J2000): "RA 10h 18m, Dec +13.1°".</summary>
        public static string Position(Equatorial eq) => "RA " + Ra(eq.RaDeg / 15.0) + ", Dec " + Dec(eq.DecDeg);

        /// <summary>Magnitude with one decimal and a true minus sign.</summary>
        public static string Mag(double mag) => Signed(mag, "0.0");

        private static string Signed(double v, string fmt)
        {
            string s = Math.Abs(v).ToString(fmt, CultureInfo.InvariantCulture);
            bool zero = s == "0.0";
            return (v < 0 && !zero ? Minus : "") + s;
        }

        /// <summary>"1 Dec".</summary>
        public static string Date(DateTime utc) => utc.ToString("d MMM", CultureInfo.InvariantCulture);

        public static string MonthTitle(int year, int month) =>
            new DateTime(year, month, 1).ToString("MMMM yyyy", CultureInfo.InvariantCulture);

        /// <summary>One table row as the five cells: Planet, Date, RA, Dec, Mag.</summary>
        public static string[] TableRow(PlanetTableRow r) => new[]
        {
            r.Planet.ToString(), Date(r.DateUtc), Ra(r.RaHours), Dec(r.DecDeg), Mag(r.Magnitude),
        };

        public static readonly string[] TableHeader = { "Planet", "Date", "RA (h m)", "Dec (°)", "Mag" };

        /// <summary>Moves a year/month by delta months.</summary>
        public static void AddMonths(ref int year, ref int month, int delta)
        {
            int idx = year * 12 + (month - 1) + delta;
            year = idx / 12;
            month = idx % 12 + 1;
        }

        // ---- shop ----

        public static string BuyMessage(BuyResult r)
        {
            switch (r)
            {
                case BuyResult.Ok: return Bought;
                case BuyResult.NotEnoughMoney: return NotEnoughMoney;
                default: return Owned;
            }
        }

        /// <summary>The location a shop item moves the player to ("location:alqueva" grant), or null.</summary>
        public static string LocationOf(ShopItem item)
        {
            foreach (var g in item.Grants)
                if (g.StartsWith("location:", StringComparison.Ordinal)) return g.Substring("location:".Length);
            return null;
        }

        /// <summary>"Move to Alqueva?" (the location's name without a trailing " office").</summary>
        public static string MoveQuestion(Location loc)
        {
            string n = loc.Name ?? loc.Id;
            const string suffix = " office";
            if (n.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) && n.Length > suffix.Length)
                n = n.Substring(0, n.Length - suffix.Length);
            return "Move to " + n + "?";
        }

        // ---- encyclopedia ----

        /// <summary>
        /// Entries the player has unlocked: the article of each known word (KindDef.ArticleId) and of each discovered
        /// object (CuratedObject.ArticleId), once each, in the content's order.
        /// </summary>
        public static List<EncyclopediaEntry> Unlocked(PlayerProgress p, ContentDb c)
        {
            var ids = new HashSet<string>();
            foreach (var w in p.KnownWords)
            {
                var k = c.Kind(w);
                if (k != null && !string.IsNullOrEmpty(k.ArticleId)) ids.Add(k.ArticleId);
            }
            foreach (var d in p.Discovered)
            {
                var o = c.Curated(d);
                if (o != null && !string.IsNullOrEmpty(o.ArticleId)) ids.Add(o.ArticleId);
            }
            var list = new List<EncyclopediaEntry>();
            foreach (var e in c.Data.Encyclopedia) if (ids.Contains(e.Id)) list.Add(e);
            return list;
        }
    }
}
