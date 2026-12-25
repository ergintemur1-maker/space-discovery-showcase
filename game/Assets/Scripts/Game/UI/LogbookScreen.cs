using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using StarDiscovery.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace StarDiscovery.Game.UI
{
    /// <summary>
    /// The logbook. Left: search, sort, place and group buttons over the rows (LogbookRows: entries "#7 — Jupiter" / "#4"
    /// with a short sub line and the distance as light-time; satellites and sky events by their title). Names, groups and
    /// distances show only what the player has worked out (LogbookIndex). Right, the chosen entry: the player's own
    /// picture of the selected look (its sketch when there is none), "Your looks" to pick another, the title and tags, the
    /// short line, the notes tiles, the details (Moved, chart result, learned names, the selected look's time, gear and
    /// judged clues, editable through the JudgePanel), Chart, Report and Delete (asks first, inline; numbers stay, so gaps
    /// show). Or the chosen sighting. Only the shown entry's pictures are read. Works without a UIDocument.
    /// </summary>
    public sealed class LogbookScreen : MonoBehaviour, IScreen
    {
        public const string Id = UiScreens.LogbookId;

        public const string SearchHint = "Search names or #number…";
        public const string AllPlaces = "All places";
        public const string NothingLogged = "Nothing logged yet.";
        public const string NothingMatches = "Nothing matches.";
        public const string NotIdentifiedYet = "Not identified yet";
        /// <summary>The sort dropdown's labels, in LogSort order.</summary>
        public static readonly string[] SortLabels = { "Newest", "Oldest", "Name", "Nearest", "Farthest", "Brightest" };
        public const string YourLooks = "Your looks";
        public const string NotesText = "Notes";
        public const string YourView = "Your view";
        public const string NoValue = "—";
        public const string ReportedYes = "✓";
        public const string DistanceText = "Distance";

        // The group buttons ("group-" + key), in order; null = All.
        private static readonly (string Key, LogGroup? Group)[] GroupKeys =
        {
            ("all", null), ("moonsun", LogGroup.MoonSun), ("planets", LogGroup.Planets), ("stars", LogGroup.Stars),
            ("satellites", LogGroup.Satellites), ("events", LogGroup.Events), ("notid", LogGroup.NotIdentified),
        };

        [SerializeField] private UIDocument document;
        [SerializeField] private JudgePanel judge;

        private VisualElement _root, _boundTo;
        private ScrollView _list, _detail;
        private TextField _search;
        private DropdownField _sort, _place;
        private readonly List<Button> _groupButtons = new List<Button>();
        private readonly List<string> _placeIds = new List<string>();
        private readonly List<string> _titles = new List<string>();
        // The buttons of the rows shown, by row key ("#7", "e:<sighting id>"), and the key of the one marked on.
        private readonly Dictionary<string, Button> _rowButtons = new Dictionary<string, Button>();
        private string _onKey;
        // The look picked on entry _lookFor (an index into its looks); -1 = the newest.
        private int _look = -1, _lookFor;

        // The rows of the whole book, made again only when the book changes (the stamp), not on every pick or keystroke.
        private List<LogRow> _rows;
        private int _rowsStamp;
        private PlayerProgress _rowsFor;

        public bool IsOpen { get; private set; }
        /// <summary>Number of the entry on show (0 = none, or a sighting is on show).</summary>
        public int Selected { get; private set; }
        /// <summary>Id of the sighting on show; null when an entry (or nothing) is.</summary>
        public string SelectedEvent { get; private set; }
        /// <summary>
        /// Search, sort, place and group: kept while the game runs, not saved. They live on the GameRoot (which outlives
        /// the location scenes), so travelling keeps them; this screen's own only while there is none.
        /// </summary>
        public LogQuery Query => Root != null ? Root.LogbookQuery : _ownQuery;
        private readonly LogQuery _ownQuery = new LogQuery();

        /// <summary>The search box has the keys (B is then a letter, not the logbook key).</summary>
        public bool Typing
        {
            get
            {
                var f = _boundTo?.panel?.focusController?.focusedElement as VisualElement;
                return f != null && _search != null && (f == _search || _search.Contains(f));
            }
        }

        private static GameRoot Root => GameRoot.Instance;

        public void Configure(UIDocument doc, JudgePanel j)
        {
            document = doc;
            judge = j;
            Bind();
        }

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
            _root = r.Q<VisualElement>("logbook-root");
            _list = r.Q<ScrollView>("list");
            _detail = r.Q<ScrollView>("detail");
            var close = r.Q<Button>("close");
            if (close != null) close.clicked += Close;

            _search = r.Q<TextField>("search");
            if (_search != null) _search.RegisterValueChangedCallback(e => { if (e.newValue != (Query.Search ?? "")) SetSearch(e.newValue); });
            _sort = r.Q<DropdownField>("sort");
            if (_sort != null)
            {
                _sort.choices = SortLabels.ToList();
                _sort.RegisterValueChangedCallback(e =>
                {
                    int i = Array.IndexOf(SortLabels, e.newValue);
                    if (i >= 0 && (LogSort)i != Query.Sort) SetSort((LogSort)i);
                });
            }
            _place = r.Q<DropdownField>("place");
            if (_place != null)
            {
                _place.choices = new List<string> { AllPlaces };
                _place.RegisterValueChangedCallback(e =>
                {
                    int i = _place.choices.IndexOf(e.newValue);
                    if (i < 0) return;
                    string id = i == 0 || i - 1 >= _placeIds.Count ? null : _placeIds[i - 1];
                    if (id != Query.LocationId) SetPlace(id);
                });
            }
            _groupButtons.Clear();
            foreach (var (key, group) in GroupKeys)
            {
                var b = r.Q<Button>("group-" + key);
                _groupButtons.Add(b);
                if (b != null) b.clicked += () => SetGroup(group);
            }
            Rebuild();
        }

        /// <summary>
        /// arg = an entry number to show, or null (keeps what was on show). A number not in the book (deleted) shows the
        /// last entry; with nothing on show, the first row shown is.
        /// </summary>
        public void Open(string arg)
        {
            var root = Root;
            DeleteAsked = 0;
            if (root != null && root.Progress != null)
            {
                var book = root.Progress.Logbook;
                bool number = int.TryParse(arg, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n);
                if (number)
                {
                    Selected = n;
                    SelectedEvent = null;
                    _look = -1;
                }
                if (!HasSelection(book))
                {
                    if (number && book.Entries.Count > 0) Selected = book.Entries[book.Entries.Count - 1].Number;
                    else SelectFirstShown(root);
                }
            }
            IsOpen = true;
            Rebuild();
            UiScreens.NotifyOpened(Id);
        }

        public void Close()
        {
            DeleteAsked = 0;
            if (!IsOpen) return;
            if (Typing) _boundTo.panel.focusController.focusedElement.Blur(); // the keys go back to the game
            IsOpen = false;
            Rebuild();
            UiScreens.NotifyClosed(Id);
        }

        private int _stamp = -1;

        // The list changes under an open logbook (a discovery or a learned name, a report proving the kind, a log, a
        // sighting): refresh then.
        private void Update() => Tick();

        /// <summary>Rebuilds when the book changed since the last build (Update calls it each frame).</summary>
        public void Tick()
        {
            if (!IsOpen || Root == null || Root.Progress == null) return;
            if (Stamp(Root.Progress) != _stamp) Rebuild();
        }

        private static int Stamp(PlayerProgress p)
        {
            unchecked
            {
                int s = p.Discovered.Count * 7 + p.Logbook.Events.Count;
                s = s * 31 + p.KnownNames.Count;
                s = s * 31 + (p.EasyNamed?.Count ?? 0);
                foreach (var e in p.Logbook.Entries)
                {
                    s = s * 31 + e.Number;
                    s = s * 31 + e.Observations.Count + 1;
                    s = s * 31 + (e.LearnedNames?.Count ?? 0);
                    s = s * 31 + (e.ProvenKind == null ? 0 : StringComparer.Ordinal.GetHashCode(e.ProvenKind));
                }
                return s;
            }
        }

        public const string DeleteText = "Delete";
        public const string DeleteAskText = "Delete this entry? It can't be undone.";
        public const string DeleteYesText = "Delete";
        public const string DeleteNoText = "Cancel";

        /// <summary>The entry whose Delete confirm is showing (0 = no confirm).</summary>
        public int DeleteAsked { get; private set; }

        public void Select(int number)
        {
            Selected = number;
            SelectedEvent = null;
            DeleteAsked = 0;
            _look = -1;
            RefreshSelection();
        }

        /// <summary>The look on show: an index into the shown entry's looks (the newest unless one was picked); -1 with no entry.</summary>
        public int SelectedLook
        {
            get
            {
                var root = Root;
                var e = root != null && root.Progress != null && SelectedEvent == null ? root.Progress.Logbook.Find(Selected) : null;
                return e == null ? -1 : LookIndex(e);
            }
        }

        /// <summary>Shows another look of the shown entry (its picture, caption and details); a look not there changes nothing.</summary>
        public void SelectLook(int index)
        {
            var root = Root;
            var e = root != null && root.Progress != null && SelectedEvent == null ? root.Progress.Logbook.Find(Selected) : null;
            if (e == null || index < 0 || index >= e.Observations.Count || e.Observations[index] == null) return;
            _look = index;
            _lookFor = e.Number;
            RefreshSelection();
        }

        private int LookIndex(LogEntry e)
        {
            var obs = e.Observations;
            if (_look >= 0 && _lookFor == e.Number && _look < obs.Count && obs[_look] != null) return _look;
            int newest = -1;
            for (int i = 0; i < obs.Count; i++)
                if (obs[i] != null && (newest < 0 || obs[i].JdUt >= obs[newest].JdUt)) newest = i;
            return newest;
        }

        /// <summary>Shows a sighting (satellite or sky event) by its id.</summary>
        public void SelectEvent(string id)
        {
            SelectedEvent = id;
            Selected = 0;
            DeleteAsked = 0;
            RefreshSelection();
        }

        public void SetSearch(string text)
        {
            Query.Search = text;
            RefreshList();
        }

        public void SetSort(LogSort sort)
        {
            Query.Sort = sort;
            RefreshList();
        }

        /// <summary>Only rows logged at this location; null = all places.</summary>
        public void SetPlace(string locationId)
        {
            Query.LocationId = locationId;
            RefreshList();
        }

        /// <summary>Only rows of this group; null = all.</summary>
        public void SetGroup(LogGroup? group)
        {
            Query.Group = group;
            RefreshList();
        }

        /// <summary>The titles of the rows shown, top first (tests).</summary>
        public List<string> RowTitles() => new List<string>(_titles);

        /// <summary>The entry's Delete: shows the confirm. Ignored while the judge panel is open or for a number not in the book.</summary>
        public void AskDelete(int number)
        {
            var root = Root;
            if (JudgePanel.AnyOpen || root == null || root.Progress == null || root.Progress.Logbook.Find(number) == null) return;
            Selected = number;
            SelectedEvent = null;
            DeleteAsked = number;
            RefreshSelection();
        }

        public void CancelDelete()
        {
            DeleteAsked = 0;
            RefreshSelection();
        }

        /// <summary>The confirm's Delete: the entry goes for good; the last entry left is shown. False when nothing was deleted.</summary>
        public bool ConfirmDelete()
        {
            var root = Root;
            if (DeleteAsked == 0 || JudgePanel.AnyOpen || root == null || root.Progress == null) return false;
            int number = DeleteAsked;
            DeleteAsked = 0;
            bool deleted = root.DeleteEntry(number);
            var entries = root.Progress.Logbook.Entries;
            Selected = entries.Count > 0 ? entries[entries.Count - 1].Number : 0;
            SelectedEvent = null;
            Rebuild();
            return deleted;
        }

        private bool HasSelection(Logbook book) =>
            SelectedEvent != null ? book.Events.Exists(x => x.Id == SelectedEvent) : book.Find(Selected) != null;

        private void SelectFirstShown(GameRoot root)
        {
            var first = LogbookIndex.Query(Rows(root, Stamp(root.Progress)), Query).FirstOrDefault();
            Selected = first != null && first.EventId == null ? first.Number : 0;
            SelectedEvent = first?.EventId;
        }

        private List<LogRow> Rows(GameRoot root, int stamp)
        {
            var p = root.Progress;
            if (_rows == null || stamp != _rowsStamp || !ReferenceEquals(p, _rowsFor))
            {
                _rows = LogbookIndex.Rows(p, root.Content, root.Facts);
                _rowsStamp = stamp;
                _rowsFor = p;
            }
            return _rows;
        }

        /// <summary>The list and the detail, again.</summary>
        public void Rebuild()
        {
            if (!Ready(out var root, out int stamp)) return;
            BuildList(root, stamp);
            ShowDetail(root, stamp);
        }

        // The filters changed: the rows again; the detail stays (unless the book changed too).
        private void RefreshList()
        {
            if (!Ready(out var root, out int stamp)) return;
            bool changed = stamp != _stamp;
            BuildList(root, stamp);
            if (changed) ShowDetail(root, stamp);
        }

        // The selection or its Delete confirm changed: the highlight moves on the rows shown; the detail again.
        private void RefreshSelection()
        {
            if (!Ready(out var root, out int stamp)) return;
            if (stamp != _stamp) BuildList(root, stamp);
            else MarkSelected();
            ShowDetail(root, stamp);
        }

        // Shows or hides the screen; true when it is open with a game to show (stamp: the book as it is now).
        private bool Ready(out GameRoot root, out int stamp)
        {
            root = null;
            stamp = 0;
            if (_root == null) return false;
            _root.style.display = IsOpen ? DisplayStyle.Flex : DisplayStyle.None;
            if (!IsOpen) return false;
            root = Root;
            if (root == null || root.Progress == null) return false;
            stamp = Stamp(root.Progress);
            return true;
        }

        private void BuildList(GameRoot root, int stamp)
        {
            var book = root.Progress.Logbook;
            _stamp = stamp;
            var rows = Rows(root, stamp);
            ShowControls(rows, root.Content);
            var shown = LogbookIndex.Query(rows, Query);

            _list.Clear();
            _titles.Clear();
            _rowButtons.Clear();
            if (rows.Count == 0) _list.Add(Text(NothingLogged, "line"));
            else if (shown.Count == 0) _list.Add(Text(NothingMatches, "line"));
            var entries = new Dictionary<int, LogEntry>();
            foreach (var e in book.Entries) entries[e.Number] = e;
            var events = new Dictionary<string, EventSighting>();
            foreach (var ev in book.Events) if (ev.Id != null) events[ev.Id] = ev;
            foreach (var row in shown)
            {
                string title;
                Button b;
                if (row.EventId != null)
                {
                    string id = row.EventId;
                    b = LogbookRows.SightingRow(row, events.TryGetValue(id, out var ev) ? ev : null, root, () => SelectEvent(id), out title);
                }
                else
                {
                    int number = row.Number;
                    b = LogbookRows.EntryRow(row, entries.TryGetValue(number, out var e) ? e : null, () => Select(number), out title);
                }
                _titles.Add(title);
                _rowButtons[KeyOf(row)] = b;
                _list.Add(b);
            }
            _onKey = null;
            MarkSelected();
        }

        // The detail keeps what is on show, even when the filter hides its row.
        private void ShowDetail(GameRoot root, int stamp)
        {
            var book = root.Progress.Logbook;
            var rows = Rows(root, stamp);
            if (SelectedEvent != null)
                BuildSighting(book.Events.Find(x => x.Id == SelectedEvent), rows.Find(r => r.EventId == SelectedEvent), root);
            else
                BuildDetail(book.Find(Selected), rows.Find(r => r.EventId == null && r.Number == Selected), root);
        }

        private static string KeyOf(LogRow row) => row.EventId != null ? "e:" + row.EventId : "#" + row.Number;

        private string SelectedKey => SelectedEvent != null ? "e:" + SelectedEvent : Selected != 0 ? "#" + Selected : null;

        // Moves "logbook-entry--on" to the selected row's button (when it is shown).
        private void MarkSelected()
        {
            string key = SelectedKey;
            if (_onKey == key) return;
            if (_onKey != null && _rowButtons.TryGetValue(_onKey, out var was)) was.RemoveFromClassList("logbook-entry--on");
            if (key != null && _rowButtons.TryGetValue(key, out var now)) now.AddToClassList("logbook-entry--on");
            _onKey = key;
        }

        // The search box, sort, places (from every row; a place no longer in the book falls back to All places) and groups.
        private void ShowControls(List<LogRow> rows, ContentDb c)
        {
            if (_search != null && _search.value != (Query.Search ?? "")) _search.SetValueWithoutNotify(Query.Search ?? "");
            _sort?.SetValueWithoutNotify(SortLabels[(int)Query.Sort]);
            _placeIds.Clear();
            _placeIds.AddRange(LogbookIndex.Places(rows));
            if (Query.LocationId != null && !_placeIds.Contains(Query.LocationId)) Query.LocationId = null;
            if (_place != null)
            {
                var names = new List<string> { AllPlaces };
                foreach (var id in _placeIds) names.Add(c?.LocationOrHome(id)?.Name ?? id);
                _place.choices = names;
                _place.SetValueWithoutNotify(Query.LocationId == null ? AllPlaces : names[_placeIds.IndexOf(Query.LocationId) + 1]);
            }
            for (int i = 0; i < GroupKeys.Length && i < _groupButtons.Count; i++)
                _groupButtons[i]?.EnableInClassList("logbook-group--on", GroupKeys[i].Group == Query.Group);
        }

        // ---- detail ----

        // The shown entry, top to bottom: picture, title, tags, line, Your looks, Notes, details, buttons (and the confirm).
        private void BuildDetail(LogEntry e, LogRow row, GameRoot root)
        {
            _detail.Clear();
            if (e == null) return;
            var c = root.Content;
            int li = LookIndex(e);
            var look = li >= 0 ? e.Observations[li] : null;
            Observation first = null;
            foreach (var o in e.Observations) if (o != null) { first = o; break; }

            // the thumbnails first, the big picture last (the selected look's picture, already among them)
            var pictured = PicturedLooks(e, li);
            var looks = new VisualElement { name = "looks" };
            looks.AddToClassList("logbook-looks");
            for (int i = 0; i < e.Observations.Count; i++)
            {
                var o = e.Observations[i];
                if (o != null) looks.Add(Thumb(root, o, i, i == li, pictured.Contains(i)));
            }
            if (look != null) _detail.Add(Hero(root, look.SnapshotFile, look, Caption(look, root), null));

            _detail.Add(Title(row != null ? LogbookRows.EntryTitle(row) : "#" + e.Number));

            var tags = new VisualElement { name = "tags" };
            tags.AddToClassList("logbook-tags");
            if (row != null && (row.Named || row.Proven) && first != null) tags.Add(Tag(LogbookRows.KindText(row, first.BodyType), "logbook-tag--kind"));
            var places = new List<string>();
            foreach (var o in e.Observations)
            {
                string place = o != null ? c?.LocationOrHome(o.LocationId)?.Name : null;
                if (place != null && !places.Contains(place)) places.Add(place);
            }
            foreach (var place in places) tags.Add(Tag(place, "logbook-tag--place"));
            _detail.Add(tags);

            // named: the card line (none when there is none); else the selected look's clues
            string line = row != null && row.Named ? c?.Curated(e.BodyId)?.CardLine : look != null ? UiText.ClueLine(look) : null;
            if (!string.IsNullOrEmpty(line))
            {
                var l = Text(line, "logbook-line");
                l.name = "line";
                _detail.Add(l);
            }

            _detail.Add(Text(YourLooks, "logbook-label"));
            _detail.Add(looks);

            _detail.Add(Text(NotesText, "logbook-label"));
            _detail.Add(Tiles(e, row, c));
            _detail.Add(Details(e, look, root));

            int number = e.Number;
            var actions = new VisualElement();
            actions.AddToClassList("obs-actions");
            var chart = new Button(() => UiScreens.Open("chart:" + number.ToString(CultureInfo.InvariantCulture))) { text = "Chart" };
            chart.AddToClassList("btn");
            actions.Add(chart);
            var report = new Button(() => UiScreens.Open("report:" + number.ToString(CultureInfo.InvariantCulture))) { text = "Report" };
            report.AddToClassList("btn");
            report.AddToClassList("btn--primary");
            // the guide: "Report it." lights Report on the step's own body; "Name ..." lights Chart on the star to name
            if (GuideHooks.ReportGlows(e)) report.AddToClassList(GuideHooks.GlowClass);
            if (GuideHooks.ChartGlows(e)) chart.AddToClassList(GuideHooks.GlowClass);
            actions.Add(report);
            var delete = new Button(() => AskDelete(number)) { text = DeleteText, name = "delete" };
            delete.AddToClassList("btn");
            actions.Add(delete);
            _detail.Add(actions);
            if (DeleteAsked == number) _detail.Add(DeleteConfirm());
        }

        // "25 mm eyepiece 35.2x · 14 Nov, 21:05 · Istanbul street" ("Eye" for the naked eye); Hero puts "Your view · "
        // before it over the player's own picture.
        private static string Caption(Observation o, GameRoot root)
        {
            var c = root.Content;
            var loc = UiText.TimeLocation(o.LocationId, c, root.CurrentLocation);
            string s = o.TelescopeId == null ? UiText.Eye : UiText.Gear(o, c);
            if (loc != null) s += " · " + UiText.DayMonthClock(loc.JdUtToLocal(o.JdUt));
            string place = c?.LocationOrHome(o.LocationId)?.Name;
            return place != null ? s + " · " + place : s;
        }

        // The big picture: the file's picture ("hero"); else the look's sketch ("hero-sketch"); else the icon, large.
        // The caption reads "Your view · ..." only over a picture.
        private static VisualElement Hero(GameRoot root, string file, Observation sketchOf, string caption, string iconClass)
        {
            var box = new VisualElement { name = "hero-box" };
            box.AddToClassList("logbook-hero");
            var tex = Snapshots.Load(root, file); // the cache's: never destroyed here, loaded again on every show
            if (tex != null)
            {
                var img = new Image { name = "hero", image = tex, scaleMode = ScaleMode.ScaleToFit, pickingMode = PickingMode.Ignore };
                img.AddToClassList("logbook-hero-pic");
                box.Add(img);
            }
            else if (sketchOf != null) box.Add(Sketch(sketchOf, "hero-sketch", "logbook-hero-pic"));
            else if (iconClass != null)
            {
                var icon = LogbookRows.Icon(iconClass);
                icon.AddToClassList("logbook-hero-icon");
                box.Add(icon);
            }
            if (caption != null)
            {
                var cap = new Label(tex != null ? YourView + " · " + caption : caption) { name = "hero-caption", pickingMode = PickingMode.Ignore };
                cap.AddToClassList("logbook-hero-caption");
                box.Add(cap);
            }
            return box;
        }

        private static PaintedElement Sketch(Observation o, string name, string cls)
        {
            var sketch = new PaintedElement { name = name, pickingMode = PickingMode.Ignore };
            sketch.Paint = (ctx, rect) => SketchPainter.Paint(ctx, rect, o);
            sketch.AddToClassList(cls);
            return sketch;
        }

        /// <summary>Most thumbnails with their picture: one fewer than the cache holds, so a pick never reads them all again.</summary>
        public const int MaxPictureThumbs = Snapshots.CacheSize - 1;

        // The looks whose thumbnail shows its picture: the selected one and the newest others, MaxPictureThumbs in all
        // (the rest show their sketch). More would push each other out of the cache on every pick and show blank.
        private static HashSet<int> PicturedLooks(LogEntry e, int selected)
        {
            var obs = e.Observations;
            var set = new HashSet<int>();
            if (selected >= 0) set.Add(selected);
            var others = new List<int>();
            for (int i = 0; i < obs.Count; i++) if (i != selected && obs[i] != null) others.Add(i);
            others.Sort((a, b) => obs[b].JdUt != obs[a].JdUt ? obs[b].JdUt.CompareTo(obs[a].JdUt) : b.CompareTo(a)); // newest first
            foreach (int i in others)
            {
                if (set.Count >= MaxPictureThumbs) break;
                set.Add(i);
            }
            return set;
        }

        // One of "Your looks": its picture (when pictured and readable; else its sketch) over "80 mm · 12 Nov"; a click shows it.
        private VisualElement Thumb(GameRoot root, Observation o, int index, bool on, bool pictured)
        {
            var thumb = new VisualElement();
            thumb.AddToClassList("logbook-look");
            thumb.EnableInClassList("look--on", on);
            var tex = pictured ? Snapshots.Load(root, o.SnapshotFile) : null;
            if (tex != null)
            {
                var img = new Image { image = tex, scaleMode = ScaleMode.ScaleAndCrop, pickingMode = PickingMode.Ignore };
                img.AddToClassList("logbook-look-pic");
                thumb.Add(img);
            }
            else thumb.Add(Sketch(o, null, "logbook-look-sketch"));
            var loc = UiText.TimeLocation(o.LocationId, root.Content, root.CurrentLocation);
            string when = loc != null ? " · " + UiText.DayMonth(loc.JdUtToLocal(o.JdUt)) : "";
            var label = Text(UiText.GearShort(o, root.Content) + when, "logbook-look-label");
            label.pickingMode = PickingMode.Ignore;
            thumb.Add(label);
            thumb.AddManipulator(new Clickable(() => SelectLook(index)));
            return thumb;
        }

        // Looks, Nights, Best gear, Brightness, the distance (its unit as the label) and Reported.
        private static VisualElement Tiles(LogEntry e, LogRow row, ContentDb c)
        {
            var tiles = new VisualElement { name = "tiles" };
            tiles.AddToClassList("logbook-tiles");
            tiles.Add(Tile("looks", (row?.Looks ?? e.Observations.Count).ToString(CultureInfo.InvariantCulture), "Looks"));
            tiles.Add(Tile("nights", row != null ? row.Nights.ToString(CultureInfo.InvariantCulture) : NoValue, "Nights"));
            tiles.Add(Tile("gear", UiText.BestGear(e, c), "Best gear"));
            tiles.Add(Tile("brightness", row?.BestMag != null ? ResearchText.Mag(row.BestMag.Value) : NoValue, "Brightness"));
            if (row?.LightSeconds != null)
            {
                var (num, unit) = LightTime.Long(row.LightSeconds.Value);
                tiles.Add(Tile("distance", num, unit));
            }
            else tiles.Add(Tile("distance", NoValue, DistanceText));
            tiles.Add(Tile("reported", row != null && row.Reported ? ReportedYes : NoValue, "Reported"));
            return tiles;
        }

        private static VisualElement Tile(string key, string value, string label)
        {
            var tile = new VisualElement { name = "tile-" + key };
            tile.AddToClassList("logbook-tile");
            tile.Add(Text(value, "logbook-tile-value"));
            tile.Add(Text(label, "logbook-tile-label"));
            return tile;
        }

        // Moved, Chart, Names (when any), then the selected look: when and with what, its clues, brightness and Edit.
        private VisualElement Details(LogEntry e, Observation look, GameRoot root)
        {
            var c = root.Content;
            var details = new VisualElement { name = "details" };
            details.AddToClassList("logbook-details");
            details.Add(Text("Moved: " + UiText.Moved(e), "line"));
            details.Add(Text("Chart: " + UiText.Chart(e), "line"));
            if (e.LearnedNames.Count > 0) details.Add(Text("Names: " + string.Join(", ", e.LearnedNames), "line"));
            if (look == null) return details;
            var l = UiText.TimeLocation(look.LocationId, c, root.CurrentLocation);
            var box = new VisualElement();
            box.AddToClassList("obs");
            box.Add(Text((l != null ? UiText.LocalStamp(l.JdUtToLocal(look.JdUt)) + "   " : "") + UiText.Gear(look, c), "line"));
            box.Add(Text(UiText.ClueLine(look), "line"));
            string brightness = UiText.Brightness(look);
            if (brightness != null) box.Add(Text(brightness, "line"));
            var edit = new Button(() => EditClues(look)) { text = "Edit" };
            edit.AddToClassList("btn");
            edit.style.alignSelf = Align.FlexStart;
            box.Add(edit);
            details.Add(box);
            return details;
        }

        private static Label Title(string text)
        {
            var t = Text(text, "line-big");
            t.name = "title";
            t.AddToClassList("logbook-title");
            return t;
        }

        private static Label Tag(string text, string cls)
        {
            var t = Text(text, "logbook-tag");
            t.AddToClassList(cls);
            return t;
        }

        // A sighting on show: its picture (or its icon, large), title, when and where, and a satellite's height.
        // Nothing to chart, report or delete.
        private void BuildSighting(EventSighting ev, LogRow row, GameRoot root)
        {
            _detail.Clear();
            if (ev == null) return;
            var c = root.Content;
            bool sat = row != null ? row.Group == LogGroup.Satellites : ev.Id != null && ev.Id.StartsWith("satellite:", StringComparison.Ordinal);
            _detail.Add(Hero(root, ev.SnapshotFile, null, null, LogbookRows.SightingIcon(sat)));
            _detail.Add(Title(ev.Title ?? ""));
            var loc = UiText.TimeLocation(ev.LocationId, c, root.CurrentLocation);
            if (loc != null)
            {
                string place = c?.LocationOrHome(ev.LocationId)?.Name;
                var sub = Text(UiText.DateStamp(loc.JdUtToLocal(ev.JdUt)) + (place != null ? " · " + place : ""), "logbook-line");
                sub.name = "line";
                _detail.Add(sub);
            }
            if (ev.HeightKm != null) _detail.Add(Text(LogbookRows.HeightText(ev.HeightKm.Value) + " km up", "line"));
        }

        // "Delete this entry? It can't be undone." with Delete and Cancel, under the entry's buttons.
        private VisualElement DeleteConfirm()
        {
            var box = new VisualElement { name = "delete-confirm" };
            box.AddToClassList("logbook-confirm");
            var ask = Text(DeleteAskText, "line");
            ask.AddToClassList("logbook-confirm-text");
            box.Add(ask);
            var row = new VisualElement();
            row.AddToClassList("obs-actions");
            var yes = new Button(() => ConfirmDelete()) { text = DeleteYesText, name = "delete-yes" };
            yes.AddToClassList("btn");
            row.Add(yes);
            var no = new Button(CancelDelete) { text = DeleteNoText, name = "delete-no" };
            no.AddToClassList("btn");
            no.AddToClassList("btn--primary");
            row.Add(no);
            box.Add(row);
            return box;
        }

        /// <summary>Edits the clues of an observation in the JudgePanel; Done writes the Judged* fields and saves.</summary>
        public void EditClues(Observation o)
        {
            if (judge == null) judge = FindFirstObjectByType<JudgePanel>();
            if (judge == null) return;
            judge.Open(o, _ =>
            {
                Root?.Save();
                Rebuild();
            });
        }

        private static Label Text(string text, string cls)
        {
            var l = new Label(text);
            l.AddToClassList(cls);
            return l;
        }
    }
}
