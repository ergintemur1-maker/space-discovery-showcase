using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using NUnit.Framework;
using StarDiscovery.Core;
using StarDiscovery.Game;
using StarDiscovery.Game.Telescope;
using StarDiscovery.Game.UI;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace StarDiscovery.Tests
{
    /// <summary>
    /// Shape clue and logbook delete, Task 4: the logbook's Delete with its confirm, and every screen that holds an
    /// entry number copes when that entry goes (the report closes, the chart goes back to the picker, stale
    /// "report:N" / "chart:N" / "logbook:N" open nothing wrong). Rewards already earned stay. Temp saves only.
    /// </summary>
    public class LogbookDeleteTests
    {
        /// <summary>15 Dec 2026, 21:00 on the Istanbul street: the Moon is up and on Tonight's card.</summary>
        private static readonly DateTime Evening = new DateTime(2026, 12, 15, 21, 0, 0);
        /// <summary>10 Jan 2027, 23:30: Sirius is high.</summary>
        private static readonly DateTime WinterNight = new DateTime(2027, 1, 10, 23, 30, 0);
        private const string Mars = "planet:mars";

        private readonly List<GameObject> _gos = new List<GameObject>();
        private readonly List<UnityEngine.Object> _assets = new List<UnityEngine.Object>();
        private string _save;
        private PanelSettings _panel;
        private GameRoot _root;
        private LookController _look;
        private JudgePanel _judge;
        private TelescopeController _tc;
        private LogbookScreen _book;
        private ReportScreen _report;
        private StarChartScreen _chart;
        private CongratsCard _congrats;
        private UIDocument _bookDoc, _reportDoc;

        [SetUp]
        public void SetUp()
        {
            UiScreens.Reset();
            GuideHooks.Reset();
            _save = Path.Combine(Path.GetTempPath(), "sd_delete_" + Guid.NewGuid().ToString("N") + ".json");
        }

        [TearDown]
        public void TearDown()
        {
            if (_judge != null && _judge.IsOpen) _judge.Done();
            TonightCard.Current = null;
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

        /// <summary>A new save in Normal on the Istanbul street at local time t, with the logbook, report and chart screens.</summary>
        private void Boot(DateTime local)
        {
            var go = Make("GameRoot");
            go.AddComponent<GameClock>();
            _root = go.AddComponent<GameRoot>();
            _root.SavePath = _save;
            _root.Boot();
            _root.EnsureReady();
            var p = _root.Progress;
            ModeRules.SetMode(p, GameMode.Normal);
            p.LocationId = "istanbul_street";
            p.SeenFlipTip = true;
            TelescopeTests.FocusAll(p);
            p.JdUt = _root.CurrentLocation.LocalToJdUt(local);
            _root.RebuildSnapshot();
            _look = Make("Cam").AddComponent<LookController>();
            _judge = Make("Judge").AddComponent<JudgePanel>();
            _tc = Make("Telescope").AddComponent<TelescopeController>();
            _tc.Configure(_look, null, null, null); // logs without opening the judge
            _tc.Root = _root;

            _bookDoc = Doc("Logbook");
            _book = Make("Logbook").AddComponent<LogbookScreen>();
            _book.Configure(_bookDoc, _judge);
            _congrats = Make("Card").AddComponent<CongratsCard>();
            _reportDoc = Doc("Report");
            _report = Make("Report").AddComponent<ReportScreen>();
            _report.Configure(_reportDoc, _congrats);
            _chart = Make("Chart").AddComponent<StarChartScreen>();
            _chart.Configure(null);
            // edit mode: OnEnable did not run
            UiScreens.Register(LogbookScreen.Id, _book);
            UiScreens.Register(ReportScreen.Id, _report);
            UiScreens.Register(StarChartScreen.Id, _chart);
            UiScreens.Register(CongratsCard.Id, _congrats);
        }

        /// <summary>Logs body id naked-eye now, as the telescope does (the real observation from the snapshot).</summary>
        private LogEntry Log(string id)
        {
            var body = _root.Snapshot.Bodies.First(b => b.Id == id);
            var entry = _root.Progress.Logbook.Log(id, ObservationFactory.Create(_root.Snapshot, body, new GearState()));
            Assert.IsTrue(_root.Save());
            return entry;
        }

        /// <summary>The Moon, Sirius and Mars: #1, #2, #3.</summary>
        private void LogThree()
        {
            Assert.AreEqual(1, Log("moon").Number);
            Assert.AreEqual(2, Log(Guide.SiriusId).Number);
            Assert.AreEqual(3, Log(Mars).Number);
        }

        private List<string> ListTitles() => _book.RowTitles();

        private VisualElement Detail => _bookDoc.rootVisualElement.Q<ScrollView>("detail");

        private void Delete(int number)
        {
            _book.AskDelete(number);
            Assert.AreEqual(number, _book.DeleteAsked);
            Assert.IsTrue(_book.ConfirmDelete());
        }

        // ---- the button and its confirm ----

        [Test]
        public void DeleteAsksFirst()
        {
            Boot(Evening);
            LogThree();
            Assert.IsTrue(UiScreens.Open("logbook:2"));
            Assert.AreEqual(2, _book.Selected);
            Assert.AreEqual(0, _book.DeleteAsked);
            var buttons = Detail.Query<Button>().ToList().Select(b => b.text).ToList();
            CollectionAssert.AreEqual(new[] { "Edit", "Chart", "Report", "Delete" }, buttons, "Delete comes after Report");
            Assert.IsNull(Detail.Q<Label>(className: "logbook-confirm-text"), "no confirm before Delete is pressed");

            _book.AskDelete(2);
            Assert.AreEqual(2, _book.DeleteAsked);
            var ask = Detail.Q<Label>(className: "logbook-confirm-text");
            Assert.IsNotNull(ask, "the confirm shows");
            Assert.AreEqual("Delete this entry? It can't be undone.", ask.text);
            Assert.AreEqual(LogbookScreen.DeleteAskText, ask.text);
            var confirm = ask.parent;
            CollectionAssert.AreEqual(new[] { "Delete", "Cancel" }, confirm.Query<Button>().ToList().Select(b => b.text).ToArray());
            Assert.AreEqual("Delete", LogbookScreen.DeleteText);

            _book.CancelDelete();
            Assert.AreEqual(0, _book.DeleteAsked);
            Assert.AreEqual(3, _root.Progress.Logbook.Entries.Count, "Cancel deletes nothing");
            Assert.IsNull(Detail.Q<Label>(className: "logbook-confirm-text"));

            _book.AskDelete(2);
            _book.Select(1);
            Assert.AreEqual(0, _book.DeleteAsked, "picking another entry drops the confirm");
            _book.AskDelete(2);
            Assert.IsTrue(_book.ConfirmDelete());
            Assert.AreEqual(0, _book.DeleteAsked);
            CollectionAssert.AreEqual(new[] { "#1", "#3" }, ListTitles(), "numbers stay: the gap shows (the Moon not reported yet: no name)");
            Assert.AreEqual(3, _book.Selected, "the last entry left is shown");
            Assert.IsFalse(File.ReadAllText(_save).Contains("\"" + Guide.SiriusId + "\""), "saved without Sirius");
            Assert.IsFalse(_book.ConfirmDelete(), "nothing asked: nothing to confirm");

            _book.AskDelete(1);
            _book.Close();
            Assert.AreEqual(0, _book.DeleteAsked, "closing drops the confirm");
        }

        // ---- stale numbers ----

        [Test]
        public void StaleArgsOpenNothing()
        {
            Boot(Evening);
            LogThree();
            Assert.IsTrue(_root.DeleteEntry(2));
            Assert.IsFalse(_root.DeleteEntry(2), "already gone");

            UiScreens.Open("report:2");
            Assert.IsFalse(_report.IsOpen, "no report for a deleted entry");
            Assert.IsFalse(UiScreens.AnyOpen);

            UiScreens.Open("chart:2");
            Assert.IsTrue(_chart.IsOpen);
            Assert.AreEqual(0, _chart.Selected);
            Assert.AreEqual(ResearchText.PickFirst, _chart.Message);
            CollectionAssert.AreEqual(new[] { "Object #1", "Object #3" }, _chart.PickerTitles);
            _chart.Close();

            UiScreens.Open("logbook:2");
            Assert.AreEqual(3, _book.Selected, "a deleted number shows the last entry");
            UiScreens.Open("logbook:1");
            Assert.AreEqual(1, _book.Selected);

            var jupiter = Log("planet:jupiter");
            Assert.AreEqual(4, jupiter.Number, "the deleted number is never used again");
            Assert.AreEqual("Object #4", UiText.EntryTitle(jupiter, _root.Progress, _root.Content));
            _book.Rebuild();
            CollectionAssert.AreEqual(new[] { "#1", "#3", "#4" }, ListTitles());
        }

        [Test]
        public void LaterEntryStillReports()
        {
            Boot(Evening);
            LogThree();
            Assert.IsTrue(_root.DeleteEntry(1));
            Assert.IsTrue(UiScreens.Open("report:3"));
            Assert.IsTrue(_report.IsOpen);
            Assert.AreEqual(3, _report.EntryNumber);
            Assert.AreEqual("Report Object #3", _reportDoc.rootVisualElement.Q<Label>("title").text);
            Assert.AreEqual(Report.Unknown, _report.Word);
            var result = _report.Submit();
            Assert.IsNotNull(result);
            Assert.AreEqual(Mars, result.BodyId, "judges Mars, not the Moon");
            Assert.AreNotEqual("Moon", result.NewWord);
        }

        // ---- screens holding the entry ----

        [Test]
        public void ReportClosesWhenItsEntryGoes()
        {
            Boot(Evening);
            LogThree();
            Assert.IsTrue(UiScreens.Open("report:3"));
            Assert.IsTrue(UiScreens.AnyOpen);
            Assert.IsTrue(_root.DeleteEntry(3));
            Assert.IsFalse(_report.IsOpen, "its entry is gone: the report closes");
            Assert.IsFalse(UiScreens.AnyOpen, "and input comes back");

            Assert.IsTrue(UiScreens.Open("report:1"));
            Assert.IsTrue(_root.DeleteEntry(2));
            Assert.IsTrue(_report.IsOpen, "another entry going leaves it open");
            _report.Close();

            Log(Mars); // a new entry for Mars: #4
            Assert.IsTrue(UiScreens.Open("chart:4"));
            Assert.AreEqual(4, _chart.Selected);
            Assert.IsTrue(_root.DeleteEntry(4));
            Assert.IsTrue(_chart.IsOpen, "the chart stays open");
            Assert.AreEqual(0, _chart.Selected, "back to the picker");
            Assert.AreEqual(ResearchText.PickFirst, _chart.Message);
            CollectionAssert.AreEqual(new[] { "Object #1" }, _chart.PickerTitles);
        }

        [Test]
        public void NoDeleteWhileJudging()
        {
            Boot(Evening);
            LogThree();
            Assert.IsTrue(UiScreens.Open("logbook:2"));
            var sirius = _root.Progress.Logbook.Find(2);
            _book.EditClues(sirius.Observations[0]);
            Assert.IsTrue(_judge.IsOpen);
            Assert.IsTrue(JudgePanel.AnyOpen);
            _book.AskDelete(2);
            Assert.AreEqual(0, _book.DeleteAsked, "the judge panel is open: Delete is ignored");
            _judge.Done();
            _book.AskDelete(99);
            Assert.AreEqual(0, _book.DeleteAsked, "not in the book");
            _book.AskDelete(2);
            Assert.AreEqual(2, _book.DeleteAsked);
            _book.EditClues(sirius.Observations[0]);
            Assert.IsFalse(_book.ConfirmDelete(), "nor confirmed while judging");
            Assert.AreEqual(3, _root.Progress.Logbook.Entries.Count);
        }

        // ---- tries and the guide ----

        [Test]
        public void ChartTriesSurviveDelete()
        {
            Boot(Evening);
            LogThree();
            Assert.IsTrue(UiScreens.Open("chart:2"));
            for (int i = 0; i < 3; i++) Assert.IsFalse(_chart.ClickEquatorial(new Equatorial(200.0, -30.0)).Matched);
            Assert.AreEqual(ResearchText.TriesLeft(0), _chart.TriesText);
            _chart.Close();

            Assert.IsTrue(UiScreens.Open("logbook:2"));
            Delete(2);
            var again = Log(Guide.SiriusId);
            Assert.AreEqual(4, again.Number);
            Assert.IsTrue(UiScreens.Open("chart:4"));
            Assert.AreEqual(4, _chart.Selected);
            Assert.AreEqual(ResearchText.TriesLeft(0), _chart.TriesText, "the misses follow the body");
            Assert.AreEqual(ResearchText.TryAgainNextNight, _chart.Message);
        }

        [Test]
        public void GuideLineAfterDelete()
        {
            Boot(WinterNight);
            var guide = Make("Guide").AddComponent<Guide>();
            guide.Controller = _tc;
            LogThree();
            var p = _root.Progress;
            p.GuideStep = GuideFlow.NameStar;
            guide.Tick();
            Assert.IsTrue(guide.StarLogged);
            Assert.IsTrue(GuideHooks.ChartGlows(p.Logbook.Find(2), _root), "Chart glows on Sirius");

            Assert.IsTrue(UiScreens.Open("logbook:2"));
            Delete(2);
            guide.Tick();
            Assert.AreEqual(GuideFlow.NameStar, p.GuideStep);
            Assert.IsFalse(guide.StarLogged);
            Assert.AreEqual(GuideFlow.LogStarLine(guide.StarName), guide.Line);
            foreach (var e in p.Logbook.Entries) Assert.IsFalse(GuideHooks.ChartGlows(e, _root), e.BodyId);

            p.GuideStep = GuideFlow.ReportMoon;
            Assert.IsTrue(GuideHooks.ReportGlows(p.Logbook.Find(1), _root));
            Delete(1);
            Assert.AreEqual(GuideFlow.LogMoon, p.GuideStep, "back to logging the Moon");
            foreach (var e in p.Logbook.Entries) Assert.IsFalse(GuideHooks.ReportGlows(e, _root), e.BodyId);
        }

        // ---- rewards stay ----

        [Test]
        public void RewardsUnchangedAfterDelete()
        {
            Boot(Evening);
            var card = Make("Tonight").AddComponent<TonightCard>();
            card.Root = _root;
            TonightCard.Current = card; // edit mode: OnEnable did not run
            var p = _root.Progress;
            int before = p.Money;
            _look.SetAim(_root.Snapshot.Moon.Horizontal);
            var moon = _tc.LogNow();
            Assert.IsNotNull(moon);
            Assert.AreEqual(1, moon.Number);
            Assert.AreEqual(before + Tonight.MoonBonus, p.Money, "the Moon's Tonight bonus");
            var o = moon.Observations[0];
            o.JudgedColor = ColorClue.White;
            o.JudgedTwinkle = TwinkleClue.No;
            o.JudgedShape = ShapeSeen.Ball;
            Log(Guide.SiriusId);
            Log(Mars);
            Assert.IsTrue(UiScreens.Open("report:1"));
            Assert.AreEqual(Verdict.NewWord, _report.Submit().Verdict);
            Assert.IsTrue(p.KnownWords.Contains("Moon"));
            _congrats.Close();

            var item = TonightHooks.Items(_root).First(i => i.Kind == TonightKind.Moon);
            int Row() => card.Rows.ToList().IndexOf(EventLines.TonightRow(item, p.Mode, p, _root.Content, _root.CurrentLocation));
            card.Show();
            Assert.GreaterOrEqual(Row(), 0);
            Assert.AreEqual("✓", card.Bonuses[Row()]);
            card.Hide();

            int money = p.Money;
            string words = JsonConvert.SerializeObject(p.KnownWords.OrderBy(x => x));
            string found = JsonConvert.SerializeObject(p.Discovered.OrderBy(x => x));
            string paid = JsonConvert.SerializeObject(p.TonightPaid.OrderBy(x => x));
            string events = JsonConvert.SerializeObject(p.Logbook.Events);

            Assert.IsTrue(UiScreens.Open("logbook"));
            while (p.Logbook.Entries.Count > 0) Delete(p.Logbook.Entries[0].Number);
            Assert.AreEqual(0, _book.Selected);
            CollectionAssert.IsEmpty(ListTitles());

            Assert.AreEqual(money, p.Money);
            Assert.AreEqual(words, JsonConvert.SerializeObject(p.KnownWords.OrderBy(x => x)));
            Assert.AreEqual(found, JsonConvert.SerializeObject(p.Discovered.OrderBy(x => x)));
            Assert.AreEqual(paid, JsonConvert.SerializeObject(p.TonightPaid.OrderBy(x => x)));
            Assert.AreEqual(events, JsonConvert.SerializeObject(p.Logbook.Events));
            card.Show();
            Assert.GreaterOrEqual(Row(), 0);
            Assert.AreEqual("✓", card.Bonuses[Row()], "the Tonight card still marks it paid");

            // logging the Moon again pays no second bonus
            _look.SetAim(_root.Snapshot.Moon.Horizontal);
            Assert.IsNotNull(_tc.LogNow());
            Assert.AreEqual(money, p.Money);
        }
    }
}
