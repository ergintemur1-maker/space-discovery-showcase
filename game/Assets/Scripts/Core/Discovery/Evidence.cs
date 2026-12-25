using System.Linq;

namespace StarDiscovery.Core
{
    public sealed class EvidenceSummary
    {
        public VisibleShape? NakedEyeShape { get; set; }
        public VisibleShape? TelescopeShape { get; set; }
        public TwinkleClue? Twinkle { get; set; }
        public ColorClue? Color { get; set; }
        public MovedClue Moved { get; set; }
        /// <summary>The observation behind a shape clue (naked-eye or telescope) was made through the solar filter.</summary>
        public bool SolarFiltered { get; set; }
    }

    public static class Evidence
    {
        public static EvidenceSummary Summarize(LogEntry e)
        {
            var obs = e.Observations;
            var s = new EvidenceSummary { Moved = Logbook.Moved(e) };

            // Only the observations that give the shape clues say whether the shape was seen through the filter:
            // one filtered log elsewhere in the entry does not change what the shape evidence means.
            var naked = obs.Where(o => o.TelescopeId == null && o.JudgedShape.HasValue)
                .OrderByDescending(o => o.JdUt).FirstOrDefault();
            var scope = obs.Where(o => o.TelescopeId != null && o.JudgedShape.HasValue)
                .OrderByDescending(o => o.Magnification).FirstOrDefault();
            s.NakedEyeShape = naked != null ? ClueTruth.Seen(naked, naked.JudgedShape.Value) : (VisibleShape?)null;
            s.TelescopeShape = scope != null ? ClueTruth.Seen(scope, scope.JudgedShape.Value) : (VisibleShape?)null;
            s.SolarFiltered = (naked != null && naked.SolarFilter) || (scope != null && scope.SolarFilter);
            s.Twinkle = obs.Where(o => o.JudgedTwinkle.HasValue)
                .OrderByDescending(o => o.JdUt).Select(o => o.JudgedTwinkle).FirstOrDefault();
            s.Color = obs.Where(o => o.JudgedColor.HasValue)
                .OrderByDescending(o => o.JdUt).Select(o => o.JudgedColor).FirstOrDefault();
            return s;
        }

        public static bool HasContradiction(LogEntry e, ContentDb c, BodyType t)
        {
            foreach (var o in e.Observations)
            {
                if (o.JudgedColor.HasValue && !ClueTruth.ColorOk(c, e.BodyId, o.ColorBV, o.JudgedColor.Value)) return true;
                if (o.JudgedTwinkle.HasValue && !ClueTruth.TwinkleOk(o, t, o.JudgedTwinkle.Value)) return true;
                if (o.JudgedShape.HasValue && !ClueTruth.ShapeOk(o, o.JudgedShape.Value)) return true;
            }
            return false;
        }
    }
}
