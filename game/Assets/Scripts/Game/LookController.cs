using StarDiscovery.Core;
using UnityEngine;
using UnityEngine.InputSystem;

namespace StarDiscovery.Game
{
    /// <summary>
    /// Naked-eye 360 degree look: right-mouse drag or arrow keys. Yaw = azimuth (0 = North, 90 = East, wraps),
    /// pitch = altitude (-45 to 90: low enough to look down at the telescope beside you). FOV 60 degrees.
    /// The telescope's own aim has its own, higher limit (TelescopeController.MinAimAltDeg).
    /// Only the rotation is set here: the position is the standing eye, which ScopeApproach moves while the player
    /// walks up to the telescope (the look is off then).
    /// </summary>
    [RequireComponent(typeof(Camera))]
    public sealed class LookController : MonoBehaviour
    {
        public const float MinPitch = -45f;
        public const float MaxPitch = 90f;
        public const float DefaultFov = 60f;

        [SerializeField] private float yawDeg = 180f;  // start facing south
        [SerializeField] private float pitchDeg = 30f;
        [SerializeField] private float mouseDegPerPixel = 0.12f;
        [SerializeField] private float keyDegPerSecond = 60f;

        private Camera _cam;

        public Camera Camera => _cam != null ? _cam : (_cam = GetComponent<Camera>());

        /// <summary>alt = pitch, az = yaw.</summary>
        public Horizontal CurrentAim => new Horizontal(pitchDeg, yawDeg);

        private void Awake()
        {
            Camera.fieldOfView = DefaultFov;
            // Set by code, not only in the saved scene: the naked eye never draws the telescope-only layers.
            Camera.cullingMask = Locations.ViewLayers.NakedMask;
            ApplyRotation();
        }

        private void Update()
        {
            if (UI.UiScreens.AnyOpen) return; // a screen is open
            float dYaw = 0f, dPitch = 0f;
            // Drag speed scales with FOV so a zoomed view (telescope) does not whip around.
            float fovScale = Camera.fieldOfView / DefaultFov;
            var mouse = Mouse.current;
            if (GameControls.LookDrag.Held(mouse))
            {
                Vector2 d = mouse.delta.ReadValue();
                dYaw += d.x * mouseDegPerPixel * fovScale;
                dPitch += d.y * mouseDegPerPixel * fovScale;
            }
            var kb = Keyboard.current;
            if (kb != null)
            {
                float step = keyDegPerSecond * fovScale * Time.unscaledDeltaTime;
                if (GameControls.Arrows.Held(kb, 0)) dYaw -= step;
                if (GameControls.Arrows.Held(kb, 1)) dYaw += step;
                if (GameControls.Arrows.Held(kb, 2)) dPitch += step;
                if (GameControls.Arrows.Held(kb, 3)) dPitch -= step;
            }
            if (dYaw != 0f || dPitch != 0f) SetAim(new Horizontal(pitchDeg + dPitch, yawDeg + dYaw));
        }

        /// <summary>Points the view; altitude is clamped to MinPitch..MaxPitch (-45..90), azimuth wrapped to 0..360.</summary>
        public void SetAim(Horizontal aim)
        {
            pitchDeg = Mathf.Clamp((float)aim.AltDeg, MinPitch, MaxPitch);
            yawDeg = (float)Coords.Norm360(aim.AzDeg);
            ApplyRotation();
        }

        /// <summary>The camera rotation that looks toward aim (alt = pitch, az = yaw; no roll).</summary>
        public static Quaternion RotationFor(Horizontal aim) =>
            // Unity: rotation about +Y takes +Z (North) toward +X (East); negative X tilt looks up.
            Quaternion.Euler(-(float)aim.AltDeg, (float)aim.AzDeg, 0f);

        /// <summary>Puts the camera back on the current look (after ScopeApproach moved it).</summary>
        public void ApplyRotation() => transform.rotation = RotationFor(CurrentAim);
    }
}
