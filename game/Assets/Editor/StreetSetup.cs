using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using StarDiscovery.Game.Locations;
using StarDiscovery.Game.Sky;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace StarDiscovery.EditorTools
{
    /// <summary>
    /// Plan 2a Task 8, Loc_istanbul_street: view layers, the telescope's roofline ring, the real 3D foreground.
    /// Additive and safe to re-run: only the "Roofline" and "Foreground" roots are rebuilt; Panorama, cameras, the
    /// directional light and the sky's silhouette list are adjusted in place.
    /// </summary>
    public static class StreetSetup
    {
        public const string ScenePath = "Assets/Scenes/Loc_istanbul_street.unity";
        public const string RooflineName = "Roofline";
        public const string RooflineMatPath = SceneSetup.MaterialDir + "/Mat_Roofline.mat";

        [MenuItem("Star Discovery/Street: Layers And Roofline")]
        public static void SetupRoofline()
        {
            if (EditorApplication.isPlaying) throw new System.InvalidOperationException("Stop Play mode first.");
            var scene = EditorSceneManager.GetActiveScene();
            if (scene.path != ScenePath) scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            int pano = LayerMask.NameToLayer(ViewLayers.Panorama), roof = LayerMask.NameToLayer(ViewLayers.RooflineOnly);
            if (pano < 0 || roof < 0 || LayerMask.NameToLayer(ViewLayers.Foreground) < 0)
                throw new System.InvalidOperationException("Add the user layers Panorama, RooflineOnly and Foreground first.");

            var panoRig = Object.FindFirstObjectByType<PanoramaRig>(FindObjectsInactive.Include);
            if (panoRig == null) throw new System.InvalidOperationException("No PanoramaRig in " + ScenePath);
            panoRig.gameObject.layer = pano; // the rig only: its PanoramaScope child keeps its own layer

            foreach (var root in scene.GetRootGameObjects())
                if (root.name == RooflineName) Object.DestroyImmediate(root);
            var rig = Require(Object.FindFirstObjectByType<LocationRig>(), "LocationRig");
            var go = new GameObject(RooflineName);
            go.transform.position = rig.EyePosition;
            go.layer = roof;
            var mesh = go.AddComponent<RooflineMesh>();
            mesh.LocationId = "istanbul_street";
            var r = go.GetComponent<MeshRenderer>();
            r.sharedMaterial = RooflineMaterial();
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            r.lightProbeUsage = LightProbeUsage.Off;
            r.reflectionProbeUsage = ReflectionProbeUsage.Off;

            // Silhouette colour from the sky (with the Ground, which stays inactive).
            var sky = Require(Object.FindFirstObjectByType<SkyRig>(), "SkyRig (run Set Up Naked-Eye Sky first)");
            var bg = Require(sky.Background, "SkyRig.Background");
            Require(sky.Look, "SkyRig.Look (naked-eye camera)");
            var so = new SerializedObject(bg);
            var arr = so.FindProperty("silhouettes");
            var list = new List<Renderer>();
            for (int i = 0; i < arr.arraySize; i++)
            {
                var e = arr.GetArrayElementAtIndex(i).objectReferenceValue as Renderer;
                if (e != null && e.GetComponent<RooflineMesh>() == null) list.Add(e);
            }
            list.Add(r);
            bg.SetSilhouettes(list.ToArray());
            EditorUtility.SetDirty(bg);

            // Cameras: naked eye sees the panorama, the telescope sees the roofline.
            sky.Look.Camera.cullingMask = ViewLayers.NakedMask;
            EditorUtility.SetDirty(sky.Look.Camera);
            var view = Require(Object.FindFirstObjectByType<StarDiscovery.Game.Telescope.TelescopeView>(FindObjectsInactive.Include),
                "TelescopeView (run Set Up Telescope first)");
            foreach (var c in view.GetComponentsInChildren<Camera>(true))
            {
                c.cullingMask = ViewLayers.ScopeMask(true); // the street has a panorama
                EditorUtility.SetDirty(c);
            }

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, ScenePath);
            AssetDatabase.SaveAssets();
        }

        public const string ScopeName = "PanoramaScope";
        public const string ScopeMatPath = SceneSetup.MaterialDir + "/Mat_PanoramaScope.mat";
        public const string PanoDir = "Assets/Art/Panoramas";

        /// <summary>
        /// Plan 2a Task 10: the telescope's panorama. A child "PanoramaScope" of the PanoramaRig (layer PanoramaScope,
        /// StarDiscovery/PanoramaScope) with the depth map and the tower insets; telescope cameras render it and cull
        /// the roofline ring, the naked-eye camera culls it. Re-runnable.
        /// </summary>
        [MenuItem("Star Discovery/Street: Telescope Panorama")]
        public static void SetupScopePanorama()
        {
            if (EditorApplication.isPlaying) throw new System.InvalidOperationException("Stop Play mode first.");
            var scene = EditorSceneManager.GetActiveScene();
            if (scene.path != ScenePath) scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            int layer = LayerMask.NameToLayer(ViewLayers.PanoramaScope);
            if (layer < 0) throw new System.InvalidOperationException("Add the user layer PanoramaScope first.");
            var panoRig = Require(Object.FindFirstObjectByType<PanoramaRig>(FindObjectsInactive.Include), "PanoramaRig");

            var old = panoRig.transform.Find(ScopeName);
            if (old != null) Object.DestroyImmediate(old.gameObject);
            var go = new GameObject(ScopeName);
            go.transform.SetParent(panoRig.transform, false);
            go.layer = layer;
            go.AddComponent<MeshFilter>();
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = ScopeMaterial();
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            r.lightProbeUsage = LightProbeUsage.Off;
            r.reflectionProbeUsage = ReflectionProbeUsage.Off;

            panoRig.ScopeRenderer = r;
            panoRig.Depth = Tex("galata_depth.exr");
            panoRig.TowerNight = Tex("galata_tower_night.exr");
            panoRig.TowerNightAlpha = Tex("galata_tower_night_alpha.png");
            panoRig.TowerDusk = Tex("galata_tower_dusk.png");
            panoRig.TowerDay = Tex("galata_tower_day.png");
            EditorUtility.SetDirty(panoRig);
            panoRig.enabled = false; panoRig.enabled = true; // OnEnable hands the sphere mesh to the new renderer

            var sky = Require(Object.FindFirstObjectByType<SkyRig>(), "SkyRig");
            Require(sky.Look, "SkyRig.Look (naked-eye camera)").Camera.cullingMask = ViewLayers.NakedMask;
            EditorUtility.SetDirty(sky.Look.Camera);
            var view = Require(Object.FindFirstObjectByType<StarDiscovery.Game.Telescope.TelescopeView>(FindObjectsInactive.Include), "TelescopeView");
            foreach (var c in view.GetComponentsInChildren<Camera>(true))
            {
                c.cullingMask = ViewLayers.ScopeMask(true);
                EditorUtility.SetDirty(c);
            }

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, ScenePath);
            AssetDatabase.SaveAssets();
        }

        private static Texture Tex(string file)
        {
            var t = AssetDatabase.LoadAssetAtPath<Texture>(PanoDir + "/" + file);
            if (t == null) throw new System.IO.FileNotFoundException(PanoDir + "/" + file + " (run art/blender/scripts/render_scope.py)");
            return t;
        }

        private static Material ScopeMaterial()
        {
            var shader = Shader.Find("StarDiscovery/PanoramaScope");
            if (shader == null) throw new System.InvalidOperationException("Shader StarDiscovery/PanoramaScope not found");
            var m = AssetDatabase.LoadAssetAtPath<Material>(ScopeMatPath);
            if (m == null) { m = new Material(shader) { name = "Mat_PanoramaScope" }; AssetDatabase.CreateAsset(m, ScopeMatPath); }
            else m.shader = shader;
            EditorUtility.SetDirty(m);
            return m;
        }

        public const string ForegroundName = "Foreground";
        public const string FgDir = "Assets/Art/Galata/Foreground";
        public const string FgGlb = FgDir + "/galata_foreground.glb";
        public const string FgJson = FgDir + "/galata_foreground.json";
        public const string CookiePath = FgDir + "/LampNear_IES.cubemap";
        public const string LampName = "Lamp_Near_Light";
        public const string LampHeadName = "FG_LampNear";
        public const string GlassMaterialName = "M_FG_LampGlass";
        /// <summary>Light range (m): far enough that URP's range fade (1 - (d/range)^4)^2 is under 1% on the disc.</summary>
        public const float LampRange = 60f;
        /// <summary>
        /// Night seam match (Play, 11 azimuths, disc r 3.5-4.0 m vs panorama r 4.1-4.5 m, target 0.93 = Cycles' own
        /// ratio for those bands): the fitted direct intensity alone gave 0.85.
        /// </summary>
        public const float LampSeamGain = 1.3f;

        /// <summary>Blender (x, y, z), metres, eye at (0, 0, 1.70) -> Unity (x, z, y) relative to the standing point.</summary>
        public static Vector3 BlenderToUnity(double x, double y, double z) => new Vector3((float)x, (float)z, (float)y);

        [MenuItem("Star Discovery/Street: Foreground (3D bench, lamp, cobbles)")]
        public static void SetupForeground()
        {
            if (EditorApplication.isPlaying) throw new System.InvalidOperationException("Stop Play mode first.");
            var scene = EditorSceneManager.GetActiveScene();
            if (scene.path != ScenePath) scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            int fgLayer = LayerMask.NameToLayer(ViewLayers.Foreground);
            if (fgLayer < 0) throw new System.InvalidOperationException("Add the user layer Foreground first.");
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(FgGlb);
            if (model == null) throw new System.IO.FileNotFoundException(FgGlb + " (run art/blender/scripts/export_foreground.py)");
            var meta = JObject.Parse(System.IO.File.ReadAllText(FgJson));

            foreach (var root in scene.GetRootGameObjects())
                if (root.name == ForegroundName) Object.DestroyImmediate(root);
            var rig = Require(Object.FindFirstObjectByType<LocationRig>(), "LocationRig");
            var panorama = Require(Object.FindFirstObjectByType<PanoramaRig>(FindObjectsInactive.Include), "PanoramaRig");
            if (meta["lamp"]?["fit"]?["I0"] == null || meta["objects"] == null) throw new System.IO.InvalidDataException(FgJson + " lacks lamp.fit or objects");
            var fg = new GameObject(ForegroundName);
            fg.transform.position = Require(rig.StandingPoint, "LocationRig.StandingPoint").position;
            var inst = (GameObject)PrefabUtility.InstantiatePrefab(model, fg.transform);
            inst.transform.localPosition = Vector3.zero;
            inst.transform.localRotation = Quaternion.identity;
            // Plain scene objects (meshes stay in the GLB): our material, shadow and layer changes are then saved as is.
            PrefabUtility.UnpackPrefabInstance(inst, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);

            // Objects whose emission already holds Lamp_Near's glossy sheen (seen from the eye): no URP specular
            // highlights on them, so the real lamp adds its diffuse light only.
            var glossBaked = new HashSet<string>();
            foreach (var p in (JObject)meta["objects"])
                if (p.Value["lamp_gloss_baked"] != null && (bool)p.Value["lamp_gloss_baked"]) glossBaked.Add("M_" + (string)p.Value["export"]);
            var renderers = inst.GetComponentsInChildren<MeshRenderer>(true);
            foreach (var r in renderers) r.sharedMaterials = Extracted(r.sharedMaterials, glossBaked);
            MeshRenderer head = null;
            int glass = -1;
            foreach (var r in renderers)
            {
                r.lightProbeUsage = LightProbeUsage.Off;
                r.reflectionProbeUsage = ReflectionProbeUsage.BlendProbes;
                r.receiveShadows = true;
                // The lantern holds the light: it must not shadow it. The flat disc casts nothing worth a shadow.
                bool lantern = r.name == LampHeadName;
                r.shadowCastingMode = lantern || r.name == "FG_Cobbles" ? ShadowCastingMode.Off : ShadowCastingMode.On;
                if (lantern)
                {
                    head = r;
                    var mats = r.sharedMaterials;
                    for (int k = 0; k < mats.Length; k++) if (mats[k] != null && mats[k].name == GlassMaterialName) glass = k;
                }
            }
            if (head == null || glass < 0) throw new System.InvalidOperationException("No " + LampHeadName + " with " + GlassMaterialName + " in " + FgGlb);

            // Lamp_Near: a real point light where Blender has it, IES cookie, intensity fitted to the Cycles bake.
            var lamp = meta["lamp"];
            var bl = (JArray)lamp["blender_location"];
            var lampGo = new GameObject(LampName);
            lampGo.transform.SetParent(fg.transform, false);
            lampGo.transform.localPosition = BlenderToUnity((double)bl[0], (double)bl[1], (double)bl[2]);
            var light = lampGo.AddComponent<Light>();
            light.type = LightType.Point;
            var col = (JArray)lamp["color_linear"];
            var c = new Color((float)col[0], (float)col[1], (float)col[2]);
            float mean = (c.r + c.g + c.b) / 3f;
            light.color = c.gamma; // URP: linear intensity, the colour is converted to linear
            // The fit is the grey (RGB mean) direct light. LampSeamGain covers what a URP point light leaves out
            // (Lamp_Near's bounce light, BRDF differences): matched in Play at the disc edge, night.
            light.intensity = (float)(double)lamp["fit"]["I0"] / mean * LampSeamGain;
            light.range = LampRange;
            light.cookie = LampCookie((JArray)lamp["fit"]["ies_angles"], (JArray)lamp["fit"]["ies_cd"]);
            light.shadows = LightShadows.Soft;
            light.shadowNearPlane = 0.3f;
            light.shadowStrength = 1f;
            light.renderMode = LightRenderMode.ForcePixel;
            light.lightmapBakeType = LightmapBakeType.Realtime;

            // The scene's directional light becomes the game Sun (StreetLighting drives it in Play).
            var sunGo = GameObject.Find("Directional Light");
            var sun = Require(sunGo != null ? sunGo.GetComponent<Light>() : null, "'Directional Light' (the game Sun)");
            {
                sun.shadows = LightShadows.Soft;
                sun.intensity = 0f;
                EditorUtility.SetDirty(sun);
            }

            var sl = fg.AddComponent<StreetLighting>();
            sl.Sun = sun;
            sl.Lamp = light;
            sl.LampFullIntensity = light.intensity;
            sl.LampHead = head;
            sl.GlassMaterialIndex = glass;
            sl.Baked = renderers;
            sl.Panorama = panorama;
            AddFeather(fg, panorama);
            SetLayer(fg, fgLayer);

            // Night defaults saved with the scene (Play drives them per frame).
            RenderSettings.ambientMode = AmbientMode.Custom;
            RenderSettings.ambientLight = Color.black;
            var black = new SphericalHarmonicsL2();
            black.Clear();
            RenderSettings.ambientProbe = black;
            RenderSettings.reflectionIntensity = 0f;
            RenderSettings.sun = sun;

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, ScenePath);
            AssetDatabase.SaveAssets();
        }

        public const string FeatherName = "PanoramaFeather";
        public const string FeatherMatPath = SceneSetup.MaterialDir + "/Mat_PanoramaFeather.mat";
        /// <summary>Feather alpha 0 at this radius (m from the disc centre) ...</summary>
        public const float FeatherInner = 3.2f;
        /// <summary>... and 1 here (the disc ends at 4.0).</summary>
        public const float FeatherOuter = 3.95f;

        /// <summary>
        /// CPB fix: the ring that fades the cobble disc's edge into the panorama (PanoramaFeather, its material, and
        /// PanoramaRig.FeatherRenderer), and StreetLighting.LampFullIntensity from the saved lamp. Re-runnable on its
        /// own: only the Foreground root's PanoramaFeather child is rebuilt (Street: Foreground adds it too).
        /// </summary>
        [MenuItem("Star Discovery/Street: Foreground Edge Feather")]
        public static void SetupFeather()
        {
            if (EditorApplication.isPlaying) throw new System.InvalidOperationException("Stop Play mode first.");
            var scene = EditorSceneManager.GetActiveScene();
            if (scene.path != ScenePath) scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            GameObject fg = null;
            foreach (var root in scene.GetRootGameObjects()) if (root.name == ForegroundName) fg = root;
            Require(fg, "Foreground root (run Street: Foreground first)");
            var panorama = Require(Object.FindFirstObjectByType<PanoramaRig>(FindObjectsInactive.Include), "PanoramaRig");
            AddFeather(fg, panorama);
            // The lamp now fades with the panorama's day-to-dusk blend: keep its fitted (saved) intensity as the full one.
            var sl = Require(fg.GetComponent<StreetLighting>(), "StreetLighting on the Foreground root");
            if (sl.LampFullIntensity <= 0f) sl.LampFullIntensity = Require(sl.Lamp, "StreetLighting.Lamp").intensity;
            EditorUtility.SetDirty(sl);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, ScenePath);
            AssetDatabase.SaveAssets();
        }

        private static void AddFeather(GameObject fg, PanoramaRig panorama)
        {
            var old = fg.transform.Find(FeatherName);
            if (old != null) Object.DestroyImmediate(old.gameObject);
            var shader = Shader.Find("StarDiscovery/PanoramaFeather");
            if (shader == null) throw new System.InvalidOperationException("Shader StarDiscovery/PanoramaFeather not found");
            var mat = AssetDatabase.LoadAssetAtPath<Material>(FeatherMatPath);
            if (mat == null) { mat = new Material(shader) { name = "Mat_PanoramaFeather" }; AssetDatabase.CreateAsset(mat, FeatherMatPath); }
            else mat.shader = shader;
            mat.SetFloat("_FeatherInner", FeatherInner);
            mat.SetFloat("_FeatherOuter", FeatherOuter);
            EditorUtility.SetDirty(mat);

            var go = new GameObject(FeatherName);
            go.transform.SetParent(fg.transform, false);
            go.layer = LayerMask.NameToLayer(ViewLayers.Foreground); // naked eye only
            go.AddComponent<PanoramaFeather>();
            var r = go.GetComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            r.lightProbeUsage = LightProbeUsage.Off;
            r.reflectionProbeUsage = ReflectionProbeUsage.Off;
            panorama.FeatherRenderer = r;
            panorama.MarkDirty();
            EditorUtility.SetDirty(panorama);
        }

        public const string FgMatDir = FgDir + "/Materials";

        /// <summary>
        /// The GLB's materials as .mat assets (same textures, the importer's sub-assets), with _EMISSION switched on
        /// where the emission is not black (URP re-derives the keyword from the GI flags whenever it validates a
        /// material, so the flag says BakedEmissive; nothing is baked). Editable assets, and a build keeps the
        /// variant. Re-running overwrites them in place (GUIDs kept).
        /// </summary>
        private static Material[] Extracted(Material[] src, HashSet<string> noSpecular)
        {
            if (!AssetDatabase.IsValidFolder(FgMatDir)) AssetDatabase.CreateFolder(FgDir, "Materials");
            var r = new Material[src.Length];
            for (int i = 0; i < src.Length; i++)
            {
                if (src[i] == null) continue;
                string path = FgMatDir + "/" + src[i].name + ".mat";
                var m = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (m == null) { m = new Material(src[i]); AssetDatabase.CreateAsset(m, path); }
                else m.CopyPropertiesFromMaterial(src[i]);
                m.shaderKeywords = src[i].shaderKeywords;
                bool emissive = m.GetColor("_EmissionColor").maxColorComponent > 0f;
                if (emissive) m.EnableKeyword("_EMISSION"); else m.DisableKeyword("_EMISSION");
                // URP keeps _EMISSION only when the GI flags say emissive (BaseShaderGUI.SetMaterialKeywords); nothing is baked here.
                m.globalIlluminationFlags = emissive ? MaterialGlobalIlluminationFlags.BakedEmissive : MaterialGlobalIlluminationFlags.EmissiveIsBlack;
                bool spec = !noSpecular.Contains(m.name);
                m.SetFloat("_SpecularHighlights", spec ? 1f : 0f);
                if (spec) m.DisableKeyword("_SPECULARHIGHLIGHTS_OFF"); else m.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
                EditorUtility.SetDirty(m);
                r[i] = m;
            }
            return r;
        }

        /// <summary>
        /// Point-light cookie from the lamp's type-C IES table (candela by angle from straight down, max 1), the
        /// profile Cycles used (lighting.py). Rotationally symmetric; the light keeps identity rotation (down = -y).
        /// Face texels are filled with y = 0 as the face's top row (Unity cubemap layout).
        /// </summary>
        public static Cubemap LampCookie(JArray angles, JArray cd)
        {
            const int n = 64;
            var cube = new Cubemap(n, TextureFormat.RGBA32, false) { name = "LampNear_IES", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var faces = new[] { CubemapFace.PositiveX, CubemapFace.NegativeX, CubemapFace.PositiveY, CubemapFace.NegativeY, CubemapFace.PositiveZ, CubemapFace.NegativeZ };
            foreach (var f in faces)
                for (int y = 0; y < n; y++)
                    for (int x = 0; x < n; x++)
                    {
                        // y = 0 is the face's top row. Checked in Play: the cookie leaves the disc as bright as no
                        // cookie (IES ~0.9-1 at 58-74 deg); flipped, the ground got IES(180 - theta), ~10x too dark.
                        float u = 2f * (x + 0.5f) / n - 1f, v = 2f * (y + 0.5f) / n - 1f;
                        Vector3 d = CubeDir(f, u, v).normalized;
                        float theta = Mathf.Acos(Mathf.Clamp(-d.y, -1f, 1f)) * Mathf.Rad2Deg;
                        float g = Ies(theta, angles, cd);
                        cube.SetPixel(f, x, y, new Color(g, g, g, 1f));
                    }
            cube.Apply(false);
            if (AssetDatabase.LoadAssetAtPath<Cubemap>(CookiePath) != null) AssetDatabase.DeleteAsset(CookiePath);
            AssetDatabase.CreateAsset(cube, CookiePath);
            return cube;
        }

        /// <summary>Direction of face texel (u right, v down, both -1..1), DirectX/Unity cubemap convention.</summary>
        public static Vector3 CubeDir(CubemapFace f, float u, float v)
        {
            switch (f)
            {
                case CubemapFace.PositiveX: return new Vector3(1f, -v, -u);
                case CubemapFace.NegativeX: return new Vector3(-1f, -v, u);
                case CubemapFace.PositiveY: return new Vector3(u, 1f, v);
                case CubemapFace.NegativeY: return new Vector3(u, -1f, -v);
                case CubemapFace.PositiveZ: return new Vector3(u, -v, 1f);
                default: return new Vector3(-u, -v, -1f);
            }
        }

        /// <summary>IES table lookup (linear between entries), theta from straight down, degrees.</summary>
        public static float Ies(float theta, JArray angles, JArray cd)
        {
            int last = angles.Count - 1;
            if (theta <= (float)angles[0]) return (float)cd[0];
            for (int i = 1; i <= last; i++)
            {
                float a1 = (float)angles[i];
                if (theta <= a1)
                {
                    float a0 = (float)angles[i - 1];
                    return Mathf.Lerp((float)cd[i - 1], (float)cd[i], (theta - a0) / (a1 - a0));
                }
            }
            return (float)cd[last];
        }

        /// <summary>Throws a clear message instead of a NullReferenceException further down.</summary>
        private static T Require<T>(T o, string what) where T : Object
        {
            if (o == null) throw new System.InvalidOperationException("Street setup: " + what + " not found in " + ScenePath);
            return o;
        }

        public static void SetLayer(GameObject go, int layer)
        {
            foreach (var t in go.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = layer;
        }

        private static Material RooflineMaterial()
        {
            var shader = Shader.Find("StarDiscovery/Roofline");
            if (shader == null) throw new System.InvalidOperationException("Shader StarDiscovery/Roofline not found");
            var m = AssetDatabase.LoadAssetAtPath<Material>(RooflineMatPath);
            if (m == null) { m = new Material(shader) { name = "Mat_Roofline" }; AssetDatabase.CreateAsset(m, RooflineMatPath); }
            else m.shader = shader;
            EditorUtility.SetDirty(m);
            return m;
        }
    }
}
