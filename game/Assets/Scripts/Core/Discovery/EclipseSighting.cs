using System;
using System.Collections.Generic;

namespace StarDiscovery.Core
{
    /// <summary>A sky event the player saw (an eclipse, a meteor shower traced), kept in the logbook beside the objects. Never reported.</summary>
    public sealed class EventSighting
    {
        /// <summary>One per event, e.g. "eclipse:lunar:2026-03-03" (the UT date of the eclipse's maximum).</summary>
        public string Id { get; set; }
        public string Title { get; set; }
        public double JdUt { get; set; }
        public string LocationId { get; set; }
        /// <summary>File name of the picture taken with this sighting; null when none (and in old saves).</summary>
        public string SnapshotFile { get; set; }
        /// <summary>Height above the ground, km (satellites); null otherwise and in old saves.</summary>
        public double? HeightKm { get; set; }
    }

    /// <summary>Words learned by seeing an event, not by reporting an object: never offered as a report answer.</summary>
    public static class EventWords
    {
        public const string Eclipse = "Eclipse";
        public const string Meteor = "Meteor";
        public const string Satellite = "Satellite";
        private static readonly HashSet<string> All = new HashSet<string> { Eclipse, Meteor, Satellite };
        public static bool IsEvent(string word) => word != null && All.Contains(word);
    }

    /// <summary>What logging during an eclipse gave: the logbook line, and on the first eclipse the word and its card.</summary>
    public sealed class SightingResult
    {
        public EventSighting Entry { get; set; }
        public bool NewWord { get; set; }
        public int MoneyDelta { get; set; }
        public string CardTitle { get; set; }
        public string CardLine { get; set; }
        public string ArticleId { get; set; }
    }

    /// <summary>
    /// Seeing an eclipse: logging the Moon while Earth's shadow visibly dims it, or the Sun while the Moon covers part
    /// of it (the Sun up). The logged object stays an ordinary log of the Moon or the Sun; on top, each eclipse gets
    /// one logbook line, and the first one teaches the word "Eclipse" with its card and the kind's reward (knowledge
    /// only in Live sky: no money).
    /// </summary>
    public static class EclipseSighting
    {
        public const string CardTitle = "Congrats! You saw an eclipse";
        /// <summary>The Moon counts as eclipsed once its light is down to this share (a visible dimming).</summary>
        public const double SeenMoonLight = 0.9;
        /// <summary>The Sun counts as eclipsed once this share of its disc is covered.</summary>
        public const double SeenObscuration = 0.01;

        /// <summary>The eclipse body b shows at jdUt from loc, or null (not the Sun or Moon, or nothing visible on it).</summary>
        public static EclipseEvent? Showing(SkyBody b, double jdUt, Location loc)
        {
            if (b == null || loc == null) return null;
            if (b.Type == BodyType.Moon)
            {
                if (b.Horizontal.AltDeg <= 0 || Eclipses.LunarLight(jdUt) > SeenMoonLight) return null;
                EclipseEvent? best = null;
                foreach (var e in Eclipses.LunarBetween(jdUt - 0.5, jdUt + 0.3))
                    if (Math.Abs(e.MaxJdUt - jdUt) < 0.3 && (best == null || Math.Abs(e.MaxJdUt - jdUt) < Math.Abs(best.Value.MaxJdUt - jdUt)))
                        best = e;
                return best;
            }
            if (b.Type == BodyType.Sun)
            {
                if (b.Horizontal.AltDeg <= 0 || Eclipses.SolarObscuration(jdUt, loc) < SeenObscuration) return null;
                foreach (var e in Eclipses.SolarBetween(jdUt - 0.35, jdUt + 1e-6, loc))
                    if (e.StartJdUt <= jdUt + 1e-6 && jdUt <= e.EndJdUt + 1e-6) return e;
            }
            return null;
        }

        /// <summary>Added to the logbook id of an eclipse seen in Live sky.</summary>
        public const string LiveSuffix = ":live";

        /// <summary>
        /// Logbook id of an eclipse: kind group and the UT date of its maximum, per mode ("eclipse:lunar:2026-03-03" in
        /// the career, "...:live" in Live sky): the same eclipse seen in both gets a line in each, so the career sighting
        /// still pays what Live sky kept for it.
        /// </summary>
        public static string IdOf(EclipseEvent e, bool liveSky = false) =>
            "eclipse:" + (e.IsLunar ? "lunar" : "solar") + ":" + AstroTime.ToDateTimeUtc(e.MaxJdUt).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)
            + (liveSky ? LiveSuffix : "");

        /// <summary>
        /// Records eclipse e seen at jdUt from locationId: a logbook line (once per eclipse and mode; null when already
        /// there) and, the first time, the word "Eclipse" with the kind's reward (none when liveSky: kept for the first
        /// career eclipse, paid then).
        /// </summary>
        public static SightingResult Record(PlayerProgress p, ContentDb c, EclipseEvent e, double jdUt, string locationId, bool liveSky)
        {
            if (p == null) throw new ArgumentNullException(nameof(p));
            string id = IdOf(e, liveSky);
            if (p.Logbook.Events.Exists(x => x.Id == id)) return null;
            var entry = new EventSighting { Id = id, Title = Almanac.Title(e.Kind), JdUt = jdUt, LocationId = locationId };
            p.Logbook.Events.Add(entry);
            var res = new SightingResult { Entry = entry };
            string key = LiveSky.WordKey(EventWords.Eclipse);
            if (p.KnownWords.Contains(EventWords.Eclipse))
            {
                if (!liveSky) res.MoneyDelta = LiveSky.PayPending(p, key); // first career eclipse after a Live sky one
                return res;
            }
            var kind = c?.Kind(EventWords.Eclipse);
            p.KnownWords.Add(EventWords.Eclipse);
            res.NewWord = true;
            res.MoneyDelta = LiveSky.FirstFind(p, key, kind?.FirstFindReward ?? 0, liveSky);
            res.CardTitle = CardTitle;
            res.CardLine = kind?.CardLine;
            res.ArticleId = kind?.ArticleId;
            return res;
        }
    }
}
