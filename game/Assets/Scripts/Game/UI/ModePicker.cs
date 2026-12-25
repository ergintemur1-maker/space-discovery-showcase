using StarDiscovery.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace StarDiscovery.Game.UI
{
    /// <summary>
    /// The mode picker (spec §4): Easy, Normal or Hard, each with one plain line.
    /// - First pick (Open with no arg, from Start on a new game): an opaque backdrop, no Back; Esc and Close() do nothing
    ///   until a mode is picked (ModeChosen).
    /// - From the menu (Open("change")): Back, the current mode marked, Esc closes it.
    /// - Pick sets the mode (ModeRules.SetMode), puts the guide right (GuideHooks.Reapply), saves and closes.
    /// - The game clock is held while it is open. Works without a UIDocument.
    /// </summary>
    public sealed class ModePicker : MonoBehaviour, IScreen
    {
        public const string Id = "mode";
        public const string Title = "Pick a mode";
        public const string EasyLine = "The game tells you what you see.";
        public const string NormalLine = "Hints help you work it out.";
        public const string HardLine = "No hints. Work it out alone.";
        public const string ChangeArg = "change";
        public const string BackText = "Back";

        [SerializeField] private UIDocument document;

        private VisualElement _root, _boundTo;
        private Button _easy, _normal, _hard, _back;
        private Label _easyLine, _normalLine, _hardLine;
        private GameClock _held;
        private bool _change;

        public bool IsOpen { get; private set; }
        /// <summary>True when opened from the menu (Back, current mode marked, Esc closes).</summary>
        public bool Changing => IsOpen && _change;

        private static GameRoot Root => GameRoot.Instance;

        /// <summary>True while a first pick is on screen: nothing else may open over it.</summary>
        public static bool BlockingNow
        {
            get
            {
                var root = Root;
                return root != null && root.Progress != null && !root.Progress.ModeChosen && UiScreens.Top == Id;
            }
        }

        public void Configure(UIDocument doc) { document = doc; Bind(); }

        private void OnEnable()
        {
            UiScreens.Register(Id, this);
            Bind();
        }

        private void Start() => OpenIfNeeded();

        private void OnDisable()
        {
            UiScreens.Unregister(Id, this);
            IsOpen = false;
            Release();
        }

        private void OnDestroy() => Release();

        /// <summary>A new game (no mode chosen yet) opens the picker; an old save does not.</summary>
        public void OpenIfNeeded()
        {
            var root = Root;
            if (root == null || root.Progress == null || root.Progress.ModeChosen || IsOpen) return;
            UiScreens.Open(Id);
        }

        private void Bind()
        {
            if (document == null || document.rootVisualElement == null) return;
            var r = document.rootVisualElement;
            if (ReferenceEquals(_boundTo, r)) return;
            _boundTo = r;
            _root = r.Q<VisualElement>("mode-root");
            _easy = Wire(r, "pick-easy", GameMode.Easy);
            _normal = Wire(r, "pick-normal", GameMode.Normal);
            _hard = Wire(r, "pick-hard", GameMode.Hard);
            _easyLine = r.Q<Label>("easy-line");
            _normalLine = r.Q<Label>("normal-line");
            _hardLine = r.Q<Label>("hard-line");
            _back = r.Q<Button>("mode-back");
            if (_back != null) _back.clicked += Close;
            var title = r.Q<Label>("mode-title");
            if (title != null) title.text = Title;
            if (_easyLine != null) _easyLine.text = EasyLine;
            if (_normalLine != null) _normalLine.text = NormalLine;
            if (_hardLine != null) _hardLine.text = HardLine;
            Rebuild();
        }

        private Button Wire(VisualElement root, string name, GameMode m)
        {
            var b = root.Q<Button>(name);
            if (b != null) b.clicked += () => Pick(m);
            return b;
        }

        /// <summary>arg ChangeArg: from the menu. No arg: the first pick.</summary>
        public void Open(string arg)
        {
            if (IsOpen) return;
            _change = arg == ChangeArg;
            UiScreens.CloseAllExcept(Id);
            IsOpen = true;
            Hold();
            Rebuild();
            UiScreens.NotifyOpened(Id);
        }

        /// <summary>Closes it; does nothing during the first pick (no mode chosen yet).</summary>
        public void Close()
        {
            if (!IsOpen) return;
            var root = Root;
            if (root != null && root.Progress != null && !root.Progress.ModeChosen) return;
            Finish();
        }

        private void Finish()
        {
            IsOpen = false;
            Release();
            Rebuild();
            UiScreens.NotifyClosed(Id);
        }

        /// <summary>Sets the mode, puts the guide right, saves and closes.</summary>
        public void Pick(GameMode m)
        {
            var root = Root;
            if (root == null || root.Progress == null || !IsOpen) return;
            ModeRules.SetMode(root.Progress, m);
            GuideHooks.Reapply(root);
            root.Save();
            Finish();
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

        public void Rebuild()
        {
            if (_root == null) return;
            _root.style.display = IsOpen ? DisplayStyle.Flex : DisplayStyle.None;
            if (!IsOpen) return;
            // the first pick hides the game behind it; from the menu the dimmed game shows through, with Back
            if (_change) _root.RemoveFromClassList("mode-root--first");
            else _root.AddToClassList("mode-root--first");
            if (_back != null) _back.style.display = _change ? DisplayStyle.Flex : DisplayStyle.None;
            var root = Root;
            var now = _change && root != null && root.Progress != null ? (GameMode?)root.Progress.Mode : null;
            Mark(_easy, now == GameMode.Easy);
            Mark(_normal, now == GameMode.Normal);
            Mark(_hard, now == GameMode.Hard);
        }

        private static void Mark(Button b, bool current)
        {
            if (b == null) return;
            if (current) b.AddToClassList("btn--primary");
            else b.RemoveFromClassList("btn--primary");
        }
    }
}
