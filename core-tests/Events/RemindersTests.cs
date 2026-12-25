using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace StarDiscovery.Core.Tests
{
    /// <summary>Almanac reminders: set and saved with a copy of the row, fired 10 min before the start, worded at fire time.</summary>
    public class RemindersTests
    {
        private const double Minute = 1.0 / 1440.0;
        private const double S = 2461000.25; // an arbitrary start
        private const string Here = "istanbul", There = "elsewhere";

        private static ContentDb Db() => LookLineContentTests.Db();

        private static AlmanacEntry Pass(string id = "pass:sat:halden:1", double start = S, double az = 270.0) => new AlmanacEntry
        {
            Id = id, Kind = AlmanacKind.StationPass, Title = "Station passes", BodyIds = new[] { "sat:halden" },
            AzDeg = az, EndAzDeg = 90.0, JdUt = start, EndJdUt = start + 5 * Minute, LogJdUt = start + Minute, Line = "a line",
        };

        private static PlayerProgress Player(GameMode m = GameMode.Normal) => new PlayerProgress { Mode = m };

        [Test]
        public void ToggleOnAndOff()
        {
            var p = Player();
            Assert.IsFalse(Reminders.IsSet(p, "pass:sat:halden:1", Here));
            Assert.IsTrue(Reminders.Toggle(p, Pass(), Here));
            Assert.IsTrue(Reminders.IsSet(p, "pass:sat:halden:1", Here));

            // the saved copy keeps the Almanac row's times, kind and bodies (NaN azimuths too)
            var e = Pass(az: double.NaN);
            e.Id = "pass:sat:halden:2";
            Reminders.Toggle(p, e, Here);
            var q = SaveGame.FromJson(SaveGame.ToJson(p));
            Assert.AreEqual(2, q.Reminders.Count);
            var r = q.Reminders.Single(x => x.Id == "pass:sat:halden:1");
            Assert.AreEqual(Here, r.LocationId);
            Assert.AreEqual(S, r.Event.JdUt);
            Assert.AreEqual(S + 5 * Minute, r.Event.EndJdUt);
            Assert.AreEqual(S + Minute, r.Event.LogJdUt);
            Assert.AreEqual(AlmanacKind.StationPass, r.Event.Kind);
            CollectionAssert.AreEqual(new[] { "sat:halden" }, r.Event.BodyIds);
            Assert.AreEqual(270.0, r.Event.AzDeg);
            Assert.AreEqual(90.0, r.Event.EndAzDeg);
            Assert.IsTrue(double.IsNaN(q.Reminders.Single(x => x.Id == "pass:sat:halden:2").Event.AzDeg));

            Assert.IsFalse(Reminders.Toggle(p, Pass(), Here));
            Assert.IsFalse(Reminders.IsSet(p, "pass:sat:halden:1", Here));
            Assert.AreEqual(1, p.Reminders.Count);
        }

        [Test]
        public void ToggleStoresACopy()
        {
            var p = Player();
            var e = Pass();
            Reminders.Toggle(p, e, Here);
            e.JdUt += 1;
            Assert.AreEqual(S, p.Reminders[0].Event.JdUt);
        }

        [Test]
        public void FiresTenMinutesBefore()
        {
            var p = Player();
            Reminders.Toggle(p, Pass(), Here);
            Assert.AreEqual(0, Reminders.Due(p, Here, S - 11 * Minute).Count);
            Assert.AreEqual(1, Reminders.Due(p, Here, S - 10 * Minute).Count);
            Assert.AreEqual(0, Reminders.Due(p, Here, S - 9 * Minute).Count);
            Assert.IsTrue(p.Reminders[0].Fired);
        }

        [Test]
        public void JumpLandingInsideStillFires()
        {
            var p = Player();
            Reminders.Toggle(p, Pass(), Here);
            var due = Reminders.Due(p, Here, S + 2 * Minute);
            Assert.AreEqual(1, due.Count);
            Assert.AreEqual("Station passes now, west.", Reminders.NoticeText(due[0], S + 2 * Minute, GameMode.Normal, p, Db()));
        }

        [Test]
        public void JumpPastTheEndIsDropped()
        {
            var p = Player();
            Reminders.Toggle(p, Pass(), Here);
            Assert.AreEqual(0, Reminders.Due(p, Here, S + 5 * Minute + Minute).Count);
        }

        [Test]
        public void SeveralInOrder()
        {
            var p = Player();
            Reminders.Toggle(p, Pass("b", S + 3 * Minute), Here);
            Reminders.Toggle(p, Pass("a", S), Here);
            var due = Reminders.Due(p, Here, S + Minute);
            CollectionAssert.AreEqual(new[] { "a", "b" }, due.Select(r => r.Id).ToArray());
        }

        [Test]
        public void OtherPlaceDoesNotFire()
        {
            var p = Player();
            Reminders.Toggle(p, Pass(), Here);
            Assert.AreEqual(0, Reminders.Due(p, There, S).Count);
            Assert.IsFalse(p.Reminders[0].Fired);
            Assert.IsNull(Reminders.NextFire(p, There, S - 1, S + 1));
        }

        [Test]
        public void NextFireIsFirstInsideTheJump()
        {
            var p = Player();
            double t1 = S, t2 = S + 30 * Minute;
            Reminders.Toggle(p, Pass("one", t1), Here);
            Reminders.Toggle(p, Pass("two", t2), Here);
            double f1 = t1 - Reminders.LeadDays, f2 = t2 - Reminders.LeadDays;

            Assert.AreEqual(f1, Reminders.NextFire(p, Here, f1 - Minute, f2 + Minute));
            Assert.AreEqual(f2, Reminders.NextFire(p, Here, f1, f2 + Minute));
            Assert.IsNull(Reminders.NextFire(p, Here, f1 - 2 * Minute, f1 - Minute), "to < T1");
            Assert.IsNull(Reminders.NextFire(p, Here, f2, f2 + Minute), "from is exclusive");

            p.Reminders.Single(r => r.Id == "one").Fired = true;
            Assert.AreEqual(f2, Reminders.NextFire(p, Here, f1 - Minute, f2 + Minute), "Fired skipped");
        }

        [Test]
        public void NoticeTexts()
        {
            var p = Player();
            Reminders.Toggle(p, Pass(), Here);
            var r = p.Reminders[0];
            var c = Db();
            Assert.AreEqual("Station passes in 10 min, west.", Reminders.NoticeText(r, S - 10 * Minute, GameMode.Normal, p, c));
            Assert.AreEqual("Station passes in 10 min, west.", Reminders.NoticeText(r, S - 9.5 * Minute, GameMode.Normal, p, c));
            Assert.AreEqual("Station passes in 1 min, west.", Reminders.NoticeText(r, S - 0.2 * Minute, GameMode.Normal, p, c));

            var e = Pass(az: double.NaN);
            e.Id = "noaz";
            Reminders.Toggle(p, e, Here);
            Assert.AreEqual("Station passes in 10 min.", Reminders.NoticeText(p.Reminders[1], S - 10 * Minute, GameMode.Normal, p, c));
            Assert.AreEqual("Station passes now.", Reminders.NoticeText(p.Reminders[1], S, GameMode.Normal, p, c));
        }

        [Test]
        public void ReminderTitleFollowsModeAtFire()
        {
            var p = Player(GameMode.Easy);
            var e = new AlmanacEntry { Id = "meet:moon:planet:mars:1", Kind = AlmanacKind.Meeting, BodyIds = new[] { "moon", "planet:mars" }, AzDeg = 180, JdUt = S, EndJdUt = S + 60 * Minute };
            Reminders.Toggle(p, e, Here);
            var r = p.Reminders[0];
            var c = Db();
            p.Mode = GameMode.Normal; // Mars is not known
            Assert.AreEqual("The Moon has a red neighbour in 10 min, south.", Reminders.NoticeText(r, S - 10 * Minute, GameMode.Normal, p, c));
            Assert.IsNull(Reminders.NoticeText(r, S - 10 * Minute, GameMode.Hard, p, c));
            StringAssert.StartsWith("The Moon is next to Mars", Reminders.NoticeText(r, S - 10 * Minute, GameMode.Easy, p, c));
        }

        [Test]
        public void PruneByOwnClock()
        {
            var p = Player();
            Reminders.Toggle(p, Pass("career", S), Here);
            Reminders.Toggle(p, Pass("live", S), LiveSky.LocationId);
            double after = S + 10 * Minute, before = S - 1;

            Reminders.Prune(p, after, before); // career clock past the end, live clock not
            CollectionAssert.AreEqual(new[] { "live" }, p.Reminders.Select(r => r.Id).ToArray());
            Reminders.Prune(p, after, after);
            Assert.AreEqual(0, p.Reminders.Count);
        }

        [Test]
        public void OldSaveLoadsWithoutReminders()
        {
            var json = SaveGame.ToJson(Player());
            var o = Newtonsoft.Json.Linq.JObject.Parse(json);
            o.Remove("Reminders");
            Assert.AreEqual(0, SaveGame.FromJson(o.ToString()).Reminders.Count);
            o["Reminders"] = Newtonsoft.Json.Linq.JValue.CreateNull();
            Assert.AreEqual(0, SaveGame.FromJson(o.ToString()).Reminders.Count);
            Assert.AreEqual(0, new PlayerProgress().Reminders.Count);
        }
    }
}
