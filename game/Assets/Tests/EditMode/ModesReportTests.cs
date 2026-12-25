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
using UnityEngine.UIElements;

namespace StarDiscovery.Tests
{
    /// <summary>Plan 5 Task 7: free wrong guesses, Easy pre-filled reports and clues, dollars, the Modes page. Temp saves only.</summary>
    public class ModesReportTests
    {
        private readonly List<GameObject> _gos = new List<GameObject>();
        private readonly List<UnityEngine.Object> _assets = new List<UnityEngine.Object>();
        private string _save;
        private GameRoot _root;

        [SetUp]
        public void SetUp()
        {
            UiScreens.Reset();
            GuideHooks.Reset();
            _save = Path.Combine(Path.GetTempPath(), "sd_modes_" + Guid.NewGuid().ToString("N") + ".json");
        }

        [TearDown]
        public void TearDown()
        {
            UiScreens.Reset();
            GuideHooks.Reset();
            foreach (var g in _gos) if (g != null) UnityEngine.Object.DestroyImmediate(g);
            _gos.Clear();
            foreach (var a in _assets) if (a != null) UnityEngine.Object.DestroyImmediate(a);
            _assets.Clear();
            foreach (var f in Directory.GetFiles(Path.GetDirectoryName(_save), Path.GetFileName(_save) + "*")) File.Delete(f);
        }

        private GameObject Make(string name) { var g = new GameObject(name); _gos.Add(g); return g; }

        private void Boot()
        {
            var go = Make("GameRoot");
            go.AddComponent<GameClock>();
            _root = go.AddComponent<GameRoot>();
            _root.SavePath = _save;
            _root.Boot();
            _root.EnsureReady();
            _root.Progress.LocationId = "istanbul_street";
            _root.Progress.JdUt = _root.CurrentLocation.LocalToJdUt(new DateTime(2026, 12, 15, 21, 0, 0));
            _root.RebuildSnapshot();
        }

        private LogEntry LogMars(string locationId = "istanbul_street", string bodyId = "planet:mars") =>
            _root.Progress.Logbook.Log(bodyId, new Observation
            {
                JdUt = _root.Progress.JdUt, LocationId = locationId, BodyType = BodyType.Planet, TruePosition = new Equatorial(150, 10),
            });

        private ReportScreen MakeReport()
        {
            var report = Make("Report").AddComponent<ReportScreen>();
            report.Configure(null, Make("Card").AddComponent<CongratsCard>());
            return report;
        }

        [Test]
        public void VerdictLines()
        {
            Assert.AreEqual("Not quite. Try again.", UiText.Verdict(new ReportResult { Verdict = Verdict.Wrong, TriesLeft = 2 }));
            Assert.AreEqual("Right kind, wrong name. Try again.", UiText.Verdict(new ReportResult { Verdict = Verdict.Partial, TriesLeft = 1 }));
            Assert.AreEqual("Try again tomorrow night.", UiText.Verdict(new ReportResult { Verdict = Verdict.NoTriesLeft }));
            Assert.AreEqual("Try again tomorrow night.", UiText.Verdict(new ReportResult { Verdict = Verdict.Wrong, TriesLeft = 0 }), "the third miss");
            Assert.AreEqual("Try again tomorrow night.", UiText.Verdict(new ReportResult { Verdict = Verdict.Partial, TriesLeft = 0 }), "the third miss");
        }

        [Test]
        public void MoneyLabelsUseDollars()
        {
            Boot();
            _root.Progress.Money = 1400;
            var hud = Make("Hud").AddComponent<Hud>();
            hud.Refresh();
            Assert.AreEqual("$1,400", hud.MoneyText);

            var panel = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<PanelSettings>("Assets/UI/GamePanel.asset"));
            _assets.Add(panel);
            var go = Make("ShopDoc");
            var doc = go.AddComponent<UIDocument>();
            doc.panelSettings = panel;
            doc.visualTreeAsset = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>("Assets/UI/Shop.uxml");
            go.SetActive(false);
            go.SetActive(true);
            var shop = Make("Shop").AddComponent<ShopScreen>();
            shop.Configure(doc);
            shop.Open(null);
            Assert.AreEqual("$1,400", shop.MoneyText);
            var prices = new List<string>();
            doc.rootVisualElement.Query<Label>(className: "shop-price").ForEach(l => prices.Add(l.text));
            CollectionAssert.Contains(prices, "$120", "the solar filter's price");
            foreach (var t in prices) StringAssert.StartsWith("$", t);
        }

        [Test]
        public void WrongReportKeepsMoney()
        {
            Boot();
            var p = _root.Progress;
            p.Money = 30;
            p.KnownWords.Add("Star");
            int rep = p.Reputation;
            var e = LogMars();
            var screen = MakeReport();
            screen.OpenFor(e.Number);
            screen.SelectWord("Star");
            var r = screen.Submit();
            Assert.AreEqual(Verdict.Wrong, r.Verdict);
            Assert.AreEqual(30, p.Money);
            Assert.AreEqual(rep, p.Reputation);
            Assert.AreEqual("Not quite. Try again.", screen.Message);
        }

        [Test]
        public void ReportTriesFollowEntryNight()
        {
            Boot();
            var p = _root.Progress;
            p.KnownWords.Add("Star");
            foreach (var where in new[] { "istanbul_street", LiveSky.LocationId })
            {
                // a body of its own, so the Live-only entry is not the career one
                var e = LogMars(where, where == LiveSky.LocationId ? "planet:venus" : "planet:mars");
                for (int i = 0; i < 3; i++)
                {
                    var r = _root.SubmitReport(new Report { EntryNumber = e.Number, Word = "Star" });
                    Assert.AreEqual(Verdict.Wrong, r.Verdict, where + " try " + i);
                    Assert.AreEqual(2 - i, r.TriesLeft);
                }
                Assert.AreEqual(_root.Live.ChartNight(e), e.ReportMissNight, "the entry's own night is the one used: " + where);
                var fourth = _root.SubmitReport(new Report { EntryNumber = e.Number, Word = "Star" });
                Assert.AreEqual(Verdict.NoTriesLeft, fourth.Verdict);
                Assert.AreEqual("Try again tomorrow night.", UiText.Verdict(fourth));
            }
        }

        [Test]
        public void EasyReportOpensWithAnswer()
        {
            Boot();
            var p = _root.Progress;
            ModeRules.SetMode(p, GameMode.Easy);
            var e = LogMars();
            var screen = MakeReport();
            screen.OpenFor(e.Number);
            Assert.AreEqual(Report.Unknown, screen.Word, "Planet not known yet");
            Assert.AreEqual(UiText.NoName, screen.NameChoice);
            screen.Close();

            p.KnownWords.Add("Planet");
            screen.OpenFor(e.Number);
            Assert.AreEqual("Planet", screen.Word);
            Assert.AreEqual("Mars", screen.NameChoice);
            int money = p.Money;
            var r = screen.Submit();
            Assert.AreEqual(Verdict.Correct, r.Verdict);
            Assert.AreEqual(money + 75, p.Money, "Easy pays half");
        }

        [Test]
        public void NormalReportOpensAsToday()
        {
            Boot();
            _root.Progress.KnownWords.Add("Planet");
            var e = LogMars();
            var screen = MakeReport();
            screen.OpenFor(e.Number);
            Assert.AreEqual(Report.Unknown, screen.Word);
            Assert.AreEqual("No name", screen.NameChoice);
        }

        [Test]
        public void EasyJudgePanelPrefilled()
        {
            Boot();
            var p = _root.Progress;
            var e = LogMars();
            var o = e.Observations[0];
            var judge = Make("Judge").AddComponent<JudgePanel>();
            judge.Open(o);
            Assert.IsNull(judge.Colour);
            Assert.IsNull(judge.Twinkle);
            Assert.IsNull(judge.Shape);
            judge.Done();

            ModeRules.SetMode(p, GameMode.Easy);
            var t = EasyMode.TrueClues(o, _root.Content, "planet:mars");
            judge.Open(o);
            Assert.AreEqual(t.Colour, judge.Colour);
            Assert.AreEqual(t.Twinkle, judge.Twinkle);
            Assert.AreEqual(t.Shape, judge.Shape);
            judge.PickColour(ColorClue.Blue); // the player can still change them
            Assert.AreEqual(ColorClue.Blue, judge.Colour);
        }

        [Test]
        public void HowToPlayModesPage()
        {
            var modes = HowToPlayScreen.Pages.First(pg => pg.Title == "Modes");
            CollectionAssert.AreEqual(new[]
            {
                "Easy: the game tells you what you see.", "Normal: hints help you work it out.", "Hard: no hints.",
                "Easy pays half.", "Change it in the menu.",
            }, modes.Lines);
            var reports = HowToPlayScreen.Pages.First(pg => pg.Title == "Reports and words");
            CollectionAssert.Contains(reports.Lines, "Wrong guesses cost nothing.");
        }
    }
}
