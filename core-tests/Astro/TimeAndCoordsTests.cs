using System;
using NUnit.Framework;

namespace StarDiscovery.Core.Tests
{
    public class TimeAndCoordsTests
    {
        [Test] public void JulianDay_J2000() => Assert.AreEqual(2451545.0, AstroTime.JulianDay(2000, 1, 1.5), 1e-9);
        [Test] public void JulianDay_Sputnik() => Assert.AreEqual(2436116.31, AstroTime.JulianDay(1957, 10, 4.81), 1e-6);
        [Test] public void JulianDay_FromDateTime() => Assert.AreEqual(2451545.0, AstroTime.JulianDay(new DateTime(2000, 1, 1, 12, 0, 0, DateTimeKind.Utc)), 1e-9);
        [Test] public void ToDateTime_RoundTrip() { var d = AstroTime.ToDateTimeUtc(2436116.31); Assert.That(d, Is.EqualTo(new DateTime(1957, 10, 4, 19, 26, 24, DateTimeKind.Utc)).Within(TimeSpan.FromSeconds(1))); }
        [Test] public void Gmst_Meeus12a() => Assert.AreEqual(197.693195, AstroTime.GmstDeg(AstroTime.JulianDay(1987, 4, 10.0)), 1e-5);
        [Test] public void Obliquity_J2000() => Assert.AreEqual(23.4392911, Coords.MeanObliquityDeg(2451545.0), 1e-6);
        [Test] public void HourAngleToHorizontal_Meeus13b() { var h = Coords.FromHourAngle(64.352133, -6.719892, 38.921389); Assert.AreEqual(15.1249, h.AltDeg, 1e-3); Assert.AreEqual(248.0337, h.AzDeg, 1e-3); }
        [Test] public void Separation_Basic() { Assert.AreEqual(90, Coords.SeparationDeg(new Equatorial(0, 0), new Equatorial(90, 0)), 1e-9); Assert.AreEqual(2, Coords.SeparationDeg(new Equatorial(10, 89), new Equatorial(190, 89)), 1e-6); }
        [Test] public void Separation_AzimuthWrap() => Assert.AreEqual(2, Coords.SeparationDeg(new Horizontal(0, 359), new Horizontal(0, 1)), 1e-6);
        [Test] public void HorizontalToJ2000_RoundTrips()
        {
            var loc = new Location { Id = "ist", LatDeg = 41.0082, LonDegEast = 28.9784 };
            double jd = AstroTime.JulianDay(new System.DateTime(2026, 12, 15, 18, 0, 0, System.DateTimeKind.Utc));
            foreach (var star in new[] { new Equatorial(88.7929, 7.4071), new Equatorial(279.2347, 38.7837), new Equatorial(359.9, -5.0) })
            {
                var h = Coords.ToHorizontal(Precession.J2000ToDate(star, AstroTime.TT(jd)), jd, loc.LatDeg, loc.LonDegEast);
                var back = Coords.HorizontalToJ2000(h, jd, loc);
                Assert.Less(Coords.SeparationDeg(star, back), 1e-6);
            }
        }
        [Test] public void J2000Obliquity_IsMeeus22_2AtJ2000() =>
            Assert.AreEqual(Coords.MeanObliquityDeg(2451545.0), Coords.J2000ObliquityDeg, 1e-6);
        [Test] public void Refraction_Horizon() => Assert.AreEqual(0.48, Coords.RefractionDeg(0), 0.02);

        [Test] public void EclipticToEquatorial_Meeus13a() { var e = Coords.EclipticToEquatorial(113.215630, 6.684170, 23.4392911); Assert.AreEqual(116.328942, e.RaDeg, 1e-5); Assert.AreEqual(28.026183, e.DecDeg, 1e-5); }
        private const double Lat = 41.0082, Lon = 28.9784, Jd = 2460000.25;
        [Test] public void ToHorizontal_Meridian_IsDueSouthOfZenith() { double lst = AstroTime.LstDeg(Jd, Lon); var h = Coords.ToHorizontal(new Equatorial(lst, 20), Jd, Lat, Lon); Assert.AreEqual(90 - (Lat - 20), h.AltDeg, 1e-6); Assert.AreEqual(180, h.AzDeg, 1e-6); }
        [Test] public void ToHorizontal_EastOfMeridian_AzBelow180() { double lst = AstroTime.LstDeg(Jd, Lon); var h = Coords.ToHorizontal(new Equatorial(Coords.Norm360(lst + 30), 20), Jd, Lat, Lon); Assert.Greater(h.AltDeg, 0); Assert.Less(h.AzDeg, 180); Assert.Greater(h.AzDeg, 90); }
        [Test] public void ToHorizontal_WestOfMeridian_AzAbove180() { double lst = AstroTime.LstDeg(Jd, Lon); var h = Coords.ToHorizontal(new Equatorial(Coords.Norm360(lst - 30), 20), Jd, Lat, Lon); Assert.Greater(h.AltDeg, 0); Assert.Greater(h.AzDeg, 180); Assert.Less(h.AzDeg, 270); }
        [Test] public void ToHorizontal_LongitudeShiftsMeridian() { double lst0 = AstroTime.LstDeg(Jd, 0); var h = Coords.ToHorizontal(new Equatorial(lst0 + Lon, 20), Jd, Lat, Lon); Assert.AreEqual(180, h.AzDeg, 1e-6); }
        [Test] public void ToVector_Axes() { var v = Coords.ToVector(new Horizontal(0, 90)); Assert.AreEqual(1, v.X, 1e-12); Assert.AreEqual(0, v.Y, 1e-12); Assert.AreEqual(0, v.Z, 1e-12); }
        [Test] public void Vec3d_Ops() { var a = new Vec3d(1, 2, 2); Assert.AreEqual(3, a.Length, 1e-12); Assert.AreEqual(1, a.Normalized().Length, 1e-12); Assert.AreEqual(9, a.Dot(a), 1e-12); Assert.AreEqual(2, (a * 2 - a).Y, 1e-12); }
    }
}
