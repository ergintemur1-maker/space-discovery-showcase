using System.Collections.Generic;

namespace StarDiscovery.Core
{
    public sealed class SkyBody
    {
        public string Id;
        public BodyType Type;
        /// <summary>Equatorial position referred to the J2000 equinox (all bodies share this frame).</summary>
        public Equatorial Position;
        /// <summary>Apparent: refracted for every body, topocentric for the Sun and the Moon.</summary>
        public Horizontal Horizontal;
        public double Magnitude, ColorBV, AngularDiameterArcsec, IlluminatedFraction;
    }

    public sealed class SkySnapshot
    {
        public double JdUt;
        public Location Location;
        public IReadOnlyList<SkyBody> Bodies;
        public SkyBody Sun, Moon;
        public double EffectiveNelm;
        /// <summary>Share of the Sun's disc covered by the Moon (0 with the Sun down or no eclipse; 1 = totality).</summary>
        public double SunObscuration;
        /// <summary>The Moon's light as a fraction of the uneclipsed Moon (1 = no lunar eclipse).</summary>
        public double MoonLight = 1.0;
        /// <summary>Sun altitude whose light the sky and ground get (EclipseLight.LightAltitudeDeg; the Sun's own altitude without an eclipse).</summary>
        public double LightAltDeg => Sun != null ? EclipseLight.LightAltitudeDeg(Sun.Horizontal.AltDeg, SunObscuration) : 0.0;
    }
}
