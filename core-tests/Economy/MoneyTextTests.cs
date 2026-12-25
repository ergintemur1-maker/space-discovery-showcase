using NUnit.Framework;

namespace StarDiscovery.Core.Tests
{
    public class MoneyTextTests
    {
        [TestCase(0, "$0")]
        [TestCase(5, "$5")]
        [TestCase(120, "$120")]
        [TestCase(1400, "$1,400")]
        [TestCase(1234567, "$1,234,567")]
        public void MoneyText_Formats(int amount, string expected) => Assert.AreEqual(expected, MoneyText.Format(amount));

        [Test] public void PaidTextDollars() => Assert.AreEqual("Live sky reward paid: $50.", LiveSky.PaidText(50));

        [Test] public void BuyFilterLineDollars() => Assert.AreEqual("You have $120. Buy the solar filter.", GuideFlow.BuyFilterLine(120));
    }
}
