using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using StarDiscovery.Core;
using StarDiscovery.Game;
using StarDiscovery.Game.Sky;
using StarDiscovery.Game.Telescope;
using StarDiscovery.Game.UI;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace StarDiscovery.Tests
{
    /// <summary>
    /// Logbook search, filters and own snapshots, Task 4: the list pane. Search, sort, place and group pick the rows;
    /// rows show "#N — Name" only for names the player knows, a short sub line and the distance as light-time.
    /// Temp saves only.
    /// </summary>
    public class LogbookFilterTests
    {
        /// <summary>15 Dec 2026, 21:00 on the Istanbul street.</summary>
        private static readonly DateTime Evening = new DateTime(2026, 12, 15, 21, 0, 0);
        private const string Mars = "planet:mars";
        private const string SatId = "satellite:test";
        private const string SatName = "Halden Station";
        private const string EclipseId = "eclipse:lunar:2026-12-13";
        private const string EclipseName = "Total lunar eclipse";

        private readonly List<GameObject> _gos = new List<GameObject>();
        private readonly List<UnityEngine.Object> _assets = new List<UnityEngine.Object>();
        private string _save;
        private PanelSettings _panel;
        private GameRoot _root;
        private JudgePanel _judge;
        private LogbookScreen _book;
        private ReportScreen _report;
        private CongratsCard _congrats;
        private UIDocument _bookDoc;

        [SetUp]
        public void SetUp()
        {
            UiScreens.Reset();
            GuideHooks.Reset();
            _save = Path.Combine(Path.GetTempPath(), "sd_filter_" + Guid.NewGuid().ToString("N") + ".json");
        }

        [TearDown]
        public void TearDown()
        {
            if (_judge != null && _judge.IsOpen) _judge.Done();
            UiScreens.Reset();
            GuideHooks.Reset();
            GameRoot.ResetEntryDeleted();
            foreach (var g in _gos) if (g != null) UnityEngine.Object.DestroyImmediate(g);
            _gos.Clear();
            foreach (var a in _assets) if (a != null) UnityEngine.Object.DestroyImmediate(a);
            _assets.Clear();
            _panel = null;
            foreach (var f in Directory.GetFiles(Path.GetDirectoryName(_save), Path.GetFileName(_save) + "*")) File.Delete(f);
        }

        private GameObject Make(string name) { var g = new GameObject(name); _gos.Add(g); return g; }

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

        /// <summary>A new save in the given mode on the Istanbul street at Evening, with the logbook and report screens.</summary>
        private void Boot(GameMode mode = GameMode.Normal)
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
            p.JdUt = _root.CurrentLocation.LocalToJdUt(Evening);
            _root.RebuildSnapshot();
            _judge = Make("Judge").AddComponent<JudgePanel>();

            _bookDoc = Doc("Logbook");
            _book = Make("Logbook").AddComponent<LogbookScreen>();
            _book.Configure(_bookDoc, _judge);
            _congrats = Make("Card").AddComponent<CongratsCard>();
            _report = Make("Report").AddComponent<ReportScreen>();
            _report.Configure(Doc("Report"), _congrats);
            // edit mode: OnEnable did not run
            UiScreens.Register(LogbookScreen.Id, _book);
            UiScreens.Register(ReportScreen.Id, _report);
            UiScreens.Register(CongratsCard.Id, _congrats);
        }

        private double Jd(double minutes) => _root.CurrentLocation.LocalToJdUt(Evening) + minutes / 1440.0;

        /// <summary>Logs body id naked-eye at Evening + minutes, as the telescope does.</summary>
        private LogEntry Log(string id, double minutes, string locationId = null)
        {
            _root.Progress.JdUt = Jd(minutes);
            _root.RebuildSnapshot();
            var body = _root.Snapshot.Bodies.First(b => b.Id == id);
            var o = ObservationFactory.Create(_root.Snapshot, body, new GearState());
            if (locationId != null) o.LocationId = locationId;
            var entry = _root.Progress.Logbook.Log(id, o);
            Assert.IsTrue(_root.Save());
            return entry;
        }

        /// <summary>
        /// The Moon, Sirius and Mars ten minutes apart (#1, #2, #3), a satellite an hour before and an eclipse two days
        /// before. moonFound: the Moon is already discovered (named "#1 — Moon"); else it reads "#1" until reported.
        /// </summary>
        private void LogAll(bool moonFound = true)
        {
            if (moonFound) _root.Progress.Discovered.Add("moon");
            Assert.AreEqual(1, Log("moon", 0).Number);
            Assert.AreEqual(2, Log(Guide.SiriusId, 10).Number);
            Assert.AreEqual(3, Log(Mars, 20).Number);
            var book = _root.Progress.Logbook;
            book.Events.Add(new EventSighting { Id = SatId, Title = SatName, JdUt = Jd(-60), LocationId = "istanbul_street", HeightKm = 419.6 });
            book.Events.Add(new EventSighting { Id = EclipseId, Title = EclipseName, JdUt = Jd(-2 * 1440), LocationId = "istanbul_street" });
            Assert.IsTrue(_root.Save());
        }

        private VisualElement Ui => _bookDoc.rootVisualElement;
        private VisualElement Detail => Ui.Q<ScrollView>("detail");
        private List<Button> RowButtons => Ui.Q<ScrollView>("list").Query<Button>(className: "logbook-entry").ToList();

        private static string Text(VisualElement row, string cls) => row.Q<Label>(className: cls)?.text;

        private Button Row(string title) => RowButtons.First(b => Text(b, "logbook-row-title") == title);

        private string[] Shown() => _book.RowTitles().ToArray();

        private string ListMessage() => Ui.Q<ScrollView>("list").Q<Label>(className: "line")?.text;

        // ---- the pane's controls ----

        [Test]
        public void ControlsAreThere()
        {
            Boot();
            Assert.IsTrue(UiScreens.Open("logbook"));
            var search = Ui.Q<TextField>("search");
            Assert.IsNotNull(search);
            Assert.AreEqual("Search names or #number…", search.textEdition.placeholder);
            var sort = Ui.Q<DropdownField>("sort");
            CollectionAssert.AreEqual(new[] { "Newest", "Oldest", "Name", "Nearest", "Farthest", "Brightest" }, sort.choices);
            Assert.AreEqual("Newest", sort.value);
            var place = Ui.Q<DropdownField>("place");
            CollectionAssert.AreEqual(new[] { "All places" }, place.choices);
            Assert.AreEqual("All places", place.value);
            var groups = Ui.Q<VisualElement>("groups").Query<Button>().ToList();
            CollectionAssert.AreEqual(new[] { "group-all", "group-moonsun", "group-planets", "group-stars", "group-satellites", "group-events", "group-notid" },
                groups.Select(b => b.name).ToArray());
            CollectionAssert.AreEqual(new[] { "All", "Moon & Sun", "Planets", "Stars", "Satellites", "Events", "Not identified" },
                groups.Select(b => b.text).ToArray());
            Assert.IsTrue(groups[0].ClassListContains("logbook-group--on"), "All is on");
            Assert.AreEqual("Nothing logged yet.", ListMessage());
            CollectionAssert.IsEmpty(Shown());
        }

        // ---- groups and titles ----

        [Test]
        public void GroupsAndTitles()
        {
            Boot();
            LogAll(moonFound: false);
            Assert.IsTrue(UiScreens.Open("logbook"));
            // the Moon's name is known from the start (KnownNames holds Sun and Moon), but not worked out yet: "#1"
            CollectionAssert.AreEqual(new[] { "#3", "#2", "#1", SatName, EclipseName }, Shown(), "Newest first");
            Assert.AreEqual("Not identified yet", Text(Row("#1"), "logbook-row-sub"));
            Assert.AreEqual("Not identified yet", Text(Row("#2"), "logbook-row-sub"));
            Assert.AreEqual("Not identified yet", Text(Row("#3"), "logbook-row-sub"));
            Assert.AreEqual("", Text(Row("#1"), "logbook-row-dist-num"), "no distance before it is named");
            Assert.AreEqual("", Text(Row("#2"), "logbook-row-dist-num"));
            Assert.AreEqual("", Text(Row("#2"), "logbook-row-dist-unit"));
            Assert.AreEqual(3, _book.Selected, "the first row shown is selected");
            _book.SetSearch("moon");
            CollectionAssert.IsEmpty(Shown(), "its name is not searchable yet");
            _book.SetSearch("");

            _book.SetGroup(LogGroup.NotIdentified);
            CollectionAssert.AreEqual(new[] { "#3", "#2", "#1" }, Shown());
            Assert.IsTrue(Ui.Q<Button>("group-notid").ClassListContains("logbook-group--on"));
            Assert.IsFalse(Ui.Q<Button>("group-all").ClassListContains("logbook-group--on"));
            _book.SetGroup(LogGroup.Planets);
            CollectionAssert.IsEmpty(Shown());
            Assert.AreEqual("Nothing matches.", ListMessage());
            _book.SetGroup(LogGroup.MoonSun);
            CollectionAssert.IsEmpty(Shown(), "the Moon is not identified yet");
            _book.SetGroup(LogGroup.Stars);
            CollectionAssert.IsEmpty(Shown(), "Sirius is not a proven star yet");

            // the Moon reported (NewWord, its discovery): "#1 — Moon" under Moon & Sun
            var o = _root.Progress.Logbook.Find(1).Observations[0];
            o.JudgedColor = ColorClue.White;
            o.JudgedTwinkle = TwinkleClue.No;
            o.JudgedShape = ShapeSeen.Ball;
            Assert.IsTrue(UiScreens.Open("report:1"));
            Assert.AreEqual(Verdict.NewWord, _report.Submit().Verdict);
            _congrats.Close();
            _book.SetGroup(LogGroup.MoonSun);
            CollectionAssert.AreEqual(new[] { "#1 — Moon" }, Shown());
            Assert.AreEqual("Moon", Text(Row("#1 — Moon"), "logbook-row-sub"));
            Assert.AreEqual("light-sec", Text(Row("#1 — Moon"), "logbook-row-dist-unit"));

            // a proven kind without a name: "#2", "Star", under Stars; the open logbook notices on its own
            _root.Progress.Logbook.Find(2).ProvenKind = "Star";
            _book.SetGroup(LogGroup.Stars);
            CollectionAssert.AreEqual(new[] { "#2" }, Shown());
            Assert.AreEqual("Star", Text(Row("#2"), "logbook-row-sub"));
            _book.SetGroup(null);

            // a name learned while open: Tick rebuilds (KnownNames changed)
            EasyMode.Name(_root.Progress, _root.Content, Mars);
            _book.Tick();
            Assert.AreEqual("#3 — Mars", Shown()[0]);
            Assert.AreEqual("Planet", Text(Row("#3 — Mars"), "logbook-row-sub"));
            Assert.AreEqual("light-min", Text(Row("#3 — Mars"), "logbook-row-dist-unit"));
            // a second look: "· 2 looks"
            Log(Mars, 30);
            _book.Tick();
            Assert.AreEqual("Planet · 2 looks", Text(Row("#3 — Mars"), "logbook-row-sub"));
        }

        // ---- search ----

        [Test]
        public void SearchFindsKnownNamesAndNumbers()
        {
            Boot();
            LogAll();
            Assert.IsTrue(UiScreens.Open("logbook"));
            _book.SetSearch("moo");
            CollectionAssert.AreEqual(new[] { "#1 — Moon" }, Shown());
            Assert.AreEqual("moo", Ui.Q<TextField>("search").value);
            _book.SetSearch("#2");
            CollectionAssert.AreEqual(new[] { "#2" }, Shown());
            _book.SetSearch("2");
            CollectionAssert.AreEqual(new[] { "#2" }, Shown());
            _book.SetSearch("sirius");
            CollectionAssert.IsEmpty(Shown(), "a name not learned finds nothing");
            Assert.AreEqual("Nothing matches.", ListMessage());
            _book.SetSearch("halden");
            CollectionAssert.AreEqual(new[] { SatName }, Shown());
            _book.SetSearch("lunar");
            CollectionAssert.AreEqual(new[] { EclipseName }, Shown());

            // typing in the box searches
            Ui.Q<TextField>("search").value = "MOON";
            Assert.AreEqual("MOON", _book.Query.Search);
            CollectionAssert.AreEqual(new[] { "#1 — Moon" }, Shown());
            _book.SetSearch("");
            Assert.AreEqual(5, Shown().Length);
        }

        // ---- sort and distances ----

        [Test]
        public void SortsAndDistances()
        {
            Boot(GameMode.Easy);
            LogAll();
            foreach (var id in new[] { "moon", Guide.SiriusId, Mars }) EasyMode.Name(_root.Progress, _root.Content, id);
            Assert.IsTrue(UiScreens.Open("logbook"));
            Assert.IsNotNull(_root.Facts, "star facts are loaded");

            _book.SetSort(LogSort.Nearest);
            Assert.AreEqual("Nearest", Ui.Q<DropdownField>("sort").value);
            CollectionAssert.AreEqual(new[] { SatName, "#1 — Moon", "#3 — Mars", "#2 — Sirius", EclipseName }, Shown(),
                "nearest first; the eclipse has no distance and goes last");
            var moon = Row("#1 — Moon");
            Assert.AreEqual("1.3", Text(moon, "logbook-row-dist-num"));
            Assert.AreEqual("light-sec", Text(moon, "logbook-row-dist-unit"));
            Assert.AreEqual("light-min", Text(Row("#3 — Mars"), "logbook-row-dist-unit"));
            var sirius = Row("#2 — Sirius");
            Assert.AreEqual("8.6", Text(sirius, "logbook-row-dist-num"));
            Assert.AreEqual("light-yr", Text(sirius, "logbook-row-dist-unit"));
            Assert.AreEqual("Star", Text(sirius, "logbook-row-sub"));
            var sat = Row(SatName);
            Assert.AreEqual("420", Text(sat, "logbook-row-dist-num"));
            Assert.AreEqual("km up", Text(sat, "logbook-row-dist-unit"));
            Assert.AreEqual("", Text(Row(EclipseName), "logbook-row-dist-num"));

            _book.SetSort(LogSort.Farthest);
            CollectionAssert.AreEqual(new[] { "#2 — Sirius", "#3 — Mars", "#1 — Moon", SatName, EclipseName }, Shown());
            _book.SetSort(LogSort.Newest);
            CollectionAssert.AreEqual(new[] { "#3 — Mars", "#2 — Sirius", "#1 — Moon", SatName, EclipseName }, Shown());
            _book.SetSort(LogSort.Oldest);
            CollectionAssert.AreEqual(new[] { EclipseName, SatName, "#1 — Moon", "#2 — Sirius", "#3 — Mars" }, Shown());
            _book.SetSort(LogSort.Name);
            CollectionAssert.AreEqual(new[] { "#3 — Mars", "#1 — Moon", "#2 — Sirius" },
                Shown().Where(t => t.StartsWith("#", StringComparison.Ordinal)).ToArray());

            // the dropdown sorts too
            Ui.Q<DropdownField>("sort").value = "Nearest";
            Assert.AreEqual(LogSort.Nearest, _book.Query.Sort);
        }

        // ---- places ----

        [Test]
        public void PlaceFilter()
        {
            Boot();
            LogAll();
            Log("planet:jupiter", 40, "alqueva");
            Assert.IsTrue(UiScreens.Open("logbook"));
            var place = Ui.Q<DropdownField>("place");
            CollectionAssert.AreEqual(new[] { "All places", "Istanbul street", "Alqueva office" }, place.choices);

            place.value = "Alqueva office";
            Assert.AreEqual("alqueva", _book.Query.LocationId);
            CollectionAssert.AreEqual(new[] { "#4" }, Shown());
            _book.SetPlace("istanbul_street");
            Assert.AreEqual("Istanbul street", place.value);
            CollectionAssert.AreEqual(new[] { "#3", "#2", "#1 — Moon", SatName, EclipseName }, Shown());
            _book.SetPlace(null);
            Assert.AreEqual("All places", place.value);
            Assert.AreEqual(6, Shown().Length);
        }

        // ---- selection ----

        [Test]
        public void FilterKeepsSelection()
        {
            Boot();
            LogAll();
            Assert.IsTrue(UiScreens.Open("logbook"));
            _book.Select(2);
            Assert.IsTrue(Row("#2").ClassListContains("logbook-entry--on"));
            Assert.IsFalse(Row("#3").ClassListContains("logbook-entry--on"));
            _book.SetGroup(LogGroup.Planets);
            CollectionAssert.IsEmpty(Shown());
            Assert.AreEqual(2, _book.Selected, "filtered out, still selected");
            Assert.IsTrue(Detail.Query<Label>().ToList().Any(l => l.text.Contains("#2")), "its detail still shows");
            Assert.IsNotNull(Detail.Q<Button>("delete"));
            _book.SetSearch("moon");
            _book.SetGroup(null);
            CollectionAssert.AreEqual(new[] { "#1 — Moon" }, Shown());
            Assert.AreEqual(2, _book.Selected, "no jump");

            // the filters stay while the game runs: closing and opening keeps them
            _book.Close();
            Assert.IsTrue(UiScreens.Open("logbook"));
            Assert.AreEqual("moon", _book.Query.Search);
            Assert.AreEqual("moon", Ui.Q<TextField>("search").value);
            CollectionAssert.AreEqual(new[] { "#1 — Moon" }, Shown());
            Assert.AreEqual(2, _book.Selected);

            // travelling: the next scene brings its own logbook screen; the filters come along
            _book.SetSort(LogSort.Oldest);
            _book.Close();
            var doc = Doc("Logbook");
            var next = Make("Logbook2").AddComponent<LogbookScreen>();
            next.Configure(doc, _judge);
            UiScreens.Register(LogbookScreen.Id, next);
            Assert.IsTrue(UiScreens.Open("logbook"));
            Assert.IsTrue(next.IsOpen);
            Assert.AreEqual("moon", next.Query.Search);
            Assert.AreEqual(LogSort.Oldest, next.Query.Sort);
            Assert.AreEqual("moon", doc.rootVisualElement.Q<TextField>("search").value);
            Assert.AreEqual("Oldest", doc.rootVisualElement.Q<DropdownField>("sort").value);
            CollectionAssert.AreEqual(new[] { "#1 — Moon" }, next.RowTitles());
        }

        [Test]
        public void SightingRowsSelect()
        {
            Boot();
            LogAll();
            Assert.IsTrue(UiScreens.Open("logbook"));
            var sat = Row(SatName);
            Assert.AreEqual("Satellite · 20:00", Text(sat, "logbook-row-sub"), "local time at the sighting place");
            Assert.IsNotNull(sat.Q<VisualElement>(className: "logbook-icon--satellite"));
            using (var e = NavigationSubmitEvent.GetPooled())
            {
                e.target = sat;
                sat.SendEvent(e);
            }
            Assert.AreEqual(SatId, _book.SelectedEvent, "clicking the row selects the sighting");
            Assert.AreEqual(0, _book.Selected);
            Assert.IsTrue(Row(SatName).ClassListContains("logbook-entry--on"));
            Assert.IsTrue(Detail.Query<Label>().ToList().Any(l => l.text.Contains(SatName)), "the detail shows it");
            Assert.IsNull(Detail.Q<Button>("delete"), "sightings get no Delete");

            _book.SetGroup(LogGroup.Events);
            CollectionAssert.AreEqual(new[] { EclipseName }, Shown());
            var ecl = Row(EclipseName);
            Assert.AreEqual("Event · 13 Dec", Text(ecl, "logbook-row-sub"));
            Assert.AreEqual("", Text(ecl, "logbook-row-dist-num"));
            Assert.IsNotNull(ecl.Q<VisualElement>(className: "logbook-icon--event"));
            _book.SetGroup(LogGroup.Satellites);
            CollectionAssert.AreEqual(new[] { SatName }, Shown());

            _book.Select(1);
            Assert.IsNull(_book.SelectedEvent, "an entry clears the sighting");
            _book.SelectEvent(EclipseId);
            Assert.AreEqual(0, _book.Selected, "a sighting clears the entry");
            Assert.AreEqual(EclipseId, _book.SelectedEvent);

            // an entry icon is a dot in the measured colour of the newest look
            _book.SetGroup(null);
            var dot = Row("#1 — Moon").Q<VisualElement>(className: "logbook-icon");
            Assert.IsNotNull(dot);
            var bv = _root.Progress.Logbook.Find(1).Observations[0].ColorBV;
            Assert.AreEqual(SkyMath.BvToColor(bv), dot.style.backgroundColor.value);
        }

        [Test]
        public void TypingKeepsTheLogbookOpen()
        {
            Boot();
            LogAll();
            Assert.IsTrue(UiScreens.Open("logbook"));
            Ui.Q<TextField>("search").Focus();
            Assert.IsTrue(_book.Typing, "the search box has the keys");
            Assert.IsFalse(UiScreens.HandleKeys(false, true), "B is a letter while typing");
            Assert.IsTrue(_book.IsOpen);
            _book.Close();
            Assert.IsFalse(_book.Typing, "closing gives the keys back");
            Assert.IsTrue(UiScreens.HandleKeys(false, true));
            Assert.IsTrue(_book.IsOpen);

            // Esc while typing: the text field sees the key too (its own Escape handling), then the hub closes the logbook
            var search = Ui.Q<TextField>("search");
            search.Focus();
            search.value = "moo"; // typed
            Assert.AreEqual("moo", _book.Query.Search);
            var focused = Ui.panel.focusController.focusedElement as VisualElement;
            Assert.IsNotNull(focused);
            using (var e = KeyDownEvent.GetPooled('\0', KeyCode.Escape, EventModifiers.None))
            {
                e.target = focused;
                focused.SendEvent(e);
            }
            using (var e = NavigationCancelEvent.GetPooled())
            {
                e.target = focused;
                focused.SendEvent(e);
            }
            Assert.IsTrue(UiScreens.HandleKeys(true, false), "Esc closes the logbook");
            Assert.IsFalse(_book.IsOpen);
            Assert.IsFalse(_book.Typing, "the hidden field lets the keys go");
            Assert.IsTrue(UiScreens.HandleKeys(false, true), "B opens it again");
            Assert.IsTrue(_book.IsOpen);
            Assert.AreEqual("moo", search.value, "the search is kept");
            Assert.AreEqual("moo", _book.Query.Search);
            CollectionAssert.AreEqual(new[] { "#1 — Moon" }, Shown());
            Assert.IsTrue(UiScreens.HandleKeys(false, true), "B closes it again: the focus is not stuck in the field");
            Assert.IsFalse(_book.IsOpen);
        }

        // ---- a big logbook ----

        /// <summary>300 entries of 3 looks and 100 sightings: picking, filtering and searching stay quick.</summary>
        [Test]
        public void BigLogbookStaysQuick()
        {
            Boot();
            var p = _root.Progress;
            var book = p.Logbook;
            double jd = Jd(0);
            for (int i = 1; i <= 300; i++)
            {
                string id = "hr:" + (i * 11);
                for (int k = 0; k < 3; k++)
                    book.Log(id, new Observation
                    {
                        JdUt = jd + i * 0.01 + k * 0.001, LocationId = i % 3 == 0 ? "alqueva" : "istanbul_street",
                        BodyType = BodyType.Star, ColorBV = (i % 20) * 0.1, Magnitude = 1.0 + (i % 50) * 0.1,
                    });
                if (i % 2 == 0) book.Entries[book.Entries.Count - 1].ProvenKind = "Star";
            }
            for (int i = 0; i < 100; i++)
                book.Events.Add(new EventSighting
                {
                    Id = (i % 2 == 0 ? "satellite:big" : "eclipse:lunar:big") + i, Title = (i % 2 == 0 ? "Sat " : "Eclipse ") + i,
                    JdUt = jd - i * 0.01, LocationId = "istanbul_street", HeightKm = i % 2 == 0 ? 400 + i : (double?)null,
                });
            Assert.IsTrue(UiScreens.Open("logbook"));
            Assert.AreEqual(400, Shown().Length);

            double Ms(Action a)
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                a();
                return sw.Elapsed.TotalMilliseconds;
            }
            const double Budget = 100.0;
            var times = new Dictionary<string, double>
            {
                ["SetGroup(Stars)"] = Ms(() => _book.SetGroup(LogGroup.Stars)),
                ["SetGroup(null)"] = Ms(() => _book.SetGroup(null)),
                ["Select(150)"] = Ms(() => _book.Select(150)),
                ["SelectEvent"] = Ms(() => _book.SelectEvent("satellite:big10")),
                ["Select(151)"] = Ms(() => _book.Select(151)),
                ["SetSearch(1)"] = Ms(() => _book.SetSearch("1")),
                ["SetSearch()"] = Ms(() => _book.SetSearch("")),
                ["SetSort(Brightest)"] = Ms(() => _book.SetSort(LogSort.Brightest)),
                ["SetPlace(alqueva)"] = Ms(() => _book.SetPlace("alqueva")),
            };
            Debug.Log("BigLogbookStaysQuick ms: " + string.Join(", ", times.Select(t => t.Key + " " + t.Value.ToString("0.0"))));
            foreach (var t in times) Assert.Less(t.Value, Budget, t.Key + " took " + t.Value.ToString("0.0") + " ms");
            Assert.AreEqual(100, Shown().Length, "the place filter: every third entry");
            Assert.AreEqual(151, _book.Selected);
            Assert.IsTrue(Detail.Query<Label>().ToList().Any(l => l.text.Contains("#151")));

            // a pick only moves the highlight (the rows stay); a filter only redoes the rows (the detail stays)
            var row = Row("#150");
            var other = Row("#153");
            _book.Select(153);
            Assert.AreSame(row, Row("#150"), "a pick keeps the rows");
            Assert.AreSame(other, Row("#153"));
            Assert.IsTrue(other.ClassListContains("logbook-entry--on"));
            Assert.IsFalse(row.ClassListContains("logbook-entry--on"));
            Assert.IsTrue(Detail.Query<Label>().ToList().Any(l => l.text.Contains("#153")));
            var title = Detail.Q<Label>(className: "line-big");
            _book.SetSearch("15");
            _book.SetGroup(LogGroup.Stars);
            _book.SetSort(LogSort.Oldest);
            _book.SetPlace(null);
            Assert.AreSame(title, Detail.Q<Label>(className: "line-big"), "a filter keeps the detail");
            _book.AskDelete(153);
            Assert.IsNotNull(Detail.Q<Button>("delete-yes"), "the confirm still shows");
            _book.CancelDelete();
            Assert.IsNull(Detail.Q<Button>("delete-yes"));
        }
    }
}
