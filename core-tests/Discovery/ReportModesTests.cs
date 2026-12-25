using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;

namespace StarDiscovery.Core.Tests
{
    public class ReportModesTests
    {
        const double Jd0 = ReportJudgeTests.Jd0;
        static ContentDb Db() => ReportJudgeTests.Db();
        static Report U(LogEntry e) => ReportJudgeTests.U(e);
        static Report R(LogEntry e, string w, string n) => ReportJudgeTests.R(e, w, n);

        static (PlayerProgress p, ContentDb c, LogEntry e) OneLogMars(bool knowPlanet = false)
        {
            var r = ReportJudgeTests.MarsCase(moved: false, knowPlanet: knowPlanet);
            return r;
        }

        static (PlayerProgress p, ContentDb c, LogEntry e) OneLogStar()
        {
            var o = ReportJudgeTests.Obs(Jd0, null, 1, new Equatorial(50, 10), BodyType.Star, VisibleShape.Point, true, 0.6, 50,
                ColorClue.Yellow, TwinkleClue.Yes, ShapeSeen.Dot);
            return ReportJudgeTests.Wrap("hr:1234", o);
        }

        [Test]
        public void WrongCostsNothing()
        {
            var (p, c, e) = ReportJudgeTests.MoonCase(judgedColor: ColorClue.Red);
            p.Money = 30; p.Reputation = 2;
            var j = ReportJudge.Judge(U(e), p, c, BodyType.Moon);
            Assert.AreEqual(Verdict.Wrong, j.Verdict);
            Assert.AreEqual(0, j.MoneyDelta);
            Assert.AreEqual(0, j.ReputationDelta);
            var r = ReportJudge.Submit(U(e), p, c, BodyType.Moon, 100);
            Assert.AreEqual(Verdict.Wrong, r.Verdict);
            Assert.AreEqual(30, p.Money);
            Assert.AreEqual(2, p.Reputation);
        }

        [Test]
        public void PartialCostsNothing()
        {
            var (p, c, e) = ReportJudgeTests.MarsCase(moved: true, knowPlanet: true);
            p.Money = 40;
            var r = ReportJudge.Submit(R(e, "Planet", "Jupiter"), p, c, BodyType.Planet, 100);
            Assert.AreEqual(Verdict.Partial, r.Verdict);
            Assert.AreEqual(0, r.MoneyDelta);
            Assert.AreEqual(40, p.Money);
        }

        [Test] public void ThreeTriesPerNight() => ThreeWrongThenBlocked(GameMode.Normal);

        [Test] public void TriesApplyInHard() => ThreeWrongThenBlocked(GameMode.Hard);

        static void ThreeWrongThenBlocked(GameMode mode)
        {
            var (p, c, e) = ReportJudgeTests.MoonCase(judgedColor: ColorClue.Red);
            p.Mode = mode;
            for (int i = 0; i < 3; i++)
            {
                var r = ReportJudge.Submit(U(e), p, c, BodyType.Moon, 100);
                Assert.AreEqual(Verdict.Wrong, r.Verdict);
                Assert.AreEqual(2 - i, r.TriesLeft);
            }
            var fourth = ReportJudge.Submit(U(e), p, c, BodyType.Moon, 100);
            Assert.AreEqual(Verdict.NoTriesLeft, fourth.Verdict);
            Assert.AreEqual(0, fourth.TriesLeft);
            Assert.AreEqual(3, e.ReportMisses);
            var next = ReportJudge.Submit(U(e), p, c, BodyType.Moon, 101);
            Assert.AreEqual(Verdict.Wrong, next.Verdict);
            Assert.AreEqual(2, next.TriesLeft);
        }

        [Test]
        public void NotEnoughEvidenceUsesNoTry()
        {
            var (p, c, e) = OneLogMars();
            for (int i = 0; i < 5; i++)
                Assert.AreEqual(Verdict.NotEnoughEvidence, ReportJudge.Submit(U(e), p, c, BodyType.Planet, 100).Verdict);
            Assert.AreEqual(3, ReportTries.Left(e, 100));
        }

        [Test]
        public void TriesSeparateFromChart()
        {
            var (p, c, e) = ReportJudgeTests.MoonCase();
            e.ChartMissNight = 100;
            e.ChartMisses = 3;
            Assert.AreEqual(Verdict.NewWord, ReportJudge.Submit(U(e), p, c, BodyType.Moon, 100).Verdict);
        }

        [TestCase(GameMode.Normal)]
        [TestCase(GameMode.Hard)]
        public void NormalAndHardStillNeedProof(GameMode mode)
        {
            var (p, c, e) = OneLogMars();
            p.Mode = mode;
            Assert.AreEqual(Verdict.NotEnoughEvidence, ReportJudge.Submit(U(e), p, c, BodyType.Planet, 100).Verdict);
        }

        [Test]
        public void EasySkipsProof_Planet()
        {
            var (p, c, e) = OneLogMars();
            p.Mode = GameMode.Easy;
            var r = ReportJudge.Submit(U(e), p, c, BodyType.Planet, 100);
            Assert.AreEqual(Verdict.NewWord, r.Verdict);
            Assert.AreEqual("Planet", r.NewWord);
            Assert.AreEqual(75, r.MoneyDelta);
            Assert.AreEqual(75, p.Money);
        }

        [Test]
        public void EasySkipsProof_Star()
        {
            var (p, c, e) = OneLogStar();
            p.Mode = GameMode.Easy;
            var r = ReportJudge.Submit(U(e), p, c, BodyType.Star, 100);
            Assert.AreEqual(Verdict.NewWord, r.Verdict);
            Assert.AreEqual("Star", r.NewWord);
            Assert.AreEqual(50, r.MoneyDelta);
            Assert.AreEqual(50, p.Money);
        }

        [Test]
        public void EasyCuratedNoName_IsPartial()
        {
            var (p, c, e) = OneLogMars(knowPlanet: true);
            p.Mode = GameMode.Easy;
            Assert.AreEqual(Verdict.Partial, ReportJudge.Judge(R(e, "Planet", null), p, c, BodyType.Planet).Verdict);
        }

        [Test]
        public void EasyPrefill_NewKindIsUnknown()
        {
            var (p, c, e) = OneLogMars();
            var (word, name) = EasyMode.Prefill(e, p, c);
            Assert.AreEqual(Report.Unknown, word);
            Assert.IsNull(name);
            Assert.IsTrue(p.EasyNamed.Contains("planet:mars"));
        }

        [Test]
        public void EasyPrefill_KnownKindGivesWordAndName()
        {
            var (p, c, e) = OneLogMars(knowPlanet: true);
            var (word, name) = EasyMode.Prefill(e, p, c);
            Assert.AreEqual("Planet", word);
            Assert.AreEqual("Mars", name);
            Assert.IsTrue(p.KnownNames.Contains("Mars"));
        }

        [Test]
        public void EasyPrefill_StarNamesTheEntry()
        {
            var c = Db();
            c.Data.Objects.Add(new CuratedObject { BodyId = "hr:2491", Name = "Sirius", Word = "Star", Reward = 50 });
            var c2 = new ContentDb(c.Data);
            var p = new PlayerProgress();
            var e = p.Logbook.Log("hr:2491", ReportJudgeTests.Obs(Jd0, null, 1, new Equatorial(101, -16), BodyType.Star, VisibleShape.Point,
                true, 0.0, 40, ColorClue.White, TwinkleClue.Yes, ShapeSeen.Dot));
            p.KnownWords.Add("Star");
            var (word, name) = EasyMode.Prefill(e, p, c2);
            Assert.AreEqual("Star", word);
            Assert.AreEqual("Sirius", name);
            CollectionAssert.Contains(e.LearnedNames, "Sirius");
            Assert.IsTrue(p.KnownNames.Contains("Sirius"));
        }

        [Test]
        public void PrefilledCluesNeverContradict()
        {
            var c = ContentDb.FromJson(File.ReadAllText(Path.Combine(TestPaths.DataDir, "content.json")));
            var ids = new List<string>();
            foreach (var o in c.Data.Objects) ids.Add(o.BodyId);
            ids.Add("hr:1234"); // a plain star, not curated
            int checkedCount = 0;
            foreach (var id in ids)
            {
                var type = id == "moon" ? BodyType.Moon : id == "sun" ? BodyType.Sun : id.StartsWith("planet:") ? BodyType.Planet : BodyType.Star;
                foreach (var shape in new[] { VisibleShape.Point, VisibleShape.SmallDisc, VisibleShape.LargeDisc })
                foreach (var px in new[] { 0.0, 2.0, 10.0 })
                foreach (var twinkles in new[] { false, true })
                foreach (var bv in new[] { -0.2, 0.0, 0.65, 1.0, 1.8 })
                foreach (var alt in new[] { 10.0, 40.0 })
                foreach (var solar in new[] { false, true })
                {
                    var obs = ReportJudgeTests.Obs(Jd0, solar ? "scope" : null, solar ? 20 : 1, new Equatorial(10, 5), type, shape, twinkles, bv, alt, null, null, null, solar);
                    obs.RenderedDiscPx = px;
                    var (col, tw, sh) = EasyMode.TrueClues(obs, c, id);
                    obs.JudgedColor = col; obs.JudgedTwinkle = tw; obs.JudgedShape = sh;
                    var p = new PlayerProgress();
                    var e = p.Logbook.Log(id, obs);
                    Assert.IsFalse(Evidence.HasContradiction(e, c, type), id + " " + shape + " px" + px + " tw" + twinkles + " bv" + bv + " alt" + alt);
                    checkedCount++;
                }
            }
            Assert.Greater(checkedCount, 1000);
        }

        [Test]
        public void SmallDiscUnderResolvedPxIsDotOver_IsBall()
        {
            var o = ReportJudgeTests.Obs(Jd0, "scope", 60, new Equatorial(100, 20), BodyType.Planet, VisibleShape.SmallDisc, false, 1.36, 40, null, null, null);
            o.RenderedDiscPx = 2;
            Assert.AreEqual(ShapeSeen.Dot, EasyMode.TrueClues(o, Db(), "planet:mars").Shape);
            o.RenderedDiscPx = 10;
            Assert.AreEqual(ShapeSeen.Ball, EasyMode.TrueClues(o, Db(), "planet:mars").Shape);
        }

        static (PlayerProgress p, ContentDb c, LogEntry e) SaturnCase(bool liveOnly = false)
        {
            var c = ContentDb.FromJson(File.ReadAllText(Path.Combine(TestPaths.DataDir, "content.json")));
            var p = new PlayerProgress();
            var o = ReportJudgeTests.Obs(Jd0, "scope", 60, new Equatorial(100, 20), BodyType.Planet, VisibleShape.SmallDisc, false, 1.0, 40,
                ColorClue.Yellow, TwinkleClue.No, ShapeSeen.Ball);
            o.RenderedDiscPx = 10;
            if (liveOnly) o.LocationId = LiveSky.LocationId;
            var e = p.Logbook.Log("planet:saturn", o);
            p.Logbook.Log("planet:saturn", ReportJudgeTests.Obs(Jd0 + 1, "scope", 60, new Equatorial(100.5, 20), BodyType.Planet, VisibleShape.SmallDisc, false, 1.0, 40,
                ColorClue.Yellow, TwinkleClue.No, ShapeSeen.Ball)).Observations[1].LocationId = liveOnly ? LiveSky.LocationId : null;
            e.Observations[1].RenderedDiscPx = 10;
            p.KnownWords.Add("Planet");
            return (p, c, e);
        }

        [Test]
        public void HalfPayFollowsNamedObject()
        {
            var (p, c, e) = SaturnCase();
            p.Mode = GameMode.Easy;
            EasyMode.Name(p, c, "planet:saturn");
            ModeRules.SetMode(p, GameMode.Normal);
            var r = ReportJudge.Submit(R(e, "Planet", "Saturn"), p, c, BodyType.Planet, 100);
            Assert.AreEqual(Verdict.Correct, r.Verdict);
            Assert.AreEqual(90, r.MoneyDelta);
            Assert.AreEqual(90, p.Money);
        }

        [Test]
        public void LiveOnlyEntryKeptFull()
        {
            var (p, c, e) = SaturnCase(liveOnly: true);
            p.Mode = GameMode.Easy;
            var r = ReportJudge.Submit(R(e, "Planet", "Saturn"), p, c, BodyType.Planet, 100);
            Assert.AreEqual(Verdict.Correct, r.Verdict);
            Assert.AreEqual(0, r.MoneyDelta);
            Assert.AreEqual(0, p.Money);
            Assert.AreEqual(180, p.PendingCareerRewards["discover:planet:saturn"]);
        }
    }
}
