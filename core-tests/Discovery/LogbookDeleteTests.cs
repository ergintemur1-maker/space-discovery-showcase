using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace StarDiscovery.Core.Tests
{
    /// <summary>Deleting a logbook entry: other numbers stay, numbers are never reused, rewards stay, tries follow the body.</summary>
    public class LogbookDeleteTests
    {
        const double Jd0 = ReportJudgeTests.Jd0;
        const string Moon = "moon", Sirius = "hr:2491", Mars = "planet:mars";
        const int Night = 2461000;

        static ContentDb _db;
        static ContentDb Db() => _db ??= ContentDb.FromJson(File.ReadAllText(Path.Combine(TestPaths.DataDir, "content.json")));
        static StarCatalog _cat;
        static StarCatalog Cat() => _cat ??= StarCatalog.LoadCsv(File.OpenText(Path.Combine(TestPaths.DataDir, "bsc5.csv")));

        static Observation MoonObs(double jd = Jd0) =>
            ReportJudgeTests.Obs(jd, null, 1, new Equatorial(10, 5), BodyType.Moon, VisibleShape.LargeDisc, false, 0.9, 30, ColorClue.White, TwinkleClue.No, ShapeSeen.Ball);
        static Observation SiriusObs(double jd = Jd0) =>
            ReportJudgeTests.Obs(jd, null, 1, new Equatorial(101.287, -16.716), BodyType.Star, VisibleShape.Point, true, 0.0, 30, ColorClue.White, TwinkleClue.Yes, ShapeSeen.Dot);
        static Observation MarsObs(double jd = Jd0, double ra = 100) =>
            ReportJudgeTests.Obs(jd, "scope", 60, new Equatorial(ra, 20), BodyType.Planet, VisibleShape.SmallDisc, false, 1.36, 40, ColorClue.Orange, TwinkleClue.No, ShapeSeen.Ball);

        /// <summary>The Moon #1, Sirius #2, Mars #3.</summary>
        static PlayerProgress ThreeLogged()
        {
            var p = new PlayerProgress();
            p.Logbook.Log(Moon, MoonObs());
            p.Logbook.Log(Sirius, SiriusObs());
            p.Logbook.Log(Mars, MarsObs());
            return p;
        }

        static int[] Numbers(PlayerProgress p) => p.Logbook.Entries.Select(e => e.Number).ToArray();

        [Test]
        public void DeleteKeepsOtherNumbers()
        {
            var p = ThreeLogged();
            CollectionAssert.AreEqual(new[] { 1, 2, 3 }, Numbers(p));
            Assert.IsTrue(p.Logbook.Delete(2));
            CollectionAssert.AreEqual(new[] { 1, 3 }, Numbers(p));
            Assert.IsNull(p.Logbook.Find(2));
            Assert.AreEqual(Mars, p.Logbook.Find(3).BodyId);
            Assert.AreEqual(Moon, p.Logbook.Find(1).BodyId);
            Assert.IsFalse(p.Logbook.Delete(2));
            Assert.IsFalse(p.Logbook.Delete(99));
            CollectionAssert.AreEqual(new[] { 1, 3 }, Numbers(p));
        }

        [Test]
        public void NumbersNeverReused()
        {
            var p = ThreeLogged();
            Assert.IsTrue(p.Logbook.Delete(3));
            Assert.AreEqual(4, p.Logbook.Log(Mars, MarsObs()).Number, "the highest number is not reused");

            var loaded = SaveGame.FromJson(SaveGame.ToJson(p));
            Assert.IsTrue(loaded.Logbook.Delete(4));
            loaded = SaveGame.FromJson(SaveGame.ToJson(loaded));
            Assert.AreEqual(5, loaded.Logbook.Log(Mars, MarsObs()).Number, "not reused after a reload either");

            // a save from before delete: no NextNumber, no KeptTries
            var old = new PlayerProgress();
            old.Logbook.Log(Moon, MoonObs());
            old.Logbook.Log(Sirius, SiriusObs());
            var j = JObject.Parse(SaveGame.ToJson(old));
            var book = (JObject)j["Logbook"];
            Assert.IsTrue(book.Remove("NextNumber"));
            Assert.IsTrue(book.Remove("KeptTries"));
            var fromOld = SaveGame.FromJson(j.ToString());
            Assert.IsNotNull(fromOld.Logbook.KeptTries);
            Assert.AreEqual(0, fromOld.Logbook.KeptTries.Count);
            Assert.AreEqual(3, fromOld.Logbook.Log(Mars, MarsObs()).Number);

            book["KeptTries"] = null;
            var nulled = SaveGame.FromJson(j.ToString());
            Assert.IsNotNull(nulled.Logbook.KeptTries, "\"KeptTries\": null reads as empty");
            Assert.AreEqual(0, nulled.Logbook.KeptTries.Count);
        }

        [Test]
        public void LaterEntryStillReports()
        {
            var p = ThreeLogged();
            Assert.IsTrue(p.Logbook.Delete(1));
            var r = ReportJudge.Submit(new Report { EntryNumber = 3, Word = Report.Unknown }, p, Db(), BodyType.Planet, Night);
            Assert.AreEqual(Mars, r.BodyId);
            Assert.Throws<ArgumentException>(() =>
                ReportJudge.Submit(new Report { EntryNumber = 1, Word = Report.Unknown }, p, Db(), BodyType.Moon, Night));
        }

        /// <summary>The Moon reported (NewWord), Sirius named on the chart, a Live key kept, a Tonight bonus paid, an eclipse seen.</summary>
        static PlayerProgress Rewarded()
        {
            var p = new PlayerProgress { JdUt = Jd0 };
            var moon = p.Logbook.Log(Moon, MoonObs());
            var r = ReportJudge.Submit(new Report { EntryNumber = moon.Number, Word = Report.Unknown }, p, Db(), BodyType.Moon, Night);
            Assert.AreEqual(Verdict.NewWord, r.Verdict);

            var sirius = p.Logbook.Log(Sirius, SiriusObs());
            Assert.IsTrue(Cat().TryGet(2491, out var rec));
            var chart = StarChart.Click(sirius, new Equatorial(rec.RaDeg, rec.DecDeg), p, Db(), Cat(), Night);
            Assert.IsTrue(chart.Matched);
            Assert.AreEqual("Sirius", chart.StarName);

            p.Logbook.Log(Mars, MarsObs());
            LiveSky.Defer(p, LiveSky.DiscoveryKey(Mars), 75);
            p.TonightPaid.Add("tonight:istanbul_street:" + Night + ":moon");
            p.Logbook.Events.Add(new EventSighting { Id = "eclipse:lunar:2026-03-03", Title = "Lunar eclipse", JdUt = Jd0, LocationId = "istanbul_street" });
            p.Reputation = 4;
            return p;
        }

        static void DeleteAll(PlayerProgress p)
        {
            foreach (var n in Numbers(p)) Assert.IsTrue(p.Logbook.Delete(n));
            Assert.AreEqual(0, p.Logbook.Entries.Count);
        }

        [Test]
        public void RewardsStayAfterDelete()
        {
            var p = Rewarded();
            var before = JObject.Parse(SaveGame.ToJson(p));
            DeleteAll(p);
            var after = JObject.Parse(SaveGame.ToJson(p));
            foreach (var key in new[] { "Money", "Reputation", "KnownWords", "KnownNames", "Discovered", "EasyNamed", "TonightPaid", "PendingCareerRewards" })
                Assert.IsTrue(JToken.DeepEquals(before[key], after[key]), key + " changed: " + before[key] + " -> " + after[key]);
            Assert.IsTrue(JToken.DeepEquals(before["Logbook"]["Events"], after["Logbook"]["Events"]), "Events changed");
            Assert.Greater(p.Money, 0);
            CollectionAssert.Contains(p.KnownWords.ToList(), "Moon");
            CollectionAssert.Contains(p.KnownNames.ToList(), "Sirius");
            CollectionAssert.Contains(p.Discovered.ToList(), Moon);
            Assert.AreEqual(1, p.Logbook.Events.Count);
        }

        [Test]
        public void RelogAfterDeletePaysNothingNew()
        {
            var p = Rewarded();
            DeleteAll(p);
            int money = p.Money;
            var names = p.KnownNames.OrderBy(x => x).ToArray();

            var moon = p.Logbook.Log(Moon, MoonObs(Jd0 + 0.1));
            var r = ReportJudge.Submit(new Report { EntryNumber = moon.Number, Word = Report.Unknown }, p, Db(), BodyType.Moon, Night);
            Assert.AreEqual(Verdict.AlreadyKnown, r.Verdict);
            Assert.AreEqual(money, p.Money);

            p.Mode = GameMode.Easy;
            var sirius = p.Logbook.Log(Sirius, SiriusObs(Jd0 + 0.1));
            Assert.AreEqual(0, sirius.LearnedNames.Count);
            EasyMode.Name(p, Db(), Sirius);
            CollectionAssert.AreEqual(new[] { "Sirius" }, sirius.LearnedNames);
            CollectionAssert.AreEqual(names, p.KnownNames.OrderBy(x => x).ToArray());
            Assert.AreEqual(money, p.Money);
        }

        [Test]
        public void TriesFollowTheBody()
        {
            var p = new PlayerProgress();
            p.KnownWords.Add("Star");
            var mars = p.Logbook.Log(Mars, MarsObs());
            for (int i = 0; i < 3; i++)
            {
                var c = StarChart.Click(mars, new Equatorial(250, -40), p, Db(), Cat(), Night);
                Assert.IsFalse(c.Matched);
                var r = ReportJudge.Submit(new Report { EntryNumber = mars.Number, Word = "Star" }, p, Db(), BodyType.Planet, Night);
                Assert.AreEqual(Verdict.Wrong, r.Verdict);
            }
            Assert.AreEqual(0, StarChart.TriesLeft(mars, Night));
            Assert.AreEqual(0, ReportTries.Left(mars, Night));

            Assert.IsTrue(p.Logbook.Delete(mars.Number));
            Assert.IsTrue(p.Logbook.KeptTries.ContainsKey(Mars));
            var again = p.Logbook.Log(Mars, MarsObs(Jd0 + 0.1));
            Assert.AreNotSame(mars, again);
            Assert.AreEqual(0, StarChart.TriesLeft(again, Night), "no fresh chart tries tonight");
            Assert.AreEqual(0, ReportTries.Left(again, Night), "no fresh report tries tonight");
            Assert.AreEqual(3, StarChart.TriesLeft(again, Night + 1));
            Assert.AreEqual(3, ReportTries.Left(again, Night + 1));
            Assert.AreEqual(0, p.Logbook.KeptTries.Count, "the new entry took the tries back");

            var moon = p.Logbook.Log(Moon, MoonObs());
            Assert.IsTrue(p.Logbook.Delete(moon.Number));
            Assert.AreEqual(0, p.Logbook.KeptTries.Count, "no misses: nothing kept");
        }

        [Test]
        public void GuideBacksOffAfterDelete()
        {
            var p = new PlayerProgress { JdUt = Jd0 };
            var moon = p.Logbook.Log(Moon, MoonObs());
            p.GuideStep = GuideFlow.ReportMoon;
            GuideFlow.Refresh(p);
            Assert.AreEqual(GuideFlow.ReportMoon, p.GuideStep);
            Assert.IsTrue(p.Logbook.Delete(moon.Number));
            GuideFlow.Refresh(p);
            Assert.AreEqual(GuideFlow.LogMoon, p.GuideStep);

            var q = new PlayerProgress { JdUt = Jd0 + 1.1 };
            q.KnownWords.Add("Moon");
            q.Logbook.Log(Mars, MarsObs());
            var mars = q.Logbook.Log(Mars, MarsObs(Jd0 + 1, 100.5));
            q.GuideStep = GuideFlow.ReportPlanet;
            GuideFlow.Refresh(q);
            Assert.AreEqual(GuideFlow.ReportPlanet, q.GuideStep);
            Assert.AreEqual(Mars, GuideFlow.ReportBody(q));
            Assert.IsTrue(q.Logbook.Delete(mars.Number));
            GuideFlow.Refresh(q);
            Assert.IsNull(GuideFlow.ReportBody(q));
            Assert.AreEqual(GuideFlow.LogPlanet, q.GuideStep);

            var easy = new PlayerProgress { Mode = GameMode.Easy, JdUt = Jd0 };
            var only = easy.Logbook.Log(Mars, MarsObs());
            Assert.AreEqual(Mars, GuideFlow.PlanetToFind(easy));
            Assert.IsTrue(easy.Logbook.Delete(only.Number));
            Assert.IsNull(GuideFlow.PlanetToFind(easy));
        }

        /// <summary>The Sun logged and reported for the word Star (the filter bought), Sirius named; the guide at SaveSpot.</summary>
        static PlayerProgress AtSaveSpot()
        {
            var p = new PlayerProgress { JdUt = Jd0, GuideStep = GuideFlow.SaveSpot };
            p.KnownWords.Add("Moon"); p.KnownWords.Add("Planet"); p.KnownWords.Add("Star");
            p.Owned.Add(GuideFlow.FilterItemId);
            p.Logbook.Log("sun", new Observation { JdUt = Jd0 - 0.1, TelescopeId = "scope", SolarFilter = true });
            p.Logbook.Log(Sirius, SiriusObs(Jd0 - 0.1)).LearnedNames.Add("Sirius");
            return p;
        }

        [Test]
        public void FinishedSunStepStaysAfterDelete()
        {
            var p = AtSaveSpot();
            GuideFlow.Refresh(p);
            Assert.AreEqual(GuideFlow.SaveSpot, p.GuideStep);
            Assert.IsTrue(p.Logbook.Delete(p.Logbook.Entries.First(e => e.BodyId == "sun").Number));
            GuideFlow.Refresh(p);
            Assert.AreEqual(GuideFlow.SaveSpot, p.GuideStep, "the word Star is earned: not back to the Sun");

            p.SavedSpots.Add(new SavedSpot());
            GuideFlow.Advance(p, GuideEvent.SavedSpot);
            Assert.AreNotEqual(GuideFlow.LookAtSun, p.GuideStep);
            Assert.AreEqual(GuideFlow.DoneStep, p.GuideStep);
            Assert.IsTrue(p.GuideDone);

            // kept in the save
            var q = AtSaveSpot();
            GuideFlow.Refresh(q);
            Assert.IsTrue(q.Logbook.Delete(q.Logbook.Entries.First(e => e.BodyId == "sun").Number));
            q = SaveGame.FromJson(SaveGame.ToJson(q));
            q.SavedSpots.Add(new SavedSpot());
            GuideFlow.Refresh(q);
            Assert.AreEqual(GuideFlow.DoneStep, q.GuideStep, "after a reload too");
        }

        [Test]
        public void FinishedChartStepStaysAfterDelete()
        {
            // the chart steps done first (the filter not affordable yet): the guide waits at BuyFilter
            var p = new PlayerProgress { JdUt = Jd0, GuideStep = GuideFlow.BuyFilter, Money = 10 };
            p.KnownWords.Add("Moon"); p.KnownWords.Add("Planet");
            p.SavedSpots.Add(new SavedSpot());
            var sirius = p.Logbook.Log(Sirius, SiriusObs(Jd0 - 0.1));
            sirius.LearnedNames.Add("Sirius");
            GuideFlow.Refresh(p);
            Assert.AreEqual(GuideFlow.BuyFilter, p.GuideStep);
            Assert.IsTrue(p.Logbook.Delete(sirius.Number));
            GuideFlow.Refresh(p);
            Assert.AreNotEqual(GuideFlow.NameStar, p.GuideStep, "Sirius was named: not back to the chart");
            Assert.AreEqual(GuideFlow.BuyFilter, p.GuideStep);

            p = SaveGame.FromJson(SaveGame.ToJson(p));
            GuideFlow.Refresh(p);
            Assert.AreEqual(GuideFlow.BuyFilter, p.GuideStep, "after a reload too");
        }

        [Test]
        public void OldSaveWithoutGuideFactsReadsTheLogbook()
        {
            // a save from before the sticky facts: the Sun logged, the word Star known, the guide at BuyFilter
            var old = new PlayerProgress { JdUt = Jd0, GuideStep = GuideFlow.BuyFilter };
            old.KnownWords.Add("Moon"); old.KnownWords.Add("Planet"); old.KnownWords.Add("Star");
            old.Logbook.Log("sun", new Observation { JdUt = Jd0 - 0.1, TelescopeId = "scope", SolarFilter = true });
            var j = JObject.Parse(SaveGame.ToJson(old));
            Assert.IsTrue(j.Remove("GuideFacts"));
            var p = SaveGame.FromJson(j.ToString());
            Assert.IsNotNull(p.GuideFacts);
            Assert.AreEqual(0, p.GuideFacts.Count);
            GuideFlow.Refresh(p);
            Assert.AreEqual(GuideFlow.NameStar, p.GuideStep, "the Sun is done, from the logbook");
            CollectionAssert.AreEqual(new[] { "sun" }, p.GuideFacts.ToArray());

            j["GuideFacts"] = null;
            var nulled = SaveGame.FromJson(j.ToString());
            Assert.IsNotNull(nulled.GuideFacts, "\"GuideFacts\": null reads as empty");
            Assert.AreEqual(0, nulled.GuideFacts.Count);

            // nothing done in the logbook: nothing recorded, the guide still backs off as before
            var fresh = SaveGame.FromJson(j.ToString());
            fresh.Logbook.Delete(1);
            fresh.GuideStep = GuideFlow.ReportSun;
            fresh.KnownWords.Remove("Star");
            GuideFlow.Refresh(fresh);
            Assert.AreEqual(GuideFlow.LogSun, fresh.GuideStep);
            Assert.AreEqual(0, fresh.GuideFacts.Count);
        }

        [Test]
        public void LogNullBodyDoesNotThrow()
        {
            var book = new Logbook();
            Assert.DoesNotThrow(() => book.Log(null, new Observation { JdUt = Jd0 }));
            Assert.AreEqual(1, book.Entries.Count);
        }
    }
}
