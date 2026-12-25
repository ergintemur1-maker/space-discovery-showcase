using System;

namespace StarDiscovery.Core
{
    /// <summary>
    /// Satellites as discoveries. Clicking a moving satellite (naked eye, within ClickToleranceDeg) logs it: one logbook
    /// line per satellite (a train's beads share one line), and the first one ever teaches the word "Satellite" with its
    /// card and the kind's reward (knowledge only in Live sky: no money). A satellite is never a report answer.
    /// </summary>
    public static class SatelliteSighting
    {
        public const string CardTitle = "Congrats! You saw a satellite";
        public const double ClickToleranceDeg = 3.0;

        public static string LoggedText(string name) => name + " logged.";
        public static string AgainText(string name) => name + " again.";

        /// <summary>
        /// Logs the satellite at point p seen at jdUt from locationId: a logbook line (null when it is there already)
        /// and, the first time, the word "Satellite" with the kind's reward (none when liveSky).
        /// </summary>
        public static SightingResult Record(PlayerProgress p, ContentDb c, in SatellitePoint point, double jdUt, string locationId, bool liveSky)
        {
            if (p == null) throw new ArgumentNullException(nameof(p));
            string id = point.LogId;
            if (string.IsNullOrEmpty(id)) return null;
            if (p.Logbook.Events.Exists(x => x.Id == id)) return null;
            var entry = new EventSighting { Id = id, Title = point.Name, JdUt = jdUt, LocationId = locationId, HeightKm = point.HeightKm };
            p.Logbook.Events.Add(entry);
            var res = new SightingResult { Entry = entry };
            string key = LiveSky.WordKey(EventWords.Satellite);
            if (p.KnownWords.Contains(EventWords.Satellite))
            {
                if (!liveSky) res.MoneyDelta = LiveSky.PayPending(p, key); // first career satellite after a Live sky one
                return res;
            }
            var kind = c?.Kind(EventWords.Satellite);
            p.KnownWords.Add(EventWords.Satellite);
            res.NewWord = true;
            res.MoneyDelta = LiveSky.FirstFind(p, key, kind?.FirstFindReward ?? 0, liveSky);
            res.CardTitle = CardTitle;
            res.CardLine = kind?.CardLine;
            res.ArticleId = kind?.ArticleId;
            return res;
        }
    }
}
