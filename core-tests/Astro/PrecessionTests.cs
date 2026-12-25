using NUnit.Framework;

namespace StarDiscovery.Core.Tests
{
    public class PrecessionTests
    {
        // Meeus example 21.b: theta Persei. The book's start values already include proper motion
        // (alpha 2h44m12.975s, delta +49d13'39.90" at 2028 Nov 13.19), so we feed those to the
        // rigorous method and compare with the book's result (alpha 2h46m11.331s, delta +49d20'54.54").
        // Book precision is 0.001 s / 0.01", so 1e-5 deg (0.036") is ample.
        [Test] public void MeeusExample21b_ThetaPersei()
        {
            var r = Precession.J2000ToDate(new Equatorial(41.054063, 49.227750), 2462088.69);
            Assert.AreEqual(41.547214, r.RaDeg, 1e-5);
            Assert.AreEqual(49.348483, r.DecDeg, 1e-5);
        }

        [TestCase(0.0, 0.0), TestCase(101.287, -16.716), TestCase(37.95, 89.26), TestCase(359.9, 12.0)]
        public void RoundTrip(double ra, double dec)
        {
            var back = Precession.DateToJ2000(Precession.J2000ToDate(new Equatorial(ra, dec), 2461000.5), 2461000.5);
            Assert.AreEqual(Coords.SeparationDeg(new Equatorial(ra, dec), back), 0.0, 1e-9);
        }

        [Test] public void IdentityAtJ2000()
        {
            var r = Precession.J2000ToDate(new Equatorial(120.0, 30.0), 2451545.0);
            Assert.AreEqual(120.0, r.RaDeg, 1e-9);
            Assert.AreEqual(30.0, r.DecDeg, 1e-9);
        }
    }
}
