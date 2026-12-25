using System.Collections.Generic;
using StarDiscovery.Core;
using StarDiscovery.Game.UI;
using UnityEngine;
using UnityEngine.Rendering;

namespace StarDiscovery.Game.Sky
{
    /// <summary>
    /// The night's meteors (Core MeteorShowers: same night and place, same meteors) drawn in the naked-eye sky: a thin
    /// streak with a bright head and a fading tail moving away from its radiant; one brighter than mag -3 leaves a faint
    /// train for 1-2 s. Only meteors the location's sky allows (MeteorShowers.IsSeen: limit, extinction, mask) are drawn,
    /// and only at the 1x clock in the naked eye (at 60x a meteor would last a frame). Rebuilt every frame from the live
    /// clock, so a time skip simply shows the new moment's meteors. A left click within MeteorSighting.ClickWindowSec of
    /// a meteor, near its path, notes it (MeteorSighting.Record): the first one teaches "Meteor". Clicks come through
    /// SkyRig.ClickDirection, which gives one click to the nearest meteor or satellite only.
    /// </summary>
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public sealed class MeteorRenderer : MonoBehaviour
    {
        /// <summary>Share of the path behind the head that glows as the tail.</summary>
        public const float TailFraction = 0.35f;
        public const int StreakSegments = 10;
        public const float TrainFrom = 0.3f;

        private Mesh _mesh;
        private readonly List<Vector3> _pos = new List<Vector3>();
        private readonly List<Vector3> _nrm = new List<Vector3>();
        private readonly List<Vector4> _uv = new List<Vector4>();
        private readonly List<Color> _col = new List<Color>();
        private readonly List<int> _idx = new List<int>();
        private readonly List<Meteor> _active = new List<Meteor>();

        /// <summary>Meteors drawn by the last Apply (lit or trailing).</summary>
        public List<Meteor> Drawn { get; } = new List<Meteor>();
        public bool Showing { get; private set; }
        public Mesh Mesh => _mesh;

        private void EnsureMesh()
        {
            if (_mesh != null) return;
            _mesh = new Mesh { name = "Meteors", hideFlags = HideFlags.DontSave };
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

        /// <summary>
        /// Draws the meteors lit (or trailing) at jdUt from s's location, under s's naked-eye limit; rotation = the
        /// star field's (J2000 to horizontal). show = false clears them (telescope view, fast clock).
        /// </summary>
        public void Apply(SkySnapshot s, double jdUt, Quaternion rotation, Camera cam, bool show)
        {
            Showing = show;
            bool any = show && s != null && s.Location != null;
            _active.Clear();
            if (any) Active(jdUt, s.Location, s.EffectiveNelm, _active);
            ApplyMeteors(_active, jdUt, any ? s.Location : null, any ? s.EffectiveNelm : 0.0, rotation);
        }

        /// <summary>Draws the given meteors (already judged seen) at jdUt under limit nelm; null or empty clears.</summary>
        public void ApplyMeteors(IReadOnlyList<Meteor> meteors, double jdUt, Location loc, double nelm, Quaternion rotation)
        {
            EnsureMesh();
            transform.position = Vector3.zero;
            transform.rotation = Quaternion.identity;
            transform.localScale = Vector3.one;
            _pos.Clear(); _nrm.Clear(); _uv.Clear(); _col.Clear(); _idx.Clear();
            Drawn.Clear();
            if (meteors != null && loc != null)
                for (int i = 0; i < meteors.Count; i++) // indexed: no boxed enumerator per frame
                {
                    var m = meteors[i];
                    if (m.JdUt <= jdUt && jdUt <= m.EndJdUt + m.TrainSec / 86400.0) Add(m, jdUt, loc, nelm, rotation);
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

        /// <summary>The seen meteors lit at jdUt, or within their train's time after it (a new list; tests).</summary>
        public static List<Meteor> Active(double jdUt, Location loc, double nelm)
        {
            var list = new List<Meteor>();
            Active(jdUt, loc, nelm, list);
            return list;
        }

        /// <summary>Adds the seen meteors lit at jdUt (or trailing) to list; allocates nothing once the night is built.</summary>
        public static void Active(double jdUt, Location loc, double nelm, List<Meteor> list)
        {
            var night = MeteorShowers.Night(MeteorShowers.NightKey(jdUt, loc), loc);
            double from = jdUt - 3.0 / 86400.0; // longest life: 1 s lit + 2 s train
            int i = FirstAtOrAfter(night, from);
            for (; i < night.Count; i++)
            {
                var m = night[i];
                if (m.JdUt > jdUt) break;
                if (jdUt > m.EndJdUt + m.TrainSec / 86400.0) continue;
                if (MeteorShowers.IsSeen(m, loc, nelm)) list.Add(m);
            }
        }

        private static int FirstAtOrAfter(IReadOnlyList<Meteor> list, double jd)
        {
            int lo = 0, hi = list.Count;
            while (lo < hi)
            {
                int mid = (lo + hi) / 2;
                if (list[mid].JdUt < jd) lo = mid + 1; else hi = mid;
            }
            return lo;
        }

        /// <summary>Light of the head relative to the limit (1 at the limit), as the eye takes it: f^0.4, 0.3 .. 6.</summary>
        public static float HeadLight(double apparentMag, double nelm) =>
            Mathf.Clamp(0.5f * Mathf.Pow((float)System.Math.Pow(10.0, -0.4 * (apparentMag - nelm)), 0.4f), 0.3f, 6f);

        /// <summary>Streak half width in px: 0.8 at the limit, up to 2.2 for a fireball.</summary>
        public static float HalfWidthPx(double apparentMag, double nelm) =>
            Mathf.Clamp(0.8f + 0.25f * (float)(nelm - apparentMag), 0.8f, 2.2f);

        /// <summary>Colour by speed: slow yellow-orange, fast blue-green.</summary>
        public static Color SpeedColor(double t) =>
            Color.Lerp(new Color(1f, 0.78f, 0.5f), new Color(0.65f, 1f, 0.85f), Mathf.Clamp01((float)t));

        /// <summary>The meteor's brightness over its flight, x = 0..1: rises fast, peaks late, dies away.</summary>
        public static float LightCurve(float x) => x <= 0f || x >= 1f ? 0f : Mathf.Pow(Mathf.Sin(Mathf.PI * Mathf.Pow(x, 0.8f)), 0.8f);

        private void Add(Meteor m, double jdUt, Location loc, double nelm, Quaternion rot)
        {
            Vector3 a = rot * SkyMath.MeshVector(m.Start.RaDeg, m.Start.DecDeg);
            Vector3 b = rot * SkyMath.MeshVector(m.End.RaDeg, m.End.DecDeg);
            var mid = MeteorShowers.MidHorizontal(m, loc);
            double mag = MeteorShowers.ApparentMag(m, loc, mid.AltDeg);
            float head = HeadLight(mag, nelm);
            float halfW = HalfWidthPx(mag, nelm);
            Color hue = SpeedColor(m.ColorT);
            double age = (jdUt - m.JdUt) * 86400.0;
            float x = (float)(age / m.DurationSec);
            Drawn.Add(m);

            if (x < 1f)
            {
                float l = LightCurve(x) * head;
                float tail = Mathf.Max(0f, x - TailFraction);
                Ribbon(a, b, tail, x, halfW, hue * l, 0f);
                Color hc = Color.Lerp(hue, Color.white, 0.6f) * l;
                Quad(Slerp(a, b, x), (b - a).normalized, halfW * 2.5f, hc);
            }
            else if (m.TrainSec > 0)
            {
                float f = 1f - (float)((age - m.DurationSec) / m.TrainSec);
                if (f <= 0f) return;
                Color train = new Color(0.55f, 1f, 0.7f) * (0.12f * Mathf.Sqrt(head) * f * f);
                Ribbon(a, b, TrainFrom, 1f, halfW * 1.6f, train, 2f);
            }
        }

        private static Vector3 Slerp(Vector3 a, Vector3 b, float t) => Vector3.Slerp(a, b, t).normalized;

        // A ribbon along the arc a->b from fraction f0 to f1; along runs 0..1 over it.
        private void Ribbon(Vector3 a, Vector3 b, float f0, float f1, float halfPx, Color c, float kind)
        {
            if (f1 - f0 < 1e-4f) return;
            int start = _pos.Count;
            for (int i = 0; i <= StreakSegments; i++)
            {
                float u = (float)i / StreakSegments;
                float f = Mathf.Lerp(f0, f1, u);
                Vector3 p = Slerp(a, b, f);
                Vector3 t = (Slerp(a, b, Mathf.Min(1f, f + 0.01f)) - Slerp(a, b, Mathf.Max(0f, f - 0.01f))).normalized;
                for (int side = -1; side <= 1; side += 2)
                {
                    _pos.Add(p);
                    _nrm.Add(t);
                    _uv.Add(new Vector4(u, side, halfPx, kind));
                    _col.Add(c);
                }
            }
            for (int i = 0; i < StreakSegments; i++)
            {
                int v = start + 2 * i;
                _idx.Add(v); _idx.Add(v + 1); _idx.Add(v + 2);
                _idx.Add(v + 1); _idx.Add(v + 3); _idx.Add(v + 2);
            }
        }

        private void Quad(Vector3 p, Vector3 t, float halfPx, Color c)
        {
            int start = _pos.Count;
            for (int i = 0; i < 4; i++)
            {
                float cx = (i & 1) == 0 ? -1f : 1f, cy = (i & 2) == 0 ? -1f : 1f;
                _pos.Add(p);
                _nrm.Add(t);
                _uv.Add(new Vector4(cx, cy, halfPx, 1f));
                _col.Add(c);
            }
            _idx.Add(start); _idx.Add(start + 1); _idx.Add(start + 2);
            _idx.Add(start + 1); _idx.Add(start + 3); _idx.Add(start + 2);
        }

        // ---- clicking a meteor ----

        /// <summary>
        /// A click toward aim (naked eye) at the live clock: notes the meteor whose path it is near (lit or ended at most
        /// MeteorSighting.ClickWindowSec ago), saves, and shows the first meteor's card or a short notice. Returns the
        /// sighting (null when no meteor was there or it was noted already).
        /// </summary>
        public SightingResult ClickDirection(Horizontal aim)
        {
            var m = Nearest(aim, out _);
            return m != null ? Note(m) : null;
        }

        /// <summary>
        /// The meteor a click toward aim would note (seen, lit or ended at most MeteorSighting.ClickWindowSec ago, its
        /// path within MeteorSighting.ClickToleranceDeg) and how far the click is from its path; null when none.
        /// </summary>
        public Meteor Nearest(Horizontal aim, out double distDeg)
        {
            distDeg = double.PositiveInfinity;
            var root = GameRoot.Instance;
            if (root == null || root.Snapshot == null) return null;
            var loc = root.CurrentLocation;
            double jd = root.NowJdUt;
            var clicked = Coords.HorizontalToJ2000(aim, jd, loc);
            var m = MeteorShowers.Pick(MeteorShowers.Night(MeteorShowers.NightKey(jd, loc), loc), clicked, jd, loc, root.Snapshot.EffectiveNelm,
                MeteorSighting.ClickWindowSec, MeteorSighting.ClickToleranceDeg);
            if (m != null) distDeg = MeteorShowers.DistanceToPathDeg(clicked, m.Start, m.End);
            return m;
        }

        /// <summary>
        /// Notes meteor m at the live clock: saves, and shows the first meteor's card or a short notice; a shower on
        /// Tonight's card pays its bonus once. Null when noted already.
        /// </summary>
        public SightingResult Note(Meteor m)
        {
            var root = GameRoot.Instance;
            if (root == null || m == null) return null;
            var loc = root.CurrentLocation;
            int night = MeteorShowers.NightKey(root.NowJdUt, loc);
            var r = MeteorSighting.Record(root.Progress, root.Content, m, night, loc.Id, root.IsLive); // Live sky: no money
            if (r == null) return null;
            root.Save();
            string notice = null;
            if (r.NewWord)
            {
                var card = FindFirstObjectByType<CongratsCard>();
                if (card != null) card.Show(r.CardTitle, r.CardLine, r.ArticleId);
            }
            else
            {
                int n = MeteorSighting.NotesFor(root.Progress, night, loc.Id).Count;
                notice = r.MoneyDelta > 0 ? LiveSky.PaidText(r.MoneyDelta)
                    : n == MeteorSighting.NeedMeteors ? MeteorSighting.TraceTipText : MeteorSighting.NotedText;
            }
            // a shower on Tonight's card pays its bonus once: one notice, the one above with the bonus after it (ruling R10)
            if (TonightHooks.MeteorNoted(root, root.NowJdUt, notice) <= 0 && notice != null) UiScreens.ShowNotice(notice);
            return r;
        }
    }
}
