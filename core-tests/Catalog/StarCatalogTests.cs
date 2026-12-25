using System.IO;
using NUnit.Framework;

namespace StarDiscovery.Core.Tests
{
    public class StarCatalogTests
    {
        static StarCatalog Load() => StarCatalog.LoadCsv(File.OpenText(Path.Combine(TestPaths.DataDir, "bsc5.csv")));
        [Test] public void Count() => Assert.That(Load().Stars.Count, Is.InRange(9090, 9110));
        [Test] public void Sirius() { Assert.IsTrue(Load().TryGet(2491, out var s)); Assert.AreEqual(101.287, s.RaDeg, 0.01); Assert.AreEqual(-16.716, s.DecDeg, 0.01); Assert.AreEqual(-1.46, s.VMag, 0.01); Assert.AreEqual(0.00, s.Bv, 0.01); }
        [Test] public void Betelgeuse() { Assert.IsTrue(Load().TryGet(2061, out var s)); Assert.AreEqual(0.50, s.VMag, 0.05); Assert.AreEqual(1.85, s.Bv, 0.01); }
    }
}
