using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using StarDiscovery.Core;
using StarDiscovery.Game;
using StarDiscovery.Game.Sky;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace StarDiscovery.EditorTools
{
    /// <summary>
    /// Headless visual check (no Play mode): opens a location scene, boots GameRoot at a given local time, aims the
    /// camera, renders 1600x900 into a RenderTexture and writes PNGs plus a text log of what was drawn.
    /// Run: Unity.exe -batchmode -projectPath game -executeMethod StarDiscovery.EditorTools.ShotRunner.Run -quit
    /// (without -nographics, so the GPU renders).
    /// </summary>
    public static class ShotRunner
    {
        private const int W = 1600, H = 900;

        private enum AimKind { Moon, South30, Mars, Sun }

        private struct Shot
        {
            public string Name, LocId; public DateTime Local; public AimKind Aim; public float Fov;
            public Shot(string name, string locId, DateTime local, AimKind aim, float fov)
            { Name = name; LocId = locId; Local = local; Aim = aim; Fov = fov; }
        }

        public static string OutDir => Path.GetFullPath(Path.Combine(Application.dataPath, "../../.superpowers/sdd/2026-11-22-graybox-slice/shots"));

        public static void Run()
        {
            int code = 0;
            try { RunAll(); }
            catch (Exception e) { Debug.LogException(e); code = 1; }
            if (Application.isBatchMode) EditorApplication.Exit(code);
        }

        /// <summary>
        /// What Play does every frame and an edit-mode render skips (the scene keeps its saved night lighting
        /// otherwise, CPB): the panorama's weights for this Sun, StreetLighting's lights and RenderSettings
        /// (sceneLighting true: the scene is changed, so callers reopen it afterwards) and the telescope's reflection
        /// probe rendered once for this Sun (TelescopeReflections.CaptureImmediate; RenderProbe does nothing outside Play).
        /// </summary>
        public static void LightLikePlay(SkySnapshot snap)
        {
            double alt = snap.Sun.Horizontal.AltDeg, az = snap.Sun.Horizontal.AzDeg;
            var pano = UnityEngine.Object.FindFirstObjectByType<StarDiscovery.Game.Locations.PanoramaRig>();
            if (pano != null) { pano.MarkDirty(); pano.Apply(alt); }
            var street = UnityEngine.Object.FindFirstObjectByType<StarDiscovery.Game.Locations.StreetLighting>();
            if (street != null) street.Apply(alt, az, true);
            var refl = UnityEngine.Object.FindFirstObjectByType<StarDiscovery.Game.Telescope.TelescopeReflections>();
            if (refl != null) refl.CaptureImmediate(alt);
        }

        private static void RunAll()
        {
            string previous = Application.isBatchMode ? null : EditorSceneManager.GetActiveScene().path;
            var evening = new DateTime(2026, 12, 15, 21, 0, 0);
            var night = new DateTime(2026, 12, 16, 2, 30, 0);
            var shots = new List<Shot>
            {
                new Shot("t15-istanbul-2100-moon", "istanbul_street", evening, AimKind.Moon, 60f),
                new Shot("t15-istanbul-2100-moon-zoom", "istanbul_street", evening, AimKind.Moon, 1.5f),
                new Shot("t15-istanbul-2100-south30", "istanbul_street", evening, AimKind.South30, 60f),
                new Shot("t15-istanbul-0230-south30", "istanbul_street", night, AimKind.South30, 60f),
                new Shot("t15-istanbul-0230-mars", "istanbul_street", night, AimKind.Mars, 60f),
                new Shot("t15-alqueva-2100-south30", "alqueva", evening, AimKind.South30, 60f),
                new Shot("t15-alqueva-0230-south30", "alqueva", night, AimKind.South30, 60f),
                new Shot("t15-istanbul-1230-sun", "istanbul_street", new DateTime(2026, 12, 16, 12, 30, 0), AimKind.Sun, 60f),
            };
            Directory.CreateDirectory(OutDir);
            var log = new StringBuilder();
            log.AppendLine("Task 15 shots, " + SystemInfo.graphicsDeviceType + " / " + SystemInfo.graphicsDeviceName);

            string openScene = null;
            GameObject rootGo = null;
            GameRoot root = null;
            string save = Path.Combine(Path.GetTempPath(), "sd_shots_" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                foreach (var shot in shots)
                {
                    string scenePath = "Assets/Scenes/Loc_" + shot.LocId + ".unity";
                    if (openScene != scenePath)
                    {
                        EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
                        openScene = scenePath;
                        rootGo = new GameObject("GameRoot (shots)");
                        rootGo.AddComponent<GameClock>();
                        root = rootGo.AddComponent<GameRoot>();
                        root.SavePath = save;
                        root.Boot();
                    }
                    root.Progress.LocationId = shot.LocId;
                    var loc = root.CurrentLocation;
                    root.Progress.JdUt = loc.LocalToJdUt(shot.Local);
                    root.RebuildSnapshot();
                    var snap = root.Snapshot;

                    var rig = UnityEngine.Object.FindFirstObjectByType<SkyRig>();
                    if (rig == null) throw new InvalidOperationException("No SkyRig in " + scenePath + " (run SceneSetup.SetupSkyScenes)");
                    rig.Init(root.Catalog, loc);

                    Horizontal aim;
                    switch (shot.Aim)
                    {
                        case AimKind.Moon: aim = snap.Moon.Horizontal; break;
                        case AimKind.Mars: aim = Find(snap, "planet:mars").Horizontal; break;
                        case AimKind.Sun: aim = snap.Sun.Horizontal; break;
                        default: aim = new Horizontal(30.0, 180.0); break;
                    }
                    var cam = rig.Look.Camera;
                    cam.cullingMask = StarDiscovery.Game.Locations.ViewLayers.NakedMask; // as LookController.Awake in Play
                    rig.Look.SetAim(aim);
                    cam.fieldOfView = shot.Fov;
                    rig.Apply(snap, snap.JdUt, rig.Look.CurrentAim);
                    LightLikePlay(snap);

                    cam.aspect = (float)W / H;
                    var tex = Render(cam);
                    string png = Path.Combine(OutDir, shot.Name + ".png");
                    File.WriteAllBytes(png, tex.EncodeToPNG());

                    log.AppendLine();
                    log.AppendLine(Describe(shot, snap, rig, loc, png));
                    Probe(log, tex, cam, snap, rig.LimitingMagnitude);
                    cam.ResetAspect();
                    UnityEngine.Object.DestroyImmediate(tex);
                }
            }
            finally
            {
                if (rootGo != null) UnityEngine.Object.DestroyImmediate(rootGo);
                if (File.Exists(save)) File.Delete(save);
                // LightLikePlay changed the scene's lights: reopen without saving
                if (!string.IsNullOrEmpty(previous)) EditorSceneManager.OpenScene(previous, OpenSceneMode.Single);
            }
            string logPath = Path.Combine(OutDir, "t15-shots.txt");
            File.WriteAllText(logPath, log.ToString().Replace("\r\n", "\n"));
            Debug.Log("[ShotRunner] wrote " + shots.Count + " shots to " + OutDir + "\n" + log);
        }

        private static Texture2D Render(Camera cam)
        {
            var rt = new RenderTexture(W, H, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 1 };
            rt.Create();
            var prevTarget = cam.targetTexture;
            var prevActive = RenderTexture.active;
            try
            {
                cam.targetTexture = rt;
                cam.Render();
                RenderTexture.active = rt;
                var tex = new Texture2D(W, H, TextureFormat.RGBA32, false);
                tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
                tex.Apply();
                return tex;
            }
            finally
            {
                cam.targetTexture = prevTarget;
                RenderTexture.active = prevActive;
                rt.Release();
                UnityEngine.Object.DestroyImmediate(rt);
            }
        }

        private static string Describe(Shot shot, SkySnapshot s, SkyRig rig, Location loc, string png)
        {
            var inv = CultureInfo.InvariantCulture;
            var mars = Find(s, "planet:mars");
            var venus = Find(s, "planet:venus");
            int drawn = rig.Stars.CountDrawn(loc, rig.LimitingMagnitude);
            int visible = 0;
            foreach (var b in s.Bodies) if (b.Type == BodyType.Star && SkyQuery.IsVisible(s, b, rig.LimitingMagnitude)) visible++;
            return string.Format(inv,
                "{0}: {1} local {2:yyyy-MM-dd HH:mm}, aim alt {3:F1} az {4:F1}, FOV {5}\n" +
                "  sun alt {6:F1}; moon alt {7:F1} az {8:F1} illum {9:F2} diam {10:F0}\"; mars alt {11:F1} az {12:F1} mag {13:F1}; venus alt {14:F1}\n" +
                "  EffectiveNelm {15:F2}, limit {16:F2}; stars drawn (CPU mirror) {17}, SkyQuery visible {18}\n  -> {19}",
                shot.Name, loc.Name, shot.Local, rig.Look.CurrentAim.AltDeg, rig.Look.CurrentAim.AzDeg, shot.Fov,
                s.Sun.Horizontal.AltDeg, s.Moon.Horizontal.AltDeg, s.Moon.Horizontal.AzDeg, s.Moon.IlluminatedFraction,
                s.Moon.AngularDiameterArcsec, mars.Horizontal.AltDeg, mars.Horizontal.AzDeg, mars.Magnitude, venus.Horizontal.AltDeg,
                s.EffectiveNelm, rig.LimitingMagnitude, drawn, visible, png);
        }

        // GPU check: for the brightest visible stars in frame, the rendered peak at Core's projected position vs the
        // nearby background (a star the shader put elsewhere would show peak ~ bg).
        private static void Probe(StringBuilder log, Texture2D tex, Camera cam, SkySnapshot s, double limit)
        {
            var inv = CultureInfo.InvariantCulture;
            var list = new List<SkyBody>();
            foreach (var b in s.Bodies)
                if ((b.Type == BodyType.Star || b.Type == BodyType.Planet) && SkyQuery.IsVisible(s, b, limit)) list.Add(b);
            list.Sort((a, b) => a.Magnitude.CompareTo(b.Magnitude));
            int shown = 0;
            foreach (var b in list)
            {
                Vector3 vp = cam.WorldToViewportPoint(cam.transform.position + SkyMath.ToUnity(b.Horizontal) * 900f);
                if (vp.z <= 0 || vp.x < 0.02f || vp.x > 0.98f || vp.y < 0.02f || vp.y > 0.98f) continue;
                int px = Mathf.RoundToInt(vp.x * W), py = Mathf.RoundToInt(vp.y * H);
                float peak = 0f;
                for (int dy = -2; dy <= 2; dy++)
                    for (int dx = -2; dx <= 2; dx++)
                        peak = Mathf.Max(peak, Lum(tex.GetPixel(px + dx, py + dy)));
                var ring = new List<float>();
                for (int k = 0; k < 16; k++)
                {
                    float a = k * Mathf.PI / 8f;
                    ring.Add(Lum(tex.GetPixel(px + Mathf.RoundToInt(14 * Mathf.Cos(a)), py + Mathf.RoundToInt(14 * Mathf.Sin(a)))));
                }
                ring.Sort();
                log.AppendLine(string.Format(inv, "  probe {0,-15} mag {1,5:F2} at px ({2},{3}): peak {4:F3} vs bg {5:F3}",
                    b.Id, b.Magnitude, px, H - py, peak, ring[8]));
                if (++shown >= 6) break;
            }
            if (shown == 0) log.AppendLine("  probe: no visible star or planet in frame");
        }

        // ---------------- Task 16: telescope views ----------------

        private enum ScopeView { Finder, Eyepiece }

        private struct ScopeShot
        {
            public string Name; public DateTime Local; public string Target; public ScopeView View; public string Eyepiece; public bool Filter;
            public ScopeShot(string name, DateTime local, string target, ScopeView view, string eyepiece, bool filter)
            { Name = name; Local = local; Target = target; View = view; Eyepiece = eyepiece; Filter = filter; }
        }

        /// <summary>
        /// Telescope shots (Task 16): finder and eyepiece views of the Moon, Mars, Venus, Saturn and the Sun in Istanbul.
        /// Editor (via MCP): StarDiscovery.EditorTools.ShotRunner.RunTelescope(); batchmode: -executeMethod ...RunTelescopeBatch.
        /// Restores the scene that was open. Returns the log text.
        /// </summary>
        public static string RunTelescope()
        {
            string previous = EditorSceneManager.GetActiveScene().path;
            for (int i = 0; i < UnityEngine.SceneManagement.SceneManager.sceneCount; i++)
                if (UnityEngine.SceneManagement.SceneManager.GetSceneAt(i).isDirty)
                    throw new InvalidOperationException("Save or discard changes in " + UnityEngine.SceneManagement.SceneManager.GetSceneAt(i).path + " first.");
            try { return RunTelescopeShots(); }
            finally { if (!string.IsNullOrEmpty(previous)) EditorSceneManager.OpenScene(previous, OpenSceneMode.Single); }
        }

        public static void RunTelescopeBatch()
        {
            int code = 0;
            try { RunTelescopeShots(); }
            catch (Exception e) { Debug.LogException(e); code = 1; }
            if (Application.isBatchMode) EditorApplication.Exit(code);
        }

        private static string RunTelescopeShots()
        {
            var inv = CultureInfo.InvariantCulture;
            var start = new DateTime(2026, 12, 15, 21, 0, 0);
            var mars = new DateTime(2026, 12, 16, 2, 30, 0);
            var venus = new DateTime(2026, 12, 16, 6, 0, 0);
            var noon = new DateTime(2026, 12, 16, 12, 30, 0);

            Directory.CreateDirectory(OutDir);
            var log = new StringBuilder();
            log.AppendLine("Task 16 telescope shots, " + SystemInfo.graphicsDeviceType + " / " + SystemInfo.graphicsDeviceName);

            const string scenePath = "Assets/Scenes/Loc_istanbul_street.unity";
            EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
            var rootGo = new GameObject("GameRoot (shots)");
            rootGo.AddComponent<GameClock>();
            var root = rootGo.AddComponent<GameRoot>();
            string save = Path.Combine(Path.GetTempPath(), "sd_shots16_" + Guid.NewGuid().ToString("N") + ".json");
            root.SavePath = save;
            int written = 0;
            try
            {
                root.Boot();
                root.Progress.LocationId = "istanbul_street";
                var loc = root.CurrentLocation;
                var saturnTime = PickSaturnTime(root, loc, log);

                var shots = new List<ScopeShot>
                {
                    new ScopeShot("t16-moon-finder", start, "moon", ScopeView.Finder, "ep_25", false),
                    new ScopeShot("t16-moon-24x", start, "moon", ScopeView.Eyepiece, "ep_25", false),
                    new ScopeShot("t16-moon-60x", start, "moon", ScopeView.Eyepiece, "ep_10", false),
                    new ScopeShot("t16-mars-60x", mars, "planet:mars", ScopeView.Eyepiece, "ep_10", false),
                    new ScopeShot("t16-venus-60x", venus, "planet:venus", ScopeView.Eyepiece, "ep_10", false),
                    new ScopeShot("t16-saturn-60x", saturnTime, "planet:saturn", ScopeView.Eyepiece, "ep_10", false),
                    new ScopeShot("t16-saturn-100x", saturnTime, "planet:saturn", ScopeView.Eyepiece, "ep_6", false),
                    new ScopeShot("t16-sun-nofilter-24x", noon, "sun", ScopeView.Eyepiece, "ep_25", false),
                    new ScopeShot("t16-sun-filter-24x", noon, "sun", ScopeView.Eyepiece, "ep_25", true),
                };

                var rig = UnityEngine.Object.FindFirstObjectByType<SkyRig>();
                var tc = UnityEngine.Object.FindFirstObjectByType<StarDiscovery.Game.Telescope.TelescopeController>(FindObjectsInactive.Include);
                if (rig == null || tc == null) throw new InvalidOperationException("Run SceneSetup.SetupSkyScenes and SetupTelescope first.");
                rig.Init(root.Catalog, loc);
                tc.Root = root;
                tc.View.WobbleEnabled = false; // deterministic frames

                foreach (var shot in shots)
                {
                    root.Progress.JdUt = loc.LocalToJdUt(shot.Local);
                    root.RebuildSnapshot();
                    var snap = root.Snapshot;
                    var p = root.Progress;
                    p.Owned.Add("ep_6"); // the 6 mm comes with the 80 mm scope; lent here for a closer Saturn
                    if (shot.Filter) p.Owned.Add(StarDiscovery.Game.Telescope.TelescopeController.SolarFilterId);
                    p.SolarFilterOn = shot.Filter;
                    p.EyepieceId = shot.Eyepiece;
                    // In focus, tip seen (Plan 2b): the shots show the sharp view.
                    p.SeenFlipTip = true;
                    p.Focus[TelescopeOptics.FocusKey(p.TelescopeId, shot.Eyepiece)] = 0.0;

                    var live = SkyMath.SolarSystemAt(p.JdUt, loc);
                    SkyBody target = null;
                    foreach (var b in live) if (b.Id == shot.Target) target = b;
                    rig.Look.SetAim(target.Horizontal);
                    rig.Apply(snap, p.JdUt, target.Horizontal); // dome, skyline, naked-eye renderers (hidden below)
                    LightLikePlay(snap);
                    tc.SetMode(shot.View == ScopeView.Finder ? StarDiscovery.Game.Telescope.TelescopeMode.Finder : StarDiscovery.Game.Telescope.TelescopeMode.Eyepiece);
                    tc.SetAim(target.Horizontal);

                    var cam = tc.View.Camera;
                    var rt = new RenderTexture(W, H, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 1 };
                    rt.Create();
                    var prevActive = RenderTexture.active;
                    Texture2D tex;
                    try
                    {
                        cam.targetTexture = rt;
                        cam.aspect = (float)W / H;
                        tc.Refresh();
                        cam.Render();
                        RenderTexture.active = rt;
                        tex = new Texture2D(W, H, TextureFormat.RGBA32, false);
                        tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
                        tex.Apply();
                    }
                    finally
                    {
                        cam.targetTexture = null;
                        cam.ResetAspect();
                        RenderTexture.active = prevActive;
                        rt.Release();
                        UnityEngine.Object.DestroyImmediate(rt);
                    }
                    string png = Path.Combine(OutDir, shot.Name + ".png");
                    File.WriteAllBytes(png, tex.EncodeToPNG());
                    written++;

                    var o = tc.Optics;
                    log.AppendLine();
                    log.AppendLine(string.Format(inv,
                        "{0}: Istanbul {1:yyyy-MM-dd HH:mm}, {2} ({3}x, true field {4:F3} deg, aperture {5} mm), filter {6}\n" +
                        "  target {7} alt {8:F2} az {9:F2} mag {10:F2} diam {11:F1}\" illum {12:F2}; sun alt {13:F1}\n" +
                        "  limit {14:F2}; camera vfov {15:F3} deg, {16:F3} px/arcsec -> disc {17:F1} px; SunBlocked {18}; message \"{19}\"",
                        shot.Name, shot.Local, o.Mode, o.Magnification, o.FovDeg, o.ApertureMm, shot.Filter,
                        target.Id, target.Horizontal.AltDeg, target.Horizontal.AzDeg, target.Magnitude, target.AngularDiameterArcsec,
                        target.IlluminatedFraction, live[0].Horizontal.AltDeg, tc.LimitingMagnitude, cam.fieldOfView, tc.View.PxPerArcsec,
                        target.AngularDiameterArcsec * tc.View.PxPerArcsec, tc.SunBlocked, tc.Message));
                    if (shot.Target == SolarSystemRenderer.SaturnId)
                    {
                        var g = tc.View.Solar.RingGeometry;
                        log.AppendLine(string.Format(inv, "  ring B {0:F2} P {1:F2} major {2:F1}\" minor {3:F2}\" -> {4:F1} x {5:F1} px",
                            g.B_deg, g.P_deg, g.MajorAxisArcsec, g.MinorAxisArcsec, g.MajorAxisArcsec * tc.View.PxPerArcsec, g.MinorAxisArcsec * tc.View.PxPerArcsec));
                    }
                    MeasureDisc(log, tex);
                    log.AppendLine("  -> " + png);
                    UnityEngine.Object.DestroyImmediate(tex);
                }
                tc.SetMode(StarDiscovery.Game.Telescope.TelescopeMode.NakedEye);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
                if (File.Exists(save)) File.Delete(save);
            }
            string logPath = Path.Combine(OutDir, "t16-shots.txt");
            File.WriteAllText(logPath, log.ToString().Replace("\r\n", "\n"));
            Debug.Log("[ShotRunner] wrote " + written + " telescope shots to " + OutDir + "\n" + log);
            return log.ToString();
        }

        // Saturn on 2026-12-15 local 17:00-23:30 (half-hour steps): the darkest-sky time (Sun below -12) where Saturn stands
        // highest above the skyline.
        private static DateTime PickSaturnTime(GameRoot root, Location loc, StringBuilder log)
        {
            DateTime best = new DateTime(2026, 12, 15, 21, 0, 0);
            double bestClear = double.MinValue;
            for (var t = new DateTime(2026, 12, 15, 17, 0, 0); t <= new DateTime(2026, 12, 15, 23, 30, 0); t = t.AddMinutes(30))
            {
                var bodies = SkyModel.SolarSystem(loc.LocalToJdUt(t), loc);
                var sat = bodies[6];
                double clear = sat.Horizontal.AltDeg - loc.MaskAltAt(sat.Horizontal.AzDeg);
                if (bodies[0].Horizontal.AltDeg < -12.0 && clear > bestClear) { bestClear = clear; best = t; }
            }
            log.AppendLine(string.Format(CultureInfo.InvariantCulture, "Saturn time picked: {0:yyyy-MM-dd HH:mm} local ({1:F1} deg above the skyline)", best, bestClear));
            return best;
        }

        // Size of the lit region around the frame centre: extent of pixels brighter than half the centre-area peak, and
        // the frame's max / centre / corner luminance.
        private static void MeasureDisc(StringBuilder log, Texture2D tex)
        {
            var inv = CultureInfo.InvariantCulture;
            float max = 0f, peak = 0f;
            var px = tex.GetPixels32();
            for (int i = 0; i < px.Length; i++) max = Mathf.Max(max, Lum(px[i]));
            int cx = W / 2, cy = H / 2;
            for (int y = cy - 40; y <= cy + 40; y++)
                for (int x = cx - 40; x <= cx + 40; x++) peak = Mathf.Max(peak, Lum(px[y * W + x]));
            float thr = Mathf.Max(0.02f, peak * 0.5f);
            int minX = W, maxX = -1, minY = H, maxY = -1;
            int r = H / 2;
            for (int y = Mathf.Max(0, cy - r); y < Mathf.Min(H, cy + r); y++)
                for (int x = Mathf.Max(0, cx - r); x < Mathf.Min(W, cx + r); x++)
                    if (Lum(px[y * W + x]) >= thr) { minX = Mathf.Min(minX, x); maxX = Mathf.Max(maxX, x); minY = Mathf.Min(minY, y); maxY = Mathf.Max(maxY, y); }
            string extent = maxX >= 0 ? string.Format(inv, "{0} x {1} px", maxX - minX + 1, maxY - minY + 1) : "none";
            log.AppendLine(string.Format(inv, "  frame max {0:F3}, centre-area peak {1:F3}, corner {2:F3}; lit extent (>= {3:F3}) {4}",
                max, peak, Lum(px[5 * W + 5]), thr, extent));
        }

        private static float Lum(Color32 c) => (0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b) / 255f;

        private static float Lum(Color c) => 0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b;

        private static SkyBody Find(SkySnapshot s, string id)
        {
            foreach (var b in s.Bodies) if (b.Id == id) return b;
            throw new ArgumentException(id);
        }
    }
}
