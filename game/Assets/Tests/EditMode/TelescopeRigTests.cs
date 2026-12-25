using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using StarDiscovery.Core;
using StarDiscovery.Game;
using StarDiscovery.Game.Locations;
using StarDiscovery.Game.Sky;
using StarDiscovery.Game.Telescope;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace StarDiscovery.Tests
{
    /// <summary>
    /// The 3D telescope beside the player (Plan 2b Tasks 4-5), in the saved location scenes: where it stands, how the
    /// tube follows the aim, which parts show, which cameras see it, that it never hides the start night's targets, and
    /// that buying the 80 mm swaps its model in.
    /// </summary>
    public class TelescopeRigTests
    {
        private string _previous;
        private readonly List<GameObject> _gos = new List<GameObject>();
        private string _save;

        [SetUp]
        public void SetUp() { _previous = EditorSceneManager.GetActiveScene().path; }

        [TearDown]
        public void TearDown()
        {
            foreach (var g in _gos) if (g != null) UnityEngine.Object.DestroyImmediate(g);
            _gos.Clear();
            if (_save != null)
                foreach (var f in Directory.GetFiles(Path.GetDirectoryName(_save), Path.GetFileName(_save) + "*")) File.Delete(f);
            _save = null;
            // Reopening discards what the tests turned or placed: the saved scenes stay as the setup left them.
            if (!string.IsNullOrEmpty(_previous)) EditorSceneManager.OpenScene(_previous, OpenSceneMode.Single);
        }

        private static int GlbRenderers(string glb) =>
            UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(glb).GetComponentsInChildren<Renderer>(true).Length;

        /// <summary>Renderers of every model the rig holds (50 mm and 80 mm).</summary>
        private static int RigRenderers()
        {
            int n = 0;
            foreach (var m in StarDiscovery.EditorTools.SceneSetup.RigModels) n += GlbRenderers(m.glb);
            return n;
        }

        private static ContentDb Content() => ContentDb.FromJson(Resources.Load<TextAsset>("Data/content").text);

        private static TelescopeRig Open(string locId)
        {
            EditorSceneManager.OpenScene("Assets/Scenes/Loc_" + locId + ".unity", OpenSceneMode.Single);
            var rig = UnityEngine.Object.FindFirstObjectByType<TelescopeRig>(FindObjectsInactive.Include);
            Assert.IsNotNull(rig, "TelescopeRig in Loc_" + locId + " (run Star Discovery/Set Up Telescope Rig In Location Scenes)");
            return rig;
        }

        private static void Settle(TelescopeRig rig)
        {
            for (int i = 0; i < 1000; i++) rig.Tick(0.02f); // 20 s: any turn at <= 60 deg/s is over
        }

        [TestCase("istanbul_street")]
        [TestCase("alqueva")]
        public void RigSpawnsAtStand(string locId)
        {
            var rig = Open(locId);
            var loc = Content().Location(locId);
            Assert.IsNotNull(loc.ScopeStand, "content ScopeStand");
            var lr = UnityEngine.Object.FindFirstObjectByType<LocationRig>();
            Vector3 eye = lr.EyePosition;
            var (east, north) = loc.ScopeStand.OffsetEastNorth();
            var expected = new Vector3(eye.x + (float)east, lr.StandingPoint.position.y, eye.z + (float)north);
            Assert.Less(Vector3.Distance(expected, rig.transform.position), 0.01f, "saved scene: tripod centre on the ground at the stand");
            rig.Place();
            Assert.Less(Vector3.Distance(expected, rig.transform.position), 0.01f, "Place() from content");
            Assert.AreEqual(Quaternion.identity, rig.transform.rotation, "unturned: the leg gap faces the player");
            Assert.AreEqual(expected.y + 1.10f, rig.Mount.position.y, 0.01f, "tripod head 1.10 m up");
            Assert.Less(Vector3.Distance(lr.TelescopeStand.position, expected), 0.01f, "LocationRig.TelescopeStand agrees");
            Assert.AreEqual("scope_50", rig.ShownTelescopeId);
            Assert.IsTrue(rig.Show("scope_80"), "the rig holds the 80 mm too");
            Assert.AreEqual(expected.y + 1.15f, rig.Mount.position.y, 0.01f, "80 mm: tripod head 1.15 m up");
            Assert.Less(Vector3.Distance(new Vector3(expected.x, 0f, expected.z), new Vector3(rig.Mount.position.x, 0f, rig.Mount.position.z)), 0.01f,
                "80 mm: over the same stand");
        }

        [Test]
        public void TubeFollowsAim()
        {
            var rig = Open("istanbul_street");
            rig.Show("scope_50");
            rig.PointAt(new Horizontal(0.0, 0.0));
            rig.Settle();
            Vector3 before = rig.TubeForward;
            rig.PointAt(new Horizontal(30.0, 200.0));
            rig.Tick(0.1f);
            Assert.LessOrEqual(Vector3.Angle(before, rig.TubeForward), 6.0f + 0.01f, "turns at most 60 deg/s");
            Assert.Greater(Vector3.Angle(before, rig.TubeForward), 0.5f, "but does turn");
            Settle(rig);
            Assert.Less(Vector3.Angle(RooflineMesh.Dir(200f, 30f), rig.TubeForward), 0.5f, "tube along alt 30 az 200");

            // Through north (az 350 -> 10 is a 20 deg turn, not 340) and the altitude limits.
            rig.PointAt(new Horizontal(20.0, 350.0)); rig.Settle();
            rig.PointAt(new Horizontal(20.0, 10.0)); rig.Tick(0.1f);
            Assert.Less(Vector3.Angle(RooflineMesh.Dir(10f, 20f), rig.TubeForward), 18.0f, "short way round: closer after a step");
            Settle(rig);
            Assert.Less(Vector3.Angle(RooflineMesh.Dir(10f, 20f), rig.TubeForward), 0.5f, "arrives");
            rig.PointAt(new Horizontal(89.9, 90.0)); Settle(rig);
            Assert.Less(Vector3.Angle(RooflineMesh.Dir(90f, 88f), rig.TubeForward), 0.5f, "clamped at 88");
            rig.PointAt(new Horizontal(-30.0, 90.0)); Settle(rig);
            Assert.Less(Vector3.Angle(RooflineMesh.Dir(90f, -5f), rig.TubeForward), 0.5f, "clamped at -5");
        }

        [Test]
        public void OnlyCurrentEyepieceVisible()
        {
            var rig = Open("istanbul_street");
            AssertOnlyEyepiece(rig, "ep_25"); // as saved: the GLB brings all three in active
            foreach (var id in new[] { "ep_10", "ep_6", "ep_25" })
            {
                rig.SetEyepiece(id);
                AssertOnlyEyepiece(rig, id);
            }
            rig.SetEyepiece(null);
            AssertOnlyEyepiece(rig, null);
        }

        /// <summary>Only that eyepiece shows, in the model on show (the hidden models show nothing).</summary>
        private static void AssertOnlyEyepiece(TelescopeRig rig, string id)
        {
            foreach (var t in rig.GetComponentsInChildren<Transform>(true))
                if (t.name.StartsWith(TelescopeRig.EyepiecePrefix, StringComparison.Ordinal))
                    Assert.AreEqual(id != null && t.name == TelescopeRig.EyepiecePrefix + id && ModelRoot(rig, t).gameObject.activeSelf,
                        t.gameObject.activeInHierarchy, ModelRoot(rig, t).name + "/" + t.name + " with " + id);
        }

        /// <summary>The model (a child of the rig) that t belongs to.</summary>
        private static Transform ModelRoot(TelescopeRig rig, Transform t)
        {
            while (t.parent != null && t.parent != rig.transform) t = t.parent;
            return t;
        }

        [Test]
        public void SolarFilmShownWithFilter()
        {
            var rig = Open("istanbul_street");
            var film = Find(rig.Mount, TelescopeRig.SolarFilmName);
            Assert.IsNotNull(film, "SolarFilm");
            Assert.IsFalse(film.gameObject.activeInHierarchy, "saved without the filter");
            rig.SetFilter(true);
            Assert.IsTrue(film.gameObject.activeInHierarchy, "filter on");
            rig.SetFilter(false);
            Assert.IsFalse(film.gameObject.activeInHierarchy, "filter off");
        }

        /// <summary>
        /// Fix wave: only the big parts cast shadows (tripod with legs, tray and pier; mount head; tube; dew shield;
        /// focuser body), on both scopes in both scenes; the small ones (knobs, eyepieces, finder and bracket,
        /// diagonal, objective, film, slow-motion cable) do not. Every part is one or the other, by name.
        /// </summary>
        [TestCase("istanbul_street")]
        [TestCase("alqueva")]
        public void OnlyTheBigPartsCastShadows(string locId)
        {
            var rig = Open(locId);
            var casters = StarDiscovery.EditorTools.SceneSetup.RigShadowCasters;
            CollectionAssert.AreEquivalent(new[] { "Tripod", "AzPivot", "AltPivot", "Tube", "DewShield", "Focuser" }, casters);
            var expectOff = new[] { "FocusKnobL", "FocusKnobR", "Eyepiece_ep_6", "Eyepiece_ep_10", "Eyepiece_ep_25", "Finder",
                "FinderBracket", "Diagonal", "Objective", "SolarFilm", "SlowMotion" };
            foreach (var (scopeId, _) in StarDiscovery.EditorTools.SceneSetup.RigModels)
            {
                var model = rig.transform.Find(scopeId);
                Assert.IsNotNull(model, scopeId);
                var seen = new HashSet<string>();
                long on = 0, off = 0;
                foreach (var r in model.GetComponentsInChildren<Renderer>(true))
                {
                    seen.Add(r.name);
                    bool caster = Array.IndexOf(casters, r.name) >= 0;
                    Assert.IsTrue(caster || Array.IndexOf(expectOff, r.name) >= 0, scopeId + " " + r.name + ": a part on neither list");
                    Assert.AreEqual(caster ? ShadowCastingMode.On : ShadowCastingMode.Off, r.shadowCastingMode, scopeId + " " + r.name);
                    int tris = r.GetComponent<MeshFilter>().sharedMesh.triangles.Length / 3;
                    if (caster) on += tris; else off += tris;
                }
                foreach (var n in casters) Assert.IsTrue(seen.Contains(n), scopeId + " has a " + n);
                foreach (var n in expectOff) Assert.IsTrue(seen.Contains(n), scopeId + " has a " + n);
                TestContext.WriteLine(scopeId + ": shadow-pass triangles " + on + " cast, " + off + " no longer cast (all parts, all eyepieces)");
                Assert.Greater(off, on * 0.5, scopeId + ": the small parts are a large share of the triangles");
            }
        }

        [TestCase("istanbul_street", true)]
        [TestCase("alqueva", false)]
        public void CulledByTelescopeCameras(string locId, bool panorama)
        {
            var rig = Open(locId);
            int fg = LayerMask.NameToLayer(ViewLayers.Foreground);
            Assert.GreaterOrEqual(fg, 0, "Foreground layer");
            int bit = 1 << fg;
            var renderers = rig.GetComponentsInChildren<Renderer>(true);
            Assert.AreEqual(RigRenderers(), renderers.Length, "every part of both models");
            foreach (var r in renderers)
            {
                Assert.AreEqual(fg, r.gameObject.layer, r.name + " on Foreground");
                bool caster = Array.IndexOf(StarDiscovery.EditorTools.SceneSetup.RigShadowCasters, r.name) >= 0;
                Assert.AreEqual(caster ? ShadowCastingMode.On : ShadowCastingMode.Off, r.shadowCastingMode, r.name + " shadow casting");
                Assert.IsTrue(r.receiveShadows, r.name + " receives shadows");
                foreach (var m in r.sharedMaterials)
                    Assert.AreEqual("Universal Render Pipeline/Lit", m.shader.name, r.name + " URP Lit");
            }
            Assert.AreEqual(0, ViewLayers.ScopeMask(panorama) & bit, "scope mask culls Foreground");
            var view = UnityEngine.Object.FindFirstObjectByType<TelescopeView>(FindObjectsInactive.Include);
            foreach (var c in view.GetComponentsInChildren<Camera>(true))
                Assert.AreEqual(0, c.cullingMask & bit, c.name + " (finder/eyepiece camera) culls the rig");
            var look = UnityEngine.Object.FindFirstObjectByType<LookController>(FindObjectsInactive.Include);
            Assert.AreNotEqual(0, look.Camera.cullingMask & bit, "the naked eye sees it");
        }

        /// <summary>
        /// Review focus 4: from the eye, the rays to the tutorial Moon (start night 21:00), Venus (06:00) and Mars (every
        /// hour of its start-night window: above max(10, mask), Sun below -12) miss every renderer's bounds, with the
        /// tube pointed at each target in turn, unturned (the model's rest pose) and at the controller's start aim.
        /// </summary>
        [TestCase("istanbul_street")]
        [TestCase("alqueva")]
        public void TelescopeDoesNotHideStartNightTargets(string locId)
        {
            var rig = Open(locId);
            var content = Content();
            var loc = content.Location(locId);
            Vector3 eye = UnityEngine.Object.FindFirstObjectByType<LocationRig>().EyePosition;
            var day = loc.JdUtToLocal(AstroTime.JulianDay(content.Data.Config.StartUtc)).Date;

            var targets = new List<(string what, Horizontal h)>();
            targets.Add(("Moon 21:00", Body(loc, day.AddHours(21), "moon")));
            targets.Add(("Venus 06:00", Body(loc, day.AddHours(30), "planet:venus")));
            int marsHours = 0;
            for (int h = 17; h <= 30; h++)
            {
                var all = SkyMath.SolarSystemAt(loc.LocalToJdUt(day.AddHours(h)), loc);
                var mars = Pick(all, "planet:mars").Horizontal;
                if (mars.AltDeg > Math.Max(10.0, loc.MaskAltAt(mars.AzDeg)) && all[0].Horizontal.AltDeg < -12.0)
                {
                    targets.Add(("Mars " + (h % 24).ToString("00") + ":00", mars));
                    marsHours++;
                }
            }
            if (locId == "istanbul_street") Assert.Greater(marsHours, 0, "Mars has a start-night window");

            var poses = new List<(string what, Horizontal h)>(targets)
            {
                ("rest (unturned)", new Horizontal(0.0, 0.0)),
                ("controller start aim", new Horizontal(30.0, 180.0)),
            };
            foreach (var (scopeId, glb) in StarDiscovery.EditorTools.SceneSetup.RigModels)
            {
                rig.Show(scopeId);
                foreach (var pose in poses)
                {
                    rig.PointAt(pose.h);
                    rig.Settle();
                    var renderers = rig.GetComponentsInChildren<Renderer>(false);
                    Assert.AreEqual(GlbRenderers(glb) - 3, renderers.Length, scopeId + ": all parts but two eyepieces and the film");
                    foreach (var t in targets)
                    {
                        var ray = new Ray(eye, RooflineMesh.Dir((float)t.h.AzDeg, (float)t.h.AltDeg));
                        foreach (var r in renderers)
                            Assert.IsFalse(r.bounds.IntersectRay(ray), t.what + " (alt " + t.h.AltDeg.ToString("F1") + ", az " +
                                t.h.AzDeg.ToString("F1") + ") hidden by " + scopeId + " " + r.name + " with the tube at " + pose.what);
                    }
                }
            }
        }

        private static Horizontal Body(Location loc, DateTime local, string id) =>
            Pick(SkyMath.SolarSystemAt(loc.LocalToJdUt(local), loc), id).Horizontal;

        private static SkyBody Pick(IReadOnlyList<SkyBody> list, string id)
        {
            foreach (var b in list) if (b.Id == id) return b;
            throw new ArgumentException(id);
        }

        /// <summary>A GameRoot on a temp save, wired to the open scene's TelescopeController.</summary>
        private GameRoot BootRoot(out TelescopeController tc)
        {
            _save = Path.Combine(Path.GetTempPath(), "sd_rig_" + Guid.NewGuid().ToString("N") + ".json");
            var go = new GameObject("GameRoot (test)");
            _gos.Add(go);
            go.AddComponent<GameClock>();
            var root = go.AddComponent<GameRoot>();
            root.SavePath = _save;
            root.Boot();
            tc = UnityEngine.Object.FindFirstObjectByType<TelescopeController>(FindObjectsInactive.Include);
            tc.Root = root;
            return root;
        }

        /// <summary>In Play the rig mirrors the controller: its scope, eyepiece, filter and aim (not the naked-eye look).</summary>
        [Test]
        public void FollowsTheController()
        {
            var rig = Open("istanbul_street");
            var root = BootRoot(out var tc);
            root.Progress.Owned.Add("ep_10");
            root.Progress.Owned.Add(TelescopeController.SolarFilterId);
            root.Progress.EyepieceId = "ep_10";
            root.Progress.SolarFilterOn = true;
            tc.SetAim(new Horizontal(40.0, 120.0)); // naked eye: turns the look and the scope's aim
            Assert.AreSame(tc, rig.Controller, "wired to the scene's controller");

            rig.Sync();
            Settle(rig);
            AssertOnlyEyepiece(rig, "ep_10");
            Assert.IsTrue(Find(rig.Mount, TelescopeRig.SolarFilmName).gameObject.activeInHierarchy, "filter on");
            Assert.Less(Vector3.Angle(RooflineMesh.Dir(120f, 40f), rig.TubeForward), 0.5f, "tube on the scope's aim");

            tc.Look.SetAim(new Horizontal(10.0, 300.0)); // looking around does not move the tube
            rig.Sync();
            Settle(rig);
            Assert.Less(Vector3.Angle(RooflineMesh.Dir(120f, 40f), rig.TubeForward), 0.5f, "tube stays put");

            root.Progress.TelescopeId = "no_such_scope";
            rig.Sync();
            Assert.IsNull(rig.ShownTelescopeId, "no model for that scope: nothing shown");
            foreach (var r in rig.GetComponentsInChildren<Renderer>(false)) Assert.Fail(r.name + " still visible");
            root.Progress.TelescopeId = "scope_50";
            rig.Sync();
            Assert.AreEqual("scope_50", rig.ShownTelescopeId);
            AssertOnlyEyepiece(rig, "ep_10");
        }

        /// <summary>
        /// What Update does every frame (Sync + Tick, reading the controller's eyepiece) allocates nothing, also on the
        /// eyepiece fallback path (no current eyepiece set: the first owned one, found without building a list).
        /// </summary>
        [Test]
        public void SyncAllocatesNothingPerFrame()
        {
            var rig = Open("istanbul_street");
            var root = BootRoot(out var tc);
            root.Progress.EyepieceId = null;
            Assert.AreEqual("ep_25", tc.Eyepiece.Id, "fallback: the first owned eyepiece");
            rig.Sync();
            rig.Settle();
            object sink = null;
            long Measure(Action a)
            {
                a(); a();
                using (var rec = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Memory, "GC Allocated In Frame"))
                {
                    long before = rec.CurrentValue;
                    for (int i = 0; i < 1000; i++) a();
                    return rec.CurrentValue - before;
                }
            }
            long control = Measure(() => sink = new object[4]);
            Assert.Greater(control, 16000, "control: the counter sees allocations");
            long bytes = Measure(() => { rig.Sync(); rig.Tick(0.016f); sink = tc.Eyepiece; });
            Debug.Log($"[T4] rig Sync+Tick+Eyepiece: {bytes} bytes / 1000 frames (control {control})");
            Assert.Less(bytes, 2000, "no per-frame allocation (0 expected)");
            AssertOnlyEyepiece(rig, "ep_25");
        }

        /// <summary>
        /// The GLB brings SolarFilm and all three eyepieces in active (glTF has no hidden flag). A rig on a freshly
        /// instantiated model hides them the first time it binds: only the starter eyepiece (ep_25, whatever the
        /// GLB's node order), no film.
        /// </summary>
        [TestCase("scope_50", StarDiscovery.EditorTools.SceneSetup.Scope50Glb)]
        [TestCase("scope_80", StarDiscovery.EditorTools.SceneSetup.Scope80Glb)]
        public void BindHidesTheGlbsExtraPartsOnAFreshModel(string scopeId, string glb)
        {
            var model = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(glb);
            var go = new GameObject("TelescopeRig (test)");
            _gos.Add(go);
            var inst = UnityEngine.Object.Instantiate(model, go.transform);
            int active = 0;
            foreach (var t in inst.GetComponentsInChildren<Transform>(true))
                if (t.name.StartsWith(TelescopeRig.EyepiecePrefix, StringComparison.Ordinal) && t.gameObject.activeSelf) active++;
            Assert.AreEqual(3, active, "raw GLB: all three eyepieces active");
            Assert.IsTrue(Find(inst.transform, TelescopeRig.SolarFilmName).gameObject.activeSelf, "raw GLB: film active");

            var rig = go.AddComponent<TelescopeRig>();
            rig.Configure(null, null, "istanbul_street", new[] { new TelescopeRig.Model { TelescopeId = scopeId, Root = inst } });
            Assert.IsNotNull(rig.Mount, "binds");
            Assert.AreEqual(scopeId, rig.ShownTelescopeId);
            AssertOnlyEyepiece(rig, "ep_25");
            Assert.IsFalse(Find(inst.transform, TelescopeRig.SolarFilmName).gameObject.activeSelf, "film hidden");
        }

        /// <summary>
        /// Plan 2b Task 5: buying the 80 mm in the shop (a temp save) makes it the scope in use; on the next Sync the rig
        /// shows the scope_80 model (head 1.15 m up, the 25 mm eyepiece in its diagonal, the tube on the same aim) and
        /// hides the 50 mm. Its focus keys start at InitialDefocus, whatever the 50 mm's were.
        /// </summary>
        [Test]
        public void SwapsTo80OnPurchase()
        {
            var rig = Open("istanbul_street");
            var root = BootRoot(out var tc);
            Assert.IsTrue(root.EnsureReady(), "GameRoot.Instance for the shop");
            var shop = new GameObject("Shop (test)");
            _gos.Add(shop);
            var screen = shop.AddComponent<StarDiscovery.Game.UI.ShopScreen>();
            screen.Open(null);
            tc.SetAim(new Horizontal(35.0, 150.0));
            rig.Sync();
            Settle(rig);
            Assert.AreEqual("scope_50", rig.ShownTelescopeId, "before: the starter");
            tc.SetMode(TelescopeMode.Eyepiece);
            tc.AdjustFocus(-TelescopeOptics.InitialDefocus); // the 50 mm's 25 mm focused
            Assert.AreEqual(0.0, tc.Focus, 1e-9);
            tc.SetMode(TelescopeMode.NakedEye);
            var scope50 = rig.Mount.parent.gameObject;

            root.Progress.Money = root.Content.Item("scope_80").Price;
            screen.Buy("scope_80");
            Assert.AreEqual("Bought.", screen.Message);
            Assert.AreEqual("scope_80", root.Progress.TelescopeId, "the shop equips it");
            Assert.AreEqual("scope_80", SaveGame.FromJson(File.ReadAllText(_save)).TelescopeId, "saved");

            rig.Sync();
            rig.Tick(0.016f);
            Assert.AreEqual("scope_80", rig.ShownTelescopeId, "the rig shows the 80 mm");
            Assert.IsFalse(scope50.activeSelf, "the 50 mm hidden");
            foreach (var r in scope50.GetComponentsInChildren<Renderer>(true))
                Assert.IsFalse(r.gameObject.activeInHierarchy, r.name + " of the 50 mm still drawn");
            var scope80 = rig.Mount.parent.gameObject;
            Assert.AreNotSame(scope50, scope80);
            Assert.IsTrue(scope80.activeInHierarchy);
            int shown = scope80.GetComponentsInChildren<Renderer>(false).Length;
            Assert.AreEqual(GlbRenderers(StarDiscovery.EditorTools.SceneSetup.Scope80Glb) - 3, shown, "all its parts but two eyepieces and the film");
            Assert.AreEqual(rig.transform.position.y + 1.15f, rig.Mount.position.y, 0.01f, "80 mm head 1.15 m up");
            AssertOnlyEyepiece(rig, "ep_25");
            Assert.IsFalse(Find(rig.Mount, TelescopeRig.SolarFilmName).gameObject.activeInHierarchy, "no film");
            Assert.Less(Vector3.Angle(RooflineMesh.Dir(150f, 35f), rig.TubeForward), 0.5f, "the 80 mm's tube on the same aim");
            foreach (var n in new[] { TelescopeRig.AzPivotName, TelescopeRig.AltPivotName, TelescopeRig.TubeName, "Focuser", "Diagonal", "Finder" })
                Assert.IsNotNull(Find(scope80.transform, n), "scope_80 node " + n);

            tc.SetMode(TelescopeMode.Eyepiece);
            Assert.AreEqual("scope_80:ep_25", tc.FocusKey);
            Assert.AreEqual(TelescopeOptics.InitialDefocus, tc.Focus, 1e-12, "the 80 mm starts out of focus");
            Assert.IsTrue(root.Progress.Owned.Contains("ep_6"), "the 6 mm comes with it");
            root.Progress.EyepieceId = "ep_6";
            Assert.AreEqual(TelescopeOptics.InitialDefocus, tc.Focus, 1e-12, "and so does its 6 mm");
            rig.Sync();
            AssertOnlyEyepiece(rig, "ep_6");
            tc.SetMode(TelescopeMode.NakedEye);
        }

        private static Transform Find(Transform t, string name)
        {
            foreach (var c in t.GetComponentsInChildren<Transform>(true)) if (c.name == name) return c;
            return null;
        }
    }
}
