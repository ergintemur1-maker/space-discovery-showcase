using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace StarDiscovery.Core.Tests
{
    public class ConstellationDataTests
    {
        static JObject Load() => JObject.Parse(File.ReadAllText(Path.Combine(TestPaths.DataDir, "constellations.json")));

        [Test]
        public void Labels_AreOfficialIauNames_AndAscii()
        {
            var names = Load()["labels"].Select(l => (string)l["name"]).ToList();
            Assert.AreEqual(88, names.Distinct().Count());
            foreach (var n in new[] { "Ursa Major", "Orion", "Canis Major", "Serpens" }) Assert.Contains(n, names);
            Assert.IsFalse(names.Contains("Big Dipper"));
            Assert.IsTrue(names.All(n => n.All(ch => ch < 128)), "non-ASCII character in a label");
        }
    }
}
