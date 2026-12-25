using System;
using System.IO;
using System.Linq;
using NUnit.Framework;

namespace StarDiscovery.Core.Tests
{
    public class SkyModelTests
    {
        static StarCatalog _cat;
        static SkyModel Model() => new SkyModel(_cat ??= StarCatalog.LoadCsv(File.OpenText(Path.Combine(TestPaths.DataDir, "bsc5.csv"))));
        static Location Ist() => new Location { Id = "ist", LatDeg = 41.0082, LonDegEast = 28.9784, UtcOffsetHours = 3, BaseNelm = 5.0, SeeingArcsec = 3, HorizonMaskDeg = new double[36], StreetlightAzDeg = new double[0] };
        static double Jd() => AstroTime.JulianDay(new DateTime(2026, 12, 1, 20, 0, 0, DateTimeKind.Utc));
        static SkySnapshot Snap() => Model().At(Jd(), Ist());

        [Test] public void Polaris_AltitudeIsLatitude() { var s = Model().At(AstroTime.JulianDay(new DateTime(2026,12,1,20,0,0,DateTimeKind.Utc)), Ist()); Assert.AreEqual(41.0, s.Bodies.First(b => b.Id=="hr:424").Horizontal.AltDeg, 1.0); }
        [Test] public void SunAltitude_SolsticeNoon() { var s = Model().At(AstroTime.JulianDay(new DateTime(2026,6,21,10,4,0,DateTimeKind.Utc)), Ist()); Assert.AreEqual(72.4, s.Sun.Horizontal.AltDeg, 1.0); }
        [Test] public void Nearest_FindsPolaris() { var s = Snap(); var p = s.Bodies.First(b => b.Id=="hr:424"); Assert.AreEqual("hr:424", SkyQuery.NearestVisible(s, p.Horizontal, 0.5, 3.0).Id); }
        [Test] public void Nearest_NullBehindWall() { var l = Ist(); for (int i=0;i<36;i++) l.HorizonMaskDeg[i]=90; var s = Model().At(Jd(), l); Assert.IsNull(SkyQuery.NearestVisible(s, new Horizontal(45, 0), 5, 10)); }
        [Test] public void Nearest_AzimuthWrap()
        {
            // Pick an hour at which a star with az < 2 and alt > 10 is up, so the test cannot pass vacuously.
            SkySnapshot s = null; SkyBody b = null;
            for (int h = 0; h < 24 && b == null; h++)
            {
                s = Model().At(Jd() + h / 24.0, Ist());
                b = s.Bodies.FirstOrDefault(x => x.Type == BodyType.Star && SkyQuery.IsVisible(s, x, 6) && x.Horizontal.AzDeg < 2 && x.Horizontal.AltDeg > 10);
            }
            Assert.IsNotNull(b, "no star with az<2 and alt>10 found in any hour");
            var aim = new Horizontal(b.Horizontal.AltDeg, Coords.Norm360(b.Horizontal.AzDeg - 1.0));
            Assert.AreEqual(b.Id, SkyQuery.NearestVisible(s, aim, 1.5, 6).Id);
        }
        [Test] public void Nearest_TooFaintIsNull() { var s = Snap(); var p = s.Bodies.First(b => b.Id=="hr:424"); Assert.IsNull(SkyQuery.NearestVisible(s, p.Horizontal, 0.1, 1.0)); }

        [Test] public void Snapshot_StarsStartAfterSolarSystem() { var s = Snap(); Assert.AreEqual(SkyModel.SolarSystemCount, s.Bodies.TakeWhile(b => b.Type != BodyType.Star).Count()); Assert.AreEqual("planet:saturn", s.Bodies[SkyModel.SolarSystemCount - 1].Id); }

        [Test] public void Snapshot_HasSunMoonPlanets()
        {
            var s = Snap();
            Assert.AreEqual("sun", s.Sun.Id); Assert.AreEqual("moon", s.Moon.Id);
            foreach (var n in new[] { "mercury", "venus", "mars", "jupiter", "saturn" }) Assert.IsNotNull(s.Bodies.FirstOrDefault(b => b.Id == "planet:" + n), n);
            Assert.AreEqual(-26.74, s.Sun.Magnitude, 1e-9);
            Assert.GreaterOrEqual(s.Moon.Magnitude, -12.8); Assert.LessOrEqual(s.Moon.Magnitude, -2.5);
        }

        [Test] public void MoonPositionIsJ2000_ConsistentWithDateHorizontal()
        {
            // Round trip: precessing the J2000 position back to date and converting, with the altitude-only parallax
            // and refraction, must match the stored horizontal. Plan 3: the stored horizontal is now the full vector
            // topocentric geometry of Topocentric.SunMoon (with nutation), which differs from that approximation by
            // under 1 arcmin (the ruling's bound).
            var s = Snap();
            var date = Precession.J2000ToDate(s.Moon.Position, AstroTime.TT(s.JdUt));
            var h = Coords.ToHorizontal(date, s.JdUt, 41.0082, 28.9784);
            double alt = h.AltDeg - MoonEphemeris.ParallaxAltCorrectionDeg(h.AltDeg, MoonEphemeris.Geocentric(AstroTime.TT(s.JdUt)).Distance);
            alt += Coords.RefractionDeg(alt);
            double sep = Coords.SeparationDeg(new Horizontal(alt, h.AzDeg), s.Moon.Horizontal);
            TestContext.Out.WriteLine($"old approximation vs topocentric: alt {(alt - s.Moon.Horizontal.AltDeg) * 3600:0.0}\", sep {sep * 3600:0.0}\"");
            Assert.Less(sep, 1.0 / 60.0);
        }

        [Test] public void At_IsFastEnoughForFewTimesPerSecond()
        {
            var m = Model(); m.At(Jd(), Ist()); // warm up
            var sw = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < 10; i++) m.At(Jd() + i * 0.001, Ist());
            double ms = sw.Elapsed.TotalMilliseconds / 10;
            TestContext.Out.WriteLine("At() ms: " + ms);
            Assert.Less(ms, 100);
        }

        // ---- Hand-built snapshot tests for SkyQuery rules ----
        static SkyBody B(string id, double alt, double az, double mag) =>
            new SkyBody { Id = id, Type = BodyType.Star, Horizontal = new Horizontal(alt, az), Magnitude = mag };
        static SkySnapshot Hand(Location l, params SkyBody[] bodies) => new SkySnapshot { Location = l, Bodies = bodies };

        [Test] public void Tie_WithinHundredth_BrighterWins()
        {
            var s = Hand(Ist(), B("faint", 45, 100.000, 4.0), B("bright", 45, 100.005, 1.0));
            // aim 0.004 deg from "faint"-side; faint is closer by < 0.01 deg
            var aim = new Horizontal(45, 99.996 / 1.0);
            double sepF = Coords.SeparationDeg(aim, s.Bodies[0].Horizontal), sepB = Coords.SeparationDeg(aim, s.Bodies[1].Horizontal);
            Assert.Less(sepF, sepB); Assert.Less(sepB - sepF, 0.01);
            Assert.AreEqual("bright", SkyQuery.NearestVisible(s, aim, 1, 6).Id);
            // order of bodies must not matter
            var s2 = Hand(Ist(), B("bright", 45, 100.005, 1.0), B("faint", 45, 100.000, 4.0));
            Assert.AreEqual("bright", SkyQuery.NearestVisible(s2, aim, 1, 6).Id);
        }

        [Test] public void Tie_BeyondHundredth_CloserWins()
        {
            var aim = new Horizontal(0 + 45, 99.996);
            var s = Hand(Ist(), B("faint", 45, 100.000, 4.0), B("bright", 45, 100.050, 1.0));
            Assert.AreEqual("faint", SkyQuery.NearestVisible(s, aim, 1, 6).Id);
            var s2 = Hand(Ist(), B("bright", 45, 100.050, 1.0), B("faint", 45, 100.000, 4.0));
            Assert.AreEqual("faint", SkyQuery.NearestVisible(s2, aim, 1, 6).Id);
        }

        [Test] public void VisibleWithin_ReturnsOnlyVisibleInsideRadius()
        {
            var l = Ist(); l.HorizonMaskDeg[27] = 30; // az 270 raised to 30 deg
            var aim = new Horizontal(40, 180);
            var s = Hand(l,
                B("in1", 40, 180.5, 2), B("in2", 41, 180, 5),
                B("outside", 40, 183, 2),      // 3 deg away
                B("faint", 40, 180.2, 8),      // too faint
                B("below", -1, 180.1, 1));     // below horizon
            var ids = SkyQuery.VisibleWithin(s, aim, 2, 6).Select(b => b.Id).OrderBy(x => x).ToArray();
            CollectionAssert.AreEqual(new[] { "in1", "in2" }, ids);
            // behind the raised mask
            var s2 = Hand(l, B("hidden", 20, 270, 1), B("shown", 40, 270, 1));
            var aim2 = new Horizontal(30, 270);
            var ids2 = SkyQuery.VisibleWithin(s2, aim2, 20, 6).Select(b => b.Id).ToArray();
            CollectionAssert.AreEqual(new[] { "shown" }, ids2);
        }

        [Test] public void Mask_UsesApparentAltitude()
        {
            var l = Ist(); for (int i = 0; i < 36; i++) l.HorizonMaskDeg[i] = 20;
            var s = Hand(l, B("above", 20.01, 50, 1), B("below", 19.99, 50, 1));
            Assert.IsTrue(SkyQuery.IsVisible(s, s.Bodies[0], 6));
            Assert.IsFalse(SkyQuery.IsVisible(s, s.Bodies[1], 6));
        }

        [Test] public void Stars_ArePrecessed()
        {
            var jd = Jd(); var loc = Ist();
            var snap = Model().At(jd, loc);
            double jdTT = AstroTime.TT(jd);
            foreach (var id in new[] { "hr:424", "hr:2491", "hr:5340" })
            {
                int hr = int.Parse(id.Substring(3));
                Assert.IsTrue(_cat.TryGet(hr, out var st));
                var j2000 = new Equatorial(st.RaDeg, st.DecDeg);
                var h = Coords.ToHorizontal(Precession.J2000ToDate(j2000, jdTT), jd, loc.LatDeg, loc.LonDegEast);
                double expectedAlt = h.AltDeg + Coords.RefractionDeg(h.AltDeg);
                var got = snap.Bodies.First(b => b.Id == id).Horizontal;
                Assert.AreEqual(expectedAlt, got.AltDeg, 1e-6, id);
                Assert.AreEqual(h.AzDeg, got.AzDeg, 1e-6, id);
                var raw = Coords.ToHorizontal(j2000, jd, loc.LatDeg, loc.LonDegEast);
                var rawApp = new Horizontal(raw.AltDeg + Coords.RefractionDeg(raw.AltDeg), raw.AzDeg);
                if (hr != 424) Assert.Greater(Coords.SeparationDeg(rawApp, got), 0.2, id + " unprecessed would match"); // Polaris sits near the pole, where the shift is smaller
            }
        }
    }
}
