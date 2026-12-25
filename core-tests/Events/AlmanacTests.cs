using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;

namespace StarDiscovery.Core.Tests
{
    /// <summary>
    /// The Almanac lists eclipses only when the body is above the location's horizon and mask during them.
    /// Contacts (Eclipses, checked against NASA in EclipseTests): 2026-03-03 total U1-U4 09:50-13:18 UT (Moon below
    /// Istanbul's horizon); 2026-08-12 solar not visible from Istanbul (Sun set); 2026-08-28 partial U1 02:33 UT, the
    /// Moon sets at Istanbul ~03:27 UT, low in the west; 2027-08-02 partial from Istanbul 08:27-10:51 UT.
    /// </summary>
    public class AlmanacTests
    {
        private static double Jd(int y, int mo, int d, int h = 0, int mi = 0) => AstroTime.JulianDay(y, mo, d + (h + mi / 60.0) / 24.0);

        // Istanbul without buildings (flat horizon), local time UTC+3.
        private static readonly Location Open = new Location { Id = "open", Name = "Open", LatDeg = 41.026, LonDegEast = 28.974, UtcOffsetHours = 3 };

        private static ContentDb Db() => ContentDb.FromJson(File.ReadAllText(Path.Combine(TestPaths.DataDir, "content.json")));

        [Test]
        public void Almanac_ListsVisibleEclipsesOnly()
        {
            var list = Almanac.Upcoming(Jd(2026, 1, 1), Open, 365);
            Assert.AreEqual(1, list.Count, string.Join("; ", list.Select(e => e.Title + " " + e.Line)));
            var e = list[0];
            Assert.AreEqual("Partial lunar eclipse", e.Title);
            Assert.AreEqual(Jd(2026, 8, 28, 2, 33), e.JdUt, 2.0 / 1440.0, "starts at the umbral contact, Moon up");
            Assert.AreEqual(Jd(2026, 8, 28, 3, 27), e.EndJdUt, 5.0 / 1440.0, "visible part ends at moonset, not at U4 (05:52 UT)");
            Assert.Less(Math.Abs(SkyModel.SolarSystem(e.EndJdUt, Open)[1].Horizontal.AltDeg), 0.1, "the Moon is on the horizon at the end");
            StringAssert.StartsWith("28 Aug 2026  05:33–06:2", e.Line);

            // the lunar eclipse of 2026-03-03 and the solar eclipse of 2026-08-12 happen, but not in Istanbul's sky
            Assert.AreEqual(2, Eclipses.LunarBetween(Jd(2026, 1, 1), Jd(2027, 1, 1)).Count);
            Assert.IsFalse(Almanac.Visible(Jd(2026, 3, 3, 11, 34), 1, Open));
        }

        [Test]
        public void Almanac_MaskHidesTheLowMoon()
        {
            var street = Db().Location("istanbul_street"); // roofs 28-40 degrees high in the west
            Assert.AreEqual(0, Almanac.Upcoming(Jd(2026, 1, 1), street, 365).Count, "the setting Moon of 2026-08-28 is behind the roofs");

            // 2028-07-06: from the open site from U1 (20:38 local, just after moonrise); the street waits for the Moon to clear the roofs
            var open = Almanac.Upcoming(Jd(2028, 7, 1), Open, 30).Single();
            var st = Almanac.Upcoming(Jd(2028, 7, 1), street, 30).Single();
            Assert.AreEqual("Partial lunar eclipse", st.Title);
            Assert.Greater(st.JdUt, open.JdUt + 1.0 / 24.0);
            Assert.AreEqual(open.EndJdUt, st.EndJdUt, 1.0 / 1440.0);
            var moon = SkyModel.SolarSystem(st.JdUt, street)[1].Horizontal;
            Assert.AreEqual(street.MaskAltAt(moon.AzDeg), moon.AltDeg, 0.2, "starts when the Moon clears the roofs");
        }

        [Test]
        public void Almanac_SolarPartialFromIstanbul2027()
        {
            var list = Almanac.Upcoming(Jd(2027, 7, 1), Open, 60);
            var e = list.Single(x => x.Title.Contains("solar"));
            Assert.AreEqual("Partial solar eclipse", e.Title);
            Assert.AreEqual(Jd(2027, 8, 2, 8, 27), e.JdUt, 2.0 / 1440.0);
            Assert.AreEqual(Jd(2027, 8, 2, 10, 51), e.EndJdUt, 2.0 / 1440.0);
            Assert.AreEqual("2 Aug 2027  11:27–13:51", e.Line);
        }

        [Test]
        public void Almanac_EclipseUnderWayIsListed_EndedIsNot()
        {
            var during = Almanac.Upcoming(Jd(2026, 8, 28, 3, 0), Open, 365);
            Assert.AreEqual("Partial lunar eclipse", during[0].Title);
            Assert.Less(during[0].JdUt, Jd(2026, 8, 28, 3, 0), "started before now");

            var after = Almanac.Upcoming(Jd(2026, 8, 28, 3, 40), Open, 365); // the Moon has set
            Assert.IsFalse(after.Any(x => x.JdUt < Jd(2026, 9, 1)));
        }

        [Test]
        public void Almanac_InTimeOrder_AndWithinTheWindow()
        {
            double from = Jd(2026, 1, 1);
            var list = Almanac.Upcoming(from, Db().Location("alqueva"), 3 * 365);
            Assert.GreaterOrEqual(list.Count, 5);
            for (int i = 1; i < list.Count; i++) Assert.LessOrEqual(list[i - 1].JdUt, list[i].JdUt);
            foreach (var e in list)
            {
                Assert.Less(e.JdUt, from + 3 * 365);
                Assert.GreaterOrEqual(e.EndJdUt, e.JdUt);
                Assert.That(e.Line.Length, Is.LessThanOrEqualTo(26), e.Line);
            }
            Assert.AreEqual(0, Almanac.Upcoming(from, Open, 0).Count);
        }

        [Test]
        public void Almanac_ExtraSourcesAreMergedInOrder()
        {
            double from = Jd(2026, 1, 1);
            Almanac.Source src = (f, loc, days) => new[]
            {
                new AlmanacEntry { Title = "Late", JdUt = f + days + 1, Line = "x" },     // outside the window
                new AlmanacEntry { Title = "Peak", JdUt = Jd(2026, 8, 13), Line = "13 Aug" },
                new AlmanacEntry { Title = "Gone", JdUt = f - 1, Line = "x" },             // already over
            };
            Almanac.Register(src);
            Almanac.Register(src); // once only
            try
            {
                var list = Almanac.Upcoming(from, Open, 365);
                CollectionAssert.AreEqual(new[] { "Peak", "Partial lunar eclipse" }, list.Select(e => e.Title).ToArray());
                Assert.AreEqual(Jd(2026, 8, 13), list[0].EndJdUt, "a single moment by default");
            }
            finally { Almanac.ExtraSources.Remove(src); }
            Assert.AreEqual(1, Almanac.Upcoming(from, Open, 365).Count);
        }

        [Test]
        public void HorizonsPerSource()
        {
            double from = Jd(2026, 1, 1);
            Almanac.Source a = (f, loc, days) => Enumerable.Range(0, days).Select(d => new AlmanacEntry { Id = "a" + d, Title = "A", JdUt = f + d + 0.5 });
            Almanac.Source b = (f, loc, days) => Enumerable.Range(0, days).Select(d => new AlmanacEntry { Id = "b" + d, Title = "B", JdUt = f + d + 0.5 });
            Almanac.Register(a);
            Almanac.Register(b, 3);
            try
            {
                var list = Almanac.Upcoming(from, Open, 365);
                Assert.AreEqual(365, list.Count(e => e.Title == "A"), "no cap: all year");
                var bs = list.Where(e => e.Title == "B").ToList();
                Assert.AreEqual(3, bs.Count);
                Assert.That(bs.All(e => e.JdUt < from + 3));
                Assert.AreEqual(2, Almanac.Upcoming(from, Open, 2).Count(e => e.Title == "B"), "asked for less than the cap");
                Almanac.Register(b);
                Assert.AreEqual(3, Almanac.Upcoming(from, Open, 365).Count(e => e.Title == "B"), "a plain Register keeps the cap");
                Assert.AreEqual(0, Almanac.Upcoming(from, Open, 365, x => x == a).Count(e => e.Title == "B"), "only the sources asked for");
            }
            finally { Almanac.ExtraSources.Remove(a); Almanac.ExtraSources.Remove(b); }
        }

        [Test]
        public void EclipseRowsCarryIdKindAndWhere()
        {
            var e = Almanac.EclipseEntries(Jd(2026, 1, 1), Open, 365).Single();
            Assert.AreEqual(AlmanacKind.Eclipse, e.Kind);
            Assert.AreEqual("eclipse:lunar:2026-08-28", e.Id);
            CollectionAssert.AreEqual(new[] { "moon" }, e.BodyIds);
            Assert.AreEqual(SkyModel.SolarSystem(e.LogJdUt, Open)[1].Horizontal.AzDeg, e.AzDeg, 1e-9);
            Assert.AreEqual("05:33", Almanac.Times(e.JdUt, e.JdUt, Open));
            StringAssert.StartsWith("05:33–06:2", Almanac.Times(e.JdUt, e.EndJdUt, Open));
            Assert.IsEmpty(new AlmanacEntry().BodyIds);
            Assert.IsNaN(new AlmanacEntry().AzDeg);
            Assert.IsNaN(new AlmanacEntry().EndAzDeg);
        }

        // As Open, with a dark-sky limit (Open's 0 shows nothing but eclipses).
        private static readonly Location Dark = new Location { Id = "dark", Name = "Dark", LatDeg = 41.026, LonDegEast = 28.974, UtcOffsetHours = 3, BaseNelm = 6.0 };

        private static List<NamedStar> Stars(ContentDb c) =>
            NamedStar.FromContent(c, StarCatalog.LoadCsv(File.OpenText(Path.Combine(TestPaths.DataDir, "bsc5.csv"))));

        private static void RemoveAllSources()
        {
            Almanac.ExtraSources.Remove(SkyEvents.AlmanacSource);
            Almanac.ExtraSources.Remove(StationPasses.AlmanacSource);
            Almanac.ExtraSources.Remove(MeteorShowers.AlmanacSource);
        }

        [Test]
        public void NewSourcesStayInTheirHorizons()
        {
            double from = Jd(2025, 12, 15);
            SkyEvents.RegisterAlmanac(Stars(Db()));
            StationPasses.RegisterAlmanac();
            MeteorShowers.RegisterAlmanac();
            try
            {
                var list = Almanac.Upcoming(from, Dark, 365);
                var late = list.Where(e => e.JdUt >= from + SkyEvents.HorizonDays).ToList();
                Assert.IsFalse(late.Any(e => e.Kind == AlmanacKind.Meeting || e.Kind == AlmanacKind.Algol || e.Kind == AlmanacKind.PlanetBest),
                    "meetings, Algol and planets at their best: 60 days");
                Assert.IsFalse(list.Any(e => e.Kind == AlmanacKind.StationPass && e.JdUt >= from + StationPasses.HorizonDays), "passes: 3 days");
                Assert.IsTrue(late.Any(e => e.Kind == AlmanacKind.Eclipse), "eclipses still all year");
                Assert.IsTrue(late.Any(e => e.Kind == AlmanacKind.Shower), "showers still all year");
                foreach (var k in new[] { AlmanacKind.Meeting, AlmanacKind.Algol, AlmanacKind.PlanetBest, AlmanacKind.StationPass })
                    Assert.IsTrue(list.Any(e => e.Kind == k), k + " rows are listed");
                var jupiter = SkyEvents.PlanetsBest(from, from + SkyEvents.HorizonDays).Single(b => b.PlanetId == "planet:jupiter"); // 2026-01-10
                var row = list.Single(e => e.Id == "best:planet:jupiter:" + MeteorShowers.NightKey(jupiter.JdUt, Dark));
                Assert.AreEqual(AlmanacKind.PlanetBest, row.Kind);
                Assert.That(jupiter.JdUt, Is.InRange(row.JdUt - 0.5, row.EndJdUt + 0.5), "on the night holding the opposition");

                Assert.That(list.All(e => !string.IsNullOrEmpty(e.Id)), "every row has an id");
                Assert.AreEqual(list.Count, list.Select(e => e.Id).Distinct().Count(), "ids are unique");
                foreach (var e in list)
                {
                    Assert.IsNotNull(e.BodyIds, e.Id);
                    if (e.Kind == AlmanacKind.Meeting) Assert.AreEqual(2, e.BodyIds.Length, e.Id);
                    if (e.Kind == AlmanacKind.Meeting || e.Kind == AlmanacKind.PlanetBest) Assert.That(double.IsFinite(e.AzDeg), e.Id);
                    if (e.Kind == AlmanacKind.Eclipse || e.Kind == AlmanacKind.Shower || e.Kind == AlmanacKind.Algol || e.Kind == AlmanacKind.StationPass)
                        Assert.That(double.IsFinite(e.AzDeg), e.Id + " has a direction");
                    if (e.Kind == AlmanacKind.StationPass) Assert.That(double.IsFinite(e.EndAzDeg), e.Id + " has an end direction");
                    if (e.Kind == AlmanacKind.Shower)
                    {
                        var s = MeteorShowers.All.Single(x => e.Id.StartsWith("shower:" + x.Id + ":"));
                        int night = int.Parse(e.Id.Substring(e.Id.LastIndexOf(':') + 1));
                        Assert.AreEqual(MeteorShowers.BestMoment(s, night, Dark).AzDeg, e.AzDeg, 1e-9);
                    }
                }
            }
            finally { RemoveAllSources(); }
        }

        [Test]
        public void AlmanacOpensQuickly()
        {
            var c = Db();
            var street = c.Location("istanbul_street");
            SkyEvents.RegisterAlmanac(Stars(c));
            StationPasses.RegisterAlmanac();
            MeteorShowers.RegisterAlmanac();
            try
            {
                var watch = System.Diagnostics.Stopwatch.StartNew();
                var list = Almanac.Upcoming(Jd(2026, 12, 1), street, 365);
                watch.Stop();
                Assert.Greater(list.Count, 0);
                Assert.Less(watch.Elapsed.TotalSeconds, 3.0, list.Count + " rows");
            }
            finally { RemoveAllSources(); }
        }

        [Test]
        public void OldSaveLoadsWithoutPlan3Fields()
        {
            // A save written before Plan 3 (no almanac, no Live sky fields).
            const string old = "{\"Money\":350,\"Reputation\":2,\"KnownWords\":[\"Moon\"],\"KnownNames\":[\"Sun\",\"Moon\"],\"Discovered\":[\"moon\"],"
                + "\"Owned\":[\"istanbul_street\",\"scope_50\",\"ep_25\",\"ep_10\"],\"LocationId\":\"istanbul_street\",\"TelescopeId\":\"scope_50\","
                + "\"EyepieceId\":\"ep_25\",\"SolarFilterOn\":false,\"Logbook\":{\"Entries\":[]},\"JdUt\":2461390.25,\"TutorialStep\":6,"
                + "\"ChartCentre\":null,\"Focus\":{},\"SeenFlipTip\":true}";
            var p = SaveGame.FromJson(old);
            Assert.AreEqual(350, p.Money);
            Assert.AreEqual(2461390.25, p.JdUt);
            Assert.IsFalse(p.Owned.Contains("book_almanac"));
            var c = Db();
            Assert.AreEqual(BuyResult.Ok, Shop.Buy("book_almanac", p, c));
            Assert.AreEqual(50, p.Money);
            Assert.IsTrue(SaveGame.FromJson(SaveGame.ToJson(p)).Owned.Contains("book_almanac"));
        }
    }
}
