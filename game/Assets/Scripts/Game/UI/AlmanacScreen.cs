using System.Collections.Generic;
using System.Globalization;
using StarDiscovery.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace StarDiscovery.Game.UI
{
    /// <summary>
    /// The Almanac (needs the book; Plan 6 spec §5, §6b): sky events coming up at the current location (Almanac.Upcoming:
    /// eclipses and showers a year ahead, meetings, Algol and planets at their best 60 days, station passes 3 days), in
    /// time order under one header per local date, each row what (EventLines.AlmanacTitle for the mode now; rows the mode
    /// hides are left out), when (local time) and where. "Wait until" jumps to 30 min before it can be logged (forward
    /// only, then the screen closes; a reminder on the way stops it there); an event about to start says "Soon", one
    /// under way "Now". Each row has a bell: a reminder 10 min of game time before it starts (ReminderRunner). Live sky
    /// has no "Wait until" (the real clock runs); the bells work there. Opening it drops ended reminders. Works without
    /// a UIDocument.
    /// </summary>
    public sealed class AlmanacScreen : MonoBehaviour, IScreen
    {
        public const string Id = "almanac";
        public const double LeadDays = 30.0 / 1440.0;
        public const string GoText = "Wait until";
        public const string SoonText = "Soon";
        public const string NowText = "Now";
        public const string BellText = "Remind me"; // the game font has no bell glyph
        public const string EmptyText = "Nothing coming up.";
        public const string DateFormat = "ddd d MMM";

        /// <summary>One Almanac row: the event, its local date ("Thu 24 Dec"), title, time ("19:16–19:18") and where ("" when unknown).</summary>
        public readonly struct Row
        {
            public readonly AlmanacEntry Entry;
            public readonly string Date, Title, Time, Where;
            public Row(AlmanacEntry e, string date, string title, string time, string where) { Entry = e; Date = date; Title = title; Time = time; Where = where; }
        }

        [SerializeField] private UIDocument document;

        private VisualElement _root, _boundTo;
        private ScrollView _list;
        private readonly List<Row> _rows = new List<Row>();
        private readonly List<AlmanacEntry> _entries = new List<AlmanacEntry>();
        private readonly List<string> _headers = new List<string>();
        private readonly List<Button> _bells = new List<Button>();
        // Almanac.Upcoming (~0.5-1 s) worked out once per place, night, live feed and best telescope (Upcoming)
        private IReadOnlyList<AlmanacEntry> _upcoming;
        private GameRoot _upRoot;
        private string _upLoc;
        private double _upLat, _upLon, _upAperture;
        private int _upNight, _upSources;
        private IReadOnlyList<RealSatellite> _upLive;

        public bool IsOpen { get; private set; }
        /// <summary>The listed events (Rows' entries, same order).</summary>
        public IReadOnlyList<AlmanacEntry> Entries => _entries;
        public IReadOnlyList<Row> Rows => _rows;
        /// <summary>The date headers, in order: one per date.</summary>
        public IReadOnlyList<string> Headers => _headers;

        private static GameRoot Root => GameRoot.Instance;

        public void Configure(UIDocument doc) { document = doc; Bind(); }

        private void OnEnable()
        {
            UiScreens.Register(Id, this);
            Bind();
        }

        private void OnDisable()
        {
            UiScreens.Unregister(Id, this);
            IsOpen = false;
        }

        private void Bind()
        {
            if (document == null || document.rootVisualElement == null) return;
            var r = document.rootVisualElement;
            if (ReferenceEquals(_boundTo, r)) return;
            _boundTo = r;
            _root = r.Q<VisualElement>("almanac-root");
            _list = r.Q<ScrollView>("list");
            var close = r.Q<Button>("close");
            if (close != null) close.clicked += Close;
            Rebuild();
        }

        public void Open(string arg)
        {
            var root = Root;
            if (root == null || root.Progress == null) return;
            var p = root.Progress;
            if (!p.Owned.Contains(Hud.AlmanacItemId)) return; // the Almanac is a book from the shop
            int before = p.Reminders.Count;
            double liveNow = root.IsLive ? root.Live.JdUt
                : LiveSky.JdUtNow(root.Live != null ? root.Live.UtcNow() : System.DateTime.UtcNow);
            Reminders.Prune(p, p.JdUt, liveNow);
            if (p.Reminders.Count != before) root.Save();
            Build(root);
            IsOpen = true;
            Rebuild();
            UiScreens.NotifyOpened(Id);
        }

        private void Build(GameRoot root)
        {
            var p = root.Progress;
            var loc = root.CurrentLocation;
            _rows.Clear();
            _entries.Clear();
            _headers.Clear();
            double now = root.NowJdUt;
            foreach (var e in Upcoming(root, loc, now))
            {
                if (e.EndJdUt < now) continue; // ended since the list was worked out
                string title = EventLines.AlmanacTitle(e, p.Mode, p, root.Content);
                if (string.IsNullOrEmpty(title)) continue; // hidden in this mode
                string date = loc.JdUtToLocal(e.JdUt).ToString(DateFormat, CultureInfo.InvariantCulture);
                string where = e.Kind == AlmanacKind.StationPass ? EventLines.WhereTo(e.AzDeg, e.EndAzDeg) : EventLines.Where(e.AzDeg);
                _rows.Add(new Row(e, date, title, Almanac.Times(e.JdUt, e.EndJdUt, loc), where ?? ""));
                _entries.Add(e);
                if (_headers.Count == 0 || _headers[_headers.Count - 1] != date) _headers.Add(date);
            }
        }

        /// <summary>
        /// Almanac.Upcoming from now at loc, a year ahead; kept while the place (id and spot), the night, the registered
        /// sources, the Live sky feed and the best telescope owned stay (rows that end meanwhile are dropped by Build).
        /// </summary>
        private IReadOnlyList<AlmanacEntry> Upcoming(GameRoot root, Location loc, double now)
        {
            int night = MeteorShowers.NightKey(now, loc);
            double aperture = Tonight.BestApertureMm(root.Progress, root.Content);
            var live = loc.Id == LiveSky.LocationId ? StationPasses.LiveStations?.Invoke() : null;
            int sources = Almanac.ExtraSources.Count;
            if (_upcoming == null || !ReferenceEquals(root, _upRoot) || loc.Id != _upLoc || loc.LatDeg != _upLat || loc.LonDegEast != _upLon
                || night != _upNight || aperture != _upAperture || !ReferenceEquals(live, _upLive) || sources != _upSources)
            {
                _upcoming = Almanac.Upcoming(now, loc, Almanac.DefaultDays);
                _upRoot = root; _upLoc = loc.Id; _upLat = loc.LatDeg; _upLon = loc.LonDegEast;
                _upNight = night; _upAperture = aperture; _upLive = live; _upSources = sources;
            }
            return _upcoming;
        }

        public void Close()
        {
            if (!IsOpen) return;
            IsOpen = false;
            Rebuild();
            UiScreens.NotifyClosed(Id);
        }

        /// <summary>
        /// "Wait until" while the jump lies ahead, "Soon" in the last 30 min before it can be logged (LogJdUt), "Now" once
        /// it can. In Live sky (the real clock: no jumps) "" instead of "Wait until".
        /// </summary>
        public static string Action(AlmanacEntry e, double nowJdUt, bool liveSky = false)
        {
            if (nowJdUt < e.LogJdUt - LeadDays) return liveSky ? "" : GoText;
            return nowJdUt < e.LogJdUt ? SoonText : NowText;
        }

        /// <summary>
        /// The Wait until button of row i: jumps to 30 min before it can be logged (LogJdUt; never back; a reminder on the
        /// way stops it there) and closes the screen. Never in Live sky.
        /// </summary>
        public bool Go(int index)
        {
            var root = Root;
            if (!IsOpen || root == null || root.Clock == null || root.IsLive || index < 0 || index >= _rows.Count) return false;
            if (!root.Clock.JumpTo(_rows[index].Entry.LogJdUt - LeadDays)) return false;
            Close();
            return true;
        }

        /// <summary>Whether row i's bell is on.</summary>
        public bool IsReminded(int index)
        {
            var root = Root;
            if (root == null || root.Progress == null || index < 0 || index >= _rows.Count) return false;
            return Reminders.IsSet(root.Progress, _rows[index].Entry.Id, root.CurrentLocation.Id);
        }

        /// <summary>Row i's bell: sets the reminder here (or removes it) and saves. Returns whether it is on now.</summary>
        public bool ToggleBell(int index)
        {
            var root = Root;
            if (root == null || root.Progress == null || index < 0 || index >= _rows.Count) return false;
            bool on = Reminders.Toggle(root.Progress, _rows[index].Entry, root.CurrentLocation.Id);
            root.Save();
            if (index < _bells.Count) _bells[index].EnableInClassList("almanac-bell--on", on); // the list keeps its place
            return on;
        }

        public void Rebuild()
        {
            if (_root == null) return;
            _root.style.display = IsOpen ? DisplayStyle.Flex : DisplayStyle.None;
            if (!IsOpen || _list == null) return;
            _list.Clear();
            _bells.Clear();
            if (_rows.Count == 0)
            {
                var none = new Label(EmptyText);
                none.AddToClassList("line");
                _list.Add(none);
                return;
            }
            var root = Root;
            double now = root != null && root.Progress != null ? root.NowJdUt : 0.0;
            bool live = root != null && root.IsLive;
            string date = null;
            for (int i = 0; i < _rows.Count; i++)
            {
                var r = _rows[i];
                int index = i;
                if (r.Date != date)
                {
                    date = r.Date;
                    var head = new Label(date);
                    head.AddToClassList("almanac-date");
                    _list.Add(head);
                }
                var row = new VisualElement();
                row.AddToClassList("shop-row");
                var title = new Label(r.Title);
                title.AddToClassList("almanac-title");
                var time = new Label(r.Time);
                time.AddToClassList("almanac-time");
                var where = new Label(r.Where);
                where.AddToClassList("almanac-where");
                row.Add(title);
                row.Add(time);
                row.Add(where);
                var bell = new Button(() => ToggleBell(index)) { text = BellText };
                bell.AddToClassList("btn");
                bell.AddToClassList("almanac-bell");
                bell.EnableInClassList("almanac-bell--on", IsReminded(i));
                row.Add(bell);
                _bells.Add(bell);
                string act = Action(r.Entry, now, live);
                if (act == GoText)
                {
                    var go = new Button(() => Go(index)) { text = GoText };
                    go.AddToClassList("btn");
                    go.AddToClassList("almanac-go");
                    row.Add(go);
                }
                else
                {
                    var l = new Label(act); // "" in Live sky: keeps the column
                    l.AddToClassList("almanac-go");
                    l.AddToClassList("almanac-now");
                    row.Add(l);
                }
                _list.Add(row);
            }
        }
    }
}
