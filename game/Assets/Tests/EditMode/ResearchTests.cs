using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using StarDiscovery.Core;
using StarDiscovery.Game;
using StarDiscovery.Game.UI;
using UnityEngine;

namespace StarDiscovery.Tests
{
    public class ResearchTests
    {
        private readonly List<GameObject> _gos = new List<GameObject>();
        private string _save;
        private GameRoot _root;

        [SetUp]
        public void SetUp()
        {
            UiScreens.Reset();
            _save = Path.Combine(Path.GetTempPath(), "sd_res_" + Guid.NewGuid().ToString("N") + ".json");
            var go = Make("GameRoot");
            go.AddComponent<GameClock>();
            _root = go.AddComponent<GameRoot>();
            _root.SavePath = _save;
            _root.Boot();
            _root.EnsureReady();
            _root.Progress.LocationId = "istanbul_street";
        }

        [TearDown]
        public void TearDown()
        {
            UiScreens.Reset();
            foreach (var g in _gos) if (g != null) UnityEngine.Object.DestroyImmediate(g);
            _gos.Clear();
            if (File.Exists(_save)) File.Delete(_save);
            if (File.Exists(_save + ".tmp")) File.Delete(_save + ".tmp");
            foreach (var extra in Directory.GetFiles(Path.GetDirectoryName(_save), Path.GetFileName(_save) + ".*")) File.Delete(extra);
        }

        private GameObject Make(string name) { var g = new GameObject(name); _gos.Add(g); return g; }

        private ContentDb Content => _root.Content;

        // ---- encyclopedia ----

        [Test]
        public void Encyclopedia_FreshPlayerHasNothing()
        {
            Assert.AreEqual(0, ResearchText.Unlocked(new PlayerProgress(), Content).Count);
        }

        [Test]
        public void Encyclopedia_KnownWordAndDiscoveredObjectUnlock_DedupedById()
        {
            var p = new PlayerProgress();
            p.KnownWords.Add("Moon");
            CollectionAssert.AreEqual(new[] { "moon" }, ResearchText.Unlocked(p, Content).Select(e => e.Id).ToArray());

            p.Discovered.Add("moon"); // same article again
            p.Discovered.Add("planet:mars");
            CollectionAssert.AreEquivalent(new[] { "moon", "mars" }, ResearchText.Unlocked(p, Content).Select(e => e.Id).ToArray());

            p.KnownWords.Add("Star");
            p.Discovered.Add("hr:2491"); // Sirius shares the "star" article
            var ids = ResearchText.Unlocked(p, Content).Select(e => e.Id).ToList();
            CollectionAssert.AreEquivalent(new[] { "moon", "mars", "star" }, ids);
            Assert.AreEqual(ids.Count, ids.Distinct().Count());
            foreach (var e in ResearchText.Unlocked(p, Content))
            {
                Assert.IsFalse(string.IsNullOrEmpty(e.Title));
                Assert.IsFalse(string.IsNullOrEmpty(e.CardLine));
                Assert.IsFalse(string.IsNullOrEmpty(e.Article));
            }
        }

        [Test]
        public void Encyclopedia_OpeningALockedArticleOpensTheList()
        {
            _root.Progress.KnownWords.Add("Moon");
            var enc = Make("Enc").AddComponent<EncyclopediaScreen>();
            enc.Open("saturn"); // not unlocked
            Assert.IsTrue(enc.IsOpen);
            Assert.IsNull(enc.SelectedId);
            enc.Open("moon");
            Assert.AreEqual("moon", enc.SelectedId);
            enc.Select("saturn"); // still locked: ignored
            Assert.AreEqual("moon", enc.SelectedId);
        }

        // ---- table formatting ----

        [Test]
        public void Tables_FormatRaDecMag()
        {
            Assert.AreEqual("21h 04m", ResearchText.Ra(21.0 + 4.0 / 60.0));
            Assert.AreEqual("00h 00m", ResearchText.Ra(23.9999), "rounds up to 24h = 0h");
            Assert.AreEqual("05h 30m", ResearchText.Ra(5.5));
            Assert.AreEqual("−18.9°", ResearchText.Dec(-18.94));
            Assert.AreEqual("+12.3°", ResearchText.Dec(12.26));
            Assert.AreEqual("0.0°", ResearchText.Dec(-0.01));
            Assert.AreEqual("−1.9", ResearchText.Mag(-1.94));
            Assert.AreEqual("0.6", ResearchText.Mag(0.55));
            Assert.AreEqual("1 Dec", ResearchText.Date(new DateTime(2026, 12, 1)));
            Assert.AreEqual("December 2026", ResearchText.MonthTitle(2026, 12));
            int y = 2026, m = 12;
            ResearchText.AddMonths(ref y, ref m, 1);
            Assert.AreEqual((2027, 1), (y, m));
            ResearchText.AddMonths(ref y, ref m, -2);
            Assert.AreEqual((2026, 11), (y, m));
        }

        [Test]
        public void Tables_ScreenShowsMarsRow_AndNeedsTheBook()
        {
            _root.Progress.JdUt = _root.CurrentLocation.LocalToJdUt(new DateTime(2026, 12, 15, 21, 0, 0));
            var tables = Make("Tables").AddComponent<PlanetTablesScreen>();
            tables.Open(null);
            Assert.IsFalse(tables.IsOpen, "no book, no tables");
            _root.Progress.Owned.Add(Hud.TablesItemId);
            tables.Open(null);
            Assert.IsTrue(tables.IsOpen);
            Assert.AreEqual("December 2026", tables.MonthText);
            Assert.AreEqual(25, tables.Rows.Count, "5 dates x 5 planets");
            var mars = tables.Rows.Where(r => r[0] == "Mars").ToList();
            Assert.AreEqual(5, mars.Count);
            Assert.AreEqual("1 Dec", mars[0][1]);
            StringAssert.EndsWith("m", mars[0][2]);
            StringAssert.EndsWith("°", mars[0][3]);
            tables.Step(1);
            Assert.AreEqual("January 2027", tables.MonthText);
        }

        // ---- chart projection ----

        [Test]
        public void Chart_ProjectionRoundTripsAndPutsCentreInTheMiddle()
        {
            var p = new ChartProjection(88.0, 7.0, 50.0) { Width = 800, Height = 600 };
            Assert.IsTrue(p.ToScreen(88.0, 7.0, out double cx, out double cy));
            Assert.AreEqual(400, cx, 1e-6);
            Assert.AreEqual(300, cy, 1e-6);
            Assert.IsTrue(p.ToScreen(95.0, 12.0, out double sx, out double sy));
            var back = p.FromScreen(sx, sy);
            Assert.AreEqual(95.0, back.RaDeg, 1e-6);
            Assert.AreEqual(12.0, back.DecDeg, 1e-6);
            // East is on the left, North up
            Assert.IsTrue(p.ToScreen(95.0, 7.0, out double ex, out _));
            Assert.Less(ex, 400);
            Assert.IsTrue(p.ToScreen(88.0, 12.0, out _, out double ny));
            Assert.Less(ny, 300);
        }

        [Test]
        public void Chart_SegmentAcrossRaZero_DrawsShortNotAChord()
        {
            // 354.53/43.27 to 9.22/33.72 (the kind of segment that jumps |dRA| > 180 in the data)
            var p = new ChartProjection(0.0, 38.0, 60.0) { Width = 800, Height = 600 };
            Assert.IsTrue(ChartMath.ProjectSegment(p, 354.5342, 43.2681, 9.2202, 33.7193, out double x1, out double y1, out double x2, out double y2));
            double chord = Math.Sqrt((x2 - x1) * (x2 - x1) + (y2 - y1) * (y2 - y1));
            double sepDeg = Coords.SeparationDeg(new Equatorial(354.5342, 43.2681), new Equatorial(9.2202, 33.7193));
            double expected = sepDeg * Math.PI / 180.0 * p.PxPerUnit;
            Assert.AreEqual(expected, chord, expected * 0.1, "length matches the true angular separation");
            Assert.Less(chord, 400, "never a chord across the chart");
            Assert.Less(Math.Abs(x1 - x2), 400);
        }

        [Test]
        public void Chart_EveryRaWrapSegmentInTheData_ProjectsAtItsTrueLength()
        {
            var asset = Resources.Load<TextAsset>("Data/constellations");
            Assert.IsNotNull(asset);
            var data = ChartMath.ConstellationData.Parse(asset.text);
            Assert.AreEqual(88, data.Labels.Length);
            int wraps = 0;
            foreach (var line in data.Lines)
                for (int i = 0; i + 1 < line.Length; i++)
                {
                    double ra1 = line[i][0], dec1 = line[i][1], ra2 = line[i + 1][0], dec2 = line[i + 1][1];
                    if (Math.Abs(ra1 - ra2) <= 180.0) continue;
                    wraps++;
                    // centre half way along the great circle: both ends sit s/2 from the centre
                    double a1 = ra1 * Math.PI / 180, d1 = dec1 * Math.PI / 180, a2 = ra2 * Math.PI / 180, d2 = dec2 * Math.PI / 180;
                    double vx = Math.Cos(d1) * Math.Cos(a1) + Math.Cos(d2) * Math.Cos(a2);
                    double vy = Math.Cos(d1) * Math.Sin(a1) + Math.Cos(d2) * Math.Sin(a2);
                    double vz = Math.Sin(d1) + Math.Sin(d2);
                    double mra = Coords.Norm360(Math.Atan2(vy, vx) * 180 / Math.PI);
                    double mdec = Math.Asin(vz / Math.Sqrt(vx * vx + vy * vy + vz * vz)) * 180 / Math.PI;
                    var p = new ChartProjection(mra, mdec, 90.0) { Width = 800, Height = 800 };
                    Assert.IsTrue(ChartMath.ProjectSegment(p, ra1, dec1, ra2, dec2, out double x1, out double y1, out double x2, out double y2));
                    double chord = Math.Sqrt((x2 - x1) * (x2 - x1) + (y2 - y1) * (y2 - y1));
                    double s = Coords.SeparationDeg(new Equatorial(ra1, dec1), new Equatorial(ra2, dec2)) * Math.PI / 180.0;
                    double expected = 2.0 * 2.0 * Math.Tan(s / 4.0) * p.PxPerUnit;
                    Assert.AreEqual(expected, chord, expected * 0.01 + 0.01);
                }
            Assert.AreEqual(8, wraps, "the data has 8 segments that jump across RA 0/360");
        }

        [Test]
        public void Chart_PointsRoundTheBackAreNotDrawn()
        {
            var p = new ChartProjection(180.0, 0.0, 60.0);
            Assert.IsFalse(p.Project(0.0, 0.0, out _, out _));
            Assert.IsFalse(ChartMath.ProjectSegment(p, 0.0, 0.0, 1.0, 0.0, out _, out _, out _, out _));
        }

        [Test]
        public void Chart_PanMovesTheCentreWithTheDrag_AndFovIsClamped()
        {
            var p = new ChartProjection(100.0, 20.0, 50.0) { Width = 800, Height = 600 };
            p.ToScreen(105.0, 20.0, out double sx0, out _);
            p.Pan(50, 0); // drag the sky 50 px to the right
            p.ToScreen(105.0, 20.0, out double sx1, out _);
            Assert.AreEqual(sx0 + 50, sx1, 3.0);
            p.SetFov(1000);
            Assert.AreEqual(ChartProjection.MaxFovDeg, p.FovDeg);
            p.SetFov(0.1);
            Assert.AreEqual(ChartProjection.MinFovDeg, p.FovDeg);
        }

        [Test]
        public void Chart_LookingAt_MatchesTheSkyModel()
        {
            var loc = Content.Location("istanbul_street");
            double jd = loc.LocalToJdUt(new DateTime(2026, 12, 15, 21, 0, 0));
            var star = new Equatorial(88.7929, 7.4071); // Betelgeuse, J2000
            double jdTT = AstroTime.TT(jd);
            var h = Coords.ToHorizontal(Precession.J2000ToDate(star, jdTT), jd, loc.LatDeg, loc.LonDegEast);
            var back = Coords.HorizontalToJ2000(h, jd, loc);
            Assert.Less(Coords.SeparationDeg(star, back), 0.01);
        }

        [Test]
        public void Chart_DoesNotOpenOnTheAim_NewGameOpensDueSouth45_ThenWhereItWasLeft()
        {
            _root.Progress.JdUt = _root.CurrentLocation.LocalToJdUt(new DateTime(2026, 12, 15, 21, 0, 0));
            var loc = _root.CurrentLocation;
            // the player is aiming straight at Betelgeuse and has just logged it
            var betel = new Equatorial(88.7929, 7.4071);
            double jdTT = AstroTime.TT(_root.Progress.JdUt);
            var aimAt = Coords.ToHorizontal(Precession.J2000ToDate(betel, jdTT), _root.Progress.JdUt, loc.LatDeg, loc.LonDegEast);
            var look = Make("Look").AddComponent<LookController>();
            look.SetAim(aimAt);
            LogAt("hr:2061", betel, _root.Progress.JdUt);
            Assert.IsNull(_root.Progress.ChartCentre);

            var chart = Make("Chart").AddComponent<StarChartScreen>();
            chart.Open("1");
            var opened = new Equatorial(chart.Projection.CentreRaDeg, chart.Projection.CentreDecDeg);
            var south = StarChartScreen.DefaultCentre(_root.Progress.JdUt, loc);
            Assert.Less(Coords.SeparationDeg(opened, south), 1e-6, "a new game opens due south, 45 degrees up");
            Assert.Greater(Coords.SeparationDeg(opened, betel), 5.0, "never on the aim (= the object just logged)");
            var southH = Coords.ToHorizontal(Precession.J2000ToDate(south, jdTT), _root.Progress.JdUt, loc.LatDeg, loc.LonDegEast);
            Assert.AreEqual(45.0, southH.AltDeg, 0.01);
            Assert.AreEqual(180.0, southH.AzDeg, 0.01);

            // pan somewhere, close: the next opening starts there, and it is saved
            chart.Projection.SetCentre(200.0, -20.0);
            chart.Close();
            Assert.IsTrue(_root.Progress.ChartCentre.HasValue);
            Assert.AreEqual(200.0, _root.Progress.ChartCentre.Value.RaDeg, 1e-9);
            Assert.AreEqual(-20.0, SaveGame.FromJson(File.ReadAllText(_save)).ChartCentre.Value.DecDeg, 1e-9);
            chart.Open("1");
            Assert.AreEqual(200.0, chart.Projection.CentreRaDeg, 1e-9);
            Assert.AreEqual(-20.0, chart.Projection.CentreDecDeg, 1e-9);
        }

        [Test]
        public void Logbook_ChartLine_ShowsTheClickedSpot_LikeThePlanetTables()
        {
            var e = new LogEntry { Number = 1, BodyId = "planet:mars" };
            Assert.AreEqual("Not checked", UiText.Chart(e));
            e.ChartPosition = new Equatorial(154.5, 13.1);
            Assert.AreEqual("RA 10h 18m, Dec +13.1°", UiText.Chart(e));
            e.ChartNothingCatalogued = true;
            Assert.AreEqual("RA 10h 18m, Dec +13.1° (no star)", UiText.Chart(e));
            e.ChartPosition = null;
            Assert.AreEqual("Nothing catalogued", UiText.Chart(e));
            Assert.AreEqual("RA 21h 04m, Dec −18.9°", ResearchText.Position(new Equatorial(316.0, -18.94)));
            // same formatting as a table row (both J2000)
            var row = new PlanetTableRow { Planet = Planet.Mars, DateUtc = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc), RaHours = 154.5 / 15.0, DecDeg = 13.1, Magnitude = 1.0 };
            var cells = ResearchText.TableRow(row);
            Assert.AreEqual("RA " + cells[2] + ", Dec " + cells[3], ResearchText.Position(new Equatorial(154.5, 13.1)));
        }

        [Test]
        public void Chart_Click_StoresTheClickNotTheTruth_AndTheLogbookShowsIt()
        {
            _root.Progress.JdUt = _root.CurrentLocation.LocalToJdUt(new DateTime(2026, 12, 15, 21, 0, 0));
            var truth = new Equatorial(154.0, 13.0);
            var entry = LogAt("planet:mars", truth);
            var chart = Make("Chart").AddComponent<StarChartScreen>();
            chart.Open("1");
            var click = new Equatorial(155.2, 13.6);
            Assert.IsTrue(chart.ClickEquatorial(click).Matched);
            Assert.AreEqual(click.RaDeg, entry.ChartPosition.Value.RaDeg, 1e-12);
            Assert.AreEqual(click.DecDeg, entry.ChartPosition.Value.DecDeg, 1e-12);
            StringAssert.StartsWith("RA 10h 21m, Dec +13.6°", UiText.Chart(entry));
        }

        [Test]
        public void Chart_StarEntry_PickingTheNeighbour_IsNotHere()
        {
            _root.Progress.JdUt = _root.CurrentLocation.LocalToJdUt(new DateTime(2026, 12, 15, 21, 0, 0));
            Assert.IsTrue(_root.Catalog.TryGet(1903, out var alnilam));
            Assert.IsTrue(_root.Catalog.TryGet(1948, out var alnitak));
            LogAt("hr:1903", new Equatorial(alnilam.RaDeg, alnilam.DecDeg));
            var chart = Make("Chart").AddComponent<StarChartScreen>();
            chart.Open("1");
            var r = chart.ClickEquatorial(new Equatorial(alnitak.RaDeg, alnitak.DecDeg));
            Assert.IsFalse(r.Matched, "Alnitak is 1.4 degrees from Alnilam: picking it is wrong");
            Assert.AreEqual("Not here.", chart.Message);
            Assert.AreEqual("Tries left: 2", chart.TriesText);
            var hit = chart.ClickEquatorial(new Equatorial(alnilam.RaDeg + 0.1, alnilam.DecDeg));
            Assert.IsTrue(hit.Matched);
            Assert.AreEqual("That's Alnilam.", chart.NameLine);
        }

        [Test]
        public void Chart_GridLabelsAndSteps()
        {
            Assert.AreEqual("10h", ChartMath.RaGridLabel(10));
            Assert.AreEqual("0h", ChartMath.RaGridLabel(24));
            Assert.AreEqual("+20°", ChartMath.DecGridLabel(20));
            Assert.AreEqual("−40°", ChartMath.DecGridLabel(-40));
            Assert.AreEqual("0°", ChartMath.DecGridLabel(0));
            ChartMath.GridSteps(50, out double ra, out double dec);
            Assert.AreEqual(1.0, ra); Assert.AreEqual(10.0, dec);
            ChartMath.GridSteps(100, out ra, out dec);
            Assert.AreEqual(2.0, ra); Assert.AreEqual(20.0, dec);
        }

        // ---- chart labels ----

        [Test]
        public void Chart_OnlyKnownCuratedStarsGetNames()
        {
            var none = ChartMath.NamedStars(Content, _root.Catalog, new HashSet<string> { "Sun", "Moon" });
            Assert.AreEqual(0, none.Count);
            var some = ChartMath.NamedStars(Content, _root.Catalog, new HashSet<string> { "Sun", "Moon", "Betelgeuse", "Mars" });
            CollectionAssert.AreEqual(new[] { "Betelgeuse" }, some.Select(s => s.Name).ToArray(), "Mars is not a star; Sirius is not known");
            Assert.AreEqual(7.4, some[0].DecDeg, 0.1);
        }

        // ---- chart click ----

        private LogEntry LogAt(string bodyId, Equatorial truth, double jd = 2461000.5)
        {
            var o = new Observation { JdUt = jd, LocationId = "istanbul_street", TruePosition = truth };
            return _root.Progress.Logbook.Log(bodyId, o);
        }

        [Test]
        public void Chart_NoEntryPicked_SaysPickFirst_AndListsTitlesOnly()
        {
            LogAt("hr:2061", new Equatorial(88.7929, 7.4071));
            var chart = Make("Chart").AddComponent<StarChartScreen>();
            chart.Open(null);
            Assert.IsTrue(chart.IsOpen);
            Assert.AreEqual("Pick an object first.", chart.Message);
            CollectionAssert.AreEqual(new[] { "Object #1" }, chart.PickerTitles);
            Assert.IsNull(chart.ClickEquatorial(new Equatorial(88.7929, 7.4071)));
            chart.Select(1);
            Assert.AreEqual("", chart.Message);
        }

        [Test]
        public void Chart_Click_FoundIt_LearnsTheStarName_NotHere_And_Saves()
        {
            _root.Progress.JdUt = _root.CurrentLocation.LocalToJdUt(new DateTime(2026, 12, 15, 21, 0, 0));
            var entry = LogAt("hr:2061", new Equatorial(88.7929, 7.4071));
            var chart = Make("Chart").AddComponent<StarChartScreen>();
            chart.Open("1");
            Assert.AreEqual(1, chart.Selected);

            var miss = chart.ClickEquatorial(new Equatorial(120.0, 30.0));
            Assert.IsFalse(miss.Matched);
            Assert.AreEqual("Not here.", chart.Message);
            Assert.IsFalse(_root.Progress.KnownNames.Contains("Betelgeuse"));

            var hit = chart.ClickEquatorial(new Equatorial(88.9, 7.5));
            Assert.IsTrue(hit.Matched);
            Assert.AreEqual("Found it.", chart.Message);
            Assert.AreEqual("That's Betelgeuse.", chart.NameLine);
            Assert.IsTrue(_root.Progress.KnownNames.Contains("Betelgeuse"));
            CollectionAssert.Contains(entry.LearnedNames, "Betelgeuse");
            Assert.IsTrue(File.Exists(_save), "a match saves");
            Assert.IsTrue(SaveGame.FromJson(File.ReadAllText(_save)).KnownNames.Contains("Betelgeuse"));
        }

        [Test]
        public void Chart_Messages_MapFromTheMatchResult()
        {
            Assert.AreEqual("Not here.", ResearchText.ChartMessage(new ChartMatchResult()));
            Assert.AreEqual("Found it.", ResearchText.ChartMessage(new ChartMatchResult { Matched = true }));
            Assert.AreEqual("Nothing on the chart here.", ResearchText.ChartMessage(new ChartMatchResult { Matched = true, NothingCatalogued = true }));
            Assert.IsNull(ResearchText.ChartNameLine(new ChartMatchResult { Matched = true }));
            Assert.AreEqual("That's Vega.", ResearchText.ChartNameLine(new ChartMatchResult { Matched = true, StarName = "Vega" }));
        }

        // ---- shop ----

        [Test]
        public void Shop_MessagesMapFromBuyResults()
        {
            Assert.AreEqual("Bought.", ResearchText.BuyMessage(BuyResult.Ok));
            Assert.AreEqual("Not enough money.", ResearchText.BuyMessage(BuyResult.NotEnoughMoney));
            Assert.AreEqual("Owned.", ResearchText.BuyMessage(BuyResult.AlreadyOwned));
            Assert.AreEqual("Move to Alqueva?", ResearchText.MoveQuestion(Content.Location("alqueva")));
            Assert.AreEqual("alqueva", ResearchText.LocationOf(Content.Item("office_alqueva")));
            Assert.IsNull(ResearchText.LocationOf(Content.Item("book_planet_tables")));
        }

        [Test]
        public void Shop_BuyBook_Messages_AndSaves()
        {
            var shop = Make("Shop").AddComponent<ShopScreen>();
            shop.Open(null);
            _root.Progress.Money = 10;
            shop.Buy("book_planet_tables");
            Assert.AreEqual("Not enough money.", shop.Message);
            Assert.IsFalse(_root.Progress.Owned.Contains("book_planet_tables"));
            _root.Progress.Money = 500;
            shop.Buy("book_planet_tables");
            Assert.AreEqual("Bought.", shop.Message);
            Assert.AreEqual(300, _root.Progress.Money);
            Assert.IsTrue(_root.Progress.Owned.Contains("book_planet_tables"));
            Assert.IsTrue(_root.Progress.KnownNames.Contains("Mars"));
            shop.Buy("book_planet_tables");
            Assert.AreEqual("Owned.", shop.Message);
            Assert.AreEqual(300, _root.Progress.Money);
            Assert.AreEqual(300, SaveGame.FromJson(File.ReadAllText(_save)).Money);
        }

        [Test]
        public void Shop_Office_AsksFirst_NoBuysNothing_NotEnoughSkipsTheQuestion()
        {
            var shop = Make("Shop").AddComponent<ShopScreen>();
            shop.Open(null);
            _root.Progress.Money = 100;
            shop.Buy("office_alqueva");
            Assert.AreEqual("Not enough money.", shop.Message);
            Assert.IsNull(shop.PendingItemId, "no question when it cannot be bought");

            _root.Progress.Money = 5000;
            shop.Buy("office_alqueva");
            Assert.AreEqual("office_alqueva", shop.PendingItemId);
            Assert.AreEqual("Move to Alqueva?", shop.Question);
            Assert.AreEqual(5000, _root.Progress.Money, "nothing is bought before Yes");
            shop.Confirm(false);
            Assert.IsNull(shop.PendingItemId);
            Assert.AreEqual(5000, _root.Progress.Money);
            Assert.IsFalse(_root.Progress.Owned.Contains("office_alqueva"));
            Assert.AreEqual("istanbul_street", _root.Progress.LocationId);
        }

        // ---- fix round 1 ----

        private void AddUnreachableOffice()
        {
            var data = _root.Content.Data;
            data.Locations.Add(new Location { Id = "noscene", Name = "Noscene office" });
            data.Shop.Add(new ShopItem { Id = "office_noscene", Name = "Office in Noscene", Kind = ItemKind.Location, Price = 10, Grants = new[] { "location:noscene" } });
            typeof(GameRoot).GetProperty("Content").GetSetMethod(true).Invoke(_root, new object[] { new ContentDb(data) });
        }

        [Test]
        public void Shop_OfficeWhoseSceneIsMissing_BuysNothing()
        {
            AddUnreachableOffice();
            Assert.IsFalse(_root.CanMoveTo("noscene"));
            Assert.IsFalse(_root.CanMoveTo("nowhere"));
            Assert.IsTrue(_root.CanMoveTo("alqueva"));
            var shop = Make("Shop").AddComponent<ShopScreen>();
            shop.Open(null);
            _root.Progress.Money = 500;
            shop.Buy("office_noscene");
            Assert.AreEqual("Can't go there yet.", shop.Message);
            Assert.IsNull(shop.PendingItemId);
            Assert.AreEqual(500, _root.Progress.Money);
            Assert.IsFalse(_root.Progress.Owned.Contains("office_noscene"));
            Assert.AreEqual("istanbul_street", _root.Progress.LocationId);
            _root.Progress.Money = 5;
            shop.Buy("office_noscene");
            Assert.AreEqual("Not enough money.", shop.Message, "too dear is still reported as too dear");
        }

        [Test]
        public void Shop_OwnedOfficeElsewhereShowsGo_AndGoChecksTheScene()
        {
            AddUnreachableOffice();
            var office = Content.Item("office_alqueva");
            Assert.IsNull(ShopScreen.GoTarget(office, _root.Progress), "not owned");
            _root.Progress.Owned.Add("office_alqueva");
            Assert.AreEqual("alqueva", ShopScreen.GoTarget(office, _root.Progress));
            Assert.IsNull(ShopScreen.GoTarget(Content.Item("book_planet_tables"), _root.Progress), "not a location");
            _root.Progress.LocationId = "alqueva";
            Assert.IsNull(ShopScreen.GoTarget(office, _root.Progress), "already there");

            _root.Progress.LocationId = "istanbul_street";
            _root.Progress.Owned.Add("office_noscene");
            var shop = Make("Shop").AddComponent<ShopScreen>();
            shop.Open(null);
            shop.Go("noscene");
            Assert.AreEqual("Can't go there yet.", shop.Message);
            Assert.AreEqual("istanbul_street", _root.Progress.LocationId);
        }

        private LogEntry ChartEntry()
        {
            _root.Progress.JdUt = _root.CurrentLocation.LocalToJdUt(new DateTime(2026, 12, 15, 22, 0, 0));
            LogAt("hr:2061", new Equatorial(88.7929, 7.4071));
            return _root.Progress.Logbook.Find(1);
        }

        [Test]
        public void Chart_ThreeMisses_ThenTryAgainNextNight_AndNoSaveWhileBlocked()
        {
            ChartEntry();
            var chart = Make("Chart").AddComponent<StarChartScreen>();
            chart.Open("1");
            Assert.AreEqual("Tries left: 3", chart.TriesText);
            for (int i = 0; i < 3; i++)
            {
                chart.ClickEquatorial(new Equatorial(200.0, -30.0));
                Assert.AreEqual("Not here.", chart.Message);
                Assert.AreEqual("Tries left: " + (2 - i), chart.TriesText);
            }
            Assert.IsTrue(File.Exists(_save), "a changed miss counter saves");
            File.Delete(_save);
            var r = chart.ClickEquatorial(new Equatorial(88.7929, 7.4071));
            Assert.IsTrue(r.Blocked);
            Assert.AreEqual("Try again next night.", chart.Message);
            Assert.IsFalse(_root.Progress.KnownNames.Contains("Betelgeuse"));
            Assert.IsFalse(File.Exists(_save), "a blocked click changes nothing, so no save");
            chart.Close();
            chart.Open("1");
            Assert.AreEqual("Try again next night.", chart.Message, "still blocked on reopening");
        }

        [Test]
        public void Chart_MissesResetNextLocalNight_AndMatchAfterTwoMissesWorks()
        {
            var e = ChartEntry();
            var chart = Make("Chart").AddComponent<StarChartScreen>();
            chart.Open("1");
            for (int i = 0; i < 3; i++) chart.ClickEquatorial(new Equatorial(200.0, -30.0));
            // next evening: past the next local noon
            _root.Progress.JdUt = _root.CurrentLocation.LocalToJdUt(new DateTime(2026, 12, 16, 22, 0, 0));
            chart.Open("1");
            Assert.AreEqual("Tries left: 3", chart.TriesText);
            chart.ClickEquatorial(new Equatorial(200.0, -30.0));
            chart.ClickEquatorial(new Equatorial(200.0, -30.0));
            Assert.AreEqual("Tries left: 1", chart.TriesText);
            var hit = chart.ClickEquatorial(new Equatorial(88.9, 7.5));
            Assert.IsTrue(hit.Matched);
            Assert.AreEqual("Found it.", chart.Message);
            Assert.AreEqual("Tries left: 1", chart.TriesText, "a match uses no try");
            Assert.AreEqual(2, e.ChartMisses);
        }

        [Test]
        public void Chart_ProjectionRoundTripsNearRaZero()
        {
            var p = new ChartProjection(359.5, 20.0, 40.0) { Width = 800, Height = 600 };
            foreach (var (ra, dec) in new[] { (355.0, 25.0), (4.0, 15.0), (0.0, 20.0), (359.9, 30.0) })
            {
                Assert.IsTrue(p.ToScreen(ra, dec, out double sx, out double sy));
                var back = p.FromScreen(sx, sy);
                Assert.AreEqual(0.0, Coords.SeparationDeg(new Equatorial(ra, dec), back), 1e-6);
            }
        }
    }
}
