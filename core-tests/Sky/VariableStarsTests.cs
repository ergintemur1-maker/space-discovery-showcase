using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using NUnit.Framework;

namespace StarDiscovery.Core.Tests
{
    public class VariableStarsTests
    {
        static readonly VariableStar A = VariableStars.Algol;
        static double Dec1() => AstroTime.JulianDay(2026, 12, 1);
        static double Depth => A.MinMag - A.MaxMag;
        static StarCatalog _cat;
        static StarCatalog Cat() => _cat ??= StarCatalog.LoadCsv(File.OpenText(Path.Combine(TestPaths.DataDir, "bsc5.csv")));
        static Location Ist() => new Location { Id = "ist", LatDeg = 41.0082, LonDegEast = 28.9784, UtcOffsetHours = 3, BaseNelm = 5.0, SeeingArcsec = 3, HorizonMaskDeg = new double[36], StreetlightAzDeg = new double[0] };

        [Test] public void AlgolElementsHaveSource()
        {
            StringAssert.Contains("GCVS", A.Source); StringAssert.Contains("B/gcvs", A.Source);
            Assert.AreEqual(936, A.Hr); Assert.AreEqual("hr:936", A.BodyId);
            Assert.That(A.PeriodDays, Is.InRange(2.86, 2.88));
            Assert.Greater(A.MinMag, A.MaxMag);
            Assert.That(A.EclipseDays, Is.InRange(0.25, 0.6));
            var row = Cat().Stars.First(s => s.Hr == 936);
            Assert.AreEqual(row.RaDeg, A.RaDeg, 1e-9); Assert.AreEqual(row.DecDeg, A.DecDeg, 1e-9);
            Assert.AreSame(A, VariableStars.Find(936)); Assert.IsNull(VariableStars.Find(2491));
        }

        [Test] public void LightTimeWithinEightAndAHalfMinutes()
        {
            double min = 0, max = 0;
            for (int d = 0; d < 366; d++)
            {
                double lt = VariableStars.LightTimeDays(A, Dec1() + d);
                Assert.LessOrEqual(Math.Abs(lt), 0.0059);
                min = Math.Min(min, lt); max = Math.Max(max, lt);
            }
            Assert.Less(min, -0.004); Assert.Greater(max, 0.004); // both signs, near the full 499 s
        }

        [Test] public void DipShape()
        {
            double m = VariableStars.NextMinimum(A, Dec1());
            Assert.GreaterOrEqual(m, Dec1());
            Assert.AreEqual(2.12 + Depth, VariableStars.Magnitude(A, 2.12, m), 0.002);
            foreach (double s in new[] { -1, 1 })
                Assert.AreEqual(2.12 + Depth / 2, VariableStars.Magnitude(A, 2.12, m + s * A.EclipseDays / 4), 0.01);
            foreach (double s in new[] { -1, 1 })
                Assert.AreEqual(2.12, VariableStars.Magnitude(A, 2.12, m + s * (A.EclipseDays / 2 + 0.01)));
            Assert.AreEqual(2.12, VariableStars.Magnitude(A, 2.12, m + A.PeriodDays / 2));
        }

        [Test] public void MinimaEveryPeriod()
        {
            var list = VariableStars.MinimaBetween(A, Dec1(), Dec1() + 31);
            Assert.That(list.Count, Is.InRange(10, 11));
            for (int i = 1; i < list.Count; i++) Assert.AreEqual(A.PeriodDays, list[i] - list[i - 1], 0.0002);
            Assert.GreaterOrEqual(list[0], Dec1()); Assert.Less(list[list.Count - 1], Dec1() + 31);
        }

        [Test] public void SnapshotDimsAlgol()
        {
            var model = new SkyModel(Cat());
            double m = VariableStars.NextMinimum(A, Dec1());
            var dip = model.At(m, Ist()); var open = model.At(m + A.PeriodDays / 2, Ist());
            Assert.AreEqual(2.12 + Depth, dip.Bodies.First(b => b.Id == "hr:936").Magnitude, 0.002);
            Assert.AreEqual(2.12, open.Bodies.First(b => b.Id == "hr:936").Magnitude);
            double sirius = Cat().Stars.First(s => s.Hr == 2491).VMag;
            Assert.AreEqual(sirius, dip.Bodies.First(b => b.Id == "hr:2491").Magnitude);
            Assert.AreEqual(sirius, open.Bodies.First(b => b.Id == "hr:2491").Magnitude);
            Assert.AreEqual("hr:" + Cat().Stars[0].Hr, dip.Bodies[SkyModel.SolarSystemCount].Id);
        }

        [Test] public void ObservationKeepsMagnitude()
        {
            var model = new SkyModel(Cat());
            double m = VariableStars.NextMinimum(A, Dec1());
            var snap = model.At(m, Ist());
            var body = snap.Bodies.First(b => b.Id == "hr:936");
            var o = ObservationFactory.Create(snap, body, new GearState());
            Assert.AreEqual(body.Magnitude, o.Magnitude);
            var back = JsonConvert.DeserializeObject<Observation>("{\"JdUt\":2460000.5}");
            Assert.IsNull(back.Magnitude);
        }
    }
}
