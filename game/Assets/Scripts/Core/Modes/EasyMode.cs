using System;

namespace StarDiscovery.Core
{
    /// <summary>What the Easy line does for the player: names the object and pre-picks the report.</summary>
    public static class EasyMode
    {
        /// <summary>The Easy line names this body: it pays the Easy rate from now on, and its name is known.</summary>
        public static void Name(PlayerProgress p, ContentDb c, string bodyId)
        {
            if (p == null || bodyId == null) return;
            p.EasyNamed.Add(bodyId);
            var cur = c?.Curated(bodyId);
            if (cur == null) return;
            p.KnownNames.Add(cur.Name);
            if (bodyId.StartsWith("hr:", StringComparison.Ordinal))
            {
                var e = p.Logbook.Entries.Find(x => x.BodyId == bodyId);
                if (e != null) StarChart.LearnName(p, cur.Name, e);
            }
        }

        /// <summary>The pre-picked report: the true word if the player knows it, else Unknown; the curated name if any.</summary>
        public static (string Word, string Name) Prefill(LogEntry e, PlayerProgress p, ContentDb c)
        {
            Name(p, c, e.BodyId);
            string trueWord = c.TrueWord(e.BodyId);
            if (!p.KnownWords.Contains(trueWord)) return (Report.Unknown, null);
            return (trueWord, c.Curated(e.BodyId)?.Name);
        }

        /// <summary>The true clues, so pre-filled judgements never contradict.</summary>
        public static (ColorClue Colour, TwinkleClue Twinkle, ShapeSeen Shape) TrueClues(Observation o, ContentDb c, string bodyId)
        {
            var cur = c.Curated(bodyId);
            var colour = cur != null && cur.AcceptedColors != null && cur.AcceptedColors.Length > 0
                ? cur.AcceptedColors[0] : ClueTruth.ColorBand(o.ColorBV);
            var twinkle = o.TrueTwinkles ? TwinkleClue.Yes : TwinkleClue.No;
            return (colour, twinkle, ClueTruth.TrueSeen(o));
        }
    }
}
