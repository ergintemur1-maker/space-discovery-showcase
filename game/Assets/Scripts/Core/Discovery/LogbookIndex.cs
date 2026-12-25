using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace StarDiscovery.Core
{
    public enum LogGroup { MoonSun, Planets, Stars, Satellites, Events, NotIdentified }
    public enum LogSort { Newest, Oldest, Name, Nearest, Farthest, Brightest }

    /// <summary>One logbook line: an entry or a sighting, with only what the player has worked out.</summary>
    public sealed class LogRow
    {
        /// <summary>The entry number; 0 for sightings.</summary>
        public int Number;
        /// <summary>The sighting id; null for entries.</summary>
        public string EventId;
        public string Name;
        public LogGroup Group;
        public int Looks;
        public int Nights;
        public string[] LocationIds = new string[0];
        public double FirstJdUt;
        public double LastJdUt;
        public double? LightSeconds;
        public double? HeightKm;
        public double? BestMag;
        public bool Reported;
        public bool Named;
        public bool Proven;
        /// <summary>The kind word a report proved ("Star"); null when none was (or the save is old).</summary>
        public string ProvenKind;
    }

    public sealed class LogQuery
    {
        public string Search;
        /// <summary>null = all groups.</summary>
        public LogGroup? Group;
        /// <summary>null = all places.</summary>
        public string LocationId;
        public LogSort Sort = LogSort.Newest;
    }

    /// <summary>The logbook as filterable, sortable rows. Names, groups and distances show only what the player knows.</summary>
    public static class LogbookIndex
    {
        public static List<LogRow> Rows(PlayerProgress p, ContentDb c, StarFacts facts)
        {
            var rows = new List<LogRow>();
            if (p == null) return rows;
            foreach (var e in p.Logbook.Entries) rows.Add(EntryRow(e, p, c, facts));
            foreach (var ev in p.Logbook.Events) rows.Add(SightingRow(ev));
            return rows;
        }

        static LogRow EntryRow(LogEntry e, PlayerProgress p, ContentDb c, StarFacts facts)
        {
            var obs = e.Observations.Where(o => o != null).ToList();
            string name = NameOf(e, p, c);
            bool named = name != null;
            bool proven = e.ProvenKind != null || (e.BodyId != null && p.Discovered.Contains(e.BodyId));
            var row = new LogRow
            {
                Number = e.Number, Name = name, Named = named, Proven = proven, Reported = proven, ProvenKind = e.ProvenKind,
                Looks = obs.Count,
                Group = (named || proven) && obs.Count > 0 ? GroupOf(obs[0].BodyType) : LogGroup.NotIdentified,
                LocationIds = obs.Select(o => o.LocationId).Where(l => l != null).Distinct().ToArray(),
                Nights = obs.Select(o => StarChart.NightKey(o.JdUt, OffsetOf(o.LocationId, c))).Distinct().Count(),
                LightSeconds = named ? LightTime.Seconds(e, c, facts) : null,
            };
            if (obs.Count > 0)
            {
                row.FirstJdUt = obs.Min(o => o.JdUt);
                row.LastJdUt = obs.Max(o => o.JdUt);
            }
            foreach (var o in obs)
                if (o.Magnitude != null && (row.BestMag == null || o.Magnitude < row.BestMag)) row.BestMag = o.Magnitude;
            return row;
        }

        /// <summary>
        /// The entry's name, only when the player worked it out for this body: discovered, Easy-named, named on this
        /// entry's own chart, or the Sun or Moon once a report proved its kind (that report teaches the name). A name
        /// known some other way (the start's Sun and Moon, a book, a star named on another entry's chart) does not count.
        /// </summary>
        static string NameOf(LogEntry e, PlayerProgress p, ContentDb c)
        {
            string name = BodyNames.Known(e.BodyId, p, c);
            if (name == null) return null;
            if (p.Discovered.Contains(e.BodyId) || (p.EasyNamed != null && p.EasyNamed.Contains(e.BodyId))) return name;
            if (e.LearnedNames != null && e.LearnedNames.Contains(name)) return name;
            if ((e.BodyId == "sun" || e.BodyId == "moon") && e.ProvenKind != null) return name;
            return null;
        }

        static LogRow SightingRow(EventSighting ev)
        {
            bool sat = ev.Id != null && ev.Id.StartsWith("satellite:", StringComparison.Ordinal);
            return new LogRow
            {
                EventId = ev.Id, Name = ev.Title, Group = sat ? LogGroup.Satellites : LogGroup.Events,
                Looks = 1, Nights = 1,
                LocationIds = ev.LocationId != null ? new[] { ev.LocationId } : new string[0],
                FirstJdUt = ev.JdUt, LastJdUt = ev.JdUt,
                HeightKm = ev.HeightKm,
                LightSeconds = ev.HeightKm != null ? LightTime.Seconds(ev.HeightKm.Value) : (double?)null,
            };
        }

        static LogGroup GroupOf(BodyType t)
        {
            switch (t)
            {
                case BodyType.Sun: case BodyType.Moon: return LogGroup.MoonSun;
                case BodyType.Planet: return LogGroup.Planets;
                default: return LogGroup.Stars;
            }
        }

        static double OffsetOf(string locationId, ContentDb c) => c?.LocationOrHome(locationId)?.UtcOffsetHours ?? 0.0;

        public static List<LogRow> Query(IReadOnlyList<LogRow> rows, LogQuery q)
        {
            IEnumerable<LogRow> r = rows;
            if (q == null) q = new LogQuery();
            if (q.Group != null) r = r.Where(x => x.Group == q.Group.Value);
            if (q.LocationId != null) r = r.Where(x => x.LocationIds.Contains(q.LocationId));
            string s = q.Search?.Trim();
            if (!string.IsNullOrEmpty(s))
            {
                string digits = s.StartsWith("#", StringComparison.Ordinal) ? s.Substring(1).Trim() : s;
                if (digits.Length > 0 && digits.All(ch => ch >= '0' && ch <= '9'))
                {
                    int n = int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out int v) ? v : -1;
                    r = r.Where(x => x.EventId == null && x.Number == n);
                }
                else if (s.StartsWith("#", StringComparison.Ordinal)) r = r.Where(x => false);
                else r = r.Where(x => x.Name != null && x.Name.IndexOf(s, StringComparison.OrdinalIgnoreCase) >= 0);
            }
            return Sort(r, q.Sort);
        }

        static IEnumerable<LogRow> Newest(IEnumerable<LogRow> x) => x.OrderByDescending(y => y.LastJdUt).ThenBy(y => y.Number);

        static List<LogRow> Sort(IEnumerable<LogRow> r, LogSort sort)
        {
            switch (sort)
            {
                case LogSort.Oldest:
                    return r.OrderBy(x => x.FirstJdUt).ThenByDescending(x => x.LastJdUt).ThenBy(x => x.Number).ToList();
                case LogSort.Name:
                {
                    var list = r.ToList();
                    var named = list.Where(x => x.Name != null).OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
                        .ThenByDescending(x => x.LastJdUt).ThenBy(x => x.Number);
                    var unnamed = list.Where(x => x.Name == null).OrderBy(x => x.Number);
                    return named.Concat(unnamed).ToList();
                }
                case LogSort.Nearest:
                case LogSort.Farthest:
                {
                    var list = r.ToList();
                    var with = list.Where(x => x.LightSeconds != null);
                    var ordered = sort == LogSort.Nearest
                        ? with.OrderBy(x => x.LightSeconds.Value) : with.OrderByDescending(x => x.LightSeconds.Value);
                    return ordered.ThenByDescending(x => x.LastJdUt).ThenBy(x => x.Number)
                        .Concat(Newest(list.Where(x => x.LightSeconds == null))).ToList();
                }
                case LogSort.Brightest:
                {
                    var list = r.ToList();
                    return list.Where(x => x.BestMag != null).OrderBy(x => x.BestMag.Value)
                        .ThenByDescending(x => x.LastJdUt).ThenBy(x => x.Number)
                        .Concat(Newest(list.Where(x => x.BestMag == null))).ToList();
                }
                default:
                    return Newest(r).ToList();
            }
        }

        /// <summary>Distinct location ids of the rows, in first-seen order.</summary>
        public static List<string> Places(IReadOnlyList<LogRow> rows)
        {
            var seen = new HashSet<string>();
            var list = new List<string>();
            foreach (var r in rows) foreach (var l in r.LocationIds) if (seen.Add(l)) list.Add(l);
            return list;
        }
    }
}
