using System;
using NUnit.Framework;

namespace StarDiscovery.Core.Tests
{
    public class MoonOrientationTests
    {
        private const double Jd1992Apr12 = 2448724.5; // 1992 April 12, 0h TD (Meeus examples 47.a, 48.a, 53.a)

        [Test]
        public void Libration_Meeus53a()
        {
            var f = MoonOrientation.Compute(Jd1992Apr12);
            // Optical libration l' = -1.206, b' = +4.194 (total with physical: -1.23, +4.20).
            Assert.AreEqual(-1.206, f.LibLonDeg, 0.01);
            Assert.AreEqual(4.194, f.LibLatDeg, 0.01);
        }

        [Test]
        public void AxisPositionAngle_Meeus53a() =>
            Assert.AreEqual(15.08, MoonOrientation.Compute(Jd1992Apr12).AxisPaDeg, 0.05); // physical libration left out

        [Test]
        public void BrightLimb_Meeus48a() => Assert.AreEqual(285.0, MoonOrientation.Compute(Jd1992Apr12).BrightLimbDeg, 0.2);

        [Test]
        public void PhaseAngle_And_Fraction_Meeus48a()
        {
            var f = MoonOrientation.Compute(Jd1992Apr12);
            Assert.AreEqual(0.6786, f.IlluminatedFraction, 0.002);
            Assert.AreEqual(69.0756, f.PhaseAngleDeg, 0.2);
            Assert.AreEqual(MoonEphemeris.IlluminatedFraction(Jd1992Apr12), f.IlluminatedFraction, 1e-12);
        }

        [Test]
        public void Orientation_IsContinuous_AndInRange_OverAMonth()
        {
            double jd0 = AstroTime.JulianDay(2026, 11, 1);
            var prev = MoonOrientation.Compute(jd0);
            double minL = 99, maxL = -99, minB = 99, maxB = -99;
            for (int h = 1; h <= 30 * 24; h++)
            {
                var f = MoonOrientation.Compute(jd0 + h / 24.0);
                Assert.Less(Math.Abs(f.LibLonDeg - prev.LibLonDeg), 0.1, "l step at hour " + h);
                Assert.Less(Math.Abs(f.LibLatDeg - prev.LibLatDeg), 0.1, "b step at hour " + h);
                Assert.Less(Math.Abs(f.AxisPaDeg - prev.AxisPaDeg), 0.3, "P step at hour " + h);
                if (f.PhaseAngleDeg > 20 && f.PhaseAngleDeg < 160 && prev.PhaseAngleDeg > 20 && prev.PhaseAngleDeg < 160)
                {
                    double dChi = Math.Abs(Coords.Norm360(f.BrightLimbDeg - prev.BrightLimbDeg + 180) - 180);
                    Assert.Less(dChi, 1.0, "chi step at hour " + h);
                }
                Assert.LessOrEqual(Math.Abs(f.LibLonDeg), 8.2);
                Assert.LessOrEqual(Math.Abs(f.LibLatDeg), 6.9);
                Assert.LessOrEqual(Math.Abs(f.AxisPaDeg), 25.0);
                minL = Math.Min(minL, f.LibLonDeg); maxL = Math.Max(maxL, f.LibLonDeg);
                minB = Math.Min(minB, f.LibLatDeg); maxB = Math.Max(maxB, f.LibLatDeg);
                prev = f;
            }
            // Over a month the face rocks both ways in both axes, by several degrees.
            Assert.Less(minL, -4); Assert.Greater(maxL, 4);
            Assert.Less(minB, -5); Assert.Greater(maxB, 5);
        }

        [Test]
        public void BrightLimb_FacesTheSun_WaxingWest_WaningEast()
        {
            // Waxing (Moon east of the Sun): the lit limb faces west (chi near 270); waning: east (near 90).
            double jd0 = AstroTime.JulianDay(2026, 11, 1);
            int waxing = 0, waning = 0;
            for (int d = 0; d < 30; d++)
            {
                double jd = jd0 + d;
                var f = MoonOrientation.Compute(jd);
                if (f.PhaseAngleDeg < 30 || f.PhaseAngleDeg > 150) continue;
                double elong = Coords.Norm360(MoonEphemeris.Geocentric(jd).LonDeg - SunEphemeris.Geocentric(jd).LonDeg);
                if (elong < 180) { waxing++; Assert.That(f.BrightLimbDeg, Is.InRange(200.0, 340.0), "waxing, day " + d); }
                else { waning++; Assert.That(f.BrightLimbDeg, Is.InRange(20.0, 160.0), "waning, day " + d); }
            }
            Assert.Greater(waxing, 5); Assert.Greater(waning, 5);
        }
    }
}
