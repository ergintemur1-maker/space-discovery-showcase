using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using StarDiscovery.Core;
using StarDiscovery.Game;
using StarDiscovery.Game.Sky;
using StarDiscovery.Game.Telescope;
using UnityEditor;
using UnityEngine;

namespace StarDiscovery.Tests
{
    /// <summary>Task 12: Tycho-2 sky tiles in the views, and the Milky Way.</summary>
    public class DeepSkyTests
    {
        private readonly List<GameObject> _gos = new List<GameObject>();
        private string _save;
        private GameRoot _root;

        // Scutum star cloud near M11 (J2000), a rich Milky Way field.
        private const double FieldRa = 282.77, FieldDec = -6.27;

        [SetUp]
        public void SetUp()
        {
            _save = Path.Combine(Path.GetTempPath(), "sd_deep_" + Guid.NewGuid().ToString("N") + ".json");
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
            if (File.Exists(_save)) File.Delete(_save);
            foreach (var extra in Directory.GetFiles(Path.GetDirectoryName(_save), Path.GetFileName(_save) + ".*")) File.Delete(extra);
        }

        private GameObject Make(string name) { var g = new GameObject(name); _gos.Add(g); return g; }

        private SkySnapshot At(string locId, DateTime local)
        {
            _root.Progress.LocationId = locId;
            _root.Progress.JdUt = _root.CurrentLocation.LocalToJdUt(local);
            _root.RebuildSnapshot();
            return _root.Snapshot;
        }

        private StarFieldRenderer ScopeField(SkySnapshot s)
        {
            var go = Make("TelescopeStars");
            go.AddComponent<MeshFilter>();
            go.AddComponent<MeshRenderer>().sharedMaterial = AssetDatabase.LoadAssetAtPath<Material>("Assets/Art/Materials/Mat_TelescopeStars.mat");
            var f = go.AddComponent<StarFieldRenderer>();
            f.Build(_root.Catalog);
            f.Orient(s.JdUt, s.Location);
            f.SetMaxPointPx(TelescopeView.MaxPointPx);
            return f;
        }

        private Camera ScopeCamera(float trueFieldDeg)
        {
            var cam = Make("ScopeCam").AddComponent<Camera>();
            cam.aspect = 16f / 9f;
            cam.fieldOfView = TelescopeView.VerticalFovFor(trueFieldDeg, cam.aspect);
            cam.nearClipPlane = TelescopeView.NearClip;
            cam.farClipPlane = TelescopeView.FarClip;
            return cam;
        }

        // A dark summer night (Sun below -18, Moon down) in July 2027 with the Scutum cloud highest.
        private SkySnapshot SummerNight(string locId, out Vector3 fieldDir)
        {
            SkySnapshot best = null;
            fieldDir = Vector3.up;
            double bestAlt = -90;
            for (int day = 1; day <= 31 && bestAlt < 40; day++)
                for (int h = 21; h <= 26; h++)
                {
                    var s = At(locId, new DateTime(2027, 7, day, 0, 0, 0).AddHours(h));
                    if (s.Sun.Horizontal.AltDeg > -18 || s.Moon.Horizontal.AltDeg > -2) continue;
                    var dir = SkyMath.HorizonRotation(s.JdUt, s.Location) * SkyMath.MeshVector(FieldRa, FieldDec);
                    double alt = Math.Asin(dir.y) * 180 / Math.PI;
                    if (alt > bestAlt) { bestAlt = alt; best = s; fieldDir = dir; }
                }
            Assert.NotNull(best);
            Assert.Greater(bestAlt, 30.0);
            _root.Progress.JdUt = best.JdUt;
            _root.RebuildSnapshot();
            return _root.Snapshot;
        }

        private static bool InView(Camera cam, Vector3 dirWorld)
        {
            var vp = cam.WorldToViewportPoint(cam.transform.position + dirWorld * 900f);
            return vp.z > 0f && vp.x >= 0f && vp.x <= 1f && vp.y >= 0f && vp.y <= 1f;
        }

        [Test]
        public void TelescopeAtADarkSite_LoadsOnlyNearbyTiles_AndTheLayersItsLimitReaches()
        {
            var s = SummerNight("alqueva", out var dir);
            var f = ScopeField(s);
            var cam = ScopeCamera(52f / 35.2f); // 80 mm with the 25 mm eyepiece
            cam.transform.rotation = Quaternion.LookRotation(dir, Vector3.up);
            double limit = Core.Optics.LimitingMagnitude(s.EffectiveNelm, 80.0);
            Assert.AreEqual(11.7, limit, 0.05);
            f.SetFov(cam.fieldOfView);
            f.SetLimitingMagnitude(limit);
            f.UpdateFaint(cam, 0);

            var faint = f.Faint;
            Assert.NotNull(faint);
            Assert.AreEqual(3, faint.LayersShown);
            var tiles = StarTileSource.Shared;
            Vector3 local = Quaternion.Inverse(f.transform.rotation) * dir;
            var centre = new Vec3d(local.x, local.z, local.y);
            float radius = TileStarField.HalfDiagonalDeg(cam) + TileStarField.MarginDeg;
            var groups = new HashSet<int>(faint.ShownGroups);
            Assert.That(groups.Count, Is.InRange(1, 12), "a 1.5 degree field (+1 degree margin) touches a handful of 3072 tiles");
            foreach (int t in groups)
            {
                double ang = Math.Acos(Math.Min(1.0, centre.Normalized().Dot(tiles.Centre(t)))) * 180 / Math.PI;
                Assert.LessOrEqual(ang, radius + tiles.RadiusDeg(t) + 1e-6, "tile " + t + " is not near the field");
            }
            Assert.Greater(faint.ShownStars, 500);
            Debug.Log($"80 mm at Alqueva: limit {limit:F2}, {groups.Count} tiles x 3 layers, {faint.ShownStars} stars in meshes, ~{faint.ApproxBytes / 1024} KiB");

            // A steady view does no work.
            int rebuilds = faint.Rebuilds;
            for (int i = 0; i < 5; i++) f.UpdateFaint(cam, 0);
            Assert.AreEqual(rebuilds, faint.Rebuilds);

            // Beyoglu-like limit (8.3): layer 1 only.
            f.SetLimitingMagnitude(8.3);
            f.UpdateFaint(cam, 0);
            Assert.AreEqual(1, faint.LayersShown);
            // Just under BSC5's end: only the few Tycho stars brighter than 6.5 that BSC5 lacks (none in this small field).
            f.SetLimitingMagnitude(6.3);
            f.UpdateFaint(cam, 0);
            Assert.AreEqual(0, faint.LayersShown);
            Assert.IsTrue(faint.BrightGapShown);
            Assert.LessOrEqual(faint.ShownStars, 2);
            // A city naked eye: nothing.
            f.SetLimitingMagnitude(5.6);
            f.UpdateFaint(cam, 0);
            Assert.AreEqual(0, faint.ShownStars);
            Assert.IsFalse(faint.BrightGapShown);
        }

        [Test]
        public void TelescopeField_DrawnCount_EqualsABruteForceCountOverTheCatalogue()
        {
            var s = SummerNight("alqueva", out var dir);
            var f = ScopeField(s);
            var cam = ScopeCamera(52f / 35.2f);
            cam.transform.rotation = Quaternion.LookRotation(dir, Vector3.up);
            double limit = Core.Optics.LimitingMagnitude(s.EffectiveNelm, 80.0);
            f.SetFov(cam.fieldOfView);
            f.SetLimitingMagnitude(limit);
            f.UpdateFaint(cam, 0);
            int drawn = f.Faint.CountDrawn(s.Location, limit, cam);

            // Independent count: every Tycho star within 15 degrees, same rule as the shader, inside the camera.
            var tiles = StarTileSource.Shared;
            Vector3 local = Quaternion.Inverse(f.transform.rotation) * dir;
            var around = tiles.TilesInCone(new Vec3d(local.x, local.z, local.y), 15.0);
            var chunk = new TileStarChunk();
            float lim = (float)limit;
            int brute = 0;
            foreach (int t in around)
                for (int layer = 1; layer <= tiles.LayerCount; layer++)
                {
                    tiles.LoadInto(t, layer, chunk);
                    for (int i = 0; i < chunk.Count; i++)
                    {
                        if (chunk.V[i] > lim) continue;
                        var app = SkyMath.Refract(f.transform.rotation * new Vector3(chunk.X[i], chunk.Z[i], chunk.Y[i]));
                        var h = SkyMath.ToHorizontal(app);
                        if (h.AltDeg <= 0 || h.AltDeg <= s.Location.MaskAltAt(h.AzDeg)) continue;
                        if (InView(cam, app)) brute++;
                    }
                }
            Debug.Log($"Scutum field, 80 mm x35 at Alqueva: drawn (CPU twin) {drawn}, brute force {brute}");
            Assert.Greater(brute, 100);
            Assert.AreEqual(brute, drawn);
        }

        [Test]
        public void NakedEye_BrightGapUnder6p5_FullLayersPast6p5()
        {
            var s = SummerNight("alqueva", out var dir);
            var f = ScopeField(s);
            var cam = Make("NakedCam").AddComponent<Camera>();
            cam.aspect = 16f / 9f;
            cam.fieldOfView = LookController.DefaultFov;
            cam.transform.rotation = Quaternion.LookRotation(dir, Vector3.up);
            f.SetFov(cam.fieldOfView);
            f.SetLimitingMagnitude(5.4);              // below any Tycho star the file holds: the file is not even needed
            f.UpdateFaint(cam, SkyRig.NakedEyeTileLevel);
            Assert.IsNull(f.Faint);
            f.SetLimitingMagnitude(s.EffectiveNelm);  // 6.4: only the Tycho stars brighter than 6.5 that BSC5 lacks
            f.UpdateFaint(cam, SkyRig.NakedEyeTileLevel);
            Assert.NotNull(f.Faint);
            Assert.IsTrue(f.Faint.BrightGapShown);
            Assert.AreEqual(0, f.Faint.LayersShown);
            Assert.That(f.Faint.ShownStars, Is.InRange(5, 400), "a few hundred stars at most, not layer 1");
            Assert.IsTrue(f.Faint.NearestShown(Vector3.up, out _, out float m));
            Assert.LessOrEqual(m, 6.5f);
            f.SetLimitingMagnitude(7.2);              // a darker site
            f.UpdateFaint(cam, SkyRig.NakedEyeTileLevel);
            Assert.AreEqual(1, f.Faint.LayersShown);
            Assert.IsFalse(f.Faint.BrightGapShown);
            Assert.That(f.Faint.ShownChunks, Is.InRange(5, 80), "16-tile groups, not 3072 tiles");
        }

        // Known Tycho-2 stars: the direction in the chunk mesh is SkyMath.MeshVector of the catalogue RA/Dec (J2000).
        [TestCase(1.12558209, 2.26739400, 8.506f, "TYC 1-13-1")]
        [TestCase(96.42690675, -35.69740041, 7.862f, "TYC 7085-629-1")]
        [TestCase(246.72142333, -64.03860444, 11.960f, "TYC 9045-585-1")]
        public void KnownTychoStar_RenderedDirectionIsItsCatalogueDirection(double ra, double dec, float v, string name)
        {
            var s = At("alqueva", new DateTime(2027, 7, 2, 0, 0, 0));
            var f = ScopeField(s);
            var cam = ScopeCamera(52f / 35.2f);
            var local = SkyMath.MeshVector(ra, dec);
            var world = f.transform.rotation * local;
            cam.transform.rotation = Quaternion.LookRotation(world, Vector3.up);
            f.SetFov(cam.fieldOfView);
            f.SetLimitingMagnitude(12.5);
            f.UpdateFaint(cam, 0);
            Assert.IsTrue(f.Faint.NearestShown(local, out var got, out float mag), name);
            Assert.Less(Vector3.Angle(local, got) * 3600f, 1.0f, name + " position (arcsec)");
            Assert.Less(Vector3.Angle(world, f.transform.rotation * got) * 3600f, 1.0f, name + " rendered (world) direction");
            Assert.AreEqual(v, mag, 0.03f, name + " V");
        }

        [Test]
        public void ZoomingOut_ReloadsSoTheWholeViewIsCovered()
        {
            var s = SummerNight("alqueva", out var dir);
            var f = ScopeField(s);
            var cam = ScopeCamera(52f / 146.7f);      // 80 mm at 147x
            cam.transform.rotation = Quaternion.LookRotation(dir, Vector3.up);
            f.SetLimitingMagnitude(11.7);
            var tiles = StarTileSource.Shared;
            Vector3 local = Quaternion.Inverse(f.transform.rotation) * dir;
            var centre = new Vec3d(local.x, local.z, local.y);
            int rebuildsBefore = -1;
            // widen the view in small steps (each under the margin) up to the 6 degree finder
            for (float field = 52f / 146.7f; field <= 6.01f; field += 0.3f)
            {
                cam.fieldOfView = TelescopeView.VerticalFovFor(field, cam.aspect);
                f.SetFov(cam.fieldOfView);
                f.UpdateFaint(cam, 0);
                var shown = new HashSet<int>(f.Faint.ShownGroups);
                foreach (int t in tiles.TilesInCone(centre, TileStarField.HalfDiagonalDeg(cam)))
                    if (tiles.Count(t, 1) + tiles.Count(t, 2) + tiles.Count(t, 3) > 0)
                        Assert.IsTrue(shown.Contains(t), "field " + field.ToString("F2") + " deg: tile " + t + " in view but not loaded");
                if (rebuildsBefore < 0) rebuildsBefore = f.Faint.Rebuilds;
            }
            Assert.Greater(f.Faint.Rebuilds, rebuildsBefore, "zooming out rebuilt");
            int rebuilds = f.Faint.Rebuilds;
            f.UpdateFaint(cam, 0);
            Assert.AreEqual(rebuilds, f.Faint.Rebuilds, "a steady view does not rebuild");
        }

        // A tile file that goes bad under the game (here: shrunk after open) must not stop the sky.
        [Test]
        public void BrokenTileFile_SwitchesTheFaintStarsOff_AndSkyRigApplyCarriesOn()
        {
            var bytes = File.ReadAllBytes(StarTileSource.FilePath);
            var ms = new MemoryStream();
            ms.Write(bytes, 0, bytes.Length);
            var broken = StarTiles.Open(ms);
            ms.SetLength(200000); // header + index survive, the records are gone
            string previous = UnityEditor.SceneManagement.EditorSceneManager.GetActiveScene().path;
            var s = SummerNight("alqueva", out _); // before the scene change (which removes this test's GameRoot object)
            try
            {
                StarTileSource.SetForTests(broken);
                UnityEditor.SceneManagement.EditorSceneManager.OpenScene("Assets/Scenes/Loc_alqueva.unity", UnityEditor.SceneManagement.OpenSceneMode.Single);
                var rig = UnityEngine.Object.FindFirstObjectByType<SkyRig>();
                rig.Init(_root.Catalog, s.Location);
                Assert.DoesNotThrow(() => rig.Apply(s, s.JdUt, new Horizontal(30.0, 180.0)));
                Assert.DoesNotThrow(() => rig.Apply(s, s.JdUt, new Horizontal(30.0, 180.0)));
                Assert.NotNull(rig.Stars.Faint);
                Assert.IsTrue(rig.Stars.Faint.Failed);
                Assert.AreEqual(0, rig.Stars.Faint.ShownStars);
                Assert.AreEqual(21.5, rig.MilkyWay.SkySb, 0.1, "the Milky Way (after the faint stars in Apply) was still set");
                // a telescope field on the same broken file
                var f = ScopeField(s);
                var cam = ScopeCamera(1.5f);
                f.SetLimitingMagnitude(11.7);
                Assert.DoesNotThrow(() => f.UpdateFaint(cam, 0));
                Assert.IsTrue(f.Faint.Failed);
            }
            finally
            {
                StarTileSource.SetForTests(null);
                broken.Dispose();
                if (!string.IsNullOrEmpty(previous))
                    UnityEditor.SceneManagement.EditorSceneManager.OpenScene(previous, UnityEditor.SceneManagement.OpenSceneMode.Single);
            }
        }

        // ---- Milky Way

        [Test]
        public void MilkyWay_InvisibleInBeyoglu_ClearAtAlqueva_FadesAtHighPower()
        {
            double beyoglu = SkyBrightness.SqmFromNelm(3.0), alqueva = SkyBrightness.SqmFromNelm(6.4);
            float sgr = MilkyWayRenderer.RefLum;
            Assert.AreEqual(0f, MilkyWayRenderer.Contribution(sgr, beyoglu));
            Assert.AreEqual(0f, MilkyWayRenderer.Contribution(1f, beyoglu), "not even the brightest map pixel");
            Assert.AreEqual(0f, MilkyWayRenderer.Contribution(sgr, 18.9), "the rule's edge: invisible in skies brighter than SQM 19");
            float dark = MilkyWayRenderer.Contribution(sgr, alqueva);
            Assert.Greater(dark, 0.015f);
            Assert.Greater(MilkyWayRenderer.Contribution(0.035f, alqueva), 0f, "the Cygnus star cloud shows too");
            // Moonlight (full Moon up: EffectiveNelm one magnitude worse) weakens it.
            Assert.Less(MilkyWayRenderer.Contribution(sgr, SkyBrightness.SqmFromNelm(5.4)), 0.5f * dark);
            // 80 mm: 35x leaves it visible, 147x (6 mm eyepiece) all but removes it.
            float low = MilkyWayRenderer.Contribution(sgr, alqueva, SkyBrightness.TelescopeDimMag(80, 35.2));
            float high = MilkyWayRenderer.Contribution(sgr, alqueva, SkyBrightness.TelescopeDimMag(80, 146.7));
            Assert.Greater(low, 0.3f * dark);
            Assert.Less(high, 0.05f * dark);
            // Extinction (Core Extinction, Alqueva's k = 0.20): weaker toward the horizon, none at the zenith.
            Assert.Less(MilkyWayRenderer.Contribution(sgr, alqueva, 0, 11.5, 0.20), dark);
            Assert.AreEqual(dark, MilkyWayRenderer.Contribution(sgr, alqueva, 0, 90.0, 0.20), 1e-6f);
        }

        [Test]
        public void MilkyWayRenderer_IsOffInTheCity_OnAtTheDarkSite_InTheStarFrame()
        {
            var go = Make("MilkyWay");
            go.AddComponent<MeshFilter>();
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = AssetDatabase.LoadAssetAtPath<Material>("Assets/Art/Materials/Mat_MilkyWay.mat");
            Assert.NotNull(r.sharedMaterial);
            Assert.AreEqual("StarDiscovery/MilkyWay", r.sharedMaterial.shader.name);
            Assert.NotNull(r.sharedMaterial.GetTexture("_MainTex"));
            var mw = go.AddComponent<MilkyWayRenderer>();
            var dark = SummerNight("alqueva", out _);
            var rot = SkyMath.HorizonRotation(dark.JdUt, dark.Location);
            mw.Apply(dark, rot);
            Assert.IsTrue(r.enabled);
            Assert.AreEqual(21.53, mw.SkySb, 0.01);
            Assert.AreEqual(0f, Quaternion.Angle(rot, go.transform.rotation), 1e-3f);
            var city = SummerNight("istanbul_street", out _);
            mw.Apply(city, SkyMath.HorizonRotation(city.JdUt, city.Location));
            Assert.IsFalse(r.enabled, "Beyoglu: nothing to draw, no draw call");
        }

        [Test]
        public void MilkyWay_MapUv_RoundTripsAndFollowsTheMapsConvention()
        {
            foreach (var (ra, dec) in new[] { (0.0, 0.0), (90.0, 30.0), (266.4, -28.9), (359.0, 89.0) })
            {
                var uv = MilkyWayRenderer.MapUv(ra, dec);
                MilkyWayRenderer.UvToRaDec(uv, out double r2, out double d2);
                Assert.AreEqual(ra, r2, 1e-3); Assert.AreEqual(dec, d2, 1e-3);
            }
            Assert.AreEqual(0.5f, MilkyWayRenderer.MapUv(0, 0).x, 1e-6f);   // RA 0 at the centre
            Assert.AreEqual(0.25f, MilkyWayRenderer.MapUv(90, 0).x, 1e-6f); // RA grows to the left
            Assert.AreEqual(1f, MilkyWayRenderer.MapUv(0, 90).y, 1e-6f);    // north at the top
        }

        [Test]
        public void MilkyWay_Map_BrightestRegionIsTowardTheGalacticCentre()
        {
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Art/Sky/milkyway_2020_8k.exr");
            Assert.NotNull(tex);
            Assert.AreEqual(8192, tex.width);
            const int w = 360, h = 180; // 1 degree per pixel
            var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
            var prev = RenderTexture.active;
            var read = new Texture2D(w, h, TextureFormat.RGBAFloat, false, true);
            try
            {
                Graphics.Blit(tex, rt);
                RenderTexture.active = rt;
                read.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                read.Apply();
            }
            finally { RenderTexture.active = prev; RenderTexture.ReleaseTemporary(rt); }
            var px = read.GetPixels();
            UnityEngine.Object.DestroyImmediate(read);
            float Lum(int x, int y) { var c = px[((y + h) % h) * w + ((x + w) % w)]; return 0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b; }
            float best = -1f; int bx = 0, by = 0;
            for (int y = 2; y < h - 2; y++)
                for (int x = 0; x < w; x++)
                {
                    float sum = 0f;
                    for (int dy = -2; dy <= 2; dy++) for (int dx = -2; dx <= 2; dx++) sum += Lum(x + dx, y + dy);
                    if (sum > best) { best = sum; bx = x; by = y; }
                }
            MilkyWayRenderer.UvToRaDec(new Vector2((bx + 0.5f) / w, (by + 0.5f) / h), out double ra, out double dec);
            Debug.Log($"Milky Way map: brightest 5x5 deg at RA {ra:F1} Dec {dec:F1}; 1 deg peak lum {best / 25f:F3}");
            Assert.AreEqual(268.0, ra, 6.0, "RA of the bright bulge (Galactic Centre 266.4, Sgr star cloud 270.5)");
            Assert.AreEqual(-29.0, dec, 6.0);
            // The north galactic pole (RA 192.9, Dec +27.1) is dark; the Large Magellanic Cloud (80.9, -69.8) is not.
            float At(double r, double d) { var uv = MilkyWayRenderer.MapUv(r, d); return Lum((int)(uv.x * w), (int)(uv.y * h)); }
            Assert.Less(At(192.9, 27.1), 0.05f * best / 25f);
            Assert.Greater(At(80.9, -69.8), 10f * At(192.9, 27.1));
        }
    }
}
