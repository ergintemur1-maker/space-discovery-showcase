using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace StarDiscovery.Core.Tests
{
    public class ModeRulesTests
    {
        private static double Jd(int y, int mo, int d, int h = 0, int mi = 0) => AstroTime.JulianDay(y, mo, d + (h + mi / 60.0) / 24.0);

        private static ContentDb Db() => ContentDb.FromJson(File.ReadAllText(Path.Combine(TestPaths.DataDir, "content.json")));

        private static PlayerProgress Easy() => new PlayerProgress { Mode = GameMode.Easy };

        [Test]
        public void EasyHalvesRoundingDown()
        {
            var p = Easy();
            Assert.AreEqual(37, ModeRules.Pay(p, 75));
            Assert.AreEqual(37, p.Money);
        }

        [TestCase(GameMode.Normal)]
        [TestCase(GameMode.Hard)]
        public void NormalAndHardPayFull(GameMode m)
        {
            var p = new PlayerProgress { Mode = m };
            Assert.AreEqual(75, ModeRules.Pay(p, 75));
            Assert.AreEqual(75, p.Money);
        }

        [Test]
        public void NamedByEasyPaysHalfInNormal()
        {
            var p = new PlayerProgress { Mode = GameMode.Normal };
            p.EasyNamed.Add("planet:saturn");
            Assert.AreEqual(90, ModeRules.Scale(p, 180, "planet:saturn"));
            Assert.AreEqual(180, ModeRules.Scale(p, 180, "planet:mars"));
            Assert.AreEqual(180, ModeRules.Scale(p, 180));
        }

        [Test]
        public void ZeroUnchanged()
        {
            Assert.AreEqual(0, ModeRules.Scale(Easy(), 0));
            Assert.AreEqual(-5, ModeRules.Scale(Easy(), -5));
        }

        [Test]
        public void OldSaveLoadsAsNormalChosen()
        {
            var o = JObject.Parse(SaveGame.ToJson(new PlayerProgress()));
            o.Remove("Mode"); o.Remove("ModeChosen"); o.Remove("EasyNamed");
            var p = SaveGame.FromJson(o.ToString());
            Assert.AreEqual(GameMode.Normal, p.Mode);
            Assert.IsTrue(p.ModeChosen);
            Assert.IsNotNull(p.EasyNamed);
            Assert.AreEqual(0, p.EasyNamed.Count);

            var n = JObject.Parse(SaveGame.ToJson(new PlayerProgress()));
            n["EasyNamed"] = JValue.CreateNull();
            var q = SaveGame.FromJson(n.ToString());
            Assert.IsNotNull(q.EasyNamed);
            Assert.AreEqual(0, q.EasyNamed.Count);
        }

        [Test]
        public void NewGameAsksForMode()
        {
            var p = NewGame.Create(Db());
            Assert.IsFalse(p.ModeChosen);
            Assert.AreEqual(GameMode.Normal, p.Mode);
        }

        [Test]
        public void ModeSavedAsString()
        {
            var p = Easy();
            p.EasyNamed.Add("planet:saturn");
            string json = SaveGame.ToJson(p);
            StringAssert.Contains("\"Mode\": \"Easy\"", json);
            var back = SaveGame.FromJson(json);
            Assert.AreEqual(GameMode.Easy, back.Mode);
            CollectionAssert.AreEquivalent(new[] { "planet:saturn" }, back.EasyNamed);
        }

        [Test]
        public void SetModeChoosesAndRefreshesGuide()
        {
            var p = NewGame.Create(Db());
            p.Logbook.Log("moon", new Observation { JdUt = p.JdUt }); // done before the mode was chosen; the guide has not caught up
            Assert.AreEqual(GuideFlow.FindMoon, p.GuideStep);
            ModeRules.SetMode(p, GameMode.Hard);
            Assert.AreEqual(GameMode.Hard, p.Mode);
            Assert.IsTrue(p.ModeChosen);
            Assert.AreEqual(GuideFlow.ReportMoon, p.GuideStep, "SetMode refreshes the guide");
        }

        [Test]
        public void ModeQuestions()
        {
            Assert.IsTrue(ModeRules.SkipsProof(Easy()));
            Assert.IsFalse(ModeRules.SkipsProof(new PlayerProgress()));
            Assert.IsTrue(ModeRules.HasLookLine(GameMode.Easy));
            Assert.IsTrue(ModeRules.HasLookLine(GameMode.Normal));
            Assert.IsFalse(ModeRules.HasLookLine(GameMode.Hard));
        }

        [Test]
        public void EasySightingsPayHalf()
        {
            var c = Db();
            var p = NewGame.Create(c);
            p.Mode = GameMode.Easy;
            int start = p.Money;

            var ecl = Eclipses.LunarBetween(Jd(2026, 3, 3), Jd(2026, 3, 4))[0];
            Assert.AreEqual(75, EclipseSighting.Record(p, c, ecl, ecl.MaxJdUt, "alqueva", false).MoneyDelta);

            var alq = c.Location("alqueva");
            double peak = MeteorShowers.PeakNear(MeteorShowers.Find("geminids"), Jd(2026, 12, 14));
            int night = MeteorShowers.NightKey(peak, alq);
            var gem = MeteorShowers.Night(night, alq).Where(m => m.ShowerId == "geminids").Take(3).ToList();
            Assert.AreEqual(40, MeteorSighting.Record(p, c, gem[0], night, alq.Id, false).MoneyDelta);
            MeteorSighting.Record(p, c, gem[1], night, alq.Id, false);
            MeteorSighting.Record(p, c, gem[2], night, alq.Id, false);
            var radiant = MeteorShowers.Find("geminids").Radiant;
            var hit = MeteorSighting.Trace(p, c, radiant, gem[2].JdUt + 0.01, alq, false);
            Assert.AreEqual(60, hit.Sighting.MoneyDelta);

            var sat = SatelliteSighting.Record(p, c, new SatellitePoint { LogId = "satellite:a", Name = "A" }, Jd(2026, 12, 15, 18), "alqueva", false);
            Assert.AreEqual(30, sat.MoneyDelta);
            Assert.AreEqual(start + 75 + 40 + 60 + 30, p.Money);
        }

        [Test]
        public void LiveRewardKeptFullPaidHalf()
        {
            var c = Db();
            var p = new PlayerProgress { Mode = GameMode.Normal };
            LiveSky.Defer(p, LiveSky.DiscoveryKey("planet:saturn"), 180);
            Assert.AreEqual(180, p.PendingCareerRewards[LiveSky.DiscoveryKey("planet:saturn")]);

            p.EasyNamed.Add("planet:saturn");
            Assert.AreEqual(90, LiveSky.PayOnCareerLog(p, c, "planet:saturn"));
            Assert.AreEqual(90, p.Money);

            var q = new PlayerProgress { Mode = GameMode.Normal };
            LiveSky.Defer(q, LiveSky.DiscoveryKey("planet:saturn"), 180);
            Assert.AreEqual(180, LiveSky.PayOnCareerLog(q, c, "planet:saturn"));

            var r = new PlayerProgress { Mode = GameMode.Easy };
            LiveSky.Defer(r, LiveSky.DiscoveryKey("planet:saturn"), 180);
            Assert.AreEqual(90, LiveSky.PayOnCareerLog(r, c, "planet:saturn"));
        }

        /// <summary>
        /// A Live word key earned in Easy (an Easy Live Unknown on Mars keeps $150 for Planet) stays at the Easy rate
        /// when the player switches to Normal and logs another planet in the career.
        /// </summary>
        [Test]
        public void LiveKeyEarnedInEasyPaysHalfAfterSwitch()
        {
            var c = Db();
            var p = Easy();
            var mars = p.Logbook.Log("planet:mars", new Observation { JdUt = 2461390.25, LocationId = LiveSky.LocationId });
            var res = new ReportResult { Verdict = Verdict.NewWord, NewWord = "Planet", MoneyDelta = 150, BodyId = "planet:mars" };
            LiveSky.ApplyRewardRule(res, mars, p);
            Assert.AreEqual(150, p.PendingCareerRewards[LiveSky.WordKey("Planet")], "kept at full value");

            ModeRules.SetMode(p, GameMode.Normal);
            var back = SaveGame.FromJson(SaveGame.ToJson(p)); // kept across a save
            Assert.AreEqual(75, LiveSky.PayOnCareerLog(back, c, "planet:jupiter"), "earned in Easy: half, even in Normal");
            Assert.AreEqual(75, back.Money);
            Assert.AreEqual(0, back.PendingCareerRewards.Count);
            Assert.AreEqual(0, back.PendingHalfPay.Count, "forgotten once paid");

            // earned in Normal: full in Normal
            var q = new PlayerProgress { Mode = GameMode.Normal };
            var qm = q.Logbook.Log("planet:mars", new Observation { JdUt = 2461390.25, LocationId = LiveSky.LocationId });
            LiveSky.ApplyRewardRule(new ReportResult { Verdict = Verdict.NewWord, NewWord = "Planet", MoneyDelta = 150, BodyId = "planet:mars" }, qm, q);
            Assert.AreEqual(150, LiveSky.PayOnCareerLog(q, c, "planet:jupiter"));

            // a Live first find (satellite word) made in Easy: half when paid in Normal
            var r = Easy();
            Assert.AreEqual(0, LiveSky.FirstFind(r, LiveSky.WordKey("Satellite"), 30, true));
            ModeRules.SetMode(r, GameMode.Normal);
            Assert.AreEqual(15, LiveSky.PayPending(r, LiveSky.WordKey("Satellite")));
        }

        [Test]
        public void MoneyNeverBelowZero()
        {
            var p = new PlayerProgress { Mode = GameMode.Normal, Money = 10 };
            Assert.AreEqual(-10, ModeRules.Pay(p, -30), "only what there was");
            Assert.AreEqual(0, p.Money);
            Assert.AreEqual(0, ModeRules.Pay(p, -5));
            Assert.AreEqual(0, p.Money);
            var e = new PlayerProgress { Mode = GameMode.Easy, Money = 4 };
            Assert.AreEqual(-4, ModeRules.Pay(e, -20), "Scale passes losses through; the floor still holds");
            Assert.AreEqual(0, e.Money);
            var r = new ReportResult { Verdict = Verdict.Wrong, MoneyDelta = -50 };
            var q = new PlayerProgress { Money = 20 };
            ReportJudge.Apply(r, q);
            Assert.AreEqual(0, q.Money);
            Assert.AreEqual(-20, r.MoneyDelta);
        }
    }
}
