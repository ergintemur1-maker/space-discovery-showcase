using NUnit.Framework;
using StarDiscovery.EditorTools;
using UnityEditor;
using UnityEngine;

namespace StarDiscovery.Tests
{
    /// <summary>
    /// Non-Standalone builds: WebGL and Android overrides with max sizes on the big textures (panoramas 4K, Moon 4K
    /// colour / 2K relief, Milky Way 4K; the depth map is RGHalf on every platform, see PanoramaScopeTests), no BC6H /
    /// BC7 on WebGL (most browsers cannot sample them), and the foreground GLB bakes compressed per target, 2K away
    /// from desktop.
    /// </summary>
    public class TexturePlatformTests
    {
        [TestCase("Assets/Art/Panoramas/galata_night.exr", 4096)]
        [TestCase("Assets/Art/Panoramas/galata_night_alpha.png", 4096)]
        [TestCase("Assets/Art/Panoramas/galata_dusk.png", 4096)]
        [TestCase("Assets/Art/Panoramas/galata_day.png", 4096)]
        [TestCase("Assets/Art/Panoramas/galata_tower_night.exr", 4096)]
        [TestCase("Assets/Art/Panoramas/galata_tower_night_alpha.png", 4096)]
        [TestCase("Assets/Art/Panoramas/galata_tower_dusk.png", 4096)]
        [TestCase("Assets/Art/Panoramas/galata_tower_day.png", 4096)]
        [TestCase("Assets/Art/Planets/moon_lroc_8k.jpg", 4096)]
        [TestCase("Assets/Art/Planets/moon_normal_4k.png", 2048)]
        [TestCase("Assets/Art/Sky/milkyway_2020_8k.exr", 4096)]
        public void WebGlAndAndroid_AreOverridden_AndCapped(string path, int max)
        {
            var imp = AssetImporter.GetAtPath(path) as TextureImporter;
            Assert.IsNotNull(imp, path);
            foreach (var target in new[] { "WebGL", "Android" })
            {
                var s = imp.GetPlatformTextureSettings(target);
                Assert.IsTrue(s.overridden, path + " " + target + " overridden");
                Assert.LessOrEqual(s.maxTextureSize, max, path + " " + target + " max size");
            }
            var web = imp.GetPlatformTextureSettings("WebGL").format;
            Assert.AreNotEqual(TextureImporterFormat.BC6H, web, path + ": no BC6H on WebGL");
            Assert.AreNotEqual(TextureImporterFormat.BC7, web, path + ": no BC7 on WebGL");
            // Desktop keeps the full-size originals.
            Assert.Greater(imp.GetPlatformTextureSettings("Standalone").maxTextureSize, max - 1, path + " Standalone");
        }

        [Test]
        public void GlbBakes_CompressPerTarget()
        {
            Assert.AreEqual(TextureFormat.BC7, GlbImporter.FormatFor(BuildTarget.StandaloneWindows64));
            Assert.AreEqual(TextureFormat.DXT5, GlbImporter.FormatFor(BuildTarget.WebGL));
            Assert.AreEqual(TextureFormat.ASTC_6x6, GlbImporter.FormatFor(BuildTarget.Android));
            Assert.IsTrue(GlbImporter.IsDesktop(BuildTarget.StandaloneWindows64));
            Assert.IsFalse(GlbImporter.IsDesktop(BuildTarget.WebGL));
            Assert.AreEqual(2048, GlbImporter.MobileMaxSize);
        }
    }
}
