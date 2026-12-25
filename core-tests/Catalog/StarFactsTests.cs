using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;

namespace StarDiscovery.Core.Tests
{
    public class StarFactsTests
    {
        static string Data(string f) => Path.Combine(TestPaths.DataDir, f);
        static StarCatalog Catalog() => StarCatalog.LoadCsv(File.OpenText(Data("bsc5.csv")));
        static StarFacts Facts() => StarFacts.Load(File.OpenText(Data("star_facts.csv")), Catalog());

        [Test]
        public void FileCoversEveryBscStar()
        {
            var hrs = Catalog().Stars.Select(s => s.Hr).ToList();
            var rows = File.ReadAllLines(Data("star_facts.csv")).Skip(1).Where(l => l.Length > 0)
                .Select(l => int.Parse(l.Split(',')[0])).ToList();
            Assert.AreEqual(9096, rows.Count);
            Assert.AreEqual(hrs, rows);
            Assert.AreEqual(9096, Facts().Count);
        }

        [Test]
        public void BvUnknownOnlyWhereFilled()
        {
            var cat = Catalog();
            var facts = Facts();
            int unknown = 0;
            foreach (var s in cat.Stars)
            {
                Assert.IsTrue(facts.TryGet(s.Hr, out var f));
                if (f.BvKnown) continue;
                unknown++;
                Assert.AreEqual(0.65, s.Bv, 1e-9, "HR " + s.Hr);
                Assert.AreEqual(0.65, f.Bv, 1e-9);
            }
            Assert.That(unknown, Is.GreaterThan(0).And.LessThanOrEqualTo(333));
        }

        [Test]
        public void Ranks()
        {
            var facts = Facts();
            Assert.IsTrue(facts.TryGet(2491, out var sirius)); Assert.AreEqual(1, sirius.Rank);
            Assert.IsTrue(facts.TryGet(2326, out var canopus)); Assert.AreEqual(2, canopus.Rank);
            Assert.IsTrue(facts.TryGet(5340, out var arcturus)); Assert.AreEqual(3, arcturus.Rank);
        }

        [Test]
        public void EmptyParallaxIsNoParallax()
        {
            var facts = StarFacts.Load(new StringReader("hr,parallax_mas,parallax_err_mas,bv_known\n2491,,,1\n"), Catalog());
            Assert.IsTrue(facts.TryGet(2491, out var f));
            Assert.IsFalse(f.HasParallax);
            Assert.IsTrue(f.BvKnown);
        }

        [TestCase(2491, 8.6, 0.1)]   // Sirius
        [TestCase(2943, 11.5, 0.1)]  // Procyon
        [TestCase(7001, 25.0, 0.3)]  // Vega
        [TestCase(5340, 36.7, 0.5)]  // Arcturus
        public void KnownDistances(int hr, double lightYears, double tolerance)
        {
            Assert.IsTrue(Facts().TryGet(hr, out var f));
            Assert.IsTrue(f.HasParallax, "HR " + hr);
            Assert.AreEqual(lightYears, 3.2616 / (f.ParallaxMas / 1000.0), tolerance);
        }

        [Test]
        public void MostStarsHaveAParallax()
        {
            var facts = Facts();
            int with = Catalog().Stars.Count(s => facts.TryGet(s.Hr, out var f) && f.HasParallax && f.ParallaxMas > 0 && f.ParallaxErrMas > 0);
            TestContext.Out.WriteLine("stars with parallax: " + with + " of " + facts.Count);
            Assert.That(with, Is.GreaterThan(8800));
        }

        static string Csv(params string[] rows) =>
            string.Join(System.Environment.NewLine, new[] { "hr,parallax_mas,parallax_err_mas,bv_known" }.Concat(rows)) + System.Environment.NewLine;

        [Test]
        public void ShortRowThrowsWithLineNumber()
        {
            var ex = Assert.Throws<InvalidDataException>(() =>
                StarFacts.Load(new StringReader(Csv("2491,1")), Catalog()));
            StringAssert.Contains("line 2", ex.Message);
        }

        [Test]
        public void DuplicateHrThrowsWithLineNumber()
        {
            var ex = Assert.Throws<InvalidDataException>(() =>
                StarFacts.Load(new StringReader(Csv("2491,,,1", "2491,,,1")), Catalog()));
            StringAssert.Contains("line 3", ex.Message);
        }
    }
}
