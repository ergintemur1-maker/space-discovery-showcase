using System.Globalization;

namespace StarDiscovery.Core
{
    public static class MoneyText
    {
        /// <summary>"$" and the whole amount with a thousands comma: $1,400.</summary>
        public static string Format(int amount) => "$" + amount.ToString("#,0", CultureInfo.InvariantCulture);
    }
}
