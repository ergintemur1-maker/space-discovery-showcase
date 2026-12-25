using System;
using StarDiscovery.Core;
using StarDiscovery.Game.Sky;
using UnityEngine;

namespace StarDiscovery.Game.Telescope
{
    public enum TelescopeMode { NakedEye, Finder, Eyepiece }

    /// <summary>What one view shows: true field, aperture (for the limiting magnitude) and magnification.</summary>
    public readonly struct ViewOptics
    {
        public readonly TelescopeMode Mode;
        public readonly double FovDeg, ApertureMm, Magnification;

        public ViewOptics(TelescopeMode mode, double fovDeg, double apertureMm, double magnification)
        {
            Mode = mode; FovDeg = fovDeg; ApertureMm = apertureMm; Magnification = magnification;
        }

        /// <summary>HUD label, a few words: "Finder 5x", "Eyepiece 24x".</summary>
        public string Label => Mode == TelescopeMode.Finder ? "Finder " + Magnification.ToString("0") + "×"
            : Mode == TelescopeMode.Eyepiece ? "Eyepiece " + Magnification.ToString("0") + "×" : "";
    }

    /// <summary>
    /// The finder / eyepiece view: its own camera at the eye, with its own StarFieldRenderer and SolarSystemRenderer
    /// (so it never fights the naked-eye renderers over limit or FOV uniforms), a solar-filter dimmer and a circular
    /// field stop. The true field fills FieldFrac of the shorter screen side, so planets show at their true angular
    /// size times the magnification (relative to the eyepiece's apparent field). Seeing: the star shader widens each
    /// point to the seeing disc (seeing x magnification in apparent terms, since px per arcsec grows with
    /// magnification), planet limbs are softened by seeing / diameter, and the image wobbles by about a third of the
    /// seeing. Sun unsafe: the camera draws nothing (culling mask 0), so the view is black.
    /// Solar filter, by render queue: everything up to the stars and planet points (3000) is drawn, then the dimmer
    /// (DimmerQueue 3040) multiplies it by FilterTransmission, then the filtered Sun (SolarSystemRenderer.SunFilteredQueue
    /// 3045), then the roofs (panorama / roofline, 3050) which multiply their own colour by the global _ScopeFilterDim
    /// (FilterTransmission with the filter on, else 1) so a roof in front of the Sun covers it and stays as dim as the
    /// sky; the field stop (FieldStopQueue 4000) last.
    /// Culling: ViewLayers.ScopeMask: never the naked-eye panorama or the 3D foreground. Where the location has a
    /// panorama (PanoramaRig.ActiveCount &gt; 0) the telescope panorama (layer PanoramaScope) shows the real roofs,
    /// defocus-blurred per pixel by aperture / distance (_ScopeApertureM, set here; the shader reads the depth map),
    /// and the RooflineOnly ring is culled. Elsewhere the ring stands in for the roofs, its top edge softened by the
    /// defocus blur aperture / RoofDistanceM.
    /// Real optics (Plan 2b, Core TelescopeOptics):
    /// - Orientation: Mirrored flips the final image left-right, Rotated180 turns it upside down, by a flipped projection
    ///   (scale x by -1, and y too for 180 degrees) on the scope camera only. A mirror flips the triangle winding, so the
    ///   solar bodies (the only back-face-culled shader) cull front faces then (SolarSystemRenderer.SetOptics); the field
    ///   stop and dimmer draw in clip space (unflipped, centred) and the HUD is UI Toolkit (unflipped).
    /// - Focus: the blur diameter DefocusBlurArcsec(focus, magnification) turns stars into soft discs of that size with
    ///   the same light, blurs the Moon and planets (map footprint and limb) and adds to the panorama's blur
    ///   (_ScopeDefocusDeg) and the roofline's softness.
    /// - Airy disc: star cores never draw smaller than the Airy core (sigma AiryCoreSigma x the Airy radius in px); the first ring shows for stars brighter
    ///   than V 2 when the radius is at least AiryRingMinPx and the seeing FWHM is under twice the Airy diameter.
    /// - Colour fringe: FringeStrength of the gear (0 for a Newtonian) around the Moon's lit limb, planets brighter than
    ///   V 0 and stars brighter than V 1.
    /// </summary>
    public sealed class TelescopeView : MonoBehaviour
    {
        public const float FieldFrac = 0.94f;
        public const float NearClip = 10f;          // bodies sit at 100, the skyline at 60: depth precision for Saturn's ring
        public const float FarClip = 2000f;
        public const float FilterTransmission = (float)Core.Optics.SolarFilterTransmission; // what the dimmer leaves of everything but the Sun
        /// <summary>A point source (star, unresolved planet) is never drawn wider than this, pixels.</summary>
        public const float MaxPointPx = 6f;
        public const float WobbleFraction = 0.35f;  // image motion, fraction of the seeing FWHM
        /// <summary>Typical distance of the roofs (m) for the defocus blur of the roofline edge.</summary>
        public const double RoofDistanceM = 30.0;

        private static readonly int RooflineSoftId = Shader.PropertyToID("_RooflineSoftDeg");
        private static readonly int ScopeApertureId = Shader.PropertyToID("_ScopeApertureM");
        /// <summary>Global read by PanoramaScope: the eyepiece's defocus blur diameter, degrees (0 = in focus).</summary>
        public static readonly int ScopeDefocusId = Shader.PropertyToID("_ScopeDefocusDeg");
        /// <summary>The first Airy ring shows only once the Airy radius spans at least this many pixels.</summary>
        public const float AiryRingMinPx = 1.5f;
        /// <summary>
        /// Gaussian sigma of the star core's floor as a fraction of the Airy dark-ring radius: the Airy core's FWHM is
        /// 1.03 lambda/D against 1.22 lambda/D for the dark ring, so FWHM 0.84 x the radius, sigma 0.36 x (StarField.shader).
        /// </summary>
        public const float AiryCoreSigma = 0.36f;
        /// <summary>Global read by PanoramaScope / Roofline: FilterTransmission with the filter on, else 1 (0 = unset = 1).</summary>
        public static readonly int ScopeFilterDimId = Shader.PropertyToID("_ScopeFilterDim");
        /// <summary>Render queue of the solar-filter dimmer: after the stars (3000), before the filtered Sun (3045).</summary>
        public const int DimmerQueue = 3040;
        /// <summary>Render queue of the roofs in the telescope (Transparent+50: PanoramaScope, Roofline).</summary>
        public const int RoofQueue = 3050;
        /// <summary>Render queue of the circular field stop: last.</summary>
        public const int FieldStopQueue = 4000;

        /// <summary>The _ScopeFilterDim value for a filter state.</summary>
        public static float ScopeFilterDim(bool filterOn) => filterOn ? FilterTransmission : 1f;

        /// <summary>Angular blur (deg) of a roof RoofDistanceM away in a telescope focused at infinity: aperture / distance.</summary>
        public static float RooflineSoftDeg(double apertureMm) => (float)(apertureMm / 1000.0 / RoofDistanceM * 180.0 / Math.PI);

        [SerializeField] private Camera nakedCamera;
        [SerializeField] private Camera scopeCamera;
        [SerializeField] private StarFieldRenderer stars;
        [SerializeField] private SolarSystemRenderer solar;
        [SerializeField] private Renderer dimmer;
        [SerializeField] private Renderer fieldStop;
        [SerializeField] private GameObject[] nakedOnly = new GameObject[0];

        public Camera Camera => scopeCamera;
        /// <summary>The circular field stop overlay (its material is the EyepieceMask shader).</summary>
        public Renderer FieldStop => fieldStop;
        /// <summary>How much of the view shows inside the field stop (1 = all; ScopeApproach fades it in and out).</summary>
        public float Fade { get; private set; } = 1f;
        public StarFieldRenderer Stars => stars;
        public SolarSystemRenderer Solar => solar;
        public bool Active { get; private set; }
        public bool Black { get; private set; }
        public bool WobbleEnabled { get; set; } = true;
        public float PxPerArcsec { get; private set; }
        /// <summary>How the last Apply turned the image (Upright = as the naked eye).</summary>
        public ImageOrientation Orientation { get; private set; } = ImageOrientation.Upright;
        /// <summary>Defocus blur diameter of the last Apply, arcsec on the sky (0 in focus).</summary>
        public float FocusBlurArcsec { get; private set; }
        /// <summary>Airy dark-ring radius of the last Apply, px.</summary>
        public float AiryPx { get; private set; }
        /// <summary>The first Airy ring is drawn (bright stars) in the last Apply.</summary>
        public bool AiryRingOn { get; private set; }
        /// <summary>Colour fringe strength of the last Apply.</summary>
        public float FringeStrength { get; private set; }

        /// <summary>The projection flip for an orientation: x mirrored, and y as well for a 180 degree turn.</summary>
        public static Matrix4x4 OrientationFlip(ImageOrientation o) =>
            o == ImageOrientation.Mirrored ? Matrix4x4.Scale(new Vector3(-1f, 1f, 1f))
            : o == ImageOrientation.Rotated180 ? Matrix4x4.Scale(new Vector3(-1f, -1f, 1f)) : Matrix4x4.identity;

        /// <summary>The first Airy ring: radius at least AiryRingMinPx and seeing FWHM under twice the Airy diameter.</summary>
        public static bool ShowsAiryRing(double apertureMm, float pxPerArcsec, double seeingArcsec)
        {
            double r = TelescopeOptics.AiryRadiusArcsec(apertureMm);
            return r * pxPerArcsec >= AiryRingMinPx && seeingArcsec < 2.0 * (2.0 * r);
        }

        private StarCatalog _builtFor;

        public void Configure(Camera naked, Camera scope, StarFieldRenderer s, SolarSystemRenderer so, Renderer dim, Renderer stop, GameObject[] nakedObjects)
        {
            nakedCamera = naked; scopeCamera = scope; stars = s; solar = so; dimmer = dim; fieldStop = stop; nakedOnly = nakedObjects;
        }

        /// <summary>Switches between the telescope camera (with its renderers) and the naked-eye camera.</summary>
        public void SetActive(bool on)
        {
            Active = on;
            if (scopeCamera != null) scopeCamera.gameObject.SetActive(on);
            if (stars != null) stars.gameObject.SetActive(on);
            if (solar != null) solar.gameObject.SetActive(on);
            if (nakedCamera != null) nakedCamera.enabled = !on;
            foreach (var g in nakedOnly) if (g != null) g.SetActive(!on);
            if (!on)
            {
                SetFade(1f);
                Shader.SetGlobalFloat(MilkyWayRenderer.DimMagId, 0f);
                Shader.SetGlobalFloat(MilkyWayRenderer.MinLodId, 0f);
                Shader.SetGlobalFloat(ScopeFilterDimId, 1f);
                Shader.SetGlobalFloat(ScopeDefocusId, 0f);
                if (scopeCamera != null) scopeCamera.ResetProjectionMatrix();
                Orientation = ImageOrientation.Upright;
            }
        }

        private static readonly int InsideId = Shader.PropertyToID("_Inside");
        private MaterialPropertyBlock _fadeBlock;

        /// <summary>
        /// Darkens the whole view to f (0 = black, 1 = as is) through the field stop's inside factor; at 1 the field
        /// stop draws from its own material again.
        /// </summary>
        public void SetFade(float f)
        {
            Fade = Mathf.Clamp01(f);
            if (fieldStop == null) return;
            if (Fade >= 1f) { fieldStop.SetPropertyBlock(null); return; }
            if (_fadeBlock == null) _fadeBlock = new MaterialPropertyBlock();
            _fadeBlock.SetFloat(InsideId, Fade);
            fieldStop.SetPropertyBlock(_fadeBlock);
        }

        /// <summary>Camera vertical FOV that makes the true field fill FieldFrac of the shorter screen side.</summary>
        public static float VerticalFovFor(double fieldDeg, float aspect)
        {
            double half = Math.Tan(fieldDeg / FieldFrac * Math.PI / 360.0);
            if (aspect < 1f) half /= aspect; // portrait: the width is the shorter side
            return (float)(2.0 * Math.Atan(half) * 180.0 / Math.PI);
        }

        /// <summary>
        /// Draws the view for aim. orientation, focusPos (TelescopeOptics focus position, 0 = sharp) and fringe
        /// (TelescopeOptics.FringeStrength of the gear) are the real-telescope effects; their defaults are an ideal
        /// upright, focused, colour-free view.
        /// </summary>
        public void Apply(SkySnapshot s, StarCatalog catalog, double jdUt, Horizontal aim, ViewOptics optics, double limitMag,
            bool filterOn, bool sunBlocked, ImageOrientation orientation = ImageOrientation.Upright, double focusPos = 0.0,
            double fringe = 0.0)
        {
            var loc = s.Location;
            if (_builtFor != catalog) { stars.Build(catalog); _builtFor = catalog; }

            var cam = scopeCamera;
            Vector3 eye = nakedCamera != null ? nakedCamera.transform.position : cam.transform.position;
            cam.nearClipPlane = NearClip;
            cam.farClipPlane = FarClip;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Color.black;
            float vfov = VerticalFovFor(optics.FovDeg, cam.aspect);
            cam.fieldOfView = vfov;
            // The real telescope turns the image: flip the projection (the camera still points along the aim).
            Orientation = orientation;
            cam.ResetProjectionMatrix();
            if (orientation != ImageOrientation.Upright) cam.projectionMatrix = OrientationFlip(orientation) * cam.projectionMatrix;

            // Aim is fixed in alt/az (no tracking); seeing moves the image a little.
            var rot = Quaternion.Euler(-(float)aim.AltDeg, (float)aim.AzDeg, 0f);
            if (WobbleEnabled)
            {
                float t = Time.realtimeSinceStartup;
                float amp = WobbleFraction * (float)loc.SeeingArcsec / 3600f;
                float wx = amp * (0.6f * Mathf.Sin(t * 8.2f) + 0.4f * Mathf.Sin(t * 13.7f + 1.3f));
                float wy = amp * (0.6f * Mathf.Sin(t * 9.1f + 2.1f) + 0.4f * Mathf.Sin(t * 15.3f + 0.4f));
                rot *= Quaternion.Euler(wy, wx, 0f);
            }
            cam.transform.SetPositionAndRotation(eye, rot);

            Black = sunBlocked;
            bool panorama = StarDiscovery.Game.Locations.PanoramaRig.ActiveCount > 0;
            cam.cullingMask = sunBlocked ? 0 : StarDiscovery.Game.Locations.ViewLayers.ScopeMask(panorama);
            PxPerArcsec = cam.pixelHeight / (vfov * 3600f);
            FocusBlurArcsec = (float)TelescopeOptics.DefocusBlurArcsec(focusPos, optics.Magnification);
            AiryPx = (float)TelescopeOptics.AiryRadiusArcsec(optics.ApertureMm) * PxPerArcsec;
            AiryRingOn = ShowsAiryRing(optics.ApertureMm, PxPerArcsec, loc.SeeingArcsec);
            FringeStrength = (float)Math.Max(0.0, fringe);
            float defocusDeg = FocusBlurArcsec / 3600f;
            Shader.SetGlobalFloat(RooflineSoftId, RooflineSoftDeg(optics.ApertureMm) + defocusDeg);
            Shader.SetGlobalFloat(ScopeApertureId, (float)(optics.ApertureMm / 1000.0));
            Shader.SetGlobalFloat(ScopeFilterDimId, ScopeFilterDim(filterOn));
            Shader.SetGlobalFloat(ScopeDefocusId, defocusDeg);

            stars.Orient(jdUt, loc);
            stars.ApplyVariables(s);
            stars.SetSeeing(loc.SeeingArcsec);
            stars.SetExtinction(loc);
            stars.SetFov(vfov);
            stars.SetLimitingMagnitude(limitMag);
            stars.SetMaxPointPx(MaxPointPx);
            stars.SetOptics(FocusBlurArcsec * PxPerArcsec, AiryPx, AiryRingOn, FringeStrength);
            stars.UpdateFaint(cam, 0); // Tycho-2 tiles in the field, layers the limit reaches
            // Extended glow (the Milky Way) through the eyepiece: same contrast, dimmer per unit area.
            Shader.SetGlobalFloat(MilkyWayRenderer.DimMagId, (float)Core.SkyBrightness.TelescopeDimMag(optics.ApertureMm, optics.Magnification));
            Shader.SetGlobalFloat(MilkyWayRenderer.MinLodId, MilkyWayRenderer.ScopeMinLod);
            solar.SetTelescope(PxPerArcsec, loc.SeeingArcsec, MaxPointPx);
            solar.SetOptics(FocusBlurArcsec, AiryPx, AiryRingOn, FringeStrength, orientation == ImageOrientation.Mirrored);
            solar.SetSolarFilter(filterOn);
            solar.Apply(s, jdUt, eye, limitMag, vfov, stars.transform.rotation);
            EnsureQuad(dimmer);
            EnsureQuad(fieldStop);
            if (dimmer != null) dimmer.enabled = filterOn;
            if (fieldStop != null) fieldStop.enabled = true;
        }

        private static Mesh _quad;

        private static void EnsureQuad(Renderer r)
        {
            if (r == null) return;
            var mf = r.GetComponent<MeshFilter>();
            if (mf == null || mf.sharedMesh != null) return;
            if (_quad == null) _quad = OverlayQuad();
            mf.sharedMesh = _quad;
        }

        /// <summary>Full-screen quad for the EyepieceMask shader (the shader ignores the transform; bounds stay huge).</summary>
        public static Mesh OverlayQuad()
        {
            var m = new Mesh { name = "EyepieceOverlay" };
            m.vertices = new[] { new Vector3(-0.5f, -0.5f, 0f), new Vector3(0.5f, -0.5f, 0f), new Vector3(0.5f, 0.5f, 0f), new Vector3(-0.5f, 0.5f, 0f) };
            m.triangles = new[] { 0, 2, 1, 0, 3, 2 };
            m.bounds = new Bounds(Vector3.zero, Vector3.one * 1e6f);
            return m;
        }
    }
}
