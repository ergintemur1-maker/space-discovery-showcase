using System.Collections.Generic;
using StarDiscovery.Core;
using StarDiscovery.Game.UI;
using UnityEngine;
using UnityEngine.Rendering;

namespace StarDiscovery.Game.Sky
{
    /// <summary>
    /// Satellites in the naked-eye sky: steady points (no blink) moving with the live clock, as bright as their seen
    /// magnitude (range, phase, extinction) allows under the limit, fading out (and a little redder) at Earth's shadow
    /// edge mid-sky; a train shows as a string of beads. The points come from ActiveSource (game time: Source = SatelliteSim.GameTime;
    /// Live sky: only real satellites, GameRoot's TleCache, none without fresh data), or from ApplyPoints with any list. Rebuilt each
    /// frame into reused lists (nothing allocated per frame). Drawn with the Meteor shader's round head quads on the
    /// stars' sphere, so roofs hide them alike. A left click within SatelliteSighting.ClickToleranceDeg logs the satellite
    /// (SatelliteSighting.Record): the first one teaches "Satellite". Clicks come through SkyRig.ClickDirection, which
    /// gives one click to the nearest meteor or satellite only.
    /// </summary>
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public sealed class SatelliteRenderer : MonoBehaviour
    {
        /// <summary>Point half size in px at the limit; brighter ones grow up to MaxHalfPx.</summary>
        public const float MinHalfPx = 2.4f, MaxHalfPx = 4.5f;

        private Mesh _mesh;
        private readonly List<Vector3> _pos = new List<Vector3>();
        private readonly List<Vector3> _nrm = new List<Vector3>();
        private readonly List<Vector4> _uv = new List<Vector4>();
        private readonly List<Color> _col = new List<Color>();
        private readonly List<int> _idx = new List<int>();
        private readonly List<SatellitePoint> _points = new List<SatellitePoint>();
        private readonly List<SatellitePoint> _pick = new List<SatellitePoint>();

        /// <summary>Where the satellites come from in game time (the simulation by default).</summary>
        public ISatelliteSource Source { get; set; } = SatelliteSim.GameTime;
        /// <summary>Live sky's source when set (tests); else GameRoot's TleCache (real satellites, none without data).</summary>
        public ISatelliteSource LiveSource { get; set; }

        /// <summary>
        /// The source now: in Live sky only real satellites (LiveSource, or the TleCache's; none when there is no
        /// fresh data, never the simulated ones), in game time Source.
        /// </summary>
        public ISatelliteSource ActiveSource
        {
            get
            {
                var root = GameRoot.Instance;
                if (root == null || !root.IsLive) return Source;
                if (LiveSource != null) return LiveSource;
                return root.Satellites != null ? root.Satellites.LiveSource : RealSatelliteSource.Empty;
            }
        }
        /// <summary>The naked-eye camera the satellites are drawn for (the last Apply's); a logged one's picture is taken with it.</summary>
        public Camera ViewCamera { get; set; }
        /// <summary>Forces knowledge-only discoveries (no money); Live sky (GameRoot.IsLive) counts as well.</summary>
        public bool LiveSky { get; set; }

        /// <summary>Points drawn by the last Apply.</summary>
        public List<SatellitePoint> Drawn { get; } = new List<SatellitePoint>();
        public bool Showing { get; private set; }
        public Mesh Mesh => _mesh;

        private void EnsureMesh()
        {
            if (_mesh != null) return;
            _mesh = new Mesh { name = "Satellites", hideFlags = HideFlags.DontSave };
            _mesh.MarkDynamic();
            GetComponent<MeshFilter>().sharedMesh = _mesh;
            var r = GetComponent<MeshRenderer>();
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
        }

        private void OnDestroy()
        {
            if (_mesh != null) { if (Application.isPlaying) Destroy(_mesh); else DestroyImmediate(_mesh); }
        }

        /// <summary>Draws Source's satellites at jdUt from s's location under s's naked-eye limit; show = false clears them.</summary>
        public void Apply(SkySnapshot s, double jdUt, Camera cam, bool show)
        {
            Showing = show;
            if (cam != null) ViewCamera = cam;
            var src = show ? ActiveSource : null;
            bool any = show && s != null && s.Location != null && src != null;
            _points.Clear();
            if (any) src.Fill(jdUt, s.Location, s.EffectiveNelm, _points);
            ApplyPoints(_points, any ? s.EffectiveNelm : 0.0);
        }

        /// <summary>Draws the given points (already judged seen) under limit nelm; null or empty clears.</summary>
        public void ApplyPoints(IReadOnlyList<SatellitePoint> points, double nelm)
        {
            EnsureMesh();
            transform.position = Vector3.zero;
            transform.rotation = Quaternion.identity;
            transform.localScale = Vector3.one;
            _pos.Clear(); _nrm.Clear(); _uv.Clear(); _col.Clear(); _idx.Clear();
            Drawn.Clear();
            if (points != null)
                for (int i = 0; i < points.Count; i++) // indexed: no boxed enumerator per frame
                {
                    var p = points[i];
                    Drawn.Add(p);
                    AddPoint(p, nelm);
                }
            _mesh.Clear();
            if (_pos.Count == 0) return;
            _mesh.SetVertices(_pos);
            _mesh.SetNormals(_nrm);
            _mesh.SetUVs(0, _uv);
            _mesh.SetColors(_col);
            _mesh.SetTriangles(_idx, 0);
            _mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 1e5f);
        }

        /// <summary>Light of a point relative to the limit (1 at the limit), as the eye takes it: f^0.4, 0.35 .. 5.</summary>
        public static float PointLight(double mag, double nelm) =>
            Mathf.Clamp(0.55f * Mathf.Pow((float)System.Math.Pow(10.0, -0.4 * (mag - nelm)), 0.4f), 0.35f, 5f);

        /// <summary>Point half size in px: MinHalfPx at the limit, growing 0.3 px a magnitude brighter.</summary>
        public static float HalfPx(double mag, double nelm) => Mathf.Clamp(MinHalfPx + 0.3f * (float)(nelm - mag), MinHalfPx, MaxHalfPx);

        /// <summary>Sunlight on a satellite: near-white, warmer as it slips into Earth's shadow (the light grazes the air).</summary>
        public static Color Tint(double lit)
        {
            float t = Mathf.Clamp01((float)lit);
            return Color.Lerp(new Color(1f, 0.55f, 0.35f), new Color(1f, 0.97f, 0.92f), t * t);
        }

        private void AddPoint(in SatellitePoint p, double nelm)
        {
            Vector3 dir = SkyMath.Refract(SkyMath.ToUnity(p.Pos));
            // Any direction across the line of sight orients the (round) quad.
            Vector3 side = Vector3.Cross(dir, Vector3.up);
            if (side.sqrMagnitude < 1e-6f) side = Vector3.right;
            side.Normalize();
            float light = PointLight(p.Mag, nelm);
            Color c = Tint(p.Lit) * light;
            float half = HalfPx(p.Mag, nelm);
            int start = _pos.Count;
            for (int i = 0; i < 4; i++)
            {
                float cx = (i & 1) == 0 ? -1f : 1f, cy = (i & 2) == 0 ? -1f : 1f;
                _pos.Add(dir);
                _nrm.Add(side);
                _uv.Add(new Vector4(cx, cy, half, 1f)); // kind 1: the Meteor shader's round head glow
                _col.Add(c);
            }
            _idx.Add(start); _idx.Add(start + 1); _idx.Add(start + 2);
            _idx.Add(start + 1); _idx.Add(start + 3); _idx.Add(start + 2);
        }

        // ---- clicking a satellite ----

        /// <summary>
        /// A click toward aim (naked eye, refracted direction) at the live clock: logs the seen satellite nearest it
        /// within SatelliteSighting.ClickToleranceDeg, saves, and shows the first one's card or a short notice. Returns
        /// the sighting (null when none was there or it was logged already).
        /// </summary>
        public SightingResult ClickDirection(Horizontal aim) =>
            Nearest(aim, out var p, out _) ? Log(p) : null;

        /// <summary>
        /// The seen satellite nearest a click toward aim (refracted, as drawn) within SatelliteSighting.ClickToleranceDeg,
        /// and how far the click is from it; false when none.
        /// </summary>
        public bool Nearest(Horizontal aim, out SatellitePoint point, out double distDeg)
        {
            point = default;
            distDeg = double.PositiveInfinity;
            var root = GameRoot.Instance;
            var src = ActiveSource;
            if (root == null || root.Snapshot == null || src == null) return false;
            src.Fill(root.NowJdUt, root.CurrentLocation, root.Snapshot.EffectiveNelm, _pick);
            // The points are geometric; the click is where they are drawn (refracted).
            var trueAim = new Horizontal(aim.AltDeg - Coords.RefractionDeg(aim.AltDeg), aim.AzDeg);
            int i = SatelliteSim.Pick(_pick, trueAim, SatelliteSighting.ClickToleranceDeg);
            if (i < 0) return false;
            point = _pick[i];
            distDeg = Coords.SeparationDeg(point.Pos, trueAim);
            return true;
        }

        /// <summary>
        /// Logs satellite p at the live clock with a picture of the naked-eye view (Snapshots.Take on ViewCamera): saves,
        /// and shows the first one's card or a short notice ("again" when it is logged already: then null). Either way a pass on Tonight's card pays its bonus once (TonightHooks).
        /// </summary>
        public SightingResult Log(in SatellitePoint p)
        {
            var root = GameRoot.Instance;
            if (root == null) return null;
            double jd = root.NowJdUt;
            var r = SatelliteSighting.Record(root.Progress, root.Content, p, jd, root.CurrentLocation.Id, LiveSky || root.IsLive);
            if (r == null)
            {
                // a listed pass counts even when logged already: one notice, "Halden Station again. Tonight bonus: +$15."
                string again = SatelliteSighting.AgainText(p.Name);
                if (TonightHooks.SatelliteLogged(root, p.LogId, jd, again) <= 0) UiScreens.ShowNotice(again);
                return null;
            }
            r.Entry.SnapshotFile = Snapshots.Take(root, ViewCamera); // null when there is no picture: still logged
            root.Save();
            string notice = null;
            if (r.NewWord)
            {
                var card = FindFirstObjectByType<CongratsCard>();
                if (card != null) card.Show(r.CardTitle, r.CardLine, r.ArticleId);
            }
            else notice = r.MoneyDelta > 0 ? Core.LiveSky.PaidText(r.MoneyDelta) : SatelliteSighting.LoggedText(p.Name);
            // one notice: "Halden Station logged. Tonight bonus: +$15." (ruling R10)
            if (TonightHooks.SatelliteLogged(root, p.LogId, jd, notice) <= 0 && notice != null) UiScreens.ShowNotice(notice);
            return r;
        }
    }
}
