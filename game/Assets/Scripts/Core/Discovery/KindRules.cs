namespace StarDiscovery.Core
{
    public static class KindRules
    {
        public static bool Satisfies(string word, EvidenceSummary ev)
        {
            switch (word)
            {
                case "Moon":
                    // Through any of our optics (naked eye, finder, eyepiece) the Moon is a big disc; a filtered
                    // big disc is the Sun, so a solar filter never counts.
                    return (ev.NakedEyeShape == VisibleShape.LargeDisc || ev.TelescopeShape == VisibleShape.LargeDisc) && !ev.SolarFiltered;
                case "Star":
                    return (ev.SolarFiltered && (ev.NakedEyeShape == VisibleShape.LargeDisc || ev.TelescopeShape == VisibleShape.LargeDisc))
                        || ((ev.NakedEyeShape == VisibleShape.Point || ev.TelescopeShape == VisibleShape.Point)
                            && ev.Twinkle == TwinkleClue.Yes && ev.Moved == MovedClue.No);
                case "Planet":
                    return ev.Moved == MovedClue.Yes && ev.Twinkle == TwinkleClue.No
                        && (ev.TelescopeShape == VisibleShape.SmallDisc || ev.TelescopeShape == VisibleShape.LargeDisc);
                default:
                    return false;
            }
        }
    }
}
