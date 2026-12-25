using System;
using System.Collections.Generic;
using System.IO;
using StarDiscovery.Core;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace StarDiscovery.Game
{
    /// <summary>
    /// The player's own pictures: each look saves a small JPG (Width x Height, Quality) of what the view camera shows,
    /// in Folder (beside the save, so a temp save keeps its pictures beside it), named by a GUID; the look keeps the
    /// file name only. Load reads one back (a small LRU cache of CacheSize textures); Delete removes an entry's files.
    /// A picture never breaks anything: Take returns null on any failure (one warning a session), Load returns null for
    /// a missing, empty or broken file.
    /// </summary>
    public static class Snapshots
    {
        public const int Width = 960, Height = 540;
        public const int Quality = 75;
        public const int CacheSize = 24;
        public const string FolderName = "snapshots";
        private const string Extension = ".jpg";

        /// <summary>How many times Load went to the disk (a picture not in the cache), ever; tests count what a screen reads.</summary>
        public static int CacheMisses { get; private set; }

        private static bool _warned;
        private static readonly LinkedList<(string path, Texture2D tex)> _lru = new LinkedList<(string, Texture2D)>();
        private static readonly Dictionary<string, LinkedListNode<(string path, Texture2D tex)>> _byPath =
            new Dictionary<string, LinkedListNode<(string, Texture2D)>>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Where the pictures go: "snapshots" beside root's save (null without a save path).</summary>
        public static string Folder(GameRoot root)
        {
            if (root == null || string.IsNullOrEmpty(root.SavePath)) return null;
            return Path.Combine(Path.GetDirectoryName(root.SavePath), FolderName);
        }

        /// <summary>
        /// Renders cam alone (URP SingleCameraRequest; Camera.Render without a render pipeline) at the screen's height as a
        /// 16:9 frame (RenderSize), so pixel-sized things (star points, Airy rings, set from the screen by the telescope
        /// view) keep their size against the frame; scales it down to Width x Height, encodes it as a JPG and writes
        /// Folder/&lt;guid&gt;.jpg. The camera is left as it was (target and projection), also when the render throws.
        /// Returns the file name, or null (one warning a session) when cam or root is missing or anything fails.
        /// </summary>
        public static string Take(GameRoot root, Camera cam)
        {
            string folder = Folder(root);
            if (folder == null || cam == null) { Warn("no camera or save path"); return null; }
            var prevActive = RenderTexture.active;
            RenderTexture big = null, small = null;
            Texture2D read = null;
            try
            {
                var size = RenderSize(cam);
                big = RenderTexture.GetTemporary(size.x, size.y, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                var prevTarget = cam.targetTexture;
                // A projection set by hand (the telescope's turned image) was made for the screen's shape, which the
                // picture's need not share: fit it, so the Moon stays round. A normal projection follows the target.
                var own = cam.projectionMatrix;
                cam.ResetProjectionMatrix();
                bool byHand = own != cam.projectionMatrix;
                if (byHand) cam.projectionMatrix = Widened(own, cam.aspect / ((float)size.x / size.y));
                try
                {
                    var request = new UniversalRenderPipeline.SingleCameraRequest { destination = big };
                    if (RenderPipeline.SupportsRenderRequest(cam, request)) RenderPipeline.SubmitRenderRequest(cam, request);
                    else { cam.targetTexture = big; cam.Render(); }
                }
                finally
                {
                    // URP puts the target back only when its render finishes: never leave the view drawing into big
                    if (cam.targetTexture != prevTarget) cam.targetTexture = prevTarget;
                    if (byHand) cam.projectionMatrix = own;
                }
                small = Shrink(big, Width, Height);
                RenderTexture.active = small;
                read = new Texture2D(Width, Height, TextureFormat.RGB24, false);
                read.ReadPixels(new Rect(0, 0, Width, Height), 0, 0, false);
                read.Apply(false);
                byte[] jpg = read.EncodeToJPG(Quality);
                Directory.CreateDirectory(folder);
                string name = Guid.NewGuid().ToString("N") + Extension;
                File.WriteAllBytes(Path.Combine(folder, name), jpg);
                return name;
            }
            catch (Exception ex)
            {
                Warn(ex.Message);
                return null;
            }
            finally
            {
                RenderTexture.active = prevActive;
                if (small != null && small != big) RenderTexture.ReleaseTemporary(small);
                if (big != null) RenderTexture.ReleaseTemporary(big);
                if (read != null) DestroyTexture(read);
            }
        }

        /// <summary>
        /// The size Take renders cam at before scaling down: the camera's own pixel height (the screen's, or its
        /// target's) by the 16:9 width (Width / Height), at most MaxRenderHeight high.
        /// </summary>
        public static Vector2Int RenderSize(Camera cam)
        {
            int h = cam != null ? cam.pixelHeight : Height;
            h = Mathf.Clamp(h > 0 ? h : Height, 1, MaxRenderHeight);
            return new Vector2Int(Mathf.Max(1, Mathf.RoundToInt(h * (float)Width / Height)), h);
        }

        /// <summary>Tallest render Take makes (8K); taller screens are rare and would only cost memory.</summary>
        public const int MaxRenderHeight = 4320;

        /// <summary>
        /// src scaled to w x h in halving steps (each step averages 2 x 2, so small points are not dropped), then one
        /// bilinear step; a temporary target, or src itself when it is that size already. Releases the steps between.
        /// </summary>
        private static RenderTexture Shrink(RenderTexture src, int w, int h)
        {
            if (src.width == w && src.height == h) return src;
            var cur = src;
            while (cur.height / 2 >= h && cur.width / 2 >= w)
            {
                var half = RenderTexture.GetTemporary(cur.width / 2, cur.height / 2, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                half.filterMode = FilterMode.Bilinear;
                cur.filterMode = FilterMode.Bilinear;
                Graphics.Blit(cur, half);
                if (cur != src) RenderTexture.ReleaseTemporary(cur);
                cur = half;
            }
            if (cur.width == w && cur.height == h) return cur;
            var dst = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            cur.filterMode = FilterMode.Bilinear;
            Graphics.Blit(cur, dst);
            if (cur != src) RenderTexture.ReleaseTemporary(cur);
            return dst;
        }

        /// <summary>Projection p with its horizontal scale times k (k = old aspect / new aspect).</summary>
        private static Matrix4x4 Widened(Matrix4x4 p, float k)
        {
            p.m00 *= k; p.m01 *= k; p.m02 *= k; p.m03 *= k;
            return p;
        }

        /// <summary>
        /// The picture file (a name in Folder) as a texture, from the cache when it is there; null when file is null,
        /// not a plain .jpg name, missing, empty or not a JPG. Never throws, never logs.
        /// The texture belongs to the cache: callers never destroy it, and call Load again each time they show it (it is
        /// destroyed once CacheSize other pictures were loaded since, or by Delete of its entry, or ClearCache).
        /// </summary>
        public static Texture2D Load(GameRoot root, string file)
        {
            string path = PathOf(root, file);
            if (path == null) return null;
            if (_byPath.TryGetValue(path, out var node))
            {
                if (node.Value.tex != null)
                {
                    _lru.Remove(node);
                    _lru.AddFirst(node);
                    return node.Value.tex;
                }
                Forget(path); // destroyed elsewhere: read it again
            }
            CacheMisses++;
            Texture2D tex = null;
            try
            {
                if (!File.Exists(path)) return null;
                byte[] bytes = File.ReadAllBytes(path);
                if (bytes.Length < 3 || bytes[0] != 0xFF || bytes[1] != 0xD8 || bytes[2] != 0xFF) return null; // JPG start
                tex = new Texture2D(2, 2, TextureFormat.RGB24, false) { name = file, hideFlags = HideFlags.DontSave };
                if (!tex.LoadImage(bytes, true)) { DestroyTexture(tex); return null; }
            }
            catch (Exception)
            {
                if (tex != null) DestroyTexture(tex);
                return null;
            }
            _byPath[path] = _lru.AddFirst((path, tex));
            while (_lru.Count > CacheSize)
            {
                var last = _lru.Last;
                _lru.RemoveLast();
                _byPath.Remove(last.Value.path);
                if (last.Value.tex != null) DestroyTexture(last.Value.tex);
            }
            return tex;
        }

        /// <summary>Deletes the picture files of e's looks (and drops them from the cache); missing files are fine.</summary>
        public static void Delete(GameRoot root, LogEntry e)
        {
            if (e?.Observations == null) return;
            foreach (var o in e.Observations)
            {
                string path = PathOf(root, o?.SnapshotFile);
                if (path == null) continue;
                Forget(path);
                try { if (File.Exists(path)) File.Delete(path); }
                catch (Exception ex) { Warn(ex.Message); }
            }
        }

        /// <summary>Destroys every cached texture (tests; a fresh start).</summary>
        public static void ClearCache()
        {
            foreach (var item in _lru) if (item.tex != null) DestroyTexture(item.tex);
            _lru.Clear();
            _byPath.Clear();
        }

        /// <summary>Full path of a picture file in root's Folder; null unless file is a plain "name.jpg" (no character a file name can't hold).</summary>
        private static string PathOf(GameRoot root, string file)
        {
            if (string.IsNullOrEmpty(file) || !file.EndsWith(Extension, StringComparison.OrdinalIgnoreCase)) return null;
            if (file.IndexOfAny(new[] { '/', '\\', ':' }) >= 0 || file.Contains("..")) return null;
            if (file.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return null; // a name edited by hand ("a|b.jpg")
            string folder = Folder(root);
            return folder == null ? null : Path.Combine(folder, file);
        }

        private static void Forget(string path)
        {
            if (!_byPath.TryGetValue(path, out var node)) return;
            _byPath.Remove(path);
            _lru.Remove(node);
            if (node.Value.tex != null) DestroyTexture(node.Value.tex);
        }

        private static void DestroyTexture(Texture2D t)
        {
            if (Application.isPlaying) UnityEngine.Object.Destroy(t);
            else UnityEngine.Object.DestroyImmediate(t);
        }

        private static void Warn(string why)
        {
            if (_warned) return;
            _warned = true;
            Debug.LogWarning("No picture for this look (" + why + "). The look is logged.");
        }
    }
}
