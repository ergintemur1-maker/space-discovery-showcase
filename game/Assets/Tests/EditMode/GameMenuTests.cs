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
using UnityEditor.SceneManagement;
using UnityEngine;

namespace StarDiscovery.Tests
{
    /// <summary>
    /// Plan 4 Task 3: the Esc game menu (pauses the game clock, restores it exactly), How to play, Controls (built from
    /// the real bindings), Goals, Skip/Replay guide and Exit (saves first). Temp saves only.
    /// </summary>
    public class GameMenuTests
    {
        private readonly List<GameObject> _gos = new List<GameObject>();
        private readonly List<string> _notices = new List<string>();
        private string _save, _previous;
        private bool _openedScene;
        private GameRoot _root;
        private GameMenu _menu;
        private HowToPlayScreen _howTo;
        private ControlsScreen _controls;
        private GoalsScreen _goals;

        [SetUp]
        public void SetUp()
        {
            _previous = EditorSceneManager.GetActiveScene().path;
            _openedScene = false;
            UiScreens.Reset();
            UiScreens.Notice += OnNotice;
            _save = Path.Combine(Path.GetTempPath(), "sd_menu_" + Guid.NewGuid().ToString("N") + ".json");
        }

        [TearDown]
        public void TearDown()
        {
            GameMenu.Quit = null;
            UiScreens.Notice -= OnNotice;
            UiScreens.Reset();
            foreach (var g in _gos) if (g != null) UnityEngine.Object.DestroyImmediate(g);
            _gos.Clear();
            _notices.Clear();
            foreach (var f in Directory.GetFiles(Path.GetDirectoryName(_save), Path.GetFileName(_save) + "*")) File.Delete(f);
            if (_openedScene && !string.IsNullOrEmpty(_previous)) EditorSceneManager.OpenScene(_previous, OpenSceneMode.Single);
        }

        private void OnNotice(string t) => _notices.Add(t);

        private GameObject Make(string name) { var g = new GameObject(name); _gos.Add(g); return g; }

        private void Boot()
        {
            var go = Make("GameRoot");
            go.AddComponent<GameClock>();
            _root = go.AddComponent<GameRoot>();
            _root.SavePath = _save;
            _root.Boot();
            _root.EnsureReady();
            _root.Progress.LocationId = "istanbul_street";
            _root.Progress.JdUt = _root.CurrentLocation.LocalToJdUt(new DateTime(2026, 12, 15, 21, 0, 0));
            _root.RebuildSnapshot();
        }

        /// <summary>The menu and its three pages on one object, registered (edit mode: OnEnable does not run).</summary>
        private void MakeMenu(TelescopeController tc = null)
        {
            var go = Make("Menu");
            _menu = go.AddComponent<GameMenu>();
            _howTo = go.AddComponent<HowToPlayScreen>();
            _controls = go.AddComponent<ControlsScreen>();
            _goals = go.AddComponent<GoalsScreen>();
            _menu.Controller = tc;
            UiScreens.Register(GameMenu.Id, _menu);
            UiScreens.Register(HowToPlayScreen.Id, _howTo);
            UiScreens.Register(ControlsScreen.Id, _controls);
            UiScreens.Register(GoalsScreen.Id, _goals);
        }

        private static bool Esc() => UiScreens.HandleKeys(true, false);

        private sealed class FakeScreen : IScreen
        {
            private readonly string _id;
            public FakeScreen(string id) { _id = id; }
            public bool IsOpen { get; private set; }
            public void Open(string arg) { IsOpen = true; UiScreens.NotifyOpened(_id); }
            public void Close() { IsOpen = false; UiScreens.NotifyClosed(_id); }
        }

        // ---- the menu and the clock ----

        [Test]
        public void EscOpensAndPauses()
        {
            Boot();
            MakeMenu();
            var clock = _root.Clock;
            clock.Scale = 600;
            double jd = _root.Progress.JdUt;
            clock.Tick(1f);
            Assert.AreEqual(jd + 600.0 / 86400.0, _root.Progress.JdUt, 1e-9, "the clock runs before");

            Assert.IsTrue(Esc(), "Esc with nothing open opens the menu");
            Assert.IsTrue(_menu.IsOpen);
            Assert.AreEqual(GameMenu.Id, UiScreens.Top);
            Assert.IsTrue(UiScreens.AnyOpen, "look and telescope input stand down");
            Assert.IsTrue(clock.Paused);
            Assert.AreEqual(0.0, clock.EffectiveScale, "the game clock stands still");
            Assert.AreEqual(600.0, clock.Scale, "the chosen speed is kept");
            jd = _root.Progress.JdUt;
            clock.Tick(30f);
            Assert.AreEqual(jd, _root.Progress.JdUt, "no game time passes while the menu is open");

            CollectionAssert.AreEqual(new[]
            {
                "Resume", "How to play", "Controls", "Goals", "Tonight", "Shop", "Saved spots", "Mode", "Skip guide", "New game", "Exit",
            }, _menu.Items, "the items, in order");

            Assert.IsTrue(Esc(), "Esc again closes it");
            Assert.IsFalse(_menu.IsOpen);
            Assert.IsFalse(clock.Paused);
            Assert.IsFalse(UiScreens.AnyOpen);

            // Esc while another screen is open closes that screen, never opens the menu over it
            var shop = new FakeScreen("shop");
            UiScreens.Register("shop", shop);
            UiScreens.Open("shop");
            Assert.IsTrue(Esc());
            Assert.IsFalse(shop.IsOpen, "Esc closed the shop");
            Assert.IsFalse(_menu.IsOpen, "and did not open the menu");
            Assert.IsFalse(clock.Paused);
            Assert.IsTrue(Esc());
            Assert.IsTrue(_menu.IsOpen, "the next Esc opens the menu");

            // the judge panel takes Esc: no menu over it
            Assert.IsTrue(Esc());
            var judge = Make("Judge").AddComponent<JudgePanel>();
            judge.Open(new Observation());
            Assert.IsTrue(JudgePanel.AnyOpen);
            Assert.IsFalse(Esc());
            Assert.IsFalse(_menu.IsOpen);
            judge.Done();
        }

        [Test]
        public void ResumeRestoresClockScale()
        {
            Boot();
            MakeMenu();
            var clock = _root.Clock;
            foreach (double scale in new[] { 1.0, 60.0, 600.0 })
            {
                clock.Scale = scale;
                _menu.Open(null);
                Assert.IsTrue(clock.Paused);
                _menu.Open(null); // opening twice holds the clock once
                _menu.Resume();
                Assert.IsFalse(_menu.IsOpen);
                Assert.IsFalse(clock.Paused, "one Resume frees the clock at " + scale);
                Assert.AreEqual(scale, clock.Scale, "the same speed as before");
                Assert.AreEqual(scale, clock.EffectiveScale);
                double jd = _root.Progress.JdUt;
                clock.Tick(2f);
                Assert.AreEqual(jd + 2.0 * scale / 86400.0, _root.Progress.JdUt, 1e-9);
            }

            // a page from the menu: Esc goes back to the menu (still paused), the next Esc resumes
            clock.Scale = 60;
            Assert.IsTrue(Esc());
            _menu.HowToPlay();
            Assert.IsTrue(_howTo.IsOpen);
            Assert.AreEqual(HowToPlayScreen.Id, UiScreens.Top);
            Assert.IsTrue(Esc());
            Assert.IsFalse(_howTo.IsOpen, "Esc closes the page first");
            Assert.IsTrue(_menu.IsOpen, "back at the menu");
            Assert.IsTrue(clock.Paused);
            _menu.Controls();
            Assert.IsTrue(_controls.IsOpen);
            Assert.IsTrue(Esc());
            _menu.Goals();
            Assert.IsTrue(_goals.IsOpen);
            _menu.Resume(); // Resume with a page open closes both
            Assert.IsFalse(_goals.IsOpen);
            Assert.IsFalse(_menu.IsOpen);
            Assert.IsFalse(clock.Paused);
            Assert.AreEqual(60.0, clock.Scale);

            // Shop and Saved spots leave the menu (the clock runs again) and open those screens
            var shop = new FakeScreen("shop");
            var spots = new FakeScreen(SavedSpotsScreen.Id);
            UiScreens.Register("shop", shop);
            UiScreens.Register(SavedSpotsScreen.Id, spots);
            _menu.Open(null);
            _menu.Shop();
            Assert.IsTrue(shop.IsOpen);
            Assert.IsFalse(_menu.IsOpen);
            Assert.IsFalse(clock.Paused);
            shop.Close();
            _menu.Open(null);
            _menu.SavedSpots();
            Assert.IsTrue(spots.IsOpen);
            Assert.IsFalse(_menu.IsOpen);
            Assert.IsFalse(clock.Paused);
            spots.Close();

            // the menu object going away (a scene change) never leaves the clock held
            _menu.Open(null);
            Assert.IsTrue(clock.Paused);
            UnityEngine.Object.DestroyImmediate(_menu.gameObject);
            Assert.IsFalse(clock.Paused, "a destroyed menu holds nothing");
            Assert.AreEqual(60.0, clock.EffectiveScale);
        }

        [Test]
        public void ExitSavesFirst()
        {
            Boot();
            MakeMenu();
            _root.Progress.Money = 4321;
            _root.Progress.JdUt += 0.5;
            double jd = _root.Progress.JdUt;
            Assert.IsFalse(File.Exists(_save) && SaveGame.FromJson(File.ReadAllText(_save)).Money == 4321);
            int quits = 0;
            PlayerProgress onDisk = null;
            GameMenu.Quit = () =>
            {
                quits++;
                onDisk = SaveGame.FromJson(File.ReadAllText(_save)); // what the disk holds when the game quits
            };
            _menu.Open(null);
            _menu.Exit();
            Assert.AreEqual(1, quits, "Exit quits");
            Assert.IsNotNull(onDisk, "the save was written before quitting");
            Assert.AreEqual(4321, onDisk.Money);
            Assert.AreEqual(jd, onDisk.JdUt, 1e-9);
            Assert.IsFalse(_root.Clock.Paused);
        }

        // ---- controls ----

        [Test]
        public void ControlsListsEveryKey()
        {
            Boot();
            MakeMenu();
            _menu.Open(null);
            _menu.Controls();
            var rows = _controls.Rows;
            var all = GameControls.All;
            Assert.GreaterOrEqual(all.Count, 15);
            Assert.AreEqual(all.Count, rows.Count, "one row per control, one page");
            for (int i = 0; i < all.Count; i++)
            {
                Assert.AreEqual(all[i].Input, rows[i].Input, all[i].Name);
                Assert.AreEqual(all[i].Action, rows[i].Action, all[i].Name);
                Assert.IsFalse(string.IsNullOrEmpty(rows[i].Input), all[i].Name);
                Assert.LessOrEqual(rows[i].Action.Length, 40, "a few words: " + rows[i].Action);
            }
            var inputs = rows.Select(r => r.Input).ToList();
            foreach (var k in new[] { "Arrows", "T", "F", "E", "G", "L", "P", "[ ]", "B", "Esc", "Right drag", "Scroll (eyepiece)" })
                CollectionAssert.Contains(inputs, k);

            // The bindings are the ones the game reads: no script reads a key or mouse button except through GameControls,
            // and every control is read somewhere: a call that reads it (Pressed, Held, Clicked, Scroll, UiButton), in
            // code, not in a comment or on the pages that only show the bindings (How to play, Controls).
            string dir = Path.Combine(Application.dataPath, "Scripts", "Game");
            var files = Directory.GetFiles(dir, "*.cs", SearchOption.AllDirectories);
            var raw = new Regex(@"\b\w+Key\s*\.\s*(wasPressedThisFrame|isPressed|wasReleasedThisFrame)|\.(leftButton|rightButton|middleButton)\b"
                                + @"|\bscroll\s*\.\s*ReadValue|\bkb\s*\[|\[\s*Key\.|\bInput\.Get(Key|Mouse)|\bKeyCode\.|\.delta\.y\b");
            var reads = new Regex(@"GameControls\.(\w+)\.(Pressed|Held|Clicked|Scroll|UiButton)\b");
            var showOnly = new HashSet<string> { "HowToPlayScreen.cs", "ControlsScreen.cs" };
            var used = new HashSet<string>();
            var bad = new List<string>();
            foreach (var f in files)
            {
                string name = Path.GetFileName(f);
                if (name == "GameControls.cs" || showOnly.Contains(name)) continue;
                string code = StripComments(File.ReadAllText(f));
                foreach (Match m in raw.Matches(code)) bad.Add(name + ": " + m.Value);
                foreach (Match m in reads.Matches(code)) used.Add(m.Groups[1].Value);
            }
            Assert.IsTrue(raw.IsMatch("if (e.keyCode == KeyCode.Return) x();") && raw.IsMatch("Input.GetKey(\"a\")")
                          && raw.IsMatch("k[Key.T].isPressed") && !reads.IsMatch(StripComments("x(); // GameControls.ChartScroll.Scroll(e)")),
                "the checks catch what they should");
            Assert.IsEmpty(bad, "keys read past GameControls:\n" + string.Join("\n", bad));
            foreach (var c in all)
                Assert.IsTrue(used.Contains(c.Name), "GameControls." + c.Name + " is listed but never read");
        }

        /// <summary>Code without its // comments (whole-line, or after code when no string follows).</summary>
        private static string StripComments(string text)
        {
            text = Regex.Replace(text, @"(?m)^\s*//.*$", "");
            return Regex.Replace(text, @"(?m)//[^""\r\n]*$", "");
        }

        // ---- how to play ----

        [Test]
        public void HowToPlayHasAllTopics()
        {
            Boot();
            MakeMenu();
            CollectionAssert.AreEqual(new[]
            {
                "Looking around", "The telescope", "Logging and clues", "Reports and words", "Modes", "Star chart",
                "Shop and upgrades", "Saving spots", "Time and waiting", "Sky events", "Live sky",
            }, HowToPlayScreen.Pages.Select(p => p.Title).ToArray(), "the spec's topics, in order");

            foreach (var page in HowToPlayScreen.Pages)
            {
                Assert.GreaterOrEqual(page.Lines.Length, 2, page.Title);
                Assert.LessOrEqual(page.Lines.Length, 6, "short pages: " + page.Title);
                foreach (var line in page.Lines)
                {
                    Assert.LessOrEqual(line.Length, 44, "a few plain words per line: " + line);
                    Assert.IsFalse(Regex.IsMatch(line, @"[=+*/%^]|\d\s*x\s*\d"), "no formulas: " + line);
                }
            }

            string Text(string title) => string.Join(" ", HowToPlayScreen.Pages.First(p => p.Title == title).Lines).ToLowerInvariant();
            var scope = Text("The telescope");
            foreach (var w in new[] { "walk", "finder", "eyepiece", "focus", "flipped" })
                StringAssert.Contains(w, scope, "the telescope page covers " + w);
            // keys come from the real bindings
            StringAssert.Contains(GameControls.Telescope.Input.ToLowerInvariant(), scope);
            StringAssert.Contains(GameControls.Log.Input.ToLowerInvariant(), Text("Logging and clues"));
            StringAssert.Contains(GameControls.SaveSpot.Input.ToLowerInvariant(), Text("Saving spots"));
            StringAssert.Contains("wait until", Text("Time and waiting"));
            StringAssert.Contains("menu", Text("Time and waiting"));
            StringAssert.Contains("meteor", Text("Sky events"));
            StringAssert.Contains("night", Text("Live sky"));

            // the screen pages through them
            _menu.Open(null);
            _menu.HowToPlay();
            Assert.AreEqual(0, _howTo.PageIndex);
            _howTo.ShowPage(1);
            Assert.AreEqual("The telescope", _howTo.Current.Title);
            _howTo.ShowPage(99);
            Assert.AreEqual(HowToPlayScreen.Pages.Count - 1, _howTo.PageIndex, "clamped");
            _howTo.Close();
            _menu.HowToPlay();
            Assert.AreEqual(0, _howTo.PageIndex, "opens at the first page");
        }

        // ---- goals and the guide ----

        [Test]
        public void GoalsAndGuideItems()
        {
            Boot();
            MakeMenu();
            var p = _root.Progress;
            p.Owned.Add(Goals.Scope80Id);
            _menu.Open(null);
            _menu.Goals();
            var expected = Goals.List(p);
            Assert.AreEqual(expected.Count, _goals.Rows.Count);
            for (int i = 0; i < expected.Count; i++)
            {
                Assert.AreEqual(expected[i].Text, _goals.Rows[i].Text);
                Assert.AreEqual(expected[i].Done, _goals.Rows[i].Done);
            }
            Assert.IsTrue(_goals.Rows.Single(r => r.Text == Goals.SaveFor80).Done);
            _goals.Close();

            // Skip guide: the guide ends, saved; the item becomes Replay guide
            Assert.IsFalse(p.GuideDone);
            Assert.AreEqual(GameMenu.SkipGuideText, _menu.GuideText);
            _menu.Guide();
            Assert.IsTrue(p.GuideDone);
            Assert.AreEqual(GuideFlow.DoneStep, p.GuideStep);
            Assert.IsFalse(_menu.IsOpen, "back to the sky");
            Assert.IsFalse(_root.Clock.Paused);
            Assert.IsTrue(SaveGame.FromJson(File.ReadAllText(_save)).GuideDone, "saved");
            _menu.Open(null);
            Assert.AreEqual(GameMenu.ReplayGuideText, _menu.GuideText);
            Assert.AreEqual(GameMenu.ReplayGuideText, _menu.Items[8]);

            // Replay guide: back to the first step
            _menu.Guide();
            Assert.IsFalse(p.GuideDone);
            Assert.IsTrue(p.GuideReplay);
            Assert.AreEqual(GuideFlow.FindMoon, p.GuideStep);
            Assert.IsFalse(SaveGame.FromJson(File.ReadAllText(_save)).GuideDone, "saved");
        }

        // ---- no stuck pause ----

        [Test]
        public void MenuDuringWalkUpDoesNotStick()
        {
            _openedScene = true;
            EditorSceneManager.OpenScene("Assets/Scenes/Loc_istanbul_street.unity", OpenSceneMode.Single);
            var tc = UnityEngine.Object.FindFirstObjectByType<TelescopeController>();
            var rig = UnityEngine.Object.FindFirstObjectByType<TelescopeRig>();
            Assert.IsNotNull(tc);
            Assert.IsNotNull(rig);
            Boot();
            TelescopeTests.FocusAll(_root.Progress);
            _root.Progress.SeenFlipTip = true;
            tc.Root = _root;
            var ap = tc.EnsureApproach(rig);
            var start = new Horizontal(30.0, 180.0);
            tc.Look.SetAim(start);
            tc.SetAim(start);
            rig.Sync();
            rig.Settle();
            MakeMenu(tc);
            var clock = _root.Clock;
            clock.Scale = 60;

            // Esc while walking up: the walk jumps to its end (as before); no menu
            tc.ToggleTelescope();
            Assert.IsTrue(ap.Moving, "walking up");
            Assert.IsTrue(Esc());
            Assert.IsFalse(ap.Moving, "Esc finished the walk");
            Assert.AreNotEqual(TelescopeMode.NakedEye, tc.Mode);
            Assert.IsFalse(_menu.IsOpen, "Esc during the walk is not the menu");
            Assert.IsFalse(clock.Paused);

            // the menu button while walking back: the walk ends, the menu opens and holds the clock; Resume frees it
            tc.ToggleTelescope();
            Assert.IsTrue(ap.Moving, "walking back");
            Assert.IsTrue(UiScreens.Open(GameMenu.Id));
            Assert.IsFalse(ap.Moving, "no walk left half done behind the menu");
            Assert.AreEqual(TelescopeMode.NakedEye, tc.Mode);
            Assert.IsTrue(_menu.IsOpen);
            Assert.IsTrue(clock.Paused);
            const float dt = 1f / 60f;
            for (int i = 0; i < 30; i++) { rig.Sync(); rig.Tick(dt); ap.Tick(dt); }
            Assert.IsTrue(Esc());
            Assert.IsFalse(_menu.IsOpen);
            Assert.IsFalse(clock.Paused);
            Assert.AreEqual(60.0, clock.EffectiveScale);

            // walking up, the menu button: the same
            tc.ToggleTelescope();
            Assert.IsTrue(ap.Moving);
            _menu.Open(null);
            Assert.IsFalse(ap.Moving);
            Assert.AreNotEqual(TelescopeMode.NakedEye, tc.Mode);
            _menu.Resume();
            Assert.IsFalse(clock.Paused);
            tc.SetMode(TelescopeMode.NakedEye);

            // a screen already open: the menu button closes it and opens the menu; Resume frees the clock
            var wait = new FakeScreen(WaitUntilMenu.Id);
            UiScreens.Register(WaitUntilMenu.Id, wait);
            UiScreens.Open(WaitUntilMenu.Id);
            Assert.IsTrue(UiScreens.Open(GameMenu.Id));
            Assert.IsFalse(wait.IsOpen, "the other screen closed");
            Assert.AreEqual(GameMenu.Id, UiScreens.Top);
            _menu.Resume();
            Assert.IsFalse(UiScreens.AnyOpen);
            Assert.IsFalse(clock.Paused);

            // Live sky: the real clock runs on under the menu; at dawn it leaves by itself and the clock is never stuck
            var now = new DateTime(2026, 12, 15, 19, 0, 0, DateTimeKind.Utc);
            _root.Live.UtcNow = () => now;
            _root.Live.UtcOffsetHours = () => 3.0;
            _root.Live.LoadScenes = false;
            Assert.IsTrue(LiveSky.SetSpot(_root.Progress, 41.0263, 28.9741, SkyChoice.Suburb, now));
            double career = _root.Progress.JdUt;
            Assert.IsTrue(_root.Live.Enter());
            _menu.Open(null);
            Assert.IsTrue(_menu.IsOpen, "the menu works in Live sky");

            // no Shop in Live sky: a notice, the menu stays open and keeps the career clock held; Resume frees it
            var liveShop = new FakeScreen("shop");
            UiScreens.Register("shop", liveShop);
            int notices = _notices.Count;
            _menu.Shop();
            Assert.IsFalse(liveShop.IsOpen, "no shop in Live sky");
            Assert.AreEqual(notices + 1, _notices.Count);
            Assert.AreEqual(LiveSky.NotInLiveText, _notices[_notices.Count - 1]);
            Assert.IsTrue(_menu.IsOpen, "the menu stays open");
            Assert.IsTrue(clock.Paused, "the career clock stays held");
            now = now.AddMinutes(5);
            Assert.IsTrue(_root.Live.Tick());
            Assert.AreEqual(LiveSky.JdUtNow(now), _root.NowJdUt, 1e-9, "the sky follows the PC clock, menu or not");
            now = new DateTime(2026, 12, 16, 4, 40, 0, DateTimeKind.Utc);
            Assert.IsFalse(_root.Live.Tick(), "dawn: back to the office");
            Assert.IsFalse(_root.IsLive);
            Assert.AreEqual(career, _root.Progress.JdUt, 1e-12, "the career clock did not move");
            _menu.Resume();
            Assert.IsFalse(clock.Paused);
            double jd = _root.Progress.JdUt;
            clock.Tick(1f);
            Assert.Greater(_root.Progress.JdUt, jd, "the career clock runs again");
        }
    }
}
