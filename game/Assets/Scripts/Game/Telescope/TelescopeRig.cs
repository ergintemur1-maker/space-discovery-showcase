using System;
using System.Collections.Generic;
using StarDiscovery.Core;
using StarDiscovery.Game.Locations;
using UnityEngine;

namespace StarDiscovery.Game.Telescope
{
    /// <summary>
    /// The real telescope beside the player (Plan 2b): Blender-made GLBs (art/blender/scripts/telescope_50.py and
    /// telescope_80.py), one model per telescope, standing on the ground at the location's ScopeStand (AzDeg, DistM from
    /// the eye), on the Foreground layer, so the naked eye sees it and the finder/eyepiece cameras never do. Only the
    /// model of the scope in use shows: buying the 80 mm (Shop grants telescope:scope_80, which makes it the scope in
    /// use) swaps it in on the next Sync, keeping the tube's aim, eyepiece and filter.
    /// Model nodes (Tasks 3, 5): Mount (the tripod head: 1.10 m up on the 50 mm, 1.15 m on the 80 mm; the GLB root is the
    /// ground) / AzPivot (turns about up; the 80 mm's stands on a 0.25 m pier) / AltPivot (turns about local right) / Tube
    /// (optical axis = local forward) with Eyepiece_&lt;id&gt; and SolarFilm under it; all rest unrotated with the tube
    /// level, pointing north. The rig root stays unturned: the leg gap (az 325 from the stand) faces the player.
    /// In Play it mirrors the TelescopeController every frame: the scope in use (Show), the eyepiece (SetEyepiece),
    /// the solar filter (SetFilter) and the telescope's own aim (PointAt; not the naked-eye look, so the tube stays put
    /// while you look around). The tube turns there at most TurnDegPerSecond, slowing down at the end; alt is clamped to
    /// MinAltDeg..MaxAltDeg. Outside Play nothing runs on its own (tests and the setup call the methods).
    /// </summary>
    public sealed class TelescopeRig : MonoBehaviour
    {
        public const float MinAltDeg = -5f;
        public const float MaxAltDeg = 88f;
        public const float TurnDegPerSecond = 60f;
        /// <summary>Ease-out at the end of a turn: the remaining angle shrinks by e per 1/EaseRate seconds.</summary>
        public const float EaseRate = 4f;
        /// <summary>Remaining angle (deg) below which the tube snaps onto the aim.</summary>
        public const float SnapDeg = 0.01f;

        public const string MountName = "Mount";
        public const string AzPivotName = "AzPivot";
        public const string AltPivotName = "AltPivot";
        public const string TubeName = "Tube";
        public const string SolarFilmName = "SolarFilm";
        public const string EyepiecePrefix = "Eyepiece_";
        public const string FinderName = "Finder";
        /// <summary>Eye relief: the eye sits this far (m) behind the eyepiece's (or the finder's) eye lens.</summary>
        public const float EyeReliefM = 0.02f;
        /// <summary>
        /// The finder: the head comes in from behind it and this much outward (away from the tube) per metre back,
        /// so it never brushes the focuser and the diagonal behind the tube.
        /// </summary>
        public const float FinderOutward = 2.0f;

        [Serializable]
        public struct Model
        {
            public string TelescopeId;
            public GameObject Root;
        }

        [SerializeField] private TelescopeController controller;
        [SerializeField] private LocationRig location;
        [Tooltip("Location used outside Play mode (editor, tests); in Play the GameRoot's current location wins.")]
        public string LocationId = "istanbul_street";
        [SerializeField] private Model[] models = new Model[0];

        // Runtime state only, never serialized: a script reload in Play starts it afresh, and the first Update
        // re-binds from the model as it stands (its pose stays where it was).
        [NonSerialized] private GameObject _shown;
        [NonSerialized] private Transform _mount, _az, _alt, _tube, _film, _finder;
        [NonSerialized] private readonly List<MeshFilter> _meshes = new List<MeshFilter>();
        [NonSerialized] private readonly List<GameObject> _eyepieces = new List<GameObject>();
        [NonSerialized] private readonly List<string> _eyepieceIds = new List<string>();
        [NonSerialized] private bool _bound;   // parts of _shown found
        [NonSerialized] private bool _chosen;  // Show was called (else the scene's active model is the shown one)
        [NonSerialized] private bool _poseRead, _eyepieceKnown, _filterKnown;
        [NonSerialized] private bool _noStand; // the location has no ScopeStand: no telescope there

        [NonSerialized] private string _eyepieceId;
        [NonSerialized] private bool _filter;
        [NonSerialized] private float _curAlt, _curAz, _tgtAlt, _tgtAz;
        [NonSerialized] private bool _started;
        private static ContentDb _content;

        public TelescopeController Controller => controller;
        public LocationRig LocationRig => location;
        /// <summary>Telescope id of the model on show; null when none is (no model for the scope in use).</summary>
        [field: NonSerialized] public string ShownTelescopeId { get; private set; }
        public Transform Mount { get { Bind(); return _mount; } }
        /// <summary>World direction of the optical axis.</summary>
        public Vector3 TubeForward { get { Bind(); return _tube != null ? _tube.forward : Vector3.forward; } }
        /// <summary>Where the tube points now (alt, az), while it may still be turning.</summary>
        public Horizontal CurrentAim => new Horizontal(_curAlt, _curAz);

        /// <summary>Rigs enabled in Play (SkyRig: a click on the telescope is not a click on the sky).</summary>
        private static readonly List<TelescopeRig> Enabled = new List<TelescopeRig>();

        private void OnEnable() { if (!Enabled.Contains(this)) Enabled.Add(this); }

        private void OnDisable() => Enabled.Remove(this);

        /// <summary>
        /// Whether the ray hits the shown telescope of any enabled rig within maxDistance (m): SkyRig gives it the hover
        /// reach (TelescopeController.HoverReachM), so a click counts as on the telescope exactly where the prompt shows.
        /// </summary>
        public static bool AnyHit(Ray ray, float maxDistance)
        {
            foreach (var r in Enabled)
                if (r != null && r.Raycast(ray, maxDistance, out _)) return true;
            return false;
        }

        public void Configure(TelescopeController c, LocationRig l, string locationId, Model[] m)
        {
            controller = c; location = l; LocationId = locationId; models = m ?? new Model[0];
            _bound = false; _chosen = false; _poseRead = false; ShownTelescopeId = null;
        }

        /// <summary>Ground point under the tripod's centre: eye + the stand's horizontal offset, at ground height.</summary>
        public static Vector3 StandPosition(Vector3 eye, float groundY, ScopeStand stand)
        {
            var (east, north) = stand.OffsetEastNorth();
            return new Vector3(eye.x + (float)east, groundY, eye.z + (float)north);
        }

        /// <summary>GameRoot's location in Play mode, else LocationId from the content file.</summary>
        public Location CurrentLocation()
        {
            var root = GameRoot.Instance;
            if (Application.isPlaying && root != null && root.Content != null && root.Progress != null)
                return root.CurrentLocation;
            var db = Content();
            return db != null ? db.LocationOrHome(LocationId) : null;
        }

        /// <summary>The GameRoot's content in Play, else the content file (cached).</summary>
        private static ContentDb Content()
        {
            var root = GameRoot.Instance;
            if (Application.isPlaying && root != null && root.Content != null) return root.Content;
            if (_content == null)
            {
                var ta = Resources.Load<TextAsset>("Data/content");
                if (ta == null) return null;
                _content = ContentDb.FromJson(ta.text);
            }
            return _content;
        }

        /// <summary>The eyepiece a new game starts with (content Config.StarterEyepieceIds[0]); null if none.</summary>
        private static string StarterEyepieceId()
        {
            var ids = Content()?.Data?.Config?.StarterEyepieceIds;
            return ids != null && ids.Length > 0 ? ids[0] : null;
        }

        /// <summary>Puts the rig on the ground at the location's ScopeStand; a location without one shows no telescope.</summary>
        public void Place()
        {
            var loc = CurrentLocation();
            if (location == null) location = FindFirstObjectByType<LocationRig>(); // e.g. after a graybox rebuild
            _noStand = loc != null && loc.ScopeStand == null;
            if (_noStand) Show(null);
            if (loc == null || _noStand || location == null || location.StandingPoint == null) return;
            transform.SetPositionAndRotation(StandPosition(location.EyePosition, location.StandingPoint.position.y, loc.ScopeStand),
                Quaternion.identity);
        }

        /// <summary>
        /// Shows the model of that telescope and hides the others; null or an id without a model shows nothing.
        /// Returns true when a model is on show.
        /// </summary>
        public bool Show(string telescopeId)
        {
            GameObject pick = null;
            if (telescopeId != null)
                foreach (var m in models)
                    if (m.Root != null && m.TelescopeId == telescopeId) { pick = m.Root; break; }
            foreach (var m in models)
                if (m.Root != null) m.Root.SetActive(m.Root == pick);
            if (pick != _shown || !_chosen) _bound = false;
            _shown = pick;
            _chosen = true;
            ShownTelescopeId = pick != null ? telescopeId : null;
            Bind();
            return pick != null;
        }

        /// <summary>Shows only that eyepiece's mesh in the diagonal (null: none).</summary>
        public void SetEyepiece(string eyepieceId)
        {
            Bind();
            _eyepieceId = eyepieceId;
            _eyepieceKnown = true;
            for (int i = 0; i < _eyepieces.Count; i++)
                if (_eyepieces[i] != null) _eyepieces[i].SetActive(eyepieceId != null && _eyepieceIds[i] == eyepieceId);
        }

        /// <summary>The solar film over the objective is there iff the filter is on.</summary>
        public void SetFilter(bool on)
        {
            Bind();
            _filter = on;
            _filterKnown = true;
            if (_film != null) _film.gameObject.SetActive(on);
        }

        /// <summary>Sets where the tube turns to (alt clamped to MinAltDeg..MaxAltDeg).</summary>
        public void PointAt(Horizontal aim)
        {
            Bind(); // a scene just opened: its saved pose is the starting point
            _tgtAlt = Mathf.Clamp((float)aim.AltDeg, MinAltDeg, MaxAltDeg);
            _tgtAz = (float)Coords.Norm360(aim.AzDeg);
        }

        /// <summary>Jumps onto the aim (scene load, tests).</summary>
        public void Settle()
        {
            _curAlt = _tgtAlt; _curAz = _tgtAz;
            ApplyPose();
        }

        /// <summary>
        /// Turns toward the aim for dt seconds: along a straight line in (az, alt), at most TurnDegPerSecond, the
        /// remaining angle easing out at EaseRate; the short way round in azimuth.
        /// </summary>
        public void Tick(float dt)
        {
            Bind();
            float dAz = Mathf.DeltaAngle(_curAz, _tgtAz), dAlt = _tgtAlt - _curAlt;
            float dist = Mathf.Sqrt(dAz * dAz + dAlt * dAlt);
            if (dist == 0f) return; // settled: nothing to do
            if (dist <= SnapDeg) { Settle(); return; }
            float step = Mathf.Min(TurnDegPerSecond * dt, dist * (1f - Mathf.Exp(-EaseRate * dt)));
            if (dist - step <= SnapDeg) { Settle(); return; }
            float f = step / dist;
            _curAz = Mathf.Repeat(_curAz + dAz * f, 360f);
            _curAlt += dAlt * f;
            ApplyPose();
        }

        /// <summary>Takes the controller's scope, eyepiece, filter and telescope aim (no-op without a booted GameRoot).</summary>
        public void Sync()
        {
            var root = controller != null ? controller.Root : null;
            if (root == null || root.Content == null || root.Progress == null) return;
            var scope = controller.Scope;
            string id = scope != null && !_noStand ? scope.Id : null;
            if (!_chosen || id != ShownTelescopeId) Show(id);
            var ep = controller.Eyepiece;
            string epId = ep != null ? ep.Id : null;
            if (!_eyepieceKnown || epId != _eyepieceId) SetEyepiece(epId);
            bool filter = controller.FilterOn;
            if (!_filterKnown || filter != _filter) SetFilter(filter);
            PointAt(controller.ScopeAim);
        }

        private void Update()
        {
            if (!_started)
            {
                // Scene load (or a script reload): stand at the stand, the tube already on the scope's aim.
                _started = true;
                Place();
                Sync();
                Settle();
                return;
            }
            Sync();
            Tick(Time.unscaledDeltaTime);
        }

        private void ApplyPose()
        {
            Bind();
            if (_az != null) _az.localRotation = Quaternion.Euler(0f, _curAz, 0f);
            // Unity turns +Z down for a positive X angle: a positive altitude is a negative X tilt.
            if (_alt != null) _alt.localRotation = Quaternion.Euler(-_curAlt, 0f, 0f);
        }

        private void ClearParts()
        {
            _mount = _az = _alt = _tube = _film = _finder = null;
            _eyepieces.Clear();
            _eyepieceIds.Clear();
            _meshes.Clear();
        }

        // ---- looking through it (Plan 3 Task 8) ----

        /// <summary>The tripod head: the vertical axis the tube turns about (null when no model shows).</summary>
        public Vector3? Pivot { get { Bind(); return _mount != null ? _mount.position : (Vector3?)null; } }

        /// <summary>
        /// Where an eye looks in, as the model stands now. Eyepiece (finder false): EyeReliefM above the shown
        /// eyepiece's top along its axis (the diagonal's output), looking down the axis; the head comes in along the
        /// axis (outDir = the axis, away from the eyepiece). Finder: EyeReliefM behind the finder's back end on its
        /// axis, looking along it; the head comes in from behind and outward (FinderOutward). False when no model
        /// shows, or (eyepiece) no eyepiece shows.
        /// </summary>
        public bool EyePoint(bool finder, out Vector3 eye, out Vector3 forward, out Vector3 outDir)
        {
            Bind();
            eye = forward = outDir = Vector3.zero;
            if (_shown == null || !_shown.activeInHierarchy) return false;
            if (finder)
            {
                if (_finder == null || _tube == null) return false;
                var mf = _finder.GetComponent<MeshFilter>();
                float back = mf != null && mf.sharedMesh != null ? mf.sharedMesh.bounds.min.z : 0f;
                forward = _finder.forward;
                eye = _finder.TransformPoint(0f, 0f, back) - forward * EyeReliefM;
                Vector3 radial = Vector3.ProjectOnPlane(_finder.position - _tube.position, _tube.forward).normalized;
                outDir = (-forward + FinderOutward * radial).normalized;
                return true;
            }
            Transform ep = null;
            for (int i = 0; i < _eyepieces.Count; i++)
                if (_eyepieces[i] != null && _eyepieces[i].activeSelf && _eyepieceIds[i] == _eyepieceId) { ep = _eyepieces[i].transform; break; }
            if (ep == null) return false;
            var emf = ep.GetComponent<MeshFilter>();
            float top = emf != null && emf.sharedMesh != null ? emf.sharedMesh.bounds.max.y : 0f;
            outDir = ep.up;
            forward = -outDir;
            eye = ep.TransformPoint(0f, top, 0f) + outDir * EyeReliefM;
            return true;
        }

        /// <summary>
        /// Real seconds the tube takes (Tick's own rule, at 60 frames a second) to come within tolDeg of aim from
        /// where it is now; 0 when it is there already.
        /// </summary>
        public float SecondsToReach(Horizontal aim, float tolDeg)
        {
            Bind();
            float tAlt = Mathf.Clamp((float)aim.AltDeg, MinAltDeg, MaxAltDeg), tAz = (float)Coords.Norm360(aim.AzDeg);
            float cAlt = _curAlt, cAz = _curAz, t = 0f;
            const float dt = 1f / 60f;
            for (int i = 0; i < 3600; i++)
            {
                float dAz = Mathf.DeltaAngle(cAz, tAz), dAlt = tAlt - cAlt;
                float dist = Mathf.Sqrt(dAz * dAz + dAlt * dAlt);
                if (dist <= tolDeg) return t;
                float step = Mathf.Min(TurnDegPerSecond * dt, dist * (1f - Mathf.Exp(-EaseRate * dt)));
                float f = step / dist;
                cAz += dAz * f; cAlt += dAlt * f;
                t += dt;
            }
            return t;
        }

        /// <summary>
        /// The nearest hit of the ray on the shown model's meshes within maxDist (world units), both faces of every
        /// triangle; each part's box is tested first, so a ray that misses the telescope costs a few box tests.
        /// </summary>
        public bool Raycast(Ray ray, float maxDist, out float dist)
        {
            Bind();
            dist = maxDist;
            bool hit = false;
            if (_shown == null || !_shown.activeInHierarchy) return false;
            foreach (var mf in _meshes)
            {
                if (mf == null || !mf.gameObject.activeInHierarchy || mf.sharedMesh == null) continue;
                var t = mf.transform;
                Vector3 o = t.InverseTransformPoint(ray.origin), d = t.InverseTransformVector(ray.direction.normalized);
                if (!RigMeshes.BoxHit(mf.sharedMesh.bounds, o, d, dist)) continue;
                if (RigMeshes.Raycast(mf.sharedMesh, o, d, dist, out float h)) { dist = h; hit = true; }
            }
            return hit;
        }

        /// <summary>The shown model's mesh parts (active or not), for tests that check clearances.</summary>
        public IReadOnlyList<MeshFilter> Meshes { get { Bind(); return _meshes; } }

        /// <summary>
        /// Finds the shown model's parts by name (once per model) and gives them the rig's eyepiece, filter and pose.
        /// Before any Show (a scene just opened) the active model counts as shown, and its saved pose is read once.
        /// </summary>
        private void Bind()
        {
            if (_bound) return;
            _bound = true;
            ClearParts();
            if (!_chosen)
            {
                _shown = null;
                foreach (var m in models)
                    if (m.Root != null && m.Root.activeSelf) { _shown = m.Root; ShownTelescopeId = m.TelescopeId; break; }
            }
            if (_shown == null) return;
            foreach (var t in _shown.GetComponentsInChildren<Transform>(true))
            {
                string n = t.name;
                if (n == MountName) _mount = t;
                else if (n == AzPivotName) _az = t;
                else if (n == AltPivotName) _alt = t;
                else if (n == TubeName) _tube = t;
                else if (n == SolarFilmName) _film = t;
                else if (n == FinderName) _finder = t;
                else if (n.StartsWith(EyepiecePrefix, StringComparison.Ordinal))
                {
                    _eyepieces.Add(t.gameObject);
                    _eyepieceIds.Add(n.Substring(EyepiecePrefix.Length));
                }
            }
            _shown.GetComponentsInChildren(true, _meshes);
            if (_az == null || _alt == null || _tube == null)
            {
                Debug.LogWarning("TelescopeRig: " + _shown.name + " lacks " + AzPivotName + "/" + AltPivotName + "/" + TubeName);
                return;
            }
            if (!_poseRead)
            {
                _curAz = _tgtAz = Mathf.Repeat(_az.localEulerAngles.y, 360f);
                _curAlt = _tgtAlt = Mathf.DeltaAngle(0f, -_alt.localEulerAngles.x);
                _poseRead = true;
            }
            // The GLB brings every eyepiece and the solar film in active (glTF has no hidden flag): until told
            // otherwise, show the starter eyepiece only (else the first active one), and no film.
            if (!_eyepieceKnown)
            {
                string starter = StarterEyepieceId();
                _eyepieceId = starter != null && _eyepieceIds.Contains(starter) ? starter : null;
                for (int i = 0; i < _eyepieces.Count && _eyepieceId == null; i++)
                    if (_eyepieces[i].activeSelf) _eyepieceId = _eyepieceIds[i];
                _eyepieceKnown = true;
            }
            for (int i = 0; i < _eyepieces.Count; i++) _eyepieces[i].SetActive(_eyepieceId != null && _eyepieceIds[i] == _eyepieceId);
            _filterKnown = true;
            if (_film != null) _film.gameObject.SetActive(_filter);
            ApplyPose();
        }
    }

    /// <summary>Ray tests on readable meshes in their own space (both faces; triangle lists cached per mesh).</summary>
    public static class RigMeshes
    {
        private static readonly Dictionary<Mesh, (Vector3[] v, int[] t)> Cache = new Dictionary<Mesh, (Vector3[] v, int[] t)>();

        /// <summary>Vertices and triangle indices of a readable mesh (empty when it is not readable), cached.</summary>
        public static (Vector3[] v, int[] t) Data(Mesh m)
        {
            if (!Cache.TryGetValue(m, out var d))
            {
                d = m.isReadable ? (m.vertices, m.triangles) : (new Vector3[0], new int[0]);
                Cache[m] = d;
            }
            return d;
        }

        /// <summary>Slab test: does o + d s, 0 &lt;= s &lt;= maxS, touch the box?</summary>
        public static bool BoxHit(Bounds b, Vector3 o, Vector3 d, float maxS)
        {
            float t0 = 0f, t1 = maxS;
            for (int i = 0; i < 3; i++)
            {
                float lo = b.min[i], hi = b.max[i];
                if (Mathf.Abs(d[i]) < 1e-12f) { if (o[i] < lo || o[i] > hi) return false; continue; }
                float a = (lo - o[i]) / d[i], c = (hi - o[i]) / d[i];
                if (a > c) { float x = a; a = c; c = x; }
                t0 = Mathf.Max(t0, a); t1 = Mathf.Min(t1, c);
                if (t0 > t1) return false;
            }
            return true;
        }

        /// <summary>Nearest triangle hit of o + d s, 0 &lt;= s &lt;= maxS (Moller-Trumbore, both faces).</summary>
        public static bool Raycast(Mesh m, Vector3 o, Vector3 d, float maxS, out float s)
        {
            var (v, tri) = Data(m);
            s = maxS;
            bool hit = false;
            for (int i = 0; i + 2 < tri.Length; i += 3)
            {
                Vector3 a = v[tri[i]], e1 = v[tri[i + 1]] - a, e2 = v[tri[i + 2]] - a;
                Vector3 p = Vector3.Cross(d, e2);
                float det = Vector3.Dot(e1, p);
                if (Mathf.Abs(det) < 1e-12f) continue;
                float inv = 1f / det;
                Vector3 q = o - a;
                float bu = Vector3.Dot(q, p) * inv;
                if (bu < 0f || bu > 1f) continue;
                Vector3 r = Vector3.Cross(q, e1);
                float bv = Vector3.Dot(d, r) * inv;
                if (bv < 0f || bu + bv > 1f) continue;
                float h = Vector3.Dot(e2, r) * inv;
                if (h >= 0f && h < s) { s = h; hit = true; }
            }
            return hit;
        }
    }
}
