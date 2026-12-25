using StarDiscovery.Game.Locations;
using UnityEngine;

namespace StarDiscovery.Game.Telescope
{
    /// <summary>
    /// Walking up to the telescope and looking through it (Plan 3 Task 8): the naked-eye camera moves from the standing
    /// eye to the eye point of the 3D telescope (TelescopeRig.EyePoint: just above the eyepiece on its axis, or just
    /// behind the finder), bending down as a person would, then a dark vignette closes to the eyepiece circle and the
    /// scope view fades in. Leaving runs it backwards. Nothing here changes what the telescope does: aim, focus and
    /// logging stay with the TelescopeController, which switches its mode at the dark moment (Switch).
    /// Approach (Duration = ApproachSeconds, longer when the tube still has to turn: the turn ends before the vignette):
    /// - the camera rides PathPoint over [0, Arrive = Duration - FadeInSeconds], ease in-out: around the tripod's
    ///   vertical axis from the standing eye to the eye point (bearing, distance and height blended over the first
    ///   PolarShare), lifted along the way the head comes in (the eyepiece axis), so it ends by lowering onto the
    ///   eyepiece; it turns to look down the eyepiece over the first TurnShare;
    /// - over the last CloseSeconds of the move the vignette (the field stop's EyepieceMask shader on a full-screen
    ///   quad, Foreground layer: the naked camera only) closes from the screen corners to the eyepiece circle
    ///   (TelescopeView.FieldFrac), darkening inside at the very end (VignetteAt);
    /// - at Arrive the controller switches to the scope view (the camera goes back to the standing eye, where the scope
    ///   view is drawn from) and the view fades in over FadeInSeconds (TelescopeView.SetFade).
    /// Leaving (LeaveSeconds): the scope view fades out (LeaveFadeSeconds), the controller switches to the naked eye with
    /// the camera at the eye point, then the camera rises back to the standing eye over the rest, turning to the look the
    /// controller gave it (the telescope's aim, as before this task), while the vignette opens (LeaveOpenSeconds).
    /// Skip: jumps to the end of the move. The camera's near clip is NearClipM while it moves (the eye comes within a
    /// few cm of the eyepiece), else the scene's own.
    /// </summary>
    public sealed class ScopeApproach : MonoBehaviour
    {
        public enum Phase { Standing, Approaching, AtScope, Leaving }

        public const float ApproachSeconds = 1.4f;
        /// <summary>The vignette closes over the last this-many seconds of the move.</summary>
        public const float CloseSeconds = 0.4f;
        /// <summary>After the move the scope view fades in over this long.</summary>
        public const float FadeInSeconds = 0.25f;
        public const float LeaveSeconds = 0.8f;
        public const float LeaveFadeSeconds = 0.2f;
        public const float LeaveOpenSeconds = 0.4f;
        /// <summary>The tube's turn ends this long before the vignette starts.</summary>
        public const float TurnMarginSeconds = 0.1f;
        /// <summary>The tube counts as there within this angle (deg).</summary>
        public const float TurnToleranceDeg = 0.3f;
        /// <summary>Scale (m) of the lift along the way the head comes in (peaks at about 0.58 x this).</summary>
        public const float LiftM = 0.4f;
        /// <summary>Share of the move over which bearing, distance and height reach the eye point's.</summary>
        public const float PolarShare = 0.75f;
        /// <summary>Share of the move over which the view turns to look into the eyepiece.</summary>
        public const float TurnShare = 0.7f;
        public const float NearClipM = 0.01f;
        /// <summary>Vignette edge softness (fraction of its radius) closed on the eyepiece (the field stop's own is 0.025).</summary>
        public const float ClosedSoft = 0.04f;
        /// <summary>The open vignette's outer edge, times its inner edge (which starts at the screen corners).</summary>
        public const float OpenSpread = 1.6f;

        private static readonly int InsideId = Shader.PropertyToID("_Inside");
        private static readonly int OutsideId = Shader.PropertyToID("_Outside");
        private static readonly int CircleId = Shader.PropertyToID("_CircleFrac");
        private static readonly int SoftId = Shader.PropertyToID("_Soft");

        [SerializeField] private TelescopeController controller;
        [SerializeField] private LookController look;
        [SerializeField] private TelescopeRig rig;
        [SerializeField] private TelescopeView view;

        public Phase State { get; private set; } = Phase.Standing;
        public bool Moving => State == Phase.Approaching || State == Phase.Leaving;
        /// <summary>The view being walked to (Finder or Eyepiece) or, leaving, NakedEye.</summary>
        public TelescopeMode Target { get; private set; } = TelescopeMode.NakedEye;
        public float Duration { get; private set; }
        public float Elapsed { get; private set; }
        /// <summary>Where the camera stands when not at the telescope (where the approach started).</summary>
        public Vector3 StandingEye { get; private set; }
        /// <summary>The vignette as drawn now: on, circle diameter (fraction of the shorter side), inside factor, softness.</summary>
        public bool VignetteOn { get; private set; }
        public float VignetteCircle { get; private set; }
        public float VignetteInside { get; private set; } = 1f;
        public float VignetteSoft { get; private set; }
        /// <summary>How far the vignette has closed (0 open, 1 on the eyepiece circle).</summary>
        public float VignetteClosing { get; private set; }
        /// <summary>True while this calls the controller's SetMode (the controller then leaves the move alone).</summary>
        public bool Switching { get; private set; }
        public TelescopeRig Rig => rig;

        private Quaternion _standRot;
        private Vector3 _pivot, _eye, _fwd, _out;
        private float _near = -1f;
        private bool _switched, _fromFinder;
        private MeshRenderer _vignette;
        private Material _vigMat;

        public void Configure(TelescopeController c, LookController l, TelescopeRig r, TelescopeView v)
        {
            controller = c; look = l; rig = r; view = v;
        }

        // ---- the path (pure) ----

        /// <summary>Smoothstep 0..1.</summary>
        public static float Ease(float x) { x = Mathf.Clamp01(x); return x * x * (3f - 2f * x); }

        /// <summary>
        /// The head at u (0 = standing eye s, 1 = eye point e): bearing, distance and height about the tripod's vertical
        /// axis through pivot blend from s's to e's over PolarShare (the short way round, so it never crosses the front
        /// of the tube, which points away from the eyepiece), plus LiftM u sin(pi u) along outDir: the head comes in
        /// along outDir at the end.
        /// </summary>
        public static Vector3 PathPoint(Vector3 s, Vector3 e, Vector3 outDir, Vector3 pivot, float u)
        {
            u = Mathf.Clamp01(u);
            float w = Ease(u / PolarShare);
            float sx = s.x - pivot.x, sz = s.z - pivot.z, ex = e.x - pivot.x, ez = e.z - pivot.z;
            float rs = Mathf.Sqrt(sx * sx + sz * sz), re = Mathf.Sqrt(ex * ex + ez * ez);
            float bs = Mathf.Atan2(sx, sz) * Mathf.Rad2Deg, be = re > 1e-4f ? Mathf.Atan2(ex, ez) * Mathf.Rad2Deg : bs;
            float b = (bs + Mathf.DeltaAngle(bs, be) * w) * Mathf.Deg2Rad, r = Mathf.Lerp(rs, re, w);
            var p = new Vector3(pivot.x + r * Mathf.Sin(b), Mathf.Lerp(s.y, e.y, w), pivot.z + r * Mathf.Cos(b));
            // At w = 1 the polar point is e itself (bearing and distance both e's).
            if (w >= 1f) p = e;
            return p + outDir * (LiftM * u * Mathf.Sin(Mathf.PI * u));
        }

        /// <summary>
        /// Looking along forward from eye: the head's top is world up where that is clear, else (looking straight down
        /// into the eyepiece) the way the player leans, from the standing eye toward the eye point.
        /// </summary>
        public static Quaternion EyeRotation(Vector3 forward, Vector3 standingEye, Vector3 eye)
        {
            Vector3 lean = eye - standingEye;
            lean.y = 0f;
            if (lean.sqrMagnitude < 1e-6f) { lean = forward; lean.y = 0f; }
            if (lean.sqrMagnitude < 1e-6f) lean = Vector3.forward;
            lean.Normalize();
            float m = Mathf.Sqrt(Mathf.Max(0f, 1f - Vector3.Dot(Vector3.up, forward) * Vector3.Dot(Vector3.up, forward)));
            Vector3 hint = Vector3.Slerp(lean, Vector3.up, Mathf.InverseLerp(0.1f, 0.5f, m));
            return Quaternion.LookRotation(forward, hint);
        }

        /// <summary>The view at u: from the standing look to the eyepiece look over TurnShare.</summary>
        public static Quaternion PathRotation(Quaternion stand, Quaternion eye, float u) =>
            Quaternion.Slerp(stand, eye, Ease(u / TurnShare));

        /// <summary>
        /// The vignette at closing progress c (0 open, 1 on the eyepiece) for a width x height screen, as the shader takes
        /// it: circle = outer edge diameter / shorter side, soft = edge width / outer radius. Its inner edge (where the
        /// dark starts) runs from the screen corners to the eyepiece circle, its outer edge from OpenSpread x that to the
        /// circle, both eased: the dark creeps in from the corners at once and keeps closing to the end.
        /// </summary>
        public static void VignetteAt(float c, float width, float height, out float circle, out float soft)
        {
            float shorter = Mathf.Max(1f, Mathf.Min(width, height));
            float corner = Mathf.Sqrt(width * width + height * height) / shorter; // corner distance x 2 / shorter side
            float e = Ease(c);
            float inner = Mathf.Lerp(corner, TelescopeView.FieldFrac * (1f - ClosedSoft), e);
            circle = Mathf.Lerp(corner * OpenSpread, TelescopeView.FieldFrac, e);
            soft = 1f - inner / circle;
        }

        // ---- moves ----

        /// <summary>
        /// Starts walking up to the telescope for target (Finder or Eyepiece). False (nothing happens) when there is no
        /// 3D telescope to walk to or a move is on; the controller then switches at once, as before.
        /// </summary>
        public bool Begin(TelescopeMode target)
        {
            if (State != Phase.Standing || look == null || rig == null || controller == null) return false;
            if (target == TelescopeMode.NakedEye) return false;
            var pivot = rig.Pivot;
            if (pivot == null || !rig.EyePoint(target == TelescopeMode.Finder, out _eye, out _fwd, out _out)) return false;
            _pivot = pivot.Value;
            Target = target;
            StandingEye = look.transform.position;
            _standRot = look.transform.rotation;
            float turn = rig.SecondsToReach(controller.ScopeAim, TurnToleranceDeg);
            Duration = Mathf.Max(ApproachSeconds, turn + CloseSeconds + FadeInSeconds + TurnMarginSeconds);
            Elapsed = 0f;
            _switched = false;
            State = Phase.Approaching;
            look.enabled = false;
            NearOn();
            return true;
        }

        /// <summary>Starts leaving the scope view (from AtScope). False when there is no 3D telescope: switch at once.</summary>
        public bool Leave()
        {
            if (State != Phase.AtScope || look == null || rig == null || controller == null) return false;
            _fromFinder = controller.Mode == TelescopeMode.Finder;
            var pivot = rig.Pivot;
            if (pivot == null || !rig.EyePoint(_fromFinder, out _eye, out _fwd, out _out)) return false;
            _pivot = pivot.Value;
            StandingEye = look.transform.position; // in the scope view the camera rests at the standing eye
            Target = TelescopeMode.NakedEye;
            Duration = LeaveSeconds;
            Elapsed = 0f;
            _switched = false;
            State = Phase.Leaving;
            return true;
        }

        /// <summary>Jumps to the end of the move (T or Esc while moving).</summary>
        public void Skip()
        {
            if (!Moving) return;
            Elapsed = Duration;
            Step();
        }

        /// <summary>
        /// The controller's mode was set by something else (not this): any move stops where the mode says, the camera
        /// back at the standing eye.
        /// </summary>
        public void ModeSetElsewhere(TelescopeMode mode)
        {
            if (Switching) return;
            bool was = Moving;
            State = mode == TelescopeMode.NakedEye ? Phase.Standing : Phase.AtScope;
            if (!was) return;
            Vignette(false, 0f, 1f);
            if (view != null) view.SetFade(1f);
            if (look != null)
            {
                look.transform.position = StandingEye;
                look.enabled = mode == TelescopeMode.NakedEye;
                if (mode == TelescopeMode.NakedEye) look.ApplyRotation();
            }
            NearOff();
        }

        /// <summary>The longest step one frame may take (s): a hitch (a scene load, a breakpoint) never jumps the move.</summary>
        public const float MaxStepSeconds = 0.1f;

        /// <summary>Advances the move by dt (clamped to 0..MaxStepSeconds).</summary>
        public void Tick(float dt)
        {
            if (!Moving) return;
            Elapsed += Mathf.Clamp(dt, 0f, MaxStepSeconds);
            Step();
        }

        private void LateUpdate()
        {
            // After the rig's Update has turned the tube: the eye point is where the eyepiece is this frame.
            if (Moving) Tick(Time.unscaledDeltaTime);
        }

        private void Step()
        {
            if (State == Phase.Approaching) StepApproach();
            else if (State == Phase.Leaving) StepLeave();
        }

        private void StepApproach()
        {
            float switchAt = Arrive, vigStart = switchAt - CloseSeconds;
            if (!_switched)
            {
                rig.EyePoint(Target == TelescopeMode.Finder, out _eye, out _fwd, out _out); // follows a turning tube
                float u = Ease(Elapsed / switchAt);
                var cam = look.transform;
                cam.SetPositionAndRotation(PathPoint(StandingEye, _eye, _out, _pivot, u),
                    PathRotation(_standRot, EyeRotation(_fwd, StandingEye, _eye), u));
                float c = Mathf.Clamp01((Elapsed - vigStart) / CloseSeconds);
                Vignette(c > 0f, c, 1f - Mathf.SmoothStep(0f, 1f, (c - 0.6f) / 0.4f));
                if (Elapsed < switchAt) return;
                // Dark: the scope view takes over, drawn from the standing eye.
                Vignette(false, 1f, 0f);
                cam.SetPositionAndRotation(StandingEye, _standRot);
                NearOff();
                _switched = true;
                Switching = true;
                try { controller.SetMode(Target); }
                finally { Switching = false; }
            }
            if (view != null) view.SetFade(Ease((Elapsed - switchAt) / FadeInSeconds));
            if (Elapsed >= Duration)
            {
                State = controller.Mode == TelescopeMode.NakedEye ? Phase.Standing : Phase.AtScope;
                if (view != null) view.SetFade(1f);
                if (State == Phase.Standing && look != null) look.enabled = true; // no scope after all (none owned)
            }
        }

        private void StepLeave()
        {
            if (!_switched)
            {
                if (view != null) view.SetFade(1f - Ease(Elapsed / LeaveFadeSeconds));
                if (Elapsed < LeaveFadeSeconds) return;
                _switched = true;
                Switching = true;
                try { controller.SetMode(TelescopeMode.NakedEye); } // the look turns to the scope's aim
                finally { Switching = false; }
                look.enabled = false;
                NearOn();
            }
            rig.EyePoint(_fromFinder, out _eye, out _fwd, out _out);
            float s = Mathf.Clamp01((Elapsed - LeaveFadeSeconds) / (Duration - LeaveFadeSeconds));
            float u = 1f - Ease(s);
            var stand = LookController.RotationFor(look.CurrentAim);
            look.transform.SetPositionAndRotation(PathPoint(StandingEye, _eye, _out, _pivot, u),
                PathRotation(stand, EyeRotation(_fwd, StandingEye, _eye), u));
            float c = Mathf.Clamp01((Elapsed - LeaveFadeSeconds) / LeaveOpenSeconds);
            Vignette(c < 1f, 1f - c, Mathf.SmoothStep(0f, 1f, c / 0.4f));
            if (Elapsed < Duration) return;
            look.transform.position = StandingEye;
            look.ApplyRotation();
            look.enabled = true;
            NearOff();
            State = Phase.Standing;
        }

        // ---- camera near clip and the vignette ----

        private void NearOn()
        {
            var cam = look != null ? look.Camera : null;
            if (cam == null) return;
            if (_near < 0f) _near = cam.nearClipPlane;
            cam.nearClipPlane = NearClipM;
        }

        private void NearOff()
        {
            var cam = look != null ? look.Camera : null;
            if (cam != null && _near >= 0f) cam.nearClipPlane = _near;
            _near = -1f;
        }

        /// <summary>When the approach's move ends and the scope view takes over.</summary>
        public float Arrive => Duration - FadeInSeconds;

        /// <summary>The vignette at closing progress c (0 open, 1 on the eyepiece), inside factor inside.</summary>
        private void Vignette(bool on, float c, float inside)
        {
            var cam = look != null ? look.Camera : null;
            float w = cam != null ? cam.pixelWidth : 16f, h = cam != null ? cam.pixelHeight : 9f;
            VignetteAt(c, w, h, out float circle, out float soft);
            VignetteClosing = c;
            VignetteOn = on;
            VignetteCircle = circle;
            VignetteInside = inside;
            VignetteSoft = soft;
            if (on) EnsureVignette();
            if (_vignette == null) return;
            _vignette.enabled = on;
            if (!on) return;
            _vigMat.SetFloat(CircleId, circle);
            _vigMat.SetFloat(InsideId, inside);
            _vigMat.SetFloat(OutsideId, 0f);
            _vigMat.SetFloat(SoftId, soft);
        }

        /// <summary>
        /// The vignette quad: a copy of the field stop's material, on the Foreground layer (the naked camera draws it;
        /// the telescope cameras and the reflection probe never do).
        /// </summary>
        private void EnsureVignette()
        {
            if (_vignette != null || !Application.isPlaying) return;
            var src = view != null && view.FieldStop != null ? view.FieldStop.sharedMaterial : null;
            if (src == null) return;
            var go = new GameObject("ApproachVignette") { hideFlags = HideFlags.DontSave };
            go.transform.SetParent(transform, false);
            int layer = LayerMask.NameToLayer(ViewLayers.Foreground);
            go.layer = layer >= 0 ? layer : 0;
            go.AddComponent<MeshFilter>().sharedMesh = TelescopeView.OverlayQuad();
            _vignette = go.AddComponent<MeshRenderer>();
            _vigMat = new Material(src) { name = "ApproachVignette", renderQueue = TelescopeView.FieldStopQueue + 1, hideFlags = HideFlags.DontSave };
            _vignette.sharedMaterial = _vigMat;
            _vignette.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _vignette.receiveShadows = false;
            _vignette.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            _vignette.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
            _vignette.enabled = false;
        }

        private void OnDestroy()
        {
            if (_vigMat != null) Destroy(_vigMat);
            if (_vignette == null) return;
            var mf = _vignette.GetComponent<MeshFilter>();
            if (mf != null && mf.sharedMesh != null) Destroy(mf.sharedMesh);
            Destroy(_vignette.gameObject);
        }
    }
}
