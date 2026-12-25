using System;
using StarDiscovery.Core;
using UnityEngine;

namespace StarDiscovery.Game.Sky
{
    /// <summary>
    /// Drives the SkyDome shader (all three parts are explained there) and tints ground/silhouette renderers to match.
    ///
    /// Day and twilight: zenith/horizon keyframes by the Sun's altitude (display colours tuned against the street
    /// panoramas), plus the direction-dependent twilight layer: a glow along the horizon under the Sun (colour, strength,
    /// height and azimuth width keyed by Sun altitude: broad and yellow-white by day, orange and lower at sunset, a
    /// narrow red-orange band in nautical twilight, gone by -18), Earth's shadow on the opposite horizon (top edge at the
    /// Sun's depression + 0.5 deg, visible from sunset to about -8) and the pink Belt of Venus 5 deg above it (civil
    /// twilight). The horizon keys are near-neutral: the warmth comes from the glow, so the side away from the Sun is
    /// cool and pink, the Sun's side orange.
    ///
    /// Night (no twilight): Core SkyGlow in natural-zenith units (21.8 mag/arcsec2 = 1): natural + artificial, with the
    /// zenith fixed by the location's BaseNelm, so the picture and the limit agree. Artificial colour: sodium / white LED
    /// mix by the location's LedFraction. Moonlight: a full Moon high in the sky makes ~18.3 mag/arcsec2 at a dark site
    /// (Krisciunas and Schaefer 1991, away from the Moon); scaled by the Moon's flux (Core's magnitude) and by
    /// sin(altitude) with extinction, bluish (scattered moonlight is sunlight's sky blue, seen near the colour threshold).
    /// Display: Y = DisplayRef B^DisplayExp (a dark site's natural zenith = 0.0025 linear, about 8/255; a city zenith
    /// of ~92 units = 0.038, about 55/255; the city's horizon under a dome 3x that). The exponent is the eye's
    /// compression: a 100x range in sky brightness reads as ~15x. The rules' limit is Core's EffectiveNelm (it already lowers the limit for the Moon by phase).
    ///
    /// Solar eclipse (Plan 3): the zenith / horizon keys, the night layer and the ground follow the snapshot's
    /// LightAltDeg (Core EclipseLight: the real altitude until ~80 % covered, deep twilight in totality); the Sun-side
    /// glow and the circumsolar light keep the real Sun's altitude but fade with the sunlight left, and the aureole goes
    /// with the covered share. Near totality the glow turns into a sunset ring all round the horizon (azimuth exponent
    /// 0), as seen from inside the Moon's shadow. A lunar eclipse needs nothing here: the Moon's magnitude (Core) already
    /// carries its dimming into the moonlit sky.
    /// </summary>
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public sealed class SkyBackground : MonoBehaviour
    {
        // Sun altitude keyframes (deg) with zenith / horizon colours (sRGB).
        private static readonly float[] Alt = { -18f, -12f, -6f, -2f, 2f, 10f };
        private static readonly Color[] Zenith =
        {
            new Color(0.000f, 0.000f, 0.000f), new Color(0.012f, 0.020f, 0.050f), new Color(0.045f, 0.080f, 0.200f),
            new Color(0.110f, 0.200f, 0.420f), new Color(0.200f, 0.360f, 0.680f), new Color(0.240f, 0.460f, 0.860f),
        };
        private static readonly Color[] Horizon =
        {
            new Color(0.000f, 0.000f, 0.000f), new Color(0.030f, 0.035f, 0.065f), new Color(0.130f, 0.130f, 0.200f),
            new Color(0.360f, 0.340f, 0.420f), new Color(0.580f, 0.600f, 0.660f), new Color(0.640f, 0.770f, 0.930f),
        };
        // Sun-side glow: colour (linear, luminance 1 after normalising), strength as a multiple of the horizon key's
        // luminance, 1/e height (deg) and azimuth exponent (higher = narrower), same Sun altitudes.
        private static readonly Color[] GlowColor =
        {
            new Color(0.50f, 0.40f, 0.50f), new Color(0.85f, 0.35f, 0.20f), new Color(1.00f, 0.40f, 0.15f),
            new Color(1.00f, 0.48f, 0.18f), new Color(1.00f, 0.65f, 0.32f), new Color(1.00f, 0.92f, 0.80f),
        };
        private static readonly float[] GlowStrength = { 0f, 1.8f, 3.2f, 3.0f, 1.8f, 0.35f };
        private static readonly float[] GlowHeight = { 6f, 8f, 13f, 18f, 22f, 30f };
        private static readonly float[] GlowExp = { 6f, 5f, 3.5f, 2.5f, 2.2f, 2f };

        /// <summary>Pink of the Belt of Venus (linear, before scaling by the horizon luminance).</summary>
        private static readonly Color BeltColor = new Color(1.00f, 0.60f, 0.68f);
        public const float BeltGain = 0.9f;
        public const float BeltOffsetDeg = 5f;

        public const float DisplayRef = 0.0025f;
        public const float DisplayExp = 0.6f;
        /// <summary>How much of the glow's colour is kept at the zenith (the rest neutral): the light overhead has
        /// scattered further and looks greyer than the orange band on the rooftops.</summary>
        public const float ArtZenithSaturation = 0.55f;
        /// <summary>Sky brightness of a full Moon high up, mag/arcsec2 (away from the Moon).</summary>
        public const double FullMoonSkySqm = 18.3;
        public const double FullMoonMag = -12.7;
        public const int MaxDomes = 4;
        /// <summary>The night layer (airglow, city glow, moonlit sky) is whole with the Sun below this altitude...</summary>
        public const float NightFullBelowDeg = -4f;
        /// <summary>...and gone with the Sun above this one: the day keyframes carry the sky, nothing lifts it.</summary>
        public const float NightGoneAboveDeg = 2f;

        /// <summary>Weight of the night layer for a Sun altitude: 1 at night, 0 by day, smooth between.</summary>
        public static float NightLayerWeight(double sunAltDeg) =>
            1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(NightFullBelowDeg, NightGoneAboveDeg, (float)sunAltDeg));

        /// <summary>Sunset ring of totality: colour (linear, luminance 1), strength (x the horizon key's luminance), 1/e height (deg).</summary>
        public static readonly Color TotalityRingColor = new Color(1.00f, 0.62f, 0.30f);
        public const float TotalityRingStrength = 7.0f, TotalityRingHeightDeg = 6f;
        /// <summary>The ring takes over from the Sun-side glow as the covered share goes from this to totality.</summary>
        public const double RingFromObscuration = 0.995;

        /// <summary>Weight of the totality ring for a covered share: 0 below RingFromObscuration, 1 in totality.</summary>
        public static float TotalityRingWeight(double obscuration) =>
            Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp((float)RingFromObscuration, 1f, (float)obscuration));

        private static readonly Color Sodium = new Color(1.00f, 0.60f, 0.28f);
        private static readonly Color Led = new Color(1.00f, 0.93f, 0.86f);
        private static readonly Color NaturalZenithColor = new Color(0.82f, 0.90f, 1.10f);
        private static readonly Color NaturalLowColor = new Color(0.88f, 1.05f, 0.88f); // airglow's green-grey
        private static readonly Color MoonSkyColor = new Color(0.72f, 0.86f, 1.12f);

        [SerializeField] private Renderer[] silhouettes = new Renderer[0];

        private MaterialPropertyBlock _mpb;
        private Mesh _mesh;
        private readonly Vector4[] _domes = new Vector4[MaxDomes];

        private static readonly int ZenithId = Shader.PropertyToID("_Zenith");
        private static readonly int HorizonId = Shader.PropertyToID("_Horizon");
        private static readonly int SunDirId = Shader.PropertyToID("_SunDir");
        private static readonly int SunGlowId = Shader.PropertyToID("_SunGlow");
        private static readonly int SunGlowShapeId = Shader.PropertyToID("_SunGlowShape");
        private static readonly int ShadowId = Shader.PropertyToID("_Shadow");
        private static readonly int BeltColorId = Shader.PropertyToID("_BeltColor");
        private static readonly int SunHaloId = Shader.PropertyToID("_SunHalo");
        private static readonly int NaturalId = Shader.PropertyToID("_Natural");
        private static readonly int NaturalLowId = Shader.PropertyToID("_NaturalLow");
        private static readonly int ArtId = Shader.PropertyToID("_Art");
        private static readonly int ArtHighId = Shader.PropertyToID("_ArtHigh");
        private static readonly int ArtShapeId = Shader.PropertyToID("_ArtShape");
        private static readonly int DomesId = Shader.PropertyToID("_Domes");
        private static readonly int MoonSkyId = Shader.PropertyToID("_MoonSky");
        private static readonly int MoonDirId = Shader.PropertyToID("_MoonDir");
        private static readonly int DisplayId = Shader.PropertyToID("_Display");
        public static readonly int DitherId = Shader.PropertyToID("_Dither");
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

        /// <summary>Zenith / horizon keyframe colours (sRGB) used by the last Apply.</summary>
        public Color CurrentZenith { get; private set; }
        public Color CurrentHorizon { get; private set; }
        /// <summary>Moonlight on the sky at the zenith, natural-zenith units, from the last Apply.</summary>
        public float MoonSkyUnits { get; private set; }

        public void SetSilhouettes(Renderer[] r) { silhouettes = r; }

        /// <summary>Linear luminance-1 colour.</summary>
        private static Vector3 Unit(Color c)
        {
            float l = 0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b;
            return new Vector3(c.r, c.g, c.b) / Mathf.Max(l, 1e-6f);
        }

        private static float Lum(Color c) => 0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b;

        /// <summary>Display luminance (linear) of a night sky of b natural-zenith units.</summary>
        public static float DisplayLum(double b) => DisplayRef * Mathf.Pow((float)Math.Max(b, 1e-4), DisplayExp);

        /// <summary>
        /// Moonlight added to the zenith, natural-zenith units: FullMoonSkySqm scaled by the Moon's flux relative to full
        /// and by sin(alt) times the extinction toward the Moon (0 once it has set).
        /// </summary>
        public static double MoonSkyBrightness(SkyBody moon, Location loc)
        {
            if (moon == null) return 0.0;
            double alt = moon.Horizontal.AltDeg;
            if (alt <= -0.5) return 0.0;
            double flux = Math.Pow(10.0, -0.4 * (moon.Magnitude - FullMoonMag));
            double h = Math.Max(0.0, alt);
            double up = Math.Sin(Math.Min(90.0, h + 0.5) * Math.PI / 180.0);
            double air = Math.Pow(10.0, -0.4 * Extinction.DeltaMag(loc?.ExtinctionV ?? 0.0, h));
            return SkyGlow.FromSqm(FullMoonSkySqm) * flux * Math.Sqrt(up) * air;
        }

        public void Apply(SkySnapshot s)
        {
            if (_mesh == null)
            {
                _mesh = SphereMesh.Build(24, 48, "SkyDome");
                _mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 1e6f);
                GetComponent<MeshFilter>().sharedMesh = _mesh;
            }
            var loc = s.Location;
            float realSunAlt = (float)s.Sun.Horizontal.AltDeg;
            float sunAlt = (float)s.LightAltDeg; // = realSunAlt without an eclipse
            double obsc = s.SunObscuration;
            float sunLeft = (float)Math.Max(0.0, 1.0 - obsc);
            float ring = TotalityRingWeight(obsc);
            Color zen = Sample(Zenith, sunAlt), hor = Sample(Horizon, sunAlt);
            CurrentZenith = zen; CurrentHorizon = hor;
            Color horLin = hor.linear;

            var r = GetComponent<MeshRenderer>();
            if (_mpb == null) _mpb = new MaterialPropertyBlock();
            r.GetPropertyBlock(_mpb);
            _mpb.SetVector(ZenithId, (Vector4)zen.linear);
            _mpb.SetVector(HorizonId, (Vector4)horLin);
            _mpb.SetVector(SunDirId, SkyMath.ToUnity(s.Sun.Horizontal));

            // Twilight layer (the real Sun's glow, fading with the sunlight left; the totality ring all round).
            float horLum = Lum(horLin);
            float glowFade = sunLeft;
            Vector3 glow = Unit(Sample(GlowColor, realSunAlt)) * (horLum * SampleF(GlowStrength, realSunAlt) * glowFade);
            glow = Vector3.Lerp(glow, Unit(TotalityRingColor) * (horLum * TotalityRingStrength), ring);
            _mpb.SetVector(SunGlowId, glow);
            float day = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-2f, 6f, sunAlt)) * sunLeft;
            _mpb.SetVector(SunGlowShapeId, new Vector4(Mathf.Lerp(SampleF(GlowHeight, realSunAlt), TotalityRingHeightDeg, ring),
                Mathf.Lerp(SampleF(GlowExp, realSunAlt), 0f, ring), day, 0f));
            // Earth's shadow and the Belt of Venus belong to the real twilight only.
            float risen = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-0.5f, 2f, realSunAlt));
            float shadow = risen * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-9f, -5f, realSunAlt));
            float belt = (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-0.5f, 2.5f, realSunAlt)))
                         * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-7f, -3f, realSunAlt));
            _mpb.SetVector(ShadowId, new Vector4(Mathf.Max(0f, -realSunAlt) + 0.5f, shadow, belt, BeltOffsetDeg));
            _mpb.SetVector(BeltColorId, Unit(BeltColor) * (horLum * BeltGain));
            float sunUp = Mathf.Clamp01((realSunAlt + 1f) / 2f) * sunLeft;
            _mpb.SetVector(SunHaloId, (Vector4)(new Color(1f, 0.97f, 0.9f).linear * (1.5f * sunUp)));

            // Night sky (natural-zenith units).
            var (nat, art) = SkyGlow.ZenithSplit(loc);
            _mpb.SetVector(NaturalId, Vec4(Unit(NaturalZenithColor), (float)nat));
            _mpb.SetVector(NaturalLowId, Vec4(Unit(NaturalLowColor), 0f));
            var glowSpec = loc.SkyGlow;
            float led = glowSpec != null ? Mathf.Clamp01((float)glowSpec.LedFraction) : 0.3f;
            Vector3 artCol = Unit(Color.Lerp(Sodium, Led, led));
            _mpb.SetVector(ArtId, Vec4(artCol, (float)art));
            Vector3 artHigh = Unit(Color.Lerp(new Color(0.92f, 0.94f, 1.0f), new Color(artCol.x, artCol.y, artCol.z), ArtZenithSaturation));
            _mpb.SetVector(ArtHighId, Vec4(artHigh, 0f));
            int n = 0;
            if (glowSpec?.Domes != null)
                foreach (var dm in glowSpec.Domes)
                {
                    if (n >= MaxDomes) break;
                    double az = Coords.Norm360(dm.AzDeg);
                    if (az > 180.0) az -= 360.0;
                    _domes[n++] = new Vector4((float)(az * Math.PI / 180.0), (float)dm.Strength,
                        (float)(Math.Max(1.0, dm.WidthDeg) * Math.PI / 180.0), (float)Math.Max(0.5, dm.HeightDeg));
                }
            for (int i = n; i < MaxDomes; i++) _domes[i] = new Vector4(0f, 0f, 1f, 1f);
            _mpb.SetVectorArray(DomesId, _domes);
            _mpb.SetVector(ArtShapeId, new Vector4(glowSpec != null ? (float)glowSpec.HorizonRise : (float)SkyGlow.DefaultHorizonRise, n, 0f, 0f));
            MoonSkyUnits = (float)MoonSkyBrightness(s.Moon, loc);
            _mpb.SetVector(MoonSkyId, Vec4(Unit(MoonSkyColor), MoonSkyUnits));
            _mpb.SetVector(MoonDirId, SkyMath.ToUnity(s.Moon.Horizontal));
            _mpb.SetVector(DisplayId, new Vector4(DisplayRef, DisplayExp, 1f - NightLayerWeight(sunAlt), 0f));
            r.SetPropertyBlock(_mpb);

            // Ground and building silhouettes: a little darker than the horizon sky, lit by day and by the city glow.
            Color ground = Color.Lerp(new Color(0.012f, 0.012f, 0.014f), new Color(0.22f, 0.22f, 0.21f), Mathf.Clamp01((sunAlt + 6f) / 16f));
            float nightLow = DisplayLum(SkyGlow.Total(loc, 5.0, 0.0)) - DisplayLum(1.0);
            ground += (Color)(new Color(artCol.x, artCol.y, artCol.z) * Mathf.Max(0f, nightLow) * 0.25f * NightLayerWeight(sunAlt)).gamma * 0.5f;
            foreach (var sil in silhouettes)
            {
                if (sil == null) continue;
                sil.GetPropertyBlock(_mpb);
                _mpb.SetColor(BaseColorId, ground);
                sil.SetPropertyBlock(_mpb);
            }
        }

        private static Vector4 Vec4(Vector3 v, float w) => new Vector4(v.x, v.y, v.z, w);

        private static Color Sample(Color[] keys, float alt)
        {
            if (alt <= Alt[0]) return keys[0];
            for (int i = 1; i < Alt.Length; i++)
                if (alt <= Alt[i]) return Color.Lerp(keys[i - 1], keys[i], (alt - Alt[i - 1]) / (Alt[i] - Alt[i - 1]));
            return keys[keys.Length - 1];
        }

        private static float SampleF(float[] keys, float alt)
        {
            if (alt <= Alt[0]) return keys[0];
            for (int i = 1; i < Alt.Length; i++)
                if (alt <= Alt[i]) return Mathf.Lerp(keys[i - 1], keys[i], (alt - Alt[i - 1]) / (Alt[i] - Alt[i - 1]));
            return keys[keys.Length - 1];
        }

        private void OnDestroy()
        {
            if (_mesh == null) return;
            if (Application.isPlaying) Destroy(_mesh); else DestroyImmediate(_mesh);
        }
    }
}
