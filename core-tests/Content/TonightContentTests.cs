using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;

namespace StarDiscovery.Core.Tests
{
    /// <summary>The shipped Tonight hints and colours of the 5 planets and 26 named stars.</summary>
    public class TonightContentTests
    {
        static ContentDb Db() => LookLineContentTests.Db();

        static List<CuratedObject> Objects() => Db().Data.Objects
            .Where(o => o.BodyId.StartsWith("planet:", StringComparison.Ordinal) || o.BodyId.StartsWith("hr:", StringComparison.Ordinal))
            .ToList();

        static int Words(string s) => s.Split((char[])null, StringSplitOptions.RemoveEmptyEntries).Length;

        [Test]
        public void EveryPlanetAndStarHasBoth()
        {
            var objs = Objects();
            Assert.AreEqual(31, objs.Count);
            foreach (var o in objs)
            {
                Assert.IsFalse(string.IsNullOrWhiteSpace(o.TonightHint), o.Name + " TonightHint");
                Assert.IsFalse(string.IsNullOrWhiteSpace(o.Colour), o.Name + " Colour");
            }
        }

        [Test]
        public void HintsPlainAndShort()
        {
            foreach (var o in Objects())
            {
                string h = o.TonightHint;
                Assert.LessOrEqual(Words(h), 6, o.Name + ": " + h);
                StringAssert.StartsWith("A ", h, o.Name);
                Assert.IsFalse(Regex.IsMatch(h, @"[\d=×^/%]"), o.Name + ": " + h);
            }
        }

        [Test]
        public void ColourIsOneOrTwoLowerCaseWords()
        {
            var rx = new Regex(@"^[a-z]+(-[a-z]+)?( [a-z]+(-[a-z]+)?)?$");
            foreach (var o in Objects())
                Assert.IsTrue(rx.IsMatch(o.Colour), o.Name + ": '" + o.Colour + "'");
        }

        [Test]
        public void NeverNamesNorKinds()
        {
            var objs = Db().Data.Objects;
            foreach (var o in Objects())
                foreach (var line in new[] { o.TonightHint, o.Colour })
                {
                    foreach (var other in objs)
                        Assert.IsFalse(LookLineContentTests.HasWord(line, other.Name), o.Name + " names " + other.Name + ": " + line);
                    foreach (var w in LookLineContentTests.KindWords)
                        Assert.IsFalse(LookLineContentTests.HasWord(line, w), o.Name + " says '" + w + "': " + line);
                }
        }

        // Some players are in the southern hemisphere: nothing that holds only in the north.
        [Test]
        public void NoHemisphereWords()
        {
            foreach (var o in Objects())
                foreach (var w in new[] { "above", "below", "high", "low", "summer", "winter", "spring", "autumn", "season" })
                    Assert.IsFalse(LookLineContentTests.HasWord(o.TonightHint, w), o.Name + " says '" + w + "': " + o.TonightHint);
        }

        // Planets shine steadily; stars twinkle. Ruling R5: Mercury is seen only low in twilight, where it twinkles too
        // (ClueTruth accepts either below 15 deg), so it is never called steady.
        [Test]
        public void SteadyMeansPlanet()
        {
            foreach (var o in Objects())
            {
                bool steady = o.BodyId.StartsWith("planet:", StringComparison.Ordinal) && o.BodyId != "planet:mercury";
                Assert.AreEqual(steady, LookLineContentTests.HasWord(o.TonightHint, "steady"), o.Name + ": " + o.TonightHint);
            }
        }

        // A star is "bright" (or "dazzling") exactly when its catalogue V magnitude is 1.0 or brighter.
        [Test]
        public void BrightMeansFirstMagnitude()
        {
            var cat = StarCatalog.LoadCsv(File.OpenText(Path.Combine(TestPaths.DataDir, "bsc5.csv")));
            foreach (var o in Objects().Where(x => x.BodyId.StartsWith("hr:", StringComparison.Ordinal)))
            {
                Assert.IsTrue(cat.TryGet(int.Parse(o.BodyId.Substring(3)), out var s), o.Name);
                bool bright = LookLineContentTests.HasWord(o.TonightHint, "bright") || LookLineContentTests.HasWord(o.TonightHint, "dazzling");
                Assert.AreEqual(s.VMag <= 1.0, bright, o.Name + " (V " + s.VMag + "): " + o.TonightHint);
            }
        }

        static readonly Dictionary<string, ColorClue> ColourWords = new Dictionary<string, ColorClue>
        {
            { "blue", ColorClue.Blue }, { "white", ColorClue.White }, { "cream", ColorClue.White },
            { "yellow", ColorClue.Yellow }, { "golden", ColorClue.Yellow },
            { "orange", ColorClue.Orange }, { "red", ColorClue.Red },
        };
        static readonly string[] Shades = { "pale", "deep" };

        // Every colour word is one the game itself accepts for that body (content AcceptedColors, else ClueTruth from
        // the catalogue B-V), and the hint says the same colour.
        [Test]
        public void ColourAgreesWithTheGame()
        {
            var cat = StarCatalog.LoadCsv(File.OpenText(Path.Combine(TestPaths.DataDir, "bsc5.csv")));
            foreach (var o in Objects())
            {
                ISet<ColorClue> ok;
                if (o.AcceptedColors != null && o.AcceptedColors.Length > 0) ok = new HashSet<ColorClue>(o.AcceptedColors);
                else
                {
                    Assert.IsTrue(cat.TryGet(int.Parse(o.BodyId.Substring(3)), out var s), o.Name);
                    ok = ClueTruth.AcceptedColors(s.Bv);
                }
                int colours = 0;
                foreach (var t in o.Colour.Split(' ', '-'))
                {
                    if (Shades.Contains(t)) continue;
                    Assert.IsTrue(ColourWords.TryGetValue(t, out var clue), o.Name + ": unknown colour word '" + t + "'");
                    Assert.IsTrue(ok.Contains(clue), o.Name + ": '" + t + "' is not " + string.Join("/", ok));
                    colours++;
                }
                Assert.Greater(colours, 0, o.Name + ": " + o.Colour);
                StringAssert.Contains(o.Colour, o.TonightHint, o.Name + " hint and colour differ");
            }
        }
    }
}
