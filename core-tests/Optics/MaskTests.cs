using System.Linq;
using NUnit.Framework;

namespace StarDiscovery.Core.Tests
{
    public class MaskTests
    {
        [Test] public void Mask360_ExactAtIntegerAzimuths() { var l = new Location { HorizonMaskDeg = Enumerable.Range(0, 360).Select(i => (double)(i % 7)).ToArray() }; Assert.AreEqual(3.0, l.MaskAltAt(3), 1e-9); Assert.AreEqual(6.0, l.MaskAltAt(6), 1e-9); }
        [Test] public void Mask360_InterpolatesBetweenDegrees() { var m = new double[360]; m[150] = 10; m[151] = 40; var l = new Location { HorizonMaskDeg = m }; Assert.AreEqual(25.0, l.MaskAltAt(150.5), 1e-9); }
        [Test] public void Mask360_WrapsAt359() { var m = new double[360]; m[359] = 20; m[0] = 10; var l = new Location { HorizonMaskDeg = m }; Assert.AreEqual(15.0, l.MaskAltAt(359.5), 1e-9); }
    }
}
