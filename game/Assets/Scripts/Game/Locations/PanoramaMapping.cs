using UnityEngine;

namespace StarDiscovery.Game.Locations
{
    /// <summary>
    /// C# twin of the direction -> uv mapping in Shaders/Panorama.shader and Shaders/PanoramaScope.shader (frag), and of
    /// the telescope variant's blur and tower-inset maths. Keep them identical: PanoramaTests pins both the numbers and
    /// the shaders' source lines.
    ///   az = atan2(d.x, d.z) * (0.5 / PI)            -0.5..0.5, 0 = North, +0.25 = East
    ///   u  = frac(az)                                0 = North at the left edge, increasing through East
    ///   v  = 0.5 + asin(clamp(d.y, -1.0, 1.0)) / PI  0 = nadir (bottom row), 0.5 = horizon, 1 = zenith
    /// Axes are the sky's: x = East, y = Up, z = North.
    /// </summary>
    public static class PanoramaMapping
    {
        /// <summary>Shader source lines this twin mirrors (checked by a test).</summary>
        public static readonly string[] ShaderLines =
        {
            "float az = atan2(d.x, d.z) * (0.5 / PI);",
            "float u = frac(az);",
            "float v = 0.5 + asin(clamp(d.y, -1.0, 1.0)) / PI;",
        };

        /// <summary>Alpha below this is sky (both shaders' _AlphaCut default): colour and alpha drop to 0.</summary>
        public const float AlphaCut = 0.05f;

        /// <summary>Alpha at or above this is solid roof in both shaders (BC7 alpha error must not let the Sun through).</summary>
        public const float OpaqueAlpha = 0.97f;

        /// <summary>Both shaders' output alpha (C# twin of "saturate(alpha / PANO_OPAQUE_ALPHA)").</summary>
        public static float OutputAlpha(float alpha) => Mathf.Clamp01(alpha / OpaqueAlpha);

        /// <summary>Panorama.shader's per-state compositing line (C# twin: StateFactor).</summary>
        public const string CutLine = "float k = step(_AlphaCut, a) * weight;";

        /// <summary>
        /// Factor one premultiplied state gets in both shaders: 0 below the alpha cut (sky), else its weight.
        /// The scope shader applies it after the blur ("float cut = step(_AlphaCut, acc.a) * w;").
        /// </summary>
        public static float StateFactor(float alpha, float weight) => (alpha >= AlphaCut ? 1f : 0f) * weight;

        /// <summary>Scope shader: angular offset (deg) to panorama uv at an altitude (C# twin of degToUv).</summary>
        public static Vector2 DegToUv(float altDeg)
        {
            float cosAlt = Mathf.Max(Mathf.Cos(altDeg * Mathf.Deg2Rad), 0.05f);
            return new Vector2(1f / (360f * cosAlt), 1f / 180f);
        }

        /// <summary>
        /// Scope shader: the factor the screen gradients are scaled by so each tap's footprint is TapFootprint x the blur
        /// radius (never below 1: sharp things keep the screen's resolution). screenDeg = one screen pixel in degrees.
        /// </summary>
        public static float GradientScale(float radiusDeg, float screenDeg) =>
            Mathf.Max(1f, TapFootprint * radiusDeg / Mathf.Max(screenDeg, 1e-7f));

        // ------------------------------------------------------------------ telescope variant (PanoramaScope.shader)

        /// <summary>Depth panorama value for "no hit" (the half-float maximum): no blur.</summary>
        public const float SkyDepthM = 65504f;
        /// <summary>Blur distances are clamped to at least this (the eye is 1.7 m above the street).</summary>
        public const float MinDepthM = 1f;
        public const int RingTaps = 6;
        /// <summary>Ring taps sit at this fraction of the blur radius.</summary>
        public const float RingRadius = 0.6f;
        /// <summary>Each tap's filter footprint, as a fraction of the blur radius.</summary>
        public const float TapFootprint = 1f;

        /// <summary>
        /// Tower inset (art/blender/scripts/render_scope.py INSET): az0, az1, alt0, alt1 in degrees. 204.8 px/deg ->
        /// 4096 x 4096 textures (power of two: Unity compresses it); uv is linear in az and alt.
        /// </summary>
        public static readonly Vector4 TowerInsetDeg = new Vector4(150f, 170f, 8f, 28f);
        public const float TowerInsetPxPerDeg = 204.8f;
        /// <summary>The inset fades into the 8K panorama over this band inside its border (degrees).</summary>
        public const float InsetFadeDeg = 1f;

        /// <summary>Shader lines the telescope twin mirrors (checked by a test).</summary>
        public static readonly string[] ScopeShaderLines =
        {
            "#define SCOPE_RING_TAPS " + RingTaps,
            "#define SCOPE_RING_RADIUS " + RingRadius.ToString("0.0##", System.Globalization.CultureInfo.InvariantCulture),
            "#define SCOPE_TAP_FOOTPRINT " + TapFootprint.ToString("0.0##", System.Globalization.CultureInfo.InvariantCulture),
            "#define SCOPE_MIN_DEPTH_M " + MinDepthM.ToString("0.0##", System.Globalization.CultureInfo.InvariantCulture),
            "float blurDeg = _ScopeApertureM / max(distM, SCOPE_MIN_DEPTH_M) * (180.0 / PI);",
            "blurDeg += _ScopeDefocusDeg;",
            "float radiusDeg = 0.5 * blurDeg;",
            "float2 iuv = float2((azDeg - _InsetRect.x) / span.x, (altDeg - _InsetRect.z) / span.y);",
            "float edgeDeg = min(min(azDeg - _InsetRect.x, _InsetRect.y - azDeg), min(altDeg - _InsetRect.z, _InsetRect.w - altDeg));",
            "float wIn = saturate(edgeDeg / _InsetFadeDeg) * step(0.5, _InsetOn);",
            "float cut = step(_AlphaCut, acc.a) * w;",
            "float cosAlt = max(cos(radians(altDeg)), 0.05);",
            "float2 degToUv = float2(1.0 / (360.0 * cosAlt), 1.0 / 180.0);",
            "float k = max(1.0, SCOPE_TAP_FOOTPRINT * radiusDeg / max(screenDeg, 1e-7));",
            "float2 gx = dx * k, gy = dy * k;",
        };

        public static Vector2 DirToUv(Vector3 dir)
        {
            Vector3 d = dir.normalized;
            float az = Mathf.Atan2(d.x, d.z) * (0.5f / Mathf.PI);
            float u = az - Mathf.Floor(az);
            float v = 0.5f + Mathf.Asin(Mathf.Clamp(d.y, -1f, 1f)) / Mathf.PI;
            return new Vector2(u, v);
        }

        /// <summary>
        /// Defocus blur of a telescope focused at infinity: an object at distM is a blur circle of angular diameter
        /// aperture / distance (radians), returned in degrees. 50 mm at 30 m: 0.095 deg; at the tower (124 m): 0.023.
        /// </summary>
        public static float BlurDiamDeg(float apertureM, float distM) =>
            apertureM / Mathf.Max(distM, MinDepthM) * Mathf.Rad2Deg;

        /// <summary>The same with the eyepiece out of focus: its defocus blur (deg) adds to every distance's.</summary>
        public static float BlurDiamDeg(float apertureM, float distM, float defocusDeg) => BlurDiamDeg(apertureM, distM) + defocusDeg;

        /// <summary>Inset uv (0..1 inside the rect) for a direction given as az/alt in degrees (az 0..360).</summary>
        public static Vector2 InsetUv(float azDeg, float altDeg, Vector4 rect) =>
            new Vector2((azDeg - rect.x) / (rect.y - rect.x), (altDeg - rect.z) / (rect.w - rect.z));

        /// <summary>Inset blend weight: 1 inside, 0 outside, a linear fade over fadeDeg inside the border.</summary>
        public static float InsetWeight(float azDeg, float altDeg, Vector4 rect, float fadeDeg)
        {
            float edge = Mathf.Min(Mathf.Min(azDeg - rect.x, rect.y - azDeg), Mathf.Min(altDeg - rect.z, rect.w - altDeg));
            return Mathf.Clamp01(edge / fadeDeg);
        }
    }
}
