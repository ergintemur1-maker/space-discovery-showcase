using System;
using System.IO;
using System.Linq;
using NUnit.Framework;

namespace StarDiscovery.Core.Tests
{
    /// <summary>Plan 3 Task 3 (Core): what eclipses do to the light, the limit and the discovery flow.</summary>
    public class EclipseLookTests
    {
        private static double Jd(int y, int mo, int d, int h = 0, int mi = 0) => AstroTime.JulianDay(y, mo, d + (h + mi / 60.0) / 24.0);

        private static StarCatalog _cat;
        private static SkyModel Model() => new SkyModel(_cat ??= StarCatalog.LoadCsv(File.OpenText(Path.Combine(TestPaths.DataDir, "bsc5.csv"))));
        private static ContentDb Db() => ContentDb.FromJson(File.ReadAllText(Path.Combine(TestPaths.DataDir, "content.json")));

        private static Location Site(string id, double lat, double lon, double nelm = 6.0) => new Location
        {
            Id = id, LatDeg = lat, LonDegEast = lon, BaseNelm = nelm, SeeingArcsec = 2, HorizonMaskDeg = new double[36], StreetlightAzDeg = new double[0],
        };

        private static readonly Location Luxor = Site("luxor", 25.69, 32.64);
        private static readonly Location Leon = Site("leon", 42.60, -5.57);
        private static readonly Location Istanbul = Site("ist", 41.0082, 28.9784, 5.0);
        // 2026-03-03 11:34 UT: night in western North America, the eclipsed Moon well up.
        private static readonly Location LosAngeles = Site("la", 34.05, -118.24, 5.0);

        private static double LunarMax() => Eclipses.LunarBetween(Jd(2026, 3, 3), Jd(2026, 3, 4))[0].MaxJdUt;

        // ---------------- lunar ----------------

        [Test]
        public void ShadowLight_OneOutside_ContinuousAtTheUmbraEdge_DarkestAtTheCentre()
        {
            const double u = 0.7, p = 1.25;
            Assert.AreEqual(1.0, Eclipses.ShadowLight(p, u, p), 1e-12);
            Assert.AreEqual(1.0, Eclipses.ShadowLight(2.0, u, p), 1e-12);
            Assert.AreEqual(Eclipses.ShadowLight(u - 1e-9, u, p), Eclipses.ShadowLight(u + 1e-9, u, p), 1e-6, "no step at the umbra's edge");
            Assert.AreEqual(Eclipses.ShadowLight(p - 1e-9, u, p), 1.0, 1e-4, "no step at the penumbra's edge");
            double prev = 2.0;
            for (double d = 1.3; d >= 0; d -= 0.01)
            {
                double l = Eclipses.ShadowLight(d, u, p);
                Assert.LessOrEqual(l, prev + 1e-12, "darker toward the axis at " + d);
                prev = l;
            }
            Assert.AreEqual(Math.Pow(10, Eclipses.UmbraLogCentre), Eclipses.ShadowLight(0, u, p), 1e-12);
            Assert.AreEqual(0.5, Eclipses.ShadowLight(0.5 * (u + p), u, p), 0.01, "half the Sun seen mid-penumbra");
        }

        [Test]
        public void LunarLight_TotalityAbout12MagFainter_PenumbralSubtle_NoneOutside()
        {
            double max = LunarMax();
            double total = Eclipses.LunarLight(max);
            double dimTotal = EclipseLight.MoonDimMag(total);
            var partial = Eclipses.LunarBetween(Jd(2026, 8, 27), Jd(2026, 8, 29))[0];
            double dimPartial = EclipseLight.MoonDimMag(Eclipses.LunarLight(partial.MaxJdUt));
            var pen = Eclipses.LunarBetween(Jd(2027, 2, 20), Jd(2027, 2, 21))[0];
            double penLight = Eclipses.LunarLight(pen.MaxJdUt);
            TestContext.Out.WriteLine($"2026-03-03 total: light {total:E2} ({dimTotal:0.0} mag); 2026-08-28 partial (0.93): {dimPartial:0.0} mag; 2027-02-20 penumbral (0.95): light {penLight:0.00}");
            // Danjon L 2-3: the totally eclipsed Moon near magnitude -1 to +1 against -12.7 full.
            Assert.That(dimTotal, Is.InRange(11.0, 13.5));
            Assert.That(dimPartial, Is.InRange(2.0, 9.0), "a deep partial: most of the disc in the umbra, the sliver outside still bright");
            Assert.That(penLight, Is.InRange(0.5, 0.9), "deep penumbral: visibly dimmed, not dark");
            Assert.AreEqual(1.0, Eclipses.LunarLight(max + 1.0), 0.0, "a day later: no eclipse");
            Assert.AreEqual(1.0, Eclipses.LunarLight(Jd(2026, 12, 24)), 0.0, "a full Moon with no eclipse");
        }

        [Test]
        public void LunarShadow_OffsetAgreesWithTheUmbralDepth()
        {
            double max = LunarMax();
            foreach (double dt in new[] { -0.06, -0.03, 0.0, 0.02, 0.05 })
            {
                var sh = Eclipses.LunarShadowAt(max + dt);
                double depth = Eclipses.LunarUmbralDepth(max + dt);
                double fromDepth = (sh.UmbraDeg + sh.MoonRadiusDeg) * (1 - depth);
                if (depth > 0 && depth < 1) Assert.AreEqual(fromDepth, sh.DistanceDeg, 1e-6, "dt " + dt);
                Assert.That(sh.UmbraDeg, Is.InRange(0.6, 0.8));
                Assert.That(sh.PenumbraDeg, Is.InRange(1.1, 1.4));
                Assert.That(sh.MoonRadiusDeg, Is.InRange(0.24, 0.29));
            }
            // The Moon moves east through the shadow: before maximum the axis lies east of the Moon's centre.
            Assert.Greater(Eclipses.LunarShadowAt(max - 0.05).EastDeg, 0.0);
            Assert.Less(Eclipses.LunarShadowAt(max + 0.05).EastDeg, 0.0);
        }

        [Test]
        public void SkyModel_LunarTotality_DimsTheMoonAndBringsOutTheStars()
        {
            double max = LunarMax();
            var during = Model().At(max, LosAngeles);
            Assert.Greater(during.Moon.Horizontal.AltDeg, 20.0, "Moon well up from Los Angeles");
            Assert.Less(during.Sun.Horizontal.AltDeg, -18.0, "full night");
            var after = Model().At(max - 0.15, LosAngeles); // 3.6 h before: no eclipse yet, the full Moon up
            TestContext.Out.WriteLine($"Moon mag {during.Moon.Magnitude:0.0} (after {after.Moon.Magnitude:0.0}); NELM {during.EffectiveNelm:0.00} (after {after.EffectiveNelm:0.00}, moon alt {after.Moon.Horizontal.AltDeg:0})");
            Assert.That(during.Moon.Magnitude, Is.InRange(-2.0, 1.5), "copper Moon near magnitude 0");
            Assert.Less(during.MoonLight, 1e-4);
            Assert.AreEqual(LosAngeles.BaseNelm, during.EffectiveNelm, 0.01, "the dark Moon takes nothing off the limit");
            Assert.AreEqual(1.0, after.MoonLight, 0.0);
            Assert.Greater(after.Moon.Horizontal.AltDeg, 10.0);
            Assert.Less(after.EffectiveNelm, LosAngeles.BaseNelm - 0.9, "the full Moon takes a magnitude off");
        }

        // ---------------- solar ----------------

        [Test]
        public void EffectiveNelm_SolarEclipseDarkensTheDay()
        {
            const double baseNelm = 6.0;
            Assert.AreEqual(-4.0, Optics.EffectiveNelm(baseNelm, 50, -30, 0), 1e-9, "unchanged without an eclipse");
            Assert.AreEqual(-4.0, Optics.EffectiveNelm(baseNelm, 50, -30, 0, 0.0, 1.0), 1e-9);
            Assert.AreEqual(-4.0 + 1.747, Optics.EffectiveNelm(baseNelm, 50, -30, 0, 0.8), 0.01, "80 %");
            Assert.AreEqual(1.0, Optics.EffectiveNelm(baseNelm, 50, -30, 0, 0.99), 0.01, "99 %: Venus, Jupiter, Sirius");
            Assert.AreEqual(EclipseLight.TotalityNelm, Optics.EffectiveNelm(baseNelm, 50, -30, 0, 1.0), 1e-9, "totality");
            Assert.AreEqual(2.0, Optics.EffectiveNelm(2.0, 50, -30, 0, 1.0), 1e-9, "never past the site's own limit");
            Assert.AreEqual(Optics.EffectiveNelm(baseNelm, -20, -30, 0), Optics.EffectiveNelm(baseNelm, -20, -30, 0, 1.0), 1e-9, "only by day");
            // Moonlight scales with the Moon's light.
            Assert.AreEqual(baseNelm - 1.0, Optics.EffectiveNelm(baseNelm, -30, 40, 1.0), 1e-9);
            Assert.AreEqual(baseNelm - 0.5, Optics.EffectiveNelm(baseNelm, -30, 40, 1.0, 0.0, 0.5), 1e-9);
            Assert.AreEqual(baseNelm, Optics.EffectiveNelm(baseNelm, -30, 40, 1.0, 0.0, 1e-5), 1e-4);
        }

        [Test]
        public void LightAltitude_OnlyDeepPartialsAndTotalityDarken()
        {
            Assert.AreEqual(40.0, EclipseLight.LightAltitudeDeg(40, 0.0), 1e-12);
            Assert.AreEqual(40.0, EclipseLight.LightAltitudeDeg(40, 0.5), 1e-12);
            Assert.AreEqual(40.0, EclipseLight.LightAltitudeDeg(40, 0.8), 1e-12, "80 %: the day as it is");
            Assert.AreEqual(6.0, EclipseLight.LightAltitudeDeg(40, 0.9), 1e-9);
            Assert.AreEqual(0.0, EclipseLight.LightAltitudeDeg(40, 0.99), 1e-9);
            Assert.AreEqual(EclipseLight.TotalityAltDeg, EclipseLight.LightAltitudeDeg(40, 1.0), 1e-12, "totality: deep twilight");
            Assert.AreEqual(3.0, EclipseLight.LightAltitudeDeg(3, 0.9), 1e-12, "never above the real Sun");
            double prev = 90;
            for (double o = 0.0; o <= 1.0; o += 0.0005)
            {
                double a = EclipseLight.LightAltitudeDeg(40, o);
                Assert.LessOrEqual(a, prev + 1e-9, "darker as more is covered, at " + o);
                prev = a;
            }
        }

        /// <summary>The sky's Sun and Moon are the eclipse geometry: their drawn discs overlap by SolarObscuration.</summary>
        [Test]
        public void SkyModel_SunAndMoonOverlap_IsSolarObscuration()
        {
            var total = Eclipses.SolarBetween(Jd(2027, 8, 2), Jd(2027, 8, 3), Luxor)[0];
            var part = Eclipses.SolarBetween(Jd(2027, 8, 2), Jd(2027, 8, 3), Istanbul)[0];
            var leon = Eclipses.SolarBetween(Jd(2026, 8, 12), Jd(2026, 8, 13), Leon)[0];
            foreach (var (loc, e) in new[] { (Luxor, total), (Istanbul, part), (Leon, leon) })
                foreach (double f in new[] { 0.2, 0.5, 0.8 })
                {
                    double t = f < 0.5 ? e.StartJdUt + 2 * f * (e.MaxJdUt - e.StartJdUt) : e.MaxJdUt + (2 * f - 1) * (e.EndJdUt - e.MaxJdUt);
                    var bodies = SkyModel.SolarSystem(t, loc);
                    double drawn = DiscOverlap(bodies[0], bodies[1]);
                    double core = Eclipses.SolarObscuration(t, loc);
                    TestContext.Out.WriteLine($"{loc.Id} f {f}: drawn {drawn:0.0000} core {core:0.0000} (Sun alt {bodies[0].Horizontal.AltDeg:0.0})");
                    Assert.AreEqual(core, drawn, 1e-6, loc.Id + " " + f); // one geometry: refracted centres both ways
                }
        }

        [Test]
        public void SkyModel_TotalityFromLuxor()
        {
            var e = Eclipses.SolarBetween(Jd(2027, 8, 2), Jd(2027, 8, 3), Luxor)[0];
            var s = Model().At(e.MaxJdUt, Luxor);
            Assert.AreEqual(1.0, s.SunObscuration, 0.0);
            Assert.AreEqual(EclipseLight.TotalityNelm, s.EffectiveNelm, 1e-4); // the new Moon (illuminated ~1e-6) is up
            Assert.AreEqual(EclipseLight.TotalityAltDeg, s.LightAltDeg, 1e-9);
            var before = Model().At(e.MaxJdUt - 1.0 / 24, Luxor);
            Assert.That(before.SunObscuration, Is.InRange(0.1, 0.8));
            Assert.AreEqual(before.Sun.Horizontal.AltDeg, before.LightAltDeg, 1e-12, "an hour before: the day as it is");
            var night = Model().At(e.MaxJdUt + 0.5, Luxor);
            Assert.AreEqual(0.0, night.SunObscuration, 0.0);
        }

        // ---------------- discovery ----------------

        [Test]
        public void Sighting_LunarTotality_TeachesEclipseOnce_EachEclipseLoggedOnce()
        {
            var c = Db();
            var p = NewGame.Create(c);
            int money = p.Money;
            double max = LunarMax();
            var moon = SkyModel.SolarSystem(max, LosAngeles)[1];
            var seen = EclipseSighting.Showing(moon, max, LosAngeles);
            Assert.IsTrue(seen.HasValue);
            Assert.AreEqual(EclipseKind.LunarTotal, seen.Value.Kind);
            var r = EclipseSighting.Record(p, c, seen.Value, max, "la", false);
            Assert.IsTrue(r.NewWord);
            Assert.AreEqual(EclipseSighting.CardTitle, r.CardTitle);
            Assert.AreEqual("eclipse", r.ArticleId);
            Assert.AreEqual(150, r.MoneyDelta);
            Assert.AreEqual(money + 150, p.Money);
            Assert.IsTrue(p.KnownWords.Contains("Eclipse"));
            Assert.AreEqual("Total lunar eclipse", p.Logbook.Events.Single().Title);
            Assert.AreEqual("eclipse:lunar:2026-03-03", p.Logbook.Events.Single().Id);
            Assert.IsNull(EclipseSighting.Record(p, c, seen.Value, max + 0.01, "la", false), "the same eclipse again: nothing");
            // Another eclipse: a logbook line, no second word or reward.
            var e2 = Eclipses.SolarBetween(Jd(2027, 8, 2), Jd(2027, 8, 3), Luxor)[0];
            var r2 = EclipseSighting.Record(p, c, e2, e2.MaxJdUt, "luxor", false);
            Assert.IsFalse(r2.NewWord);
            Assert.AreEqual(0, r2.MoneyDelta);
            Assert.AreEqual(money + 150, p.Money);
            Assert.AreEqual(2, p.Logbook.Events.Count);
            Assert.IsEmpty(p.Logbook.Entries, "event lines are not objects");
            var back = SaveGame.FromJson(SaveGame.ToJson(p));
            Assert.AreEqual(2, back.Logbook.Events.Count);
            Assert.AreEqual("Total solar eclipse", back.Logbook.Events[1].Title);
        }

        [Test]
        public void Sighting_LiveSkyGivesKnowledgeOnly()
        {
            var c = Db();
            var p = NewGame.Create(c);
            int money = p.Money;
            var e = Eclipses.SolarBetween(Jd(2027, 8, 2), Jd(2027, 8, 3), Istanbul)[0];
            var r = EclipseSighting.Record(p, c, e, e.MaxJdUt, "ist", true);
            Assert.IsTrue(r.NewWord);
            Assert.AreEqual(0, r.MoneyDelta);
            Assert.AreEqual(money, p.Money);
            Assert.IsTrue(p.KnownWords.Contains("Eclipse"));
        }

        [Test]
        public void Sighting_OnlyTheEclipsedBodyCounts()
        {
            double max = LunarMax();
            var bodies = SkyModel.SolarSystem(max, LosAngeles);
            Assert.IsNull(EclipseSighting.Showing(bodies[0], max, LosAngeles), "the Sun is down");
            Assert.IsNull(EclipseSighting.Showing(bodies[4], max, LosAngeles), "a planet");
            var later = SkyModel.SolarSystem(max + 1.0, LosAngeles);
            Assert.IsNull(EclipseSighting.Showing(later[1], max + 1.0, LosAngeles), "a day later");
            var e = Eclipses.SolarBetween(Jd(2027, 8, 2), Jd(2027, 8, 3), Istanbul)[0];
            var sun = SkyModel.SolarSystem(e.MaxJdUt, Istanbul)[0];
            var seen = EclipseSighting.Showing(sun, e.MaxJdUt, Istanbul);
            Assert.IsTrue(seen.HasValue);
            Assert.AreEqual(EclipseKind.SolarPartial, seen.Value.Kind);
            Assert.AreEqual("eclipse:solar:2027-08-02", EclipseSighting.IdOf(seen.Value));
        }

        [Test]
        public void EventWords_AreNeverReportAnswers()
        {
            Assert.IsTrue(EventWords.IsEvent("Eclipse"));
            Assert.IsFalse(EventWords.IsEvent("Moon"));
            var k = Db().Kind("Eclipse");
            Assert.IsNotNull(k);
            Assert.AreEqual(150, k.FirstFindReward);
            Assert.IsNull(k.CanonicalBodyId);
        }

        // Area of the Sun's disc covered by the Moon's, from the two bodies as placed (directions and diameters).
        private static double DiscOverlap(SkyBody sun, SkyBody moon)
        {
            double a = sun.AngularDiameterArcsec / 7200.0, b = moon.AngularDiameterArcsec / 7200.0;
            double c = Coords.SeparationDeg(sun.Horizontal, moon.Horizontal);
            if (c >= a + b) return 0.0;
            if (c <= Math.Abs(b - a)) return b >= a ? 1.0 : b * b / (a * a);
            double ca = Math.Acos((c * c + a * a - b * b) / (2 * c * a)), cb = Math.Acos((c * c + b * b - a * a) / (2 * c * b));
            double k = (-c + a + b) * (c + a - b) * (c - a + b) * (c + a + b);
            return (a * a * ca + b * b * cb - 0.5 * Math.Sqrt(Math.Max(0, k))) / (Math.PI * a * a);
        }
    }
}
