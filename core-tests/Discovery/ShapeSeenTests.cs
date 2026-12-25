using System;
using System.IO;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace StarDiscovery.Core.Tests
{
    /// <summary>The player says Dot or Ball; the size of a ball is measured, never judged.</summary>
    public class ShapeSeenTests
    {
        const double Jd0 = ReportJudgeTests.Jd0;
        static ContentDb _db;
        static ContentDb Db() => _db ??= ContentDb.FromJson(File.ReadAllText(Path.Combine(TestPaths.DataDir, "content.json")));

        static Observation O(VisibleShape trueShape, double px = 0, ShapeSeen? judged = null) =>
            new Observation { JdUt = Jd0, TrueShape = trueShape, RenderedDiscPx = px, JudgedShape = judged };

        static Observation Log(double jd, string tel, double mag, Equatorial pos, BodyType bt, VisibleShape shape, bool twinkles,
            ShapeSeen? judged, TwinkleClue? twinkle = null, bool solar = false, double px = 0) =>
            new Observation
            {
                JdUt = jd, TelescopeId = tel, Magnification = mag, TruePosition = pos, BodyType = bt, TrueShape = shape,
                TrueTwinkles = twinkles, AltDeg = 40, JudgedShape = judged, JudgedTwinkle = twinkle, SolarFilter = solar, RenderedDiscPx = px,
            };

        static LogEntry Entry(string bodyId, params Observation[] obs)
        {
            var lb = new Logbook();
            LogEntry e = null;
            foreach (var o in obs) e = lb.Log(bodyId, o);
            return e;
        }

        static bool Holds(string word, LogEntry e) => KindRules.Satisfies(word, Evidence.Summarize(e));

        [Test]
        public void SeenKeepsTheOldThreeWay()
        {
            var pt = O(VisibleShape.Point);
            Assert.AreEqual(VisibleShape.Point, ClueTruth.Seen(pt, ShapeSeen.Dot));
            Assert.IsTrue(ClueTruth.ShapeOk(pt, ShapeSeen.Dot));
            Assert.AreEqual(VisibleShape.SmallDisc, ClueTruth.Seen(pt, ShapeSeen.Ball));
            Assert.IsFalse(ClueTruth.ShapeOk(pt, ShapeSeen.Ball));

            var drawnBig = O(VisibleShape.SmallDisc, 10);
            Assert.AreEqual(VisibleShape.SmallDisc, ClueTruth.Seen(drawnBig, ShapeSeen.Ball));
            Assert.IsTrue(ClueTruth.ShapeOk(drawnBig, ShapeSeen.Ball));
            Assert.IsFalse(ClueTruth.ShapeOk(drawnBig, ShapeSeen.Dot));

            foreach (var px in new[] { 2.5, 0.0 })
            {
                var tiny = O(VisibleShape.SmallDisc, px);
                Assert.IsTrue(ClueTruth.ShapeOk(tiny, ShapeSeen.Dot), "px " + px);
                Assert.IsTrue(ClueTruth.ShapeOk(tiny, ShapeSeen.Ball), "px " + px);
                Assert.AreEqual(VisibleShape.Point, ClueTruth.Seen(tiny, ShapeSeen.Dot), "px " + px);
                Assert.AreEqual(VisibleShape.SmallDisc, ClueTruth.Seen(tiny, ShapeSeen.Ball), "px " + px);
            }

            foreach (var px in new[] { 2.0, 40.0 })
            {
                var big = O(VisibleShape.LargeDisc, px);
                Assert.AreEqual(VisibleShape.LargeDisc, ClueTruth.Seen(big, ShapeSeen.Ball), "px " + px);
                Assert.IsTrue(ClueTruth.ShapeOk(big, ShapeSeen.Ball), "px " + px);
                Assert.IsFalse(ClueTruth.ShapeOk(big, ShapeSeen.Dot), "px " + px);
            }
        }

        [Test]
        public void SizeIsNeverTheJudges()
        {
            foreach (VisibleShape shape in Enum.GetValues(typeof(VisibleShape)))
                foreach (var px in new[] { 0.0, 2.0, 10.0 })
                    Assert.AreEqual(shape == VisibleShape.LargeDisc, ClueTruth.Seen(O(shape, px), ShapeSeen.Ball) == VisibleShape.LargeDisc,
                        shape + " px" + px);
        }

        [Test]
        public void RulesKeepTheirMeaning()
        {
            // the naked-eye Moon, judged Ball, is a large disc and proves "Moon"; through the filter it does not
            var s = LogbookTests.SnapWithMoonUp();
            var moon = ObservationFactory.Create(s, s.Moon, new GearState());
            moon.JudgedShape = ShapeSeen.Ball;
            var moonEntry = Entry("moon", moon);
            Assert.AreEqual(VisibleShape.LargeDisc, Evidence.Summarize(moonEntry).NakedEyeShape);
            Assert.IsTrue(Holds("Moon", moonEntry));
            var filtered = ObservationFactory.Create(s, s.Moon, new GearState { SolarFilter = true });
            filtered.JudgedShape = ShapeSeen.Ball;
            Assert.IsFalse(Holds("Moon", Entry("moon", filtered)));

            // a filtered scope Sun, Ball -> "Star"
            var sun = Entry("sun", Log(Jd0, "scope", 20, new Equatorial(250, -20), BodyType.Sun, VisibleShape.LargeDisc, false, ShapeSeen.Ball, solar: true));
            Assert.IsTrue(Holds("Star", sun));

            // Mars drawn big, Ball, steady, moved -> "Planet"
            var mars = Entry("planet:mars",
                Log(Jd0, "scope", 60, new Equatorial(100, 0), BodyType.Planet, VisibleShape.SmallDisc, false, ShapeSeen.Ball, TwinkleClue.No, px: 10),
                Log(Jd0 + 1, "scope", 60, new Equatorial(100.5, 0), BodyType.Planet, VisibleShape.SmallDisc, false, ShapeSeen.Ball, TwinkleClue.No, px: 10));
            Assert.IsTrue(Holds("Planet", mars));
            Assert.IsFalse(Evidence.HasContradiction(mars, Db(), BodyType.Planet));

            // Mars drawn tiny, Dot: honest, but not enough for "Planet" (as before)
            var tinyMars = Entry("planet:mars",
                Log(Jd0, "scope", 60, new Equatorial(100, 0), BodyType.Planet, VisibleShape.SmallDisc, false, ShapeSeen.Dot, TwinkleClue.No, px: 2.5),
                Log(Jd0 + 1, "scope", 60, new Equatorial(100.5, 0), BodyType.Planet, VisibleShape.SmallDisc, false, ShapeSeen.Dot, TwinkleClue.No, px: 2.5));
            Assert.IsFalse(Evidence.HasContradiction(tinyMars, Db(), BodyType.Planet));
            Assert.IsFalse(Holds("Planet", tinyMars));

            // a naked-eye Mars is a point: calling it a ball contradicts
            var nakedMars = Entry("planet:mars", Log(Jd0, null, 1, new Equatorial(100, 0), BodyType.Planet, VisibleShape.Point, false, ShapeSeen.Ball));
            Assert.IsTrue(Evidence.HasContradiction(nakedMars, Db(), BodyType.Planet));

            // Sirius twice, a night apart, Dot, twinkling -> "Star"
            var sirius = Entry("hr:2491",
                Log(Jd0, null, 1, new Equatorial(101, -16), BodyType.Star, VisibleShape.Point, true, ShapeSeen.Dot, TwinkleClue.Yes),
                Log(Jd0 + 1, null, 1, new Equatorial(101, -16), BodyType.Star, VisibleShape.Point, true, ShapeSeen.Dot, TwinkleClue.Yes));
            Assert.IsTrue(Holds("Star", sirius));

            // Venus measured large in the scope, Ball -> "Planet"
            var venus = Entry("planet:venus",
                Log(Jd0, "scope", 60, new Equatorial(200, 0), BodyType.Planet, VisibleShape.LargeDisc, false, ShapeSeen.Ball, TwinkleClue.No, px: 30),
                Log(Jd0 + 1, "scope", 60, new Equatorial(201, 0), BodyType.Planet, VisibleShape.LargeDisc, false, ShapeSeen.Ball, TwinkleClue.No, px: 30));
            Assert.AreEqual(VisibleShape.LargeDisc, Evidence.Summarize(venus).TelescopeShape);
            Assert.IsTrue(Holds("Planet", venus));
        }

        [Test]
        public void EasyPrefillsDotOrBall()
        {
            var mars = Log(Jd0, "scope", 60, new Equatorial(100, 20), BodyType.Planet, VisibleShape.SmallDisc, false, null, px: 2);
            Assert.AreEqual(ShapeSeen.Dot, EasyMode.TrueClues(mars, Db(), "planet:mars").Shape);
            mars.RenderedDiscPx = 10;
            Assert.AreEqual(ShapeSeen.Ball, EasyMode.TrueClues(mars, Db(), "planet:mars").Shape);
            var moon = Log(Jd0, null, 1, new Equatorial(10, 5), BodyType.Moon, VisibleShape.LargeDisc, false, null);
            Assert.AreEqual(ShapeSeen.Ball, EasyMode.TrueClues(moon, Db(), "moon").Shape);
            var sirius = Log(Jd0, null, 1, new Equatorial(101, -16), BodyType.Star, VisibleShape.Point, true, null);
            Assert.AreEqual(ShapeSeen.Dot, EasyMode.TrueClues(sirius, Db(), "hr:2491").Shape);
        }

        static string PlayedSaveWithJudged(JToken judged, bool remove = false)
        {
            var j = JObject.Parse(SaveGame.ToJson(ShopSaveTests.PlayedSome()));
            var o = (JObject)j["Logbook"]["Entries"][0]["Observations"][0];
            Assert.IsNotNull(o.Property("JudgedShape"));
            if (remove) o.Remove("JudgedShape");
            else o["JudgedShape"] = judged;
            return j.ToString();
        }

        static ShapeSeen? JudgedAfterLoad(string json) => SaveGame.FromJson(json).Logbook.Entries[0].Observations[0].JudgedShape;

        [Test]
        public void OldJudgedShapesLoad()
        {
            Assert.AreEqual(ShapeSeen.Ball, JudgedAfterLoad(PlayedSaveWithJudged("SmallDisc")));
            Assert.AreEqual(ShapeSeen.Ball, JudgedAfterLoad(PlayedSaveWithJudged("LargeDisc")));
            Assert.AreEqual(ShapeSeen.Dot, JudgedAfterLoad(PlayedSaveWithJudged("Point")));
            Assert.IsNull(JudgedAfterLoad(PlayedSaveWithJudged(JValue.CreateNull())));
            Assert.IsNull(JudgedAfterLoad(PlayedSaveWithJudged(null, remove: true)));
            // the old enum as numbers: Point 0, SmallDisc 1, LargeDisc 2
            Assert.AreEqual(ShapeSeen.Dot, JudgedAfterLoad(PlayedSaveWithJudged(0)));
            Assert.AreEqual(ShapeSeen.Ball, JudgedAfterLoad(PlayedSaveWithJudged(1)));
            Assert.AreEqual(ShapeSeen.Ball, JudgedAfterLoad(PlayedSaveWithJudged(2)));
            // the new names load too
            Assert.AreEqual(ShapeSeen.Dot, JudgedAfterLoad(PlayedSaveWithJudged("Dot")));
            Assert.AreEqual(ShapeSeen.Ball, JudgedAfterLoad(PlayedSaveWithJudged("Ball")));

            var again = JObject.Parse(SaveGame.ToJson(SaveGame.FromJson(PlayedSaveWithJudged("SmallDisc"))));
            var o = again["Logbook"]["Entries"][0]["Observations"][0];
            Assert.AreEqual(JTokenType.String, o["JudgedShape"].Type);
            Assert.AreEqual("Ball", (string)o["JudgedShape"]);
            Assert.AreEqual("SmallDisc", (string)o["TrueShape"]); // the measured shape keeps its old words
        }

        [Test]
        public void OldWrongSizeJudgementsReadAsBall()
        {
            // an old Moon judged "Small disc" (the wrong size): it now reads as Ball, and the measured size proves Moon
            var p = new PlayerProgress();
            p.Logbook.Log("moon", new Observation
            {
                JdUt = Jd0, TruePosition = new Equatorial(10, 5), AltDeg = 30, ColorBV = 0.9, BodyType = BodyType.Moon,
                TrueShape = VisibleShape.LargeDisc, JudgedColor = ColorClue.White, JudgedTwinkle = TwinkleClue.No, JudgedShape = ShapeSeen.Ball,
            });
            var j = JObject.Parse(SaveGame.ToJson(p));
            var mo = j["Logbook"]["Entries"][0]["Observations"][0];
            Assert.AreEqual("LargeDisc", (string)mo["TrueShape"]);
            mo["JudgedShape"] = "SmallDisc";
            var back = SaveGame.FromJson(j.ToString());
            var moonEntry = back.Logbook.Entries[0];
            var r = ReportJudge.Judge(new Report { EntryNumber = moonEntry.Number, Word = Report.Unknown }, back, Db(), BodyType.Moon);
            Assert.AreEqual(Verdict.NewWord, r.Verdict);
            Assert.AreEqual("Moon", r.NewWord);

            // an old planet judged "Big disc" on a measured small disc: no contradiction is left
            var planet = SaveGame.FromJson(PlayedSaveWithJudged("LargeDisc"));
            var e = planet.Logbook.Entries[0];
            Assert.AreEqual(VisibleShape.SmallDisc, e.Observations[0].TrueShape);
            Assert.IsFalse(Evidence.HasContradiction(e, Db(), BodyType.Planet));
        }
    }
}
