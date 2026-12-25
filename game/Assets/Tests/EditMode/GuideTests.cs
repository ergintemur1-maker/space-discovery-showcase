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
using UnityEngine;
using UnityEngine.UIElements;

namespace StarDiscovery.Tests
{
    /// <summary>
    /// Plan 4 Task 4: the guided first nights in the game (spec §1). The overlay shows the goal, the arrow or ring points
    /// at the target, the HUD button to press glows, and the real game hooks (telescope, root, HUD, shop, chart) move
    /// it on. Temp saves only.
    /// </summary>
    public class GuideTests
    {
        private readonly List<GameObject> _gos = new List<GameObject>();
        private readonly List<UnityEngine.Object> _assets = new List<UnityEngine.Object>();
        private string _save;
        private PanelSettings _panel;
        private GameRoot _root;
        private LookController _look;
        private JudgePanel _judge;
        private TelescopeController _tc;
        private Guide _guide;
        private Hud _hud;

        [SetUp]
        public void SetUp()
        {
            UiScreens.Reset();
            GuideHooks.Reset();
            _save = Path.Combine(Path.GetTempPath(), "sd_guide_" + Guid.NewGuid().ToString("N") + ".json");
        }

        [TearDown]
        public void TearDown()
        {
            GameControls.Fake = null;
            UiScreens.Reset();
            GuideHooks.Reset();
            foreach (var g in _gos) if (g != null) UnityEngine.Object.DestroyImmediate(g);
            _gos.Clear();
            foreach (var a in _assets) if (a != null) UnityEngine.Object.DestroyImmediate(a);
            _assets.Clear();
            _panel = null;
            foreach (var f in Directory.GetFiles(Path.GetDirectoryName(_save), Path.GetFileName(_save) + "*")) File.Delete(f);
        }

        private GameObject Make(string name) { var g = new GameObject(name); _gos.Add(g); return g; }

        /// <summary>A new save (the guide at its first step) on the Istanbul street at local time t; look, telescope, guide, HUD.</summary>
        private void Boot(DateTime local)
        {
            var go = Make("GameRoot");
            go.AddComponent<GameClock>();
            _root = go.AddComponent<GameRoot>();
            _root.SavePath = _save;
            _root.Boot();
            _root.EnsureReady();
            Assert.IsFalse(_root.Progress.GuideDone, "a new save starts the guide");
            Assert.AreEqual(GuideFlow.FindMoon, _root.Progress.GuideStep);
            _root.Progress.LocationId = "istanbul_street";
            _root.Progress.SeenFlipTip = true;
            _root.Progress.JdUt = _root.CurrentLocation.LocalToJdUt(local);
            _root.RebuildSnapshot();
            _look = Make("Cam").AddComponent<LookController>();
            _judge = Make("Judge").AddComponent<JudgePanel>();
            _tc = Make("Telescope").AddComponent<TelescopeController>();
            _tc.Configure(_look, null, _judge, null);
            _tc.Root = _root;
            _guide = Make("Guide").AddComponent<Guide>();
            _guide.Controller = _tc;
            _hud = Make("Hud").AddComponent<Hud>();
        }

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

        private void Frame()
        {
            _guide.Tick();
            _hud.Refresh();
        }

        private static Location Istanbul(GameRoot r) => r.Content.Location("istanbul_street");

        /// <summary>The first evening hour from 15 Dec 2026 with the Moon this high (or below the roofs when down) and dark.</summary>
        private static DateTime FindEvening(ContentDb content, bool moonUp)
        {
            var loc = content.Location("istanbul_street");
            for (var t = new DateTime(2026, 12, 15, 19, 0, 0); t < new DateTime(2027, 1, 30); t = t.AddHours(1))
            {
                if (t.Hour < 19 && t.Hour > 1) continue;
                double jd = loc.LocalToJdUt(t);
                var b = SkyModel.SolarSystem(jd, loc, 1.0);
                if (b[0].Horizontal.AltDeg > -18.0) continue;
                var m = b[1].Horizontal;
                bool up = m.AltDeg > 0.0 && m.AltDeg > loc.MaskAltAt(m.AzDeg);
                if (moonUp ? m.AltDeg > 35.0 : !up) return t;
            }
            Assert.Fail("no such evening");
            return default;
        }

        private DateTime MoonHigh()
        {
            var c = ContentDb.FromJson(Resources.Load<TextAsset>("Data/content").text);
            return FindEvening(c, true);
        }

        // ---- the first line ----

        [Test]
        public void GuideShowsFirstLine()
        {
            Boot(MoonHigh());
            var doc = Doc("Guide");
            _guide.Configure(doc);
            Frame();
            Assert.AreEqual("Look up. Find the Moon.", _guide.Line);
            Assert.AreEqual(GuideGlow.None, _guide.Glow, "no button needed: just look up");
            Assert.AreEqual(GuideGlow.None, _hud.Glowing);
            var r = doc.rootVisualElement;
            Assert.AreEqual("Look up. Find the Moon.", r.Q<Label>("line").text, "shown in the panel");
            Assert.AreEqual(DisplayStyle.Flex, r.Q<VisualElement>("guide-panel").resolvedStyle.display);
            var skip = r.Q<Button>("skip");
            Assert.AreEqual("Skip guide", skip.text, "the small Skip guide link");
            Assert.AreEqual(PickingMode.Ignore, r.Q<VisualElement>("guide-root").pickingMode, "the overlay never takes a sky click");
            Assert.IsNull(r.Q<Button>(className: "tutorial-skip"), "the old Skip tutorial button is gone");
            Assert.IsNotNull(r.Q<VisualElement>("guide-arrow"));
            Assert.IsNotNull(r.Q<VisualElement>("guide-ring"));

            // A finished guide shows nothing (an old save with the tutorial done loads as guide done)
            GuideFlow.Skip(_root.Progress);
            GuideHooks.Reapply(_root);
            Frame();
            Assert.IsNull(_guide.Line);
            Assert.AreEqual(DisplayStyle.None, r.Q<VisualElement>("guide-panel").resolvedStyle.display);
            Assert.AreEqual(GuideGlow.None, Guide.CurrentGlow);
        }

        // ---- the arrow ----

        [Test]
        public void ArrowPointsAtMoon()
        {
            Boot(MoonHigh());
            var moon = _root.Snapshot.Moon.Horizontal;

            // Looking the other way: an arrow at the screen edge, pointing the way to turn
            _look.SetAim(new Horizontal(20.0, moon.AzDeg + 90.0)); // the Moon is to the left
            Frame();
            Assert.AreEqual(GuideFlow.FindMoon, _root.Progress.GuideStep);
            Assert.AreSame(_root.Snapshot.Moon, _guide.Target);
            Assert.IsTrue(_guide.Arrow.ArrowVisible);
            Assert.IsFalse(_guide.Arrow.RingVisible);
            float a = _guide.Arrow.AngleDeg;
            Assert.IsTrue(Mathf.Abs(Mathf.DeltaAngle(a, 180f)) < 90f, "points left, angle " + a);
            var pos = _guide.Arrow.Position;
            Assert.Less(pos.x, 960f, "on the left: " + pos);
            Assert.IsTrue(OnEdge(pos), "at the edge of the view: " + pos);
            Assert.GreaterOrEqual(pos.y, GuideArrow.EdgeTop - 1f, "below the HUD and the panel");
            Assert.IsTrue(GuideArrow.Project(_look.CurrentAim, moon, 540.0 / Math.Tan(30.0 * Math.PI / 180.0), ImageOrientation.Upright, out var dir));
            Assert.AreEqual(Mathf.Atan2(-dir.y, dir.x) * Mathf.Rad2Deg, a, 1f, "pointing straight at where the Moon is");

            _look.SetAim(new Horizontal(moon.AltDeg, moon.AzDeg - 90.0)); // to the right, level with it
            Frame();
            Assert.IsTrue(Mathf.Abs(Mathf.DeltaAngle(_guide.Arrow.AngleDeg, 0f)) < 60f, "points right: " + _guide.Arrow.AngleDeg);
            Assert.Greater(_guide.Arrow.Position.x, 960f);
            Assert.IsTrue(OnEdge(_guide.Arrow.Position), "at the edge: " + _guide.Arrow.Position);

            _look.SetAim(new Horizontal(moon.AltDeg, moon.AzDeg + 180.0)); // straight behind
            Frame();
            Assert.IsTrue(_guide.Arrow.ArrowVisible, "behind: still an arrow");

            // In view but off centre (a little more than the 10 degree goal): a ring on the Moon, no arrow
            var off = new Horizontal(moon.AltDeg, moon.AzDeg + 14.0 / Math.Cos(moon.AltDeg * Math.PI / 180.0));
            _look.SetAim(off);
            Frame();
            Assert.AreEqual(GuideFlow.FindMoon, _root.Progress.GuideStep, "not found yet");
            Assert.IsTrue(_guide.Arrow.RingVisible);
            Assert.IsFalse(_guide.Arrow.ArrowVisible);
            Assert.IsTrue(GuideArrow.Project(off, moon, 540.0 / Math.Tan(30.0 * Math.PI / 180.0), ImageOrientation.Upright, out var expect));
            Assert.AreEqual(960f + expect.x, _guide.Arrow.Position.x, 1f, "the ring sits on the Moon");
            Assert.AreEqual(540f - expect.y, _guide.Arrow.Position.y, 1f);
            Assert.Less(_guide.Arrow.Position.x, 960f, "the Moon is left of the centre");

            // Found: on to the telescope; the ring stays on the Moon
            _look.SetAim(moon);
            Frame();
            Assert.AreEqual(GuideFlow.OpenScope, _root.Progress.GuideStep);
            Assert.AreEqual("Walk up to the telescope. Press T.", _guide.Line);
            Assert.IsTrue(_guide.Arrow.RingVisible);
            Assert.AreEqual(960f, _guide.Arrow.Position.x, 1f);
            Assert.AreEqual(540f, _guide.Arrow.Position.y, 1f);

            // In the telescope the field is round and the image flipped: an arrow inside the rim, mirrored
            _tc.ToggleTelescope();
            Frame();
            Assert.AreEqual(TelescopeMode.Finder, _tc.Mode);
            Assert.AreEqual(GuideFlow.Focus, _root.Progress.GuideStep);
            Assert.AreEqual(Guide.EyepieceLine, _guide.Line, "the finder is always sharp: the eyepiece first");
            _tc.SetAim(new Horizontal(moon.AltDeg, moon.AzDeg + 20.0 / Math.Cos(moon.AltDeg * Math.PI / 180.0))); // Moon to the left
            Frame();
            Assert.IsTrue(_guide.Arrow.ArrowVisible);
            float field = TelescopeView.FieldFrac * 1080f * 0.5f;
            Assert.AreEqual(field - GuideArrow.FieldInsetPx, (_guide.Arrow.Position - new Vector2(960f, 540f)).magnitude, 1f, "on the field's rim");
            bool mirrored = _tc.Orientation == ImageOrientation.Mirrored || _tc.Orientation == ImageOrientation.Rotated180;
            float want = mirrored ? 0f : 180f;
            Assert.IsTrue(Mathf.Abs(Mathf.DeltaAngle(_guide.Arrow.AngleDeg, want)) < 60f,
                "flipped as the telescope flips (" + _tc.Orientation + "): angle " + _guide.Arrow.AngleDeg);

            // A screen open: no arrow over it
            _tc.SetAim(moon);
            UiScreens.Register("x", new FakeScreen("x"));
            UiScreens.Open("x");
            Frame();
            Assert.IsFalse(_guide.Arrow.ArrowVisible || _guide.Arrow.RingVisible);
        }

        private static bool OnEdge(Vector2 p) =>
            Mathf.Abs(p.x - GuideArrow.EdgeLeft) < 1f || Mathf.Abs(p.x - (GuideArrow.DefaultWidth - GuideArrow.EdgeRight)) < 1f
            || Mathf.Abs(p.y - GuideArrow.EdgeTop) < 1f || Mathf.Abs(p.y - (GuideArrow.DefaultHeight - GuideArrow.EdgeBottom)) < 1f;

        private sealed class FakeScreen : IScreen
        {
            private readonly string _id;
            public FakeScreen(string id) { _id = id; }
            public bool IsOpen { get; private set; }
            public void Open(string arg) { IsOpen = true; UiScreens.NotifyOpened(_id); }
            public void Close() { IsOpen = false; UiScreens.NotifyClosed(_id); }
        }

        // ---- the whole guide, played ----

        /// <summary>
        /// A scripted player from a new save does what each line says, through the real game (look, telescope, judge
        /// panel, report screen, HUD buttons, shop, star chart, saved spot), and reaches the goodbye. Every spec line
        /// is shown, every step is visited, the right HUD button glows on the way.
        /// </summary>
        [Test]
        public void FullGuideRunThrough()
        {
            Boot(MoonHigh());
            var p = _root.Progress;
            var card = Make("Card").AddComponent<CongratsCard>();
            var report = Make("Report").AddComponent<ReportScreen>();
            report.Configure(null, card);
            var shop = Make("Shop").AddComponent<ShopScreen>();
            var chart = Make("Chart").AddComponent<StarChartScreen>();
            UiScreens.Register(CongratsCard.Id, card);
            UiScreens.Register(ReportScreen.Id, report);
            UiScreens.Register(ShopScreen.Id, shop);
            UiScreens.Register(StarChartScreen.Id, chart);
            var raised = new List<GuideEvent>();
            void OnRaised(GuideEvent e) => raised.Add(e);
            GuideHooks.Raised += OnRaised;

            var lines = new List<string>();
            var steps = new HashSet<int>();
            var glows = new Dictionary<int, HashSet<GuideGlow>>();
            int moneyAtStart = p.Money, rewards = 0, tonight = 0;
            void OnReport(ReportResult r) => rewards += r.MoneyDelta;
            _root.OnReport += OnReport;
            // Plan 6: a log of something on Tonight's card pays its bonus ("Tonight bonus: +$10.")
            string zero = EventLines.BonusNotice(0), prefix = zero.Substring(0, zero.IndexOf('$') + 1); // "Tonight bonus: +$"
            void OnNotice(string n)
            {
                int at = n == null ? -1 : n.IndexOf(prefix, StringComparison.Ordinal); // alone, or after the notice before it
                if (at < 0) return;
                int amount = int.Parse(n.Substring(at + prefix.Length).TrimEnd('.'));
                Assert.AreEqual(EventLines.BonusNotice(amount), n.Substring(at), "a Tonight bonus notice");
                tonight += amount;
            }
            UiScreens.Notice += OnNotice;
            try
            {
                for (int i = 0; i < 400 && !p.GuideDone; i++)
                {
                    Frame();
                    if (p.GuideDone) break;
                    int step = p.GuideStep;
                    steps.Add(step);
                    if (lines.Count == 0 || lines[lines.Count - 1] != _guide.Line) lines.Add(_guide.Line);
                    Assert.AreEqual(_guide.Glow, _hud.Glowing, "the HUD lights what the guide asks");
                    if (!glows.TryGetValue(step, out var set)) glows[step] = set = new HashSet<GuideGlow>();
                    set.Add(_guide.Glow);
                    Act(step, report, card, shop, chart);
                }
                Frame();
            }
            finally { GuideHooks.Raised -= OnRaised; _root.OnReport -= OnReport; UiScreens.Notice -= OnNotice; }

            Assert.IsTrue(p.GuideDone, "the guide ends; last line " + _guide.Line + " at step " + p.GuideStep);
            Assert.AreEqual(GuideFlow.DoneLine, _guide.Line, "You're on your own now. Good skies.");
            Assert.AreEqual(GuideFlow.DoneLine, "You're on your own now. Good skies.");
            lines.Add(_guide.Line);
            TestContext.Out.WriteLine(string.Join("\n", lines));

            CollectionAssert.IsSubsetOf(Enumerable.Range(0, GuideFlow.DoneStep).ToList(), steps.ToList(), "every step shown");
            foreach (var l in new[]
            {
                "Look up. Find the Moon.", "Walk up to the telescope. Press T.", "Scroll until it's sharp.",
                "Press L to write down what you see.", "Open your logbook (B). Report it.", "This bright star is different. Log it.",
                "Skip to the next night.", "Find it again. Log it.", "Report it.",
                "Skip to daytime. Filter on (G). Look at the Sun.", "Save this spot.", "You're on your own now. Good skies.",
            })
                CollectionAssert.Contains(lines, l);
            Assert.IsTrue(lines.Any(l => l != null && l.StartsWith("You have ") && l.EndsWith(". Buy the solar filter.")), "the filter line");
            Assert.IsTrue(lines.Any(l => l != null && l.StartsWith("Open the star chart. Name ")), "the chart line");
            Assert.IsFalse(lines.Any(l => l != null && l.Contains("tutorial")), "no old tutorial lines");

            CollectionAssert.Contains(glows[GuideFlow.ReportMoon], GuideGlow.Logbook);
            CollectionAssert.Contains(glows[GuideFlow.NextNightStep], GuideGlow.NextNight);
            CollectionAssert.Contains(glows[GuideFlow.BuyFilter], GuideGlow.Shop);
            CollectionAssert.Contains(glows[GuideFlow.NameStar], GuideGlow.Chart);
            CollectionAssert.Contains(glows[GuideFlow.SaveSpot], GuideGlow.Spots);

            // the real hooks raised the gate events
            foreach (var e in new[]
            {
                GuideEvent.AimedAtMoon, GuideEvent.TelescopeOpened, GuideEvent.InFocus, GuideEvent.Logged, GuideEvent.ReportedMoon,
                GuideEvent.NextNight, GuideEvent.LoggedPlanetAgain, GuideEvent.ReportedPlanet, GuideEvent.BoughtFilter,
                GuideEvent.FilterOn, GuideEvent.AimedAtSun, GuideEvent.ReportedSun, GuideEvent.ChartOpened, GuideEvent.NamedStar,
                GuideEvent.SavedSpot,
            })
                CollectionAssert.Contains(raised, e);

            // the guide only points: the money is exactly the rewards less the filter
            Assert.IsTrue(p.Owned.Contains(GuideFlow.FilterItemId));
            Assert.IsTrue(p.KnownWords.Contains("Moon") && p.KnownWords.Contains("Planet") && p.KnownWords.Contains("Star"));
            var saved = SaveGame.FromJson(File.ReadAllText(_save));
            Assert.IsTrue(saved.GuideDone, "saved");

            // the guide only points: the money is exactly the start plus the report rewards and Tonight's bonuses less the filter
            Assert.Greater(rewards, 0);
            TestContext.Out.WriteLine("Tonight bonuses: $" + tonight);
            Assert.Greater(tonight, 0, "the guide's logs met Tonight's card (the bonus path ran)");
            Assert.AreEqual(moneyAtStart + rewards + tonight - GuideFlow.FilterPrice, p.Money, "rewards unchanged by the guide");

            // nothing glows; the goodbye goes after DoneSeconds
            Assert.AreEqual(GuideGlow.None, _hud.Glowing);
            GuideHooks.FinishedAt = Time.realtimeSinceStartup - (Guide.DoneSeconds - 1f);
            Frame();
            Assert.AreEqual(GuideFlow.DoneLine, _guide.Line, "still up just before");
            GuideHooks.FinishedAt = Time.realtimeSinceStartup - (Guide.DoneSeconds + 1f);
            Frame();
            Assert.IsNull(_guide.Line, "the goodbye hides after " + Guide.DoneSeconds + " s");
        }

        private LogEntry LogTruthfully()
        {
            var entry = _tc.LogNow();
            Assert.IsNotNull(entry, "logged (" + _tc.LastToast + ")");
            var o = _judge.Current;
            Assert.IsNotNull(o, "the judge panel opened");
            _judge.PickColour(null);
            _judge.PickTwinkle(o.TrueTwinkles ? TwinkleClue.Yes : TwinkleClue.No);
            // a measured disc is called a ball even when drawn small (still honest), so a planet can prove "Planet"
            _judge.PickShape(o.TrueShape == VisibleShape.Point ? ShapeSeen.Dot : ShapeSeen.Ball);
            _judge.Done();
            return entry;
        }

        private void Report(ReportScreen report, CongratsCard card, string bodyId)
        {
            var e = _root.Progress.Logbook.Entries.Last(x => x.BodyId == bodyId);
            UiScreens.Open(ReportScreen.Id + ":" + e.Number);
            if (!report.IsOpen) report.OpenFor(e.Number);
            Assert.AreEqual(Core.Report.Unknown, report.Word, "Unknown is picked");
            var r = report.Submit();
            Assert.AreEqual(Verdict.NewWord, r.Verdict, bodyId + ": " + r.Verdict);
            if (card.IsOpen) card.Close();
        }

        private void OnGlow()
        {
            switch (_guide.Glow)
            {
                case GuideGlow.NextNight: _hud.SkipToNight(); break;
                case GuideGlow.Daytime: _hud.SkipToDay(); break;
                case GuideGlow.WaitUntil: case GuideGlow.PlusHour: _hud.SkipHour(); break;
                default: Assert.Fail("target not up and nothing glows at step " + _root.Progress.GuideStep + ": " + _guide.Line); break;
            }
        }

        private void Scope(TelescopeMode m)
        {
            if (_tc.Mode == TelescopeMode.NakedEye) _tc.ToggleTelescope();
            if (_tc.Mode != m) _tc.ToggleFinder();
            Assert.AreEqual(m, _tc.Mode);
            if (m == TelescopeMode.Eyepiece && !TelescopeOptics.InFocus(_tc.Focus)) _tc.AdjustFocus(-_tc.Focus);
        }

        private void Act(int step, ReportScreen report, CongratsCard card, ShopScreen shop, StarChartScreen chart)
        {
            var p = _root.Progress;
            var t = _guide.Target;
            switch (step)
            {
                case GuideFlow.FindMoon:
                    if (!_guide.TargetUp) { OnGlow(); return; }
                    _look.SetAim(t.Horizontal);
                    return;
                case GuideFlow.OpenScope:
                    _tc.ToggleTelescope();
                    return;
                case GuideFlow.Focus:
                    if (_tc.Mode == TelescopeMode.Finder) { Assert.AreEqual(Guide.EyepieceLine, _guide.Line); _tc.ToggleFinder(); return; }
                    Assert.AreEqual(GuideFlow.FocusLine, _guide.Line);
                    _tc.AdjustFocus(-_tc.Focus);
                    return;
                case GuideFlow.LogMoon:
                    if (!_guide.TargetUp) { OnGlow(); return; }
                    _tc.SetAim(t.Horizontal);
                    LogTruthfully();
                    return;
                case GuideFlow.ReportPlanet when _guide.NotMovedYet: // a slow planet: another night, log it again
                    if (!_guide.TargetUp || _guide.TooSoon) { OnGlow(); return; }
                    Scope(TelescopeMode.Eyepiece);
                    _tc.SetAim(t.Horizontal);
                    LogTruthfully();
                    return;
                case GuideFlow.ReportMoon: case GuideFlow.ReportPlanet: case GuideFlow.ReportSun:
                    Assert.AreEqual(GuideGlow.Logbook, _guide.Glow);
                    Report(report, card, step == GuideFlow.ReportMoon ? "moon" : step == GuideFlow.ReportSun ? "sun" : GuideFlow.MovedPlanet(p));
                    return;
                case GuideFlow.LogPlanet: case GuideFlow.LogPlanetAgain:
                    if (!_guide.TargetUp || _guide.TooSoon) { OnGlow(); return; }
                    Assert.AreEqual(BodyType.Planet, t.Type);
                    Scope(TelescopeMode.Eyepiece);
                    _tc.SetAim(t.Horizontal);
                    LogTruthfully();
                    return;
                case GuideFlow.NextNightStep:
                    _hud.SkipToNight();
                    return;
                case GuideFlow.BuyFilter:
                    UiScreens.Open(ShopScreen.Id);
                    Assert.GreaterOrEqual(p.Money, GuideFlow.FilterPrice, "the filter step waits until it is affordable");
                    shop.Buy(GuideFlow.FilterItemId);
                    shop.Close();
                    return;
                case GuideFlow.LookAtSun: case GuideFlow.LogSun:
                    if (!_guide.TargetUp)
                    {
                        // night: Daytime; the Sun up but behind the roofs: Wait until
                        Assert.That(_guide.Glow, Is.EqualTo(GuideGlow.Daytime).Or.EqualTo(GuideGlow.WaitUntil));
                        OnGlow();
                        return;
                    }
                    Scope(TelescopeMode.Finder);
                    if (!_tc.FilterOn) _tc.ToggleFilter();
                    _tc.SetAim(t.Horizontal);
                    if (step == GuideFlow.LogSun) LogTruthfully();
                    return;
                case GuideFlow.NameStar:
                    if (_guide.StarLogged)
                    {
                        Assert.AreEqual(GuideGlow.Chart, _guide.Glow);
                        var e = p.Logbook.Entries.Last(x => x.BodyId != null && x.BodyId.StartsWith("hr:"));
                        UiScreens.Open(StarChartScreen.Id + ":" + e.Number);
                        if (!chart.IsOpen) chart.Open(e.Number.ToString());
                        Assert.IsTrue(_root.Catalog.TryGet(int.Parse(e.BodyId.Substring(3)), out var star));
                        chart.ClickEquatorial(new Equatorial(star.RaDeg, star.DecDeg));
                        chart.Close();
                        return;
                    }
                    if (!_guide.TargetUp) { OnGlow(); return; }
                    Scope(TelescopeMode.Eyepiece);
                    if (_tc.FilterOn) _tc.ToggleFilter();
                    _tc.SetAim(t.Horizontal);
                    LogTruthfully();
                    return;
                case GuideFlow.SaveSpot:
                    Assert.AreEqual(GuideGlow.Spots, _guide.Glow);
                    Scope(TelescopeMode.Eyepiece);
                    Assert.IsNotNull(_tc.SaveSpot());
                    return;
                default:
                    Assert.Fail("unexpected step " + step);
                    return;
            }
        }

        // ---- skip and replay ----

        [Test]
        public void SkipGuide()
        {
            Boot(MoonHigh());
            var doc = Doc("Guide");
            _guide.Configure(doc);
            Frame();
            Assert.IsNotNull(_guide.Line);
            // the overlay's small link (its click handler)
            Assert.AreEqual("Skip guide", doc.rootVisualElement.Q<Button>("skip").text);
            _guide.SkipGuide();
            Assert.IsTrue(_root.Progress.GuideDone, "Skip guide ends it");
            Assert.IsNull(_guide.Line, "no goodbye on a skip");
            Assert.IsTrue(SaveGame.FromJson(File.ReadAllText(_save)).GuideDone, "saved");
            Frame();
            Assert.AreEqual(GuideGlow.None, _hud.Glowing);
            Assert.IsFalse(_guide.Arrow.ArrowVisible || _guide.Arrow.RingVisible);

            // the menu's Skip guide does the same (Replay first, then Skip)
            var menu = Make("Menu").AddComponent<GameMenu>();
            UiScreens.Register(GameMenu.Id, menu);
            menu.Guide();
            Assert.IsFalse(_root.Progress.GuideDone);
            menu.Guide();
            Assert.IsTrue(_root.Progress.GuideDone);
            Frame();
            Assert.IsNull(_guide.Line);
        }

        [Test]
        public void ReplayGuide()
        {
            Boot(MoonHigh());
            var p = _root.Progress;
            // a player who did the Moon (word known) and skipped the guide
            p.KnownWords.Add("Moon");
            p.Discovered.Add("moon");
            GuideFlow.Skip(p);
            Frame();
            Assert.IsNull(_guide.Line);

            var menu = Make("Menu").AddComponent<GameMenu>();
            UiScreens.Register(GameMenu.Id, menu);
            menu.Open(null);
            Assert.AreEqual(GameMenu.ReplayGuideText, menu.GuideText);
            menu.Guide();
            Assert.IsFalse(p.GuideDone);
            Assert.IsFalse(menu.IsOpen, "back to the sky");
            Frame();
            Assert.AreEqual("Look up. Find the Moon.", _guide.Line, "a replay shows every step again from the first");
            _look.SetAim(_root.Snapshot.Moon.Horizontal);
            Frame();
            Assert.AreEqual("Walk up to the telescope. Press T.", _guide.Line);
            _tc.ToggleTelescope();
            _tc.ToggleFinder();
            _tc.AdjustFocus(-_tc.Focus);
            Frame();
            Assert.AreEqual(GuideFlow.LogMoon, p.GuideStep);
            LogTruthfully();
            Frame();
            Assert.AreEqual(GuideFlow.LogPlanet, p.GuideStep, "the Moon report cannot be done twice: skipped in a replay");
            Assert.IsTrue(SaveGame.FromJson(File.ReadAllText(_save)).GuideStep == GuideFlow.LogPlanet, "saved as it goes");
        }

        // ---- the Moon below the roofs ----

        [Test]
        public void GuideWithMoonDown()
        {
            var c = ContentDb.FromJson(Resources.Load<TextAsset>("Data/content").text);
            Boot(FindEvening(c, false));
            Frame();
            Assert.IsFalse(_guide.TargetUp);
            Assert.AreEqual("The Moon is down. Wait until moonrise.", _guide.Line);
            Assert.AreEqual(GuideGlow.WaitUntil, _guide.Glow, "Wait until… glows");
            Assert.AreEqual(GuideGlow.WaitUntil, _hud.Glowing);
            Assert.IsFalse(_guide.Arrow.ArrowVisible || _guide.Arrow.RingVisible, "nothing to point at");

            // Wait until… Moonrise (the real list) brings it up; the goal is back
            var wait = Make("Wait").AddComponent<WaitUntilMenu>();
            UiScreens.Register(WaitUntilMenu.Id, wait);
            _hud.WaitUntil();
            Assert.IsTrue(wait.IsOpen);
            int row = -1;
            for (int i = 0; i < wait.Rows.Count; i++) if (wait.Rows[i].Entry.Kind == WaitKind.Moonrise && wait.Rows[i].CanGo) row = i;
            Assert.GreaterOrEqual(row, 0, "a moonrise to wait for");
            Assert.IsTrue(wait.Go(row));
            for (int i = 0; i < 6 && !_guide.TargetUp; i++) { _hud.SkipHour(); Frame(); } // just risen: maybe still in the roofs' haze
            Frame();
            Assert.IsTrue(_guide.TargetUp);
            Assert.AreEqual("Look up. Find the Moon.", _guide.Line);
            Assert.AreEqual(GuideGlow.None, _guide.Glow);
            Assert.IsTrue(_guide.Arrow.ArrowVisible || _guide.Arrow.RingVisible);

            // no target at all in daylight for the Sun's step: Daytime glows instead
            _root.Progress.GuideStep = GuideFlow.LookAtSun;
            _hud.SkipToNight();
            Frame();
            Assert.AreEqual(GuideFlow.LookAtSun, _root.Progress.GuideStep);
            Assert.AreEqual("Skip to daytime. Filter on (G). Look at the Sun.", _guide.Line);
            Assert.AreEqual(GuideGlow.Daytime, _guide.Glow);
        }

        // ---- fix wave: catch-up on load ----

        /// <summary>
        /// A save from before the guide (no GuideStep, the old tutorial at step 2) with the Moon logged: the first frame
        /// after loading asks for the Moon's report, not "Look up. Find the Moon."
        /// </summary>
        [Test]
        public void GuideCatchesUpOnLoad()
        {
            Boot(MoonHigh());
            var moon = _root.Snapshot.Moon.Horizontal;
            Scope(TelescopeMode.Eyepiece);
            _tc.SetAim(moon);
            LogTruthfully();
            _tc.ToggleTelescope();
            Assert.AreEqual(TelescopeMode.NakedEye, _tc.Mode);
            _look.SetAim(new Horizontal(20.0, moon.AzDeg + 120.0)); // looking away: no AimedAtMoon on the first frame

            var json = Newtonsoft.Json.Linq.JObject.Parse(SaveGame.ToJson(_root.Progress));
            json.Remove("GuideStep");
            json.Remove("GuideDone");
            json.Remove("GuideReplay");
            json["TutorialStep"] = 2;
            File.WriteAllText(_save, json.ToString());

            _root.LoadOrNew();
            _root.RebuildSnapshot();
            Assert.IsTrue(_root.Progress.Logbook.Entries.Any(e => e.BodyId == "moon"), "the old save has the Moon logged");
            Frame();
            Assert.AreEqual("Open your logbook (B). Report it.", _guide.Line);
            Assert.AreEqual(GuideGlow.Logbook, _hud.Glowing);
        }

        // ---- fix wave: the rise search ----

        /// <summary>
        /// At "Log the planet" with no planet up that shows it moves, the clock running: the rise search (Wait until or
        /// Next night) runs once for the game hour, not for every new snapshot, and the frames allocate nothing.
        /// </summary>
        [Test]
        public void RiseSearchOncePerHourNotPerSnapshot()
        {
            Boot(MoonHigh());
            var p = _root.Progress;
            p.GuideStep = GuideFlow.LogPlanet;
            var start = Istanbul(_root).JdUtToLocal(p.JdUt);
            bool found = false;
            for (int h = 0; h < 96 && !found; h++)
            {
                p.JdUt = _root.CurrentLocation.LocalToJdUt(start.Date.AddHours(17 + h));
                _root.RebuildSnapshot();
                Frame();
                found = _guide.Target == null && _root.Snapshot.LightAltDeg <= -6.0;
            }
            Assert.IsTrue(found, "a dark hour with no planet up that shows it moves");
            Assert.AreEqual(GuideFlow.LogPlanet, p.GuideStep);
            p.JdUt = (Math.Floor(p.JdUt * 24.0) + 1.0 / 60.0) / 24.0; // one minute into the hour
            _root.RebuildSnapshot();
            Frame();
            Assert.That(_guide.Glow, Is.EqualTo(GuideGlow.WaitUntil).Or.EqualTo(GuideGlow.NextNight));
            int searches = _guide.RiseSearches;
            Assert.Greater(searches, 0, "the search ran for this hour");

            long bytes = 0;
            int snapshots = 0;
            using (var rec = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Memory, "GC Allocated In Frame"))
            {
                for (int i = 0; i < 150; i++)
                {
                    p.JdUt += 15.0 / 86400.0; // 37.5 game minutes in all: the same hour
                    _root.RebuildSnapshot();
                    snapshots++;
                    long b = rec.CurrentValue;
                    _guide.Tick();
                    bytes += rec.CurrentValue - b;
                    _hud.Refresh(); // the HUD's clock text changes every game minute (not measured)
                }
            }
            TestContext.Out.WriteLine($"guide over {snapshots} snapshots: {bytes} bytes, searches {_guide.RiseSearches - searches}");
            Assert.AreEqual(searches, _guide.RiseSearches, "no new rise search within the hour");
            Assert.Less(bytes, 2000, "no allocation while the clock runs (0 expected)");
        }

        // ---- fix wave: a slow planet logged by the player ----

        /// <summary>
        /// The player logged a slow planet (Jupiter, mid-December) on two nights: it did not move, so the guide sends
        /// them to the brightest planet up that shows it moves (not back to Jupiter), then asks for the next night.
        /// </summary>
        [Test]
        public void SlowPlanetSendsToAMover()
        {
            Boot(MoonHigh());
            var p = _root.Progress;
            const string jupiter = "planet:jupiter";
            Assert.IsFalse(_guide.MovingPlanets(_root).Contains(jupiter), "Jupiter is slow in mid-December");
            var loc = _root.CurrentLocation;
            var start = loc.JdUtToLocal(p.JdUt).Date.AddHours(18);
            SkyBody Visible(string id)
            {
                var s = _root.Snapshot;
                var b = s.Bodies.FirstOrDefault(x => x.Id == id);
                return b != null && SkyQuery.IsVisible(s, b, s.EffectiveNelm) ? b : null;
            }
            bool MoverUp()
            {
                var s = _root.Snapshot;
                return s.Bodies.Any(b => b.Type == BodyType.Planet && b.Id != jupiter && _guide.MovingPlanets(_root).Contains(b.Id)
                                         && SkyQuery.IsVisible(s, b, s.EffectiveNelm));
            }
            DateTime t1 = default;
            for (int h = 0; h < 72 && t1 == default; h++)
            {
                var t = start.AddHours(h);
                p.JdUt = loc.LocalToJdUt(t);
                _root.RebuildSnapshot();
                if (Visible(jupiter) == null || !MoverUp()) continue;
                p.JdUt = loc.LocalToJdUt(t.AddDays(1));
                _root.RebuildSnapshot();
                if (Visible(jupiter) != null && MoverUp()) t1 = t;
            }
            Assert.AreNotEqual(default(DateTime), t1, "Jupiter and a planet that moves up on two nights");

            foreach (var t in new[] { t1, t1.AddDays(1) })
            {
                p.JdUt = loc.LocalToJdUt(t);
                _root.RebuildSnapshot();
                Scope(TelescopeMode.Eyepiece);
                _tc.SetAim(Visible(jupiter).Horizontal);
                Assert.AreEqual(jupiter, LogTruthfully().BodyId);
            }
            Assert.AreEqual(MovedClue.No, Logbook.Moved(p.Logbook.Entries.First(e => e.BodyId == jupiter)), "Jupiter did not move in a night");
            p.GuideStep = GuideFlow.ReportPlanet;
            _tc.ToggleTelescope();
            Frame();
            Assert.AreEqual(GuideFlow.ReportPlanet, p.GuideStep);
            Assert.IsTrue(_guide.NotMovedYet);
            Assert.IsNull(_guide.Chase, "a mover, not Jupiter");
            Assert.IsNotNull(_guide.Target);
            Assert.AreNotEqual(jupiter, _guide.Target.Id);
            Assert.IsTrue(_guide.MovingPlanets(_root).Contains(_guide.Target.Id));
            Assert.AreEqual("This bright star is different. Log it.", _guide.Line);
            Assert.AreEqual(GuideGlow.None, _guide.Glow);
            Assert.IsTrue(_guide.Arrow.ArrowVisible || _guide.Arrow.RingVisible, "it points at the mover");

            // logged once (a minute later): the next night, then again
            string mover = _guide.Target.Id;
            p.JdUt += 1.0 / 1440.0;
            _root.RebuildSnapshot();
            Frame();
            Scope(TelescopeMode.Eyepiece);
            _tc.SetAim(_guide.Target.Horizontal);
            Assert.AreEqual(mover, LogTruthfully().BodyId);
            Frame();
            Assert.AreEqual(mover, _guide.Chase);
            Assert.IsTrue(_guide.TooSoon);
            Assert.AreEqual("Skip to the next night.", _guide.Line);
            Assert.AreEqual(GuideGlow.NextNight, _guide.Glow);
        }

        // ---- fix wave: Live sky ----

        /// <summary>Live sky runs on the real clock: nothing glows, no line asks for a skip, the arrow still points.</summary>
        [Test]
        public void LiveSkyNoGlowsNoSkips()
        {
            Boot(MoonHigh());
            var p = _root.Progress;
            var now = new DateTime(2026, 12, 15, 19, 0, 0, DateTimeKind.Utc); // 22:00 in Istanbul
            Assert.IsTrue(LiveSky.SetSpot(p, 41.0263, 28.9741, SkyChoice.Suburb, now));
            _root.Live.UtcNow = () => now;
            _root.Live.UtcOffsetHours = () => 3.0;
            _root.Live.LoadScenes = false;
            Assert.IsTrue(_root.Live.Enter());
            Assert.IsTrue(_root.IsLive);
            _root.RebuildSnapshot();

            bool pointed = false;
            foreach (int step in new[] { GuideFlow.FindMoon, GuideFlow.LogPlanet, GuideFlow.NameStar, GuideFlow.LookAtSun })
            {
                p.GuideStep = step;
                Frame();
                Assert.AreEqual(step, p.GuideStep);
                Assert.AreEqual(GuideGlow.None, _guide.Glow, "nothing glows in Live sky, step " + step);
                Assert.AreEqual(GuideGlow.None, _hud.Glowing);
                StringAssert.DoesNotContain("Skip", _guide.Line);
                StringAssert.DoesNotContain("Wait until", _guide.Line);
                if (_guide.TargetUp && _guide.Target != null)
                {
                    _look.SetAim(new Horizontal(Math.Max(5.0, _guide.Target.Horizontal.AltDeg), _guide.Target.Horizontal.AzDeg + 100.0));
                    Frame();
                    Assert.IsTrue(_guide.Arrow.ArrowVisible || _guide.Arrow.RingVisible, "the arrow still points, step " + step);
                    pointed = true;
                }
                else Assert.AreEqual(step == GuideFlow.LookAtSun ? "Come back by day." : "It's not up now. Try later.", _guide.Line);
            }
            Assert.IsTrue(pointed, "a target up at 22:00");

            // Next night does nothing on the real clock: the guide does not hear it
            int nights = 0;
            void OnRaised(GuideEvent e) { if (e == GuideEvent.NextNight) nights++; }
            GuideHooks.Raised += OnRaised;
            try { _hud.SkipToNight(); }
            finally { GuideHooks.Raised -= OnRaised; }
            Assert.AreEqual(0, nights, "no NextNight when the clock did not move");
        }

        // ---- fix wave: what the logbook lights ----

        /// <summary>Report glows only on the step's own body (none while the planet has not moved); Chart only on the star to name.</summary>
        [Test]
        public void LogbookGlowsOnlyTheStepsBody()
        {
            Boot(MoonHigh());
            var p = _root.Progress;
            double jd = p.JdUt;
            var moon = p.Logbook.Log("moon", new Observation { JdUt = jd, TruePosition = new Equatorial(10, 5) });
            var sun = p.Logbook.Log("sun", new Observation { JdUt = jd, TruePosition = new Equatorial(250, -23) });
            var mars = p.Logbook.Log("planet:mars", new Observation { JdUt = jd, TruePosition = new Equatorial(150, 10) });
            var named = p.Logbook.Log("hr:2061", new Observation { JdUt = jd, TruePosition = new Equatorial(88.8, 7.4) });
            named.LearnedNames.Add("Betelgeuse");
            var sirius = p.Logbook.Log(SiriusIdOf(), new Observation { JdUt = jd, TruePosition = new Equatorial(101.3, -16.7) });
            var rigel = p.Logbook.Log("hr:1713", new Observation { JdUt = jd, TruePosition = new Equatorial(78.6, -8.2) });
            var all = new[] { moon, sun, mars, named, sirius, rigel };

            string Lit(Func<LogEntry, bool> glows) => string.Join(",", all.Where(glows).Select(e => e.BodyId));
            p.GuideStep = GuideFlow.ReportMoon;
            Assert.AreEqual("moon", Lit(e => GuideHooks.ReportGlows(e, _root)));
            p.GuideStep = GuideFlow.ReportSun;
            Assert.AreEqual("sun", Lit(e => GuideHooks.ReportGlows(e, _root)));
            p.GuideStep = GuideFlow.ReportPlanet;
            Assert.AreEqual("", Lit(e => GuideHooks.ReportGlows(e, _root)), "the planet has not moved yet: no Report glows");
            p.Logbook.Log("planet:mars", new Observation { JdUt = jd + 1.0, TruePosition = new Equatorial(150.6, 10) });
            Assert.AreEqual("planet:mars", Lit(e => GuideHooks.ReportGlows(e, _root)), "moved: its Report glows");
            p.GuideStep = GuideFlow.LogPlanet;
            Assert.AreEqual("", Lit(e => GuideHooks.ReportGlows(e, _root)));

            p.GuideStep = GuideFlow.NameStar;
            Assert.AreEqual(SiriusIdOf(), Lit(e => GuideHooks.ChartGlows(e, _root)), "the star to name only, not one already named");
            Frame();
            Assert.AreEqual("Open the star chart. Name Sirius.", _guide.Line);
            sirius.LearnedNames.Add("Sirius");
            Assert.AreEqual("hr:1713", Lit(e => GuideHooks.ChartGlows(e, _root)));
            p.GuideStep = GuideFlow.SaveSpot;
            Assert.AreEqual("", Lit(e => GuideHooks.ChartGlows(e, _root)));
            p.GuideDone = true;
            p.GuideStep = GuideFlow.ReportMoon;
            Assert.AreEqual("", Lit(e => GuideHooks.ReportGlows(e, _root)), "nothing with the guide off");
        }

        /// <summary>Easy: the line names the star, so the chart never glows and the line stays at "Log it."</summary>
        [Test]
        public void GuideEasyNoChartGlow()
        {
            Boot(new DateTime(2027, 1, 10, 23, 30, 0)); // Sirius is high
            var p = _root.Progress;
            ModeRules.SetMode(p, GameMode.Easy);
            var sirius = p.Logbook.Log(SiriusIdOf(), new Observation { JdUt = p.JdUt, TruePosition = new Equatorial(101.3, -16.7) });
            p.GuideStep = GuideFlow.NameStar;
            Assert.IsFalse(GuideHooks.ChartGlows(sirius, _root));
            Frame();
            Assert.AreEqual("Find Sirius. Log it.", _guide.Line);
            Assert.AreNotEqual(GuideGlow.Chart, Guide.CurrentGlow);
        }

        /// <summary>
        /// Easy at the filter step with too little money, on the real path: the chart step's "Find Sirius. Log it.",
        /// the log names Sirius at once (EasyMode.Name), the spot is saved, and back at the filter the line still names
        /// Sirius as the thing to report, until it is reported.
        /// </summary>
        [Test]
        public void EasyBuyFilterLineFollowsTheStarState()
        {
            Boot(new DateTime(2027, 1, 10, 23, 30, 0)); // Sirius is high
            var p = _root.Progress;
            ModeRules.SetMode(p, GameMode.Easy);
            p.Money = 100; // the Moon and the planet paid, short of the filter: the chart step first
            p.GuideStep = GuideFlow.NameStar;
            Frame();
            Assert.AreEqual("Find Sirius. Log it.", _guide.Line);
            Assert.IsTrue(_guide.TargetUp);
            Scope(TelescopeMode.Eyepiece);
            _tc.SetAim(_guide.Target.Horizontal);
            var entry = LogTruthfully();
            Assert.AreEqual(SiriusIdOf(), entry.BodyId);
            Assert.IsNotEmpty(entry.LearnedNames, "Easy names it as it is logged");
            Frame();
            Assert.AreEqual(GuideFlow.SaveSpot, p.GuideStep);
            Assert.IsNotNull(_tc.SaveSpot());
            Frame();
            Assert.AreEqual(GuideFlow.BuyFilter, p.GuideStep, "chart and spot done: back to the filter");
            Assert.AreEqual(100, p.Money);
            Assert.AreEqual("You have $100. Report Sirius for more.", _guide.Line);
            Assert.IsNull(_guide.Target, "the star state only: no arrow target at the filter step");

            var r = _root.SubmitReport(new Core.Report { EntryNumber = entry.Number, Word = Core.Report.Unknown });
            Assert.AreEqual(Verdict.NewWord, r.Verdict);
            Assert.AreEqual(GuideFlow.BuyFilter, p.GuideStep);
            p.Money = 100; // as if spent elsewhere: the tip is spent too
            _root.RebuildSnapshot(); // a new snapshot makes the guide pick its target and star state again
            Frame();
            Assert.AreEqual("You have $100. Report a new find for more.", _guide.Line);
        }

        /// <summary>Easy at the chart step with the star logged but not named (logged in Normal): the line says find it, so the arrow points.</summary>
        [Test]
        public void EasyNameStarArrowPoints()
        {
            Boot(new DateTime(2027, 1, 10, 23, 30, 0)); // Sirius is high
            var p = _root.Progress;
            p.Logbook.Log(SiriusIdOf(), new Observation { JdUt = p.JdUt, TruePosition = new Equatorial(101.3, -16.7) });
            p.GuideStep = GuideFlow.NameStar;
            Frame();
            Assert.AreEqual("Open the star chart. Name Sirius.", _guide.Line);
            var t = _guide.Target.Horizontal;
            _look.SetAim(new Horizontal(Math.Max(5.0, t.AltDeg), t.AzDeg + 100.0));
            Frame();
            Assert.IsFalse(_guide.Arrow.ArrowVisible || _guide.Arrow.RingVisible, "Normal: the chart step, no arrow");

            ModeRules.SetMode(p, GameMode.Easy);
            Assert.AreEqual(GuideFlow.NameStar, p.GuideStep);
            Frame();
            Assert.AreEqual("Find Sirius. Log it.", _guide.Line);
            Assert.IsTrue(_guide.TargetUp);
            Assert.IsTrue(_guide.Arrow.ArrowVisible || _guide.Arrow.RingVisible, "Easy: the line says find it, the arrow points");
        }

        private static string SiriusIdOf() => Guide.SiriusId;

        // ---- fix wave: the Moon up but too faint ----

        /// <summary>A daytime crescent above the roofs cannot be seen: Next night glows, not "The Moon is down. Wait until moonrise."</summary>
        [Test]
        public void FaintMoonAboveRoofsSkipsToTonight()
        {
            Boot(MoonHigh());
            var p = _root.Progress;
            var loc = _root.CurrentLocation;
            // A daytime Moon above the roofs. The game's Moon is never fainter than magnitude -7.7, so a hazy day (a
            // brighter sky limit) stands in for the thin crescent the eye cannot pick out.
            bool found = false;
            for (var t = new DateTime(2026, 12, 16, 9, 0, 0); t < new DateTime(2027, 1, 15) && !found; t = t.AddHours(1))
            {
                double jd = loc.LocalToJdUt(t);
                var b = SkyModel.SolarSystem(jd, loc, 1.0);
                var moonH = b[1].Horizontal;
                if (b[0].Horizontal.AltDeg < 10.0 || moonH.AltDeg <= Math.Max(0.0, loc.MaskAltAt(moonH.AzDeg)) + 5.0) continue;
                p.JdUt = jd;
                _root.RebuildSnapshot();
                found = true;
            }
            Assert.IsTrue(found, "a daytime Moon above the roofs");
            var snap = _root.Snapshot;
            snap.EffectiveNelm = Extinction.ApparentMag(snap.Moon.Magnitude, snap.Moon.Horizontal.AltDeg, loc) - 0.5;
            Assert.IsFalse(SkyQuery.IsVisible(snap, snap.Moon, snap.EffectiveNelm), "too faint to see");
            Assert.IsTrue(SkyQuery.AboveRoofs(snap, snap.Moon));
            p.GuideStep = GuideFlow.FindMoon;
            Frame();
            Assert.IsFalse(_guide.TargetUp);
            Assert.IsTrue(_guide.TargetAboveRoofs);
            Assert.AreEqual("Skip to tonight.", _guide.Line);
            Assert.AreEqual(GuideGlow.NextNight, _guide.Glow);
            Assert.AreEqual(GuideGlow.NextNight, _hud.Glowing);
            p.GuideStep = GuideFlow.LogMoon;
            Frame();
            Assert.AreEqual("Skip to tonight.", _guide.Line);
            Assert.AreEqual(GuideGlow.NextNight, _guide.Glow);
        }

        // ---- fix wave: the telescope's own hooks ----

        /// <summary>The telescope moves the guide by itself (no guide frame): T opens it, scrolling sharp passes Focus.</summary>
        [Test]
        public void TelescopeHooksMoveTheGuideWithoutAFrame()
        {
            Boot(MoonHigh());
            var p = _root.Progress;
            p.GuideStep = GuideFlow.OpenScope;
            _tc.ToggleTelescope();
            Assert.AreNotEqual(TelescopeMode.NakedEye, _tc.Mode);
            Assert.Greater(p.GuideStep, GuideFlow.OpenScope, "SetMode raised TelescopeOpened");

            if (_tc.Mode != TelescopeMode.Eyepiece) _tc.ToggleFinder();
            Assert.AreEqual(TelescopeMode.Eyepiece, _tc.Mode);
            _tc.AdjustFocus(0.5 - _tc.Focus); // blurred (the only focus saved)
            Assert.IsFalse(TelescopeOptics.InFocus(_tc.Focus));
            Assert.AreEqual(1, p.Focus.Count);
            p.GuideStep = GuideFlow.Focus;
            _tc.AdjustFocus(-_tc.Focus);
            Assert.IsTrue(TelescopeOptics.InFocus(_tc.Focus));
            Assert.AreEqual(GuideFlow.LogMoon, p.GuideStep, "AdjustFocus raised InFocus");
        }

        // ---- fix wave: the flip line ----

        [Test]
        public void FlipToastGoesWithTheEyepiece()
        {
            Boot(MoonHigh());
            _root.Progress.SeenFlipTip = false;
            _tc.ToggleTelescope();
            if (_tc.Mode != TelescopeMode.Eyepiece) _tc.ToggleFinder();
            Assert.AreEqual(TelescopeMode.Eyepiece, _tc.Mode);
            Assert.AreEqual(TelescopeController.FlipTipMessage, _tc.Message);
            _tc.ToggleFinder();
            Assert.AreEqual(TelescopeMode.Finder, _tc.Mode);
            Assert.AreNotEqual(TelescopeController.FlipTipMessage, _tc.Message, "the flip line goes with the eyepiece");
        }

        // ---- fix wave 2: the Sun behind the roofs ----

        private WaitUntilMenu WaitMenu()
        {
            var wait = Make("Wait").AddComponent<WaitUntilMenu>();
            UiScreens.Register(WaitUntilMenu.Id, wait);
            return wait;
        }

        /// <summary>
        /// The Sun's step on a spring morning (10 Apr 2027, 08:45): the Sun is up but behind the east roofs. Wait until
        /// glows (not Daytime, which would land behind the roofs again), its Daytime line has a Go, and Go brings the
        /// Sun above the roofs.
        /// </summary>
        [Test]
        public void SunBehindRoofs_WaitUntilDaytime()
        {
            Boot(new DateTime(2027, 4, 10, 8, 45, 0));
            var p = _root.Progress;
            p.Owned.Add(GuideFlow.FilterItemId);
            p.GuideStep = GuideFlow.LookAtSun;
            var sun = _root.Snapshot.Sun.Horizontal;
            Assert.Greater(sun.AltDeg, 0.0, "the Sun is up");
            Assert.LessOrEqual(sun.AltDeg, _root.CurrentLocation.MaskAltAt(sun.AzDeg), "behind the roofs");
            var wait = WaitMenu();
            Frame();
            Assert.AreEqual(GuideFlow.LookAtSun, p.GuideStep);
            Assert.IsFalse(_guide.TargetUp);
            Assert.AreEqual(GuideGlow.WaitUntil, _guide.Glow, "Wait until glows, not Daytime");
            Assert.AreEqual(GuideGlow.WaitUntil, _hud.Glowing);

            _hud.WaitUntil();
            Assert.IsTrue(wait.IsOpen);
            int row = wait.IndexOf(WaitKind.Daytime);
            Assert.GreaterOrEqual(row, 0);
            Assert.IsTrue(wait.Rows[row].CanGo, "Daytime has a Go: " + wait.Rows[row].When);
            Assert.IsTrue(wait.Go(row));
            Frame();
            Assert.IsTrue(_guide.TargetUp, "the Sun above the roofs");
            Assert.AreEqual(GuideGlow.None, _guide.Glow);
            Assert.AreEqual(GuideFlow.LookAtSun, p.GuideStep);
        }

        /// <summary>
        /// Every month (the 10th of 2027, from 08:00 and 21:00), following the lit button: Daytime is the HUD's Daytime,
        /// Wait until is the menu's Daytime line and Go. The Sun is up within 3 presses. The HUD's Daytime lands behind
        /// the roofs in some months (the reason for the fix).
        /// </summary>
        [Test]
        public void SunStep_EveryMonth_UpWithinThreePresses()
        {
            Boot(new DateTime(2027, 1, 10, 8, 0, 0));
            var p = _root.Progress;
            p.Owned.Add(GuideFlow.FilterItemId);
            var loc = _root.CurrentLocation;
            var wait = WaitMenu();
            var behind = new SortedSet<int>();
            for (int month = 1; month <= 12; month++)
                foreach (int hour in new[] { 8, 21 })
                {
                    p.JdUt = loc.LocalToJdUt(new DateTime(2027, month, 10, hour, 0, 0));
                    p.GuideStep = GuideFlow.LookAtSun;
                    _root.RebuildSnapshot();
                    Frame();
                    string at = " " + month + "/" + hour;
                    int presses = 0;
                    for (; presses < 3 && !_guide.TargetUp; presses++)
                    {
                        Assert.AreEqual(_guide.Glow, _hud.Glowing, at);
                        if (_guide.Glow == GuideGlow.Daytime)
                        {
                            _hud.SkipToDay();
                            Frame();
                            if (!_guide.TargetUp) behind.Add(month);
                        }
                        else if (_guide.Glow == GuideGlow.WaitUntil)
                        {
                            _hud.WaitUntil();
                            Assert.IsTrue(wait.IsOpen, at);
                            int row = wait.IndexOf(WaitKind.Daytime);
                            Assert.IsTrue(row >= 0 && wait.Rows[row].CanGo, "Daytime has a Go" + at);
                            Assert.IsTrue(wait.Go(row), at);
                            Frame();
                        }
                        else Assert.Fail("Sun not up and " + _guide.Glow + " glows" + at);
                    }
                    Assert.IsTrue(_guide.TargetUp, "the Sun up within 3 presses" + at);
                    Assert.AreEqual(GuideFlow.LookAtSun, p.GuideStep, at);
                }
            TestContext.Out.WriteLine("Daytime landed behind the roofs in months: " + string.Join(",", behind));
            Assert.Greater(behind.Count, 0, "the 20 degree landing is behind the roofs in some months");
        }

        /// <summary>Live sky: the Sun above the horizon but behind the roofs is "not up now", not "Come back by day."</summary>
        [Test]
        public void LiveSun_BehindRoofs_IsNotUpNow()
        {
            Boot(MoonHigh());
            var p = _root.Progress;
            var now = new DateTime(2026, 12, 15, 19, 0, 0, DateTimeKind.Utc);
            Assert.IsTrue(LiveSky.SetSpot(p, 41.0263, 28.9741, SkyChoice.Suburb, now));
            _root.Live.UtcNow = () => now;
            _root.Live.UtcOffsetHours = () => 3.0;
            _root.Live.LoadScenes = false;
            Assert.IsTrue(_root.Live.Enter());
            // the Live sky clock and spot moved by hand: a spring morning on the street (the Sun behind the east roofs)
            var street = Istanbul(_root);
            typeof(LiveSkyController).GetProperty("Location").SetValue(_root.Live, street);
            typeof(LiveSkyController).GetProperty("JdUt").SetValue(_root.Live, street.LocalToJdUt(new DateTime(2027, 4, 10, 8, 45, 0)));
            _root.RebuildSnapshot();
            Assert.IsTrue(_root.IsLive);
            var sun = _root.Snapshot.Sun.Horizontal;
            Assert.Greater(sun.AltDeg, 0.0);
            Assert.LessOrEqual(sun.AltDeg, street.MaskAltAt(sun.AzDeg));
            p.GuideStep = GuideFlow.LookAtSun;
            Frame();
            Assert.IsFalse(_guide.TargetUp);
            Assert.AreEqual("It's not up now. Try later.", _guide.Line);
            Assert.AreEqual(GuideGlow.None, _guide.Glow);
        }

        /// <summary>
        /// At night, the planet not up but rising later tonight: Wait until glows and the line says so ("It rises later.
        /// Wait until it rises."), not "Skip to tonight.". Next night glowing keeps "Skip to tonight.".
        /// </summary>
        [Test]
        public void PlanetRisesLater_LineMatchesWaitUntil()
        {
            Boot(MoonHigh());
            var p = _root.Progress;
            var loc = _root.CurrentLocation;
            var start = loc.JdUtToLocal(p.JdUt).Date.AddHours(17);
            bool waitSeen = false;
            for (int h = 0; h < 24 * 20 && !waitSeen; h++)
            {
                p.JdUt = loc.LocalToJdUt(start.AddHours(h));
                p.GuideStep = GuideFlow.LogPlanet;
                _root.RebuildSnapshot();
                Frame();
                if (_guide.TargetUp) continue;
                if (_guide.Glow == GuideGlow.WaitUntil)
                {
                    Assert.AreEqual("It rises later. Wait until it rises.", _guide.Line, "at " + start.AddHours(h));
                    waitSeen = true;
                }
                else if (_guide.Glow == GuideGlow.NextNight) Assert.AreEqual(GuideFlow.SkipToTonightLine, _guide.Line);
            }
            Assert.IsTrue(waitSeen, "a night hour with a planet rising later");
        }

        /// <summary>Live sky: a career log dated after the live clock is not "too soon" (it never would end).</summary>
        [Test]
        public void LiveTooSoon_IgnoresCareerLogsAfterTheLiveClock()
        {
            Boot(MoonHigh());
            var p = _root.Progress;
            var now = new DateTime(2026, 12, 15, 19, 0, 0, DateTimeKind.Utc);
            Assert.IsTrue(LiveSky.SetSpot(p, 41.0263, 28.9741, SkyChoice.Suburb, now));
            _root.Live.UtcNow = () => now;
            _root.Live.UtcOffsetHours = () => 3.0;
            _root.Live.LoadScenes = false;
            Assert.IsTrue(_root.Live.Enter());
            _root.RebuildSnapshot();
            double live = _root.NowJdUt;
            p.Logbook.Log("planet:mars", new Observation { JdUt = live + 30.0, TruePosition = new Equatorial(150, 10) });
            p.GuideStep = GuideFlow.LogPlanetAgain;
            Frame();
            Assert.AreEqual(GuideFlow.LogPlanetAgain, p.GuideStep);
            Assert.IsFalse(_guide.TooSoon, "a career log after the live clock");
            // a log just before the live clock is too soon
            p.Logbook.Log("planet:mars", new Observation { JdUt = live - 1.0 / 24.0, TruePosition = new Equatorial(150, 10) });
            p.Logbook.Entries.First(e => e.BodyId == "planet:mars").Observations.RemoveAll(o => o.JdUt > live);
            GuideHooks.Refresh(_root);
            Frame();
            Assert.IsTrue(_guide.TooSoon, "logged an hour ago");
        }

        // ---- no per-frame allocation ----

        [Test]
        public void NoPerFrameAlloc()
        {
            Boot(MoonHigh());
            var doc = Doc("Guide");
            _guide.Configure(doc);
            var moon = _root.Snapshot.Moon.Horizontal;
            _look.SetAim(new Horizontal(20.0, moon.AzDeg + 90.0));
            object sink = null;
            bool flip = false;
            void Frames()
            {
                // the arrow moves every frame (the look swings back and forth): the line and target stay
                flip = !flip;
                _look.SetAim(new Horizontal(20.0, moon.AzDeg + (flip ? 90.0 : 95.0)));
                _guide.Tick();
                _hud.Refresh();
            }
            long Measure(Action a)
            {
                for (int i = 0; i < 300; i++) a();
                using (var rec = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Memory, "GC Allocated In Frame"))
                {
                    long b = rec.CurrentValue;
                    for (int i = 0; i < 1000; i++) a();
                    return rec.CurrentValue - b;
                }
            }
            long control = Measure(() => sink = new object[4]);
            Assert.Greater(control, 16000, "control: the counter sees allocations");
            long bytes = Measure(Frames);
            Assert.IsTrue(_guide.Arrow.ArrowVisible, "measured with the arrow up");
            Assert.AreEqual("Look up. Find the Moon.", _guide.Line);
            TestContext.Out.WriteLine($"guide: {bytes} bytes / 1000 frames (control {control})");
            Assert.Less(bytes, 2000, "no per-frame allocation (0 expected)");

            // the planet step (target picked from the whole sky) and the ring
            _root.Progress.GuideStep = GuideFlow.NameStar;
            _guide.Tick();
            if (_guide.Target != null) _look.SetAim(_guide.Target.Horizontal);
            bytes = Measure(() => { _guide.Tick(); _hud.Refresh(); });
            TestContext.Out.WriteLine($"guide, star step: {bytes} bytes / 1000 frames");
            Assert.Less(bytes, 2000, "no per-frame allocation at the star step");
            _ = sink;
        }
    }
}
