using System;
using System.IO;
using System.Linq;
using NUnit.Framework;

namespace StarDiscovery.Core.Tests
{
    public class ExtinctionTests
    {
        static ContentDb Db() => ContentDb.FromJson(File.ReadAllText(Path.Combine(TestPaths.DataDir, "content.json")));

        [Test] public void Airmass_KnownValues()
        {
            Assert.AreEqual(1.0, Extinction.Airmass(90), 0.001);
            Assert.AreEqual(2.0, Extinction.Airmass(30), 0.01);
            Assert.AreEqual(5.6, Extinction.Airmass(10), 0.05);
            Assert.AreEqual(38.1, Extinction.Airmass(0), 0.2);   // Kasten-Young at the horizon
            Assert.AreEqual(Extinction.Airmass(0), Extinction.Airmass(-3), 1e-12, "below the horizon held at 0");
            double prev = 0;
            for (double h = 90; h >= 0; h -= 0.5) { double x = Extinction.Airmass(h); Assert.Greater(x, prev); prev = x; }
        }

        [Test] public void DeltaMag_IsZeroAtTheZenithAndGrowsLow()
        {
            Assert.AreEqual(0.0, Extinction.DeltaMag(0.35, 90), 1e-6);
            Assert.AreEqual(0.35, Extinction.DeltaMag(0.35, 30), 0.01);
            Assert.AreEqual(0.20 * 4.6, Extinction.DeltaMag(0.20, 10), 0.02);
            Assert.AreEqual(0.0, Extinction.DeltaMag(0.0, 5));
        }

        [Test] public void Locations_HaveCoefficients()
        {
            var c = Db();
            var ist = c.Location("istanbul_street"); var alq = c.Location("alqueva");
            Assert.AreEqual(0.35, ist.ExtinctionV, 1e-9); Assert.AreEqual(0.20, alq.ExtinctionV, 1e-9);
            Assert.That(ist.ReddeningBV, Is.InRange(0.1, 0.15)); Assert.That(alq.ReddeningBV, Is.InRange(0.1, 0.15));
            Assert.AreEqual(1.0, Extinction.Reddening(10, alq) / alq.ReddeningBV / Extinction.ExcessAirmass(10), 1e-9);
        }

        static Location Flat(double k) => new Location { Id = "t", LatDeg = 41, LonDegEast = 29, BaseNelm = 6, SeeingArcsec = 2, HorizonMaskDeg = new double[36], ExtinctionV = k };

        [Test] public void Visibility_AFaintStarVanishesNearTheHorizon()
        {
            var loc = Flat(0.35);
            var s = new SkySnapshot { Location = loc, Bodies = new SkyBody[0] };
            SkyBody At(double alt) => new SkyBody { Id = "x", Type = BodyType.Star, Magnitude = 5.5, Horizontal = new Horizontal(alt, 100) };
            Assert.IsTrue(SkyQuery.IsVisible(s, At(60), 6.0));
            Assert.IsTrue(SkyQuery.IsVisible(s, At(30), 6.0));    // 5.5 + 0.35 = 5.85
            Assert.IsFalse(SkyQuery.IsVisible(s, At(15), 6.0));   // airmass 3.8: 5.5 + 0.99
            Assert.IsFalse(SkyQuery.IsVisible(s, At(5), 6.0));
            // no extinction: the old rule
            var s0 = new SkySnapshot { Location = Flat(0), Bodies = new SkyBody[0] };
            Assert.IsTrue(SkyQuery.IsVisible(s0, At(5), 6.0));
        }

        [Test] public void Visibility_BrightBodiesStillShowLow()
        {
            var s = new SkySnapshot { Location = Flat(0.35), Bodies = new SkyBody[0] };
            var venus = new SkyBody { Id = "planet:venus", Type = BodyType.Planet, Magnitude = -4.0, Horizontal = new Horizontal(5, 240) };
            Assert.IsTrue(SkyQuery.IsVisible(s, venus, 2.0), "Venus at 5 deg in civil twilight (-4 + 3.3)");
            var moon = new SkyBody { Id = "moon", Type = BodyType.Moon, Magnitude = -10, Horizontal = new Horizontal(8, 100) };
            Assert.IsTrue(SkyQuery.IsVisible(s, moon, -4.0), "Moon in daylight near the horizon");
        }

        [Test] public void ShippedNight_TutorialMoonAndPlanetsStayVisible()
        {
            // The tutorial asks for the Moon at 21:00 on the start night; the start-night planets must still pass the
            // magnitude rule with extinction (Venus at its 06:00 altitude, Mars when it qualifies).
            var c = Db(); var loc = c.Location("istanbul_street");
            var cat = StarCatalog.LoadCsv(File.OpenText(Path.Combine(TestPaths.DataDir, "bsc5.csv")));
            var m = new SkyModel(cat);
            var day = loc.JdUtToLocal(AstroTime.JulianDay(c.Data.Config.StartUtc)).Date;
            var s21 = m.At(loc.LocalToJdUt(day.AddHours(21)), loc);
            Assert.IsTrue(SkyQuery.IsVisible(s21, s21.Moon, s21.EffectiveNelm), "tutorial Moon");
            bool venus = false, mars = false;
            for (int h = 17; h <= 30; h++)
            {
                var s = m.At(loc.LocalToJdUt(day.AddHours(h)), loc);
                double nelm = s.EffectiveNelm;
                var v = s.Bodies.First(b => b.Id == "planet:venus"); var r = s.Bodies.First(b => b.Id == "planet:mars");
                if (s.Sun.Horizontal.AltDeg < -6.0 && v.Horizontal.AltDeg > 10.0 && SkyQuery.IsVisible(s, v, nelm)) venus = true;
                if (s.Sun.Horizontal.AltDeg < -12.0 && r.Horizontal.AltDeg > 10.0 && SkyQuery.IsVisible(s, r, nelm)) mars = true;
            }
            Assert.IsTrue(venus, "venus"); Assert.IsTrue(mars, "mars");
        }
    }

    public class SkyGlowTests
    {
        static ContentDb Db() => ContentDb.FromJson(File.ReadAllText(Path.Combine(TestPaths.DataDir, "content.json")));

        [Test] public void Zenith_MatchesTheNelm()
        {
            foreach (var id in new[] { "istanbul_street", "alqueva" })
            {
                var loc = Db().Location(id);
                double sqm = SkyBrightness.SqmFromNelm(loc.BaseNelm);
                for (double az = 0; az < 360; az += 45)
                    Assert.AreEqual(sqm, SkyGlow.ToSqm(SkyGlow.Total(loc, 90, az)), 1e-9, id + " az " + az);
                var (n, a) = SkyGlow.ZenithSplit(loc);
                Assert.AreEqual(SkyGlow.ZenithTotal(loc), n + a, 1e-12);
            }
        }

        [Test] public void Split_CityIsArtificial_DarkSiteIsMostlyNatural()
        {
            var (n1, a1) = SkyGlow.ZenithSplit(Db().Location("istanbul_street"));
            Assert.AreEqual(1.0, n1); Assert.That(a1, Is.InRange(80, 100));
            var (n2, a2) = SkyGlow.ZenithSplit(Db().Location("alqueva"));
            Assert.AreEqual(1.0, n2); Assert.That(a2, Is.InRange(0.2, 0.35));
            var pristine = new Location { BaseNelm = 7.0 };
            var (n3, a3) = SkyGlow.ZenithSplit(pristine);
            Assert.AreEqual(0.0, a3); Assert.Less(n3, 1.0);
        }

        [Test] public void Glow_RisesTowardTheHorizonAndTheDomes()
        {
            var ist = Db().Location("istanbul_street");
            Assert.AreEqual(1.0, SkyGlow.ArtificialRelative(ist, 90, 215), 1e-12);
            double prev = 1.0;
            for (double h = 85; h >= 0; h -= 5) { double v = SkyGlow.ArtificialRelative(ist, h, 300); Assert.Greater(v, prev); prev = v; }
            Assert.That(SkyGlow.ArtificialRelative(ist, 0, 300), Is.InRange(4.0, 6.5), "horizon several times the zenith");
            Assert.Greater(SkyGlow.ArtificialRelative(ist, 5, 215), 1.4 * SkyGlow.ArtificialRelative(ist, 5, 300), "peninsula dome");
            var alq = Db().Location("alqueva");
            Assert.Greater(SkyGlow.Total(alq, 2, 146), 1.25 * SkyGlow.Total(alq, 2, 60), "Moura dome (faint: the natural sky dominates)");
            Assert.Less(SkyGlow.Total(alq, 45, 146), 1.1 * SkyGlow.Total(alq, 45, 60), "domes stay on the horizon");
        }
    }
}
