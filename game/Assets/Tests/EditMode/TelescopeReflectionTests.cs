using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using StarDiscovery.Core;
using StarDiscovery.Game;
using StarDiscovery.Game.Locations;
using StarDiscovery.Game.Telescope;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace StarDiscovery.Tests
{
    /// <summary>
    /// CPB fix: the telescope's own reflection probe (TelescopeReflections). Its metal (steel and aluminium legs, the
    /// 80 mm's pier, chrome screws) is metallic in URP, so all of its colour is reflection; with only Unity's default
    /// skybox (by day) or nothing (at night, StreetLighting turns the skybox reflection off) it rendered near-black.
    /// The probe sees the panorama and the sky, never the foreground or the rig, and its box holds the rig, not the
    /// cobbles or the bench. (The probe itself renders only in Play: Play-mode A/B readbacks are in cpb-fix-report.md.)
    /// </summary>
    public class TelescopeReflectionTests
    {
        private string _previous;

        [SetUp]
        public void SetUp() { _previous = EditorSceneManager.GetActiveScene().path; }

        [TearDown]
        public void TearDown()
        {
            if (!string.IsNullOrEmpty(_previous)) EditorSceneManager.OpenScene(_previous, OpenSceneMode.Single);
        }

        private static TelescopeReflections Open(string locId, out TelescopeRig rig)
        {
            EditorSceneManager.OpenScene("Assets/Scenes/Loc_" + locId + ".unity", OpenSceneMode.Single);
            rig = UnityEngine.Object.FindFirstObjectByType<TelescopeRig>(FindObjectsInactive.Include);
            Assert.IsNotNull(rig, "TelescopeRig");
            var t = rig.transform.Find(StarDiscovery.EditorTools.SceneSetup.ReflectionsName);
            Assert.IsNotNull(t, "TelescopeRig/Reflections in Loc_" + locId + " (run Star Discovery/Set Up Telescope Reflections)");
            var refl = t.GetComponent<TelescopeReflections>();
            Assert.IsNotNull(refl, "TelescopeReflections");
            return refl;
        }

        private static Bounds Box(ReflectionProbe p) => new Bounds(p.transform.position + p.center, p.size);

        [TestCase("istanbul_street")]
        [TestCase("alqueva")]
        public void ProbeSeesPanoramaAndSkyOnly(string locId)
        {
            var refl = Open(locId, out _);
            var p = refl.Probe;
            Assert.AreEqual(ReflectionProbeMode.Realtime, p.mode);
            Assert.AreEqual(ReflectionProbeRefreshMode.ViaScripting, p.refreshMode, "re-rendered when the Sun moves, not every frame");
            Assert.AreEqual(ReflectionProbeTimeSlicingMode.AllFacesAtOnce, p.timeSlicingMode,
                "six faces in one frame (one instant, no telescope overlays), the convolution spread over the next frames");
            Assert.IsTrue(p.hdr, "HDR: lamps and the day panorama are brighter than 1");
            Assert.AreEqual(TelescopeReflections.CaptureMask, p.cullingMask);
            Assert.AreNotEqual(0, p.cullingMask & 1, "Default: sky dome, Sun, Moon, stars");
            Assert.AreNotEqual(0, p.cullingMask & ViewLayers.Bit(ViewLayers.Panorama), "the street panorama");
            Assert.AreEqual(0, p.cullingMask & ViewLayers.Bit(ViewLayers.Foreground), "never the rig itself or the 3D foreground");
            Assert.AreEqual(0, p.cullingMask & ViewLayers.Bit(ViewLayers.PanoramaScope), "never the telescope's panorama");
            Assert.AreEqual(ReflectionProbeClearFlags.SolidColor, p.clearFlags, "never Unity's default skybox");
            Assert.AreEqual(Color.black, p.backgroundColor);
            Assert.GreaterOrEqual(p.farClipPlane, 951f, "the sky dome is drawn at 950 m");
            Assert.IsNotNull(refl.Look, "naked-eye camera (no renders in telescope view)");
            if (locId == "istanbul_street") Assert.IsNotNull(refl.Panorama, "PanoramaRig (weights, exposure)");
        }

        /// <summary>The box holds both telescopes at every aim, starts above the cobbles and keeps clear of the bench.</summary>
        [TestCase("istanbul_street")]
        [TestCase("alqueva")]
        public void BoxHoldsTheTelescopeNotTheGround(string locId)
        {
            var refl = Open(locId, out var rig);
            var loc = UnityEngine.Object.FindFirstObjectByType<LocationRig>();
            float ground = loc.StandingPoint.position.y;
            var box = Box(refl.Probe);
            Assert.AreEqual(ground + TelescopeReflections.FloorClearance, box.min.y, 0.01f, "box bottom just above the ground");
            Assert.Greater(box.min.y, ground + 0.012f + 0.02f, "the cobble disc (y 0.012) stays outside");
            foreach (var m in StarDiscovery.EditorTools.SceneSetup.RigModels)
            {
                Assert.IsTrue(rig.Show(m.id), m.id);
                foreach (float alt in new[] { -5f, 30f, 88f })
                    foreach (float az in new[] { 0f, 90f, 180f, 270f })
                    {
                        rig.PointAt(new StarDiscovery.Core.Horizontal(alt, az));
                        rig.Settle();
                        foreach (var r in rig.GetComponentsInChildren<Renderer>())
                        {
                            var b = r.bounds;
                            string what = m.id + " " + r.name + " at " + alt + "/" + az;
                            Assert.LessOrEqual(b.max.y, box.max.y, what + ": top");
                            Assert.GreaterOrEqual(b.min.x, box.min.x, what); Assert.LessOrEqual(b.max.x, box.max.x, what);
                            Assert.GreaterOrEqual(b.min.z, box.min.z, what); Assert.LessOrEqual(b.max.z, box.max.z, what);
                            Assert.GreaterOrEqual(b.min.y, ground - 0.01f, what + ": on the ground");
                        }
                    }
            }
            if (locId != "istanbul_street") return;
            foreach (var name in new[] { "FG_Bench", "FG_Notebook", "FG_LampNear" })
            {
                var t = GameObject.Find(name);
                Assert.IsNotNull(t, name);
                Assert.IsFalse(box.Intersects(t.GetComponent<Renderer>().bounds), name + " outside the probe's box");
            }
        }

        [Test]
        public void EveryQualityLevelRendersRealtimeProbes()
        {
            var qs = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/QualitySettings.asset");
            var levels = new SerializedObject(qs[0]).FindProperty("m_QualitySettings");
            Assert.Greater(levels.arraySize, 0);
            for (int i = 0; i < levels.arraySize; i++)
            {
                var l = levels.GetArrayElementAtIndex(i);
                Assert.IsTrue(l.FindPropertyRelative("realtimeReflectionProbes").boolValue,
                    l.FindPropertyRelative("name").stringValue + ": realtime reflection probes on (else the probe never renders)");
            }
        }

        [TestCase(20f, false)]
        [TestCase(20.49f, false)]
        [TestCase(20.5f, true)]
        [TestCase(19.4f, true)]
        public void RefreshesWhenTheSunMoves(float alt, bool expect)
        {
            Assert.AreEqual(expect, TelescopeReflections.SunMovedEnough(20.0f, alt), "rendered at 20, Sun now at " + alt);
            Assert.IsTrue(TelescopeReflections.SunMovedEnough(float.NaN, alt), "never rendered");
        }

        /// <summary>
        /// What the probe captures, rendered the same way (six 90-degree faces from the probe's centre, its mask, clear
        /// colour and clip planes): by day the bright panorama and sky; at night a dark street with its lamps, neither
        /// black nor day-bright; identical with and without the rig (it never sees itself).
        /// </summary>
        [Test]
        public void CaptureFollowsThePanoramaState()
        {
            var refl = Open("istanbul_street", out var rig);
            var pano = refl.Panorama;
            var p = refl.Probe;
            float day = Capture(p, pano, 20.4);
            float night = Capture(p, pano, -37.4);
            rig.gameObject.SetActive(false);
            float nightNoRig = Capture(p, pano, -37.4);
            rig.gameObject.SetActive(true);
            TestContext.WriteLine("capture mean luminance: day " + day + ", night " + night);
            Assert.Greater(day, 0.1f, "day: the lit street and sky");
            Assert.Greater(night, 0.002f, "night: the lamps and lit facades, not black");
            Assert.Less(night, day * 0.4f, "night: a dark street well below the day (its HDR lamps lift the mean: 0.25 of the day measured)");
            Assert.AreEqual(nightNoRig, night, 1e-5f, "the rig is not in its own reflections");
        }

        // ---------------- fix wave: probe cost, telescope view ----------------

        /// <summary>At 600x the Sun moves 0.5 deg every 0.2 s: within one real second the probe renders once.</summary>
        [Test]
        public void ManySunStepsWithinOneSecondRenderOnce()
        {
            var refl = Open("istanbul_street", out _);
            Assert.IsTrue(refl.Look.Camera.isActiveAndEnabled, "naked eye on");
            float t0 = Time.realtimeSinceStartup + 100f; // well past OnEnable's own render
            Assert.IsTrue(refl.Tick(10f, 3f, t0), "first change: renders");
            int count = refl.RenderCount;
            for (int i = 1; i <= 50; i++)
                Assert.IsFalse(refl.Tick(10f + i, 3f, t0 + i * 0.019f), "step " + i + " within the second");
            Assert.AreEqual(count, refl.RenderCount, "50 Sun steps of 1 deg in 0.95 s: no more renders");
            Assert.IsFalse(refl.Tick(-30f, 4f, t0 + 0.999f), "exposure and Sun changed, still within the second");
            Assert.IsTrue(refl.Tick(-30f, 4f, t0 + 1.0f), "a second later: renders the latest state");
            Assert.AreEqual(count + 1, refl.RenderCount);
            Assert.AreEqual(-30f, refl.RenderedSunAltDeg);
            Assert.IsFalse(refl.Tick(-30f, 4f, t0 + 5f), "nothing changed: no render, however long");
            Assert.GreaterOrEqual(TelescopeReflections.MinRealSeconds, 1f);
        }

        /// <summary>Telescope view on (naked-eye camera off): the Sun moves, nothing renders; back to the naked eye: renders.</summary>
        [Test]
        public void TelescopeViewSkipsRenders()
        {
            var refl = Open("istanbul_street", out _);
            var cam = refl.Look.Camera;
            float t0 = Time.realtimeSinceStartup + 100f;
            Assert.IsTrue(refl.Tick(10f, 3f, t0));
            int count = refl.RenderCount;
            cam.enabled = false;
            try
            {
                for (int i = 1; i <= 10; i++) Assert.IsFalse(refl.Tick(10f + 2f * i, 3f, t0 + 2f * i), "telescope view, step " + i);
                Assert.AreEqual(count, refl.RenderCount, "Sun moved 20 deg over 20 s in the telescope view: no render");
            }
            finally { cam.enabled = true; }
            Assert.IsTrue(refl.Tick(30f, 3f, t0 + 21f), "naked eye again: renders at once");
            Assert.AreEqual(count + 1, refl.RenderCount);
            Assert.AreEqual(30f, refl.RenderedSunAltDeg);
        }

        // ---------------- fix wave: the capture-only ground where there is no panorama ----------------

        [Test]
        public void GroundOnlyWhereThereIsNoPanorama()
        {
            var street = Open("istanbul_street", out _);
            Assert.IsNull(street.Ground, "the street's probe sees its panorama's own ground");
            Assert.IsNull(GameObject.Find(TelescopeReflections.GroundName));

            var refl = Open("alqueva", out var rig);
            Assert.IsNull(refl.Panorama);
            var g = refl.Ground;
            Assert.IsNotNull(g, "Alqueva (graybox): " + TelescopeReflections.GroundName);
            Assert.IsFalse(g.enabled, "never drawn by a camera: enabled only during the probe's own captures");
            Assert.IsFalse(g.transform.IsChildOf(rig.transform), "not one of the rig's parts");
            Assert.AreNotEqual(0, refl.Probe.cullingMask & (1 << g.gameObject.layer), "in the probe's mask");
            Assert.AreEqual(ShadowCastingMode.Off, g.shadowCastingMode);
            Assert.AreEqual("Universal Render Pipeline/Unlit", g.sharedMaterial.shader.name);
            var mesh = g.GetComponent<MeshFilter>().sharedMesh;
            Assert.IsNotNull(mesh, "disc built on enable");
            Assert.GreaterOrEqual(mesh.bounds.extents.x, 400f, "reaches the horizon");
            Assert.AreEqual(rig.transform.position.y + TelescopeReflections.GroundLift, g.transform.position.y, 1e-3f, "just over the graybox ground");
            Assert.Less(g.transform.position.y, refl.Probe.transform.position.y + refl.Probe.center.y - refl.Probe.size.y * 0.5f,
                "under the probe's box");
            refl.CaptureImmediate(20.4);
            Assert.IsFalse(g.enabled, "off again after a capture");
        }

        [Test]
        public void GroundRadianceFollowsTheSun()
        {
            Assert.AreEqual(TelescopeReflections.DayGround, TelescopeReflections.GroundRadiance(20.4));
            Assert.AreEqual(TelescopeReflections.DayGround, TelescopeReflections.GroundRadiance(1.0));
            Assert.AreEqual(TelescopeReflections.DuskGround, TelescopeReflections.GroundRadiance(-5.9));
            Assert.AreEqual(TelescopeReflections.NightGround, TelescopeReflections.GroundRadiance(-37.4));
            float prev = 0f;
            for (float alt = -40f; alt <= 30f; alt += 0.25f)
            {
                float l = Lum(TelescopeReflections.GroundRadiance(alt));
                Assert.GreaterOrEqual(l + 1e-6f, prev, "never darker as the Sun rises (" + alt + ")");
                prev = l;
            }
            Assert.Greater(Lum(TelescopeReflections.NightGround), 0.005f, "night: dark, not black");
            Assert.Less(Lum(TelescopeReflections.NightGround), Lum(TelescopeReflections.DuskGround), "night under dusk");
        }

        private static float Lum(Color c) => 0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b;

        [Test]
        public void OnlyTheProbesOwnCaptureDrawsTheGround()
        {
            var go = new GameObject("cam (test)");
            try
            {
                var cam = go.AddComponent<Camera>();
                var centre = new Vector3(3f, 1.3f, -2f);
                go.transform.position = centre;
                cam.cameraType = CameraType.Reflection;
                Assert.IsTrue(TelescopeReflections.IsOwnCapture(cam, centre), "this probe's face camera");
                go.transform.position = centre + Vector3.right * 0.5f;
                Assert.IsFalse(TelescopeReflections.IsOwnCapture(cam, centre), "another probe");
                go.transform.position = centre;
                cam.cameraType = CameraType.Game;
                Assert.IsFalse(TelescopeReflections.IsOwnCapture(cam, centre), "the naked eye standing there");
                cam.cameraType = CameraType.SceneView;
                Assert.IsFalse(TelescopeReflections.IsOwnCapture(cam, centre), "the editor's Scene view");
                Assert.IsFalse(TelescopeReflections.IsOwnCapture(null, centre));
            }
            finally { UnityEngine.Object.DestroyImmediate(go); }
        }

        /// <summary>
        /// The 80 mm's steel and aluminium, as the eye sees them beside the scope (frames lit like Play by
        /// ShotRunner.LightLikePlay, probe captured for that Sun): at Alqueva at least 0.6 x the street's at the same
        /// Sun altitude by day, at a low Sun and at dusk; at night dark but not black, and darker than the lamp-lit
        /// street. Before the fix (same measure): day 0.23x, low Sun 0.17x, dusk 0.06x, night 0.09x.
        /// </summary>
        [TestCase(20.4, 2026, 12, 16, 8, 13)]
        [TestCase(5.0, 2026, 12, 16, 7, 10)]
        [TestCase(-5.9, 2026, 12, 15, 16, 19)]
        [TestCase(-37.4, 2026, 12, 15, 18, 23)]
        public void AlquevaMetalReadsLikeTheStreet(double sunAlt, int y, int mo, int d, int fromHour, int toHour)
        {
            var from = new DateTime(y, mo, d, fromHour, 0, 0);
            var to = new DateTime(y, mo, d, toHour, 59, 0);
            float street = MetalLuminance("istanbul_street", sunAlt, from, to);
            float alq = MetalLuminance("alqueva", sunAlt, from, to);
            TestContext.WriteLine("Sun " + sunAlt + ": metal street " + street.ToString("F4") + ", Alqueva " + alq.ToString("F4") +
                ", ratio " + (alq / street).ToString("F2"));
            Assert.Greater(street, 0f);
            if (sunAlt > -12.0)
                Assert.GreaterOrEqual(alq, 0.6f * street, "Alqueva at least 0.6 x the street");
            else
            {
                Assert.Greater(alq, 0.008f, "night: dark, not black (0.004 before)");
                Assert.Less(alq, street, "night: darker than the lamp-lit street");
            }
        }

        /// <summary>
        /// Fix wave: ShotRunner's edit-mode shots light the scene as Play does (CPB's t5 shots did not: saved night
        /// RenderSettings, no Sun, no reflection): panorama weights, StreetLighting's Sun/ambient/reflection, and
        /// the telescope probe rendered once for that Sun.
        /// </summary>
        [Test]
        public void ShotRunnerLightsLikePlay()
        {
            var refl = Open("istanbul_street", out _);
            var rootGo = new GameObject("GameRoot (test)");
            rootGo.AddComponent<GameClock>();
            var root = rootGo.AddComponent<GameRoot>();
            string save = Path.Combine(Path.GetTempPath(), "sd_test_refl_" + Guid.NewGuid().ToString("N") + ".json");
            root.SavePath = save;
            try
            {
                root.Boot();
                root.Progress.LocationId = "istanbul_street";
                root.Progress.JdUt = root.CurrentLocation.LocalToJdUt(new DateTime(2026, 12, 16, 11, 5, 0));
                root.RebuildSnapshot();
                var snap = root.Snapshot;
                Assert.AreEqual(20.4, snap.Sun.Horizontal.AltDeg, 0.2);
                var street = UnityEngine.Object.FindFirstObjectByType<StreetLighting>();
                Assert.AreEqual(0f, RenderSettings.reflectionIntensity, 1e-4f, "the saved scene: night lighting");
                StarDiscovery.EditorTools.ShotRunner.LightLikePlay(snap);
                Assert.AreEqual(1f, refl.Panorama.DayWeight, 1e-4f, "day panorama");
                Assert.IsTrue(street.Sun.enabled, "the Sun light on");
                Assert.Greater(street.Sun.intensity, 1f);
                Assert.AreEqual(1f, RenderSettings.reflectionIntensity, 1e-4f, "day reflections");
                Assert.AreEqual(AmbientMode.Custom, RenderSettings.ambientMode);
                Assert.AreEqual(ReflectionProbeMode.Custom, refl.Probe.mode, "probe rendered now (RenderProbe does nothing in edit mode)");
                Assert.AreEqual(TelescopeReflections.Resolution, refl.Probe.customBakedTexture.width);
                Assert.AreEqual(20.4f, refl.RenderedSunAltDeg, 0.2f);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
                if (File.Exists(save)) File.Delete(save);
            }
        }

        /// <summary>Mean linear luminance of the shown scope's steel/aluminium/chrome pixels, eye aimed at the scope.</summary>
        private static float MetalLuminance(string locId, double sunAlt, DateTime from, DateTime to)
        {
            Open(locId, out var rig);
            var rootGo = new GameObject("GameRoot (test)");
            rootGo.AddComponent<GameClock>();
            var root = rootGo.AddComponent<GameRoot>();
            string save = Path.Combine(Path.GetTempPath(), "sd_test_refl_" + Guid.NewGuid().ToString("N") + ".json");
            root.SavePath = save;
            Material white = null, black = null;
            try
            {
                root.Boot();
                root.Progress.LocationId = locId;
                var loc = root.CurrentLocation;
                DateTime best = from; double bestD = double.MaxValue;
                for (var t = from; t <= to; t = t.AddMinutes(1))
                {
                    double a = SkyModel.SolarSystem(loc.LocalToJdUt(t), loc)[0].Horizontal.AltDeg;
                    if (Math.Abs(a - sunAlt) < bestD) { bestD = Math.Abs(a - sunAlt); best = t; }
                }
                Assert.Less(bestD, 0.2, locId + ": a time with the Sun at " + sunAlt);
                root.Progress.JdUt = loc.LocalToJdUt(best);
                root.RebuildSnapshot();
                var snap = root.Snapshot;
                var sky = UnityEngine.Object.FindFirstObjectByType<StarDiscovery.Game.Sky.SkyRig>();
                sky.Init(root.Catalog, loc);
                Assert.IsTrue(rig.Show("scope_80"));
                rig.SetEyepiece("ep_25");
                rig.SetFilter(false);
                rig.PointAt(new Horizontal(30, 200));
                rig.Settle();
                var cam = sky.Look.Camera;
                Vector3 toScope = rig.transform.position + Vector3.up * 0.9f - cam.transform.position;
                sky.Look.SetAim(new Horizontal(Mathf.Asin(toScope.normalized.y) * Mathf.Rad2Deg, Mathf.Atan2(toScope.x, toScope.z) * Mathf.Rad2Deg));
                sky.Apply(snap, snap.JdUt, sky.Look.CurrentAim);
                cam.cullingMask = ViewLayers.NakedMask;
                StarDiscovery.EditorTools.ShotRunner.LightLikePlay(snap);
                var p = rig.GetComponentInChildren<TelescopeReflections>(true).Probe;
                Assert.AreEqual(ReflectionProbeMode.Custom, p.mode, "LightLikePlay rendered the probe");
                Assert.IsNotNull(p.customBakedTexture);

                const int W = 480, H = 270;
                var img = Grab(cam, W, H);
                var shader = Shader.Find("Universal Render Pipeline/Unlit");
                white = new Material(shader);
                white.SetColor("_BaseColor", Color.white);
                black = new Material(shader);
                black.SetColor("_BaseColor", Color.black);
                var rends = rig.GetComponentsInChildren<Renderer>();
                var saved = new Material[rends.Length][];
                for (int i = 0; i < rends.Length; i++)
                {
                    saved[i] = rends[i].sharedMaterials;
                    var m = new Material[saved[i].Length];
                    for (int k = 0; k < m.Length; k++)
                    {
                        string n = saved[i][k] != null ? saved[i][k].name : "";
                        m[k] = n.StartsWith("TS_Steel") || n.StartsWith("TS_Aluminium") || n.StartsWith("TS_Chrome") ? white : black;
                    }
                    rends[i].sharedMaterials = m;
                }
                cam.cullingMask = ViewLayers.Bit(ViewLayers.Foreground);
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = Color.black;
                var mask = Grab(cam, W, H);
                for (int i = 0; i < rends.Length; i++) rends[i].sharedMaterials = saved[i];
                var px = img.GetPixels();
                var mk = mask.GetPixels();
                double sum = 0;
                int n2 = 0;
                for (int i = 0; i < px.Length; i++)
                    if (mk[i].r > 0.5f) { sum += 0.2126 * px[i].r + 0.7152 * px[i].g + 0.0722 * px[i].b; n2++; }
                UnityEngine.Object.DestroyImmediate(img);
                UnityEngine.Object.DestroyImmediate(mask);
                Assert.Greater(n2, 1000, locId + ": the scope's metal in frame");
                return (float)(sum / n2);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
                if (white != null) UnityEngine.Object.DestroyImmediate(white);
                if (black != null) UnityEngine.Object.DestroyImmediate(black);
                if (File.Exists(save)) File.Delete(save);
            }
        }

        private static Texture2D Grab(Camera cam, int w, int h)
        {
            var rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear) { antiAliasing = 1 };
            rt.Create();
            var prevT = cam.targetTexture;
            var prevA = RenderTexture.active;
            try
            {
                cam.targetTexture = rt;
                cam.aspect = (float)w / h;
                cam.Render();
                RenderTexture.active = rt;
                var tex = new Texture2D(w, h, TextureFormat.RGBAHalf, false, true);
                tex.ReadPixels(new Rect(0, 0, w, h), 0, 0, false);
                tex.Apply();
                return tex;
            }
            finally
            {
                cam.targetTexture = prevT;
                RenderTexture.active = prevA;
                cam.ResetAspect();
                rt.Release();
                UnityEngine.Object.DestroyImmediate(rt);
            }
        }

        private static float Capture(ReflectionProbe p, PanoramaRig pano, double sunAlt)
        {
            pano.MarkDirty();
            pano.Apply(sunAlt);
            var go = new GameObject("capture (test)");
            var cam = go.AddComponent<Camera>();
            var rt = new RenderTexture(64, 64, 24, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
            var tex = new Texture2D(64, 64, TextureFormat.RGBAHalf, false, true);
            double sum = 0; int n = 0;
            try
            {
                go.transform.position = p.transform.position;
                cam.fieldOfView = 90f;
                cam.aspect = 1f;
                cam.cullingMask = p.cullingMask;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = p.backgroundColor;
                cam.nearClipPlane = p.nearClipPlane;
                cam.farClipPlane = p.farClipPlane;
                cam.targetTexture = rt;
                var dirs = new[] { Vector3.forward, Vector3.back, Vector3.left, Vector3.right, Vector3.up, Vector3.down };
                foreach (var d in dirs)
                {
                    go.transform.rotation = Quaternion.LookRotation(d, Mathf.Abs(d.y) > 0.5f ? Vector3.forward : Vector3.up);
                    cam.Render();
                    var prev = RenderTexture.active;
                    RenderTexture.active = rt;
                    tex.ReadPixels(new Rect(0, 0, 64, 64), 0, 0, false);
                    RenderTexture.active = prev;
                    foreach (var c in tex.GetPixels()) { sum += 0.2126 * c.r + 0.7152 * c.g + 0.0722 * c.b; n++; }
                }
            }
            finally
            {
                cam.targetTexture = null;
                UnityEngine.Object.DestroyImmediate(go);
                UnityEngine.Object.DestroyImmediate(tex);
                rt.Release();
                UnityEngine.Object.DestroyImmediate(rt);
            }
            return (float)(sum / n);
        }
    }
}
