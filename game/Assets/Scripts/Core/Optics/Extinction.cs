using System;

namespace StarDiscovery.Core
{
    /// <summary>
    /// Atmospheric extinction: how much a star, planet or the Moon dims and reddens near the horizon.
    /// Airmass X from the apparent altitude h by Kasten and Young (1989), X = 1 / (sin h + 0.50572 (h + 6.07995)^-1.6364)
    /// (h in degrees): 1 at the zenith, 2.0 at 30 degrees, 5.6 at 10 degrees, 38 at the horizon. It is good to the horizon,
    /// so no separate near-horizon formula (Pickering 2002 agrees within 1 % above 2 degrees).
    /// The catalogue V of every body is the top-of-atmosphere value and every naked-eye limit (NELM) is quoted at the
    /// zenith, which already includes one airmass of extinction, so the magnitude a body is seen at is
    /// V + k (X - 1), k = the location's V extinction coefficient (mag per airmass; content.json ExtinctionV).
    /// Reddening: blue light dims more (k_B - k_V, content.json ReddeningBV), so B - V grows by ReddeningBV (X - 1).
    /// The visibility rule (SkyQuery.IsVisible) and the StarField shader use the same numbers, so a star the rules call
    /// too faint near the horizon is also not drawn.
    /// </summary>
    public static class Extinction
    {
        /// <summary>Kasten-Young airmass for an apparent altitude (deg); altitudes below 0 are held at 0 (X = 38).</summary>
        public static double Airmass(double appAltDeg)
        {
            double h = Math.Max(0.0, Math.Min(90.0, appAltDeg));
            return 1.0 / (Math.Sin(h * Math.PI / 180.0) + 0.50572 * Math.Pow(h + 6.07995, -1.6364));
        }

        /// <summary>The formula's value at the zenith (0.99971); airmass relative to the zenith is X(h) - ZenithAirmass.</summary>
        public static readonly double ZenithAirmass = Airmass(90.0);

        /// <summary>Airmass above the zenith's, X(h) - X(90): 0 at the zenith.</summary>
        public static double ExcessAirmass(double appAltDeg) => Airmass(appAltDeg) - ZenithAirmass;

        /// <summary>Magnitudes added to a body at appAltDeg relative to the zenith: k (X - 1).</summary>
        public static double DeltaMag(double k, double appAltDeg) => k <= 0.0 ? 0.0 : k * ExcessAirmass(appAltDeg);

        /// <summary>The magnitude a body of catalogue magnitude mag is seen at, at appAltDeg from loc.</summary>
        public static double ApparentMag(double mag, double appAltDeg, Location loc) =>
            mag + DeltaMag(loc?.ExtinctionV ?? 0.0, appAltDeg);

        /// <summary>Extra B - V at appAltDeg from loc: ReddeningBV (X - 1).</summary>
        public static double Reddening(double appAltDeg, Location loc) =>
            (loc?.ReddeningBV ?? 0.0) <= 0.0 ? 0.0 : loc.ReddeningBV * ExcessAirmass(appAltDeg);
    }
}
