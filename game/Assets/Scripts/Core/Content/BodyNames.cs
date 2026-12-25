namespace StarDiscovery.Core
{
    /// <summary>The names the player knows.</summary>
    public static class BodyNames
    {
        /// <summary>
        /// The name the player knows for a body id, or null: a curated object's name (or the Sun, Moon or a planet's own
        /// name) once it is in KnownNames or the body is discovered. Saved spots and event lines are named with this, so
        /// they never give away a name not yet learned.
        /// </summary>
        public static string Known(string bodyId, PlayerProgress p, ContentDb c)
        {
            if (bodyId == null || p == null) return null;
            string n = c?.Curated(bodyId)?.Name ?? SavedSpots.DefaultName(bodyId);
            if (string.IsNullOrEmpty(n)) return null;
            return p.KnownNames.Contains(n) || p.Discovered.Contains(bodyId) ? n : null;
        }
    }
}
