using System.Linq;
using NUnit.Framework;

namespace StarDiscovery.Core.Tests
{
    /// <summary>Reference values: NASA/Espenak eclipse catalogue. Tolerance: 10 min in time, 0.05 in magnitude.</summary>
    public class EclipseTests
    {
        private const double TenMin = 10.0 / 1440.0;

        private static double Jd(int y, int mo, int d, int h = 0, int mi = 0) => AstroTime.JulianDay(y, mo, d + (h + mi / 60.0) / 24.0);

        private static readonly Location Leon = new Location { Id = "leon", LatDeg = 42.60, LonDegEast = -5.57 };
        private static readonly Location Luxor = new Location { Id = "luxor", LatDeg = 25.69, LonDegEast = 32.64 };
        private static readonly Location Istanbul = new Location { Id = "ist", LatDeg = 41.0082, LonDegEast = 28.9784 };

        [Test]
        public void Lunar_2025Sep07_Total()
        {
            var list = Eclipses.LunarBetween(Jd(2025, 9, 7), Jd(2025, 9, 8));
            Assert.AreEqual(1, list.Count);
            var e = list[0];
            Assert.AreEqual(EclipseKind.LunarTotal, e.Kind);
            Assert.AreEqual(Jd(2025, 9, 7, 18, 11), e.MaxJdUt, TenMin);
            Assert.AreEqual(1.36, e.Magnitude, 0.05);
            Assert.Less(e.StartJdUt, e.MaxJdUt);
            Assert.Greater(e.EndJdUt, e.MaxJdUt);
        }

        [Test]
        public void Lunar_2026Mar03_Total()
        {
            var list = Eclipses.LunarBetween(Jd(2026, 3, 3), Jd(2026, 3, 4));
            Assert.AreEqual(1, list.Count);
            Assert.AreEqual(EclipseKind.LunarTotal, list[0].Kind);
            Assert.AreEqual(Jd(2026, 3, 3, 11, 33), list[0].MaxJdUt, TenMin);
            Assert.AreEqual(1.15, list[0].Magnitude, 0.05);
        }

        [Test]
        public void Solar_2026Aug12_FromSpainTotal()
        {
            var leon = Eclipses.SolarBetween(Jd(2026, 8, 12), Jd(2026, 8, 13), Leon);
            Assert.AreEqual(1, leon.Count);
            Assert.AreEqual(EclipseKind.SolarTotal, leon[0].Kind);
            Assert.GreaterOrEqual(leon[0].Magnitude, 0.99);
            Assert.AreEqual(Jd(2026, 8, 12, 18, 28), leon[0].MaxJdUt, TenMin);
            Assert.Greater(Eclipses.SolarObscuration(leon[0].MaxJdUt, Leon), 0.99);

            // The brief expected a small partial from Istanbul, but the partial phase there starts ~17:28 UT, after
            // sunset (~17:05 UT); timeanddate.com: "Not Visible in Istanbul". So none must be listed.
            Assert.AreEqual(0, Eclipses.SolarBetween(Jd(2026, 8, 12), Jd(2026, 8, 13), Istanbul).Count);
            Assert.Greater(Eclipses.SolarObscuration(Jd(2026, 8, 12, 17, 45), Istanbul), 0.0, "the bite exists, only below the horizon");
        }

        [Test]
        public void Solar_2026Aug12_Leon_ContactsMatchLocalCircumstances()
        {
            // timeanddate.com, León: partial 17:32 UT, maximum 18:29 UT, end 19:22 UT (before sunset), magnitude 1.013.
            var e = Eclipses.SolarBetween(Jd(2026, 8, 12), Jd(2026, 8, 13), Leon)[0];
            Assert.AreEqual(Jd(2026, 8, 12, 17, 32), e.StartJdUt, TenMin);
            Assert.AreEqual(Jd(2026, 8, 12, 19, 22), e.EndJdUt, TenMin);
            Assert.AreEqual(1.013, e.Magnitude, 0.05);
        }

        [Test]
        public void Solar_2027Aug02_LuxorTotal()
        {
            var luxor = Eclipses.SolarBetween(Jd(2027, 8, 2), Jd(2027, 8, 3), Luxor);
            Assert.AreEqual(1, luxor.Count);
            Assert.AreEqual(EclipseKind.SolarTotal, luxor[0].Kind);
            Assert.GreaterOrEqual(luxor[0].Magnitude, 1.0);
            Assert.AreEqual(Jd(2027, 8, 2, 10, 7), luxor[0].MaxJdUt, TenMin);

            // Istanbul (timeanddate.com local circumstances): 08:27 / 09:39 / 10:50 UT, magnitude 0.665.
            var ist = Eclipses.SolarBetween(Jd(2027, 8, 2), Jd(2027, 8, 3), Istanbul);
            Assert.AreEqual(1, ist.Count);
            Assert.AreEqual(EclipseKind.SolarPartial, ist[0].Kind);
            Assert.AreEqual(0.665, ist[0].Magnitude, 0.05);
            Assert.AreEqual(Jd(2027, 8, 2, 8, 27), ist[0].StartJdUt, TenMin);
            Assert.AreEqual(Jd(2027, 8, 2, 9, 39), ist[0].MaxJdUt, TenMin);
            Assert.AreEqual(Jd(2027, 8, 2, 10, 50), ist[0].EndJdUt, TenMin);
        }

        [Test]
        public void NoFalseEclipses_2026()
        {
            var list = Eclipses.LunarBetween(Jd(2026, 1, 1), Jd(2027, 1, 1));
            Assert.AreEqual(2, list.Count, string.Join(", ", list.Select(e => e.Kind + "@" + AstroTime.ToDateTimeUtc(e.MaxJdUt).ToString("u"))));
            Assert.AreEqual(EclipseKind.LunarTotal, list[0].Kind);
            Assert.AreEqual(Jd(2026, 3, 3, 11, 33), list[0].MaxJdUt, TenMin);
            Assert.AreEqual(EclipseKind.LunarPartial, list[1].Kind);
            Assert.AreEqual(Jd(2026, 8, 28, 4, 13), list[1].MaxJdUt, TenMin);
            Assert.AreEqual(0.93, list[1].Magnitude, 0.05);
        }

        [Test]
        public void NoSolarEclipse_InAnOrdinaryMonth()
        {
            Assert.AreEqual(0, Eclipses.SolarBetween(Jd(2026, 9, 1), Jd(2026, 10, 1), Istanbul).Count);
        }

        private static readonly Location PuntaDelEste = new Location { Id = "pde", LatDeg = -34.96, LonDegEast = -54.95 };
        private static readonly Location Accra = new Location { Id = "acc", LatDeg = 5.56, LonDegEast = -0.20 };
        private static readonly Location Palma = new Location { Id = "pmi", LatDeg = 39.57, LonDegEast = 2.65 };

        [Test]
        public void Solar_2027Feb06_PuntaDelEste_Annular()
        {
            // timeanddate.com, Punta del Este (UYT = UTC-3): annular, 13:52 / 15:38 / 17:21 UT, magnitude 0.938.
            var list = Eclipses.SolarBetween(Jd(2027, 2, 6), Jd(2027, 2, 7), PuntaDelEste);
            Assert.AreEqual(1, list.Count);
            var e = list[0];
            Assert.AreEqual(EclipseKind.SolarAnnular, e.Kind);
            Assert.Less(e.Magnitude, 1.0);
            Assert.AreEqual(0.938, e.Magnitude, 0.05);
            Assert.AreEqual(Jd(2027, 2, 6, 13, 52), e.StartJdUt, TenMin);
            Assert.AreEqual(Jd(2027, 2, 6, 15, 38), e.MaxJdUt, TenMin);
            Assert.AreEqual(Jd(2027, 2, 6, 17, 21), e.EndJdUt, TenMin);
            // Annular: the Moon sits inside the Sun, so the covered area is (sM/sS)^2, under 1.
            double obs = Eclipses.SolarObscuration(e.MaxJdUt, PuntaDelEste);
            Assert.Greater(obs, 0.8);
            Assert.Less(obs, 1.0);
        }

        [Test]
        public void Solar_2026Aug12_Palma_EndsAtSunset()
        {
            // timeanddate.com, Palma: total, 17:38 / 18:31 UT, "ended" 18:49 UT = sunset (the eclipse itself runs on).
            var list = Eclipses.SolarBetween(Jd(2026, 8, 12), Jd(2026, 8, 13), Palma);
            Assert.AreEqual(1, list.Count);
            var e = list[0];
            Assert.AreEqual(EclipseKind.SolarTotal, e.Kind);
            Assert.AreEqual(Jd(2026, 8, 12, 17, 38), e.StartJdUt, TenMin);
            Assert.AreEqual(Jd(2026, 8, 12, 18, 31), e.MaxJdUt, TenMin);
            Assert.AreEqual(Jd(2026, 8, 12, 18, 49), e.EndJdUt, 3.0 / 1440.0);
            AssertEndsAtSunsetMidEclipse(e, Palma);
        }

        [Test]
        public void Solar_2027Feb06_Accra_AnnularEndsAtSunset()
        {
            // timeanddate.com, Accra (GMT): annular, 16:41 / 17:52 / 18:12 UT (sunset), magnitude 0.945.
            var list = Eclipses.SolarBetween(Jd(2027, 2, 6), Jd(2027, 2, 7), Accra);
            Assert.AreEqual(1, list.Count);
            var e = list[0];
            Assert.AreEqual(EclipseKind.SolarAnnular, e.Kind);
            Assert.AreEqual(0.945, e.Magnitude, 0.05);
            Assert.AreEqual(Jd(2027, 2, 6, 16, 41), e.StartJdUt, TenMin);
            Assert.AreEqual(Jd(2027, 2, 6, 17, 52), e.MaxJdUt, TenMin);
            Assert.AreEqual(Jd(2027, 2, 6, 18, 12), e.EndJdUt, 3.0 / 1440.0);
            AssertEndsAtSunsetMidEclipse(e, Accra);
        }

        // End is the sunset (the Sun's apparent altitude crosses 0 there), not the last contact: the bite goes on below.
        private static void AssertEndsAtSunsetMidEclipse(EclipseEvent e, Location loc)
        {
            Assert.AreEqual(0.0, SkyModel.SolarSystem(e.EndJdUt, loc)[0].Horizontal.AltDeg, 0.05);
            Assert.Greater(SkyModel.SolarSystem(e.EndJdUt - 2.0 / 1440.0, loc)[0].Horizontal.AltDeg, 0.0);
            Assert.Greater(Eclipses.SolarObscuration(e.EndJdUt + 5.0 / 1440.0, loc), 0.0);
        }

        [Test]
        public void WindowEdges_Lunar_OnceAndOnlyOnce()
        {
            var e = Eclipses.LunarBetween(Jd(2025, 9, 7), Jd(2025, 9, 8))[0];
            // A window ending mid-eclipse (before maximum) still returns it, once.
            var cut = Eclipses.LunarBetween(Jd(2025, 9, 1), 0.5 * (e.StartJdUt + e.MaxJdUt));
            Assert.AreEqual(1, cut.Count);
            Assert.AreEqual(e.MaxJdUt, cut[0].MaxJdUt, 1e-5);
            // Adjacent windows split before, at and after maximum: listed exactly once in total.
            foreach (double split in new[] { 0.5 * (e.StartJdUt + e.MaxJdUt), e.MaxJdUt, 0.5 * (e.MaxJdUt + e.EndJdUt) })
                Assert.AreEqual(1, Eclipses.LunarBetween(Jd(2025, 9, 1), split).Count + Eclipses.LunarBetween(split, Jd(2025, 9, 14)).Count);
        }

        [Test]
        public void WindowEdges_Solar_OnceAndOnlyOnce()
        {
            var e = Eclipses.SolarBetween(Jd(2026, 8, 12), Jd(2026, 8, 13), Leon)[0];
            var cut = Eclipses.SolarBetween(Jd(2026, 8, 1), 0.5 * (e.StartJdUt + e.MaxJdUt), Leon);
            Assert.AreEqual(1, cut.Count);
            Assert.AreEqual(e.MaxJdUt, cut[0].MaxJdUt, 1e-5);
            foreach (double split in new[] { 0.5 * (e.StartJdUt + e.MaxJdUt), e.MaxJdUt, 0.5 * (e.MaxJdUt + e.EndJdUt) })
                Assert.AreEqual(1, Eclipses.SolarBetween(Jd(2026, 8, 1), split, Leon).Count + Eclipses.SolarBetween(split, Jd(2026, 8, 20), Leon).Count);
        }

        [Test]
        public void UmbralDepth_NearOne_AtCentreOfDeepTotality()
        {
            // 2000-07-16: the deepest totality in decades (umbral magnitude 1.77, gamma 0.03): the Moon passes
            // almost through the shadow centre.
            var e = Eclipses.LunarBetween(Jd(2000, 7, 16), Jd(2000, 7, 17))[0];
            Assert.AreEqual(EclipseKind.LunarTotal, e.Kind);
            Assert.AreEqual(1.77, e.Magnitude, 0.05);
            Assert.GreaterOrEqual(Eclipses.LunarUmbralDepth(e.MaxJdUt), 0.95);
        }

        [Test]
        public void UmbralDepth_ZeroOutside_HighInTotality()
        {
            Assert.AreEqual(0.0, Eclipses.LunarUmbralDepth(Jd(2025, 9, 7, 12, 0)), 1e-12);
            double mid = Eclipses.LunarUmbralDepth(Jd(2025, 9, 7, 18, 11));
            Assert.Greater(mid, 0.5);
            Assert.LessOrEqual(mid, 1.0);
        }

        [Test]
        public void SolarObscuration_ZeroAwayFromNewMoon() =>
            Assert.AreEqual(0.0, Eclipses.SolarObscuration(Jd(2026, 8, 20, 12, 0), Leon), 1e-12);
    }
}
