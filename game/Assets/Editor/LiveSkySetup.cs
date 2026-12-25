using System.Collections.Generic;
using StarDiscovery.Core;
using StarDiscovery.Game;
using StarDiscovery.Game.Locations;
using StarDiscovery.Game.Sky;
using StarDiscovery.Game.Telescope;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace StarDiscovery.EditorTools
{
    /// <summary>
    /// Plan 3 Task 6: the Live sky home view scene, Loc_live_home. One scene of its own, made from the street scene
    /// (Loc_istanbul_street, which has the whole Galata set-up: sky, panorama sphere, roofline ring, telescope rig, UI)
    /// with the panorama swapped for the rooftop terrace (art/blender/scripts/home_view.py):
    /// - PanoramaRig gets home_night/home_night_alpha/home_dusk/home_day; the telescope's panorama (depth map, tower
    ///   insets) is removed, so in the eyepiece the roofline ring hides the ground (the home horizon is low and plain);
    /// - the street's 3D foreground (bench, lamp, cobbles, feather) is removed; its StreetLighting stays on the empty
    ///   root to drive the Sun light and ambient, with the terrace's night glow (NightGround) and the kiosk wall lamp;
    /// - RooflineMesh and TelescopeRig read location "live_home" (in Play: GameRoot's Live sky location).
    /// Also sets the import settings of the home panoramas (as Galata's, 4K) and of the Blue Marble map, and adds the
    /// scene to the build. Safe to re-run: the scene is copied fresh from the street each time.
    /// </summary>
    public static class LiveSkySetup
    {
        public const string StreetPath = StreetSetup.ScenePath;
        public const string ScenePath = "Assets/Scenes/" + LiveSkyController.SceneName + ".unity";
        public const string PanoDir = StreetSetup.PanoDir;
        public const string MapPath = "Assets/Art/Maps/bluemarble_4096.jpg";
        public const string KioskLampName = "Kiosk_Lamp_Light";
        /// <summary>home_view.py HV_Lamp: Blender (5.19, 3.62, 1.87) from the terrace floor under the eye.</summary>
        public static readonly Vector3 KioskLampBlender = new Vector3(5.19f, 3.62f, 1.87f);
        public const float KioskLampIntensity = 1.2f;
        /// <summary>The terrace floor at night in home_night.exr (~(0.023, 0.015, 0.0086) near the scope) over its albedo (~0.3).</summary>
        public static readonly Color NightGround = new Color(0.077f, 0.05f, 0.029f);

        [MenuItem("Star Discovery/Live Sky: Home Scene")]
        public static void BuildHomeScene()
        {
            if (EditorApplication.isPlaying) throw new System.InvalidOperationException("Stop Play mode first.");
            for (int i = 0; i < UnityEngine.SceneManagement.SceneManager.sceneCount; i++)
                if (UnityEngine.SceneManagement.SceneManager.GetSceneAt(i).isDirty)
                    throw new System.InvalidOperationException("Save or discard changes first.");
            string previous = EditorSceneManager.GetActiveScene().path;
            ImportSettings();

            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) != null) AssetDatabase.DeleteAsset(ScenePath);
            if (!AssetDatabase.CopyAsset(StreetPath, ScenePath)) throw new System.InvalidOperationException("Copy failed: " + StreetPath);
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

            // panorama: the terrace
            var pano = Require(Object.FindFirstObjectByType<PanoramaRig>(FindObjectsInactive.Include), "PanoramaRig");
            pano.Night = Tex("home_night.exr");
            pano.NightAlpha = Tex("home_night_alpha.png");
            pano.Dusk = Tex("home_dusk.png");
            pano.Day = Tex("home_day.png");
            var scope = pano.transform.Find(StreetSetup.ScopeName);
            if (scope != null) Object.DestroyImmediate(scope.gameObject);
            pano.ScopeRenderer = null;
            pano.Depth = null;
            pano.TowerNight = pano.TowerNightAlpha = pano.TowerDusk = pano.TowerDay = null;
            pano.FeatherRenderer = null;
            pano.Exposure = Vector3.one;
            EditorUtility.SetDirty(pano);

            // foreground: no street props; the lighting driver stays
            var fg = GameObject.Find(StreetSetup.ForegroundName);
            var sl = Require(fg != null ? fg.GetComponent<StreetLighting>() : null, "Foreground/StreetLighting");
            for (int i = fg.transform.childCount - 1; i >= 0; i--) Object.DestroyImmediate(fg.transform.GetChild(i).gameObject);
            var rig = Require(Object.FindFirstObjectByType<LocationRig>(), "LocationRig");
            var lampGo = new GameObject(KioskLampName);
            lampGo.transform.SetParent(fg.transform, false);
            lampGo.transform.position = Require(rig.StandingPoint, "StandingPoint").position
                + StreetSetup.BlenderToUnity(KioskLampBlender.x, KioskLampBlender.y, KioskLampBlender.z);
            lampGo.layer = fg.layer;
            var lamp = lampGo.AddComponent<Light>();
            lamp.type = LightType.Point;
            lamp.color = new Color(1f, 0.62f, 0.34f).gamma;
            lamp.intensity = KioskLampIntensity;
            lamp.range = 25f;
            lamp.shadows = LightShadows.Soft;
            lamp.shadowNearPlane = 0.2f;
            lamp.renderMode = LightRenderMode.ForcePixel;
            lamp.lightmapBakeType = LightmapBakeType.Realtime;
            sl.Lamp = lamp;
            sl.LampFullIntensity = KioskLampIntensity;
            sl.LampHead = null;
            sl.Baked = new Renderer[0];
            sl.NightGround = NightGround;
            sl.Panorama = pano;
            EditorUtility.SetDirty(sl);

            // the roofline ring and the telescope stand follow the Live sky location
            var roof = Require(Object.FindFirstObjectByType<RooflineMesh>(FindObjectsInactive.Include), "RooflineMesh");
            roof.LocationId = LiveSky.LocationId;
            EditorUtility.SetDirty(roof);
            var trig = Require(Object.FindFirstObjectByType<TelescopeRig>(FindObjectsInactive.Include), "TelescopeRig");
            trig.LocationId = LiveSky.LocationId;
            EditorUtility.SetDirty(trig);

            // the sky's silhouette list: drop the removed renderers
            var sky = Require(Object.FindFirstObjectByType<SkyRig>(), "SkyRig");
            if (sky.Background != null)
            {
                var so = new SerializedObject(sky.Background);
                var arr = so.FindProperty("silhouettes");
                if (arr != null)
                {
                    for (int i = arr.arraySize - 1; i >= 0; i--)
                        if (arr.GetArrayElementAtIndex(i).objectReferenceValue == null) arr.DeleteArrayElementAtIndex(i);
                    so.ApplyModifiedPropertiesWithoutUndo();
                }
            }

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, ScenePath);
            AddToBuild();
            AssetDatabase.SaveAssets();
            if (!string.IsNullOrEmpty(previous) && previous != ScenePath) EditorSceneManager.OpenScene(previous, OpenSceneMode.Single);
        }

        /// <summary>Home panoramas as the Galata ones (same importer settings, 4096 max); the map as a UI image.</summary>
        public static void ImportSettings()
        {
            foreach (var (src, dst) in new[] { ("galata_night.exr", "home_night.exr"), ("galata_night_alpha.png", "home_night_alpha.png"),
                                               ("galata_dusk.png", "home_dusk.png"), ("galata_day.png", "home_day.png") })
            {
                var a = Require(AssetImporter.GetAtPath(PanoDir + "/" + src) as TextureImporter, src);
                var b = Require(AssetImporter.GetAtPath(PanoDir + "/" + dst) as TextureImporter, dst + " (render art/blender/scripts/home_view.py)");
                var s = new TextureImporterSettings();
                a.ReadTextureSettings(s);
                b.SetTextureSettings(s);
                b.maxTextureSize = 4096;
                b.textureCompression = a.textureCompression;
                b.crunchedCompression = false;
                foreach (var platform in new[] { "Standalone" })
                {
                    var ps = a.GetPlatformTextureSettings(platform);
                    ps.name = platform;
                    ps.maxTextureSize = 4096;
                    b.SetPlatformTextureSettings(ps);
                }
                b.SaveAndReimport();
            }
            var m = Require(AssetImporter.GetAtPath(MapPath) as TextureImporter, MapPath + " (run tools/bluemarble_map.py)");
            m.textureType = TextureImporterType.Default;
            m.sRGBTexture = true;
            m.mipmapEnabled = false;
            m.wrapModeU = TextureWrapMode.Clamp;
            m.wrapModeV = TextureWrapMode.Clamp;
            m.filterMode = FilterMode.Bilinear;
            m.maxTextureSize = 4096;
            m.npotScale = TextureImporterNPOTScale.None;
            m.textureCompression = TextureImporterCompression.CompressedHQ;
            m.SaveAndReimport();
        }

        public static void AddToBuild()
        {
            var list = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
            if (list.Exists(s => s.path == ScenePath)) return;
            list.Add(new EditorBuildSettingsScene(ScenePath, true));
            EditorBuildSettings.scenes = list.ToArray();
        }

        private static Texture Tex(string file)
        {
            var t = AssetDatabase.LoadAssetAtPath<Texture>(PanoDir + "/" + file);
            if (t == null) throw new System.IO.FileNotFoundException(PanoDir + "/" + file);
            return t;
        }

        private static T Require<T>(T o, string what) where T : class
        {
            if (o == null || (o is Object uo && uo == null)) throw new System.InvalidOperationException("Missing " + what);
            return o;
        }
    }
}
