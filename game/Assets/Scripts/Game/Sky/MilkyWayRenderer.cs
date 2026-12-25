using System;
using StarDiscovery.Core;
using UnityEngine;

namespace StarDiscovery.Game.Sky
{
    /// <summary>
    /// The Milky Way: NASA SVS's starless Milky Way map (SVS 4851, milkyway_2020_8k.exr, J2000 plate carree: RA 0 at the
    /// centre, RA increasing to the left, north up; checked on the Large/Small Magellanic Clouds, the Sagittarius star
    /// cloud (brightest, RA 270.5 Dec -28.5) and the Coalsack) on its own sphere in the star frame (the star field's
    /// rotation), drawn after the sky dome and before the stars, additive.
    ///
    /// Physical scale. Sky: SQM (mag/arcsec2) from the snapshot's EffectiveNelm (SkyBrightness.SqmFromNelm; includes
    /// twilight and moonlight). Milky Way: the map's Rec.709 luminance L (relative units) is calibrated with two
    /// anchors: its 1-degree maximum (RefLum, the Sagittarius star cloud) is PeakSb = 20.5 mag/arcsec2, and its dynamic
    /// range is compressed by Gamma = 0.6 (SB = PeakSb - 2.5 Gamma log10(L / RefLum)), which puts the Cygnus star cloud
    /// near 21.7 and the galactic pole near 24 mag/arcsec2, close to visual integrated-starlight values (the starless
    /// map has the resolved stars taken out, which removes relatively more light away from the plane).
    ///
    /// Visibility. Contrast C = 10^(-0.4 (SB - Sky)) is compared with the eye's threshold contrast for a large, diffuse
    /// target: Weber-like (constant ThresholdContrast) for backgrounds brighter than KneeSb, rising as
    /// 10^(0.2 (sky - KneeSb)) (de Vries-Rose: threshold ~ 1/sqrt(luminance)) for darker ones. The drawn glow is
    /// Gain x ln(C / threshold) above 1, else nothing. Result: the Sagittarius cloud reaches the 0.25 threshold at SQM 19
    /// (invisible in any brighter sky; Beyoglu is SQM 16.9, C = 0.04) and is at C = 2.7 under Alqueva's 21.5 (clear). A telescope dims sky and Milky Way alike per unit area (SkyBrightness.TelescopeDimMag via the
    /// global _MilkyWayDimMag): contrast is unchanged but the threshold rises, so at high power it fades away.
    /// Near the horizon: the location's V extinction per airmass (Core Extinction: Kasten-Young airmass, as the stars). The renderer is
    /// switched off when even the brightest map pixel cannot show (Beyoglu, daytime), so city skies pay nothing.
    /// </summary>
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public sealed class MilkyWayRenderer : MonoBehaviour
    {
        public const float RefLum = 0.2187f;           // 1-degree max of the map's Rec.709 luminance (Sgr star cloud)
        public const float PeakSb = 20.5f;             // mag/arcsec2 of that region
        public const float Gamma = 0.6f;
        public const float ThresholdContrast = 0.25f;
        public const float KneeSb = 22.0f;
        public const float Gain = 0.008f;              // linear display units per ln(C / threshold)
        public const float Saturation = 0.3f;          // night vision is nearly colourless
        public const float DefaultExtinction = 0.25f;  // V mag per airmass when a location has none

        public static readonly int SkySbId = Shader.PropertyToID("_SkySb");
        public static readonly int ExtinctionId = Shader.PropertyToID("_Extinction");
        public static readonly int DimMagId = Shader.PropertyToID("_MilkyWayDimMag");
        public static readonly int MinLodId = Shader.PropertyToID("_MilkyWayMinLod");
        /// <summary>
        /// Smallest mip the eyepiece samples (global _MilkyWayMinLod): mip 3 is 0.35 deg per texel. At 35x one 8K texel
        /// would span ~30 px and bilinear filtering shows it as blotches; the glow in a 1.5 degree field is smooth anyway.
        /// </summary>
        public const float ScopeMinLod = 3f;

        private MaterialPropertyBlock _mpb;
        private Mesh _mesh;

        /// <summary>Sky surface brightness pushed by the last Apply, mag/arcsec2.</summary>
        public double SkySb { get; private set; }

        public void Apply(SkySnapshot s, Quaternion starRotation)
        {
            if (_mesh == null)
            {
                _mesh = SphereMesh.Build(48, 96, "MilkyWay");
                _mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 1e6f);
                _mesh.hideFlags = HideFlags.DontSave;
                GetComponent<MeshFilter>().sharedMesh = _mesh;
            }
            transform.rotation = starRotation;
            SkySb = SkyBrightness.SqmFromNelm(s.EffectiveNelm);
            var r = GetComponent<MeshRenderer>();
            // Nothing can show (even the brightest map pixel, naked eye at the zenith): skip the draw (city skies, day).
            r.enabled = Contribution(1f, SkySb) > 0f;
            if (_mpb == null) _mpb = new MaterialPropertyBlock();
            r.GetPropertyBlock(_mpb);
            _mpb.SetFloat(SkySbId, (float)SkySb);
            _mpb.SetFloat(ExtinctionId, (float)ExtinctionFor(s.Location));
            r.SetPropertyBlock(_mpb);
        }

        /// <summary>The location's V extinction, or DefaultExtinction if it has none.</summary>
        public static double ExtinctionFor(Location loc) => loc != null && loc.ExtinctionV > 0 ? loc.ExtinctionV : DefaultExtinction;

        /// <summary>Map UV for a J2000 direction (the shader's mapping): u = frac(0.5 - RA / 360), v = (Dec + 90) / 180.</summary>
        public static Vector2 MapUv(double raDeg, double decDeg)
        {
            double u = 0.5 - raDeg / 360.0;
            u -= Math.Floor(u);
            return new Vector2((float)u, (float)((decDeg + 90.0) / 180.0));
        }

        /// <summary>Inverse of MapUv.</summary>
        public static void UvToRaDec(Vector2 uv, out double raDeg, out double decDeg)
        {
            raDeg = (0.5 - uv.x) * 360.0;
            raDeg -= Math.Floor(raDeg / 360.0) * 360.0;
            decDeg = uv.y * 180.0 - 90.0;
        }

        /// <summary>Milky Way surface brightness (mag/arcsec2) for a map luminance.</summary>
        public static float SurfaceBrightness(float mapLum) =>
            mapLum <= 0f ? 99f : PeakSb - 2.5f * Gamma * Mathf.Log10(mapLum / RefLum);

        /// <summary>
        /// CPU twin of the shader: the drawn glow (linear, before colour) for map luminance mapLum against a sky of skySb
        /// mag/arcsec2 seen through dimMag magnitudes of telescope dimming, at apparent altitude altDeg (90 = zenith) through
        /// air of extinction k (mag per airmass, Core Extinction).
        /// </summary>
        public static float Contribution(float mapLum, double skySb, double dimMag = 0.0, double altDeg = 90.0, double k = DefaultExtinction)
        {
            if (mapLum <= 0f) return 0f;
            float sb = SurfaceBrightness(mapLum);
            float c = Mathf.Pow(10f, -0.4f * (sb - (float)skySb));
            c *= Mathf.Pow(10f, -0.4f * (float)Extinction.DeltaMag(k, altDeg));
            float eye = (float)(skySb + dimMag);
            float cth = ThresholdContrast * Mathf.Pow(10f, 0.2f * Mathf.Max(0f, eye - KneeSb));
            return Gain * Mathf.Log(Mathf.Max(1f, c / cth));
        }

        private void OnDestroy()
        {
            if (_mesh == null) return;
            if (Application.isPlaying) Destroy(_mesh); else DestroyImmediate(_mesh);
        }
    }
}
