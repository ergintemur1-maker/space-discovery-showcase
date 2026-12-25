using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using StarDiscovery.Core;
using StarDiscovery.Game;
using StarDiscovery.Game.Locations;
using StarDiscovery.Game.Sky;
using StarDiscovery.Game.Telescope;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace StarDiscovery.Tests
{
    /// <summary>
    /// Fix wave A: the filtered Sun never shows through a roof. Render queues: stars / planet points (3000) under the
    /// dimmer (3040), the filtered Sun (3045) after it, the roofs (panorama / roofline 3050, dimmed by _ScopeFilterDim)
    /// over the Sun, the field stop (4000) last. A GPU readback draws the real materials in queue order.
    /// </summary>
    public class FilteredSunTests
    {
        private const string MatDir = "Assets/Art/Materials/";
        private const string PanoDir = "Assets/Art/Panoramas/";
        private readonly List<UnityEngine.Object> _objs = new List<UnityEngine.Object>();
        private string _save;

        [TearDown]
        public void TearDown()
        {
            foreach (var o in _objs) if (o != null) UnityEngine.Object.DestroyImmediate(o);
            _objs.Clear();
            Shader.SetGlobalFloat(TelescopeView.ScopeFilterDimId, 1f);
            if (_save != null)
                foreach (var f in Directory.GetFiles(Path.GetDirectoryName(_save), Path.GetFileName(_save) + "*")) File.Delete(f);
        }

        private static Material Mat(string name)
        {
            var m = AssetDatabase.LoadAssetAtPath<Material>(MatDir + name + ".mat");
            Assert.IsNotNull(m, name);
            return m;
        }

        [Test]
        public void RenderQueues_StarsDimmerSunRoofsFieldStop()
        {
            int dim = Mat("Mat_FilterDimmer").renderQueue;
            Assert.AreEqual(TelescopeView.DimmerQueue, dim, "dimmer");
            Assert.AreEqual(TelescopeView.FieldStopQueue, Mat("Mat_FieldStop").renderQueue, "field stop");
            foreach (var under in new[] { "Mat_TelescopeStars", "Mat_TelescopePoints", "Mat_StarField", "Mat_PlanetPoints", "Mat_SolarBody", "Mat_SaturnRing", "Mat_MilkyWay", "Mat_SkyDome" })
                Assert.Less(Mat(under).renderQueue, dim, under + " is dimmed by the filter");
            Assert.Less(dim, SolarSystemRenderer.SunFilteredQueue, "the filtered Sun after the dimmer");
            foreach (var roof in new[] { "Mat_PanoramaScope", "Mat_Roofline" })
            {
                Assert.AreEqual(TelescopeView.RoofQueue, Mat(roof).renderQueue, roof);
                Assert.Less(SolarSystemRenderer.SunFilteredQueue, Mat(roof).renderQueue, roof + " covers the filtered Sun");
            }
            Assert.Less(TelescopeView.RoofQueue, TelescopeView.FieldStopQueue);
            foreach (var path in new[] { "Assets/Shaders/PanoramaScope.shader", "Assets/Shaders/Roofline.shader" })
                StringAssert.Contains("_ScopeFilterDim", File.ReadAllText(path), path + " dims itself with the filter");
            Assert.AreEqual(TelescopeView.FilterTransmission, TelescopeView.ScopeFilterDim(true));
            Assert.AreEqual(1f, TelescopeView.ScopeFilterDim(false));
        }

        /// <summary>
        /// Eyepiece-like view (2 deg) at the Sun with the filter on, drawn with the game's materials in render-queue
        /// order over a sky-blue clear: dimmer, filtered Sun (SolarSystemRenderer after SetSolarFilter), telescope
        /// panorama (PanoramaRig, day). Sun at az 250, alt 20 is behind the near west wall (mask 26.9 deg): the centre is
        /// roof, dimmed like the sky, no disc. Control: alt 32 (open sky) shows the disc; and with the old queue (3950,
        /// after the roofs) the hidden Sun would be painted over the roof.
        /// </summary>
        [Test]
        public void SunBehindARoof_IsCoveredByTheRoof_WithTheFilterOn()
        {
            var loc = PanoramaTests.Street();
            Assert.Greater(loc.MaskAltAt(250) - 20.0, 3.0, "az 250 alt 20 is well behind the wall");
            var solar = SolarWithFilter();
            var sunMat = solar.MaterialFor("sun");
            Assert.AreEqual(SolarSystemRenderer.SunFilteredQueue, sunMat.renderQueue);
            var sunT = solar.transform.Find("sun");
            Assert.IsNotNull(sunT, "sun body");
            var rig = DayPanorama();
            Shader.SetGlobalFloat(TelescopeView.ScopeFilterDimId, TelescopeView.ScopeFilterDim(true));
            Shader.SetGlobalFloat("_ScopeApertureM", 0.05f);

            bool asyncWas = ShaderUtil.allowAsyncCompilation;
            ShaderUtil.allowAsyncCompilation = false; // real shaders, not the placeholder, on first use
            float behind, open, oldQueue, sky, noSun;
            try
            {
                behind = CentreLum(sunT, sunMat, rig, new Horizontal(20, 250), SolarSystemRenderer.SunFilteredQueue, out sky);
                open = CentreLum(sunT, sunMat, rig, new Horizontal(32, 250), SolarSystemRenderer.SunFilteredQueue, out _);
                oldQueue = CentreLum(sunT, sunMat, rig, new Horizontal(20, 250), 3950, out _);
                noSun = CentreLum(sunT, sunMat, rig, new Horizontal(20, 250), SolarSystemRenderer.SunFilteredQueue, out _, false);
            }
            finally { ShaderUtil.allowAsyncCompilation = asyncWas; }
            Debug.Log($"[FWA] filtered Sun centre luminance: behind the roof {behind:0.0000}, open sky {open:0.0000}, old queue 3950 behind the roof {oldQueue:0.0000}; same roof without a Sun {noSun:0.0000}; dimmed sky {sky:0.0000}");
            Assert.Greater(open, 0.3f, "control: the filtered disc in open sky");
            Assert.Less(behind, 0.02f, "behind the roof: no disc");
            Assert.Less(behind, 2f * sky + 0.001f, "the roof is about as dim as the filtered sky");
            Assert.Less(behind - noSun, 2e-4f, "no Sun ghost through the roof (BC7 alpha ~0.99 counts as solid)");
            Assert.Greater(oldQueue, 0.3f, "with the old queue the disc was drawn over the roof (the bug this guards)");
        }

        private SolarSystemRenderer SolarWithFilter()
        {
            _save = Path.Combine(Path.GetTempPath(), "sd_fsun_" + Guid.NewGuid().ToString("N") + ".json");
            var go = new GameObject("GameRoot"); _objs.Add(go);
            go.AddComponent<GameClock>();
            var root = go.AddComponent<GameRoot>();
            root.SavePath = _save;
            root.Boot();
            root.Progress.LocationId = "istanbul_street";
            root.Progress.JdUt = root.CurrentLocation.LocalToJdUt(new DateTime(2026, 12, 16, 12, 30, 0));
            root.RebuildSnapshot();
            var s = root.Snapshot;
            var r = new GameObject("Solar").AddComponent<SolarSystemRenderer>();
            _objs.Add(r.gameObject);
            r.Configure(Mat("Mat_SolarBody"), Mat("Mat_TelescopePoints"), new[]
            {
                new SolarSystemRenderer.BodyMap { id = "sun", map = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Art/Planets/2k_sun.jpg") },
            });
            r.Apply(s, s.JdUt, Vector3.zero, 6.0, 2f, SkyMath.HorizonRotation(s.JdUt, s.Location));
            r.SetSolarFilter(true);
            foreach (var id in new[] { "sun", "moon", "planet:mercury", "planet:venus", "planet:mars", "planet:jupiter", "planet:saturn" })
            {
                var m = r.MaterialFor(id);
                if (m != null) _objs.Add(m);
            }
            return r;
        }

        private PanoramaRig DayPanorama()
        {
            var go = new GameObject("RigTest"); _objs.Add(go);
            go.SetActive(false);
            go.AddComponent<MeshFilter>();
            go.AddComponent<MeshRenderer>().sharedMaterial = Mat("Mat_Panorama");
            var rig = go.AddComponent<PanoramaRig>();
            var child = new GameObject("Scope");
            child.transform.SetParent(go.transform, false);
            child.AddComponent<MeshFilter>();
            rig.ScopeRenderer = child.AddComponent<MeshRenderer>();
            rig.ScopeRenderer.sharedMaterial = Mat("Mat_PanoramaScope");
            Texture T(string f) { var t = AssetDatabase.LoadAssetAtPath<Texture>(PanoDir + f); Assert.IsNotNull(t, f); return t; }
            rig.Night = T("galata_night.exr"); rig.NightAlpha = T("galata_night_alpha.png");
            rig.Dusk = T("galata_dusk.png"); rig.Day = T("galata_day.png"); rig.Depth = T("galata_depth.exr");
            go.SetActive(true);
            rig.Apply(20.0); // the Sun is up: the day panorama
            return rig;
        }

        /// <summary>Draws the scene in render-queue order with the Sun at aim and the camera on it; mean linear luminance of the centre 3 x 3.</summary>
        private float CentreLum(Transform sunT, Material sunMat, PanoramaRig rig, Horizontal aim, int sunQueue, out float sky, bool drawSun = true)
        {
            const int size = 64;
            Vector3 dir = SkyMath.ToUnity(aim);
            var sunMatrix = Matrix4x4.TRS(dir * SolarSystemRenderer.Distance, sunT.rotation, sunT.localScale);
            var dimMat = Mat("Mat_FilterDimmer");
            var scope = rig.ScopeRenderer;
            var mpb = new MaterialPropertyBlock();
            scope.GetPropertyBlock(mpb);
            var quad = TelescopeView.OverlayQuad(); _objs.Add(quad);
            var draws = new List<(int queue, Action<CommandBuffer> draw)>
            {
                (dimMat.renderQueue, c => c.DrawMesh(quad, Matrix4x4.identity, dimMat, 0, 0)),
                (sunQueue, c => { if (drawSun) c.DrawMesh(sunT.GetComponent<MeshFilter>().sharedMesh, sunMatrix, sunMat, 0, 0); }),
                (scope.sharedMaterial.renderQueue, c => c.DrawMesh(scope.GetComponent<MeshFilter>().sharedMesh, Matrix4x4.identity, scope.sharedMaterial, 0, 0, mpb)),
            };
            var rt = RenderTexture.GetTemporary(size, size, 24, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
            var read = new Texture2D(size, size, TextureFormat.RGBAHalf, false, true); _objs.Add(read);
            var prev = RenderTexture.active;
            var cmd = new CommandBuffer { name = "FilteredSunTests" };
            Color clear = new Color(0.25f, 0.45f, 0.9f); // stands in for the day sky dome (drawn first, dimmed)
            try
            {
                var view = Matrix4x4.TRS(Vector3.zero, Quaternion.Euler(-(float)aim.AltDeg, (float)aim.AzDeg, 0f), new Vector3(1f, 1f, -1f)).inverse;
                cmd.SetRenderTarget(rt);
                cmd.ClearRenderTarget(true, true, clear);
                cmd.SetViewProjectionMatrices(view, Matrix4x4.Perspective(2f, 1f, 10f, 2000f));
                cmd.SetGlobalVector("_WorldSpaceCameraPos", Vector4.zero);
                foreach (var d in draws.OrderBy(x => x.queue)) d.draw(cmd);
                Graphics.ExecuteCommandBuffer(cmd);
                RenderTexture.active = rt;
                read.ReadPixels(new Rect(0, 0, size, size), 0, 0, false);
                read.Apply(false);
            }
            finally
            {
                cmd.Release();
                RenderTexture.active = prev;
                RenderTexture.ReleaseTemporary(rt);
            }
            var px = read.GetPixels();
            float sum = 0f;
            for (int y = size / 2 - 1; y <= size / 2 + 1; y++)
                for (int x = size / 2 - 1; x <= size / 2 + 1; x++)
                {
                    var c = px[y * size + x];
                    sum += 0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b;
                }
            sky = (0.2126f * clear.r + 0.7152f * clear.g + 0.0722f * clear.b) * TelescopeView.FilterTransmission;
            return sum / 9f;
        }
    }
}
