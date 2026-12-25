using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace StarDiscovery.Core.Tests
{
    public class ReportJudgeTests
    {
        internal static ContentDb Db() => new ContentDb(new ContentData
        {
            Kinds = new List<KindDef>
            {
                new KindDef { Word = "Moon", FirstFindReward = 50, CardLine = "Our nearest neighbour", ArticleId = "moon", CanonicalBodyId = "moon" },
                new KindDef { Word = "Star", FirstFindReward = 100, CardLine = "A distant sun", ArticleId = "star" },
                new KindDef { Word = "Planet", FirstFindReward = 150, CardLine = "A wandering world", ArticleId = "planet" },
            },
            Objects = new List<CuratedObject>
            {
                new CuratedObject { BodyId = "moon", Name = "Moon", Word = "Moon", Reward = 0, AcceptedColors = new[] { ColorClue.White, ColorClue.Yellow }, CardTitle = "Congrats! You discovered the Moon" },
                new CuratedObject { BodyId = "sun", Name = "Sun", Word = "Star", Reward = 100 },
                new CuratedObject { BodyId = "planet:mars", Name = "Mars", Word = "Planet", Reward = 150, AcceptedColors = new[] { ColorClue.Orange, ColorClue.Red }, CardLine = "The red planet", ArticleId = "mars" },
                new CuratedObject { BodyId = "planet:venus", Name = "Venus", Word = "Planet", Reward = 120, AcceptedColors = new[] { ColorClue.White, ColorClue.Yellow } },
            },
        });

        internal const double Jd0 = 2461000.5;

        internal static Observation Obs(double jd, string tel, double mag, Equatorial pos, BodyType bt, VisibleShape shape, bool twinkles, double bv, double alt,
            ColorClue? color, TwinkleClue? twinkle, ShapeSeen? judgedShape, bool solar = false) =>
            new Observation
            {
                JdUt = jd, TelescopeId = tel, Magnification = mag, TruePosition = pos, BodyType = bt, TrueShape = shape,
                TrueTwinkles = twinkles, ColorBV = bv, AltDeg = alt, JudgedColor = color, JudgedTwinkle = twinkle,
                JudgedShape = judgedShape, SolarFilter = solar,
            };

        internal static (PlayerProgress p, ContentDb c, LogEntry e) Wrap(string bodyId, params Observation[] obs)
        {
            var p = new PlayerProgress();
            LogEntry e = null;
            foreach (var o in obs) e = p.Logbook.Log(bodyId, o);
            return (p, Db(), e);
        }

        internal static (PlayerProgress p, ContentDb c, LogEntry e) MoonCase(ColorClue judgedColor = ColorClue.White) =>
            Wrap("moon", Obs(Jd0, null, 1, new Equatorial(10, 5), BodyType.Moon, VisibleShape.LargeDisc, false, 0.9, 30, judgedColor, TwinkleClue.No, ShapeSeen.Ball));

        internal static (PlayerProgress p, ContentDb c, LogEntry e) MarsCase(bool moved = true, bool knowPlanet = false, bool knowStar = false)
        {
            var r = Wrap("planet:mars",
                Obs(Jd0, "scope", 60, new Equatorial(100, 20), BodyType.Planet, VisibleShape.SmallDisc, false, 1.36, 40, ColorClue.Orange, TwinkleClue.No, ShapeSeen.Ball));
            if (moved)
                r.p.Logbook.Log("planet:mars",
                    Obs(Jd0 + 1, "scope", 60, new Equatorial(100.5, 20), BodyType.Planet, VisibleShape.SmallDisc, false, 1.36, 40, ColorClue.Orange, TwinkleClue.No, ShapeSeen.Ball));
            if (knowPlanet) r.p.KnownWords.Add("Planet");
            if (knowStar) r.p.KnownWords.Add("Star");
            return r;
        }

        internal static (PlayerProgress p, ContentDb c, LogEntry e) PlainStarCase() =>
            Wrap("hr:1234",
                Obs(Jd0, null, 1, new Equatorial(50, 10), BodyType.Star, VisibleShape.Point, true, 0.6, 50, ColorClue.Yellow, TwinkleClue.Yes, ShapeSeen.Dot),
                Obs(Jd0 + 1, null, 1, new Equatorial(50, 10), BodyType.Star, VisibleShape.Point, true, 0.6, 50, ColorClue.Yellow, TwinkleClue.Yes, ShapeSeen.Dot));

        internal static Report U(LogEntry e) => new Report { EntryNumber = e.Number, Word = Report.Unknown };
        internal static Report R(LogEntry e, string word, string name) => new Report { EntryNumber = e.Number, Word = word, Name = name };

        [Test] public void MoonTutorial() { var (p,c,e) = MoonCase(); var r = ReportJudge.Judge(new Report{EntryNumber=e.Number, Word=Report.Unknown}, p, c, BodyType.Moon); Assert.AreEqual(Verdict.NewWord, r.Verdict); Assert.AreEqual("Moon", r.NewWord); Assert.AreEqual("moon", r.DiscoveredId); Assert.AreEqual(50, r.MoneyDelta); Assert.AreEqual("Congrats! You discovered the Moon", r.CardTitle); }
        [Test] public void MoonTutorial_FinderOnly_LargeDisc_IsNewWord()
        {
            var (p, c, e) = Wrap("moon", Obs(Jd0, "scope", 5, new Equatorial(10, 5), BodyType.Moon, VisibleShape.LargeDisc, false, 0.9, 30, ColorClue.White, TwinkleClue.No, ShapeSeen.Ball));
            var r = ReportJudge.Judge(U(e), p, c, BodyType.Moon);
            Assert.AreEqual(Verdict.NewWord, r.Verdict); Assert.AreEqual("Moon", r.NewWord);
        }
        [Test] public void FilteredSunLargeDisc_DoesNotSatisfyMoon()
        {
            Assert.IsFalse(KindRules.Satisfies("Moon", new EvidenceSummary { TelescopeShape = VisibleShape.LargeDisc, SolarFiltered = true, Moved = MovedClue.Unknown }));
            Assert.IsFalse(KindRules.Satisfies("Moon", new EvidenceSummary { NakedEyeShape = VisibleShape.LargeDisc, SolarFiltered = true, Moved = MovedClue.Unknown }));
            Assert.IsTrue(KindRules.Satisfies("Moon", new EvidenceSummary { TelescopeShape = VisibleShape.LargeDisc, Moved = MovedClue.Unknown }));
            Assert.IsFalse(KindRules.Satisfies("Moon", new EvidenceSummary { TelescopeShape = VisibleShape.SmallDisc, Moved = MovedClue.Unknown }));
        }
        [Test] public void WrongColor_IsWrong() { var (p,c,e) = MoonCase(judgedColor: ColorClue.Red); var r = ReportJudge.Judge(U(e), p, c, BodyType.Moon); Assert.AreEqual(Verdict.Wrong, r.Verdict); Assert.AreEqual(0, r.MoneyDelta); Assert.AreEqual(0, r.ReputationDelta); }
        [Test] public void Mars_Unknown_NoMovement_NotEnough() { var (p,c,e) = MarsCase(moved:false); Assert.AreEqual(Verdict.NotEnoughEvidence, ReportJudge.Judge(U(e), p, c, BodyType.Planet).Verdict); }
        [Test] public void Mars_Unknown_Full_TeachesPlanet() { var (p,c,e) = MarsCase(moved:true); var r = ReportJudge.Judge(U(e), p, c, BodyType.Planet); Assert.AreEqual(Verdict.NewWord, r.Verdict); Assert.AreEqual("Planet", r.NewWord); Assert.IsNull(r.DiscoveredId); Assert.AreEqual(150, r.MoneyDelta); }
        [Test] public void Mars_WrongName_Partial() { var (p,c,e) = MarsCase(moved:true, knowPlanet:true); Assert.AreEqual(Verdict.Partial, ReportJudge.Judge(R(e,"Planet","Jupiter"), p, c, BodyType.Planet).Verdict); }
        [Test] public void Mars_Correct_ThenAlreadyKnown() { var (p,c,e) = MarsCase(moved:true, knowPlanet:true); var r = ReportJudge.Judge(R(e,"Planet","Mars"), p, c, BodyType.Planet); Assert.AreEqual(Verdict.Correct, r.Verdict); Assert.AreEqual(150, r.MoneyDelta); ReportJudge.Apply(r, p); Assert.AreEqual(Verdict.AlreadyKnown, ReportJudge.Judge(R(e,"Planet","Mars"), p, c, BodyType.Planet).Verdict); }
        [Test] public void PlanetReportedAsStar_Wrong() { var (p,c,e) = MarsCase(moved:true, knowStar:true); Assert.AreEqual(Verdict.Wrong, ReportJudge.Judge(R(e,"Star",null), p, c, BodyType.Planet).Verdict); }
        [Test] public void PlainStar_Logged() { var (p,c,e) = PlainStarCase(); p.KnownWords.Add("Star"); Assert.AreEqual(Verdict.Logged, ReportJudge.Judge(R(e,"Star",null), p, c, BodyType.Star).Verdict); }
        [Test] public void UnknownWhenKnown_AlreadyKnown() { var (p,c,e) = MarsCase(moved:true, knowPlanet:true); Assert.AreEqual(Verdict.AlreadyKnown, ReportJudge.Judge(U(e), p, c, BodyType.Planet).Verdict); }
        [Test] public void UnlearnedWord_Throws() { var (p,c,e) = MarsCase(moved:true); Assert.Throws<ArgumentException>(() => ReportJudge.Judge(R(e,"Planet","Mars"), p, c, BodyType.Planet)); }

        [Test] public void PlainStar_Unknown_TeachesStar()
        {
            var (p, c, e) = PlainStarCase();
            var r = ReportJudge.Judge(U(e), p, c, BodyType.Star);
            Assert.AreEqual(Verdict.NewWord, r.Verdict);
            Assert.AreEqual("Star", r.NewWord);
            Assert.IsNull(r.DiscoveredId);
            Assert.AreEqual(100, r.MoneyDelta);
            Assert.AreEqual("Congrats! New word: Star", r.CardTitle);
            Assert.AreEqual("A distant sun", r.CardLine);
        }

        [Test] public void Sun_Unknown_WithSolarFilter_TeachesStar()
        {
            var (p, c, e) = Wrap("sun", Obs(Jd0, "scope", 20, new Equatorial(250, -20), BodyType.Sun, VisibleShape.LargeDisc, false, 0.65, 30,
                ColorClue.Yellow, TwinkleClue.No, ShapeSeen.Ball, solar: true));
            var r = ReportJudge.Judge(U(e), p, c, BodyType.Sun);
            Assert.AreEqual(Verdict.NewWord, r.Verdict);
            Assert.AreEqual("Star", r.NewWord);
        }

        [Test] public void Apply_NewWordAndDiscovery_UpdatesProgress()
        {
            var (p, c, e) = MoonCase();
            ReportJudge.Apply(ReportJudge.Judge(U(e), p, c, BodyType.Moon), p);
            Assert.IsTrue(p.KnownWords.Contains("Moon"));
            Assert.IsTrue(p.Discovered.Contains("moon"));
            Assert.AreEqual(50, p.Money);
        }

        [Test] public void Correct_CardCopy()
        {
            var (p, c, e) = MarsCase(moved: true, knowPlanet: true);
            var r = ReportJudge.Judge(R(e, "Planet", "Mars"), p, c, BodyType.Planet);
            Assert.AreEqual("Congrats! You discovered Mars", r.CardTitle);
            Assert.AreEqual("The red planet", r.CardLine);
            Assert.AreEqual("planet:mars", r.DiscoveredId);
        }

        [Test] public void Correct_UsesTheContentCardTitle()
        {
            var (p, c, e) = Wrap("sun", Obs(Jd0, "scope", 20, new Equatorial(250, -20), BodyType.Sun, VisibleShape.LargeDisc, false, 0.65, 30,
                ColorClue.Yellow, TwinkleClue.No, ShapeSeen.Ball, solar: true));
            p.KnownWords.Add("Star");
            c.Curated("sun").CardTitle = "Congrats! You discovered the Sun";
            var r = ReportJudge.Judge(R(e, "Star", "Sun"), p, c, BodyType.Sun);
            Assert.AreEqual(Verdict.Correct, r.Verdict);
            Assert.AreEqual("Congrats! You discovered the Sun", r.CardTitle);
        }

        [Test] public void MoonTitle_ComesFromContent_NotHardCoded()
        {
            var (p, c, e) = MoonCase();
            c.Curated("moon").CardTitle = "Congrats! Our Moon";
            Assert.AreEqual("Congrats! Our Moon", ReportJudge.Judge(U(e), p, c, BodyType.Moon).CardTitle);
        }

        [Test] public void OneFilteredMoonLog_DoesNotPoisonTheEntry()
        {
            // a low-power filtered log, then a higher-power unfiltered one: the shape clue comes from the latter
            var (p, c, e) = Wrap("moon",
                Obs(Jd0, "scope", 5, new Equatorial(10, 5), BodyType.Moon, VisibleShape.LargeDisc, false, 0.9, 30, ColorClue.White, TwinkleClue.No, ShapeSeen.Ball, solar: true),
                Obs(Jd0 + 0.01, "scope", 30, new Equatorial(10, 5), BodyType.Moon, VisibleShape.LargeDisc, false, 0.9, 30, ColorClue.White, TwinkleClue.No, ShapeSeen.Ball));
            Assert.IsFalse(Evidence.Summarize(e).SolarFiltered);
            var r = ReportJudge.Judge(U(e), p, c, BodyType.Moon);
            Assert.AreEqual(Verdict.NewWord, r.Verdict);
            Assert.AreEqual("Moon", r.NewWord);
        }

        [Test] public void SolarFiltered_ComesFromTheShapeObservation()
        {
            // the filtered log is the highest-power shape log: it is the shape evidence
            var (_, _, e) = Wrap("sun",
                Obs(Jd0, "scope", 5, new Equatorial(250, -20), BodyType.Sun, VisibleShape.LargeDisc, false, 0.65, 30, null, null, ShapeSeen.Ball),
                Obs(Jd0 + 0.01, "scope", 20, new Equatorial(250, -20), BodyType.Sun, VisibleShape.LargeDisc, false, 0.65, 30, null, null, ShapeSeen.Ball, solar: true));
            Assert.IsTrue(Evidence.Summarize(e).SolarFiltered);
            // a filtered log with no shape judged does not count
            var (_, _, e2) = Wrap("moon",
                Obs(Jd0, null, 1, new Equatorial(10, 5), BodyType.Moon, VisibleShape.LargeDisc, false, 0.9, 30, null, null, ShapeSeen.Ball),
                Obs(Jd0 + 0.01, "scope", 30, new Equatorial(10, 5), BodyType.Moon, VisibleShape.LargeDisc, false, 0.9, 30, ColorClue.White, null, null, solar: true));
            Assert.IsFalse(Evidence.Summarize(e2).SolarFiltered);
        }

        [Test] public void Mars_PointAt60x_DrawnUnder4Px_IsNotWrong()
        {
            var (p, c, e) = Wrap("planet:mars",
                Obs(Jd0, "scope", 60, new Equatorial(100, 20), BodyType.Planet, VisibleShape.SmallDisc, false, 1.36, 40, ColorClue.Orange, TwinkleClue.No, ShapeSeen.Dot));
            e.Observations[0].RenderedDiscPx = 2.5;
            Assert.IsFalse(Evidence.HasContradiction(e, c, BodyType.Planet));
            Assert.AreNotEqual(Verdict.Wrong, ReportJudge.Judge(U(e), p, c, BodyType.Planet).Verdict);
        }

        [Test] public void Mars_NullName_NotEnough() { var (p,c,e) = MarsCase(moved:true, knowPlanet:true); Assert.AreEqual(Verdict.NotEnoughEvidence, ReportJudge.Judge(R(e,"Planet",null), p, c, BodyType.Planet).Verdict); }
        [Test] public void MissingEntry_Throws() { var (p,c,e) = MoonCase(); Assert.Throws<ArgumentException>(() => ReportJudge.Judge(new Report{EntryNumber=99, Word=Report.Unknown}, p, c, BodyType.Moon)); }
        [Test] public void NewPlayer_KnowsSunAndMoonNames() { var p = new PlayerProgress(); Assert.IsTrue(p.KnownNames.Contains("Sun")); Assert.IsTrue(p.KnownNames.Contains("Moon")); }
    }
}
