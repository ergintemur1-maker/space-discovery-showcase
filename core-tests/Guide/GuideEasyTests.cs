using System.IO;
using NUnit.Framework;

namespace StarDiscovery.Core.Tests
{
    public class GuideEasyTests
    {
        private static ContentDb Db() => ContentDb.FromJson(File.ReadAllText(Path.Combine(TestPaths.DataDir, "content.json")));

        private const double Jd0 = 2461390.25;

        private static PlayerProgress Save(GameMode mode) => new PlayerProgress { JdUt = Jd0, Mode = mode };

        private static LogEntry LogPlanetOnce(PlayerProgress p, string id = "planet:saturn") =>
            p.Logbook.Log(id, new Observation { JdUt = p.JdUt, TruePosition = new Equatorial(100, 10) });

        [Test]
        public void EasyNameStarLineHasNoChart()
        {
            var logged = new GuideContext { Easy = true, StarLogged = true, StarName = "Sirius" };
            Assert.AreEqual("Find Sirius. Log it.", GuideFlow.Line(GuideFlow.NameStar, logged));
            Assert.AreEqual("Open the star chart. Name Sirius.",
                GuideFlow.Line(GuideFlow.NameStar, new GuideContext { StarLogged = true, StarName = "Sirius" }));
            Assert.AreEqual("Skip to tonight.", GuideFlow.Line(GuideFlow.NameStar, new GuideContext { Easy = true, TargetUp = false }));
        }

        [Test]
        public void EarnMoreLineText()
        {
            Assert.AreEqual("You have $100. Report Sirius for more.", GuideFlow.EarnMoreLine(100, "Sirius"));
            Assert.AreEqual("You have $100. Report a new find for more.", GuideFlow.EarnMoreLine(100, null));
        }

        [Test]
        public void EasyBuyFilterLineSaysWhatToReport()
        {
            var c = new GuideContext { Easy = true, Money = 100, StarLogged = true, StarName = "Sirius" };
            Assert.AreEqual("You have $100. Report Sirius for more.", GuideFlow.Line(GuideFlow.BuyFilter, c));
            c.StarDiscovered = true;
            Assert.AreEqual("You have $100. Report a new find for more.", GuideFlow.Line(GuideFlow.BuyFilter, c));
            c.StarLogged = false; c.StarDiscovered = false;
            Assert.AreEqual("You have $100. Report a new find for more.", GuideFlow.Line(GuideFlow.BuyFilter, c));
            c.Money = 120;
            Assert.AreEqual("You have $120. Buy the solar filter.", GuideFlow.Line(GuideFlow.BuyFilter, c));
            Assert.AreEqual("You have $100. Buy the solar filter.",
                GuideFlow.Line(GuideFlow.BuyFilter, new GuideContext { Money = 100, StarLogged = true }), "Normal and Hard are unchanged");
        }

        [Test]
        public void EasyPlanetSkipsSecondNight()
        {
            var p = Save(GameMode.Easy);
            LogPlanetOnce(p);
            Assert.AreEqual(GuideFlow.ReportPlanet, GuideFlow.CatchUp(GuideFlow.LogPlanet, p));
            Assert.AreEqual(GuideFlow.ReportPlanet, GuideFlow.CatchUp(GuideFlow.NextNightStep, p));
            Assert.AreEqual(GuideFlow.ReportPlanet, GuideFlow.CatchUp(GuideFlow.LogPlanetAgain, p));
            p.GuideStep = GuideFlow.ReportPlanet;
            Assert.AreEqual("planet:saturn", GuideFlow.ReportBody(p));
        }

        [Test]
        public void EasyReportPlanetWithNoPlanetGoesBack()
        {
            var p = Save(GameMode.Easy);
            Assert.AreEqual(GuideFlow.LogPlanet, GuideFlow.CatchUp(GuideFlow.ReportPlanet, p));
        }

        [Test]
        public void NormalPlanetStillNeedsSecondNight()
        {
            var p = Save(GameMode.Normal);
            LogPlanetOnce(p);
            Assert.AreEqual(GuideFlow.NextNightStep, GuideFlow.CatchUp(GuideFlow.LogPlanet, p));
            Assert.AreEqual(GuideFlow.NextNightStep, GuideFlow.CatchUp(GuideFlow.ReportPlanet, p));
        }

        [Test]
        public void EasyStarNamedByLookFinishesStep()
        {
            var c = Db();
            var p = Save(GameMode.Easy);
            p.Logbook.Log("hr:2491", new Observation { JdUt = p.JdUt });
            p.Discovered.Add("sun"); p.Owned.Add("solar_filter");
            Assert.AreEqual(GuideFlow.NameStar, GuideFlow.CatchUp(GuideFlow.NameStar, p));
            EasyMode.Name(p, c, "hr:2491");
            Assert.AreEqual(GuideFlow.SaveSpot, GuideFlow.CatchUp(GuideFlow.NameStar, p));
        }

        [Test]
        public void EasyGuideMoneyReachesFilter()
        {
            var c = Db();
            var p = NewGame.Create(c);
            ModeRules.SetMode(p, GameMode.Easy);
            int start = p.Money;

            var moon = p.Logbook.Log("moon", new Observation { JdUt = p.JdUt, BodyType = BodyType.Moon, TrueShape = VisibleShape.LargeDisc });
            var m = ReportJudge.Submit(new Report { EntryNumber = moon.Number, Word = Report.Unknown }, p, c, BodyType.Moon, 100);
            Assert.AreEqual(Verdict.NewWord, m.Verdict);
            var sat = p.Logbook.Log("planet:saturn", new Observation { JdUt = p.JdUt, BodyType = BodyType.Planet, TrueShape = VisibleShape.SmallDisc, TruePosition = new Equatorial(100, 10) });
            var s = ReportJudge.Submit(new Report { EntryNumber = sat.Number, Word = Report.Unknown }, p, c, BodyType.Planet, 100);
            Assert.AreEqual(Verdict.NewWord, s.Verdict);
            Assert.AreEqual(100, p.Money - start);
            Assert.Less(p.Money, GuideFlow.FilterPrice, "short of the filter before Sirius");

            var ctx = new GuideContext { Easy = true, Money = p.Money, StarLogged = true, StarName = "Sirius" };
            Assert.AreEqual("You have $" + p.Money + ". Report Sirius for more.", GuideFlow.Line(GuideFlow.BuyFilter, ctx));

            var sirius = p.Logbook.Log("hr:2491", new Observation { JdUt = p.JdUt, BodyType = BodyType.Star, TrueShape = VisibleShape.Point });
            var r = ReportJudge.Submit(new Report { EntryNumber = sirius.Number, Word = Report.Unknown }, p, c, BodyType.Star, 100);
            Assert.AreEqual(Verdict.NewWord, r.Verdict);
            Assert.AreEqual(150, p.Money - start);
            Assert.GreaterOrEqual(p.Money, GuideFlow.FilterPrice);
        }

        [Test]
        public void SwitchToEasyMidGuideCatchesUp()
        {
            var p = Save(GameMode.Normal);
            LogPlanetOnce(p);
            p.GuideStep = GuideFlow.NextNightStep;
            Assert.AreEqual(GuideFlow.NextNightStep, GuideFlow.CatchUp(p.GuideStep, p));
            ModeRules.SetMode(p, GameMode.Easy);
            Assert.AreEqual(GuideFlow.ReportPlanet, p.GuideStep);
        }

        [Test]
        public void SwitchBackToNormalAtReportPlanetReturnsToSecondNight()
        {
            var p = Save(GameMode.Easy);
            LogPlanetOnce(p);
            p.GuideStep = GuideFlow.ReportPlanet;
            ModeRules.SetMode(p, GameMode.Normal);
            Assert.AreEqual(GuideFlow.NextNightStep, p.GuideStep, "never stranded");
        }
    }
}
