using System.IO;
using System.Text;
using NUnit.Framework;
using StarDiscovery.Core;
using StarDiscovery.Game.Locations;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace StarDiscovery.Tests
{
    /// <summary>Galata panorama: day/dusk/night weights, and the night alpha against the content horizon mask.</summary>
    public class PanoramaTests
    {
        public const string AlphaPath = "Art/Panoramas/galata_night_alpha.png";
        public const string ScenePath = "Assets/Scenes/Loc_istanbul_street.unity";
        public const double EdgeToleranceDeg = 0.2;
        /// <summary>Azimuths this close to a glare lamp are skipped: the near lamp is Foreground (in the mask, not in the panorama).</summary>
        public const double LampExcludeDeg = 3.0;
        /// <summary>Azimuth half-window searched for the nearest roofline point.</summary>
        public const double SearchDeg = 0.25;

        // ------------------------------------------------------------------ weights

        [Test]
        public void Weights_SumToOne_FromMinus30To30()
        {
            for (double alt = -30.0; alt <= 30.0 + 1e-9; alt += 0.5)
            {
                var w = PanoramaRig.Weights(alt);
                Assert.AreEqual(1.0, w.x + w.y + w.z, 1e-5, "alt " + alt);
                Assert.That(w.x >= 0f && w.y >= 0f && w.z >= 0f, "non-negative at alt " + alt);
            }
        }

        [Test]
        public void Weights_Minus20_IsPureNight()
        {
            var w = PanoramaRig.Weights(-20.0);
            AssertVec(new Vector3(1f, 0f, 0f), w, "pure night");
        }

        [Test]
        public void Weights_Plus10_IsPureDay()
        {
            var w = PanoramaRig.Weights(10.0);
            AssertVec(new Vector3(0f, 0f, 1f), w, "pure day");
        }

        [Test]
        public void Weights_BandEdges()
        {
            AssertVec(new Vector3(0f, 0f, 1f), PanoramaRig.Weights(-0.8), "day from -0.8");
            AssertVec(new Vector3(1f, 0f, 0f), PanoramaRig.Weights(-12.0), "night from -12");
            AssertVec(new Vector3(0f, 1f, 0f), PanoramaRig.Weights(-6.0), "dusk in between");
            Assert.AreEqual(0.5f, PanoramaRig.Weights(-1.8).z, 1e-5);             // 2 degree fades
            Assert.AreEqual(0.5f, PanoramaRig.Weights(-11.0).x, 1e-5);
        }

        internal static void AssertVec(Vector3 expected, Vector3 actual, string what, float tol = 1e-6f)
        {
            Assert.AreEqual(expected.x, actual.x, tol, what + " x");
            Assert.AreEqual(expected.y, actual.y, tol, what + " y");
            Assert.AreEqual(expected.z, actual.z, tol, what + " z");
        }

        /// <summary>Both shaders drop a state below the 0.05 alpha cut (sky) and scale it by its weight; pinned to the source.</summary>
        [Test]
        public void AlphaCutAndWeight_TwinMatchesTheShader()
        {
            string src = File.ReadAllText(Path.Combine(Application.dataPath, "Shaders/Panorama.shader"));
            StringAssert.Contains(PanoramaMapping.CutLine, src, "Panorama.shader no longer has: " + PanoramaMapping.CutLine);
            StringAssert.Contains("_AlphaCut (\"Alpha below this is sky\", Float) = 0.05", src, "cut default");
            Assert.AreEqual(0.05f, PanoramaMapping.AlphaCut);
            Assert.AreEqual(0f, PanoramaMapping.StateFactor(0.049f, 1f), "below the cut: sky");
            Assert.AreEqual(1f, PanoramaMapping.StateFactor(0.05f, 1f), "at the cut (step is >=)");
            Assert.AreEqual(0.25f, PanoramaMapping.StateFactor(0.8f, 0.25f), 1e-7f, "weight");
            Assert.AreEqual(0f, PanoramaMapping.StateFactor(0.8f, 0f), "zero weight");
            // A BC7-compressed solid wall (alpha ~0.99) is fully opaque: no Sun ghost through the roof.
            foreach (var f in new[] { "Shaders/Panorama.shader", "Shaders/PanoramaScope.shader" })
            {
                string sh = File.ReadAllText(Path.Combine(Application.dataPath, f));
                StringAssert.Contains("#define PANO_OPAQUE_ALPHA 0.97", sh, f);
                StringAssert.Contains("saturate(alpha / PANO_OPAQUE_ALPHA)", sh, f);
            }
            Assert.AreEqual(1f, PanoramaMapping.OutputAlpha(0.975f));
            Assert.AreEqual(1f, PanoramaMapping.OutputAlpha(0.97f), 1e-6f);
            Assert.AreEqual(0.5f / 0.97f, PanoramaMapping.OutputAlpha(0.5f), 1e-6f);
            Assert.AreEqual(0f, PanoramaMapping.OutputAlpha(0f));
        }

        // ------------------------------------------------------------------ direction -> uv (shader twin)

        [TestCase(0f, 0f, 1f, 0f, 0.5f, TestName = "DirToUv_North")]
        [TestCase(1f, 0f, 0f, 0.25f, 0.5f, TestName = "DirToUv_East")]
        [TestCase(0f, 0f, -1f, 0.5f, 0.5f, TestName = "DirToUv_South")]
        [TestCase(-1f, 0f, 0f, 0.75f, 0.5f, TestName = "DirToUv_West")]
        [TestCase(0f, 1f, 0f, 0f, 1f, TestName = "DirToUv_Zenith")]
        [TestCase(0f, -1f, 0f, 0f, 0f, TestName = "DirToUv_Nadir")]
        public void DirToUv_Cardinals(float x, float y, float z, float u, float v)
        {
            var uv = PanoramaMapping.DirToUv(new Vector3(x, y, z));
            Assert.AreEqual(u, uv.x, 1e-6, "u");
            Assert.AreEqual(v, uv.y, 1e-6, "v");
        }

        /// <summary>
        /// Any (az, alt), aimed like the cameras (Euler(-alt, az, 0) * forward): u = az/360, v = 0.5 + alt/180, which is
        /// the panorama's column/row convention (column x -> az = (x + 0.5) * 360 / W, North at the left edge).
        /// </summary>
        [Test]
        public void DirToUv_MatchesAzAltGrid()
        {
            for (int az = 0; az < 360; az += 15)
                for (int alt = -75; alt <= 75; alt += 15)
                {
                    var d = Quaternion.Euler(-alt, az, 0f) * Vector3.forward;
                    var uv = PanoramaMapping.DirToUv(d);
                    double du = uv.x - az / 360.0;
                    du -= System.Math.Round(du); // u wraps at North
                    Assert.AreEqual(0.0, du, 1e-5, "u at az " + az + " alt " + alt);
                    Assert.AreEqual(0.5 + alt / 180.0, uv.y, 1e-5, "v at az " + az + " alt " + alt);
                }
        }

        /// <summary>The C# twin and the shader say the same thing: its mapping lines are in Panorama.shader verbatim.</summary>
        [Test]
        public void DirToUv_TwinLinesAreInTheShader()
        {
            string src = File.ReadAllText(Path.Combine(Application.dataPath, "Shaders/Panorama.shader"));
            foreach (var line in PanoramaMapping.ShaderLines)
                StringAssert.Contains(line, src, "Panorama.shader no longer has: " + line);
        }

        // ------------------------------------------------------------------ alpha vs mask

        /// <summary>
        /// The content mask IS the panorama's roofline (tools/mask_from_alpha.py: 3600 samples of the night alpha's
        /// alpha = 0.5 edge, the same geometry as dusk/day), checked at EVERY one of the 8192 full-resolution columns.
        /// The measure is the angular distance from the column's edge point to the mask curve (MaskAltAt within
        /// +-0.3 deg, cos(alt) on azimuth): on slopes and flat roofs that is the vertical gap; at a wall corner that
        /// falls between two 0.1 deg samples the mask's steep 0.1 deg ramp passes right by the corner, so the corner
        /// column does not count as a many-degree error. At least 99 % of columns within 0.25 deg, none beyond 0.5
        /// except ThinFeatures (none needed today). The vertical-only gap is logged (Temp/panorama-vs-mask.txt).
        /// Nothing is excluded for the near lamp: it never reaches the roofline.
        /// </summary>
        [Test]
        public void PanoramaAlphaMatchesMask_EveryColumn()
        {
            var loc = Street();
            Assert.AreEqual(3600, loc.HorizonMaskDeg.Length, "0.1 deg mask");
            var a = LoadAlpha(out int w, out int h, 1);
            Assert.AreEqual(8192, w, "full-resolution columns");
            int within = 0, beyond = 0, vertBad = 0;
            double maxDist = 0.0, maxDistAz = 0.0, maxVert = 0.0;
            var sb = new StringBuilder("column az: panorama edge / mask, distance (only columns over 0.1 deg)\n");
            for (int c = 0; c < w; c++)
            {
                double az = (c + 0.5) * 360.0 / w;
                double e = EdgeAlt(a, w, h, c);
                double vert = System.Math.Abs(e - loc.MaskAltAt(az));
                maxVert = System.Math.Max(maxVert, vert);
                if (vert > 0.25) vertBad++;
                double cosE = System.Math.Cos(e * System.Math.PI / 180.0), dist = double.MaxValue;
                for (int k = -60; k <= 60; k++)
                {
                    double daz = k * 0.005;
                    double dm = loc.MaskAltAt(az + daz) - e, dx = daz * cosE;
                    dist = System.Math.Min(dist, System.Math.Sqrt(dx * dx + dm * dm));
                }
                if (dist > maxDist) { maxDist = dist; maxDistAz = az; }
                if (dist <= EdgeToleranceColumnDeg) within++;
                if (dist > MaxColumnDeg && !InThinFeature(az)) beyond++;
                if (dist > 0.1) sb.AppendFormat("{0,8:0.000}: {1,6:0.000} / {2,6:0.000}  dist {3:0.000}\n", az, e, loc.MaskAltAt(az), dist);
            }
            double frac = (double)within / w;
            sb.AppendFormat("within {0} deg: {1:0.000} %; max distance {2:0.000} deg at az {3:0.000}; vertical gap > 0.25 deg at {4} columns " +
                "(wall corners between samples), max {5:0.00}\n", EdgeToleranceColumnDeg, 100.0 * frac, maxDist, maxDistAz, vertBad, maxVert);
            File.WriteAllText(Path.Combine(Application.dataPath, "../Temp/panorama-vs-mask.txt"), sb.ToString());
            Assert.GreaterOrEqual(frac, 0.99, sb.ToString());
            Assert.AreEqual(0, beyond, sb.ToString());
        }

        /// <summary>Per-column tolerance of PanoramaAlphaMatchesMask_EveryColumn (99 % of columns).</summary>
        public const double EdgeToleranceColumnDeg = 0.25;
        /// <summary>No column beyond this, except ThinFeatures.</summary>
        public const double MaxColumnDeg = 0.5;
        /// <summary>
        /// Azimuth ranges (deg) of features thinner than a mask sample that may miss MaxColumnDeg (finials, chimney
        /// pots narrower than 0.1 deg). Empty: the 0.1 deg mask follows every column of the current panorama.
        /// </summary>
        public static readonly Vector2[] ThinFeatures = new Vector2[0];

        private static bool InThinFeature(double az)
        {
            foreach (var r in ThinFeatures) if (az >= r.x && az <= r.y) return true;
            return false;
        }

        /// <summary>
        /// Cross-check with Blender: the content mask (alpha edge) against the eye raycast of the same scene
        /// (art/blender/out/galata_mask.json, 1 deg; galata_mask_0p1.json, 0.1 deg, when it exists): within 0.5 deg for
        /// at least 98 % of the raycast's samples (the raycast skips thin=True cables, the alpha sees overhangs).
        /// </summary>
        [Test]
        public void ContentMask_AgreesWithTheBlenderRaycast()
        {
            var loc = Street();
            string dir = Path.GetFullPath(Path.Combine(Application.dataPath, "../../art/blender/out"));
            int files = 0;
            foreach (var (name, n) in new[] { ("galata_mask.json", 360), ("galata_mask_0p1.json", 3600) })
            {
                string path = Path.Combine(dir, name);
                if (!File.Exists(path)) continue;
                string txt = File.ReadAllText(path).Trim().TrimStart('[').TrimEnd(']');
                var parts = txt.Split(',');
                Assert.AreEqual(n, parts.Length, name);
                int ok = 0;
                double max = 0.0;
                for (int i = 0; i < n; i++)
                {
                    double ray = double.Parse(parts[i], System.Globalization.CultureInfo.InvariantCulture);
                    double d = System.Math.Abs(loc.MaskAltAt(i * 360.0 / n) - ray);
                    max = System.Math.Max(max, d);
                    if (d <= 0.5) ok++;
                }
                Debug.Log($"{name}: {100.0 * ok / n:0.00} % within 0.5 deg of the alpha mask, max {max:0.000}");
                Assert.GreaterOrEqual((double)ok / n, 0.98, name);
                files++;
            }
            Assert.Greater(files, 0, "no raycast mask in " + dir);
        }

        /// <summary>The sky stays clean: every full-resolution alpha pixel above max(mask) + 0.5 degrees is exactly 0.</summary>
        [Test]
        public void PanoramaAlphaIsZeroAboveMaskMax()
        {
            var loc = Street();
            double max = 0.0;
            foreach (double m in loc.HorizonMaskDeg) max = System.Math.Max(max, m);
            var a = LoadAlpha(out int w, out int h, 1);
            double limit = max + 0.5;
            int rows = 0, nonZero = 0;
            for (int r = 0; r < h; r++)
            {
                double alt = 90.0 - (r + 0.5) * 180.0 / h; // r counts from the top row
                if (alt - 90.0 / h <= limit) break;      // whole pixel above the limit
                rows++;
                for (int c = 0; c < w; c++) if (a[r * w + c] != 0f) nonZero++;
            }
            Assert.Greater(rows, h / 4, "rows checked");
            Assert.AreEqual(0, nonZero, "alpha > 0 above " + limit.ToString("0.00") + " deg");
        }

        // ------------------------------------------------------------------ scene

        [Test]
        public void StreetScene_HasOnePanoramaRig_AndNoGraybox()
        {
            string previous = EditorSceneManager.GetActiveScene().path;
            try
            {
                var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
                foreach (var go in scene.GetRootGameObjects())
                    Assert.AreNotEqual("Graybox", go.name, "Graybox root left in the street scene");
                var rigs = Object.FindObjectsByType<PanoramaRig>(FindObjectsInactive.Include, FindObjectsSortMode.None);
                Assert.AreEqual(1, rigs.Length, "PanoramaRig count");
                var rig = rigs[0];
                Assert.IsNotNull(rig.Night, "Night");
                Assert.IsNotNull(rig.NightAlpha, "NightAlpha");
                Assert.IsNotNull(rig.Dusk, "Dusk");
                Assert.IsNotNull(rig.Day, "Day");
                var mat = rig.GetComponent<MeshRenderer>().sharedMaterial;
                Assert.IsNotNull(mat, "material");
                Assert.AreEqual("StarDiscovery/Panorama", mat.shader.name);
                Assert.IsNotNull(Object.FindFirstObjectByType<LocationRig>(), "LocationRig kept");
                Assert.IsNotNull(Object.FindFirstObjectByType<StarDiscovery.Game.Sky.SkyRig>(), "SkyRig kept");
            }
            finally
            {
                if (!string.IsNullOrEmpty(previous)) EditorSceneManager.OpenScene(previous, OpenSceneMode.Single);
            }
        }

        // ------------------------------------------------------------------ helpers

        internal static Location Street() =>
            ContentDb.FromJson(Resources.Load<TextAsset>("Data/content").text).Location("istanbul_street");

        internal static bool NearLamp(Location loc, double az)
        {
            if (loc.StreetlightAzDeg == null) return false;
            foreach (double l in loc.StreetlightAzDeg)
            {
                double d = System.Math.Abs(Coords.Norm360(az - l + 180.0) - 180.0);
                if (d <= LampExcludeDeg) return true;
            }
            return false;
        }

        internal static int Mod(int i, int n) => ((i % n) + n) % n;

        /// <summary>Alpha edge (degrees) in column c: the first alpha = 0.5 crossing from the top, between row centres.</summary>
        internal static double EdgeAlt(float[] a, int w, int h, int c)
        {
            float prev = 0f;
            for (int r = 0; r < h; r++)
            {
                float v = a[r * w + c];
                if (v >= 0.5f)
                {
                    double rr = r == 0 ? 0.0 : (r - 1) + (0.5 - prev) / (v - prev); // fractional row of the crossing
                    return 90.0 - (rr + 0.5) * 180.0 / h;
                }
                prev = v;
            }
            return -90.0;
        }

        /// <summary>
        /// CPU copy of the night alpha (PNG bytes via LoadImage), box-downsampled by factor, rows top-down, 0..1.
        /// </summary>
        private static float[] LoadAlpha(out int w, out int h, int factor)
        {
            w = h = 0;
            string path = Path.Combine(Application.dataPath, AlphaPath);
            var bytes = File.ReadAllBytes(path);
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
            try
            {
                Assert.IsTrue(tex.LoadImage(bytes, false), "LoadImage failed (LFS pointer not pulled?): " + path);
                int sw = tex.width, sh = tex.height;
                Assert.AreEqual(8192, sw, "width");
                Assert.AreEqual(4096, sh, "height");
                int bpp, ch = 0;
                switch (tex.format)
                {
                    case TextureFormat.R8: case TextureFormat.Alpha8: bpp = 1; break;
                    case TextureFormat.RGB24: bpp = 3; break;
                    case TextureFormat.RGBA32: bpp = 4; break;
                    case TextureFormat.ARGB32: bpp = 4; ch = 1; break; // R after A
                    default: Assert.Fail("Unexpected format after LoadImage: " + tex.format); return null;
                }
                var raw = tex.GetRawTextureData<byte>();
                w = sw / factor; h = sh / factor;
                var a = new float[w * h];
                float norm = 1f / (255f * factor * factor);
                for (int r = 0; r < h; r++)
                {
                    for (int c = 0; c < w; c++)
                    {
                        int sum = 0;
                        for (int dy = 0; dy < factor; dy++)
                        {
                            int srcRow = sh - 1 - (r * factor + dy); // Unity rows run bottom-up
                            int baseIdx = srcRow * sw;
                            for (int dx = 0; dx < factor; dx++) sum += raw[(baseIdx + c * factor + dx) * bpp + ch];
                        }
                        a[r * w + c] = sum * norm;
                    }
                }
                return a;
            }
            finally { Object.DestroyImmediate(tex); }
        }
    }
}
