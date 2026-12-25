using NUnit.Framework;

namespace StarDiscovery.Core.Tests
{
    public class OpticsTests
    {
        static TelescopeSpec S50 = new TelescopeSpec { Id = "scope_50", ApertureMm = 50, FocalLengthMm = 600 };
        static EyepieceSpec E25 = new EyepieceSpec { Id = "ep_25", FocalLengthMm = 25, ApparentFovDeg = 52 };

        [Test] public void Magnification() => Assert.AreEqual(24, Optics.Magnification(S50, E25), 1e-9);
        [Test] public void TrueFov() => Assert.AreEqual(2.16667, Optics.TrueFovDeg(S50, E25), 1e-4);
        [Test] public void LimitingMag()
        {
            Assert.AreEqual(7.2694, Optics.LimitingMagnitude(3.0, 50), 1e-3);
            Assert.AreEqual(3.0, Optics.LimitingMagnitude(3.0, 7), 1e-9);
        }
        [Test] public void Twinkles_OnlyStarsAndLowPlanets_NeverSunOrMoon()
        {
            Assert.IsFalse(Optics.Twinkles(BodyType.Sun, 5));
            Assert.IsFalse(Optics.Twinkles(BodyType.Moon, 5));
            Assert.IsFalse(Optics.Twinkles(BodyType.Moon, 60));
            Assert.IsTrue(Optics.Twinkles(BodyType.Star, 60));
            Assert.IsTrue(Optics.Twinkles(BodyType.Planet, 10));
            Assert.IsFalse(Optics.Twinkles(BodyType.Planet, 40));
        }
        [Test] public void SolarFilter_TakesAbout6MagOffTheLimit()
        {
            Assert.AreEqual(5.995, Optics.SolarFilterDimMag, 0.01);
            Assert.AreEqual(10.0 - Optics.SolarFilterDimMag, Optics.FilteredLimit(10.0, true), 1e-12);
            Assert.AreEqual(10.0, Optics.FilteredLimit(10.0, false), 1e-12);
        }
        [Test] public void Dawes() => Assert.AreEqual(2.32, Optics.DawesArcsec(50), 1e-9);

        [TestCase(1865, 1, 7, 0, VisibleShape.LargeDisc)]   // Moon, naked eye
        [TestCase(25, 1, 7, 0, VisibleShape.Point)]         // Venus, naked eye
        [TestCase(10, 60, 50, 3, VisibleShape.SmallDisc)]   // Mars at 60x
        [TestCase(40, 24, 50, 3, VisibleShape.SmallDisc)]   // Jupiter at 24x
        [TestCase(40, 60, 50, 3, VisibleShape.LargeDisc)]   // Venus 40" at 60x
        [TestCase(0.006, 60, 50, 3, VisibleShape.Point)]    // Sirius
        public void Shape(double d, double m, double ap, double see, VisibleShape expected) =>
            Assert.AreEqual(expected, Optics.Shape(d, m, ap, see));

        [TestCase(3.0, 10, -30, 0, -4.0)]
        [TestCase(3.0, -3, -30, 0, 2.0)]
        [TestCase(6.5, -9, -30, 0, 4.5)]
        [TestCase(6.5, -15, -30, 0, 6.2)]
        [TestCase(6.5, -30, -30, 0, 6.5)]
        [TestCase(6.5, -30, 20, 0.5, 6.0)]
        public void Nelm(double b, double sun, double moon, double illum, double expected) =>
            Assert.AreEqual(expected, Optics.EffectiveNelm(b, sun, moon, illum), 1e-9);

        [Test] public void MaskWraps()
        {
            var l = new Location { HorizonMaskDeg = new double[36] };
            l.HorizonMaskDeg[35] = 10;
            l.HorizonMaskDeg[0] = 20;
            Assert.AreEqual(15, l.MaskAltAt(355), 1e-9);
            Assert.AreEqual(20, l.MaskAltAt(360), 1e-9);
        }

        [Test] public void Glare()
        {
            var l = new Location { StreetlightAzDeg = new[] { 60.0 }, GlarePenalty = 1.0 };
            Assert.AreEqual(1.0, Optics.GlarePenalty(l, new Horizontal(20, 75)));
            Assert.AreEqual(0, Optics.GlarePenalty(l, new Horizontal(50, 60)));
        }

        [Test] public void SunBlockedWithoutFilter()
        {
            Assert.IsFalse(SunSafety.CanView(false, 0.5, 2.17));
            Assert.IsTrue(SunSafety.CanView(true, 0.5, 2.17));
            Assert.IsTrue(SunSafety.CanView(false, 5, 2.17));
        }

        // Boundary: safe only beyond FOV/2 + solar radius + 0.05 deg margin.
        [Test] public void SunBoundaryUsesRadiusAndMargin()
        {
            const double fov = 2.17, r = 0.2711; // early-January solar radius
            double edge = fov / 2 + r + SunSafety.MarginDeg;
            Assert.IsFalse(SunSafety.CanView(false, edge - 0.001, fov, r));
            Assert.IsFalse(SunSafety.CanView(false, edge, fov, r));
            Assert.IsTrue(SunSafety.CanView(false, edge + 0.001, fov, r));
            Assert.IsTrue(SunSafety.CanView(true, 0.0, fov, r));
            // A Sun limb that just grazes the old 0.27 deg rule's edge is now still blocked.
            Assert.IsFalse(SunSafety.CanView(false, fov / 2 + 0.271 + 0.001, fov, 0.271));
            // The 3-argument form uses 0.27 + 0.05.
            Assert.IsFalse(SunSafety.CanView(false, fov / 2 + 0.32 - 0.001, fov));
            Assert.IsTrue(SunSafety.CanView(false, fov / 2 + 0.32 + 0.001, fov));
        }

        // Sun-in-field respects the mask: a Sun wholly behind a roof (or below the horizon) does not blank the scope.
        [Test] public void SunBehindTheRoof_DoesNotBlank()
        {
            var m = new double[3600];
            for (int i = 2000; i < 2100; i++) m[i] = 30.0; // a wall from az 200 to 209.9, 30 deg high
            var l = new Location { HorizonMaskDeg = m };
            const double r = 0.27, fov = 2.17;
            Assert.IsTrue(SunSafety.BehindMask(l, new Horizontal(20, 205), r), "well behind the wall");
            Assert.IsTrue(SunSafety.CanView(false, 0.0, fov, r, l, new Horizontal(20, 205)));
            Assert.IsFalse(SunSafety.BehindMask(l, new Horizontal(30 - r - SunSafety.MarginDeg + 0.01, 205), r), "top limb over the roof");
            Assert.IsTrue(SunSafety.BehindMask(l, new Horizontal(30 - r - SunSafety.MarginDeg - 0.01, 205), r), "top limb just under it");
            Assert.IsFalse(SunSafety.BehindMask(l, new Horizontal(20, 210.1), r), "disc straddles the wall's corner");
            Assert.IsFalse(SunSafety.BehindMask(l, new Horizontal(20, 215), r), "open sky beside the wall");
            Assert.IsFalse(SunSafety.CanView(false, 0.0, fov, r, l, new Horizontal(20, 215)));
            Assert.IsTrue(SunSafety.BehindMask(l, new Horizontal(-1, 100), r), "below the horizon");
            Assert.IsFalse(SunSafety.BehindMask(l, new Horizontal(0.1, 100), r), "on the horizon");
        }
    }
}
