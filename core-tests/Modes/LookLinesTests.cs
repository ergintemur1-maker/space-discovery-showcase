using System.Collections.Generic;
using System.IO;
using NUnit.Framework;

namespace StarDiscovery.Core.Tests
{
    public class LookLinesTests
    {
        static StarFact F(int rank, bool bvKnown, double bv, bool plx, double mas, double err) =>
            new StarFact(1, bv, bvKnown, plx, mas, err, rank);

        static StarFact Plain() => F(900, true, 0.0, true, 10.52, 0.5);

        static ContentDb Content() => new ContentDb(new ContentData
        {
            Objects = new List<CuratedObject>
            {
                new CuratedObject { BodyId = "saturn", Name = "Saturn", WowLine = "Its rings are made of ice.", HintLine = "A ringed planet. Log it." },
                new CuratedObject { BodyId = "moon", Name = "Moon", WowLine = "Its craters are old.", HintLine = "Our nearest neighbour." },
                new CuratedObject { BodyId = "sun", Name = "Sun", WowLine = "A star.", HintLine = "Never look straight at it." },
                new CuratedObject { BodyId = "hr:424", Name = "Polaris", WowLine = "It stands over the pole.", HintLine = "It hardly moves." },
            }
        });

        [Test] public void LightYears() => Assert.AreEqual(8.60, LookLines.LightYears(379.21), 0.01);

        [TestCase(8.6, 9)] [TestCase(16.73, 17)] [TestCase(99.4, 99)] [TestCase(99.6, 100)]
        [TestCase(312.0, 310)] [TestCase(638.0, 640)] [TestCase(1412.0, 1400)]
        public void RoundYears(double ly, int want) => Assert.AreEqual(want, LookLines.RoundYears(ly));

        [Test]
        public void DistanceLine()
        {
            Assert.AreEqual("Its light left 310 years ago.", LookLines.Distance(F(900, false, 0, true, 10.52, 0.5)));
            Assert.AreEqual("Its light left 1,400 years ago.", LookLines.Distance(F(900, false, 0, true, 2.31, 0.32)));
            Assert.AreEqual("Its light left long ago.", LookLines.Distance(F(900, false, 0, true, 10.52, 2.5)));
            Assert.AreEqual("Its light left long ago.", LookLines.Distance(F(900, false, 0, false, 0, 0)));
            Assert.AreEqual("Its light left long ago.", LookLines.Distance(F(900, false, 0, true, -0.4, 0.1)));
        }

        [Test]
        public void TempC()
        {
            Assert.AreEqual(5500, LookLines.TempC(0.65));
            Assert.AreEqual(10000, LookLines.TempC(0.0));
            Assert.AreEqual(3500, LookLines.TempC(1.5));
            Assert.AreEqual(16500, LookLines.TempC(-0.3));
            Assert.AreEqual(LookLines.TempC(2.0), LookLines.TempC(3.0));
        }

        [Test]
        public void TempWords()
        {
            string tail = " Its light left 310 years ago.";
            Assert.AreEqual("Hotter than the Sun." + tail, LookLines.PlainStar(GameMode.Normal, F(900, true, 0.0, true, 10.52, 0.5)));
            Assert.AreEqual("About as hot as the Sun." + tail, LookLines.PlainStar(GameMode.Normal, F(900, true, 0.65, true, 10.52, 0.5)));
            Assert.AreEqual("Cooler than the Sun." + tail, LookLines.PlainStar(GameMode.Normal, F(900, true, 1.5, true, 10.52, 0.5)));
            Assert.AreEqual("A star. Hotter than the Sun, about 10,000 °C." + tail, LookLines.PlainStar(GameMode.Easy, F(900, true, 0.0, true, 10.52, 0.5)));
            Assert.AreEqual("A star. Like the Sun, about 5,500 °C." + tail, LookLines.PlainStar(GameMode.Easy, F(900, true, 0.65, true, 10.52, 0.5)));
            Assert.AreEqual("A star. Cooler than the Sun, about 3,500 °C." + tail, LookLines.PlainStar(GameMode.Easy, F(900, true, 1.5, true, 10.52, 0.5)));
        }

        [TestCase(1, 10)] [TestCase(10, 10)] [TestCase(11, 50)] [TestCase(100, 100)] [TestCase(101, 500)] [TestCase(500, 500)]
        public void RankFact(int rank, int n)
        {
            Assert.AreEqual("One of the " + n + " brightest stars in the sky.", LookLines.RankFact(GameMode.Easy, rank));
            Assert.AreEqual("One of the " + n + " brightest in the sky.", LookLines.RankFact(GameMode.Normal, rank));
        }

        [Test] public void RankFactAboveFiveHundredIsNull() => Assert.IsNull(LookLines.RankFact(GameMode.Normal, 501));

        [Test]
        public void PlainStar_Easy() =>
            Assert.AreEqual("A star. Hotter than the Sun, about 10,000 °C. Its light left 310 years ago.", LookLines.PlainStar(GameMode.Easy, Plain()));

        [Test]
        public void PlainStar_Normal() =>
            Assert.AreEqual("Hotter than the Sun. Its light left 310 years ago.", LookLines.PlainStar(GameMode.Normal, Plain()));

        [Test]
        public void PlainStar_BrightUsesRank() =>
            Assert.AreEqual("One of the 50 brightest in the sky. Its light left 310 years ago.",
                LookLines.PlainStar(GameMode.Normal, F(40, true, 0.0, true, 10.52, 0.5)));

        [Test]
        public void PlainStar_MidRankWithoutColourUsesRank() =>
            Assert.AreEqual("One of the 500 brightest in the sky. Its light left 310 years ago.",
                LookLines.PlainStar(GameMode.Normal, F(400, false, 0.0, true, 10.52, 0.5)));

        [Test]
        public void PlainStar_NoFact()
        {
            var f = F(2000, false, 0.0, true, 10.52, 0.5);
            Assert.AreEqual("Its light left 310 years ago.", LookLines.PlainStar(GameMode.Normal, f));
            Assert.AreEqual("A star. Its light left 310 years ago.", LookLines.PlainStar(GameMode.Easy, f));
        }

        [Test]
        public void Curated_EasyAndNormal()
        {
            var c = Content();
            Assert.AreEqual("Saturn. Its rings are made of ice.", LookLines.For(GameMode.Easy, "saturn", c, null));
            StringAssert.StartsWith("The Moon. ", LookLines.For(GameMode.Easy, "moon", c, null));
            StringAssert.StartsWith("The Sun. ", LookLines.For(GameMode.Easy, "sun", c, null));
            Assert.AreEqual("A ringed planet. Log it.", LookLines.For(GameMode.Normal, "saturn", c, null));
            Assert.AreEqual("Polaris. It stands over the pole.", LookLines.For(GameMode.Easy, "hr:424", c, null));
            Assert.AreEqual("It hardly moves.", LookLines.For(GameMode.Normal, "hr:424", c, null));
        }

        [Test]
        public void Hard_AlwaysNull()
        {
            var c = Content();
            Assert.IsNull(LookLines.For(GameMode.Hard, "saturn", c, null));
            Assert.IsNull(LookLines.For(GameMode.Hard, "hr:1", c, null));
            Assert.IsNull(LookLines.For(GameMode.Hard, "sun", c, null));
        }

        [Test]
        public void NullFactsOrUnknownId()
        {
            var c = Content();
            Assert.IsNull(LookLines.For(GameMode.Normal, "hr:1", c, null));
            Assert.IsNull(LookLines.For(GameMode.Easy, "hr:999999", c, null));
            Assert.IsNull(LookLines.For(GameMode.Normal, "nothing", c, null));
        }

        [Test]
        public void PlainStarLineFromLoadedFacts()
        {
            var cat = StarCatalog.LoadCsv(File.OpenText(Path.Combine(TestPaths.DataDir, "bsc5.csv")));
            var facts = StarFacts.Load(new StringReader("hr,parallax_mas,parallax_err_mas,bv_known\n2491,379.21,1.58,1\n"), cat);
            string line = LookLines.For(GameMode.Normal, "hr:2491", Content(), facts);
            Assert.AreEqual("One of the 10 brightest in the sky. Its light left 9 years ago.", line);
            Assert.IsNull(LookLines.For(GameMode.Normal, "hr:999999", Content(), facts));
        }
    }
}
