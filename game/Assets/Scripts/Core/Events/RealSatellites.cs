using System;
using System.Collections.Generic;

namespace StarDiscovery.Core
{
    /// <summary>One real satellite for Live sky: its TLE, its SGP4 state and a standard magnitude.</summary>
    public sealed class RealSatellite
    {
        public Tle Tle;
        public Sgp4 Orbit;
        /// <summary>Magnitude at 1000 km range, half lit (SatelliteSim's convention).</summary>
        public double StdMag;
        public string LogId;
        public string Name;
        /// <summary>CelesTrak groups it came in (stations, visual, starlink).</summary>
        public bool InStations, InVisual, InStarlink;
    }

    /// <summary>
    /// Real satellites (Live sky only, Plan 3 Task 7): CelesTrak GP data in TLE format, propagated with SGP4. The TEME
    /// positions go to SatelliteSim.Observe as they are (as the game-time satellites), and only the points
    /// SatelliteSim.IsSeen accepts are kept, so Earth's shadow, the mask, the limit and the twilight rule are the same.
    /// Brightness (standard magnitude, 1000 km, half lit) by class:
    /// the ISS -1.8 (its published standard magnitude, as Task 5's station); China's station core -1.0; any other
    /// object of CelesTrak's "visual" group (its list of the ~150 brightest) 3.0; Starlink 5.0 on station, 3.5 while
    /// still low (perigee below 450 km: a fresh "train"); everything else 4.5 (small).
    /// </summary>
    public static class RealSatellites
    {
        public const int IssCatalog = 25544;
        public const int CssCatalog = 48274;
        public const double IssStdMag = SatelliteSim.StationStdMag;
        public const double CssStdMag = -1.0;
        public const double VisualStdMag = 3.0;
        public const double StarlinkStdMag = 5.0;
        public const double StarlinkLowStdMag = 3.5;
        public const double StarlinkLowKm = 450.0;
        public const double SmallStdMag = 4.5;
        /// <summary>Elements further than this from their epoch are not used (old data drifts by many km).</summary>
        public const double MaxElementAgeDays = 14.0;

        /// <summary>Standard magnitude for one object by its catalog number, groups and perigee height.</summary>
        public static double StdMag(Tle t, bool inVisual, bool inStarlink)
        {
            if (t.CatalogNumber == IssCatalog) return IssStdMag;
            if (t.CatalogNumber == CssCatalog) return CssStdMag;
            if (inVisual) return VisualStdMag;
            if (inStarlink || (t.Name != null && t.Name.StartsWith("STARLINK", StringComparison.OrdinalIgnoreCase)))
                return PerigeeKm(t) < StarlinkLowKm ? StarlinkLowStdMag : StarlinkStdMag;
            return SmallStdMag;
        }

        /// <summary>Perigee height above the WGS-72 equator, km, from the TLE's mean motion and eccentricity.</summary>
        public static double PerigeeKm(Tle t)
        {
            double n = t.MeanMotionRevPerDay * 2.0 * Math.PI / 86400.0; // rad/s
            double a = Math.Pow(Sgp4.Mu / (n * n), 1.0 / 3.0);
            return a * (1.0 - t.Eccentricity) - Sgp4.RadiusEarthKm;
        }

        /// <summary>
        /// The satellites of several groups, merged by catalog number (one object in several groups is one satellite).
        /// Elements whose SGP4 set-up fails are dropped. orbitFor (optional) gives an orbit already set up for the same
        /// element set (SatelliteFeed reuses unchanged ones on a refresh); null = set up a new one.
        /// </summary>
        public static List<RealSatellite> Build(IEnumerable<KeyValuePair<string, List<Tle>>> groups, Func<Tle, Sgp4> orbitFor = null)
        {
            var byCat = new Dictionary<int, RealSatellite>();
            var order = new List<RealSatellite>();
            foreach (var g in groups)
            {
                if (g.Value == null) continue;
                foreach (var t in g.Value)
                {
                    if (!byCat.TryGetValue(t.CatalogNumber, out var s))
                    {
                        Sgp4 orbit = orbitFor?.Invoke(t);
                        if (orbit == null)
                        {
                            try { orbit = new Sgp4(t); }
                            catch (Exception) { continue; }
                        }
                        if (orbit.Error != 0) continue;
                        s = new RealSatellite { Tle = t, Orbit = orbit, Name = t.Name, LogId = "satellite:norad-" + t.CatalogNumber };
                        byCat[t.CatalogNumber] = s;
                        order.Add(s);
                    }
                    if (g.Key == "stations") s.InStations = true;
                    else if (g.Key == "visual") s.InVisual = true;
                    else if (g.Key == "starlink") s.InStarlink = true;
                }
            }
            foreach (var s in order) s.StdMag = StdMag(s.Tle, s.InVisual, s.InStarlink);
            return order;
        }
    }

    /// <summary>
    /// Live sky's ISatelliteSource: real satellites seen at a moment. To keep each frame cheap with ~10 000 objects,
    /// only "candidates" are propagated every frame: those above CandidateMinUpDeg (well below the horizon) at the last
    /// sweep. Sweeps run over all objects at most every SweepEverySeconds, SweepPerFill objects per call (spread over
    /// frames); the first call at a place, or after a time jump, sweeps everything at once. Objects of the stations
    /// group close together (a docked ship and its station) show once: the brighter. Allocates nothing once warm.
    /// </summary>
    public sealed class RealSatelliteSource : ISatelliteSource
    {
        public const double CandidateMinUpDeg = -8.0;
        public const double SweepEverySeconds = 5.0;
        public const int SweepPerFill = 2500;
        /// <summary>Two seen stations-group points closer than this (km, in space) are one object (a docked ship): the brighter is kept.</summary>
        public const double SameObjectKm = 15.0;

        public static readonly RealSatelliteSource Empty = new RealSatelliteSource(new List<RealSatellite>());

        private readonly List<RealSatellite> _sats;
        private int[] _cand, _next;
        private int _candCount = -1, _nextCount, _cursor;
        private double _candJd = double.NaN, _sweepJd = double.NaN;
        private Location _candLoc;
        private readonly List<Vec3d> _seenR = new List<Vec3d>();
        private readonly List<int> _seenIdx = new List<int>();

        public RealSatelliteSource(List<RealSatellite> sats)
        {
            _sats = sats ?? new List<RealSatellite>();
            _cand = new int[_sats.Count];
            _next = new int[_sats.Count];
        }

        public int Count => _sats.Count;
        public IReadOnlyList<RealSatellite> Satellites => _sats;
        /// <summary>Objects propagated each frame (tests, profiling).</summary>
        public int CandidateCount => Math.Max(0, _candCount);

        /// <summary>Sweeps over every object at once so far (the first call at a place, a time jump, Prime).</summary>
        public int FullSweeps { get; private set; }

        /// <summary>
        /// Does the first call's sweep over every object now, for jdUt at loc (SatelliteFeed runs it on a worker before
        /// the source is shown), so the first frame only carries on the spread sweeps. Not while the source is in use
        /// on another thread.
        /// </summary>
        public void Prime(double jdUt, Location loc)
        {
            if (loc == null || _sats.Count == 0) return;
            UpdateCandidates(jdUt, SatelliteSim.Frame(jdUt, loc), loc);
        }

        public void Fill(double jdUt, Location loc, double nelm, List<SatellitePoint> into)
        {
            into.Clear();
            if (loc == null || _sats.Count == 0) return;
            var f = SatelliteSim.Frame(jdUt, loc);
            if (f.SunAltDeg >= SatelliteSim.SunDownDeg) return;
            UpdateCandidates(jdUt, f, loc);

            _seenR.Clear();
            _seenIdx.Clear();
            for (int k = 0; k < _candCount; k++)
            {
                var s = _sats[_cand[k]];
                if (Math.Abs(jdUt - s.Orbit.EpochJd) > RealSatellites.MaxElementAgeDays) continue;
                if (!s.Orbit.PropagateJd(jdUt, out var r, out _)) continue;
                if (!SatelliteSim.Observe(r, s.StdMag, f, loc, out var p)) continue;
                if (!SatelliteSim.IsSeen(p, f.SunAltDeg, loc, nelm)) continue;
                p.LogId = s.LogId;
                p.Name = s.Name;
                p.Kind = SatelliteKind.Real;
                p.Source = s;
                if (!s.InStations) { into.Add(p); continue; }
                // stations group only (docked ships share their station's place): the brighter of two close points.
                // Other groups are never merged: a fresh Starlink train's beads fly a few km apart.
                int dup = -1;
                for (int j = 0; j < _seenR.Count; j++)
                    if ((_seenR[j] - r).Length < SameObjectKm) { dup = j; break; }
                if (dup < 0) { _seenIdx.Add(into.Count); into.Add(p); _seenR.Add(r); }
                else if (p.Mag < into[_seenIdx[dup]].Mag) { into[_seenIdx[dup]] = p; _seenR[dup] = r; }
            }
        }

        private void UpdateCandidates(double jdUt, in ObserverFrame f, Location loc)
        {
            bool samePlace = _candLoc != null && loc.LatDeg == _candLoc.LatDeg && loc.LonDegEast == _candLoc.LonDegEast;
            bool fresh = _candCount >= 0 && samePlace && Math.Abs(jdUt - _candJd) * 86400.0 < 60.0;
            if (!fresh)
            {
                // everything at once: a new place, the first call, or a jump in time
                FullSweeps++;
                _nextCount = 0;
                for (int i = 0; i < _sats.Count; i++) if (IsCandidate(i, jdUt, f)) _next[_nextCount++] = i;
                Swap(jdUt, loc);
                _cursor = 0;
                _sweepJd = double.NaN;
                return;
            }
            if (double.IsNaN(_sweepJd))
            {
                if ((jdUt - _candJd) * 86400.0 < SweepEverySeconds) return;
                _sweepJd = jdUt; // start a sweep
                _cursor = 0;
                _nextCount = 0;
            }
            // carry on the sweep with the frame of its own moment's place (the observer moves little in a few frames)
            int end = Math.Min(_sats.Count, _cursor + SweepPerFill);
            for (int i = _cursor; i < end; i++) if (IsCandidate(i, jdUt, f)) _next[_nextCount++] = i;
            _cursor = end;
            if (_cursor >= _sats.Count)
            {
                Swap(_sweepJd, loc);
                _sweepJd = double.NaN;
                _cursor = 0;
            }
        }

        private bool IsCandidate(int i, double jdUt, in ObserverFrame f)
        {
            var s = _sats[i];
            if (Math.Abs(jdUt - s.Orbit.EpochJd) > RealSatellites.MaxElementAgeDays) return false;
            if (!s.Orbit.PropagateJd(jdUt, out var r, out _)) return false;
            var rho = r - f.PosKm;
            double range = rho.Length;
            return range > 1e-6 && rho.Dot(f.Up) / range > Math.Sin(CandidateMinUpDeg * Math.PI / 180.0);
        }

        private void Swap(double jd, Location loc)
        {
            var t = _cand;
            _cand = _next;
            _next = t;
            _candCount = _nextCount;
            _nextCount = 0;
            _candJd = jd;
            _candLoc = loc;
        }
    }
}
