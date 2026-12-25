using System;

namespace StarDiscovery.Core
{
    public static class Optics
    {
        public const double EyePupilMm = 7.0;
        /// <summary>What the white-light solar filter lets through (about 1/250).</summary>
        public const double SolarFilterTransmission = 0.004;
        /// <summary>Magnitudes the solar filter takes off everything: 2.5 log10(1 / transmission), about 6.</summary>
        public static readonly double SolarFilterDimMag = 2.5 * Math.Log10(1.0 / SolarFilterTransmission);

        public static double Magnification(TelescopeSpec scope, EyepieceSpec eyepiece) =>
            scope.FocalLengthMm / eyepiece.FocalLengthMm;

        public static double TrueFovDeg(TelescopeSpec scope, EyepieceSpec eyepiece) =>
            eyepiece.ApparentFovDeg / Magnification(scope, eyepiece);

        public static double LimitingMagnitude(double nelm, double apertureMm)
        {
            if (apertureMm <= EyePupilMm) return nelm;
            return nelm + 5.0 * Math.Log10(apertureMm / EyePupilMm);
        }

        /// <summary>The limit through the telescope with the solar filter on or off.</summary>
        public static double FilteredLimit(double limitMag, bool solarFilter) =>
            solarFilter ? limitMag - SolarFilterDimMag : limitMag;

        /// <summary>Dawes limit in arcseconds.</summary>
        public static double DawesArcsec(double apertureMm) => 116.0 / apertureMm;

        public static VisibleShape Shape(double angDiamArcsec, double magnification, double apertureMm, double seeingArcsec)
        {
            double apparentArcmin = angDiamArcsec * magnification / 60.0;
            if (apparentArcmin >= 20.0) return VisibleShape.LargeDisc;
            if (apparentArcmin >= 1.0 && angDiamArcsec > Math.Max(DawesArcsec(apertureMm), seeingArcsec))
                return VisibleShape.SmallDisc;
            return VisibleShape.Point;
        }

        /// <summary>
        /// Naked-eye limit from the Sun's altitude and the Moon. Eclipses are inputs: sunObscuration (share of the Sun's
        /// disc covered, Eclipses.SolarObscuration) darkens the daytime sky by EclipseLight.DayDimMag, up to
        /// EclipseLight.TotalityNelm in totality; moonLight (Eclipses.LunarLight, 1 = no eclipse) scales the
        /// moonlight term, so a totally eclipsed Moon no longer hides the faint stars.
        /// </summary>
        public static double EffectiveNelm(double baseNelm, double sunAltDeg, double moonAltDeg, double moonIllum,
            double sunObscuration = 0.0, double moonLight = 1.0)
        {
            double nelm;
            if (sunAltDeg >= -0.833) nelm = -4.0 + EclipseLight.DayDimMag(sunObscuration);
            else if (sunAltDeg >= -6.0) nelm = 2.0;
            else if (sunAltDeg >= -12.0) nelm = Math.Min(baseNelm, 4.5);
            else if (sunAltDeg >= -18.0) nelm = baseNelm - 0.3;
            else nelm = baseNelm;

            if (moonAltDeg > 0) nelm -= 1.0 * moonIllum * Math.Max(0.0, Math.Min(1.0, moonLight));

            return Math.Min(nelm, baseNelm);
        }

        /// <summary>Streetlight glare: applies when aiming low (alt below 40) within 20 degrees of a streetlight azimuth.</summary>
        public static double GlarePenalty(Location loc, Horizontal aim)
        {
            if (aim.AltDeg >= 40.0 || loc.StreetlightAzDeg == null) return 0.0;
            foreach (double lightAz in loc.StreetlightAzDeg)
            {
                double diff = Math.Abs(Coords.Norm360(aim.AzDeg - lightAz));
                if (diff > 180.0) diff = 360.0 - diff;
                if (diff <= 20.0) return loc.GlarePenalty;
            }
            return 0.0;
        }

        /// <summary>
        /// Only point sources twinkle: stars always, planets when low (below 15 degrees). The Sun and Moon are big
        /// discs and never twinkle.
        /// </summary>
        public static bool Twinkles(BodyType type, double altDeg) =>
            type == BodyType.Star || (type == BodyType.Planet && altDeg < 15.0);
    }
}
