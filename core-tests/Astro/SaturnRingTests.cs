using System;
using NUnit.Framework;

namespace StarDiscovery.Core.Tests
{
    public class SaturnRingTests
    {
        // Meeus Example 45.a (p. 320), the values asserted in astronomia's test/saturnring.test.js:
        // JDE 2448972.50068 (1992 Dec 16, 0h TD): B = 16.442, P = 6.741 deg, a = 35.87", b = 10.15".
        // Meeus/astronomia use VSOP87; Core uses the JPL approximate elements, so the match is to a few hundredths.
        [Test] public void Meeus45a()
        {
            var r = SaturnRing.Compute(2448972.50068);
            TestContext.WriteLine($"B {r.B_deg:F4} P {r.P_deg:F4} a {r.MajorAxisArcsec:F3} b {r.MinorAxisArcsec:F3}");
            Assert.AreEqual(16.442, r.B_deg, 0.05);
            Assert.AreEqual(6.741, r.P_deg, 0.05);
            Assert.AreEqual(35.87, r.MajorAxisArcsec, 0.05); // JPL elements put Saturn ~0.008 AU off VSOP87 here
            Assert.AreEqual(10.15, r.MinorAxisArcsec, 0.05);
        }

        [Test] public void MinorAxisIsMajorTimesSinB()
        {
            var r = SaturnRing.Compute(2461390.5);
            Assert.AreEqual(r.MajorAxisArcsec * Math.Abs(Math.Sin(r.B_deg * Math.PI / 180.0)), r.MinorAxisArcsec, 1e-9);
            // Ring is about 2.27 Saturn equatorial diameters across.
            var s = PlanetEphemeris.Compute(Planet.Saturn, 2461390.5);
            Assert.AreEqual(2.27, r.MajorAxisArcsec / s.AngularDiameterArcsec, 0.01);
        }

        [Test] public void SolarSystemMatchesSnapshotBodies()
        {
            var loc = new Location { Id = "t", LatDeg = 41.0, LonDegEast = 29.0, BaseNelm = 3, SeeingArcsec = 3, HorizonMaskDeg = new double[36] };
            double jd = 2461390.25;
            var list = SkyModel.SolarSystem(jd, loc);
            Assert.AreEqual(7, list.Count);
            Assert.AreEqual("sun", list[0].Id);
            Assert.AreEqual("moon", list[1].Id);
            Assert.AreEqual("planet:saturn", list[6].Id);
        }
    }
}
