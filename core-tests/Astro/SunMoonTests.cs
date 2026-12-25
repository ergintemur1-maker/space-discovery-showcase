using NUnit.Framework;

namespace StarDiscovery.Core.Tests
{
    public class SunMoonTests
    {
        [Test] public void Sun_Meeus25a() { double jd = 2448908.5; var eq = SunEphemeris.Position(jd); Assert.AreEqual(198.38083, eq.RaDeg, 0.01); Assert.AreEqual(-7.78507, eq.DecDeg, 0.01); Assert.AreEqual(0.99766, SunEphemeris.Geocentric(jd).Distance, 1e-4); }
        [Test] public void Sun_AngularDiameter_At1AU() => Assert.AreEqual(1919.26, SunEphemeris.AngularDiameterArcsec(1.0), 1e-9);
        [Test] public void Moon_Meeus47a() { var e = MoonEphemeris.Geocentric(2448724.5); Assert.AreEqual(133.162655, e.LonDeg, 1e-3); Assert.AreEqual(-3.229126, e.LatDeg, 1e-3); Assert.AreEqual(368409.7, e.Distance, 1.0); }
        [Test] public void Moon_Meeus47a_Equatorial() { var eq = MoonEphemeris.Position(2448724.5); Assert.AreEqual(134.688470, eq.RaDeg, 0.02); Assert.AreEqual(13.768368, eq.DecDeg, 0.02); }
        [Test] public void Moon_Illumination_Meeus48a() => Assert.AreEqual(0.6786, MoonEphemeris.IlluminatedFraction(2448724.5), 0.002);
        [Test] public void Moon_Parallax_AtHorizon_IsAboutOneDegree() => Assert.AreEqual(0.99, MoonEphemeris.ParallaxAltCorrectionDeg(0, 368409.7), 0.02);
        [Test] public void Moon_AngularDiameter_MeanDistance() => Assert.AreEqual(1864.5, MoonEphemeris.AngularDiameterArcsec(384400), 0.5);
    }
}
