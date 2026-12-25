using System;

namespace StarDiscovery.Core
{
    /// <summary>
    /// Sky surface brightness (V mag per square arcsecond, what a Sky Quality Meter reads) from the naked-eye limiting
    /// magnitude, and what a telescope does to it.
    /// NELM = 7.93 - 5 log10(10^(4.316 - SQM / 5) + 1): the NELM / SQM relation of Unihedron's sky-brightness
    /// calculator (http://www.unihedron.com/projects/darksky/NELM2BCalc.html), here inverted. NELM 6.4 gives 21.5
    /// (a dark rural site), NELM 3.0 gives 16.9 (a city centre). The relation has a ceiling at NELM 7.93.
    /// </summary>
    public static class SkyBrightness
    {
        public const double NelmCeiling = 7.93;
        /// <summary>NELM is held below the ceiling (7.8, about SQM 22.7) so the inverse stays finite.</summary>
        public const double MaxNelm = 7.8;

        public static double NelmFromSqm(double sqm) => NelmCeiling - 5.0 * Math.Log10(Math.Pow(10.0, 4.316 - sqm / 5.0) + 1.0);

        public static double SqmFromNelm(double nelm)
        {
            nelm = Math.Min(nelm, MaxNelm);
            double t = Math.Pow(10.0, (NelmCeiling - nelm) / 5.0) - 1.0;
            return 5.0 * (4.316 - Math.Log10(t));
        }

        /// <summary>
        /// Magnitudes an extended object (sky, Milky Way) dims per unit area through a telescope: the image is spread
        /// over magnification^2 the area while the aperture gathers (aperture / pupil)^2 more light, so the surface
        /// brightness drops by (exit pupil / eye pupil)^2 once the exit pupil (aperture / magnification) is smaller than
        /// the eye's 7 mm. Never brighter than the naked eye (transmission losses ignored).
        /// </summary>
        public static double TelescopeDimMag(double apertureMm, double magnification)
        {
            if (magnification <= 0) return 0.0;
            double exitPupil = apertureMm / magnification;
            if (exitPupil >= Optics.EyePupilMm) return 0.0;
            return 5.0 * Math.Log10(Optics.EyePupilMm / exitPupil);
        }
    }
}
