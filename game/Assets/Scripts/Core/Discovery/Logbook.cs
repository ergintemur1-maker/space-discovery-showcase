using System.Collections.Generic;

namespace StarDiscovery.Core
{
    public sealed class LogEntry
    {
        public int Number { get; set; }
        public string BodyId { get; set; }
        public List<Observation> Observations { get; set; } = new List<Observation>();
        public Equatorial? ChartPosition { get; set; }
        public bool ChartNothingCatalogued { get; set; }
        /// <summary>Night (StarChart.NightKey) the miss counter belongs to; the counter starts over on another night.</summary>
        public int ChartMissNight { get; set; }
        /// <summary>Wrong chart clicks made on night ChartMissNight.</summary>
        public int ChartMisses { get; set; }
        /// <summary>Night the report miss counter belongs to; the counter starts over on another night.</summary>
        public int ReportMissNight { get; set; }
        /// <summary>Wrong or partial reports filed on night ReportMissNight.</summary>
        public int ReportMisses { get; set; }
        public List<string> LearnedNames { get; set; } = new List<string>();
        /// <summary>The kind word (Moon, Star, Planet, ...) a report proved for this entry; null until then and in old saves.</summary>
        public string ProvenKind { get; set; }
    }

    /// <summary>The chart and report misses of a deleted entry; the next entry for the same body gets them back.</summary>
    public sealed class KeptTries
    {
        public int ChartMissNight { get; set; }
        public int ChartMisses { get; set; }
        public int ReportMissNight { get; set; }
        public int ReportMisses { get; set; }
    }

    public sealed class Logbook
    {
        private const double MinGapDays = 20.0 / 24.0;
        private const double MovedThresholdDeg = 0.2;

        public List<LogEntry> Entries { get; set; } = new List<LogEntry>();
        /// <summary>Sky events seen (eclipses), one line each; not objects, never reported.</summary>
        public List<EventSighting> Events { get; set; } = new List<EventSighting>();

        /// <summary>The number the next new entry gets at least; numbers of deleted entries are never used again (0 in old saves).</summary>
        public int NextNumber { get; set; }
        /// <summary>Misses of deleted entries, by body id: tries follow the body, so a delete gives no fresh tries.</summary>
        public Dictionary<string, KeptTries> KeptTries { get; set; } = new Dictionary<string, KeptTries>();

        public LogEntry Log(string bodyId, Observation o)
        {
            var e = Entries.Find(x => x.BodyId == bodyId);
            if (e == null)
            {
                e = new LogEntry { Number = System.Math.Max(NextNumber, HighestNumber() + 1), BodyId = bodyId };
                NextNumber = e.Number + 1;
                if (bodyId != null && KeptTries != null && KeptTries.TryGetValue(bodyId, out var kept))
                {
                    e.ChartMissNight = kept.ChartMissNight;
                    e.ChartMisses = kept.ChartMisses;
                    e.ReportMissNight = kept.ReportMissNight;
                    e.ReportMisses = kept.ReportMisses;
                    KeptTries.Remove(bodyId);
                }
                Entries.Add(e);
            }
            e.Observations.Add(o);
            return e;
        }

        public LogEntry Find(int number) => Entries.Find(x => x.Number == number);

        /// <summary>
        /// Removes entry number; false when there is none. Other entries keep their numbers and the number is never
        /// used again. The entry's chart and report misses are kept for its body. Nothing outside the entries changes:
        /// money, words, names, discoveries and Events stay.
        /// </summary>
        public bool Delete(int number)
        {
            var e = Find(number);
            if (e == null) return false;
            NextNumber = System.Math.Max(NextNumber, HighestNumber() + 1);
            if (e.BodyId != null && (e.ChartMisses > 0 || e.ReportMisses > 0))
            {
                if (KeptTries == null) KeptTries = new Dictionary<string, KeptTries>();
                KeptTries[e.BodyId] = new KeptTries
                {
                    ChartMissNight = e.ChartMissNight, ChartMisses = e.ChartMisses,
                    ReportMissNight = e.ReportMissNight, ReportMisses = e.ReportMisses,
                };
            }
            Entries.Remove(e);
            return true;
        }

        private int HighestNumber()
        {
            int max = 0;
            foreach (var x in Entries) if (x.Number > max) max = x.Number;
            return max;
        }

        public static MovedClue Moved(LogEntry e)
        {
            var obs = e.Observations;
            bool anyPair = false;
            for (int i = 0; i < obs.Count; i++)
                for (int j = i + 1; j < obs.Count; j++)
                {
                    if (System.Math.Abs(obs[i].JdUt - obs[j].JdUt) < MinGapDays) continue;
                    anyPair = true;
                    if (Coords.SeparationDeg(obs[i].TruePosition, obs[j].TruePosition) >= MovedThresholdDeg) return MovedClue.Yes;
                }
            return anyPair ? MovedClue.No : MovedClue.Unknown;
        }
    }
}
