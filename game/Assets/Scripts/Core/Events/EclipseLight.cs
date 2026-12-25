using System;

namespace StarDiscovery.Core
{
    /// <summary>
    /// What a solar eclipse does to daylight, from the share of the Sun's disc covered (Eclipses.SolarObscuration).
    /// The eye adapts, so a partial eclipse barely shows until about 80 %; the last per cent darkens fast, and in
    /// totality the sky is deep twilight (bright stars and planets out, a sunset glow all round the horizon).
    /// </summary>
    public static class EclipseLight
    {
        /// <summary>Limiting magnitude in totality (bright stars and planets only): Optics' daytime -4 plus 6.5.</summary>
        public const double TotalityNelm = 2.5;

        /// <summary>Daylight left in totality for the limit (10^-2.6, about 0.0025): DayDimMag 6.5, so the daytime -4 becomes 2.5.</summary>
        public static readonly double TotalityDaylight = Math.Pow(10.0, -0.4 * (TotalityNelm + 4.0));

        /// <summary>
        /// Magnitudes the daytime sky dims by: -2.5 log10 of the sunlight left (1 - obscuration), floored at
        /// TotalityDaylight. 0 without an eclipse, 1.75 at 80 %, 5 at 99 %, 6.5 in totality.
        /// </summary>
        public static double DayDimMag(double obscuration)
        {
            double left = Math.Max(TotalityDaylight, 1.0 - Math.Max(0.0, Math.Min(1.0, obscuration)));
            return -2.5 * Math.Log10(left);
        }

        // Sunlight left (log10) and the Sun altitude that gives the same light (degrees). Above 10 degrees the sky does
        // not change any more, so 20 % left (log -0.7) and more leaves the day as it is.
        private static readonly double[] LeftLog = { -0.7, -1.0, -1.52, -2.0, -3.0, -4.0 };
        private static readonly double[] LeftAlt = { 10.0, 6.0, 2.0, 0.0, -2.5, -4.5 };

        /// <summary>Equivalent Sun altitude in totality: deep civil twilight.</summary>
        public const double TotalityAltDeg = -6.0;

        /// <summary>
        /// The Sun altitude whose light the sky and the ground get during an eclipse: the real altitude, or lower once
        /// over ~80 % of the Sun is covered (6 deg at 90 %, 0 at 99 %, TotalityAltDeg in totality). Never higher than
        /// the real altitude; the real Sun's direction is unchanged.
        /// </summary>
        public static double LightAltitudeDeg(double sunAltDeg, double obscuration)
        {
            if (obscuration <= 0.0) return sunAltDeg;
            double eq;
            if (obscuration >= 1.0) eq = TotalityAltDeg;
            else
            {
                double l = Math.Log10(1.0 - obscuration);
                if (l >= LeftLog[0]) return sunAltDeg;
                eq = LeftAlt[LeftAlt.Length - 1];
                for (int i = 1; i < LeftLog.Length; i++)
                    if (l >= LeftLog[i])
                    {
                        double f = (l - LeftLog[i - 1]) / (LeftLog[i] - LeftLog[i - 1]);
                        eq = LeftAlt[i - 1] + f * (LeftAlt[i] - LeftAlt[i - 1]);
                        break;
                    }
            }
            return Math.Min(sunAltDeg, eq);
        }

        /// <summary>
        /// The Moon's light on the sky and its magnitude change in a lunar eclipse: -2.5 log10 LunarLight (0 outside
        /// eclipses, about +12 in mid-totality).
        /// </summary>
        public static double MoonDimMag(double moonLight) => -2.5 * Math.Log10(Math.Max(1e-9, Math.Min(1.0, moonLight)));
    }
}
