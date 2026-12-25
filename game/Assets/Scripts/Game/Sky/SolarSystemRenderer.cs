using System;
using System.Collections.Generic;
using StarDiscovery.Core;
using UnityEngine;

namespace StarDiscovery.Game.Sky
{
    /// <summary>
    /// Sun, Moon and planets: textured spheres at a fixed distance, scaled to their true angular diameter and lit
    /// from the Sun for phases; plus a point sprite per planet (StarField shader) because at naked-eye scale a planet
    /// disc is far below one pixel and the eye sees a bright point. Positions come from the live clock every frame
    /// (SkyMath.SolarSystemAt), not the 0.25 s snapshot, so nothing steps against the stars at telescope magnifications.
    /// Saturn gets its rings (SaturnRing.Compute: tilt B, position angle P) and its globe is turned to the ring pole.
    /// The telescope view uses its own instance with SetTelescope (point sprites fade out once the disc is resolved,
    /// seeing softens the limb) and SetSolarFilter.
    /// The Moon shows its real face: the NASA LROC colour map with LOLA relief (normal map), turned by Core's
    /// MoonOrientation (optical libration l, b and the axis position angle P), lit from the bright-limb angle chi and
    /// the phase that Core computes (so sight and the numbers stay in step), Lommel-Seeliger with a mild opposition
    /// surge, and earthshine on the night side once the Sun is down.
    /// Eclipses (Plan 3): the Moon is drawn a little nearer than the Sun (MoonDistance, true angular size) and before it
    /// (MoonQueue), so in a solar eclipse it covers the Sun by depth, filtered or not; Sun and Moon come from the one
    /// topocentric geometry of Core (Topocentric), so the drawn bite is Eclipses.SolarObscuration. Earth's shadow on the
    /// Moon (Eclipses.LunarShadowAt, scaled to the Moon's drawn size) goes to the Moon's shader, which darkens and tints
    /// each point by its distance from the shadow axis (EclipseTint is the C# twin). Around totality the corona (a NASA
    /// photo, Corona.shader) and the pink chromosphere fade in on a quad behind the Sun (CoronaWeight).
    /// </summary>
    public sealed class SolarSystemRenderer : MonoBehaviour
    {
        public const float Distance = 100f;

        [Serializable]
        public struct BodyMap
        {
            public string id; // "sun", "moon", "planet:mars", ...
            public Texture2D map;
            public Texture2D normal; // relief (the Moon); null = smooth
        }

        [SerializeField] private Material bodyMaterial;   // StarDiscovery/SolarBody
        [SerializeField] private Material pointMaterial;  // StarDiscovery/StarField
        [SerializeField] private BodyMap[] maps = new BodyMap[0];
        [SerializeField] private Material ringMaterial;   // StarDiscovery/SaturnRing (optional)
        [SerializeField] private Material coronaMaterial; // StarDiscovery/Corona (optional)

        /// <summary>The Moon's drawing distance: 2 % nearer than the Sun's (Distance), at its true angular size, so it is
        /// always in front of the Sun's sphere (radius ~0.47 there).</summary>
        public const float MoonDistance = 98f;
        /// <summary>Render queue of the Moon: before the Sun (Geometry 2000, or 3045 filtered), so its depth hides the Sun behind it.</summary>
        public const int MoonQueue = 1990;
        /// <summary>The corona quad sits just behind the Sun's sphere.</summary>
        public const float CoronaDistance = 100.5f;
        /// <summary>Radius of the photo's Moon as a fraction of the corona texture's width (tools/corona_map.py: 0.5 / 2.2).</summary>
        public const float CoronaMoonUv = 0.5f / 2.2f;
        /// <summary>The photo's Moon is drawn this many Sun radii across (a hair inside the limb, so the game's Moon always covers it).</summary>
        public const float CoronaPhotoMoonSunRadii = 0.99f;
        /// <summary>The corona fades in over the last moments before second contact: from this share of the Sun covered.</summary>
        public const double CoronaFromObscuration = 0.9995;
        public const float CoronaGain = 1.0f;
        /// <summary>Naked eye: the corona spans a few pixels, so it is drawn brighter to read as the pearly glow the eye sees.</summary>
        public const float CoronaNakedGain = 1.8f;
        /// <summary>Chromosphere: height above the limb as a fraction of the Sun's radius (~5,500 km), min drawn width (px), gain.</summary>
        public const float ChromosphereFrac = 0.008f, ChromosphereMinPx = 3f, ChromosphereGain = 1.6f;
        public static readonly Color ChromosphereColor = new Color(1f, 0.35f, 0.55f);
        /// <summary>The eclipsed Moon is shown as light^this: the eye adapts, and the sky's own display map (SkyBackground,
        /// Y ~ B^0.6 from a full Moon near the top) puts a mid-totality Moon (1e-5) at about a fifth of the full Moon, a
        /// copper disc a few times brighter than a city sky; the penumbra (0.5) only dims it a tenth.</summary>
        public const float EclipseDisplayExp = 0.15f;
        /// <summary>Copper of the umbra at its centre and at its edge (linear, before scaling to luminance 1): Danjon L 2-3.</summary>
        public static readonly Vector3 CopperCentreRaw = new Vector3(1f, 0.22f, 0.08f), CopperEdgeRaw = new Vector3(1f, 0.5f, 0.25f);

        public const string SaturnId = "planet:saturn";
        /// <summary>Polar / equatorial radius of Saturn (IAU: 54,364 / 60,268 km).</summary>
        public const float SaturnFlattening = 0.902f;
        /// <summary>Inner edge of ring C as a fraction of the outer edge of ring A (Meeus ch. 45).</summary>
        public const float RingInnerFrac = 0.5486f;
        /// <summary>
        /// Render queue of the filtered Sun: after the filter dimmer (3040), before the roofs (3050, which dim themselves
        /// by _ScopeFilterDim), so a roof in front of the Sun hides it. See TelescopeView.
        /// </summary>
        public const int SunFilteredQueue = 3045;

        /// <summary>Moon brightness at full (the surge's peak): the night Moon reads near-white.</summary>
        public const float MoonGain = 2.0f;
        /// <summary>Relief strength in the shader (the normal map is already baked with heights x2, see tools/moon_maps.py).</summary>
        public const float MoonRelief = 1.0f;
        /// <summary>Opposition surge: brightness rises by this fraction toward zero phase angle...</summary>
        public const double SurgeAmplitude = 0.25;
        /// <summary>...with this e-folding width in phase angle, degrees.</summary>
        public const double SurgeWidthDeg = 6.0;
        /// <summary>Earthshine (as _Ambient) under a fully lit Earth (new Moon) with the Sun well down.</summary>
        public const float EarthshineMax = 0.006f;
        /// <summary>Earthshine fades in as the Sun sinks from the horizon to this altitude, degrees.</summary>
        public const double EarthshineSunAltDeg = -6.0;

        private float _pxPerArcsec;      // 0 = naked eye
        private float _maxPointPx;       // 0 = the point material's own cap
        private double _limbSeeing;
        private bool _filter;
        // Built at run time and never serialized: after a script reload in Play these are null again (the
        // dictionaries below are never serialized either), so EnsureBuilt rebuilds and drops the old children.
        [NonSerialized] private Transform _ring;
        [NonSerialized] private Mesh _ringMesh;
        private double _ringJd = double.NaN;
        private (double B_deg, double P_deg, double MajorAxisArcsec, double MinorAxisArcsec) _ringGeom;

        private readonly Dictionary<string, Transform> _bodies = new Dictionary<string, Transform>();
        private readonly Dictionary<string, Material> _mats = new Dictionary<string, Material>();
        private readonly List<string> _planetIds = new List<string>();
        [NonSerialized] private Mesh _sphere, _points;
        [NonSerialized] private MeshRenderer _pointRenderer;
        private MaterialPropertyBlock _mpb;
        private readonly List<SkyBody> _nonStars = new List<SkyBody>();
        private readonly List<SkyBody> _planets = new List<SkyBody>();
        private Vector3[] _pPos; private Vector4[] _pUv0; private Vector2[] _pUv1; private Color[] _pCol; private int[] _pIdx;

        private static readonly int LightDirId = Shader.PropertyToID("_LightDir");
        private static readonly int BaseMapId = Shader.PropertyToID("_BaseMap");
        private static readonly int GainId = Shader.PropertyToID("_Gain");
        private static readonly int EmissiveId = Shader.PropertyToID("_Emissive");
        private static readonly int AmbientId = Shader.PropertyToID("_Ambient");
        private static readonly int TintId = Shader.PropertyToID("_Tint");
        private static readonly int LimbDarkId = Shader.PropertyToID("_LimbDark");
        private static readonly int LimbSoftId = Shader.PropertyToID("_LimbSoft");
        private static readonly int FlatId = Shader.PropertyToID("_Flat");
        private static readonly int NormalMapId = Shader.PropertyToID("_NormalMap");
        private static readonly int ReliefId = Shader.PropertyToID("_Relief");
        private static readonly int ExtinctId = Shader.PropertyToID("_Extinct");
        public static readonly int ShadowDirId = Shader.PropertyToID("_ShadowDir");
        public static readonly int ShadowRadiiId = Shader.PropertyToID("_ShadowRadii");
        public static readonly int WeightId = Shader.PropertyToID("_Weight");
        private static readonly int SunDirRId = Shader.PropertyToID("_SunDirR");
        private static readonly int MoonDirRId = Shader.PropertyToID("_MoonDirR");
        private static readonly int ChromoId = Shader.PropertyToID("_Chromo");
        private static readonly int ChromoColorId = Shader.PropertyToID("_ChromoColor");
        public static readonly int BlurPxId = Shader.PropertyToID("_BlurPx");
        public static readonly int RadiusPxId = Shader.PropertyToID("_RadiusPx");
        public static readonly int FringeId = Shader.PropertyToID("_Fringe");
        public static readonly int CullId = Shader.PropertyToID("_Cull");

        /// <summary>Planets brighter than this get the colour fringe (the Moon always, the Sun never).</summary>
        public const double FringePlanetMag = 0.0;

        private float _defocusArcsec, _airyPx, _fringe;
        private bool _airyRing, _mirrored;

        /// <summary>
        /// Share of the extinction's magnitudes a disc is drawn dimmer by (the eye judges a big bright disc on a log
        /// scale: a Moon at 5 degrees, 3 mag fainter, reads as clearly dimmer, not as 16 times darker). The Sun is clipped
        /// white anyway and only gets a quarter, so the setting Sun stays a bright orange disc.
        /// </summary>
        public const float DiscDimShare = 0.5f, SunDimShare = 0.25f;

        /// <summary>
        /// Linear rgb multiplier for a disc at appAltDeg seen through loc's air: 10^(-0.4 share dV) dimming times the
        /// reddening tint of dBV = ReddeningBV (X - X_zenith) (B dims, R gains half as much, luminance kept) — the same
        /// tint the StarField shader gives stars.
        /// </summary>
        public static Vector3 AirTint(Location loc, double appAltDeg, float share)
        {
            float dim = Mathf.Pow(10f, -0.4f * share * (float)Extinction.ApparentMag(0.0, appAltDeg, loc));
            return ReddeningTint((float)Extinction.Reddening(appAltDeg, loc)) * dim;
        }

        /// <summary>Luminance-preserving colour change for a B - V shift dBV (capped at 3), as the StarField shader.</summary>
        public static Vector3 ReddeningTint(float dBV)
        {
            dBV = Mathf.Min(3f, Mathf.Max(0f, dBV));
            var t = new Vector3(Mathf.Pow(10f, 0.2f * dBV), 1f, Mathf.Pow(10f, -0.4f * dBV));
            return t / (0.2126f * t.x + 0.7152f * t.y + 0.0722f * t.z);
        }

        public Transform Body(string id) => _bodies.TryGetValue(id, out var t) ? t : null;
        public Transform Ring => _ring;
        public Material MaterialFor(string id) => _mats.TryGetValue(id, out var m) ? m : null;
        /// <summary>Saturn's ring geometry used for the last Apply.</summary>
        public (double B_deg, double P_deg, double MajorAxisArcsec, double MinorAxisArcsec) RingGeometry => _ringGeom;
        /// <summary>Bodies placed by the last Apply (live clock).</summary>
        public IReadOnlyList<SkyBody> LastBodies { get; private set; }
        /// <summary>Core's Moon orientation used for the last Apply.</summary>
        public MoonFace LastMoonFace { get; private set; }
        /// <summary>Celestial north pole of date (world axes) used for the Moon in the last Apply.</summary>
        public Vector3 LastPole { get; private set; }

        public void Configure(Material body, Material point, BodyMap[] bodyMaps, Material ring = null)
        {
            bodyMaterial = body; pointMaterial = point; maps = bodyMaps; ringMaterial = ring;
        }

        public void SetRingMaterial(Material ring) { ringMaterial = ring; }

        public void SetCoronaMaterial(Material corona) { coronaMaterial = corona; }
        public Material CoronaMaterial => coronaMaterial;

        /// <summary>Share of the Sun covered in the last Apply (0 with the Sun down).</summary>
        public double LastObscuration { get; private set; }
        /// <summary>Corona visibility in the last Apply (0-1).</summary>
        public float LastCoronaWeight { get; private set; }
        /// <summary>The corona quad (null without a corona material).</summary>
        public Renderer Corona => _corona;
        /// <summary>Earth's shadow touches the Moon in the last Apply.</summary>
        public bool LunarShadowOn { get; private set; }
        /// <summary>Shadow axis direction (world) of the last Apply.</summary>
        public Vector3 LastShadowDir { get; private set; }
        /// <summary>Umbra and penumbra radii (rad, at the Moon's drawn size) of the last Apply.</summary>
        public Vector2 LastShadowRadii { get; private set; }

        /// <summary>Corona visibility for a share of the Sun covered: 1 in totality, fading in over the last CoronaFromObscuration..1.</summary>
        public static float CoronaWeight(double obscuration) =>
            obscuration >= 1.0 ? 1f : HlslSmoothstep((float)CoronaFromObscuration, 1f, (float)obscuration);

        /// <summary>
        /// Corona visibility for the discs as drawn: 0 whenever the Moon is smaller than the Sun (an annular eclipse
        /// always leaves a ring of the Sun's surface, which outshines the corona, however close to 1 the covered share
        /// gets: a near-hybrid annular covers over 99.9 %), else CoronaWeight(obscuration).
        /// </summary>
        public static float CoronaWeight(in SolarDiscs d) => d.MoonRadius < d.SunRadius ? 0f : CoronaWeight(d.Obscuration);

        /// <summary>Luminance-1 copper for a point at rho (0 = the umbra's centre, 1 = its edge), as the shader.</summary>
        public static Vector3 Copper(float rho) => Vector3.Lerp(UnitLum(CopperCentreRaw), UnitLum(CopperEdgeRaw), rho * rho);

        private static Vector3 UnitLum(Vector3 c) => c / (0.2126f * c.x + 0.7152f * c.y + 0.0722f * c.z);

        /// <summary>
        /// CPU twin of SolarBody.shader's EclipseTint: the rgb factor on a point of the Moon d from the shadow axis
        /// (any angle unit, as the radii): Core's light (Eclipses.ShadowLight) shown as light^EclipseDisplayExp, tinted
        /// copper by the umbra's share of that light.
        /// </summary>
        public static Vector3 EclipseTint(double d, double umbra, double penumbra)
        {
            if (d >= penumbra) return Vector3.one;
            double light = Eclipses.ShadowLight(d, umbra, penumbra);
            double share, rho;
            if (d >= umbra)
            {
                double edge = Math.Pow(10.0, Eclipses.UmbraLogEdge);
                double t = 2.0 * (d - umbra) / (penumbra - umbra) - 1.0;
                double sun = (Math.Acos(-t) + t * Math.Sqrt(Math.Max(0.0, 1.0 - t * t))) / Math.PI;
                share = (1.0 - sun) * edge / light;
                rho = 1.0;
            }
            else { share = 1.0; rho = d / umbra; }
            Vector3 tint = Vector3.Lerp(Vector3.one, Copper((float)rho), (float)share);
            return tint * Mathf.Pow((float)light, EclipseDisplayExp);
        }

        /// <summary>
        /// Telescope mode: pxPerArcsec of the view (0 = naked eye). Planet point sprites fade out once the disc spans
        /// 1-3 px, and the limb is softened by seeingArcsec.
        /// </summary>
        public void SetTelescope(float pxPerArcsec, double seeingArcsec, float maxPointPx = 0f)
        {
            _pxPerArcsec = Mathf.Max(0f, pxPerArcsec);
            _limbSeeing = seeingArcsec;
            _maxPointPx = Mathf.Max(0f, maxPointPx);
        }

        /// <summary>
        /// Telescope optics (Plan 2b): defocus blur diameter (arcsec; discs and points blur by the same angle), the
        /// Airy radius in px and ring flag for the planet points, the colour fringe strength (the Moon's lit limb,
        /// planets brighter than FringePlanetMag; never the Sun), and whether the view is mirrored (the discs then
        /// cull front faces, since a mirrored projection flips the winding). Takes effect at the next Apply.
        /// </summary>
        public void SetOptics(float defocusArcsec, float airyPx, bool airyRing, float fringe, bool mirrored)
        {
            _defocusArcsec = Mathf.Max(0f, defocusArcsec); _airyPx = Mathf.Max(0f, airyPx); _airyRing = airyRing;
            _fringe = Mathf.Max(0f, fringe); _mirrored = mirrored;
        }

        /// <summary>Fringe strength for body b's disc: the Moon, and planets brighter than V 0 once the disc shows (1-3 px).</summary>
        public float DiscFringe(SkyBody b)
        {
            if (_fringe <= 0f || _pxPerArcsec <= 0f) return 0f;
            if (b.Type == BodyType.Moon) return _fringe;
            if (b.Type != BodyType.Planet || b.Magnitude >= FringePlanetMag) return 0f;
            float px = (float)b.AngularDiameterArcsec * _pxPerArcsec;
            return _fringe * Mathf.Clamp01((px - 1f) / 2f); // the point sprite carries it while the disc is unresolved
        }

        /// <summary>Cap on a planet point's drawn width, pixels (0 = the material's own).</summary>
        public float MaxPointPx => _maxPointPx;

        /// <summary>
        /// Tint of the filtered Sun: near-neutral, so the flattened photosphere reads white-yellow (a white-light
        /// filter); the old (1, 0.88, 0.72) read tan-orange.
        /// </summary>
        public static readonly Color FilteredSunTint = new Color(1f, 0.97f, 0.88f);
        public const float FilteredSunGain = 1.15f;

        /// <summary>Solar filter: the Sun becomes a white-yellow limb-darkened disc drawn after the filter dimmer.</summary>
        public void SetSolarFilter(bool on)
        {
            _filter = on;
            if (!_mats.TryGetValue("sun", out var m)) return;
            m.SetFloat(GainId, on ? FilteredSunGain : 4f);
            m.SetColor(TintId, on ? FilteredSunTint : Color.white);
            m.SetFloat(LimbDarkId, on ? 0.6f : 0f);
            m.SetFloat(FlatId, on ? 0.9f : 0f);
            m.renderQueue = on ? SunFilteredQueue : -1;
        }

        public const string PointsName = "PlanetPoints";
        private const string SphereMeshName = "SolarBodySphere", RingMeshName = "SaturnRing";

        private void EnsureBuilt(IReadOnlyList<SkyBody> bodies)
        {
            // Built and its lookup intact. A script reload in Play keeps the child objects but empties the lookup.
            if (_sphere != null && _bodies.Count > 0) return;
            DropBuilt(bodies);
            _sphere = SphereMesh.Build(48, 96, SphereMeshName);
            foreach (var b in bodies)
            {
                if (b.Type == BodyType.Star) continue;
                var go = new GameObject(b.Id);
                go.layer = gameObject.layer;
                go.transform.SetParent(transform, false);
                go.AddComponent<MeshFilter>().sharedMesh = _sphere;
                var r = go.AddComponent<MeshRenderer>();
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.receiveShadows = false;
                if (bodyMaterial != null)
                {
                    var m = new Material(bodyMaterial) { name = "Body_" + b.Id };
                    var tex = MapFor(b.Id);
                    if (tex != null) m.SetTexture(BaseMapId, tex);
                    m.SetFloat(AmbientId, 0.004f); // faint earthshine; lost in a city sky, as it should be
                    if (b.Type == BodyType.Sun) { m.SetFloat(EmissiveId, 1f); m.SetFloat(GainId, 4f); } // blinding: clips to white
                    else if (b.Type == BodyType.Moon)
                    {
                        m.renderQueue = MoonQueue;
                        m.SetFloat(GainId, MoonGain);
                        var nrm = NormalFor(b.Id);
                        if (nrm != null) { m.SetTexture(NormalMapId, nrm); m.SetFloat(ReliefId, MoonRelief); }
                    }
                    r.sharedMaterial = m;
                    _mats[b.Id] = m;
                }
                _bodies[b.Id] = go.transform;
                if (b.Type == BodyType.Planet) _planetIds.Add(b.Id);
                if (b.Id == SaturnId && ringMaterial != null) BuildRing(go.transform);
            }
            SetSolarFilter(_filter);
            if (coronaMaterial != null) BuildCorona();

            int n = _planetIds.Count;
            _pPos = new Vector3[n * 4]; _pUv0 = new Vector4[n * 4]; _pUv1 = new Vector2[n * 4]; _pCol = new Color[n * 4]; _pIdx = new int[n * 6];
            var pgo = new GameObject(PointsName);
            pgo.layer = gameObject.layer;
            pgo.transform.SetParent(transform, false);
            _points = new Mesh { name = PointsName };
            _points.MarkDynamic();
            pgo.AddComponent<MeshFilter>().sharedMesh = _points;
            _pointRenderer = pgo.AddComponent<MeshRenderer>();
            _pointRenderer.sharedMaterial = pointMaterial;
            _pointRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        public const string CoronaName = "Corona";
        private const string CoronaMeshName = "CoronaQuad";
        [NonSerialized] private MeshRenderer _corona;
        [NonSerialized] private Mesh _coronaMesh;

        private void BuildCorona()
        {
            var go = new GameObject(CoronaName);
            go.layer = gameObject.layer;
            go.transform.SetParent(transform, false);
            _coronaMesh = new Mesh
            {
                name = CoronaMeshName,
                vertices = new[] { new Vector3(-0.5f, -0.5f, 0f), new Vector3(0.5f, -0.5f, 0f), new Vector3(0.5f, 0.5f, 0f), new Vector3(-0.5f, 0.5f, 0f) },
                uv = new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(0f, 1f) },
                triangles = new[] { 0, 2, 1, 0, 3, 2 },
            };
            _coronaMesh.RecalculateBounds();
            go.AddComponent<MeshFilter>().sharedMesh = _coronaMesh;
            _corona = go.AddComponent<MeshRenderer>();
            _corona.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _corona.receiveShadows = false;
            var m = new Material(coronaMaterial) { name = "Corona_rt" };
            m.SetFloat(GainId, CoronaGain);
            m.SetVector(ChromoId, new Vector4(ChromosphereFrac, ChromosphereMinPx, ChromosphereGain, 0f));
            m.SetColor(ChromoColorId, ChromosphereColor.linear);
            _corona.sharedMaterial = m;
            _mats["corona"] = m;
            _corona.enabled = false;
        }

        private void BuildRing(Transform saturn)
        {
            var go = new GameObject("Rings");
            go.layer = saturn.gameObject.layer;
            go.transform.SetParent(saturn, false);
            go.AddComponent<MeshFilter>().sharedMesh = _ringMesh = RingMesh(128);
            var r = go.AddComponent<MeshRenderer>();
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            var m = new Material(ringMaterial) { name = "Rings_saturn" };
            r.sharedMaterial = m;
            _mats["rings"] = m;
            _ring = go.transform;
        }

        /// <summary>Flat annulus in the local XZ plane (normal +Y = the planet's pole), outer radius 0.5; uv.x = r / outer.</summary>
        public static Mesh RingMesh(int segments)
        {
            var pos = new Vector3[(segments + 1) * 2];
            var uv = new Vector2[pos.Length];
            var idx = new int[segments * 6];
            for (int i = 0; i <= segments; i++)
            {
                float a = 2f * Mathf.PI * i / segments;
                var d = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                pos[i * 2] = d * (0.5f * RingInnerFrac);
                pos[i * 2 + 1] = d * 0.5f;
                uv[i * 2] = new Vector2(RingInnerFrac, 0f);
                uv[i * 2 + 1] = new Vector2(1f, 0f);
            }
            for (int i = 0; i < segments; i++)
            {
                int k = i * 6, v = i * 2;
                idx[k] = v; idx[k + 1] = v + 1; idx[k + 2] = v + 3;
                idx[k + 3] = v; idx[k + 4] = v + 3; idx[k + 5] = v + 2;
            }
            var m = new Mesh { name = RingMeshName, vertices = pos, uv = uv, triangles = idx };
            m.RecalculateBounds();
            return m;
        }

        private Texture2D MapFor(string id)
        {
            foreach (var m in maps) if (m.id == id) return m.map;
            return null;
        }

        private Texture2D NormalFor(string id)
        {
            foreach (var m in maps) if (m.id == id) return m.normal;
            return null;
        }

        /// <summary>
        /// Places and lights every non-star body around eye for the live clock jdUt at snapshot s's location
        /// (s supplies the location and seeing; positions are recomputed for jdUt, see SkyMath.SolarSystemAt).
        /// </summary>
        public void Apply(SkySnapshot s, double jdUt, Vector3 eye, double limitMag, float fovDeg, Quaternion skyRotation)
        {
            var bodies = SkyMath.SolarSystemAt(jdUt, s.Location);
            LastBodies = bodies;
            EnsureBuilt(bodies);
            _nonStars.Clear();
            _planets.Clear();
            foreach (var b in bodies)
            {
                _nonStars.Add(b);
                if (b.Type == BodyType.Planet) _planets.Add(b);
            }
            Vector3 north = skyRotation * Vector3.up; // celestial pole in world axes
            Vector3 sunDir = SkyMath.ToUnity(bodies[0].Horizontal);
            // The Moon: Core's face for this instant, and the celestial pole of date (alt = latitude, due north).
            var face = MoonOrientation.Compute(AstroTime.TT(jdUt));
            Vector3 pole = SkyMath.ToUnity(new Horizontal(s.Location.LatDeg, 0.0));
            LastMoonFace = face;
            LastPole = pole;
            bool linear = QualitySettings.activeColorSpace == ColorSpace.Linear;
            // Eclipses at this instant: the Sun's covered share (Sun up only) and Earth's shadow on the Moon.
            var sunBody = bodies[0];
            bool sunUp = sunBody.Horizontal.AltDeg > -sunBody.AngularDiameterArcsec / 7200.0;
            var discs = sunUp ? Eclipses.SolarDiscsAt(jdUt, s.Location) : default;
            LastObscuration = sunUp ? discs.Obscuration : 0.0;
            LastCoronaWeight = sunUp ? CoronaWeight(discs) : 0f;
            var shadow = Eclipses.LunarShadowAt(jdUt);

            foreach (var b in _nonStars)
            {
                var t = _bodies[b.Id];
                Vector3 dir = SkyMath.ToUnity(b.Horizontal);
                double radiusDeg = b.AngularDiameterArcsec / 7200.0;
                t.gameObject.SetActive(b.Horizontal.AltDeg > -radiusDeg);
                float dist = b.Type == BodyType.Moon ? MoonDistance : Distance;
                t.position = eye + dir * dist;
                float diam = (float)(2.0 * dist * Math.Tan(b.AngularDiameterArcsec / 7200.0 * Math.PI / 180.0));
                if (b.Id == SaturnId) PlaceSaturn(t, dir, north, diam, jdUt, b.AngularDiameterArcsec);
                else if (b.Type == BodyType.Moon)
                {
                    t.rotation = MoonRotation(dir, pole, face.LibLonDeg, face.LibLatDeg, face.AxisPaDeg);
                    t.localScale = Vector3.one * diam;
                }
                else
                {
                    t.rotation = Quaternion.LookRotation(dir, north);
                    t.localScale = Vector3.one * diam;
                }
                if (_mats.TryGetValue(b.Id, out var m))
                {
                    if (b.Type == BodyType.Moon)
                    {
                        // Lit from the topocentric geometry of the scene (the Moon where it is drawn, the Sun where it is
                        // drawn), so the cusps face the rendered Sun even for a thin crescent; Core's rules stay
                        // geocentric (k differs by <= 0.9 %).
                        m.SetVector(LightDirId, TopocentricMoonLight(dir, b.AngularDiameterArcsec, sunDir, bodies[0].AngularDiameterArcsec));
                        m.SetFloat(GainId, MoonGain * OppositionSurge(face.PhaseAngleDeg));
                        m.SetFloat(AmbientId, Earthshine(face.IlluminatedFraction, bodies[0].Horizontal.AltDeg));
                        ApplyLunarShadow(m, shadow, dir, pole, radiusDeg);
                    }
                    else if (b.Type != BodyType.Sun) m.SetVector(LightDirId, LightDirection(dir, sunDir, b.IlluminatedFraction));
                    m.SetVector(ExtinctId, AirTint(s.Location, b.Horizontal.AltDeg, b.Type == BodyType.Sun ? SunDimShare : DiscDimShare));
                    float soft = _pxPerArcsec > 0f && b.AngularDiameterArcsec > 0
                        ? Mathf.Clamp((float)(_limbSeeing / b.AngularDiameterArcsec), 0f, 0.6f) : 0f;
                    m.SetFloat(LimbSoftId, soft);
                    bool scope = _pxPerArcsec > 0f;
                    m.SetFloat(RadiusPxId, scope ? (float)(0.5 * b.AngularDiameterArcsec) * _pxPerArcsec : 0f);
                    m.SetFloat(BlurPxId, scope ? _defocusArcsec * _pxPerArcsec : 0f);
                    m.SetFloat(FringeId, DiscFringe(b));
                    m.SetFloat(CullId, (float)(scope && _mirrored ? UnityEngine.Rendering.CullMode.Front : UnityEngine.Rendering.CullMode.Back));
                }
            }

            ApplyCorona(s, eye, north, bodies[0], bodies[1]);

            for (int i = 0; i < _planets.Count && i < _planetIds.Count; i++)
            {
                var b = _planets[i];
                var c = SkyMath.BvToColor(b.ColorBV);
                if (linear) c = c.linear;
                float tw = Optics.Twinkles(b.Type, b.Horizontal.AltDeg) ? 1f : 0f;
                // Points are already apparent (refracted) directions; the shader's refraction pass is undone by
                // feeding the true altitude back (alt minus refraction), see TrueDirection.
                StarFieldRenderer.WriteQuad(i, TrueDirection(b.Horizontal), (float)b.Magnitude + PointFade(b.AngularDiameterArcsec),
                    0.37f + 0.11f * i, tw, c, _pPos, _pUv0, _pUv1, _pCol, _pIdx);
            }
            _points = StarFieldRenderer.MakeMesh("PlanetPoints", _pPos, _pUv0, _pUv1, _pCol, _pIdx, _points);
            _pointRenderer.transform.rotation = Quaternion.identity;

            if (_mpb == null) _mpb = new MaterialPropertyBlock();
            _pointRenderer.GetPropertyBlock(_mpb);
            _mpb.SetFloat(StarFieldRenderer.LimitMagId, (float)limitMag);
            _mpb.SetFloat(StarFieldRenderer.FovDegId, fovDeg);
            _mpb.SetFloat(StarFieldRenderer.SeeingId, (float)s.Location.SeeingArcsec);
            _mpb.SetFloat(StarFieldRenderer.ExtinctionKId, (float)s.Location.ExtinctionV);
            _mpb.SetFloat(StarFieldRenderer.ReddeningId, (float)s.Location.ReddeningBV);
            if (_maxPointPx > 0f) _mpb.SetFloat(StarFieldRenderer.MaxSigmaId, _maxPointPx / StarFieldRenderer.QuadSigmas);
            bool optics = _pxPerArcsec > 0f;
            _mpb.SetFloat(StarFieldRenderer.DefocusPxId, optics ? _defocusArcsec * _pxPerArcsec : 0f);
            _mpb.SetFloat(StarFieldRenderer.AiryPxId, optics ? _airyPx : 0f);
            _mpb.SetFloat(StarFieldRenderer.AiryRingId, optics && _airyRing ? 1f : 0f);
            _mpb.SetFloat(StarFieldRenderer.FringeId, optics ? _fringe : 0f);
            _mpb.SetFloat(StarFieldRenderer.FringeMagId, (float)FringePlanetMag);
            _pointRenderer.SetPropertyBlock(_mpb);
        }

        /// <summary>
        /// Earth's shadow for the Moon's shader: Core's geocentric offsets and radii scaled to the Moon's drawn
        /// (topocentric) size, since the shadow lies on the Moon; the axis direction = the Moon's direction moved by the
        /// offset toward celestial north and east.
        /// </summary>
        private void ApplyLunarShadow(Material m, LunarShadow sh, Vector3 moonDir, Vector3 pole, double moonRadiusDeg)
        {
            double k = sh.MoonRadiusDeg > 0 ? moonRadiusDeg / sh.MoonRadiusDeg : 1.0;
            bool on = sh.DistanceDeg < sh.PenumbraDeg + sh.MoonRadiusDeg;
            LunarShadowOn = on;
            SkyAxes(moonDir, pole, out Vector3 n, out Vector3 e);
            const double D2R = Math.PI / 180.0;
            Vector3 axis = (moonDir.normalized + n * (float)Math.Tan(sh.NorthDeg * k * D2R) + e * (float)Math.Tan(sh.EastDeg * k * D2R)).normalized;
            LastShadowDir = axis;
            LastShadowRadii = new Vector2((float)(sh.UmbraDeg * k * D2R), (float)(sh.PenumbraDeg * k * D2R));
            m.SetVector(ShadowDirId, new Vector4(axis.x, axis.y, axis.z, on ? 1f : 0f));
            m.SetVector(ShadowRadiiId, new Vector4(LastShadowRadii.x, LastShadowRadii.y, 0f, 0f));
        }

        /// <summary>The corona quad behind the Sun, photo north at celestial north, visible by CoronaWeight.</summary>
        private void ApplyCorona(SkySnapshot s, Vector3 eye, Vector3 north, SkyBody sun, SkyBody moon)
        {
            if (_corona == null) return;
            bool show = LastCoronaWeight > 0f && sun.Horizontal.AltDeg > -sun.AngularDiameterArcsec / 7200.0;
            _corona.enabled = show;
            if (!show) return;
            Vector3 sunDir = SkyMath.ToUnity(sun.Horizontal), moonDir = SkyMath.ToUnity(moon.Horizontal);
            double sunR = sun.AngularDiameterArcsec / 7200.0 * Math.PI / 180.0, moonR = moon.AngularDiameterArcsec / 7200.0 * Math.PI / 180.0;
            var t = _corona.transform;
            t.position = eye + sunDir * CoronaDistance;
            t.rotation = Quaternion.LookRotation(sunDir, north);
            float width = (float)(CoronaDistance * Math.Tan(sunR) * CoronaPhotoMoonSunRadii / CoronaMoonUv);
            t.localScale = new Vector3(width, width, 1f);
            var m = _corona.sharedMaterial;
            m.SetFloat(WeightId, LastCoronaWeight);
            m.SetFloat(GainId, _pxPerArcsec > 0f ? CoronaGain : CoronaNakedGain);
            m.SetVector(SunDirRId, new Vector4(sunDir.x, sunDir.y, sunDir.z, (float)sunR));
            m.SetVector(MoonDirRId, new Vector4(moonDir.x, moonDir.y, moonDir.z, (float)moonR));
            m.SetVector(ExtinctId, AirTint(s.Location, sun.Horizontal.AltDeg, SunDimShare));
        }

        /// <summary>
        /// Magnitudes added to a planet's point sprite: 0 while its disc is under 1 px (naked eye always), fading over
        /// 1-3 px, then gone (99 is above any limit) so the resolved disc shows its own shape and phase.
        /// </summary>
        public float PointFade(double diamArcsec)
        {
            if (_pxPerArcsec <= 0f) return 0f;
            float px = (float)diamArcsec * _pxPerArcsec;
            if (px <= 1f) return 0f;
            if (px >= 3f) return 99f;
            return (px - 1f) * 2.5f;
        }

        /// <summary>
        /// Saturn: globe pole = ring pole from B (tilt toward us) and P (position angle from celestial north through
        /// east), globe flattened, ring scaled to its true major axis.
        /// </summary>
        private void PlaceSaturn(Transform t, Vector3 dir, Vector3 north, float diam, double jdUt, double diamArcsec)
        {
            if (double.IsNaN(_ringJd) || Math.Abs(jdUt - _ringJd) > 1.0 / 1440.0)
            {
                _ringGeom = SaturnRing.Compute(AstroTime.TT(jdUt));
                _ringJd = jdUt;
            }
            Vector3 pole = RingPole(dir, north, _ringGeom.B_deg, _ringGeom.P_deg);
            t.rotation = Quaternion.LookRotation(Vector3.ProjectOnPlane(dir, pole), pole);
            t.localScale = new Vector3(diam, diam * SaturnFlattening, diam);
            if (_ring != null)
            {
                double ratio = diamArcsec > 0 ? _ringGeom.MajorAxisArcsec / diamArcsec : 2.27;
                _ring.localScale = Vector3.one * (float)ratio;
            }
        }

        /// <summary>
        /// World direction of a ringed planet's north pole seen along dir (observer to planet): tilted by P from the
        /// celestial north on the sky toward east, and by B toward the observer (B > 0: the north face is seen).
        /// </summary>
        public static Vector3 RingPole(Vector3 dir, Vector3 celestialNorth, double bDeg, double pDeg)
        {
            dir.Normalize();
            Vector3 n = Vector3.ProjectOnPlane(celestialNorth, dir).normalized;
            Vector3 e = Vector3.Cross(dir, n); // east on the sky (left of north when looking out)
            float b = (float)(bDeg * Math.PI / 180.0), p = (float)(pDeg * Math.PI / 180.0);
            return (Mathf.Cos(b) * (Mathf.Cos(p) * n + Mathf.Sin(p) * e) - Mathf.Sin(b) * dir).normalized;
        }

        /// <summary>
        /// Inverts the shader's refraction to first order so the point lands on the snapshot's apparent position:
        /// true alt = apparent alt - R(apparent alt - R(apparent alt)).
        /// </summary>
        public static Vector3 TrueDirection(Horizontal apparent)
        {
            float app = (float)apparent.AltDeg;
            float alt = app - SkyMath.RefractionDeg(app - SkyMath.RefractionDeg(app));
            return SkyMath.ToUnity(new Horizontal(alt, apparent.AzDeg));
        }

        /// <summary>
        /// Direction from the body toward the Sun, in world axes, from the illuminated fraction k:
        /// phase angle i has cos i = 2k - 1; the light comes from the observer's side (-bodyDir) rotated by i toward
        /// the Sun's side of the sky. Exact for the Moon (Sun effectively at infinity) and right for Venus, whose
        /// phase angle the direction to the Sun alone would not give.
        /// </summary>
        public static Vector3 LightDirection(Vector3 bodyDir, Vector3 sunDir, double illuminatedFraction)
        {
            Vector3 toObserver = -bodyDir.normalized;
            Vector3 side = sunDir - Vector3.Dot(sunDir, bodyDir) * bodyDir;
            if (side.sqrMagnitude < 1e-10f) side = Vector3.Cross(bodyDir, Vector3.right);
            side.Normalize();
            double cosI = Math.Max(-1.0, Math.Min(1.0, 2.0 * illuminatedFraction - 1.0));
            double sinI = Math.Sqrt(1.0 - cosI * cosI);
            return (toObserver * (float)cosI + side * (float)sinI).normalized;
        }

        /// <summary>
        /// Rotation of the Moon sphere (SphereMesh: longitude 0 at local -Z, east +X, north +Y) seen along dir
        /// (observer to Moon): the selenographic point (lDeg, bDeg) faces the observer and the lunar north pole stands
        /// at position angle pDeg from celestial north (the projection of celestialPole) toward east.
        /// </summary>
        public static Quaternion MoonRotation(Vector3 dir, Vector3 celestialPole, double lDeg, double bDeg, double pDeg)
        {
            var onSky = Quaternion.LookRotation(dir, celestialPole); // longitude 0 toward us, pole at celestial north
            // Local frame now: +Z away from us, +Y north on the sky, -X east on the sky.
            return onSky * Quaternion.AngleAxis((float)pDeg, Vector3.forward)   // pole from north toward east (-X)
                         * Quaternion.AngleAxis((float)-bDeg, Vector3.right)    // latitude b toward us
                         * Quaternion.AngleAxis((float)lDeg, Vector3.up);       // longitude l toward us
        }

        /// <summary>World direction of selenographic (lonDeg east, latDeg) on a sphere with rotation q (SphereMesh axes).</summary>
        public static Vector3 SelenographicDirection(Quaternion q, double lonDeg, double latDeg)
        {
            float lon = (float)(lonDeg * Math.PI / 180.0), lat = (float)(latDeg * Math.PI / 180.0);
            return q * new Vector3(Mathf.Sin(lon) * Mathf.Cos(lat), Mathf.Sin(lat), -Mathf.Cos(lon) * Mathf.Cos(lat));
        }

        /// <summary>
        /// Direction from the Moon toward the Sun (world axes) from Core's illuminated fraction k and bright-limb
        /// position angle chi (from celestial north through east): phase angle i with cos i = 2k - 1, tipped from the
        /// observer's side toward the bright limb.
        /// </summary>
        public static Vector3 MoonLightDirection(Vector3 dir, Vector3 celestialPole, double k, double chiDeg)
        {
            SkyAxes(dir, celestialPole, out Vector3 n, out Vector3 e);
            double cosI = Math.Max(-1.0, Math.Min(1.0, 2.0 * k - 1.0));
            double sinI = Math.Sqrt(1.0 - cosI * cosI);
            double chi = chiDeg * Math.PI / 180.0;
            Vector3 side = n * (float)Math.Cos(chi) + e * (float)Math.Sin(chi);
            return (-dir.normalized * (float)cosI + side * (float)sinI).normalized;
        }

        public const double MoonRadiusKm = 1737.4;
        public const double SunRadiusKm = 695700.0;

        /// <summary>
        /// Direction from the Moon toward the Sun as the scene has them (both seen from the observer): the Sun's and
        /// the Moon's distances from their angular diameters, l = |sunDir dSun - moonDir dMoon|. This is the
        /// topocentric illumination: the rendered terminator and cusps face the rendered Sun.
        /// </summary>
        public static Vector3 TopocentricMoonLight(Vector3 moonDir, double moonDiamArcsec, Vector3 sunDir, double sunDiamArcsec)
        {
            double dm = moonDiamArcsec > 0 ? MoonRadiusKm / Math.Tan(moonDiamArcsec / 7200.0 * Math.PI / 180.0) : 384400.0;
            double ds = sunDiamArcsec > 0 ? SunRadiusKm / Math.Tan(sunDiamArcsec / 7200.0 * Math.PI / 180.0) : 149.6e6;
            Vector3 m = moonDir.normalized, sn = sunDir.normalized;
            // In double: dSun / dMoon is ~390, so single precision would lose the parallax.
            double x = sn.x * ds - m.x * dm, y = sn.y * ds - m.y * dm, z = sn.z * ds - m.z * dm;
            double len = Math.Sqrt(x * x + y * y + z * z);
            return new Vector3((float)(x / len), (float)(y / len), (float)(z / len));
        }

        /// <summary>Shader lines MoonShade and SphereTangents mirror (MoonRenderTests checks SolarBody.shader has them).</summary>
        public static readonly string[] MoonShaderLines =
        {
            "float3 eastOS = cross(nOS, float3(0, 1, 0));",
            "eastOS = dot(eastOS, eastOS) > 1e-8 ? normalize(eastOS) : float3(1, 0, 0);",
            "float3 north = TransformObjectToWorldDir(cross(eastOS, nOS));",
            "float3 nr = normalize(t.x * _Relief * east + t.y * _Relief * north + t.z * n);",
            "mu0 = saturate(dot(nr, l)) * smoothstep(-0.015, 0.01, dot(n, l));",
            "float ls = 2.0 * mu0 / (mu0 + mu + 1e-4);",
            "float mu = saturate(dot(n, normalize(GetCameraPositionWS() - i.positionWS)));",
            "float mu0 = saturate(dot(n, l));",
        };

        /// <summary>CPU twin of the shader's sphere tangent frame from the object-space normal (pole = +Y).</summary>
        public static void SphereTangents(Vector3 normalOS, out Vector3 eastOS, out Vector3 northOS)
        {
            Vector3 n = normalOS.normalized;
            eastOS = Vector3.Cross(n, Vector3.up);
            eastOS = eastOS.sqrMagnitude > 1e-8f ? eastOS.normalized : Vector3.right;
            northOS = Vector3.Cross(eastOS, n);
        }

        /// <summary>
        /// CPU twin of SolarBody.shader's Moon/planet shading (without albedo, gain, ambient): Lommel-Seeliger
        /// 2 mu0 / (mu0 + mu), with relief tilting the normal for mu0 only (tangentNormal = unpacked map: x east,
        /// y north, z out), masked by the geometric terminator (smoothstep -0.015..0.01 of n.l).
        /// </summary>
        public static float MoonShade(Vector3 n, Vector3 toCamera, Vector3 l, Vector3 tangentNormal, Vector3 east, Vector3 north, float relief)
        {
            n = n.normalized; l = l.normalized;
            float mu = Mathf.Clamp01(Vector3.Dot(n, toCamera.normalized));
            float mu0 = Mathf.Clamp01(Vector3.Dot(n, l));
            if (relief > 0f)
            {
                Vector3 nr = (tangentNormal.x * relief * east.normalized + tangentNormal.y * relief * north.normalized + tangentNormal.z * n).normalized;
                mu0 = Mathf.Clamp01(Vector3.Dot(nr, l)) * HlslSmoothstep(-0.015f, 0.01f, Vector3.Dot(n, l));
            }
            return 2f * mu0 / (mu0 + mu + 1e-4f);
        }

        /// <summary>HLSL smoothstep (Mathf.SmoothStep is an interpolation, not this).</summary>
        public static float HlslSmoothstep(float a, float b, float x)
        {
            float t = Mathf.Clamp01((x - a) / (b - a));
            return t * t * (3f - 2f * t);
        }

        /// <summary>CPU twin: illuminated fraction of the disc the shader draws for light direction l.</summary>
        public static double RenderedIlluminatedFraction(Vector3 dir, Vector3 l) =>
            (1.0 + Vector3.Dot(l.normalized, -dir.normalized)) / 2.0;

        /// <summary>CPU twin: position angle (from celestial north through east) of the bright limb's midpoint, degrees 0-360.</summary>
        public static double RenderedBrightLimbDeg(Vector3 dir, Vector3 celestialPole, Vector3 l)
        {
            SkyAxes(dir, celestialPole, out Vector3 n, out Vector3 e);
            double a = Math.Atan2(Vector3.Dot(l, e), Vector3.Dot(l, n)) * 180.0 / Math.PI;
            return a < 0 ? a + 360.0 : a;
        }

        /// <summary>Opposition surge: 1 at full Moon (phase angle 0), falling to 1 / (1 + A) away from it.</summary>
        public static float OppositionSurge(double phaseAngleDeg) =>
            (float)((1.0 + SurgeAmplitude * Math.Exp(-Math.Abs(phaseAngleDeg) / SurgeWidthDeg)) / (1.0 + SurgeAmplitude));

        /// <summary>
        /// Earthshine on the Moon's night side: the Earth seen from the Moon is lit by 1 - k (its phase is the
        /// complement of the Moon's), and it only shows once the Sun is down (fading in from 0 to -6 degrees).
        /// </summary>
        public static float Earthshine(double k, double sunAltDeg)
        {
            double down = Math.Max(0.0, Math.Min(1.0, sunAltDeg / EarthshineSunAltDeg));
            return (float)(EarthshineMax * Math.Max(0.0, 1.0 - k) * down);
        }

        // North (toward the celestial pole) and east on the sky around dir; east is left of north looking out.
        private static void SkyAxes(Vector3 dir, Vector3 celestialPole, out Vector3 n, out Vector3 e)
        {
            dir.Normalize();
            n = Vector3.ProjectOnPlane(celestialPole, dir);
            if (n.sqrMagnitude < 1e-10f) n = Vector3.ProjectOnPlane(Vector3.up, dir);
            n.Normalize();
            e = Vector3.Cross(dir, n);
        }

        /// <summary>
        /// Removes what an earlier build left (body spheres named by id, the planet points, their run-time meshes and
        /// materials) and empties the lookups, so a rebuild never doubles a body. Asset materials are never touched:
        /// only the run-time ones ("Body_*", "Rings_*") and meshes (sphere, points, ring) are destroyed.
        /// </summary>
        private void DropBuilt(IReadOnlyList<SkyBody> bodies)
        {
            var stale = new List<GameObject>();
            foreach (Transform c in transform)
            {
                bool built = c.name == PointsName || c.name == CoronaName;
                foreach (var b in bodies) if (b.Type != BodyType.Star && b.Id == c.name) { built = true; break; }
                if (built) stale.Add(c.gameObject);
            }
            foreach (var go in stale)
            {
                foreach (var r in go.GetComponentsInChildren<MeshRenderer>(true))
                {
                    var m = r.sharedMaterial;
                    if (m != null && (m.name.StartsWith("Body_", StringComparison.Ordinal) || m.name.StartsWith("Rings_", StringComparison.Ordinal)
                                      || m.name.StartsWith("Corona_", StringComparison.Ordinal)))
                        DestroyObj(m);
                }
                foreach (var f in go.GetComponentsInChildren<MeshFilter>(true))
                {
                    var mesh = f.sharedMesh;
                    if (mesh != null && (mesh.name == SphereMeshName || mesh.name == PointsName || mesh.name == RingMeshName || mesh.name == CoronaMeshName))
                        DestroyObj(mesh);
                }
                DestroyObj(go);
            }
            foreach (var m in _mats.Values) DestroyObj(m);
            _mats.Clear();
            _bodies.Clear();
            _planetIds.Clear();
            DestroyObj(_sphere);
            DestroyObj(_points);
            DestroyObj(_ringMesh);
            DestroyObj(_coronaMesh);
            _sphere = _points = _ringMesh = _coronaMesh = null;
            _ring = null;
            _corona = null;
            _ringJd = double.NaN; // the new ring has no geometry yet
            _pointRenderer = null;
        }

        private void OnDestroy()
        {
            foreach (var m in _mats.Values) DestroyObj(m);
            DestroyObj(_sphere);
            DestroyObj(_ringMesh);
            DestroyObj(_points);
            DestroyObj(_coronaMesh);
        }

        private static void DestroyObj(UnityEngine.Object o)
        {
            if (o == null) return;
            if (Application.isPlaying) Destroy(o); else DestroyImmediate(o);
        }
    }
}
