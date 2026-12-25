// Steps aside when a real glTF importer is installed (GLTFAST is set by versionDefines in StarDiscovery.Editor.asmdef).
#if !GLTFAST
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEditor.AssetImporters;
using UnityEngine;
using UnityEngine.Rendering;

namespace StarDiscovery.EditorTools
{
    /// <summary>
    /// Minimal importer for the binary glTF files this project exports from Blender (Plan 2a, Task 8: the Galata
    /// foreground, art/blender/scripts/export_foreground.py; Plan 2b: the telescopes, art/blender/scripts/telescope_50.py
    /// and telescope_80.py).
    /// Only files under one of <see cref="AllowedRoots"/> are imported;
    /// anything else logs an import error. Supports exactly what that exporter writes: one GLB-embedded buffer, node
    /// hierarchy with TRS, triangle primitives (POSITION, NORMAL, TEXCOORD_0; uint8/16/32 indices), metallic-roughness
    /// materials with base colour, metallicRoughness (G rough, B metal), normal and emissive textures,
    /// KHR_materials_emissive_strength, embedded PNG/JPEG images. Every offset, count and index is validated against
    /// the file before it is read (InvalidDataException otherwise).
    /// Axes: Blender (x, y, z) -> glTF (x, z, -y) -> Unity (x, y, -z) = Blender (x, z, y): East stays +x, North +z,
    /// up +y. That is a mirror, so triangles are re-wound; UV v is flipped back (glTF v runs down); tangents are
    /// recomputed in Unity space (Blender baked the normal maps against UV-derived tangents too).
    /// Materials: URP Lit, metallic workflow (a Unity MetallicGloss map is built: R metal, A smoothness = 1 - rough).
    /// glTF multiplies metallicFactor / roughnessFactor with the map's B / G; URP Lit ignores _Metallic once a
    /// MetallicGloss map is set and only scales smoothness, so both factors are baked into the built map
    /// (<see cref="MetalGlossTexel"/>); factors of 1 keep the plain "metalgloss" texture (same sub-asset id as before);
    /// emission = emissiveTexture x emissiveFactor x strength (HDR). Sub-asset ids use names, not indices, so a
    /// re-export keeps materials pointing at the right textures.
    /// </summary>
    [ScriptedImporter(3, "glb")]
    public sealed class GlbImporter : ScriptedImporter
    {
        /// <summary>The only folders whose .glb files this importer reads (this project's own exports).</summary>
        public static readonly IReadOnlyList<string> AllowedRoots = Array.AsReadOnly(new[] { "Assets/Art/Galata/", "Assets/Art/Telescopes/" });

        public static bool IsAllowed(string assetPath)
        {
            string path = assetPath.Replace('\\', '/');
            foreach (var root in AllowedRoots)
                if (path.StartsWith(root, StringComparison.Ordinal)) return true;
            return false;
        }

        public const int MaxNodeDepth = 256;
        public const int MaxElements = 1 << 24; // per accessor

        public override void OnImportAsset(AssetImportContext ctx)
        {
            string path = ctx.assetPath.Replace('\\', '/');
            if (!IsAllowed(path))
            {
                ctx.LogImportError("GlbImporter only imports this project's own exports under " + string.Join(" or ", AllowedRoots) + ": " + path);
                return;
            }
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null)
            {
                ctx.LogImportError("Shader 'Universal Render Pipeline/Lit' not found (URP missing?)");
                return;
            }
            var glb = GlbFile.Parse(File.ReadAllBytes(path));
            var tex = new Dictionary<string, Texture2D>();
            var mats = new List<Material>();
            var jm = glb.Json["materials"] as JArray ?? new JArray();
            for (int i = 0; i < jm.Count; i++) mats.Add(MakeMaterial(ctx, glb, shader, (JObject)jm[i], i, tex));

            var meshes = new List<(Mesh mesh, int[] mat)>();
            var jmesh = glb.Json["meshes"] as JArray ?? new JArray();
            for (int i = 0; i < jmesh.Count; i++)
            {
                var r = MakeMesh(glb, (JObject)jmesh[i]);
                ctx.AddObjectToAsset("mesh:" + r.mesh.name + ":" + i, r.mesh);
                meshes.Add(r);
            }

            var root = new GameObject(Path.GetFileNameWithoutExtension(path));
            var nodes = glb.Json["nodes"] as JArray ?? new JArray();
            var scenes = glb.Json["scenes"] as JArray;
            int scene = glb.Json["scene"] != null ? (int)glb.Json["scene"] : 0;
            if (scenes == null || scene < 0 || scene >= scenes.Count) throw new InvalidDataException("scene " + scene);
            var visited = new HashSet<int>();
            foreach (var n in scenes[scene]["nodes"] as JArray ?? new JArray())
                MakeNode(nodes, (int)n, root.transform, meshes, mats, visited, 0);
            ctx.AddObjectToAsset("root", root);
            ctx.SetMainObject(root);
        }

        // ------------------------------------------------------------------ container

        /// <summary>A parsed GLB: its JSON and where the BIN chunk lies inside the file bytes (no copy).</summary>
        public sealed class GlbFile
        {
            public JObject Json;
            public byte[] Data;
            public int BinOffset, BinLength;

            public static GlbFile Parse(byte[] b)
            {
                if (b == null || b.Length < 20) throw new InvalidDataException("GLB too short");
                if (BitConverter.ToUInt32(b, 0) != 0x46546C67) throw new InvalidDataException("not a GLB (magic)");
                if (BitConverter.ToUInt32(b, 4) != 2) throw new InvalidDataException("GLB version is not 2");
                long total = BitConverter.ToUInt32(b, 8);
                if (total > b.Length || total < 20) throw new InvalidDataException("GLB length " + total + " vs file " + b.Length);
                var f = new GlbFile { Data = b, BinOffset = -1 };
                long p = 12;
                while (p + 8 <= total)
                {
                    int len = BitConverter.ToInt32(b, (int)p);
                    uint type = BitConverter.ToUInt32(b, (int)p + 4);
                    if (len < 0 || p + 8L + len > total) throw new InvalidDataException("GLB chunk at " + p + " overruns the file");
                    if (type == 0x4E4F534A && f.Json == null) f.Json = JObject.Parse(Encoding.UTF8.GetString(b, (int)p + 8, len));
                    else if (type == 0x004E4942 && f.BinOffset < 0) { f.BinOffset = (int)p + 8; f.BinLength = len; }
                    p += 8L + ((len + 3L) & ~3L); // chunks are 4-byte aligned
                }
                if (f.Json == null) throw new InvalidDataException("GLB without a JSON chunk");
                var buffers = f.Json["buffers"] as JArray;
                if (buffers != null && buffers.Count > 0)
                {
                    if (buffers.Count != 1 || buffers[0]["uri"] != null)
                        throw new InvalidDataException("only one GLB-embedded buffer is supported (no external uri)");
                    if (f.BinOffset < 0) throw new InvalidDataException("buffer declared but no BIN chunk");
                    if (buffers[0]["byteLength"] == null) throw new InvalidDataException("buffer 0 has no byteLength");
                    long declared = (long)buffers[0]["byteLength"];
                    if (declared > f.BinLength) throw new InvalidDataException("buffer byteLength " + declared + " > BIN chunk " + f.BinLength);
                }
                return f;
            }

            /// <summary>Absolute [offset, offset + length) of a bufferView inside Data, bounds-checked against the BIN chunk.</summary>
            public void View(int view, out long offset, out long length, out int stride)
            {
                var views = Json["bufferViews"] as JArray;
                if (views == null || view < 0 || view >= views.Count) throw new InvalidDataException("bufferView " + view);
                var v = views[view];
                if (v["buffer"] != null && (int)v["buffer"] != 0) throw new InvalidDataException("bufferView " + view + " not in buffer 0");
                if (v["byteLength"] == null) throw new InvalidDataException("bufferView " + view + " has no byteLength");
                long off = v["byteOffset"] != null ? (long)v["byteOffset"] : 0;
                long len = (long)v["byteLength"];
                try
                {
                    if (BinOffset < 0 || off < 0 || len < 0 || checked(off + len) > BinLength) throw new InvalidDataException("bufferView " + view + " outside the BIN chunk");
                    offset = checked(BinOffset + off);
                }
                catch (System.OverflowException) { throw new InvalidDataException("bufferView " + view + ": offset + length overflows"); }
                length = len;
                stride = v["byteStride"] != null ? (int)v["byteStride"] : 0;
            }

            private JToken Accessor(int acc, out int count, out long start, out long end, out int stride, int elemSize)
            {
                var accs = Json["accessors"] as JArray;
                if (accs == null || acc < 0 || acc >= accs.Count) throw new InvalidDataException("accessor " + acc);
                var a = accs[acc];
                if (a["sparse"] != null) throw new InvalidDataException("accessor " + acc + ": sparse not supported");
                if (a["bufferView"] == null) throw new InvalidDataException("accessor " + acc + ": no bufferView");
                count = (int)a["count"];
                if (count < 0 || count > MaxElements) throw new InvalidDataException("accessor " + acc + ": count " + count);
                View((int)a["bufferView"], out long vOff, out long vLen, out int vStride);
                long aOff = a["byteOffset"] != null ? (long)a["byteOffset"] : 0;
                stride = vStride > 0 ? vStride : elemSize;
                if (aOff < 0 || stride < elemSize) throw new InvalidDataException("accessor " + acc + ": offset/stride");
                start = vOff + aOff;
                end = vOff + vLen;
                if (count > 0 && checked(start + (long)(count - 1) * stride + elemSize) > end)
                    throw new InvalidDataException("accessor " + acc + " overruns its bufferView");
                return a;
            }

            public float[] Floats(int acc, int comps)
            {
                string expect = comps == 2 ? "VEC2" : comps == 3 ? "VEC3" : comps == 4 ? "VEC4" : "SCALAR";
                var a = Accessor(acc, out int count, out long start, out long _, out int stride, comps * 4);
                if ((int)a["componentType"] != 5126) throw new InvalidDataException("accessor " + acc + ": float expected");
                if ((string)a["type"] != expect) throw new InvalidDataException("accessor " + acc + ": " + (string)a["type"] + " but " + expect + " expected");
                var r = new float[checked(count * comps)];
                for (int i = 0; i < count; i++)
                    for (int c = 0; c < comps; c++) r[i * comps + c] = BitConverter.ToSingle(Data, (int)(start + (long)i * stride + c * 4));
                return r;
            }

            public int[] Indices(int acc, int vertexCount)
            {
                var accs = Json["accessors"] as JArray;
                if (accs == null || acc < 0 || acc >= accs.Count) throw new InvalidDataException("accessor " + acc);
                int type = (int)accs[acc]["componentType"];
                int size = type == 5125 ? 4 : type == 5123 ? 2 : type == 5121 ? 1 : throw new InvalidDataException("index type " + type);
                var a = Accessor(acc, out int count, out long start, out long _, out int stride, size);
                if ((string)a["type"] != "SCALAR") throw new InvalidDataException("accessor " + acc + ": indices must be SCALAR");
                if (count % 3 != 0) throw new InvalidDataException("accessor " + acc + ": " + count + " indices is not whole triangles");
                var r = new int[count];
                for (int i = 0; i < count; i++)
                {
                    int o = (int)(start + (long)i * stride);
                    long v = size == 4 ? BitConverter.ToUInt32(Data, o) : size == 2 ? BitConverter.ToUInt16(Data, o) : Data[o];
                    if (v >= vertexCount) throw new InvalidDataException("accessor " + acc + ": index " + v + " >= vertex count " + vertexCount);
                    r[i] = (int)v;
                }
                return r;
            }

            /// <summary>Copy of an embedded image's bytes (bufferView only; data: or file uris are refused).</summary>
            public byte[] ImageBytes(int image)
            {
                var imgs = Json["images"] as JArray;
                if (imgs == null || image < 0 || image >= imgs.Count) throw new InvalidDataException("image " + image);
                if (imgs[image]["bufferView"] == null) throw new InvalidDataException("image " + image + ": only bufferView images are supported");
                View((int)imgs[image]["bufferView"], out long off, out long len, out int _);
                var data = new byte[len];
                Buffer.BlockCopy(Data, (int)off, data, 0, (int)len);
                return data;
            }
        }

        // ------------------------------------------------------------------ meshes and nodes

        private static (Mesh mesh, int[] mat) MakeMesh(GlbFile g, JObject jm)
        {
            var pos = new List<Vector3>();
            var nrm = new List<Vector3>();
            var uv = new List<Vector2>();
            var subs = new List<int[]>();
            var mats = new List<int>();
            foreach (JObject prim in jm["primitives"] as JArray ?? new JArray())
            {
                if (prim["mode"] != null && (int)prim["mode"] != 4) throw new InvalidDataException("triangles only");
                var at = (JObject)prim["attributes"];
                if (at?["POSITION"] == null) throw new InvalidDataException("primitive without POSITION");
                int baseV = pos.Count;
                var p = g.Floats((int)at["POSITION"], 3);
                int count = p.Length / 3;
                var n = at["NORMAL"] != null ? g.Floats((int)at["NORMAL"], 3) : null;
                var t = at["TEXCOORD_0"] != null ? g.Floats((int)at["TEXCOORD_0"], 2) : null;
                if (n != null && n.Length != p.Length) throw new InvalidDataException("NORMAL count differs from POSITION");
                if (t != null && t.Length / 2 != count) throw new InvalidDataException("TEXCOORD_0 count differs from POSITION");
                for (int i = 0; i < count; i++)
                {
                    pos.Add(new Vector3(p[3 * i], p[3 * i + 1], -p[3 * i + 2]));
                    nrm.Add(n != null ? new Vector3(n[3 * i], n[3 * i + 1], -n[3 * i + 2]) : Vector3.up);
                    uv.Add(t != null ? new Vector2(t[2 * i], 1f - t[2 * i + 1]) : Vector2.zero);
                }
                int[] idx;
                if (prim["indices"] != null) idx = g.Indices((int)prim["indices"], count);
                else
                {
                    if (count % 3 != 0) throw new InvalidDataException("non-indexed primitive is not whole triangles");
                    idx = new int[count];
                    for (int i = 0; i < count; i++) idx[i] = i;
                }
                var tri = new int[idx.Length];
                for (int i = 0; i < idx.Length; i += 3) { tri[i] = baseV + idx[i]; tri[i + 1] = baseV + idx[i + 2]; tri[i + 2] = baseV + idx[i + 1]; }
                subs.Add(tri);
                mats.Add(prim["material"] != null ? (int)prim["material"] : -1);
            }
            var m = new Mesh { name = (string)jm["name"] ?? "mesh" };
            if (pos.Count > 65535) m.indexFormat = IndexFormat.UInt32;
            m.SetVertices(pos);
            m.SetNormals(nrm);
            m.SetUVs(0, uv);
            m.subMeshCount = subs.Count;
            for (int i = 0; i < subs.Count; i++) m.SetTriangles(subs[i], i);
            m.RecalculateBounds();
            m.RecalculateTangents();
            return (m, mats.ToArray());
        }

        private static void MakeNode(JArray nodes, int i, Transform parent, List<(Mesh mesh, int[] mat)> meshes, List<Material> mats,
            HashSet<int> visited, int depth)
        {
            if (depth > MaxNodeDepth) throw new InvalidDataException("node tree deeper than " + MaxNodeDepth);
            if (i < 0 || i >= nodes.Count) throw new InvalidDataException("node " + i);
            if (!visited.Add(i)) throw new InvalidDataException("node " + i + " used twice (cycle or shared node)");
            var jn = (JObject)nodes[i];
            if (jn["matrix"] != null) throw new InvalidDataException("node " + i + ": matrix not supported (export TRS)");
            var go = new GameObject((string)jn["name"] ?? "node" + i);
            go.transform.SetParent(parent, false);
            if (jn["translation"] is JArray t && t.Count == 3) go.transform.localPosition = new Vector3((float)t[0], (float)t[1], -(float)t[2]);
            if (jn["rotation"] is JArray q && q.Count == 4) go.transform.localRotation = new Quaternion(-(float)q[0], -(float)q[1], (float)q[2], (float)q[3]);
            if (jn["scale"] is JArray s && s.Count == 3) go.transform.localScale = new Vector3((float)s[0], (float)s[1], (float)s[2]);
            if (jn["mesh"] != null)
            {
                int mi0 = (int)jn["mesh"];
                if (mi0 < 0 || mi0 >= meshes.Count) throw new InvalidDataException("node " + i + ": mesh " + mi0);
                var (mesh, mi) = meshes[mi0];
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var r = go.AddComponent<MeshRenderer>();
                var arr = new Material[mi.Length];
                for (int k = 0; k < mi.Length; k++)
                {
                    if (mi[k] >= mats.Count) throw new InvalidDataException("node " + i + ": material " + mi[k]);
                    arr[k] = mi[k] >= 0 ? mats[mi[k]] : null;
                }
                r.sharedMaterials = arr;
            }
            if (jn["children"] is JArray ch)
                foreach (var c in ch) MakeNode(nodes, (int)c, go.transform, meshes, mats, visited, depth + 1);
        }

        // ------------------------------------------------------------------ materials and textures

        private static Material MakeMaterial(AssetImportContext ctx, GlbFile g, Shader shader, JObject jm, int index, Dictionary<string, Texture2D> cache)
        {
            var m = new Material(shader) { name = (string)jm["name"] ?? "material" + index };
            var pbr = jm["pbrMetallicRoughness"] as JObject ?? new JObject();
            Color baseColor = pbr["baseColorFactor"] is JArray bc && bc.Count == 4 ? new Color((float)bc[0], (float)bc[1], (float)bc[2], (float)bc[3]) : Color.white;
            m.SetColor("_BaseColor", baseColor.gamma); // URP colour properties are sRGB
            float metal = pbr["metallicFactor"] != null ? (float)pbr["metallicFactor"] : 1f;
            float rough = pbr["roughnessFactor"] != null ? (float)pbr["roughnessFactor"] : 1f;
            m.SetFloat("_WorkflowMode", 1f);
            m.SetFloat("_Metallic", metal);
            m.SetFloat("_Smoothness", 1f - rough);
            if (pbr["baseColorTexture"] is JObject bt) m.SetTexture("_BaseMap", Tex(ctx, g, (int)bt["index"], "albedo", cache));
            if (pbr["metallicRoughnessTexture"] is JObject mr)
            {
                // The factors are baked into the map (URP would ignore _Metallic and cannot scale roughness).
                m.SetTexture("_MetallicGlossMap", Tex(ctx, g, (int)mr["index"], MetalGlossUse(metal, rough), cache));
                m.EnableKeyword("_METALLICSPECGLOSSMAP");
                m.SetFloat("_Smoothness", 1f); // the map's alpha is the smoothness
                m.SetFloat("_GlossMapScale", 1f);
            }
            if (jm["normalTexture"] is JObject nt)
            {
                m.SetTexture("_BumpMap", Tex(ctx, g, (int)nt["index"], "normal", cache));
                m.SetFloat("_BumpScale", nt["scale"] != null ? (float)nt["scale"] : 1f);
                m.EnableKeyword("_NORMALMAP");
            }
            Color em = jm["emissiveFactor"] is JArray ef && ef.Count == 3 ? new Color((float)ef[0], (float)ef[1], (float)ef[2]) : Color.black;
            float strength = jm["extensions"]?["KHR_materials_emissive_strength"]?["emissiveStrength"] != null
                ? (float)jm["extensions"]["KHR_materials_emissive_strength"]["emissiveStrength"] : 1f;
            if (em.maxColorComponent > 0f)
            {
                if (jm["emissiveTexture"] is JObject et) m.SetTexture("_EmissionMap", Tex(ctx, g, (int)et["index"], "albedo", cache));
                var e = em * strength;
                e.a = 1f;
                m.SetColor("_EmissionColor", e.gamma); // HDR colour property: sRGB-encoded like the others
                m.EnableKeyword("_EMISSION");
                m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.BakedEmissive; // URP drops _EMISSION without an emissive GI flag
            }
            else m.SetColor("_EmissionColor", Color.black);
            ctx.AddObjectToAsset("mat:" + m.name, m);
            return m;
        }

        public const string MetalGloss = "metalgloss";

        /// <summary>
        /// Unity MetallicGloss texel from a glTF metallicRoughness texel and the material's factors, as glTF specifies:
        /// metallic = metallicFactor x B, roughness = roughnessFactor x G (both in 0..1); R = metallic,
        /// A = smoothness = 1 - roughness. With factors of 1 this is (B, 0, 0, 255 - G), the importer's old result.
        /// </summary>
        public static Color32 MetalGlossTexel(Color32 mr, float metallicFactor, float roughnessFactor)
        {
            float metal = Mathf.Clamp01(metallicFactor) * mr.b;
            float rough = Mathf.Clamp01(roughnessFactor) * mr.g;
            return new Color32((byte)Mathf.RoundToInt(metal), 0, 0, (byte)(255 - Mathf.RoundToInt(rough)));
        }

        /// <summary>
        /// Texture "use" for a metallicRoughness map with these factors: plain "metalgloss" when both are 1 (the
        /// sub-asset id stays "tex:&lt;image&gt;:metalgloss"), else "metalgloss_m&lt;metal&gt;_r&lt;rough&gt;" (3 decimals), so
        /// materials sharing one image with different factors each get their own baked map.
        /// </summary>
        public static string MetalGlossUse(float metallicFactor, float roughnessFactor)
        {
            float m = Mathf.Clamp01(metallicFactor), r = Mathf.Clamp01(roughnessFactor);
            if (m == 1f && r == 1f) return MetalGloss;
            return MetalGloss + "_m" + m.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture)
                + "_r" + r.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture);
        }

        /// <summary>The factors a <see cref="MetalGlossUse"/> string stands for (1, 1 for the plain one).</summary>
        public static void ParseMetalGlossUse(string use, out float metallicFactor, out float roughnessFactor)
        {
            metallicFactor = 1f; roughnessFactor = 1f;
            if (use == MetalGloss) return;
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            int mi = use.IndexOf("_m", StringComparison.Ordinal), ri = use.IndexOf("_r", StringComparison.Ordinal);
            if (mi < 0 || ri < mi) throw new ArgumentException("not a metalgloss use: " + use);
            metallicFactor = float.Parse(use.Substring(mi + 2, ri - mi - 2), inv);
            roughnessFactor = float.Parse(use.Substring(ri + 2), inv);
        }

        /// <summary>
        /// One Texture2D per (image, use): albedo = sRGB, normal/metalgloss = linear; BC7, mipmaps, clamp. Sub-asset id =
        /// image name + use (stable across re-exports). The CPU copy is released after compression.
        /// </summary>
        /// <summary>Foreground bakes on WebGL / Android / iOS: at most this many pixels a side.</summary>
        public const int MobileMaxSize = 2048;

        public static bool IsDesktop(BuildTarget t) =>
            t == BuildTarget.StandaloneWindows || t == BuildTarget.StandaloneWindows64 || t == BuildTarget.StandaloneOSX
            || t == BuildTarget.StandaloneLinux64;

        /// <summary>
        /// Compressed format per build target: BC7 on desktop; WebGL gets DXT5 (BC7 needs an extension many browsers lack);
        /// Android / iOS get ASTC 6x6; anything else stays uncompressed RGBA32.
        /// </summary>
        public static TextureFormat FormatFor(BuildTarget t) =>
            IsDesktop(t) ? TextureFormat.BC7
            : t == BuildTarget.WebGL ? TextureFormat.DXT5
            : t == BuildTarget.Android || t == BuildTarget.iOS ? TextureFormat.ASTC_6x6
            : TextureFormat.RGBA32;

        private static Texture2D Downscale(Texture2D src, int max, bool linear)
        {
            float k = (float)max / Mathf.Max(src.width, src.height);
            int w = Mathf.Max(1, Mathf.RoundToInt(src.width * k)), h = Mathf.Max(1, Mathf.RoundToInt(src.height * k));
            var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, linear ? RenderTextureReadWrite.Linear : RenderTextureReadWrite.sRGB);
            var prev = RenderTexture.active;
            var dst = new Texture2D(w, h, TextureFormat.RGBA32, true, linear);
            try
            {
                src.Apply(true);
                Graphics.Blit(src, rt);
                RenderTexture.active = rt;
                dst.ReadPixels(new Rect(0, 0, w, h), 0, 0, false);
            }
            finally
            {
                RenderTexture.active = prev;
                RenderTexture.ReleaseTemporary(rt);
                UnityEngine.Object.DestroyImmediate(src);
            }
            return dst;
        }

        private static Texture2D Tex(AssetImportContext ctx, GlbFile g, int texIndex, string use, Dictionary<string, Texture2D> cache)
        {
            var texs = g.Json["textures"] as JArray;
            if (texs == null || texIndex < 0 || texIndex >= texs.Count || texs[texIndex]["source"] == null) throw new InvalidDataException("texture " + texIndex);
            int img = (int)texs[texIndex]["source"];
            var imgs = g.Json["images"] as JArray;
            if (imgs == null || img < 0 || img >= imgs.Count) throw new InvalidDataException("image " + img);
            string name = (string)imgs[img]["name"] ?? "image" + img;
            string key = name + ":" + use;
            if (cache.TryGetValue(key, out var hit)) return hit;
            bool linear = use != "albedo";
            var t = new Texture2D(2, 2, TextureFormat.RGBA32, true, linear);
            if (!t.LoadImage(g.ImageBytes(img), false)) throw new InvalidDataException("image " + name + " does not decode");
            if (use.StartsWith(MetalGloss, StringComparison.Ordinal))
            {
                ParseMetalGlossUse(use, out float metal, out float rough);
                var px = t.GetPixels32();
                for (int i = 0; i < px.Length; i++) px[i] = MetalGlossTexel(px[i], metal, rough); // R metal, A smooth
                t.SetPixels32(px);
            }
            var target = ctx.selectedBuildTarget;
            if (!IsDesktop(target) && Mathf.Max(t.width, t.height) > MobileMaxSize) t = Downscale(t, MobileMaxSize, linear);
            t.Apply(true);
            EditorUtility.CompressTexture(t, FormatFor(target), TextureCompressionQuality.Normal);
            t.Apply(false, true); // upload, drop the CPU copy
            t.name = name + "_" + use;
            t.wrapMode = TextureWrapMode.Clamp;
            t.filterMode = FilterMode.Trilinear;
            t.anisoLevel = 8;
            ctx.AddObjectToAsset("tex:" + key, t);
            cache[key] = t;
            return t;
        }
    }
}
#endif
