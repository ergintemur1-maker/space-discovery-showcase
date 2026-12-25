using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using StarDiscovery.Core;
using StarDiscovery.Game;
using StarDiscovery.Game.Sky;
using UnityEngine;

namespace StarDiscovery.Tests
{
    public class SkyRenderTests
    {
        private readonly List<GameObject> _gos = new List<GameObject>();
        private string _save;
        private GameRoot _root;

        [SetUp]
        public void SetUp()
        {
            _save = Path.Combine(Path.GetTempPath(), "sd_sky_" + Guid.NewGuid().ToString("N") + ".json");
            var go = Make("GameRoot");
            go.AddComponent<GameClock>();
            _root = go.AddComponent<GameRoot>();
            _root.SavePath = _save;
            _root.Boot();
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var g in _gos) if (g != null) UnityEngine.Object.DestroyImmediate(g);
            _gos.Clear();
            if (File.Exists(_save)) File.Delete(_save);
            foreach (var extra in Directory.GetFiles(Path.GetDirectoryName(_save), Path.GetFileName(_save) + ".*")) File.Delete(extra);
        }

        private GameObject Make(string name) { var g = new GameObject(name); _gos.Add(g); return g; }

        // One refraction formula: SkyMath (renderers) must equal Coords (Core) everywhere it is used. The StarField
        // shader repeats the same constants (1.02, 10.3, 5.11, cut-off -1 degree), see its RefractionDeg.
        [Test]
        public void Refraction_SkyMathEqualsCoords_FromMinus1To90()
        {
            for (double alt = -1.0; alt <= 90.0 + 1e-9; alt += 0.25)
                Assert.AreEqual(Coords.RefractionDeg(alt), SkyMath.RefractionDeg((float)alt), 2e-5, "alt " + alt);
            Assert.AreEqual(0f, SkyMath.RefractionDeg(-1.5f));
            Assert.AreEqual(0.0, Coords.RefractionDeg(-1.5));
        }

        private SkySnapshot At(string locId, DateTime local)
        {
            _root.Progress.LocationId = locId;
            _root.Progress.JdUt = _root.CurrentLocation.LocalToJdUt(local);
            _root.RebuildSnapshot();
            return _root.Snapshot;
        }

        private StarFieldRenderer Field(SkySnapshot s)
        {
            var f = Make("StarField").AddComponent<StarFieldRenderer>();
            f.Build(_root.Catalog);
            f.Orient(s.JdUt, s.Location);
            f.SetExtinction(s.Location); // as SkyRig.Apply: the drawn rule and SkyQuery share the extinction
            return f;
        }

        private static readonly DateTime Evening = new DateTime(2026, 12, 15, 21, 0, 0);
        private static readonly DateTime Night = new DateTime(2026, 12, 16, 2, 30, 0);

        [Test]
        public void StarDirectionsMatchCore()
        {
            var s = At("istanbul_street", Evening);
            var f = Field(s);
            var stars = _root.Catalog.Stars;
            var byId = new Dictionary<string, SkyBody>();
            foreach (var b in s.Bodies) if (b.Type == BodyType.Star) byId[b.Id] = b;

            // The 5 brightest stars above 20 degrees: rendered direction (mesh transform + shader refraction) vs Core.
            var order = new List<int>();
            for (int i = 0; i < stars.Count; i++) order.Add(i);
            order.Sort((a, b) => stars[a].VMag.CompareTo(stars[b].VMag));
            int checkedBright = 0;
            foreach (int i in order)
            {
                var body = byId["hr:" + stars[i].Hr];
                if (body.Horizontal.AltDeg <= 20.0) continue;
                double err = Coords.SeparationDeg(SkyMath.ToHorizontal(f.RenderedDirection(i)), body.Horizontal);
                Debug.Log(string.Format("HR {0} V={1:F2} alt {2:F2} az {3:F2}: error {4:F5} deg",
                    stars[i].Hr, stars[i].VMag, body.Horizontal.AltDeg, body.Horizontal.AzDeg, err));
                Assert.Less(err, 0.05, "HR " + stars[i].Hr);
                if (++checkedBright == 5) break;
            }
            Assert.AreEqual(5, checkedBright);

            // Every star, three skies: < 0.05 deg above 20 degrees, < 0.6 deg anywhere above the horizon.
            foreach (var snap in new[] { s, At("istanbul_street", Night), At("alqueva", Evening) })
            {
                f.Orient(snap.JdUt, snap.Location);
                byId.Clear();
                foreach (var b in snap.Bodies) if (b.Type == BodyType.Star) byId[b.Id] = b;
                double maxHigh = 0, maxLow = 0;
                for (int i = 0; i < stars.Count; i++)
                {
                    var body = byId["hr:" + stars[i].Hr];
                    if (body.Horizontal.AltDeg <= 0.0) continue;
                    double err = Coords.SeparationDeg(SkyMath.ToHorizontal(f.RenderedDirection(i)), body.Horizontal);
                    if (body.Horizontal.AltDeg > 20.0) maxHigh = Math.Max(maxHigh, err); else maxLow = Math.Max(maxLow, err);
                }
                Debug.Log(string.Format("All stars at JD {0:F4}: max error above 20 deg {1:F5}, 0-20 deg {2:F5}", snap.JdUt, maxHigh, maxLow));
                Assert.Less(maxHigh, 0.05);
                Assert.Less(maxLow, 0.6);
            }
        }

        [TestCase("istanbul_street", 21, 3.0)]
        [TestCase("istanbul_street", 2, 3.0)]
        [TestCase("alqueva", 21, 6.4)]
        public void VisibleStarCountMatchesSkyQuery(string locId, int hour, double limit)
        {
            var s = At(locId, hour >= 12 ? Evening : Night);
            var f = Field(s);
            int drawn = f.CountDrawn(s.Location, limit);
            int expected = 0;
            foreach (var b in s.Bodies) if (b.Type == BodyType.Star && SkyQuery.IsVisible(s, b, limit)) expected++;
            Debug.Log(string.Format("{0} {1:00}h limit {2}: drawn {3}, SkyQuery.IsVisible {4}", locId, hour, limit, drawn, expected));
            Assert.Greater(expected, 10);
            Assert.LessOrEqual(Math.Abs(drawn - expected), 0.05 * expected);
        }

        [Test]
        public void LookControllerClampsWrapsAndPointsWhereItSays()
        {
            var look = Make("Cam").AddComponent<LookController>();
            look.SetAim(new Horizontal(120.0, 370.0));
            Assert.AreEqual(90.0, look.CurrentAim.AltDeg, 1e-4);
            Assert.AreEqual(10.0, look.CurrentAim.AzDeg, 1e-4);
            look.SetAim(new Horizontal(-60.0, -30.0));
            Assert.AreEqual(-45.0, look.CurrentAim.AltDeg, 1e-4); // low enough to see the telescope beside you
            Assert.AreEqual(330.0, look.CurrentAim.AzDeg, 1e-4);

            foreach (var aim in new[] { new Horizontal(0, 0), new Horizontal(0, 90), new Horizontal(30, 180), new Horizontal(45, 250) })
            {
                look.SetAim(aim);
                Assert.Less(Vector3.Angle(look.transform.forward, SkyMath.ToUnity(aim)), 0.01f, aim.AltDeg + "/" + aim.AzDeg);
            }
        }

        [Test]
        public void PhaseLightDirection()
        {
            var body = new Vector3(0, 0, 1);
            var sun = new Vector3(1, 0, 0);
            Assert.Less(Vector3.Angle(SolarSystemRenderer.LightDirection(body, sun, 1.0), -body), 0.1f);  // full: lit face toward us
            Assert.Less(Vector3.Angle(SolarSystemRenderer.LightDirection(body, sun, 0.0), body), 0.1f);   // new
            Assert.Less(Vector3.Angle(SolarSystemRenderer.LightDirection(body, sun, 0.5), sun), 0.1f);    // quarter: lit from the Sun's side
        }

        [Test]
        public void MoonIsLitFromTheSunSideAtStart()
        {
            var s = At("istanbul_street", Evening);
            var moon = SkyMath.ToUnity(s.Moon.Horizontal);
            var sun = SkyMath.ToUnity(s.Sun.Horizontal);
            var l = SolarSystemRenderer.LightDirection(moon, sun, s.Moon.IlluminatedFraction);
            // Projected on the sky around the Moon, the light points toward the Sun.
            Vector3 lp = Vector3.ProjectOnPlane(l, moon), sp = Vector3.ProjectOnPlane(sun, moon);
            Assert.Less(Vector3.Angle(lp, sp), 1f);
        }

        [Test]
        public void BvColours()
        {
            var blue = SkyMath.BvToColor(-0.03);  // Rigel
            var red = SkyMath.BvToColor(1.85);    // Betelgeuse
            var sunlike = SkyMath.BvToColor(0.65);
            Assert.Greater(blue.b, blue.r);
            Assert.Greater(red.r, red.b + 0.3f);
            Assert.AreEqual(1f, sunlike.r, 1e-4);
            Assert.Greater(sunlike.b, 0.7f);
        }
    }
}
