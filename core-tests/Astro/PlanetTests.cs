using System;
using NUnit.Framework;

namespace StarDiscovery.Core.Tests
{
    public class PlanetTests
    {
        // Meeus gives equinox-of-date coordinates; the slice outputs J2000. Precess ours to the date (Meeus 21.1 rates) before comparing.
        [Test] public void Venus_Meeus33a()
        {
            const double jd = 2448976.5;
            var s = PlanetEphemeris.Compute(Planet.Venus, jd);
            double yrs = (jd - 2451545.0) / 365.25, a = s.Position.RaDeg * Math.PI / 180, d = s.Position.DecDeg * Math.PI / 180;
            double ra = s.Position.RaDeg + (3.07496 + 1.33621 * Math.Sin(a) * Math.Tan(d)) * 15.0 / 3600.0 * yrs;
            double dec = s.Position.DecDeg + 20.0431 * Math.Cos(a) / 3600.0 * yrs;
            Assert.AreEqual(316.17272, ra, 0.05); Assert.AreEqual(-18.88801, dec, 0.05); Assert.AreEqual(0.910947, s.DistanceAU, 1e-3);
        }

        [Test] public void Ranges_2026_2027()
        {
            for (var d = new DateTime(2026,1,1,0,0,0,DateTimeKind.Utc); d < new DateTime(2028,1,1,0,0,0,DateTimeKind.Utc); d = d.AddDays(1))
            {
                double jd = AstroTime.TT(AstroTime.JulianDay(d));
                var v = PlanetEphemeris.Compute(Planet.Venus, jd); var m = PlanetEphemeris.Compute(Planet.Mars, jd);
                Assert.That(v.Magnitude, Is.InRange(-4.9, -3.7)); Assert.That(m.Magnitude, Is.InRange(-3.0, 1.9));
                Assert.That(v.AngularDiameterArcsec, Is.InRange(9.5, 66.5)); Assert.That(m.AngularDiameterArcsec, Is.InRange(3.4, 25.5));
                Assert.That(v.IlluminatedFraction, Is.InRange(0.0, 1.0));
            }
        }

        [Test] public void Venus_Meeus33a_PhaseAndSunDistance()
        {
            var s = PlanetEphemeris.Compute(Planet.Venus, 2448976.5);
            Assert.AreEqual(0.724604, s.SunDistanceAU, 1e-3);
            Assert.AreEqual(0.5 * (1 + Math.Cos(s.PhaseAngleDeg * Math.PI / 180)), s.IlluminatedFraction, 1e-12);
            Assert.AreEqual(16.92 / s.DistanceAU, s.AngularDiameterArcsec, 1e-9);
        }

        [Test] public void AllPlanets_Today_AreSane()
        {
            double jd = AstroTime.TT(AstroTime.JulianDay(2026, 11, 22.0));
            foreach (Planet p in Enum.GetValues(typeof(Planet)))
            {
                var s = PlanetEphemeris.Compute(p, jd);
                Assert.That(s.Position.RaDeg, Is.InRange(0.0, 360.0)); Assert.That(s.Position.DecDeg, Is.InRange(-90.0, 90.0));
                Assert.That(s.DistanceAU, Is.GreaterThan(0.3)); Assert.That(s.AngularDiameterArcsec, Is.GreaterThan(0.0));
            }
            var j = PlanetEphemeris.Compute(Planet.Jupiter, jd);
            Assert.That(j.Magnitude, Is.InRange(-3.0, -1.5)); Assert.That(j.SunDistanceAU, Is.InRange(4.9, 5.5));
        }
    }
}
