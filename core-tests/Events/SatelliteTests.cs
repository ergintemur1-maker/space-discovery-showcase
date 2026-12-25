using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;

namespace StarDiscovery.Core.Tests
{
    /// <summary>
    /// Plan 3 Task 5: simulated satellites in game time. Circular orbits, Earth's shadow, brightness by range and
    /// phase, launch trains, and the word "Satellite".
    /// </summary>
    public class SatelliteTests
    {
        private static double Jd(int y, int mo, int d, int h = 0, int mi = 0) => AstroTime.JulianDay(y, mo, d + (h + mi / 60.0) / 24.0);

        private static ContentDb Db() => ContentDb.FromJson(File.ReadAllText(Path.Combine(TestPaths.DataDir, "content.json")));

        private static Location Alq => Db().Location("alqueva");

        /// <summary>One pass of a satellite above the horizon (geometric), sampled every step seconds.</summary>
        private sealed class Pass
        {
            public double Rise, Set, MaxAlt, MaxJd;
            public double Above10From = double.NaN, Above10To = double.NaN;
            public List<(double jd, SatellitePoint p, double sunAlt)> Samples = new List<(double, SatellitePoint, double)>();
        }

        private static List<Pass> Passes(SimSatellite s, Location loc, double jd0, double days, double stepSec)
        {
            var list = new List<Pass>();
            Pass cur = null;
            double step = stepSec / 86400.0;
            for (double jd = jd0; jd < jd0 + days; jd += step)
            {
                var f = SatelliteSim.Frame(jd, loc);
                SatellitePoint p = default;
                bool up = SatelliteSim.Position(s, jd, out var r, out double std) && SatelliteSim.Observe(r, std, f, loc, out p);
                if (up)
                {
                    if (cur == null) { cur = new Pass { Rise = jd }; }
                    cur.Samples.Add((jd, p, f.SunAltDeg));
                    if (p.Pos.AltDeg > cur.MaxAlt) { cur.MaxAlt = p.Pos.AltDeg; cur.MaxJd = jd; }
                    if (p.Pos.AltDeg >= 10.0) { if (double.IsNaN(cur.Above10From)) cur.Above10From = jd; cur.Above10To = jd; }
                }
                else if (cur != null) { cur.Set = jd; list.Add(cur); cur = null; }
            }
            return list;
        }

        [Test]
        public void PopulationIsTheBriefsAndFixed()
        {
            var all = SatelliteSim.Fixed;
            Assert.AreEqual(201, all.Count);
            var st = SatelliteSim.Station;
            Assert.AreEqual(SatelliteKind.Station, st.Kind);
            Assert.AreEqual((51.6, 420.0), (st.InclinationDeg, st.AltitudeKm));
            Assert.AreEqual(-1.8, st.StdMag, "the real station's standard magnitude");
            var med = all.Where(s => s.Kind == SatelliteKind.Medium).ToList();
            Assert.AreEqual(40, med.Count);
            Assert.IsTrue(med.All(s => s.InclinationDeg >= 53 && s.InclinationDeg <= 98 && s.AltitudeKm >= 500 && s.AltitudeKm <= 900 && s.StdMag >= 2 && s.StdMag <= 4));
            var faint = all.Where(s => s.Kind == SatelliteKind.Faint).ToList();
            Assert.AreEqual(160, faint.Count);
            Assert.IsTrue(faint.All(s => s.InclinationDeg >= 40 && s.InclinationDeg <= 100 && s.AltitudeKm >= 500 && s.AltitudeKm <= 1200 && s.StdMag >= 4.5 && s.StdMag <= 6));
            Assert.Greater(faint.Max(s => s.AltitudeKm) - faint.Min(s => s.AltitudeKm), 500, "spread over the range");
            Assert.AreEqual(all.Count, all.Select(s => s.LogId).Distinct().Count(), "one logbook line each");
            Assert.AreEqual(all.Count, all.Select(s => s.Name).Distinct().Count(), "made-up names, all different");

            // The same moment always shows the same satellites.
            var loc = Alq;
            double t = Jd(2026, 12, 20, 18, 0);
            var a = new List<SatellitePoint>();
            var b = new List<SatellitePoint>();
            SatelliteSim.Fill(t, loc, 9, a, false);
            SatelliteSim.Fill(t, loc, 9, b, false);
            Assert.Greater(a.Count, 0);
            CollectionAssert.AreEqual(a.Select(p => (p.LogId, p.Pos.AltDeg, p.Pos.AzDeg, p.Mag)), b.Select(p => (p.LogId, p.Pos.AltDeg, p.Pos.AzDeg, p.Mag)));
        }

        [Test]
        public void OrbitsAreCircularWithTheRightPeriod()
        {
            var st = SatelliteSim.Station;
            double t0 = Jd(2026, 12, 1);
            SatelliteSim.Position(st, t0, out var r0, out _);
            Assert.AreEqual(SatelliteSim.EarthRadiusKm + 420, r0.Length, 1e-6);
            // Period at 420 km: 92.8 min (2 pi sqrt(a^3 / mu)).
            double period = 2 * Math.PI * Math.Sqrt(Math.Pow(SatelliteSim.EarthRadiusKm + 420, 3) / SatelliteSim.MuKm3PerS2) / 60.0;
            Assert.AreEqual(92.9, period, 0.15);
            SatelliteSim.Position(st, t0 + period / 1440.0, out var r1, out _);
            Assert.Less((r1 - r0).Length, 60.0, "back near the start after one period (the node drifts a little)");
            // J2: the station's node drifts about 5 deg a day westward.
            double deg = SatelliteSim.NodeRate(SatelliteSim.EarthRadiusKm + 420, 51.6) * 86400 * 180 / Math.PI;
            Assert.AreEqual(-5.0, deg, 0.2);
        }

        /// <summary>
        /// A high station pass (max altitude 40 deg or more) from Alqueva: from 10 deg up to 10 deg down it takes 4-7 min,
        /// as the real station's best passes; overhead it moves about 1 deg a second. Seen in the evening it shines at
        /// about -2.5 to -4.3 at the top, as the real station (std mag -1.8).
        /// </summary>
        [Test]
        public void StationPassLooksLikeTheRealThing()
        {
            var loc = Alq;
            var passes = Passes(SatelliteSim.Station, loc, Jd(2026, 12, 1), 60, 5);
            var high = passes.Where(p => p.MaxAlt >= 40).ToList();
            Assert.Greater(high.Count, 10, "high passes in two months");
            foreach (var p in high)
            {
                double min10 = (p.Above10To - p.Above10From) * 1440.0;
                double horizon = (p.Set - p.Rise) * 1440.0;
                Assert.That(min10, Is.InRange(4.0, 7.0), "10 deg up to 10 deg down");
                Assert.That(horizon, Is.InRange(8.0, 11.5), "horizon to horizon");
            }
            TestContext.Out.WriteLine($"{passes.Count} passes, {high.Count} high; above 10 deg: " +
                string.Join(", ", high.Take(8).Select(p => ((p.Above10To - p.Above10From) * 1440).ToString("0.0"))) + " min");

            // Angular speed near the top of the highest pass.
            var top = high.OrderByDescending(p => p.MaxAlt).First();
            int k = top.Samples.FindIndex(s => s.jd == top.MaxJd);
            double degPerSec = Coords.SeparationDeg(top.Samples[k - 1].p.Pos, top.Samples[k + 1].p.Pos) / 10.0;
            TestContext.Out.WriteLine($"highest pass {top.MaxAlt:0} deg: {degPerSec:0.00} deg/s at the top");
            Assert.That(degPerSec, Is.InRange(0.5, 1.3));

            // Seen passes: evening or morning, sunlit at their top.
            var seen = passes.Where(p => p.MaxAlt >= 40)
                .Select(p => p.Samples.Where(s => s.sunAlt < SatelliteSim.SunDownDeg && s.p.Lit >= 1.0 && s.p.Pos.AltDeg >= p.MaxAlt - 5).ToList())
                .Where(s => s.Count > 0).ToList();
            Assert.Greater(seen.Count, 2, "some high passes are seen in twilight");
            var peaks = seen.Select(s => s.Min(x => x.p.Mag)).ToList();
            TestContext.Out.WriteLine("seen high passes, brightest mag: " + string.Join(", ", peaks.Select(m => m.ToString("0.0"))));
            double median = peaks.OrderBy(m => m).ElementAt(peaks.Count / 2);
            Assert.That(median, Is.InRange(-4.2, -2.8), "a bright station");
            Assert.IsTrue(peaks.All(m => m < -1.8 && m > -4.5), "never faint high up, never brighter than the real one's best");
        }

        [Test]
        public void BrightnessByRangeAndPhase()
        {
            // Same face, twice the range: 1.5 mag fainter; half lit vs full: 2.5 log10(pi) = 1.24 mag.
            Assert.AreEqual(1.0, SatelliteSim.PhaseFactor(Math.PI / 2), 1e-12);
            Assert.AreEqual(Math.PI, SatelliteSim.PhaseFactor(0), 1e-12);
            Assert.AreEqual(0.0, SatelliteSim.PhaseFactor(Math.PI), 1e-12);
            var loc = new Location { Id = "x", LatDeg = 0, LonDegEast = 0, ExtinctionV = 0 };
            double jd = Jd(2026, 3, 20, 18, 0);
            var f = SatelliteSim.Frame(jd, loc);
            // Straight up at 1000 and 2000 km, the Sun sideways (setting): phase 90 deg.
            SatelliteSim.Observe(f.Up * (SatelliteSim.EarthRadiusKm + 1000), 0.0, f, loc, out var near);
            SatelliteSim.Observe(f.Up * (SatelliteSim.EarthRadiusKm + 2000), 0.0, f, loc, out var far);
            Assert.AreEqual(90, near.PhaseDeg, 3);
            Assert.AreEqual(0.0, near.Mag, 0.1, "std mag at 1000 km, half lit");
            Assert.AreEqual(5 * Math.Log10(2), far.Mag - near.Mag, 0.02);
        }

        /// <summary>
        /// The faint population: a dark site sees several satellites at once in the evening twilight; the city street,
        /// under its bright sky, few (the limit does it).
        /// </summary>
        [Test]
        public void DarkSiteSeesSeveralCitySeesFew()
        {
            var db = Db();
            double Average(Location loc, out int distinct, out int most)
            {
                var pts = new List<SatellitePoint>();
                var ids = new HashSet<object>();
                long sum = 0; int n = 0;
                most = 0;
                for (int d = 0; d < 7; d++)
                {
                    double dusk = loc.LocalToJdUt(new DateTime(2026, 12, 1 + d, 17, 0, 0));
                    double nelm = 0, at = -1;
                    for (double t = dusk; t < dusk + 3.0 / 24; t += 30.0 / 86400)
                    {
                        double sun = SatelliteSim.Frame(t, loc).SunAltDeg;
                        if (sun >= SatelliteSim.SunDownDeg || sun < -18.0) continue; // twilight only
                        if (t - at > 300.0 / 86400) { nelm = MeteorShowers.NelmAt(t, loc); at = t; }
                        SatelliteSim.Fill(t, loc, nelm, pts);
                        sum += pts.Count; n++;
                        most = Math.Max(most, pts.Count);
                        foreach (var p in pts) ids.Add(p.Source);
                    }
                }
                distinct = ids.Count;
                return (double)sum / n;
            }
            double dark = Average(db.Location("alqueva"), out int darkDistinct, out int darkMost);
            double city = Average(db.Location("istanbul_street"), out int cityDistinct, out int cityMost);
            TestContext.Out.WriteLine($"twilight (Sun -6 to -18), Dec 1-7: Alqueva {dark:0.0} at once (up to {darkMost}, {darkDistinct} different), " +
                $"street {city:0.0} (up to {cityMost}, {cityDistinct} different)");
            Assert.Greater(dark, 1.2, "usually one or more at once under a dark sky");
            Assert.GreaterOrEqual(darkMost, 4, "at times several at once");
            Assert.Greater(darkDistinct, 5 * 7, "several each evening");
            Assert.Less(city, dark / 3, "few in the city");
            Assert.Greater(darkDistinct, 3 * cityDistinct);
        }

        /// <summary>
        /// Only sunlit satellites show: in the evening twilight some are seen and every one shown is outside Earth's
        /// shadow cylinder; at midnight in December nothing is shown, though satellites are still above the horizon (in
        /// the shadow). The shadow edge fades a satellite out mid-sky.
        /// </summary>
        [Test]
        public void OnlySunlitSatellitesShow()
        {
            var loc = Alq;
            var pts = new List<SatellitePoint>();
            var all = new List<SatellitePoint>();
            int shown = 0, shadowedAbove = 0;
            double dusk = loc.LocalToJdUt(new DateTime(2026, 12, 20, 18, 0, 0));
            for (double t = dusk; t < dusk + 2.0 / 24; t += 20.0 / 86400)
            {
                double nelm = MeteorShowers.NelmAt(t, loc);
                SatelliteSim.Fill(t, loc, nelm, pts);
                SatelliteSim.Fill(t, loc, nelm, all, false);
                var f = SatelliteSim.Frame(t, loc);
                foreach (var p in pts)
                {
                    shown++;
                    var s = (SimSatellite)p.Source;
                    SatelliteSim.Position(s, t, out var r, out _);
                    Assert.IsFalse(SatelliteSim.InShadowCylinder(r, f.Sun), p.Name + " shown in the shadow");
                    Assert.Less(f.SunAltDeg, -6);
                }
                shadowedAbove += all.Count(p => p.Lit == 0.0);
            }
            TestContext.Out.WriteLine($"evening: {shown} shown samples, {shadowedAbove} above the horizon but in shadow");
            Assert.Greater(shown, 20, "satellites in the evening twilight");
            Assert.Greater(shadowedAbove, 0, "some are up but dark");

            // Midnight, mid-December: the shadow covers low orbits overhead.
            double midnight = loc.LocalToJdUt(new DateTime(2026, 12, 21, 0, 30, 0));
            int up = 0, seen = 0;
            for (double t = midnight; t < midnight + 1.0 / 24; t += 20.0 / 86400)
            {
                SatelliteSim.Fill(t, loc, 9.0, all, false);
                SatelliteSim.Fill(t, loc, 9.0, pts);
                up += all.Count;
                seen += pts.Count;
            }
            Assert.Greater(up, 0);
            Assert.AreEqual(0, seen, "nothing sunlit at midnight in December");

            // The soft edge: lit 1 outside, 0 inside, between at the cylinder's edge.
            var sun = new Vec3d(1, 0, 0);
            Assert.AreEqual(1.0, SatelliteSim.LitFraction(new Vec3d(-7000, 6500, 0), sun));
            Assert.AreEqual(0.0, SatelliteSim.LitFraction(new Vec3d(-7000, 6000, 0), sun));
            Assert.AreEqual(0.5, SatelliteSim.LitFraction(new Vec3d(-7000, SatelliteSim.EarthRadiusKm + SatelliteSim.ShadowFadeKm / 2, 0), sun), 1e-9);
            Assert.AreEqual(1.0, SatelliteSim.LitFraction(new Vec3d(100, 0, 0), sun), "day side");
        }

        /// <summary>A station pass that ends in the shadow: it fades out high in the sky, not at the horizon.</summary>
        [Test]
        public void StationFadesIntoTheShadowMidSky()
        {
            var loc = Alq;
            var passes = Passes(SatelliteSim.Station, loc, Jd(2026, 12, 1), 60, 2);
            int dimStart = -1, dark = -1;
            List<(double jd, SatellitePoint p, double sunAlt)> fade = null;
            foreach (var pass in passes)
            {
                var s = pass.Samples;
                int lit = s.FindIndex(x => x.sunAlt < -6 && x.p.Lit >= 1);
                if (lit < 0) continue;
                int dim = s.FindIndex(lit, x => x.p.Lit < 1);
                if (dim < 0) continue;
                int d = s.FindIndex(dim, x => x.p.Lit == 0);
                if (d < 0 || s[d].p.Pos.AltDeg <= 20) continue;
                fade = s; dimStart = dim; dark = d;
                break;
            }
            Assert.IsNotNull(fade, "an evening pass ending in Earth's shadow");
            double secs = (fade[dark].jd - fade[dimStart].jd) * 86400;
            TestContext.Out.WriteLine($"fades at alt {fade[dimStart].p.Pos.AltDeg:0} deg over {secs:0} s");
            Assert.Greater(fade[dark].p.Pos.AltDeg, 20, "mid-sky");
            Assert.That(secs, Is.InRange(2, 40), "a fade, not a blink");
        }

        /// <summary>
        /// Trains: a launch every ~14 days; 20 satellites in a line at 300 km rising to 550 km over 10 days, std mag 2
        /// to 5; the line stretches from a tight string of beads to tens of degrees.
        /// </summary>
        [Test]
        public void TrainSpreadsOverDays()
        {
            var launches = SatelliteSim.LaunchesBetween(Jd(2026, 1, 1), Jd(2027, 1, 1));
            Assert.That(launches.Count, Is.InRange(25, 28), "about every 14 days");
            var gaps = launches.Zip(launches.Skip(1), (a, b) => b.JdUt - a.JdUt).ToList();
            Assert.IsTrue(gaps.All(g => g >= 10 && g <= 18));

            var (k, launch) = launches[20];
            var beads = SatelliteSim.Train(k);
            Assert.AreEqual(20, beads.Length);
            Assert.AreEqual(1, beads.Select(b => b.LogId).Distinct().Count(), "one logbook line for the train");
            Assert.AreSame(beads, SatelliteSim.Train(k), "cached");

            double Length(double day)
            {
                double t = launch + day;
                SatelliteSim.Position(beads[0], t, out var a, out _);
                SatelliteSim.Position(beads[19], t, out var b, out _);
                return Math.Acos(Math.Min(1, a.Normalized().Dot(b.Normalized()))) * 180 / Math.PI;
            }
            double d1 = Length(1), d4 = Length(4), d9 = Length(9);
            TestContext.Out.WriteLine($"train length: day 1 {d1:0.0} deg, day 4 {d4:0.0}, day 9 {d9:0.0}");
            Assert.Less(d1, 8, "a tight line on day 1");
            Assert.Greater(d4, d1 * 2);
            Assert.Greater(d9, d4);
            Assert.Greater(d9, 18, "spread out by day 9");

            SatelliteSim.Position(beads[0], launch + 0.01, out var r0, out double m0);
            SatelliteSim.Position(beads[0], launch + 9.0, out _, out double m9);
            SatelliteSim.Position(beads[0], launch + 9.99, out var r10, out double m10);
            Assert.AreEqual(300, r0.Length - SatelliteSim.EarthRadiusKm, 1);
            Assert.AreEqual(550, r10.Length - SatelliteSim.EarthRadiusKm, 1);
            Assert.AreEqual(2.0, m0, 0.01);
            Assert.AreEqual(4.7, m9, 0.01, "2 -> 5 over 10 days");
            Assert.AreEqual(5.0, SatelliteSim.TrainStdMag(10), 1e-9);
            // The last half day: a fade, not a cut.
            Assert.AreEqual(0.0, SatelliteSim.TrainFadeMag(9.5), 1e-9);
            Assert.AreEqual(2.5 * Math.Log10(2), SatelliteSim.TrainFadeMag(9.75), 1e-9, "half the light at 9.75 days");
            double prev = -1;
            for (double d = 9.5; d <= 10.0; d += 0.05) { double f = SatelliteSim.TrainFadeMag(d); Assert.GreaterOrEqual(f, prev); prev = f; }
            Assert.Greater(m10, 9.0, "too faint to see just before it goes");
            Assert.AreEqual(425, SatelliteSim.TrainAltitudeKm(5), 1e-9);
            Assert.IsFalse(SatelliteSim.Position(beads[0], launch - 0.01, out _, out _), "not before launch");
            Assert.IsFalse(SatelliteSim.Position(beads[0], launch + 10.01, out _, out _), "gone after 10 days");

            var up = new List<int>();
            SatelliteSim.TrainsUp(launch + 3, up);
            CollectionAssert.Contains(up, k);
            SatelliteSim.TrainsUp(launch + 11, up);
            CollectionAssert.DoesNotContain(up, k);

            // Seen from the ground on day 1: beads in a line, each a degree or two behind the next.
            var loc = Alq;
            var pts = new List<SatellitePoint>();
            List<SatellitePoint> line = null;
            for (double t = launch + 0.5; t < launch + 2.5 && line == null; t += 20.0 / 86400)
            {
                SatelliteSim.Fill(t, loc, 9.0, pts, false);
                var tr = pts.Where(p => p.Kind == SatelliteKind.Train && p.Pos.AltDeg > 30).ToList();
                if (tr.Count >= 10) line = tr;
            }
            Assert.IsNotNull(line, "the day-1 train passes high over Alqueva");
            var seps = line.Zip(line.Skip(1), (a, b) => Coords.SeparationDeg(a.Pos, b.Pos)).ToList();
            TestContext.Out.WriteLine("day-1 bead gaps on the sky: " + string.Join(", ", seps.Select(s => s.ToString("0.0"))));
            Assert.IsTrue(seps.All(s => s > 0.05 && s < 4.0), "a string of beads");
        }

        [Test]
        public void NotVisibleInBroadDaylight()
        {
            var loc = Alq;
            var pts = new List<SatellitePoint>();
            var all = new List<SatellitePoint>();
            int upAndLit = 0;
            double day = loc.LocalToJdUt(new DateTime(2026, 6, 21, 0, 0, 0));
            for (double t = day; t < day + 1; t += 60.0 / 86400)
            {
                var f = SatelliteSim.Frame(t, loc);
                SatelliteSim.Fill(t, loc, 9.0, pts);
                SatelliteSim.Fill(t, loc, 9.0, all, false);
                if (f.SunAltDeg >= SatelliteSim.SunDownDeg)
                {
                    Assert.AreEqual(0, pts.Count, "Sun above -6 deg: none shown");
                    upAndLit += all.Count(p => p.Lit > 0);
                }
            }
            Assert.Greater(upAndLit, 100, "plenty are up and sunlit by day");
            // Civil twilight (Sun -3 deg): still none.
            var lit = new List<SatellitePoint>();
            double sunset = loc.LocalToJdUt(new DateTime(2026, 6, 21, 18, 0, 0));
            while (SatelliteSim.Frame(sunset, loc).SunAltDeg > -3) sunset += 60.0 / 86400;
            Assert.Greater(SatelliteSim.Frame(sunset, loc).SunAltDeg, -6);
            SatelliteSim.Fill(sunset, loc, 9.0, lit);
            Assert.AreEqual(0, lit.Count);
        }

        [Test]
        public void SatelliteWordTaughtOnce()
        {
            var c = Db();
            var p = new PlayerProgress { Money = 100 };
            var kind = c.Kind("Satellite");
            Assert.AreEqual(60, kind.FirstFindReward);
            Assert.AreEqual("A machine circling Earth.", kind.CardLine);
            Assert.IsNotNull(c.Data.Encyclopedia.SingleOrDefault(e => e.Id == kind.ArticleId));
            Assert.IsTrue(EventWords.IsEvent("Satellite"), "never a report answer");

            var st = new SatellitePoint { LogId = "satellite:station", Name = SatelliteSim.StationName, Kind = SatelliteKind.Station };
            double jd = Jd(2026, 12, 20, 18);
            var r = SatelliteSighting.Record(p, c, st, jd, "alqueva", false);
            Assert.IsTrue(r.NewWord);
            Assert.AreEqual(60, r.MoneyDelta);
            Assert.AreEqual(160, p.Money);
            Assert.AreEqual("Congrats! You saw a satellite", r.CardTitle);
            Assert.AreEqual("A machine circling Earth.", r.CardLine);
            Assert.AreEqual("satellite", r.ArticleId);
            Assert.AreEqual("Halden Station", r.Entry.Title);
            Assert.IsTrue(p.KnownWords.Contains("Satellite"));

            Assert.IsNull(SatelliteSighting.Record(p, c, st, jd + 1, "alqueva", false), "the same satellite again");
            var other = new SatellitePoint { LogId = "satellite:orvel-1", Name = "Orvel-1", Kind = SatelliteKind.Medium };
            var r2 = SatelliteSighting.Record(p, c, other, jd, "alqueva", false);
            Assert.IsFalse(r2.NewWord);
            Assert.AreEqual(0, r2.MoneyDelta);
            Assert.AreEqual(160, p.Money);
            Assert.AreEqual(2, p.Logbook.Events.Count);
            Assert.AreEqual(0, p.Logbook.Entries.Count, "never a logbook object");

            // Live sky: the word, no money.
            var q = new PlayerProgress { Money = 0 };
            var lr = SatelliteSighting.Record(q, c, st, jd, "home", true);
            Assert.IsTrue(lr.NewWord);
            Assert.AreEqual(0, q.Money);
        }
    }
}
