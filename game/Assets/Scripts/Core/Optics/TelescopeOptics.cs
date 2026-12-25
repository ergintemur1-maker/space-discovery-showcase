using System;

namespace StarDiscovery.Core
{
    public enum ImageOrientation { Upright, Mirrored, Rotated180 }

    public static class TelescopeOptics
    {
        public const double InFocusTolerance = 0.08;
        /// <summary>A new eyepiece starts a little out of focus (soft, detail still there): The designer's playtest 2026-11-25.</summary>
        public const double InitialDefocus = 0.15;

        public static ImageOrientation Orientation(TelescopeSpec s, bool finder)
        {
            if (finder) return ImageOrientation.Rotated180;
            if (s.Design == OpticalDesign.Refractor && s.HasDiagonal) return ImageOrientation.Mirrored;
            return ImageOrientation.Rotated180;
        }

        /// <summary>Radius of the first dark Airy ring (arcsec) at 550 nm.</summary>
        public static double AiryRadiusArcsec(double apertureMm) => 138.4 / apertureMm;

        public static double ChromaticIndex(TelescopeSpec s)
        {
            if (s.Design == OpticalDesign.Newtonian) return double.PositiveInfinity;
            return (s.FocalLengthMm / s.ApertureMm) / (s.ApertureMm / 25.4);
        }

        public static double FringeStrength(TelescopeSpec s)
        {
            if (s.Design == OpticalDesign.Newtonian) return 0;
            double ci = ChromaticIndex(s);
            if (ci >= 7) return 0.05;
            if (ci <= 2) return 1.0;
            return 1.0 + (ci - 2) / 5.0 * (0.05 - 1.0);
        }

        public static double MaxUsefulMagnification(double apertureMm) => 2 * apertureMm;

        /// <summary>
        /// Blur diameter in arcsec on the sky; full defocus (1.0) is 240 arcmin apparent (the initial 0.15 is 36 arcmin):
        /// a star well out of focus is an obvious soft disc, as in a real eyepiece.
        /// </summary>
        public static double DefocusBlurArcsec(double focusPos, double magnification) =>
            Math.Abs(focusPos) * 14400.0 / magnification;

        public static bool InFocus(double focusPos) => Math.Abs(focusPos) <= InFocusTolerance;

        public static string FocusKey(string telescopeId, string eyepieceIdOrFinder) => telescopeId + ":" + eyepieceIdOrFinder;

        /// <summary>Stored focus position for key; a missing key (never focused) is InitialDefocus.</summary>
        public static double GetFocus(PlayerProgress p, string key) =>
            p?.Focus != null && key != null && p.Focus.TryGetValue(key, out var v) ? v : InitialDefocus;
    }
}
