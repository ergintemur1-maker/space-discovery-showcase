using System;

namespace StarDiscovery.Core
{
    public enum BuyResult { Ok, NotEnoughMoney, AlreadyOwned }

    public static class Shop
    {
        public static BuyResult Buy(string itemId, PlayerProgress p, ContentDb c)
        {
            var item = c.Item(itemId);
            if (item == null) throw new ArgumentException("Unknown shop item: " + itemId, nameof(itemId));
            if (p.Owned.Contains(item.Id)) return BuyResult.AlreadyOwned;
            if (p.Money < item.Price) return BuyResult.NotEnoughMoney;

            p.Money -= item.Price;
            p.Owned.Add(item.Id);
            foreach (var g in item.Grants) Apply(g, p);
            return BuyResult.Ok;
        }

        private static void Apply(string grant, PlayerProgress p)
        {
            if (grant == "solar_filter") { p.Owned.Add("solar_filter"); return; }
            int colon = grant.IndexOf(':');
            if (colon < 0) throw new InvalidOperationException("Unknown shop grant: " + grant);
            string kind = grant.Substring(0, colon), arg = grant.Substring(colon + 1);
            switch (kind)
            {
                case "telescope": p.Owned.Add(arg); p.TelescopeId = arg; break;
                case "eyepiece": p.Owned.Add(arg); break;
                case "location": p.Owned.Add(arg); p.LocationId = arg; break;
                case "names":
                    foreach (var n in arg.Split(','))
                    {
                        var t = n.Trim();
                        if (t.Length > 0) p.KnownNames.Add(t);
                    }
                    break;
                default: throw new InvalidOperationException("Unknown shop grant: " + grant);
            }
        }
    }
}
