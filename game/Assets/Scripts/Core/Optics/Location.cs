using System;

namespace StarDiscovery.Core
{
    public sealed class Location
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Country { get; set; }
        public double LatDeg { get; set; }
        public double LonDegEast { get; set; }
        public double UtcOffsetHours { get; set; }
        public double BaseNelm { get; set; }
        public double SeeingArcsec { get; set; }

        /// <summary>36 values, azimuth 0, 10, ..., 350 degrees.</summary>
        public double[] HorizonMaskDeg { get; set; }
        public double[] StreetlightAzDeg { get; set; }
        public double GlarePenalty { get; set; }

        /// <summary>V extinction coefficient, magnitudes per airmass (see Extinction). 0 = none.</summary>
        public double ExtinctionV { get; set; }
        /// <summary>Reddening k_B - k_V: B - V added per airmass above the zenith's (render only). 0 = none.</summary>
        public double ReddeningBV { get; set; }
        /// <summary>Artificial sky glow: shape of the light domes (see SkyGlow). Null = a uniform glow.</summary>
        public SkyGlowSpec SkyGlow { get; set; }
        /// <summary>Where the 3D telescope stands, seen from the eye. Null = no telescope model at this location.</summary>
        public ScopeStand ScopeStand { get; set; }

        /// <summary>Local clock time (fixed UTC offset, no DST) to Julian Day UT.</summary>
        public double LocalToJdUt(DateTime localTime) =>
            AstroTime.JulianDay(DateTime.SpecifyKind(localTime.AddHours(-UtcOffsetHours), DateTimeKind.Utc));

        /// <summary>Inverse of LocalToJdUt; the result has Kind Unspecified.</summary>
        public DateTime JdUtToLocal(double jdUt) =>
            DateTime.SpecifyKind(AstroTime.ToDateTimeUtc(jdUt).AddHours(UtcOffsetHours), DateTimeKind.Unspecified);

        /// <summary>Linear interpolation between mask entries; wraps 350 back to 0.</summary>
        public double MaskAltAt(double azDeg)
        {
            if (HorizonMaskDeg == null || HorizonMaskDeg.Length == 0) return 0.0;
            int n = HorizonMaskDeg.Length;
            double pos = Coords.Norm360(azDeg) / 360.0 * n;
            int i = (int)Math.Floor(pos);
            if (i >= n) i = n - 1;
            double frac = pos - i;
            double a = HorizonMaskDeg[i];
            double b = HorizonMaskDeg[(i + 1) % n];
            return a + (b - a) * frac;
        }
    }

    /// <summary>
    /// The telescope's spot: the tripod's centre on the ground, AzDeg (from North through East) and DistM (horizontal)
    /// from the player's eye. Content puts it 35 deg left of the default view (az 180), 1 m away.
    /// </summary>
    public sealed class ScopeStand
    {
        public double AzDeg { get; set; }
        public double DistM { get; set; }

        /// <summary>Horizontal offset from the eye, metres (east, north).</summary>
        public (double east, double north) OffsetEastNorth()
        {
            double a = AzDeg * Math.PI / 180.0;
            return (Math.Sin(a) * DistM, Math.Cos(a) * DistM);
        }
    }

    /// <summary>One light dome: a town's glow on the horizon.</summary>
    public sealed class LightDome
    {
        /// <summary>Azimuth of the glow's centre, degrees from North through East.</summary>
        public double AzDeg { get; set; }
        /// <summary>Brightness at the horizon under the dome, in units of the uniform glow at the zenith.</summary>
        public double Strength { get; set; }
        /// <summary>Gaussian half-width (1 sigma) in azimuth, degrees.</summary>
        public double WidthDeg { get; set; } = 30.0;
        /// <summary>Altitude over which the dome fades by 1/e, degrees.</summary>
        public double HeightDeg { get; set; } = 12.0;
        /// <summary>Where the numbers come from (not used by the game).</summary>
        public string Note { get; set; }
    }

    /// <summary>Artificial sky glow of a location (see SkyGlow for the model).</summary>
    public sealed class SkyGlowSpec
    {
        /// <summary>Uniform glow's brightness at the horizon relative to the zenith, minus 1 (0 = flat).</summary>
        public double HorizonRise { get; set; } = 2.0;
        /// <summary>Share of white LED light in the glow (the rest is orange sodium), 0-1 (render only).</summary>
        public double LedFraction { get; set; } = 0.3;
        public System.Collections.Generic.List<LightDome> Domes { get; set; } = new System.Collections.Generic.List<LightDome>();
        public string Note { get; set; }
    }
}
