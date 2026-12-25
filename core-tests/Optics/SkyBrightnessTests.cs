using NUnit.Framework;

namespace StarDiscovery.Core.Tests
{
    public class SkyBrightnessTests
    {
        [Test]
        public void NelmSqm_RoundTripAndAnchors()
        {
            for (double sqm = 15.0; sqm <= 22.5; sqm += 0.25)
                Assert.AreEqual(sqm, SkyBrightness.SqmFromNelm(SkyBrightness.NelmFromSqm(sqm)), 1e-9);
            Assert.AreEqual(21.53, SkyBrightness.SqmFromNelm(6.4), 0.01); // Alqueva
            Assert.AreEqual(16.89, SkyBrightness.SqmFromNelm(3.0), 0.01); // Beyoglu
            Assert.AreEqual(6.0, SkyBrightness.NelmFromSqm(20.75), 0.05);  // Unihedron calculator: 6.0 <-> ~20.7
            Assert.IsFalse(double.IsNaN(SkyBrightness.SqmFromNelm(9.0)));
            Assert.Less(SkyBrightness.SqmFromNelm(-4.0), 11.0);             // daylight: very bright
        }

        [Test]
        public void TelescopeDimming_FromTheExitPupil()
        {
            Assert.AreEqual(0.0, SkyBrightness.TelescopeDimMag(80, 6), 1e-12);      // 13 mm exit pupil: as bright as the eye
            Assert.AreEqual(0.0, SkyBrightness.TelescopeDimMag(70, 10), 1e-12);     // 7 mm
            Assert.AreEqual(5.0, SkyBrightness.TelescopeDimMag(70, 100), 1e-12);    // 0.7 mm: 1/100 the brightness
            Assert.AreEqual(5.0 * System.Math.Log10(7.0 / (80.0 / 35.2)), SkyBrightness.TelescopeDimMag(80, 35.2), 1e-12);
        }
    }
}
