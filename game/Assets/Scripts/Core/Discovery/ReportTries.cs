namespace StarDiscovery.Core
{
    /// <summary>3 wrong or partial reports per entry per night; "Not enough evidence" uses none.</summary>
    public static class ReportTries
    {
        public const int MaxPerNight = 3;

        public static int Left(LogEntry e, int night) =>
            e.ReportMissNight == night ? System.Math.Max(0, MaxPerNight - e.ReportMisses) : MaxPerNight;

        public static void Use(LogEntry e, int night)
        {
            if (e.ReportMissNight != night) { e.ReportMissNight = night; e.ReportMisses = 0; }
            e.ReportMisses++;
        }
    }
}
