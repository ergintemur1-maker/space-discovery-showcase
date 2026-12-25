using System;
using System.Collections.Generic;
using System.Globalization;

namespace StarDiscovery.Core
{
    /// <summary>One annual meteor shower: our own table, values from the IMO meteor shower calendar.</summary>
    public sealed class MeteorShower
    {
        public string Id { get; set; }
        public string Name { get; set; }
        /// <summary>Solar longitude of the peak, degrees, equinox J2000 (the IMO convention).</summary>
        public double PeakSolarLonDeg { get; set; }
        /// <summary>Radiant at the peak, J2000.</summary>
        public double RaDeg { get; set; }
        public double DecDeg { get; set; }
        /// <summary>Zenithal hourly rate at the peak.</summary>
        public double Zhr { get; set; }
        /// <summary>Activity half-width: days from the peak at which the rate is down to half.</summary>
        public double HalfWidthDays { get; set; }
        /// <summary>Entry speed, km/s.</summary>
        public double SpeedKms { get; set; }
        /// <summary>Population index r (how many times more meteors per magnitude fainter).</summary>
        public double PopulationIndex { get; set; }

        public Equatorial Radiant => new Equatorial(RaDeg, DecDeg);
    }

    /// <summary>One simulated meteor: where (J2000, so it stays put among the stars), when, how bright, how fast.</summary>
    public sealed class Meteor
    {
        /// <summary>Position in its night's list (time order).</summary>
        public int Index { get; set; }
        /// <summary>The shower it belongs to; null = sporadic.</summary>
        public string ShowerId { get; set; }
        /// <summary>The moment it lights up, Julian Day UT.</summary>
        public double JdUt { get; set; }
        public Equatorial Start { get; set; }
        public Equatorial End { get; set; }
        public double LengthDeg { get; set; }
        public double DurationSec { get; set; }
        /// <summary>Peak magnitude above the atmosphere (extinction comes on top, by altitude).</summary>
        public double PeakMag { get; set; }
        public double SpeedKms { get; set; }
        /// <summary>Colour by speed: 0 slow (yellow-orange) to 1 fast (blue-green).</summary>
        public double ColorT { get; set; }
        /// <summary>Seconds a faint train lingers after a bright one (0 for most).</summary>
        public double TrainSec { get; set; }

        public double EndJdUt => JdUt + DurationSec / 86400.0;
    }

    /// <summary>
    /// The major annual meteor showers and the meteors of a night.
    /// Activity: a Gaussian in solar longitude, half the peak rate HalfWidthDays from the peak (one day = 0.9856 deg).
    /// The Sun's longitude is the Meeus apparent longitude (SunEphemeris) reduced to the J2000 equinox (general
    /// precession, 1.39697 deg per century), as the IMO quotes peaks.
    /// Seen hourly rate: HR = ZHR x sin(radiant altitude) / r^(6.5 - LM), LM = the effective naked-eye limit.
    /// Simulation: each (night, location) has its own seeded generator. In 5-minute steps it draws the meteors down to
    /// FaintestMag at the rate ZHR x sin(h) x r^(FaintestMag - 6.5) (magnitudes from the power law P(M &lt;= m) = r^(m - FaintestMag);
    /// start altitudes with sin^2 even, so most appear well up),
    /// and a meteor is seen when its magnitude plus extinction at its altitude is within LM and it is above the location's
    /// horizon and mask: on average exactly the HR formula's rate (a little less for the extinction). Same night, same
    /// place: the same meteors.
    /// </summary>
    public static class MeteorShowers
    {
        /// <summary>The table (brief values): peak lambda, radiant RA/Dec, ZHR, half-width days, speed km/s; r 2.2 (Perseids 2.5).</summary>
        public static readonly IReadOnlyList<MeteorShower> All = new[]
        {
            Make("quadrantids", "Quadrantids", 283.15, 230, 49, 110, 0.6, 41),
            Make("lyrids", "Lyrids", 32.32, 271, 34, 18, 1.5, 49),
            Make("eta_aquariids", "Eta Aquariids", 45.5, 338, -1, 50, 4, 66),
            Make("perseids", "Perseids", 140.0, 48, 58, 100, 5, 59, 2.5),
            Make("orionids", "Orionids", 208, 95, 16, 20, 4, 66),
            Make("leonids", "Leonids", 235.27, 152, 22, 15, 2, 71),
            Make("geminids", "Geminids", 262.2, 112, 33, 150, 2, 35),
            Make("ursids", "Ursids", 270.7, 217, 76, 10, 1, 33),
        };

        /// <summary>Sporadic meteors: 6 an hour under a perfect sky, from anywhere, all year.</summary>
        public const double SporadicPerHour = 6.0;
        /// <summary>Population index of the sporadic background (IMO's usual value; the brief gives none).</summary>
        public const double SporadicPopulationIndex = 3.0;
        public const double DefaultPopulationIndex = 2.2;
        /// <summary>The faintest meteors simulated (a little past the best naked-eye limit).</summary>
        public const double FaintestMag = 7.0;
        /// <summary>Meteors brighter than this leave a train.</summary>
        public const double TrainMag = -3.0;
        /// <summary>Meteors start no lower than this (their light is mostly lost lower down).</summary>
        public const double MinStartAltDeg = 5.0;
        public const double StepDays = 5.0 / 1440.0;
        public const double DegPerDay = 360.0 / 365.2422;
        /// <summary>General precession in longitude, degrees per Julian century (5029.0966").</summary>
        public const double PrecessionDegPerCentury = 1.3969713;

        private const double D2R = Math.PI / 180.0;

        private static MeteorShower Make(string id, string name, double lon, double ra, double dec, double zhr, double w, double v, double r = DefaultPopulationIndex) =>
            new MeteorShower { Id = id, Name = name, PeakSolarLonDeg = lon, RaDeg = ra, DecDeg = dec, Zhr = zhr, HalfWidthDays = w, SpeedKms = v, PopulationIndex = r };

        public static MeteorShower Find(string id)
        {
            foreach (var s in All) if (s.Id == id) return s;
            return null;
        }

        // ---------------- when ----------------

        /// <summary>The Sun's apparent ecliptic longitude reduced to the J2000 equinox, degrees.</summary>
        public static double SolarLongitudeDeg(double jdUt)
        {
            double tt = AstroTime.TT(jdUt);
            return Coords.Norm360(SunEphemeris.Geocentric(tt).LonDeg - PrecessionDegPerCentury * AstroTime.CenturiesSinceJ2000(tt));
        }

        /// <summary>Signed difference a - b in degrees, in -180..180.</summary>
        private static double Diff(double a, double b)
        {
            double d = Coords.Norm360(a - b);
            return d > 180.0 ? d - 360.0 : d;
        }

        /// <summary>The moment (JD UT) the Sun reaches the shower's peak longitude nearest jdUtNear.</summary>
        public static double PeakNear(MeteorShower s, double jdUtNear)
        {
            double jd = jdUtNear;
            for (int i = 0; i < 8; i++)
            {
                double d = Diff(s.PeakSolarLonDeg, SolarLongitudeDeg(jd));
                jd += d / DegPerDay;
                if (Math.Abs(d) < 1e-7) break;
            }
            return jd;
        }

        /// <summary>Shower peaks in [jd0, jd1), in time order.</summary>
        public static List<(MeteorShower Shower, double PeakJdUt)> PeaksBetween(double jd0, double jd1)
        {
            var list = new List<(MeteorShower, double)>();
            foreach (var s in All)
            {
                double first = PeakNear(s, jd0);
                if (first < jd0) first = PeakNear(s, first + 365.2422);
                for (double p = first; p < jd1; p = PeakNear(s, p + 365.2422)) list.Add((s, p));
            }
            list.Sort((a, b) => a.Item2.CompareTo(b.Item2));
            return list;
        }

        /// <summary>Share of the peak rate at jdUt: 1 at the peak, 0.5 HalfWidthDays away (a Gaussian).</summary>
        public static double Activity(MeteorShower s, double jdUt)
        {
            double x = Diff(SolarLongitudeDeg(jdUt), s.PeakSolarLonDeg) / (s.HalfWidthDays * DegPerDay);
            return x * x > 60.0 ? 0.0 : Math.Exp(-Math.Log(2.0) * x * x);
        }

        // ---------------- how many ----------------

        /// <summary>HR = ZHR x sin(radiant altitude) / r^(6.5 - LM); 0 with the radiant below the horizon.</summary>
        public static double HourlyRate(double zhr, double radiantAltDeg, double limitMag, double r)
        {
            if (radiantAltDeg <= 0.0 || zhr <= 0.0) return 0.0;
            return zhr * Math.Sin(radiantAltDeg * D2R) / Math.Pow(r, 6.5 - limitMag);
        }

        /// <summary>The radiant's (unrefracted) altitude at jdUt from loc.</summary>
        public static double RadiantAltDeg(MeteorShower s, double jdUt, Location loc) => ToHorizontal(s.Radiant, jdUt, loc).AltDeg;

        /// <summary>The shower's seen hourly rate at jdUt from loc under limit lm (activity included).</summary>
        public static double SeenRate(MeteorShower s, double jdUt, Location loc, double limitMag) =>
            HourlyRate(s.Zhr * Activity(s, jdUt), RadiantAltDeg(s, jdUt, loc), limitMag, s.PopulationIndex);

        /// <summary>All showers plus the sporadic background, seen per hour at jdUt from loc under limit lm.</summary>
        public static double TotalSeenRate(double jdUt, Location loc, double limitMag)
        {
            double sum = HourlyRate(SporadicPerHour, 90.0, limitMag, SporadicPopulationIndex);
            foreach (var s in All) sum += SeenRate(s, jdUt, loc, limitMag);
            return sum;
        }

        /// <summary>J2000 RA/Dec to the (unrefracted) horizontal direction at jdUt.</summary>
        public static Horizontal ToHorizontal(Equatorial j2000, double jdUt, Location loc) =>
            Coords.ToHorizontal(Precession.J2000ToDate(j2000, AstroTime.TT(jdUt)), jdUt, loc.LatDeg, loc.LonDegEast);

        // ---------------- the night ----------------

        /// <summary>The local noon-to-noon day a moment belongs to (StarChart.NightKey).</summary>
        public static int NightKey(double jdUt, Location loc) => StarChart.NightKey(jdUt, loc.UtcOffsetHours);

        /// <summary>Local noon that opens the night (JD UT).</summary>
        public static double NightStartJdUt(int nightKey, Location loc) => nightKey - loc.UtcOffsetHours / 24.0;

        private static readonly object CacheLock = new object();
        private static readonly List<(int night, string loc, double lat, double lon, List<Meteor> list)> Cache = new List<(int, string, double, double, List<Meteor>)>();
        private const int CacheSize = 4;

        /// <summary>The night's meteors (all of them, seen or not), in time order. Cached for the last few nights.</summary>
        public static IReadOnlyList<Meteor> Night(int nightKey, Location loc)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));
            lock (CacheLock)
            {
                foreach (var c in Cache)
                    if (c.night == nightKey && c.loc == loc.Id && c.lat == loc.LatDeg && c.lon == loc.LonDegEast) return c.list;
            }
            var list = Generate(nightKey, loc);
            lock (CacheLock)
            {
                Cache.Add((nightKey, loc.Id, loc.LatDeg, loc.LonDegEast, list));
                if (Cache.Count > CacheSize) Cache.RemoveAt(0);
            }
            return list;
        }

        /// <summary>Builds the night's meteors from scratch (Night caches this).</summary>
        public static List<Meteor> Generate(int nightKey, Location loc)
        {
            var rng = new Rng(Seed(nightKey, loc.Id));
            double start = NightStartJdUt(nightKey, loc);
            int steps = (int)Math.Round(1.0 / StepDays);
            var list = new List<Meteor>();
            double sporadic = SporadicPerHour * Math.Pow(SporadicPopulationIndex, FaintestMag - 6.5);
            for (int b = 0; b < steps; b++)
            {
                double t0 = start + b * StepDays, tm = t0 + 0.5 * StepDays;
                if (SunAltDeg(tm, loc) > 0.0) continue; // no meteor is seen in daylight
                int n = rng.Poisson(sporadic * StepDays * 24.0);
                for (int i = 0; i < n; i++) list.Add(MakeMeteor(rng, null, rng.Direction(), 20.0 + 50.0 * rng.Next(), SporadicPopulationIndex, t0, loc));
                foreach (var s in All)
                {
                    double act = Activity(s, tm);
                    if (act < 1e-3) continue;
                    double alt = RadiantAltDeg(s, tm, loc);
                    if (alt <= 0.0) continue;
                    double rate = s.Zhr * act * Math.Sin(alt * D2R) * Math.Pow(s.PopulationIndex, FaintestMag - 6.5);
                    n = rng.Poisson(rate * StepDays * 24.0);
                    for (int i = 0; i < n; i++) list.Add(MakeMeteor(rng, s.Id, s.Radiant, s.SpeedKms, s.PopulationIndex, t0, loc));
                }
            }
            list.Sort((a, b) => a.JdUt.CompareTo(b.JdUt));
            for (int i = 0; i < list.Count; i++) list[i].Index = i;
            return list;
        }

        // Always draws the same number of random values, so one meteor never shifts the next.
        private static Meteor MakeMeteor(Rng rng, string showerId, Equatorial radiant, double speed, double r, double t0, Location loc)
        {
            double jd = t0 + rng.Next() * StepDays;
            // sin^2(alt) even above MinStartAltDeg: half of them above 45 deg. Low meteors are far away (hundreds of km
            // of air instead of ~100 km), so they are fewer and fainter than an even spread over the sky would give.
            double s2 = Math.Pow(Math.Sin(MinStartAltDeg * D2R), 2.0);
            double alt = Math.Asin(Math.Sqrt(s2 + (1.0 - s2) * rng.Next())) / D2R;
            double az = 360.0 * rng.Next();
            double uLen = rng.Next(), uDur = rng.Next(), uMag = rng.Next(), uTrain = rng.Next();
            var start = Coords.HorizontalToJ2000(new Horizontal(alt, az), jd, loc);

            var S = Vec(start);
            var R = Vec(radiant);
            double d = Math.Acos(Math.Max(-1.0, Math.Min(1.0, S.Dot(R)))) / D2R;
            // Away from the radiant along the great circle through it; short near the radiant.
            var away = (S * S.Dot(R) - R);
            if (away.Length < 1e-9) away = Perpendicular(S);
            var T = away.Normalized();
            double len = Math.Max(1.0, (6.0 + 20.0 * uLen) * Math.Sin(d * D2R));
            var E = (S * Math.Cos(len * D2R) + T * Math.Sin(len * D2R)).Normalized();

            double v = Math.Max(11.0, Math.Min(72.0, speed));
            double dur = (0.25 + 0.75 * (72.0 - v) / 61.0) * (0.7 + 0.6 * uDur);
            double mag = FaintestMag + Math.Log(Math.Max(1e-12, uMag)) / Math.Log(r);
            return new Meteor
            {
                ShowerId = showerId,
                JdUt = jd,
                Start = start,
                End = Eq(E),
                LengthDeg = len,
                DurationSec = Math.Max(0.2, Math.Min(1.0, dur)),
                PeakMag = mag,
                SpeedKms = v,
                ColorT = Math.Max(0.0, Math.Min(1.0, (v - 30.0) / 40.0)),
                TrainSec = mag < TrainMag ? 1.0 + uTrain : 0.0,
            };
        }

        // ---------------- seen ----------------

        /// <summary>The middle of the meteor's path, horizontal, at its time.</summary>
        public static Horizontal MidHorizontal(Meteor m, Location loc) => ToHorizontal(Eq((Vec(m.Start) + Vec(m.End)).Normalized()), m.JdUt, loc);

        /// <summary>Above the horizon and the mask, and bright enough after extinction for the limit nelm.</summary>
        public static bool IsSeen(Meteor m, Location loc, double nelm)
        {
            if (m == null || loc == null) return false;
            var h = MidHorizontal(m, loc);
            if (h.AltDeg <= 0.0 || h.AltDeg <= loc.MaskAltAt(h.AzDeg)) return false;
            return ApparentMag(m, loc, h.AltDeg) <= nelm;
        }

        /// <summary>The magnitude the meteor is seen at, at altitude altDeg: peak + extinction.</summary>
        public static double ApparentMag(Meteor m, Location loc, double altDeg) => m.PeakMag + Extinction.DeltaMag(loc.ExtinctionV, altDeg);

        /// <summary>The effective naked-eye limit at jdUt from loc (Sun, Moon, eclipses: as SkyModel.At).</summary>
        public static double NelmAt(double jdUt, Location loc)
        {
            var b = SkyModel.SolarSystem(jdUt, loc);
            double obsc = b[0].Horizontal.AltDeg > -1.0 ? Eclipses.SolarObscuration(jdUt, loc) : 0.0;
            return Optics.EffectiveNelm(loc.BaseNelm, b[0].Horizontal.AltDeg, b[1].Horizontal.AltDeg, b[1].IlluminatedFraction, obsc, Eclipses.LunarLight(jdUt));
        }

        /// <summary>The meteors seen from loc between jd0 and jd1 (the limit evaluated every StepDays).</summary>
        public static List<Meteor> SeenBetween(double jd0, double jd1, Location loc)
        {
            var seen = new List<Meteor>();
            double limJd = double.NaN, lim = 0.0;
            for (int night = NightKey(jd0, loc); night <= NightKey(jd1, loc); night++)
                foreach (var m in Night(night, loc))
                {
                    if (m.JdUt < jd0 || m.JdUt >= jd1) continue;
                    double bin = Math.Floor(m.JdUt / StepDays) * StepDays;
                    if (bin != limJd) { limJd = bin; lim = NelmAt(bin + 0.5 * StepDays, loc); }
                    if (IsSeen(m, loc, lim)) seen.Add(m);
                }
            return seen;
        }

        /// <summary>
        /// The seen meteor whose path passes within toleranceDeg of clicked (J2000) and that is in flight or ended at
        /// most windowSec before jdUt; the nearest, or null.
        /// </summary>
        public static Meteor Pick(IReadOnlyList<Meteor> night, Equatorial clicked, double jdUt, Location loc, double nelm,
            double windowSec, double toleranceDeg)
        {
            if (night == null) return null;
            Meteor best = null;
            double bestD = toleranceDeg;
            double from = jdUt - windowSec / 86400.0;
            foreach (var m in night)
            {
                if (m.JdUt > jdUt) break;
                if (m.EndJdUt < from) continue;
                if (!IsSeen(m, loc, nelm)) continue;
                double d = DistanceToPathDeg(clicked, m.Start, m.End);
                if (d <= bestD) { bestD = d; best = m; }
            }
            return best;
        }

        /// <summary>Angular distance from p to the great-circle arc a-b (shorter arc), degrees.</summary>
        public static double DistanceToPathDeg(Equatorial p, Equatorial a, Equatorial b)
        {
            Vec3d P = Vec(p), A = Vec(a), B = Vec(b);
            var n = Cross(A, B);
            if (n.Length < 1e-12) return Coords.SeparationDeg(p, a);
            n = n.Normalized();
            var q = P - n * P.Dot(n);
            if (q.Length > 1e-12)
            {
                q = q.Normalized();
                // q between A and B: on the same side of both ends.
                if (Cross(A, q).Dot(n) >= 0.0 && Cross(q, B).Dot(n) >= 0.0)
                    return Math.Asin(Math.Min(1.0, Math.Abs(P.Dot(n)))) / D2R;
            }
            return Math.Min(Coords.SeparationDeg(p, a), Coords.SeparationDeg(p, b));
        }

        // ---------------- the Almanac ----------------

        /// <summary>The Almanac source: each shower peak as the dark part (Sun below -12 deg) of the local night holding it.</summary>
        public static readonly Almanac.Source AlmanacSource = AlmanacEntries;

        /// <summary>Adds the shower peaks to the Almanac (once; from the game's boot).</summary>
        public static void RegisterAlmanac() => Almanac.Register(AlmanacSource);

        public static string AlmanacTitle(MeteorShower s) => s.Name + " meteors";

        private static IEnumerable<AlmanacEntry> AlmanacEntries(double fromJdUt, Location loc, int days)
        {
            // Peaks up to a night before "from" still count: their night may be under way.
            foreach (var (s, peak) in PeaksBetween(fromJdUt - 1.0, fromJdUt + days))
            {
                int night = NightKey(peak, loc);
                var (a, b) = DarkPart(night, loc);
                yield return new AlmanacEntry
                {
                    Id = "shower:" + s.Id + ":" + night.ToString(CultureInfo.InvariantCulture),
                    Kind = AlmanacKind.Shower,
                    AzDeg = BestMoment(s, night, loc).AzDeg,
                    Title = AlmanacTitle(s), JdUt = a, EndJdUt = b, Line = Almanac.Line(a, b, loc),
                };
            }
        }

        /// <summary>
        /// The moment of the night's dark part (every StepDays) at which the shower is seen at its highest rate (SeenRate
        /// under NelmAt), the radiant's azimuth then and that rate; the first such moment on a tie. A night with no dark
        /// part gives its middle.
        /// </summary>
        public static (double JdUt, double AzDeg, double Rate) BestMoment(MeteorShower s, int nightKey, Location loc)
        {
            if (s == null) throw new ArgumentNullException(nameof(s));
            if (loc == null) throw new ArgumentNullException(nameof(loc));
            var (a, b) = DarkPart(nightKey, loc);
            double best = a, bestRate = double.NegativeInfinity;
            int n = Math.Max(0, (int)Math.Floor((b - a) / StepDays + 1e-9));
            for (int i = 0; i <= n; i++)
            {
                double t = a + i * StepDays;
                double rate = SeenRate(s, t, loc, NelmAt(t, loc));
                if (rate > bestRate) { bestRate = rate; best = t; }
            }
            return (best, ToHorizontal(s.Radiant, best, loc).AzDeg, bestRate);
        }

        /// <summary>Dusk to dawn (Sun below -12 deg) of a night; local midnight when the Sun never gets that low.</summary>
        public static (double Start, double End) DarkPart(int nightKey, Location loc)
        {
            const double dark = -12.0;
            double start = NightStartJdUt(nightKey, loc);
            int steps = (int)Math.Round(1.0 / StepDays);
            int first = -1, last = -1;
            for (int i = 0; i <= steps; i++)
            {
                if (SunAltDeg(start + i * StepDays, loc) >= dark) continue;
                if (first < 0) first = i;
                last = i;
            }
            if (first < 0) { double mid = start + 0.5; return (mid, mid); }
            double a = first == 0 ? start : Bisect(start + (first - 1) * StepDays, start + first * StepDays, loc, dark);
            double b = last == steps ? start + 1.0 : Bisect(start + last * StepDays, start + (last + 1) * StepDays, loc, dark);
            return (a, b);
        }

        private static double Bisect(double a, double b, Location loc, double alt)
        {
            bool aBelow = SunAltDeg(a, loc) < alt;
            for (int i = 0; i < 12; i++)
            {
                double m = 0.5 * (a + b);
                if ((SunAltDeg(m, loc) < alt) == aBelow) a = m; else b = m;
            }
            return aBelow ? a : b;
        }

        /// <summary>Geometric Sun altitude (cheap; as GameClock.SunAltDeg).</summary>
        public static double SunAltDeg(double jdUt, Location loc)
        {
            var eq = SunEphemeris.Position(AstroTime.TT(jdUt));
            double lst = AstroTime.LstDeg(jdUt, loc.LonDegEast);
            return Coords.FromHourAngle(lst - eq.RaDeg, eq.DecDeg, loc.LatDeg).AltDeg;
        }

        // ---------------- vectors and random numbers ----------------

        public static Vec3d Vec(Equatorial e)
        {
            double a = e.RaDeg * D2R, d = e.DecDeg * D2R;
            return new Vec3d(Math.Cos(d) * Math.Cos(a), Math.Cos(d) * Math.Sin(a), Math.Sin(d));
        }

        public static Equatorial Eq(Vec3d v)
        {
            v = v.Normalized();
            return new Equatorial(Coords.Norm360(Math.Atan2(v.Y, v.X) / D2R), Math.Asin(Math.Max(-1.0, Math.Min(1.0, v.Z))) / D2R);
        }

        private static Vec3d Cross(Vec3d a, Vec3d b) => new Vec3d(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);

        private static Vec3d Perpendicular(Vec3d v) => Math.Abs(v.Z) < 0.9 ? Cross(v, new Vec3d(0, 0, 1)) : Cross(v, new Vec3d(1, 0, 0));

        /// <summary>FNV-1a over the night and the location id: the same on every runtime (string.GetHashCode is not).</summary>
        public static ulong Seed(int nightKey, string locationId)
        {
            ulong h = 14695981039346656037UL;
            void Add(byte b) { h ^= b; h *= 1099511628211UL; }
            for (int i = 0; i < 4; i++) Add((byte)(nightKey >> (8 * i)));
            foreach (char c in locationId ?? "") { Add((byte)c); Add((byte)(c >> 8)); }
            return h;
        }

        /// <summary>SplitMix64: a small generator with a fixed algorithm (System.Random's differs between runtimes).</summary>
        private sealed class Rng
        {
            private ulong _s;
            public Rng(ulong seed) { _s = seed; }

            private ulong NextU()
            {
                ulong z = (_s += 0x9E3779B97F4A7C15UL);
                z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
                z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
                return z ^ (z >> 31);
            }

            /// <summary>Uniform in (0, 1].</summary>
            public double Next() => ((NextU() >> 11) + 1) * (1.0 / 9007199254740992.0);

            public int Poisson(double mean)
            {
                if (mean <= 0.0) return 0;
                if (mean > 30.0) // normal approximation for big means
                {
                    double u1 = Next(), u2 = Next();
                    double z = Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2);
                    return Math.Max(0, (int)Math.Round(mean + Math.Sqrt(mean) * z));
                }
                double l = Math.Exp(-mean), p = 1.0;
                int k = 0;
                do { k++; p *= Next(); } while (p > l);
                return k - 1;
            }

            /// <summary>A direction even over the whole sphere.</summary>
            public Equatorial Direction()
            {
                double z = 2.0 * Next() - 1.0, a = 360.0 * Next();
                return new Equatorial(a, Math.Asin(z) / D2R);
            }
        }

        internal static string Year(double jdUt, Location loc) => loc.JdUtToLocal(jdUt).ToString("yyyy", CultureInfo.InvariantCulture);
    }
}
