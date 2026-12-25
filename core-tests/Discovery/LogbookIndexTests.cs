using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace StarDiscovery.Core.Tests
{
    public class LogbookIndexTests
    {
        const double Jd0 = ReportJudgeTests.Jd0;
        const int Night = 2461000;
        const string Sirius = "hr:2491";

        static ContentDb _db;
        static ContentDb Db() => _db ??= ContentDb.FromJson(File.ReadAllText(Path.Combine(TestPaths.DataDir, "content.json")));
        static StarFacts _facts;
        static StarFacts Facts()
        {
            if (_facts != null) return _facts;
            var cat = StarCatalog.LoadCsv(File.OpenText(Path.Combine(TestPaths.DataDir, "bsc5.csv")));
            return _facts = StarFacts.Load(File.OpenText(Path.Combine(TestPaths.DataDir, "star_facts.csv")), cat);
        }

        static Observation Star(double jd = Jd0, string loc = null, double? mag = null)
        {
            var o = ReportJudgeTests.Obs(jd, null, 1, new Equatorial(101.287, -16.716), BodyType.Star, VisibleShape.Point, true, 0.0, 30, ColorClue.White, TwinkleClue.Yes, ShapeSeen.Dot);
            o.LocationId = loc; o.Magnitude = mag;
            return o;
        }

        static Observation Of(BodyType t, double jd = Jd0)
        {
            var o = Star(jd);
            o.BodyType = t;
            return o;
        }

        static List<LogRow> Rows(PlayerProgress p) => LogbookIndex.Rows(p, Db(), Facts());
        static LogRow Row(PlayerProgress p, int number) => Rows(p).Single(r => r.Number == number);

        static SatellitePoint Sat(string id, string name, double km) => new SatellitePoint { LogId = id, Name = name, HeightKm = km };

        [Test]
        public void ProvenOnRightKind()
        {
            var db = ReportJudgeTests.Db();

            var (p, _, e) = ReportJudgeTests.PlainStarCase();
            p.KnownWords.Add("Star");
            Assert.AreEqual(Verdict.Logged, ReportJudge.Submit(ReportJudgeTests.R(e, "Star", null), p, db, BodyType.Star, Night).Verdict);
            Assert.AreEqual("Star", e.ProvenKind);

            (p, _, e) = ReportJudgeTests.MarsCase(moved: true, knowPlanet: true);
            Assert.AreEqual(Verdict.Partial, ReportJudge.Submit(ReportJudgeTests.R(e, "Planet", "Venus"), p, db, BodyType.Planet, Night).Verdict);
            Assert.AreEqual("Planet", e.ProvenKind);

            (p, _, e) = ReportJudgeTests.MarsCase(moved: true, knowPlanet: true);
            Assert.AreEqual(Verdict.Correct, ReportJudge.Submit(ReportJudgeTests.R(e, "Planet", "Mars"), p, db, BodyType.Planet, Night).Verdict);
            Assert.AreEqual("Planet", e.ProvenKind);

            (p, _, e) = ReportJudgeTests.MoonCase();
            Assert.AreEqual(Verdict.NewWord, ReportJudge.Submit(ReportJudgeTests.U(e), p, db, BodyType.Moon, Night).Verdict);
            Assert.AreEqual("Moon", e.ProvenKind);

            (p, _, e) = ReportJudgeTests.MarsCase(moved: true, knowStar: true);
            Assert.AreEqual(Verdict.Wrong, ReportJudge.Submit(ReportJudgeTests.R(e, "Star", null), p, db, BodyType.Planet, Night).Verdict);
            Assert.IsNull(e.ProvenKind);

            (p, _, e) = ReportJudgeTests.MarsCase(moved: false);
            Assert.AreEqual(Verdict.NotEnoughEvidence, ReportJudge.Submit(ReportJudgeTests.U(e), p, db, BodyType.Planet, Night).Verdict);
            Assert.IsNull(e.ProvenKind);

            (p, _, e) = ReportJudgeTests.MarsCase(moved: true, knowPlanet: true);
            Assert.AreEqual(Verdict.AlreadyKnown, ReportJudge.Submit(ReportJudgeTests.U(e), p, db, BodyType.Planet, Night).Verdict);
            Assert.IsNull(e.ProvenKind);

            (p, _, e) = ReportJudgeTests.MarsCase(moved: true, knowPlanet: true);
            e.ReportMissNight = Night; e.ReportMisses = ReportTries.MaxPerNight;
            Assert.AreEqual(Verdict.NoTriesLeft, ReportJudge.Submit(ReportJudgeTests.R(e, "Planet", "Mars"), p, db, BodyType.Planet, Night).Verdict);
            Assert.IsNull(e.ProvenKind);
        }

        [Test]
        public void GroupsFollowWhatIsKnown()
        {
            var p = new PlayerProgress { Mode = GameMode.Easy };
            var star = p.Logbook.Log("hr:1234", Of(BodyType.Star));
            var r = Row(p, star.Number);
            Assert.AreEqual(LogGroup.NotIdentified, r.Group);
            Assert.IsFalse(r.Proven);
            Assert.IsFalse(r.Reported);

            p.KnownWords.Add("Star");
            ReportJudge.Submit(new Report { EntryNumber = star.Number, Word = "Star" }, p, Db(), BodyType.Star, Night);
            r = Row(p, star.Number);
            Assert.AreEqual(LogGroup.Stars, r.Group);
            Assert.IsTrue(r.Proven);
            Assert.IsTrue(r.Reported);
            Assert.IsFalse(r.Named);
            Assert.IsNull(r.Name);
            Assert.IsNull(r.LightSeconds);

            var sirius = p.Logbook.Log(Sirius, Star());
            Assert.AreEqual(LogGroup.NotIdentified, Row(p, sirius.Number).Group);
            EasyMode.Name(p, Db(), Sirius);
            r = Row(p, sirius.Number);
            Assert.AreEqual(LogGroup.Stars, r.Group);
            Assert.AreEqual("Sirius", r.Name);
            Assert.IsTrue(r.Named);
            Assert.IsNotNull(r.LightSeconds);

            var moon = p.Logbook.Log("moon", Of(BodyType.Moon));
            p.Discovered.Add("moon");
            r = Row(p, moon.Number);
            Assert.AreEqual(LogGroup.MoonSun, r.Group);
            Assert.IsTrue(r.Reported);

            var p2 = new PlayerProgress { Mode = GameMode.Easy }; // Star not learned yet: Unknown teaches it
            var sun = p2.Logbook.Log("sun", Of(BodyType.Sun));
            Assert.AreEqual(Verdict.NewWord, ReportJudge.Submit(new Report { EntryNumber = sun.Number, Word = Report.Unknown }, p2, Db(), BodyType.Sun, Night).Verdict);
            Assert.AreEqual(LogGroup.MoonSun, Row(p2, sun.Number).Group);
            Assert.IsTrue(Row(p2, sun.Number).Proven);

            var jup = p.Logbook.Log("planet:jupiter", Of(BodyType.Planet));
            Assert.AreEqual(LogGroup.NotIdentified, Row(p, jup.Number).Group);
            jup.ProvenKind = "Planet";
            Assert.AreEqual(LogGroup.Planets, Row(p, jup.Number).Group);
        }

        [Test]
        public void NothingGivenAway()
        {
            var p = new PlayerProgress();
            var e = p.Logbook.Log(Sirius, Star());
            var r = Row(p, e.Number);
            Assert.IsNull(r.Name);
            Assert.IsNull(r.LightSeconds);
            Assert.AreEqual(LogGroup.NotIdentified, r.Group);

            var rows = Rows(p);
            Assert.IsEmpty(LogbookIndex.Query(rows, new LogQuery { Search = "sirius" }));
            string n = e.Number.ToString();
            Assert.AreEqual(e.Number, LogbookIndex.Query(rows, new LogQuery { Search = "#" + n }).Single().Number);
            Assert.AreEqual(e.Number, LogbookIndex.Query(rows, new LogQuery { Search = " " + n + " " }).Single().Number);
        }

        [Test]
        public void NearbyNamesDoNotName()
        {
            var p = new PlayerProgress();
            var e = p.Logbook.Log("planet:jupiter", Of(BodyType.Planet));
            e.LearnedNames.Add("Regulus");
            p.KnownNames.Add("Regulus");
            var r = Row(p, e.Number);
            Assert.IsNull(r.Name);
            Assert.AreEqual(LogGroup.NotIdentified, r.Group);
            Assert.IsEmpty(LogbookIndex.Query(Rows(p), new LogQuery { Search = "regulus" }));
        }

        [Test]
        public void PlanetTablesDoNotName()
        {
            var p = new PlayerProgress { Money = 1000000 };
            Assert.AreEqual(BuyResult.Ok, Shop.Buy("book_planet_tables", p, Db()));
            Assert.IsTrue(p.KnownNames.Contains("Mars"), "the book teaches the planet names");
            var e = p.Logbook.Log("planet:mars", Of(BodyType.Planet));
            var r = Row(p, e.Number);
            Assert.IsNull(r.Name);
            Assert.IsFalse(r.Named);
            Assert.IsNull(r.LightSeconds);
            Assert.AreEqual(LogGroup.NotIdentified, r.Group);
            Assert.IsEmpty(LogbookIndex.Query(Rows(p), new LogQuery { Search = "mars" }));

            e.ProvenKind = "Planet"; // proven a planet, not yet which
            r = Row(p, e.Number);
            Assert.AreEqual(LogGroup.Planets, r.Group);
            Assert.AreEqual("Planet", r.ProvenKind);
            Assert.IsNull(r.Name);
            Assert.IsNull(r.LightSeconds);
            Assert.IsEmpty(LogbookIndex.Query(Rows(p), new LogQuery { Search = "mars" }));
        }

        [Test]
        public void SunAndMoonNotNamedBeforeTheyAreLearned()
        {
            var p = new PlayerProgress();
            Assert.IsTrue(p.KnownNames.Contains("Sun") && p.KnownNames.Contains("Moon"), "known from the start");
            var sun = p.Logbook.Log("sun", Of(BodyType.Sun));
            var moon = p.Logbook.Log("moon", Of(BodyType.Moon));
            foreach (var n in new[] { sun.Number, moon.Number })
            {
                var r = Row(p, n);
                Assert.IsNull(r.Name);
                Assert.IsFalse(r.Named);
                Assert.IsNull(r.LightSeconds);
                Assert.AreEqual(LogGroup.NotIdentified, r.Group);
            }
            var rows = Rows(p);
            Assert.IsEmpty(LogbookIndex.Query(rows, new LogQuery { Search = "sun" }));
            Assert.IsEmpty(LogbookIndex.Query(rows, new LogQuery { Search = "moon" }));

            // the Moon's report is its discovery: named then
            var (pm, _, em) = ReportJudgeTests.MoonCase();
            Assert.IsNull(Row(pm, em.Number).Name);
            Assert.AreEqual(Verdict.NewWord, ReportJudge.Submit(ReportJudgeTests.U(em), pm, ReportJudgeTests.Db(), BodyType.Moon, Night).Verdict);
            var m = Row(pm, em.Number);
            Assert.AreEqual("Moon", m.Name);
            Assert.AreEqual(LogGroup.MoonSun, m.Group);
            Assert.IsNotNull(m.LightSeconds);

            // a Moon discovered without this entry's report (an old save): named too
            var p2 = new PlayerProgress();
            var moon2 = p2.Logbook.Log("moon", Of(BodyType.Moon));
            p2.Discovered.Add("moon");
            Assert.AreEqual("Moon", Row(p2, moon2.Number).Name);
        }

        [Test]
        public void SunReportedIsAStarNamedSun()
        {
            var p = new PlayerProgress { Mode = GameMode.Easy }; // Star not learned yet: Unknown teaches it
            var sun = p.Logbook.Log("sun", Of(BodyType.Sun));
            Assert.IsNull(Row(p, sun.Number).Name);
            Assert.AreEqual(Verdict.NewWord, ReportJudge.Submit(new Report { EntryNumber = sun.Number, Word = Report.Unknown }, p, Db(), BodyType.Sun, Night).Verdict);
            Assert.AreEqual("Star", sun.ProvenKind);
            Assert.IsFalse(p.Discovered.Contains("sun"), "the Sun is never discovered");
            Assert.IsFalse(p.EasyNamed.Contains("sun"));
            Assert.IsEmpty(sun.LearnedNames);
            var r = Row(p, sun.Number);
            Assert.AreEqual("Star", r.ProvenKind);
            Assert.AreEqual("Sun", r.Name);
            Assert.IsTrue(r.Named);
            Assert.AreEqual(LogGroup.MoonSun, r.Group);
            Assert.AreEqual(sun.Number, LogbookIndex.Query(Rows(p), new LogQuery { Search = "sun" }).Single().Number);
        }

        [Test]
        public void StarNamesComeFromTheirOwnEntry()
        {
            // learned on a planet entry's chart: the star's own entry stays unnamed
            var p = new PlayerProgress();
            var jup = p.Logbook.Log("planet:jupiter", Of(BodyType.Planet));
            StarChart.LearnName(p, "Sirius", jup);
            var e = p.Logbook.Log(Sirius, Star());
            var r = Row(p, e.Number);
            Assert.IsNull(r.Name);
            Assert.IsNull(r.LightSeconds);
            Assert.AreEqual(LogGroup.NotIdentified, r.Group);
            Assert.IsEmpty(LogbookIndex.Query(Rows(p), new LogQuery { Search = "sirius" }));

            // proven a star, still unnamed: the row carries the proven word
            e.ProvenKind = "Star";
            r = Row(p, e.Number);
            Assert.AreEqual(LogGroup.Stars, r.Group);
            Assert.AreEqual("Star", r.ProvenKind);
            Assert.IsNull(r.Name);

            // named on its own chart
            StarChart.LearnName(p, "Sirius", e);
            r = Row(p, e.Number);
            Assert.AreEqual("Sirius", r.Name);
            Assert.IsNotNull(r.LightSeconds);
            Assert.AreEqual(LogGroup.Stars, r.Group);

            // Easy-named (EasyNamed alone, no learned name on the entry)
            var p2 = new PlayerProgress();
            var e2 = p2.Logbook.Log(Sirius, Star());
            p2.EasyNamed.Add(Sirius);
            p2.KnownNames.Add("Sirius");
            Assert.AreEqual("Sirius", Row(p2, e2.Number).Name);
            Assert.AreEqual(LogGroup.Stars, Row(p2, e2.Number).Group);

            // Easy naming as the game does it
            var p3 = new PlayerProgress();
            var e3 = p3.Logbook.Log(Sirius, Star());
            EasyMode.Name(p3, Db(), Sirius);
            Assert.AreEqual("Sirius", Row(p3, e3.Number).Name);
        }

        [Test]
        public void SightingsAreRows()
        {
            var p = new PlayerProgress();
            var res = SatelliteSighting.Record(p, Db(), Sat("satellite:station", "Space Station", 420), Jd0, "alqueva", false);
            Assert.AreEqual(420.0, res.Entry.HeightKm);
            p.Logbook.Events.Add(new EventSighting { Id = "eclipse:lunar:2026-03-03", Title = "Lunar eclipse", JdUt = Jd0 - 5, LocationId = "istanbul_street" });

            var rows = Rows(p);
            var sat = rows.Single(r => r.EventId == "satellite:station");
            Assert.AreEqual(LogGroup.Satellites, sat.Group);
            Assert.AreEqual("Space Station", sat.Name);
            Assert.AreEqual(420.0, sat.HeightKm);
            Assert.AreEqual(0.0014, sat.LightSeconds.Value, 0.0001);
            Assert.AreEqual(0, sat.Number);
            Assert.IsFalse(sat.Reported);
            var ecl = rows.Single(r => r.EventId == "eclipse:lunar:2026-03-03");
            Assert.AreEqual(LogGroup.Events, ecl.Group);
            Assert.IsNull(ecl.LightSeconds);

            Assert.AreEqual("satellite:station", LogbookIndex.Query(rows, new LogQuery { Search = "STATION" }).Single().EventId);
            Assert.AreEqual("eclipse:lunar:2026-03-03", LogbookIndex.Query(rows, new LogQuery { Search = "eclipse" }).Single().EventId);
            Assert.IsEmpty(LogbookIndex.Query(rows, new LogQuery { Search = "#1" }));
        }

        static LogRow R(int n, string name, double first, double last, double? light = null, double? mag = null, params string[] places) =>
            new LogRow { Number = n, Name = name, FirstJdUt = first, LastJdUt = last, LightSeconds = light, BestMag = mag, LocationIds = places };

        static int[] Order(List<LogRow> rows) => rows.Select(r => r.Number).ToArray();

        [Test]
        public void SortsAndPlaces()
        {
            var rows = new List<LogRow>
            {
                R(1, "Moon", 10, 30, 1.3, -12.0, "a"),
                R(2, "Sirius", 20, 20, 272000000, -1.4, "b"),
                R(3, "Mars", 5, 40, 200, 1.0, "a", "b"),
                R(4, null, 25, 25, null, null, "a"),
                R(5, "jupiter", 15, 35, 2000, -2.0, "c"),
            };
            CollectionAssert.AreEqual(new[] { 3, 5, 1, 4, 2 }, Order(LogbookIndex.Query(rows, new LogQuery { Sort = LogSort.Newest })));
            CollectionAssert.AreEqual(new[] { 3, 1, 5, 2, 4 }, Order(LogbookIndex.Query(rows, new LogQuery { Sort = LogSort.Oldest })));
            CollectionAssert.AreEqual(new[] { 5, 3, 1, 2, 4 }, Order(LogbookIndex.Query(rows, new LogQuery { Sort = LogSort.Name })));
            CollectionAssert.AreEqual(new[] { 1, 3, 5, 2, 4 }, Order(LogbookIndex.Query(rows, new LogQuery { Sort = LogSort.Nearest })));
            CollectionAssert.AreEqual(new[] { 2, 5, 3, 1, 4 }, Order(LogbookIndex.Query(rows, new LogQuery { Sort = LogSort.Farthest })));
            CollectionAssert.AreEqual(new[] { 1, 5, 2, 3, 4 }, Order(LogbookIndex.Query(rows, new LogQuery { Sort = LogSort.Brightest })));

            CollectionAssert.AreEqual(new[] { 3, 1, 4 }, Order(LogbookIndex.Query(rows, new LogQuery { LocationId = "a" })));
            CollectionAssert.AreEqual(new[] { 3, 2 }, Order(LogbookIndex.Query(rows, new LogQuery { LocationId = "b" })));
            CollectionAssert.AreEqual(new[] { "a", "b", "c" }, LogbookIndex.Places(rows));
        }

        [Test]
        public void NameSortPutsUnnamedByNumberAfterNamed()
        {
            var rows = new List<LogRow> { R(9, null, 1, 1), R(4, null, 2, 2), R(7, "Vega", 3, 3), R(2, "altair", 4, 4) };
            CollectionAssert.AreEqual(new[] { 2, 7, 4, 9 }, Order(LogbookIndex.Query(rows, new LogQuery { Sort = LogSort.Name })));
        }

        [Test]
        public void OldSaveRows()
        {
            var p = new PlayerProgress();
            p.Discovered.Add("moon");
            p.Logbook.Log("moon", Of(BodyType.Moon));
            p.Logbook.Log("hr:1234", Star());
            SatelliteSighting.Record(p, Db(), Sat("satellite:station", "Space Station", 420), Jd0, "alqueva", false);

            var j = JObject.Parse(SaveGame.ToJson(p));
            foreach (var e in (JArray)j["Logbook"]["Entries"])
            {
                ((JObject)e).Remove("ProvenKind");
                foreach (var o in (JArray)e["Observations"]) ((JObject)o).Remove("SnapshotFile");
            }
            foreach (var ev in (JArray)j["Logbook"]["Events"]) { ((JObject)ev).Remove("SnapshotFile"); ((JObject)ev).Remove("HeightKm"); }

            var loaded = SaveGame.FromJson(j.ToString());
            var rows = Rows(loaded);
            var moon = rows.Single(r => r.Number == 1);
            Assert.AreEqual(LogGroup.MoonSun, moon.Group);
            Assert.IsTrue(moon.Reported);
            Assert.AreEqual(LogGroup.NotIdentified, rows.Single(r => r.Number == 2).Group);
            var sat = rows.Single(r => r.EventId != null);
            Assert.IsNull(sat.HeightKm);
            Assert.IsNull(sat.LightSeconds);
            Assert.IsNull(loaded.Logbook.Entries[0].ProvenKind);
            Assert.IsNull(loaded.Logbook.Entries[0].Observations[0].SnapshotFile);
        }

        [Test]
        public void NightsCountLocalNights()
        {
            var p = new PlayerProgress();
            p.Logbook.Log("hr:1234", Star(Jd0, "istanbul_street"));
            p.Logbook.Log("hr:1234", Star(Jd0 + 0.1, "istanbul_street"));
            p.Logbook.Log("hr:1234", Star(Jd0 + 1.0, "alqueva"));
            var r = Row(p, 1);
            Assert.AreEqual(3, r.Looks);
            Assert.AreEqual(2, r.Nights);
            CollectionAssert.AreEqual(new[] { "istanbul_street", "alqueva" }, r.LocationIds);
            Assert.AreEqual(Jd0, r.FirstJdUt);
            Assert.AreEqual(Jd0 + 1.0, r.LastJdUt);
        }

        [Test]
        public void QueryIsFast()
        {
            var p = new PlayerProgress();
            for (int i = 0; i < 300; i++)
                for (int k = 0; k < 3; k++)
                    p.Logbook.Log("hr:" + (1000 + i), Star(Jd0 + i * 0.5 + k, k == 0 ? "istanbul_street" : "alqueva", i % 7));
            for (int i = 0; i < 100; i++)
                p.Logbook.Events.Add(new EventSighting { Id = "satellite:s" + i, Title = "Sat " + i, JdUt = Jd0 + i, LocationId = "alqueva", HeightKm = 400 + i });

            var sw = Stopwatch.StartNew();
            var rows = Rows(p);
            int total = 0;
            foreach (LogSort s in System.Enum.GetValues(typeof(LogSort)))
                total += LogbookIndex.Query(rows, new LogQuery { Sort = s }).Count;
            sw.Stop();
            Assert.AreEqual(6 * 400, total);
            Assert.Less(sw.ElapsedMilliseconds, 200);
        }
    }
}
