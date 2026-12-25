using System;
using System.Collections.Generic;
using StarDiscovery.Core;
using StarDiscovery.Game.Telescope;
using UnityEngine;
using UnityEngine.UIElements;

namespace StarDiscovery.Game.UI
{
    /// <summary>
    /// The game menu (spec §2): Esc with nothing open, or the HUD's Menu button. Items: Resume, How to play, Controls,
    /// Goals, Tonight, Shop, Saved spots, Mode, Skip guide / Replay guide, New game, Exit.
    /// - While open the game clock is held (GameClock.Pause): no game time passes; its speed is kept, so Resume runs it
    ///   at exactly the speed it had. The hold goes with the menu: Resume, Esc, Shop, Saved spots, Exit, or the menu
    ///   being destroyed (a scene change, e.g. Live sky leaving at dawn).
    /// - It never opens over another screen: Esc closes that screen first (UiScreens.HandleKeys) and the button closes
    ///   it. Not over the judge panel.
    /// - During the telescope walk-up the walk jumps to its end first; Esc then only ends the walk, as before.
    /// - How to play, Controls and Goals are pages over the menu (its panel hides under them): Esc or Back returns to it.
    /// - Shop and Saved spots leave the menu and open those screens (the clock runs again). No Shop in Live sky.
    /// - Tonight leaves the menu and shows Tonight's card (TonightCard).
    /// - Skip guide ends the guide; Replay guide starts it again. Both save.
    /// - Mode closes the menu and opens the mode picker to change the mode. New game asks first (a confirm in the
    ///   menu); Start over keeps the old save as a backup (GameRoot.StartNewGame) and ends at the picker.
    /// - Exit saves, then quits (in the Editor it stops Play).
    /// - Live sky: the sky follows the PC clock, which the menu cannot stop; holding the career clock there is harmless.
    /// Works without a UIDocument (tests call the public actions).
    /// </summary>
    public sealed class GameMenu : MonoBehaviour, IScreen
    {
        public const string Id = UiScreens.MenuId;
        public const string Title = "Menu";
        public const string ResumeText = "Resume";
        public const string HowToPlayText = "How to play";
        public const string ControlsText = "Controls";
        public const string GoalsText = "Goals";
        public const string TonightText = "Tonight";
        public const string ShopText = "Shop";
        public const string SpotsText = "Saved spots";
        public const string ModeText = "Mode";
        public const string NewGameText = "New game";
        public const string ConfirmText = "Start over? Your current game is kept as a backup.";
        public const string ConfirmYesText = "Start over";
        public const string ConfirmNoText = "Cancel";
        public const string SkipGuideText = "Skip guide";
        public const string ReplayGuideText = "Replay guide";
        public const string ExitText = "Exit";

        /// <summary>The menu's own pages (closed with it).</summary>
        public static readonly string[] PageIds = { HowToPlayScreen.Id, ControlsScreen.Id, GoalsScreen.Id };

        private static Action _quit;
        /// <summary>What Exit does after saving (tests replace it; null = quit the game, or stop Play in the Editor).</summary>
        public static Action Quit { get => _quit; set => _quit = value; }

        [SerializeField] private UIDocument document;
        [SerializeField] private TelescopeController controller;

        private VisualElement _root, _panel, _boundTo;
        private bool _panelShown = true;
        private Button _shop, _guide;
        private VisualElement _confirm;
        private GameClock _held;
        private readonly string[] _items = new string[11];

        public bool IsOpen { get; private set; }
        /// <summary>The "Start over?" confirm is showing.</summary>
        public bool ConfirmShown { get; private set; }

        /// <summary>The telescope (its walk-up ends when the menu opens); found in the scene when not set.</summary>
        public TelescopeController Controller
        {
            get
            {
                if (controller == null) controller = FindFirstObjectByType<TelescopeController>();
                return controller;
            }
            set => controller = value;
        }

        private static GameRoot Root => GameRoot.Instance;

        /// <summary>"Skip guide" while the guide runs, "Replay guide" once it is done.</summary>
        public string GuideText
        {
            get
            {
                var root = Root;
                return root != null && root.Progress != null && root.Progress.GuideDone ? ReplayGuideText : SkipGuideText;
            }
        }

        /// <summary>The items as shown now, in order.</summary>
        public IReadOnlyList<string> Items
        {
            get
            {
                _items[0] = ResumeText; _items[1] = HowToPlayText; _items[2] = ControlsText; _items[3] = GoalsText;
                _items[4] = TonightText; _items[5] = ShopText; _items[6] = SpotsText; _items[7] = ModeText;
                _items[8] = GuideText; _items[9] = NewGameText; _items[10] = ExitText;
                return _items;
            }
        }

        public void Configure(UIDocument doc, TelescopeController c = null) { document = doc; controller = c; Bind(); }

        private void OnEnable()
        {
            UiScreens.Register(Id, this);
            Bind();
        }

        private void OnDisable()
        {
            UiScreens.Unregister(Id, this);
            IsOpen = false;
            Release();
        }

        private void OnDestroy() => Release();

        private void Bind()
        {
            if (document == null || document.rootVisualElement == null) return;
            var r = document.rootVisualElement;
            if (ReferenceEquals(_boundTo, r)) return;
            _boundTo = r;
            _root = r.Q<VisualElement>("menu-root");
            _panel = r.Q<VisualElement>("menu");
            _panelShown = true;
            Wire(r, "resume", Resume);
            Wire(r, "howto", HowToPlay);
            Wire(r, "controls", Controls);
            Wire(r, "goals", Goals);
            Wire(r, "tonight", Tonight);
            _shop = Wire(r, "shop", Shop);
            Wire(r, "spots", SavedSpots);
            Wire(r, "mode", Mode);
            _guide = Wire(r, "guide", Guide);
            Wire(r, "newgame", NewGame);
            _confirm = r.Q<VisualElement>("newgame-confirm");
            Wire(r, "newgame-yes", ConfirmNewGame);
            Wire(r, "newgame-no", CancelNewGame);
            var ask = r.Q<Label>("newgame-text");
            if (ask != null) ask.text = ConfirmText;
            Wire(r, "exit", Exit);
            // a click on the dimmed backdrop resumes (on the click, i.e. the release: resuming on the press would hand
            // the rest of the click to the sky or the telescope)
            if (_root != null) _root.RegisterCallback<ClickEvent>(e => { if (e.target == _root) Resume(); });
            Rebuild();
        }

        private static Button Wire(VisualElement root, string name, Action click)
        {
            var b = root.Q<Button>(name);
            if (b != null) b.clicked += click;
            return b;
        }

        /// <summary>arg EscArg: opened by Esc (during a walk-up Esc only ends the walk).</summary>
        public void Open(string arg)
        {
            if (JudgePanel.AnyOpen || ModePicker.BlockingNow) return; // not over the first mode pick
            var tc = Controller;
            if (tc != null && tc.Moving)
            {
                tc.Approach.Skip(); // no walk left half done behind the menu
                if (arg == UiScreens.EscArg) return;
            }
            if (IsOpen) return;
            UiScreens.CloseAllExcept(Id); // never over another screen
            IsOpen = true;
            Hold();
            Rebuild();
            UiScreens.NotifyOpened(Id);
        }

        /// <summary>Closes the menu and its pages; the clock runs again at its own speed.</summary>
        public void Close()
        {
            if (!IsOpen) return;
            foreach (var id in PageIds) UiScreens.Close(id);
            IsOpen = false;
            ConfirmShown = false;
            Release();
            Rebuild();
            UiScreens.NotifyClosed(Id);
        }

        public void Resume() => Close();

        public void HowToPlay() => UiScreens.Open(HowToPlayScreen.Id);
        public void Controls() => UiScreens.Open(ControlsScreen.Id);
        public void Goals() => UiScreens.Open(GoalsScreen.Id);

        /// <summary>Leaves the menu and shows Tonight's card.</summary>
        public void Tonight()
        {
            Close();
            TonightCard.Current?.Show();
        }

        /// <summary>Leaves the menu for the shop (not in Live sky: no purchases there).</summary>
        public void Shop()
        {
            var root = Root;
            if (root != null && root.IsLive) { UiScreens.ShowNotice(LiveSky.NotInLiveText); return; }
            Close();
            UiScreens.Open("shop");
        }

        /// <summary>Leaves the menu for the saved spots (Go there swings the telescope).</summary>
        public void SavedSpots()
        {
            Close();
            UiScreens.Open(SavedSpotsScreen.Id);
        }

        /// <summary>Leaves the menu for the mode picker (Back, the current mode marked).</summary>
        public void Mode()
        {
            Close();
            UiScreens.Open(ModePicker.Id + ":" + ModePicker.ChangeArg);
        }

        /// <summary>Asks "Start over?" first; nothing changes until ConfirmNewGame.</summary>
        public void NewGame()
        {
            ConfirmShown = true;
            Rebuild();
        }

        public void CancelNewGame()
        {
            ConfirmShown = false;
            Rebuild();
        }

        /// <summary>Closes the menu and starts a new game; the old save stays as a backup. A failed save or backup changes nothing.</summary>
        public void ConfirmNewGame()
        {
            if (!ConfirmShown) return;
            Close();
            var root = Root;
            if (root == null) return;
            try { root.StartNewGame(); }
            catch (System.IO.IOException e) { Debug.LogWarning("New game not started: " + e.Message); }
        }

        /// <summary>Skip guide (ends it) or Replay guide (from the first step); saves and goes back to the sky.</summary>
        public void Guide()
        {
            var root = Root;
            if (root == null || root.Progress == null) return;
            var p = root.Progress;
            if (p.GuideDone) GuideFlow.Replay(p);
            else GuideFlow.Skip(p);
            GuideHooks.Reapply(root);
            root.Save();
            Close();
        }

        /// <summary>Saves, then quits.</summary>
        public void Exit()
        {
            Close();
            var root = Root;
            if (root != null) root.Save();
            (Quit ?? DefaultQuit)();
        }

        private static void DefaultQuit()
        {
#if UNITY_EDITOR
            if (UnityEditor.EditorApplication.isPlaying) UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        private void Hold()
        {
            var root = Root;
            var clock = root != null ? root.Clock : null;
            if (clock == null) return;
            if (_held != null && _held != clock) _held.Unpause(this);
            _held = clock;
            clock.Pause(this);
        }

        private void Release()
        {
            if (_held != null) _held.Unpause(this);
            _held = null;
        }

        // A smaller page (Goals) would show the menu's edges around it: the panel hides while a page is on top.
        private void Update()
        {
            if (_panel == null || !IsOpen) return;
            ShowPanel(Array.IndexOf(PageIds, UiScreens.Top) < 0);
        }

        private void ShowPanel(bool show)
        {
            if (_panel == null || show == _panelShown) return;
            _panelShown = show;
            _panel.style.visibility = show ? Visibility.Visible : Visibility.Hidden;
        }

        public void Rebuild()
        {
            if (_root == null) return;
            _root.style.display = IsOpen ? DisplayStyle.Flex : DisplayStyle.None;
            if (!IsOpen) return;
            ShowPanel(Array.IndexOf(PageIds, UiScreens.Top) < 0);
            var root = Root;
            if (_guide != null) _guide.text = GuideText;
            if (_confirm != null) _confirm.style.display = ConfirmShown ? DisplayStyle.Flex : DisplayStyle.None;
            if (_shop != null) _shop.SetEnabled(root == null || !root.IsLive);
        }
    }
}
