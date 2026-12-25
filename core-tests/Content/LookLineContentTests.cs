using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;

namespace StarDiscovery.Core.Tests
{
    /// <summary>The shipped wow lines (Easy) and hints (Normal) for the 33 curated objects.</summary>
    public class LookLineContentTests
    {
        static ContentDb _db;
        internal static ContentDb Db() => _db ??= ContentDb.FromJson(File.ReadAllText(Path.Combine(TestPaths.DataDir, "content.json")));

        internal static readonly string[] KindWords = { "star", "stars", "planet", "planets", "moon", "moons" };

        internal static bool HasWord(string text, string word) =>
            Regex.IsMatch(text, @"\b" + Regex.Escape(word) + @"\b", RegexOptions.IgnoreCase);

        static string WithoutLogIt(string line)
        {
            string t = line.Trim();
            return t.EndsWith(" Log it.", StringComparison.Ordinal) ? t.Substring(0, t.Length - " Log it.".Length) : t;
        }

        static int Sentences(string line) => Regex.Matches(WithoutLogIt(line), @"[.!?]+(?=\s|$)").Count;

        static int Words(string line) => line.Split((char[])null, StringSplitOptions.RemoveEmptyEntries).Length;

        [Test]
        public void EveryCuratedObjectHasBothLines()
        {
            var objs = Db().Data.Objects;
            Assert.AreEqual(33, objs.Count);
            Assert.AreEqual(1, objs.Count(o => o.BodyId == "sun"));
            Assert.AreEqual(1, objs.Count(o => o.BodyId == "moon"));
            Assert.AreEqual(5, objs.Count(o => o.BodyId.StartsWith("planet:", StringComparison.Ordinal)));
            Assert.AreEqual(26, objs.Count(o => o.BodyId.StartsWith("hr:", StringComparison.Ordinal)));
            foreach (var o in objs)
            {
                Assert.IsFalse(string.IsNullOrWhiteSpace(o.WowLine), o.Name + " WowLine");
                Assert.IsFalse(string.IsNullOrWhiteSpace(o.HintLine), o.Name + " HintLine");
            }
        }

        [Test]
        public void LinesPlainAndShort()
        {
            foreach (var o in Db().Data.Objects)
                foreach (var line in new[] { o.WowLine, o.HintLine })
                {
                    Assert.LessOrEqual(Sentences(line), 2, o.Name + ": " + line);
                    Assert.LessOrEqual(Words(line), 12, o.Name + ": " + line);
                    Assert.IsFalse(Regex.IsMatch(line, @"[=×^/]|\d\s*%"), o.Name + " formula: " + line);
                }
        }

        [Test]
        public void HintsNeverGiveTheName()
        {
            var objs = Db().Data.Objects;
            foreach (var o in objs)
            {
                foreach (var other in objs)
                {
                    if (other.Name == "Sun" && o.BodyId != "sun") continue; // others may point at the Sun; its own hint may not
                    Assert.IsFalse(HasWord(o.HintLine, other.Name), o.Name + " hint names " + other.Name + ": " + o.HintLine);
                }
                foreach (var w in KindWords)
                    Assert.IsFalse(HasWord(o.HintLine, w), o.Name + " hint says '" + w + "': " + o.HintLine);
            }
        }

        // The shape clue is a dot or a ball: no hint speaks of a disc.
        [Test]
        public void NoDiscWordInHints()
        {
            foreach (var o in Db().Data.Objects)
                Assert.IsFalse(HasWord(o.HintLine, "disc"), o.Name + ": " + o.HintLine);
        }

        [Test]
        public void WowLineDoesNotRepeatName()
        {
            foreach (var o in Db().Data.Objects)
                Assert.IsFalse(o.WowLine.StartsWith(o.Name, StringComparison.OrdinalIgnoreCase), o.Name + ": " + o.WowLine);
        }

        // Ruling R11: new Wow/Hint lines carry no distance numbers (the game works them out from the data).
        [Test]
        public void LookLinesStateNoDistances()
        {
            foreach (var o in Db().Data.Objects)
                foreach (var line in new[] { o.WowLine, o.HintLine })
                    Assert.IsFalse(Regex.IsMatch(line, @"light-years?|years ago", RegexOptions.IgnoreCase), o.Name + ": " + line);
        }

        // Every distance written in a curated star's lines ("N light-years", "left N years ago")
        // lies within the Hipparcos parallax range, widened by 5 %.
        [Test]
        public void WrittenDistancesAgreeWithData()
        {
            var cat = StarCatalog.LoadCsv(File.OpenText(Path.Combine(TestPaths.DataDir, "bsc5.csv")));
            var facts = StarFacts.Load(File.OpenText(Path.Combine(TestPaths.DataDir, "star_facts.csv")), cat);
            var rx = new Regex(@"(\d[\d,]*(?:\.\d+)?) light-years|left (\d[\d,]*) years ago", RegexOptions.IgnoreCase);
            int checkedCount = 0;
            foreach (var o in Db().Data.Objects.Where(x => x.BodyId.StartsWith("hr:", StringComparison.Ordinal)))
            {
                int hr = int.Parse(o.BodyId.Substring(3));
                Assert.IsTrue(facts.TryGet(hr, out var f), o.Name);
                foreach (var line in new[] { o.CardLine, o.WowLine, o.HintLine })
                    foreach (Match m in rx.Matches(line ?? ""))
                    {
                        Assert.IsTrue(f.HasParallax && f.ParallaxMas > f.ParallaxErrMas, o.Name + " has no usable parallax: " + line);
                        double n = double.Parse((m.Groups[1].Success ? m.Groups[1] : m.Groups[2]).Value.Replace(",", ""), System.Globalization.CultureInfo.InvariantCulture);
                        double lo = 3261.6 / (f.ParallaxMas + f.ParallaxErrMas) * 0.95;
                        double hi = 3261.6 / (f.ParallaxMas - f.ParallaxErrMas) * 1.05;
                        Assert.That(n, Is.InRange(lo, hi), o.Name + ": " + line);
                        checkedCount++;
                    }
            }
            Assert.That(checkedCount, Is.GreaterThanOrEqualTo(5));
        }
    }
}
