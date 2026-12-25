using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace StarDiscovery.Core.Tests
{
    /// <summary>Tonight and Almanac lines by mode: Easy names, Normal names only what is known, Hard events only.</summary>
    public class EventLinesTests
    {
        static ContentDb Db() => LookLineContentTests.Db();

        // A new player: knows the Sun and the Moon only.
        static PlayerProgress Fresh() => new PlayerProgress();

        static PlayerProgress Knowing(params string[] names)
        {
            var p = Fresh();
            foreach (var n in names) p.KnownNames.Add(n);
            return p;
        }

        [Test]
        public void MeetingLines()
        {
            var c = Db();
            Assert.AreEqual("The Moon is next to Mars", EventLines.Meeting("moon", "planet:mars", GameMode.Easy, Fresh(), c, true));
            Assert.AreEqual("The Moon has a red neighbour tonight", EventLines.Meeting("moon", "planet:mars", GameMode.Normal, Fresh(), c, true));
            Assert.AreEqual("The Moon is next to Mars", EventLines.Meeting("moon", "planet:mars", GameMode.Normal, Knowing("Mars"), c, true));
            Assert.AreEqual("A golden light and a red light meet tonight",
                EventLines.Meeting("planet:saturn", "planet:mars", GameMode.Normal, Fresh(), c, true));
            Assert.AreEqual("The Moon has a red neighbour", EventLines.Meeting("moon", "planet:mars", GameMode.Normal, Fresh(), c, false));
            Assert.AreEqual("A golden light and a red light meet",
                EventLines.Meeting("planet:saturn", "planet:mars", GameMode.Normal, Fresh(), c, false));
            Assert.IsNull(EventLines.Meeting("moon", "planet:mars", GameMode.Hard, Knowing("Mars"), c, true));
        }

        [Test]
        public void MeetingNamesWhicheverIsKnownFirst()
        {
            var c = Db();
            // the known body leads, whichever side it is on; a name after "is next to" keeps "the" lower-case
            Assert.AreEqual("Mars has a golden neighbour tonight",
                EventLines.Meeting("planet:saturn", "planet:mars", GameMode.Normal, Knowing("Mars"), c, true));
            Assert.AreEqual("Mars is next to the Moon", EventLines.Meeting("planet:mars", "moon", GameMode.Easy, Fresh(), c, true));
            // a discovered body counts as known
            var p = Fresh();
            p.Discovered.Add("planet:mars");
            Assert.AreEqual("The Moon is next to Mars", EventLines.Meeting("moon", "planet:mars", GameMode.Normal, p, c, true));
        }

        [Test]
        public void MeetingArticleFitsTheColour()
        {
            var c = Db();
            // Arcturus is orange: "an orange", never "a orange"
            Assert.AreEqual("The Moon has an orange neighbour tonight", EventLines.Meeting("moon", "hr:5340", GameMode.Normal, Fresh(), c, true));
            Assert.AreEqual("An orange light and a red light meet tonight",
                EventLines.Meeting("hr:5340", "planet:mars", GameMode.Normal, Fresh(), c, true));
        }

        [Test]
        public void AlgolNamedOnlyWhenKnown()
        {
            var c = Db();
            Assert.AreEqual("Algol dims", EventLines.AlgolTitle(GameMode.Easy, Fresh(), c));
            Assert.AreEqual("A light dims", EventLines.AlgolTitle(GameMode.Normal, Fresh(), c));
            Assert.AreEqual("A light dims", EventLines.AlgolTitle(GameMode.Hard, Fresh(), c));
            Assert.AreEqual("Algol dims", EventLines.AlgolTitle(GameMode.Hard, Knowing("Algol"), c));
            Assert.AreEqual("Algol dims", EventLines.AlgolTitle(GameMode.Normal, Knowing("Algol"), c));
        }

        [Test]
        public void MoonWords()
        {
            Assert.AreEqual("Crescent Moon", EventLines.MoonWord(0.1));
            Assert.AreEqual("Half Moon", EventLines.MoonWord(0.5));
            Assert.AreEqual("Nearly full Moon", EventLines.MoonWord(0.8));
            Assert.AreEqual("Full Moon", EventLines.MoonWord(0.99));
            // edges
            Assert.AreEqual("Half Moon", EventLines.MoonWord(0.35));
            Assert.AreEqual("Nearly full Moon", EventLines.MoonWord(0.65));
            Assert.AreEqual("Full Moon", EventLines.MoonWord(0.97));
        }

        [Test]
        public void NamedAndDescribe()
        {
            var c = Db();
            Assert.AreEqual("Saturn", EventLines.Named("planet:saturn", GameMode.Easy, Fresh(), c));
            Assert.AreEqual("The Moon", EventLines.Named("moon", GameMode.Normal, Fresh(), c));
            Assert.IsNull(EventLines.Named("planet:saturn", GameMode.Normal, Fresh(), c));
            Assert.AreEqual("Saturn", EventLines.Named("planet:saturn", GameMode.Normal, Knowing("Saturn"), c));
            Assert.AreEqual("A steady golden light", EventLines.Describe("planet:saturn", GameMode.Normal, Fresh(), c));
            Assert.AreEqual("Saturn", EventLines.Describe("planet:saturn", GameMode.Easy, Fresh(), c));
            Assert.IsNull(EventLines.Named(null, GameMode.Easy, Fresh(), c));
        }

        [Test]
        public void PlanetBestLines()
        {
            var c = Db();
            Assert.AreEqual("Saturn at its best", EventLines.PlanetBest("planet:saturn", GameMode.Easy, Fresh(), c));
            Assert.AreEqual("A steady golden light at its best", EventLines.PlanetBest("planet:saturn", GameMode.Normal, Fresh(), c));
            Assert.IsNull(EventLines.PlanetBest("planet:saturn", GameMode.Hard, Knowing("Saturn"), c));
        }

        [Test]
        public void HardListsEventsOnly()
        {
            var c = Db();
            var p = Knowing("Mars", "Saturn", "Algol");
            AlmanacEntry E(AlmanacKind k, string title, params string[] bodies) => new AlmanacEntry { Kind = k, Title = title, BodyIds = bodies };

            Assert.IsNull(EventLines.AlmanacTitle(E(AlmanacKind.Meeting, null, "moon", "planet:mars"), GameMode.Hard, p, c));
            Assert.IsNull(EventLines.AlmanacTitle(E(AlmanacKind.PlanetBest, null, "planet:saturn"), GameMode.Hard, p, c));
            Assert.AreEqual("Total lunar eclipse", EventLines.AlmanacTitle(E(AlmanacKind.Eclipse, "Total lunar eclipse", "moon"), GameMode.Hard, p, c));
            Assert.AreEqual("Perseids meteors", EventLines.AlmanacTitle(E(AlmanacKind.Shower, "Perseids meteors"), GameMode.Hard, p, c));
            Assert.AreEqual("Station passes", EventLines.AlmanacTitle(E(AlmanacKind.StationPass, "Station passes", "sat:halden"), GameMode.Hard, p, c));
            Assert.AreEqual("Algol dims", EventLines.AlmanacTitle(E(AlmanacKind.Algol, null, "hr:936"), GameMode.Hard, p, c));
            Assert.AreEqual("A light dims", EventLines.AlmanacTitle(E(AlmanacKind.Algol, null, "hr:936"), GameMode.Hard, Fresh(), c));

            // Normal and Easy list them, through the same lines
            Assert.AreEqual("The Moon has a red neighbour",
                EventLines.AlmanacTitle(E(AlmanacKind.Meeting, null, "moon", "planet:mars"), GameMode.Normal, Fresh(), c));
            Assert.AreEqual("Saturn at its best",
                EventLines.AlmanacTitle(E(AlmanacKind.PlanetBest, null, "planet:saturn"), GameMode.Easy, Fresh(), c));
            Assert.IsNull(EventLines.AlmanacTitle(E(AlmanacKind.Meeting, null, "moon"), GameMode.Easy, Fresh(), c), "a meeting needs two bodies");
            Assert.IsNull(EventLines.AlmanacTitle(null, GameMode.Easy, Fresh(), c));
        }

        static readonly string[] HiddenKinds = { "star", "stars", "planet", "planets" };

        static void AssertNoLeak(string line, ContentDb c, string what)
        {
            Assert.IsFalse(string.IsNullOrEmpty(line), what + " is empty");
            foreach (var o in c.Data.Objects)
                if (o.BodyId != "moon")
                    Assert.IsFalse(LookLineContentTests.HasWord(line, o.Name), what + " names " + o.Name + ": " + line);
            foreach (var w in HiddenKinds)
                Assert.IsFalse(LookLineContentTests.HasWord(line, w), what + " says '" + w + "': " + line);
        }

        [Test]
        public void NormalNeverLeaksUnknownName()
        {
            var c = Db();
            var p = Fresh(); // every planet and named star unknown
            var planets = c.Data.Objects.Where(o => o.BodyId.StartsWith("planet:", StringComparison.Ordinal)).Select(o => o.BodyId).ToList();
            var stars = c.Data.Objects.Where(o => o.BodyId.StartsWith("hr:", StringComparison.Ordinal)).Select(o => o.BodyId).ToList();
            Assert.AreEqual(5, planets.Count);
            Assert.AreEqual(26, stars.Count);

            foreach (var id in planets.Concat(stars))
                AssertNoLeak(EventLines.Describe(id, GameMode.Normal, p, c), c, "Describe " + id);
            foreach (var pl in planets)
            {
                foreach (bool tonight in new[] { true, false })
                {
                    AssertNoLeak(EventLines.Meeting("moon", pl, GameMode.Normal, p, c, tonight), c, "Moon meets " + pl);
                    foreach (var other in planets.Where(x => x != pl))
                        AssertNoLeak(EventLines.Meeting(pl, other, GameMode.Normal, p, c, tonight), c, pl + " meets " + other);
                    foreach (var s in stars)
                        AssertNoLeak(EventLines.Meeting(pl, s, GameMode.Normal, p, c, tonight), c, pl + " meets " + s);
                }
                AssertNoLeak(EventLines.PlanetBest(pl, GameMode.Normal, p, c), c, "best " + pl);
            }
            foreach (var s in stars)
                AssertNoLeak(EventLines.Meeting("moon", s, GameMode.Normal, p, c, true), c, "Moon meets " + s);
            AssertNoLeak(EventLines.AlgolTitle(GameMode.Normal, p, c), c, "Algol");
        }

        [Test]
        public void WhereIsTheCompassPoint()
        {
            Assert.AreEqual("south", EventLines.Where(180));
            Assert.AreEqual("northeast", EventLines.Where(44));
            Assert.AreEqual("west to north", EventLines.WhereTo(268, 2));
            Assert.AreEqual("southwest", EventLines.WhereTo(220, 240), "one direction once (R4)");
            Assert.IsNull(EventLines.WhereTo(double.NaN, 240));
            Assert.IsNull(EventLines.Where(double.NaN), "unknown direction");
        }

        [Test]
        public void BonusLines()
        {
            Assert.AreEqual("+$10", EventLines.BonusText(10));
            Assert.AreEqual("Tonight bonus: +$5.", EventLines.BonusNotice(5));
            Assert.AreEqual("Tonight bonus: +$1,000.", EventLines.BonusNotice(1000));
            Assert.AreEqual("Tonight · ", EventLines.CardTitlePrefix);
            Assert.AreEqual("Nothing special tonight.", EventLines.NothingText);
            Assert.AreEqual("Station passes", EventLines.StationTitle);
        }

        [Test]
        public void KnownBodyNames()
        {
            var c = Db();
            Assert.AreEqual("Moon", BodyNames.Known("moon", Fresh(), c));
            Assert.IsNull(BodyNames.Known("planet:saturn", Fresh(), c));
            Assert.AreEqual("Saturn", BodyNames.Known("planet:saturn", Knowing("Saturn"), c));
            var p = Fresh();
            p.Discovered.Add("hr:936");
            Assert.AreEqual("Algol", BodyNames.Known("hr:936", p, c));
            Assert.IsNull(BodyNames.Known(null, p, c));
            Assert.IsNull(BodyNames.Known("moon", null, c));
        }
    }
}
