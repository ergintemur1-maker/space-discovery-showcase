using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;

namespace StarDiscovery.Core.Tests
{
    /// <summary>
    /// Plan 6 final fix wave: the Almanac sees the sky through the best telescope owned (ruling R11), reminders are kept
    /// per place, station passes have the same start (and id) from any scan start, and Tonight's card is seen once per
    /// night per place.
    /// </summary>
    public class FinalFixTests
    {
        private const double Hour = 1.0 / 24.0, Minute = 1.0 / 1440.0;

        private static ContentDb Db() => LookLineContentTests.Db();
        private static StarCatalog _cat;
        private static List<NamedStar> _stars;
        private static StarCatalog Cat() => _cat ??= StarCatalog.LoadCsv(File.OpenText(Path.Combine(TestPaths.DataDir, "bsc5.csv")));
        private static List<NamedStar> Stars() => _stars ??= NamedStar.FromContent(Db(), Cat());

        private static double Jd(int y, int mo, int d, int h = 0) => AstroTime.JulianDay(y, mo, d + h / 24.0);

        /// <summary>A new career player (the starter telescope owned).</summary>
        private static PlayerProgress Starter() => NewGame.Create(Db());

        // ---- 1. ruling R11: the Almanac uses the best telescope owned, like Tonight ----

        /// <summary>
        /// From the Istanbul street with the starter telescope, a night on which Tonight lists Algol's dip also has an
        /// Algol row in the Almanac (to the naked eye Algol at its faintest is fainter than the street sky shows).
        /// </summary>
        [Test]
        public void AlmanacListsAlgolWhenTonightDoes()
        {
            var c = Db();
            var street = c.Location("istanbul_street");
            var p = Starter();
            Assert.Greater(Tonight.BestApertureMm(p, c), 0.0, "the starter telescope");
            int first = MeteorShowers.NightKey(Jd(2026, 12, 15, 12), street);
            int night = -1;
            TonightItem algol = null;
            for (int n = first; n < first + 30 && algol == null; n++)
            {
                double dusk = MeteorShowers.DarkPart(n, street).Start + 10 * Minute;
                algol = Tonight.Build(dusk, street, p, c, Stars(), null).FirstOrDefault(i => i.Kind == TonightKind.Algol);
                if (algol != null) night = n;
            }
            Assert.IsNotNull(algol, "Tonight lists Algol from the street within a month");
            TestContext.Out.WriteLine("Algol on Tonight: " + street.JdUtToLocal(algol.JdUt).ToString("dd MMM yyyy HH:mm") + " · "
                + EventLines.TonightRow(algol, GameMode.Easy, p, c, street));

            double from = MeteorShowers.NightStartJdUt(night, street);
            string id = "algol:" + night.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var previous = SkyEvents.BestApertureMm;
            SkyEvents.RegisterAlmanac(Stars()); // the named stars (Algol among them)
            try
            {
                SkyEvents.BestApertureMm = null;
                Assert.IsFalse(SkyEvents.AlmanacSource(from, street, 1).Any(e => e.Id == id), "naked eye: not listed (the old Almanac)");
                SkyEvents.BestApertureMm = () => Tonight.BestApertureMm(p, c);
                var row = SkyEvents.AlmanacSource(from, street, 1).SingleOrDefault(e => e.Id == id);
                Assert.IsNotNull(row, "the Almanac lists the same dip");
                Assert.AreEqual(AlmanacKind.Algol, row.Kind);
                Assert.AreEqual(algol.StartJdUt, row.JdUt, 1e-9, "the same window");
                Assert.AreEqual(algol.EndJdUt, row.EndJdUt, 1e-9);
            }
            finally
            {
                SkyEvents.BestApertureMm = previous;
                Almanac.ExtraSources.Remove(SkyEvents.AlmanacSource);
            }
        }

        // ---- 2. a reminder belongs to its place ----

        [Test]
        public void ReminderBellPerPlace()
        {
            var p = new PlayerProgress();
            var perseids = new AlmanacEntry
            {
                Id = "shower:perseids:2461630", Kind = AlmanacKind.Shower, Title = "Perseids meteors",
                JdUt = 2461630.4, EndJdUt = 2461630.5,
            };
            Assert.IsTrue(Reminders.Toggle(p, perseids, "istanbul_street"));
            Assert.IsTrue(Reminders.IsSet(p, perseids.Id, "istanbul_street"));
            Assert.IsFalse(Reminders.IsSet(p, perseids.Id, "alqueva"), "the same shower at another place: not set there");

            Assert.IsTrue(Reminders.Toggle(p, perseids, "alqueva"), "set at Alqueva too");
            Assert.AreEqual(2, p.Reminders.Count);
            Assert.IsFalse(Reminders.Toggle(p, perseids, "alqueva"), "off at Alqueva");
            Assert.IsFalse(Reminders.IsSet(p, perseids.Id, "alqueva"));
            Assert.IsTrue(Reminders.IsSet(p, perseids.Id, "istanbul_street"), "the street's reminder stays");
            Assert.AreEqual("istanbul_street", p.Reminders.Single().LocationId);
        }

        // ---- 8. a pass has the same start and id from any scan start ----

        [Test]
        public void PassStartSameFromAnyScanStart()
        {
            var street = Db().Location("istanbul_street");
            double jd0 = Jd(2026, 12, 24, 12) - 3 * Hour;
            var a = StationPasses.Halden(jd0, jd0 + 3, street);
            Assert.GreaterOrEqual(a.Count, 2, "Halden passes in three days");
            foreach (double shift in new[] { 7.3 * Minute, 13.0 / 86400.0, 2 * Hour + 0.123 / 86400.0, 0.4 })
            {
                var b = StationPasses.Halden(jd0 + shift, jd0 + 3, street);
                int same = 0;
                foreach (var x in a.Where(x => x.StartJdUt > jd0 + shift + Minute))
                {
                    var y = b.Single(q => Math.Abs(q.StartJdUt - x.StartJdUt) < Minute);
                    Assert.AreEqual(x.StartJdUt, y.StartJdUt, 0.0, "the same start, scan shifted by " + shift);
                    Assert.AreEqual(x.EndJdUt, y.EndJdUt, 0.0, "the same end");
                    Assert.AreEqual(x.PeakJdUt, y.PeakJdUt, 0.0, "the same peak");
                    same++;
                }
                Assert.Greater(same, 0, "passes after both starts");
            }

            // the Almanac rows' ids too (from two moments of the same night)
            StationPasses.LiveStations = null;
            var r1 = StationPasses.AlmanacSource(jd0, street, 3).ToList();
            var r2 = StationPasses.AlmanacSource(jd0 + 47.7 * Minute, street, 3).ToList();
            foreach (var e in r1.Where(e => e.JdUt > jd0 + 48 * Minute))
            {
                var f = r2.Single(q => Math.Abs(q.JdUt - e.JdUt) < Minute);
                Assert.AreEqual(e.Id, f.Id);
                Assert.AreEqual(e.JdUt, f.JdUt, 0.0);
            }
        }

        // ---- 9. the card is seen once per night per place ----

        [Test]
        public void CardSeenPerPlaceStreetAlquevaStreet()
        {
            var c = Db();
            var street = c.Location("istanbul_street");
            var alqueva = c.Location("alqueva");
            var p = Starter();
            double t = street.LocalToJdUt(new DateTime(2026, 12, 15, 20, 0, 0));
            Assert.IsTrue(Tonight.ShouldShow(p, t, street));
            Tonight.MarkShown(p, t, street);
            Assert.IsFalse(Tonight.ShouldShow(p, t, street));

            double u = alqueva.LocalToJdUt(new DateTime(2026, 12, 15, 21, 0, 0)); // the same night in Portugal
            Assert.AreEqual(MeteorShowers.NightKey(t, street), MeteorShowers.NightKey(u, street), "still the street's night");
            Assert.IsTrue(Tonight.ShouldShow(p, u, alqueva), "a new place");
            Tonight.MarkShown(p, u, alqueva);

            Assert.IsFalse(Tonight.ShouldShow(p, u + Hour, street), "back at the street the same night: not again");
            Assert.IsFalse(Tonight.ShouldShow(p, u + Hour, alqueva));

            // saved and loaded; old nights are dropped as new ones come
            var back = SaveGame.FromJson(SaveGame.ToJson(p));
            Assert.IsFalse(Tonight.ShouldShow(back, u + Hour, street));
            Assert.IsFalse(Tonight.ShouldShow(back, u + Hour, alqueva));
            for (int d = 1; d <= 20; d++) Tonight.MarkShown(p, t + d, street);
            Assert.LessOrEqual(p.TonightSeen.Count, 4, "old nights pruned");
            Assert.IsTrue(Tonight.ShouldShow(p, t + 21, street), "the next night");
            Assert.IsFalse(Tonight.ShouldShow(p, t + 20, street));
        }

        /// <summary>A Live sky night (the real clock) and the career's night never prune each other.</summary>
        [Test]
        public void LiveAndCareerSeenKeptApart()
        {
            var c = Db();
            var street = c.Location("istanbul_street");
            var p = Starter();
            Assert.IsTrue(LiveSky.SetSpot(p, 41.0, 29.0, SkyChoice.Suburb, new DateTime(2026, 11, 27, 18, 0, 0, DateTimeKind.Utc)));
            var live = LiveSky.LocationFor(p, c.LiveHome, 3.0);
            double career = street.LocalToJdUt(new DateTime(2026, 12, 15, 20, 0, 0));
            double real = live.LocalToJdUt(new DateTime(2026, 11, 27, 21, 0, 0));
            Tonight.MarkShown(p, real, live); // the real night is weeks before the career's
            Tonight.MarkShown(p, career, street);
            Assert.IsFalse(Tonight.ShouldShow(p, career + Hour, street), "the career night kept");
            Assert.IsFalse(Tonight.ShouldShow(p, real + Hour, live), "the Live night kept");
        }

        [Test]
        public void OldSaveSeenNullSafe()
        {
            var o = Newtonsoft.Json.Linq.JObject.Parse(SaveGame.ToJson(new PlayerProgress()));
            o.Remove("TonightSeen");
            o["TonightSeenKey"] = "istanbul_street:2461390"; // a save from before this fix
            var p = SaveGame.FromJson(o.ToString());
            Assert.IsNotNull(p.TonightSeen);
            o["TonightSeen"] = null;
            p = SaveGame.FromJson(o.ToString());
            Assert.IsNotNull(p.TonightSeen);
            Assert.IsEmpty(p.TonightSeen);
            var street = Db().Location("istanbul_street");
            Assert.IsTrue(Tonight.ShouldShow(new PlayerProgress { TonightSeen = null }, street.LocalToJdUt(new DateTime(2026, 12, 15, 20, 0, 0)), street));
            Tonight.MarkShown(new PlayerProgress { TonightSeen = null }, 2461390.0, street); // no throw
        }
    }
}
