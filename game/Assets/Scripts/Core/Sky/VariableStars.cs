using System;
using System.Collections.Generic;

namespace StarDiscovery.Core
{
    /// <summary>
    /// A star whose brightness changes on a known schedule. Only eclipsing binaries with a primary eclipse are modelled:
    /// a cosine dip of the catalogue magnitude, centred on each primary minimum.
    /// </summary>
    public sealed class VariableStar
    {
        public int Hr { get; set; }
        public string BodyId => "hr:" + Hr;
        public double RaDeg { get; set; }
        public double DecDeg { get; set; }
        /// <summary>A primary minimum, heliocentric Julian date.</summary>
        public double EpochHjd { get; set; }
        public double PeriodDays { get; set; }
        public double MaxMag { get; set; }
        public double MinMag { get; set; }
        /// <summary>Duration of the eclipse, days (first to last contact).</summary>
        public double EclipseDays { get; set; }
        public string Source { get; set; }
    }

    public static class VariableStars
    {
        /// <summary>Light travel time across one astronomical unit, days (499.004784 s).</summary>
        private const double LightDaysPerAu = 0.0057755183;

        /// <summary>
        /// Algol (beta Persei, HR 936), EA/SD. Elements are the GCVS 5.1 row for VarName "bet Per" (CDS/VizieR B/gcvs,
        /// table gcvs_cat, queried on the CfA VizieR mirror: asu-tsv?-source=B/gcvs/gcvs_cat&amp;-c=Algol&amp;-c.rs=5&amp;-out.all=1).
        /// </summary>
        public static readonly VariableStar Algol = new VariableStar
        {
            Hr = 936,
            RaDeg = 47.04208,   // bsc5.csv row 936
            DecDeg = 40.95556,  // bsc5.csv row 936
            // GCVS field Epoch (G5: minimum light for eclipsing variables) = 45641.51350, stored without the leading 24: JD 2445641.51350.
            EpochHjd = 2400000.0 + 45641.51350,
            // GCVS field Period = 2.8673043000 d.
            PeriodDays = 2.8673043,
            // GCVS field magMax = 2.120 (V).
            MaxMag = 2.12,
            // GCVS field Min1 = 3.390 (V, flt "V").
            MinMag = 3.39,
            // GCVS field M-m/D = 14 (% of the period, G6: duration of the eclipse): 14 / 100 * 2.8673043 d = 0.40 d (9.6 h).
            EclipseDays = 14.0 / 100.0 * 2.8673043,
            Source = "GCVS, CDS/VizieR B/gcvs: Samus N.N., Kazarovets E.V., Durlevich O.V., Kireeva N.N., Pastukhova E.N., Astron. Zh. 94, 87 (2017), 2017ARep...61...80S",
        };

        public static readonly IReadOnlyList<VariableStar> All = new[] { Algol };

        public static VariableStar Find(int hr)
        {
            for (int i = 0; i < All.Count; i++) if (All[i].Hr == hr) return All[i];
            return null;
        }

        /// <summary>HJD minus JD for the star at jdUt, days: the Earth's offset from the Sun towards the star, over c.</summary>
        public static double LightTimeDays(VariableStar v, double jdUt)
        {
            var earth = PlanetEphemeris.EarthHeliocentricJ2000(AstroTime.TT(jdUt)); // J2000 ecliptic, AU
            double ra = v.RaDeg * Math.PI / 180.0, dec = v.DecDeg * Math.PI / 180.0;
            double x = Math.Cos(dec) * Math.Cos(ra), y = Math.Cos(dec) * Math.Sin(ra), z = Math.Sin(dec);
            double eps = Coords.J2000ObliquityDeg * Math.PI / 180.0;
            double ye = y * Math.Cos(eps) + z * Math.Sin(eps);
            double ze = -y * Math.Sin(eps) + z * Math.Cos(eps);
            return LightDaysPerAu * (earth.X * x + earth.Y * ye + earth.Z * ze);
        }

        /// <summary>The star's magnitude at jdUt; baseMag (the catalogue value) outside an eclipse.</summary>
        public static double Magnitude(VariableStar v, double baseMag, double jdUt)
        {
            double hjd = jdUt + LightTimeDays(v, jdUt);
            double phase = hjd - v.EpochHjd;
            double dt = phase - Math.Round(phase / v.PeriodDays) * v.PeriodDays;
            double x = dt / (v.EclipseDays / 2.0);
            if (Math.Abs(x) >= 1.0) return baseMag;
            return baseMag + (v.MinMag - v.MaxMag) * (1.0 + Math.Cos(Math.PI * x)) / 2.0;
        }

        /// <summary>The mid-eclipse JD (UT) at or after jdUt.</summary>
        public static double NextMinimum(VariableStar v, double jdUt)
        {
            double k = Math.Ceiling((jdUt + LightTimeDays(v, jdUt) - v.EpochHjd) / v.PeriodDays);
            double jd = MinimumJd(v, k);
            while (jd < jdUt) jd = MinimumJd(v, ++k);
            while (MinimumJd(v, k - 1) >= jdUt) k--; // guards the other side of the light-time shift
            return MinimumJd(v, k);
        }

        /// <summary>Mid-eclipse JDs (UT) with jd0 &lt;= jd &lt; jd1, in order.</summary>
        public static List<double> MinimaBetween(VariableStar v, double jd0, double jd1)
        {
            var list = new List<double>();
            for (double m = NextMinimum(v, jd0); m < jd1; m = NextMinimum(v, m + v.PeriodDays * 0.5)) list.Add(m);
            return list;
        }

        // JD (UT) of the k-th minimum: HJD = epoch + k P, back to JD by the light time (it varies by seconds per day, so iterate).
        private static double MinimumJd(VariableStar v, double k)
        {
            double hjd = v.EpochHjd + k * v.PeriodDays;
            double jd = hjd;
            for (int i = 0; i < 3; i++) jd = hjd - LightTimeDays(v, jd);
            return jd;
        }
    }
}
