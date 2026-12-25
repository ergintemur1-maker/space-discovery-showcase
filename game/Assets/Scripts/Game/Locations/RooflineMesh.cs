using StarDiscovery.Core;
using UnityEngine;

namespace StarDiscovery.Game.Locations
{
    /// <summary>
    /// The roofline as the telescope sees it: one procedural ring around the eye, built from the location's horizon
    /// mask (Location.MaskAltAt) with one quad per mask sample (0.1 deg in the street, at least 1 deg: StepsFor), radius
    /// 50 m, so a wall corner in the mask is a wall corner in the ring (vertical within one sample). Layer RooflineOnly: the finder/eyepiece camera draws
    /// it instead of the panorama (culled there), the naked-eye camera never does.
    /// A telescope focused on the stars shows a nearby roof as a soft dark edge, not sharp panorama pixels. The
    /// StarDiscovery/Roofline shader fades the top over _RooflineSoftDeg (TelescopeView sets it from the aperture:
    /// the defocus blur of a roof ~30 m away); alpha is 0.5 exactly on the mask. Colour = SkyBackground's silhouette
    /// colour (this renderer is one of its silhouettes) plus a small lift.
    /// Collider: a second mesh from BottomDeg up to the mask exactly (no fade band), for raycast checks (RooflineTests);
    /// enabled outside Play only, so it never takes part in gameplay raycasts.
    /// Rebuilt when enabled and whenever the current location changes; in the editor also when content.json is
    /// reimported (InvalidateContent, called by the Editor's ContentReimport). Mesh data is never saved with the scene.
    /// </summary>
    [ExecuteAlways]
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer), typeof(MeshCollider))]
    public sealed class RooflineMesh : MonoBehaviour
    {
        public const float Radius = 50f;
        public const float BottomDeg = -2f;
        /// <summary>Rendered quads reach this far above the mask so the shader has room for the soft edge.</summary>
        public const float FadeRoomDeg = 1.5f;
        /// <summary>Fewest quads around the ring (one per degree), for coarse masks such as Alqueva's 36 entries.</summary>
        public const int MinSteps = 360;

        /// <summary>Quads around the ring for a location: one per mask sample, at least MinSteps.</summary>
        public static int StepsFor(Location loc) =>
            Mathf.Max(MinSteps, loc != null && loc.HorizonMaskDeg != null ? loc.HorizonMaskDeg.Length : 0);

        [Tooltip("Location used outside Play mode (editor, tests); in Play the GameRoot's current location wins.")]
        public string LocationId = "istanbul_street";

        public string BuiltFor { get; private set; }
        public Mesh RenderMesh => _render;
        public Mesh ColliderMesh => _collider;

        private Mesh _render, _collider;
        private static ContentDb _content;

        /// <summary>Editor: drop the cached content file and rebuild every ring (content.json was reimported).</summary>
        public static void InvalidateContent()
        {
            _content = null;
            foreach (var r in FindObjectsByType<RooflineMesh>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                r.Rebuild(r.CurrentLocation());
        }

        private void OnEnable()
        {
            Rebuild(CurrentLocation());
        }

        private void LateUpdate()
        {
            var loc = CurrentLocation();
            if (loc != null && loc.Id != BuiltFor) Rebuild(loc);
        }

        /// <summary>GameRoot's location in Play mode, else LocationId from the content file.</summary>
        public Location CurrentLocation()
        {
            var root = GameRoot.Instance;
            if (Application.isPlaying && root != null && root.Content != null && root.Progress != null)
                return root.CurrentLocation;
            if (_content == null)
            {
                var ta = Resources.Load<TextAsset>("Data/content");
                if (ta == null) return null;
                _content = ContentDb.FromJson(ta.text);
            }
            return _content.LocationOrHome(LocationId);
        }

        public void Rebuild(Location loc)
        {
            if (loc == null) return;
            if (_render == null) _render = NewMesh("RooflineRender");
            if (_collider == null) _collider = NewMesh("RooflineCollider");
            Build(loc, _render, FadeRoomDeg, true);
            Build(loc, _collider, 0f, false);
            GetComponent<MeshFilter>().sharedMesh = _render;
            var mc = GetComponent<MeshCollider>();
            mc.sharedMesh = null; // force the collider to re-cook
            mc.sharedMesh = _collider;
            // Editor/EditMode only (RooflineTests raycast it): in Play the collider is off, so gameplay raycasts can
            // never hit an invisible 50 m ring. Anything that must test the roofline in Play uses Location.MaskAltAt.
            mc.enabled = !Application.isPlaying;
            BuiltFor = loc.Id;
        }

        private static Mesh NewMesh(string name)
        {
            return new Mesh { name = name, hideFlags = HideFlags.DontSave };
        }

        /// <summary>
        /// Two vertices per step boundary (bottom, top) and one quad per step (StepsFor: one per mask sample). Top =
        /// mask + extraDeg. UV0.x carries the mask altitude (degrees) at that azimuth: interpolated across a quad it is
        /// exactly MaskAltAt between the entries, so the shader can fade relative to the true roofline.
        /// </summary>
        private static void Build(Location loc, Mesh m, float extraDeg, bool withUv)
        {
            int Steps = StepsFor(loc);
            int n = Steps + 1;
            var v = new Vector3[n * 2];
            var uv = withUv ? new Vector2[n * 2] : null;
            // Render: one face per quad (the shader draws both sides). Collider: both faces, so a raycast from the eye
            // hits whatever the winding (queries skip back faces by default).
            int per = withUv ? 6 : 12;
            var tri = new int[Steps * per];
            for (int i = 0; i < n; i++)
            {
                float az = (i % Steps) * 360f / Steps;
                float mask = (float)loc.MaskAltAt(az);
                v[2 * i] = Dir(az, BottomDeg) * Radius;
                v[2 * i + 1] = Dir(az, mask + extraDeg) * Radius;
                if (withUv) { uv[2 * i] = new Vector2(mask, 0f); uv[2 * i + 1] = new Vector2(mask, 1f); }
            }
            for (int i = 0; i < Steps; i++)
            {
                int b0 = 2 * i, t0 = b0 + 1, b1 = b0 + 2, t1 = b0 + 3, k = i * per;
                tri[k] = b0; tri[k + 1] = t0; tri[k + 2] = t1;
                tri[k + 3] = b0; tri[k + 4] = t1; tri[k + 5] = b1;
                if (withUv) continue;
                tri[k + 6] = b0; tri[k + 7] = t1; tri[k + 8] = t0;
                tri[k + 9] = b0; tri[k + 10] = b1; tri[k + 11] = t1;
            }
            m.Clear();
            m.indexFormat = v.Length > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16;
            m.vertices = v;
            if (withUv) m.uv = uv;
            m.triangles = tri;
            m.RecalculateBounds();
        }

        /// <summary>Unit direction for azimuth (from North through East) and altitude, degrees; x = East, z = North.</summary>
        public static Vector3 Dir(float azDeg, float altDeg)
        {
            float a = azDeg * Mathf.Deg2Rad, e = altDeg * Mathf.Deg2Rad;
            return new Vector3(Mathf.Sin(a) * Mathf.Cos(e), Mathf.Sin(e), Mathf.Cos(a) * Mathf.Cos(e));
        }

        private void OnDestroy()
        {
            Release(_render);
            Release(_collider);
        }

        private static void Release(Mesh m)
        {
            if (m == null) return;
            if (Application.isPlaying) Destroy(m); else DestroyImmediate(m);
        }
    }
}
