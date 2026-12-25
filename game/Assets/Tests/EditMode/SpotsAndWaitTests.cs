using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using StarDiscovery.Core;
using StarDiscovery.Game;
using StarDiscovery.Game.Telescope;
using StarDiscovery.Game.UI;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UIElements;

namespace StarDiscovery.Tests
{
    /// <summary>
    /// Plan 4 Task 2: saved telescope spots (P saves, Go swings there and walks up, moved-on and not-up messages) and
    /// "Wait until…" (jumps forward, off in Live sky), with no per-frame allocation. Temp saves only.
    /// </summary>
    public class SpotsAndWaitTests
    {
        private readonly List<GameObject> _gos = new List<GameObject>();
        private readonly List<string> _notices = new List<string>();
        private int _savedEvents;
        private string _save, _previous;
        private bool _openedScene;
        private GameRoot _root;
        private LookController _look;
        private TelescopeController _tc;
        private readonly List<UnityEngine.Object> _assets = new List<UnityEngine.Object>();
        private PanelSettings _panel;

        private static readonly DateTime Evening = new DateTime(2026, 12, 15, 21, 0, 0);
        private static readonly DateTime Night = new DateTime(2026, 12, 16, 2, 30, 0);

        [SetUp]
        public void SetUp()
        {
            _previous = EditorSceneManager.GetActiveScene().path;
            _openedScene = false;
            UiScreens.Reset();
            UiScreens.Notice += OnNotice;
            GuideHooks.Raised += OnRaised;
            _save = Path.Combine(Path.GetTempPath(), "sd_spots_" + Guid.NewGuid().ToString("N") + ".json");
        }

        [TearDown]
        public void TearDown()
        {
            UiScreens.Notice -= OnNotice;
            GuideHooks.Raised -= OnRaised;
            UiScreens.Reset();
            GameControls.Fake = null;
            foreach (var g in _gos) if (g != null) UnityEngine.Object.DestroyImmediate(g);
            _gos.Clear();
            foreach (var a in _assets) if (a != null) UnityEngine.Object.DestroyImmediate(a);
            _assets.Clear();
            _panel = null;
            _notices.Clear();
            _savedEvents = 0;
            foreach (var f in Directory.GetFiles(Path.GetDirectoryName(_save), Path.GetFileName(_save) + "*")) File.Delete(f);
            if (_openedScene && !string.IsNullOrEmpty(_previous)) EditorSceneManager.OpenScene(_previous, OpenSceneMode.Single);
        }

        private void OnNotice(string t) => _notices.Add(t);
        private void OnRaised(GuideEvent e) { if (e == GuideEvent.SavedSpot) _savedEvents++; }

        private GameObject Make(string name) { var g = new GameObject(name); _gos.Add(g); return g; }

        /// <summary>A GameRoot on a temp save, a look and a telescope without a walk-up (the view switches at once).</summary>
        private void Boot()
        {
            var go = Make("GameRoot");
            go.AddComponent<GameClock>();
            _root = go.AddComponent<GameRoot>();
            _root.SavePath = _save;
            _root.Boot();
            _root.EnsureReady();
            TelescopeTests.FocusAll(_root.Progress);
            _root.Progress.SeenFlipTip = true;
            _look = Make("Cam").AddComponent<LookController>();
            _tc = Make("Telescope").AddComponent<TelescopeController>();
            _tc.Configure(_look, null, Make("Judge").AddComponent<JudgePanel>(), null);
            _tc.Root = _root;
        }

        private SkySnapshot At(DateTime local)
        {
            _root.Progress.LocationId = "istanbul_street";
            _root.Progress.JdUt = _root.CurrentLocation.LocalToJdUt(local);
            _root.RebuildSnapshot();
            return _root.Snapshot;
        }

        private Location Loc => _root.CurrentLocation;

        private static SkyBody Find(SkySnapshot s, string id) => s.Bodies.First(b => b.Id == id);

        private static double Sep(Horizontal a, Horizontal b) => Coords.SeparationDeg(a, b);

        private bool UpHere(Horizontal h, double margin) => h.AltDeg > Math.Max(0.0, Loc.MaskAltAt(h.AzDeg)) + margin;

        // ---- saved spots ----

        [Test]
        public void SaveSpotFromTelescope()
        {
            Boot();
            var s = At(Night);
            var p = _root.Progress;
            Assert.AreEqual(0, p.SavedSpots.Count);

            Assert.IsNull(_tc.SaveSpot(), "naked eye: no spot");
            Assert.AreEqual(TelescopeController.SpotNeedsScopeMessage, _tc.LastToast);
            Assert.AreEqual(0, p.SavedSpots.Count);

            var sirius = Find(s, "hr:2491").Horizontal;
            Assert.IsTrue(UpHere(sirius, 6.0), "Sirius well clear of the roofs at 02:30: " + sirius.AltDeg);
            var aim = new Horizontal(sirius.AltDeg + 1.0, sirius.AzDeg);
            _tc.SetMode(TelescopeMode.Finder);
            _tc.SetAim(aim);

            Assert.IsFalse(p.KnownNames.Contains("Sirius"));
            var a = _tc.SaveSpot();
            Assert.IsNotNull(a);
            Assert.AreEqual(SpotKind.Sky, a.Kind);
            Assert.AreEqual("istanbul_street", a.LocationId);
            Assert.AreEqual(s.JdUt, a.SavedJdUt, 1e-9);
            StringAssert.DoesNotContain("Sirius", a.Name, "a name not learned yet is never given away");
            Assert.AreEqual(TelescopeController.SpotSavedMessage(a.Name), _tc.LastToast);

            p.KnownNames.Add("Sirius");
            _tc.SetMode(TelescopeMode.Eyepiece);
            var b = _tc.SaveSpot();
            Assert.AreEqual("Near Sirius", b.Name);
            Assert.AreEqual("Spot saved: Near Sirius.", _tc.LastToast);

            Assert.AreEqual(2, _savedEvents, "the guide hears every save");
            CollectionAssert.AreEqual(new[] { a, b }, p.SavedSpots);
            // where it points, as a fixed place among the stars: resolved now it is the aim again
            var r = SavedSpots.Resolve(b, _root.NowJdUt, Loc);
            Assert.IsTrue(r.Up);
            Assert.Less(Sep(r.Aim, aim), 0.01);

            // saved to disk at once
            var back = SaveGame.FromJson(File.ReadAllText(_save));
            CollectionAssert.AreEqual(new[] { a.Name, "Near Sirius" }, back.SavedSpots.Select(x => x.Name));

            // full: 30 at most
            while (p.SavedSpots.Count < SavedSpots.Max) SavedSpots.Add(p.SavedSpots, new SavedSpot { Name = "x", LocationId = "istanbul_street" });
            Assert.IsNull(_tc.SaveSpot());
            Assert.AreEqual(TelescopeController.SpotsFullMessage, _tc.LastToast);
            Assert.AreEqual(SavedSpots.Max, p.SavedSpots.Count);
            Assert.AreEqual(2, _savedEvents);
        }

        [Test]
        public void GoToSpotSlewsAndOpensScope()
        {
            // The saved street scene with its 3D telescope: from the naked eye the tube turns while the player walks up.
            _openedScene = true;
            EditorSceneManager.OpenScene("Assets/Scenes/Loc_istanbul_street.unity", OpenSceneMode.Single);
            var tc = UnityEngine.Object.FindFirstObjectByType<TelescopeController>();
            var rig = UnityEngine.Object.FindFirstObjectByType<TelescopeRig>();
            Assert.IsNotNull(tc);
            Assert.IsNotNull(rig);
            var look = tc.Look;
            var go = Make("GameRoot");
            go.AddComponent<GameClock>();
            _root = go.AddComponent<GameRoot>();
            _root.SavePath = _save;
            _root.Boot();
            TelescopeTests.FocusAll(_root.Progress);
            _root.Progress.SeenFlipTip = true;
            tc.Root = _root;
            var ap = tc.EnsureApproach(rig);
            var start = new Horizontal(30.0, 180.0);
            look.SetAim(start);
            tc.SetAim(start);
            rig.Sync();
            rig.Settle();

            var target = new Horizontal(60.0, 220.0);
            Assert.IsTrue(UpHere(target, 5.0));
            var spot = SavedSpots.Make(target, _root.NowJdUt, Loc, _root.Snapshot);
            Assert.IsTrue(tc.GoToSpot(spot));
            Assert.IsTrue(ap.Moving, "walks up to the telescope");
            Assert.AreEqual(TelescopeMode.NakedEye, tc.Mode, "still walking");
            Assert.Less(Sep(tc.ScopeAim, target), 0.01, "the telescope is sent to the spot");
            Assert.Greater(ap.Duration, ScopeApproach.ApproachSeconds, "the walk waits for the tube to turn");
            const float dt = 1f / 60f;
            float t = 0f;
            rig.Sync(); rig.Tick(dt); ap.Tick(dt); t += dt;
            Assert.Greater(Sep(rig.CurrentAim, start), 0.1, "the tube is turning");
            Assert.Greater(Sep(rig.CurrentAim, target), 1.0, "at its own rate, not in one jump");
            Assert.LessOrEqual(Sep(rig.CurrentAim, start), TelescopeRig.TurnDegPerSecond * dt * 1.5);
            for (; ap.Moving && t < 10f; t += dt) { rig.Sync(); rig.Tick(dt); ap.Tick(dt); }
            Assert.IsFalse(ap.Moving);
            Assert.AreNotEqual(TelescopeMode.NakedEye, tc.Mode, "looking through the telescope");
            Assert.Less(Sep(tc.Aim, target), 0.01, "aimed at the spot");
            Assert.Less(Sep(rig.CurrentAim, target), ScopeApproach.TurnToleranceDeg + 0.05, "the tube got there");

            // In the telescope: it swings at the tube's rate to the next spot.
            var next = new Horizontal(75.0, 100.0);
            Assert.IsTrue(UpHere(next, 5.0));
            var spot2 = SavedSpots.Make(next, _root.NowJdUt, Loc, _root.Snapshot);
            var from = tc.Aim;
            Assert.IsTrue(tc.GoToSpot(spot2));
            Assert.IsTrue(tc.Swinging);
            tc.TickSwing(0.1f);
            double moved = Sep(tc.Aim, from);
            Assert.Greater(moved, 1.0, "swinging");
            Assert.LessOrEqual(moved, TelescopeRig.TurnDegPerSecond * 0.1 * 1.05, "at most the tube's turn rate");
            for (int i = 0; i < 600 && tc.Swinging; i++) tc.TickSwing(dt);
            Assert.IsFalse(tc.Swinging);
            Assert.Less(Sep(tc.Aim, next), 0.01, "there");
        }

        /// <summary>A local time on 15/16 Dec 2026 when the Moon is well above the roofs now and an hour later.</summary>
        private DateTime MoonUpForAnHour()
        {
            for (var t = new DateTime(2026, 12, 15, 17, 0, 0); t < new DateTime(2026, 12, 16, 12, 0, 0); t = t.AddMinutes(30))
            {
                var a = At(t).Moon.Horizontal;
                var b = At(t.AddHours(1)).Moon.Horizontal;
                if (UpHere(a, 8.0) && UpHere(b, 8.0) && _root.Snapshot.Sun.Horizontal.AltDeg < 0) return t;
            }
            Assert.Fail("no Moon over the roofs");
            return default;
        }

        [Test]
        public void GoToMovedBodyShowsMessage()
        {
            Boot();
            var t = MoonUpForAnHour();
            var s = At(t);
            var moonThen = s.Moon.Horizontal;
            var spot = SavedSpots.Make(moonThen, s.JdUt, Loc, s, id => UiText.KnownBodyName(id, _root.Progress, _root.Content));
            Assert.AreEqual("moon", spot.BodyIdAtSave);
            StringAssert.StartsWith("Moon (", spot.Name);
            _root.Progress.SavedSpots.Add(spot);

            _root.Clock.AdvanceHours(1);
            var r = SavedSpots.Resolve(spot, _root.NowJdUt, Loc);
            Assert.IsTrue(r.Up);
            Assert.AreEqual(SavedSpots.MoonMovedText, r.Message);

            // From the naked eye without a walk-up: the view opens at once and swings from the look to the fixed place.
            _look.SetAim(new Horizontal(30.0, 180.0));
            Assert.IsTrue(_tc.GoToSpot(spot));
            Assert.AreEqual("The Moon has moved on.", _tc.LastToast);
            Assert.AreNotEqual(TelescopeMode.NakedEye, _tc.Mode);
            Assert.IsTrue(_tc.Swinging);
            for (int i = 0; i < 600 && _tc.Swinging; i++) _tc.TickSwing(1f / 60f);
            Assert.Less(Sep(_tc.Aim, r.Aim), 0.01, "still goes to the fixed place");
            var moonNow = _root.Snapshot.Moon.Horizontal;
            Assert.Greater(Sep(_tc.Aim, moonNow), SavedSpots.MovedOnDeg, "not following the Moon");

            // The spots screen says so too, and Go works from there.
            var screen = Make("Spots").AddComponent<SavedSpotsScreen>();
            screen.Controller = _tc;
            UiScreens.Register(SavedSpotsScreen.Id, screen);
            UiScreens.Open(SavedSpotsScreen.Id);
            Assert.IsTrue(screen.IsOpen);
            Assert.AreEqual(SavedSpots.MoonMovedText, screen.Rows[0].State);
            Assert.IsTrue(screen.Rows[0].Up);
            Assert.IsTrue(screen.Go(0));
            Assert.IsFalse(screen.IsOpen, "Go closes the list");
        }

        [Test]
        public void NotUpNowMessage()
        {
            Boot();
            var s = At(Evening);
            var aim = new Horizontal(60.0, 180.0);
            Assert.IsTrue(UpHere(aim, 5.0));
            var spot = SavedSpots.Make(aim, s.JdUt, Loc, s);
            var away = SavedSpots.Make(aim, s.JdUt, Loc, s);
            away.LocationId = "alqueva";
            _root.Progress.SavedSpots.Add(spot);
            _root.Progress.SavedSpots.Add(away);
            Assert.AreEqual(SavedSpots.OtherPlaceText, SavedSpots.Resolve(away, s.JdUt, Loc).Message);

            _root.Clock.AdvanceHours(12); // the same place among the stars is now under the ground
            var look = new Horizontal(20.0, 90.0);
            _look.SetAim(look);
            var scopeBefore = _tc.ScopeAim;
            Assert.IsFalse(_tc.GoToSpot(spot));
            Assert.AreEqual("Not up now.", _tc.LastToast);
            Assert.AreEqual(TelescopeMode.NakedEye, _tc.Mode, "nothing opens");
            Assert.IsFalse(_tc.Swinging);
            Assert.Less(Sep(_tc.ScopeAim, scopeBefore), 1e-9, "the telescope stays put");
            Assert.Less(Sep(_look.CurrentAim, look), 1e-4);

            Assert.IsFalse(_tc.GoToSpot(away));
            Assert.AreEqual("Saved at another place.", _tc.LastToast);

            var screen = Make("Spots").AddComponent<SavedSpotsScreen>();
            screen.Controller = _tc;
            UiScreens.Register(SavedSpotsScreen.Id, screen);
            UiScreens.Open(SavedSpotsScreen.Id);
            Assert.AreEqual(2, screen.Rows.Count);
            Assert.IsFalse(screen.Rows[0].Up);
            Assert.AreEqual("Not up now.", screen.Rows[0].State);
            Assert.AreEqual("Saved at another place.", screen.Rows[1].State);
            Assert.IsFalse(screen.Go(0), "no Go while it is not up");
            Assert.IsTrue(screen.IsOpen, "the list stays");

            // rename and delete save at once
            Assert.IsTrue(screen.Rename(0, "  My patch  "));
            Assert.AreEqual("My patch", spot.Name);
            Assert.IsTrue(screen.Delete(1));
            var back = SaveGame.FromJson(File.ReadAllText(_save));
            CollectionAssert.AreEqual(new[] { "My patch" }, back.SavedSpots.Select(x => x.Name));
        }

        // ---- wait until ----

        private Hud MakeHud() { var h = Make("Hud").AddComponent<Hud>(); h.Refresh(); return h; }

        private WaitUntilMenu MakeMenu()
        {
            var m = Make("WaitUntil").AddComponent<WaitUntilMenu>();
            UiScreens.Register(WaitUntilMenu.Id, m); // edit mode: OnEnable did not run
            return m;
        }

        [Test]
        public void WaitUntilJumpsForward()
        {
            Boot();
            At(Evening);
            var hud = MakeHud();
            var menu = MakeMenu();
            double before = _root.NowJdUt;
            hud.WaitUntil();
            Assert.IsTrue(menu.IsOpen);
            Assert.AreEqual(WaitUntilMenu.Id, UiScreens.Top);
            Assert.AreEqual(1, menu.Builds, "worked out once, on open");

            var labels = menu.Rows.Select(r => r.Label).ToList();
            foreach (var l in new[] { "Dark", "Moonrise", "Moonset", "Dawn", "Next event", "Daytime" }) CollectionAssert.Contains(labels, l);
            foreach (var r in menu.Rows)
            {
                Assert.LessOrEqual(r.Label.Split(' ').Length, 3, r.Label);
                if (r.CanGo) { Assert.Greater(r.Entry.Jd.Value, before); StringAssert.IsMatch(@"^[A-Z][a-z]{2} \d\d:\d\d$", r.When); }
                // the player has discovered no planet: no planet name is given away
                if (r.Entry.Kind == WaitKind.PlanetRise) Assert.AreEqual("Bright star rises", r.Label);
            }
            // planets that cannot be named look alike: one line, the first to rise of those not up now
            var rising = WaitTargets.RisingPlanets(before, Loc);
            Assert.Greater(rising.Count, 1, "several planets rise in 48 h (else this check says nothing)");
            var planetRows = menu.Rows.Where(r => r.Entry.Kind == WaitKind.PlanetRise).ToList();
            Assert.AreEqual(1, planetRows.Count);
            var firstDown = rising.First(x => !UpNow(PlanetIndex(x.PlanetId)));
            Assert.AreEqual(firstDown.Jd, planetRows[0].Entry.Jd.Value, 1e-9);
            Assert.IsTrue(planetRows[0].CanGo);
            var ev = menu.Rows[menu.IndexOf(WaitKind.NextEvent)];
            Assert.IsFalse(ev.CanGo);
            Assert.AreEqual(WaitTargets.NeedsAlmanacText, ev.When);
            Assert.IsFalse(menu.Go(menu.IndexOf(WaitKind.NextEvent)));

            // planet names once known
            var p = _root.Progress;
            var saturn = new WaitEntry(WaitKind.PlanetRise, "planet:saturn", before + 0.1, null);
            p.KnownWords.Add("Planet");
            Assert.AreEqual("A planet rises", UiText.WaitLabel(saturn, p, _root.Content));
            p.Discovered.Add("planet:saturn");
            Assert.AreEqual("Saturn rises", UiText.WaitLabel(saturn, p, _root.Content));

            int dawn = menu.IndexOf(WaitKind.Dawn);
            double jd = menu.Rows[dawn].Entry.Jd.Value;
            Assert.IsTrue(menu.Go(dawn));
            Assert.AreEqual(jd, p.JdUt, 1e-9, "jumped to dawn");
            Assert.AreEqual(jd, _root.Snapshot.JdUt, 1e-9, "the sky is rebuilt at once");
            Assert.Greater(_root.Snapshot.Sun.Horizontal.AltDeg, -12.5);
            Assert.Less(_root.Snapshot.Sun.Horizontal.AltDeg, -11.5);
            Assert.IsFalse(menu.IsOpen, "Go closes the list");

            // forward only: a moment the clock has passed is not jumped back to; the list is worked out again
            hud.WaitUntil();
            Assert.AreEqual(2, menu.Builds);
            int dark = menu.IndexOf(WaitKind.Dark);
            double darkJd = menu.Rows[dark].Entry.Jd.Value;
            Assert.Greater(darkJd, jd);
            _root.Clock.JumpTo(darkJd + 0.01);
            double now = p.JdUt;
            Assert.IsFalse(menu.Go(dark));
            Assert.AreEqual(now, p.JdUt, "never back");
            Assert.AreEqual(3, menu.Builds, "the stale list is worked out again");
            Assert.IsTrue(menu.IsOpen);
            foreach (var r in menu.Rows) if (r.CanGo) Assert.Greater(r.Entry.Jd.Value, now);
        }

        [Test]
        public void WaitUntilDisabledInLiveSky()
        {
            // the button sits in the time row, which Live sky switches off
            var tree = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>("Assets/UI/Hud.uxml").CloneTree();
            var wait = tree.Q<VisualElement>("time-row").Q<Button>("wait");
            Assert.IsNotNull(wait);
            Assert.AreEqual(UiText.WaitTitle, wait.text);

            Boot();
            At(Evening);
            var hud = MakeHud();
            var menu = MakeMenu();
            Assert.IsTrue(hud.TimeButtonsEnabled);
            hud.WaitUntil();
            Assert.IsTrue(menu.IsOpen, "career: opens");
            int dawn = menu.IndexOf(WaitKind.Dawn);

            var now = new DateTime(2026, 12, 15, 19, 0, 0, DateTimeKind.Utc);
            Assert.IsTrue(LiveSky.SetSpot(_root.Progress, 41.0263, 28.9741, SkyChoice.Suburb, now));
            _root.Live.UtcNow = () => now;
            _root.Live.UtcOffsetHours = () => 3.0;
            _root.Live.LoadScenes = false;
            Assert.IsTrue(_root.Live.Enter());
            Assert.IsTrue(_root.IsLive);
            double career = _root.Progress.JdUt, live = _root.NowJdUt;
            Assert.IsFalse(menu.Go(dawn), "no jumps on the real clock");
            Assert.AreEqual(career, _root.Progress.JdUt);
            Assert.AreEqual(live, _root.NowJdUt);
            menu.Close();

            hud.Refresh();
            Assert.IsFalse(hud.TimeButtonsEnabled, "the time row (with Wait until…) is off");
            hud.WaitUntil();
            Assert.IsFalse(menu.IsOpen);
            UiScreens.Open(WaitUntilMenu.Id);
            Assert.IsFalse(menu.IsOpen);
            CollectionAssert.Contains(_notices, LiveSky.NotInLiveText);
        }

        [Test]
        public void NoPerFrameAlloc()
        {
            Boot();
            At(Evening);
            var hud = MakeHud();
            var menu = MakeMenu();
            hud.WaitUntil();
            Assert.AreEqual(1, menu.Builds);
            var screen = Make("Spots").AddComponent<SavedSpotsScreen>();
            screen.Controller = _tc;
            UiScreens.Register(SavedSpotsScreen.Id, screen);
            _tc.SetMode(TelescopeMode.Finder);
            _tc.SetAim(new Horizontal(60.0, 10.0));
            _root.Progress.SavedSpots.Add(SavedSpots.Make(new Horizontal(60.0, 190.0), _root.NowJdUt, Loc, _root.Snapshot));
            Assert.IsTrue(_tc.GoToSpot(_root.Progress.SavedSpots[0]));
            Assert.IsTrue(_tc.Swinging);

            object sink = null;
            void Frame()
            {
                hud.Refresh();
                _tc.TickSwing(0.001f); // a long, slow swing: still under way after every frame measured
            }
            long Measure(Action a)
            {
                for (int i = 0; i < 1000; i++) a();
                using (var rec = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Memory, "GC Allocated In Frame"))
                {
                    long b = rec.CurrentValue;
                    for (int i = 0; i < 1000; i++) a();
                    return rec.CurrentValue - b;
                }
            }
            long control = Measure(() => sink = new object[4]);
            Assert.Greater(control, 16000, "control: the counter sees allocations");
            long bytes = Measure(Frame);
            TestContext.Out.WriteLine($"HUD + swing: {bytes} bytes / 1000 frames (control {control})");
            Assert.IsTrue(_tc.Swinging, "measured while swinging");
            Assert.Less(bytes, 2000, "no per-frame allocation (0 expected)");
            Assert.AreEqual(1, menu.Builds, "the wait list is never worked out per frame");
            _ = sink;
        }
    
        // ---- review fixes ----

        private static int PlanetIndex(string id) => 2 + Array.IndexOf(WaitTargets.PlanetIds, id);

        /// <summary>Body index (SkyModel.SolarSystem order: Sun 0, Moon 1, planets) above the horizon and the roofline now.</summary>
        private bool UpNow(int index)
        {
            var h = SkyModel.SolarSystem(_root.NowJdUt, Loc, 1.0)[index].Horizontal;
            return h.AltDeg > 0.0 && h.AltDeg > Loc.MaskAltAt(h.AzDeg);
        }

        private double SunAltNow => SkyModel.SolarSystem(_root.NowJdUt, Loc, 1.0)[0].Horizontal.AltDeg;

        /// <summary>A UIDocument on a panel of its own (a copy of the game's panel settings).</summary>
        private UIDocument Doc(string uxml)
        {
            if (_panel == null)
            {
                _panel = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<PanelSettings>("Assets/UI/GamePanel.asset"));
                _assets.Add(_panel);
            }
            var go = Make(uxml);
            var doc = go.AddComponent<UIDocument>();
            doc.panelSettings = _panel;
            doc.visualTreeAsset = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>("Assets/UI/" + uxml + ".uxml");
            go.SetActive(false);
            go.SetActive(true); // edit mode: builds the tree now
            Assert.IsNotNull(doc.rootVisualElement.panel, uxml + " has a panel");
            return doc;
        }

        /// <summary>
        /// What already holds is not pushed to tomorrow: already dark → "Dark now.", Moon up → Moonrise "Up now.", Moon
        /// down → Moonset "Down now.", a planet up → its rise "Up now.", light → Dawn / Daytime "Light now.", each
        /// disabled. The list runs in time order with the disabled lines last.
        /// </summary>
        [Test]
        public void WaitUntilShowsWhatHoldsNow()
        {
            Boot();
            var menu = MakeMenu();
            var p = _root.Progress;
            foreach (var id in WaitTargets.PlanetIds) p.Discovered.Add(id); // every planet on a line of its own
            var seen = new HashSet<string>();
            var times = new[]
            {
                Evening, Night,
                new DateTime(2026, 12, 16, 12, 0, 0), // day
                new DateTime(2026, 12, 16, 17, 0, 0), // just after sunset: Dawn is the next morning
                new DateTime(2026, 12, 17, 7, 30, 0), // morning twilight: Dawn holds
            };
            foreach (var t in times)
            {
                At(t);
                double now = _root.NowJdUt;
                UiScreens.Open(WaitUntilMenu.Id);
                Assert.IsTrue(menu.IsOpen);
                var rows = menu.Rows.ToList();
                string at = " at " + t.ToString("dd HH:mm");

                void Check(WaitKind kind, bool holds, string text)
                {
                    int i = menu.IndexOf(kind);
                    Assert.GreaterOrEqual(i, 0, kind + at);
                    var r = rows[i];
                    if (holds)
                    {
                        Assert.IsFalse(r.CanGo, kind + " holds now" + at);
                        Assert.AreEqual(text, r.When, kind + at);
                        Assert.IsFalse(menu.Go(i), kind + ": no Go" + at);
                        Assert.AreEqual(now, _root.NowJdUt, "the clock stays" + at);
                        seen.Add(kind + " " + text);
                    }
                    else
                    {
                        Assert.IsTrue(r.CanGo, kind + at);
                        Assert.Greater(r.Entry.Jd.Value, now);
                        seen.Add(kind + " later");
                    }
                }

                double sun = SunAltNow;
                Check(WaitKind.Dark, sun < WaitTargets.DarkSunAltDeg, "Dark now.");
                bool moonUp = UpNow(1);
                Check(WaitKind.Moonrise, moonUp, "Up now.");
                Check(WaitKind.Moonset, !moonUp, "Down now.");
                bool rising = SkyModel.SolarSystem(now + 10.0 / 1440.0, Loc, 1.0)[0].Horizontal.AltDeg > sun;
                Check(WaitKind.Dawn, sun > WaitTargets.DawnSunAltDeg && rising, "Light now.");
                if (t.Hour == 17) Assert.IsTrue(rows[menu.IndexOf(WaitKind.Dawn)].CanGo, "the evening offers the next dawn" + at);
                if (t.Hour == 7) Assert.IsFalse(rows[menu.IndexOf(WaitKind.Dawn)].CanGo, "light now in the morning" + at);
                // every planet up now has its line ("Up now."), with or without a rise in the next 2 days
                foreach (var id in WaitTargets.PlanetIds)
                    if (UpNow(PlanetIndex(id)))
                        Assert.IsTrue(rows.Any(r => r.Entry.Kind == WaitKind.PlanetRise && r.Entry.PlanetId == id && r.When == "Up now."), id + " up" + at);
                Check(WaitKind.Daytime, UpNow(0), "Light now."); // the Sun above the roofs, not only the horizon
                foreach (var r in rows.Where(x => x.Entry.Kind == WaitKind.PlanetRise))
                {
                    bool up = UpNow(PlanetIndex(r.Entry.PlanetId));
                    Assert.AreEqual(!up, r.CanGo, r.Entry.PlanetId + at);
                    if (up) Assert.AreEqual("Up now.", r.When, r.Entry.PlanetId + at);
                    seen.Add("planet " + (up ? "up" : "down"));
                }

                // time order, the disabled lines last
                int firstOff = rows.FindIndex(r => !r.CanGo);
                Assert.GreaterOrEqual(firstOff, 0, "Next event is off without the Almanac" + at);
                for (int i = firstOff; i < rows.Count; i++) Assert.IsFalse(rows[i].CanGo, "disabled lines last" + at);
                for (int i = 1; i < firstOff; i++)
                    Assert.LessOrEqual(rows[i - 1].Entry.Jd.Value, rows[i].Entry.Jd.Value, "time order: " + rows[i].Label + at);
                menu.Close();
            }
            foreach (var s in new[] { "Dark Dark now.", "Dark later", "Moonrise Up now.", "Moonrise later", "Moonset Down now.",
                         "Moonset later", "Dawn Light now.", "Dawn later", "Daytime Light now.", "Daytime later", "planet up", "planet down" })
                CollectionAssert.Contains(seen, s, "the times cover every case");
        }

        /// <summary>
        /// A planet up now with no rise in the next 48 h (the list has no line for it) still gets its line: off, "Up now."
        /// </summary>
        [Test]
        public void PlanetUpWithNoRiseStillListed()
        {
            var entries = new List<WaitEntry>
            {
                new WaitEntry(WaitKind.Dark, null, 2461390.9, null),
                new WaitEntry(WaitKind.PlanetRise, "planet:venus", 2461391.1, null),
            };
            WaitUntilMenu.AddPlanetsUpNow(entries, id => id == "planet:mars" || id == "planet:venus");
            Assert.AreEqual(3, entries.Count, "Mars added; Venus already listed");
            var mars = entries.Single(e => e.PlanetId == "planet:mars");
            Assert.AreEqual(WaitKind.PlanetRise, mars.Kind);
            Assert.IsNull(mars.Jd);

            // the menu shows such a line off, "Up now." (WaitUntilShowsWhatHoldsNow checks every planet up)
        }

        /// <summary>Renaming keeps the row (a Go or Delete click right after typing is not lost); Close blurs the field.</summary>
        [Test]
        public void SpotRenameKeepsTheRow()
        {
            Boot();
            var s = At(Evening);
            _root.Progress.SavedSpots.Add(SavedSpots.Make(new Horizontal(60.0, 180.0), s.JdUt, Loc, s));
            _root.Progress.SavedSpots.Add(SavedSpots.Make(new Horizontal(55.0, 90.0), s.JdUt, Loc, s));
            var doc = Doc("Spots");
            var screen = doc.gameObject.AddComponent<SavedSpotsScreen>();
            screen.Configure(doc, _tc);
            UiScreens.Register(SavedSpotsScreen.Id, screen); // edit mode: OnEnable did not run
            UiScreens.Open(SavedSpotsScreen.Id);
            var list = doc.rootVisualElement.Q<ScrollView>("list");
            var field = list.Q<TextField>();
            var del = list.Query<Button>(className: "spot-del").First();
            var go = list.Query<Button>(className: "spot-go").First();
            Assert.IsNotNull(field);

            field.SetValueWithoutNotify("  My patch  "); // typed
            Assert.IsTrue(screen.Rename(0, field.value));
            Assert.AreEqual("My patch", _root.Progress.SavedSpots[0].Name);
            Assert.AreSame(field, list.Q<TextField>(), "the row stays (not rebuilt)");
            Assert.AreSame(del, list.Query<Button>(className: "spot-del").First(), "Delete under the pointer stays");
            Assert.AreSame(go, list.Query<Button>(className: "spot-go").First(), "Go under the pointer stays");
            Assert.AreEqual("My patch", field.value, "the field shows the name as saved");
            Assert.AreEqual("My patch", SaveGame.FromJson(File.ReadAllText(_save)).SavedSpots[0].Name, "saved");

            var focus = doc.rootVisualElement.panel.focusController;
            field.Focus();
            Assert.IsNotNull(focus.focusedElement, "the field has the focus");
            screen.Close();
            Assert.IsNull(focus.focusedElement, "Close blurs the field");
        }

        /// <summary>The backdrop closes Wait until on a click (pointer up), not on the press; no footer line.</summary>
        [Test]
        public void WaitBackdropClosesOnClick()
        {
            Assert.IsNull(AssetDatabase.LoadAssetAtPath<VisualTreeAsset>("Assets/UI/WaitUntil.uxml").CloneTree().Q<Label>(className: "line-dim"),
                "no footer line");
            Boot();
            At(Evening);
            var doc = Doc("WaitUntil");
            var menu = doc.gameObject.AddComponent<WaitUntilMenu>();
            menu.Configure(doc);
            UiScreens.Register(WaitUntilMenu.Id, menu);
            UiScreens.Open(WaitUntilMenu.Id);
            Assert.IsTrue(menu.IsOpen);
            var back = doc.rootVisualElement.Q<VisualElement>("wait-root");
            using (var e = PointerDownEvent.GetPooled(new Event { type = EventType.MouseDown, button = 0 }))
            {
                e.target = back;
                back.SendEvent(e);
            }
            Assert.IsTrue(menu.IsOpen, "a press on the backdrop does not close it (the sky would get the rest of the click)");
            using (var e = ClickEvent.GetPooled(new Event { type = EventType.MouseUp, button = 0, clickCount = 1 }))
            {
                e.target = back;
                back.SendEvent(e);
            }
            Assert.IsFalse(menu.IsOpen, "a click on the backdrop closes it");
        }

        /// <summary>Update: P saves at the telescope, nothing while a screen is open; the swing ticks; arrows cancel it.</summary>
        [Test]
        public void UpdateSavesSwingsAndCancels()
        {
            Boot();
            At(Evening);
            var fake = GameControls.Fake = new FakeInput { DeltaTime = 0.1f };
            void Tick() => typeof(TelescopeController).GetMethod("Update",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(_tc, null);
            _tc.SetMode(TelescopeMode.Finder);
            _tc.SetAim(new Horizontal(60.0, 180.0));
            var spots = _root.Progress.SavedSpots;

            fake.Press(GameControls.SaveSpot);
            Tick();
            Assert.AreEqual(1, spots.Count, "P saves where the telescope points");
            Assert.AreEqual(1, _savedEvents);

            var screen = Make("Spots").AddComponent<SavedSpotsScreen>();
            screen.Controller = _tc;
            UiScreens.Register(SavedSpotsScreen.Id, screen);
            UiScreens.Open(SavedSpotsScreen.Id);
            Assert.IsTrue(UiScreens.AnyOpen);
            Tick();
            Assert.AreEqual(1, spots.Count, "P does nothing while a screen is open");
            screen.Close();
            fake.Clear();

            spots.Add(SavedSpots.Make(new Horizontal(55.0, 60.0), _root.NowJdUt, Loc, _root.Snapshot));
            Assert.IsTrue(_tc.GoToSpot(spots[1]));
            Assert.IsTrue(_tc.Swinging);
            var before = _tc.ScopeAim;
            Tick();
            Assert.Greater(Sep(before, _tc.ScopeAim), 1.0, "the swing ticks in Update");
            Assert.IsTrue(_tc.Swinging, "still under way");
            Tick();
            Assert.IsTrue(_tc.Swinging);
            fake.Hold(GameControls.Arrows, 0);
            Tick();
            Assert.IsFalse(_tc.Swinging, "an arrow key takes over from the swing");
            Assert.AreEqual(2, spots.Count);
        }

        /// <summary>Every UI document in a location scene has a sort order of its own.</summary>
        [Test]
        public void EveryScreenHasItsOwnSortOrder()
        {
            _openedScene = true;
            int scenes = 0;
            foreach (var id in new[] { "istanbul_street", "alqueva", "live_home" })
            {
                string path = "Assets/Scenes/Loc_" + id + ".unity";
                if (AssetDatabase.LoadAssetAtPath<SceneAsset>(path) == null) continue;
                EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
                scenes++;
                var docs = UnityEngine.Object.FindObjectsByType<UIDocument>(FindObjectsInactive.Include, FindObjectsSortMode.None);
                Assert.Greater(docs.Length, 10, path);
                var clash = docs.GroupBy(d => d.sortingOrder).Where(g => g.Count() > 1)
                    .Select(g => g.Key + ": " + string.Join(", ", g.Select(d => d.name))).ToList();
                Assert.IsEmpty(clash, path + " sort orders shared:\n" + string.Join("\n", clash));
            }
            Assert.GreaterOrEqual(scenes, 2);
        }
    }
}
