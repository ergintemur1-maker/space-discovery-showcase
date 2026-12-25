using System;
using System.IO;
using System.Linq;
using NUnit.Framework;

namespace StarDiscovery.Core.Tests
{
    /// <summary>
    /// Live sky rules (Plan 3 Task 6): night-only gate at the player's spot, the spot locked for 30 days with one move,
    /// rounding to 0.1 deg, sky choice -> NELM, knowledge but no money. The game side (real clock, auto-exit, career
    /// untouched) is in the EditMode LiveSkyTests.
    /// </summary>
    public class LiveSkyTests
    {
        private static double Jd(int y, int mo, int d, int h = 0, int mi = 0) => AstroTime.JulianDay(y, mo, d + (h + mi / 60.0) / 24.0);

        private static ContentDb Db() => ContentDb.FromJson(File.ReadAllText(Path.Combine(TestPaths.DataDir, "content.json")));

        private static readonly DateTime T0 = new DateTime(2026, 11, 25, 20, 0, 0, DateTimeKind.Utc);

        private static PlayerProgress WithSpot(double lat, double lon, SkyChoice sky)
        {
            var p = new PlayerProgress();
            Assert.IsTrue(LiveSky.SetSpot(p, lat, lon, sky, T0));
            return p;
        }

        [Test]
        public void GateNightOnly()
        {
            var p = WithSpot(41.0, 29.0, SkyChoice.Suburb);
            var loc = LiveSky.LocationFor(p, Db().LiveHome, 3.0);
            // 15 Dec 2026 at the spot (UTC+3): 21:00 local is night, noon is not
            Assert.IsTrue(LiveSky.IsNight(Jd(2026, 12, 15, 18), loc));
            Assert.IsFalse(LiveSky.IsNight(Jd(2026, 12, 15, 9), loc));
            // civil dusk (Sun ~ -8 deg) is not night yet: the gate is -12
            double dusk = Jd(2026, 12, 15, 15, 0);
            double alt = LiveSky.SunAltDeg(dusk, 41.0, 29.0);
            Assert.That(alt, Is.InRange(-11.9, -4.0), "test moment is in twilight");
            Assert.IsFalse(LiveSky.IsNight(dusk, loc));

            // the next nightfall from noon: the -12 deg crossing, to the minute
            double? nf = LiveSky.NextNightfall(Jd(2026, 12, 15, 9), loc);
            Assert.IsNotNull(nf);
            Assert.Greater(LiveSky.SunAltDeg(nf.Value - 1.0 / 1440.0, 41.0, 29.0), LiveSky.GateSunAltDeg);
            Assert.Less(LiveSky.SunAltDeg(nf.Value + 1.0 / 1440.0, 41.0, 29.0), LiveSky.GateSunAltDeg);
            var local = loc.JdUtToLocal(nf.Value);
            // Istanbul keeps UTC+3 all year: sunset ~17:37, Sun at -12 deg ~18:42 local in mid-December
            Assert.AreEqual(18, local.Hour, "got " + local);
            Assert.That(local.Minute, Is.InRange(35, 50), "got " + local);
            Assert.AreEqual("Night falls at " + local.ToString("HH:mm"), LiveSky.NightFallsText(local));
            Assert.AreEqual("Night falls at 17:12", LiveSky.NightFallsText(new DateTime(2026, 12, 15, 17, 12, 30)));
            // at night it is now
            Assert.AreEqual(Jd(2026, 12, 15, 18), LiveSky.NextNightfall(Jd(2026, 12, 15, 18), loc).Value, 1e-9);

            // dawn closes it: the Sun past -12 deg
            Assert.IsTrue(LiveSky.ShouldExit(Jd(2026, 12, 16, 4, 30), loc), "07:30 local: the Sun is past -12 again (~07:17)");
            Assert.IsFalse(LiveSky.ShouldExit(Jd(2026, 12, 16, 1), loc));

            // no night in Svalbard's summer
            var north = LiveSky.LocationFor(WithSpot(78.2, 15.6, SkyChoice.Village), null, 1.0);
            Assert.IsNull(LiveSky.NextNightfall(Jd(2026, 6, 21, 12), north));
        }

        [Test]
        public void LocationLockedFor30Days()
        {
            var p = new PlayerProgress();
            Assert.AreEqual(SpotRule.FirstPick, LiveSky.Rule(p, T0, out _));
            Assert.IsTrue(LiveSky.SetSpot(p, 41.0, 29.0, SkyChoice.CityCentre, T0));
            Assert.AreEqual(T0, p.LiveSpotSetUtc);
            Assert.AreEqual(0, p.LiveSpotMoves, "the first pick is not a move");

            Assert.AreEqual(SpotRule.Wait, LiveSky.Rule(p, T0.AddDays(18), out int left));
            Assert.AreEqual(12, left);
            Assert.AreEqual("You can move again in 12 days.", LiveSky.MoveAgainText(left));
            Assert.AreEqual("You can move again in 1 day.", LiveSky.MoveAgainText(1));
            Assert.AreEqual(SpotRule.Wait, LiveSky.Rule(p, T0.AddDays(29.5), out left));
            Assert.AreEqual(1, left, "rounded up");
            Assert.IsFalse(LiveSky.SetSpot(p, 52.5, 13.4, SkyChoice.DarkCountryside, T0.AddDays(18)), "locked for 30 days");
            Assert.AreEqual(41.0, p.LiveSpot.LatDeg);
            Assert.AreEqual(SkyChoice.CityCentre, p.LiveSpot.Sky);

            var t30 = T0.AddDays(30);
            Assert.AreEqual(SpotRule.MoveAllowed, LiveSky.Rule(p, t30, out _));
            Assert.IsTrue(LiveSky.SetSpot(p, 52.5, 13.4, SkyChoice.DarkCountryside, t30));
            Assert.AreEqual(52.5, p.LiveSpot.LatDeg);
            Assert.AreEqual(6.6, p.LiveSkyNelm);
            Assert.AreEqual(1, p.LiveSpotMoves);
            Assert.AreEqual(t30, p.LiveSpotSetUtc);

            // one move only: then it stays, however long after
            Assert.AreEqual(SpotRule.Locked, LiveSky.Rule(p, t30.AddDays(400), out _));
            Assert.IsFalse(LiveSky.SetSpot(p, 0, 0, SkyChoice.Village, t30.AddDays(400)));
            Assert.AreEqual(52.5, p.LiveSpot.LatDeg);

            // survives the save
            var back = SaveGame.FromJson(SaveGame.ToJson(p));
            Assert.AreEqual(SpotRule.Locked, LiveSky.Rule(back, t30.AddDays(1), out _));
            Assert.AreEqual(t30, back.LiveSpotSetUtc.Value.ToUniversalTime());
        }

        [Test]
        public void RoundedTo0p1()
        {
            var p = WithSpot(41.0263, 28.9741, SkyChoice.Suburb);
            Assert.AreEqual(41.0, p.LiveSpot.LatDeg);
            Assert.AreEqual(29.0, p.LiveSpot.LonDegEast);

            p = WithSpot(-33.86882, 151.20929, SkyChoice.Suburb);
            Assert.AreEqual(-33.9, p.LiveSpot.LatDeg, 1e-12);
            Assert.AreEqual(151.2, p.LiveSpot.LonDegEast, 1e-12);

            Assert.AreEqual(-170.0, WithSpot(10, 190.04, SkyChoice.Suburb).LiveSpot.LonDegEast, 1e-12, "wrapped");
            Assert.AreEqual(-180.0, WithSpot(10, 179.97, SkyChoice.Suburb).LiveSpot.LonDegEast, 1e-12, "180 E is 180 W");
            Assert.AreEqual(89.9, WithSpot(95, 0, SkyChoice.Suburb).LiveSpot.LatDeg, 1e-12, "clamped off the pole");
            Assert.AreEqual(0.1, LiveSky.Round01(0.05), 1e-12);
            Assert.AreEqual(-0.1, LiveSky.Round01(-0.05), 1e-12);

            // the save holds exactly the rounded numbers, nothing finer
            p = WithSpot(41.0263, 28.9741, SkyChoice.Suburb);
            string json = SaveGame.ToJson(p);
            StringAssert.Contains("\"LatDeg\": 41.0", json);
            StringAssert.Contains("\"LonDegEast\": 29.0", json);
            StringAssert.DoesNotContain("41.026", json);
            StringAssert.DoesNotContain("28.974", json);
            var back = SaveGame.FromJson(json);
            Assert.AreEqual(41.0, back.LiveSpot.LatDeg);
            Assert.AreEqual(SkyChoice.Suburb, back.LiveSpot.Sky);

            // the Live sky location carries the rounded spot
            var loc = LiveSky.LocationFor(back, Db().LiveHome, 3.0);
            Assert.AreEqual(41.0, loc.LatDeg);
            Assert.AreEqual(29.0, loc.LonDegEast);
            Assert.AreEqual(LiveSky.LocationId, loc.Id);
        }

        [Test]
        public void SkyChoiceSetsNelm()
        {
            Assert.AreEqual(3.0, LiveSky.Nelm(SkyChoice.CityCentre));
            Assert.AreEqual(4.5, LiveSky.Nelm(SkyChoice.Suburb));
            Assert.AreEqual(5.8, LiveSky.Nelm(SkyChoice.Village));
            Assert.AreEqual(6.6, LiveSky.Nelm(SkyChoice.DarkCountryside));
            Assert.AreEqual("Dark countryside", LiveSky.ChoiceName(SkyChoice.DarkCountryside));

            var db = Db();
            var stars = StarCatalog.LoadCsv(new StringReader(File.ReadAllText(Path.Combine(TestPaths.DataDir, "bsc5.csv"))));
            var sky = new SkyModel(stars);
            // a moonless night: 2026-12-09 ~ new Moon; 22:00 UTC at 41 N 29 E
            double jd = Jd(2026, 12, 9, 22);
            double prev = 0;
            foreach (SkyChoice c in Enum.GetValues(typeof(SkyChoice)))
            {
                var p = WithSpot(41.0, 29.0, c);
                Assert.AreEqual(LiveSky.Nelm(c), p.LiveSkyNelm);
                var loc = LiveSky.LocationFor(p, db.LiveHome, 3.0);
                Assert.AreEqual(LiveSky.Nelm(c), loc.BaseNelm);
                var snap = sky.At(jd, loc);
                Assert.Greater(snap.EffectiveNelm, prev, c + " is darker than the sky before it");
                Assert.AreEqual(LiveSky.Nelm(c), snap.EffectiveNelm, 0.35, c + ": no Moon, no Sun");
                prev = snap.EffectiveNelm;
            }
        }

        private static LogEntry Entry(params string[] locations)
        {
            var e = new LogEntry { Number = 1, BodyId = "planet:jupiter" };
            foreach (var l in locations) e.Observations.Add(new Observation { LocationId = l });
            return e;
        }

        [Test]
        public void NoMoneyInLiveSky()
        {
            var db = Db();
            // event sightings: the word, no money now
            var p = new PlayerProgress { Money = 100 };
            var point = new SatellitePoint { LogId = "satellite:station", Name = "Halden Station" };
            var r = SatelliteSighting.Record(p, db, point, Jd(2026, 12, 15, 18), LiveSky.LocationId, true);
            Assert.IsTrue(r.NewWord);
            Assert.AreEqual(0, r.MoneyDelta);
            Assert.AreEqual(100, p.Money);
            Assert.AreEqual(0, p.Reputation);
            Assert.IsTrue(p.KnownWords.Contains(EventWords.Satellite));
            Assert.AreEqual(0, LiveSky.Money(250, true));
            Assert.AreEqual(250, LiveSky.Money(250, false));
            Assert.AreEqual("Live sky: no money.", LiveSky.NoMoneyText);
        }

        [Test]
        public void RewardRuleFollowsTheEntry()
        {
            // a Live-only entry: no money and no reputation, either way, wherever the report is filed
            var live = Entry(LiveSky.LocationId, LiveSky.LocationId);
            var p = new PlayerProgress { Money = 40, Reputation = 3 };
            var newWord = new ReportResult { Verdict = Verdict.NewWord, NewWord = "Planet", MoneyDelta = 150 };
            LiveSky.ApplyRewardRule(newWord, live, p);
            Assert.AreEqual(0, newWord.MoneyDelta);
            ReportJudge.Apply(newWord, p);
            Assert.AreEqual(40, p.Money);
            Assert.IsTrue(p.KnownWords.Contains("Planet"), "the word is learned");
            Assert.AreEqual(150, p.PendingCareerRewards[LiveSky.WordKey("Planet")], "its money waits for the career");
            var wrong = new ReportResult { Verdict = Verdict.Wrong };
            LiveSky.ApplyRewardRule(wrong, live, p);
            Assert.AreEqual(0, wrong.MoneyDelta, "no money");
            Assert.AreEqual(0, wrong.ReputationDelta, "no reputation change");
            var partial = new ReportResult { Verdict = Verdict.Partial };
            LiveSky.ApplyRewardRule(partial, live, p);
            Assert.AreEqual(0, partial.MoneyDelta);
            var correct = new ReportResult { Verdict = Verdict.Correct, MoneyDelta = 300, DiscoveredId = "planet:jupiter" };
            LiveSky.ApplyRewardRule(correct, live, p);
            Assert.AreEqual(0, correct.MoneyDelta);
            Assert.AreEqual(300, p.PendingCareerRewards[LiveSky.DiscoveryKey("planet:jupiter")]);

            // an entry with a career observation pays as usual: the result passes through unchanged (also when filed in Live sky)
            var career = Entry(LiveSky.LocationId, "istanbul_street");
            var pay = new ReportResult { Verdict = Verdict.Correct, MoneyDelta = 150, ReputationDelta = 1, DiscoveredId = "planet:jupiter" };
            LiveSky.ApplyRewardRule(pay, career, p);
            Assert.AreEqual(150, pay.MoneyDelta);
            Assert.AreEqual(1, pay.ReputationDelta);
            var miss = new ReportResult { Verdict = Verdict.Wrong };
            LiveSky.ApplyRewardRule(miss, Entry("alqueva"), p);
            Assert.AreEqual(0, miss.MoneyDelta, "a miss costs nothing, in the career too");
            Assert.AreEqual(0, miss.ReputationDelta);
        }

        [Test]
        public void LiveFirstFindsArePaidAtTheFirstCareerFind()
        {
            var db = Db();
            var p = new PlayerProgress { Money = 0 };
            int satReward = db.Kind(EventWords.Satellite).FirstFindReward;
            int meteorReward = db.Kind(EventWords.Meteor).FirstFindReward;
            Assert.Greater(satReward, 0);

            // satellite: taught in Live sky, paid with the first career satellite
            SatelliteSighting.Record(p, db, new SatellitePoint { LogId = "satellite:a", Name = "A" }, Jd(2026, 12, 15, 18), LiveSky.LocationId, true);
            Assert.AreEqual(0, p.Money);
            var again = SatelliteSighting.Record(p, db, new SatellitePoint { LogId = "satellite:b", Name = "B" }, Jd(2026, 12, 15, 19), LiveSky.LocationId, true);
            Assert.AreEqual(0, again.MoneyDelta, "a second Live one pays nothing either");
            var career = SatelliteSighting.Record(p, db, new SatellitePoint { LogId = "satellite:c", Name = "C" }, Jd(2027, 1, 2, 18), "alqueva", false);
            Assert.IsFalse(career.NewWord);
            Assert.AreEqual(satReward, career.MoneyDelta);
            Assert.AreEqual(satReward, p.Money);
            var later = SatelliteSighting.Record(p, db, new SatellitePoint { LogId = "satellite:d", Name = "D" }, Jd(2027, 1, 3, 18), "alqueva", false);
            Assert.AreEqual(0, later.MoneyDelta, "paid once");

            // meteor: the same
            MeteorSighting.Record(p, db, new Meteor { Index = 1 }, 100, LiveSky.LocationId, true);
            Assert.AreEqual(satReward, p.Money);
            var m = MeteorSighting.Record(p, db, new Meteor { Index = 4 }, 200, "alqueva", false);
            Assert.AreEqual(meteorReward, m.MoneyDelta);
            Assert.AreEqual(satReward + meteorReward, p.Money);

            // a report word / discovery from a Live-only entry: paid when that kind / that body is logged in the career
            LiveSky.Defer(p, LiveSky.WordKey("Planet"), 150);
            LiveSky.Defer(p, LiveSky.DiscoveryKey("planet:jupiter"), 300);
            int before = p.Money;
            Assert.AreEqual(0, LiveSky.PayOnCareerLog(p, db, "hr:2491"), "a star pays nothing for Planet");
            Assert.AreEqual(150, LiveSky.PayOnCareerLog(p, db, "planet:mars"), "the kind Planet");
            Assert.AreEqual(300, LiveSky.PayOnCareerLog(p, db, "planet:jupiter"), "the discovery");
            Assert.AreEqual(0, LiveSky.PayOnCareerLog(p, db, "planet:jupiter"));
            Assert.AreEqual(before + 450, p.Money);
            Assert.AreEqual(0, p.PendingCareerRewards.Count);
            Assert.AreEqual(0, p.Reputation);

            // kept across a save
            LiveSky.Defer(p, LiveSky.ShowerKey("geminids"), MeteorSighting.ShowerReward);
            var back = SaveGame.FromJson(SaveGame.ToJson(p));
            Assert.AreEqual(MeteorSighting.ShowerReward, back.PendingCareerRewards[LiveSky.ShowerKey("geminids")]);
        }

        [Test]
        public void ChartTries_NeverResetBySwitchingModes()
        {
            var db = Db();
            var stars = StarCatalog.LoadCsv(new StringReader(File.ReadAllText(Path.Combine(TestPaths.DataDir, "bsc5.csv"))));
            var street = db.Location("istanbul_street");
            var p = new PlayerProgress { JdUt = street.LocalToJdUt(new DateTime(2026, 12, 15, 21, 0, 0)) };
            var far = new Equatorial(0, -80);
            double liveNow = Jd(2027, 2, 1, 20);

            // a career entry: 3 misses tonight in the career; Live sky (another night on the real clock) gives none back
            var e = Entry("istanbul_street");
            e.Observations[0].TruePosition = new Equatorial(100, 20);
            for (int i = 0; i < 3; i++)
                StarChart.Click(e, far, p, db, stars, LiveSky.ChartNight(e, p, street, liveNow, 3.0));
            Assert.AreEqual(0, StarChart.TriesLeft(e, LiveSky.ChartNight(e, p, street, liveNow, 3.0)));
            Assert.AreEqual(0, StarChart.TriesLeft(e, LiveSky.ChartNight(e, p, street, liveNow + 1.0, 3.0)), "a new real night is not a new career night");
            p.JdUt += 1.0;
            Assert.AreEqual(3, StarChart.TriesLeft(e, LiveSky.ChartNight(e, p, street, liveNow, 3.0)), "the next career night");

            // a Live-only entry: misses on the Live night; skipping career nights gives none back
            var l = Entry(LiveSky.LocationId);
            l.Observations[0].TruePosition = new Equatorial(100, 20);
            for (int i = 0; i < 3; i++)
                StarChart.Click(l, far, p, db, stars, LiveSky.ChartNight(l, p, street, liveNow, 3.0));
            p.JdUt += 2.0;
            Assert.AreEqual(0, StarChart.TriesLeft(l, LiveSky.ChartNight(l, p, street, liveNow + 0.1, 3.0)), "career skips don't help");
            Assert.AreEqual(3, StarChart.TriesLeft(l, LiveSky.ChartNight(l, p, street, liveNow + 1.0, 3.0)), "the next real night");
        }

        [Test]
        public void MeteorNotes_LiveAndCareerKeptApart()
        {
            var db = Db();
            var p = new PlayerProgress();
            MeteorSighting.Record(p, db, new Meteor { Index = 1 }, 500, "alqueva", false);
            MeteorSighting.Record(p, db, new Meteor { Index = 2 }, 500, "alqueva", false);
            MeteorSighting.Record(p, db, new Meteor { Index = 1 }, 900, LiveSky.LocationId, true);
            Assert.AreEqual(2, MeteorSighting.NotesFor(p, 500, "alqueva").Count, "Live sky does not wipe the career's notes");
            Assert.AreEqual(1, MeteorSighting.NotesFor(p, 900, LiveSky.LocationId).Count, "same index, other mode: noted");
            MeteorSighting.Record(p, db, new Meteor { Index = 3 }, 500, "alqueva", false);
            Assert.AreEqual(1, MeteorSighting.NotesFor(p, 900, LiveSky.LocationId).Count, "and the career keeps Live sky's");
            MeteorSighting.Record(p, db, new Meteor { Index = 5 }, 501, "alqueva", false);
            Assert.AreEqual(0, MeteorSighting.NotesFor(p, 500, "alqueva").Count, "a new career night still drops the old one");
        }

        [Test]
        public void HomeViewTemplate_OpenHorizonAndScopeStand()
        {
            var home = Db().LiveHome;
            Assert.IsNotNull(home);
            Assert.AreEqual(360, home.HorizonMaskDeg.Length, "a 1 deg mask");
            Assert.LessOrEqual(home.HorizonMaskDeg.Max(), 5.0, "open horizon: roofline <= 5 deg");
            Assert.Greater(home.HorizonMaskDeg.Min(), 0.0);
            Assert.IsNotNull(home.ScopeStand);
            Assert.IsNull(Db().Location(LiveSky.LocationId), "the home view is not a career location");
        }

        [Test]
        public void OldSaveHasNoSpot()
        {
            var p = SaveGame.FromJson("{\"Money\": 10, \"LocationId\": \"istanbul_street\", \"JdUt\": 2461390.5}");
            Assert.IsNull(p.LiveSpot);
            Assert.AreEqual(0.0, p.LiveSkyNelm);
            Assert.IsNull(p.LiveSpotSetUtc);
            Assert.AreEqual(SpotRule.FirstPick, LiveSky.Rule(p, T0, out _));
            Assert.IsNull(LiveSky.LocationFor(p, null, 0));
            Assert.IsNotNull(p.PendingCareerRewards);
            Assert.AreEqual(0, p.PendingCareerRewards.Count);
            var q = SaveGame.FromJson("{\"Money\": 10, \"PendingCareerRewards\": null}");
            Assert.IsNotNull(q.PendingCareerRewards);
        }
    }
}
