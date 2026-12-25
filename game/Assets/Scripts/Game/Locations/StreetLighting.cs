using System;
using UnityEngine;

namespace StarDiscovery.Game.Locations
{
    /// <summary>
    /// Lights the street's real 3D foreground (bench, notebook, Lamp_Near, cobbles) so it matches the panorama.
    /// - Night: each foreground material carries Cycles' baked night radiance (all lamps but Lamp_Near, seen from the
    ///   eye) as its emission; it is scaled by the panorama's night weight x night exposure, so the cobbles and the
    ///   panorama's ground fade together. Ambient and reflections are 0 (the bake already has the city glow).
    /// - Lamp_Near is a real URP point light (IES cookie, soft shadows) and its glass glows (HDR, blooms). It is on
    ///   while the Sun is below PanoramaRig.DayFromDeg (-0.8 deg): night and dusk, as in the panoramas (lighting.py:
    ///   all lamps at night, Lamp_Near among the dusk half), faded in with the panorama's day-to-dusk blend
    ///   (<see cref="LampLevel"/>).
    /// - Day and dusk: the ground (cobbles) gets the light the panorama shows, whatever the real Sun does. The day and
    ///   dusk panoramas are fixed images (Cycles, one Sun position each) blended by PanoramaRig's weights; the
    ///   foreground's light on flat ground is blended with the same weights from two matched irradiances,
    ///   <see cref="DayGround"/> and <see cref="DuskGround"/> (the night share is the bake). The scene's directional
    ///   light still follows the game Sun (direction, colour: the shadows are real), but its intensity is capped so that
    ///   on flat ground it gives no more than the matched day's direct share (SunPeak at <see cref="DayRefAltDeg"/>),
    ///   and the flat sky ambient makes up the rest of the target (<see cref="GroundAmbient"/>). Before (CPB): the
    ///   Sun ramped up from -1 to 12 deg with fixed ambients while the panorama is the full day image from -0.8 deg,
    ///   so the disc was ~3x darker than the panorama around sunrise/sunset and drifted off at any other altitude
    ///   than the two calibration ones.
    /// In edit mode only the material property blocks are set (the preview night); lights and RenderSettings are driven
    /// in Play only, so the scene file is never dirtied (tools and tests that render the real look outside Play call
    /// Apply(alt, az, true) and reopen the scene afterwards; an edit-mode render without it shows the scene's saved
    /// night RenderSettings, which is why the CPB screenshots of 2026-11-23 had a dark blue disc and black metal). Nothing is re-applied (and nothing allocated) unless the Sun
    /// moved more than ApplyEpsilonDeg or the night exposure changed; Apply(alt, az) forces it.
    /// </summary>
    [ExecuteAlways]
    public sealed class StreetLighting : MonoBehaviour
    {
        public const float LampOnBelowDeg = PanoramaRig.DayFromDeg;

        public Light Sun;
        public Light Lamp;
        public Renderer LampHead;
        public int GlassMaterialIndex = 1;
        [Tooltip("Renderers whose emission is the baked night radiance.")]
        public Renderer[] Baked = new Renderer[0];
        public PanoramaRig Panorama;
        public float PreviewSunAltDeg = -20f;
        // Matched against the panorama's own ground in the same pixels (ForegroundSeamTests: the disc drawn vs hidden,
        // r 2.6-3.0 m, 51 azimuths) at 2026-12-16 11:05 (Sun +20.4, pure day) and 2026-12-15 18:07 (Sun -5.9, pure
        // dusk). The day/dusk panoramas are display-referred (AgX), hence the large numbers.
        [Tooltip("Directional light intensity cap (and its value at DayRefAltDeg).")]
        public float SunPeak = 3.6f;
        [Tooltip("Linear irradiance on flat ground that matches the day panorama (Sun direct + sky).")]
        public Color DayGround = new Color(1.764f, 1.696f, 1.660f);
        [Tooltip("Linear irradiance on flat ground that matches the dusk panorama (sky only).")]
        public Color DuskGround = new Color(0.068f, 0.176f, 0.615f);

        [Tooltip("Linear irradiance on flat ground at night, added as sky ambient times the night weight (the street: 0, its foreground has the bake; the Live sky terrace: its city glow).")]
        public Color NightGround = Color.black;

        /// <summary>Sun altitude of the day match: there the directional light is SunPeak and the rest is sky.</summary>
        public const float DayRefAltDeg = 20.4f;

        [Tooltip("Lamp_Near's intensity with the lamp fully on (night, dusk); StreetSetup stores the fitted value.")]
        public float LampFullIntensity;

        public bool LampOn { get; private set; }
        /// <summary>
        /// How much of Lamp_Near (light and glass) is on: 1 - the panorama's day weight. The day panorama has the lamp
        /// off, dusk and night on; between -2.8 and -0.8 deg the panorama blends them, so the lamp fades with it
        /// (it used to switch on whole at -0.8 deg while the panorama's lamp was still half faded: a red disc).
        /// </summary>
        public float LampLevel { get; private set; }
        public float NightEmission { get; private set; }

        /// <summary>Change in Sun altitude/azimuth (deg) below which LateUpdate skips the re-apply.</summary>
        public const double ApplyEpsilonDeg = 0.01;

        private struct Slot { public Renderer R; public int Index; public Color BaseGamma; public bool Glass; }

        private MaterialPropertyBlock _mpb;
        private Slot[] _slots;
        private double _lastAlt = double.NaN, _lastAz = double.NaN;
        private float _lastExposure = float.NaN;
        private static readonly int EmissionId = Shader.PropertyToID("_EmissionColor");

        private void OnEnable()
        {
            CacheSlots();
            _lastAlt = double.NaN;
            ApplyIfChanged();
        }

        private void OnValidate() { _slots = null; _lastAlt = double.NaN; }

        private void LateUpdate() { ApplyIfChanged(); }

        /// <summary>Re-applies only when the Sun moved more than ApplyEpsilonDeg or the night exposure changed.</summary>
        private void ApplyIfChanged()
        {
            double alt = SunAltAz(out double az);
            float exposure = Panorama != null ? Panorama.Exposure.x : 1f;
            if (Math.Abs(alt - _lastAlt) < ApplyEpsilonDeg && Math.Abs(Mathf.DeltaAngle((float)az, (float)_lastAz)) < ApplyEpsilonDeg
                && exposure == _lastExposure) return;
            Apply(alt, az);
        }

        /// <summary>Renderer/material slots and their base emission (read once; materials are not swapped at runtime).</summary>
        private void CacheSlots()
        {
            var list = new System.Collections.Generic.List<Slot>();
            foreach (var r in Baked)
            {
                if (r == null) continue;
                var mats = r.sharedMaterials;
                for (int k = 0; k < mats.Length; k++)
                    if (mats[k] != null)
                        list.Add(new Slot { R = r, Index = k, BaseGamma = mats[k].GetColor(EmissionId), Glass = r == LampHead && k == GlassMaterialIndex });
            }
            _slots = list.ToArray();
            if (_mpb == null) _mpb = new MaterialPropertyBlock();
        }

        private double SunAltAz(out double azDeg)
        {
            var root = GameRoot.Instance;
            if (Application.isPlaying && root != null && root.Snapshot != null)
            {
                azDeg = root.Snapshot.Sun.Horizontal.AzDeg;
                return root.Snapshot.LightAltDeg; // lower in a deep solar eclipse (Core EclipseLight)
            }
            azDeg = 225.0;
            return PreviewSunAltDeg;
        }

        /// <summary>Lamp on below -0.8 deg (dusk and night).</summary>
        public static bool LampOnAt(double sunAltDeg) => sunAltDeg < LampOnBelowDeg;

        /// <summary>Directional light intensity for a Sun altitude: 0 below -1 deg, SunPeak from 12 deg up.</summary>
        public static float SunIntensity(double altDeg, float peak) => peak * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-1f, 12f, (float)altDeg));

        /// <summary>
        /// The directional light's intensity: the plain ramp (<see cref="SunIntensity"/>), capped so that on flat ground
        /// (x sin alt) it never gives more than the matched day's direct share, peak x sin(DayRefAltDeg), times the
        /// day weight. A high summer Sun then does not over-light the day panorama's ground; a low one leaves the rest
        /// to the sky ambient.
        /// </summary>
        public static float MatchedSunIntensity(double altDeg, float peak, float dayWeight)
        {
            float ramp = SunIntensity(altDeg, peak);
            float s = Mathf.Sin((float)altDeg * Mathf.Deg2Rad);
            if (s <= 0f) return 0f;
            float cap = dayWeight * peak * Mathf.Sin(DayRefAltDeg * Mathf.Deg2Rad) / s;
            return Mathf.Min(ramp, cap);
        }

        /// <summary>
        /// Linear sky ambient so that flat ground gets target = dayWeight x dayGround + duskWeight x duskGround in all:
        /// what the directional light (linear colour x intensity x sin alt) already gives is taken off, per channel,
        /// never below 0.
        /// </summary>
        public static Color GroundAmbient(Vector3 weights, Color dayGround, Color duskGround, Color sunLinear, float sunIntensity, double altDeg)
        {
            Color target = dayGround * weights.z + duskGround * weights.y;
            float s = Mathf.Max(0f, Mathf.Sin((float)altDeg * Mathf.Deg2Rad));
            Color direct = sunLinear * (sunIntensity * s);
            return new Color(Mathf.Max(0f, target.r - direct.r), Mathf.Max(0f, target.g - direct.g), Mathf.Max(0f, target.b - direct.b), 1f);
        }

        /// <summary>The Sun's colour (sRGB): white-yellow high, orange toward the horizon (below 15 deg).</summary>
        public static Color SunColor(double altDeg) =>
            Color.Lerp(new Color(1f, 0.96f, 0.9f), new Color(1f, 0.62f, 0.38f), Mathf.InverseLerp(15f, 0f, (float)altDeg));

        public void Apply(double sunAltDeg, double sunAzDeg) => Apply(sunAltDeg, sunAzDeg, Application.isPlaying);

        /// <summary>
        /// sceneLighting false (edit mode): only the emission property blocks. True (Play, or a tool or test that
        /// renders the real look outside Play): also the lamp, the Sun light and RenderSettings (ambient, reflection
        /// intensity), which a saved scene would then keep, so editor callers reopen the scene afterwards.
        /// </summary>
        public void Apply(double sunAltDeg, double sunAzDeg, bool sceneLighting)
        {
            var w = PanoramaRig.Weights(sunAltDeg);
            float exposure = Panorama != null ? Panorama.Exposure.x : 1f;
            NightEmission = w.x * exposure;
            LampOn = LampOnAt(sunAltDeg);
            LampLevel = LampOn ? 1f - w.z : 0f;
            _lastAlt = sunAltDeg; _lastAz = sunAzDeg; _lastExposure = exposure;
            if (_slots == null || _mpb == null) CacheSlots();

            foreach (var sl in _slots)
            {
                if (sl.R == null) continue;
                Color c = sl.Glass ? (sl.BaseGamma.linear * LampLevel).gamma : (sl.BaseGamma.linear * NightEmission).gamma;
                sl.R.GetPropertyBlock(_mpb, sl.Index);
                _mpb.SetColor(EmissionId, c);
                sl.R.SetPropertyBlock(_mpb, sl.Index);
            }
            if (!sceneLighting) return;

            if (Lamp != null)
            {
                Lamp.enabled = LampOn;
                if (LampFullIntensity > 0f) Lamp.intensity = LampFullIntensity * LampLevel;
            }
            float sunI = Sun != null ? MatchedSunIntensity(sunAltDeg, SunPeak, w.z) : 0f;
            Color sunCol = SunColor(sunAltDeg);
            if (Sun != null)
            {
                Vector3 toSun = RooflineMesh.Dir((float)sunAzDeg, (float)sunAltDeg);
                Sun.transform.rotation = Quaternion.LookRotation(-toSun, Vector3.up);
                Sun.intensity = sunI;
                Sun.color = sunCol;
                Sun.enabled = sunI > 0f;
                RenderSettings.sun = Sun;
            }
            // Custom ambient probe, set whenever the Sun moved: Flat mode rebuilds the probe from ambientLight only on
            // the editor's own schedule, which left the foreground unlit for a frame or more after each change.
            // Night: nothing (the bake has the glow).
            Color amb = GroundAmbient(w, DayGround, DuskGround, sunCol.linear, sunI, sunAltDeg) + NightGround * w.x;
            amb.a = 1f;
            var sh = new UnityEngine.Rendering.SphericalHarmonicsL2();
            sh.Clear();
            sh.AddAmbientLight(amb);
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Custom;
            RenderSettings.ambientLight = amb.gamma;
            RenderSettings.ambientProbe = sh;
            RenderSettings.reflectionIntensity = w.z + 0.3f * w.y;
        }
    }
}
