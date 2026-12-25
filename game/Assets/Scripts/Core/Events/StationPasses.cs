using System;
using System.Collections.Generic;
using System.Globalization;

namespace StarDiscovery.Core
{
    /// <summary>One predicted pass of a space station: when it rises into view, peaks and fades, and where.</summary>
    public readonly struct StationPass
    {
        public readonly string LogId, Name;
        public readonly double StartJdUt, PeakJdUt, EndJdUt;
        public readonly double StartAzDeg, PeakAltDeg, PeakAzDeg, EndAzDeg;
        public readonly double PeakMag;

        public StationPass(string logId, string name, double startJdUt, double peakJdUt, double endJdUt,
            double startAzDeg, double peakAltDeg, double peakAzDeg, double endAzDeg, double peakMag)
        {
            LogId = logId; Name = name;
            StartJdUt = startJdUt; PeakJdUt = peakJdUt; EndJdUt = endJdUt;
            StartAzDeg = startAzDeg; PeakAltDeg = peakAltDeg; PeakAzDeg = peakAzDeg; EndAzDeg = endAzDeg;
            PeakMag = peakMag;
        }
    }

    /// <summary>
    /// Station passes from one place: the stretches in which a station is seen by the same rule as SatelliteSim.IsSeen
    /// (Sun below SunDownDeg, sunlit, above MinAltDeg and the mask, bright enough for the naked-eye limit NelmAt).
    /// Game time uses the simulated Halden Station; Live sky the real ISS and the Chinese station from the feed.
    /// </summary>
    public static class StationPasses
    {
        /// <summary>Scan step: 30 s (a pass lasts minutes).</summary>
        public const double ScanDays = 30.0 / 86400.0;
        /// <summary>Lowest altitude a pass counts at, degrees.</summary>
        public const double MinAltDeg = 10.0;
        /// <summary>How far ahead the Almanac lists passes.</summary>
        public const int HorizonDays = 3;

        private const double OneSecond = 1.0 / 86400.0;

        /// <summary>Geocentric position (km, the frame SatelliteSim.Observe takes) and standard magnitude at jdUt; false when none.</summary>
        public delegate bool PositionAt(double jdUt, out Vec3d rKm, out double stdMag);

        /// <summary>Set by the game: the real satellites of the Live sky feed (null or empty while there is none).</summary>
        public static Func<IReadOnlyList<RealSatellite>> LiveStations;

        // Seen at one moment, and where. The limit is the dearest test, so it comes last.
        private static bool Seen(PositionAt pos, double jd, Location loc, out SatellitePoint p)
        {
            p = default;
            if (!pos(jd, out var r, out double std)) return false;
            var f = SatelliteSim.Frame(jd, loc);
            if (f.SunAltDeg >= SatelliteSim.SunDownDeg) return false;
            if (!SatelliteSim.Observe(r, std, f, loc, out p)) return false;
            if (!(p.Lit > 0.0 && p.Pos.AltDeg > MinAltDeg && p.Pos.AltDeg > loc.MaskAltAt(p.Pos.AzDeg))) return false;
            return p.Mag <= MeteorShowers.NelmAt(jd, loc);
        }

        private static bool Seen(PositionAt pos, double jd, Location loc) => Seen(pos, jd, loc, out _);

        /// <summary>The first seen moment (to 1 s) of a run that is unseen at unseenJd and seen at seenJd.</summary>
        private static double StartEdge(PositionAt pos, Location loc, double unseenJd, double seenJd)
        {
            while (seenJd - unseenJd > OneSecond)
            {
                double mid = 0.5 * (unseenJd + seenJd);
                if (Seen(pos, mid, loc)) seenJd = mid; else unseenJd = mid;
            }
            return seenJd;
        }

        /// <summary>The last seen moment (to 1 s) of a run that is seen at seenJd and unseen at unseenJd.</summary>
        private static double EndEdge(PositionAt pos, Location loc, double seenJd, double unseenJd)
        {
            while (unseenJd - seenJd > OneSecond)
            {
                double mid = 0.5 * (seenJd + unseenJd);
                if (Seen(pos, mid, loc)) seenJd = mid; else unseenJd = mid;
            }
            return seenJd;
        }

        private static double AltAt(PositionAt pos, double jd, Location loc)
        {
            if (!pos(jd, out var r, out double std)) return -90.0;
            return SatelliteSim.Observe(r, std, SatelliteSim.Frame(jd, loc), loc, out var p) ? p.Pos.AltDeg : -90.0;
        }

        /// <summary>
        /// The passes in [jd0, jd1] (one under way at jd0 starts there, one under way at jd1 ends there). The scan samples
        /// jd0, the absolute multiples of ScanDays after it, and jd1; an edge between jd0 (or jd1) and the grid is searched
        /// from the grid point beyond it, so the same pass gets the same start, peak and end (and Almanac id) from any jd0.
        /// </summary>
        public static List<StationPass> Between(PositionAt pos, string logId, string name, double jd0, double jd1, Location loc)
        {
            var passes = new List<StationPass>();
            if (pos == null || loc == null || jd1 <= jd0) return passes;
            long k = (long)Math.Floor(jd0 / ScanDays);
            double gridBefore = k * ScanDays, gridAfter = Math.Ceiling(jd1 / ScanDays) * ScanDays;
            bool inPass = false;
            double prev = jd0, start = jd0, bestJd = jd0, bestAlt = double.NegativeInfinity, lastSeen = jd0;
            for (double jd = jd0; ; )
            {
                if (Seen(pos, jd, loc, out var p))
                {
                    if (!inPass)
                    {
                        inPass = true;
                        double unseen = prev == jd0 && gridBefore < jd0 && !Seen(pos, gridBefore, loc) ? gridBefore : prev;
                        start = jd == jd0 ? jd0 : Math.Max(jd0, StartEdge(pos, loc, unseen, jd));
                        bestAlt = double.NegativeInfinity;
                    }
                    if (p.Pos.AltDeg > bestAlt) { bestAlt = p.Pos.AltDeg; bestJd = jd; }
                    lastSeen = jd;
                }
                else if (inPass)
                {
                    double unseen = jd == jd1 && gridAfter > jd1 && !Seen(pos, gridAfter, loc) ? gridAfter : jd;
                    passes.Add(Make(pos, logId, name, loc, start, Math.Min(jd1, EndEdge(pos, loc, lastSeen, unseen)), bestJd));
                    inPass = false;
                }
                if (jd >= jd1) break;
                prev = jd;
                double next = ++k * ScanDays;
                jd = next < jd1 ? next : jd1;
            }
            if (inPass) passes.Add(Make(pos, logId, name, loc, start, lastSeen, bestJd));
            return passes;
        }

        private static StationPass Make(PositionAt pos, string logId, string name, Location loc, double start, double end, double sampleJd)
        {
            // Highest moment: golden section on the altitude between the edges (to 1 s); the best scan sample when
            // that moment is not itself seen (a pass cut short by the shadow).
            const double g = 0.6180339887498949;
            double a = start, b = end;
            double c = b - g * (b - a), d = a + g * (b - a);
            double fc = AltAt(pos, c, loc), fd = AltAt(pos, d, loc);
            while (b - a > OneSecond)
            {
                if (fc > fd) { b = d; d = c; fd = fc; c = b - g * (b - a); fc = AltAt(pos, c, loc); }
                else { a = c; c = d; fc = fd; d = a + g * (b - a); fd = AltAt(pos, d, loc); }
            }
            double peak = 0.5 * (a + b);
            if (!Seen(pos, peak, loc, out var pp)) { peak = sampleJd; Seen(pos, peak, loc, out pp); }
            Seen(pos, start, loc, out var ps);
            Seen(pos, end, loc, out var pe);
            return new StationPass(logId, name, start, peak, end, ps.Pos.AzDeg, pp.Pos.AltDeg, pp.Pos.AzDeg, pe.Pos.AzDeg, pp.Mag);
        }

        /// <summary>Passes of the simulated Halden Station.</summary>
        public static List<StationPass> Halden(double jd0, double jd1, Location loc)
        {
            var s = SatelliteSim.Station;
            PositionAt pos = (double jd, out Vec3d r, out double std) => SatelliteSim.Position(s, jd, out r, out std);
            return Between(pos, s.LogId, s.Name, jd0, jd1, loc);
        }

        /// <summary>Passes of one real satellite (TEME as it is); never seen further than MaxElementAgeDays from its epoch.</summary>
        public static List<StationPass> Real(RealSatellite s, double jd0, double jd1, Location loc)
        {
            PositionAt pos = (double jd, out Vec3d r, out double std) =>
            {
                std = s.StdMag;
                if (Math.Abs(jd - s.Orbit.EpochJd) > RealSatellites.MaxElementAgeDays) { r = default; return false; }
                return s.Orbit.PropagateJd(jd, out r, out _);
            };
            return Between(pos, s.LogId, s.Name, jd0, jd1, loc);
        }

        /// <summary>Passes at loc: Live sky gives the ISS and the Chinese station found in live (none without them); otherwise Halden.</summary>
        public static List<StationPass> At(Location loc, double jd0, double jd1, IReadOnlyList<RealSatellite> live)
        {
            if (loc == null) return new List<StationPass>();
            if (loc.Id != LiveSky.LocationId) return Halden(jd0, jd1, loc);
            var all = new List<StationPass>();
            if (live == null) return all;
            for (int i = 0; i < live.Count; i++)
            {
                int cat = live[i].Tle.CatalogNumber;
                if (cat == RealSatellites.IssCatalog || cat == RealSatellites.CssCatalog) all.AddRange(Real(live[i], jd0, jd1, loc));
            }
            all.Sort((x, y) => x.StartJdUt.CompareTo(y.StartJdUt));
            return all;
        }

        public const string AlmanacTitle = "Station passes";

        /// <summary>The Almanac source: one row per pass at loc (Live sky: from the feed LiveStations gives).</summary>
        public static readonly Almanac.Source AlmanacSource = AlmanacEntries;

        /// <summary>Adds the station passes to the Almanac, HorizonDays ahead (once; from the game's boot).</summary>
        public static void RegisterAlmanac() => Almanac.Register(AlmanacSource, HorizonDays);

        private static IEnumerable<AlmanacEntry> AlmanacEntries(double fromJdUt, Location loc, int days)
        {
            var rows = new List<AlmanacEntry>();
            foreach (var p in At(loc, fromJdUt, fromJdUt + days, LiveStations?.Invoke()))
                rows.Add(new AlmanacEntry
                {
                    Id = "pass:" + p.LogId + ":" + Math.Round(p.StartJdUt * 1440.0).ToString("0", CultureInfo.InvariantCulture),
                    Kind = AlmanacKind.StationPass,
                    BodyIds = new[] { p.LogId },
                    AzDeg = p.StartAzDeg,
                    EndAzDeg = p.EndAzDeg,
                    Title = AlmanacTitle,
                    JdUt = p.StartJdUt,
                    EndJdUt = p.EndJdUt,
                    Line = Almanac.Line(p.StartJdUt, p.EndJdUt, loc),
                });
            return rows;
        }
    }
}
