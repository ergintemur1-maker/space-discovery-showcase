using StarDiscovery.Core;
using UnityEngine;
using UnityEngine.Rendering;

namespace StarDiscovery.Game.Sky
{
    /// <summary>
    /// The catalog star field: one mesh of camera-facing quads (4 vertices per star) built once from J2000 unit vectors.
    /// Orient() sets the object's rotation from precession, LST and latitude, so there is no per-star CPU work per frame.
    /// The StarField shader billboards, refracts, culls (VMag above the limit, apparent altitude at or below 0) and
    /// shades each star. Reused by the telescope view (Task 16) with its own limit and FOV.
    /// </summary>
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public sealed class StarFieldRenderer : MonoBehaviour
    {
        public static readonly int LimitMagId = Shader.PropertyToID("_LimitMag");
        public static readonly int FovDegId = Shader.PropertyToID("_FovDeg");
        public static readonly int SeeingId = Shader.PropertyToID("_SeeingArcsec");
        public static readonly int MaxSigmaId = Shader.PropertyToID("_MaxSigmaPx");
        public static readonly int ExtinctionKId = Shader.PropertyToID("_ExtinctionK");
        public static readonly int ReddeningId = Shader.PropertyToID("_ReddeningBV");
        public static readonly int DefocusPxId = Shader.PropertyToID("_DefocusPx");
        public static readonly int AiryPxId = Shader.PropertyToID("_AiryPx");
        public static readonly int AiryRingId = Shader.PropertyToID("_AiryRing");
        public static readonly int FringeId = Shader.PropertyToID("_Fringe");
        public static readonly int FringeMagId = Shader.PropertyToID("_FringeMag");
        /// <summary>The shader's quad spans +-3 sigma: a point is drawn at most 6 sigma wide.</summary>
        public const float QuadSigmas = 6f;

        private Mesh _mesh;
        private Vector3[] _localDirs;
        private float[] _mags;
        private Vector4[] _uv0;
        private int[] _variables = new int[0];
        private MaterialPropertyBlock _mpb;
        private TileStarField _faint;

        public double LimitingMagnitude { get; private set; } = 3.0;
        public float FovDeg { get; private set; } = 60f;
        public double SeeingArcsec { get; private set; } = 2.0;
        /// <summary>V extinction (mag per airmass) pushed to the shader (Location.ExtinctionV).</summary>
        public float ExtinctionK { get; private set; }
        /// <summary>B - V reddening per airmass pushed to the shader (Location.ReddeningBV).</summary>
        public float ReddeningBV { get; private set; }
        public int StarCount => _mags?.Length ?? 0;
        /// <summary>Cap on a star's drawn width, pixels (0 = the material's own cap).</summary>
        public float MaxPointPx { get; private set; }
        /// <summary>The _MaxSigmaPx pushed to the shader (0 = the material's own).</summary>
        public float MaxSigmaPx => MaxPointPx > 0f ? MaxPointPx / QuadSigmas : 0f;

        /// <summary>Telescope optics pushed to the shader (all 0 in the naked eye): defocus blur diameter, px.</summary>
        public float DefocusPx { get; private set; }
        /// <summary>Airy dark-ring radius, px (the core never draws smaller).</summary>
        public float AiryPx { get; private set; }
        /// <summary>The faint first Airy ring is drawn (stars brighter than V 2).</summary>
        public bool AiryRing { get; private set; }
        /// <summary>Colour fringe strength (stars brighter than V 1).</summary>
        public float Fringe { get; private set; }

        /// <summary>Telescope optics for the shader (see StarField.shader); the naked eye never calls this (all 0).</summary>
        public void SetOptics(float defocusPx, float airyPx, bool airyRing, float fringe)
        {
            DefocusPx = Mathf.Max(0f, defocusPx); AiryPx = Mathf.Max(0f, airyPx); AiryRing = airyRing; Fringe = Mathf.Max(0f, fringe);
            Push();
        }

        /// <summary>The faint Tycho-2 field stars drawn with this field's material (null until a limit first reaches them).</summary>
        public TileStarField Faint => _faint;

        public void SetLimitingMagnitude(double m) { LimitingMagnitude = m; Push(); }

        /// <summary>How many times ApplyVariables has uploaded the star mesh's uv0 (tests).</summary>
        public int MeshUploads { get; private set; }

        /// <summary>The magnitude the field draws catalogue star catalogIndex with (the last ApplyVariables).</summary>
        public float MagnitudeOf(int catalogIndex) => _mags[catalogIndex];

        /// <summary>
        /// Gives each variable star (VariableStars) the magnitude snapshot s has for it now: the quad's uv0.z and the CPU
        /// mirror. Uploads uv0 once, and only when one moved more than 0.005; otherwise nothing is written or allocated.
        /// Catalogue stars follow the solar system in s.Bodies in catalogue order.
        /// </summary>
        public void ApplyVariables(SkySnapshot s)
        {
            if (_mesh == null || s == null || _variables.Length == 0) return;
            bool changed = false;
            for (int k = 0; k < _variables.Length; k++)
            {
                int i = _variables[k];
                int b = SkyModel.SolarSystemCount + i;
                if (b >= s.Bodies.Count) continue;
                float m = (float)s.Bodies[b].Magnitude;
                if (Mathf.Abs(m - _mags[i]) <= 0.005f) continue;
                _mags[i] = m;
                for (int v = i * 4; v < i * 4 + 4; v++) _uv0[v].z = m;
                changed = true;
            }
            if (!changed) return;
            _mesh.SetUVs(0, _uv0);
            MeshUploads++;
        }

        /// <summary>
        /// Shows the Tycho-2 tiles around cam's view with this field's properties: past BSC5's 6.5 the full layers
        /// (telescopes, very dark naked-eye skies), and between the file's BrightestV (~5.95) and 6.5 only the bright
        /// gap (the few Tycho stars brighter than 6.5 that BSC5 lacks). groupLevel: 0 loads single tiles (telescope
        /// fields), 2 loads 16-tile groups (naked-eye fields). Call after the Set* calls of the frame. Never throws: a
        /// missing or broken tile file only switches the faint stars off.
        /// </summary>
        public void UpdateFaint(Camera cam, int groupLevel)
        {
            try
            {
                var tiles = LimitingMagnitude > MinFaintLimit ? StarTileSource.Shared : null;
                if (tiles == null) { if (_faint != null) _faint.HideView(); return; }
                if (_faint == null) _faint = TileStarField.Attach(this, groupLevel);
                if (_mpb == null) Push();
                _faint.UpdateView(tiles, cam.transform.forward, TileStarField.HalfDiagonalDeg(cam), LimitingMagnitude, _mpb);
            }
            catch (System.Exception e)
            {
                if (!_faintErrorLogged) Debug.LogWarning("[StarTiles] faint stars skipped: " + e.Message);
                _faintErrorLogged = true;
            }
        }

        /// <summary>Below this limit no Tycho star can show (the brightest in the file is V 5.95): the file is not opened.</summary>
        public const double MinFaintLimit = 5.5;
        private bool _faintErrorLogged;
        public void SetFov(float deg) { FovDeg = deg; Push(); }
        public void SetSeeing(double arcsec) { SeeingArcsec = arcsec; Push(); }
        /// <summary>Extinction and reddening of loc's air (see Core Extinction).</summary>
        public void SetExtinction(Location loc)
        {
            ExtinctionK = (float)(loc?.ExtinctionV ?? 0.0);
            ReddeningBV = (float)(loc?.ReddeningBV ?? 0.0);
            Push();
        }

        /// <summary>
        /// CPU twin of the shader's extinction (float, like the GPU): Kasten-Young airmass of the apparent altitude
        /// (deg, held at 0 below the horizon), V + k (X - X_zenith).
        /// </summary>
        public static float DrawnMag(float mag, float appAltDeg, float k)
        {
            float h = Mathf.Clamp(appAltDeg, 0f, 90f);
            float x = 1f / (Mathf.Sin(h * Mathf.Deg2Rad) + 0.50572f * Mathf.Pow(h + 6.07995f, -1.6364f));
            return mag + k * Mathf.Max(0f, x - 0.99971f);
        }

        /// <summary>
        /// CPU twin of the shader's peak brightness (linear, before seeing spread and twinkle) of a star d = limit - V
        /// magnitudes above the limit, with material m's constants.
        /// </summary>
        public static float PeakFor(float d, Material m)
        {
            float flux = Mathf.Pow(10f, 0.4f * d);
            float fade = m.GetFloat("_FadeMag");
            float t = Mathf.Clamp01(d / Mathf.Max(1e-6f, fade));
            float ramp = t * t * (3f - 2f * t);
            float baseSigma = m.GetFloat("_SigmaPx") * Mathf.Pow(flux, m.GetFloat("_SizeExp"));
            float sigma = Mathf.Min(m.GetFloat("_MaxSigmaPx"), baseSigma);
            float peak = m.GetFloat("_Gain") * Mathf.Pow(flux, m.GetFloat("_GainExp")) * Mathf.Lerp(m.GetFloat("_LimitDim"), 1f, ramp)
                         + m.GetFloat("_FaintLift") * ramp;
            return peak * (baseSigma * baseSigma) / (sigma * sigma);
        }
        public void SetMaxPointPx(float px) { MaxPointPx = Mathf.Max(0f, px); Push(); }

        /// <summary>Builds the star mesh. Call once per catalog.</summary>
        public void Build(StarCatalog catalog)
        {
            var stars = catalog.Stars;
            int n = stars.Count;
            _localDirs = new Vector3[n];
            _mags = new float[n];
            var pos = new Vector3[n * 4];
            var uv0 = new Vector4[n * 4];
            var uv1 = new Vector2[n * 4];
            var col = new Color[n * 4];
            var idx = new int[n * 6];
            bool linear = QualitySettings.activeColorSpace == ColorSpace.Linear;
            var rng = new System.Random(15);
            for (int i = 0; i < n; i++)
            {
                var s = stars[i];
                var d = SkyMath.MeshVector(s.RaDeg, s.DecDeg);
                _localDirs[i] = d;
                _mags[i] = (float)s.VMag;
                var c = SkyMath.BvToColor(s.Bv);
                if (linear) c = c.linear;
                float seed = (float)rng.NextDouble();
                WriteQuad(i, d, (float)s.VMag, seed, 1f, c, pos, uv0, uv1, col, idx);
            }
            _uv0 = uv0;
            var vars = new System.Collections.Generic.List<int>();
            foreach (var v in VariableStars.All)
                for (int i = 0; i < n; i++) if (stars[i].Hr == v.Hr) { vars.Add(i); break; }
            _variables = vars.ToArray();
            _mesh = MakeMesh("StarField", pos, uv0, uv1, col, idx, _mesh);
            GetComponent<MeshFilter>().sharedMesh = _mesh;
            Push();
        }

        /// <summary>Points the field for jdUt at loc (rotation only; the shader places stars around the camera).</summary>
        public void Orient(double jdUt, Location loc)
        {
            transform.rotation = SkyMath.HorizonRotation(jdUt, loc);
        }

        /// <summary>Rendered apparent direction of catalog star i: transform rotation, then the shader's refraction.</summary>
        public Vector3 RenderedDirection(int i) => SkyMath.Refract(transform.rotation * _localDirs[i]);

        /// <summary>
        /// CPU mirror of what the shader draws and the skyline does not hide: V seen through the air (DrawnMag) at or
        /// below the limit, apparent altitude above 0 and above the location's mask at that azimuth.
        /// </summary>
        public int CountDrawn(Location loc, double limitMag)
        {
            int count = 0;
            float lim = (float)limitMag; // the shader compares in float (a V = 6.40 star is drawn at a 6.4 limit)
            for (int i = 0; i < _mags.Length; i++)
            {
                if (_mags[i] > lim) continue;
                var h = SkyMath.ToHorizontal(RenderedDirection(i));
                if (DrawnMag(_mags[i], (float)h.AltDeg, ExtinctionK) > lim) continue;
                if (h.AltDeg > 0.0 && h.AltDeg > loc.MaskAltAt(h.AzDeg)) count++;
            }
            return count;
        }

        private void Push()
        {
            var r = GetComponent<MeshRenderer>();
            if (r == null) return;
            if (_mpb == null) _mpb = new MaterialPropertyBlock();
            r.GetPropertyBlock(_mpb);
            _mpb.SetFloat(LimitMagId, (float)LimitingMagnitude);
            _mpb.SetFloat(FovDegId, FovDeg);
            _mpb.SetFloat(SeeingId, (float)SeeingArcsec);
            _mpb.SetFloat(ExtinctionKId, ExtinctionK);
            _mpb.SetFloat(ReddeningId, ReddeningBV);
            if (MaxPointPx > 0f) _mpb.SetFloat(MaxSigmaId, MaxSigmaPx);
            _mpb.SetFloat(DefocusPxId, DefocusPx);
            _mpb.SetFloat(AiryPxId, AiryPx);
            _mpb.SetFloat(AiryRingId, AiryRing ? 1f : 0f);
            _mpb.SetFloat(FringeId, Fringe);
            r.SetPropertyBlock(_mpb);
        }

        internal static void WriteQuad(int i, Vector3 dir, float mag, float seed, float twinkle, Color c,
            Vector3[] pos, Vector4[] uv0, Vector2[] uv1, Color[] col, int[] idx)
        {
            int v = i * 4;
            for (int k = 0; k < 4; k++)
            {
                pos[v + k] = dir;
                float cx = (k == 1 || k == 2) ? 1f : -1f;
                float cy = (k >= 2) ? 1f : -1f;
                uv0[v + k] = new Vector4(cx, cy, mag, seed);
                uv1[v + k] = new Vector2(twinkle, 0f);
                col[v + k] = c;
            }
            if (idx == null) return;
            int t = i * 6;
            idx[t] = v; idx[t + 1] = v + 2; idx[t + 2] = v + 1;
            idx[t + 3] = v; idx[t + 4] = v + 3; idx[t + 5] = v + 2;
        }

        internal static Mesh MakeMesh(string name, Vector3[] pos, Vector4[] uv0, Vector2[] uv1, Color[] col, int[] idx, Mesh reuse)
        {
            var m = reuse != null ? reuse : new Mesh { name = name };
            m.Clear();
            m.indexFormat = pos.Length > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            m.SetVertices(pos);
            m.SetUVs(0, uv0);
            m.SetUVs(1, uv1);
            m.SetColors(col);
            m.SetTriangles(idx, 0, false);
            // Stars are placed around the camera in the shader; never frustum-cull the object.
            m.bounds = new Bounds(Vector3.zero, Vector3.one * 1e6f);
            return m;
        }

        private void OnDestroy()
        {
            if (_mesh != null)
            {
                if (Application.isPlaying) Destroy(_mesh); else DestroyImmediate(_mesh);
            }
        }
    }
}
