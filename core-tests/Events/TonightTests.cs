using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace StarDiscovery.Core.Tests
{
    /// <summary>
    /// Tonight's card: what it lists (real content and catalogue), when it shows, and its bonus. Real events as in
    /// SkyEventsTests (the Moon next to Mars on 2022-12-07; Saturn at opposition on 2026-10-04) and the Geminids'
    /// peak of 2026-12-14 (solar longitude 262.2 deg).
    /// </summary>
    public class TonightTests
    {
        // Istanbul without buildings (flat horizon), UTC+3, a dark-sky limit (as SkyEventsTests' Open).
        private static readonly Location Open = new Location { Id = "open", Name = "Open", LatDeg = 41.026, LonDegEast = 28.974, UtcOffsetHours = 3, BaseNelm = 6.0 };
        // The same sky under another id: another place.
        private static readonly Location Other = new Location { Id = "other", Name = "Other", LatDeg = 41.026, LonDegEast = 28.974, UtcOffsetHours = 3, BaseNelm = 6.0 };

        private const double Hour = 1.0 / 24.0, Minute = 1.0 / 1440.0;

        private static List<NamedStar> _stars;
        private static StarCatalog _cat;

        private static ContentDb Db() => LookLineContentTests.Db();
        private static StarCatalog Cat() => _cat ??= StarCatalog.LoadCsv(File.OpenText(Path.Combine(TestPaths.DataDir, "bsc5.csv")));
        private static List<NamedStar> Stars() => _stars ??= NamedStar.FromContent(Db(), Cat());

        private static double Jd(int y, int mo, int d, int h = 0) => AstroTime.JulianDay(y, mo, d + h / 24.0);

        /// <summary>The night key of the evening of a local date (20:00 local).</summary>
        private static int Night(int y, int mo, int d, Location loc) => MeteorShowers.NightKey(Jd(y, mo, d, 20) - loc.UtcOffsetHours / 24.0, loc);

        /// <summary>Ten minutes into the night's dark part.</summary>
        private static double Dusk(int night, Location loc) => MeteorShowers.DarkPart(night, loc).Start + 10 * Minute;

        private static List<StationPass> Passes(int night, Location loc)
        {
            double a = MeteorShowers.NightStartJdUt(night, loc);
            return StationPasses.At(loc, a, a + 1.0, null);
        }

        private static List<TonightItem> Build(int night, Location loc, PlayerProgress p) =>
            Tonight.Build(Dusk(night, loc), loc, p, Db(), Stars(), Passes(night, loc));

        private static PlayerProgress Player(GameMode m = GameMode.Normal) => new PlayerProgress { Mode = m };

        /// <summary>The first night from night0 (within days) whose Normal list has an item with this id.</summary>
        private static (int Night, List<TonightItem> Items) FirstWith(int night0, int days, string id, Location loc, PlayerProgress p = null)
        {
            for (int n = night0; n < night0 + days; n++)
            {
                var items = Build(n, loc, p ?? Player());
                if (items.Any(i => i.Id == id)) return (n, items);
            }
            Assert.Fail("no night with " + id);
            return default;
        }

        [Test]
        public void AtMostFiveSortedByTime()
        {
            int first = Night(2026, 12, 1, Open), listed = 0;
            for (int n = first; n < first + 30; n++)
            {
                var items = Build(n, Open, Player());
                listed += items.Count;
                Assert.LessOrEqual(items.Count, Tonight.MaxItems, "night " + n);
                for (int i = 1; i < items.Count; i++) Assert.LessOrEqual(items[i - 1].JdUt, items[i].JdUt, "by time, night " + n);
                Assert.AreEqual(items.Count, items.Select(i => i.Id).Distinct().Count(), "ids unique, night " + n);
                foreach (var i in items) Assert.AreEqual(n, MeteorShowers.NightKey(i.JdUt, Open), i.Id + " is on the night");
            }
            Assert.Greater(listed, 30, "December nights list things");
        }

        [Test]
        public void MeetingReplacesItsBodies()
        {
            var items = Build(Night(2022, 12, 7, Open), Open, Player());
            var meet = items.Single(i => i.Id == "meet:moon:planet:mars");
            Assert.AreEqual(TonightKind.Meeting, meet.Kind);
            CollectionAssert.AreEqual(new[] { "moon", "planet:mars" }, meet.BodyIds);
            Assert.AreEqual(Tonight.MeetingBonus, meet.Bonus);
            Assert.That(meet.JdUt, Is.InRange(meet.StartJdUt, meet.EndJdUt));
            Assert.IsFalse(items.Any(i => i.Id == "moon" || i.Id == "planet:mars"), "not listed alone");
        }

        [Test]
        public void HardOnlyEvents()
        {
            var events = new[] { TonightKind.Eclipse, TonightKind.Algol, TonightKind.Pass, TonightKind.Shower };
            int first = Night(2026, 12, 1, Open), listed = 0;
            var nights = Enumerable.Range(first, 30).Append(Night(2022, 12, 7, Open));
            foreach (int n in nights)
            {
                var items = Build(n, Open, Player(GameMode.Hard));
                listed += items.Count;
                foreach (var i in items) CollectionAssert.Contains(events, i.Kind, i.Id + " in Hard");
            }
            Assert.Greater(listed, 0, "Hard still lists events");
        }

        [Test]
        public void GeminidsWithRate()
        {
            int night = Night(2026, 12, 13, Open);
            var items = Build(night, Open, Player());
            var g = items.Single(i => i.Id == "shower:geminids");
            Assert.AreEqual(TonightKind.Shower, g.Kind);
            Assert.AreEqual("geminids", g.ShowerId);
            Assert.GreaterOrEqual(g.RatePerHour, Tonight.MinShowerRate);
            var (a, b) = MeteorShowers.DarkPart(night, Open);
            Assert.That(g.JdUt, Is.InRange(a, b), "in the dark part");
            Assert.AreEqual(MeteorShowers.BestMoment(MeteorShowers.Find("geminids"), night, Open).JdUt, g.JdUt, 1e-9);
            Assert.AreEqual(Tonight.ShowerBonus, g.Bonus);
        }

        [Test]
        public void AlgolAndPass()
        {
            // a night with Algol's dip: its item at the dip's faintest moment
            int first = Night(2026, 12, 1, Open);
            bool algol = false;
            for (int n = first; n < first + 30 && !algol; n++)
            {
                var dip = SkyEvents.AlgolDip(NightScan.For(n, Open, Stars()));
                if (dip == null) continue;
                algol = true;
                var item = Build(n, Open, Player()).Single(i => i.Id == "algol");
                Assert.AreEqual(TonightKind.Algol, item.Kind);
                Assert.AreEqual(dip.BestJdUt, item.JdUt, 1e-9);
                Assert.AreEqual(Tonight.AlgolBonus, item.Bonus);
            }
            Assert.IsTrue(algol, "a dip in December");

            // two Halden passes in one night (not over before dusk): one Pass item, the brighter
            bool two = false, early = false;
            for (int n = first; n < first + 30; n++)
            {
                double a = MeteorShowers.NightStartJdUt(n, Open), dusk = MeteorShowers.DarkPart(n, Open).Start;
                var all = StationPasses.Halden(a, a + 1.0, Open);
                if (all.Any(x => x.EndJdUt < dusk))
                {
                    early = true;
                    var listed = Build(n, Open, Player()).Where(i => i.Kind == TonightKind.Pass);
                    Assert.IsTrue(listed.All(i => i.EndJdUt >= dusk), "a pass over before the card comes is not listed");
                }
                var passes = all.Where(x => x.EndJdUt >= dusk).ToList();
                if (two || passes.Count < 2) continue;
                two = true;
                var items = Build(n, Open, Player());
                var pass = items.Single(i => i.Kind == TonightKind.Pass);
                var brightest = passes.OrderBy(x => x.PeakMag).First();
                Assert.AreEqual("pass:" + brightest.LogId, pass.Id);
                Assert.AreEqual(brightest.LogId, pass.SatelliteLogId);
                Assert.AreEqual(brightest.StartJdUt, pass.JdUt, 1e-9);
                Assert.AreEqual(brightest.StartJdUt, pass.StartJdUt, 1e-9);
                Assert.AreEqual(brightest.EndJdUt, pass.EndJdUt, 1e-9);
                Assert.AreEqual(brightest.StartAzDeg, pass.AzDeg, 1e-9);
                Assert.AreEqual(brightest.EndAzDeg, pass.EndAzDeg, 1e-9);
                Assert.AreEqual(Tonight.PassBonus, pass.Bonus);
            }
            Assert.IsTrue(two, "a night with two Halden passes in December");
            Assert.IsTrue(early, "a Halden pass in evening twilight in December");
        }

        [Test]
        public void NoDarkNightNothingListed()
        {
            var tromso = new Location { Id = "tromso", Name = "Tromso", LatDeg = 69.65, LonDegEast = 18.96, UtcOffsetHours = 2, BaseNelm = 6.0 };
            int night = Night(2026, 6, 21, tromso);
            double a = MeteorShowers.NightStartJdUt(night, tromso);
            var p = Player(GameMode.Easy);
            Assert.IsEmpty(Tonight.Build(a + 0.5, tromso, p, Db(), Stars(), Passes(night, tromso)));
            for (double t = a; t < a + 1.0; t += 30 * Minute) Assert.IsFalse(Tonight.ShouldShow(p, t, tromso), "no card at " + t);
        }

        [Test]
        public void CardOncePerPlaceAndNight()
        {
            var p = Player();
            int night = Night(2026, 12, 15, Open);
            double dusk = Dusk(night, Open);
            Assert.IsFalse(Tonight.ShouldShow(p, MeteorShowers.NightStartJdUt(night, Open) + 2 * Hour, Open), "not before dusk (14:00)");
            Assert.IsTrue(Tonight.ShouldShow(p, dusk, Open));
            Tonight.MarkShown(p, dusk, Open);
            CollectionAssert.AreEquivalent(new[] { Tonight.SeenKey("open", night) }, p.TonightSeen);
            Assert.AreEqual("open:" + night, Tonight.SeenKey("open", night));
            Assert.IsFalse(Tonight.ShouldShow(p, dusk, Open));
            Assert.IsFalse(Tonight.ShouldShow(p, dusk + 2 * Hour, Open), "a skip inside the night");
            Assert.IsTrue(Tonight.ShouldShow(p, Dusk(night + 1, Open), Open), "next night");
            // another place the same night, then back
            Assert.IsTrue(Tonight.ShouldShow(p, dusk + 2 * Hour, Other));
            Tonight.MarkShown(p, dusk + 2 * Hour, Other);
            Assert.IsFalse(Tonight.ShouldShow(p, dusk + 3 * Hour, Other));
            Assert.IsFalse(Tonight.ShouldShow(p, dusk + 3 * Hour, Open), "back to the first place: seen there already (per place)");
        }

        [Test]
        public void BonusOncePerPlaceNightItem()
        {
            int first = Night(2026, 12, 1, Open);
            var (night, items) = FirstWith(first, 30, "planet:saturn", Open);
            var saturn = items.Single(i => i.Id == "planet:saturn");
            Assert.AreEqual(TonightKind.Planet, saturn.Kind);
            Assert.AreEqual(Tonight.PlanetBonus, saturn.Bonus);
            double t = saturn.JdUt;

            var p = Player();
            p.Money = 100;
            Assert.AreEqual(10, Tonight.OnBodyLogged(p, items, Open, "planet:saturn", t, false));
            Assert.AreEqual(110, p.Money);
            string key = "tonight:open:" + night + ":planet:saturn";
            Assert.AreEqual(key, Tonight.PaidKey("open", night, "planet:saturn"));
            CollectionAssert.Contains(p.TonightPaid, key);
            Assert.IsTrue(Tonight.IsPaid(p, "open", night, "planet:saturn"));
            Assert.AreEqual(0, Tonight.OnBodyLogged(p, items, Open, "planet:saturn", t + Hour, false), "once");
            Assert.AreEqual(110, p.Money);
            Assert.AreEqual(0, Tonight.OnBodyLogged(p, items, Open, "planet:saturn", t + 1.0, false), "only on the items' night");

            var (next, nextItems) = FirstWith(night + 1, 10, "planet:saturn", Open);
            double tn = nextItems.Single(i => i.Id == "planet:saturn").JdUt;
            Assert.AreEqual(10, Tonight.OnBodyLogged(p, nextItems, Open, "planet:saturn", tn, false), "night " + next);

            var easy = Player(GameMode.Easy);
            Assert.AreEqual(5, Tonight.OnBodyLogged(easy, items, Open, "planet:saturn", t, false));
            Assert.AreEqual(5, easy.Money);

            var named = Player();
            named.EasyNamed.Add("planet:saturn");
            Assert.AreEqual(5, Tonight.OnBodyLogged(named, items, Open, "planet:saturn", t, false));

            var live = Player();
            Assert.AreEqual(0, Tonight.OnBodyLogged(live, items, Open, "planet:saturn", t, true));
            Assert.AreEqual(0, live.Money);
            Assert.IsEmpty(live.TonightPaid, "nothing stored in Live sky");

            Assert.AreEqual(0, Tonight.OnBodyLogged(Player(), items, Open, "planet:neptune", t, false), "not listed");
        }

        /// <summary>Ruling R9: a meeting pays half when any of its bodies is half-pay; BonusFor says the same.</summary>
        [Test]
        public void MeetingPaysHalfWhenEitherBodyIsHalfPay()
        {
            var items = Build(Night(2022, 12, 7, Open), Open, Player());
            var meet = items.Single(i => i.Id == "meet:moon:planet:mars");

            var named = Player();
            named.EasyNamed.Add("moon");
            Assert.AreEqual(10, Tonight.BonusFor(named, meet), "the card shows half");
            Assert.AreEqual(10, Tonight.OnBodyLogged(named, items, Open, "planet:mars", meet.JdUt, false), "Mars logged, the Moon Easy-named: half");
            Assert.AreEqual(10, named.Money);

            var other = Player();
            other.EasyNamed.Add("planet:mars");
            Assert.AreEqual(10, Tonight.OnBodyLogged(other, items, Open, "moon", meet.JdUt, false), "either body");

            var easy = Player(GameMode.Easy);
            Assert.AreEqual(10, Tonight.BonusFor(easy, meet));
            Assert.AreEqual(10, Tonight.OnBodyLogged(easy, items, Open, "moon", meet.JdUt, false));

            var full = Player();
            Assert.AreEqual(20, Tonight.BonusFor(full, meet));
            Assert.AreEqual(20, Tonight.OnBodyLogged(full, items, Open, "moon", meet.JdUt, false), "neither: full");

            // the other kinds as before: by their own body (planets), Easy only (passes, showers); eclipses 0
            var p = Player();
            p.EasyNamed.Add("moon");
            foreach (var it in items)
            {
                int expected = it.Kind == TonightKind.Eclipse ? 0
                    : it.Kind == TonightKind.Meeting ? it.Bonus / 2
                    : (it.Kind == TonightKind.Moon || it.Kind == TonightKind.Planet || it.Kind == TonightKind.Algol) && it.BodyIds[0] == "moon" ? it.Bonus / 2
                    : it.Bonus;
                Assert.AreEqual(expected, Tonight.BonusFor(p, it), it.Id);
            }
        }

        [Test]
        public void WindowsCount()
        {
            // the Moon next to Mars: Mars logged in the meeting window
            var items = Build(Night(2022, 12, 7, Open), Open, Player());
            var meet = items.Single(i => i.Id == "meet:moon:planet:mars");
            Assert.AreEqual(20, Tonight.OnBodyLogged(Player(), items, Open, "planet:mars", meet.JdUt, false));
            Assert.AreEqual(20, Tonight.OnBodyLogged(Player(), items, Open, "moon", meet.StartJdUt, false), "either body");
            Assert.AreEqual(0, Tonight.OnBodyLogged(Player(), items, Open, "planet:mars", meet.EndJdUt + 20 * Minute, false), "outside");
            Assert.AreEqual(20, Tonight.BonusFor(Player(), meet));

            // Algol: within 2.5 h of its faintest
            int first = Night(2026, 12, 1, Open);
            var (_, algolItems) = FirstWith(first, 30, "algol", Open);
            var algol = algolItems.Single(i => i.Id == "algol");
            Assert.AreEqual(25, Tonight.OnBodyLogged(Player(), algolItems, Open, "hr:936", algol.JdUt + 2.4 * Hour, false));
            Assert.AreEqual(25, Tonight.OnBodyLogged(Player(), algolItems, Open, "hr:936", algol.JdUt - 2.4 * Hour, false));
            Assert.AreEqual(0, Tonight.OnBodyLogged(Player(), algolItems, Open, "hr:936", algol.JdUt + 2.6 * Hour, false));

            // a station pass: the station clicked during it
            List<TonightItem> passItems = null;
            for (int n = first; n < first + 30 && passItems == null; n++)
            {
                var b = Build(n, Open, Player());
                if (b.Any(i => i.Kind == TonightKind.Pass)) passItems = b;
            }
            Assert.IsNotNull(passItems, "a pass in December");
            var pass = passItems.Single(i => i.Kind == TonightKind.Pass);
            double mid = 0.5 * (pass.StartJdUt + pass.EndJdUt);
            var p = Player();
            Assert.AreEqual(15, Tonight.OnSatelliteLogged(p, passItems, Open, pass.SatelliteLogId, mid, false));
            Assert.AreEqual(0, Tonight.OnSatelliteLogged(p, passItems, Open, pass.SatelliteLogId, mid, false), "again");
            Assert.AreEqual(0, Tonight.OnSatelliteLogged(Player(), passItems, Open, "satellite:other", mid, false), "another logId");
            Assert.AreEqual(15, Tonight.OnSatelliteLogged(Player(), passItems, Open, pass.SatelliteLogId, pass.EndJdUt + 0.9 * Minute, false), "a minute's grace");
            Assert.AreEqual(0, Tonight.OnSatelliteLogged(Player(), passItems, Open, pass.SatelliteLogId, pass.EndJdUt + 2 * Minute, false), "after it");
            Assert.AreEqual(0, Tonight.OnSatelliteLogged(Player(), passItems, Open, pass.SatelliteLogId, mid, true), "Live sky");

            // a meteor noted on a shower night
            var gem = Build(Night(2026, 12, 13, Open), Open, Player());
            Assert.AreEqual(1, gem.Count(i => i.Kind == TonightKind.Shower));
            double during = gem.Single(i => i.Kind == TonightKind.Shower).JdUt;
            var q = Player();
            Assert.AreEqual(10, Tonight.OnMeteorNoted(q, gem, Open, during, false));
            Assert.AreEqual(0, Tonight.OnMeteorNoted(q, gem, Open, during + 10 * Minute, false), "once");
            Assert.AreEqual(0, Tonight.OnMeteorNoted(Player(), gem, Open, during, true), "Live sky");
        }

        [Test]
        public void TonightRows()
        {
            var c = Db();
            // Saturn at opposition: up all night, highest in the south
            var items = Build(Night(2026, 10, 4, Open), Open, Player(GameMode.Easy));
            var saturn = items.Single(i => i.Id == "planet:saturn");
            Assert.AreEqual(TonightWhen.AllNight, saturn.When);
            Assert.AreEqual("south", EventLines.Where(saturn.AzDeg));
            Assert.AreEqual("Saturn · south · all night", EventLines.TonightRow(saturn, GameMode.Easy, Player(GameMode.Easy), c, Open));
            Assert.AreEqual("A steady golden light · south · all night", EventLines.TonightRow(saturn, GameMode.Normal, Player(), c, Open),
                "Normal: the hint until Saturn is known");
            var knows = Player();
            knows.KnownNames.Add("Saturn");
            Assert.AreEqual("Saturn · south · all night", EventLines.TonightRow(saturn, GameMode.Normal, knows, c, Open));
            Assert.IsNull(EventLines.TonightRow(saturn, GameMode.Hard, Player(GameMode.Hard), c, Open));

            // a station pass
            var rx = new Regex(@"^Station passes · \d\d:\d\d · \w+ to \w+$");
            int first = Night(2026, 12, 1, Open);
            bool found = false;
            for (int n = first; n < first + 30 && !found; n++)
            {
                var pass = Build(n, Open, Player()).SingleOrDefault(i => i.Kind == TonightKind.Pass);
                if (pass == null || EventLines.Where(pass.AzDeg) == EventLines.Where(pass.EndAzDeg)) continue;
                found = true;
                foreach (var m in new[] { GameMode.Easy, GameMode.Normal, GameMode.Hard })
                    StringAssert.IsMatch(rx.ToString(), EventLines.TonightRow(pass, m, Player(m), c, Open));
            }
            Assert.IsTrue(found, "a pass across two directions in December");
        }

        [Test]
        public void FromRowLooksWhereItRises()
        {
            // December 2026: Jupiter rises in the evening ("from"); its row points where it comes up, not where it peaks
            int first = Night(2026, 12, 1, Open);
            var (night, items) = FirstWith(first, 30, "planet:jupiter", Open);
            var jup = items.Single(i => i.Id == "planet:jupiter");
            Assert.AreEqual(TonightWhen.From, jup.When);
            var s = NightScan.For(night, Open, Stars());
            int k = (int)Math.Round((jup.StartJdUt - s.DarkStart) / NightScan.StepDays);
            Assert.AreEqual(s.Solar(k).Single(b => b.Id == "planet:jupiter").Horizontal.AzDeg, jup.AzDeg, 1e-9, "at the start");
            CollectionAssert.Contains(new[] { "northeast", "east", "southeast" }, EventLines.Where(jup.AzDeg));
            StringAssert.StartsWith("Jupiter · " + EventLines.Where(jup.AzDeg) + " · from ",
                EventLines.TonightRow(jup, GameMode.Easy, Player(GameMode.Easy), Db(), Open));
            // an "until" row keeps the best moment's direction (Saturn, highest at dusk in the south)
            var (_, sat) = FirstWith(first, 30, "planet:saturn", Open);
            var saturn = sat.Single(i => i.Id == "planet:saturn");
            Assert.AreEqual(TonightWhen.Until, saturn.When);
            Assert.AreEqual("south", EventLines.Where(saturn.AzDeg));
        }

        [Test]
        public void HardNeverPaysHiddenKinds()
        {
            // lists built in Normal, paid to a player now in Hard
            var meetItems = Build(Night(2022, 12, 7, Open), Open, Player());
            var meet = meetItems.Single(i => i.Id == "meet:moon:planet:mars");
            int first = Night(2026, 12, 1, Open);
            var (_, satItems) = FirstWith(first, 30, "planet:saturn", Open);
            double t = satItems.Single(i => i.Id == "planet:saturn").JdUt;
            var hard = Player(GameMode.Hard);
            Assert.AreEqual(0, Tonight.OnBodyLogged(hard, meetItems, Open, "planet:mars", meet.JdUt, false), "meeting");
            Assert.AreEqual(0, Tonight.OnBodyLogged(hard, satItems, Open, "planet:saturn", t, false), "planet");
            Assert.AreEqual(0, Tonight.OnBodyLogged(hard, satItems, Open, "moon", t, false), "Moon");
            Assert.AreEqual(0, hard.Money);
            Assert.IsEmpty(hard.TonightPaid);
            // events still pay in Hard
            var (_, algolItems) = FirstWith(first, 30, "algol", Open);
            var algol = algolItems.Single(i => i.Id == "algol");
            Assert.AreEqual(25, Tonight.OnBodyLogged(hard, algolItems, Open, "hr:936", algol.JdUt, false));
        }

        [Test]
        public void LunarEclipseNightListsTheMoonOnce()
        {
            // the total lunar eclipse of 2025-09-07, seen rising from Istanbul (NASA: totality 17:30-18:53 UT)
            var items = Build(Night(2025, 9, 7, Open), Open, Player(GameMode.Easy));
            var ecl = items.Single(i => i.Kind == TonightKind.Eclipse);
            CollectionAssert.AreEqual(new[] { "moon" }, ecl.BodyIds);
            Assert.AreEqual("Total lunar eclipse", ecl.EclipseTitle);
            Assert.IsFalse(items.Any(i => i.Kind == TonightKind.Moon), "the Moon is not listed again alone");
            // without the eclipse the Moon would be up that night
            var s = NightScan.For(Night(2025, 9, 7, Open), Open, Stars(), 0);
            Assert.IsTrue(SkyEvents.BodiesUp(s).Any(w => w.BodyIds[0] == "moon"));
        }

        [Test]
        public void RowTemplates()
        {
            var c = Db();
            var p = Player(GameMode.Easy);
            // 2026-12-15 17:00 UT = 20:00 local in Open (UTC+3)
            double t = Jd(2026, 12, 15, 17);
            string Row(TonightItem i, GameMode m = GameMode.Easy) => EventLines.TonightRow(i, m, Player(m), c, Open);

            var planet = new TonightItem { Id = "planet:jupiter", Kind = TonightKind.Planet, BodyIds = new[] { "planet:jupiter" }, JdUt = t, StartJdUt = t - Hour, EndJdUt = t + 3 * Hour, AzDeg = 90 };
            planet.When = TonightWhen.Until;
            Assert.AreEqual("Jupiter · east · until 23:00", Row(planet));
            planet.When = TonightWhen.From;
            Assert.AreEqual("Jupiter · east · from 19:00", Row(planet));
            planet.When = TonightWhen.At;
            Assert.AreEqual("Jupiter · east · 20:00", Row(planet), "the best moment");

            var moon = new TonightItem { Id = "moon", Kind = TonightKind.Moon, BodyIds = new[] { "moon" }, JdUt = t, AzDeg = 135, Illum = 0.5, When = TonightWhen.AllNight };
            Assert.AreEqual("Half Moon · southeast · all night", Row(moon));
            Assert.AreEqual("Half Moon · southeast · all night", Row(moon, GameMode.Normal));
            Assert.IsNull(Row(moon, GameMode.Hard));

            var meet = new TonightItem { Id = "meet:moon:planet:mars", Kind = TonightKind.Meeting, BodyIds = new[] { "moon", "planet:mars" }, JdUt = t, AzDeg = 90 };
            Assert.AreEqual("The Moon is next to Mars · east · 20:00", Row(meet));
            Assert.AreEqual("The Moon has a red neighbour tonight · east · 20:00", Row(meet, GameMode.Normal));
            Assert.IsNull(Row(meet, GameMode.Hard));

            var pass = new TonightItem { Id = "pass:satellite:station", Kind = TonightKind.Pass, SatelliteLogId = "satellite:station", JdUt = t, AzDeg = 270, EndAzDeg = 0 };
            Assert.AreEqual("Station passes · 20:00 · west to north", Row(pass, GameMode.Hard));
            pass.EndAzDeg = 230;
            Assert.AreEqual("Station passes · 20:00 · west to southwest", Row(pass));
            pass.EndAzDeg = 275;
            Assert.AreEqual("Station passes · 20:00 · west", Row(pass), "one direction once");

            var shower = new TonightItem { Id = "shower:geminids", Kind = TonightKind.Shower, ShowerId = "geminids", JdUt = t, AzDeg = 70, RatePerHour = 23.0 };
            Assert.AreEqual("Geminids meteors · east · best 20:00 · about 25 an hour", Row(shower, GameMode.Hard));
            shower.RatePerHour = 6.5;
            Assert.AreEqual("Geminids meteors · east · best 20:00 · about 7 an hour", Row(shower), "the whole number under 10");
            shower.RatePerHour = 12.4;
            Assert.AreEqual("Geminids meteors · east · best 20:00 · about 10 an hour", Row(shower));

            var ecl = new TonightItem { Id = "eclipse", Kind = TonightKind.Eclipse, BodyIds = new[] { "moon" }, EclipseTitle = "Total lunar eclipse", JdUt = t, StartJdUt = t, EndJdUt = t + Hour, AzDeg = 180 };
            Assert.AreEqual("Total lunar eclipse · south · 20:00–21:00", Row(ecl, GameMode.Hard));

            var algol = new TonightItem { Id = "algol", Kind = TonightKind.Algol, BodyIds = new[] { "hr:936" }, JdUt = t, AzDeg = 45 };
            Assert.AreEqual("Algol dims · northeast · faintest 20:00", Row(algol));
            Assert.AreEqual("A light dims · northeast · faintest 20:00", Row(algol, GameMode.Normal));
            Assert.AreEqual("A light dims · northeast · faintest 20:00", Row(algol, GameMode.Hard));
            Assert.IsNull(EventLines.TonightRow(null, GameMode.Easy, p, c, Open));
        }

        [Test]
        public void BestApertureIsTheOwnedTelescopes()
        {
            var c = Db();
            var p = Player();
            Assert.AreEqual(0, Tonight.BestApertureMm(p, c), "none");
            p.Owned.Add("scope_50");
            Assert.AreEqual(50, Tonight.BestApertureMm(p, c));
            var big = c.Data.Telescopes.OrderByDescending(s => s.ApertureMm).First();
            p.Owned.Add(big.Id);
            p.Owned.Add("eyepiece_25"); // not a telescope
            Assert.AreEqual(big.ApertureMm, Tonight.BestApertureMm(p, c));
        }

        [Test]
        public void OldSaveLoadsWithoutTonightFields()
        {
            var o = JObject.Parse(SaveGame.ToJson(new PlayerProgress()));
            o.Remove("TonightPaid");
            o.Remove("TonightSeen");
            var p = SaveGame.FromJson(o.ToString());
            Assert.IsNotNull(p.TonightPaid);
            Assert.IsEmpty(p.TonightPaid);
            Assert.IsNotNull(p.TonightSeen);
            Assert.IsEmpty(p.TonightSeen);

            o["TonightPaid"] = null;
            p = SaveGame.FromJson(o.ToString());
            Assert.IsNotNull(p.TonightPaid);
            Assert.IsEmpty(p.TonightPaid);

            // and both round-trip
            var q = new PlayerProgress();
            q.TonightSeen.Add("open:2461390");
            q.TonightPaid.Add("tonight:open:2461390:moon");
            var back = SaveGame.FromJson(SaveGame.ToJson(q));
            CollectionAssert.AreEquivalent(new[] { "open:2461390" }, back.TonightSeen);
            CollectionAssert.AreEquivalent(q.TonightPaid, back.TonightPaid);
        }

        [Test]
        public void TonightBuildIsQuick()
        {
            var street = Db().Location("istanbul_street");
            int night = Night(2026, 12, 15, street);
            var passes = Passes(night, street);
            var p = Player();
            p.Owned.Add("scope_80");
            Tonight.Build(Dusk(night - 1, street), street, p, Db(), Stars(), Passes(night - 1, street)); // warm up (JIT)
            var sw = Stopwatch.StartNew();
            Tonight.Build(Dusk(night, street), street, p, Db(), Stars(), passes);
            sw.Stop();
            Assert.Less(sw.Elapsed.TotalSeconds, 0.5, sw.Elapsed.TotalMilliseconds + " ms");
        }
    }
}
