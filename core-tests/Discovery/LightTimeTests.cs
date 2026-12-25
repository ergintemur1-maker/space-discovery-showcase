using System.Collections.Generic;
using System.IO;
using NUnit.Framework;

namespace StarDiscovery.Core.Tests
{
    public class LightTimeTests
    {
        const double Jd = 2461000.5;
        static StarFacts _facts;
        static StarFacts Facts()
        {
            if (_facts != null) return _facts;
            var cat = StarCatalog.LoadCsv(File.OpenText(Path.Combine(TestPaths.DataDir, "bsc5.csv")));
            return _facts = StarFacts.Load(File.OpenText(Path.Combine(TestPaths.DataDir, "star_facts.csv")), cat);
        }

        static ContentDb Db() => LookLineContentTests.Db();

        static LogEntry Entry(string id, params double[] jds)
        {
            var e = new LogEntry { Number = 1, BodyId = id };
            foreach (var jd in jds) e.Observations.Add(new Observation { JdUt = jd });
            return e;
        }

        static double? Secs(string id, params double[] jds) => LightTime.Seconds(Entry(id, jds), Db(), Facts());

        [Test]
        public void MoonIsAboutOneLightSecond()
        {
            double? s = Secs("moon", Jd);
            Assert.That(s, Is.InRange(1.18, 1.37));
            Assert.AreEqual("light-sec", LightTime.Short(s.Value).Unit);
        }

        [Test]
        public void SunAndPlanets()
        {
            double? sun = Secs("sun", Jd);
            Assert.That(sun, Is.InRange(490.0, 510.0));
            var sh = LightTime.Short(sun.Value);
            Assert.AreEqual("light-min", sh.Unit);
            Assert.AreEqual("8.2", sh.Number); // Earth is inside 1 AU on this date (Dec)

            double want = PlanetEphemeris.Compute(Planet.Jupiter, AstroTime.TT(Jd)).DistanceAU * 499.004784;
            Assert.AreEqual(want, Secs("planet:jupiter", Jd).Value, 0.1);

            double newest = PlanetEphemeris.Compute(Planet.Jupiter, AstroTime.TT(Jd + 100)).DistanceAU * 499.004784;
            Assert.AreEqual(newest, Secs("planet:jupiter", Jd, Jd + 100).Value, 0.1);
            Assert.AreEqual(newest, Secs("planet:jupiter", Jd + 100, Jd).Value, 0.1);
        }

        [Test]
        public void StarsOnlyWithGoodParallax()
        {
            var sh = LightTime.Short(Secs("hr:2491", Jd).Value);
            Assert.AreEqual("8.6", sh.Number);
            Assert.AreEqual("light-yr", sh.Unit);

            int poor = -1;
            for (int hr = 1; hr <= 9110 && poor < 0; hr++)
                if (Facts().TryGet(hr, out var f) && !LookLines.GoodParallax(f)) poor = hr;
            Assert.Greater(poor, 0, "no poor-parallax star in the data");
            Assert.IsNull(Secs("hr:" + poor, Jd));

            Assert.IsNull(Secs("hr:99999", Jd));
            Assert.IsNull(LightTime.Seconds(Entry("hr:2491", Jd), Db(), null));
            Assert.IsNull(Secs("comet:x", Jd));
            Assert.IsNull(Secs("moon"));
        }

        [Test]
        public void SatelliteHeight() => Assert.AreEqual(420 / 299792.458, LightTime.Seconds(420.0), 1e-9);

        [Test]
        public void UnitsAndRounding()
        {
            double ly = 31557600;
            Assert.AreEqual(("59.9", "light-sec"), LightTime.Short(59.9));
            Assert.AreEqual(("1.0", "light-min"), LightTime.Short(60));
            Assert.AreEqual(("9.9", "light-min"), LightTime.Short(9.94 * 60));
            Assert.AreEqual(("33", "light-min"), LightTime.Short(33.4 * 60));
            Assert.AreEqual(("640", "light-yr"), LightTime.Short(640.4 * ly));
            Assert.AreEqual(("12,000", "light-yr"), LightTime.Short(12345 * ly));
            Assert.AreEqual(("8.6", "light-yr"), LightTime.Short(8.6 * ly));
            Assert.AreEqual("Light-seconds", LightTime.Long(1.3).Unit);
            Assert.AreEqual("Light-minutes", LightTime.Long(600).Unit);
            Assert.AreEqual("Light-years", LightTime.Long(ly * 8.6).Unit);
            Assert.AreEqual("1.3", LightTime.Long(1.3).Number);
        }

        [Test]
        public void LookLinesUnchanged()
        {
            Assert.IsTrue(Facts().TryGet(2491, out var sirius));
            Assert.AreEqual("Its light left 9 years ago.", LookLines.Distance(sirius));
            Assert.AreEqual("Its light left long ago.", LookLines.Distance(new StarFact(1, 0, false, true, 10.52, 2.5, 900)));
            Assert.IsTrue(LookLines.GoodParallax(sirius));
            Assert.IsFalse(LookLines.GoodParallax(new StarFact(1, 0, false, false, 0, 0, 900)));
        }
    }
}
