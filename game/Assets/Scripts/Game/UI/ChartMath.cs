using System;
using System.Collections.Generic;
using System.Globalization;
using Newtonsoft.Json;
using StarDiscovery.Core;

namespace StarDiscovery.Game.UI
{
    /// <summary>
    /// Stereographic star-chart projection around a centre (J2000 RA/Dec), kept pure so EditMode tests can check it.
    /// Plane x = East, y = North, unit = one radian at the centre (r = 2 tan(c/2)). The view maps it to pixels with
    /// East on the LEFT (as on a sky chart) and North up. Because every point goes through the sphere there is no
    /// RA 0/360 seam: two endpoints either side of RA 0 land next to each other, never a chord across the chart.
    /// </summary>
    public sealed class ChartProjection
    {
        public const double MinFovDeg = 4.0;
        public const double MaxFovDeg = 120.0;
        /// <summary>Points farther than this from the centre are not drawn (the antipode blows up).</summary>
        public const double MaxAngleDeg = 100.0;

        private const double D2R = Math.PI / 180.0;
        private const double R2D = 180.0 / Math.PI;
        private static readonly double MinCos = Math.Cos(MaxAngleDeg * D2R);

        public double CentreRaDeg { get; private set; }
        public double CentreDecDeg { get; private set; }
        public double FovDeg { get; private set; } = 50.0;
        public double Width { get; set; } = 600.0;
        public double Height { get; set; } = 500.0;

        public ChartProjection(double raDeg, double decDeg, double fovDeg)
        {
            SetCentre(raDeg, decDeg);
            SetFov(fovDeg);
        }

        public void SetCentre(double raDeg, double decDeg)
        {
            CentreRaDeg = Coords.Norm360(raDeg);
            CentreDecDeg = Math.Max(-89.9, Math.Min(89.9, decDeg));
        }

        public void SetFov(double fovDeg) => FovDeg = Math.Max(MinFovDeg, Math.Min(MaxFovDeg, fovDeg));

        /// <summary>Pixels per plane unit: FovDeg spans the shorter side of the view.</summary>
        public double PxPerUnit => Math.Min(Width, Height) / 2.0 / (2.0 * Math.Tan(FovDeg * D2R / 4.0));

        /// <summary>Plane coordinates of a sky point; false when it is too far from the centre.</summary>
        public bool Project(double raDeg, double decDeg, out double x, out double y)
        {
            double d0 = CentreDecDeg * D2R, d = decDeg * D2R, dr = (raDeg - CentreRaDeg) * D2R;
            double cosC = Math.Sin(d0) * Math.Sin(d) + Math.Cos(d0) * Math.Cos(d) * Math.Cos(dr);
            if (cosC < MinCos) { x = y = 0; return false; }
            double k = 2.0 / (1.0 + cosC);
            x = k * Math.Cos(d) * Math.Sin(dr);
            y = k * (Math.Cos(d0) * Math.Sin(d) - Math.Sin(d0) * Math.Cos(d) * Math.Cos(dr));
            return true;
        }

        /// <summary>Screen pixels (origin top-left, East left, North up).</summary>
        public bool ToScreen(double raDeg, double decDeg, out double sx, out double sy)
        {
            if (!Project(raDeg, decDeg, out double x, out double y)) { sx = sy = 0; return false; }
            double s = PxPerUnit;
            sx = Width / 2.0 - x * s;
            sy = Height / 2.0 - y * s;
            return true;
        }

        public Equatorial FromScreen(double sx, double sy)
        {
            double s = PxPerUnit;
            return Unproject((Width / 2.0 - sx) / s, (Height / 2.0 - sy) / s);
        }

        /// <summary>Inverse of Project.</summary>
        public Equatorial Unproject(double x, double y)
        {
            double rho = Math.Sqrt(x * x + y * y);
            if (rho < 1e-12) return new Equatorial(CentreRaDeg, CentreDecDeg);
            double c = 2.0 * Math.Atan(rho / 2.0);
            double d0 = CentreDecDeg * D2R;
            double sinC = Math.Sin(c), cosC = Math.Cos(c);
            double dec = Math.Asin(Math.Max(-1.0, Math.Min(1.0, cosC * Math.Sin(d0) + y * sinC * Math.Cos(d0) / rho)));
            double ra = CentreRaDeg * D2R + Math.Atan2(x * sinC, rho * Math.Cos(d0) * cosC - y * Math.Sin(d0) * sinC);
            return new Equatorial(Coords.Norm360(ra * R2D), dec * R2D);
        }

        /// <summary>Moves the centre by a screen drag (the sky follows the pointer).</summary>
        public void Pan(double dxPx, double dyPx)
        {
            var c = FromScreen(Width / 2.0 - dxPx, Height / 2.0 - dyPx);
            SetCentre(c.RaDeg, c.DecDeg);
        }
    }

    /// <summary>Pure helpers for the star chart screen.</summary>
    public static class ChartMath
    {
        private const double D2R = Math.PI / 180.0;
        private const double R2D = 180.0 / Math.PI;

        // ---- RA/Dec grid ----

        /// <summary>Grid spacing for a chart field: 1 h and 10 degrees up to a 60 degree field, then 2 h and 20 degrees.</summary>
        public static void GridSteps(double fovDeg, out double raStepHours, out double decStepDeg)
        {
            bool wide = fovDeg > 60.0;
            raStepHours = wide ? 2.0 : 1.0;
            decStepDeg = wide ? 20.0 : 10.0;
        }

        /// <summary>"10h" (whole hours, 24h wraps to 0h).</summary>
        public static string RaGridLabel(double raHours)
        {
            int h = ((int)Math.Round(raHours) % 24 + 24) % 24;
            return h.ToString(CultureInfo.InvariantCulture) + "h";
        }

        /// <summary>"+20°", "−20°", "0°".</summary>
        public static string DecGridLabel(double decDeg)
        {
            int d = (int)Math.Round(decDeg);
            if (d == 0) return "0°";
            return (d > 0 ? "+" : UiText.Minus) + Math.Abs(d).ToString(CultureInfo.InvariantCulture) + "°";
        }

        public sealed class NamedStar
        {
            public string Name;
            public double RaDeg, DecDeg, Mag;
        }

        /// <summary>
        /// Stars that get a name on the chart: curated stars (BodyId "hr:N") whose name is in knownNames and that are
        /// bright enough for the chart. Everything else stays unlabelled.
        /// </summary>
        public static List<NamedStar> NamedStars(ContentDb content, StarCatalog catalog, ICollection<string> knownNames)
        {
            var list = new List<NamedStar>();
            foreach (var o in content.Data.Objects)
            {
                if (o.BodyId == null || !o.BodyId.StartsWith("hr:", StringComparison.Ordinal)) continue;
                if (!knownNames.Contains(o.Name)) continue;
                if (!int.TryParse(o.BodyId.Substring(3), NumberStyles.Integer, CultureInfo.InvariantCulture, out int hr)) continue;
                if (!catalog.TryGet(hr, out var s) || s.VMag > StarChart.ChartMagLimit) continue;
                list.Add(new NamedStar { Name = o.Name, RaDeg = s.RaDeg, DecDeg = s.DecDeg, Mag = s.VMag });
            }
            return list;
        }

        /// <summary>Radius in pixels of a star of this magnitude.</summary>
        public static float StarRadius(double mag)
        {
            double r = 0.9 + (6.0 - mag) * 0.62;
            return (float)Math.Max(0.9, Math.Min(5.0, r));
        }

        // ---- constellations.json ----

        public sealed class ConstellationLabel
        {
            public string Name { get; set; }
            public double Ra { get; set; }
            public double Dec { get; set; }
        }

        public sealed class ConstellationData
        {
            /// <summary>Polylines of [ra, dec] points, degrees J2000.</summary>
            public double[][][] Lines { get; set; } = new double[0][][];
            public ConstellationLabel[] Labels { get; set; } = new ConstellationLabel[0];

            public static ConstellationData Parse(string json) =>
                JsonConvert.DeserializeObject<ConstellationData>(json) ?? new ConstellationData();
        }

        /// <summary>
        /// Projects the segment a-b. False when either end is out of range. The great-circle midpoint must also project
        /// (and sit near the straight chord), so a segment that crosses RA 0 or reaches round the back never draws a
        /// chord across the chart.
        /// </summary>
        public static bool ProjectSegment(ChartProjection p, double ra1, double dec1, double ra2, double dec2,
            out double x1, out double y1, out double x2, out double y2)
        {
            x2 = y2 = 0;
            if (!p.ToScreen(ra1, dec1, out x1, out y1)) return false;
            if (!p.ToScreen(ra2, dec2, out x2, out y2)) return false;
            // Midpoint on the sphere (not the RA average, which breaks across RA 0/360).
            double a1 = ra1 * D2R, d1 = dec1 * D2R, a2 = ra2 * D2R, d2 = dec2 * D2R;
            double vx = Math.Cos(d1) * Math.Cos(a1) + Math.Cos(d2) * Math.Cos(a2);
            double vy = Math.Cos(d1) * Math.Sin(a1) + Math.Cos(d2) * Math.Sin(a2);
            double vz = Math.Sin(d1) + Math.Sin(d2);
            double len = Math.Sqrt(vx * vx + vy * vy + vz * vz);
            if (len < 1e-9) return false; // antipodal ends
            double mra = Math.Atan2(vy, vx) * R2D, mdec = Math.Asin(vz / len) * R2D;
            if (!p.ToScreen(mra, mdec, out double mx, out double my)) return false;
            // The projected midpoint should lie near the chord: if it is far off, the segment bends round the back.
            double cx = (x1 + x2) / 2.0, cy = (y1 + y2) / 2.0;
            double chord = Math.Sqrt((x2 - x1) * (x2 - x1) + (y2 - y1) * (y2 - y1));
            double off = Math.Sqrt((mx - cx) * (mx - cx) + (my - cy) * (my - cy));
            return off <= Math.Max(8.0, chord * 0.5);
        }
    }
}
