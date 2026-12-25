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
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace StarDiscovery.Tests
{
    /// <summary>
    /// Logbook search, filters and own snapshots, Task 5: the detail pane. The player's own picture of the selected look
    /// (the sketch when there is none or it is broken), "Your looks", title and tags, the short line, the notes tiles,
    /// the details, the buttons, and the sighting detail. Only the shown entry's pictures are loaded. Temp saves in a
    /// fresh temp folder only (the pictures go beside the save).
    /// </summary>
    public class LogbookDetailTests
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
        private string _dir, _save;
        private PanelSettings _panel;
        private GameRoot _root;
        private JudgePanel _judge;
        private LogbookScreen _book;
        private UIDocument _bookDoc;

        [SetUp]
        public void SetUp()
        {
            UiScreens.Reset();
            GuideHooks.Reset();
            Snapshots.ClearCache();
            _dir = Path.Combine(Path.GetTempPath(), "sd_detail_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
            _save = Path.Combine(_dir, "save.json");
        }

        [TearDown]
        public void TearDown()
        {
            if (_judge != null && _judge.IsOpen) _judge.Done();
            UiScreens.Reset();
            GuideHooks.Reset();
            GameRoot.ResetEntryDeleted();
            Snapshots.ClearCache();
            foreach (var g in _gos) if (g != null) UnityEngine.Object.DestroyImmediate(g);
            _gos.Clear();
            foreach (var a in _assets) if (a != null) UnityEngine.Object.DestroyImmediate(a);
            _assets.Clear();
            _panel = null;
            if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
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

        /// <summary>A new save in the given mode on the Istanbul street at Evening, with the logbook screen.</summary>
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
            UiScreens.Register(LogbookScreen.Id, _book); // edit mode: OnEnable did not run
        }

        private double Jd(double minutes) => _root.CurrentLocation.LocalToJdUt(Evening) + minutes / 1440.0;

        private GearState Eyepiece80() =>
            new GearState { Telescope = _root.Content.Telescope("scope_80"), Eyepiece = _root.Content.Eyepiece("ep_25") };

        /// <summary>Logs body id at Evening + minutes with the gear (naked eye by default), as the telescope does; picture = its file.</summary>
        private Observation Log(string id, double minutes, GearState gear = null, string picture = null)
        {
            _root.Progress.JdUt = Jd(minutes);
            _root.RebuildSnapshot();
            var body = _root.Snapshot.Bodies.First(b => b.Id == id);
            var o = ObservationFactory.Create(_root.Snapshot, body, gear ?? new GearState());
            o.SnapshotFile = picture;
            _root.Progress.Logbook.Log(id, o);
            Assert.IsTrue(_root.Save());
            return o;
        }

        private string Folder => Path.Combine(_dir, Snapshots.FolderName);

        /// <summary>A small JPG in the temp save's snapshots folder; its file name.</summary>
        private string Picture(Color colour)
        {
            Directory.CreateDirectory(Folder);
            var t = new Texture2D(16, 9, TextureFormat.RGB24, false);
            try
            {
                var px = new Color[16 * 9];
                for (int i = 0; i < px.Length; i++) px[i] = colour;
                t.SetPixels(px);
                t.Apply();
                string name = Guid.NewGuid().ToString("N") + ".jpg";
                File.WriteAllBytes(Path.Combine(Folder, name), t.EncodeToJPG(75));
                return name;
            }
            finally { UnityEngine.Object.DestroyImmediate(t); }
        }

        /// <summary>The Moon naked eye then through the 25 mm eyepiece (#1, two pictures) and Mars naked eye (#2, a picture).</summary>
        private (Observation eye, Observation scope) MoonTwiceMarsOnce()
        {
            var eye = Log("moon", 0, null, Picture(Color.red));
            var scope = Log("moon", 10, Eyepiece80(), Picture(Color.green));
            Log(Mars, 20, null, Picture(Color.blue));
            return (eye, scope);
        }

        private VisualElement Ui => _bookDoc.rootVisualElement;
        private VisualElement Detail => Ui.Q<ScrollView>("detail");
        private Image Hero => Detail.Q<Image>("hero");
        private string Caption => Detail.Q<Label>("hero-caption")?.text;
        private List<VisualElement> Looks => Detail.Q<VisualElement>("looks").Children().ToList();
        private string TileValue(string key) => Detail.Q<VisualElement>("tile-" + key).Q<Label>(className: "logbook-tile-value").text;
        private string TileLabel(string key) => Detail.Q<VisualElement>("tile-" + key).Q<Label>(className: "logbook-tile-label").text;
        private List<string> Tags => Detail.Q<VisualElement>("tags").Query<Label>().ToList().Select(l => l.text).ToList();
        private List<string> Labels(VisualElement e) => e.Query<Label>().ToList().Select(l => l.text).ToList();

        private static void Click(Button b)
        {
            using (var e = NavigationSubmitEvent.GetPooled())
            {
                e.target = b;
                b.SendEvent(e);
            }
        }

        // ---- the picture ----

        [Test]
        public void HeroShowsTheNewestLook()
        {
            Boot();
            var (eye, scope) = MoonTwiceMarsOnce();
            Assert.IsTrue(UiScreens.Open("logbook:1"));
            Assert.AreEqual(1, _book.SelectedLook, "the newest look");
            Assert.IsNotNull(Hero, "the picture shows");
            Assert.IsNotNull(Hero.image, "it holds a texture");
            Assert.AreSame(Snapshots.Load(_root, scope.SnapshotFile), Hero.image, "the eyepiece look's picture");
            Assert.IsNull(Detail.Q<VisualElement>("hero-sketch"), "no sketch when there is a picture");
            StringAssert.StartsWith("Your view · ", Caption);
            Assert.AreEqual("Your view · " + UiText.Gear(scope, _root.Content) + " · 15 Dec, 21:10 · Istanbul street", Caption);
            StringAssert.Contains("25 mm eyepiece", Caption);

            var looks = Looks;
            Assert.AreEqual(2, looks.Count);
            Assert.IsFalse(looks[0].ClassListContains("look--on"));
            Assert.IsTrue(looks[1].ClassListContains("look--on"), "the newest is on");
            Assert.AreEqual("Eye · 15 Dec", looks[0].Q<Label>().text);
            Assert.AreEqual("80 mm · 15 Dec", looks[1].Q<Label>().text);
            Assert.AreSame(Snapshots.Load(_root, eye.SnapshotFile), looks[0].Q<Image>().image, "each look its own picture");

            _book.SelectLook(0);
            Assert.AreEqual(0, _book.SelectedLook);
            Assert.AreEqual("Your view · Eye · 15 Dec, 21:00 · Istanbul street", Caption);
            Assert.AreSame(Snapshots.Load(_root, eye.SnapshotFile), Hero.image);
            Assert.IsTrue(Looks[0].ClassListContains("look--on"));
            Assert.IsFalse(Looks[1].ClassListContains("look--on"));

            // another entry, then back: the newest again
            _book.Select(2);
            Assert.AreEqual(0, _book.SelectedLook);
            Assert.AreEqual(1, Looks.Count);
            _book.Select(1);
            Assert.AreEqual(1, _book.SelectedLook, "reset on Select");
            _book.SelectLook(5);
            Assert.AreEqual(1, _book.SelectedLook, "a look not there changes nothing");
        }

        [Test]
        public void OldLooksShowTheSketch()
        {
            Boot();
            Log("moon", 0); // no picture, as in an old save
            var scope = Log("moon", 10, Eyepiece80());
            Assert.IsTrue(UiScreens.Open("logbook:1"));
            var sketch = Detail.Q<VisualElement>("hero-sketch");
            Assert.IsNotNull(sketch, "the sketch stands in for the picture");
            Assert.IsInstanceOf<PaintedElement>(sketch);
            Assert.IsTrue(Hero == null || Hero.image == null, "no picture");
            Assert.AreEqual(UiText.Gear(scope, _root.Content) + " · 15 Dec, 21:10 · Istanbul street", Caption,
                "no \"Your view\" over a sketch");
            foreach (var look in Looks)
            {
                Assert.IsNull(look.Q<Image>(), "no picture thumbnails");
                Assert.IsNotNull(look.Q<VisualElement>(className: "logbook-look-sketch"), "the sketch in its place");
            }
            _book.SelectLook(0);
            Assert.IsNotNull(Detail.Q<VisualElement>("hero-sketch"));
            Assert.AreEqual("Eye · 15 Dec, 21:00 · Istanbul street", Caption);
        }

        [Test]
        public void BrokenPictureFallsBack()
        {
            Boot();
            string gone = Picture(Color.red);
            Log("moon", 0, null, gone);
            File.Delete(Path.Combine(Folder, gone)); // deleted by hand
            string empty = Guid.NewGuid().ToString("N") + ".jpg";
            File.WriteAllBytes(Path.Combine(Folder, empty), new byte[0]); // zero bytes
            Log("moon", 10, Eyepiece80(), empty);

            Assert.DoesNotThrow(() => UiScreens.Open("logbook:1"));
            Assert.IsTrue(_book.IsOpen);
            Assert.IsNotNull(Detail.Q<VisualElement>("hero-sketch"), "the empty file: the sketch");
            Assert.IsTrue(Hero == null || Hero.image == null);
            StringAssert.DoesNotStartWith("Your view", Caption, "no picture: not \"Your view\"");
            Assert.DoesNotThrow(() => _book.SelectLook(0));
            Assert.IsNotNull(Detail.Q<VisualElement>("hero-sketch"), "the missing file: the sketch");
            Assert.IsTrue(Hero == null || Hero.image == null);
            foreach (var look in Looks) Assert.IsNotNull(look.Q<VisualElement>(className: "logbook-look-sketch"));
            LogAssert.NoUnexpectedReceived();
        }

        // ---- title, tags, line and tiles ----

        [Test]
        public void NotesAndLine()
        {
            Boot();
            var o = Log(Mars, 20, null, Picture(Color.blue));
            Assert.IsTrue(UiScreens.Open("logbook:1"));
            Assert.AreEqual("#1", Detail.Q<Label>("title").text);
            CollectionAssert.DoesNotContain(Tags, "Planet", "not identified: no group word");
            CollectionAssert.Contains(Tags, "Istanbul street");
            Assert.AreEqual(UiText.ClueLine(o), Detail.Q<Label>("line").text, "the clue line before it is named");
            Assert.AreEqual("—", TileValue("distance"));
            Assert.AreEqual("Distance", TileLabel("distance"));
            Assert.AreEqual("1", TileValue("looks"));
            Assert.AreEqual("Looks", TileLabel("looks"));
            Assert.AreEqual("1", TileValue("nights"));
            Assert.AreEqual("Nights", TileLabel("nights"));
            Assert.AreEqual("Eye", TileValue("gear"));
            Assert.AreEqual("Best gear", TileLabel("gear"));
            Assert.IsTrue(o.Magnitude.HasValue);
            Assert.AreEqual(ResearchText.Mag(o.Magnitude.Value), TileValue("brightness"));
            if (o.Magnitude.Value < 0) StringAssert.StartsWith("−", TileValue("brightness"), "a real minus sign");
            Assert.AreEqual("Brightness", TileLabel("brightness"));
            Assert.AreEqual("—", TileValue("reported"));
            Assert.AreEqual("Reported", TileLabel("reported"));
            CollectionAssert.Contains(Labels(Detail), "Your looks");

            // named (Easy naming): the group word, the card line, the distance
            EasyMode.Name(_root.Progress, _root.Content, Mars);
            _book.Tick();
            Assert.AreEqual("#1 — Mars", Detail.Q<Label>("title").text);
            Assert.AreEqual("Planet", Tags[0]);
            CollectionAssert.Contains(Tags, "Istanbul street");
            Assert.AreEqual(_root.Content.Curated(Mars).CardLine, Detail.Q<Label>("line").text);
            Assert.AreEqual("Light-minutes", TileLabel("distance"));
            Assert.AreNotEqual("—", TileValue("distance"));
            Assert.AreEqual("—", TileValue("reported"), "not reported yet");

            // a report accepted: the kind is proven
            _root.Progress.Logbook.Find(1).ProvenKind = "Planet";
            _book.Tick();
            Assert.AreEqual("✓", TileValue("reported"));

            // a second look through the 80 mm on another night: two looks, two nights, best gear 80 mm
            var later = _root.CurrentLocation.LocalToJdUt(Evening.AddDays(1));
            _root.Progress.JdUt = later;
            _root.RebuildSnapshot();
            var body = _root.Snapshot.Bodies.First(b => b.Id == Mars);
            _root.Progress.Logbook.Log(Mars, ObservationFactory.Create(_root.Snapshot, body, Eyepiece80()));
            _book.Tick();
            Assert.AreEqual("2", TileValue("looks"));
            Assert.AreEqual("2", TileValue("nights"));
            Assert.AreEqual("80 mm", TileValue("gear"));
        }

        /// <summary>
        /// A kind proven without a name shows the proven word in the tag and row, never the body type's word: the Sun
        /// proven while its name is not known reads "Star", not "Sun". The Moon reads "#1" with its clues until reported,
        /// then its name and card line.
        /// </summary>
        [Test]
        public void ProvenUnnamedShowsTheProvenWord()
        {
            Boot();
            var p = _root.Progress;
            p.KnownNames.Remove("Sun"); // its name not known: proving the kind does not name it
            var sun = p.Logbook.Log("sun", new Observation { JdUt = Jd(0), LocationId = "istanbul_street", BodyType = BodyType.Sun });
            sun.ProvenKind = "Star";
            Assert.IsTrue(UiScreens.Open("logbook:1"));
            Assert.AreEqual("#1", Detail.Q<Label>("title").text);
            Assert.AreEqual("Star", Tags[0], "the proven word");
            CollectionAssert.DoesNotContain(Tags, "Sun");
            var row = Ui.Q<ScrollView>("list").Query<Button>(className: "logbook-entry").ToList().Single();
            Assert.AreEqual("#1", row.Q<Label>(className: "logbook-row-title").text);
            Assert.AreEqual("Star", row.Q<Label>(className: "logbook-row-sub").text);
            Assert.IsFalse(Labels(Detail).Any(l => l.Contains("Sun")), "\"Sun\" nowhere");
            _book.SetGroup(LogGroup.MoonSun);
            CollectionAssert.AreEqual(new[] { "#1" }, _book.RowTitles(), "grouped by body type");
            _book.SetGroup(null);

            // the Moon: no name and no card line until it is reported
            var o = Log("moon", 10);
            Assert.IsTrue(UiScreens.Open("logbook:2"));
            Assert.AreEqual("#2", Detail.Q<Label>("title").text);
            Assert.AreEqual(UiText.ClueLine(o), Detail.Q<Label>("line").text, "its clues, not its card line");
            CollectionAssert.DoesNotContain(Tags, "Moon");
            p.Discovered.Add("moon"); // its report is its discovery
            _book.Tick();
            Assert.AreEqual("#2 — Moon", Detail.Q<Label>("title").text);
            Assert.AreEqual("Moon", Tags[0]);
            Assert.AreEqual(_root.Content.Curated("moon").CardLine, Detail.Q<Label>("line").text);
        }

        [Test]
        public void DetailsStay()
        {
            Boot();
            var (eye, scope) = MoonTwiceMarsOnce();
            _root.Progress.Logbook.Find(1).LearnedNames.Add("Aldebaran");
            Assert.IsTrue(UiScreens.Open("logbook:1"));
            var details = Detail.Q<VisualElement>("details");
            Assert.IsNotNull(details);
            var lines = Labels(details);
            Assert.IsTrue(lines.Any(l => l.StartsWith("Moved: ", StringComparison.Ordinal)));
            Assert.IsTrue(lines.Any(l => l.StartsWith("Chart: ", StringComparison.Ordinal)));
            Assert.IsTrue(lines.Contains("Names: Aldebaran"));
            var loc = _root.CurrentLocation;
            Assert.IsTrue(lines.Any(l => l.Contains(UiText.LocalStamp(loc.JdUtToLocal(scope.JdUt))) && l.Contains(UiText.Gear(scope, _root.Content))),
                "the selected look's stamp and gear");
            Assert.IsTrue(lines.Contains(UiText.ClueLine(scope)));
            Assert.IsTrue(lines.Contains(UiText.Brightness(scope)));
            Assert.IsFalse(lines.Any(l => l.Contains(UiText.LocalStamp(loc.JdUtToLocal(eye.JdUt)))), "only the selected look");

            // Edit opens the judge on the selected look
            var edit = details.Query<Button>().ToList().Single(b => b.text == "Edit");
            Click(edit);
            Assert.IsTrue(_judge.IsOpen);
            Assert.AreSame(scope, _judge.Current);
            _judge.Done();
            _book.SelectLook(0);
            Click(Detail.Q<VisualElement>("details").Query<Button>().ToList().Single(b => b.text == "Edit"));
            Assert.AreSame(eye, _judge.Current, "the other look once it is selected");
            _judge.Done();

            // the buttons, in order, and the delete confirm
            var buttons = Detail.Query<Button>().ToList().Select(b => b.text).ToList();
            CollectionAssert.AreEqual(new[] { "Edit", "Chart", "Report", "Delete" }, buttons);
            Assert.IsNotNull(Detail.Q<Button>("delete"));
            _book.AskDelete(1);
            Assert.IsNotNull(Detail.Q<Button>("delete-yes"));
            Assert.IsTrue(_book.ConfirmDelete());
            Assert.IsNull(_root.Progress.Logbook.Find(1));
            Assert.AreEqual(2, _book.Selected, "the last entry left is shown");
            Assert.AreEqual("#2", Detail.Q<Label>("title").text);
        }

        // ---- sightings ----

        [Test]
        public void SightingDetail()
        {
            Boot();
            Log("moon", 0);
            var book = _root.Progress.Logbook;
            book.Events.Add(new EventSighting
            {
                Id = SatId, Title = SatName, JdUt = Jd(-60), LocationId = "istanbul_street", HeightKm = 419.6,
                SnapshotFile = Picture(Color.white),
            });
            book.Events.Add(new EventSighting { Id = EclipseId, Title = EclipseName, JdUt = Jd(-2 * 1440), LocationId = "istanbul_street" });
            Assert.IsTrue(UiScreens.Open("logbook"));

            _book.SelectEvent(SatId);
            Assert.AreEqual(SatName, Detail.Q<Label>("title").text);
            var lines = Labels(Detail);
            Assert.IsTrue(lines.Contains("420 km up"), "the height");
            Assert.IsTrue(lines.Any(l => l.Contains("20:00") && l.Contains("Istanbul street")), "when and where");
            Assert.IsNotNull(Hero?.image, "its picture");
            Assert.IsNull(Detail.Q<Button>("delete"), "no Delete");
            Assert.IsFalse(Detail.Query<Button>().ToList().Any(b => b.text == "Chart" || b.text == "Report"), "no Chart or Report");

            _book.SelectEvent(EclipseId);
            Assert.AreEqual(EclipseName, Detail.Q<Label>("title").text);
            Assert.IsNull(Hero, "events get no picture");
            Assert.IsNotNull(Detail.Q<VisualElement>(className: "logbook-hero-icon"), "the group icon, large");
            Assert.IsNotNull(Detail.Q<VisualElement>(className: "logbook-icon--event"));
            Assert.IsFalse(Labels(Detail).Any(l => l.Contains("km up")));
            Assert.AreEqual(0, Detail.Query<Button>().ToList().Count);
        }

        // ---- a big logbook ----

        /// <summary>40 entries of two looks with pictures: the screen reads only the shown entry's pictures.</summary>
        [Test]
        public void LoadsOnlyShownPictures()
        {
            Boot();
            var book = _root.Progress.Logbook;
            double jd = Jd(0);
            for (int i = 1; i <= 40; i++)
                for (int k = 0; k < 2; k++)
                    book.Log("hr:" + (i * 11), new Observation
                    {
                        JdUt = jd + i * 0.01 + k * 0.001, LocationId = "istanbul_street", BodyType = BodyType.Star,
                        Magnitude = 2.0, SnapshotFile = Picture(new Color(i / 40f, k, 0.5f)),
                    });
            Snapshots.ClearCache();
            int before = Snapshots.CacheMisses;
            Assert.IsTrue(UiScreens.Open("logbook"));
            Assert.AreEqual(40, _book.Selected, "the newest is shown");
            int opened = Snapshots.CacheMisses - before;
            TestContext.Out.WriteLine("pictures read on open: " + opened);
            Assert.That(opened, Is.InRange(1, 2), "only the shown entry's two pictures");
            Assert.IsNotNull(Hero?.image);

            int mark = Snapshots.CacheMisses;
            _book.SetGroup(LogGroup.NotIdentified);
            _book.SetSearch("1");
            _book.SetSort(LogSort.Oldest);
            _book.SetSearch("");
            Assert.AreEqual(mark, Snapshots.CacheMisses, "filters read no pictures");

            _book.Select(7);
            Assert.That(Snapshots.CacheMisses - mark, Is.InRange(1, 2), "a pick reads that entry's pictures only");
            mark = Snapshots.CacheMisses;
            _book.SelectLook(0);
            Assert.AreEqual(mark, Snapshots.CacheMisses, "from the cache");
        }

        /// <summary>
        /// One entry of 30 looks with pictures (more than the cache holds): the selected look and the newest others show
        /// their picture (one fewer than the cache holds), the rest their sketch; no thumbnail is blank, and picking a look
        /// reads at most one picture.
        /// </summary>
        [Test]
        public void ManyLooksKeepTheirPictures()
        {
            Boot();
            const int N = 30;
            double jd = Jd(0);
            for (int k = 0; k < N; k++)
                _root.Progress.Logbook.Log("moon", new Observation
                {
                    JdUt = jd + k * 0.01, LocationId = "istanbul_street", BodyType = BodyType.Moon,
                    Magnitude = -10.0, SnapshotFile = Picture(new Color(k / (float)N, 0.3f, 0.6f)),
                });
            Snapshots.ClearCache();
            int before = Snapshots.CacheMisses;
            Assert.IsTrue(UiScreens.Open("logbook:1"));
            Assert.AreEqual(N - 1, _book.SelectedLook);
            Assert.AreEqual(LogbookScreen.MaxPictureThumbs, Snapshots.CacheMisses - before, "only the pictured thumbnails are read");

            void AssertThumbs(int selected)
            {
                var looks = Looks;
                Assert.AreEqual(N, looks.Count);
                var expected = new HashSet<int> { selected };
                for (int k = N - 1; k >= 0 && expected.Count < LogbookScreen.MaxPictureThumbs; k--) expected.Add(k);
                for (int k = 0; k < N; k++)
                {
                    var img = looks[k].Q<Image>();
                    if (expected.Contains(k))
                    {
                        Assert.IsNotNull(img, "look " + k + " shows its picture");
                        Assert.IsTrue(img.image != null, "look " + k + ": a live texture, not a destroyed one");
                        Assert.IsNull(looks[k].Q<VisualElement>(className: "logbook-look-sketch"));
                    }
                    else
                    {
                        Assert.IsNull(img, "look " + k + " shows its sketch");
                        Assert.IsNotNull(looks[k].Q<VisualElement>(className: "logbook-look-sketch"));
                    }
                }
                Assert.IsTrue(looks[selected].ClassListContains("look--on"));
                Assert.IsTrue(Hero != null && Hero.image != null, "the big picture is live");
                Assert.AreSame(Snapshots.Load(_root, _root.Progress.Logbook.Find(1).Observations[selected].SnapshotFile), Hero.image);
            }

            AssertThumbs(N - 1);
            int mark = Snapshots.CacheMisses;
            _book.SelectLook(0);
            Assert.LessOrEqual(Snapshots.CacheMisses - mark, 1, "picking the oldest reads one picture at most");
            AssertThumbs(0);
            mark = Snapshots.CacheMisses;
            _book.SelectLook(N - 1);
            Assert.LessOrEqual(Snapshots.CacheMisses - mark, 1, "and back");
            AssertThumbs(N - 1);
        }

        // ---- the chart keeps its sketch ----

        [Test]
        public void ChartSketchUnchanged()
        {
            string src = File.ReadAllText(Path.Combine(Application.dataPath, "Scripts/Game/UI/StarChartScreen.cs"));
            StringAssert.Contains("SketchPainter.Paint(", src, "the chart draws its sketch with SketchPainter");
            Assert.IsFalse(src.Contains("ChartMath.StarRadius(s.Mag)"), "no second copy of the drawing");
        }
    }
}
