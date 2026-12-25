using System.Collections.Generic;
using StarDiscovery.Core;
using StarDiscovery.Game;
using StarDiscovery.Game.Locations;
using StarDiscovery.Game.Sky;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace StarDiscovery.EditorTools
{
    /// <summary>
    /// Builds the graybox locations (Task 17) additively: only the roots "Graybox", "LocationRig" and "PostFX" are
    /// removed and rebuilt, so the sky, telescope and UI in the scene stay untouched. Safe to re-run.
    /// Alqueva only: istanbul_street shows the Galata panoramas (PanoramaRig, Plan 2a) and has no graybox.
    /// </summary>
    public static class GrayboxBuilder
    {
        public const string GrayboxName = "Graybox";
        public const string RigName = "LocationRig";
        public const string FxName = "PostFX";
        public const string ProfilePath = "Assets/Settings/GrayboxFx.asset";
        private const float SliceHalfSpanDeg = 0.55f; // 1 degree slices overlap by 0.1 degree, no gaps
        private static Material _building, _prop, _lamp;

        [MenuItem("Star Discovery/Build Graybox (additive)")]
        public static void BuildAll()
        {
            string previous = EditorSceneManager.GetActiveScene().path;
            Build("alqueva");
            if (!string.IsNullOrEmpty(previous)) EditorSceneManager.OpenScene(previous, OpenSceneMode.Single);
        }

        /// <summary>Locations that keep the graybox; the others have real art.</summary>
        public static readonly string[] GrayboxLocations = { "alqueva" };

        public static void Build(string id)
        {
            if (System.Array.IndexOf(GrayboxLocations, id) < 0)
                throw new System.ArgumentException(id + " has no graybox (it uses real art); not rebuilt.");
            for (int i = 0; i < UnityEngine.SceneManagement.SceneManager.sceneCount; i++)
                if (UnityEngine.SceneManagement.SceneManager.GetSceneAt(i).isDirty)
                    throw new System.InvalidOperationException("Save or discard changes in " + UnityEngine.SceneManagement.SceneManager.GetSceneAt(i).path + " first.");
            string path = "Assets/Scenes/Loc_" + id + ".unity";
            var scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
            foreach (var go in scene.GetRootGameObjects()) // all roots, active or not
                if (go.name == GrayboxName || go.name == RigName || go.name == FxName) Object.DestroyImmediate(go);
            _building = Mat("Mat_GrayboxBuilding", "Universal Render Pipeline/Unlit", m => m.SetColor("_BaseColor", new Color(0.02f, 0.02f, 0.025f)));
            _prop = Mat("Mat_GrayboxProp", "Universal Render Pipeline/Lit", m =>
            {
                m.SetColor("_BaseColor", new Color(0.45f, 0.45f, 0.45f));
                m.SetFloat("_Smoothness", 0.1f);
            });
            _lamp = Mat("Mat_GrayboxLamp", "Universal Render Pipeline/Lit", m =>
            {
                m.SetColor("_BaseColor", new Color(0.1f, 0.08f, 0.05f));
                m.EnableKeyword("_EMISSION");
                m.SetColor("_EmissionColor", new Color(1f, 0.72f, 0.38f) * 8f);
                m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            });

            var content = ContentDb.FromJson(Resources.Load<TextAsset>("Data/content").text);
            var loc = content.Location(id);
            if (loc == null) throw new System.ArgumentException("Unknown location " + id);

            var rigGo = new GameObject(RigName);
            var standing = Empty(rigGo, "StandingPoint", Vector3.zero);
            var gray = new GameObject(GrayboxName);
            var silhouettes = new List<Renderer>();
            Transform scopeStand, research;
            BuildAlqueva(gray, loc, silhouettes, out scopeStand, out research);
            scopeStand.SetParent(rigGo.transform, true);
            research.SetParent(rigGo.transform, true);
            var rig = rigGo.AddComponent<LocationRig>();
            rig.Configure(standing, scopeStand, research);

            // Camera and telescope camera at the eye.
            var sky = Object.FindFirstObjectByType<SkyRig>();
            var look = sky.Look;
            look.transform.position = rig.EyePosition;
            var scope = Object.FindFirstObjectByType<StarDiscovery.Game.Telescope.TelescopeView>();
            if (scope != null)
                foreach (var c in scope.GetComponentsInChildren<Camera>(true)) c.transform.position = rig.EyePosition;

            // Sky colour still comes from SkyBackground: unlit buildings take its silhouette colour; the Skyline ring
            // placeholder is replaced by the real geometry.
            var skyline = sky.Skyline;
            var ground = GameObject.Find("Ground").GetComponent<Renderer>();
            var all = new List<Renderer> { ground };
            all.AddRange(silhouettes);
            sky.Background.SetSilhouettes(all.ToArray());
            if (skyline != null)
            {
                Object.DestroyImmediate(skyline.gameObject);
                sky.Configure(sky.Look, sky.Stars, sky.Solar, sky.Background, null);
            }
            EditorUtility.SetDirty(sky);
            EditorUtility.SetDirty(sky.Background);

            // Night scene: the old fixed directional light must not light the props like daytime.
            var dir = GameObject.Find("Directional Light");
            if (dir != null)
            {
                var l = dir.GetComponent<Light>();
                l.intensity = 0.05f;
                l.color = new Color(0.6f, 0.7f, 1f);
                EditorUtility.SetDirty(l);
            }

            AddBloom(look.Camera);

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, path);
            AssetDatabase.SaveAssets();
        }

        // ------------------------------------------------------------------ Alqueva

        private static void BuildAlqueva(GameObject root, Location loc, List<Renderer> sil, out Transform scopeStand, out Transform research)
        {
            // Low horizon: a ring of distant hills (inside the 100 m Sun/Moon/planet distance) at the 3 degree mask.
            Ring(root, "Hills", loc, 70f, 90f, 60f, _building, sil);

            // Terrace (the standing point is on it, open to the whole sky). Railing along the south edge, below eye level.
            Box(root, "Railing", new Vector3(0f, 0.5f, -5f), new Vector3(12f, 1.0f, 0.1f), Quaternion.identity, _prop);

            // The office: a low pavilion 9 m north of the eye. Its roof is only 0.4 m above the eye line there (2.5
            // degrees), so it never rises above the 3 degree mask. The door gap in the south wall faces the terrace.
            var office = new GameObject("Office");
            office.transform.SetParent(root.transform, false);
            const float z0 = 9f, depth = 5f, w = 7f, wallH = 2.0f, t = 0.12f;
            float zc = z0 + depth * 0.5f;
            float sideW = w * 0.5f - 0.6f;
            Box(office, "WallSouthLeft", new Vector3(-(0.6f + sideW * 0.5f), wallH * 0.5f, z0), new Vector3(sideW, wallH, t), Quaternion.identity, _prop);
            Box(office, "WallSouthRight", new Vector3(0.6f + sideW * 0.5f, wallH * 0.5f, z0), new Vector3(sideW, wallH, t), Quaternion.identity, _prop);
            Box(office, "DoorLintel", new Vector3(0f, 1.95f, z0), new Vector3(1.2f, 0.1f, t), Quaternion.identity, _prop);
            Box(office, "WallNorth", new Vector3(0f, wallH * 0.5f, z0 + depth), new Vector3(w, wallH, t), Quaternion.identity, _prop);
            Box(office, "WallWest", new Vector3(-w * 0.5f, wallH * 0.5f, zc), new Vector3(t, wallH, depth), Quaternion.identity, _prop);
            Box(office, "WallEast", new Vector3(w * 0.5f, wallH * 0.5f, zc), new Vector3(t, wallH, depth), Quaternion.identity, _prop);
            Box(office, "Roof", new Vector3(0f, wallH + 0.05f, zc), new Vector3(w + 0.3f, 0.1f, depth + 0.3f), Quaternion.identity, _prop);
            Box(office, "Floor", new Vector3(0f, 0.02f, zc), new Vector3(w, 0.04f, depth), Quaternion.identity, _prop);
            // Desk against the north wall with a chair and a notebook.
            Box(office, "DeskTop", new Vector3(0f, 0.75f, z0 + depth - 0.45f), new Vector3(1.6f, 0.05f, 0.7f), Quaternion.identity, _prop);
            foreach (float x in new[] { -0.75f, 0.75f })
                Box(office, "DeskLeg", new Vector3(x, 0.37f, z0 + depth - 0.45f), new Vector3(0.05f, 0.74f, 0.6f), Quaternion.identity, _prop);
            Box(office, "Chair", new Vector3(0f, 0.25f, z0 + depth - 1.3f), new Vector3(0.45f, 0.5f, 0.45f), Quaternion.identity, _prop);
            Box(office, "Notebook", new Vector3(0.3f, 0.79f, z0 + depth - 0.45f), new Vector3(0.21f, 0.025f, 0.15f), Quaternion.Euler(0f, 12f, 0f), _prop);
            var lg = new GameObject("DeskLight");
            lg.transform.SetParent(office.transform, false);
            lg.transform.position = new Vector3(-0.4f, 1.5f, z0 + depth - 0.9f);
            var light = lg.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = new Color(1f, 0.8f, 0.55f);
            light.intensity = 6f;
            light.range = 5f;
            light.shadows = LightShadows.None;

            research = Empty(null, "ResearchSpot", new Vector3(0.3f, 0.8f, z0 + depth - 0.45f));
            // The telescope's spot from content (the standing point is the origin); TelescopeRig stands there.
            var stand = loc.ScopeStand != null ? loc.ScopeStand.OffsetEastNorth() : (1.6, 1.0);
            scopeStand = Empty(null, "TelescopeStand", new Vector3((float)stand.Item1, 0f, (float)stand.Item2));
        }

        // ------------------------------------------------------------------ helpers

        /// <summary>
        /// 360 narrow radial slices (one per degree of azimuth, +-0.55 deg wide). Slice i has its front face d metres from
        /// the eye (d varies per 10 degree block for a street look) and its roof at eye height + d * tan(MaskAltAt(i)), so
        /// the roofline seen from the eye follows Core's interpolated mask at every degree.
        /// </summary>
        private static void Ring(GameObject parent, string name, Location loc, float dMin, float dMax, float depth, Material mat, List<Renderer> sil)
        {
            var ringGo = new GameObject(name);
            ringGo.transform.SetParent(parent.transform, false);
            for (int i = 0; i < 360; i++)
            {
                float az = i;
                float rnd = Mathf.Repeat(Mathf.Sin((i / 10) * 12.9898f) * 43758.5453f, 1f);
                float d = Mathf.Lerp(dMin, dMax, rnd);
                float h = LocationRig.EyeHeight + d * Mathf.Tan((float)loc.MaskAltAt(az) * Mathf.Deg2Rad);
                float width = 2f * d * Mathf.Tan(SliceHalfSpanDeg * Mathf.Deg2Rad);
                float a = az * Mathf.Deg2Rad;
                Vector3 dir = new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a));
                var go = Box(ringGo, "B_" + i.ToString("000"), dir * (d + depth * 0.5f) + Vector3.up * (h * 0.5f),
                    new Vector3(width, h, depth), Quaternion.Euler(0f, az, 0f), mat);
                var r = go.GetComponent<Renderer>();
                r.shadowCastingMode = ShadowCastingMode.Off;
                sil.Add(r);
            }
        }

        private static GameObject Box(GameObject parent, string name, Vector3 worldPos, Vector3 size, Quaternion rot, Material mat)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube); // keeps its BoxCollider: raycast checks use it
            go.name = name;
            go.transform.SetParent(parent.transform, false);
            go.transform.SetPositionAndRotation(worldPos, rot);
            go.transform.localScale = size;
            go.GetComponent<Renderer>().sharedMaterial = mat;
            return go;
        }

        private static Transform Empty(GameObject parent, string name, Vector3 pos)
        {
            var go = new GameObject(name);
            if (parent != null) go.transform.SetParent(parent.transform, false);
            go.transform.position = pos;
            return go.transform;
        }

        private static Material Mat(string name, string shaderName, System.Action<Material> setup)
        {
            var shader = Shader.Find(shaderName);
            if (shader == null) throw new System.InvalidOperationException("Shader not found: " + shaderName);
            string path = SceneSetup.MaterialDir + "/" + name + ".mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null) { m = new Material(shader) { name = name }; AssetDatabase.CreateAsset(m, path); }
            else if (m.shader != shader) m.shader = shader;
            setup(m);
            EditorUtility.SetDirty(m);
            return m;
        }

        private static void AddBloom(Camera cam)
        {
            var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(ProfilePath);
            if (profile == null)
            {
                profile = ScriptableObject.CreateInstance<VolumeProfile>();
                AssetDatabase.CreateAsset(profile, ProfilePath);
            }
            if (!profile.TryGet(out Bloom bloom))
            {
                bloom = profile.Add<Bloom>(true);
                AssetDatabase.AddObjectToAsset(bloom, profile);
            }
            bloom.active = true;
            bloom.threshold.Override(1.2f);   // only the emissive lamps (HDR) bloom, not faint stars
            bloom.intensity.Override(1.0f);
            bloom.scatter.Override(0.75f);
            EditorUtility.SetDirty(bloom);
            EditorUtility.SetDirty(profile);

            var fx = new GameObject(FxName);
            var vol = fx.AddComponent<Volume>();
            vol.isGlobal = true;
            vol.sharedProfile = profile;
            var data = cam.GetUniversalAdditionalCameraData();
            data.renderPostProcessing = true;
            EditorUtility.SetDirty(cam);
        }
    }
}
