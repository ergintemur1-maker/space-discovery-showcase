using System;
using System.IO;
using NUnit.Framework;
using StarDiscovery.Core;
using StarDiscovery.Game;
using StarDiscovery.Game.Sky;
using StarDiscovery.Game.Telescope;
using StarDiscovery.Game.UI;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace StarDiscovery.Tests
{
    /// <summary>Plan 6 Task 7: Algol dims in the sky (naked eye and finder) and its brightness is kept in the logbook.</summary>
    public class VariableStarRenderTests
    {
        private const string ScenePath = "Assets/Scenes/Loc_alqueva.unity";
        private static readonly VariableStar Algol = VariableStars.Algol;
        private string _previous;
        private string _save;
        private GameObject _rootGo;
        private GameRoot _root;
        private int _algol;

        [SetUp]
        public void SetUp()
        {
            _previous = EditorSceneManager.GetActiveScene().path;
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            _save = Path.Combine(Path.GetTempPath(), "sd_vars_" + Guid.NewGuid().ToString("N") + ".json");
            _rootGo = new GameObject("GameRoot");
            _rootGo.AddComponent<GameClock>();
            _root = _rootGo.AddComponent<GameRoot>();
            _root.SavePath = _save;
            _root.Boot();
            _root.Progress.LocationId = "alqueva";
            var stars = _root.Catalog.Stars;
            _algol = -1;
            for (int i = 0; i < stars.Count; i++) if (stars[i].Hr == Algol.Hr) { _algol = i; break; }
            Assert.GreaterOrEqual(_algol, 0, "Algol is in the catalogue");
        }

        [TearDown]
        public void TearDown()
        {
            if (_rootGo != null) UnityEngine.Object.DestroyImmediate(_rootGo);
            foreach (var f in Directory.GetFiles(Path.GetDirectoryName(_save), Path.GetFileName(_save) + "*")) File.Delete(f);
            if (!string.IsNullOrEmpty(_previous)) EditorSceneManager.OpenScene(_previous, OpenSceneMode.Single);
        }

        private SkySnapshot At(double jdUt)
        {
            _root.Progress.JdUt = jdUt;
            _root.RebuildSnapshot();
            return _root.Snapshot;
        }

        private SkyBody AlgolIn(SkySnapshot s) => s.Bodies[SkyModel.SolarSystemCount + _algol];

        /// <summary>A mid-eclipse of Algol on a dark night with Algol high over the Alqueva horizon.</summary>
        private double NightMinimum()
        {
            double start = _root.CurrentLocation.LocalToJdUt(new DateTime(2026, 12, 1, 12, 0, 0));
            foreach (double m in VariableStars.MinimaBetween(Algol, start, start + 200))
            {
                var s = At(m);
                var a = AlgolIn(s);
                if (s.Sun.Horizontal.AltDeg < -18.0 && s.Moon.Horizontal.AltDeg < -2.0 && a.Horizontal.AltDeg > 30.0) return m;
            }
            Assert.Fail("no dark-night minimum of Algol");
            return 0;
        }

        [Test]
        public void SkyDimsAlgol()
        {
            double min = NightMinimum();
            var sMin = At(min);
            double algolMag = AlgolIn(sMin).Magnitude;
            Assert.Greater(algolMag, 3.0, "the snapshot has Algol at its minimum");
            var rig = UnityEngine.Object.FindFirstObjectByType<SkyRig>();
            rig.Init(_root.Catalog, sMin.Location);
            var aim = new Horizontal(30.0, 180.0);
            rig.Apply(sMin, sMin.JdUt, aim);
            Assert.AreEqual(algolMag, rig.Stars.MagnitudeOf(_algol), 0.01);
            Assert.Greater(rig.Stars.MagnitudeOf(_algol), 3.0f);
            int dim = rig.Stars.CountDrawn(sMin.Location, 3.0);

            // the same sky with Algol at full light (a second field, never dimmed): one more star is drawn
            var go = new GameObject("FullField");
            try
            {
                go.AddComponent<MeshFilter>();
                go.AddComponent<MeshRenderer>();
                var full = go.AddComponent<StarFieldRenderer>();
                full.Build(_root.Catalog);
                full.Orient(sMin.JdUt, sMin.Location);
                full.SetExtinction(sMin.Location);
                Assert.AreEqual(dim + 1, full.CountDrawn(sMin.Location, 3.0), "Algol drops out of the drawn stars at the minimum");
            }
            finally { UnityEngine.Object.DestroyImmediate(go); }

            var sMax = At(min + Algol.PeriodDays / 2.0);
            rig.Apply(sMax, sMax.JdUt, aim);
            Assert.AreEqual(2.12, rig.Stars.MagnitudeOf(_algol), 0.01, "half a period later");
        }

        [Test]
        public void TelescopeViewDimsToo()
        {
            double min = NightMinimum();
            var s = At(min);
            var view = UnityEngine.Object.FindFirstObjectByType<TelescopeView>(FindObjectsInactive.Include);
            Assert.IsNotNull(view, "the scene's telescope view");
            var aim = AlgolIn(s).Horizontal;
            var finder = new ViewOptics(TelescopeMode.Finder, 6.0, 30.0, 6.0);
            view.Apply(s, _root.Catalog, s.JdUt, aim, finder, 9.0, false, false);
            Assert.AreEqual(AlgolIn(s).Magnitude, view.Stars.MagnitudeOf(_algol), 0.01);
            Assert.Greater(view.Stars.MagnitudeOf(_algol), 3.0f);
            var half = At(min + Algol.PeriodDays / 2.0);
            view.Apply(half, _root.Catalog, half.JdUt, aim, finder, 9.0, false, false);
            Assert.AreEqual(2.12, view.Stars.MagnitudeOf(_algol), 0.01);
        }

        [Test]
        public void NoUploadWhenUnchanged()
        {
            double min = NightMinimum();
            var s = At(min);
            var rig = UnityEngine.Object.FindFirstObjectByType<SkyRig>();
            rig.Init(_root.Catalog, s.Location);
            var aim = new Horizontal(30.0, 180.0);
            var stars = rig.Stars;
            int before = stars.MeshUploads;
            for (int i = 0; i < 100; i++) rig.Apply(s, s.JdUt, aim);
            Assert.LessOrEqual(stars.MeshUploads - before, 1, "one upload for the first change, none after");
            stars.ApplyVariables(s); // warm
            long mem = GC.GetAllocatedBytesForCurrentThread();
            int uploads = stars.MeshUploads;
            for (int i = 0; i < 100; i++) stars.ApplyVariables(s);
            Assert.AreEqual(0L, GC.GetAllocatedBytesForCurrentThread() - mem, "no allocation");
            Assert.AreEqual(uploads, stars.MeshUploads, "no upload");
        }

        [Test]
        public void LoggedAlgolShowsBrightness()
        {
            TelescopeTests.FocusAll(_root.Progress);
            _root.Progress.SeenFlipTip = true;
            var look = new GameObject("Cam").AddComponent<LookController>();
            var judge = new GameObject("Judge").AddComponent<JudgePanel>();
            var tc = new GameObject("Telescope").AddComponent<TelescopeController>();
            try
            {
                tc.Configure(look, null, judge, null);
                tc.Root = _root;
                double min = NightMinimum();
                var s = At(min);
                look.SetAim(AlgolIn(s).Horizontal);
                var entry = tc.LogNow();
                Assert.IsNotNull(entry, "Algol can be logged at its minimum");
                Assert.AreEqual("hr:936", entry.BodyId);
                var o = entry.Observations[0];
                Assert.IsTrue(o.Magnitude.HasValue);
                Assert.AreEqual(AlgolIn(s).Magnitude, o.Magnitude.Value, 1e-9);
                string line = UiText.Brightness(o);
                Assert.AreEqual("Brightness " + ResearchText.Mag(o.Magnitude.Value), line);
                StringAssert.StartsWith("Brightness 3.", line);
                Assert.IsNull(UiText.Brightness(new Observation { Magnitude = null }), "no value, no line");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(tc.gameObject);
                UnityEngine.Object.DestroyImmediate(judge.gameObject);
                UnityEngine.Object.DestroyImmediate(look.gameObject);
            }
        }
    }
}
