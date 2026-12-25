using System.Collections.Generic;
using StarDiscovery.Game;
using StarDiscovery.Game.Sky;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace StarDiscovery.EditorTools
{
    public static class SceneSetup
    {
        private static readonly string[] LocationIds = { "istanbul_street", "alqueva" };

        /// <summary>
        /// Locations drawn by a panorama (Plan 2a): their Ground plane stays inactive (it writes depth and would hide
        /// the panorama's street below the horizon) and they get no Skyline placeholder ring.
        /// </summary>
        public static readonly string[] PanoramaLocationIds = { "istanbul_street" };

        [MenuItem("Star Discovery/Create Boot And Location Scenes")]
        public static void CreateScenes()
        {
            // This menu starts every scene from scratch: it once wiped the sky setup of the location scenes.
            foreach (var p in new[] { "Assets/Scenes/Boot.unity", "Assets/Scenes/Loc_istanbul_street.unity", "Assets/Scenes/Loc_alqueva.unity" })
            {
                if (!System.IO.File.Exists(p)) continue;
                if (!EditorUtility.DisplayDialog("Overwrite existing scenes?",
                        p + " already exists. Continuing deletes everything in Boot and the location scenes (sky, telescope, graybox).",
                        "Overwrite", "Cancel"))
                    return;
                break;
            }
            var paths = new List<string>();

            var boot = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var go = new GameObject("GameRoot");
            go.AddComponent<GameRoot>(); // RequireComponent adds GameClock
            AddCameraAndLight();
            const string bootPath = "Assets/Scenes/Boot.unity";
            EditorSceneManager.SaveScene(boot, bootPath);
            paths.Add(bootPath);

            foreach (var id in LocationIds)
            {
                var s = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                AddCameraAndLight();
                string p = "Assets/Scenes/Loc_" + id + ".unity";
                EditorSceneManager.SaveScene(s, p);
                paths.Add(p);
            }

            var list = new List<EditorBuildSettingsScene>();
            foreach (var p in paths) list.Add(new EditorBuildSettingsScene(p, true));
            EditorBuildSettings.scenes = list.ToArray();
            AssetDatabase.SaveAssets();
        }

        public const string MaterialDir = "Assets/Art/Materials";
        public const string PlanetDir = "Assets/Art/Planets";

        private static readonly (string id, string file)[] Maps =
        {
            ("sun", "2k_sun.jpg"), ("moon", "moon_lroc_8k.jpg"), ("planet:mercury", "2k_mercury.jpg"),
            ("planet:venus", "2k_venus_atmosphere.jpg"), ("planet:mars", "2k_mars.jpg"),
            ("planet:jupiter", "2k_jupiter.jpg"), ("planet:saturn", "2k_saturn.jpg"),
        };

        public const string MoonNormalFile = "moon_normal_4k.png";

        private static Texture2D LoadMoonNormal()
        {
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(PlanetDir + "/" + MoonNormalFile);
            if (tex == null) throw new System.IO.FileNotFoundException(PlanetDir + "/" + MoonNormalFile);
            return tex;
        }

        /// <summary>Adds the naked-eye sky (Task 15) to every location scene: ground, sky rig, look controller.</summary>
        [MenuItem("Star Discovery/Set Up Naked-Eye Sky In Location Scenes")]
        public static void SetupSkyScenes()
        {
            var starMat = EnsureMaterial("Mat_StarField", "StarDiscovery/StarField");
            var pointMat = EnsureMaterial("Mat_PlanetPoints", "StarDiscovery/StarField");
            var bodyMat = EnsureMaterial("Mat_SolarBody", "StarDiscovery/SolarBody");
            var domeMat = EnsureMaterial("Mat_SkyDome", "StarDiscovery/SkyDome");
            var groundMat = EnsureMaterial("Mat_Ground", "Universal Render Pipeline/Unlit");
            var skylineMat = EnsureMaterial("Mat_Skyline", "Universal Render Pipeline/Unlit");
            skylineMat.SetFloat("_Cull", 0f); // ring is seen from inside
            groundMat.SetColor("_BaseColor", new Color(0.02f, 0.02f, 0.02f));
            skylineMat.SetColor("_BaseColor", new Color(0.02f, 0.02f, 0.025f));
            EditorUtility.SetDirty(skylineMat);
            EditorUtility.SetDirty(groundMat);

            var maps = new List<SolarSystemRenderer.BodyMap>();
            foreach (var (id, file) in Maps)
            {
                var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(PlanetDir + "/" + file);
                if (tex == null) throw new System.IO.FileNotFoundException(PlanetDir + "/" + file);
                maps.Add(new SolarSystemRenderer.BodyMap { id = id, map = tex, normal = id == "moon" ? LoadMoonNormal() : null });
            }

            foreach (var id in LocationIds)
            {
                string path = "Assets/Scenes/Loc_" + id + ".unity";
                var scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
                bool panorama = System.Array.IndexOf(PanoramaLocationIds, id) >= 0;
                foreach (var root in scene.GetRootGameObjects()) // inactive roots too (the street's Ground is inactive)
                    if (root.name == "Sky" || root.name == "Ground") Object.DestroyImmediate(root);

                var camGo = GameObject.Find("Main Camera");
                if (camGo == null) { AddCameraAndLight(); camGo = GameObject.Find("Main Camera"); }
                var cam = camGo.GetComponent<Camera>();
                var locRig = Object.FindFirstObjectByType<StarDiscovery.Game.Locations.LocationRig>();
                camGo.transform.position = locRig != null ? locRig.EyePosition : new Vector3(0f, 1.6f, 0f);
                cam.fieldOfView = LookController.DefaultFov;
                cam.nearClipPlane = 0.1f;
                cam.farClipPlane = 2000f;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = Color.black;
                var look = camGo.GetComponent<LookController>();
                if (look == null) look = camGo.AddComponent<LookController>();
                look.SetAim(new StarDiscovery.Core.Horizontal(30.0, 180.0));

                var ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
                ground.name = "Ground";
                ground.transform.localScale = new Vector3(400f, 1f, 400f); // 4 km across
                var groundR = ground.GetComponent<MeshRenderer>();
                groundR.sharedMaterial = groundMat;
                groundR.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                if (panorama) ground.SetActive(false);

                var sky = new GameObject("Sky");
                var rig = sky.AddComponent<SkyRig>();

                var dome = Child(sky, "SkyDome", domeMat);
                var bg = dome.AddComponent<SkyBackground>();
                var starGo = Child(sky, "StarField", starMat);
                var stars = starGo.AddComponent<StarFieldRenderer>();
                var solarGo = new GameObject("SolarSystem");
                solarGo.transform.SetParent(sky.transform, false);
                var solar = solarGo.AddComponent<SolarSystemRenderer>();
                solar.Configure(bodyMat, pointMat, maps.ToArray());
                solar.SetCoronaMaterial(EnsureCoronaMaterial());
                if (panorama)
                {
                    // The panorama is the skyline; the telescope's RooflineMesh still takes the silhouette colour.
                    var sil = new List<Renderer> { groundR };
                    foreach (var r in Object.FindObjectsByType<StarDiscovery.Game.Locations.RooflineMesh>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                        sil.Add(r.GetComponent<MeshRenderer>());
                    bg.SetSilhouettes(sil.ToArray());
                    rig.Configure(look, stars, solar, bg, null);
                }
                else
                {
                    var skylineGo = Child(sky, "Skyline", skylineMat);
                    var skyline = skylineGo.AddComponent<SkylineMask>();
                    bg.SetSilhouettes(new Renderer[] { groundR, skylineGo.GetComponent<MeshRenderer>() });
                    rig.Configure(look, stars, solar, bg, skyline);
                }
                AddMilkyWay(rig, EnsureMilkyWayMaterial());
                AddMeteors(rig, EnsureMeteorMaterial());
                AddSatellites(rig, EnsureSatelliteMaterial());

                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene, path);
            }
            AssetDatabase.SaveAssets();
        }

        public const string UiDir = "Assets/UI";

        /// <summary>
        /// Adds the telescope (Task 16) to every location scene: TelescopeController + TelescopeView with its own camera,
        /// star field, solar system, filter dimmer and field stop; the HUD and JudgePanel UI documents. Also gives the
        /// naked-eye solar system Saturn's ring material. Restores the scene that was open.
        /// </summary>
        [MenuItem("Star Discovery/Set Up Telescope In Location Scenes")]
        public static void SetupTelescope()
        {
            string previous = EditorSceneManager.GetActiveScene().path;
            for (int i = 0; i < SceneManager.sceneCount; i++)
                if (SceneManager.GetSceneAt(i).isDirty)
                    throw new System.InvalidOperationException("Save or discard changes in " + SceneManager.GetSceneAt(i).path + " first.");

            var scopeStarMat = EnsureMaterial("Mat_TelescopeStars", "StarDiscovery/StarField");
            scopeStarMat.SetFloat("_MaxSigmaPx", StarDiscovery.Game.Telescope.TelescopeView.MaxPointPx / StarFieldRenderer.QuadSigmas); // a point stays a point (TelescopeView also pushes it)
            EditorUtility.SetDirty(scopeStarMat);
            var scopePointMat = EnsureMaterial("Mat_TelescopePoints", "StarDiscovery/StarField");
            scopePointMat.SetFloat("_MaxSigmaPx", StarDiscovery.Game.Telescope.TelescopeView.MaxPointPx / StarFieldRenderer.QuadSigmas);
            EditorUtility.SetDirty(scopePointMat);
            var bodyMat = EnsureMaterial("Mat_SolarBody", "StarDiscovery/SolarBody");
            var ringMat = EnsureMaterial("Mat_SaturnRing", "StarDiscovery/SaturnRing");
            var dimMat = EnsureMaterial("Mat_FilterDimmer", "StarDiscovery/EyepieceMask");
            dimMat.SetFloat("_Inside", StarDiscovery.Game.Telescope.TelescopeView.FilterTransmission);
            dimMat.SetFloat("_Outside", StarDiscovery.Game.Telescope.TelescopeView.FilterTransmission);
            dimMat.renderQueue = StarDiscovery.Game.Telescope.TelescopeView.DimmerQueue;
            EditorUtility.SetDirty(dimMat);
            var stopMat = EnsureMaterial("Mat_FieldStop", "StarDiscovery/EyepieceMask");
            stopMat.SetFloat("_Inside", 1f);
            stopMat.SetFloat("_Outside", 0f);
            stopMat.SetFloat("_CircleFrac", StarDiscovery.Game.Telescope.TelescopeView.FieldFrac);
            stopMat.renderQueue = StarDiscovery.Game.Telescope.TelescopeView.FieldStopQueue;
            EditorUtility.SetDirty(stopMat);

            var panel = EnsurePanelSettings();
            var hudTree = AssetDatabase.LoadAssetAtPath<UnityEngine.UIElements.VisualTreeAsset>(UiDir + "/TelescopeHud.uxml");
            var judgeTree = AssetDatabase.LoadAssetAtPath<UnityEngine.UIElements.VisualTreeAsset>(UiDir + "/JudgePanel.uxml");
            if (hudTree == null || judgeTree == null) throw new System.IO.FileNotFoundException("UI/TelescopeHud.uxml or UI/JudgePanel.uxml");

            var maps = new List<SolarSystemRenderer.BodyMap>();
            foreach (var (id, file) in Maps)
            {
                var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(PlanetDir + "/" + file);
                if (tex == null) throw new System.IO.FileNotFoundException(PlanetDir + "/" + file);
                maps.Add(new SolarSystemRenderer.BodyMap { id = id, map = tex, normal = id == "moon" ? LoadMoonNormal() : null });
            }

            foreach (var id in LocationIds)
            {
                string path = "Assets/Scenes/Loc_" + id + ".unity";
                var scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
                foreach (var name in new[] { "Telescope", "UI" })
                {
                    var old = GameObject.Find(name);
                    if (old != null) Object.DestroyImmediate(old);
                }
                var rig = Object.FindFirstObjectByType<SkyRig>();
                if (rig == null) throw new System.InvalidOperationException("No SkyRig in " + path + " (run Set Up Naked-Eye Sky first)");
                rig.Solar.SetRingMaterial(ringMat);
                EditorUtility.SetDirty(rig.Solar);
                var look = rig.Look;

                var scopeGo = new GameObject("Telescope");
                var controller = scopeGo.AddComponent<StarDiscovery.Game.Telescope.TelescopeController>();
                var view = scopeGo.AddComponent<StarDiscovery.Game.Telescope.TelescopeView>();

                var camGo = new GameObject("TelescopeCamera");
                camGo.transform.SetParent(scopeGo.transform, false);
                camGo.transform.position = look.transform.position;
                var cam = camGo.AddComponent<Camera>();
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = Color.black;
                cam.nearClipPlane = StarDiscovery.Game.Telescope.TelescopeView.NearClip;
                cam.farClipPlane = StarDiscovery.Game.Telescope.TelescopeView.FarClip;
                cam.fieldOfView = 2f;
                var dimmer = Overlay(camGo, "FilterDimmer", dimMat);
                var stop = Overlay(camGo, "FieldStop", stopMat);

                var starGo = Child(scopeGo, "TelescopeStars", scopeStarMat);
                var stars = starGo.AddComponent<StarFieldRenderer>();
                var solarGo = new GameObject("TelescopeSolar");
                solarGo.transform.SetParent(scopeGo.transform, false);
                var solar = solarGo.AddComponent<SolarSystemRenderer>();
                solar.Configure(bodyMat, scopePointMat, maps.ToArray(), ringMat);
                solar.SetCoronaMaterial(EnsureCoronaMaterial());

                var nakedOnly = new[] { rig.Stars.gameObject, rig.Solar.gameObject };
                view.Configure(look.Camera, cam, stars, solar, dimmer, stop, nakedOnly);
                camGo.SetActive(false);
                starGo.SetActive(false);
                solarGo.SetActive(false);

                var ui = new GameObject("UI");
                var hudGo = new GameObject("Hud");
                hudGo.transform.SetParent(ui.transform, false);
                var hudDoc = hudGo.AddComponent<UnityEngine.UIElements.UIDocument>();
                hudDoc.panelSettings = panel;
                hudDoc.visualTreeAsset = hudTree;
                hudDoc.sortingOrder = 0;
                var hud = hudGo.AddComponent<StarDiscovery.Game.UI.TelescopeHud>();
                hud.Configure(hudDoc);
                var judgeGo = new GameObject("Judge");
                judgeGo.transform.SetParent(ui.transform, false);
                var judgeDoc = judgeGo.AddComponent<UnityEngine.UIElements.UIDocument>();
                judgeDoc.panelSettings = panel;
                judgeDoc.visualTreeAsset = judgeTree;
                judgeDoc.sortingOrder = 10;
                var judge = judgeGo.AddComponent<StarDiscovery.Game.UI.JudgePanel>();
                judge.Configure(judgeDoc);

                controller.Configure(look, view, judge, hud);

                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene, path);
            }
            AssetDatabase.SaveAssets();
            if (!string.IsNullOrEmpty(previous)) EditorSceneManager.OpenScene(previous, OpenSceneMode.Single);
        }

        public const string RigName = "TelescopeRig";
        public const string Scope50Glb = "Assets/Art/Telescopes/scope_50.glb";
        public const string Scope80Glb = "Assets/Art/Telescopes/scope_80.glb";
        /// <summary>The telescope models the rig holds (telescope id, GLB); the first one shows in the saved scenes.</summary>
        public static readonly (string id, string glb)[] RigModels = { ("scope_50", Scope50Glb), ("scope_80", Scope80Glb) };

        /// <summary>
        /// Plan 2b Tasks 4-5: the 3D telescope beside the player in every location scene. A root "TelescopeRig"
        /// (TelescopeRig, wired to the scene's TelescopeController and LocationRig) holding every RigModels GLB unpacked
        /// (meshes and URP Lit materials stay in the GLB): scope_50, and scope_80 hidden until bought (the rig shows the
        /// scope in use; each GLB's Mount sits at its own head height, 1.10 / 1.15 m, above the GLB root on the ground).
        /// On the Foreground layer, casting and receiving shadows, lit
        /// like the street foreground (no light probes, reflection probes blended). Placed at the location's
        /// ScopeStand; LocationRig.TelescopeStand is moved there too. In every model only the 25 mm eyepiece shows, no
        /// solar film, the tube on the controller's start aim. The telescope cameras get ScopeMask (they never draw the rig).
        /// Re-runnable: only the TelescopeRig root is rebuilt. Restores the scene that was open.
        /// </summary>
        [MenuItem("Star Discovery/Set Up Telescope Rig In Location Scenes")]
        public static void SetupTelescopeRig()
        {
            if (EditorApplication.isPlaying) throw new System.InvalidOperationException("Stop Play mode first.");
            string previous = EditorSceneManager.GetActiveScene().path;
            for (int i = 0; i < SceneManager.sceneCount; i++)
                if (SceneManager.GetSceneAt(i).isDirty)
                    throw new System.InvalidOperationException("Save or discard changes in " + SceneManager.GetSceneAt(i).path + " first.");
            int fg = LayerMask.NameToLayer(StarDiscovery.Game.Locations.ViewLayers.Foreground);
            if (fg < 0) throw new System.InvalidOperationException("Add the user layer Foreground first.");
            var glbs = new GameObject[RigModels.Length];
            for (int k = 0; k < RigModels.Length; k++)
            {
                glbs[k] = AssetDatabase.LoadAssetAtPath<GameObject>(RigModels[k].glb);
                if (glbs[k] == null) throw new System.IO.FileNotFoundException(RigModels[k].glb + " (run art/blender/scripts/telescope_" +
                    RigModels[k].id.Substring("scope_".Length) + ".py export)");
            }

            foreach (var id in LocationIds)
            {
                string path = "Assets/Scenes/Loc_" + id + ".unity";
                var scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
                foreach (var r in scene.GetRootGameObjects())
                    if (r.name == RigName) Object.DestroyImmediate(r);
                var locRig = Object.FindFirstObjectByType<StarDiscovery.Game.Locations.LocationRig>();
                if (locRig == null) throw new System.InvalidOperationException("No LocationRig in " + path);
                var controller = Object.FindFirstObjectByType<StarDiscovery.Game.Telescope.TelescopeController>(FindObjectsInactive.Include);
                if (controller == null) throw new System.InvalidOperationException("No TelescopeController in " + path + " (run Set Up Telescope first)");

                var go = new GameObject(RigName);
                var models = new StarDiscovery.Game.Telescope.TelescopeRig.Model[RigModels.Length];
                for (int k = 0; k < RigModels.Length; k++)
                {
                    var inst = (GameObject)PrefabUtility.InstantiatePrefab(glbs[k], go.transform);
                    inst.transform.localPosition = Vector3.zero;
                    inst.transform.localRotation = Quaternion.identity;
                    PrefabUtility.UnpackPrefabInstance(inst, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
                    models[k] = new StarDiscovery.Game.Telescope.TelescopeRig.Model { TelescopeId = RigModels[k].id, Root = inst };
                }
                foreach (var t in go.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = fg;
                foreach (var r in go.GetComponentsInChildren<Renderer>(true))
                {
                    r.receiveShadows = true;
                    r.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
                    r.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.BlendProbes;
                }
                ApplyRigShadows(go);

                var rig = go.AddComponent<StarDiscovery.Game.Telescope.TelescopeRig>();
                rig.Configure(controller, locRig, id, models);
                rig.Place();
                if (locRig.TelescopeStand != null)
                {
                    locRig.TelescopeStand.position = go.transform.position;
                    EditorUtility.SetDirty(locRig.TelescopeStand);
                }
                for (int k = RigModels.Length - 1; k >= 0; k--) // the first model ends up on show
                {
                    rig.Show(RigModels[k].id);
                    rig.SetEyepiece("ep_25");
                    rig.SetFilter(false);
                    rig.PointAt(controller.ScopeAim);
                    rig.Settle();
                }

                AddTelescopeReflections(go);

                bool panorama = System.Array.IndexOf(PanoramaLocationIds, id) >= 0;
                var view = Object.FindFirstObjectByType<StarDiscovery.Game.Telescope.TelescopeView>(FindObjectsInactive.Include);
                if (view != null)
                    foreach (var c in view.GetComponentsInChildren<Camera>(true))
                    {
                        c.cullingMask = StarDiscovery.Game.Locations.ViewLayers.ScopeMask(panorama);
                        EditorUtility.SetDirty(c);
                    }

                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene, path);
            }
            if (!string.IsNullOrEmpty(previous)) EditorSceneManager.OpenScene(previous, OpenSceneMode.Single);
        }

        /// <summary>
        /// The rig parts that cast shadows (renderer names, both scopes): the big shapes whose shadows read on the
        /// ground and on the scope itself, the tripod (legs, tray, the 80 mm's pier), the mount head (AzPivot,
        /// AltPivot), the tube, its dew shield and the focuser body. Every other part (finder and its bracket, diagonal,
        /// eyepieces, focus knobs, objective glass, solar film, the slow-motion cable) casts none: their shadows are a
        /// few pixels or fall inside a bigger part's, and they are about half the rig's triangles, all drawn again per
        /// shadow cascade. (The tripod's screws are part of the Tripod mesh, not separate renderers.)
        /// </summary>
        public static readonly string[] RigShadowCasters = { "Tripod", "AzPivot", "AltPivot", "Tube", "DewShield", "Focuser" };

        /// <summary>Shadow casting on the rig's renderers: on for <see cref="RigShadowCasters"/>, off for the rest.</summary>
        public static void ApplyRigShadows(GameObject rigRoot)
        {
            foreach (var r in rigRoot.GetComponentsInChildren<Renderer>(true))
            {
                r.shadowCastingMode = System.Array.IndexOf(RigShadowCasters, r.name) >= 0
                    ? UnityEngine.Rendering.ShadowCastingMode.On : UnityEngine.Rendering.ShadowCastingMode.Off;
                EditorUtility.SetDirty(r);
            }
        }

        /// <summary>Applies <see cref="ApplyRigShadows"/> to the TelescopeRig of every location scene. Restores the open scene.</summary>
        [MenuItem("Star Discovery/Telescope Rig Shadows")]
        public static void SetupRigShadows()
        {
            if (EditorApplication.isPlaying) throw new System.InvalidOperationException("Stop Play mode first.");
            string previous = EditorSceneManager.GetActiveScene().path;
            for (int i = 0; i < SceneManager.sceneCount; i++)
                if (SceneManager.GetSceneAt(i).isDirty)
                    throw new System.InvalidOperationException("Save or discard changes in " + SceneManager.GetSceneAt(i).path + " first.");
            foreach (var id in LocationIds)
            {
                string path = "Assets/Scenes/Loc_" + id + ".unity";
                var scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
                GameObject rig = null;
                foreach (var r in scene.GetRootGameObjects()) if (r.name == RigName) rig = r;
                if (rig == null) throw new System.InvalidOperationException("No " + RigName + " in " + path + " (run Set Up Telescope Rig first)");
                ApplyRigShadows(rig);
                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene, path);
            }
            if (!string.IsNullOrEmpty(previous)) EditorSceneManager.OpenScene(previous, OpenSceneMode.Single);
        }

        public const string ReflectionsName = "Reflections";
        public const string ProbeGroundMaterial = "Mat_ProbeGround";

        /// <summary>
        /// CPB fix: the telescope's own realtime reflection probe (TelescopeReflections: panorama + sky, re-rendered as
        /// the Sun moves) as a child "Reflections" of the TelescopeRig root, in every location scene, and realtime
        /// reflection probes switched on in every quality level (they were off, so no realtime probe would render).
        /// Re-runnable: only the Reflections child is rebuilt (Set Up Telescope Rig adds it too). Restores the open scene.
        /// </summary>
        [MenuItem("Star Discovery/Set Up Telescope Reflections")]
        public static void SetupTelescopeReflections()
        {
            if (EditorApplication.isPlaying) throw new System.InvalidOperationException("Stop Play mode first.");
            string previous = EditorSceneManager.GetActiveScene().path;
            for (int i = 0; i < SceneManager.sceneCount; i++)
                if (SceneManager.GetSceneAt(i).isDirty)
                    throw new System.InvalidOperationException("Save or discard changes in " + SceneManager.GetSceneAt(i).path + " first.");
            EnableRealtimeReflectionProbes();
            foreach (var id in LocationIds)
            {
                string path = "Assets/Scenes/Loc_" + id + ".unity";
                var scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
                GameObject rig = null;
                foreach (var r in scene.GetRootGameObjects()) if (r.name == RigName) rig = r;
                if (rig == null) throw new System.InvalidOperationException("No " + RigName + " in " + path + " (run Set Up Telescope Rig first)");
                AddTelescopeReflections(rig);
                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene, path);
            }
            if (!string.IsNullOrEmpty(previous)) EditorSceneManager.OpenScene(previous, OpenSceneMode.Single);
        }

        /// <summary>Realtime reflection probes on in every quality level (Project Settings > Quality).</summary>
        public static void EnableRealtimeReflectionProbes()
        {
            var qs = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/QualitySettings.asset");
            if (qs == null || qs.Length == 0) throw new System.InvalidOperationException("QualitySettings.asset not found");
            var so = new SerializedObject(qs[0]);
            var levels = so.FindProperty("m_QualitySettings");
            for (int i = 0; i < levels.arraySize; i++)
                levels.GetArrayElementAtIndex(i).FindPropertyRelative("realtimeReflectionProbes").boolValue = true;
            so.ApplyModifiedPropertiesWithoutUndo();
            AssetDatabase.SaveAssets();
        }

        /// <summary>Replaces the rig root's "Reflections" child: ReflectionProbe + TelescopeReflections, wired.</summary>
        private static void AddTelescopeReflections(GameObject rigRoot)
        {
            var old = rigRoot.transform.Find(ReflectionsName);
            if (old != null) Object.DestroyImmediate(old.gameObject);
            var go = new GameObject(ReflectionsName);
            go.transform.SetParent(rigRoot.transform, false);
            go.AddComponent<ReflectionProbe>();
            var refl = go.AddComponent<StarDiscovery.Game.Telescope.TelescopeReflections>();
            refl.Panorama = Object.FindFirstObjectByType<StarDiscovery.Game.Locations.PanoramaRig>(FindObjectsInactive.Include);
            var sky = Object.FindFirstObjectByType<StarDiscovery.Game.Sky.SkyRig>(FindObjectsInactive.Include);
            refl.Look = sky != null ? sky.Look : Object.FindFirstObjectByType<StarDiscovery.Game.LookController>(FindObjectsInactive.Include);
            if (refl.Look == null) throw new System.InvalidOperationException("No LookController (naked-eye camera) in " + rigRoot.scene.path);
            foreach (var r in rigRoot.scene.GetRootGameObjects())
                if (r.name == StarDiscovery.Game.Telescope.TelescopeReflections.GroundName) Object.DestroyImmediate(r);
            if (refl.Panorama == null)
            {
                // No panorama (graybox): the capture-only ground (TelescopeReflections.GroundRadiance), on Default
                // (in the probe's mask), never enabled outside the probe's own captures. Its disc is built at run time.
                // A scene root, not under the rig: the rig's renderers are the telescope's parts only.
                var g = new GameObject(StarDiscovery.Game.Telescope.TelescopeReflections.GroundName);
                SceneManager.MoveGameObjectToScene(g, rigRoot.scene);
                g.layer = 0;
                g.AddComponent<MeshFilter>();
                var gr = g.AddComponent<MeshRenderer>();
                gr.sharedMaterial = EnsureMaterial(ProbeGroundMaterial, "Universal Render Pipeline/Unlit");
                gr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                gr.receiveShadows = false;
                gr.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
                gr.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
                gr.enabled = false;
                refl.Ground = gr;
            }
            refl.Configure();
            EditorUtility.SetDirty(go);
        }

        private static Renderer Overlay(GameObject cam, string name, Material mat)
        {
            var go = new GameObject(name);
            go.transform.SetParent(cam.transform, false);
            go.transform.localPosition = new Vector3(0f, 0f, 20f);
            go.AddComponent<MeshFilter>(); // TelescopeView fills in its full-screen quad at run time
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            return r;
        }

        private static UnityEngine.UIElements.PanelSettings EnsurePanelSettings()
        {
            const string path = UiDir + "/GamePanel.asset";
            var ps = AssetDatabase.LoadAssetAtPath<UnityEngine.UIElements.PanelSettings>(path);
            if (ps == null)
            {
                ps = ScriptableObject.CreateInstance<UnityEngine.UIElements.PanelSettings>();
                AssetDatabase.CreateAsset(ps, path);
            }
            ps.themeStyleSheet = AssetDatabase.LoadAssetAtPath<UnityEngine.UIElements.ThemeStyleSheet>(UiDir + "/GameTheme.tss");
            ps.scaleMode = UnityEngine.UIElements.PanelScaleMode.ScaleWithScreenSize;
            ps.referenceResolution = new Vector2Int(1600, 900);
            ps.screenMatchMode = UnityEngine.UIElements.PanelScreenMatchMode.MatchWidthOrHeight;
            ps.match = 0.5f;
            EditorUtility.SetDirty(ps);
            return ps;
        }

        public const string MilkyWayMap = "Assets/Art/Sky/milkyway_2020_8k.exr";
        public const string CoronaMap = "Assets/Art/Sky/corona_2017.png";

        /// <summary>Mat_Corona: the Corona shader with the NASA 2017 eclipse photo (tools/corona_map.py).</summary>
        public static Material EnsureCoronaMaterial()
        {
            var mat = EnsureMaterial("Mat_Corona", "StarDiscovery/Corona");
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(CoronaMap);
            if (tex == null) throw new System.IO.FileNotFoundException(CoronaMap);
            mat.SetTexture("_MainTex", tex);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        /// <summary>Gives every SolarSystemRenderer in the location scenes (naked eye and telescope) the corona material.</summary>
        [MenuItem("Star Discovery/Add Corona To Location Scenes")]
        public static void AddCoronaToScenes()
        {
            var mat = EnsureCoronaMaterial();
            foreach (var id in LocationIds)
            {
                string path = "Assets/Scenes/Loc_" + id + ".unity";
                var scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
                int n = 0;
                foreach (var r in Object.FindObjectsByType<SolarSystemRenderer>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                {
                    r.SetCoronaMaterial(mat);
                    EditorUtility.SetDirty(r);
                    n++;
                }
                if (n != 2) throw new System.InvalidOperationException(path + ": expected 2 SolarSystemRenderers, found " + n);
                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene, path);
            }
            AssetDatabase.SaveAssets();
        }

        /// <summary>Mat_Meteor: the Meteor shader (streaks, heads, trains).</summary>
        public static Material EnsureMeteorMaterial()
        {
            var mat = EnsureMaterial("Mat_Meteor", "StarDiscovery/Meteor");
            EditorUtility.SetDirty(mat);
            return mat;
        }

        /// <summary>The meteors under Sky, wired into the SkyRig (replaces an older one).</summary>
        private static void AddMeteors(SkyRig rig, Material mat)
        {
            var old = rig.transform.Find("Meteors");
            if (old != null) Object.DestroyImmediate(old.gameObject);
            var go = Child(rig.gameObject, "Meteors", mat);
            rig.SetMeteors(go.AddComponent<MeteorRenderer>());
            EditorUtility.SetDirty(rig);
        }

        /// <summary>Adds (or replaces) the meteors in the location scenes without rebuilding the rest of the sky.</summary>
        [MenuItem("Star Discovery/Add Meteors To Location Scenes")]
        public static void AddMeteorsToScenes()
        {
            string previous = EditorSceneManager.GetActiveScene().path;
            for (int i = 0; i < SceneManager.sceneCount; i++)
                if (SceneManager.GetSceneAt(i).isDirty)
                    throw new System.InvalidOperationException("Save or discard changes in " + SceneManager.GetSceneAt(i).path + " first.");
            var mat = EnsureMeteorMaterial();
            foreach (var id in LocationIds)
            {
                string path = "Assets/Scenes/Loc_" + id + ".unity";
                var scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
                var rig = Object.FindFirstObjectByType<SkyRig>();
                if (rig == null) throw new System.InvalidOperationException("No SkyRig in " + path);
                AddMeteors(rig, mat);
                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene, path);
            }
            AssetDatabase.SaveAssets();
            if (!string.IsNullOrEmpty(previous)) EditorSceneManager.OpenScene(previous, OpenSceneMode.Single);
        }

        /// <summary>Mat_Satellite: the Meteor shader (its round head glow is the satellite's point).</summary>
        public static Material EnsureSatelliteMaterial()
        {
            var mat = EnsureMaterial("Mat_Satellite", "StarDiscovery/Meteor");
            EditorUtility.SetDirty(mat);
            return mat;
        }

        /// <summary>The satellites under Sky, wired into the SkyRig (replaces an older one).</summary>
        private static void AddSatellites(SkyRig rig, Material mat)
        {
            var old = rig.transform.Find("Satellites");
            if (old != null) Object.DestroyImmediate(old.gameObject);
            var go = Child(rig.gameObject, "Satellites", mat);
            rig.SetSatellites(go.AddComponent<SatelliteRenderer>());
            EditorUtility.SetDirty(rig);
        }

        /// <summary>Adds (or replaces) the satellites in the location scenes without rebuilding the rest of the sky.</summary>
        [MenuItem("Star Discovery/Add Satellites To Location Scenes")]
        public static void AddSatellitesToScenes()
        {
            string previous = EditorSceneManager.GetActiveScene().path;
            for (int i = 0; i < SceneManager.sceneCount; i++)
                if (SceneManager.GetSceneAt(i).isDirty)
                    throw new System.InvalidOperationException("Save or discard changes in " + SceneManager.GetSceneAt(i).path + " first.");
            var mat = EnsureSatelliteMaterial();
            foreach (var id in LocationIds)
            {
                string path = "Assets/Scenes/Loc_" + id + ".unity";
                var scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
                var rig = Object.FindFirstObjectByType<SkyRig>();
                if (rig == null) throw new System.InvalidOperationException("No SkyRig in " + path);
                AddSatellites(rig, mat);
                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene, path);
            }
            AssetDatabase.SaveAssets();
            if (!string.IsNullOrEmpty(previous)) EditorSceneManager.OpenScene(previous, OpenSceneMode.Single);
        }

        private static Material EnsureMilkyWayMaterial()
        {
            var mat = EnsureMaterial("Mat_MilkyWay", "StarDiscovery/MilkyWay");
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(MilkyWayMap);
            if (tex == null) throw new System.IO.FileNotFoundException(MilkyWayMap);
            mat.SetTexture("_MainTex", tex);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        /// <summary>The Milky Way sphere under Sky (between the dome and the stars), wired into the SkyRig.</summary>
        private static void AddMilkyWay(SkyRig rig, Material mat)
        {
            var old = rig.transform.Find("MilkyWay");
            if (old != null) Object.DestroyImmediate(old.gameObject);
            var go = Child(rig.gameObject, "MilkyWay", mat);
            go.transform.SetSiblingIndex(1); // after SkyDome (draw order comes from the shader queue anyway)
            rig.SetMilkyWay(go.AddComponent<MilkyWayRenderer>());
            EditorUtility.SetDirty(rig);
        }

        /// <summary>Adds (or replaces) the Milky Way in the location scenes without rebuilding the rest of the sky.</summary>
        [MenuItem("Star Discovery/Add Milky Way To Location Scenes")]
        public static void AddMilkyWayToScenes()
        {
            var mat = EnsureMilkyWayMaterial();
            foreach (var id in LocationIds)
            {
                string path = "Assets/Scenes/Loc_" + id + ".unity";
                var scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
                var rig = Object.FindFirstObjectByType<SkyRig>();
                if (rig == null) throw new System.InvalidOperationException("No SkyRig in " + path);
                AddMilkyWay(rig, mat);
                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene, path);
            }
            AssetDatabase.SaveAssets();
        }

        private static GameObject Child(GameObject parent, string name, Material mat)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent.transform, false);
            go.AddComponent<MeshFilter>();
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            return go;
        }

        private static Material EnsureMaterial(string name, string shaderName)
        {
            var shader = Shader.Find(shaderName);
            if (shader == null) throw new System.InvalidOperationException("Shader not found: " + shaderName);
            if (!AssetDatabase.IsValidFolder("Assets/Art")) AssetDatabase.CreateFolder("Assets", "Art");
            if (!AssetDatabase.IsValidFolder(MaterialDir)) AssetDatabase.CreateFolder("Assets/Art", "Materials");
            string path = MaterialDir + "/" + name + ".mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(shader) { name = name };
                AssetDatabase.CreateAsset(mat, path);
            }
            else if (mat.shader != shader) mat.shader = shader;
            return mat;
        }

        private static void AddCameraAndLight()
        {
            var cam = new GameObject("Main Camera");
            cam.tag = "MainCamera";
            cam.AddComponent<Camera>();
            cam.AddComponent<AudioListener>();
            var lightGo = new GameObject("Directional Light");
            var l = lightGo.AddComponent<Light>();
            l.type = LightType.Directional;
            lightGo.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
        }
    }
}
