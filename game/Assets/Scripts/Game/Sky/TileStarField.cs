using System;
using System.Collections.Generic;
using System.IO;
using StarDiscovery.Core;
using UnityEngine;

namespace StarDiscovery.Game.Sky
{
    /// <summary>The Tycho-2 sky-tile file in StreamingAssets, opened once (null where it cannot be read, e.g. WebGL).</summary>
    public static class StarTileSource
    {
        public const string RelativePath = "Stars/tycho2.bin";
        private static StarTiles _shared;
        private static bool _tried;

        public static string FilePath => Path.Combine(Application.streamingAssetsPath, RelativePath);

        public static StarTiles Shared
        {
            get
            {
                if (_tried) return _shared;
                _tried = true;
#if UNITY_WEBGL && !UNITY_EDITOR
                Debug.LogWarning("[StarTiles] no file access on WebGL: faint stars off");
#else
                try
                {
                    _shared = StarTiles.OpenFile(FilePath);
                    Application.quitting += Close;
                    AppDomain.CurrentDomain.DomainUnload += (s, e) => Close();
                }
                catch (Exception e) { Debug.LogWarning("[StarTiles] " + FilePath + ": " + e.Message + " (faint stars off)"); }
#endif
                return _shared;
            }
        }

        private static void Close()
        {
            _shared?.Dispose();
            _shared = null;
            _tried = false;
        }

        /// <summary>Tests: serve t (e.g. a damaged file) instead of the shipped file; null restores the real one.</summary>
        public static void SetForTests(StarTiles t)
        {
            if (t == null) { _shared = null; _tried = false; return; }
            if (_shared != null && _shared != t) _shared.Dispose();
            _shared = t;
            _tried = true;
        }
    }

    /// <summary>
    /// The faint field stars (Tycho-2 layers 1-3, or for limits just under 6.5 the bright gap, layer 0) around one view, drawn with the host StarFieldRenderer's material and
    /// properties, so they get the same PSF, colour and twinkle rules as the BSC5 stars. A child of the host: it turns
    /// with the host's rotation and shares its layer and active state.
    /// UpdateView loads only the tile groups that intersect the view cone and only the layers the limit reaches; each
    /// (group, layer) chunk is one mesh (same 4-vertex quads as the host, StarFieldRenderer.WriteQuad), cached in an
    /// LRU capped by star count. Chunks out of view are switched off (and dropped from the cache when it is full).
    /// The set is recomputed only when the view moves by a fraction of its radius or the limit crosses a layer, so a
    /// steady view does no work and no allocation per frame. Not pickable: discovery stays BSC5-only.
    /// </summary>
    public sealed class TileStarField : MonoBehaviour
    {
        /// <summary>Most stars kept in meshes (on and cached). GPU cost ~ 220 bytes per star.</summary>
        public const int CacheStarBudget = 160000;
        /// <summary>Extra cone radius around the view, deg, so slews and the drifting sky do not show tiles popping.</summary>
        public const float MarginDeg = 1.0f;

        private sealed class Chunk
        {
            public long Key;
            public int Group, Layer, Count;
            public Mesh Mesh;
            public Vector3[] Dirs; // mesh-local (StarFieldRenderer frame)
            public float[] Mags;
            public int LastUsed;
        }

        private StarFieldRenderer _host;
        private Material _material;
        private int _level;
        private readonly Dictionary<long, Chunk> _cache = new Dictionary<long, Chunk>();
        private readonly List<MeshRenderer> _pool = new List<MeshRenderer>();
        private readonly List<Chunk> _shown = new List<Chunk>();
        private readonly List<int> _tilesScratch = new List<int>();
        private readonly List<int> _groups = new List<int>();
        private readonly List<long> _evict = new List<long>();
        private TileStarChunk _scratch = new TileStarChunk();
        private Vector3[] _pos = new Vector3[0];
        private Vector4[] _uv0 = new Vector4[0];
        private Vector2[] _uv1 = new Vector2[0];
        private Color[] _col = new Color[0];
        private int[] _idx = new int[0];
        private int _cachedStars, _frame;
        private Vector3 _lastCentre;
        private float _lastRadius = -1f;
        private int _lastLayers = -1;
        private bool _lastBright;
        private StarTiles _tiles;

        /// <summary>Stars in the chunks currently switched on.</summary>
        public int ShownStars { get; private set; }
        public int ShownChunks => _shown.Count;
        public int CachedStars => _cachedStars;
        public int LayersShown => Math.Max(0, _lastLayers);
        /// <summary>Only the bright gap (layer 0: Tycho stars V &lt;= 6.5 that BSC5 lacks) is shown.</summary>
        public bool BrightGapShown => _lastBright && _lastLayers == 0;
        /// <summary>
        /// The faint field hit an unreadable or inconsistent tile file: it logged once, switched off and stays off
        /// (the rest of the sky keeps drawing).
        /// </summary>
        public bool Failed { get; private set; }
        /// <summary>Times the view set was recomputed (tests: a steady view stays at 1).</summary>
        public int Rebuilds { get; private set; }
        /// <summary>Approximate GPU + CPU bytes of the cached chunks (vertex 52 B x 4 + index 12 B + CPU twin 16 B per star).</summary>
        public long ApproxBytes => _cachedStars * (52L * 4 + 12 + 16);
        public IEnumerable<int> ShownGroups { get { foreach (var c in _shown) yield return c.Group; } }

        public const string ObjectName = "FaintStars";

        public static TileStarField Attach(StarFieldRenderer host, int groupLevel)
        {
            // A script reload in the Editor drops the host's reference but not this (DontSave) child: replace it.
            for (int i = host.transform.childCount - 1; i >= 0; i--)
            {
                var old = host.transform.GetChild(i).gameObject;
                if (old.name != ObjectName) continue;
                if (Application.isPlaying) Destroy(old); else DestroyImmediate(old);
            }
            var go = new GameObject(ObjectName);
            go.hideFlags = HideFlags.DontSave;
            go.layer = host.gameObject.layer;
            go.transform.SetParent(host.transform, false);
            var f = go.AddComponent<TileStarField>();
            f._host = host;
            f._level = groupLevel;
            f._material = host.GetComponent<MeshRenderer>().sharedMaterial;
            return f;
        }

        /// <summary>
        /// Shows the chunks for a view: centre = view direction in world (horizontal) axes, radiusDeg = half the
        /// view's diagonal, limitMag = the view's limiting magnitude. Pushes block (the host's properties) to the chunks.
        /// Never throws: a broken tile file logs once and switches the faint field off for good.
        /// Rebuilds when the limit changes the layer set, when the loaded cone (view + MarginDeg) no longer covers the
        /// view with half the margin to spare (view moved or zoomed out), or when the view shrank by more than 10 %
        /// (to drop tiles); otherwise a steady view does no work.
        /// </summary>
        public void UpdateView(StarTiles tiles, Vector3 centreWorld, float radiusDeg, double limitMag, MaterialPropertyBlock block)
        {
            if (Failed) return;
            try
            {
                _frame++;
                int layers = tiles == null ? 0 : tiles.LayersReached(limitMag);
                bool bright = tiles != null && tiles.ReachesBrightGap(limitMag);
                if (tiles != _tiles) { ClearAll(); _tiles = tiles; }
                if (layers == 0 && !bright)
                {
                    if (_shown.Count > 0) HideAll();
                    _lastLayers = 0; _lastBright = false;
                    return;
                }
                // to the host's mesh-local frame (rotation only), where the tile directions live
                Vector3 local = Quaternion.Inverse(_host.transform.rotation) * centreWorld.normalized;
                float need = radiusDeg + (_lastRadius < 0f ? 0f : Vector3.Angle(local, _lastCentre));
                bool grow = need > _lastRadius - 0.5f * MarginDeg;             // moved or zoomed out past the margin
                bool shrink = radiusDeg + MarginDeg < 0.9f * _lastRadius;       // zoomed in: unload
                if (layers != _lastLayers || bright != _lastBright || grow || shrink)
                {
                    float r = radiusDeg + MarginDeg;
                    Rebuild(tiles, local, r, layers, bright);
                    _lastCentre = local; _lastRadius = r; _lastLayers = layers; _lastBright = bright;
                }
                for (int i = 0; i < _shown.Count; i++) _pool[i].SetPropertyBlock(block);
            }
            catch (Exception e)
            {
                Fail(e);
            }
        }

        private void Fail(Exception e)
        {
            Failed = true;
            Debug.LogWarning("[StarTiles] faint stars off: " + e.GetType().Name + ": " + e.Message);
            try { ClearAll(); } catch (Exception) { /* already failing: leave the renderers off */ }
            foreach (var r in _pool) if (r != null) r.enabled = false;
        }

        private void Rebuild(StarTiles tiles, Vector3 local, float radiusDeg, int layers, bool bright)
        {
            Rebuilds++;
            // mesh-local (x = eq.x, y = pole, z = eq.y) to J2000 equatorial
            var dir = new Vec3d(local.x, local.z, local.y);
            tiles.GroupsInCone(dir, radiusDeg, _level, _tilesScratch, _groups);
            _shown.Clear();
            ShownStars = 0;
            int groupTiles = 1 << (2 * _level);
            int firstLayer = layers > 0 ? 1 : 0, lastLayer = layers > 0 ? layers : 0; // layer 0 = the bright gap alone
            foreach (int g in _groups)
                for (int layer = firstLayer; layer <= lastLayer; layer++)
                {
                    long key = ((long)g << 4) | (long)layer;
                    if (!_cache.TryGetValue(key, out var c))
                    {
                        c = Build(tiles, g, groupTiles, layer, key);
                        _cache[key] = c;
                        _cachedStars += c.Count;
                    }
                    c.LastUsed = _frame;
                    if (c.Count == 0) continue;
                    _shown.Add(c);
                    ShownStars += c.Count;
                }
            while (_pool.Count < _shown.Count) _pool.Add(NewRenderer());
            for (int i = 0; i < _pool.Count; i++)
            {
                bool on = i < _shown.Count;
                if (on) _pool[i].GetComponent<MeshFilter>().sharedMesh = _shown[i].Mesh;
                _pool[i].enabled = on;
            }
            Evict();
        }

        /// <summary>
        /// The shown star nearest to a mesh-local (J2000) direction: its mesh-local direction (what the chunk mesh holds)
        /// and V. False when nothing is shown.
        /// </summary>
        public bool NearestShown(Vector3 meshLocalDir, out Vector3 dir, out float mag)
        {
            dir = Vector3.zero; mag = 0f;
            float best = -2f;
            foreach (var c in _shown)
                for (int i = 0; i < c.Count; i++)
                {
                    float d = Vector3.Dot(c.Dirs[i], meshLocalDir);
                    if (d > best) { best = d; dir = c.Dirs[i]; mag = c.Mags[i]; }
                }
            return best > -2f;
        }

        private void Evict()
        {
            if (_cachedStars <= CacheStarBudget) return;
            _evict.Clear();
            foreach (var kv in _cache) if (kv.Value.LastUsed != _frame) _evict.Add(kv.Key);
            _evict.Sort((a, b) => _cache[a].LastUsed.CompareTo(_cache[b].LastUsed));
            foreach (long k in _evict)
            {
                if (_cachedStars <= CacheStarBudget) break;
                var c = _cache[k];
                _cachedStars -= c.Count;
                DestroyMesh(c.Mesh);
                _cache.Remove(k);
            }
        }

        private Chunk Build(StarTiles tiles, int group, int groupTiles, int layer, long key)
        {
            tiles.LoadRangeInto(group * groupTiles, groupTiles, layer, _scratch);
            int n = _scratch.Count;
            var c = new Chunk { Key = key, Group = group, Layer = layer, Count = n, Dirs = new Vector3[n], Mags = new float[n] };
            if (n == 0) return c;
            if (_pos.Length < n * 4)
            {
                int cap = Mathf.NextPowerOfTwo(n) * 4;
                _pos = new Vector3[cap]; _uv0 = new Vector4[cap]; _uv1 = new Vector2[cap]; _col = new Color[cap]; _idx = new int[cap / 4 * 6];
            }
            bool linear = QualitySettings.activeColorSpace == ColorSpace.Linear;
            for (int i = 0; i < n; i++)
            {
                // J2000 equatorial to mesh-local (x = eq.x, y = eq.z, z = eq.y), as SkyMath.MeshVector
                var d = new Vector3(_scratch.X[i], _scratch.Z[i], _scratch.Y[i]);
                c.Dirs[i] = d;
                c.Mags[i] = _scratch.V[i];
                var col = SkyMath.BvToColor(_scratch.Bv[i]);
                if (linear) col = col.linear;
                StarFieldRenderer.WriteQuad(i, d, _scratch.V[i], Seed(group, layer, i), 1f, col, _pos, _uv0, _uv1, _col, _idx);
            }
            var m = new Mesh { name = "FaintStars_" + group + "_" + layer, hideFlags = HideFlags.DontSave };
            m.indexFormat = n * 4 > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16;
            m.SetVertices(_pos, 0, n * 4);
            m.SetUVs(0, _uv0, 0, n * 4);
            m.SetUVs(1, _uv1, 0, n * 4);
            m.SetColors(_col, 0, n * 4);
            m.SetIndices(_idx, 0, n * 6, MeshTopology.Triangles, 0, false);
            m.bounds = new Bounds(Vector3.zero, Vector3.one * 1e6f); // placed around the camera in the shader
            m.UploadMeshData(true); // GPU copy only; Dirs/Mags are the CPU twin
            c.Mesh = m;
            return c;
        }

        // Per-star twinkle phase, stable for a star (hash of where it sits in the file).
        private static float Seed(int group, int layer, int i)
        {
            uint h = (uint)(group * 73856093) ^ (uint)(layer * 19349663) ^ (uint)(i * 83492791);
            h ^= h >> 13; h *= 0x5bd1e995; h ^= h >> 15;
            return (h & 0xFFFFFF) / 16777216f;
        }

        private MeshRenderer NewRenderer()
        {
            var go = new GameObject("chunk");
            go.hideFlags = HideFlags.DontSave;
            go.layer = gameObject.layer;
            go.transform.SetParent(transform, false);
            go.AddComponent<MeshFilter>();
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = _material;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            r.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            r.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
            return r;
        }

        /// <summary>Switches every chunk off (cache kept): the limit no longer reaches the faint layers.</summary>
        public void HideView()
        {
            if (_shown.Count > 0) HideAll();
            _lastLayers = 0;
            _lastBright = false;
        }

        private void HideAll()
        {
            foreach (var r in _pool) r.enabled = false;
            _shown.Clear();
            ShownStars = 0;
        }

        private void ClearAll()
        {
            HideAll();
            foreach (var c in _cache.Values) DestroyMesh(c.Mesh);
            _cache.Clear();
            _cachedStars = 0;
            _lastLayers = -1;
            _lastBright = false;
            _lastRadius = -1f;
        }

        /// <summary>
        /// CPU twin of what the shader draws from the shown chunks: V seen through the air (StarFieldRenderer.DrawnMag)
        /// at or below the limit (float compare, as the shader), apparent altitude above 0 and above the location's mask; optionally only inside cam's view.
        /// </summary>
        public int CountDrawn(Location loc, double limitMag, Camera cam = null)
        {
            int count = 0;
            float lim = (float)limitMag;
            var rot = _host.transform.rotation;
            foreach (var c in _shown)
                for (int i = 0; i < c.Count; i++)
                {
                    if (c.Mags[i] > lim) continue;
                    var app = SkyMath.Refract(rot * c.Dirs[i]);
                    var h = SkyMath.ToHorizontal(app);
                    if (h.AltDeg <= 0.0 || h.AltDeg <= loc.MaskAltAt(h.AzDeg)) continue;
                    if (StarFieldRenderer.DrawnMag(c.Mags[i], (float)h.AltDeg, _host.ExtinctionK) > lim) continue;
                    if (cam != null && !InView(cam, app)) continue;
                    count++;
                }
            return count;
        }

        internal static bool InView(Camera cam, Vector3 dirWorld)
        {
            var vp = cam.WorldToViewportPoint(cam.transform.position + dirWorld * 900f);
            return vp.z > 0f && vp.x >= 0f && vp.x <= 1f && vp.y >= 0f && vp.y <= 1f;
        }

        /// <summary>Half the diagonal of a camera's view, deg.</summary>
        public static float HalfDiagonalDeg(Camera cam)
        {
            float t = Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
            return Mathf.Atan(t * Mathf.Sqrt(1f + cam.aspect * cam.aspect)) * Mathf.Rad2Deg;
        }

        private static void DestroyMesh(Mesh m)
        {
            if (m == null) return;
            if (Application.isPlaying) Destroy(m); else DestroyImmediate(m);
        }

        private void OnDestroy()
        {
            foreach (var c in _cache.Values) DestroyMesh(c.Mesh);
            _cache.Clear();
        }
    }
}
