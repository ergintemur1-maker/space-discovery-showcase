using System;
using System.Collections.Generic;

namespace StarDiscovery.Core
{
    /// <summary>A meteor the player clicked: kept for the night it fell in, to trace back on the chart.</summary>
    public sealed class MeteorNote
    {
        /// <summary>The night (MeteorShowers.NightKey) and location it belongs to.</summary>
        public int Night { get; set; }
        public string LocationId { get; set; }
        /// <summary>Its index in the night's list (MeteorShowers.Night).</summary>
        public int Index { get; set; }
        /// <summary>The shower it came from (hidden from the player); null = sporadic.</summary>
        public string ShowerId { get; set; }
        public double JdUt { get; set; }
        public Equatorial Start { get; set; }
        public Equatorial End { get; set; }
    }

    /// <summary>What a chart click in meteor mode gave.</summary>
    public sealed class TraceResult
    {
        /// <summary>One short line for the chart.</summary>
        public string Message { get; set; }
        /// <summary>The shower identified (null when none).</summary>
        public MeteorShower Shower { get; set; }
        /// <summary>The logbook line and reward of a new identification (null when none).</summary>
        public SightingResult Sighting { get; set; }
    }

    /// <summary>
    /// Meteors as discoveries. Clicking near a meteor's path (naked eye, within ClickWindowSec of it) notes it for the
    /// night; the first one ever teaches the word "Meteor" (the kind's reward, none in Live sky). On the star chart,
    /// clicking within TraceRadiusDeg of the point that at least NeedMeteors of the night's notes come from (a shower's
    /// radiant) identifies the shower: a logbook line (once per shower and year) and ShowerReward the first time a
    /// shower is traced (none in Live sky).
    /// </summary>
    public static class MeteorSighting
    {
        public const string CardTitle = "Congrats! You saw a meteor";
        public const double ClickWindowSec = 5.0;
        public const double ClickToleranceDeg = 4.0;
        public const int NeedMeteors = 3;
        public const double TraceRadiusDeg = 8.0;
        public const int ShowerReward = 120;

        public const string NotedText = "Meteor noted.";
        public const string TraceTipText = "3 meteors. Trace them on the chart.";
        public const string NeedMoreText = "Note 3 meteors first.";
        public const string MissText = "Their paths don't meet here.";
        public const string ClickTipText = "Click where the paths meet.";

        public static string FoundText(MeteorShower s) => "The " + s.Name + ".";
        public static string AgainText(MeteorShower s) => "The " + s.Name + " again.";
        public static string ShowerCardTitle(MeteorShower s) => "Congrats! You found the " + s.Name;
        public const string ShowerCardLine = "Meteors from one point in the sky.";

        /// <summary>The notes of night nightKey at locationId.</summary>
        public static List<MeteorNote> NotesFor(PlayerProgress p, int nightKey, string locationId)
        {
            var list = new List<MeteorNote>();
            if (p?.MeteorNotes == null) return list;
            foreach (var n in p.MeteorNotes) if (n.Night == nightKey && n.LocationId == locationId) list.Add(n);
            return list;
        }

        /// <summary>
        /// Notes meteor m (night nightKey at locationId). Null when it was already noted. Notes of other nights are
        /// dropped (only tonight's are traced), separately for Live sky and the career (one never drops the other's).
        /// The first meteor ever teaches "Meteor" (its money waits for the first career meteor when found in Live sky).
        /// </summary>
        public static SightingResult Record(PlayerProgress p, ContentDb c, Meteor m, int nightKey, string locationId, bool liveSky)
        {
            if (p == null) throw new ArgumentNullException(nameof(p));
            if (m == null) throw new ArgumentNullException(nameof(m));
            if (p.MeteorNotes == null) p.MeteorNotes = new List<MeteorNote>();
            bool live = locationId == LiveSky.LocationId;
            p.MeteorNotes.RemoveAll(n => (n.LocationId == LiveSky.LocationId) == live && (n.Night != nightKey || n.LocationId != locationId));
            if (p.MeteorNotes.Exists(n => n.Night == nightKey && n.LocationId == locationId && n.Index == m.Index)) return null;
            p.MeteorNotes.Add(new MeteorNote
            {
                Night = nightKey, LocationId = locationId, Index = m.Index, ShowerId = m.ShowerId, JdUt = m.JdUt, Start = m.Start, End = m.End,
            });
            var res = new SightingResult();
            string key = LiveSky.WordKey(EventWords.Meteor);
            if (p.KnownWords.Contains(EventWords.Meteor))
            {
                if (!liveSky) res.MoneyDelta = LiveSky.PayPending(p, key); // first career meteor after a Live sky one
                return res;
            }
            var kind = c?.Kind(EventWords.Meteor);
            p.KnownWords.Add(EventWords.Meteor);
            res.NewWord = true;
            res.MoneyDelta = LiveSky.FirstFind(p, key, kind?.FirstFindReward ?? 0, liveSky);
            res.CardTitle = CardTitle;
            res.CardLine = kind?.CardLine;
            res.ArticleId = kind?.ArticleId;
            return res;
        }

        /// <summary>Logbook id of a shower traced in a year: "shower:perseids:2026".</summary>
        public static string IdOf(MeteorShower s, string year) => "shower:" + s.Id + ":" + year;

        /// <summary>
        /// A chart click at clicked (J2000) in meteor mode at jdUt from loc: identifies the shower whose radiant is
        /// within TraceRadiusDeg when at least NeedMeteors of tonight's notes belong to it.
        /// </summary>
        public static TraceResult Trace(PlayerProgress p, ContentDb c, Equatorial clicked, double jdUt, Location loc, bool liveSky)
        {
            if (p == null) throw new ArgumentNullException(nameof(p));
            if (loc == null) throw new ArgumentNullException(nameof(loc));
            var notes = NotesFor(p, MeteorShowers.NightKey(jdUt, loc), loc.Id);
            if (notes.Count < NeedMeteors) return new TraceResult { Message = NeedMoreText };
            var counts = new Dictionary<string, int>();
            foreach (var n in notes)
                if (n.ShowerId != null) counts[n.ShowerId] = (counts.TryGetValue(n.ShowerId, out int k) ? k : 0) + 1;
            MeteorShower found = null;
            double best = TraceRadiusDeg;
            foreach (var kv in counts)
            {
                if (kv.Value < NeedMeteors) continue;
                var s = MeteorShowers.Find(kv.Key);
                if (s == null) continue;
                double d = Coords.SeparationDeg(clicked, s.Radiant);
                if (d <= best) { best = d; found = s; }
            }
            if (found == null) return new TraceResult { Message = MissText };

            string id = IdOf(found, MeteorShowers.Year(jdUt, loc));
            if (p.Logbook.Events.Exists(x => x.Id == id))
            {
                // traced this year in Live sky, now in the career: its kept reward is paid
                int paid = liveSky ? 0 : LiveSky.PayPending(p, LiveSky.ShowerKey(found.Id));
                return new TraceResult { Message = AgainText(found), Shower = found, Sighting = paid > 0 ? new SightingResult { MoneyDelta = paid } : null };
            }
            bool first = !p.Logbook.Events.Exists(x => x.Id != null && x.Id.StartsWith("shower:" + found.Id + ":", StringComparison.Ordinal));
            var entry = new EventSighting { Id = id, Title = found.Name, JdUt = jdUt, LocationId = loc.Id };
            p.Logbook.Events.Add(entry);
            var res = new SightingResult { Entry = entry, NewWord = false };
            if (!first && !liveSky) res.MoneyDelta = LiveSky.PayPending(p, LiveSky.ShowerKey(found.Id));
            if (first)
            {
                res.MoneyDelta = LiveSky.FirstFind(p, LiveSky.ShowerKey(found.Id), ShowerReward, liveSky);
                res.CardTitle = ShowerCardTitle(found);
                res.CardLine = ShowerCardLine;
                res.ArticleId = c?.Kind(EventWords.Meteor)?.ArticleId;
            }
            return new TraceResult { Message = FoundText(found), Shower = found, Sighting = res };
        }
    }
}
