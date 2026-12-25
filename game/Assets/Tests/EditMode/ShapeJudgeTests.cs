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
    /// <summary>Task 2: the shape row (a dot or a ball), its hint line and the new words.</summary>
    public class ShapeJudgeTests
    {
        private static readonly DateTime Evening = new DateTime(2026, 12, 15, 21, 0, 0);
        private static readonly DateTime WinterNight = new DateTime(2027, 1, 10, 23, 30, 0);

        private readonly List<GameObject> _gos = new List<GameObject>();
        private string _save;
        private GameRoot _root;
        private LookController _look;
        private JudgePanel _judge;
        private TelescopeController _tc;

        [SetUp]
        public void SetUp()
        {
            UiScreens.Reset();
            GuideHooks.Reset();
            _save = Path.Combine(Path.GetTempPath(), "sd_shape_" + Guid.NewGuid().ToString("N") + ".json");
        }

        [TearDown]
        public void TearDown()
        {
            UiScreens.Reset();
            GuideHooks.Reset();
            foreach (var g in _gos) if (g != null) UnityEngine.Object.DestroyImmediate(g);
            _gos.Clear();
            foreach (var f in Directory.GetFiles(Path.GetDirectoryName(_save), Path.GetFileName(_save) + "*")) File.Delete(f);
        }

        private GameObject Make(string name) { var g = new GameObject(name); _gos.Add(g); return g; }

        private void Boot(DateTime local, GameMode mode)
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
            p.JdUt = _root.CurrentLocation.LocalToJdUt(local);
            _root.RebuildSnapshot();
            _look = Make("Cam").AddComponent<LookController>();
            _judge = Make("Judge").AddComponent<JudgePanel>();
            _tc = Make("Telescope").AddComponent<TelescopeController>();
            _tc.Configure(_look, null, _judge, null);
            _tc.Root = _root;
        }

        [Test]
        public void ShapeRowHasTwoChoicesAndTheHint()
        {
            CollectionAssert.AreEqual(new[] { "A dot", "A round ball", JudgePanel.None }, JudgePanel.Shapes.Select(s => s.Label).ToArray());
            Assert.AreEqual("Zoom in. Does it grow into a ball?", JudgePanel.ShapeHint);
            var tree = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>("Assets/UI/JudgePanel.uxml");
            Assert.IsNotNull(tree);
            var root = tree.CloneTree();
            var hint = root.Q<Label>("shape-hint");
            Assert.IsNotNull(hint, "shape-hint label");
            Assert.AreEqual("", hint.text, "one source: JudgePanel.ShapeHint fills the label");
            var row = root.Q<VisualElement>("shape").parent;
            var siblings = row.parent.Children().ToList();
            Assert.AreSame(hint, siblings[siblings.IndexOf(row) + 1], "the hint sits right under the Shape row");

            // Bind fills it
            var panel = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<PanelSettings>("Assets/UI/GamePanel.asset"));
            try
            {
                var go = Make("JudgeDoc");
                var doc = go.AddComponent<UIDocument>();
                doc.panelSettings = panel;
                doc.visualTreeAsset = tree;
                go.SetActive(false);
                go.SetActive(true); // edit mode: builds the tree now
                var judge = Make("Judge").AddComponent<JudgePanel>();
                judge.Configure(doc);
                Assert.AreEqual(JudgePanel.ShapeHint, doc.rootVisualElement.Q<Label>("shape-hint").text);
            }
            finally
            {
                foreach (var g in _gos) if (g != null) UnityEngine.Object.DestroyImmediate(g);
                _gos.Clear();
                UnityEngine.Object.DestroyImmediate(panel);
            }
        }

        [Test]
        public void EasyPrefillsBallForTheMoon()
        {
            Boot(Evening, GameMode.Easy);
            _look.SetAim(_root.Snapshot.Moon.Horizontal);
            Assert.IsNotNull(_tc.LogNow());
            Assert.AreEqual(ShapeSeen.Ball, _judge.Shape);
        }

        [Test]
        public void EasyPrefillsDotForAStarAndAFarPlanet()
        {
            Boot(WinterNight, GameMode.Easy);
            var sirius = _root.Snapshot.Bodies.First(b => b.Id == Guide.SiriusId);
            _look.SetAim(sirius.Horizontal);
            Assert.IsNotNull(_tc.LogNow());
            Assert.AreEqual(ShapeSeen.Dot, _judge.Shape, "a star, naked eye");
            _judge.Done();

            var obs = new Observation
            {
                JdUt = _root.Progress.JdUt, TruePosition = new Equatorial(150, 10),
                TrueShape = VisibleShape.SmallDisc, RenderedDiscPx = 3.0,
            };
            _root.Progress.Logbook.Log("planet:mars", obs);
            _judge.Open(obs);
            Assert.AreEqual(ShapeSeen.Dot, _judge.Shape, "a planet drawn under 4 px reads as a dot");
        }

        [Test]
        public void NormalPrePicksNothing()
        {
            Boot(Evening, GameMode.Normal);
            _look.SetAim(_root.Snapshot.Moon.Horizontal);
            Assert.IsNotNull(_tc.LogNow());
            Assert.IsNull(_judge.Shape);
        }

        [Test]
        public void JudgedBallSavesAndShows()
        {
            Boot(Evening, GameMode.Normal);
            _look.SetAim(_root.Snapshot.Moon.Horizontal);
            var entry = _tc.LogNow();
            Assert.IsNotNull(entry);
            var o = entry.Observations[0];
            _judge.PickShape(ShapeSeen.Ball);
            _judge.Done();
            Assert.AreEqual(ShapeSeen.Ball, o.JudgedShape);
            Assert.IsTrue(_root.Save());
            StringAssert.Contains("\"Ball\"", File.ReadAllText(_save));
            StringAssert.Contains("Shape Ball", UiText.ClueLine(o));
            o.JudgedShape = ShapeSeen.Dot;
            StringAssert.Contains("Shape Dot", UiText.ClueLine(o));
        }

        [Test]
        public void HowToPlaySaysDotOrBall()
        {
            var page = HowToPlayScreen.Pages.First(p => p.Title == "Logging and clues");
            var text = string.Join(" ", page.Lines).ToLowerInvariant();
            StringAssert.Contains("ball", text);
            StringAssert.DoesNotContain("disc", text);
            StringAssert.Contains("Shape: zoom in. Does it grow into a ball?", string.Join("\n", page.Lines));
        }
    }
}
