using System;
using System.Collections.Generic;
using System.Linq;

namespace StarDiscovery.Core
{
    /// <summary>Telescope null = naked eye.</summary>
    public sealed class GearState
    {
        public TelescopeSpec Telescope { get; set; }
        public EyepieceSpec Eyepiece { get; set; }
        public bool SolarFilter { get; set; }
    }

    public sealed class SketchStar
    {
        /// <summary>Offset on the sky from the observed body, east positive (RA offset times cos Dec).</summary>
        public double DxDeg { get; set; }
        /// <summary>Declination offset, north positive.</summary>
        public double DyDeg { get; set; }
        public double Mag { get; set; }
    }

    public sealed class Observation
    {
        public double JdUt { get; set; }
        public string LocationId { get; set; }
        public string TelescopeId { get; set; }
        public string EyepieceId { get; set; }
        public double Magnification { get; set; }
        public bool SolarFilter { get; set; }
        public Equatorial TruePosition { get; set; }
        public double AltDeg { get; set; }
        public double ColorBV { get; set; }
        /// <summary>The body's magnitude in the snapshot when it was logged (null in an old save).</summary>
        public double? Magnitude { get; set; }
        public BodyType BodyType { get; set; }
        public VisibleShape TrueShape { get; set; }
        public bool TrueTwinkles { get; set; }
        /// <summary>
        /// Diameter of the body's disc as drawn on screen when it was logged, pixels (0 = naked eye or an old save).
        /// </summary>
        public double RenderedDiscPx { get; set; }
        public ColorClue? JudgedColor { get; set; }
        public TwinkleClue? JudgedTwinkle { get; set; }
        public ShapeSeen? JudgedShape { get; set; }
        public List<SketchStar> Sketch { get; set; } = new List<SketchStar>();
        /// <summary>File name of the picture taken with this look; null in an old save.</summary>
        public string SnapshotFile { get; set; }
    }

    public static class ObservationFactory
    {
        private const double SketchRadiusDeg = 5.0;

        public static Observation Create(SkySnapshot s, SkyBody b, GearState g)
        {
            if (s == null) throw new ArgumentNullException(nameof(s));
            if (b == null) throw new ArgumentNullException(nameof(b));
            if (g == null) throw new ArgumentNullException(nameof(g));
            if (g.Telescope != null && g.Eyepiece == null) throw new ArgumentException("A telescope needs an eyepiece.");
            var scope = g.Telescope;
            double mag = scope != null ? Optics.Magnification(scope, g.Eyepiece) : 1.0;
            double aperture = scope != null ? scope.ApertureMm : Optics.EyePupilMm;
            double seeing = scope != null ? s.Location.SeeingArcsec : 0.0;

            double nelm = s.EffectiveNelm - Optics.GlarePenalty(s.Location, b.Horizontal);
            double limMag = scope != null ? Optics.FilteredLimit(Optics.LimitingMagnitude(nelm, aperture), g.SolarFilter) : nelm;

            var o = new Observation
            {
                JdUt = s.JdUt,
                LocationId = s.Location.Id,
                TelescopeId = scope?.Id,
                EyepieceId = scope != null ? g.Eyepiece.Id : null,
                Magnification = mag,
                SolarFilter = g.SolarFilter,
                TruePosition = b.Position,
                AltDeg = b.Horizontal.AltDeg,
                ColorBV = b.ColorBV,
                Magnitude = b.Magnitude,
                BodyType = b.Type,
                TrueShape = Optics.Shape(b.AngularDiameterArcsec, mag, aperture, seeing),
                TrueTwinkles = Optics.Twinkles(b.Type, b.Horizontal.AltDeg),
            };

            double cosDec = Math.Cos(b.Position.DecDeg * Math.PI / 180.0);
            foreach (var star in SkyQuery.VisibleWithin(s, b.Horizontal, SketchRadiusDeg, limMag))
            {
                if (star.Id == b.Id) continue;
                double dRa = star.Position.RaDeg - b.Position.RaDeg;
                while (dRa > 180.0) dRa -= 360.0;
                while (dRa < -180.0) dRa += 360.0;
                o.Sketch.Add(new SketchStar { DxDeg = dRa * cosDec, DyDeg = star.Position.DecDeg - b.Position.DecDeg, Mag = star.Magnitude });
            }
            return o;
        }
    }
}
