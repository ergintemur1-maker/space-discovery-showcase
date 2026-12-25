namespace StarDiscovery.Core
{
    public enum Verdict { Correct, NewWord, NotEnoughEvidence, Partial, Wrong, AlreadyKnown, Logged, NoTriesLeft }

    public sealed class Report
    {
        public const string Unknown = "Unknown";
        public int EntryNumber { get; set; }
        public string Word { get; set; }
        public string Name { get; set; }
    }

    public sealed class ReportResult
    {
        public Verdict Verdict { get; set; }
        public int MoneyDelta { get; set; }
        public int ReputationDelta { get; set; }
        public string NewWord { get; set; }
        public string DiscoveredId { get; set; }
        public string CardTitle { get; set; }
        public string CardLine { get; set; }
        /// <summary>The body of the judged entry (set by Judge).</summary>
        public string BodyId { get; set; }
        /// <summary>Report tries left tonight for the entry (set by Submit).</summary>
        public int TriesLeft { get; set; }
    }
}
