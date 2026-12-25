using System;
using System.Collections.Generic;
using StarDiscovery.Core;
using UnityEngine;

namespace StarDiscovery.Game.Sky
{
    /// <summary>
    /// Frame helpers for the sky renderers. Unity world axes: x = East, y = Up, z = North (same as Coords.ToVector).
    /// Star meshes are stored in "mesh equatorial" axes (x = eq.x, y = eq.z (pole), z = eq.y); the swap makes the
    /// J2000-to-horizontal map a proper rotation, so it fits in Transform.rotation.
    /// </summary>
    public static class SkyMath
    {
        private const double D2R = Math.PI / 180.0;

        private static double _liveJd = double.NaN;
        private static Location _liveLoc;
        private static List<SkyBody> _live;

        /// <summary>
        /// Sun, Moon and planets for the live clock (SkyModel.SolarSystem: same maths as the snapshot), cached for one
        /// (jdUt, location) so the naked-eye and telescope renderers share one evaluation per frame. The 0.25 s snapshot
        /// would step them visibly at telescope magnifications.
        /// </summary>
        public static IReadOnlyList<SkyBody> SolarSystemAt(double jdUt, Location loc)
        {
            if (_live == null || jdUt != _liveJd || !ReferenceEquals(loc, _liveLoc))
            {
                _live = SkyModel.SolarSystem(jdUt, loc);
                _liveJd = jdUt;
                _liveLoc = loc;
            }
            return _live;
        }

        /// <summary>J2000 RA/Dec to the mesh-local unit vector (see class note).</summary>
        public static Vector3 MeshVector(double raDeg, double decDeg)
        {
            double a = raDeg * D2R, d = decDeg * D2R, cd = Math.Cos(d);
            return new Vector3((float)(cd * Math.Cos(a)), (float)Math.Sin(d), (float)(cd * Math.Sin(a)));
        }

        /// <summary>
        /// Rotation taking mesh-local J2000 vectors to geometric (unrefracted) horizontal directions at jdUt:
        /// horizontal = M(lat) * Rz(-LST) * P(jdTT) * eqJ2000, the same chain SkyModel.At uses (Meeus 21.4 precession,
        /// mean sidereal time, no nutation).
        /// </summary>
        public static Quaternion HorizonRotation(double jdUt, Location loc)
        {
            var prec = new Precession.Matrix(AstroTime.TT(jdUt));
            double lst = AstroTime.LstDeg(jdUt, loc.LonDegEast) * D2R;
            double phi = loc.LatDeg * D2R;
            // Unity forward (local +z) = image of J2000 eq. y axis; Unity up (local +y) = image of the J2000 pole.
            Vector3 fwd = ToHorizontal(prec.ToDate(new Equatorial(90.0, 0.0)), lst, phi);
            Vector3 up = ToHorizontal(prec.ToDate(new Equatorial(0.0, 90.0)), lst, phi);
            return Quaternion.LookRotation(fwd, up);
        }

        // Equinox-of-date RA/Dec to the Unity horizontal unit vector at local sidereal time lst (radians), latitude phi.
        private static Vector3 ToHorizontal(Equatorial eqDate, double lst, double phi)
        {
            double a = eqDate.RaDeg * D2R - lst, d = eqDate.DecDeg * D2R, cd = Math.Cos(d);
            // Rz(-LST): x' toward the meridian on the equator, y' toward the east point (H = -90), z' toward the pole.
            double x = cd * Math.Cos(a), y = cd * Math.Sin(a), z = Math.Sin(d);
            double sp = Math.Sin(phi), cp = Math.Cos(phi);
            double east = y;
            double upC = cp * x + sp * z;
            double north = -sp * x + cp * z;
            return new Vector3((float)east, (float)upC, (float)north);
        }

        /// <summary>
        /// Saemundsson refraction (Meeus 16.4) applied to a true direction, exactly as Coords.RefractionDeg and the
        /// StarField shader do it (0 below -1 degree). Azimuth is kept.
        /// </summary>
        public static Vector3 Refract(Vector3 trueDir)
        {
            float alt = Mathf.Asin(Mathf.Clamp(trueDir.y, -1f, 1f)) * Mathf.Rad2Deg;
            float app = alt + RefractionDeg(alt);
            var h = new Vector2(trueDir.x, trueDir.z);
            float hl = h.magnitude;
            if (hl < 1e-6f) return trueDir;
            float ca = Mathf.Cos(app * Mathf.Deg2Rad);
            return new Vector3(h.x / hl * ca, Mathf.Sin(app * Mathf.Deg2Rad), h.y / hl * ca);
        }

        /// <summary>Coords.RefractionDeg (the one formula), in float for the renderers.</summary>
        public static float RefractionDeg(float trueAltDeg) => (float)Coords.RefractionDeg(trueAltDeg);

        public static Vector3 ToUnity(Horizontal h)
        {
            var v = Coords.ToVector(h);
            return new Vector3((float)v.X, (float)v.Y, (float)v.Z);
        }

        /// <summary>Unity direction to alt/az (az from North through East).</summary>
        public static Horizontal ToHorizontal(Vector3 dir)
        {
            dir.Normalize();
            double alt = Math.Asin(Mathf.Clamp(dir.y, -1f, 1f)) / D2R;
            double az = Coords.Norm360(Math.Atan2(dir.x, dir.z) / D2R);
            return new Horizontal(alt, az);
        }

        /// <summary>
        /// B-V colour index to an sRGB colour (max channel 1). Two published approximations chained:
        /// B-V to effective temperature from Ballesteros (2012), EPL 97, 34008, "New insights into black bodies",
        /// T = 4600 K (1/(0.92 BV + 1.7) + 1/(0.92 BV + 0.62)); temperature to RGB from Tanner Helland's blackbody fit,
        /// "How to Convert Temperature (K) to RGB" (tannerhelland.com, 2012), valid 1000-40000 K.
        /// </summary>
        public static Color BvToColor(double bv)
        {
            bv = Math.Max(-0.4, Math.Min(2.0, bv));
            double t = 4600.0 * (1.0 / (0.92 * bv + 1.7) + 1.0 / (0.92 * bv + 0.62));
            t = Math.Max(1000.0, Math.Min(40000.0, t)) / 100.0;
            double r, g, b;
            if (t <= 66.0)
            {
                r = 255.0;
                g = 99.4708025861 * Math.Log(t) - 161.1195681661;
                b = t <= 19.0 ? 0.0 : 138.5177312231 * Math.Log(t - 10.0) - 305.0447927307;
            }
            else
            {
                r = 329.698727446 * Math.Pow(t - 60.0, -0.1332047592);
                g = 288.1221695283 * Math.Pow(t - 60.0, -0.0755148492);
                b = 255.0;
            }
            r = Clamp255(r); g = Clamp255(g); b = Clamp255(b);
            double m = Math.Max(r, Math.Max(g, b));
            return new Color((float)(r / m), (float)(g / m), (float)(b / m), 1f);
        }

        private static double Clamp255(double v) => v < 0 ? 0 : (v > 255 ? 255 : v);
    }
}
