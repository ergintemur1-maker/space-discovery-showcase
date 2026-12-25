using NUnit.Framework;

namespace StarDiscovery.Core.Tests
{
    public class SmokeTests
    {
        [Test] public void CoreCompilesAndVersionIsSet() => Assert.AreEqual("0.1.0", CoreInfo.Version);

        [Test] public void DataDirParentExists() => Assert.IsTrue(System.IO.Directory.Exists(System.IO.Path.GetDirectoryName(TestPaths.DataDir)));
    }
}
