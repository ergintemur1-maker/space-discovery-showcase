using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading.Tasks;

namespace StarDiscovery.Core
{
    /// <summary>Downloads one URL as text. done(null) when it failed (offline, an error status, a timeout).</summary>
    public interface ITleFetcher
    {
        void Fetch(string url, Action<string> done);
    }

    /// <summary>
    /// Real-satellite data for Live sky (Plan 3 Task 7): CelesTrak's GP data (TLE format) for the groups stations,
    /// visual and starlink, over HTTPS from celestrak.org only, cached in a folder of the player's PC.
    /// - Downloads only while Live sky is on (Tick(liveSky: true, ...)); never in game time.
    /// - A group is fetched when its cache is missing or older than MaxAgeDays (3 days); after a failed fetch it waits
    ///   RetryAfterFailureHours before trying again (CelesTrak asks clients not to hammer it).
    /// - A download is kept only if it holds good TLEs (checksums, ranges); only those lines are written.
    /// - Source(now) gives the satellites of every group whose cache is at most 3 days old; none (offline, bad data, an
    ///   old cache) means no satellites: Live sky still works.
    /// - Background (the game in Play): the heavy work never runs in a frame. A download is checked, parsed and written
    ///   on a worker thread; Current(now, jd, loc) never waits: it starts a build on a worker (parse the cache, set up
    ///   ~10 000 orbits, the first candidate sweep for jd at loc: RealSatelliteSource.Prime) and keeps giving the last
    ///   source until the new one is ready. Results are taken over on the calling (main) thread (Pump), so the feed's
    ///   own state is only ever touched there. Without Background everything runs at once (tests, tools).
    /// Nothing about the player is sent: the URLs are fixed.
    /// </summary>
    public sealed class SatelliteFeed
    {
        public const string Host = "celestrak.org";
        public static readonly string[] Groups = { "stations", "visual", "starlink" };
        public const double MaxAgeDays = 3.0;
        public const double RetryAfterFailureHours = 2.0;
        /// <summary>A download larger than this is refused (Starlink's ~10 000 objects are about 1.7 MB).</summary>
        public const int MaxChars = 8 * 1024 * 1024;

        /// <summary>CelesTrak's GP query for a group, TLE format.</summary>
        public static string Url(string group) => "https://" + Host + "/NORAD/elements/gp.php?GROUP=" + group + "&FORMAT=tle";

        public string Folder { get; }
        private readonly ITleFetcher _fetcher;
        private readonly HashSet<string> _inFlight = new HashSet<string>();
        private readonly Dictionary<string, DateTime> _failedAt = new Dictionary<string, DateTime>();

        private RealSatelliteSource _source;
        /// <summary>The fetch time (ticks) of each group the current source was built from; 0 = not in it.</summary>
        private readonly long[] _sourceTicks = new long[Groups.Length];
        /// <summary>Fetch times read from disk once, then kept up to date by Accept (no file reads per frame).</summary>
        private readonly Dictionary<string, DateTime?> _fetched = new Dictionary<string, DateTime?>();
        /// <summary>Each group's parsed TLEs and the fetch time (ticks) they were parsed for: a file is parsed once.</summary>
        private readonly Dictionary<string, (long ticks, List<Tle> tles)> _parsed = new Dictionary<string, (long, List<Tle>)>();
        /// <summary>Orbits set up by the last build, by catalog number: reused when the element set is unchanged.</summary>
        private Dictionary<int, Sgp4> _orbits = new Dictionary<int, Sgp4>();

        /// <summary>Orbits the last build took over unchanged from the one before (tests).</summary>
        public int ReusedOrbits { get; private set; }

        /// <summary>The orbit set up before for exactly this element set, or null.</summary>
        private static Sgp4 SameOrbit(Dictionary<int, Sgp4> old, Tle t)
        {
            if (!old.TryGetValue(t.CatalogNumber, out var o)) return null;
            return o.Tle.Line1 == t.Line1 && Head(o.Tle.Line2) == Head(t.Line2) ? o : null;
        }

        private static string Head(string line2) => line2.Length > 69 ? line2.Substring(0, 69) : line2;

        /// <summary>Fetches started (tests).</summary>
        public int FetchCount { get; private set; }

        /// <summary>Heavy work on worker threads (see the class notes). Set before the first use.</summary>
        public bool Background { get; set; }

        /// <summary>A background build is running (Current started it; Pump takes it over).</summary>
        public bool Building => _build != null;

        /// <summary>Downloads being checked and written on a worker.</summary>
        public int Accepting => _accepting.Count;

        /// <summary>What Prepare did with a download: the fetch time and the good TLEs written, or refused.</summary>
        private sealed class Accepted
        {
            public string Group;
            public DateTime AskedUtc;
            public bool Ok;
            /// <summary>Writing failed part way: the group's cache is read again from disk.</summary>
            public bool WriteFailed;
            public DateTime Utc;
            public List<Tle> Tles;
        }

        /// <summary>What a background build made: the source (primed), the groups it holds and the TLEs it parsed.</summary>
        private sealed class Built
        {
            public long[] Ticks;
            public RealSatelliteSource Source;
            public Dictionary<int, Sgp4> Orbits;
            public List<(string group, long ticks, List<Tle> tles)> Parsed;
        }

        private readonly List<Task<Accepted>> _accepting = new List<Task<Accepted>>();
        private readonly long[] _want = new long[Groups.Length];
        private Task<Built> _build;

        public SatelliteFeed(string folder, ITleFetcher fetcher)
        {
            Folder = folder ?? throw new ArgumentNullException(nameof(folder));
            _fetcher = fetcher;
        }

        private string DataPath(string group) => Path.Combine(Folder, group + ".tle");
        private string TimePath(string group) => Path.Combine(Folder, group + ".fetched");

        /// <summary>When the group's cache was written (UTC), or null when there is none (or it is unreadable).</summary>
        public DateTime? FetchedUtc(string group)
        {
            if (_fetched.TryGetValue(group, out var known)) return known;
            var t = ReadFetched(group);
            _fetched[group] = t;
            return t;
        }

        private DateTime? ReadFetched(string group)
        {
            try
            {
                if (!File.Exists(TimePath(group)) || !File.Exists(DataPath(group))) return null;
                string s = File.ReadAllText(TimePath(group)).Trim();
                if (DateTime.TryParseExact(s, "o", CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var t))
                    return t.Kind == DateTimeKind.Local ? t.ToUniversalTime() : DateTime.SpecifyKind(t, DateTimeKind.Utc);
            }
            catch (Exception) { }
            return null;
        }

        /// <summary>
        /// True when the group's cache exists, is at most MaxAgeDays old at nowUtc and holds at least one good TLE (a
        /// damaged file counts as stale: it is fetched again, within the retry wait after a failure).
        /// </summary>
        public bool IsFresh(string group, DateTime nowUtc)
        {
            var t = FetchedUtc(group);
            if (!t.HasValue) return false;
            double ageDays = (nowUtc - t.Value).TotalDays;
            if (ageDays < -1.0 / 24.0 || ageDays > MaxAgeDays) return false; // a clock set back a little still counts
            return GroupTles(group).Count > 0;
        }

        /// <summary>The group's cached TLEs (parsed once per fetch; empty when there is no cache or it is damaged).</summary>
        public List<Tle> GroupTles(string group)
        {
            var t = FetchedUtc(group);
            if (!t.HasValue) return Empty;
            long ticks = t.Value.Ticks;
            if (_parsed.TryGetValue(group, out var p) && p.ticks == ticks) return p.tles;
            List<Tle> tles;
            try { tles = TleParser.ParseMany(File.ReadAllText(DataPath(group))); }
            catch (Exception) { tles = Empty; }
            _parsed[group] = (ticks, tles);
            return tles;
        }

        private static readonly List<Tle> Empty = new List<Tle>();

        /// <summary>
        /// Starts the downloads that are due. Nothing at all unless liveSky (game time never downloads). A group is due
        /// when not fresh, not being fetched, and not failed within RetryAfterFailureHours.
        /// </summary>
        public void Tick(bool liveSky, DateTime nowUtc)
        {
            Pump();
            if (!liveSky || _fetcher == null) return;
            foreach (var g in Groups)
            {
                if (IsFresh(g, nowUtc) || _inFlight.Contains(g)) continue;
                if (_failedAt.TryGetValue(g, out var failed) && (nowUtc - failed).TotalHours < RetryAfterFailureHours && nowUtc >= failed) continue;
                string group = g;
                _inFlight.Add(group);
                FetchCount++;
                try
                {
                    _fetcher.Fetch(Url(group), text =>
                    {
                        if (Background)
                        {
                            // checked, parsed and written on a worker; Pump takes it over (still in flight till then)
                            _accepting.Add(Task.Run(() => Prepare(group, text, nowUtc)));
                            return;
                        }
                        _inFlight.Remove(group);
                        if (!Accept(group, text, nowUtc)) _failedAt[group] = nowUtc;
                        else _failedAt.Remove(group);
                    });
                }
                catch (Exception)
                {
                    _inFlight.Remove(group);
                    _failedAt[group] = nowUtc;
                }
            }
        }

        /// <summary>
        /// Keeps a download for group if it holds at least one good TLE: writes the good ones (name + two lines) and the
        /// fetch time. Anything else (null, too big, an error page, no good lines) is refused and the old cache stays.
        /// </summary>
        public bool Accept(string group, string text, DateTime fetchedUtc)
        {
            var a = Prepare(group, text, fetchedUtc);
            TakeOver(a);
            return a.Ok;
        }

        /// <summary>Accept's work that touches none of the feed's state: checks, parses and writes the files (any thread).</summary>
        private Accepted Prepare(string group, string text, DateTime fetchedUtc)
        {
            var a = new Accepted { Group = group, AskedUtc = fetchedUtc };
            if (Array.IndexOf(Groups, group) < 0) return a;
            if (string.IsNullOrEmpty(text) || text.Length > MaxChars) return a;
            var tles = TleParser.ParseMany(text);
            if (tles.Count == 0) return a;
            var sb = new StringBuilder(tles.Count * 170);
            foreach (var t in tles) sb.Append(t.Name).Append('\n').Append(t.Line1).Append('\n').Append(t.Line2.Substring(0, 69)).Append('\n');
            var utc = fetchedUtc.Kind == DateTimeKind.Local ? fetchedUtc.ToUniversalTime() : DateTime.SpecifyKind(fetchedUtc, DateTimeKind.Utc);
            try
            {
                Directory.CreateDirectory(Folder);
                WriteAtomic(DataPath(group), sb.ToString());
                WriteAtomic(TimePath(group), utc.ToString("o", CultureInfo.InvariantCulture));
            }
            catch (Exception)
            {
                a.WriteFailed = true;
                return a;
            }
            a.Ok = true;
            a.Utc = utc;
            a.Tles = tles;
            return a;
        }

        /// <summary>Accept's result into the feed's state (on the calling thread: the main one).</summary>
        private void TakeOver(Accepted a)
        {
            if (a.Ok)
            {
                _fetched[a.Group] = a.Utc;
                _parsed[a.Group] = (a.Utc.Ticks, a.Tles);
            }
            else if (a.WriteFailed)
            {
                _fetched.Remove(a.Group); // read again from disk next time
                _parsed.Remove(a.Group);
            }
        }

        /// <summary>
        /// Takes over finished background work (downloads checked, a build made). Tick and Current call it; call it from
        /// the main thread only.
        /// </summary>
        public void Pump()
        {
            for (int i = _accepting.Count - 1; i >= 0; i--)
            {
                var job = _accepting[i];
                if (!job.IsCompleted) continue;
                _accepting.RemoveAt(i);
                if (job.Status != TaskStatus.RanToCompletion) continue; // Prepare catches its own failures
                var a = job.Result;
                TakeOver(a);
                _inFlight.Remove(a.Group);
                if (a.Ok) _failedAt.Remove(a.Group);
                else _failedAt[a.Group] = a.AskedUtc;
            }
            if (_build != null && _build.IsCompleted)
            {
                var job = _build;
                _build = null;
                if (job.Status != TaskStatus.RanToCompletion) return; // the next Current asks again
                var b = job.Result;
                foreach (var (g, ticks, tles) in b.Parsed)
                    if (!_parsed.TryGetValue(g, out var have) || have.ticks != ticks) _parsed[g] = (ticks, tles);
                Array.Copy(b.Ticks, _sourceTicks, _sourceTicks.Length);
                _orbits = b.Orbits;
                ReusedOrbits = 0;
                _source = b.Source.Count > 0 ? b.Source : RealSatelliteSource.Empty;
            }
        }

        /// <summary>Waits (blocking) for the background work running now, then takes it over; tests and tools only. False on a timeout.</summary>
        public bool WaitForBackground(int timeoutMs)
        {
            var all = new List<Task>(_accepting);
            if (_build != null) all.Add(_build);
            bool done = all.Count == 0 || Task.WaitAll(all.ToArray(), timeoutMs);
            Pump();
            return done;
        }

        /// <summary>
        /// The satellites to show at nowUtc without waiting (Background): when the fresh caches differ from the shown
        /// source's, a build starts on a worker (primed for jdUt at loc) and the last source (or none) is given until it
        /// is ready. Without Background, Source(nowUtc).
        /// </summary>
        public RealSatelliteSource Current(DateTime nowUtc, double jdUt, Location loc)
        {
            if (!Background) return Source(nowUtc);
            Pump();
            var want = _want; // no allocation per frame
            bool same = _source != null, any = false;
            for (int i = 0; i < Groups.Length; i++)
            {
                want[i] = FreshTicks(Groups[i], nowUtc);
                if (want[i] != _sourceTicks[i]) same = false;
                if (want[i] != 0L) any = true;
            }
            if (same) return _source;
            if (!any)
            {
                _source = RealSatelliteSource.Empty;
                Array.Clear(_sourceTicks, 0, _sourceTicks.Length);
                return _source;
            }
            if (_build == null) StartBuild(want, jdUt, loc);
            return _source ?? RealSatelliteSource.Empty;
        }

        /// <summary>
        /// The group's fetch time (ticks) when its cache is at most MaxAgeDays old at nowUtc and not known to be damaged
        /// (parsed to nothing), else 0. Reads no TLE file (Current runs every frame).
        /// </summary>
        private long FreshTicks(string group, DateTime nowUtc)
        {
            var t = FetchedUtc(group);
            if (!t.HasValue) return 0L;
            double ageDays = (nowUtc - t.Value).TotalDays;
            if (ageDays < -1.0 / 24.0 || ageDays > MaxAgeDays) return 0L;
            if (_parsed.TryGetValue(group, out var p) && p.ticks == t.Value.Ticks && p.tles.Count == 0) return 0L;
            return t.Value.Ticks;
        }

        private void StartBuild(long[] want, double jdUt, Location loc)
        {
            // The worker's inputs: TLEs already parsed, else the file to parse. New orbits throughout: the shown source's
            // orbits are propagated on the main thread meanwhile, and SGP4 keeps state while it runs.
            var inputs = new List<(string group, long ticks, List<Tle> tles, string path)>();
            for (int i = 0; i < Groups.Length; i++)
            {
                if (want[i] == 0L) continue;
                string g = Groups[i];
                var have = _parsed.TryGetValue(g, out var p) && p.ticks == want[i] ? p.tles : null;
                inputs.Add((g, want[i], have, DataPath(g)));
            }
            var ticks = (long[])want.Clone();
            _build = Task.Run(() =>
            {
                var parsed = new List<(string, long, List<Tle>)>();
                var groups = new List<KeyValuePair<string, List<Tle>>>();
                foreach (var (g, t, have, path) in inputs)
                {
                    var tles = have;
                    if (tles == null)
                    {
                        try { tles = TleParser.ParseMany(File.ReadAllText(path)); }
                        catch (Exception) { tles = new List<Tle>(); }
                        parsed.Add((g, t, tles));
                    }
                    if (tles.Count == 0) { ticks[Array.IndexOf(Groups, g)] = 0L; continue; } // damaged: stale, fetched again
                    groups.Add(new KeyValuePair<string, List<Tle>>(g, tles));
                }
                var sats = RealSatellites.Build(groups);
                var orbits = new Dictionary<int, Sgp4>();
                foreach (var sat in sats) orbits[sat.Tle.CatalogNumber] = sat.Orbit;
                var src = new RealSatelliteSource(sats);
                if (loc != null) src.Prime(jdUt, loc);
                return new Built { Ticks = ticks, Source = src, Orbits = orbits, Parsed = parsed };
            });
        }

        /// <summary>
        /// Writes path as a whole or not at all: to path.tmp first (a stale one from a crash is removed), then swapped in
        /// (File.Replace over an old file, File.Move for a new one).
        /// </summary>
        private static void WriteAtomic(string path, string text)
        {
            string tmp = path + ".tmp";
            if (File.Exists(tmp)) File.Delete(tmp);
            File.WriteAllText(tmp, text);
            if (File.Exists(path)) File.Replace(tmp, path, null);
            else File.Move(tmp, path);
        }

        /// <summary>
        /// The satellites to show at nowUtc: every group whose cache is fresh, merged; an empty source when none is
        /// (no data, all older than MaxAgeDays, unreadable or bad files). Rebuilt only when the caches change.
        /// </summary>
        public RealSatelliteSource Source(DateTime nowUtc)
        {
            bool same = _source != null, any = false;
            for (int i = 0; i < Groups.Length; i++)
            {
                long ticks = IsFresh(Groups[i], nowUtc) ? FetchedUtc(Groups[i]).Value.Ticks : 0L;
                if (ticks != _sourceTicks[i]) same = false;
                if (ticks != 0L) any = true;
            }
            if (same) return _source;
            var groups = new List<KeyValuePair<string, List<Tle>>>();
            for (int i = 0; i < Groups.Length; i++)
            {
                string g = Groups[i];
                _sourceTicks[i] = IsFresh(g, nowUtc) ? FetchedUtc(g).Value.Ticks : 0L;
                if (_sourceTicks[i] != 0L) groups.Add(new KeyValuePair<string, List<Tle>>(g, GroupTles(g)));
            }
            if (!any)
            {
                _source = RealSatelliteSource.Empty;
                return _source;
            }
            // only changed element sets get a new SGP4 set-up; the others keep theirs
            var old = _orbits;
            var sats = RealSatellites.Build(groups, t => SameOrbit(old, t));
            var used = new Dictionary<int, Sgp4>();
            ReusedOrbits = 0;
            foreach (var s in sats)
            {
                used[s.Tle.CatalogNumber] = s.Orbit;
                if (old.TryGetValue(s.Tle.CatalogNumber, out var o) && ReferenceEquals(o, s.Orbit)) ReusedOrbits++;
            }
            _orbits = used;
            _source = new RealSatelliteSource(sats);
            return _source;
        }
    }
}
