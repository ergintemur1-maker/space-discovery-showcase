#if !GLTFAST
using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using StarDiscovery.EditorTools;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace StarDiscovery.Tests
{
    /// <summary>GlbImporter: container validation on the committed foreground GLB, the imported meshes' handedness, and
    /// which folders it imports from.</summary>
    public class GlbImporterTests
    {
        public const string Glb = "Assets/Art/Galata/Foreground/galata_foreground.glb";

        private static byte[] Bytes()
        {
            var b = File.ReadAllBytes(Glb);
            Assert.Greater(b.Length, 1000, "LFS object pulled?");
            return b;
        }

        [Test]
        public void Parse_CommittedGlb_HeaderAndChunks()
        {
            var b = Bytes();
            var g = GlbImporter.GlbFile.Parse(b);
            Assert.AreEqual(4, ((Newtonsoft.Json.Linq.JArray)g.Json["meshes"]).Count, "bench, notebook, lamp, cobbles");
            Assert.Greater(g.BinOffset, 20);
            Assert.Greater(g.BinLength, 0);
            Assert.LessOrEqual(g.BinOffset + (long)g.BinLength, b.Length);
            Assert.AreSame(b, g.Data, "the BIN chunk is read in place, not copied");
            Assert.IsNull(g.Json["buffers"][0]["uri"], "GLB-embedded buffer");
            // every accessor the meshes use reads inside its view
            foreach (var m in g.Json["meshes"])
                foreach (var p in m["primitives"])
                {
                    var pos = g.Floats((int)p["attributes"]["POSITION"], 3);
                    if (p["indices"] != null) g.Indices((int)p["indices"], pos.Length / 3);
                }
        }

        [Test]
        public void Parse_Truncated_Throws()
        {
            var b = Bytes();
            var half = new byte[b.Length / 2];
            Buffer.BlockCopy(b, 0, half, 0, half.Length);
            Assert.Throws<InvalidDataException>(() => GlbImporter.GlbFile.Parse(half), "header length > file");

            var bad = (byte[])b.Clone();
            BitConverter.GetBytes(int.MaxValue).CopyTo(bad, 12); // first chunk claims 2 GB
            Assert.Throws<InvalidDataException>(() => GlbImporter.GlbFile.Parse(bad), "chunk overrun");

            var magic = (byte[])b.Clone();
            magic[0] = 0;
            Assert.Throws<InvalidDataException>(() => GlbImporter.GlbFile.Parse(magic), "magic");
            Assert.Throws<InvalidDataException>(() => GlbImporter.GlbFile.Parse(new byte[8]), "too short");
        }

        [Test]
        public void Parse_AccessorOutOfRange_Throws()
        {
            var g = GlbImporter.GlbFile.Parse(Bytes());
            int n = ((Newtonsoft.Json.Linq.JArray)g.Json["accessors"]).Count;
            Assert.Throws<InvalidDataException>(() => g.Floats(n, 3), "accessor index");
            int pos = (int)g.Json["meshes"][0]["primitives"][0]["attributes"]["POSITION"];
            Assert.Throws<InvalidDataException>(() => g.Floats(pos, 2), "VEC3 read as VEC2");
            var p0 = g.Json["meshes"][0]["primitives"][0];
            if (p0["indices"] != null) Assert.Throws<InvalidDataException>(() => g.Indices((int)p0["indices"], 1), "index >= vertex count");
        }

        /// <summary>A view whose range leaves the (valid, in-bounds) BIN chunk, or overflows, is rejected; so is a sparse accessor.</summary>
        [Test]
        public void Parse_BadViewRange_AndSparse_Throw()
        {
            var g = GlbImporter.GlbFile.Parse(Bytes());
            int pos = (int)g.Json["meshes"][0]["primitives"][0]["attributes"]["POSITION"];
            int view = (int)g.Json["accessors"][pos]["bufferView"];
            var v = g.Json["bufferViews"][view];
            var keepOff = v["byteOffset"]; var keepLen = v["byteLength"];
            v["byteOffset"] = g.BinLength; // starts at the chunk's end
            Assert.Throws<InvalidDataException>(() => g.Floats(pos, 3), "view past the BIN chunk");
            v["byteOffset"] = 0; v["byteLength"] = (long)g.BinLength + 1;
            Assert.Throws<InvalidDataException>(() => g.Floats(pos, 3), "view one byte too long");
            v["byteOffset"] = long.MaxValue - 1; v["byteLength"] = 16;
            Assert.Throws<InvalidDataException>(() => g.Floats(pos, 3), "offset + length overflows");
            ((Newtonsoft.Json.Linq.JObject)v).Remove("byteLength");
            Assert.Throws<InvalidDataException>(() => g.Floats(pos, 3), "view without byteLength");
            v["byteOffset"] = keepOff; v["byteLength"] = keepLen;
            Assert.DoesNotThrow(() => g.Floats(pos, 3), "restored");
            g.Json["accessors"][pos]["sparse"] = new Newtonsoft.Json.Linq.JObject();
            Assert.Throws<InvalidDataException>(() => g.Floats(pos, 3), "sparse accessor");
        }

        /// <summary>buffers[0] without byteLength is invalid data, not a null reference.</summary>
        [Test]
        public void Parse_BufferWithoutByteLength_Throws()
        {
            var b = Bytes();
            var g = GlbImporter.GlbFile.Parse(b);
            var json = (Newtonsoft.Json.Linq.JObject)g.Json.DeepClone();
            ((Newtonsoft.Json.Linq.JObject)json["buffers"][0]).Remove("byteLength");
            Assert.Throws<InvalidDataException>(() => GlbImporter.GlbFile.Parse(Rebuild(json, b, g)));
            Assert.DoesNotThrow(() => GlbImporter.GlbFile.Parse(Rebuild((Newtonsoft.Json.Linq.JObject)g.Json, b, g)), "re-encoding itself is fine");
        }

        /// <summary>A GLB with this JSON chunk (space-padded to 4 bytes) and the original BIN chunk.</summary>
        private static byte[] Rebuild(Newtonsoft.Json.Linq.JObject json, byte[] orig, GlbImporter.GlbFile g)
        {
            var js = System.Text.Encoding.UTF8.GetBytes(json.ToString(Newtonsoft.Json.Formatting.None));
            int jl = (js.Length + 3) & ~3;
            int bl = (g.BinLength + 3) & ~3;
            var o = new byte[12 + 8 + jl + 8 + bl];
            BitConverter.GetBytes(0x46546C67u).CopyTo(o, 0);
            BitConverter.GetBytes(2u).CopyTo(o, 4);
            BitConverter.GetBytes((uint)o.Length).CopyTo(o, 8);
            BitConverter.GetBytes(jl).CopyTo(o, 12);
            BitConverter.GetBytes(0x4E4F534Au).CopyTo(o, 16);
            for (int i = 0; i < jl; i++) o[20 + i] = i < js.Length ? js[i] : (byte)0x20;
            int p = 20 + jl;
            BitConverter.GetBytes(bl).CopyTo(o, p);
            BitConverter.GetBytes(0x004E4942u).CopyTo(o, p + 4);
            Buffer.BlockCopy(orig, (int)g.BinOffset, o, p + 8, g.BinLength);
            return o;
        }

        /// <summary>Mirror conversion + re-winding: each triangle's geometric normal agrees with its stored normals.</summary>
        [Test]
        public void ImportedMeshes_WindingMatchesNormals()
        {
            int meshes = 0;
            foreach (var o in AssetDatabase.LoadAllAssetsAtPath(Glb))
            {
                var m = o as Mesh;
                if (m == null) continue;
                meshes++;
                var v = m.vertices;
                var n = m.normals;
                var t = m.triangles;
                int agree = 0, total = 0;
                for (int i = 0; i < t.Length; i += 3)
                {
                    Vector3 face = Vector3.Cross(v[t[i + 1]] - v[t[i]], v[t[i + 2]] - v[t[i]]);
                    if (face.sqrMagnitude < 1e-12f) continue;
                    total++;
                    if (Vector3.Dot(face, n[t[i]] + n[t[i + 1]] + n[t[i + 2]]) > 0f) agree++;
                }
                Assert.Greater(total, 0, m.name);
                Assert.GreaterOrEqual(agree, total * 0.99, m.name + ": " + agree + "/" + total + " triangles face their normals");
            }
            Assert.AreEqual(4, meshes, "meshes imported");
        }

        private const string TelescopeProbe = "Assets/Art/Telescopes/__glb_root_probe.glb";
        private const string OtherProbe = "Assets/Other/__glb_root_probe.glb";

        /// <summary>A minimal valid GLB: one node named <paramref name="node"/>, no buffers (JSON chunk only).</summary>
        private static byte[] TinyGlb(string node)
        {
            var json = "{\"asset\":{\"version\":\"2.0\"},\"scene\":0,\"scenes\":[{\"nodes\":[0]}],\"nodes\":[{\"name\":\"" + node + "\"}]}";
            var js = System.Text.Encoding.UTF8.GetBytes(json);
            int jl = (js.Length + 3) & ~3;
            var o = new byte[12 + 8 + jl];
            BitConverter.GetBytes(0x46546C67u).CopyTo(o, 0);
            BitConverter.GetBytes(2u).CopyTo(o, 4);
            BitConverter.GetBytes((uint)o.Length).CopyTo(o, 8);
            BitConverter.GetBytes(jl).CopyTo(o, 12);
            BitConverter.GetBytes(0x4E4F534Au).CopyTo(o, 16);
            for (int i = 0; i < jl; i++) o[20 + i] = i < js.Length ? js[i] : (byte)0x20;
            return o;
        }

        /// <summary>The telescope folder is a second import root: a GLB there imports, one under Assets/Other/ is refused.</summary>
        [Test]
        public void AllowsTelescopeRoot()
        {
            CollectionAssert.AreEqual(new[] { "Assets/Art/Galata/", "Assets/Art/Telescopes/" }, GlbImporter.AllowedRoots);
            bool madeTelescopes = !AssetDatabase.IsValidFolder("Assets/Art/Telescopes");
            bool madeOther = !AssetDatabase.IsValidFolder("Assets/Other");
            try
            {
                if (madeTelescopes) AssetDatabase.CreateFolder("Assets/Art", "Telescopes");
                if (madeOther) AssetDatabase.CreateFolder("Assets", "Other");
                File.WriteAllBytes(TelescopeProbe, TinyGlb("Probe"));
                File.WriteAllBytes(OtherProbe, TinyGlb("Probe"));
                LogAssert.ignoreFailingMessages = true; // the refused file logs an import error, which is the point
                AssetDatabase.ImportAsset(TelescopeProbe, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
                AssetDatabase.ImportAsset(OtherProbe, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
                var ok = AssetDatabase.LoadMainAssetAtPath(TelescopeProbe) as GameObject;
                Assert.IsNotNull(ok, "a GLB under Assets/Art/Telescopes/ imports");
                Assert.IsNotNull(ok.transform.Find("Probe"), "its node");
                Assert.IsNull(AssetDatabase.LoadMainAssetAtPath(OtherProbe) as GameObject, "a GLB under Assets/Other/ is refused");
            }
            finally
            {
                LogAssert.ignoreFailingMessages = false;
                AssetDatabase.DeleteAsset(TelescopeProbe);
                AssetDatabase.DeleteAsset(OtherProbe);
                if (madeOther) AssetDatabase.DeleteAsset("Assets/Other");
                if (madeTelescopes) AssetDatabase.DeleteAsset("Assets/Art/Telescopes");
            }
        }

        private const string FactorProbe = "Assets/Art/Telescopes/__glb_mr_factor_probe.glb";

        /// <summary>
        /// A GLB with one triangle and two materials sharing one 4x4 metallicRoughness PNG (G = 200 rough, B = 180
        /// metal): "Half" with metallicFactor 0.5 / roughnessFactor 0.4, "Plain" with no factors (1, 1).
        /// </summary>
        private static byte[] FactorGlb()
        {
            var png = new Texture2D(4, 4, TextureFormat.RGBA32, false, true);
            var px = new Color32[16];
            for (int i = 0; i < px.Length; i++) px[i] = new Color32(0, 200, 180, 255);
            png.SetPixels32(px);
            png.Apply();
            byte[] img = png.EncodeToPNG();
            UnityEngine.Object.DestroyImmediate(png);
            var bin = new System.Collections.Generic.List<byte>();
            foreach (var f in new[] { 0f, 0f, 0f, 1f, 0f, 0f, 0f, 1f, 0f }) bin.AddRange(BitConverter.GetBytes(f));
            int imgOffset = bin.Count;
            bin.AddRange(img);
            while (bin.Count % 4 != 0) bin.Add(0);
            string json = "{\"asset\":{\"version\":\"2.0\"},\"scene\":0,\"scenes\":[{\"nodes\":[0,1]}]," +
                "\"nodes\":[{\"name\":\"Half\",\"mesh\":0},{\"name\":\"Plain\",\"mesh\":1}]," +
                "\"meshes\":[{\"name\":\"tri\",\"primitives\":[{\"attributes\":{\"POSITION\":0},\"material\":0}]}," +
                "{\"name\":\"tri2\",\"primitives\":[{\"attributes\":{\"POSITION\":0},\"material\":1}]}]," +
                "\"materials\":[{\"name\":\"Half\",\"pbrMetallicRoughness\":{\"metallicFactor\":0.5,\"roughnessFactor\":0.4,\"metallicRoughnessTexture\":{\"index\":0}}}," +
                "{\"name\":\"Plain\",\"pbrMetallicRoughness\":{\"metallicRoughnessTexture\":{\"index\":0}}}]," +
                "\"textures\":[{\"source\":0}],\"images\":[{\"name\":\"mr\",\"mimeType\":\"image/png\",\"bufferView\":1}]," +
                "\"accessors\":[{\"bufferView\":0,\"componentType\":5126,\"count\":3,\"type\":\"VEC3\"}]," +
                "\"bufferViews\":[{\"buffer\":0,\"byteOffset\":0,\"byteLength\":36},{\"buffer\":0,\"byteOffset\":" + imgOffset + ",\"byteLength\":" + img.Length + "}]," +
                "\"buffers\":[{\"byteLength\":" + bin.Count + "}]}";
            var js = System.Text.Encoding.UTF8.GetBytes(json);
            int jl = (js.Length + 3) & ~3;
            var o = new byte[12 + 8 + jl + 8 + bin.Count];
            BitConverter.GetBytes(0x46546C67u).CopyTo(o, 0);
            BitConverter.GetBytes(2u).CopyTo(o, 4);
            BitConverter.GetBytes((uint)o.Length).CopyTo(o, 8);
            BitConverter.GetBytes(jl).CopyTo(o, 12);
            BitConverter.GetBytes(0x4E4F534Au).CopyTo(o, 16);
            for (int i = 0; i < jl; i++) o[20 + i] = i < js.Length ? js[i] : (byte)0x20;
            int b0 = 20 + jl;
            BitConverter.GetBytes(bin.Count).CopyTo(o, b0);
            BitConverter.GetBytes(0x004E4942u).CopyTo(o, b0 + 4);
            bin.CopyTo(o, b0 + 8);
            return o;
        }

        /// <summary>Mean RGBA of a (compressed, non-readable) texture, read back through the GPU.</summary>
        private static Color GpuMean(Texture t)
        {
            var rt = RenderTexture.GetTemporary(4, 4, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
            var prev = RenderTexture.active;
            Graphics.Blit(t, rt);
            RenderTexture.active = rt;
            var tx = new Texture2D(4, 4, TextureFormat.RGBAFloat, false, true);
            tx.ReadPixels(new Rect(0, 0, 4, 4), 0, 0);
            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(rt);
            Color sum = Color.clear;
            foreach (var p in tx.GetPixels()) sum += p;
            UnityEngine.Object.DestroyImmediate(tx);
            return sum / 16f;
        }

        /// <summary>
        /// glTF: metallic = metallicFactor x B, roughness = roughnessFactor x G. URP Lit ignores _Metallic once a
        /// MetallicGloss map is set, so the factors must be in the built map: Half gets R = 0.5 x 180 = 90,
        /// A = 255 - 0.4 x 200 = 175; Plain keeps R = 180, A = 55, in its own texture with the old sub-asset name.
        /// </summary>
        [Test]
        public void MetallicRoughnessFactorsMultiplyTheMap()
        {
            try
            {
                File.WriteAllBytes(FactorProbe, FactorGlb());
                AssetDatabase.ImportAsset(FactorProbe, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
                var mats = AssetDatabase.LoadAllAssetsAtPath(FactorProbe).OfType<Material>().ToDictionary(m => m.name);
                Assert.AreEqual(2, mats.Count, "two materials");
                var half = mats["Half"].GetTexture("_MetallicGlossMap");
                var plain = mats["Plain"].GetTexture("_MetallicGlossMap");
                Assert.IsNotNull(half, "Half has a MetallicGloss map");
                Assert.IsNotNull(plain, "Plain has a MetallicGloss map");
                Assert.AreNotSame(half, plain, "different factors, different baked maps");
                Assert.AreEqual("mr_metalgloss", plain.name, "factors of 1 keep the old texture name");
                foreach (var m in mats.Values)
                {
                    Assert.IsTrue(m.IsKeywordEnabled("_METALLICSPECGLOSSMAP"), m.name);
                    Assert.AreEqual(1f, m.GetFloat("_Smoothness"), 1e-6f, m.name + ": smoothness comes from the map alone");
                }
                Color h = GpuMean(half), p = GpuMean(plain);
                Assert.AreEqual(90f / 255f, h.r, 0.015f, "Half metallic = 0.5 x B");
                Assert.AreEqual(175f / 255f, h.a, 0.015f, "Half smoothness = 1 - 0.4 x G");
                Assert.AreEqual(180f / 255f, p.r, 0.015f, "Plain metallic = B");
                Assert.AreEqual(55f / 255f, p.a, 0.015f, "Plain smoothness = 1 - G");
            }
            finally
            {
                AssetDatabase.DeleteAsset(FactorProbe);
            }
        }

        [Test]
        public void MetalGlossTexel_FollowsGltf()
        {
            var mr = new Color32(7, 200, 180, 255);
            Assert.AreEqual(new Color32(180, 0, 0, 55), GlbImporter.MetalGlossTexel(mr, 1f, 1f), "factors 1: the old (B, 0, 0, 255 - G)");
            Assert.AreEqual(new Color32(90, 0, 0, 175), GlbImporter.MetalGlossTexel(mr, 0.5f, 0.4f), "metal 0.5 B, smooth 1 - 0.4 G");
            Assert.AreEqual(new Color32(0, 0, 0, 255), GlbImporter.MetalGlossTexel(mr, 0f, 0f), "factors 0: dielectric, mirror smooth");
            Assert.AreEqual("metalgloss", GlbImporter.MetalGlossUse(1f, 1f));
            Assert.AreEqual("metalgloss_m0.500_r0.400", GlbImporter.MetalGlossUse(0.5f, 0.4f));
            GlbImporter.ParseMetalGlossUse("metalgloss_m0.500_r0.400", out float m, out float r);
            Assert.AreEqual(0.5f, m, 1e-6f);
            Assert.AreEqual(0.4f, r, 1e-6f);
            GlbImporter.ParseMetalGlossUse("metalgloss", out m, out r);
            Assert.AreEqual(1f, m);
            Assert.AreEqual(1f, r);
        }

        /// <summary>
        /// The committed GLBs have no factors next to a metallicRoughness map (or 1), so the fix leaves them as they
        /// were: the same "&lt;image&gt;_metalgloss" textures with the means read before the change (2026-11-25), and the
        /// street's extracted .mat files still point at them.
        /// </summary>
        [TestCase(Glb, "M_FG_Cobbles", "FG_Cobbles_mr_metalgloss", 0.0000f, 0.4217f)]
        [TestCase(Glb, "M_FG_Bench", "FG_Bench_mr_metalgloss", 0.0097f, 0.5318f)]
        [TestCase(Glb, "M_FG_LampNear", "FG_LampNear_mr_metalgloss", 0.0153f, 0.8714f)]
        [TestCase(Glb, "M_FG_Notebook", "FG_Notebook_mr_metalgloss", 0.0000f, 0.4823f)]
        [TestCase("Assets/Art/Telescopes/scope_50.glb", "TS_PaintWhite", "TS_Paint_metal-TS_Paint_rough_metalgloss", 0.0000f, 0.8997f)]
        [TestCase("Assets/Art/Telescopes/scope_80.glb", "TS_PaintWhite", "TS_Paint_metal-TS_Paint_rough_metalgloss", 0.0000f, 0.8997f)]
        public void CommittedGlbMetalGlossUnchanged(string glb, string material, string texture, float meanR, float meanA)
        {
            var m = AssetDatabase.LoadAllAssetsAtPath(glb).OfType<Material>().Single(x => x.name == material);
            var t = m.GetTexture("_MetallicGlossMap");
            Assert.IsNotNull(t, material);
            Assert.AreEqual(texture, t.name);
            var rt = RenderTexture.GetTemporary(64, 64, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
            var prev = RenderTexture.active;
            Graphics.Blit(t, rt);
            RenderTexture.active = rt;
            var tx = new Texture2D(64, 64, TextureFormat.RGBAFloat, false, true);
            tx.ReadPixels(new Rect(0, 0, 64, 64), 0, 0);
            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(rt);
            double r = 0, a = 0;
            var px = tx.GetPixels();
            foreach (var p in px) { r += p.r; a += p.a; }
            UnityEngine.Object.DestroyImmediate(tx);
            Assert.AreEqual(meanR, r / px.Length, 0.0005, material + " metallic mean");
            Assert.AreEqual(meanA, a / px.Length, 0.0005, material + " smoothness mean");
            if (glb == Glb)
            {
                var mat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Art/Galata/Foreground/Materials/" + material + ".mat");
                Assert.IsNotNull(mat, material + ".mat");
                Assert.AreSame(t, mat.GetTexture("_MetallicGlossMap"), material + ".mat still points at the GLB's map");
            }
        }

        public const string Scope50 = "Assets/Art/Telescopes/scope_50.glb";

        private static Transform FindDeep(Transform t, string name)
        {
            if (t.name == name) return t;
            foreach (Transform c in t)
            {
                var f = FindDeep(c, name);
                if (f != null) return f;
            }
            return null;
        }

        /// <summary>The 50 mm refractor (art/blender/scripts/telescope_50.py): every node Unity relies on, the pivot chain,
        /// and the axes (Y up, tube forward = optical axis).</summary>
        [Test]
        public void Scope50NodesPresent()
        {
            var root = AssetDatabase.LoadMainAssetAtPath(Scope50) as GameObject;
            Assert.IsNotNull(root, "scope_50.glb imported (LFS object pulled?)");
            var mount = root.transform.Find("Mount");
            Assert.IsNotNull(mount, "Mount is the GLB root node");
            Assert.AreEqual(1.10f, mount.localPosition.y, 0.001f, "Mount sits at the tripod head, 1.10 m up (Y-up)");
            var az = mount.Find("AzPivot");
            Assert.IsNotNull(az, "AzPivot under Mount");
            var alt = az.Find("AltPivot");
            Assert.IsNotNull(alt, "AltPivot under AzPivot");
            Assert.AreEqual(0.20f, alt.localPosition.y, 0.001f, "alt axis 0.20 m above the head");
            var tube = alt.Find("Tube");
            Assert.IsNotNull(tube, "Tube under AltPivot");
            Assert.IsNotNull(mount.Find("Tripod"), "Tripod under Mount (does not turn)");
            Assert.IsNotNull(az.Find("SlowMotion"), "SlowMotion under AzPivot");
            foreach (var n in new[] { "DewShield", "Objective", "Focuser", "FocusKnobL", "FocusKnobR", "Diagonal", "Eyepiece_ep_25",
                                      "Eyepiece_ep_10", "Eyepiece_ep_6", "Finder", "FinderBracket", "SolarFilm" })
                Assert.IsNotNull(FindDeep(tube, n), n + " under Tube");
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                Assert.IsTrue(t.localRotation == Quaternion.identity, t.name + " rests unrotated");
            // optical axis = Tube's local forward: the objective lies ahead of the pivot, the focuser behind it
            var obj = FindDeep(tube, "Objective").GetComponent<MeshFilter>().sharedMesh;
            Assert.Greater(obj.bounds.center.z, 0.25f, "objective forward (+z)");
            Assert.Less(FindDeep(tube, "Focuser").localPosition.z, -0.2f, "focuser behind (-z)");
            Assert.Greater(FindDeep(tube, "Eyepiece_ep_25").localPosition.y, 0.04f, "eyepiece up out of the diagonal (rest pose)");
            Assert.AreEqual(9, AssetDatabase.LoadAllAssetsAtPath(Scope50).OfType<Material>().Count(), "materials");
        }

        public const string Scope80 = "Assets/Art/Telescopes/scope_80.glb";

        /// <summary>The 80 mm refractor (art/blender/scripts/telescope_80.py): the same node names as the 50 mm, its head
        /// 1.15 m up, the mount on a 0.25 m pier, the tube 0.95 m long incl. the dew shield, 95 mm across.</summary>
        [Test]
        public void Scope80NodesPresent()
        {
            var root = AssetDatabase.LoadMainAssetAtPath(Scope80) as GameObject;
            Assert.IsNotNull(root, "scope_80.glb imported (LFS object pulled?)");
            var mount = root.transform.Find("Mount");
            Assert.IsNotNull(mount, "Mount is the GLB root node");
            Assert.AreEqual(1.15f, mount.localPosition.y, 0.001f, "Mount sits at the tripod head, 1.15 m up (Y-up)");
            var az = mount.Find("AzPivot");
            Assert.IsNotNull(az, "AzPivot under Mount");
            Assert.AreEqual(0.25f, az.localPosition.y, 0.001f, "the mount on its 0.25 m pier");
            var alt = az.Find("AltPivot");
            Assert.IsNotNull(alt, "AltPivot under AzPivot");
            Assert.AreEqual(0.24f, alt.localPosition.y, 0.001f, "alt axis 0.24 m above the pier");
            var tube = alt.Find("Tube");
            Assert.IsNotNull(tube, "Tube under AltPivot");
            Assert.IsNotNull(mount.Find("Tripod"), "Tripod under Mount (does not turn)");
            Assert.IsNotNull(az.Find("SlowMotion"), "SlowMotion under AzPivot");
            foreach (var n in new[] { "DewShield", "Objective", "Focuser", "FocusKnobL", "FocusKnobR", "Diagonal", "Eyepiece_ep_25",
                                      "Eyepiece_ep_10", "Eyepiece_ep_6", "Finder", "FinderBracket", "SolarFilm" })
                Assert.IsNotNull(FindDeep(tube, n), n + " under Tube");
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                Assert.IsTrue(t.localRotation == Quaternion.identity, t.name + " rests unrotated");
            var tb = tube.GetComponent<MeshFilter>().sharedMesh.bounds;
            var db = FindDeep(tube, "DewShield").GetComponent<MeshFilter>().sharedMesh.bounds;
            Assert.AreEqual(0.95f, Mathf.Max(tb.max.z, db.max.z) - Mathf.Min(tb.min.z, db.min.z), 0.002f, "0.95 m incl. the dew shield");
            Assert.AreEqual(0.105f, db.size.x, 0.001f, "dew shield 105 mm");
            Assert.Greater(FindDeep(tube, "Objective").GetComponent<MeshFilter>().sharedMesh.bounds.center.z, 0.35f, "objective forward (+z)");
            Assert.Less(FindDeep(tube, "Focuser").localPosition.z, -0.3f, "focuser behind (-z)");
            Assert.Greater(FindDeep(tube, "Eyepiece_ep_25").localPosition.y, 0.04f, "eyepiece up out of the diagonal (rest pose)");
            Assert.AreEqual(10, AssetDatabase.LoadAllAssetsAtPath(Scope80).OfType<Material>().Count(), "materials (the 50 mm's + steel)");
        }
    }
}
#endif
