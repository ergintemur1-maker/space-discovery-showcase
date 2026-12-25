using System.Collections.Generic;

namespace StarDiscovery.Core
{
    /// <summary>The non-blocking goals left in the menu once the guide ends (spec §1, step 13).</summary>
    public static class Goals
    {
        public const string NamePlanets = "Name all five planets";
        public const string SaveFor80 = "Save for the 80 mm";
        public const string SeeMeteor = "See a meteor";
        public const string SeeEclipse = "See an eclipse";
        public const string DarkSkyOffice = "Reach the dark-sky office";

        /// <summary>Shop/content ids the goals read (a test keeps them in content.json).</summary>
        public const string Scope80Id = "scope_80";
        public const string DarkSkyLocationId = "alqueva";

        /// <summary>The five goals in order, each with whether the save shows it done.</summary>
        public static List<(string Text, bool Done)> List(PlayerProgress p)
        {
            bool planets = p != null && p.Discovered != null;
            if (planets)
                foreach (var id in WaitTargets.PlanetIds)
                    if (!p.Discovered.Contains(id)) { planets = false; break; }
            return new List<(string, bool)>
            {
                (NamePlanets, planets),
                (SaveFor80, Has(p?.Owned, Scope80Id)),
                (SeeMeteor, Has(p?.KnownWords, EventWords.Meteor)),
                (SeeEclipse, Has(p?.KnownWords, EventWords.Eclipse)),
                (DarkSkyOffice, Has(p?.Owned, DarkSkyLocationId)),
            };
        }

        private static bool Has(HashSet<string> set, string s) => set != null && set.Contains(s);
    }
}
