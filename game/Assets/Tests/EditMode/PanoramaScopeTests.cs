using System.IO;
using System.Text;
using NUnit.Framework;
using StarDiscovery.Game.Locations;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;

namespace StarDiscovery.Tests
{
    /// <summary>
    /// Plan 2a Task 10, the panorama in the telescope: defocus blur (D / d) and its depth map, the tower inset, the
    /// telescope shader against its C# twin, and the street scene's wiring.
    /// </summary>
    public class PanoramaScopeTests
    {
        public const string DepthPath = "Assets/Art/Panoramas/galata_depth.exr";
        public const string ScopeShaderFile = "Shaders/PanoramaScope.shader";

        // ------------------------------------------------------------------ blur (C# twin)

        [TestCase(0.050f, 30f, 0.09549f, TestName = "Blur_50mm_Roof30m")]
        [TestCase(0.050f, 124f, 0.02310f, TestName = "Blur_50mm_Tower124m")]
        [TestCase(0.024f, 30f, 0.04584f, TestName = "Blur_Finder24mm_Roof30m")]
        [TestCase(0.080f, 20f, 0.22918f, TestName = "Blur_80mm_Roof20m")]
        public void BlurDiamDeg_IsApertureOverDistance(float apertureM, float distM, float expectedDeg)
        {
            Assert.AreEqual(expectedDeg, PanoramaMapping.BlurDiamDeg(apertureM, distM), 1e-4);
            Assert.AreEqual(apertureM / distM * 180.0 / System.Math.PI, PanoramaMapping.BlurDiamDeg(apertureM, distM), 1e-5);
        }

        [Test]
        public void BlurDiamDeg_SkyIsSharp_AndNearIsClamped()
        {
            Assert.Less(PanoramaMapping.BlurDiamDeg(0.08f, PanoramaMapping.SkyDepthM), 1e-4f, "sky: no blur");
            Assert.AreEqual(PanoramaMapping.BlurDiamDeg(0.05f, PanoramaMapping.MinDepthM), PanoramaMapping.BlurDiamDeg(0.05f, 0.1f), 1e-6, "clamped below MinDepthM");
            Assert.Greater(PanoramaMapping.BlurDiamDeg(0.05f, 10f), PanoramaMapping.BlurDiamDeg(0.05f, 20f), "nearer is blurrier");
        }

        // ------------------------------------------------------------------ inset (C# twin)

        [Test]
        public void InsetUv_CornersAndCentre()
        {
            var r = PanoramaMapping.TowerInsetDeg;
            Assert.AreEqual(Vector2.zero, PanoramaMapping.InsetUv(r.x, r.z, r));
            Assert.AreEqual(Vector2.one, PanoramaMapping.InsetUv(r.y, r.w, r));
            var c = PanoramaMapping.InsetUv(0.5f * (r.x + r.y), 0.5f * (r.z + r.w), r);
            Assert.AreEqual(0.5f, c.x, 1e-6);
            Assert.AreEqual(0.5f, c.y, 1e-6);
        }

        [Test]
        public void InsetWeight_OneInside_FadesToZeroAtTheBorder()
        {
            var r = PanoramaMapping.TowerInsetDeg;
            float f = PanoramaMapping.InsetFadeDeg;
            Assert.AreEqual(1f, PanoramaMapping.InsetWeight(160f, 18f, r, f), "tower centre");
            Assert.AreEqual(0f, PanoramaMapping.InsetWeight(r.x, 18f, r, f), "left border");
            Assert.AreEqual(0f, PanoramaMapping.InsetWeight(r.x - 1f, 18f, r, f), "outside");
            Assert.AreEqual(0.5f, PanoramaMapping.InsetWeight(160f, r.w - 0.5f * f, r, f), 1e-5, "half way into the top fade");
            // The tower (az 155..165 up to the spire tip at 22.3 deg) is wholly at weight 1.
            for (float az = 155f; az <= 165f; az += 0.5f)
                for (float alt = 13f; alt <= 23f; alt += 0.5f)
                    Assert.AreEqual(1f, PanoramaMapping.InsetWeight(az, alt, r, f), "az " + az + " alt " + alt);
        }

        // ------------------------------------------------------------------ shader twin

        [Test]
        public void ScopeShader_HasTheTwinLines()
        {
            string src = File.ReadAllText(Path.Combine(Application.dataPath, ScopeShaderFile));
            foreach (var line in PanoramaMapping.ShaderLines)
                StringAssert.Contains(line, src, "PanoramaScope.shader no longer has: " + line);
            foreach (var line in PanoramaMapping.ScopeShaderLines)
                StringAssert.Contains(line, src, "PanoramaScope.shader no longer has: " + line);
            StringAssert.Contains("_AlphaCut (\"Alpha below this is sky\", Float) = 0.05", src, "same alpha cut as the naked eye");
        }

        /// <summary>The C# twins of the pinned degToUv / gradient-scale lines (ScopeShader_HasTheTwinLines checks the source).</summary>
        [Test]
        public void DegToUv_AndGradientScale_Twins()
        {
            var e = PanoramaMapping.DegToUv(0f);
            Assert.AreEqual(1f / 360f, e.x, 1e-9f); Assert.AreEqual(1f / 180f, e.y, 1e-9f);
            Assert.AreEqual(1f / (360f * 0.5f), PanoramaMapping.DegToUv(60f).x, 1e-6f, "1 deg of arc at 60 deg altitude is 2 deg of azimuth");
            Assert.AreEqual(1f / (360f * 0.05f), PanoramaMapping.DegToUv(89.9f).x, 1e-6f, "clamped near the zenith");
            Assert.AreEqual(1f, PanoramaMapping.GradientScale(0.001f, 0.01f), "never scaled down");
            Assert.AreEqual(5f, PanoramaMapping.GradientScale(0.05f, 0.01f), 1e-5f, "footprint = radius");
            Assert.AreEqual(1f, PanoramaMapping.GradientScale(0f, 0f), "sky: no blur");
        }

        /// <summary>PanoramaRig.Apply gives the scope renderer the same textures, weights and exposure as the naked one.</summary>
        [Test]
        public void Apply_PushesTheSameWeightsAndExposure_ToTheScopeRenderer()
        {
            var tex = new Texture2D(4, 2);
            var go = new GameObject("RigTest");
            try
            {
                go.SetActive(false);
                go.AddComponent<MeshFilter>();
                var naked = go.AddComponent<MeshRenderer>();
                var rig = go.AddComponent<PanoramaRig>();
                var child = new GameObject("Scope");
                child.transform.SetParent(go.transform, false);
                child.AddComponent<MeshFilter>();
                rig.ScopeRenderer = child.AddComponent<MeshRenderer>();
                rig.Night = rig.NightAlpha = rig.Dusk = rig.Day = rig.Depth = tex;
                rig.Exposure = new Vector3(1.5f, 0.75f, 2f);
                int before = PanoramaRig.ActiveCount;
                go.SetActive(true);
                Assert.IsTrue(rig.ScopeReady);
                Assert.AreEqual(before + 1, PanoramaRig.ActiveCount, "counted: scope renderer + depth");
                foreach (double alt in new[] { -20.0, -6.0, -1.8, 5.0 })
                {
                    rig.Apply(alt);
                    var a = new MaterialPropertyBlock(); var b = new MaterialPropertyBlock();
                    naked.GetPropertyBlock(a); rig.ScopeRenderer.GetPropertyBlock(b);
                    var w = PanoramaRig.Weights(alt);
                    PanoramaTests.AssertVec(w, a.GetVector("_Weights"), "naked weights at " + alt);
                    PanoramaTests.AssertVec(w, b.GetVector("_Weights"), "scope weights at " + alt);
                    PanoramaTests.AssertVec(rig.Exposure, a.GetVector("_Exposure"), "naked exposure");
                    PanoramaTests.AssertVec(rig.Exposure, b.GetVector("_Exposure"), "scope exposure");
                    Assert.AreEqual(tex, b.GetTexture("_DuskTex"), "scope dusk texture");
                    Assert.AreEqual(tex, b.GetTexture("_DepthTex"), "scope depth");
                }
                go.SetActive(false);
                Assert.AreEqual(before, PanoramaRig.ActiveCount, "uncounted on disable");

                // Without a depth map the rig does not count and its scope renderer stays off (the ring shows instead).
                rig.Depth = null;
                LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("no Depth map"));
                go.SetActive(true);
                Assert.IsFalse(rig.ScopeReady);
                Assert.AreEqual(before, PanoramaRig.ActiveCount, "no depth: not counted");
                Assert.IsFalse(rig.ScopeRenderer.enabled, "scope renderer off without depth");
            }
            finally
            {
                Object.DestroyImmediate(go);
                Object.DestroyImmediate(tex);
            }
        }

        [Test]
        public void ScopeShader_Compiles()
        {
            var s = Shader.Find("StarDiscovery/PanoramaScope");
            Assert.IsNotNull(s, "shader");
            Assert.IsTrue(s.isSupported, "supported");
            Assert.IsFalse(ShaderUtil.ShaderHasError(s), "compile errors");
        }

        // ------------------------------------------------------------------ depth map

        /// <summary>
        /// Depth R against the colour mapping: the depth roofline (first hit from the top) agrees with the content mask
        /// within 0.2 deg at every integer azimuth (as PanoramaAlphaMatchesMask does for the colour alpha), so depth and
        /// colour share u = az/360, v = 0.5 + alt/180. Spot checks: the tower (az 160, alt 18) is far (> 100 m; it
        /// stands 124 m from the eye in galata_street.blend), a near roof (az 250, alt 27) is < 60 m, the sky is
        /// SkyDepthM, and G (blur distance) is never farther than R.
        /// </summary>
        [Test]
        public void DepthMap_MatchesColourMapping_AndSpots()
        {
            var loc = PanoramaTests.Street();
            var px = ReadDepth(out int w, out int h);
            Assert.AreEqual(4096, w, "width");
            Assert.AreEqual(2048, h, "height");

            float R(double az, double alt) => px[Index(w, h, az, alt)].x;
            float G(double az, double alt) => px[Index(w, h, az, alt)].y;
            Assert.Greater(R(160, 18), 100f, "tower body");
            Assert.Less(R(160, 18), 150f, "tower body (124 m in the scene)");
            Assert.Less(R(250, 27), 60f, "near roof");
            Assert.Greater(R(250, 27), 10f, "near roof");
            Assert.GreaterOrEqual(R(250, 35), PanoramaMapping.SkyDepthM * 0.99f, "sky");
            Assert.GreaterOrEqual(R(160, 30), PanoramaMapping.SkyDepthM * 0.99f, "sky above the tower");
            Assert.Less(R(0, -30), 10f, "street below the eye");

            // G <= R everywhere (sampled), and the roof's blur distance reaches just above its edge.
            for (int i = 0; i < px.Length; i += 97) Assert.LessOrEqual(px[i].y, px[i].x + 1e-3f, "G <= R at " + i);
            double edge250 = loc.MaskAltAt(250);
            Assert.Less(G(250, edge250 + 0.1), 60f, "roof blur reaches 0.1 deg above the edge");
            Assert.GreaterOrEqual(G(250, edge250 + 1.0), PanoramaMapping.SkyDepthM * 0.99f, "and stops well before 1 deg");

            // Roofline from the depth map vs the content mask (hit = R < sky / 2).
            var hit = new float[w * h];
            for (int i = 0; i < hit.Length; i++) hit[i] = px[i].x < PanoramaMapping.SkyDepthM * 0.5f ? 1f : 0f;
            var sb = new StringBuilder("az: mask / depth roofline distance\n");
            int bad = 0;
            double maxDist = 0;
            for (int az = 0; az < 360; az++)
            {
                if (PanoramaTests.NearLamp(loc, az)) continue;
                double mask = loc.MaskAltAt(az);
                int c0 = (int)System.Math.Floor(az / 360.0 * w - 0.5);
                int span = (int)System.Math.Ceiling(PanoramaTests.SearchDeg / 360.0 * w);
                double dist = double.MaxValue;
                for (int k = c0 - span; k <= c0 + 1 + span; k++)
                {
                    double colAz = (k + 0.5) * 360.0 / w;
                    double e = PanoramaTests.EdgeAlt(hit, w, h, PanoramaTests.Mod(k, w));
                    double daz = (colAz - az) * System.Math.Cos(mask * System.Math.PI / 180.0);
                    dist = System.Math.Min(dist, System.Math.Sqrt(daz * daz + (e - mask) * (e - mask)));
                }
                maxDist = System.Math.Max(maxDist, dist);
                bool ok = dist <= PanoramaTests.EdgeToleranceDeg;
                if (!ok) bad++;
                sb.AppendFormat("{0,3}: {1,6:0.000}  dist {2:0.000}{3}\n", az, mask, dist, ok ? "" : "  <-- OUT");
            }
            sb.AppendFormat("max distance {0:0.000} deg\n", maxDist);
            File.WriteAllText(Path.Combine(Application.dataPath, "../Temp/depth-vs-mask.txt"), sb.ToString());
            Assert.AreEqual(0, bad, sb.ToString());
        }

        // ------------------------------------------------------------------ scene

        [Test]
        public void StreetScene_ScopePanoramaIsWired()
        {
            string previous = EditorSceneManager.GetActiveScene().path;
            try
            {
                EditorSceneManager.OpenScene(PanoramaTests.ScenePath, OpenSceneMode.Single);
                var rig = Object.FindFirstObjectByType<PanoramaRig>(FindObjectsInactive.Include);
                Assert.IsNotNull(rig, "PanoramaRig");
                var r = rig.ScopeRenderer;
                Assert.IsNotNull(r, "ScopeRenderer");
                Assert.AreEqual(rig.transform, r.transform.parent, "child of the rig (moves with the eye)");
                Assert.AreEqual(LayerMask.NameToLayer(ViewLayers.PanoramaScope), r.gameObject.layer, "layer");
                Assert.AreEqual("StarDiscovery/PanoramaScope", r.sharedMaterial.shader.name, "shader");
                Assert.AreEqual(UnityEngine.Rendering.ShadowCastingMode.Off, r.shadowCastingMode, "no shadows");
                Assert.IsNotNull(rig.Depth, "Depth");
                Assert.IsNotNull(rig.TowerNight, "TowerNight");
                Assert.IsNotNull(rig.TowerNightAlpha, "TowerNightAlpha");
                Assert.IsNotNull(rig.TowerDusk, "TowerDusk");
                Assert.IsNotNull(rig.TowerDay, "TowerDay");
                var span = PanoramaMapping.TowerInsetDeg;
                int iw = Mathf.RoundToInt((span.y - span.x) * PanoramaMapping.TowerInsetPxPerDeg);
                int ih = Mathf.RoundToInt((span.w - span.z) * PanoramaMapping.TowerInsetPxPerDeg);
                foreach (var t in new[] { rig.TowerNight, rig.TowerNightAlpha, rig.TowerDusk, rig.TowerDay })
                {
                    Assert.AreEqual(iw, t.width, t.name + " width");
                    Assert.AreEqual(ih, t.height, t.name + " height");
                    Assert.AreEqual(TextureWrapMode.Clamp, t.wrapModeU, t.name + " clamp");
                }
                Assert.AreEqual(TextureFormat.RGHalf, ((Texture2D)rig.Depth).format, "depth RGHalf");
                Assert.AreEqual(1, rig.Depth.mipmapCount, "depth has no mips");
                Assert.AreEqual(TextureFormat.BC6H, ((Texture2D)rig.TowerNight).format, "night inset HDR");
                Assert.AreEqual(TextureFormat.BC7, ((Texture2D)rig.TowerDusk).format, "dusk inset");
                Assert.AreEqual(TextureFormat.BC7, ((Texture2D)rig.TowerDay).format, "day inset");
                var ring = Object.FindFirstObjectByType<RooflineMesh>(FindObjectsInactive.Include);
                Assert.IsNotNull(ring, "the roofline ring stays (collider, rules)");
                Assert.IsNotNull(ring.GetComponent<MeshCollider>(), "ring collider");
            }
            finally
            {
                if (!string.IsNullOrEmpty(previous)) EditorSceneManager.OpenScene(previous, OpenSceneMode.Single);
            }
        }

        // ------------------------------------------------------------------ helpers

        private static int Index(int w, int h, double az, double alt)
        {
            int x = PanoramaTests.Mod((int)System.Math.Floor(az / 360.0 * w), w);
            int y = Mathf.Clamp((int)System.Math.Floor((90.0 - alt) / 180.0 * h), 0, h - 1); // row 0 = top
            return y * w + x;
        }

        /// <summary>The imported depth texture read back through the GPU (it is not CPU-readable): (R, G), rows top-down.</summary>
        private static Vector2[] ReadDepth(out int w, out int h)
        {
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(DepthPath);
            Assert.IsNotNull(tex, DepthPath);
            w = tex.width; h = tex.height;
            var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.RGFloat, RenderTextureReadWrite.Linear);
            var prev = RenderTexture.active;
            var read = new Texture2D(w, h, TextureFormat.RGFloat, false, true);
            try
            {
                Graphics.Blit(tex, rt);
                RenderTexture.active = rt;
                read.ReadPixels(new Rect(0, 0, w, h), 0, 0, false);
                read.Apply(false);
                var data = read.GetPixelData<Vector2>(0);
                var outp = new Vector2[w * h];
                // Unity rows go bottom-up; flip so row 0 is the image's top row (zenith).
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                        outp[y * w + x] = data[(h - 1 - y) * w + x];
                return outp;
            }
            finally
            {
                RenderTexture.active = prev;
                RenderTexture.ReleaseTemporary(rt);
                Object.DestroyImmediate(read);
            }
        }
    }
}
