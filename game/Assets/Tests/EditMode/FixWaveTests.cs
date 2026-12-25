using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using StarDiscovery.Core;
using StarDiscovery.Game;
using StarDiscovery.Game.Sky;
using StarDiscovery.Game.Telescope;
using StarDiscovery.Game.UI;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UIElements;

namespace StarDiscovery.Tests
{
    /// <summary>
    /// Plan 3 final fix wave, the game side: a click on the HUD is never a click on the sky, the Almanac has no "Go" in
    /// Live sky, Live sky warms the real satellites off the main thread, the corona stays off while a ring of the Sun
    /// shows, and the telescope's reflections follow the eclipse-darkened light.
    /// </summary>
    public class FixWaveTests
    {
        private readonly List<GameObject> _gos = new List<GameObject>();
        private readonly List<UnityEngine.Object> _assets = new List<UnityEngine.Object>();
        private string _save, _dir, _previous;
        private GameRoot _root;

        private sealed class OnePointSource : ISatelliteSource
        {
            public SatellitePoint Point;
            public void Fill(double jdUt, Location loc, double nelm, List<SatellitePoint> into) { into.Clear(); into.Add(Point); }
        }

        [SetUp]
        public void SetUp()
        {
            _previous = EditorSceneManager.GetActiveScene().path;
            UiScreens.Reset();
            UiPointer.Reset();
            _save = Path.Combine(Path.GetTempPath(), "sd_fix_" + Guid.NewGuid().ToString("N") + ".json");
            _dir = Path.Combine(Path.GetTempPath(), "sd_fix_tle_" + Guid.NewGuid().ToString("N"));
        }

        [TearDown]
        public void TearDown()
        {
            if (_root != null && _root.IsLive) _root.Live.Leave();
            UiScreens.Reset();
            UiPointer.Reset();
            foreach (var g in _gos) if (g != null) UnityEngine.Object.DestroyImmediate(g);
            _gos.Clear();
            foreach (var a in _assets) if (a != null) UnityEngine.Object.DestroyImmediate(a);
            _assets.Clear();
            foreach (var f in Directory.GetFiles(Path.GetDirectoryName(_save), Path.GetFileName(_save) + "*")) File.Delete(f);
            if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
            if (!string.IsNullOrEmpty(_previous) && EditorSceneManager.GetActiveScene().path != _previous)
                EditorSceneManager.OpenScene(_previous, OpenSceneMode.Single);
        }

        private GameObject Make(string name) { var g = new GameObject(name); _gos.Add(g); return g; }

        private void Boot(string locationId = "alqueva")
        {
            var go = Make("GameRoot");
            go.AddComponent<GameClock>();
            _root = go.AddComponent<GameRoot>();
            _root.SavePath = _save;
            _root.Boot();
            _root.EnsureReady();
            _root.Progress.LocationId = locationId;
            _root.Progress.JdUt = AstroTime.JulianDay(new DateTime(2026, 12, 15, 21, 0, 0, DateTimeKind.Utc));
            _root.RebuildSnapshot();
        }

        /// <summary>A UIDocument on a panel of its own (a copy of the game's panel settings: nothing else drawn in it).</summary>
        private UIDocument Doc(string uxml, PanelSettings panel)
        {
            var go = Make(uxml);
            var doc = go.AddComponent<UIDocument>();
            doc.panelSettings = panel;
            doc.visualTreeAsset = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>("Assets/UI/" + uxml + ".uxml");
            go.SetActive(false);
            go.SetActive(true); // edit mode: builds the tree now
            Assert.IsNotNull(doc.rootVisualElement.panel, uxml + " has a panel");
            return doc;
        }

        /// <summary>The screen point (pixels, origin bottom left) of a panel point: RuntimePanelUtils.ScreenToPanel inverted.</summary>
        private static Vector2 ToScreen(IPanel panel, Vector2 panelPos)
        {
            Vector2 o = RuntimePanelUtils.ScreenToPanel(panel, Vector2.zero);
            Vector2 k = RuntimePanelUtils.ScreenToPanel(panel, new Vector2(1000f, 1000f)) - o;
            Vector2 top = new Vector2((panelPos.x - o.x) * 1000f / k.x, (panelPos.y - o.y) * 1000f / k.y);
            return new Vector2(top.x, Screen.height - top.y);
        }

        /// <summary>
        /// A click on a HUD element with a satellite right under it logs nothing (a button, and any other element that
        /// takes the pointer); the same click with the HUD gone logs the satellite. The telescope HUD's walk-up check
        /// sees the same elements.
        /// </summary>
        [Test]
        public void HudClick_WithASatelliteUnderIt_LogsNothing()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            Boot();
            var panel = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<PanelSettings>("Assets/UI/GamePanel.asset"));
            _assets.Add(panel);
            var hudDoc = Doc("Hud", panel);
            var hud = hudDoc.gameObject.AddComponent<Hud>();
            hud.Configure(hudDoc); // edit mode: what OnEnable does in Play (tracked by UiPointer)
            var thDoc = Doc("TelescopeHud", panel);
            var th = thDoc.gameObject.AddComponent<TelescopeHud>();
            th.Configure(thDoc);

            var camGo = Make("Camera");
            var cam = camGo.AddComponent<Camera>();
            var look = camGo.AddComponent<LookController>();
            look.SetAim(new Horizontal(35.0, 180.0));
            look.ApplyRotation();
            var rig = Make("Sky").AddComponent<SkyRig>();
            rig.Configure(look, null, null, null, null);
            var sgo = Make("Satellites");
            sgo.AddComponent<MeshFilter>();
            sgo.AddComponent<MeshRenderer>().sharedMaterial = AssetDatabase.LoadAssetAtPath<Material>("Assets/Art/Materials/Mat_Satellite.mat");
            var sr = sgo.AddComponent<SatelliteRenderer>();
            var src = new OnePointSource();
            sr.Source = src;
            rig.SetSatellites(sr);
            var card = Make("Card").AddComponent<CongratsCard>();
            UiScreens.Register(CongratsCard.Id, card);

            var root = hudDoc.rootVisualElement;
            var button = root.Q<Button>("night");
            var p = root.panel;
            p.Pick(Vector2.zero); // lays the panel out (edit mode: no frame did yet)
            Vector2 at = ToScreen(p, button.worldBound.center);
            Assert.AreSame(button, p.Pick(button.worldBound.center), "the button is what the pointer is on");
            Assert.AreEqual(Screen.height, cam.pixelHeight, "screen and camera agree (as in the game)");
            var ray = cam.ScreenPointToRay(at);
            var drawn = SkyMath.ToHorizontal(ray.direction);
            Assert.Greater(drawn.AltDeg, 5.0, "the button is over the sky");
            src.Point = new SatellitePoint
            {
                LogId = "satellite:test", Name = "Test-1", Kind = SatelliteKind.Medium, Lit = 1, Mag = 2,
                Pos = new Horizontal(drawn.AltDeg - Coords.RefractionDeg(drawn.AltDeg), drawn.AzDeg),
            };
            double jd = _root.NowJdUt;
            sr.Apply(_root.Snapshot, jd, null, true);
            Assert.IsTrue(sr.Nearest(drawn, out _, out double d) && d < 0.5, "the satellite is right under the button");

            var prog = _root.Progress;
            Assert.IsTrue(UiPointer.Over(at), "on the HUD");
            Assert.IsTrue(th.PointerOverUi(at), "the walk-up click sees it too");
            Assert.IsNull(rig.ClickAt(at), "a HUD click");
            Assert.IsFalse(prog.Logbook.Events.Any(e => e.Id == "satellite:test"));
            Assert.IsFalse(prog.KnownWords.Contains(EventWords.Satellite));

            // any element that takes the pointer, not only buttons
            var plain = new VisualElement { pickingMode = PickingMode.Position };
            plain.style.position = Position.Absolute;
            plain.style.left = 20; plain.style.top = 300; plain.style.width = 120; plain.style.height = 40;
            root.Add(plain);
            p.Pick(Vector2.zero); // layout again
            Vector2 atPlain = ToScreen(p, new Vector2(80, 320));
            Assert.AreSame(plain, p.Pick(new Vector2(80, 320)));
            Assert.IsTrue(UiPointer.Over(atPlain), "a plain HUD element");
            Assert.IsTrue(th.PointerOverUi(atPlain));
            Assert.IsFalse(UiPointer.Over(ToScreen(p, new Vector2(80, 500))), "the open sky beside it");
            Assert.IsFalse(th.PointerOverUi(ToScreen(p, new Vector2(80, 500))));

            // control: the HUD gone, the same click takes the satellite
            hudDoc.gameObject.SetActive(false);
            thDoc.gameObject.SetActive(false);
            Assert.IsFalse(UiPointer.Over(at));
            sr.Apply(_root.Snapshot, jd, null, true);
            var res = rig.ClickAt(at);
            Assert.IsNotNull(res, "without the HUD the click is on the sky");
            Assert.AreEqual("satellite:test", res.Entry.Id);
        }

        [Test]
        public void Almanac_NoGoInLiveSky()
        {
            Boot("istanbul_street");
            _root.Progress.Owned.Add(Hud.AlmanacItemId);
            var screen = Make("Almanac").AddComponent<AlmanacScreen>();
            UiScreens.Register(AlmanacScreen.Id, screen);
            var e = new AlmanacEntry { Title = "Partial solar eclipse", JdUt = _root.NowJdUt + 30, LogJdUt = _root.NowJdUt + 30.01, Line = "x" };
            Assert.AreEqual(AlmanacScreen.GoText, AlmanacScreen.Action(e, _root.NowJdUt));
            Assert.AreEqual("", AlmanacScreen.Action(e, _root.NowJdUt, true), "Live sky: no Go");
            Assert.AreEqual(AlmanacScreen.SoonText, AlmanacScreen.Action(e, e.LogJdUt - 0.01, true), "Soon and Now still say when");
            Assert.AreEqual(AlmanacScreen.SoonText, AlmanacScreen.Action(e, e.JdUt + 0.001), "Soon: before it can be logged");
            Assert.AreEqual(AlmanacScreen.NowText, AlmanacScreen.Action(e, e.LogJdUt), "Now: once it can");

            // career: Go jumps to 30 min before the loggable part
            screen.Open(null);
            Assert.IsTrue(screen.Entries.Count > 0);
            int i = 0;
            var target = screen.Entries[i].LogJdUt - AlmanacScreen.LeadDays;
            Assert.IsTrue(screen.Go(i));
            Assert.AreEqual(target, _root.Progress.JdUt, 1e-6);

            // Live sky: no jump
            var now = new DateTime(2026, 12, 15, 19, 0, 0, DateTimeKind.Utc);
            _root.Live.UtcNow = () => now;
            _root.Live.UtcOffsetHours = () => 3.0;
            _root.Live.LoadScenes = false;
            _root.Satellites.Folder = _dir;
            _root.Satellites.Fetcher = new NoNet();
            Assert.IsTrue(LiveSky.SetSpot(_root.Progress, 41.0263, 28.9741, SkyChoice.Suburb, now));
            Assert.IsTrue(_root.Live.Enter());
            screen.Open(null);
            Assert.IsTrue(screen.IsOpen);
            double career = _root.Progress.JdUt;
            Assert.IsFalse(screen.Go(0), "no Go in Live sky");
            Assert.AreEqual(career, _root.Progress.JdUt, 0.0);
        }

        private sealed class NoNet : ITleFetcher
        {
            public int Calls;
            public void Fetch(string url, Action<string> done) { Calls++; done(null); }
        }

        private const string IssText =
            "ISS (ZARYA)\n" +
            "1 25544U 98067A   08264.51782528 -.00002182  00000-0 -11606-4 0  2927\n" +
            "2 25544  51.6416 247.4627 0006703 130.5360 325.0288 15.72125391563537\n";

        /// <summary>
        /// Entering Live sky starts the real-satellite build on a worker (parse, orbits and the first sweep for the spot
        /// and now); the renderer never waits for it and gets the primed source once it is ready.
        /// </summary>
        [Test]
        public void LiveSkyEnter_WarmsTheRealSatellites()
        {
            Boot();
            var now = new DateTime(2008, 9, 20, 19, 0, 0, DateTimeKind.Utc); // the test TLE's epoch week
            _root.Live.UtcNow = () => now;
            _root.Live.UtcOffsetHours = () => 3.0;
            _root.Live.LoadScenes = false;
            var cache = _root.Satellites;
            cache.Folder = _dir;
            cache.Fetcher = new NoNet();
            cache.Background = true;
            foreach (var g in SatelliteFeed.Groups) Assert.IsTrue(cache.Feed.Accept(g, IssText, now)); // a cache from earlier
            Assert.IsTrue(LiveSky.SetSpot(_root.Progress, 41.0263, 28.9741, SkyChoice.Suburb, now));
            Assert.IsTrue(_root.Live.Enter());
            Assert.IsTrue(cache.Feed.Building, "the build started on Enter");
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var first = cache.LiveSource as RealSatelliteSource;
            sw.Stop();
            Assert.IsNotNull(first);
            Assert.Less(sw.Elapsed.TotalMilliseconds, 20.0, "the renderer does not wait");
            Assert.IsTrue(cache.Feed.WaitForBackground(10000));
            var src = cache.LiveSource as RealSatelliteSource;
            Assert.AreEqual(1, src.Count);
            Assert.AreEqual(1, src.FullSweeps, "primed for the spot and now on the worker");
            var pts = new List<SatellitePoint>();
            src.Fill(_root.NowJdUt, _root.CurrentLocation, 6.0, pts);
            Assert.AreEqual(1, src.FullSweeps, "the first Live frame does not sweep everything");
        }

        /// <summary>
        /// The corona stays off while any ring of the Sun's surface shows: a near-hybrid annular (the Moon 0.015 %
        /// smaller, centred: 99.97 % covered, past the corona's fade-in share) shows none; a total eclipse does.
        /// </summary>
        [Test]
        public void Corona_OffWhileARingShows_NearHybridAnnular()
        {
            const double sun = 0.00465;
            var ring = new SolarDiscs(0.0, sun, sun * 0.99985);
            Assert.Greater(ring.Obscuration, SolarSystemRenderer.CoronaFromObscuration, "past the fade-in share");
            Assert.Greater(SolarSystemRenderer.CoronaWeight(ring.Obscuration), 0f, "by share alone it would show");
            Assert.AreEqual(0f, SolarSystemRenderer.CoronaWeight(ring), "a ring shows: no corona");
            Assert.AreEqual(0f, SolarSystemRenderer.CoronaWeight(new SolarDiscs(sun * 0.00001, sun, sun * 0.99985)));
            var total = new SolarDiscs(0.0, sun, sun * 1.0001);
            Assert.AreEqual(1f, SolarSystemRenderer.CoronaWeight(total));
            Assert.IsTrue(total.Total);
            // the real annular of 2027-02-06 from Accra: never a corona
            var accra = new Location { Id = "acc", LatDeg = 5.56, LonDegEast = -0.20 };
            var e = Eclipses.SolarBetween(AstroTime.JulianDay(2027, 2, 6), AstroTime.JulianDay(2027, 2, 7), accra)[0];
            for (double t = e.StartJdUt; t <= e.EndJdUt; t += 30.0 / 86400.0)
                Assert.AreEqual(0f, SolarSystemRenderer.CoronaWeight(Eclipses.SolarDiscsAt(t, accra)));
        }

        /// <summary>The reflection probe captures the eclipse-darkened light (LightAltDeg), not the Sun's true altitude.</summary>
        [Test]
        public void Reflections_FollowTheEclipseLight()
        {
            var luxor = new Location { Id = "luxor", LatDeg = 25.69, LonDegEast = 32.64, BaseNelm = 6, SeeingArcsec = 2, HorizonMaskDeg = new double[36], StreetlightAzDeg = new double[0] };
            var e = Eclipses.SolarBetween(AstroTime.JulianDay(2027, 8, 2), AstroTime.JulianDay(2027, 8, 3), luxor)[0];
            var cat = StarCatalog.LoadCsv(new StringReader("hr,ra,dec,vmag,bv\n"));
            var s = new SkyModel(cat).At(e.MaxJdUt, luxor);
            Assert.Greater(s.Sun.Horizontal.AltDeg, 60.0);
            Assert.AreEqual(EclipseLight.TotalityAltDeg, TelescopeReflections.LightAltDeg(s), 1e-4, "totality lights the metal as dusk");
            float light = TelescopeReflections.LightAltDeg(s);
            Assert.IsTrue(TelescopeReflections.SunMovedEnough((float)s.Sun.Horizontal.AltDeg, light), "rendered at the true Sun: re-rendered");
            var before = new SkyModel(cat).At(e.MaxJdUt - 1.0 / 24, luxor);
            Assert.AreEqual((float)before.Sun.Horizontal.AltDeg, TelescopeReflections.LightAltDeg(before), 1e-4, "an hour before: the day as it is");
        }
    }
}
