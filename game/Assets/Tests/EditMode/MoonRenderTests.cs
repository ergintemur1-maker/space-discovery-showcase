using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using StarDiscovery.Core;
using StarDiscovery.Game;
using StarDiscovery.Game.Sky;
using UnityEditor;
using UnityEngine;

namespace StarDiscovery.Tests
{
    /// <summary>Task 11: the real Moon (LROC map, LOLA relief, libration, Core-driven phase and bright limb).</summary>
    public class MoonRenderTests
    {
        private const string ColourPath = "Assets/Art/Planets/moon_lroc_8k.jpg";
        private const string NormalPath = "Assets/Art/Planets/moon_normal_4k.png";

        private readonly List<GameObject> _gos = new List<GameObject>();
        private readonly List<UnityEngine.Object> _objs = new List<UnityEngine.Object>();
        private string _save;
        private GameRoot _root;

        [SetUp]
        public void SetUp()
        {
            _save = Path.Combine(Path.GetTempPath(), "sd_moon_" + Guid.NewGuid().ToString("N") + ".json");
            var go = Make("GameRoot");
            go.AddComponent<GameClock>();
            _root = go.AddComponent<GameRoot>();
            _root.SavePath = _save;
            _root.Boot();
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var g in _gos) if (g != null) UnityEngine.Object.DestroyImmediate(g);
            _gos.Clear();
            foreach (var o in _objs) if (o != null) UnityEngine.Object.DestroyImmediate(o);
            _objs.Clear();
            if (File.Exists(_save)) File.Delete(_save);
            foreach (var extra in Directory.GetFiles(Path.GetDirectoryName(_save), Path.GetFileName(_save) + ".*")) File.Delete(extra);
        }

        private GameObject Make(string name) { var g = new GameObject(name); _gos.Add(g); return g; }

        private SkySnapshot At(string locId, double jdUt)
        {
            _root.Progress.LocationId = locId;
            _root.Progress.JdUt = jdUt;
            _root.RebuildSnapshot();
            return _root.Snapshot;
        }

        private SolarSystemRenderer Renderer()
        {
            var body = AssetDatabase.LoadAssetAtPath<Material>("Assets/Art/Materials/Mat_SolarBody.mat");
            var point = AssetDatabase.LoadAssetAtPath<Material>("Assets/Art/Materials/Mat_PlanetPoints.mat");
            Assert.IsNotNull(body, "Mat_SolarBody");
            var r = Make("Solar").AddComponent<SolarSystemRenderer>();
            r.Configure(body, point, new[]
            {
                new SolarSystemRenderer.BodyMap
                {
                    id = "moon",
                    map = AssetDatabase.LoadAssetAtPath<Texture2D>(ColourPath),
                    normal = AssetDatabase.LoadAssetAtPath<Texture2D>(NormalPath),
                },
            });
            return r;
        }

        private void Apply(SolarSystemRenderer r, SkySnapshot s, double jdUt)
        {
            r.Apply(s, jdUt, Vector3.zero, 6.0, 60f, SkyMath.HorizonRotation(jdUt, s.Location));
            foreach (var id in new[] { "sun", "moon", "planet:mercury", "planet:venus", "planet:mars", "planet:jupiter", "planet:saturn" })
            {
                var m = r.MaterialFor(id);
                if (m != null && !_objs.Contains(m)) _objs.Add(m);
            }
        }

        // ------------------------------------------------------------------ script reload in Play

        /// <summary>
        /// A script reload in Play empties the body lookup (dictionaries are never serialized) while the built children
        /// stay. Apply must rebuild without throwing and without doubling a body, both when the sphere mesh survived (the
        /// old bug: KeyNotFoundException 'sun' every frame) and when every run-time field is gone ([NonSerialized]).
        /// </summary>
        [Test]
        public void Apply_RebuildsAfterAScriptReload()
        {
            double jd = AstroTime.JulianDay(2026, 12, 15 + 18.0 / 24.0); // 21:00 in Istanbul, the start night
            var s = At("istanbul_street", jd);
            var r = Renderer();
            Apply(r, s, jd);
            int children = r.transform.childCount;
            Assert.IsNotNull(r.Body("sun"));

            const System.Reflection.BindingFlags F = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var t = typeof(SolarSystemRenderer);
            foreach (var name in new[] { "_sphere", "_points", "_pointRenderer", "_ring", "_ringMesh" })
                Assert.IsTrue(t.GetField(name, F).IsNotSerialized, name + " is [NonSerialized]");

            void ClearLookups()
            {
                foreach (var name in new[] { "_bodies", "_mats", "_planetIds" })
                {
                    var o = t.GetField(name, F).GetValue(r);
                    o.GetType().GetMethod("Clear").Invoke(o, null);
                }
            }

            // 1) The lookups are empty, the sphere mesh survived.
            ClearLookups();
            Assert.IsNotNull(t.GetField("_sphere", F).GetValue(r) as Mesh, "sphere kept");
            Assert.DoesNotThrow(() => Apply(r, s, jd), "sphere kept, lookup empty");
            AssertOneOfEach(r, children);

            // 2) Every run-time field is gone as well.
            ClearLookups();
            foreach (var name in new[] { "_sphere", "_points", "_pointRenderer", "_ring", "_ringMesh" }) t.GetField(name, F).SetValue(r, null);
            Assert.DoesNotThrow(() => Apply(r, s, jd), "all run-time state gone");
            AssertOneOfEach(r, children);
        }

        private static void AssertOneOfEach(SolarSystemRenderer r, int children)
        {
            Assert.AreEqual(children, r.transform.childCount, "the old bodies are gone, not doubled");
            foreach (var id in new[] { "sun", "moon", "planet:saturn", SolarSystemRenderer.PointsName })
            {
                int n = 0;
                foreach (Transform c in r.transform) if (c.name == id) n++;
                Assert.AreEqual(1, n, id);
            }
            Assert.AreSame(r.Body("sun").parent, r.transform);
            Assert.IsNotNull(r.MaterialFor("moon"));
        }

        // ------------------------------------------------------------------ orientation

        [Test]
        public void MoonRotation_PutsTheSubEarthPointTowardUs_AndThePoleAtP()
        {
            var rng = new System.Random(11);
            for (int n = 0; n < 200; n++)
            {
                var dir = new Vector3((float)rng.NextDouble() * 2 - 1, (float)rng.NextDouble() * 2 - 1, (float)rng.NextDouble() * 2 - 1).normalized;
                var pole = new Vector3(0f, Mathf.Sin(41f * Mathf.Deg2Rad), Mathf.Cos(41f * Mathf.Deg2Rad));
                if (Vector3.Angle(dir, pole) < 5f || Vector3.Angle(dir, -pole) < 5f) continue;
                double l = rng.NextDouble() * 16 - 8, b = rng.NextDouble() * 14 - 7, p = rng.NextDouble() * 50 - 25;
                var q = SolarSystemRenderer.MoonRotation(dir, pole, l, b, p);
                Assert.Less(Vector3.Angle(SolarSystemRenderer.SelenographicDirection(q, l, b), -dir), 0.05f, "sub-Earth point");
                // The lunar pole: tilted by P from celestial north toward east and by b toward us (as RingPole).
                Assert.Less(Vector3.Angle(q * Vector3.up, SolarSystemRenderer.RingPole(dir, pole, b, p)), 0.05f, "pole");
            }
        }

        [Test]
        public void MareCrisium_IsOnTheWestSide_AndTychoInTheSouth()
        {
            // West on the sky = position angle ~270 (north through east); Crisium (17 N, 59 E) sits there, Tycho (43 S) to the south.
            double jd = AstroTime.JulianDay(2026, 12, 18 + 17.0 / 24.0); // 20:00 in Istanbul
            var s = At("istanbul_street", jd);
            var r = Renderer();
            Apply(r, s, jd);
            var t = r.Body("moon");
            Vector3 dir = SkyMath.ToUnity(r.LastBodies[1].Horizontal);
            double PaOf(Vector3 v)
            {
                Vector3 n = Vector3.ProjectOnPlane(r.LastPole, dir).normalized, e = Vector3.Cross(dir, n);
                double a = Math.Atan2(Vector3.Dot(v, e), Vector3.Dot(v, n)) * 180.0 / Math.PI;
                return a < 0 ? a + 360.0 : a;
            }
            Assert.That(PaOf(SolarSystemRenderer.SelenographicDirection(t.rotation, 59.1, 17.0)), Is.InRange(240.0, 330.0), "Crisium");
            Assert.That(PaOf(SolarSystemRenderer.SelenographicDirection(t.rotation, -11.2, -43.3)), Is.InRange(140.0, 220.0), "Tycho");
            // Both on the near side (facing us).
            Assert.Less(Vector3.Dot(SolarSystemRenderer.SelenographicDirection(t.rotation, 59.1, 17.0), dir), 0f);
            Assert.Less(Vector3.Dot(SolarSystemRenderer.SelenographicDirection(t.rotation, -11.2, -43.3), dir), 0f);
        }

        // ------------------------------------------------------------------ phase and bright limb vs Core

        [Test]
        public void RenderedPhaseAndBrightLimb_MatchCore_OverAMonth()
        {
            foreach (var loc in new[] { "istanbul_street", "alqueva" })
            {
                double jd0 = AstroTime.JulianDay(2026, 12, 1.75);
                for (int d = 0; d < 30; d++)
                {
                    double jd = jd0 + d + 0.37 * (d % 3);
                    var s = At(loc, jd);
                    var r = Renderer();
                    Apply(r, s, jd);
                    var face = MoonOrientation.Compute(AstroTime.TT(jd));
                    Vector3 dir = SkyMath.ToUnity(r.LastBodies[1].Horizontal);
                    Vector3 l = r.MaterialFor("moon").GetVector("_LightDir");

                    // Shader twin: fraction of the disc where the sphere's normal faces the light (dot(n, l) > 0). The
                    // light is topocentric (the scene's Moon and Sun), Core's k geocentric: they differ by <= 0.9 %.
                    double lit = LitDiscFraction(dir, l, out Vector3 brightest);
                    Assert.AreEqual(face.IlluminatedFraction, lit, 0.01, loc + " day " + d + " k (disc)");
                    Assert.AreEqual(face.IlluminatedFraction, SolarSystemRenderer.RenderedIlluminatedFraction(dir, l), 0.01, "k");
                    Assert.AreEqual(s.Moon.IlluminatedFraction, face.IlluminatedFraction, 0.001, "snapshot k = Core k");
                    Vector3 sun = SkyMath.ToUnity(r.LastBodies[0].Horizontal);
                    float elong = Vector3.Angle(sun, dir);
                    // Core's geocentric bright limb agrees where the Moon's ~1 deg parallax cannot swing it (away from new/full).
                    if (elong > 40f && elong < 140f)
                    {
                        double chi = SolarSystemRenderer.RenderedBrightLimbDeg(dir, r.LastPole, l);
                        Assert.Less(AngleDiff(chi, face.BrightLimbDeg), 2.0, loc + " day " + d + " chi");
                        // The brightest limb point of the drawn disc is at chi too.
                        Assert.Less(AngleDiff(SolarSystemRenderer.RenderedBrightLimbDeg(dir, r.LastPole, brightest), face.BrightLimbDeg), 2.0, "limb sample");
                    }
                    // And the lit side faces the rendered Sun at every elongation (topocentric light), thin crescents too.
                    if (elong > 3f && elong < 177f)
                    {
                        Vector3 lp = Vector3.ProjectOnPlane(l, dir), sp = Vector3.ProjectOnPlane(sun, dir);
                        Assert.Less(Vector3.Angle(lp, sp), 0.5f, loc + " day " + d + " lit side toward the rendered Sun");
                    }
                }
            }
        }

        /// <summary>A thin crescent (two days after new): the cusps line is square to the rendered Sun.</summary>
        [Test]
        public void ThinCrescent_CuspsFaceTheRenderedSun()
        {
            double jd = AstroTime.JulianDay(2026, 12, 11.70); // new Moon 2026-12-09; evening of the 11th in Istanbul
            var s = At("istanbul_street", jd);
            var r = Renderer();
            Apply(r, s, jd);
            Vector3 dir = SkyMath.ToUnity(r.LastBodies[1].Horizontal), sun = SkyMath.ToUnity(r.LastBodies[0].Horizontal);
            Vector3 l = r.MaterialFor("moon").GetVector("_LightDir");
            float elong = Vector3.Angle(sun, dir);
            Assert.Less(elong, 40f, "a thin crescent");
            Vector3 lp = Vector3.ProjectOnPlane(l, dir), sp = Vector3.ProjectOnPlane(sun, dir);
            Assert.Less(Vector3.Angle(lp, sp), 0.5f, "bright limb toward the rendered Sun");
            // Light from the Moon toward the Sun: exactly the scene geometry.
            var exp = SolarSystemRenderer.TopocentricMoonLight(dir, r.LastBodies[1].AngularDiameterArcsec, sun, r.LastBodies[0].AngularDiameterArcsec);
            Assert.Less(Vector3.Angle(exp, l), 1e-3f);
            Assert.Less(Vector3.Angle(sun, l), 0.2f, "the Sun is ~390 Moon distances away: l is nearly the Sun's direction");
        }

        // ------------------------------------------------------------------ fragment maths (C# twin of SolarBody.shader)

        [Test]
        public void MoonShader_HasTheTwinLines()
        {
            string src = File.ReadAllText(Path.Combine(Application.dataPath, "Shaders/SolarBody.shader"));
            foreach (var line in SolarSystemRenderer.MoonShaderLines)
                StringAssert.Contains(line, src, "SolarBody.shader no longer has: " + line);
        }

        [Test]
        public void MoonShade_LommelSeeliger_Terminator_AndReliefSign()
        {
            Vector3 n = new Vector3(0, 0, -1), cam = new Vector3(0, 0, -1), flat = new Vector3(0, 0, 1);
            SolarSystemRenderer.SphereTangents(n, out Vector3 east, out Vector3 north);
            Assert.Less(Vector3.Distance(east, Vector3.right), 1e-6f, "east = n x up = +x at the sub-camera point");
            Assert.Less(Vector3.Distance(north, Vector3.up), 1e-6f, "north = east x n = +y");
            // LS: a full Moon is evenly bright from the centre to near the limb.
            foreach (float mu in new[] { 1f, 0.7f, 0.4f, 0.15f })
            {
                var nn = new Vector3(Mathf.Sqrt(1 - mu * mu), 0, -mu);
                Assert.AreEqual(1f, SolarSystemRenderer.MoonShade(nn, cam, cam, flat, east, north, 0f), 1e-3f, "full Moon at mu " + mu);
            }
            Assert.AreEqual(0f, SolarSystemRenderer.MoonShade(n, cam, Vector3.right, flat, east, north, 0f), 1e-6f, "on the terminator");
            // The terminator bounds relief: a slope tilted toward the light stays dark beyond n.l = -0.015.
            var towardEast = new Vector3(0.6f, 0f, 0.8f);
            Vector3 lBehind = new Vector3(1f, 0f, 0.02f).normalized; // n.l = -0.02
            Assert.AreEqual(0f, SolarSystemRenderer.MoonShade(n, cam, lBehind, towardEast, east, north, 1f), 1e-6f, "night side stays dark");
            // Sign: a slope facing east (map x > 0) is brighter with the Sun in the east, darker with it in the west.
            Vector3 lEast = new Vector3(0.7f, 0f, -0.7f).normalized, lWest = new Vector3(-0.7f, 0f, -0.7f).normalized;
            float flatE = SolarSystemRenderer.MoonShade(n, cam, lEast, flat, east, north, 1f);
            Assert.Greater(SolarSystemRenderer.MoonShade(n, cam, lEast, towardEast, east, north, 1f), flatE + 0.1f, "east slope, Sun east");
            Assert.Less(SolarSystemRenderer.MoonShade(n, cam, lWest, towardEast, east, north, 1f), flatE - 0.1f, "east slope, Sun west");
            // Poles: the frame never degenerates (per-fragment frame, east falls back to +x on the axis).
            SolarSystemRenderer.SphereTangents(Vector3.up, out Vector3 ep, out Vector3 np);
            Assert.AreEqual(1f, ep.magnitude, 1e-5f); Assert.AreEqual(1f, np.magnitude, 1e-5f);
            SolarSystemRenderer.SphereTangents(new Vector3(1e-4f, 1f, 0f), out ep, out np);
            Assert.AreEqual(1f, ep.magnitude, 1e-4f, "near the pole"); Assert.AreEqual(0f, Vector3.Dot(ep, np), 1e-4f);
        }

        /// <summary>
        /// The shader against its twin, through the GPU: a unit sphere (SphereMesh) with the SolarBody material, white map,
        /// a constant relief map tilting every normal east, lit from the east, rendered orthographically into a float
        /// target; each sampled pixel inside the disc equals MoonShade for that point's normal and tangent frame.
        /// </summary>
        [Test]
        public void MoonShade_ShaderMatchesTwin_GpuReadback()
        {
            const int size = 128;
            var mat = new Material(AssetDatabase.LoadAssetAtPath<Material>("Assets/Art/Materials/Mat_SolarBody.mat"));
            _objs.Add(mat);
            var nrm = new Texture2D(4, 4, TextureFormat.RGBA32, false, true);
            _objs.Add(nrm);
            var tilt = new Vector3(0.5f, 0f, Mathf.Sqrt(0.75f)); // east-facing slope, 30 deg
            // UnpackNormal on desktop (DXT5nm path, UnpackNormalmapRGorAG): x = a * r * 2 - 1, y = g * 2 - 1.
            var px = new Color32[16];
            for (int i = 0; i < 16; i++) px[i] = new Color32(255, 128, 0, (byte)Mathf.RoundToInt((tilt.x * 0.5f + 0.5f) * 255f));
            nrm.SetPixels32(px); nrm.Apply(false);
            Vector3 l = new Vector3(0.8f, 0.1f, -0.6f).normalized;
            mat.SetTexture("_BaseMap", Texture2D.whiteTexture);
            mat.SetTexture("_NormalMap", nrm);
            mat.SetFloat("_Relief", 1f);
            mat.SetFloat("_Gain", 1f); mat.SetFloat("_Ambient", 0f); mat.SetFloat("_Emissive", 0f);
            mat.SetFloat("_LimbSoft", 0f); mat.SetFloat("_Flat", 0f); mat.SetColor("_Tint", Color.white);
            mat.SetVector("_Extinct", Vector4.one);
            mat.SetVector("_LightDir", l);
            var mesh = SphereMesh.Build(64, 128, "MoonTwinSphere");
            _objs.Add(mesh);
            float half = mesh.bounds.extents.x; // sphere radius
            const float dist = 1000f;
            var obj = Matrix4x4.TRS(new Vector3(0, 0, dist), Quaternion.identity, Vector3.one / half); // unit radius

            var rt = RenderTexture.GetTemporary(size, size, 24, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
            var read = new Texture2D(size, size, TextureFormat.RGBAFloat, false, true);
            _objs.Add(read);
            var prev = RenderTexture.active;
            var cmd = new UnityEngine.Rendering.CommandBuffer { name = "MoonTwin" };
            try
            {
                var view = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(1f, 1f, -1f)).inverse; // looking +z
                var proj = Matrix4x4.Ortho(-1.1f, 1.1f, -1.1f, 1.1f, 1f, 2000f);
                cmd.SetRenderTarget(rt);
                cmd.ClearRenderTarget(true, true, Color.black);
                cmd.SetViewProjectionMatrices(view, proj);
                cmd.SetGlobalVector("_WorldSpaceCameraPos", Vector4.zero);
                cmd.DrawMesh(mesh, obj, mat, 0, 0);
                bool asyncWas = ShaderUtil.allowAsyncCompilation;
                ShaderUtil.allowAsyncCompilation = false; // the real shader, not the placeholder
                try { Graphics.ExecuteCommandBuffer(cmd); }
                finally { ShaderUtil.allowAsyncCompilation = asyncWas; }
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
            var data = read.GetPixels();
            int n = 0, lit = 0;
            double maxErr = 0;
            for (int y = 8; y < size; y += 12)
                for (int x = 8; x < size; x += 12)
                {
                    float sx = ((x + 0.5f) / size * 2f - 1f) * 1.1f, sy = ((y + 0.5f) / size * 2f - 1f) * 1.1f;
                    float r2 = sx * sx + sy * sy;
                    if (r2 > 0.8f) continue; // away from the limb (facet edges)
                    // Readback rows may be flipped by the platform; the scene is symmetric in y (light y small, tilt east only),
                    // so compare against the twin at +y and accept either orientation via the mirrored pixel.
                    var nrmP = new Vector3(sx, sy, -Mathf.Sqrt(1f - r2));
                    SolarSystemRenderer.SphereTangents(nrmP, out Vector3 e, out Vector3 no);
                    float twin = SolarSystemRenderer.MoonShade(nrmP, -new Vector3(sx, sy, dist + nrmP.z), l, tilt, e, no, 1f);
                    float gpu = data[y * size + x].r, gpuFlip = data[(size - 1 - y) * size + x].r;
                    double err = Math.Min(Math.Abs(gpu - twin), Math.Abs(gpuFlip - twin));
                    maxErr = Math.Max(maxErr, err);
                    n++;
                    if (twin > 0.1f) lit++;
                    Assert.Less(err, 0.03, $"pixel ({x},{y}) gpu {gpu:0.000}/{gpuFlip:0.000} twin {twin:0.000}");
                }
            Debug.Log($"MoonShade GPU vs twin: {n} pixels, max |diff| {maxErr:0.0000}");
            Assert.Greater(n, 40); Assert.Greater(lit, 10, "lit pixels compared");
        }

        // Samples the visible hemisphere on a grid of the projected disc: lit fraction and the brightest limb point.
        private static double LitDiscFraction(Vector3 dir, Vector3 l, out Vector3 brightestLimb)
        {
            dir.Normalize();
            Vector3 u = Vector3.Cross(dir, Vector3.up).sqrMagnitude > 1e-6f ? Vector3.Cross(dir, Vector3.up).normalized : Vector3.right;
            Vector3 v = Vector3.Cross(u, dir);
            int lit = 0, all = 0;
            const int N = 200;
            for (int i = 0; i < N; i++)
            for (int j = 0; j < N; j++)
            {
                float x = (i + 0.5f) / N * 2 - 1, y = (j + 0.5f) / N * 2 - 1, r2 = x * x + y * y;
                if (r2 >= 1f) continue;
                Vector3 nrm = x * u + y * v - Mathf.Sqrt(1f - r2) * dir;
                all++;
                if (Vector3.Dot(nrm, l) > 0f) lit++;
            }
            brightestLimb = Vector3.zero;
            float best = -2f;
            for (int a = 0; a < 720; a++)
            {
                float t = a * Mathf.PI / 360f;
                Vector3 limb = Mathf.Cos(t) * u + Mathf.Sin(t) * v;
                float d = Vector3.Dot(limb, l);
                if (d > best) { best = d; brightestLimb = limb; }
            }
            return (double)lit / all;
        }

        private static double AngleDiff(double a, double b) => Math.Abs(((a - b) % 360 + 540) % 360 - 180);

        // ------------------------------------------------------------------ photometry

        [Test]
        public void OppositionSurge_IsMild_AndPeaksAtFull()
        {
            Assert.AreEqual(1f, SolarSystemRenderer.OppositionSurge(0), 1e-6f);
            Assert.AreEqual(1f / 1.25f, SolarSystemRenderer.OppositionSurge(90), 1e-4f);
            Assert.Greater(SolarSystemRenderer.OppositionSurge(2), SolarSystemRenderer.OppositionSurge(10));
            Assert.Greater(SolarSystemRenderer.OppositionSurge(10), SolarSystemRenderer.OppositionSurge(30));
        }

        [Test]
        public void Earthshine_FollowsEarthsPhase_AndOnlyWithTheSunDown()
        {
            Assert.AreEqual(0f, SolarSystemRenderer.Earthshine(0.1, 5.0), 1e-9f, "Sun up");
            Assert.AreEqual(0f, SolarSystemRenderer.Earthshine(0.1, 0.0), 1e-9f, "Sun on the horizon");
            Assert.AreEqual(SolarSystemRenderer.EarthshineMax * 0.9f, SolarSystemRenderer.Earthshine(0.1, -12.0), 1e-6f, "crescent, night");
            Assert.AreEqual(0f, SolarSystemRenderer.Earthshine(1.0, -12.0), 1e-9f, "full Moon: the Earth is new");
            Assert.Greater(SolarSystemRenderer.Earthshine(0.1, -12.0), SolarSystemRenderer.Earthshine(0.5, -12.0));
            Assert.Greater(SolarSystemRenderer.Earthshine(0.1, -6.0), SolarSystemRenderer.Earthshine(0.1, -3.0));
            Assert.Less(SolarSystemRenderer.EarthshineMax, 0.01f, "very faint");
        }

        [Test]
        public void Apply_SetsMoonRelief_Surge_AndEarthshine()
        {
            double jd = AstroTime.JulianDay(2026, 12, 18 + 17.0 / 24.0); // 20:00 in Istanbul
            var s = At("istanbul_street", jd);
            var r = Renderer();
            Apply(r, s, jd);
            var m = r.MaterialFor("moon");
            Assert.AreEqual(AssetDatabase.LoadAssetAtPath<Texture2D>(NormalPath), m.GetTexture("_NormalMap"));
            Assert.AreEqual(AssetDatabase.LoadAssetAtPath<Texture2D>(ColourPath), m.GetTexture("_BaseMap"));
            Assert.AreEqual(SolarSystemRenderer.MoonRelief, m.GetFloat("_Relief"), 1e-6f);
            var face = r.LastMoonFace;
            Assert.AreEqual(SolarSystemRenderer.MoonGain * SolarSystemRenderer.OppositionSurge(face.PhaseAngleDeg), m.GetFloat("_Gain"), 1e-5f);
            Assert.AreEqual(SolarSystemRenderer.Earthshine(face.IlluminatedFraction, s.Sun.Horizontal.AltDeg), m.GetFloat("_Ambient"), 1e-6f);
        }

        // ------------------------------------------------------------------ assets

        [Test]
        public void MoonTextures_ImportSettings()
        {
            var c = (TextureImporter)AssetImporter.GetAtPath(ColourPath);
            Assert.IsNotNull(c, ColourPath);
            Assert.AreEqual(TextureImporterType.Default, c.textureType);
            Assert.IsTrue(c.sRGBTexture, "colour is sRGB");
            Assert.IsTrue(c.mipmapEnabled, "colour mips");
            Assert.AreEqual(TextureWrapMode.Repeat, c.wrapModeU, "longitude wraps");
            Assert.AreEqual(TextureWrapMode.Clamp, c.wrapModeV, "poles clamp");
            var cs = c.GetPlatformTextureSettings("Standalone");
            Assert.IsTrue(cs.overridden);
            Assert.AreEqual(TextureImporterFormat.BC7, cs.format);
            Assert.AreEqual(8192, cs.maxTextureSize);
            var ct = AssetDatabase.LoadAssetAtPath<Texture2D>(ColourPath);
            Assert.AreEqual(8192, ct.width); Assert.AreEqual(4096, ct.height);
            Assert.Greater(ct.mipmapCount, 10);

            var n = (TextureImporter)AssetImporter.GetAtPath(NormalPath);
            Assert.IsNotNull(n, NormalPath);
            Assert.AreEqual(TextureImporterType.NormalMap, n.textureType);
            Assert.IsFalse(n.sRGBTexture, "normal map is linear");
            Assert.IsTrue(n.mipmapEnabled, "normal mips");
            var ns = n.GetPlatformTextureSettings("Standalone");
            Assert.IsTrue(ns.overridden);
            Assert.AreEqual(TextureImporterFormat.BC5, ns.format);
            var nt = AssetDatabase.LoadAssetAtPath<Texture2D>(NormalPath);
            Assert.AreEqual(4096, nt.width); Assert.AreEqual(2048, nt.height);
        }

        [Test]
        public void LocationScenes_UseTheNasaMoon()
        {
            string colourGuid = AssetDatabase.AssetPathToGUID(ColourPath), normalGuid = AssetDatabase.AssetPathToGUID(NormalPath);
            foreach (var scene in new[] { "Assets/Scenes/Loc_istanbul_street.unity", "Assets/Scenes/Loc_alqueva.unity" })
            {
                string text = File.ReadAllText(scene);
                int moon = 0, idx = 0;
                while ((idx = text.IndexOf("  - id: moon\n    map: {fileID: 2800000, guid: " + colourGuid + ", type: 3}\n    normal: {fileID: 2800000, guid: " + normalGuid + ", type: 3}", idx, StringComparison.Ordinal)) >= 0) { moon++; idx++; }
                Assert.AreEqual(2, moon, scene + ": naked-eye and telescope renderers");
            }
        }

        [Test]
        public void SolarBodyShader_HasRelief_AndCompiles()
        {
            var s = Shader.Find("StarDiscovery/SolarBody");
            Assert.IsNotNull(s);
            Assert.IsFalse(ShaderUtil.ShaderHasError(s), "compile errors");
            Assert.GreaterOrEqual(s.FindPropertyIndex("_NormalMap"), 0);
            Assert.GreaterOrEqual(s.FindPropertyIndex("_Relief"), 0);
        }
    }
}
