using System.Collections.Generic;
using System.Text;
using NUnit.Framework;
using StarDiscovery.Game;
using StarDiscovery.Game.Locations;
using StarDiscovery.Game.Telescope;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace StarDiscovery.Tests
{
    /// <summary>
    /// The 3D cobble disc against the panorama at its edge (r 4 m), by day, dusk and night (CPB fix). Rendered from the
    /// eye in the saved street scene with StreetLighting's full lighting for that Sun (the Play-mode look), twice per
    /// view: A as the game draws it, B with the disc and its feather ring hidden, so the panorama's own ground shows in
    /// the same pixels. Everything is compared against B, which takes out the ground's own light gradient (Cycles'
    /// ground is darker inward toward the lamps' far side, ~0.93 over half a metre).
    /// </summary>
    public class ForegroundSeamTests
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
            // Reopening discards the lighting the test applied (StreetLighting sets RenderSettings and the Sun).
            if (!string.IsNullOrEmpty(_previous)) EditorSceneManager.OpenScene(_previous, OpenSceneMode.Single);
            else EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        }

        public struct Profile
        {
            /// <summary>Band centres (m from the disc centre).</summary>
            public float[] Radius;
            /// <summary>Mean linear colour per band, as drawn (A) and panorama only (B), over every sampled azimuth.</summary>
            public Color[] A, B;
            public int Azimuths;
            /// <summary>Per-azimuth A/B luminance in the solid disc (r 2.6-3.0), sorted.</summary>
            public float[] SolidRatios;

            public static float Lum(Color c) => 0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b;

            private Color Mean(Color[] x, float r0, float r1)
            {
                Color s = Color.clear; int n = 0;
                for (int i = 0; i < Radius.Length; i++) if (Radius[i] >= r0 && Radius[i] <= r1) { s += x[i]; n++; }
                return s / Mathf.Max(1, n);
            }

            /// <summary>
            /// Just inside vs just outside the edge (r 3.75-3.95 vs 4.05-4.25), relative to the panorama's own ratio
            /// there: 1 = the edge adds no step.
            /// </summary>
            public float EdgeLumRatio =>
                (Lum(Mean(A, 3.75f, 3.95f)) / Lum(Mean(A, 4.05f, 4.25f))) / (Lum(Mean(B, 3.75f, 3.95f)) / Lum(Mean(B, 4.05f, 4.25f)));

            /// <summary>Chromaticity (r, b fractions) difference across the edge in A minus that in B.</summary>
            public float EdgeChroma
            {
                get
                {
                    Vector2 a = Chroma(Mean(A, 3.75f, 3.95f)) - Chroma(Mean(A, 4.05f, 4.25f));
                    Vector2 b = Chroma(Mean(B, 3.75f, 3.95f)) - Chroma(Mean(B, 4.05f, 4.25f));
                    return (a - b).magnitude;
                }
            }

            /// <summary>
            /// Largest step between neighbouring 0.1 m bands that A adds over B's own, from r 3.0 out (the feather and
            /// the edge: no ring there). Inside the solid disc single bands differ by up to ~2.5 % from cobble to
            /// cobble (the 3D bake and the panorama sample the stones at different resolutions), so those are left out.
            /// </summary>
            public float MaxBandStep
            {
                get
                {
                    float m = 0f;
                    for (int i = 0; i + 1 < Radius.Length; i++)
                    {
                        if (Radius[i] < 3.0f) continue;
                        float a = Lum(A[i]) / Lum(A[i + 1]), b = Lum(B[i]) / Lum(B[i + 1]);
                        m = Mathf.Max(m, Mathf.Abs(a / b - 1f));
                    }
                    return m;
                }
            }

            /// <summary>The 3D disc against the panorama in the same pixels, inside the feather (r 2.6-3.0).</summary>
            public float SolidLumRatio => Lum(Mean(A, 2.6f, 3.0f)) / Lum(Mean(B, 2.6f, 3.0f));
            public float SolidChroma => (Chroma(Mean(A, 2.6f, 3.0f)) - Chroma(Mean(B, 2.6f, 3.0f))).magnitude;

            private static Vector2 Chroma(Color c) { float s = c.r + c.g + c.b; return new Vector2(c.r / s, c.b / s); }

            public override string ToString()
            {
                var sb = new StringBuilder();
                sb.Append("azimuths " + Azimuths + ", edge lum " + EdgeLumRatio.ToString("F3") + ", edge chroma " + EdgeChroma.ToString("F4")
                    + ", max band step " + MaxBandStep.ToString("F3") + ", solid A/B " + SolidLumRatio.ToString("F3")
                    + " (p10 " + SolidRatios[SolidRatios.Length / 10].ToString("F2") + ", p90 " + SolidRatios[SolidRatios.Length * 9 / 10].ToString("F2")
                    + "), solid chroma " + SolidChroma.ToString("F4") + "\n  r:A/B");
                for (int i = 0; i < Radius.Length; i++) sb.Append(" " + Radius[i].ToString("F2") + ":" + (Lum(A[i]) / Lum(B[i])).ToString("F3"));
                return sb.ToString();
            }
        }

        /// <summary>
        /// Lights the open street scene for that Sun (StreetLighting with scene lighting, PanoramaRig weights), hides
        /// the telescope, and reads the disc edge from the eye: 6 views (yaw every 60 deg, pitch -40), 0.1 m bands
        /// from 2.6 to 4.4 m, azimuths every 5 deg except the bench's side (240-320).
        /// </summary>
        public static Profile Measure(double sunAltDeg, double sunAzDeg)
        {
            var look = Object.FindFirstObjectByType<LookController>();
            var cam = look.Camera;
            var pano = Object.FindFirstObjectByType<PanoramaRig>();
            var sl = Object.FindFirstObjectByType<StreetLighting>();
            var fg = GameObject.Find(StarDiscovery.EditorTools.StreetSetup.ForegroundName);
            var cobbles = fg.transform.Find("galata_foreground/FG_Cobbles") ?? FindDeep(fg.transform, "FG_Cobbles");
            var feather = fg.transform.Find(StarDiscovery.EditorTools.StreetSetup.FeatherName);
            var rig = Object.FindFirstObjectByType<TelescopeRig>(FindObjectsInactive.Include);
            bool rigWas = rig != null && rig.gameObject.activeSelf;
            if (rig != null) rig.gameObject.SetActive(false);
            var keep = look.CurrentAim;

            pano.transform.position = cam.transform.position;
            pano.MarkDirty();
            pano.Apply(sunAltDeg);
            sl.Apply(sunAltDeg, sunAzDeg, true);

            Vector3 c = fg.transform.position;
            float gy = c.y + 0.012f;
            var radii = new List<float>();
            for (float r = 2.65f; r < 4.4f; r += 0.1f) radii.Add(r);
            var A = new Color[radii.Count]; var B = new Color[radii.Count];
            var solid = new List<float>();
            int az = 0;
            const int W = 960, H = 540;
            try
            {
                for (int view = 0; view < 6; view++)
                {
                    float yaw = view * 60f;
                    look.SetAim(new StarDiscovery.Core.Horizontal(-40.0, yaw));
                    var a = Render(cam, W, H);
                    cobbles.gameObject.SetActive(false);
                    if (feather != null) feather.gameObject.SetActive(false);
                    var b = Render(cam, W, H);
                    cobbles.gameObject.SetActive(true);
                    if (feather != null) feather.gameObject.SetActive(true);
                    for (float d = yaw - 27.5f; d < yaw + 27.5f; d += 5f)
                    {
                        float aDeg = Mathf.Repeat(d, 360f);
                        if (aDeg > 240f && aDeg < 320f) continue; // the bench and its shadow
                        var ca = new Color[radii.Count]; var cb = new Color[radii.Count];
                        bool ok = true;
                        for (int i = 0; i < radii.Count && ok; i++)
                            ok = Sample(cam, a, b, W, H, c, gy, aDeg, radii[i] - 0.05f, radii[i] + 0.05f, out ca[i], out cb[i]);
                        if (!ok) continue;
                        for (int i = 0; i < radii.Count; i++) { A[i] += ca[i]; B[i] += cb[i]; }
                        Color sa = (ca[0] + ca[1] + ca[2] + ca[3]), sb = (cb[0] + cb[1] + cb[2] + cb[3]);
                        solid.Add(Profile.Lum(sa) / Profile.Lum(sb));
                        az++;
                    }
                }
            }
            finally
            {
                look.SetAim(keep);
                if (rig != null) rig.gameObject.SetActive(rigWas);
            }
            for (int i = 0; i < radii.Count; i++) { A[i] /= Mathf.Max(1, az); B[i] /= Mathf.Max(1, az); }
            solid.Sort();
            return new Profile { Radius = radii.ToArray(), A = A, B = B, Azimuths = az, SolidRatios = solid.ToArray() };
        }

        private static Transform FindDeep(Transform t, string name)
        {
            if (t.name == name) return t;
            foreach (Transform ch in t) { var f = FindDeep(ch, name); if (f != null) return f; }
            return null;
        }

        private static Color[] Render(Camera cam, int w, int h)
        {
            var rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
            var prevT = cam.targetTexture; var prevA = RenderTexture.active;
            try
            {
                cam.targetTexture = rt;
                cam.Render();
                RenderTexture.active = rt;
                var t = new Texture2D(w, h, TextureFormat.RGBAHalf, false, true);
                t.ReadPixels(new Rect(0, 0, w, h), 0, 0, false);
                var px = t.GetPixels();
                Object.DestroyImmediate(t);
                return px;
            }
            finally
            {
                cam.targetTexture = prevT; RenderTexture.active = prevA;
                rt.Release(); Object.DestroyImmediate(rt);
            }
        }

        /// <summary>Mean of A and B over a patch (r0..r1, az +-2.5 deg) of ground; false when it is off screen.</summary>
        private static bool Sample(Camera cam, Color[] a, Color[] b, int W, int H, Vector3 c, float gy, float azDeg, float r0, float r1,
            out Color ma, out Color mb)
        {
            ma = mb = Color.clear; int n = 0;
            for (float r = r0; r <= r1 + 1e-4f; r += (r1 - r0) / 4f)
                for (float da = -2.5f; da <= 2.51f; da += 0.5f)
                {
                    float t = (azDeg + da) * Mathf.Deg2Rad;
                    var sp = cam.WorldToViewportPoint(new Vector3(c.x + r * Mathf.Sin(t), gy, c.z + r * Mathf.Cos(t)));
                    if (sp.z <= 0f || sp.x < 0.02f || sp.x > 0.98f || sp.y < 0.02f || sp.y > 0.98f) return false;
                    int i = (int)(sp.y * H) * W + (int)(sp.x * W);
                    ma += a[i]; mb += b[i]; n++;
                }
            ma /= n; mb /= n;
            return true;
        }

        // Sun positions of the playtest shots: 2026-12-16 11:05 (day), 2026-12-15 18:07 (dusk), 21:00 (night).
        [TestCase("day", 20.4, 152.0)]
        [TestCase("dusk", -5.9, 244.1)]
        [TestCase("night", -37.4, 270.3)]
        public void DiscEdgeMatchesThePanorama(string state, double alt, double az)
        {
            var p = Measure(alt, az);
            TestContext.WriteLine(state + ": " + p);
            Assert.Greater(p.Azimuths, 40, "enough of the edge on screen");
            Assert.AreEqual(1f, p.EdgeLumRatio, 0.05f, state + ": luminance just inside / just outside the edge (vs the panorama's own)");
            Assert.Less(p.EdgeChroma, 0.01f, state + ": hue step across the edge");
            Assert.Less(p.MaxBandStep, 0.03f, state + ": no ring: no 0.1 m band steps more than 3 % beyond the panorama's own gradient");
        }

        /// <summary>
        /// Inside the feather (r 2.6-3.0) the 3D disc is the panorama's ground in the same pixels within 5 % and the
        /// same hue, at the matched states and between them (sunrise, the day-dusk and dusk-night blends): the
        /// foreground light follows PanoramaRig's weights, not the Sun's altitude alone.
        /// </summary>
        [TestCase("day", 20.4, 152.0)]
        [TestCase("low sun", 2.0, 232.0)]
        [TestCase("day-dusk blend", -1.8, 236.0)]
        [TestCase("dusk", -5.9, 244.1)]
        [TestCase("dusk-night blend", -11.0, 252.0)]
        [TestCase("night", -37.4, 270.3)]
        public void SolidDiscMatchesThePanorama(string state, double alt, double az)
        {
            var p = Measure(alt, az);
            TestContext.WriteLine(state + ": " + p);
            Assert.AreEqual(1f, p.SolidLumRatio, 0.05f, state + ": 3D disc / panorama, same pixels");
            Assert.Less(p.SolidChroma, 0.01f, state + ": hue");
        }

        [Test]
        public void FeatherRingWired()
        {
            var pano = Object.FindFirstObjectByType<PanoramaRig>();
            Assert.IsNotNull(pano.FeatherRenderer, "PanoramaRig.FeatherRenderer");
            var f = pano.FeatherRenderer;
            Assert.IsNotNull(f.GetComponent<PanoramaFeather>());
            Assert.AreEqual(StarDiscovery.EditorTools.StreetSetup.ForegroundName, f.transform.parent.name, "child of the Foreground root (the disc centre)");
            Assert.AreEqual(Vector3.zero, f.transform.localPosition);
            Assert.AreEqual(LayerMask.NameToLayer(ViewLayers.Foreground), f.gameObject.layer, "naked eye only");
            Assert.AreEqual("StarDiscovery/PanoramaFeather", f.sharedMaterial.shader.name);
            Assert.AreEqual(UnityEngine.Rendering.ShadowCastingMode.Off, f.shadowCastingMode);
            var m = f.GetComponent<MeshFilter>().sharedMesh;
            Assert.IsNotNull(m, "ring mesh built");
            Assert.AreEqual(PanoramaFeather.OuterRadius, m.bounds.extents.x, 0.01f);
            Assert.LessOrEqual(f.sharedMaterial.GetFloat("_FeatherOuter"), 4f, "whole before the disc ends");
            Assert.GreaterOrEqual(f.sharedMaterial.GetFloat("_FeatherInner"), PanoramaFeather.InnerRadius);
            Assert.Greater(PanoramaFeather.Lift, 0.012f, "above the disc");
        }

        /// <summary>
        /// Fix wave: the ring is freed when the component is disabled (a script reload disables and re-enables every
        /// component and clears its non-serialized fields), so reloads never pile up orphaned DontSave rings.
        /// </summary>
        [Test]
        public void FeatherRingNeverLeaks()
        {
            var f = Object.FindFirstObjectByType<PanoramaFeather>();
            Assert.IsNotNull(f);
            int Rings()
            {
                int n = 0;
                foreach (var m in Resources.FindObjectsOfTypeAll<Mesh>()) if (m.name == "PanoramaFeatherRing") n++;
                return n;
            }
            int before = Rings();
            Assert.GreaterOrEqual(before, 1, "the scene's ring");
            for (int i = 0; i < 20; i++) { f.enabled = false; f.enabled = true; }
            Assert.AreEqual(before, Rings(), "20 disable/enable cycles (as 20 script reloads): no new rings");
            var mf = f.GetComponent<MeshFilter>();
            Assert.AreSame(f.RingMesh, mf.sharedMesh, "the filter shows the live ring");
            var ring = f.RingMesh;
            f.enabled = false;
            Assert.IsTrue(ring == null, "disabled: its ring is destroyed");
            Assert.IsNull(mf.sharedMesh, "and no longer on the filter");
            Assert.AreEqual(before - 1, Rings());
            f.enabled = true;
            Assert.AreEqual(before, Rings());
        }

        /// <summary>The feather shader samples the panorama exactly as the panorama does (same mapping lines).</summary>
        [Test]
        public void FeatherShaderUsesThePanoramaMapping()
        {
            string pano = System.IO.File.ReadAllText("Assets/Shaders/Panorama.shader");
            string feather = System.IO.File.ReadAllText("Assets/Shaders/PanoramaFeather.shader");
            foreach (var line in new[]
            {
                "float az = atan2(d.x, d.z) * (0.5 / PI);",
                "float u = frac(az);",
                "float v = 0.5 + asin(clamp(d.y, -1.0, 1.0)) / PI;",
                "Accumulate(t.rgb, t.a, _Weights.z, _Exposure.z, col, alpha);",
                "Accumulate(c, a, _Weights.x, _Exposure.x, col, alpha);",
                "#define PANO_OPAQUE_ALPHA 0.97",
            })
            {
                StringAssert.Contains(line, pano, "Panorama.shader");
                StringAssert.Contains(line, feather, "PanoramaFeather.shader");
            }
        }
    }
}
