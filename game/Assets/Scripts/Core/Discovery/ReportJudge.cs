using System;

namespace StarDiscovery.Core
{
    public static class ReportJudge
    {
        /// <summary>
        /// The one entry point for a filed report: no tries left tonight judges nothing; a wrong or partial report uses
        /// a try; the reward rule defers Live-only money at full value; then the result is applied (and paid per mode).
        /// </summary>
        public static ReportResult Submit(Report r, PlayerProgress p, ContentDb c, BodyType trueType, int night)
        {
            if (r == null) throw new ArgumentNullException(nameof(r));
            if (p == null) throw new ArgumentNullException(nameof(p));
            var e = p.Logbook.Find(r.EntryNumber);
            if (e == null) throw new ArgumentException("No logbook entry " + r.EntryNumber, nameof(r));
            if (ReportTries.Left(e, night) == 0)
                return new ReportResult { Verdict = Verdict.NoTriesLeft, BodyId = e.BodyId, TriesLeft = 0 };
            var res = Judge(r, p, c, trueType);
            if (res.Verdict == Verdict.Correct || res.Verdict == Verdict.NewWord || res.Verdict == Verdict.Partial || res.Verdict == Verdict.Logged)
                e.ProvenKind = c.TrueWord(e.BodyId);
            if (res.Verdict == Verdict.Wrong || res.Verdict == Verdict.Partial) ReportTries.Use(e, night);
            res.TriesLeft = ReportTries.Left(e, night);
            LiveSky.ApplyRewardRule(res, e, p);
            Apply(res, p);
            return res;
        }

        public static ReportResult Judge(Report r, PlayerProgress p, ContentDb c, BodyType trueType)
        {
            var res = JudgeCore(r, p, c, trueType);
            res.BodyId = p.Logbook.Find(r.EntryNumber).BodyId;
            return res;
        }

        private static ReportResult JudgeCore(Report r, PlayerProgress p, ContentDb c, BodyType trueType)
        {
            if (r == null) throw new ArgumentNullException(nameof(r));
            if (p == null) throw new ArgumentNullException(nameof(p));
            if (c == null) throw new ArgumentNullException(nameof(c));
            var e = p.Logbook.Find(r.EntryNumber);
            if (e == null) throw new ArgumentException("No logbook entry " + r.EntryNumber, nameof(r));
            bool skipsProof = ModeRules.SkipsProof(p);
            bool unknown = r.Word == Report.Unknown;
            if (!unknown && !p.KnownWords.Contains(r.Word))
                throw new ArgumentException("Word not learned yet: " + r.Word, nameof(r));

            if (Evidence.HasContradiction(e, c, trueType)) return Wrong();

            string trueWord = c.TrueWord(e.BodyId);
            var ev = Evidence.Summarize(e);

            if (unknown)
            {
                if (p.KnownWords.Contains(trueWord)) return Of(Verdict.AlreadyKnown);
                if (!skipsProof && !KindRules.Satisfies(trueWord, ev)) return Of(Verdict.NotEnoughEvidence);
                var kind = c.Kind(trueWord);
                var res = new ReportResult { Verdict = Verdict.NewWord, NewWord = trueWord, MoneyDelta = kind?.FirstFindReward ?? 0, CardLine = kind?.CardLine };
                if (kind != null && kind.CanonicalBodyId != null && kind.CanonicalBodyId == e.BodyId)
                {
                    var canon = c.Curated(e.BodyId);
                    res.DiscoveredId = e.BodyId;
                    res.MoneyDelta += canon?.Reward ?? 0;
                    res.CardTitle = canon != null ? canon.DiscoveryTitle : "Congrats! New word: " + trueWord;
                }
                else res.CardTitle = "Congrats! New word: " + trueWord;
                return res;
            }

            if (r.Word != trueWord) return Wrong();
            if (!skipsProof && !KindRules.Satisfies(trueWord, ev)) return Of(Verdict.NotEnoughEvidence);
            var cur = c.Curated(e.BodyId);
            if (cur == null) return Of(Verdict.Logged);
            if (p.Discovered.Contains(e.BodyId)) return Of(Verdict.AlreadyKnown);
            if (r.Name == null) return Of(skipsProof ? Verdict.Partial : Verdict.NotEnoughEvidence);
            if (r.Name != cur.Name) return new ReportResult { Verdict = Verdict.Partial, MoneyDelta = 0 };
            return new ReportResult
            {
                Verdict = Verdict.Correct, MoneyDelta = cur.Reward, DiscoveredId = e.BodyId,
                CardTitle = cur.DiscoveryTitle, CardLine = cur.CardLine,
            };
        }

        private static ReportResult Of(Verdict v) => new ReportResult { Verdict = v };

        private static ReportResult Wrong() => new ReportResult
        {
            Verdict = Verdict.Wrong, MoneyDelta = 0, ReputationDelta = 0,
        };

        public static void Apply(ReportResult res, PlayerProgress p)
        {
            res.MoneyDelta = ModeRules.Pay(p, res.MoneyDelta, res.BodyId);
            p.Reputation += res.ReputationDelta;
            if (res.Verdict == Verdict.NewWord && res.NewWord != null) p.KnownWords.Add(res.NewWord);
            if (res.DiscoveredId != null) p.Discovered.Add(res.DiscoveredId);
        }
    }
}
