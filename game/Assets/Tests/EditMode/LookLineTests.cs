using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using StarDiscovery.Core;
using StarDiscovery.Game;
using StarDiscovery.Game.Telescope;
using StarDiscovery.Game.UI;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace StarDiscovery.Tests
{
    /// <summary>
    /// Plan 5 Task 9: the look line in the view (spec §5). The panel shows what Log would log, after a half-second
    /// hold; Easy names it (and teaches the name), Normal hints, Hard says nothing. Temp saves only, Istanbul street.
    /// </summary>
    public class LookLineTests
    {
        /// <summary>Saturn well above the street roofs, high in the south-east (checked in AimAt).</summary>
        private static readonly DateTime SaturnEvening = new DateTime(2026, 12, 15, 19, 30, 0);
        /// <summary>Sirius and Betelgeuse high in the south (GuideTests: "Sirius is high"; checked in AimAt).</summary>
        private static readonly DateTime WinterNight = new DateTime(2027, 1, 10, 23, 30, 0);
        /// <summary>The Sun in the open southern sky (TelescopeTests.Noon).</summary>
        private static readonly DateTime Noon = new DateTime(2026, 12, 16, 12, 30, 0);
        private const string SaturnId = "planet:saturn";

        private readonly List<GameObject> _gos = new List<GameObject>();
        private readonly List<UnityEngine.Object> _assets = new List<UnityEngine.Object>();
        private string _save;
        private GameRoot _root;
        private LookController _look;
        private JudgePanel _judge;
        private TelescopeController _tc;
        private LookLinePanel _panel;

        [SetUp]
        public void SetUp()
        {
            UiScreens.Reset();
            GuideHooks.Reset();
            _save = Path.Combine(Path.GetTempPath(), "sd_look_" + Guid.NewGuid().ToString("N") + ".json");
        }

        [TearDown]
        public void TearDown()
        {
            UiScreens.Reset();
            GuideHooks.Reset();
            foreach (var g in _gos) if (g != null) UnityEngine.Object.DestroyImmediate(g);
            _gos.Clear();
            foreach (var a in _assets) if (a != null) UnityEngine.Object.DestroyImmediate(a);
            _assets.Clear();
            foreach (var f in Directory.GetFiles(Path.GetDirectoryName(_save), Path.GetFileName(_save) + "*")) File.Delete(f);
        }

        private GameObject Make(string name) { var g = new GameObject(name); _gos.Add(g); return g; }

        /// <summary>A new save in mode on the Istanbul street at local time t: look, telescope, judge, look-line panel.</summary>
        private void Boot(DateTime local, GameMode mode)
        {
            var go = Make("GameRoot");
            go.AddComponent<GameClock>();
            _root = go.AddComponent<GameRoot>();
            _root.SavePath = _save;
            _root.Boot();
            _root.EnsureReady();
            var p = _root.Progress;
            ModeRules.SetMode(p, mode);
            p.LocationId = "istanbul_street";
            p.SeenFlipTip = true;
            TelescopeTests.FocusAll(p);
            p.JdUt = _root.CurrentLocation.LocalToJdUt(local);
            _root.RebuildSnapshot();
            _look = Make("Cam").AddComponent<LookController>();
            _judge = Make("Judge").AddComponent<JudgePanel>();
            _tc = Make("Telescope").AddComponent<TelescopeController>();
            _tc.Configure(_look, null, _judge, null);
            _tc.Root = _root;
            _panel = Make("LookLine").AddComponent<LookLinePanel>();
            _panel.Root = _root;
            _panel.Controller = _tc;
        }

        private SkyBody Body(string id)
        {
            foreach (var b in _root.Snapshot.Bodies) if (b.Id == id) return b;
            throw new ArgumentException(id);
        }

        /// <summary>Naked-eye look at the body, which must be well above the roofs at this time.</summary>
        private SkyBody AimAt(string id)
        {
            var b = Body(id);
            var h = b.Horizontal;
            Assert.IsTrue(SkyQuery.AboveRoofs(_root.Snapshot, b) && h.AltDeg > _root.Snapshot.Location.MaskAltAt(h.AzDeg) + 5.0,
                $"{id} above the roofs: alt {h.AltDeg:F1} az {h.AzDeg:F1} roof {_root.Snapshot.Location.MaskAltAt(h.AzDeg):F1}");
            _look.SetAim(h);
            return b;
        }

        /// <summary>Holds the view on the target past LookTimer.ShowAfterSec.</summary>
        private void Hold()
        {
            _panel.Tick(0.0);
            Assert.IsNull(_panel.Line, "not before the hold");
            _panel.Tick(0.6);
        }

        private CuratedObject Curated(string id) => _root.Content.Curated(id);

        // ---- the target is what Log would log ----

        [Test]
        public void TargetMatchesLog()
        {
            Boot(SaturnEvening, GameMode.Normal);
            AimAt(SaturnId);
            var t = _tc.TargetInView();
            Assert.IsNotNull(t);
            Assert.AreEqual(SaturnId, t.Id);
            var e = _tc.LogNow();
            Assert.IsNotNull(e);
            Assert.AreEqual(SaturnId, e.BodyId, "Log logs the body the line names");
        }

        [Test]
        public void SunNeedsFilter()
        {
            Boot(Noon, GameMode.Normal);
            var sun = AimAt("sun");
            Assert.IsNull(_tc.TargetInView(), "naked eye: the Sun never gets a line");
            _root.Progress.Owned.Add(TelescopeController.SolarFilterId);
            _tc.SetMode(TelescopeMode.Finder);
            _tc.SetAim(sun.Horizontal);
            _tc.Refresh();
            Assert.IsFalse(_root.Progress.SolarFilterOn);
            Assert.IsNull(_tc.TargetInView(), "finder at the Sun, filter off");
            Assert.IsTrue(_tc.ToggleFilter());
            _tc.Refresh();
            Assert.IsFalse(_tc.SunBlocked);
            Assert.AreEqual("sun", _tc.TargetInView()?.Id, "filter on");
        }

        // ---- what the line says ----

        [Test]
        public void EasyShowsNameAfterHold()
        {
            Boot(SaturnEvening, GameMode.Easy);
            var p = _root.Progress;
            Assert.IsFalse(p.KnownNames.Contains("Saturn"));
            AimAt(SaturnId);
            Hold();
            Assert.AreEqual(SaturnId, _panel.ShownId);
            Assert.AreEqual("Saturn. " + Curated(SaturnId).WowLine, _panel.Line);
            Assert.IsTrue(p.KnownNames.Contains("Saturn"), "Easy teaches the name");
            Assert.IsTrue(p.EasyNamed.Contains(SaturnId), "named by Easy: pays the Easy rate");
        }

        [Test]
        public void NormalShowsHint()
        {
            Boot(SaturnEvening, GameMode.Normal);
            var p = _root.Progress;
            var known = new HashSet<string>(p.KnownNames);
            AimAt(SaturnId);
            Hold();
            Assert.AreEqual(Curated(SaturnId).HintLine, _panel.Line);
            Assert.IsFalse(string.IsNullOrEmpty(_panel.Line));
            CollectionAssert.AreEquivalent(known, p.KnownNames, "Normal teaches no name");
            Assert.AreEqual(0, p.EasyNamed.Count);
        }

        [Test]
        public void HardShowsNothing()
        {
            Boot(SaturnEvening, GameMode.Hard);
            AimAt(SaturnId);
            for (double t = 0.0; t <= 2.0001; t += 0.2) _panel.Tick(t);
            Assert.IsNull(_panel.Line);
            Assert.AreEqual(0, _root.Progress.EasyNamed.Count);
        }

        /// <summary>
        /// A plain star (not curated) gives its facts line. Picked at SaturnEvening in the finder (no star past rank 100
        /// shows to the naked eye in the street's glow): the first BSC star well above the roofs whose fact is its colour
        /// (rank over 100, real B-V), so the Normal line has no kind word.
        /// </summary>
        [Test]
        public void PlainStarLine()
        {
            Boot(SaturnEvening, GameMode.Normal);
            Assert.IsNotNull(_root.Facts, "GameRoot loads Data/star_facts");
            var s = _root.Snapshot;
            _tc.SetMode(TelescopeMode.Finder);
            SkyBody star = null;
            foreach (var b in s.Bodies)
            {
                if (b.Type != BodyType.Star || Curated(b.Id) != null) continue;
                double limit = TelescopeController.LimitFor(s, b.Horizontal, _tc.Optics);
                if (!SkyQuery.IsVisible(s, b, limit)) continue;
                if (b.Horizontal.AltDeg < s.Location.MaskAltAt(b.Horizontal.AzDeg) + 5.0) continue;
                if (!_root.Facts.TryGet(int.Parse(b.Id.Substring(3)), out var f) || f.Rank <= 100 || !f.BvKnown) continue;
                star = b;
                break;
            }
            Assert.IsNotNull(star, "a plain star in the finder at " + SaturnEvening);
            _tc.SetAim(star.Horizontal);
            _tc.Refresh();
            Hold();
            Assert.AreEqual(star.Id, _panel.ShownId);
            Assert.AreEqual(LookLines.For(GameMode.Normal, star.Id, _root.Content, _root.Facts), _panel.Line);
            Assert.IsNotNull(_panel.Line);
            Assert.IsFalse(Regex.IsMatch(_panel.Line, @"\bstars?\b", RegexOptions.IgnoreCase), "no kind word: " + _panel.Line);
            TestContext.Out.WriteLine(star.Id + ": " + _panel.Line);
        }

        [Test]
        public void HiddenWhileScreenOpen()
        {
            Boot(SaturnEvening, GameMode.Normal);
            AimAt(SaturnId);
            Hold();
            Assert.IsNotNull(_panel.Line, "shown before the logbook opens");
            var book = Make("Logbook").AddComponent<LogbookScreen>();
            UiScreens.Register(LogbookScreen.Id, book);
            Assert.IsTrue(UiScreens.Open(LogbookScreen.Id));
            Assert.IsTrue(UiScreens.AnyOpen);
            _panel.Tick(0.8);
            Assert.IsNull(_panel.Line, "logbook open");
            _panel.Tick(3.0);
            Assert.IsNull(_panel.Line, "still open");
        }

        [Test]
        public void FadesAfterLeaving()
        {
            Boot(SaturnEvening, GameMode.Normal);
            AimAt(SaturnId);
            Hold();
            string hint = _panel.Line;
            Assert.IsNotNull(hint);
            const double t = 1.0;
            _look.SetAim(new Horizontal(-30.0, 0.0)); // down at the street: nothing there
            Assert.IsNull(_tc.TargetInView());
            _panel.Tick(t);
            Assert.AreEqual(hint, _panel.Line, "left just now");
            _panel.Tick(t + 0.9);
            Assert.AreEqual(hint, _panel.Line, "still shown 0.9 s after leaving");
            _panel.Tick(t + 1.1);
            Assert.IsNull(_panel.Line, "gone 1.1 s after leaving");
            Assert.IsNull(_panel.ShownId);
        }

        /// <summary>Easy: logging a named star names it in its entry (WinterNight), and the guide's chart step moves on.</summary>
        [Test]
        public void LoggedStarNamedInEasy()
        {
            Boot(WinterNight, GameMode.Easy);
            var p = _root.Progress;
            p.GuideStep = GuideFlow.NameStar;
            AimAt(Guide.SiriusId);
            var e = _tc.LogNow();
            Assert.IsNotNull(e);
            Assert.AreEqual(Guide.SiriusId, e.BodyId);
            CollectionAssert.Contains(e.LearnedNames, "Sirius");
            Assert.IsTrue(p.EasyNamed.Contains(Guide.SiriusId));
            Assert.AreEqual(GuideFlow.SaveSpot, p.GuideStep, "the guide at NameStar moves on");
        }

        [Test]
        public void LiveSkyShowsLine()
        {
            Boot(SaturnEvening, GameMode.Normal);
            var p = _root.Progress;
            var now = new DateTime(2026, 12, 15, 19, 0, 0, DateTimeKind.Utc); // 22:00 in Istanbul
            Assert.IsTrue(LiveSky.SetSpot(p, 41.0263, 28.9741, SkyChoice.Suburb, now));
            _root.Live.UtcNow = () => now;
            _root.Live.UtcOffsetHours = () => 3.0;
            _root.Live.LoadScenes = false;
            Assert.IsTrue(_root.Live.Enter());
            Assert.IsTrue(_root.IsLive);
            _root.RebuildSnapshot();
            var s = _root.Snapshot;
            SkyBody body = null;
            foreach (var b in s.Bodies)
                if (b.Type != BodyType.Sun && SkyQuery.IsVisible(s, b, _tc.LimitingMagnitude) && (body == null || b.Magnitude < body.Magnitude)) body = b;
            Assert.IsNotNull(body, "something up in Live sky");
            _look.SetAim(body.Horizontal);
            Hold();
            Assert.AreEqual(body.Id, _panel.ShownId);
            Assert.IsNotNull(_panel.Line, "a line in Live sky for " + body.Id);
        }

        [Test]
        public void NoPerFrameAlloc()
        {
            Boot(SaturnEvening, GameMode.Easy);
            AimAt(SaturnId);
            Hold();
            Assert.IsNotNull(_panel.Line);
            object sink = null;
            double now = 0.6;
            // Plan 4's counter (GuideTests.NoPerFrameAlloc): GC.GetAllocatedBytesForCurrentThread reads 0 in the Editor's Mono.
            long Measure(Action a)
            {
                for (int i = 0; i < 10; i++) a();
                using (var rec = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Memory, "GC Allocated In Frame"))
                {
                    long b = rec.CurrentValue;
                    for (int i = 0; i < 100; i++) a();
                    return rec.CurrentValue - b;
                }
            }
            long control = Measure(() => sink = new object[4]);
            Assert.Greater(control, 1600, "control: the counter sees allocations");
            long bytes = Measure(() => { now += LookLinePanel.CheckSeconds; _panel.Tick(now); });
            TestContext.Out.WriteLine($"look line: {bytes} bytes / 100 ticks (control {control})");
            Assert.AreEqual(SaturnId, _panel.ShownId, "measured on the target");
            Assert.Less(bytes, 200, "no allocation while the target stays (0 expected; any per-tick object is over 2,000)");
            _ = sink;
        }

        // ---- the panel on screen ----

        /// <summary>The look-line document: one bottom panel that never takes the pointer, fading over FadeSeconds.</summary>
        [Test]
        public void PanelNeverTakesClicks()
        {
            Boot(SaturnEvening, GameMode.Normal);
            var panel = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<PanelSettings>("Assets/UI/GamePanel.asset"));
            _assets.Add(panel);
            var go = Make("LookDoc");
            var doc = go.AddComponent<UIDocument>();
            doc.panelSettings = panel;
            doc.visualTreeAsset = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>("Assets/UI/LookLine.uxml");
            Assert.IsNotNull(doc.visualTreeAsset, "UI/LookLine.uxml");
            go.SetActive(false);
            go.SetActive(true);
            _panel.Configure(doc, _tc);
            var root = doc.rootVisualElement;
            var all = root.Query<VisualElement>().ToList().Skip(1).ToList(); // the document's own root aside
            Assert.Greater(all.Count, 0);
            foreach (var el in all) Assert.AreEqual(PickingMode.Ignore, el.pickingMode, el.name + " takes no clicks");
            var label = root.Q<Label>(className: "look-line");
            Assert.IsNotNull(label, ".look-line label");

            AimAt(SaturnId);
            Hold();
            Assert.AreEqual(_panel.Line, label.text, "the label shows the line");
            var box = label.parent;
            Assert.IsTrue(box.ClassListContains(LookLinePanel.OnClass), "faded in");
            var d = box.style.transitionDuration.value;
            Assert.AreEqual(1, d.Count);
            Assert.AreEqual(LookLinePanel.FadeSeconds, d[0].value, 1e-6f);
            Assert.AreEqual(TimeUnit.Second, d[0].unit);
            _look.SetAim(new Horizontal(-30.0, 0.0));
            _panel.Tick(1.0);
            _panel.Tick(2.2);
            Assert.IsFalse(box.ClassListContains(LookLinePanel.OnClass), "faded out");
            Assert.AreEqual(Curated(SaturnId).HintLine, label.text, "the text stays while it fades");
        }
    }
}
