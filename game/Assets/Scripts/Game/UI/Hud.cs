using StarDiscovery.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace StarDiscovery.Game.UI
{
    /// <summary>
    /// Always-on HUD: location, local date and time ("15 Dec 2026  21:00"), money, reputation, the time buttons (1x, 60x,
    /// 600x, +1 h, Next night, Daytime, Wait until… which opens WaitUntilMenu) and the screen buttons (Logbook (B), Chart,
    /// Tonight (Tonight's card), Tables and Almanac when owned, Spots (saved telescope spots), Shop, Encyclopedia), the Menu button (the game menu, as Esc) and Live sky ("Live sky" opens its screen; in Live sky it reads "Back to office", the place shows
    /// "Live sky" and the time buttons are off: the real clock runs).
    /// Works without a UIDocument (tests call the public actions).
    /// </summary>
    public sealed class Hud : MonoBehaviour
    {
        public const string TablesItemId = "book_planet_tables";
        public const string AlmanacItemId = "book_almanac";
        public const float NoticeSeconds = 2f;
        public const string LiveText = "Live sky";
        public const string BackText = "Back to office";

        [SerializeField] private UIDocument document;

        private VisualElement _boundTo;
        private bool _cached;
        private long _minute;
        private int _money_, _rep_;
        private Location _loc;
        private Label _where, _time, _money, _rep, _notice;
        private Button _s1, _s60, _s600, _tables, _almanac, _live, _shop;
        private Button _night, _day, _wait, _plus1h, _logbook, _chart, _spots;
        private GuideGlow _glow = GuideGlow.None;
        private bool _glowSet;

        /// <summary>The button the guide lights now (Guide.CurrentGlow; None when the guide is off).</summary>
        public GuideGlow Glowing => _glow;
        private VisualElement _timeRow;
        private float _noticeUntil;

        public string WhereText { get; private set; } = "";
        public string TimeText { get; private set; } = "";
        public string MoneyText { get; private set; } = "";
        public string ReputationText { get; private set; } = "";
        public string NoticeText { get; private set; } = "";
        public bool TablesVisible { get; private set; }
        public bool AlmanacVisible { get; private set; }
        public string LiveButtonText { get; private set; } = LiveText;
        public bool TimeButtonsEnabled { get; private set; } = true;
        /// <summary>The Shop is hidden in Live sky (no purchases or office moves there).</summary>
        public bool ShopVisible { get; private set; } = true;

        private static GameRoot Root => GameRoot.Instance;

        public void Configure(UIDocument doc) { document = doc; Bind(); }

        private void OnEnable()
        {
            Bind();
            UiScreens.Notice += ShowNotice;
        }

        private void OnDisable()
        {
            UiScreens.Notice -= ShowNotice;
            UiPointer.Untrack(document);
        }

        private void Bind()
        {
            if (document == null || document.rootVisualElement == null) return;
            UiPointer.Track(document); // a click on the HUD is never a click on the sky
            var r = document.rootVisualElement;
            if (ReferenceEquals(_boundTo, r)) return; // already wired to this tree
            _boundTo = r;
            _where = r.Q<Label>("where");
            _time = r.Q<Label>("time");
            _money = r.Q<Label>("money");
            _rep = r.Q<Label>("reputation");
            _notice = r.Q<Label>("notice");
            _s1 = Wire(r, "scale1", () => SetScale(1));
            _s60 = Wire(r, "scale60", () => SetScale(60));
            _s600 = Wire(r, "scale600", () => SetScale(600));
            _plus1h = Wire(r, "plus1h", SkipHour);
            _night = Wire(r, "night", SkipToNight);
            _day = Wire(r, "day", SkipToDay);
            _wait = Wire(r, "wait", WaitUntil);
            Wire(r, "menu", Menu);
            _spots = Wire(r, "spots", () => UiScreens.Open(SavedSpotsScreen.Id));
            _logbook = Wire(r, "logbook", () => UiScreens.Open(UiScreens.LogbookId));
            _chart = Wire(r, "chart", () => UiScreens.Open("chart"));
            _glowSet = false;
            _tables = Wire(r, "tables", () => UiScreens.Open("tables"));
            _almanac = Wire(r, "almanac", () => UiScreens.Open(AlmanacScreen.Id));
            _shop = Wire(r, "shop", () => UiScreens.Open("shop"));
            Wire(r, "encyclopedia", () => UiScreens.Open("encyclopedia"));
            Wire(r, "tonight", Tonight);
            _live = Wire(r, "live", LiveButton);
            _timeRow = r.Q<VisualElement>("time-row");
            Refresh();
        }

        private static Button Wire(VisualElement root, string name, System.Action click)
        {
            var b = root.Q<Button>(name);
            if (b != null) b.clicked += click;
            return b;
        }

        /// <summary>1, 60 or 600.</summary>
        public void SetScale(double scale)
        {
            if (Root == null || Root.Clock == null) return;
            Root.Clock.Scale = scale;
            Refresh();
        }

        private void Skip(System.Action skip)
        {
            if (Root == null || Root.Clock == null) return;
            skip();
            Refresh();
        }

        /// <summary>The Live sky button: opens the Live sky screen, or in Live sky goes back to the office.</summary>
        public void LiveButton()
        {
            var root = Root;
            if (root == null) return;
            if (root.IsLive) root.Live.Leave();
            else UiScreens.Open(LiveSkyScreen.Id);
            Refresh();
        }

        /// <summary>The Wait until… button: opens the list (not in Live sky, where the time row is off).</summary>
        public void WaitUntil()
        {
            var root = Root;
            if (root == null || root.IsLive) return;
            UiScreens.Open(WaitUntilMenu.Id);
        }

        /// <summary>The Tonight button: Tonight's card (TonightCard.Current).</summary>
        public void Tonight() => TonightCard.Current?.Show();

        /// <summary>The Menu button: the game menu (it closes any other screen first).</summary>
        public void Menu() => UiScreens.Open(GameMenu.Id);

        public void SkipHour() => Skip(() => Root.Clock.AdvanceHours(1));
        public void SkipToNight()
        {
            if (Root == null || Root.Clock == null) return;
            double before = Root.NowJdUt;
            Skip(() => Root.Clock.SkipToNextDusk());
            if (Root.NowJdUt != before) GuideHooks.Raise(GuideEvent.NextNight, Root); // not in Live sky (the clock stays)
        }

        public void SkipToDay()
        {
            if (Root == null || Root.Clock == null) return;
            double before = Root.NowJdUt;
            Skip(() => Root.Clock.SkipToDaytime());
            if (Root.NowJdUt != before) GuideHooks.Raise(GuideEvent.Daytime, Root);
        }

        public void ShowNotice(string text) => ShowNotice(text, NoticeSeconds);

        /// <summary>Shows text for seconds of real time (a reminder stays up longer than the usual NoticeSeconds).</summary>
        public void ShowNotice(string text, float seconds)
        {
            NoticeText = text ?? "";
            _noticeUntil = Time.realtimeSinceStartup + seconds;
            PushNotice();
        }

        private void Update()
        {
            Refresh();
            if (NoticeText.Length > 0 && Time.realtimeSinceStartup >= _noticeUntil)
            {
                NoticeText = "";
                PushNotice();
            }
        }

        /// <summary>Re-reads the game state into the labels (every frame; text is only set when it changed).</summary>
        public void Refresh()
        {
            var root = Root;
            if (root == null || root.Progress == null || root.Content == null) return;
            var p = root.Progress;
            var loc = root.CurrentLocation;
            long minute = (long)System.Math.Floor(root.NowJdUt * 1440.0);
            if (!_cached || minute != _minute || p.Money != _money_ || p.Reputation != _rep_ || loc != _loc)
            {
                _cached = true; _minute = minute; _money_ = p.Money; _rep_ = p.Reputation; _loc = loc;
                WhereText = root.IsLive ? LiveText : loc != null ? loc.Name : "";
                TimeText = loc != null ? UiText.DateStamp(loc.JdUtToLocal(root.NowJdUt)) : "";
                MoneyText = StarDiscovery.Core.MoneyText.Format(p.Money);
                ReputationText = "Reputation " + p.Reputation;
            }
            TablesVisible = p.Owned.Contains(TablesItemId);
            AlmanacVisible = p.Owned.Contains(AlmanacItemId);
            Set(_where, WhereText);
            Set(_time, TimeText);
            Set(_money, MoneyText);
            Set(_rep, ReputationText);
            if (_tables != null) _tables.style.display = TablesVisible ? DisplayStyle.Flex : DisplayStyle.None;
            if (_almanac != null) _almanac.style.display = AlmanacVisible ? DisplayStyle.Flex : DisplayStyle.None;
            double scale = root.Clock != null ? root.Clock.Scale : 1.0;
            Mark(_s1, scale == 1.0);
            Mark(_s60, scale == 60.0);
            Mark(_s600, scale == 600.0);
            LiveButtonText = root.IsLive ? BackText : LiveText;
            TimeButtonsEnabled = !root.IsLive;
            ShopVisible = !root.IsLive;
            if (_shop != null) _shop.style.display = ShopVisible ? DisplayStyle.Flex : DisplayStyle.None;
            if (_live != null && _live.text != LiveButtonText) _live.text = LiveButtonText;
            if (_timeRow != null && _timeRow.enabledSelf != TimeButtonsEnabled) _timeRow.SetEnabled(TimeButtonsEnabled);
            var glow = Guide.CurrentGlow;
            if (glow != _glow || !_glowSet)
            {
                _glow = glow;
                _glowSet = true;
                Glow(_night, glow == GuideGlow.NextNight);
                Glow(_day, glow == GuideGlow.Daytime);
                Glow(_wait, glow == GuideGlow.WaitUntil);
                Glow(_plus1h, glow == GuideGlow.PlusHour);
                Glow(_logbook, glow == GuideGlow.Logbook);
                Glow(_chart, glow == GuideGlow.Chart);
                Glow(_shop, glow == GuideGlow.Shop);
                Glow(_spots, glow == GuideGlow.Spots);
            }
        }

        private static void Glow(Button b, bool on) { if (b != null) b.EnableInClassList(GuideHooks.GlowClass, on); }

        private void PushNotice()
        {
            if (_notice == null) return;
            _notice.text = NoticeText;
            _notice.style.display = NoticeText.Length == 0 ? DisplayStyle.None : DisplayStyle.Flex;
        }

        private static void Set(Label l, string text) { if (l != null && l.text != text) l.text = text; }

        private static void Mark(Button b, bool on) { if (b != null) b.EnableInClassList("hud-btn--on", on); }
    }
}
