using StarDiscovery.Game.Sky;
using UnityEngine;

namespace StarDiscovery.Game.Locations
{
    /// <summary>
    /// The street seen from the eye: a sphere drawn with StarDiscovery/Panorama (Cycles equirect panoramas with a
    /// transparent sky) over the game's own sky. Each frame the night/dusk/day weights follow the Sun's altitude in
    /// GameRoot's snapshot. The shader places the sphere on the rendering camera (position only, never rotation); the
    /// transform is also kept on the main camera so bounds and gizmos sit at the eye.
    /// Bands: pure day at Sun alt &gt;= -0.8 deg, pure night at &lt;= -12 deg, dusk between; each edge fades over
    /// 2 deg inside the dusk band (day to dusk over -2.8..-0.8, dusk to night over -12..-10).
    /// Telescope: a second renderer (ScopeRenderer, child "PanoramaScope" on layer PanoramaScope, material
    /// StarDiscovery/PanoramaScope) draws the same sphere for the finder/eyepiece camera with the same textures and
    /// weights plus the depth map (defocus blur) and the high-res tower inset. A second renderer rather than one
    /// renderer with a per-camera material: culling masks then decide who sees which, with no per-camera callbacks,
    /// and both views stay correct if both cameras ever render in one frame.
    /// Foreground edge: the same textures and weights go to FeatherRenderer (PanoramaFeather), which fades the 3D cobble
    /// disc's edge into this panorama.
    /// Pushes: the renderers are cached and the property blocks are only re-sent when the weights or exposure change
    /// (or after MarkDirty / an inspector edit), not every frame.
    /// </summary>
    [ExecuteAlways]
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public sealed class PanoramaRig : MonoBehaviour
    {
        public const float DayFromDeg = -0.8f;
        public const float NightBelowDeg = -12f;
        public const float FadeDeg = 2f;
        public const float Radius = 50f;

        public Texture Night;      // linear HDR, premultiplied (BC6H, no alpha)
        public Texture NightAlpha; // single channel, R
        public Texture Dusk;       // sRGB, premultiplied offline (tools/panorama_premultiply.py)
        public Texture Day;        // sRGB, premultiplied offline
        [Header("Telescope view")]
        public MeshRenderer ScopeRenderer;
        public Texture Depth;          // RGHalf: R distance (m), G blur distance (m); sky 65504
        public Texture TowerNight;     // insets over PanoramaMapping.TowerInsetDeg, same formats as above
        public Texture TowerNightAlpha;
        public Texture TowerDusk;
        public Texture TowerDay;
        [Tooltip("The foreground's edge ring (PanoramaFeather): gets the same textures, weights and exposure.")]
        public MeshRenderer FeatherRenderer;
        [Tooltip("Multipliers on night, dusk, day colour (1 = as rendered).")]
        public Vector3 Exposure = Vector3.one;
        [Tooltip("Sun altitude used outside Play mode (editor preview).")]
        public float PreviewSunAltDeg = -20f;

        public float NightWeight { get; private set; } = 1f;
        public float DuskWeight { get; private set; }
        public float DayWeight { get; private set; }

        /// <summary>
        /// Enabled rigs whose telescope panorama can draw (a ScopeRenderer and a Depth map): TelescopeView culls the
        /// roofline ring while there is one (the panorama shows the roofs). A rig without them leaves the ring on.
        /// </summary>
        public static int ActiveCount { get; private set; }

        /// <summary>True when this rig's telescope panorama is usable (counted in ActiveCount while enabled).</summary>
        public bool ScopeReady => ScopeRenderer != null && Depth != null;

        private Mesh _mesh;
        private MaterialPropertyBlock _mpb;
        private MeshRenderer _renderer;
        private bool _counted;
        private bool _dirty = true;
        private Vector4 _pushedWeights, _pushedExposure;

        private static readonly int NightId = Shader.PropertyToID("_NightTex");
        private static readonly int NightAlphaId = Shader.PropertyToID("_NightAlpha");
        private static readonly int DuskId = Shader.PropertyToID("_DuskTex");
        private static readonly int DayId = Shader.PropertyToID("_DayTex");
        private static readonly int WeightsId = Shader.PropertyToID("_Weights");
        private static readonly int ExposureId = Shader.PropertyToID("_Exposure");
        private static readonly int RadiusId = Shader.PropertyToID("_Radius");
        private static readonly int DepthId = Shader.PropertyToID("_DepthTex");
        private static readonly int TowerNightId = Shader.PropertyToID("_TowerNight");
        private static readonly int TowerNightAlphaId = Shader.PropertyToID("_TowerNightAlpha");
        private static readonly int TowerDuskId = Shader.PropertyToID("_TowerDusk");
        private static readonly int TowerDayId = Shader.PropertyToID("_TowerDay");
        private static readonly int InsetRectId = Shader.PropertyToID("_InsetRect");
        private static readonly int InsetFadeId = Shader.PropertyToID("_InsetFadeDeg");
        private static readonly int InsetOnId = Shader.PropertyToID("_InsetOn");

        /// <summary>Night, dusk and day weights for a Sun altitude (degrees); they always sum to 1.</summary>
        public static Vector3 Weights(double sunAltDeg)
        {
            float alt = (float)sunAltDeg;
            float day = Mathf.Clamp01((alt - (DayFromDeg - FadeDeg)) / FadeDeg);
            float night = Mathf.Clamp01((NightBelowDeg + FadeDeg - alt) / FadeDeg);
            return new Vector3(night, 1f - day - night, day);
        }

        private void OnEnable()
        {
            if (_mesh == null)
            {
                _mesh = SphereMesh.Build(32, 64, "PanoramaSphere");
                _mesh.hideFlags = HideFlags.DontSave;
                _mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 1e6f); // drawn around any camera, never culled
            }
            GetComponent<MeshFilter>().sharedMesh = _mesh;
            _renderer = GetComponent<MeshRenderer>();
            if (ScopeRenderer != null)
            {
                var mf = ScopeRenderer.GetComponent<MeshFilter>();
                if (mf != null) mf.sharedMesh = _mesh;
                if (Depth == null) Debug.LogWarning("PanoramaRig: no Depth map, the telescope shows the roofline ring instead", this);
                ScopeRenderer.enabled = ScopeReady; // never a scope panorama without its depth (it would blur everything)
            }
            _counted = ScopeReady;
            if (_counted) ActiveCount++;
            _dirty = true;
            Apply(SunAltDeg());
        }

        private void OnDisable()
        {
            if (_counted) ActiveCount = Mathf.Max(0, ActiveCount - 1);
            _counted = false;
        }

        private void OnValidate() => _dirty = true;

        /// <summary>Re-send textures and weights on the next Apply (after changing a texture field from code).</summary>
        public void MarkDirty() => _dirty = true;

        private void LateUpdate()
        {
            var cam = Camera.main;
            if (cam != null) transform.SetPositionAndRotation(cam.transform.position, Quaternion.identity);
            Apply(SunAltDeg());
        }

        private double SunAltDeg()
        {
            var root = GameRoot.Instance;
            // LightAltDeg: the Sun's altitude, or lower in a deep solar eclipse (Core EclipseLight): totality looks like dusk.
            if (Application.isPlaying && root != null && root.Snapshot != null) return root.Snapshot.LightAltDeg;
            return PreviewSunAltDeg;
        }

        /// <summary>Sets the weights for sunAltDeg and pushes textures and weights to the renderer.</summary>
        public void Apply(double sunAltDeg)
        {
            var w = Weights(sunAltDeg);
            NightWeight = w.x; DuskWeight = w.y; DayWeight = w.z;
            var wv = new Vector4(w.x, w.y, w.z, 0f);
            var ev = new Vector4(Exposure.x, Exposure.y, Exposure.z, 0f);
            if (!_dirty && wv.Equals(_pushedWeights) && ev.Equals(_pushedExposure)) return; // nothing changed
            if (_renderer == null) _renderer = GetComponent<MeshRenderer>();
            var r = _renderer;
            if (_mpb == null) _mpb = new MaterialPropertyBlock();
            r.GetPropertyBlock(_mpb);
            if (Night != null) _mpb.SetTexture(NightId, Night);
            if (NightAlpha != null) _mpb.SetTexture(NightAlphaId, NightAlpha);
            if (Dusk != null) _mpb.SetTexture(DuskId, Dusk);
            if (Day != null) _mpb.SetTexture(DayId, Day);
            _mpb.SetVector(WeightsId, wv);
            _mpb.SetVector(ExposureId, ev);
            _mpb.SetFloat(RadiusId, Radius);
            r.SetPropertyBlock(_mpb);
            _pushedWeights = wv; _pushedExposure = ev; _dirty = false;

            if (FeatherRenderer != null)
            {
                FeatherRenderer.GetPropertyBlock(_mpb);
                if (Night != null) _mpb.SetTexture(NightId, Night);
                if (NightAlpha != null) _mpb.SetTexture(NightAlphaId, NightAlpha);
                if (Dusk != null) _mpb.SetTexture(DuskId, Dusk);
                if (Day != null) _mpb.SetTexture(DayId, Day);
                _mpb.SetVector(WeightsId, wv);
                _mpb.SetVector(ExposureId, ev);
                FeatherRenderer.SetPropertyBlock(_mpb);
            }

            if (ScopeRenderer == null) return;
            // The same textures and weights plus the telescope's extras (GetPropertyBlock refills the block).
            ScopeRenderer.GetPropertyBlock(_mpb);
            if (Night != null) _mpb.SetTexture(NightId, Night);
            if (NightAlpha != null) _mpb.SetTexture(NightAlphaId, NightAlpha);
            if (Dusk != null) _mpb.SetTexture(DuskId, Dusk);
            if (Day != null) _mpb.SetTexture(DayId, Day);
            _mpb.SetVector(WeightsId, wv);
            _mpb.SetVector(ExposureId, ev);
            _mpb.SetFloat(RadiusId, Radius);
            if (Depth != null) _mpb.SetTexture(DepthId, Depth); // without one the scope renderer is off (OnEnable)
            bool inset = TowerNight != null && TowerNightAlpha != null && TowerDusk != null && TowerDay != null;
            if (inset)
            {
                _mpb.SetTexture(TowerNightId, TowerNight);
                _mpb.SetTexture(TowerNightAlphaId, TowerNightAlpha);
                _mpb.SetTexture(TowerDuskId, TowerDusk);
                _mpb.SetTexture(TowerDayId, TowerDay);
            }
            _mpb.SetFloat(InsetOnId, inset ? 1f : 0f);
            _mpb.SetVector(InsetRectId, PanoramaMapping.TowerInsetDeg);
            _mpb.SetFloat(InsetFadeId, PanoramaMapping.InsetFadeDeg);
            ScopeRenderer.SetPropertyBlock(_mpb);
        }

        private void OnDestroy()
        {
            if (_mesh == null) return;
            if (Application.isPlaying) Destroy(_mesh); else DestroyImmediate(_mesh);
        }
    }
}
