using NUnit.Framework;

namespace StarDiscovery.Core.Tests
{
    public class LookTimerTests
    {
        [Test]
        public void ShowsAfterHold()
        {
            var t = new LookTimer();
            Assert.IsNull(t.Update("a", 0));
            Assert.IsNull(t.Update("a", 0.4));
            Assert.AreEqual("a", t.Update("a", 0.5));
        }

        [Test]
        public void StaysWhileHeld()
        {
            var t = new LookTimer();
            t.Update("a", 0); t.Update("a", 0.5);
            for (double s = 0.6; s < 10; s += 0.3) Assert.AreEqual("a", t.Update("a", s));
        }

        [Test]
        public void HidesOneSecondAfterLeaving()
        {
            var t = new LookTimer();
            t.Update("a", 0); t.Update("a", 0.5);
            Assert.AreEqual("a", t.Update(null, 1.0));
            Assert.AreEqual("a", t.Update(null, 1.9));
            Assert.IsNull(t.Update(null, 2.0));
        }

        [Test]
        public void SwitchesAfterNewHold()
        {
            var t = new LookTimer();
            t.Update("a", 0); t.Update("a", 0.5);
            Assert.AreEqual("a", t.Update("b", 1.0));
            Assert.AreEqual("b", t.Update("b", 1.5));
        }

        [Test]
        public void SweepNeverFlickers()
        {
            var t = new LookTimer();
            int i = 0;
            for (double s = 0; s <= 3.0001; s += 0.2) Assert.IsNull(t.Update("s" + i++, s));
        }

        [Test]
        public void BriefGapKeepsLine()
        {
            var t = new LookTimer();
            t.Update("a", 0); t.Update("a", 0.5);
            Assert.AreEqual("a", t.Update(null, 1.0));
            Assert.AreEqual("a", t.Update("a", 1.3));
            Assert.AreEqual("a", t.Update("a", 2.5));
        }
    }
}
