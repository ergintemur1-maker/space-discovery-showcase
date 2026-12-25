using System.Collections.Generic;
using NUnit.Framework;
using StarDiscovery.Core;
using StarDiscovery.Game.Sky;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace StarDiscovery.Tests
{
    /// <summary>
    /// Task 13: the sky itself. GPU checks render the SkyDome material (with SkyBackground's property block) into an
    /// 8-bit sRGB target through a command buffer, so what is read back is what the screen gets.
    /// </summary>
    public class SkyRealismTests
    {
        private const string DomeMat = "Assets/Art/Materials/Mat_SkyDome.mat";
        private readonly List<Object> _objs = new List<Object>();

        [TearDown]
        public void TearDown()
        {
            foreach (var o in _objs) if (o != null) Object.DestroyImmediate(o);
            _objs.Clear();
        }

        private static ContentDb Content() => ContentDb.FromJson(Resources.Load<TextAsset>("Data/content").text);

        private static SkySnapshot Snap(Location loc, double sunAlt, double sunAz, double moonAlt = -30, double moonMag = -12.0)
        {
            var sun = new SkyBody { Id = "sun", Type = BodyType.Sun, Horizontal = new Horizontal(sunAlt, sunAz), Magnitude = -26.74 };
            var moon = new SkyBody { Id = "moon", Type = BodyType.Moon, Horizontal = new Horizontal(moonAlt, 140), Magnitude = moonMag, IlluminatedFraction = 1 };
            return new SkySnapshot { Location = loc, Sun = sun, Moon = moon, Bodies = new[] { sun, moon }, EffectiveNelm = loc.BaseNelm };
        }

        private SkyBackground Dome(float dither = 1f)
        {
            var go = new GameObject("TestDome");
            _objs.Add(go);
            go.AddComponent<MeshFilter>();
            var r = go.AddComponent<MeshRenderer>();
            var mat = new Material(AssetDatabase.LoadAssetAtPath<Material>(DomeMat));
            _objs.Add(mat);
            mat.SetFloat(SkyBackground.DitherId, dither);
            r.sharedMaterial = mat;
            return go.AddComponent<SkyBackground>();
        }

        /// <summary>Renders the dome looking at (alt, az) with vertical FOV fovDeg into an 8-bit sRGB target; returns its pixels.</summary>
        private Color32[] Render(SkyBackground bg, float altDeg, float azDeg, float fovDeg, int size)
        {
            var r = bg.GetComponent<MeshRenderer>();
            var mesh = bg.GetComponent<MeshFilter>().sharedMesh;
            var mpb = new MaterialPropertyBlock();
            r.GetPropertyBlock(mpb);
            var rt = RenderTexture.GetTemporary(size, size, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var read = new Texture2D(size, size, TextureFormat.RGBA32, false, false);
            _objs.Add(read);
            var prev = RenderTexture.active;
            var cmd = new CommandBuffer { name = "SkyRealismTests" };
            try
            {
                var rot = Quaternion.Euler(-altDeg, azDeg, 0f);
                var view = Matrix4x4.TRS(Vector3.zero, rot, new Vector3(1f, 1f, -1f)).inverse;
                var proj = Matrix4x4.Perspective(fovDeg, 1f, 1f, 2000f);
                cmd.SetRenderTarget(rt);
                cmd.ClearRenderTarget(true, true, Color.black);
                cmd.SetViewProjectionMatrices(view, proj);
                cmd.SetGlobalVector("_WorldSpaceCameraPos", Vector4.zero);
                cmd.DrawMesh(mesh, Matrix4x4.identity, r.sharedMaterial, 0, 0, mpb);
                Graphics.ExecuteCommandBuffer(cmd);
                RenderTexture.active = rt;
                read.ReadPixels(new Rect(0, 0, size, size), 0, 0, false);
                read.Apply(false);
                return read.GetPixels32();
            }
            finally
            {
                cmd.Release();
                RenderTexture.active = prev;
                RenderTexture.ReleaseTemporary(rt);
            }
        }

        private static Color Mean(Color32[] px, int size, int cx, int cy, int half)
        {
            Vector3 sum = Vector3.zero; int n = 0;
            for (int y = cy - half; y <= cy + half; y++)
                for (int x = cx - half; x <= cx + half; x++) { var c = px[y * size + x]; sum += new Vector3(c.r, c.g, c.b); n++; }
            sum /= n;
            return new Color(sum.x, sum.y, sum.z);
        }

        // ---- dither ----

        [Test]
        public void Dither_PropertyPresentAndOnByDefault()
        {
            foreach (var path in new[] { "Assets/Shaders/SkyDome.shader", "Assets/Shaders/PanoramaScope.shader" })
            {
                var sh = AssetDatabase.LoadAssetAtPath<Shader>(path);
                Assert.IsNotNull(sh, path);
                int i = sh.FindPropertyIndex("_Dither");
                Assert.GreaterOrEqual(i, 0, path + " has _Dither");
                Assert.AreEqual(1f, sh.GetPropertyDefaultFloatValue(i), path);
            }
            Assert.AreEqual(1f, AssetDatabase.LoadAssetAtPath<Material>(DomeMat).GetFloat("_Dither"));
        }

        /// <summary>
        /// Largest jump between the means of neighbouring rows (central 64 columns, G channel). An undithered smooth dark
        /// ramp is flat bands with whole-level steps between them; dithered, the row means change smoothly.
        /// </summary>
        private static float MaxRowStep(Color32[] px, int size, out int bigSteps)
        {
            float prev = -1f, best = 0f; bigSteps = 0;
            for (int y = 0; y < size; y++)
            {
                float m = 0f;
                for (int x = size / 2 - 32; x < size / 2 + 32; x++) m += px[y * size + x].g;
                m /= 64f;
                if (prev >= 0f) { float st = Mathf.Abs(m - prev); best = Mathf.Max(best, st); if (st > 0.6f) bigSteps++; }
                prev = m;
            }
            return best;
        }

        [Test]
        public void NoBanding_DarkGradientIsDithered()
        {
            // Alqueva at night, looking north from 5 to 45 degrees: the dark natural-sky ramp spans a handful of 8-bit levels.
            var alq = Content().Location("alqueva");
            const int size = 256;
            var plain = Dome(0f); plain.Apply(Snap(alq, -40, 0));
            var dith = Dome(1f); dith.Apply(Snap(alq, -40, 0));
            var a = Render(plain, 25f, 0f, 40f, size);
            var b = Render(dith, 25f, 0f, 40f, size);
            float stepPlain = MaxRowStep(a, size, out int bandsPlain), stepDith = MaxRowStep(b, size, out int bandsDith);
            Debug.Log("[T13] banding: row-mean step without dither " + stepPlain + " (" + bandsPlain + " band edges), with " + stepDith + " (" + bandsDith + "); centre G " + a[size * size / 2 + size / 2].g);
            Assert.GreaterOrEqual(bandsPlain, 2, "the test sees band edges when dither is off");
            Assert.AreEqual(0, bandsDith, "no band edges with dither");
            Assert.Less(stepDith, 0.35f);
            // Same mean level: dither does not shift the brightness.
            Assert.AreEqual(Mean(a, size, 128, 128, 40).g, Mean(b, size, 128, 128, 40).g, 0.6f);
        }

        // ---- twilight ----

        [Test]
        public void Twilight_SunSideAndAntiSunSideDiffer()
        {
            var ist = Content().Location("istanbul_street");
            var bg = Dome(0f);
            bg.Apply(Snap(ist, -3, 270)); // Sun 3 degrees below the western horizon
            const int size = 32;
            var west = Mean(Render(bg, 3f, 270f, 10f, size), size, 16, 16, 4);
            var east = Mean(Render(bg, 3f, 90f, 10f, size), size, 16, 16, 4);
            var eastBelt = Mean(Render(bg, 9f, 90f, 10f, size), size, 16, 16, 4);
            Debug.Log("[T13] sun -3: west " + west + " east " + east + " east 9 deg " + eastBelt);
            Assert.Greater(west.r, east.r + 20f, "glow on the Sun's side");
            Assert.Greater(west.r / Mathf.Max(1f, west.b), east.r / Mathf.Max(1f, east.b) + 0.3f, "Sun's side warmer");
            Assert.Greater(east.b / Mathf.Max(1f, east.r), eastBelt.b / Mathf.Max(1f, eastBelt.r), "Earth's shadow is bluer than the belt above it");
            Assert.Greater(eastBelt.r, east.r, "Belt of Venus brighter and pinker than the shadow under it");
        }

        [Test]
        public void Night_DomesAndHorizonBrighterThanZenith()
        {
            var ist = Content().Location("istanbul_street");
            var bg = Dome(0f);
            bg.Apply(Snap(ist, -40, 0));
            const int size = 32;
            var zen = Mean(Render(bg, 89f, 0f, 6f, size), size, 16, 16, 4);
            var pen = Mean(Render(bg, 8f, 215f, 6f, size), size, 16, 16, 4);
            var west = Mean(Render(bg, 8f, 300f, 6f, size), size, 16, 16, 4);
            Debug.Log("[T13] Beyoglu night: zenith " + zen + " peninsula 8 deg " + pen + " WNW 8 deg " + west);
            Assert.Greater(west.g, zen.g, "horizon brighter than the zenith");
            Assert.Greater(pen.g, west.g, "brighter toward the peninsula dome");
            Assert.Greater(zen.r, zen.b, "city glow is orange");

            var alq = Content().Location("alqueva");
            var dark = Dome(0f);
            dark.Apply(Snap(alq, -40, 0));
            var dz = Mean(Render(dark, 89f, 0f, 6f, size), size, 16, 16, 4);
            Debug.Log("[T13] Alqueva night zenith " + dz);
            Assert.LessOrEqual(dz.r, dz.b + 1f, "dark site: neutral/blue-black, not brown");
            Assert.Less(dz.g, zen.g * 0.5f);
        }

        // ---- night sky numbers ----

        [Test]
        public void Moonlight_BrightensTheSkyByPhaseAndAltitude()
        {
            var alq = Content().Location("alqueva");
            double full = SkyBackground.MoonSkyBrightness(new SkyBody { Magnitude = -12.7, Horizontal = new Horizontal(60, 0) }, alq);
            double low = SkyBackground.MoonSkyBrightness(new SkyBody { Magnitude = -12.7, Horizontal = new Horizontal(5, 0) }, alq);
            double half = SkyBackground.MoonSkyBrightness(new SkyBody { Magnitude = -10.0, Horizontal = new Horizontal(60, 0) }, alq);
            double set = SkyBackground.MoonSkyBrightness(new SkyBody { Magnitude = -12.7, Horizontal = new Horizontal(-5, 0) }, alq);
            Assert.That(SkyGlow.ToSqm(full + 1.0), Is.InRange(18.0, 18.8), "full Moon high: ~18.3 mag/arcsec2");
            Assert.Less(low, full); Assert.Less(half, 0.2 * full); Assert.AreEqual(0.0, set);
        }

        // ---- extinction (renderer twins of Core) ----

        [Test]
        public void Extinction_ShaderTwinMatchesCore()
        {
            foreach (float alt in new[] { 90f, 45f, 30f, 10f, 5f, 1f, 0f })
                Assert.AreEqual(Extinction.ApparentMag(3.0, alt, new Location { ExtinctionV = 0.35 }),
                    StarFieldRenderer.DrawnMag(3f, alt, 0.35f), 2e-3, "alt " + alt);
        }

        [Test]
        public void Extinction_LowBodiesAreDimmerAndRedder()
        {
            var ist = Content().Location("istanbul_street");
            var high = SolarSystemRenderer.AirTint(ist, 60, SolarSystemRenderer.DiscDimShare);
            var low = SolarSystemRenderer.AirTint(ist, 5, SolarSystemRenderer.DiscDimShare);
            float Lum(Vector3 v) => 0.2126f * v.x + 0.7152f * v.y + 0.0722f * v.z;
            Assert.Less(Lum(low), 0.5f * Lum(high), "dimmer low");
            Assert.Greater(low.x / low.z, 2.5f * high.x / high.z, "redder low: an orange Moon");
            Assert.AreEqual(1f, SolarSystemRenderer.ReddeningTint(0f).x, 1e-6f);
        }

        // ---- star look ----

        [Test]
        public void StarCurve_MonotonicAndClearOneMagAboveTheLimit()
        {
            foreach (var path in new[] { "Assets/Art/Materials/Mat_StarField.mat", "Assets/Art/Materials/Mat_TelescopeStars.mat" })
            {
                var m = AssetDatabase.LoadAssetAtPath<Material>(path);
                float prev = -1f;
                for (float d = 0f; d <= 10f; d += 0.05f)
                {
                    float p = StarFieldRenderer.PeakFor(d, m);
                    Assert.Greater(p, prev, path + " d " + d);
                    prev = p;
                }
                float atLimit = StarFieldRenderer.PeakFor(0f, m), oneUp = StarFieldRenderer.PeakFor(1f, m);
                Debug.Log("[T13] " + path + ": peak at limit " + atLimit + ", +0.5 " + StarFieldRenderer.PeakFor(0.5f, m) + ", +1 " + oneUp + ", +2 " + StarFieldRenderer.PeakFor(2f, m));
                Assert.GreaterOrEqual(oneUp, 0.2f, "a star 1 mag above the limit is clearly visible");
                Assert.Less(atLimit, 0.4f * oneUp, "the last half magnitude is averted-vision faint");
            }
        }

        // ---- fix wave A ----

        /// <summary>Renders into a float linear target (no 8-bit rounding): the shader's raw output.</summary>
        private Color[] RenderFloat(SkyBackground bg, float altDeg, float azDeg, float fovDeg, int size)
        {
            var r = bg.GetComponent<MeshRenderer>();
            var mesh = bg.GetComponent<MeshFilter>().sharedMesh;
            var mpb = new MaterialPropertyBlock();
            r.GetPropertyBlock(mpb);
            var rt = RenderTexture.GetTemporary(size, size, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
            var read = new Texture2D(size, size, TextureFormat.RGBAFloat, false, true);
            _objs.Add(read);
            var prev = RenderTexture.active;
            var cmd = new CommandBuffer { name = "SkyRealismTests.Float" };
            try
            {
                var view = Matrix4x4.TRS(Vector3.zero, Quaternion.Euler(-altDeg, azDeg, 0f), new Vector3(1f, 1f, -1f)).inverse;
                cmd.SetRenderTarget(rt);
                cmd.ClearRenderTarget(true, true, Color.black);
                cmd.SetViewProjectionMatrices(view, Matrix4x4.Perspective(fovDeg, 1f, 1f, 2000f));
                cmd.SetGlobalVector("_WorldSpaceCameraPos", Vector4.zero);
                cmd.DrawMesh(mesh, Matrix4x4.identity, r.sharedMaterial, 0, 0, mpb);
                Graphics.ExecuteCommandBuffer(cmd);
                RenderTexture.active = rt;
                read.ReadPixels(new Rect(0, 0, size, size), 0, 0, false);
                read.Apply(false);
                return read.GetPixels();
            }
            finally
            {
                cmd.Release();
                RenderTexture.active = prev;
                RenderTexture.ReleaseTemporary(rt);
            }
        }

        /// <summary>
        /// Parity, shader vs Core SkyGlow: with every colour set to white, the day layer, Moon and dither off and the
        /// display map linear (Y = x B), the dome's output is x (natural + artificial) = x SkyGlow.Total for the same
        /// direction, at both locations (all their domes), from 2 to 85 degrees all the way round.
        /// </summary>
        [Test]
        public void NightGlow_ShaderMatchesCoreSkyGlow()
        {
            const float x = 1e-3f;
            const int size = 8;
            int n = 0; double worst = 0;
            foreach (var id in new[] { "istanbul_street", "alqueva" })
            {
                var loc = Content().Location(id);
                var bg = Dome(0f);
                bg.Apply(Snap(loc, -40, 0));
                var r = bg.GetComponent<MeshRenderer>();
                var mpb = new MaterialPropertyBlock();
                r.GetPropertyBlock(mpb);
                foreach (var name in new[] { "_Zenith", "_Horizon", "_SunGlow", "_BeltColor", "_SunHalo" }) mpb.SetVector(name, Vector4.zero);
                var nat = mpb.GetVector("_Natural"); var art = mpb.GetVector("_Art");
                mpb.SetVector("_Natural", new Vector4(1, 1, 1, nat.w)); mpb.SetVector("_NaturalLow", new Vector4(1, 1, 1, 0));
                mpb.SetVector("_Art", new Vector4(1, 1, 1, art.w)); mpb.SetVector("_ArtHigh", new Vector4(1, 1, 1, 0));
                mpb.SetVector("_MoonSky", Vector4.zero);
                mpb.SetVector("_Display", new Vector4(x, 1f, 0f, 0f));
                r.SetPropertyBlock(mpb);
                foreach (float alt in new[] { 2f, 5f, 10f, 20f, 45f, 85f })
                    for (float az = 0f; az < 360f; az += 30f)
                    {
                        var px = RenderFloat(bg, alt, az, 0.5f, size);
                        float g = (px[27].g + px[28].g + px[35].g + px[36].g) / 4f; // the centre 2 x 2
                        double core = x * SkyGlow.Total(loc, alt, az);
                        double rel = System.Math.Abs(g - core) / core;
                        worst = System.Math.Max(worst, rel);
                        Assert.Less(rel, 0.01, id + " alt " + alt + " az " + az + ": shader " + g + " core " + core);
                        n++;
                    }
            }
            Debug.Log("[FWA] night glow shader vs Core SkyGlow: " + n + " directions, worst " + (worst * 100).ToString("0.000") + " %");
        }

        /// <summary>The shader's constants are Core's, its dome loop is fixed-count (no dynamic break), and no location has more domes than it draws.</summary>
        [Test]
        public void SkyDome_ConstantsMatchCore_FixedDomeLoop()
        {
            string src = System.IO.File.ReadAllText(System.IO.Path.Combine(Application.dataPath, "Shaders/SkyDome.shader"));
            StringAssert.Contains("#define NATURAL_RISE " + SkyGlow.NaturalRise.ToString("0.0##", System.Globalization.CultureInfo.InvariantCulture), src);
            StringAssert.Contains("#define MAX_DOMES " + SkyBackground.MaxDomes, src);
            StringAssert.DoesNotContain("break;", src, "fixed-count dome loop (padding domes have strength 0)");
            StringAssert.Contains("art += dm.y * exp(-hDeg / dm.w) * cosH * exp(-0.5 * w * w);", src, "Core SkyGlow.ArtificialRelative's dome term");
            foreach (var loc in Content().Data.Locations)
                Assert.LessOrEqual(loc.SkyGlow?.Domes?.Count ?? 0, SkyBackground.MaxDomes, loc.Id);
        }

        /// <summary>The night layer fades out as the Sun rises: whole at -4, gone at +2 (no glow lift by day).</summary>
        [Test]
        public void NightLayer_FadesOutByDay()
        {
            Assert.AreEqual(1f, SkyBackground.NightLayerWeight(-20));
            Assert.AreEqual(1f, SkyBackground.NightLayerWeight(SkyBackground.NightFullBelowDeg));
            Assert.AreEqual(0f, SkyBackground.NightLayerWeight(SkyBackground.NightGoneAboveDeg));
            Assert.AreEqual(0f, SkyBackground.NightLayerWeight(30));
            float prev = 2f;
            for (float a = -6f; a <= 4f; a += 0.25f) { float w = SkyBackground.NightLayerWeight(a); Assert.LessOrEqual(w, prev); prev = w; }
            var ist = Content().Location("istanbul_street");
            var bg = Dome(0f);
            var mpb = new MaterialPropertyBlock();
            bg.Apply(Snap(ist, 20, 180));
            bg.GetComponent<MeshRenderer>().GetPropertyBlock(mpb);
            Assert.AreEqual(1f, mpb.GetVector("_Display").z, 1e-6f, "day: the night layer is off");
            bg.Apply(Snap(ist, -20, 180));
            bg.GetComponent<MeshRenderer>().GetPropertyBlock(mpb);
            Assert.AreEqual(0f, mpb.GetVector("_Display").z, 1e-6f, "night: on");
        }

        /// <summary>Dither never goes below 0: a black sky stays exactly black (no grey noise, no mean lift).</summary>
        [Test]
        public void Dither_ClipsAtZero_BlackStaysBlack()
        {
            var alq = Content().Location("alqueva");
            var bg = Dome(1f);
            bg.Apply(Snap(alq, -40, 0));
            var r = bg.GetComponent<MeshRenderer>();
            var mpb = new MaterialPropertyBlock();
            r.GetPropertyBlock(mpb);
            foreach (var name in new[] { "_Zenith", "_Horizon", "_SunGlow", "_BeltColor", "_SunHalo", "_Natural", "_Art", "_MoonSky" }) mpb.SetVector(name, Vector4.zero);
            r.SetPropertyBlock(mpb);
            const int size = 64;
            var px = Render(bg, 30f, 0f, 30f, size);
            int nonZero = 0;
            foreach (var c in px) if (c.r != 0 || c.g != 0 || c.b != 0) nonZero++;
            Assert.AreEqual(0, nonZero, "black + dither = black");
        }

        /// <summary>
        /// The dither survives the game's HDR colour path: the URP asset's HDR colour buffer (PC_RPAsset: 32-bit, i.e.
        /// R11G11B10 float with 6/6/5-bit mantissas), then the final blit to the 8-bit sRGB screen. The dome is drawn into
        /// an RGB111110Float target and blitted to an 8-bit sRGB one (the same two quantisations, in the same order),
        /// for the Alqueva night ramp: without dither the test sees band edges, with it none, and the mean is kept.
        /// (A URP Camera.Render into a RenderTexture from an EditMode test was tried: its intermediate format depends on
        /// the target and on run order, so it does not stand for the screen path; see fix-wave-report-A.md.)
        /// </summary>
        [Test]
        public void NoBanding_ThroughTheR11G11B10HdrBuffer()
        {
            var asset = UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline as UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset;
            Assert.IsNotNull(asset, "URP asset");
            Debug.Log("[FWA] URP " + asset.name + ": HDR " + asset.supportsHDR + ", colour buffer " + asset.hdrColorBufferPrecision);
            Assert.AreEqual(UnityEngine.Rendering.Universal.HDRColorBufferPrecision._32Bits, asset.hdrColorBufferPrecision, "the PC asset is R11G11B10");
            Assert.IsTrue(SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.RGB111110Float));
            var alq = Content().Location("alqueva");
            const int size = 256;
            Color32[] Shot(float dither)
            {
                var bg = Dome(dither);
                bg.Apply(Snap(alq, -40, 0));
                var r = bg.GetComponent<MeshRenderer>();
                var mesh = bg.GetComponent<MeshFilter>().sharedMesh;
                var mpb = new MaterialPropertyBlock();
                r.GetPropertyBlock(mpb);
                var hdr = RenderTexture.GetTemporary(size, size, 0, RenderTextureFormat.RGB111110Float, RenderTextureReadWrite.Linear);
                var ldr = RenderTexture.GetTemporary(size, size, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                var read = new Texture2D(size, size, TextureFormat.RGBA32, false, false);
                _objs.Add(read);
                var prev = RenderTexture.active;
                var cmd = new CommandBuffer { name = "SkyRealismTests.Hdr" };
                bool asyncWas = ShaderUtil.allowAsyncCompilation;
                ShaderUtil.allowAsyncCompilation = false;
                try
                {
                    var view = Matrix4x4.TRS(Vector3.zero, Quaternion.Euler(-25f, 0f, 0f), new Vector3(1f, 1f, -1f)).inverse;
                    cmd.SetRenderTarget(hdr);
                    cmd.ClearRenderTarget(true, true, Color.black);
                    cmd.SetViewProjectionMatrices(view, Matrix4x4.Perspective(40f, 1f, 1f, 2000f));
                    cmd.SetGlobalVector("_WorldSpaceCameraPos", Vector4.zero);
                    cmd.DrawMesh(mesh, Matrix4x4.identity, r.sharedMaterial, 0, 0, mpb);
                    cmd.Blit(hdr, ldr); // linear float -> 8-bit sRGB, like URP's final blit
                    Graphics.ExecuteCommandBuffer(cmd);
                    RenderTexture.active = ldr;
                    read.ReadPixels(new Rect(0, 0, size, size), 0, 0, false);
                    read.Apply(false);
                    return read.GetPixels32();
                }
                finally
                {
                    ShaderUtil.allowAsyncCompilation = asyncWas;
                    cmd.Release();
                    RenderTexture.active = prev;
                    RenderTexture.ReleaseTemporary(hdr);
                    RenderTexture.ReleaseTemporary(ldr);
                }
            }
            var a = Shot(0f);
            var b = Shot(1f);
            float stepPlain = MaxRowStep(a, size, out int bandsPlain), stepDith = MaxRowStep(b, size, out int bandsDith);
            Debug.Log("[FWA] R11G11B10 path: row-mean step without dither " + stepPlain + " (" + bandsPlain + " band edges), with " + stepDith + " (" + bandsDith + "); centre G " + b[size * size / 2 + size / 2].g);
            Assert.Greater(Mean(b, size, 128, 128, 40).g, 2f, "the sky was drawn");
            Assert.GreaterOrEqual(bandsPlain, 2, "the test sees band edges when dither is off");
            Assert.AreEqual(0, bandsDith, "no band edges with dither through R11G11B10 (plain " + stepPlain + "/" + bandsPlain + ", dithered " + stepDith + "/" + bandsDith + ")");
            Assert.Less(stepDith, 0.35f);
            Assert.AreEqual(Mean(a, size, 128, 128, 40).g, Mean(b, size, 128, 128, 40).g, 0.6f, "same mean");
        }
    }
}
