using NUnit.Framework;
using StarDiscovery.Game.Locations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace StarDiscovery.Tests
{
    /// <summary>
    /// Galata street's real 3D foreground (bench, notebook, Lamp_Near, cobble disc), exported from Blender: it must sit
    /// exactly where the panorama leaves space for it (Blender (x, y, z) -> Unity (x, z, y), same eye point).
    /// </summary>
    public class ForegroundTests
    {
        public const string ScenePath = "Assets/Scenes/Loc_istanbul_street.unity";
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

        private static Vector3 Eye() => Object.FindFirstObjectByType<LocationRig>().EyePosition;

        private static void HorizontalFromEye(Vector3 p, out double azDeg, out double distM)
        {
            Vector3 d = p - Eye();
            azDeg = (Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg + 360.0) % 360.0;
            distM = new Vector2(d.x, d.z).magnitude;
        }

        private static Transform Find(string name)
        {
            foreach (var t in Object.FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (t.name == name) return t;
            return null;
        }

        /// <summary>Lamp_Near (task 2: az 324.2, 11.1 m) seen from the eye, both its light and its lantern/pole mesh.</summary>
        [Test]
        public void LampNear_AtAzimuth324_2_Distance11_1()
        {
            var light = Find("Lamp_Near_Light");
            Assert.IsNotNull(light, "Lamp_Near_Light");
            HorizontalFromEye(light.position, out double az, out double dist);
            Assert.AreEqual(324.2, az, 0.1, "light azimuth");
            Assert.AreEqual(11.1, dist, 0.05, "light distance");
            Assert.AreEqual(4.45, light.position.y, 0.01, "light height (Blender z)");

            var head = Find("FG_LampNear");
            Assert.IsNotNull(head, "FG_LampNear");
            var b = head.GetComponent<MeshRenderer>().bounds;
            HorizontalFromEye(b.center, out double azH, out double distH);
            Assert.AreEqual(324.2, azH, 0.1, "pole azimuth");
            Assert.AreEqual(11.1, distH, 0.05, "pole distance");
            Assert.AreEqual(0.0, b.min.y, 0.02, "pole stands on the ground");

            // and the content agrees: it is the one glare lamp within 15 m
            var loc = StarDiscovery.Core.ContentDb.FromJson(Resources.Load<TextAsset>("Data/content").text).Location("istanbul_street");
            CollectionAssert.Contains(loc.StreetlightAzDeg, 324.2);
        }

        [Test]
        public void Bench_Notebook_Cobbles_AtBlenderCoordinates()
        {
            var bench = Find("FG_Bench").GetComponent<MeshRenderer>().bounds;   // Blender x -2.25..-0.45, y -0.22..0.28, z 0..0.95
            Assert.AreEqual(-2.25, bench.min.x, 0.01); Assert.AreEqual(-0.45, bench.max.x, 0.01);
            Assert.AreEqual(-0.22, bench.min.z, 0.01); Assert.AreEqual(0.28, bench.max.z, 0.01);
            Assert.AreEqual(0.0, bench.min.y, 0.01); Assert.AreEqual(0.95, bench.max.y, 0.01);
            var nb = Find("FG_Notebook");                                         // Blender (-0.9, -0.02, 0.47), 12 deg about +z
            Assert.Less(Vector3.Distance(new Vector3(-0.9f, 0.47f, -0.02f), nb.position), 0.005f, "notebook");
            Assert.AreEqual(-12f, Mathf.DeltaAngle(0f, nb.eulerAngles.y), 0.1f, "notebook turns the same way as in Blender");
            var cob = Find("FG_Cobbles").GetComponent<MeshRenderer>().bounds;     // disc r 4 m at z 0.012
            Assert.AreEqual(4.0, cob.extents.x, 0.01); Assert.AreEqual(4.0, cob.extents.z, 0.01);
            Assert.AreEqual(0.012, cob.center.y, 0.002);
            Assert.Less(new Vector2(cob.center.x, cob.center.z).magnitude, 0.01f, "disc centred under the eye");
        }

        [Test]
        public void Foreground_OnItsLayer_LitAndBaked()
        {
            int layer = LayerMask.NameToLayer(ViewLayers.Foreground);
            var root = Find("Foreground");
            Assert.IsNotNull(root, "Foreground root");
            foreach (var t in root.GetComponentsInChildren<Transform>(true)) Assert.AreEqual(layer, t.gameObject.layer, t.name + " layer");
            var sl = root.GetComponent<StreetLighting>();
            Assert.IsNotNull(sl, "StreetLighting");
            Assert.AreEqual(4, sl.Baked.Length, "bench, notebook, lamp, cobbles");
            foreach (var r in sl.Baked)
                foreach (var m in r.sharedMaterials)
                {
                    Assert.IsTrue(m.IsKeywordEnabled("_EMISSION"), m.name + " emission");
                    Assert.IsTrue(UnityEditor.AssetDatabase.GetAssetPath(m).EndsWith(".mat"), m.name + " is a .mat asset");
                    if (m.name != "M_FG_LampGlass") Assert.IsNotNull(m.GetTexture("_EmissionMap"), m.name + " baked night radiance");
                }
            var cobbles = Find("FG_Cobbles").GetComponent<MeshRenderer>().sharedMaterial;
            Assert.IsTrue(cobbles.IsKeywordEnabled("_SPECULARHIGHLIGHTS_OFF"), "Lamp_Near's sheen on the cobbles is baked: no URP highlight on top");
            Assert.AreEqual(ShadowCastingMode.Off, sl.LampHead.shadowCastingMode, "the lantern must not shadow its own light");
            Assert.AreEqual("M_FG_LampGlass", sl.LampHead.sharedMaterials[sl.GlassMaterialIndex].name);

            var lamp = sl.Lamp;
            Assert.AreEqual(LightType.Point, lamp.type);
            Assert.AreNotEqual(LightShadows.None, lamp.shadows);
            Assert.IsNotNull(lamp.cookie, "IES cookie");
            Assert.Greater(lamp.intensity, 0f);
            Assert.Greater(lamp.range, 30f, "range fade must not dim the disc");
            Assert.IsNotNull(sl.Sun, "game Sun light");
            Assert.IsNotNull(sl.Panorama, "panorama (night weight and exposure)");
        }

        [TestCase(-20.0, true)]
        [TestCase(-6.0, true)]   // dusk: Lamp_Near is in lighting.py's dusk half
        [TestCase(-0.9, true)]
        [TestCase(-0.8, false)]  // pure day panorama from -0.8
        [TestCase(10.0, false)]
        public void LampNear_OnBelowMinus0_8(double sunAlt, bool on)
        {
            Assert.AreEqual(on, StreetLighting.LampOnAt(sunAlt));
        }

        /// <summary>
        /// CPB: on flat ground the day light is what the day panorama shows at any Sun altitude: the directional light
        /// never gives more than the matched day's direct share there, and the sky ambient makes up the rest.
        /// </summary>
        [TestCase(20.4)]
        [TestCase(2.0)]
        [TestCase(8.0)]
        [TestCase(45.0)]
        [TestCase(70.0)]
        public void DayGroundLight_IsTheMatchedDay_AtAnySunAltitude(double alt)
        {
            var w = PanoramaRig.Weights(alt);
            Assert.AreEqual(1f, w.z, 1e-6f, "pure day panorama");
            var day = new Color(1.764f, 1.696f, 1.660f);
            var dusk = new Color(0.068f, 0.176f, 0.615f);
            float i = StreetLighting.MatchedSunIntensity(alt, 3.6f, w.z);
            Color sun = StreetLighting.SunColor(alt).linear;
            Color amb = StreetLighting.GroundAmbient(w, day, dusk, sun, i, alt);
            float s = Mathf.Sin((float)alt * Mathf.Deg2Rad);
            Color ground = amb + sun * (i * s);
            Assert.AreEqual(day.r, ground.r, 1e-4f);
            Assert.AreEqual(day.g, ground.g, 1e-4f);
            Assert.AreEqual(day.b, ground.b, 1e-4f);
            Assert.LessOrEqual(i, 3.6f + 1e-5f, "never above the peak (vertical faces)");
            if (alt >= 20.4) Assert.AreEqual(3.6f * Mathf.Sin(20.4f * Mathf.Deg2Rad), i * s, 1e-4f, "direct share on the ground = the matched day's");
        }

        [Test]
        public void DuskAndNightGroundLight_FollowTheWeights()
        {
            var day = new Color(1.764f, 1.696f, 1.660f);
            var dusk = new Color(0.068f, 0.176f, 0.615f);
            Color a = StreetLighting.GroundAmbient(PanoramaRig.Weights(-6.0), day, dusk, Color.white, 0f, -6.0);
            Assert.AreEqual(dusk.b, a.b, 1e-5f, "pure dusk");
            Color m = StreetLighting.GroundAmbient(PanoramaRig.Weights(-1.8), day, dusk, Color.white, 0f, -1.8);
            Assert.AreEqual((day.g + dusk.g) / 2f, m.g, 1e-3f, "half day, half dusk at -1.8");
            Color n = StreetLighting.GroundAmbient(PanoramaRig.Weights(-30.0), day, dusk, Color.white, 0f, -30.0);
            Assert.AreEqual(0f, n.r + n.g + n.b, 1e-6f, "night: the bake has the light");
            Assert.AreEqual(0f, StreetLighting.MatchedSunIntensity(-3.0, 3.6f, 0f));
        }

        /// <summary>CPB: Lamp_Near fades in with the panorama's day-to-dusk blend instead of switching on whole.</summary>
        [Test]
        public void LampNear_FadesWithThePanoramaBlend()
        {
            var sl = Object.FindFirstObjectByType<StreetLighting>();
            Assert.Greater(sl.LampFullIntensity, 0f, "full intensity saved (Street: Foreground Edge Feather)");
            Assert.AreEqual(sl.LampFullIntensity, sl.Lamp.intensity, 1e-3f, "the saved scene keeps the fitted lamp");
            try
            {
                sl.Apply(-0.5, 230.0, true);
                Assert.IsFalse(sl.Lamp.enabled, "day");
                sl.Apply(-1.8, 236.0, true);
                Assert.IsTrue(sl.Lamp.enabled);
                Assert.AreEqual(0.5f, sl.LampLevel, 1e-3f);
                Assert.AreEqual(sl.LampFullIntensity * 0.5f, sl.Lamp.intensity, 1e-3f, "half way to dusk: half the lamp");
                sl.Apply(-6.0, 244.0, true);
                Assert.AreEqual(sl.LampFullIntensity, sl.Lamp.intensity, 1e-3f, "dusk: the whole lamp");
            }
            finally { EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single); }
        }

        [Test]
        public void SunIntensity_ZeroAtNight_PeakByDay()
        {
            Assert.AreEqual(0f, StreetLighting.SunIntensity(-5.0, 1f), 1e-6);
            Assert.AreEqual(1f, StreetLighting.SunIntensity(20.0, 1f), 1e-6);
            Assert.Greater(StreetLighting.SunIntensity(5.0, 1f), 0f);
        }
    }
}
