using System.Collections.Generic;
using StarDiscovery.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace StarDiscovery.Game.UI
{
    /// <summary>
    /// Tonight's items for the game (Plan 6 spec §4, §6b) and the bonus for logging them. The list is Tonight.Build for
    /// the current location and night, with the best telescope owned and that night's station passes (StationPasses.At:
    /// Halden in the career, the feed's real stations in Live sky); it is kept until the location, the night, the mode,
    /// the best aperture (or, in Live sky, the feed) changes. A payment saves and shows "Tonight bonus: +$10.".
    /// </summary>
    public static class TonightHooks
    {
        private static readonly List<TonightItem> None = new List<TonightItem>();

        // the cached list and what it was worked out for
        private static List<TonightItem> _items;
        private static GameRoot _root;
        private static string _locId;
        private static double _lat, _lon;
        private static int _night;
        private static GameMode _mode;
        private static double _aperture;
        private static IReadOnlyList<RealSatellite> _live;

        /// <summary>The items of the night of root.NowJdUt at root.CurrentLocation (empty without a game).</summary>
        public static IReadOnlyList<TonightItem> Items(GameRoot root)
        {
            if (root == null || root.Progress == null || root.Content == null) return None;
            var loc = root.CurrentLocation;
            if (loc == null) return None;
            var p = root.Progress;
            int night = MeteorShowers.NightKey(root.NowJdUt, loc);
            double aperture = Tonight.BestApertureMm(p, root.Content);
            var live = loc.Id == LiveSky.LocationId ? StationPasses.LiveStations?.Invoke() : null;
            if (_items != null && ReferenceEquals(root, _root) && loc.Id == _locId && loc.LatDeg == _lat && loc.LonDegEast == _lon
                && night == _night && p.Mode == _mode && aperture == _aperture && ReferenceEquals(live, _live))
                return _items;
            double n0 = MeteorShowers.NightStartJdUt(night, loc);
            var passes = StationPasses.At(loc, n0, n0 + 1.0, live);
            _items = Tonight.Build(root.NowJdUt, loc, p, root.Content, root.NamedStars, passes);
            _root = root; _locId = loc.Id; _lat = loc.LatDeg; _lon = loc.LonDegEast;
            _night = night; _mode = p.Mode; _aperture = aperture; _live = live;
            return _items;
        }

        /// <summary>
        /// A body logged at jdUt (TelescopeController.LogNow). Returns the bonus paid. before, when given, leads the one
        /// notice; show false leaves the notice to the caller (NoticeText: LogNow shows it once the judge panel closes).
        /// </summary>
        public static int BodyLogged(GameRoot root, string bodyId, double jdUt, string before = null, bool show = true)
        {
            if (root == null || root.Progress == null) return 0;
            return Paid(root, Tonight.OnBodyLogged(root.Progress, Items(root), root.CurrentLocation, bodyId, jdUt, root.IsLive), before, show);
        }

        /// <summary>
        /// A satellite clicked at jdUt, new or logged already (SatelliteRenderer.Log). Returns the bonus paid. before, when
        /// given, leads the one notice ("Halden Station again. Tonight bonus: +$15.": the HUD shows only the last one).
        /// </summary>
        public static int SatelliteLogged(GameRoot root, string logId, double jdUt, string before = null)
        {
            if (root == null || root.Progress == null) return 0;
            return Paid(root, Tonight.OnSatelliteLogged(root.Progress, Items(root), root.CurrentLocation, logId, jdUt, root.IsLive), before);
        }

        /// <summary>A meteor newly noted at jdUt (MeteorRenderer.Note). Returns the bonus paid. before, when given, leads the one notice.</summary>
        public static int MeteorNoted(GameRoot root, double jdUt, string before = null)
        {
            if (root == null || root.Progress == null) return 0;
            return Paid(root, Tonight.OnMeteorNoted(root.Progress, Items(root), root.CurrentLocation, jdUt, root.IsLive), before);
        }

        /// <summary>The one notice for a bonus: "&lt;before&gt; Tonight bonus: +$15." (EventLines.BonusNotice alone without before).</summary>
        public static string NoticeText(int paid, string before)
        {
            string notice = EventLines.BonusNotice(paid);
            return string.IsNullOrEmpty(before) ? notice : before + " " + notice;
        }

        private static int Paid(GameRoot root, int paid, string before = null, bool show = true)
        {
            if (paid <= 0) return paid;
            root.Save();
            if (show) UiScreens.ShowNotice(NoticeText(paid, before));
            var card = TonightCard.Current;
            if (card != null && card.Shown) card.Show(); // the row gets its tick
            return paid;
        }
    }

    /// <summary>
    /// Tonight's card (Plan 6 spec §4): a small panel under the HUD's top-left corner with up to five lines for tonight
    /// and each line's bonus ("+$10"; "✓" once paid; nothing for eclipses, which keep their own reward, nor in Live sky).
    /// It comes once per night and place when the Sun goes below -12 deg (Tonight.ShouldShow, checked every CheckSeconds
    /// on the real clock) if anything is listed, and opens again from the HUD and the menu (Show). One click on its close
    /// button hides it; nothing else on it takes the pointer, so it never blocks the view. It is not a UiScreens screen
    /// (input never stands down for it): it hides while any screen is open, and a card due then waits until they close.
    /// The rows follow the mode: a new mode while it is up redraws it (in Live sky so does the station feed arriving or
    /// changing), and a new night or place puts it away, checked every frame before it is drawn (Frame), so no row of
    /// another mode, night or place is ever on screen.
    /// Works without a UIDocument (tests call Tick and read the texts). A check allocates nothing.
    /// </summary>
    public sealed class TonightCard : MonoBehaviour
    {
        public const float CheckSeconds = 1f;
        public const string PaidText = "✓";
        public const string CloseText = "×";

        [SerializeField] private UIDocument document;

        private static TonightCard _current;
        private GameRoot _root;
        private readonly List<string> _rows = new List<string>(), _bonuses = new List<string>();
        private double _nextCheck = double.NegativeInfinity;
        private VisualElement _boundTo, _panel, _list;
        private Label _title;
        private bool _drawnVisible = true;
        // ShouldShow worked out for these seen keys, place and night (the check makes a string)
        private HashSet<string> _dueSeen;
        private int _dueSeenCount;
        private string _dueLoc;
        private int _dueNight;
        private bool _dueKnown, _due;
        // what the shown rows were made for
        private string _shownLoc;
        private int _shownNight;
        private GameMode _shownMode;
        private IReadOnlyList<RealSatellite> _shownLive;

        /// <summary>The card in the scene (the HUD and the menu open it): the last one enabled, else the first found. Tests set it.</summary>
        public static TonightCard Current
        {
            get
            {
                if (_current == null) _current = FindFirstObjectByType<TonightCard>();
                return _current;
            }
            set => _current = value;
        }

        public GameRoot Root { get => _root != null ? _root : GameRoot.Instance; set => _root = value; }

        /// <summary>"Tonight · Istanbul street"; "Tonight · Live sky" in Live sky.</summary>
        public string TitleText { get; private set; } = "";
        /// <summary>The lines shown (EventLines.TonightRow for the mode now); "Nothing special tonight." when none.</summary>
        public IReadOnlyList<string> Rows => _rows;
        /// <summary>Each row's bonus: "+$10" (Tonight.BonusFor), "✓" once paid, "" for eclipses and in Live sky.</summary>
        public IReadOnlyList<string> Bonuses => _bonuses;
        /// <summary>Open (shown and not closed yet).</summary>
        public bool Shown { get; private set; }
        /// <summary>On screen: shown, and no screen open.</summary>
        public bool Visible => Shown && !UiScreens.AnyOpen;

        public void Configure(UIDocument doc) { document = doc; Bind(); }

        private void OnEnable()
        {
            _current = this;
            Bind();
        }

        private void OnDisable()
        {
            if (_current == this) _current = null;
            UiPointer.Untrack(document);
        }

        private void Bind()
        {
            if (document == null || document.rootVisualElement == null) return;
            UiPointer.Track(document); // a click on the close button is never a click on the sky
            var r = document.rootVisualElement;
            if (ReferenceEquals(_boundTo, r)) return;
            _boundTo = r;
            _panel = r.Q<VisualElement>("tonight");
            _title = r.Q<Label>("tonight-title");
            _list = r.Q<VisualElement>("tonight-rows");
            var close = r.Q<Button>("tonight-close");
            if (close != null)
            {
                close.text = CloseText;
                close.clicked += Hide;
            }
            Redraw();
        }

        private void Update()
        {
            Frame();
            double now = Time.realtimeSinceStartupAsDouble;
            if (now < _nextCheck) return;
            _nextCheck = now + CheckSeconds;
            Tick();
        }

        /// <summary>
        /// One check: the card comes when it is due (Tonight.ShouldShow), no screen is open and something is listed
        /// (marked shown and saved); a shown card follows the mode and goes with its night or place.
        /// </summary>
        public void Tick()
        {
            var root = Root;
            if (root == null || root.Progress == null || root.Content == null) return;
            var p = root.Progress;
            var loc = root.CurrentLocation;
            if (loc == null) return;
            double jd = root.NowJdUt;
            Follow();
            if (!UiScreens.AnyOpen && Due(p, jd, loc) && TonightHooks.Items(root).Count > 0)
            {
                Tonight.MarkShown(p, jd, loc);
                _dueKnown = false; // the seen keys changed
                root.Save();
                Show();
            }
            Apply();
        }

        /// <summary>
        /// The per-frame step (Update): a shown card follows the mode now (redrawn) and goes with its night or place,
        /// then the panel is shown or hidden. Allocates nothing while nothing changes.
        /// </summary>
        public void Frame()
        {
            Follow();
            Apply();
        }

        // A shown card made for another mode, or (Live sky) before the feed it now has, is redrawn; one for another
        // night or place is put away.
        private void Follow()
        {
            if (!Shown) return;
            var root = Root;
            var p = root != null ? root.Progress : null;
            var loc = root != null && root.Content != null ? root.CurrentLocation : null;
            if (p == null || loc == null) return;
            if (MeteorShowers.NightKey(root.NowJdUt, loc) != _shownNight || loc.Id != _shownLoc) Hide();
            else if (p.Mode != _shownMode || !ReferenceEquals(LiveFeed(loc), _shownLive)) Show();
        }

        // The Live sky feed's stations TonightHooks lists passes from (null outside Live sky or without a fresh feed).
        private static IReadOnlyList<RealSatellite> LiveFeed(Location loc) =>
            loc.Id == LiveSky.LocationId ? StationPasses.LiveStations?.Invoke() : null;

        // Tonight.ShouldShow, worked out again only when the seen keys, the place or the night change.
        private bool Due(PlayerProgress p, double jd, Location loc)
        {
            if (MeteorShowers.SunAltDeg(jd, loc) >= Tonight.DuskSunAltDeg) return false;
            int night = MeteorShowers.NightKey(jd, loc);
            int seenCount = p.TonightSeen != null ? p.TonightSeen.Count : -1;
            if (!_dueKnown || !ReferenceEquals(p.TonightSeen, _dueSeen) || seenCount != _dueSeenCount || night != _dueNight || loc.Id != _dueLoc)
            {
                _dueKnown = true;
                _dueSeen = p.TonightSeen;
                _dueSeenCount = seenCount;
                _dueNight = night;
                _dueLoc = loc.Id;
                _due = Tonight.ShouldShow(p, jd, loc);
            }
            return _due;
        }

        /// <summary>Shows the card with the rows for the mode now (the HUD's and the menu's Tonight).</summary>
        public void Show()
        {
            var root = Root;
            if (root == null || root.Progress == null || root.Content == null) return;
            var p = root.Progress;
            var loc = root.CurrentLocation;
            if (loc == null) return;
            bool live = root.IsLive;
            TitleText = EventLines.CardTitlePrefix + (live ? Hud.LiveText : loc.Name);
            _rows.Clear();
            _bonuses.Clear();
            foreach (var it in TonightHooks.Items(root))
            {
                string row = EventLines.TonightRow(it, p.Mode, p, root.Content, loc);
                if (string.IsNullOrEmpty(row)) continue;
                _rows.Add(row);
                _bonuses.Add(BonusFor(it, p, loc, live));
            }
            if (_rows.Count == 0)
            {
                _rows.Add(EventLines.NothingText);
                _bonuses.Add("");
            }
            _shownLoc = loc.Id;
            _shownNight = MeteorShowers.NightKey(root.NowJdUt, loc);
            _shownMode = p.Mode;
            _shownLive = LiveFeed(loc);
            Shown = true;
            Redraw();
        }

        /// <summary>Closes the card (its close button).</summary>
        public void Hide()
        {
            if (!Shown) return;
            Shown = false;
            Apply();
        }

        private static string BonusFor(TonightItem it, PlayerProgress p, Location loc, bool live)
        {
            if (live || it.Kind == TonightKind.Eclipse || it.Bonus <= 0) return "";
            if (Tonight.IsPaid(p, loc.Id, MeteorShowers.NightKey(it.JdUt, loc), it.Id)) return PaidText;
            return EventLines.BonusText(Tonight.BonusFor(p, it)); // a meeting half when either body is half-pay
        }

        private void Redraw()
        {
            if (_title != null) _title.text = TitleText;
            if (_list != null)
            {
                _list.Clear();
                for (int i = 0; i < _rows.Count; i++)
                {
                    var row = new VisualElement { pickingMode = PickingMode.Ignore };
                    row.AddToClassList("tonight-row");
                    var line = new Label(_rows[i]) { pickingMode = PickingMode.Ignore };
                    line.AddToClassList("tonight-line");
                    var bonus = new Label(_bonuses[i]) { pickingMode = PickingMode.Ignore };
                    bonus.AddToClassList("tonight-bonus");
                    row.Add(line);
                    row.Add(bonus);
                    _list.Add(row);
                }
            }
            _drawnVisible = !Visible; // force
            Apply();
        }

        // The panel on screen while Visible (set only when it changes).
        private void Apply()
        {
            bool v = Visible;
            if (_panel == null || v == _drawnVisible) return;
            _drawnVisible = v;
            _panel.style.display = v ? DisplayStyle.Flex : DisplayStyle.None;
        }
    }
}
