using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;

namespace StarDiscovery.Core.Tests
{
    public class StationPassesTests
    {
        // As WaitTargetsTests' Open, with a dark-sky limit (the original leaves BaseNelm at 0).
        private static readonly Location Open = new Location { Id = "open", Name = "Open", LatDeg = 41.026, LonDegEast = 28.974, UtcOffsetHours = 3, BaseNelm = 6.0 };
        private static readonly double Dec = AstroTime.JulianDay(new DateTime(2026, 12, 15, 0, 0, 0, DateTimeKind.Utc));
        private const double Sec = 1.0 / 86400.0;

        private static Location Street() =>
            ContentDb.FromJson(File.ReadAllText(Path.Combine(TestPaths.DataDir, "content.json"))).Location("istanbul_street");

        private const string IssName = "ISS (ZARYA)";
        private const string IssL1 = "1 25544U 98067A   08264.51782528 -.00002182  00000-0 -11606-4 0  2927";
        private const string IssL2 = "2 25544  51.6416 247.4627 0006703 130.5360 325.0288 15.72125391563537";
        private static readonly Location Uk = new Location { Id = "uk", Name = "UK", LatDeg = 52.0, LonDegEast = 0.0, UtcOffsetHours = 0, BaseNelm = 6.0 };

        private static RealSatellite Iss(int catalog = RealSatellites.IssCatalog)
        {
            Assert.That(TleParser.TryParse(IssName, IssL1, IssL2, out var t, out string err), err);
            t.CatalogNumber = catalog;
            var list = RealSatellites.Build(new[] { new KeyValuePair<string, List<Tle>>("stations", new List<Tle> { t }) });
            return list.Single();
        }

        [Test]
        public void HaldenPassesAgreeWithTheSky()
        {
            var passes = StationPasses.Halden(Dec, Dec + 30, Open);
            Assert.That(passes.Count, Is.GreaterThanOrEqualTo(1));
            var pts = new List<SatellitePoint>();
            foreach (var p in passes)
            {
                Assert.That(p.StartJdUt, Is.LessThan(p.PeakJdUt));
                Assert.That(p.PeakJdUt, Is.LessThan(p.EndJdUt));
                Assert.That(p.PeakAltDeg, Is.GreaterThan(StationPasses.MinAltDeg));
                Assert.That((p.EndJdUt - p.StartJdUt) * 1440.0, Is.LessThan(12.0));
                double nelm = MeteorShowers.NelmAt(p.PeakJdUt, Open);
                SatelliteSim.Fill(p.PeakJdUt, Open, nelm, pts);
                Assert.That(pts.Any(x => x.LogId == "satellite:station"), "seen at the peak");
                foreach (double jd in new[] { p.StartJdUt, p.PeakJdUt, p.EndJdUt })
                    Assert.That(SatelliteSim.Frame(jd, Open).SunAltDeg, Is.LessThan(SatelliteSim.SunDownDeg));
                foreach (double jd in new[] { p.StartJdUt - 60 * Sec, p.EndJdUt + 60 * Sec })
                {
                    SatelliteSim.Fill(jd, Open, MeteorShowers.NelmAt(jd, Open), pts);
                    // the sky also shows it below MinAltDeg (the pass starts where it climbs through 10 degrees)
                    Assert.That(pts.Any(x => x.LogId == "satellite:station" && x.Pos.AltDeg > StationPasses.MinAltDeg), Is.False, "not in a pass a minute outside");
                }
            }
        }

        [Test]
        public void MaskShortensPasses()
        {
            var street = Street();
            var open = StationPasses.Halden(Dec, Dec + 30, Open);
            var inStreet = StationPasses.Halden(Dec, Dec + 30, street);
            foreach (var s in inStreet)
                Assert.That(open.Any(o => o.StartJdUt <= s.StartJdUt + 2 * Sec && s.EndJdUt <= o.EndJdUt + 2 * Sec),
                    "street pass at " + s.StartJdUt + " lies inside an open pass");
        }

        [Test]
        public void RealIssUsesSgp4()
        {
            var iss = Iss();
            double epoch = iss.Orbit.EpochJd;
            var passes = StationPasses.Real(iss, epoch - 3, epoch + 3, Uk);
            Assert.That(passes.Count, Is.GreaterThanOrEqualTo(1));
            foreach (var p in passes)
            {
                Assert.That(iss.Orbit.PropagateJd(p.PeakJdUt, out var r, out _));
                Assert.That(SatelliteSim.Observe(r, iss.StdMag, SatelliteSim.Frame(p.PeakJdUt, Uk), Uk, out var pt));
                Assert.That(pt.Pos.AltDeg, Is.EqualTo(p.PeakAltDeg).Within(0.1));
            }
        }

        [Test]
        public void StaleElementsNoPasses()
        {
            var iss = Iss();
            Assert.That(StationPasses.Real(iss, iss.Orbit.EpochJd + 15, iss.Orbit.EpochJd + 18, Uk), Is.Empty);
        }

        [Test]
        public void LiveNeedsTheFeed()
        {
            var live = new Location { Id = LiveSky.LocationId, Name = "Live", LatDeg = 52.0, LonDegEast = 0.0, BaseNelm = 6.0 };
            double epoch = Iss().Orbit.EpochJd;
            Assert.That(StationPasses.At(live, epoch - 3, epoch + 3, null), Is.Empty);
            Assert.That(StationPasses.At(live, epoch - 3, epoch + 3, new[] { Iss(44713) }), Is.Empty, "not a station");
            Assert.That(StationPasses.At(live, epoch - 3, epoch + 3, new[] { Iss() }), Is.Not.Empty);
            // a career location ignores the feed
            var career = StationPasses.At(Open, Dec, Dec + 10, null);
            Assert.That(career.Count, Is.EqualTo(StationPasses.Halden(Dec, Dec + 10, Open).Count));
            Assert.That(career.All(p => p.LogId == "satellite:station"));
        }
    }
}
