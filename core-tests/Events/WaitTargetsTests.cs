using System;
using System.IO;
using System.Linq;
using NUnit.Framework;

namespace StarDiscovery.Core.Tests
{
    public class WaitTargetsTests
    {
        private static readonly Location Open = new Location { Id = "open", Name = "Open", LatDeg = 41.026, LonDegEast = 28.974, UtcOffsetHours = 3 };
        private static readonly double Start = AstroTime.JulianDay(new DateTime(2026, 12, 15, 18, 0, 0, DateTimeKind.Utc)); // 21:00 local
        private const double Sec = 1.0 / 86400.0;

        private static Location Street() =>
            ContentDb.FromJson(File.ReadAllText(Path.Combine(TestPaths.DataDir, "content.json"))).Location("istanbul_street");

        private static Horizontal Body(double jd, Location loc, int i) => SkyModel.SolarSystem(jd, loc)[i].Horizontal;
        private static bool Up(double jd, Location loc, int i) { var h = Body(jd, loc, i); return h.AltDeg > 0 && h.AltDeg > loc.MaskAltAt(h.AzDeg); }
        private static double SunAlt(double jd, Location loc) => Body(jd, loc, 0).AltDeg;

        // The state each entry waits for (independent of WaitTargets).
        private static bool State(WaitKind k, double jd, Location loc, string planet)
        {
            switch (k)
            {
                case WaitKind.Dark: return SunAlt(jd, loc) < -18;
                case WaitKind.Moonrise: return Up(jd, loc, 1);
                case WaitKind.Moonset: return !Up(jd, loc, 1);
                case WaitKind.PlanetRise: return Up(jd, loc, 2 + Array.IndexOf(WaitTargets.PlanetIds, planet));
                case WaitKind.Dawn: return SunAlt(jd, loc) > -12;
                case WaitKind.Daytime: return Up(jd, loc, 0);
                default: throw new ArgumentException();
            }
        }

        [Test]
        public void WaitTargetsForwardOnly()
        {
            var kinds = new[] { WaitKind.Dark, WaitKind.Moonrise, WaitKind.Moonset, WaitKind.Dawn, WaitKind.Daytime };
            int hits = 0, nulls = 0;
            foreach (var loc in new[] { Open, Street() })
                for (double from = Start; from < Start + 2; from += 0.25)
                {
                    var cases = kinds.Select(k => (k, (string)null))
                        .Concat(WaitTargets.PlanetIds.Select(id => (WaitKind.PlanetRise, id)));
                    foreach (var (k, planet) in cases)
                    {
                        var r = WaitTargets.Find(k, from, loc, false, planet);
                        if (r.Jd == null)
                        {
                            nulls++;
                            Assert.AreEqual(WaitTargets.NotSoonText, r.Reason, k + " " + planet);
                            continue;
                        }
                        hits++;
                        double jd = r.Jd.Value;
                        Assert.Greater(jd, from, k + " " + planet + ": forward only");
                        Assert.LessOrEqual(jd - from, WaitTargets.HorizonDays + 1e-9);
                        Assert.IsTrue(State(k, jd, loc, planet), k + " " + planet + " holds at the moment returned");
                        Assert.IsFalse(State(k, jd - 10 * Sec, loc, planet), k + " " + planet + " starts there (to seconds)");
                        // nothing starts earlier: from "from" to the moment it never turns from false to true
                        bool prev = State(k, from, loc, planet);
                        for (double t = from + 1.0 / 96; t < jd - 1.0 / 96; t += 1.0 / 96)
                        {
                            bool cur = State(k, t, loc, planet);
                            Assert.IsFalse(!prev && cur, k + " " + planet + " started earlier, at " + t);
                            prev = cur;
                        }
                    }
                }
            Assert.Greater(hits, 50);
            Assert.AreEqual(0, nulls, "in Istanbul everything starts within two days (the no-start case: NoRiseIn48h)");
        }

        [Test]
        public void AlreadySo_WaitsForTheNextStart()
        {
            var street = Street();
            // the game's start: 21:00, dark, the Moon up over the roofs, Saturn up in the south
            var dark = WaitTargets.Next(WaitKind.Dark, Start, street, false).Value;
            Assert.AreEqual(1.0, dark - Start, 0.1, "dark now: tomorrow evening's dark");
            Assert.Less(SunAlt(dark, street), -18);

            Assert.IsTrue(Up(Start, street, 1));
            var rise = WaitTargets.Next(WaitKind.Moonrise, Start, street, false).Value;
            var set = WaitTargets.Next(WaitKind.Moonset, Start, street, false).Value;
            Assert.Greater(rise, set, "the Moon is up: its next rise comes after it sets");
            Assert.IsTrue(Up(rise, street, 1));

            Assert.IsTrue(Up(Start, street, 6));
            var saturn = WaitTargets.Next(WaitKind.PlanetRise, Start, street, false, "planet:saturn").Value;
            Assert.Greater(saturn, Start + 0.5, "Saturn is up: the next evening's rise");
            Assert.IsTrue(WaitTargets.RisingPlanets(Start, street).Any(x => x.PlanetId == "planet:saturn" && x.Jd == saturn),
                "a planet up now that sets and rises again within 48 h is listed");

            double evening = Start - 2.0 / 24.0; // 19:00: twilight over, but "Dawn" means the next morning
            var dawn = WaitTargets.Next(WaitKind.Dawn, evening, street, false).Value;
            Assert.AreEqual(7.3, (street.JdUtToLocal(dawn) - street.JdUtToLocal(evening).Date.AddDays(1)).TotalHours, 0.3);
            double noon = Start + 15.0 / 24.0; // 12:00 local: Daytime means tomorrow's
            var day = WaitTargets.Next(WaitKind.Daytime, noon, street, false).Value;
            Assert.AreEqual(1.0, day - noon, 0.2);

            Assert.Throws<ArgumentException>(() => WaitTargets.Find(WaitKind.PlanetRise, Start, street, false, "planet:pluto"));
        }

        [Test]
        public void List_IsTheWholeMenu_SameAsOneByOne()
        {
            var street = Street();
            var list = WaitTargets.List(Start, street, true);
            var kinds = list.Select(e => e.Kind).ToList();
            Assert.AreEqual(WaitKind.Dark, kinds[0]);
            Assert.AreEqual(WaitKind.Daytime, kinds[kinds.Count - 1]);
            foreach (var e in list)
            {
                var one = WaitTargets.Find(e.Kind, Start, street, true, e.PlanetId);
                Assert.AreEqual(one.Jd, e.Jd, e.Kind + " " + e.PlanetId);
                Assert.AreEqual(one.Reason, e.Reason);
            }
            var planets = list.Where(e => e.Kind == WaitKind.PlanetRise).ToList();
            CollectionAssert.AreEqual(WaitTargets.RisingPlanets(Start, street).Select(x => x.PlanetId).ToList(), planets.Select(e => e.PlanetId).ToList());

            var sw = System.Diagnostics.Stopwatch.StartNew();
            WaitTargets.List(Start, street, false);
            Assert.Less(sw.ElapsedMilliseconds, 1000, "fine on menu open");
        }

        /// <summary>
        /// The guide's Sun step on the street, every month (the 10th, from 08:00 and 21:00, and from where the HUD's
        /// Daytime lands: the Sun at 20 degrees, often behind the east roofs from spring to autumn): Wait until Daytime
        /// always has a time, and the Sun is above the roofs there.
        /// </summary>
        [Test]
        public void WaitDaytime_ReachesTheSunEveryMonth()
        {
            var street = Street();
            int behind = 0;
            var months = new System.Collections.Generic.SortedSet<int>();
            for (int month = 1; month <= 12; month++)
                foreach (int hour in new[] { 8, 21 })
                {
                    double from = street.LocalToJdUt(new DateTime(2027, month, 10, hour, 0, 0));
                    // where the HUD's Daytime lands: the Sun crossing 20 degrees (5-minute steps)
                    double day20 = from;
                    bool was = SunAlt(from, street) > 20.0;
                    for (double t = 5.0 / 1440.0; t <= 2.0; t += 5.0 / 1440.0)
                    {
                        bool now = SunAlt(from + t, street) > 20.0;
                        if (now && !was) { day20 = from + t; break; }
                        was = now;
                    }
                    Assert.Greater(day20, from, month + "/" + hour);
                    if (!Up(day20, street, 0)) { behind++; months.Add(month); }
                    foreach (double start in new[] { from, day20 })
                    {
                        var jd = WaitTargets.Next(WaitKind.Daytime, start, street, false);
                        Assert.IsTrue(jd.HasValue, "month " + month + " from " + street.JdUtToLocal(start));
                        Assert.IsTrue(Up(jd.Value, street, 0), "the Sun above the roofs, month " + month);
                        if (!Up(start, street, 0)) Assert.Less(jd.Value - start, 1.0, "within a day, month " + month);
                    }
                }
            TestContext.Out.WriteLine("Daytime (20 degrees) behind the roofs in months: " + string.Join(",", months));
            Assert.Greater(behind, 0, "the Sun at 20 degrees is behind the roofs in some months (the reason for the fix)");
        }

        [Test]
        public void GuideTargetsComeWithinTwoDaysAtTheStart()
        {
            var street = Street();
            var day = WaitTargets.Next(WaitKind.Daytime, Start, street, false);
            Assert.IsTrue(day.HasValue, "the Sun clears the roofs next morning: the guide's Sun step can be reached");
            Assert.AreEqual(9.7, (street.JdUtToLocal(day.Value) - street.JdUtToLocal(Start).Date.AddDays(1)).TotalHours, 0.5);
            Assert.IsTrue(WaitTargets.Next(WaitKind.Moonset, Start, street, false).HasValue);
            Assert.IsTrue(WaitTargets.Next(WaitKind.Dawn, Start, street, false).HasValue);
            var rising = WaitTargets.RisingPlanets(Start, street);
            Assert.GreaterOrEqual(rising.Count, 3);
            CollectionAssert.IsOrdered(rising.Select(x => x.Jd).ToList());
        }

        [Test]
        public void PlanetRiseUsesMask()
        {
            var street = Street();
            double from = Start; // 21:00: Jupiter still below the horizon in the northeast
            var open = WaitTargets.Next(WaitKind.PlanetRise, from, Open, false, "planet:jupiter");
            var st = WaitTargets.Next(WaitKind.PlanetRise, from, street, false, "planet:jupiter");
            Assert.IsTrue(open.HasValue && st.HasValue);
            var hOpen = Body(open.Value, Open, 5);
            Assert.AreEqual(0.0, hOpen.AltDeg, 0.05, "open horizon: rises at altitude 0");
            Assert.Greater(st.Value, open.Value + 1.0 / 24.0, "the roofs hide it for hours more");
            var h = Body(st.Value, street, 5);
            Assert.AreEqual(street.MaskAltAt(h.AzDeg), h.AltDeg, 0.05, "rises over the roofline");

            var moonOpen = WaitTargets.Next(WaitKind.Moonrise, Start + 0.25, Open, false);
            var moonStreet = WaitTargets.Next(WaitKind.Moonrise, Start + 0.25, street, false);
            Assert.Greater(moonStreet.Value, moonOpen.Value, "the Moon too");
        }

        [Test]
        public void NoRiseIn48h()
        {
            var walled = new Location { Id = "well", LatDeg = 41, LonDegEast = 29, UtcOffsetHours = 3, HorizonMaskDeg = Enumerable.Repeat(89.5, 36).ToArray() };
            foreach (var id in WaitTargets.PlanetIds)
                Assert.AreEqual((null as double?, WaitTargets.NotSoonText), WaitTargets.Find(WaitKind.PlanetRise, Start, walled, false, id));
            Assert.AreEqual((null as double?, "Not in the next 2 days."), WaitTargets.Find(WaitKind.Moonrise, Start, walled, false));
            Assert.IsNull(WaitTargets.Next(WaitKind.Daytime, Start, walled, false));
            Assert.AreEqual(0, WaitTargets.RisingPlanets(Start, walled).Count);

            // far south in June: a planet low in the north... any planet that never clears 48 h is simply not listed
            var south = new Location { Id = "south", LatDeg = -80, LonDegEast = 0, UtcOffsetHours = 0 };
            double june = AstroTime.JulianDay(2026, 6, 21.0);
            Assert.AreEqual((null as double?, WaitTargets.NotSoonText), WaitTargets.Find(WaitKind.Daytime, june, south, false), "polar night");
        }

        [Test]
        public void DarkFarNorthInSummer_IsTheDarkestOfTheNight()
        {
            var north = new Location { Id = "north", LatDeg = 60, LonDegEast = 25, UtcOffsetHours = 2 };
            double from = AstroTime.JulianDay(2026, 6, 21.5); // 14:00 local
            var jd = WaitTargets.Next(WaitKind.Dark, from, north, false);
            Assert.IsTrue(jd.HasValue);
            Assert.Less(jd.Value - from, 1.0);
            double alt = SunAlt(jd.Value, north);
            Assert.Less(alt, -5);
            Assert.Greater(alt, -18, "never astronomically dark there");
            Assert.Greater(SunAlt(jd.Value - 0.02, north), alt);
            Assert.Greater(SunAlt(jd.Value + 0.02, north), alt, "the lowest point");

            // polar day: no night at all
            var pole = new Location { Id = "pole", LatDeg = 80, LonDegEast = 0, UtcOffsetHours = 0 };
            Assert.AreEqual((null as double?, WaitTargets.NotSoonText), WaitTargets.Find(WaitKind.Dark, from, pole, false));
        }

        [Test]
        public void NextEvent_NeedsTheAlmanac_ArrivesBeforeItCanBeLogged()
        {
            double jan = AstroTime.JulianDay(2026, 1, 1.0);
            Assert.AreEqual((null as double?, "Needs the Almanac."), WaitTargets.Find(WaitKind.NextEvent, jan, Open, false));

            var first = Almanac.Upcoming(jan, Open, 365)[0]; // the partial lunar eclipse of 28 Aug 2026
            var jd = WaitTargets.Next(WaitKind.NextEvent, jan, Open, true);
            Assert.AreEqual(first.LogJdUt - 30.0 / 1440.0, jd.Value, 1e-9, "the Almanac's Go: 30 min before it can be logged");

            // under way (its Go moment passed): the next one instead, never back
            double during = first.LogJdUt + 10.0 / 1440.0;
            var next = WaitTargets.Next(WaitKind.NextEvent, during, Open, true);
            Assert.IsTrue(next.HasValue);
            Assert.Greater(next.Value, during + 30);

            var none = new Location { Id = "x", LatDeg = 41, LonDegEast = 29, UtcOffsetHours = 3, HorizonMaskDeg = Enumerable.Repeat(89.5, 36).ToArray() };
            Assert.AreEqual((null as double?, "Nothing coming up."), WaitTargets.Find(WaitKind.NextEvent, jan, none, true));
        }

        [Test]
        public void NextEventSkipsNewKinds()
        {
            var dark = new Location { Id = "dark", Name = "Dark", LatDeg = 41.026, LonDegEast = 28.974, UtcOffsetHours = 3, BaseNelm = 6.0 };
            double jan = AstroTime.JulianDay(2026, 1, 1.0);
            var before = WaitTargets.Find(WaitKind.NextEvent, jan, dark, true);
            Assert.IsTrue(before.Jd.HasValue);
            var c = ContentDb.FromJson(File.ReadAllText(Path.Combine(TestPaths.DataDir, "content.json")));
            SkyEvents.RegisterAlmanac(NamedStar.FromContent(c, StarCatalog.LoadCsv(File.OpenText(Path.Combine(TestPaths.DataDir, "bsc5.csv")))));
            StationPasses.RegisterAlmanac();
            try
            {
                Assert.IsTrue(Almanac.Upcoming(jan, dark, 365).Any(e => e.Kind != AlmanacKind.Eclipse && e.Kind != AlmanacKind.Shower
                    && e.LogJdUt - WaitTargets.EventLeadDays > jan && e.LogJdUt < before.Jd.Value), "new rows come first");
                Assert.AreEqual(before, WaitTargets.Find(WaitKind.NextEvent, jan, dark, true));

                // the Wait until menu works it out on open: quick even with every source registered
                MeteorShowers.RegisterAlmanac();
                var street = Street();
                WaitTargets.Find(WaitKind.NextEvent, Start, street, true); // warm up
                var watch = System.Diagnostics.Stopwatch.StartNew();
                var r = WaitTargets.Find(WaitKind.NextEvent, Start, street, true);
                watch.Stop();
                Assert.IsTrue(r.Jd.HasValue);
                Assert.Less(watch.Elapsed.TotalSeconds, 0.1);
            }
            finally
            {
                Almanac.ExtraSources.Remove(SkyEvents.AlmanacSource);
                Almanac.ExtraSources.Remove(StationPasses.AlmanacSource);
                Almanac.ExtraSources.Remove(MeteorShowers.AlmanacSource);
            }
        }

        /// <summary>The guide's one-scan check equals asking each planet and the dawn one by one.</summary>
        [Test]
        public void AnyRisesBeforeDawn_SameAsOneByOne()
        {
            var loc = Street();
            int yes = 0, no = 0;
            for (int h = 0; h < 48; h += 3)
            {
                double jd = Start + h / 24.0;
                double dawn = WaitTargets.Next(WaitKind.Dawn, jd, loc, false) ?? double.MaxValue;
                foreach (var id in WaitTargets.PlanetIds)
                {
                    var one = new[] { id };
                    var rise = WaitTargets.Next(WaitKind.PlanetRise, jd, loc, false, id);
                    bool expect = rise.HasValue && rise.Value < dawn;
                    Assert.AreEqual(expect, WaitTargets.AnyRisesBeforeDawn(jd, loc, one), id + " at +" + h + " h");
                    if (expect) yes++; else no++;
                }
            }
            Assert.Greater(yes, 0);
            Assert.Greater(no, 0);
            Assert.IsFalse(WaitTargets.AnyRisesBeforeDawn(Start, loc, new string[0]));
        }
    }
}
