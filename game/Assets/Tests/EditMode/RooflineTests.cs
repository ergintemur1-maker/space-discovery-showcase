using System;
using System.IO;
using System.Text;
using NUnit.Framework;
using StarDiscovery.Core;
using StarDiscovery.Game;
using StarDiscovery.Game.Locations;
using StarDiscovery.Game.Sky;
using StarDiscovery.Game.Telescope;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace StarDiscovery.Tests
{
    /// <summary>
    /// Galata street: the telescope's roofline ring against the content horizon mask, and who sees what (layers and
    /// culling masks of the naked-eye and telescope cameras). The street-case successor of GrayboxTests.
    /// </summary>
    public class RooflineTests
    {
        public const string ScenePath = "Assets/Scenes/Loc_istanbul_street.unity";
        public const double ToleranceDeg = 1.0;

        private string _previous;

        [SetUp]
        public void SetUp()
        {
            _previous = EditorSceneManager.GetActiveScene().path;
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        }

        [TearDown]
        public void TearDown()
        {
            if (!string.IsNullOrEmpty(_previous)) EditorSceneManager.OpenScene(_previous, OpenSceneMode.Single);
        }

        private static Location Street() =>
            ContentDb.FromJson(Resources.Load<TextAsset>("Data/content").text).Location("istanbul_street");

        /// <summary>
        /// Rays from the eye at every integer azimuth, against the roofline collider only (layer RooflineOnly): the
        /// highest blocked altitude equals MaskAltAt within 1 degree. Nothing is excluded: the mask includes the near
        /// lamp (az 324.2), and so does the ring.
        /// </summary>
        [Test]
        public void RooflineMatchesHorizonMask_EveryDegree()
        {
            var loc = Street();
            var rig = UnityEngine.Object.FindFirstObjectByType<LocationRig>();
            Assert.IsNotNull(rig, "LocationRig");
            var ring = UnityEngine.Object.FindFirstObjectByType<RooflineMesh>();
            Assert.IsNotNull(ring, "RooflineMesh");
            Assert.AreEqual("istanbul_street", ring.BuiltFor, "built for");
            Physics.SyncTransforms();
            Vector3 eye = rig.EyePosition;
            Assert.Less(Vector3.Distance(eye, ring.transform.position), 1e-4f, "ring centred on the eye");
            int mask = ViewLayers.Bit(ViewLayers.RooflineOnly);
            Assert.AreNotEqual(0, mask, "RooflineOnly layer");

            var sb = new StringBuilder("az: mask / roofline ring, every 1 degree\n");
            int bad = 0;
            double maxDiff = 0.0;
            for (int deg = 0; deg < 360; deg++)
            {
                // Mid-quad (az + 0.05): a ray exactly along a quad's shared vertical edge can slip between the two
                // triangles in PhysX; inside a quad the top edge is the straight line MaskAltAt interpolates.
                double az = deg + 0.05;
                double m = loc.MaskAltAt(az);
                double geo = HighestBlockingAlt(eye, az, mask);
                double diff = Math.Abs(geo - m);
                maxDiff = Math.Max(maxDiff, diff);
                bool ok = diff <= ToleranceDeg;
                if (!ok) bad++;
                sb.AppendFormat("{0,6:0.00}: {1,6:0.00} / {2,6:0.00}{3}\n", az, m, geo, ok ? "" : "  <-- OUT");
            }
            sb.AppendFormat("max |ring - mask| = {0:0.000}\n", maxDiff);
            File.WriteAllText(Path.Combine(Application.dataPath, "../Temp/roofline-vs-mask.txt"), sb.ToString());
            Assert.AreEqual(0, bad, sb.ToString());
            Assert.Less(maxDiff, 0.1, "the ring is built from the mask itself: only the 0.02 deg scan step remains");
        }

        /// <summary>
        /// Between the degrees too: at the 0.1 deg samples around wall corners that the old 1 deg mask got wrong
        /// (az 50.2-50.4 and 236.1-236.6) and every 0.1 deg over 0-360 (mid-quad), the ring's collider top is the mask.
        /// </summary>
        [Test]
        public void RooflineMatchesHorizonMask_EveryTenthDegree()
        {
            var loc = Street();
            var rig = UnityEngine.Object.FindFirstObjectByType<LocationRig>();
            Physics.SyncTransforms();
            Vector3 eye = rig.EyePosition;
            int layer = ViewLayers.Bit(ViewLayers.RooflineOnly);
            int bad = 0;
            var sb = new StringBuilder();
            for (int i = 0; i < 3600; i++)
            {
                double az = i * 0.1 + 0.05, m = loc.MaskAltAt(az); // mid-quad, see above
                // Nothing a degree above the mask; the highest hit within a degree below it is the mask.
                bool above = Physics.Raycast(eye, RooflineMesh.Dir((float)az, (float)(m + 1.0)), 5000f, layer, QueryTriggerInteraction.Ignore);
                double geo = -90.0;
                for (double alt = m + 0.5; alt >= m - 1.0; alt -= 0.02)
                    if (Physics.Raycast(eye, RooflineMesh.Dir((float)az, (float)alt), 5000f, layer, QueryTriggerInteraction.Ignore)) { geo = alt; break; }
                // The quad's top is a straight 3D chord: across a steep wall-corner ramp (several degrees in 0.1 deg) its
                // altitude at mid-azimuth leans toward the end with the wider horizontal radius, by up to ~5 % of the step.
                double step = Math.Abs(loc.MaskAltAt(i * 0.1 + 0.1) - loc.MaskAltAt(i * 0.1));
                if (above || Math.Abs(geo - m) > 0.05 + 0.05 * step) { bad++; sb.AppendFormat("{0:0.0}: mask {1:0.000} ring {2:0.000}{3}\n", az, m, geo, above ? " (hit above)" : ""); }
            }
            Assert.AreEqual(0, bad, sb.ToString());
            Assert.Greater(loc.MaskAltAt(236.5) - loc.MaskAltAt(236.1), 10.0, "the 236 deg wall corner is in the mask");
        }

        /// <summary>Highest altitude (deg) at which a ray from the eye along az hits layerMask; scans down from 60 in 0.02 deg steps.</summary>
        public static double HighestBlockingAlt(Vector3 eye, double azDeg, int layerMask)
        {
            for (double alt = 60.0; alt >= -1.0; alt -= 0.02)
            {
                var dir = RooflineMesh.Dir((float)azDeg, (float)alt);
                if (Physics.Raycast(eye, dir, 5000f, layerMask, QueryTriggerInteraction.Ignore)) return alt;
            }
            return -90.0;
        }

        [Test]
        public void StreetScene_HasOneRooflineMesh_AndOnePanoramaRig()
        {
            var rings = UnityEngine.Object.FindObjectsByType<RooflineMesh>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            Assert.AreEqual(1, rings.Length, "RooflineMesh count");
            var rigs = UnityEngine.Object.FindObjectsByType<PanoramaRig>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            Assert.AreEqual(1, rigs.Length, "PanoramaRig count");
            Assert.IsTrue(rings[0].gameObject.activeInHierarchy, "ring active");
            Assert.AreEqual(3600, RooflineMesh.StepsFor(Street()), "one quad per 0.1 deg mask sample");
            Assert.AreEqual(RooflineMesh.StepsFor(Street()) * 2, rings[0].RenderMesh.triangles.Length / 3, "one quad per mask sample");
            Assert.AreEqual("StarDiscovery/Roofline", rings[0].GetComponent<MeshRenderer>().sharedMaterial.shader.name);
            var bg = UnityEngine.Object.FindFirstObjectByType<SkyRig>().Background;
            Assert.IsTrue(Array.IndexOf(SilhouettesOf(bg), rings[0].GetComponent<MeshRenderer>()) >= 0, "ring takes the silhouette colour");
        }

        private static Renderer[] SilhouettesOf(SkyBackground bg)
        {
            var f = typeof(SkyBackground).GetField("silhouettes", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            return (Renderer[])f.GetValue(bg);
        }

        [Test]
        public void Layers_PanoramaAndRoofline_AreOnTheirOwnLayers()
        {
            int pano = LayerMask.NameToLayer(ViewLayers.Panorama), roof = LayerMask.NameToLayer(ViewLayers.RooflineOnly);
            Assert.GreaterOrEqual(pano, 8, "Panorama user layer");
            Assert.GreaterOrEqual(roof, 8, "RooflineOnly user layer");
            Assert.GreaterOrEqual(LayerMask.NameToLayer(ViewLayers.Foreground), 8, "Foreground user layer");
            var rig = UnityEngine.Object.FindFirstObjectByType<PanoramaRig>(FindObjectsInactive.Include);
            Assert.AreEqual(pano, rig.gameObject.layer, "PanoramaRig layer");
            var ring = UnityEngine.Object.FindFirstObjectByType<RooflineMesh>(FindObjectsInactive.Include);
            Assert.AreEqual(roof, ring.gameObject.layer, "RooflineMesh layer");
            int scope = LayerMask.NameToLayer(ViewLayers.PanoramaScope);
            Assert.GreaterOrEqual(scope, 8, "PanoramaScope user layer");
            Assert.IsNotNull(rig.ScopeRenderer, "PanoramaRig.ScopeRenderer");
            Assert.AreEqual(scope, rig.ScopeRenderer.gameObject.layer, "telescope panorama layer");
        }

        [Test]
        public void Cameras_NakedSeesPanorama_TelescopeSeesScopePanorama()
        {
            int pano = ViewLayers.Bit(ViewLayers.Panorama), roof = ViewLayers.Bit(ViewLayers.RooflineOnly), fg = ViewLayers.Bit(ViewLayers.Foreground);
            int scope = ViewLayers.Bit(ViewLayers.PanoramaScope);
            var naked = UnityEngine.Object.FindFirstObjectByType<SkyRig>().Look.Camera;
            Assert.AreNotEqual(0, naked.cullingMask & pano, "naked eye renders Panorama");
            Assert.AreNotEqual(0, naked.cullingMask & fg, "naked eye renders Foreground");
            Assert.AreEqual(0, naked.cullingMask & roof, "naked eye culls RooflineOnly");
            Assert.AreEqual(0, naked.cullingMask & scope, "naked eye culls PanoramaScope");
            Assert.AreNotEqual(0, naked.cullingMask & 1, "naked eye renders Default");

            var view = UnityEngine.Object.FindFirstObjectByType<TelescopeView>(FindObjectsInactive.Include);
            var cams = view.GetComponentsInChildren<Camera>(true);
            Assert.Greater(cams.Length, 0, "telescope camera");
            foreach (var c in cams) AssertScopeMask(c.cullingMask, c.name + " (scene)");
            AssertScopeMask(ViewLayers.ScopeMask(true), "ViewLayers.ScopeMask(true)");
        }

        /// <summary>A location without a panorama: the telescope shows the roofline ring and never the scope panorama.</summary>
        [Test]
        public void ScopeMask_WithoutPanorama_ShowsTheRoofline()
        {
            int m = ViewLayers.ScopeMask(false);
            Assert.AreNotEqual(0, m & ViewLayers.Bit(ViewLayers.RooflineOnly), "renders RooflineOnly");
            Assert.AreEqual(0, m & ViewLayers.Bit(ViewLayers.PanoramaScope), "culls PanoramaScope");
            Assert.AreEqual(0, m & ViewLayers.Bit(ViewLayers.Panorama), "culls Panorama");
            Assert.AreEqual(0, m & ViewLayers.Bit(ViewLayers.Foreground), "culls Foreground");
            Assert.AreNotEqual(0, m & 1, "renders Default");
        }

        /// <summary>The mask TelescopeView.Apply sets every frame (finder and eyepiece share the camera) is the scope mask.</summary>
        [Test]
        public void TelescopeView_Apply_SetsScopeMask_ForFinderAndEyepiece()
        {
            string save = Path.Combine(Path.GetTempPath(), "sd_roof_" + Guid.NewGuid().ToString("N") + ".json");
            var go = new GameObject("GameRoot");
            try
            {
                go.AddComponent<GameClock>();
                var root = go.AddComponent<GameRoot>();
                root.SavePath = save;
                root.Boot();
                root.Progress.LocationId = "istanbul_street";
                root.Progress.JdUt = root.CurrentLocation.LocalToJdUt(new DateTime(2026, 12, 15, 21, 0, 0));
                root.RebuildSnapshot();
                var view = UnityEngine.Object.FindFirstObjectByType<TelescopeView>(FindObjectsInactive.Include);
                var aim = new Horizontal(20.0, 160.0);
                foreach (var optics in new[]
                         {
                             new ViewOptics(TelescopeMode.Finder, 6.0, 30.0, 6.0),
                             new ViewOptics(TelescopeMode.Eyepiece, 0.8, 80.0, 60.0),
                         })
                {
                    view.Camera.cullingMask = ~0;
                    view.Apply(root.Snapshot, root.Catalog, root.Progress.JdUt, aim, optics, 9.0, false, false);
                    AssertScopeMask(view.Camera.cullingMask, optics.Label);
                    Assert.AreEqual(TelescopeView.RooflineSoftDeg(optics.ApertureMm), Shader.GetGlobalFloat("_RooflineSoftDeg"), 1e-6, "soft edge");
                    Assert.AreEqual(optics.ApertureMm / 1000.0, Shader.GetGlobalFloat("_ScopeApertureM"), 1e-6, "aperture for the blur");
                }
                Assert.AreEqual(1f, Shader.GetGlobalFloat("_ScopeFilterDim"), 1e-6, "no filter: roofs at full brightness");
                view.Apply(root.Snapshot, root.Catalog, root.Progress.JdUt, aim, new ViewOptics(TelescopeMode.Eyepiece, 0.8, 80.0, 60.0), 9.0, true, false);
                Assert.AreEqual(TelescopeView.FilterTransmission, Shader.GetGlobalFloat("_ScopeFilterDim"), 1e-7, "filter: roofs as dim as the sky");
                view.SetActive(false);
                Assert.AreEqual(1f, Shader.GetGlobalFloat("_ScopeFilterDim"), 1e-6, "reset when the scope view closes");
                view.Apply(root.Snapshot, root.Catalog, root.Progress.JdUt, aim, new ViewOptics(TelescopeMode.Eyepiece, 0.8, 80.0, 60.0), 9.0, false, true);
                Assert.AreEqual(0, view.Camera.cullingMask, "Sun unsafe: black");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
                foreach (var f in Directory.GetFiles(Path.GetDirectoryName(save), Path.GetFileName(save) + "*")) File.Delete(f);
            }
        }

        /// <summary>The street (a panorama location): the telescope panorama shows the roofs, the ring is not drawn.</summary>
        private static void AssertScopeMask(int m, string what)
        {
            Assert.AreNotEqual(0, m & ViewLayers.Bit(ViewLayers.PanoramaScope), what + " renders PanoramaScope");
            Assert.AreEqual(0, m & ViewLayers.Bit(ViewLayers.RooflineOnly), what + " culls RooflineOnly (panorama location)");
            Assert.AreEqual(0, m & ViewLayers.Bit(ViewLayers.Panorama), what + " culls Panorama");
            Assert.AreEqual(0, m & ViewLayers.Bit(ViewLayers.Foreground), what + " culls Foreground");
            Assert.AreNotEqual(0, m & 1, what + " renders Default (sky, stars, overlays)");
        }

        [Test]
        public void StreetScene_GroundStaysInactive()
        {
            var scene = EditorSceneManager.GetActiveScene();
            GameObject ground = null;
            foreach (var go in scene.GetRootGameObjects()) if (go.name == "Ground") ground = go;
            Assert.IsNotNull(ground, "Ground root (kept for the silhouette list, inactive)");
            Assert.IsFalse(ground.activeSelf, "Ground must stay inactive: it writes depth and hides the panorama street");
            CollectionAssert.Contains(StarDiscovery.EditorTools.SceneSetup.PanoramaLocationIds, "istanbul_street", "SceneSetup keeps it inactive");
        }
    }
}
