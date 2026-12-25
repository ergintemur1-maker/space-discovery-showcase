using System;
using System.Collections.Generic;

namespace StarDiscovery.Core
{
    public enum SatelliteKind { Station, Medium, Faint, Train, Real }

    /// <summary>One simulated satellite (game time): a circular orbit and a standard magnitude. Made-up names only.</summary>
    public sealed class SimSatellite
    {
        public string Id { get; set; }
        public string Name { get; set; }
        /// <summary>The logbook line it gives (a train logs once for all its beads).</summary>
        public string LogId { get; set; }
        public SatelliteKind Kind { get; set; }
        public double InclinationDeg { get; set; }
        /// <summary>Ascending node and argument of latitude at SatelliteSim.EpochJdUt (trains: at launch).</summary>
        public double Raan0Deg { get; set; }
        public double Phase0Deg { get; set; }
        /// <summary>Height above the surface, km (trains: their height at launch, see TrainAltitudeKm).</summary>
        public double AltitudeKm { get; set; }
        /// <summary>Magnitude at 1000 km range, half lit (phase angle 90 deg). Trains: see TrainStdMag.</summary>
        public double StdMag { get; set; }
        /// <summary>Trains only: launch number, place in the line (0 = leader), launch moment.</summary>
        public int Launch { get; set; }
        public int Slot { get; set; }
        public double LaunchJdUt { get; set; }
    }

    /// <summary>
    /// A satellite as seen at one moment: where (geometric alt/az), how far, how lit, how bright. The renderer draws
    /// lists of these; game time fills them from SatelliteSim, Live sky (Plan 3 Task 7) from real orbits.
    /// </summary>
    public struct SatellitePoint
    {
        public string LogId;
        public string Name;
        public SatelliteKind Kind;
        /// <summary>Geometric (unrefracted) direction.</summary>
        public Horizontal Pos;
        public double RangeKm;
        public double HeightKm;
        /// <summary>Angle Sun - satellite - observer, degrees (0 = fully lit face toward us).</summary>
        public double PhaseDeg;
        /// <summary>Share of sunlight reaching it: 1 in full sun, 0 in Earth's shadow, between at the edge.</summary>
        public double Lit;
        /// <summary>The magnitude it is seen at: range, phase, the shadow's edge and extinction included.</summary>
        public double Mag;
        /// <summary>The object behind the point (a SimSatellite in game time).</summary>
        public object Source;
    }

    /// <summary>
    /// Anything that gives the satellites seen at a moment (game time: SatelliteSim.GameTime). Fill has no "only seen"
    /// switch: every source applies SatelliteSim.IsSeen itself. Live sky (Plan 3 Task 7) passes its SGP4 TEME positions
    /// as-is to SatelliteSim.Observe (TEME is close enough to the frame of date for a naked-eye point) and keeps the points
    /// IsSeen accepts.
    /// </summary>
    public interface ISatelliteSource
    {
        /// <summary>Clears into and adds the satellites seen at jdUt from loc under limit nelm (IsSeen applied). Allocates nothing once warm.</summary>
        void Fill(double jdUt, Location loc, double nelm, List<SatellitePoint> into);
    }

    /// <summary>The observer's frame at one moment: position and local axes in the equatorial frame of date, and the Sun.</summary>
    public readonly struct ObserverFrame
    {
        public readonly double JdUt;
        public readonly Vec3d PosKm, East, North, Up, Sun;
        public readonly double SunAltDeg;

        public ObserverFrame(double jdUt, Vec3d posKm, Vec3d east, Vec3d north, Vec3d up, Vec3d sun, double sunAltDeg)
        {
            JdUt = jdUt; PosKm = posKm; East = east; North = north; Up = up; Sun = sun; SunAltDeg = sunAltDeg;
        }
    }

    /// <summary>
    /// Satellites in game time (offline, simulated): a fixed seeded population — one bright station (i 51.6 deg,
    /// 420 km, std mag -1.8 as the real one), 40 medium satellites (i 53-98 deg, 500-900 km, std mag 2-4) and 160 faint
    /// ones (i 40-100 deg, 500-1200 km, std mag 4.5-6: a dark sky shows several in twilight, a city few) — and launch
    /// "trains": every ~14 days (seeded) 20 satellites in a line at 300 km, rising over 10 days to 550 km and fading from
    /// std mag 2 to 5 while the line stretches out; over the last TrainFadeDays they fade out (spread into their shell).
    /// Physics: circular orbits in the equatorial frame of date (spherical Earth, J2 nodal precession, so the station's
    /// visible passes come and go with the seasons), the observer on the turning Earth (mean sidereal time), Earth's
    /// shadow as a cylinder of Earth's radius away from the Sun (with a ShadowFadeKm soft edge where sunlight grazes the
    /// air). Brightness: m = std + 5 log10(range / 1000 km) - 2.5 log10(F(phase) / F(90)), F the diffuse sphere,
    /// F(p)/F(90) = sin p + (pi - p) cos p; plus the shadow edge and extinction.
    /// Seen when sunlit, above the horizon and the mask, the observer's Sun below SunDownDeg and bright enough for the
    /// limit. The same moment always gives the same satellites.
    /// </summary>
    public static class SatelliteSim
    {
        public const double EarthRadiusKm = 6378.137;
        public const double MuKm3PerS2 = 398600.4418;
        public const double J2 = 1.08262668e-3;
        /// <summary>Satellites are seen only while the observer's Sun is below this.</summary>
        public const double SunDownDeg = -6.0;
        /// <summary>The shadow's soft edge: light fades over this many km outside the cylinder (grazing the air).</summary>
        public const double ShadowFadeKm = 60.0;

        public const double StationInclinationDeg = 51.6;
        public const double StationAltitudeKm = 420.0;
        /// <summary>The station's standard magnitude (1000 km, half lit): -1.8, the real station's; its best passes reach about -3.5 to -4.</summary>
        public const double StationStdMag = -1.8;
        public const int MediumCount = 40;
        public const double MediumMinIncDeg = 53.0, MediumMaxIncDeg = 98.0;
        public const double MediumMinAltKm = 500.0, MediumMaxAltKm = 900.0;
        public const double MediumMinMag = 2.0, MediumMaxMag = 4.0;
        public const int FaintCount = 160;
        public const double FaintMinIncDeg = 40.0, FaintMaxIncDeg = 100.0;
        public const double FaintMinAltKm = 500.0, FaintMaxAltKm = 1200.0;
        public const double FaintMinMag = 4.5, FaintMaxMag = 6.0;

        public const double TrainEveryDays = 14.0;
        /// <summary>Each launch falls within +-TrainJitterDays of its 14-day slot (seeded).</summary>
        public const double TrainJitterDays = 2.0;
        public const int TrainSize = 20;
        public const double TrainInclinationDeg = 53.0;
        public const double TrainStartKm = 300.0, TrainEndKm = 550.0;
        public const double TrainRaiseDays = 10.0;
        public const double TrainStartMag = 2.0, TrainEndMag = 5.0;
        /// <summary>Over the last half day the train fades out (TrainFadeMag) instead of vanishing at day 10.</summary>
        public const double TrainFadeDays = 0.5;
        /// <summary>Gap between neighbours along the orbit: TrainGap0Deg at launch, growing TrainGapPerDayDeg a day.</summary>
        public const double TrainGap0Deg = 0.02, TrainGapPerDayDeg = 0.12;

        /// <summary>The population's elements are given at 2026-01-01 0h UT.</summary>
        public static readonly double EpochJdUt = AstroTime.JulianDay(2026, 1, 1);

        private const double D2R = Math.PI / 180.0;
        private const string PopulationSeed = "satellites";
        private const string TrainSeed = "satellite-train";

        public const string StationName = "Halden Station";
        private static readonly string[] MediumNames = { "Orvel", "Tamsa", "Velin", "Corra", "Ilsen", "Brannoc", "Quessa", "Tirrin" };
        private static readonly string[] FaintNames = { "Pell", "Wyst", "Ambra", "Sorrin", "Keddle", "Ostra", "Nimra", "Feyl" };
        public const string TrainName = "Lumen train";

        // ---------------- the population ----------------

        private static List<SimSatellite> _fixed;

        /// <summary>The station (index 0), the medium and the faint satellites: always the same.</summary>
        public static IReadOnlyList<SimSatellite> Fixed
        {
            get
            {
                if (_fixed == null) _fixed = BuildFixed();
                return _fixed;
            }
        }

        public static SimSatellite Station => Fixed[0];

        private static List<SimSatellite> BuildFixed()
        {
            var rng = new Rng(MeteorShowers.Seed(0, PopulationSeed));
            var list = new List<SimSatellite>
            {
                new SimSatellite
                {
                    Id = "station", Name = StationName, LogId = "satellite:station", Kind = SatelliteKind.Station,
                    InclinationDeg = StationInclinationDeg, AltitudeKm = StationAltitudeKm, StdMag = StationStdMag,
                    Raan0Deg = 360.0 * rng.Next(), Phase0Deg = 360.0 * rng.Next(),
                },
            };
            for (int i = 0; i < MediumCount; i++)
            {
                string name = MediumNames[i % MediumNames.Length] + "-" + (i / MediumNames.Length + 1);
                string id = name.ToLowerInvariant();
                list.Add(new SimSatellite
                {
                    Id = id, Name = name, LogId = "satellite:" + id, Kind = SatelliteKind.Medium,
                    InclinationDeg = MediumMinIncDeg + (MediumMaxIncDeg - MediumMinIncDeg) * rng.Next(),
                    AltitudeKm = MediumMinAltKm + (MediumMaxAltKm - MediumMinAltKm) * rng.Next(),
                    StdMag = MediumMinMag + (MediumMaxMag - MediumMinMag) * rng.Next(),
                    Raan0Deg = 360.0 * rng.Next(), Phase0Deg = 360.0 * rng.Next(),
                });
            }
            // Faint ones from their own seed, so the station and the medium ones stay as they were.
            var frng = new Rng(MeteorShowers.Seed(1, PopulationSeed));
            for (int i = 0; i < FaintCount; i++)
            {
                string name = FaintNames[i % FaintNames.Length] + " " + (i / FaintNames.Length + 1);
                string id = name.ToLowerInvariant().Replace(' ', '-');
                list.Add(new SimSatellite
                {
                    Id = id, Name = name, LogId = "satellite:" + id, Kind = SatelliteKind.Faint,
                    InclinationDeg = FaintMinIncDeg + (FaintMaxIncDeg - FaintMinIncDeg) * frng.Next(),
                    AltitudeKm = FaintMinAltKm + (FaintMaxAltKm - FaintMinAltKm) * frng.Next(),
                    StdMag = FaintMinMag + (FaintMaxMag - FaintMinMag) * frng.Next(),
                    Raan0Deg = 360.0 * frng.Next(), Phase0Deg = 360.0 * frng.Next(),
                });
            }
            return list;
        }

        // ---------------- trains ----------------

        /// <summary>The moment of launch number k (k = 0 is the first slot after the epoch).</summary>
        public static double LaunchJdUt(int k)
        {
            var rng = new Rng(MeteorShowers.Seed(k, TrainSeed));
            return EpochJdUt + k * TrainEveryDays + TrainJitterDays * (2.0 * rng.Next() - 1.0);
        }

        /// <summary>Launch numbers whose trains are up at jdUt (0 to TrainRaiseDays after launch), into list.</summary>
        public static void TrainsUp(double jdUt, List<int> list)
        {
            list.Clear();
            int k0 = (int)Math.Floor((jdUt - EpochJdUt - TrainRaiseDays - TrainJitterDays) / TrainEveryDays);
            int k1 = (int)Math.Ceiling((jdUt - EpochJdUt + TrainJitterDays) / TrainEveryDays);
            for (int k = k0; k <= k1; k++)
            {
                double age = jdUt - LaunchJdUt(k);
                if (age >= 0.0 && age <= TrainRaiseDays) list.Add(k);
            }
        }

        /// <summary>Launches in [jd0, jd1), in order.</summary>
        public static List<(int Launch, double JdUt)> LaunchesBetween(double jd0, double jd1)
        {
            var list = new List<(int, double)>();
            int k0 = (int)Math.Floor((jd0 - EpochJdUt - TrainJitterDays) / TrainEveryDays);
            int k1 = (int)Math.Ceiling((jd1 - EpochJdUt + TrainJitterDays) / TrainEveryDays);
            for (int k = k0; k <= k1; k++)
            {
                double t = LaunchJdUt(k);
                if (t >= jd0 && t < jd1) list.Add((k, t));
            }
            return list;
        }

        private static readonly object TrainLock = new object();
        private static readonly List<(int k, SimSatellite[] beads)> TrainCache = new List<(int, SimSatellite[])>();

        /// <summary>The TrainSize satellites of launch k (built once, cached for the last few launches).</summary>
        public static SimSatellite[] Train(int k)
        {
            lock (TrainLock)
            {
                for (int i = 0; i < TrainCache.Count; i++) if (TrainCache[i].k == k) return TrainCache[i].beads;
            }
            var rng = new Rng(MeteorShowers.Seed(k, TrainSeed));
            double launch = EpochJdUt + k * TrainEveryDays + TrainJitterDays * (2.0 * rng.Next() - 1.0);
            double raan = 360.0 * rng.Next(), phase = 360.0 * rng.Next();
            int number = k + 1;
            string name = TrainName + " " + number;
            string logId = "satellite:train-" + k;
            var beads = new SimSatellite[TrainSize];
            for (int j = 0; j < TrainSize; j++)
                beads[j] = new SimSatellite
                {
                    Id = "train-" + k + "-" + j, Name = name, LogId = logId, Kind = SatelliteKind.Train,
                    InclinationDeg = TrainInclinationDeg, Raan0Deg = raan, Phase0Deg = phase,
                    AltitudeKm = TrainStartKm, StdMag = TrainStartMag, Launch = k, Slot = j, LaunchJdUt = launch,
                };
            lock (TrainLock)
            {
                TrainCache.Add((k, beads));
                if (TrainCache.Count > 6) TrainCache.RemoveAt(0);
            }
            return beads;
        }

        /// <summary>A train's height, days after launch: 300 km rising evenly to 550 km at day 10.</summary>
        public static double TrainAltitudeKm(double days) =>
            TrainStartKm + (TrainEndKm - TrainStartKm) * Math.Max(0.0, Math.Min(1.0, days / TrainRaiseDays));

        /// <summary>A train's standard magnitude, days after launch: 2 fading evenly to 5 at day 10.</summary>
        public static double TrainStdMag(double days) =>
            TrainStartMag + (TrainEndMag - TrainStartMag) * Math.Max(0.0, Math.Min(1.0, days / TrainRaiseDays));

        /// <summary>
        /// Magnitudes added as the train fades out: 0 until TrainFadeDays before day 10, then -2.5 log10 of a share falling
        /// evenly to 0.001 (+7.5 mag) at day 10.
        /// </summary>
        public static double TrainFadeMag(double days)
        {
            double share = (TrainRaiseDays - days) / TrainFadeDays;
            return share >= 1.0 ? 0.0 : -2.5 * Math.Log10(Math.Max(1e-3, share));
        }

        /// <summary>The gap between neighbours along the orbit, degrees, days after launch.</summary>
        public static double TrainGapDeg(double days) => TrainGap0Deg + TrainGapPerDayDeg * Math.Max(0.0, days);

        // ---------------- orbits ----------------

        /// <summary>Nodal precession from J2, radians per second, for a circular orbit of radius aKm.</summary>
        public static double NodeRate(double aKm, double incDeg)
        {
            double n = Math.Sqrt(MuKm3PerS2 / (aKm * aKm * aKm));
            double q = EarthRadiusKm / aKm;
            return -1.5 * n * J2 * q * q * Math.Cos(incDeg * D2R);
        }

        /// <summary>
        /// Geocentric position (km, equatorial frame of date) of s at jdUt, and its standard magnitude then.
        /// False for a train bead outside its 10 days.
        /// </summary>
        public static bool Position(SimSatellite s, double jdUt, out Vec3d r, out double stdMag)
        {
            double a, u, raan;
            if (s.Kind == SatelliteKind.Train)
            {
                double days = jdUt - s.LaunchJdUt;
                if (days < 0.0 || days > TrainRaiseDays) { r = default; stdMag = 0.0; return false; }
                double dt = days * 86400.0;
                double a0 = EarthRadiusKm + TrainStartKm;
                double rate = (TrainEndKm - TrainStartKm) / (TrainRaiseDays * 86400.0); // km/s
                a = a0 + rate * dt;
                // The angle travelled while the orbit rises evenly: integral of sqrt(mu / a^3) dt.
                u = s.Phase0Deg * D2R + 2.0 * Math.Sqrt(MuKm3PerS2) / rate * (1.0 / Math.Sqrt(a0) - 1.0 / Math.Sqrt(a));
                u -= s.Slot * TrainGapDeg(days) * D2R; // the line trails its leader
                raan = s.Raan0Deg * D2R + NodeRate(0.5 * (a0 + a), s.InclinationDeg) * dt;
                stdMag = TrainStdMag(days) + TrainFadeMag(days);
            }
            else
            {
                double dt = (jdUt - EpochJdUt) * 86400.0;
                a = EarthRadiusKm + s.AltitudeKm;
                u = s.Phase0Deg * D2R + Math.Sqrt(MuKm3PerS2 / (a * a * a)) * dt;
                raan = s.Raan0Deg * D2R + NodeRate(a, s.InclinationDeg) * dt;
                stdMag = s.StdMag;
            }
            r = OrbitPoint(a, s.InclinationDeg * D2R, raan, u);
            return true;
        }

        /// <summary>A point on a circular orbit of radius a: inclination i, node raan, argument of latitude u (radians).</summary>
        public static Vec3d OrbitPoint(double a, double i, double raan, double u)
        {
            double cu = Math.Cos(u), su = Math.Sin(u), cO = Math.Cos(raan), sO = Math.Sin(raan), ci = Math.Cos(i), si = Math.Sin(i);
            return new Vec3d(a * (cO * cu - sO * su * ci), a * (sO * cu + cO * su * ci), a * su * si);
        }

        // ---------------- seen from the ground ----------------

        /// <summary>WGS-84 flattening (the observer stands on the ellipsoid; satellites' shells stay spherical).</summary>
        public const double Wgs84Flattening = 1.0 / 298.257223563;

        /// <summary>
        /// The observer's frame at jdUt from loc: on the WGS-84 ellipsoid at sea level (geodetic latitude: the "up" is the
        /// ellipsoid's normal, the position is the ellipsoid point, ~21 km off a sphere's at mid latitudes), rotated by
        /// mean sidereal time into the satellites' frame; the apparent Sun.
        /// </summary>
        public static ObserverFrame Frame(double jdUt, Location loc)
        {
            double th = AstroTime.LstDeg(jdUt, loc.LonDegEast) * D2R, ph = loc.LatDeg * D2R;
            double ct = Math.Cos(th), st = Math.Sin(th), cp = Math.Cos(ph), sp = Math.Sin(ph);
            var up = new Vec3d(cp * ct, cp * st, sp);
            var east = new Vec3d(-st, ct, 0.0);
            var north = new Vec3d(-sp * ct, -sp * st, cp);
            double e2 = Wgs84Flattening * (2.0 - Wgs84Flattening);
            double n = EarthRadiusKm / Math.Sqrt(1.0 - e2 * sp * sp); // prime vertical radius of curvature
            var pos = new Vec3d(n * cp * ct, n * cp * st, n * (1.0 - e2) * sp);
            var sunEq = SunEphemeris.Position(AstroTime.TT(jdUt));
            var sun = MeteorShowers.Vec(sunEq);
            double sunAlt = Math.Asin(Math.Max(-1.0, Math.Min(1.0, sun.Dot(up)))) / D2R;
            return new ObserverFrame(jdUt, pos, east, north, up, sun, sunAlt);
        }

        /// <summary>Share of sunlight at geocentric r (km) with the Sun toward unit vector sun: Earth's shadow cylinder, soft edge.</summary>
        public static double LitFraction(Vec3d r, Vec3d sun)
        {
            double along = r.Dot(sun);
            if (along >= 0.0) return 1.0;
            double perp = (r - sun * along).Length;
            double x = (perp - EarthRadiusKm) / ShadowFadeKm;
            if (x <= 0.0) return 0.0;
            if (x >= 1.0) return 1.0;
            return x * x * (3.0 - 2.0 * x);
        }

        /// <summary>In the plain cylinder (no soft edge): behind Earth and within its radius of the axis.</summary>
        public static bool InShadowCylinder(Vec3d r, Vec3d sun)
        {
            double along = r.Dot(sun);
            return along < 0.0 && (r - sun * along).Length < EarthRadiusKm;
        }

        /// <summary>The diffuse sphere's light at phase angle p relative to half lit: sin p + (pi - p) cos p (pi at full, 0 at new).</summary>
        public static double PhaseFactor(double phaseRad) => Math.Sin(phaseRad) + (Math.PI - phaseRad) * Math.Cos(phaseRad);

        /// <summary>
        /// Satellite at geocentric r (km, equatorial frame of date; Task 7 passes SGP4 TEME positions as-is) with standard
        /// magnitude stdMag, seen in frame f from loc. False when below the horizon. Applies no visibility test: callers
        /// keep the points IsSeen accepts. Lit, phase, range and the seen magnitude (extinction at the refracted altitude) are filled.
        /// </summary>
        public static bool Observe(Vec3d r, double stdMag, in ObserverFrame f, Location loc, out SatellitePoint p)
        {
            p = default;
            var rho = r - f.PosKm;
            double range = rho.Length;
            if (range < 1e-6) return false;
            double inv = 1.0 / range;
            double up = rho.Dot(f.Up) * inv;
            if (up <= 0.0) return false;
            double alt = Math.Asin(Math.Min(1.0, up)) / D2R;
            double az = Coords.Norm360(Math.Atan2(rho.Dot(f.East), rho.Dot(f.North)) / D2R);
            double cosPhase = -f.Sun.Dot(rho) * inv;
            double phase = Math.Acos(Math.Max(-1.0, Math.Min(1.0, cosPhase)));
            double lit = LitFraction(r, f.Sun);
            double mag = stdMag + 5.0 * Math.Log10(range / 1000.0) - 2.5 * Math.Log10(Math.Max(1e-4, PhaseFactor(phase)))
                         - 2.5 * Math.Log10(Math.Max(1e-4, lit))
                         + Extinction.DeltaMag(loc.ExtinctionV, alt + Coords.RefractionDeg(alt));
            p.Pos = new Horizontal(alt, az);
            p.RangeKm = range;
            p.HeightKm = r.Length - EarthRadiusKm;
            p.PhaseDeg = phase / D2R;
            p.Lit = lit;
            p.Mag = mag;
            return true;
        }

        /// <summary>Seen: the observer's Sun below SunDownDeg, sunlit, above the horizon and the mask, within the limit.</summary>
        public static bool IsSeen(in SatellitePoint p, double sunAltDeg, Location loc, double nelm) =>
            sunAltDeg < SunDownDeg && p.Lit > 0.0 && p.Pos.AltDeg > 0.0 && p.Pos.AltDeg > loc.MaskAltAt(p.Pos.AzDeg) && p.Mag <= nelm;

        private static readonly List<int> TrainsScratch = new List<int>();

        /// <summary>
        /// Clears into and adds the satellites at jdUt from loc: only those seen under limit nelm (onlySeen), or every
        /// one above the horizon (with its Lit and Mag, for tests). Allocates nothing once the population and the
        /// trains up are built.
        /// </summary>
        public static void Fill(double jdUt, Location loc, double nelm, List<SatellitePoint> into, bool onlySeen = true)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));
            into.Clear();
            var f = Frame(jdUt, loc);
            if (onlySeen && f.SunAltDeg >= SunDownDeg) return;
            var fixedList = Fixed;
            for (int i = 0; i < fixedList.Count; i++) Add(fixedList[i], jdUt, f, loc, nelm, into, onlySeen);
            lock (TrainsScratch)
            {
                TrainsUp(jdUt, TrainsScratch);
                for (int t = 0; t < TrainsScratch.Count; t++)
                {
                    var beads = Train(TrainsScratch[t]);
                    for (int j = 0; j < beads.Length; j++) Add(beads[j], jdUt, f, loc, nelm, into, onlySeen);
                }
            }
        }

        private static void Add(SimSatellite s, double jdUt, in ObserverFrame f, Location loc, double nelm, List<SatellitePoint> into, bool onlySeen)
        {
            if (!Position(s, jdUt, out var r, out double std)) return;
            if (!Observe(r, std, f, loc, out var p)) return;
            if (onlySeen && !IsSeen(p, f.SunAltDeg, loc, nelm)) return;
            p.LogId = s.LogId;
            p.Name = s.Name;
            p.Kind = s.Kind;
            p.Source = s;
            into.Add(p);
        }

        /// <summary>The point nearest aim within toleranceDeg, or -1.</summary>
        public static int Pick(List<SatellitePoint> points, Horizontal aim, double toleranceDeg)
        {
            int best = -1;
            double bestD = toleranceDeg;
            for (int i = 0; i < points.Count; i++)
            {
                double d = Coords.SeparationDeg(points[i].Pos, aim);
                if (d <= bestD) { bestD = d; best = i; }
            }
            return best;
        }

        /// <summary>Game time's source: this simulation.</summary>
        public static readonly ISatelliteSource GameTime = new GameTimeSource();

        private sealed class GameTimeSource : ISatelliteSource
        {
            public void Fill(double jdUt, Location loc, double nelm, List<SatellitePoint> into) => SatelliteSim.Fill(jdUt, loc, nelm, into);
        }

        /// <summary>SplitMix64 (as MeteorShowers): a fixed algorithm, the same on every runtime.</summary>
        private struct Rng
        {
            private ulong _s;
            public Rng(ulong seed) { _s = seed; }

            /// <summary>Uniform in (0, 1].</summary>
            public double Next()
            {
                ulong z = (_s += 0x9E3779B97F4A7C15UL);
                z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
                z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
                z ^= z >> 31;
                return ((z >> 11) + 1) * (1.0 / 9007199254740992.0);
            }
        }
    }
}
