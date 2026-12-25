using System;
using System.Collections.Generic;

namespace StarDiscovery.Core
{
    public enum EclipseKind { LunarPenumbral, LunarPartial, LunarTotal, SolarPartial, SolarAnnular, SolarTotal }

    /// <summary>
    /// One eclipse. Lunar: Start/End are the umbral contacts U1/U4 (penumbral P1/P4 for a penumbral eclipse),
    /// Magnitude the umbral magnitude at maximum (penumbral magnitude for a penumbral eclipse). Solar: local
    /// circumstances, clipped to the part with the Sun above the horizon; Magnitude is the fraction of the Sun's
    /// diameter covered at (visible) maximum.
    /// </summary>
    public readonly struct EclipseEvent
    {
        public readonly EclipseKind Kind;
        public readonly double StartJdUt;
        public readonly double MaxJdUt;
        public readonly double EndJdUt;
        public readonly double Magnitude;

        public EclipseEvent(EclipseKind kind, double startJdUt, double maxJdUt, double endJdUt, double magnitude)
        {
            Kind = kind; StartJdUt = startJdUt; MaxJdUt = maxJdUt; EndJdUt = endJdUt; Magnitude = magnitude;
        }

        public bool IsLunar => Kind == EclipseKind.LunarPenumbral || Kind == EclipseKind.LunarPartial || Kind == EclipseKind.LunarTotal;
    }

    /// <summary>The Sun's and the Moon's discs as drawn (Eclipses.SolarDiscsAt), radians.</summary>
    public readonly struct SolarDiscs
    {
        public readonly double Sep, SunRadius, MoonRadius;

        public SolarDiscs(double sep, double sunRadius, double moonRadius) { Sep = sep; SunRadius = sunRadius; MoonRadius = moonRadius; }

        /// <summary>Share of the Sun's disc area covered, 0-1 (1 only when the Moon covers the whole Sun).</summary>
        public double Obscuration => Eclipses.Overlap(SunRadius, MoonRadius, Sep);

        /// <summary>No ring of the Sun's surface shows: the Moon's disc holds the Sun's whole disc (totality).</summary>
        public bool Total => MoonRadius >= SunRadius && Sep <= MoonRadius - SunRadius;
    }

    /// <summary>Earth's shadow on the Moon (Eclipses.LunarShadowAt), degrees.</summary>
    public readonly struct LunarShadow
    {
        /// <summary>The shadow axis from the Moon's centre on the sky: toward celestial north and toward east.</summary>
        public readonly double NorthDeg, EastDeg;
        public readonly double UmbraDeg, PenumbraDeg, MoonRadiusDeg;

        public LunarShadow(double northDeg, double eastDeg, double umbraDeg, double penumbraDeg, double moonRadiusDeg)
        {
            NorthDeg = northDeg; EastDeg = eastDeg; UmbraDeg = umbraDeg; PenumbraDeg = penumbraDeg; MoonRadiusDeg = moonRadiusDeg;
        }

        /// <summary>Distance of the axis from the Moon's centre.</summary>
        public double DistanceDeg => Math.Sqrt(NorthDeg * NorthDeg + EastDeg * EastDeg);
    }

    /// <summary>
    /// Real eclipses from the game's own Meeus Sun (ch. 25) and Moon (ch. 47).
    /// Lunar: geocentric; Earth's shadow radii at the Moon (Chauvenet's 1.02 enlargement for the atmosphere) against the
    /// Moon's distance from the shadow axis. The axis points away from the apparent (aberrated) Sun: the Earth moves
    /// on while the shadowed light crosses the 1.3 light-seconds to the Moon, so in the Earth's frame the shadow trails
    /// by the aberration angle (20.5"), about 40 s of time.
    /// Solar: topocentric; the Sun and Moon as seen (apparent Sun with aberration and nutation, the Moon given the same
    /// nutation), observer on the reference ellipsoid at sea level, full vector parallax.
    /// </summary>
    public static class Eclipses
    {
        private const double D2R = Math.PI / 180.0;
        private const double R2D = 180.0 / Math.PI;
        private const double AsecToRad = D2R / 3600.0;
        private const double EarthRadiusKm = 6378.14;
        private const double MoonRadiusKm = 1737.4;
        private const double AuKm = 149597870.7;
        private const double ShadowEnlargement = 1.02;
        private const double SynodicMonth = 29.530588861;
        private const double NewMoonEpochJde = 2451550.09766; // Meeus 49.1, k = 0

        // ---------- Lunar ----------

        /// <summary>
        /// Lunar eclipses that start (StartJdUt) in [jd0, jd1), in time order. An eclipse belongs to the window holding
        /// its start, so adjacent windows never list it twice; one already under way at jd0 is not listed.
        /// </summary>
        public static IReadOnlyList<EclipseEvent> LunarBetween(double jd0, double jd1)
        {
            var list = new List<EclipseEvent>();
            foreach (double tOpp in Syzygies(jd0 - 1.0, jd1 + 1.0, 0.5, 180.0))
            {
                // Quick reject: penumbra plus the Moon's radius never reaches 1.8 degrees from the axis.
                if (Lunar(tOpp).D > 1.8 * D2R) continue;
                double tMax = GoldenMin(t => Lunar(t).D, tOpp - 0.25, tOpp + 0.25);
                var g = Lunar(tMax);
                double pen = (g.Rp + g.Sm - g.D) / (2 * g.Sm);
                if (pen <= 0) continue;
                double umb = (g.Ru + g.Sm - g.D) / (2 * g.Sm);
                EclipseKind kind;
                double mag;
                Func<double, double> contact;
                if (umb > 0)
                {
                    kind = umb >= 1 ? EclipseKind.LunarTotal : EclipseKind.LunarPartial;
                    mag = umb;
                    contact = t => { var x = Lunar(t); return x.D - (x.Ru + x.Sm); };
                }
                else
                {
                    kind = EclipseKind.LunarPenumbral;
                    mag = pen;
                    contact = t => { var x = Lunar(t); return x.D - (x.Rp + x.Sm); };
                }
                double start = Bisect(contact, tMax - 0.3, tMax);
                if (start < jd0 || start >= jd1) continue;
                double end = Bisect(contact, tMax, tMax + 0.3);
                list.Add(new EclipseEvent(kind, start, tMax, end, mag));
            }
            return list;
        }

        /// <summary>
        /// How deep the Moon is in the umbra, for the renderer: 0 while the Moon's disc is wholly outside the umbra,
        /// rising linearly as the Moon's centre nears the shadow axis, 1 with the Moon centred on it.
        /// </summary>
        public static double LunarUmbralDepth(double jdUt)
        {
            var g = Lunar(jdUt);
            double reach = g.Ru + g.Sm;
            return Clamp01((reach - g.D) / reach);
        }

        /// <summary>
        /// Earth's shadow on the Moon at jdUt (geocentric, for the renderer): where the shadow axis lies from the Moon's
        /// centre on the sky (north and east along the equator of date) and the umbra, penumbra and Moon radii, degrees.
        /// The shadow is on the Moon, so a topocentric view draws it at the same offset from the Moon's drawn centre.
        /// </summary>
        public static LunarShadow LunarShadowAt(double jdUt)
        {
            var g = Lunar(jdUt);
            // Both directions to the equator (mean of date): the offset's north/east split; its size is the true D.
            var a = EclToEq(g.Axis, g.Eps);
            var m = EclToEq(g.Moon, g.Eps);
            double ra = Math.Atan2(m.Y, m.X), dec = Math.Asin(Math.Max(-1.0, Math.Min(1.0, m.Z)));
            var north = new Vec3d(-Math.Sin(dec) * Math.Cos(ra), -Math.Sin(dec) * Math.Sin(ra), Math.Cos(dec));
            var east = new Vec3d(-Math.Sin(ra), Math.Cos(ra), 0.0);
            double n = a.Dot(north), e = a.Dot(east);
            double len = Math.Sqrt(n * n + e * e);
            double k = len > 0 ? g.D / len : 0.0;
            return new LunarShadow(n * k * R2D, e * k * R2D, g.Ru * R2D, g.Rp * R2D, g.Sm * R2D);
        }

        /// <summary>Umbra brightness (fraction of full sunlight, log10) at the shadow's centre and at its edge:
        /// a Danjon L 2-3 eclipse (the totally eclipsed Moon near magnitude -0.5, its centre dark, the edge brighter).</summary>
        public const double UmbraLogCentre = -5.6, UmbraLogEdge = -3.4;

        /// <summary>
        /// Light on a point of the Moon d from the shadow axis (any angle unit, with the umbra and penumbra radii in the
        /// same unit), as a fraction of full sunlight. Outside the penumbra 1; in the penumbra the share of the Sun's
        /// disc still seen past the Earth's limb (the limb taken as straight), plus the umbra's edge glow for the rest;
        /// in the umbra only sunlight bent through the Earth's air, 10^(UmbraLogCentre .. UmbraLogEdge) by (d / umbra)^2.
        /// </summary>
        public static double ShadowLight(double d, double umbra, double penumbra)
        {
            if (d >= penumbra) return 1.0;
            double edge = Math.Pow(10.0, UmbraLogEdge);
            if (d >= umbra)
            {
                double t = 2.0 * (d - umbra) / (penumbra - umbra) - 1.0;
                double sun = (Math.Acos(-t) + t * Math.Sqrt(Math.Max(0.0, 1.0 - t * t))) / Math.PI;
                return sun + (1.0 - sun) * edge;
            }
            double r = d / umbra;
            return Math.Pow(10.0, UmbraLogCentre + (UmbraLogEdge - UmbraLogCentre) * r * r);
        }

        /// <summary>Samples over the Moon's disc for LunarLight (equal-area sunflower).</summary>
        public const int LightSamples = 400;

        /// <summary>
        /// The Moon's whole light at jdUt as a fraction of the same Moon uneclipsed: ShadowLight averaged over its disc.
        /// 1 outside eclipses; about 1e-5 (some 12 magnitudes fainter) in mid-totality.
        /// </summary>
        public static double LunarLight(double jdUt)
        {
            // One instant asked again (a snapshot, then its renderers and the logging rule): the last answer stands.
            lock (LightLock)
            {
                if (jdUt == _lightJd) return _light;
            }
            double v = ComputeLunarLight(jdUt);
            lock (LightLock)
            {
                _lightJd = jdUt;
                _light = v;
            }
            return v;
        }

        private static readonly object LightLock = new object();
        private static double _lightJd = double.NaN, _light = 1.0;

        /// <summary>Times LunarLight was worked out rather than taken from its last answer (tests).</summary>
        public static int LunarLightComputations => _computations;
        private static int _computations;

        private static double ComputeLunarLight(double jdUt)
        {
            System.Threading.Interlocked.Increment(ref _computations);
            var g = Lunar(jdUt);
            if (g.D >= g.Rp + g.Sm) return 1.0;
            double golden = Math.PI * (3.0 - Math.Sqrt(5.0));
            double sum = 0.0;
            for (int i = 0; i < LightSamples; i++)
            {
                double r = Math.Sqrt((i + 0.5) / LightSamples) * g.Sm, a = i * golden;
                // The axis at (D, 0); the sample at r (cos a, sin a) from the Moon's centre.
                double x = r * Math.Cos(a) - g.D, y = r * Math.Sin(a);
                sum += ShadowLight(Math.Sqrt(x * x + y * y), g.Ru, g.Rp);
            }
            return sum / LightSamples;
        }

        private readonly struct LunarGeom
        {
            public readonly double D, Ru, Rp, Sm; // radians: Moon centre to shadow axis, umbra, penumbra, Moon semidiameter
            public readonly Vec3d Axis, Moon;     // unit vectors, ecliptic of date (mean equinox)
            public readonly double Eps;           // mean obliquity, radians
            public LunarGeom(double d, double ru, double rp, double sm, Vec3d axis, Vec3d moon, double eps)
            {
                D = d; Ru = ru; Rp = rp; Sm = sm; Axis = axis; Moon = moon; Eps = eps;
            }
        }

        private static LunarGeom Lunar(double jdUt)
        {
            double jdTT = AstroTime.TT(jdUt);
            var sun = SunEphemeris.Geocentric(jdTT);
            var moon = MoonEphemeris.Geocentric(jdTT);
            double omega = (125.04 - 1934.136 * AstroTime.CenturiesSinceJ2000(jdTT)) * D2R;
            // Meeus' apparent longitude without the nutation: mean equinox of date, as the Moon. Aberration stays in.
            double sunLon = sun.LonDeg + 0.00478 * Math.Sin(omega);
            var axis = Unit(sunLon + 180.0, 0.0);
            var m = Unit(moon.LonDeg, moon.LatDeg);
            double d = Angle(axis, m);
            double piM = Math.Asin(EarthRadiusKm / moon.Distance);
            double piS = 8.794148 * AsecToRad / sun.Distance;
            double sS = 959.63 * AsecToRad / sun.Distance;
            double sM = Math.Asin(MoonRadiusKm / moon.Distance);
            return new LunarGeom(d, ShadowEnlargement * (piM + piS - sS), ShadowEnlargement * (piM + piS + sS), sM,
                axis, m, Coords.MeanObliquityDeg(jdTT) * D2R);
        }

        // ---------- Solar ----------

        /// <summary>
        /// Solar eclipses seen from loc whose visible start (StartJdUt) is in [jd0, jd1), in time order (adjacent
        /// windows never list one twice; one already under way at jd0 is not listed). Only the part with the Sun's
        /// centre above the mathematical horizon (with refraction; the horizon mask is ignored) counts: start/max/end
        /// are clipped to it, and an eclipse never visible is skipped. Kind is decided at the visible maximum.
        /// </summary>
        public static IReadOnlyList<EclipseEvent> SolarBetween(double jd0, double jd1, Location loc)
        {
            const double step = 2.0 / 1440.0;
            var list = new List<EclipseEvent>();
            Func<double, double> overlap = t => { var g = Solar(t, loc); return g.Sep - (g.Ss + g.Sm); };
            Func<double, double> sunUp = t => Solar(t, loc).SunAltDeg;
            foreach (double tNew in Syzygies(jd0 - 1.0, jd1 + 1.0, 0.0, 0.0))
            {
                // Quick reject: geocentric separation at conjunction; parallax plus both radii stay under ~1.6 degrees.
                if (GeocentricSolarSeparation(tNew) > 1.75 * D2R) continue;

                // The run of 2-min samples with the discs overlapping (one per new Moon).
                double a = tNew - 0.3, b = tNew + 0.3;
                double start = double.NaN, end = double.NaN;
                double prevT = a, prevF = overlap(a);
                for (double t = a + step; t <= b + 1e-9; t += step)
                {
                    double f = overlap(t);
                    if (prevF >= 0 && f < 0 && double.IsNaN(start)) start = Bisect(overlap, prevT, t);
                    if (prevF < 0 && f >= 0 && !double.IsNaN(start)) { end = Bisect(overlap, prevT, t); break; }
                    prevT = t; prevF = f;
                }
                if (double.IsNaN(start) || double.IsNaN(end)) continue;

                // Clip to the Sun above the horizon: first and last visible moments.
                double vs = double.NaN, ve = double.NaN;
                bool prevUp = sunUp(start) > 0;
                if (prevUp) { vs = start; ve = start; }
                double pt = start;
                for (double t = Math.Min(start + step, end); ; t = Math.Min(t + step, end))
                {
                    bool up = sunUp(t) > 0;
                    if (up && !prevUp)
                    {
                        double rise = Bisect(sunUp, pt, t);
                        if (double.IsNaN(vs)) vs = rise;
                    }
                    if (!up && prevUp) ve = Bisect(sunUp, pt, t);
                    if (up) ve = t;
                    prevUp = up; pt = t;
                    if (t >= end) break;
                }
                if (double.IsNaN(vs) || double.IsNaN(ve) || ve <= vs) continue;
                if (vs < jd0 || vs >= jd1) continue;

                double tMax = GoldenMin(t => Solar(t, loc).Sep, vs, ve);
                var m = Solar(tMax, loc);
                double mag = (m.Ss + m.Sm - m.Sep) / (2 * m.Ss);
                if (mag <= 0) continue;
                EclipseKind kind = m.Sep <= m.Sm - m.Ss ? EclipseKind.SolarTotal
                    : m.Sep <= m.Ss - m.Sm ? EclipseKind.SolarAnnular
                    : EclipseKind.SolarPartial;
                list.Add(new EclipseEvent(kind, vs, tMax, ve, mag));
            }
            return list;
        }

        /// <summary>
        /// Fraction of the Sun's disc area covered by the Moon from loc, 0-1: the discs as the sky draws them
        /// (SolarDiscsAt: topocentric centres, each refracted by its own altitude), so near the horizon, where the Moon's
        /// lower centre is lifted a little more than the Sun's, the drawn bite and this share (the Sun-safety rule, the
        /// light, the corona) still agree to the last hairline. Pure geometry: does not check that the Sun is up.
        /// </summary>
        public static double SolarObscuration(double jdUt, Location loc) => SolarDiscsAt(jdUt, loc).Obscuration;

        /// <summary>
        /// The Sun's and the Moon's discs on the sky from loc at jdUt, as drawn: centres from Topocentric.SunMoon, each
        /// refracted by its own altitude (SkyModel's Sun and Moon), radii the true angular radii (radians).
        /// </summary>
        public static SolarDiscs SolarDiscsAt(double jdUt, Location loc)
        {
            var v = Topocentric.SunMoon(jdUt, loc);
            var hs = Topocentric.ToHorizontal(v.Sun, v);
            var hm = Topocentric.ToHorizontal(v.Moon, v);
            var us = Coords.ToVector(new Horizontal(hs.AltDeg + Coords.RefractionDeg(hs.AltDeg), hs.AzDeg));
            var um = Coords.ToVector(new Horizontal(hm.AltDeg + Coords.RefractionDeg(hm.AltDeg), hm.AzDeg));
            double ss = SunEphemeris.AngularDiameterArcsec(v.Sun.Length / AuKm) / 2 * AsecToRad;
            double sm = Math.Asin(MoonRadiusKm / v.Moon.Length);
            return new SolarDiscs(Angle(us, um), ss, sm);
        }

        /// <summary>Covered share of a disc of radius a by a disc of radius b, centres c apart (radians).</summary>
        public static double Overlap(double a, double b, double c)
        {
            if (c >= a + b) return 0.0;
            if (c <= Math.Abs(b - a)) return b >= a ? 1.0 : (b * b) / (a * a);
            double ca = Math.Max(-1.0, Math.Min(1.0, (c * c + a * a - b * b) / (2 * c * a)));
            double cb = Math.Max(-1.0, Math.Min(1.0, (c * c + b * b - a * a) / (2 * c * b)));
            double k = (-c + a + b) * (c + a - b) * (c - a + b) * (c + a + b);
            double area = a * a * Math.Acos(ca) + b * b * Math.Acos(cb) - 0.5 * Math.Sqrt(Math.Max(0.0, k));
            // Discs only overlapping: some of the Sun shows, so never a rounded-up 1 (that means totality).
            return Math.Min(Clamp01(area / (Math.PI * a * a)), OneBelow);
        }

        /// <summary>The largest double below 1.</summary>
        private const double OneBelow = 1.0 - 1.0 / 9007199254740992.0;

        private readonly struct SolarGeom
        {
            public readonly double Sep, Ss, Sm, SunAltDeg; // radians (topocentric), then the Sun's apparent altitude
            public SolarGeom(double sep, double ss, double sm, double sunAltDeg) { Sep = sep; Ss = ss; Sm = sm; SunAltDeg = sunAltDeg; }
        }

        private static SolarGeom Solar(double jdUt, Location loc)
        {
            var v = Topocentric.SunMoon(jdUt, loc); // the sky's own geometry (SkyModel draws the same vectors)
            double sDist = v.Sun.Length, mDist = v.Moon.Length;
            double ss = SunEphemeris.AngularDiameterArcsec(sDist / AuKm) / 2 * AsecToRad;
            double sm = Math.Asin(MoonRadiusKm / mDist);
            double alt = Math.Asin(Math.Max(-1.0, Math.Min(1.0, v.Sun.Dot(v.Zenith) / sDist))) * R2D;
            alt += Coords.RefractionDeg(alt);
            return new SolarGeom(Angle(v.Sun, v.Moon), ss, sm, alt);
        }

        private static double GeocentricSolarSeparation(double jdUt)
        {
            double jdTT = AstroTime.TT(jdUt);
            double omega = (125.04 - 1934.136 * AstroTime.CenturiesSinceJ2000(jdTT)) * D2R;
            var sun = SunEphemeris.Geocentric(jdTT);
            var moon = MoonEphemeris.Geocentric(jdTT);
            return Angle(Unit(sun.LonDeg, 0.0), Unit(moon.LonDeg - 0.00478 * Math.Sin(omega), moon.LatDeg));
        }

        // ---------- Shared ----------

        /// <summary>
        /// Times (JD UT) when the Moon's longitude minus the Sun's equals targetDeg (0 = new, 180 = full), one per
        /// lunation, in [jd0, jd1); phaseOffset 0 or 0.5 picks the mean phase to start from (Meeus 49.1).
        /// </summary>
        private static IEnumerable<double> Syzygies(double jd0, double jd1, double phaseOffset, double targetDeg)
        {
            double k = Math.Floor((jd0 - NewMoonEpochJde) / SynodicMonth) - 1 + phaseOffset;
            for (; ; k += 1.0)
            {
                double t = NewMoonEpochJde + SynodicMonth * k; // mean phase (TT); a start for the iteration
                for (int i = 0; i < 8; i++)
                {
                    double jdTT = AstroTime.TT(t);
                    double el = MoonEphemeris.Geocentric(jdTT).LonDeg - SunEphemeris.Geocentric(jdTT).LonDeg - targetDeg;
                    el = Coords.Norm360(el + 180.0) - 180.0;
                    t -= el / 12.190749; // mean synodic rate, degrees/day
                    if (Math.Abs(el) < 1e-6) break;
                }
                if (t >= jd1) yield break;
                if (t >= jd0) yield return t;
            }
        }

        // Root of f between a and b; without a sign change there, the end nearer a zero.
        private static double Bisect(Func<double, double> f, double a, double b)
        {
            double fa = f(a), fb = f(b);
            if (fa == 0) return a;
            if (fb == 0) return b;
            if (Math.Sign(fa) == Math.Sign(fb)) return Math.Abs(fa) < Math.Abs(fb) ? a : b;
            for (int i = 0; i < 60 && b - a > 1e-7; i++) // 1e-7 day = 9 ms
            {
                double c = 0.5 * (a + b), fc = f(c);
                if (Math.Sign(fc) == Math.Sign(fa)) { a = c; fa = fc; } else { b = c; }
            }
            return 0.5 * (a + b);
        }

        // Minimum of a unimodal f on [a, b] (golden section); an end if f is monotonic there.
        private static double GoldenMin(Func<double, double> f, double a, double b)
        {
            const double g = 0.6180339887498949;
            double c = b - g * (b - a), d = a + g * (b - a);
            double fc = f(c), fd = f(d);
            while (b - a > 1e-6) // 0.09 s
            {
                if (fc < fd) { b = d; d = c; fd = fc; c = b - g * (b - a); fc = f(c); }
                else { a = c; c = d; fc = fd; d = a + g * (b - a); fd = f(d); }
            }
            return 0.5 * (a + b);
        }

        private static Vec3d Unit(double lonDeg, double latDeg)
        {
            double l = lonDeg * D2R, b = latDeg * D2R;
            return new Vec3d(Math.Cos(b) * Math.Cos(l), Math.Cos(b) * Math.Sin(l), Math.Sin(b));
        }

        // Angle between two vectors, stable for small angles.
        private static double Angle(Vec3d a, Vec3d b)
        {
            double cx = a.Y * b.Z - a.Z * b.Y, cy = a.Z * b.X - a.X * b.Z, cz = a.X * b.Y - a.Y * b.X;
            return Math.Atan2(Math.Sqrt(cx * cx + cy * cy + cz * cz), a.Dot(b));
        }

        private static Vec3d EclToEq(Vec3d v, double eps) =>
            new Vec3d(v.X, v.Y * Math.Cos(eps) - v.Z * Math.Sin(eps), v.Y * Math.Sin(eps) + v.Z * Math.Cos(eps));

        private static double Clamp01(double v) => v < 0 ? 0 : (v > 1 ? 1 : v);
    }
}
