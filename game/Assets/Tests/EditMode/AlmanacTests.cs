using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using StarDiscovery.Core;
using StarDiscovery.Game;
using StarDiscovery.Game.UI;
using UnityEngine;
using UnityEngine.UIElements;

namespace StarDiscovery.Tests
{
    /// <summary>Plan 3 Task 2: the date in the HUD, jump to date (forward only), the Almanac book.</summary>
    public class AlmanacTests
    {
        private readonly List<GameObject> _gos = new List<GameObject>();
        private string _save;
        private GameRoot _root;

        private static readonly DateTime Evening = new DateTime(2026, 12, 15, 21, 0, 0);

        // Written before Plan 3: no almanac, no Live sky fields.
        private const string OldSave = "{\"Money\":350,\"Reputation\":2,\"KnownWords\":[\"Moon\"],\"KnownNames\":[\"Sun\",\"Moon\"],\"Discovered\":[\"moon\"],"
            + "\"Owned\":[\"istanbul_street\",\"scope_50\",\"ep_25\",\"ep_10\"],\"LocationId\":\"istanbul_street\",\"TelescopeId\":\"scope_50\","
            + "\"EyepieceId\":\"ep_25\",\"SolarFilterOn\":false,\"Logbook\":{\"Entries\":[]},\"JdUt\":2461390.25,\"TutorialStep\":6,"
            + "\"ChartCentre\":null,\"Focus\":{},\"SeenFlipTip\":true}";

        [SetUp]
        public void SetUp()
        {
            UiScreens.Reset();
            _save = Path.Combine(Path.GetTempPath(), "sd_alm_" + Guid.NewGuid().ToString("N") + ".json");
        }

        private void Boot(string saveJson = null)
        {
            if (saveJson != null) File.WriteAllText(_save, saveJson);
            var go = Make("GameRoot");
            go.AddComponent<GameClock>();
            _root = go.AddComponent<GameRoot>();
            _root.SavePath = _save;
            _root.Boot();
            _root.EnsureReady();
            if (saveJson == null)
            {
                _root.Progress.LocationId = "istanbul_street";
                _root.Progress.JdUt = _root.CurrentLocation.LocalToJdUt(Evening);
                _root.RebuildSnapshot();
            }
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

        private Hud MakeHud() { var h = Make("Hud").AddComponent<Hud>(); h.Refresh(); return h; }

        private AlmanacScreen MakeAlmanac()
        {
            var a = Make("Almanac").AddComponent<AlmanacScreen>();
            UiScreens.Register(AlmanacScreen.Id, a); // edit mode: OnEnable did not run
            return a;
        }

        [Test]
        public void HudShowsDate()
        {
            Boot();
            var hud = MakeHud();
            Assert.AreEqual("15 Dec 2026  21:00", hud.TimeText);
            Assert.AreEqual("15 Dec 2026  21:00", UiText.DateStamp(Evening));
            for (int i = 0; i < 4; i++) _root.Clock.AdvanceHours(1); // past midnight: the date turns over
            hud.Refresh();
            Assert.AreEqual("16 Dec 2026  01:00", hud.TimeText);
            Assert.AreEqual("Tue 15 Dec 21:00", UiText.LocalStamp(Evening), "the logbook keeps its own stamp");
            Assert.AreEqual("16 Dec 2026  01:00", UiText.DateStamp(new DateTime(2026, 12, 16, 0, 59, 59, 999)), "rounded to the second");
            Assert.AreEqual("16 Dec 2026  00:59", UiText.DateStamp(new DateTime(2026, 12, 16, 0, 59, 59, 0)));
        }

        [Test]
        public void JumpTo_IsForwardOnly()
        {
            Boot();
            var clock = _root.Clock;
            double now = clock.JdUt;
            Assert.IsFalse(clock.JumpTo(now - 10), "never back");
            Assert.IsFalse(clock.JumpTo(now), "not to now");
            Assert.IsFalse(clock.JumpTo(double.NaN));
            Assert.AreEqual(now, clock.JdUt);
            Assert.AreEqual(now, _root.Snapshot.JdUt);

            double later = AstroTime.JulianDay(new DateTime(2027, 8, 2, 8, 0, 0, DateTimeKind.Utc));
            Assert.IsTrue(clock.JumpTo(later));
            Assert.AreEqual(later, _root.Progress.JdUt);
            Assert.AreEqual(later, _root.Snapshot.JdUt, "the sky is rebuilt at once");
            Assert.Greater(_root.Snapshot.Sun.Horizontal.AltDeg, 20, "morning sky of 2 Aug 2027, not December's evening");
        }

        [Test]
        public void AlmanacNeedsTheBook()
        {
            Boot();
            var p = _root.Progress;
            var hud = MakeHud();
            var alm = MakeAlmanac();
            Assert.IsFalse(hud.AlmanacVisible, "no book, no button");
            UiScreens.Open(AlmanacScreen.Id);
            Assert.IsFalse(alm.IsOpen, "no book, no almanac");

            var item = _root.Content.Item(Hud.AlmanacItemId);
            Assert.AreEqual("Almanac", item.Name);
            Assert.AreEqual(ItemKind.Book, item.Kind);
            Assert.AreEqual(300, item.Price);
            p.Money = 400;
            Assert.AreEqual(BuyResult.Ok, Shop.Buy(Hud.AlmanacItemId, p, _root.Content));
            hud.Refresh();
            Assert.IsTrue(hud.AlmanacVisible);

            UiScreens.Open(AlmanacScreen.Id);
            Assert.IsTrue(alm.IsOpen);
            Assert.AreEqual(AlmanacScreen.Id, UiScreens.Top);
            // From the Galata street, 15 Dec 2026: the partial solar eclipse of 2 Aug 2027 is in the list (Sun high in the south).
            var sun = alm.Entries.Single(e => e.Title == "Partial solar eclipse");
            Assert.AreEqual("2 Aug 2027  11:27–13:51", sun.Line);
            foreach (var e in alm.Entries)
            {
                Assert.Greater(e.EndJdUt, p.JdUt);
                Assert.LessOrEqual(e.Title.Split(' ').Length, 3, e.Title);
            }
            int i = alm.Entries.ToList().IndexOf(sun);
            Assert.AreEqual(AlmanacScreen.GoText, AlmanacScreen.Action(sun, p.JdUt));
            Assert.AreEqual("Wait until", AlmanacScreen.GoText, "Plan 6: the old Go, relabelled");

            Assert.IsTrue(alm.Go(i));
            // Wait until aims 30 min before it can be logged: 1 % of the Sun covered, a few minutes after first contact.
            Assert.That(sun.LogJdUt - sun.JdUt, Is.InRange(1.0 / 1440.0, 10.0 / 1440.0), "loggable a few minutes in");
            Assert.AreEqual(sun.LogJdUt - 30.0 / 1440.0, p.JdUt, 1e-9, "30 min before it can be logged");
            Assert.AreEqual(p.JdUt, _root.Snapshot.JdUt);
            Assert.IsFalse(alm.IsOpen, "closes to show the sky");
            Assert.AreEqual("2 Aug 2027  11:00", hud.TimeTextAfterRefresh());

            // open again 30 min before: it now says Soon, and Wait until does nothing (never back)
            UiScreens.Open(AlmanacScreen.Id);
            var again = alm.Entries.First(e => e.Title == "Partial solar eclipse");
            Assert.AreEqual(AlmanacScreen.SoonText, AlmanacScreen.Action(again, p.JdUt));
            double before = p.JdUt;
            Assert.IsFalse(alm.Go(alm.Entries.ToList().IndexOf(again)));
            Assert.AreEqual(before, p.JdUt);
            Assert.AreEqual(AlmanacScreen.NowText, AlmanacScreen.Action(again, again.JdUt + 0.01));
        }

        [Test]
        public void OldSaveLoadsWithoutPlan3Fields()
        {
            Boot(OldSave);
            var p = _root.Progress;
            Assert.AreEqual(350, p.Money, "the old save is loaded, not replaced");
            Assert.AreEqual(2461390.25, p.JdUt);
            Assert.AreEqual(6, p.TutorialStep);
            Assert.IsFalse(File.Exists(_save + ".corrupt-1"), "not set aside");
            var hud = MakeHud();
            Assert.AreEqual("15 Dec 2026  21:00", hud.TimeText, "the save's time (2026-12-15 18:00 UT)");
            Assert.IsFalse(hud.AlmanacVisible);
            var alm = MakeAlmanac();
            UiScreens.Open(AlmanacScreen.Id);
            Assert.IsFalse(alm.IsOpen);
            Assert.IsTrue(_root.Save());
            Assert.AreEqual(350, SaveGame.FromJson(File.ReadAllText(_save)).Money);
        }

        [TestCase("Assets/Scenes/Loc_istanbul_street.unity")]
        [TestCase("Assets/Scenes/Loc_alqueva.unity")]
        public void LocationScene_HasTheAlmanacScreenAndButton(string path)
        {
            var scene = UnityEditor.SceneManagement.EditorSceneManager.OpenScene(path, UnityEditor.SceneManagement.OpenSceneMode.Additive);
            try
            {
                var screens = scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<AlmanacScreen>(true)).ToList();
                Assert.AreEqual(1, screens.Count);
                var doc = screens[0].GetComponent<UIDocument>();
                Assert.IsNotNull(doc);
                Assert.AreEqual("Almanac", doc.visualTreeAsset.name);
                var tree = doc.visualTreeAsset.CloneTree();
                Assert.IsNotNull(tree.Q<VisualElement>("almanac-root"));
                Assert.IsNotNull(tree.Q<ScrollView>("list"));
                var hud = scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Hud>(true)).Single();
                Assert.IsNotNull(hud.GetComponent<UIDocument>().visualTreeAsset.CloneTree().Q<Button>("almanac"));
            }
            finally { UnityEditor.SceneManagement.EditorSceneManager.CloseScene(scene, true); }
        }
    }

    internal static class HudTestExt
    {
        public static string TimeTextAfterRefresh(this Hud h) { h.Refresh(); return h.TimeText; }
    }
}
