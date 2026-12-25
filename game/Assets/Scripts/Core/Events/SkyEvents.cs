using System;
using System.Collections.Generic;
using System.Globalization;

namespace StarDiscovery.Core
{
    /// <summary>A named star a close meeting can be about: a curated "hr:" object, with its catalogue place and brightness.</summary>
    public readonly struct NamedStar
    {
        public readonly string BodyId;
        /// <summary>J2000, degrees.</summary>
        public readonly double RaDeg, DecDeg;
        /// <summary>Catalogue V magnitude (Algol's dips come on top, VariableStars.Magnitude).</summary>
        public readonly double VMag;

        public NamedStar(string bodyId, double raDeg, double decDeg, double vMag)
        {
            BodyId = bodyId; RaDeg = raDeg; DecDeg = decDeg; VMag = vMag;
        }

        /// <summary>Every curated object with an "hr:" id found in the catalogue, in content order.</summary>
        public static List<NamedStar> FromContent(ContentDb c, StarCatalog cat)
        {
            var list = new List<NamedStar>();
            if (c == null || cat == null) return list;
            foreach (var o in c.Data.Objects)
            {
                if (o?.BodyId == null || !o.BodyId.StartsWith("hr:", StringComparison.Ordinal)) continue;
                if (!int.TryParse(o.BodyId.Substring(3), NumberStyles.Integer, CultureInfo.InvariantCulture, out int hr)) continue;
                if (cat.TryGet(hr, out var s)) list.Add(new NamedStar(o.BodyId, s.RaDeg, s.DecDeg, s.VMag));
            }
            return list;
        }
    }

    /// <summary>
    /// One night's dark part (MeteorShowers.DarkPart: Sun below -12 deg) at a place, sampled every StepDays from its
    /// start: the Sun, Moon and planets (SkyModel.SolarSystem), the named stars (SkyModel.ApparentOf) and the limit
    /// (NelmAt's rule; through the telescope when an aperture is given). A night with no dark part has no samples.
    /// </summary>
    public sealed class NightScan
    {
        /// <summary>10 minutes.</summary>
        public const double StepDays = 10.0 / 1440.0;

        public int NightKey { get; }
        public Location Location { get; }
        public double DarkStart { get; }
        public double DarkEnd { get; }
        public IReadOnlyList<NamedStar> Stars { get; }
        public int Count => _times.Length;

        private readonly double[] _times, _limit;
        private readonly List<SkyBody>[] _solar;
        private readonly Horizontal[][] _stars;
        private readonly SkySnapshot _view; // the location, for SkyQuery's rule

        private NightScan(int nightKey, Location loc, IReadOnlyList<NamedStar> stars, double darkStart, double darkEnd, int count)
        {
            NightKey = nightKey; Location = loc; Stars = stars; DarkStart = darkStart; DarkEnd = darkEnd;
            _times = new double[count];
            _limit = new double[count];
            _solar = new List<SkyBody>[count];
            _stars = new Horizontal[count][];
            _view = new SkySnapshot { Location = loc };
        }

        public static NightScan For(int nightKey, Location loc, IReadOnlyList<NamedStar> stars, double apertureMm = 0)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));
            stars = stars ?? new NamedStar[0];
            var (a, b) = MeteorShowers.DarkPart(nightKey, loc);
            int n = b > a ? (int)Math.Floor((b - a) / StepDays + 1e-9) + 1 : 0;
            var s = new NightScan(nightKey, loc, stars, a, b, n);
            for (int i = 0; i < n; i++)
            {
                double t = a + i * StepDays;
                s._times[i] = t;
                // NelmAt's rule, from the bodies worked out once
                double moonLight = Eclipses.LunarLight(t);
                var bodies = SkyModel.SolarSystem(t, loc, moonLight);
                double sunAlt = bodies[0].Horizontal.AltDeg;
                double obsc = sunAlt > -1.0 ? Eclipses.SolarObscuration(t, loc) : 0.0;
                double nelm = Optics.EffectiveNelm(loc.BaseNelm, sunAlt, bodies[1].Horizontal.AltDeg, bodies[1].IlluminatedFraction, obsc, moonLight);
                s._limit[i] = apertureMm > 0 ? Optics.LimitingMagnitude(nelm, apertureMm) : nelm;
                s._solar[i] = bodies;
                var h = new Horizontal[stars.Count];
                for (int k = 0; k < stars.Count; k++) h[k] = SkyModel.ApparentOf(new Equatorial(stars[k].RaDeg, stars[k].DecDeg), t, loc);
                s._stars[i] = h;
            }
            return s;
        }

        public double Time(int i) => _times[i];

        /// <summary>Sun, Moon and the five planets at sample i (SkyModel.SolarSystem order).</summary>
        public IReadOnlyList<SkyBody> Solar(int i) => _solar[i];

        /// <summary>Named star k (Stars order) at sample i, apparent (refracted).</summary>
        public Horizontal Star(int i, int k) => _stars[i][k];

        public double LimitAt(int i) => _limit[i];

        /// <summary>SkyQuery.IsVisible at sample i under LimitAt(i).</summary>
        public bool Visible(int i, SkyBody b) => b != null && SkyQuery.IsVisible(_view, b, _limit[i]);

        /// <summary>SkyQuery.IsVisible for named star k at sample i, at magnitude mag.</summary>
        public bool StarVisible(int i, int k, double mag) =>
            SkyQuery.IsVisible(_view, new SkyBody { Horizontal = _stars[i][k], Magnitude = mag }, _limit[i]);
    }

    /// <summary>A stretch of a night in which something can be seen: a body up, a close meeting, Algol's dip.</summary>
    public sealed class SkyWindow
    {
        /// <summary>One body (bodies up, Algol), or two (a meeting: the Moon first, else the brighter).</summary>
        public string[] BodyIds { get; set; } = new string[0];
        public double StartJdUt { get; set; }
        public double EndJdUt { get; set; }
        /// <summary>The best moment: highest (bodies up), closest (meetings), faintest (Algol).</summary>
        public double BestJdUt { get; set; }
        /// <summary>Azimuth of the first body at BestJdUt, degrees.</summary>
        public double AzDeg { get; set; }
        /// <summary>Distance between the two bodies at BestJdUt, degrees; NaN for one body.</summary>
        public double SeparationDeg { get; set; } = double.NaN;
        /// <summary>Magnitude of the first body at BestJdUt.</summary>
        public double Magnitude { get; set; }
        /// <summary>Already on at the start of the dark part / still on at its end ("all night").</summary>
        public bool UpAtStart { get; set; }
        public bool UpAtEnd { get; set; }
    }

    /// <summary>
    /// What a night offers at a place, from its NightScan: the Moon and planets up, close meetings, Algol's dip; and
    /// the planets' best moments (opposition, greatest elongation) from the ephemeris. A window is the longest unbroken
    /// run of samples that qualify (one per body or pair a night), from its first sample to its last.
    /// </summary>
    public static class SkyEvents
    {
        /// <summary>The Moon within this of a planet or a named star, degrees.</summary>
        public const double MoonMeetDeg = 5;
        /// <summary>Two planets within this, degrees.</summary>
        public const double PlanetMeetDeg = 3;
        /// <summary>A planet within this of a named star, degrees.</summary>
        public const double PlanetStarDeg = 2;
        public const double MinUpMinutes = 60;
        public const double MinMeetMinutes = 30;
        /// <summary>Algol's window: its faintest moment plus and minus this.</summary>
        public const double AlgolWindowHours = 2.5;
        /// <summary>How far ahead the Almanac lists meetings, Algol and planets at their best.</summary>
        public const int HorizonDays = 60;

        private const int MoonIndex = 1, FirstPlanet = 2; // SkyModel.SolarSystem order

        /// <summary>The Moon and the planets visible for at least MinUpMinutes in a row; brightest first.</summary>
        public static List<SkyWindow> BodiesUp(NightScan s)
        {
            if (s == null) throw new ArgumentNullException(nameof(s));
            var list = new List<SkyWindow>();
            for (int j = MoonIndex; j < SkyModel.SolarSystemCount; j++)
            {
                int body = j;
                var run = LongestRun(s.Count, i => s.Visible(i, s.Solar(i)[body]));
                if (run == null || !Lasts(run.Value, MinUpMinutes)) continue;
                var (first, last) = run.Value;
                int best = first;
                for (int i = first; i <= last; i++)
                    if (s.Solar(i)[j].Horizontal.AltDeg > s.Solar(best)[j].Horizontal.AltDeg) best = i;
                var b = s.Solar(best)[j];
                list.Add(Make(s, first, last, best, new[] { b.Id }, b.Horizontal.AzDeg, double.NaN, b.Magnitude));
            }
            return StableSort(list, (x, y) => x.Magnitude.CompareTo(y.Magnitude));
        }

        /// <summary>
        /// Close meetings: the Moon within MoonMeetDeg of a planet or a named star, two planets within PlanetMeetDeg, a
        /// planet within PlanetStarDeg of a named star; both visible and that close for at least MinMeetMinutes in a row.
        /// In time order.
        /// </summary>
        public static List<SkyWindow> Meetings(NightScan s)
        {
            if (s == null) throw new ArgumentNullException(nameof(s));
            var list = new List<SkyWindow>();
            int n = s.Count, stars = s.Stars.Count;
            if (n == 0) return list;

            // who is visible where, worked out once
            var bodyUp = new bool[n, SkyModel.SolarSystemCount];
            var starUp = new bool[n, stars];
            var starMag = new double[n, stars];
            var variable = new VariableStar[stars];
            for (int k = 0; k < stars; k++) variable[k] = VariableOf(s.Stars[k]);
            for (int i = 0; i < n; i++)
            {
                for (int j = MoonIndex; j < SkyModel.SolarSystemCount; j++) bodyUp[i, j] = s.Visible(i, s.Solar(i)[j]);
                for (int k = 0; k < stars; k++)
                {
                    var st = s.Stars[k];
                    starMag[i, k] = variable[k] != null ? VariableStars.Magnitude(variable[k], st.VMag, s.Time(i)) : st.VMag;
                    starUp[i, k] = s.StarVisible(i, k, starMag[i, k]);
                }
            }

            // a = solar index; b = solar index (b < SolarSystemCount) or SolarSystemCount + star index
            void Pair(int a, int b, double limit)
            {
                bool isStar = b >= SkyModel.SolarSystemCount;
                int k = b - SkyModel.SolarSystemCount;
                Horizontal H(int i, int x) => x < SkyModel.SolarSystemCount ? s.Solar(i)[x].Horizontal : s.Star(i, x - SkyModel.SolarSystemCount);
                double Sep(int i) => Coords.SeparationDeg(H(i, a), H(i, b));
                var run = LongestRun(n, i => bodyUp[i, a] && (isStar ? starUp[i, k] : bodyUp[i, b]) && Sep(i) <= limit);
                if (run == null || !Lasts(run.Value, MinMeetMinutes)) return;
                var (first, last) = run.Value;
                int best = first;
                for (int i = first + 1; i <= last; i++) if (Sep(i) < Sep(best)) best = i;

                string idA = s.Solar(best)[a].Id, idB = isStar ? s.Stars[k].BodyId : s.Solar(best)[b].Id;
                double magA = s.Solar(best)[a].Magnitude, magB = isStar ? starMag[best, k] : s.Solar(best)[b].Magnitude;
                bool aFirst = a == MoonIndex || magA <= magB;
                list.Add(Make(s, first, last, best,
                    aFirst ? new[] { idA, idB } : new[] { idB, idA },
                    (aFirst ? H(best, a) : H(best, b)).AzDeg, Sep(best), aFirst ? magA : magB));
            }

            for (int p = FirstPlanet; p < SkyModel.SolarSystemCount; p++) Pair(MoonIndex, p, MoonMeetDeg);
            for (int k = 0; k < stars; k++) Pair(MoonIndex, SkyModel.SolarSystemCount + k, MoonMeetDeg);
            for (int p = FirstPlanet; p < SkyModel.SolarSystemCount; p++)
                for (int q = p + 1; q < SkyModel.SolarSystemCount; q++) Pair(p, q, PlanetMeetDeg);
            for (int p = FirstPlanet; p < SkyModel.SolarSystemCount; p++)
                for (int k = 0; k < stars; k++) Pair(p, SkyModel.SolarSystemCount + k, PlanetStarDeg);

            return StableSort(list, (x, y) => x.StartJdUt.CompareTo(y.StartJdUt));
        }

        /// <summary>
        /// Algol's primary minimum inside the dark part, when Algol is above the roofs and visible at that magnitude
        /// (at the nearest sample): a window of AlgolWindowHours either side. Null when there is none, or when Algol is not
        /// among the scan's stars.
        /// </summary>
        public static SkyWindow AlgolDip(NightScan s)
        {
            if (s == null) throw new ArgumentNullException(nameof(s));
            if (s.Count == 0) return null;
            var algol = VariableStars.Algol;
            int k = IndexOf(s, algol.BodyId);
            if (k < 0) return null;
            double half = AlgolWindowHours / 24.0;
            foreach (double m in VariableStars.MinimaBetween(algol, s.DarkStart, s.DarkEnd))
            {
                int i = Clamp(s, SampleOf(s, m));
                double mag = VariableStars.Magnitude(algol, s.Stars[k].VMag, m);
                if (!s.StarVisible(i, k, mag)) continue;
                return new SkyWindow
                {
                    BodyIds = new[] { algol.BodyId },
                    StartJdUt = m - half, EndJdUt = m + half, BestJdUt = m,
                    AzDeg = s.Star(i, k).AzDeg, Magnitude = mag,
                    UpAtStart = m - half <= s.DarkStart, UpAtEnd = m + half >= s.DarkEnd,
                };
            }
            return null;
        }

        /// <summary>
        /// The planets' best moments in [jd0, jd1): local maxima of the angle between the Sun and the planet (J2000,
        /// geocentric) - oppositions of Mars, Jupiter and Saturn, greatest elongations of Mercury and Venus. Daily
        /// samples, refined to the hour. In time order.
        /// </summary>
        public static List<(string PlanetId, double JdUt)> PlanetsBest(double jd0, double jd1)
        {
            var list = new List<(string PlanetId, double JdUt)>();
            if (!(jd1 > jd0)) return list;
            int days = (int)Math.Ceiling(jd1 - jd0);
            foreach (Planet p in (Planet[])Enum.GetValues(typeof(Planet)))
            {
                string id = "planet:" + p.ToString().ToLowerInvariant();
                double prev = Elongation(p, jd0 - 1.0), cur = Elongation(p, jd0);
                for (int d = 0; d <= days; d++)
                {
                    double next = Elongation(p, jd0 + d + 1.0);
                    if (cur >= prev && cur > next)
                    {
                        double t = jd0 + d, best = t, bestE = cur;
                        for (int h = -23; h <= 23; h++)
                        {
                            double x = t + h / 24.0, e = Elongation(p, x);
                            if (e > bestE) { bestE = e; best = x; }
                        }
                        if (best >= jd0 && best < jd1) list.Add((id, best));
                    }
                    prev = cur; cur = next;
                }
            }
            list.Sort((a, b) => a.JdUt.CompareTo(b.JdUt));
            return list;
        }

        /// <summary>The angle between the Sun and the planet, J2000 geocentric, degrees.</summary>
        private static double Elongation(Planet p, double jdUt)
        {
            double tt = AstroTime.TT(jdUt);
            var sun = new Precession.Matrix(tt).ToJ2000(SunEphemeris.Position(tt));
            return Coords.SeparationDeg(sun, PlanetEphemeris.Compute(p, tt).Position);
        }

        // ---------------- the Almanac ----------------

        public const string MeetingTitle = "Close meeting";
        public const string AlgolTitle = "A light dims";
        public const string PlanetBestTitle = "At its best";

        private static IReadOnlyList<NamedStar> _stars = new NamedStar[0];

        /// <summary>
        /// Set by the game: the best telescope owned, aperture mm (Tonight.BestApertureMm), so the Almanac sees what
        /// Tonight's card sees (ruling R11). Null or 0: the naked eye.
        /// </summary>
        public static Func<double> BestApertureMm;

        /// <summary>
        /// The Almanac source: meetings, Algol's dips and planets at their best, each night seen through the best
        /// telescope owned (BestApertureMm), as Tonight's card.
        /// </summary>
        public static readonly Almanac.Source AlmanacSource = AlmanacEntries;

        /// <summary>Adds the sky events to the Almanac, HorizonDays ahead (once; from the game's boot), with these named stars.</summary>
        public static void RegisterAlmanac(IReadOnlyList<NamedStar> stars)
        {
            _stars = stars ?? new NamedStar[0];
            Almanac.Register(AlmanacSource, HorizonDays);
        }

        private static IEnumerable<AlmanacEntry> AlmanacEntries(double fromJdUt, Location loc, int days)
        {
            var rows = new List<AlmanacEntry>();
            var stars = _stars;
            double aperture = BestApertureMm?.Invoke() ?? 0.0;
            int n0 = MeteorShowers.NightKey(fromJdUt, loc), n1 = MeteorShowers.NightKey(fromJdUt + days, loc);
            var scans = new Dictionary<int, NightScan>();
            for (int night = n0; night <= n1; night++)
            {
                var s = NightScan.For(night, loc, stars, aperture);
                scans[night] = s;
                if (s.Count == 0) continue;
                string key = night.ToString(CultureInfo.InvariantCulture);

                foreach (var w in Meetings(s))
                {
                    int i = SampleOf(s, w.StartJdUt);
                    rows.Add(Row("meet:" + w.BodyIds[0] + ":" + w.BodyIds[1] + ":" + key, AlmanacKind.Meeting, MeetingTitle, w.BodyIds,
                        w.StartJdUt, w.EndJdUt, w.StartJdUt, Where(s, i, w.BodyIds[0]).AzDeg, loc));
                }

                var dip = AlgolDip(s);
                if (dip != null)
                {
                    // logged from the first sample inside the window at which Algol is seen (there is one: its faintest)
                    int k = IndexOf(s, VariableStars.Algol.BodyId);
                    int i = Math.Max(0, SampleOf(s, dip.StartJdUt));
                    while (i < s.Count && (s.Time(i) < dip.StartJdUt
                        || !s.StarVisible(i, k, VariableStars.Magnitude(VariableStars.Algol, s.Stars[k].VMag, s.Time(i))))) i++;
                    if (i >= s.Count || s.Time(i) > dip.EndJdUt) i = Clamp(s, SampleOf(s, dip.BestJdUt));
                    rows.Add(Row("algol:" + key, AlmanacKind.Algol, AlgolTitle, dip.BodyIds,
                        dip.StartJdUt, dip.EndJdUt, s.Time(i), s.Star(i, k).AzDeg, loc));
                }
            }

            foreach (var (planetId, jd) in PlanetsBest(fromJdUt - 1.0, fromJdUt + days))
            {
                int night = MeteorShowers.NightKey(jd, loc);
                if (!scans.TryGetValue(night, out var s) || s.Count == 0) continue;
                int j = SolarIndex(s, planetId);
                int i = 0;
                while (i < s.Count && !s.Visible(i, s.Solar(i)[j])) i++;
                if (i == s.Count) continue; // not seen that night
                rows.Add(Row("best:" + planetId + ":" + night.ToString(CultureInfo.InvariantCulture), AlmanacKind.PlanetBest, PlanetBestTitle,
                    new[] { planetId }, s.DarkStart, s.DarkEnd, s.Time(i), s.Solar(i)[j].Horizontal.AzDeg, loc));
            }
            return rows;
        }

        private static AlmanacEntry Row(string id, AlmanacKind kind, string title, string[] bodies, double start, double end, double log,
            double az, Location loc) => new AlmanacEntry
            {
                Id = id, Kind = kind, Title = title, BodyIds = bodies,
                JdUt = start, EndJdUt = end, LogJdUt = log, AzDeg = az, Line = Almanac.Line(start, end, loc),
            };

        // ---------------- helpers ----------------

        /// <summary>The longest unbroken run of i in [0, n) for which ok holds (the earliest on a tie); null when none.</summary>
        private static (int First, int Last)? LongestRun(int n, Func<int, bool> ok)
        {
            (int, int)? best = null;
            int start = -1;
            for (int i = 0; i <= n; i++)
            {
                bool on = i < n && ok(i);
                if (on && start < 0) start = i;
                if (!on && start >= 0)
                {
                    if (best == null || i - 1 - start > best.Value.Item2 - best.Value.Item1) best = (start, i - 1);
                    start = -1;
                }
            }
            return best;
        }

        private static bool Lasts((int First, int Last) run, double minutes) =>
            (run.Last - run.First) * NightScan.StepDays * 1440.0 >= minutes - 1e-6;

        private static SkyWindow Make(NightScan s, int first, int last, int best, string[] ids, double az, double sep, double mag) => new SkyWindow
        {
            BodyIds = ids,
            StartJdUt = s.Time(first), EndJdUt = s.Time(last), BestJdUt = s.Time(best),
            AzDeg = az, SeparationDeg = sep, Magnitude = mag,
            UpAtStart = first == 0, UpAtEnd = last == s.Count - 1,
        };

        private static List<SkyWindow> StableSort(List<SkyWindow> list, Comparison<SkyWindow> by)
        {
            var order = new List<(SkyWindow w, int i)>(list.Count);
            for (int i = 0; i < list.Count; i++) order.Add((list[i], i));
            order.Sort((x, y) => { int c = by(x.w, y.w); return c != 0 ? c : x.i.CompareTo(y.i); });
            var sorted = new List<SkyWindow>(order.Count);
            foreach (var o in order) sorted.Add(o.w);
            return sorted;
        }

        private static int SampleOf(NightScan s, double jd) => (int)Math.Round((jd - s.DarkStart) / NightScan.StepDays);

        private static int Clamp(NightScan s, int i) => Math.Max(0, Math.Min(s.Count - 1, i));

        private static int IndexOf(NightScan s, string bodyId)
        {
            for (int k = 0; k < s.Stars.Count; k++) if (s.Stars[k].BodyId == bodyId) return k;
            return -1;
        }

        private static int SolarIndex(NightScan s, string bodyId)
        {
            var bodies = s.Solar(0);
            for (int j = 0; j < bodies.Count; j++) if (bodies[j].Id == bodyId) return j;
            return -1;
        }

        /// <summary>Where body id (the Moon, a planet or a named star) is at sample i.</summary>
        private static Horizontal Where(NightScan s, int i, string id)
        {
            int j = SolarIndex(s, id);
            return j >= 0 ? s.Solar(i)[j].Horizontal : s.Star(i, IndexOf(s, id));
        }

        private static VariableStar VariableOf(NamedStar s) =>
            int.TryParse(s.BodyId.Substring(3), NumberStyles.Integer, CultureInfo.InvariantCulture, out int hr) ? VariableStars.Find(hr) : null;
    }
}
