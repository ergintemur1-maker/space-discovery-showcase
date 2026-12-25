using StarDiscovery.Core;
using StarDiscovery.Game.Locations;
using UnityEngine;
using UnityEngine.Rendering;

namespace StarDiscovery.Game.Telescope
{
    /// <summary>
    /// What the telescope's metal reflects: a realtime reflection probe around the rig that sees what the eye sees
    /// there, the street panorama (with PanoramaRig's own night/dusk/day weights and exposure) and the sky (dome,
    /// Sun, Moon, stars), never the foreground or the rig itself. Steel, aluminium and chrome are metallic in URP, so
    /// their whole colour is reflection; with nothing but Unity's default skybox (or nothing at all at night, where
    /// StreetLighting turns the skybox reflection off) they rendered near-black. Fed by the panorama, a leg reflects
    /// the lit cobbles and facades by day and the lamps and dark street at night, as in the Cycles renders.
    /// - Box: around the rig, from <see cref="FloorClearance"/> above the ground up, so the probe lights the telescope
    ///   only. URP's Forward+ picks probes per pixel by box, whatever a renderer's probe setting says: the foreground
    ///   cobbles (y 0.012, their night bake already holds every reflection) and the bench stay outside it.
    /// - Re-rendered (128 px) when the Sun has moved RefreshDeg in altitude, the panorama exposure changed or the rig
    ///   moved, at most once per <see cref="MinRealSeconds"/> of real time (at 600x the Sun moves 0.5 deg every 0.2 s;
    ///   the reflection of a sky that changes that fast does not need more), and never while the naked-eye camera is
    ///   off (telescope view: the scope's own overlays would end up in it); a skipped render waits for the naked eye.
    /// - Time slicing <see cref="Slicing"/> = AllFacesAtOnce: the six faces are drawn in the frame the render is asked
    ///   for (one instant: no seam between faces when the Sun or the exposure moves fast, and the telescope-view check
    ///   above holds for every face), and only the roughness convolution (the mip chain) is spread over the next
    ///   8 frames; Unity keeps showing the previous cube until the new one is done. IndividualFaces would spread the
    ///   faces themselves over 14 frames, so a switch to the telescope view mid-render could capture its overlays.
    /// - Where the location has no panorama (Alqueva's graybox), the probe also sees a capture-only ground
    ///   (<see cref="Ground"/>, see <see cref="GroundRadiance"/>): the graybox's own ground is a dark placeholder that
    ///   made the metal near-black by day. That disc is drawn by this probe's own captures only, never by a camera.
    /// - Needs realtime reflection probes on in the quality level (SceneSetup.SetupTelescopeReflections sets it).
    /// - Edit mode: ReflectionProbe.RenderProbe does nothing outside Play; tools and tests that render the real look
    ///   call <see cref="CaptureImmediate"/> (the same view, drawn now into a custom cube).
    /// </summary>
    [ExecuteAlways]
    [RequireComponent(typeof(ReflectionProbe))]
    public sealed class TelescopeReflections : MonoBehaviour
    {
        public const int Resolution = 128;
        /// <summary>Light altitude change (deg, SkySnapshot.LightAltDeg) that re-renders the probe (at 1x game speed: every 2 minutes; faster as an eclipse deepens).</summary>
        public const float RefreshDeg = 0.5f;
        /// <summary>Real seconds between two renders at least, whatever the game speed.</summary>
        public const float MinRealSeconds = 1f;
        public const ReflectionProbeTimeSlicingMode Slicing = ReflectionProbeTimeSlicingMode.AllFacesAtOnce;
        /// <summary>Probe centre height above the rig root (the ground at the stand): about the tripod head.</summary>
        public const float CaptureHeight = 1.3f;
        /// <summary>Box bottom above the ground: the cobble disc (y 0.012) stays outside, the rubber feet half in.</summary>
        public const float FloorClearance = 0.04f;
        /// <summary>Box size: both scopes at every aim (feet 0.5 m out, tube swings ~0.8 m, top ~2.3 m) fit.</summary>
        public static readonly Vector3 BoxSize = new Vector3(1.9f, 2.6f, 1.9f);
        public const float BlendDistance = 0.01f;

        /// <summary>Capture-only ground disc: radius (m) and height above the rig root (over the graybox ground).</summary>
        public const float GroundRadius = 500f;
        public const float GroundLift = 0.03f;
        public const string GroundName = "ProbeGround";

        // Linear radiance of the capture-only ground. Day and dusk: the mean of what this probe sees below the horizon
        // in the street (its panorama's ground: cobbles and lower facades), measured in the same captures at Sun +20.4
        // and -5.9 (2026-12-16 11:05, 2026-12-15 18:07), day made neutral grey (Alqueva is not cobbles; same
        // luminance), dusk kept bluish (the dusk sky's light). Night: a starlit field, dark but not black (the street's
        // night ground is lamp-lit, ~20x brighter; Alqueva is a dark-sky site).
        public static readonly Color DayGround = new Color(0.1925f, 0.1925f, 0.1925f);
        public static readonly Color DuskGround = new Color(0.0380f, 0.0393f, 0.0660f);
        public static readonly Color NightGround = new Color(0.0100f, 0.0110f, 0.0135f);

        /// <summary>Layers the probe sees: the sky (Default) and the naked-eye panorama. Not Foreground (the rig, the cobbles).</summary>
        public static int CaptureMask => (1 << 0) | ViewLayers.Bit(ViewLayers.Panorama);

        public PanoramaRig Panorama;
        public LookController Look;
        [Tooltip("Capture-only ground (locations without a panorama): enabled only while this probe captures.")]
        public MeshRenderer Ground;

        public int RenderCount { get; private set; }
        public float RenderedSunAltDeg { get; private set; } = float.NaN;
        public Color RenderedGround { get; private set; }

        private ReflectionProbe _probe;
        private Vector3 _renderedPos;
        private float _renderedExposure = float.NaN;
        private float _renderedReal = float.NegativeInfinity;
        private int _renderId = -1;
        private bool _pending = true;
        private Mesh _groundMesh;
        private MaterialPropertyBlock _mpb;
        private RenderTexture _immediate;
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

        public ReflectionProbe Probe => _probe != null ? _probe : (_probe = GetComponent<ReflectionProbe>());

        /// <summary>Probe settings (also run on enable, so a saved scene with older values is corrected).</summary>
        public void Configure()
        {
            var p = Probe;
            p.mode = ReflectionProbeMode.Realtime;
            p.refreshMode = ReflectionProbeRefreshMode.ViaScripting;
            p.timeSlicingMode = Slicing;
            p.resolution = Resolution;
            p.hdr = true;
            p.boxProjection = false;
            p.blendDistance = BlendDistance;
            p.importance = 1;
            p.intensity = 1f;
            p.cullingMask = CaptureMask;
            p.clearFlags = ReflectionProbeClearFlags.SolidColor;
            p.backgroundColor = Color.black; // the sky dome covers every direction; never Unity's default skybox
            p.nearClipPlane = 0.05f;
            p.farClipPlane = 1000f;           // the sky dome is drawn at 950 m
            p.shadowDistance = 0f;            // panorama and sky are unlit
            transform.localPosition = new Vector3(0f, CaptureHeight, 0f);
            transform.localRotation = Quaternion.identity;
            p.size = BoxSize;
            p.center = new Vector3(0f, FloorClearance + BoxSize.y * 0.5f - CaptureHeight, 0f);
        }

        private void OnEnable()
        {
            Configure();
            SetUpGround();
            RenderPipelineManager.beginCameraRendering += OnBeginCamera;
            RenderPipelineManager.endCameraRendering += OnEndCamera;
            _pending = true;
            RefreshIfNeeded();
        }

        private void OnDisable()
        {
            RenderPipelineManager.beginCameraRendering -= OnBeginCamera;
            RenderPipelineManager.endCameraRendering -= OnEndCamera;
            if (Ground != null)
            {
                Ground.enabled = false;
                var mf = Ground.GetComponent<MeshFilter>();
                if (mf != null && mf.sharedMesh == _groundMesh) mf.sharedMesh = null;
            }
            Release(ref _groundMesh);
            if (_immediate != null) { _immediate.Release(); Release(ref _immediate); }
        }

        private static void Release<T>(ref T o) where T : Object
        {
            if (o == null) return;
            if (Application.isPlaying) Destroy(o); else DestroyImmediate(o);
            o = null;
        }

        private void LateUpdate() => RefreshIfNeeded();

        /// <summary>True when a probe rendered at renderedAlt should be rendered again for sunAlt.</summary>
        public static bool SunMovedEnough(float renderedAlt, float sunAlt) =>
            float.IsNaN(renderedAlt) || Mathf.Abs(sunAlt - renderedAlt) >= RefreshDeg;

        /// <summary>
        /// The capture-only ground's linear radiance for a Sun altitude: day, dusk and night blended with the
        /// panorama's own weights (PanoramaRig.Weights), so it changes with the light exactly when a street would.
        /// </summary>
        public static Color GroundRadiance(double sunAltDeg)
        {
            var w = PanoramaRig.Weights(sunAltDeg);
            return NightGround * w.x + DuskGround * w.y + DayGround * w.z;
        }

        /// <summary>
        /// The Sun altitude whose light the probe captures for snapshot s: LightAltDeg (the real altitude, or lower in a
        /// deep solar eclipse, as the panorama and the sky are lit), so the metal darkens with the street in totality.
        /// </summary>
        public static float LightAltDeg(SkySnapshot s) => (float)s.LightAltDeg;

        private float SunAltDeg()
        {
            var root = GameRoot.Instance;
            if (Application.isPlaying && root != null && root.Snapshot != null) return LightAltDeg(root.Snapshot);
            return Panorama != null ? Panorama.PreviewSunAltDeg : -20f;
        }

        private float ExposureSum() => Panorama != null ? Panorama.Exposure.x + Panorama.Exposure.y + Panorama.Exposure.z : 0f;

        public void RefreshIfNeeded() => Tick(SunAltDeg(), ExposureSum(), Time.realtimeSinceStartup);

        /// <summary>
        /// The refresh rule (public for tests): renders when the Sun, the exposure or the rig moved (or a render is
        /// pending), unless the telescope view is on, less than MinRealSeconds of real time passed since the last
        /// render, or the last render's convolution is still running. Returns true when it rendered.
        /// </summary>
        public bool Tick(float sunAltDeg, float exposure, float realTime)
        {
            if (!_pending && !SunMovedEnough(RenderedSunAltDeg, sunAltDeg) && exposure == _renderedExposure
                && (transform.position - _renderedPos).sqrMagnitude < 1e-4f) return false;
            if (Look != null && !Look.Camera.isActiveAndEnabled) { _pending = true; return false; } // telescope view
            if (realTime - _renderedReal < MinRealSeconds) return false; // still wanted: asked again next frame
            if (_renderId >= 0 && !Probe.IsFinishedRendering(_renderId)) return false;
            Render(sunAltDeg, exposure, realTime);
            return true;
        }

        /// <summary>Renders the probe now (the six faces in this frame's render), whatever the rule says.</summary>
        public int Render() => Render(SunAltDeg(), ExposureSum(), Time.realtimeSinceStartup);

        private int Render(float alt, float exposure, float realTime)
        {
            _pending = false;
            RenderedSunAltDeg = alt;
            _renderedExposure = exposure;
            _renderedPos = transform.position;
            _renderedReal = realTime;
            RenderCount++;
            SetGroundRadiance(alt);
            _renderId = Probe.RenderProbe(); // -1 outside Play
            return _renderId;
        }

        /// <summary>
        /// Edit mode (screenshots, tests): draws what the probe would capture for that Sun altitude now, into a cube
        /// of its own, and makes the probe use it (mode Custom; Configure, on the next enable, sets Realtime again).
        /// Mips are box-filtered, not the GGX convolution Play uses: rough metal is a little sharper than in Play.
        /// The caller reopens the scene afterwards if it must stay unchanged.
        /// </summary>
        public void CaptureImmediate(double sunAltDeg)
        {
            var p = Probe;
            if (_immediate == null)
            {
                _immediate = new RenderTexture(Resolution, Resolution, 24, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear)
                { dimension = TextureDimension.Cube, useMipMap = true, autoGenerateMips = true, hideFlags = HideFlags.DontSave, name = "TelescopeReflections (immediate)" };
                _immediate.Create();
            }
            var go = new GameObject("TelescopeReflections capture") { hideFlags = HideFlags.HideAndDontSave };
            try
            {
                var cam = go.AddComponent<Camera>();
                cam.enabled = false;
                go.transform.position = transform.position;
                cam.cullingMask = p.cullingMask;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = p.backgroundColor;
                cam.nearClipPlane = p.nearClipPlane;
                cam.farClipPlane = p.farClipPlane;
                SetGroundRadiance((float)sunAltDeg);
                if (Ground != null) Ground.enabled = true;
                cam.RenderToCubemap(_immediate, 63);
            }
            finally
            {
                if (Ground != null) Ground.enabled = false;
                DestroyImmediate(go);
            }
            RenderedSunAltDeg = (float)sunAltDeg;
            p.mode = ReflectionProbeMode.Custom;
            p.customBakedTexture = _immediate;
        }

        // ---------------- capture-only ground ----------------

        private void SetUpGround()
        {
            if (Ground == null) return;
            Ground.enabled = false; // drawn by this probe's captures only
            if (_groundMesh == null)
            {
                _groundMesh = BuildGroundDisc();
                _groundMesh.hideFlags = HideFlags.DontSave;
            }
            var mf = Ground.GetComponent<MeshFilter>();
            if (mf != null) mf.sharedMesh = _groundMesh;
            Ground.transform.localScale = Vector3.one;
            Ground.shadowCastingMode = ShadowCastingMode.Off;
            Ground.receiveShadows = false;
            PlaceGround();
        }

        /// <summary>The disc under the probe, GroundLift above the rig root (the ground at the stand).</summary>
        private void PlaceGround()
        {
            Vector3 c = transform.position;
            Ground.transform.SetPositionAndRotation(new Vector3(c.x, c.y - CaptureHeight + GroundLift, c.z), Quaternion.identity);
        }

        private void SetGroundRadiance(float sunAltDeg)
        {
            RenderedGround = GroundRadiance(sunAltDeg);
            if (Ground == null) return;
            PlaceGround();
            if (_mpb == null) _mpb = new MaterialPropertyBlock();
            Ground.GetPropertyBlock(_mpb);
            _mpb.SetColor(BaseColorId, RenderedGround.gamma); // URP Unlit's _BaseColor is an sRGB colour
            Ground.SetPropertyBlock(_mpb);
        }

        /// <summary>True for a reflection-probe camera drawing this probe (at its centre); never for a game camera.</summary>
        public static bool IsOwnCapture(Camera cam, Vector3 probeCentre) =>
            cam != null && cam.cameraType == CameraType.Reflection && (cam.transform.position - probeCentre).sqrMagnitude < 1e-4f;

        private void OnBeginCamera(ScriptableRenderContext ctx, Camera cam)
        {
            if (Ground != null && IsOwnCapture(cam, transform.position)) Ground.enabled = true;
        }

        private void OnEndCamera(ScriptableRenderContext ctx, Camera cam)
        {
            if (Ground != null && IsOwnCapture(cam, transform.position)) Ground.enabled = false;
        }

        /// <summary>A flat upward disc of <see cref="GroundRadius"/> around the origin (local space).</summary>
        public static Mesh BuildGroundDisc()
        {
            const int seg = 64;
            var v = new Vector3[seg + 1];
            var n = new Vector3[seg + 1];
            v[0] = Vector3.zero; n[0] = Vector3.up;
            for (int s = 0; s < seg; s++)
            {
                float a = 2f * Mathf.PI * s / seg;
                v[s + 1] = new Vector3(GroundRadius * Mathf.Sin(a), 0f, GroundRadius * Mathf.Cos(a));
                n[s + 1] = Vector3.up;
            }
            var t = new int[seg * 3];
            for (int s = 0; s < seg; s++)
            {
                // clockwise seen from above (Unity front faces)
                t[s * 3] = 0; t[s * 3 + 1] = s + 1; t[s * 3 + 2] = (s + 1) % seg + 1;
            }
            var m = new Mesh { name = GroundName + "Disc", vertices = v, normals = n, triangles = t };
            m.RecalculateBounds();
            return m;
        }
    }
}
