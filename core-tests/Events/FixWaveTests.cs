using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;

namespace StarDiscovery.Core.Tests
{
    /// <summary>
    /// Plan 3 final fix wave (Core): the drawn bite is the rule's at low Sun, the topocentric Moon at a low altitude and a
    /// high latitude, LunarLight once per instant, eclipse ids per mode, the Almanac lists only loggable eclipses, and
    /// real satellites are built off the main thread.
    /// </summary>
    public class FixWaveTests
    {
        private static double Jd(int y, int mo, int d, int h = 0, int mi = 0) => AstroTime.JulianDay(y, mo, d + (h + mi / 60.0) / 24.0);
        private static ContentDb Db() => ContentDb.FromJson(File.ReadAllText(Path.Combine(TestPaths.DataDir, "content.json")));

        private static Location Site(string id, double lat, double lon, double offset = 0) => new Location
        {
            Id = id, Name = id, LatDeg = lat, LonDegEast = lon, UtcOffsetHours = offset, BaseNelm = 6.0, SeeingArcsec = 2,
            HorizonMaskDeg = new double[36], StreetlightAzDeg = new double[0],
        };

        private static readonly Location Leon = Site("leon", 42.60, -5.57);
        private static readonly Location Accra = Site("acc", 5.56, -0.20);
        // Palma: on the 2026-08-12 path near its sunset end (totality with the Sun ~2 degrees up).
        private static readonly Location Palma = Site("palma", 39.57, 2.65);

        // ---------------- the bite as drawn is the rule ----------------

        /// <summary>The drawn discs (SkyModel's Sun and Moon: refracted centres, true radii), radians.</summary>
        private static (double sep, double sunR, double moonR, double sunAlt) Drawn(double jd, Location loc)
        {
            var b = SkyModel.SolarSystem(jd, loc);
            var a = Coords.ToVector(b[0].Horizontal);
            var m = Coords.ToVector(b[1].Horizontal);
            double cx = a.Y * m.Z - a.Z * m.Y, cy = a.Z * m.X - a.X * m.Z, cz = a.X * m.Y - a.Y * m.X;
            double sep = Math.Atan2(Math.Sqrt(cx * cx + cy * cy + cz * cz), a.Dot(m));
            const double r = Math.PI / 180.0 / 7200.0;
            return (sep, b[0].AngularDiameterArcsec * r, b[1].AngularDiameterArcsec * r, b[0].Horizontal.AltDeg);
        }

        /// <summary>
        /// Around second and third contact at 0.5 s steps, with the Sun low: the rule (SolarObscuration 1: unfiltered
        /// viewing allowed) holds exactly while the drawn Moon covers the drawn Sun, so no hairline of unfiltered Sun is
        /// ever drawn while the rule still says totality, and the share drawn is the share computed.
        /// </summary>
        [TestCase("leon")]
        [TestCase("palma")]
        public void LowSun_RuleTotalityIsTheDrawnTotality(string where)
        {
            var loc = where == "leon" ? Leon : Palma;
            var e = Eclipses.SolarBetween(Jd(2026, 8, 12), Jd(2026, 8, 13), loc)[0];
            Assert.AreEqual(EclipseKind.SolarTotal, e.Kind, where);
            int total = 0, steps = 0;
            double maxDiff = 0, lowAlt = 90;
            for (double t = e.MaxJdUt - 150.0 / 86400.0; t <= e.MaxJdUt + 150.0 / 86400.0; t += 0.5 / 86400.0, steps++)
            {
                var d = Drawn(t, loc);
                bool drawnTotal = d.moonR >= d.sunR && d.sep + d.sunR <= d.moonR;
                double rule = Eclipses.SolarObscuration(t, loc);
                Assert.AreEqual(drawnTotal, rule >= 1.0, $"{where} at {(t - e.MaxJdUt) * 86400:0.0} s: drawn total {drawnTotal}, rule {rule:R}");
                if (drawnTotal) total++;
                maxDiff = Math.Max(maxDiff, Math.Abs(Eclipses.Overlap(d.sunR, d.moonR, d.sep) - rule));
                lowAlt = Math.Min(lowAlt, d.sunAlt);
            }
            TestContext.Out.WriteLine($"{where}: totality {total * 0.5:0.0} s of the {steps * 0.5:0} s scanned, Sun at {lowAlt:0.0} deg, max share difference {maxDiff:E1}");
            Assert.Greater(total, 20, "totality was in the window");
            Assert.Less(total, steps, "and ended in it");
            Assert.Less(maxDiff, 1e-9);
            Assert.Less(lowAlt, 15.0, "a low Sun");
        }

        /// <summary>
        /// Accra, 2027-02-06: annular until sunset. The share drawn is the rule's at every minute (the Sun down to the
        /// horizon), and the rule never says totality (a ring of the Sun always shows).
        /// </summary>
        [Test]
        public void Accra_AnnularAtSunset_DrawnShareIsTheRule_NeverTotal()
        {
            var e = Eclipses.SolarBetween(Jd(2027, 2, 6), Jd(2027, 2, 7), Accra)[0];
            Assert.AreEqual(EclipseKind.SolarAnnular, e.Kind);
            double maxShare = 0;
            for (double t = e.StartJdUt; t <= e.EndJdUt; t += 10.0 / 86400.0)
            {
                var d = Drawn(t, Accra);
                double rule = Eclipses.SolarObscuration(t, Accra);
                Assert.AreEqual(Eclipses.Overlap(d.sunR, d.moonR, d.sep), rule, 1e-9);
                Assert.Less(rule, 1.0);
                Assert.IsFalse(Eclipses.SolarDiscsAt(t, Accra).Total);
                maxShare = Math.Max(maxShare, rule);
            }
            TestContext.Out.WriteLine($"Accra: deepest share {maxShare:0.0000}");
            Assert.Greater(maxShare, 0.8); // cut at sunset before the deepest moment
        }

        [Test]
        public void Overlap_IsOneOnlyWhenTheWholeSunIsCovered()
        {
            const double a = 0.0046;
            Assert.AreEqual(1.0, Eclipses.Overlap(a, a * 1.01, a * 0.0099), 0.0, "inside");
            Assert.Less(Eclipses.Overlap(a, a * 1.01, a * 0.0100000001), 1.0, "a hairline out");
            Assert.AreEqual((0.999 * 0.999), Eclipses.Overlap(a, a * 0.999, 0.0), 1e-12, "annular, centred: a ring");
            Assert.AreEqual(0.0, Eclipses.Overlap(a, a, 2 * a), 0.0);
        }

        // ---------------- the topocentric Moon ----------------

        /// <summary>
        /// The Moon low in the sky and far north: the full-vector topocentric Moon (SkyModel) stays within 1' of the
        /// altitude-only parallax approximation it replaced, so nothing drifts where the parallax is largest (near the
        /// horizon, ~57') or where the ellipsoid and sphere differ most in direction.
        /// </summary>
        [TestCase(41.0082, 28.9784, 3.0)]
        [TestCase(41.0082, 28.9784, 8.0)]
        [TestCase(69.65, 18.96, 3.0)]
        [TestCase(69.65, 18.96, 15.0)]
        [TestCase(-77.85, 166.67, 5.0)]
        public void TopocentricMoon_LowAndFarNorth_WithinAnArcminute(double lat, double lon, double targetAlt)
        {
            var loc = Site("x", lat, lon);
            // the first time in 2026-12 the Moon crosses targetAlt (rising)
            double jd = Jd(2026, 12, 1), step = 5.0 / 1440.0, found = double.NaN;
            double prev = SkyModel.SolarSystem(jd, loc)[1].Horizontal.AltDeg;
            for (double t = jd + step; t < jd + 60; t += step)
            {
                double alt = SkyModel.SolarSystem(t, loc)[1].Horizontal.AltDeg;
                if (prev < targetAlt && alt >= targetAlt) { found = t; break; }
                prev = alt;
            }
            Assert.IsFalse(double.IsNaN(found), "the Moon reaches that altitude");
            double worst = 0;
            for (int k = 0; k < 12; k++) // an hour, every 5 minutes: no drift
            {
                double t = found + k * step;
                var moon = SkyModel.SolarSystem(t, loc)[1];
                var date = Precession.J2000ToDate(moon.Position, AstroTime.TT(t));
                var h = Coords.ToHorizontal(date, t, lat, lon);
                double alt = h.AltDeg - MoonEphemeris.ParallaxAltCorrectionDeg(h.AltDeg, MoonEphemeris.Geocentric(AstroTime.TT(t)).Distance);
                alt += Coords.RefractionDeg(alt);
                double sep = Coords.SeparationDeg(new Horizontal(alt, h.AzDeg), moon.Horizontal);
                worst = Math.Max(worst, sep);
            }
            TestContext.Out.WriteLine($"lat {lat} alt {targetAlt}: worst {worst * 3600:0.0}\"");
            Assert.Less(worst, 1.0 / 60.0);
        }

        // ---------------- LunarLight once per instant ----------------

        [Test]
        public void LunarLight_WorkedOutOncePerSnapshot()
        {
            var cat = StarCatalog.LoadCsv(File.OpenText(Path.Combine(TestPaths.DataDir, "bsc5.csv")));
            var model = new SkyModel(cat);
            double max = Eclipses.LunarBetween(Jd(2026, 3, 3), Jd(2026, 3, 4))[0].MaxJdUt;
            var loc = Site("la", 34.05, -118.24);
            int before = Eclipses.LunarLightComputations;
            var s = model.At(max + 1e-7, loc);
            SkyModel.SolarSystem(max + 1e-7, loc); // a renderer at the same instant
            double again = Eclipses.LunarLight(max + 1e-7);
            Assert.AreEqual(1, Eclipses.LunarLightComputations - before, "once for the snapshot, its renderers and the rule");
            Assert.AreEqual(s.MoonLight, again, 0.0);
            Assert.Less(again, 1e-3);
        }

        // ---------------- eclipse ids per mode ----------------

        [Test]
        public void Eclipse_SeenInLiveSkyFirst_PaysOnTheCareerSighting()
        {
            var c = Db();
            var p = NewGame.Create(c);
            int money = p.Money;
            var e = Eclipses.LunarBetween(Jd(2026, 3, 3), Jd(2026, 3, 4))[0];
            var live = EclipseSighting.Record(p, c, e, e.MaxJdUt, LiveSky.LocationId, true);
            Assert.IsTrue(live.NewWord);
            Assert.AreEqual(0, live.MoneyDelta);
            Assert.AreEqual("eclipse:lunar:2026-03-03:live", live.Entry.Id);
            Assert.IsNull(EclipseSighting.Record(p, c, e, e.MaxJdUt + 0.01, LiveSky.LocationId, true), "again in Live sky: nothing");
            // the same eclipse in the career: its own line, and the reward Live sky kept
            var career = EclipseSighting.Record(p, c, e, e.MaxJdUt, "alqueva", false);
            Assert.IsNotNull(career);
            Assert.IsFalse(career.NewWord);
            Assert.AreEqual("eclipse:lunar:2026-03-03", career.Entry.Id);
            Assert.AreEqual(150, career.MoneyDelta);
            Assert.AreEqual(money + 150, p.Money);
            Assert.IsNull(EclipseSighting.Record(p, c, e, e.MaxJdUt + 0.02, "alqueva", false), "again in the career: nothing");
            Assert.AreEqual(money + 150, p.Money);
            Assert.AreEqual(2, p.Logbook.Events.Count);
        }

        // ---------------- the Almanac lists what can be logged ----------------

        /// <summary>A place on the equator with the Moon overhead at jd.</summary>
        private static Location UnderTheMoon(double jd)
        {
            var eq = MoonEphemeris.Position(AstroTime.TT(jd));
            double lon = Coords.Norm360(eq.RaDeg - AstroTime.LstDeg(jd, 0.0) + 180.0) - 180.0;
            return Site("sub", Math.Round(eq.DecDeg), Math.Round(lon));
        }

        [Test]
        public void Almanac_SkipsEclipsesTooFaintToLog_GoAimsAtTheLoggablePart()
        {
            var lunar = Eclipses.LunarBetween(Jd(2027, 1, 1), Jd(2028, 1, 1));
            var faint = lunar.Where(x => Eclipses.LunarLight(x.MaxJdUt) > EclipseSighting.SeenMoonLight).ToList();
            var deep = lunar.Where(x => x.Kind == EclipseKind.LunarPenumbral && Eclipses.LunarLight(x.MaxJdUt) <= EclipseSighting.SeenMoonLight).ToList();
            Assert.IsNotEmpty(faint, "2027 has a penumbral eclipse that never dims the Moon to 0.9");
            Assert.IsNotEmpty(deep, "and one that does");

            // the faint one: the Moon overhead throughout, still not listed
            var f = faint[0];
            var at = UnderTheMoon(f.MaxJdUt);
            Assert.IsNotNull(Almanac.VisiblePart(f.StartJdUt, f.EndJdUt, 1, at), "it is in that sky");
            var list = Almanac.Upcoming(f.StartJdUt - 1, at, 3);
            Assert.IsFalse(list.Any(x => x.Title.Contains("lunar")), string.Join("; ", list.Select(x => x.Title)));

            // the deep one: listed from P1, Go aims at the first moment the Moon is dim enough
            var d = deep[0];
            var at2 = UnderTheMoon(d.MaxJdUt);
            var entry = Almanac.Upcoming(d.StartJdUt - 1, at2, 3).Single(x => x.Title.Contains("lunar"));
            Assert.AreEqual(d.StartJdUt, entry.JdUt, 1e-9, "the line still starts at the first contact");
            Assert.Greater(entry.LogJdUt, entry.JdUt + 10.0 / 1440.0);
            Assert.Less(entry.LogJdUt, d.MaxJdUt);
            Assert.LessOrEqual(Eclipses.LunarLight(entry.LogJdUt), EclipseSighting.SeenMoonLight);
            Assert.Greater(Eclipses.LunarLight(entry.LogJdUt - 10.0 / 86400.0), EclipseSighting.SeenMoonLight);
            var moon = SkyModel.SolarSystem(entry.LogJdUt, at2)[1];
            Assert.IsTrue(EclipseSighting.Showing(moon, entry.LogJdUt, at2).HasValue, "loggable there and then");

            // eclipses dim from their first moment on: LogJdUt is the start
            var total = Eclipses.LunarBetween(Jd(2026, 3, 3), Jd(2026, 3, 4))[0];
            var e3 = Almanac.Upcoming(total.StartJdUt - 1, UnderTheMoon(total.MaxJdUt), 3).Single(x => x.Title.Contains("lunar"));
            Assert.AreEqual(e3.JdUt, e3.LogJdUt, 0.0);
        }

        // ---------------- real satellites built off the main thread ----------------

        private const string IssText =
            "ISS (ZARYA)\n" +
            "1 25544U 98067A   08264.51782528 -.00002182  00000-0 -11606-4 0  2927\n" +
            "2 25544  51.6416 247.4627 0006703 130.5360 325.0288 15.72125391563537\n";

        private sealed class LaterFetcher : ITleFetcher
        {
            public readonly List<Action> Pending = new List<Action>();
            public Func<string, string> Answer = _ => IssText;
            public void Fetch(string url, Action<string> done) => Pending.Add(() => done(Answer(url)));
        }

        [Test]
        public void Feed_InBackground_NeverWaits_PrimesTheFirstSweep()
        {
            string dir = Path.Combine(Path.GetTempPath(), "sd_fix_tle_" + Guid.NewGuid().ToString("N"));
            try
            {
                var net = new LaterFetcher();
                var feed = new SatelliteFeed(dir, net) { Background = true };
                var now = new DateTime(2008, 9, 20, 18, 0, 0, DateTimeKind.Utc);
                double jd = AstroTime.JulianDay(now);
                var loc = Site("ist", 41.0, 29.0);

                // the downloads arrive: checked, parsed and written on a worker; still in flight till taken over
                feed.Tick(true, now);
                Assert.AreEqual(3, net.Pending.Count);
                foreach (var a in net.Pending) a();
                Assert.AreEqual(3, feed.Accepting, "on workers");
                feed.Tick(true, now); // in flight: no second fetch
                Assert.AreEqual(3, feed.FetchCount);
                Assert.IsTrue(feed.WaitForBackground(10000));
                Assert.AreEqual(0, feed.Accepting);
                Assert.IsTrue(feed.IsFresh("stations", now));

                // the build: Current never waits; the last source (none yet) until it is ready
                var first = feed.Current(now, jd, loc);
                Assert.AreSame(RealSatelliteSource.Empty, first);
                Assert.IsTrue(feed.Building);
                Assert.IsTrue(feed.WaitForBackground(10000));
                var src = feed.Current(now, jd, loc);
                Assert.AreEqual(1, src.Count);
                Assert.AreEqual(1, src.FullSweeps, "primed on the worker");
                var pts = new List<SatellitePoint>();
                src.Fill(jd + 1.0 / 86400.0, loc, 6.0, pts);
                Assert.AreEqual(1, src.FullSweeps, "the first frame does not sweep everything");
                Assert.AreSame(src, feed.Current(now.AddMinutes(1), jd, loc), "unchanged data: the same source");

                // a damaged cache: no build, no source, fetched again
                File.WriteAllText(Path.Combine(dir, "stations.tle"), "junk");
                var feed2 = new SatelliteFeed(dir, net) { Background = true };
                File.WriteAllText(Path.Combine(dir, "visual.tle"), "junk");
                File.WriteAllText(Path.Combine(dir, "starlink.tle"), "junk");
                Assert.AreSame(RealSatelliteSource.Empty, feed2.Current(now, jd, loc));
                Assert.IsTrue(feed2.WaitForBackground(10000));
                Assert.AreSame(RealSatelliteSource.Empty, feed2.Current(now, jd, loc));
                Assert.IsFalse(feed2.Building, "known damaged: not built again");
                Assert.IsFalse(feed2.IsFresh("stations", now));
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }
    }
}
