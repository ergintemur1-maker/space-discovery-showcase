using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using StarDiscovery.Core;
using StarDiscovery.Game;
using StarDiscovery.Game.Telescope;
using StarDiscovery.Game.UI;
using UnityEngine;

namespace StarDiscovery.Tests
{
    public class UiTests
    {
        private readonly List<GameObject> _gos = new List<GameObject>();
        private string _save;
        private GameRoot _root;

        private static readonly DateTime Evening = new DateTime(2026, 12, 15, 21, 0, 0);

        [SetUp]
        public void SetUp()
        {
            UiScreens.Reset();
            _save = Path.Combine(Path.GetTempPath(), "sd_ui_" + Guid.NewGuid().ToString("N") + ".json");
            var go = Make("GameRoot");
            go.AddComponent<GameClock>();
            _root = go.AddComponent<GameRoot>();
            _root.SavePath = _save;
            _root.Boot();
            _root.EnsureReady(); // edit mode: Awake did not run, so register as Instance
            _root.Progress.LocationId = "istanbul_street";
            _root.Progress.JdUt = _root.CurrentLocation.LocalToJdUt(Evening);
            _root.RebuildSnapshot();
        }

        [TearDown]
        public void TearDown()
        {
            UiScreens.Reset();
            GameRoot.ResetEntryDeleted();
            foreach (var g in _gos) if (g != null) UnityEngine.Object.DestroyImmediate(g);
            _gos.Clear();
            if (File.Exists(_save)) File.Delete(_save);
            if (File.Exists(_save + ".tmp")) File.Delete(_save + ".tmp");
            foreach (var extra in Directory.GetFiles(Path.GetDirectoryName(_save), Path.GetFileName(_save) + ".*")) File.Delete(extra);
        }

        private GameObject Make(string name) { var g = new GameObject(name); _gos.Add(g); return g; }

        // ---- dropdown contents ----

        [Test]
        public void Words_AreKnownWordsSortedThenUnknown()
        {
            var p = new PlayerProgress();
            p.KnownWords.Add("Star");
            p.KnownWords.Add("Moon");
            CollectionAssert.AreEqual(new[] { "Moon", "Star", "Unknown" }, UiText.Words(p));
            CollectionAssert.AreEqual(new[] { "Unknown" }, UiText.Words(new PlayerProgress()));
        }

        [Test]
        public void Names_NeverIncludeANameThePlayerDoesNotKnow()
        {
            var p = _root.Progress;
            var names = UiText.Names(p);
            CollectionAssert.AreEqual(new[] { "Moon", "Sun", "No name" }, names);
            foreach (var cur in _root.Content.Data.Objects)
                if (!p.KnownNames.Contains(cur.Name))
                    CollectionAssert.DoesNotContain(names, cur.Name, cur.Name + " is not known yet");
            p.KnownNames.Add("Venus");
            CollectionAssert.Contains(UiText.Names(p), "Venus");
        }

        [Test]
        public void NameHiddenForUnknown_AndReportCarriesNoName()
        {
            Assert.IsFalse(UiText.NamesVisible(Report.Unknown));
            Assert.IsTrue(UiText.NamesVisible("Planet"));
            var r = UiText.BuildReport(3, Report.Unknown, "Moon");
            Assert.AreEqual(Report.Unknown, r.Word);
            Assert.IsNull(r.Name, "hidden name is never sent");
            Assert.IsNull(UiText.BuildReport(3, "Planet", UiText.NoName).Name);
            Assert.AreEqual("Venus", UiText.BuildReport(3, "Planet", "Venus").Name);
        }

        // ---- copy ----

        [Test]
        public void VerdictCopy_MatchesTheBrief()
        {
            string Copy(Verdict v) => UiText.Verdict(new ReportResult { Verdict = v, TriesLeft = 2 });
            Assert.AreEqual("Not quite. Try again.", Copy(Verdict.Wrong));
            Assert.AreEqual("Right kind, wrong name. Try again.", Copy(Verdict.Partial));
            Assert.AreEqual("Try again tomorrow night.", Copy(Verdict.NoTriesLeft));
            Assert.AreEqual("Not enough evidence yet.", Copy(Verdict.NotEnoughEvidence));
            Assert.AreEqual("Already known.", Copy(Verdict.AlreadyKnown));
            Assert.AreEqual("A star. Logged.", Copy(Verdict.Logged));
            Assert.IsNull(Copy(Verdict.NewWord));
            Assert.IsNull(Copy(Verdict.Correct));
            Assert.IsTrue(UiText.ShowsCard(new ReportResult { Verdict = Verdict.NewWord }));
            Assert.IsTrue(UiText.ShowsCard(new ReportResult { Verdict = Verdict.Correct }));
            Assert.IsFalse(UiText.ShowsCard(new ReportResult { Verdict = Verdict.Wrong }));
        }

        [Test]
        public void EntryTitle_HidesTheNameUntilDiscovered()
        {
            var e = new LogEntry { Number = 1, BodyId = "moon" };
            Assert.AreEqual("Object #1", UiText.EntryTitle(e, _root.Progress, _root.Content));
            _root.Progress.Discovered.Add("moon");
            Assert.AreEqual("Object #1 — Moon", UiText.EntryTitle(e, _root.Progress, _root.Content));
        }

        [Test]
        public void LocalStamp_UsesTheLocationOffsetAndTheBriefFormat()
        {
            Assert.AreEqual("Tue 15 Dec 21:00", UiText.LocalStamp(_root.CurrentLocation.JdUtToLocal(_root.Progress.JdUt)));
        }

        // ---- hub ----

        [Test]
        public void Hub_PlaceholderIdsSaySoon_AndRegisteredScreensOpen()
        {
            string notice = null;
            Action<string> on = s => notice = s;
            UiScreens.Notice += on;
            try
            {
                Assert.IsFalse(UiScreens.Open("chart"));
                Assert.AreEqual("Soon.", notice);
                notice = null;
                Assert.IsFalse(UiScreens.Open("encyclopedia:moon"));
                Assert.AreEqual("Soon.", notice);
            }
            finally { UiScreens.Notice -= on; }

            var card = Make("Card").AddComponent<CongratsCard>();
            UiScreens.Register(CongratsCard.Id, card);
            Assert.IsFalse(UiScreens.AnyOpen);
            card.Show("Title", "Line", "moon");
            Assert.IsTrue(UiScreens.AnyOpen);
            Assert.IsTrue(UiScreens.HandleKeys(true, false), "Esc closes the top screen");
            Assert.IsFalse(card.IsOpen);
            Assert.IsFalse(UiScreens.AnyOpen);
        }

        [Test]
        public void Hub_BTogglesTheLogbook_AndStandsDownWhileJudgeIsOpen()
        {
            var book = Make("Logbook").AddComponent<LogbookScreen>();
            UiScreens.Register(LogbookScreen.Id, book);
            Assert.IsTrue(UiScreens.HandleKeys(false, true));
            Assert.IsTrue(book.IsOpen);
            Assert.IsTrue(UiScreens.AnyOpen);
            Assert.IsTrue(UiScreens.HandleKeys(false, true));
            Assert.IsFalse(book.IsOpen);
        }

        // ---- the Moon logged and reported end to end (no UI documents) ----

        [Test]
        public void ReportUnknown_OnTheMoon_GivesTheCongratsCardAndFiftyMoney()
        {
            var look = Make("Cam").AddComponent<LookController>();
            var judge = Make("Judge").AddComponent<JudgePanel>();
            var tc = Make("Telescope").AddComponent<TelescopeController>();
            tc.Configure(look, null, judge, null);
            tc.Root = _root;
            var book = Make("Logbook").AddComponent<LogbookScreen>();
            var card = Make("Card").AddComponent<CongratsCard>();
            var report = Make("Report").AddComponent<ReportScreen>();
            report.Configure(null, card);
            UiScreens.Register(LogbookScreen.Id, book);
            UiScreens.Register(CongratsCard.Id, card);
            UiScreens.Register(ReportScreen.Id, report);

            look.SetAim(_root.Snapshot.Moon.Horizontal);
            var entry = tc.LogNow();
            Assert.IsNotNull(entry);
            Assert.IsTrue(UiScreens.AnyOpen, "judge open blocks look and slew");
            var o = entry.Observations[0];
            judge.PickColour(ColorClue.White);
            judge.PickTwinkle(TwinkleClue.No);
            judge.PickShape(ShapeSeen.Ball);
            judge.Done();
            Assert.IsFalse(UiScreens.AnyOpen);

            Assert.IsTrue(UiScreens.Open("report:1"));
            Assert.IsTrue(report.IsOpen);
            Assert.IsTrue(UiScreens.AnyOpen);
            CollectionAssert.AreEqual(new[] { "Unknown" }, report.WordChoices);
            Assert.IsFalse(report.NameRowVisible);
            report.SelectWord("Moon"); // not a choice yet: ignored
            Assert.AreEqual("Unknown", report.Word);
            var result = report.Submit();

            Assert.AreEqual(Verdict.NewWord, result.Verdict);
            Assert.AreEqual("Congrats! You discovered the Moon", card.Title);
            Assert.IsTrue(card.IsOpen);
            Assert.IsFalse(report.IsOpen);
            Assert.AreEqual("moon", card.ArticleId);
            Assert.AreEqual(50 + Tonight.MoonBonus, _root.Progress.Money, "the word, and the Moon's Tonight bonus for the log (Plan 6)");
            Assert.IsTrue(_root.Progress.KnownWords.Contains("Moon"));
            Debug.Log($"Card: '{card.Title}' / '{card.Line}' article {card.ArticleId}; money {_root.Progress.Money}");

            // Moon is now a known word, so the next report offers it.
            Assert.IsTrue(UiText.Words(_root.Progress).Contains("Moon"));
        }

        [Test]
        public void Report_BadEntry_ShowsCantReportNotTheException()
        {
            var report = Make("Report").AddComponent<ReportScreen>();
            report.OpenFor(99);
            Assert.IsFalse(report.IsOpen, "no such entry: the report stays closed");
            // the entry going under an open report (without the delete event): Submit says so, never throws
            var e = _root.Progress.Logbook.Log("moon", new Observation { JdUt = _root.Progress.JdUt, TruePosition = new Equatorial(10, 5) });
            report.OpenFor(e.Number);
            Assert.IsTrue(report.IsOpen);
            Assert.IsTrue(_root.Progress.Logbook.Delete(e.Number));
            UnityEngine.TestTools.LogAssert.Expect(LogType.Exception, new System.Text.RegularExpressions.Regex("No logbook entry"));
            Assert.IsNull(report.Submit());
            Assert.AreEqual("Can't report that.", report.Message);
        }

        [TestCase("Assets/Scenes/Loc_istanbul_street.unity")]
        [TestCase("Assets/Scenes/Loc_alqueva.unity")]
        public void LocationScene_HasOneTelescopeHud_OneGameHud_AndWiredController(string path)
        {
            var scene = UnityEditor.SceneManagement.EditorSceneManager.OpenScene(path, UnityEditor.SceneManagement.OpenSceneMode.Additive);
            try
            {
                int telescopeHuds = 0, gameHuds = 0;
                TelescopeController controller = null;
                foreach (var go in scene.GetRootGameObjects())
                {
                    telescopeHuds += go.GetComponentsInChildren<TelescopeHud>(true).Length;
                    gameHuds += go.GetComponentsInChildren<Hud>(true).Length;
                    if (controller == null) controller = go.GetComponentInChildren<TelescopeController>(true);
                }
                Assert.AreEqual(1, telescopeHuds, "TelescopeHud");
                Assert.AreEqual(1, gameHuds, "Hud (GameHud)");
                Assert.IsNotNull(controller);
                var wired = new UnityEditor.SerializedObject(controller).FindProperty("hud").objectReferenceValue;
                Assert.IsNotNull(wired, "TelescopeController.hud assigned");
                Assert.IsInstanceOf<TelescopeHud>(wired);
            }
            finally { UnityEditor.SceneManagement.EditorSceneManager.CloseScene(scene, true); }
        }
    }
}
