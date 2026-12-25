namespace StarDiscovery.Core
{
    public static class SunSafety
    {
        /// <summary>Extra clearance beyond the Sun's limb and the field edge, degrees.</summary>
        public const double MarginDeg = 0.05;
        /// <summary>Sun's angular radius used when the caller has none (it ranges 0.262-0.271 deg over the year).</summary>
        public const double DefaultSunRadiusDeg = 0.27;

        /// <summary>
        /// Viewing is safe with a certified solar filter, or when the whole solar disc is outside the field of view with a
        /// margin: separation > FOV/2 + sunRadius + MarginDeg.
        /// </summary>
        public static bool CanView(bool hasSolarFilter, double sepFromSunDeg, double fovDeg, double sunRadiusDeg) =>
            hasSolarFilter || sepFromSunDeg > fovDeg / 2.0 + sunRadiusDeg + MarginDeg;

        /// <summary>As above with the default solar radius (0.27 deg).</summary>
        public static bool CanView(bool hasSolarFilter, double sepFromSunDeg, double fovDeg) =>
            CanView(hasSolarFilter, sepFromSunDeg, fovDeg, DefaultSunRadiusDeg);

        /// <summary>
        /// The whole solar disc is behind the location's horizon mask (a roof, or the horizon itself): its top limb plus
        /// MarginDeg is below the mask everywhere across the disc's width (sampled every MaskStepDeg, so a gap between two
        /// roofs inside the disc lets the Sun through). Then no sunlight reaches the scope and it need not blank.
        /// </summary>
        public static bool BehindMask(Location loc, Horizontal sun, double sunRadiusDeg)
        {
            double top = sun.AltDeg + sunRadiusDeg + MarginDeg;
            if (top < 0.0) return true; // below the horizon
            double cosAlt = System.Math.Max(System.Math.Cos(sun.AltDeg * System.Math.PI / 180.0), 0.05);
            double half = (sunRadiusDeg + MarginDeg) / cosAlt;
            int n = (int)System.Math.Ceiling(2.0 * half / MaskStepDeg);
            for (int i = 0; i <= n; i++)
                if (loc.MaskAltAt(sun.AzDeg - half + 2.0 * half * i / n) <= top) return false;
            return true;
        }

        /// <summary>Azimuth step of BehindMask's samples across the disc (half the 0.1 degree mask spacing).</summary>
        public const double MaskStepDeg = 0.05;

        /// <summary>The telescope view is safe: filter on, Sun outside the field (CanView), or the Sun behind the mask.</summary>
        public static bool CanView(bool hasSolarFilter, double sepFromSunDeg, double fovDeg, double sunRadiusDeg, Location loc, Horizontal sun) =>
            CanView(hasSolarFilter, sepFromSunDeg, fovDeg, sunRadiusDeg) || BehindMask(loc, sun, sunRadiusDeg);

        /// <summary>
        /// As above, with a solar eclipse: in totality (obscuration 1, Eclipses.SolarObscuration) the Moon covers the whole
        /// photosphere and the corona may be viewed without a filter, only while totality lasts: the moment the Sun's
        /// limb returns (third contact) the rule above applies again.
        /// </summary>
        public static bool CanView(bool hasSolarFilter, double sepFromSunDeg, double fovDeg, double sunRadiusDeg, Location loc, Horizontal sun, double obscuration) =>
            obscuration >= 1.0 || CanView(hasSolarFilter, sepFromSunDeg, fovDeg, sunRadiusDeg, loc, sun);
    }
}
