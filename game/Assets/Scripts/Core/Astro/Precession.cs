using System;

namespace StarDiscovery.Core
{
    /// <summary>Rigorous precession between J2000 and the mean equinox of date, Meeus ch. 21 (21.2 and 21.4). No nutation, no proper motion.</summary>
    public static class Precession
    {
        private const double D2R = Math.PI / 180.0;
        private const double R2D = 180.0 / Math.PI;

        public static Equatorial J2000ToDate(Equatorial eqJ2000, double jdTT) => new Matrix(jdTT).ToDate(eqJ2000);
        public static Equatorial DateToJ2000(Equatorial eqDate, double jdTT) => new Matrix(jdTT).ToJ2000(eqDate);

        /// <summary>Rotation for one epoch, built once and applied to many positions.</summary>
        public readonly struct Matrix
        {
            private readonly double m00, m01, m02, m10, m11, m12, m20, m21, m22;

            public Matrix(double jdTT)
            {
                double t = AstroTime.CenturiesSinceJ2000(jdTT);
                double zeta = t * (2306.2181 + t * (0.30188 + t * 0.017998)) / 3600.0 * D2R;
                double z = t * (2306.2181 + t * (1.09468 + t * 0.018203)) / 3600.0 * D2R;
                double th = t * (2004.3109 + t * (-0.42665 - t * 0.041833)) / 3600.0 * D2R;
                // Meeus 21.4 as three rotations: longitude + zeta, tilt by theta in the x-z plane, longitude + z.
                double cz = Math.Cos(zeta), sz = Math.Sin(zeta);
                double cZ = Math.Cos(z), sZ = Math.Sin(z);
                double ct = Math.Cos(th), st = Math.Sin(th);
                double a00 = cz, a01 = -sz, a02 = 0, a10 = sz, a11 = cz, a12 = 0, a20 = 0, a21 = 0, a22 = 1;
                double b00 = ct * a00 - st * a20, b01 = ct * a01 - st * a21, b02 = ct * a02 - st * a22;
                double b10 = a10, b11 = a11, b12 = a12;
                double b20 = st * a00 + ct * a20, b21 = st * a01 + ct * a21, b22 = st * a02 + ct * a22;
                m00 = cZ * b00 - sZ * b10; m01 = cZ * b01 - sZ * b11; m02 = cZ * b02 - sZ * b12;
                m10 = sZ * b00 + cZ * b10; m11 = sZ * b01 + cZ * b11; m12 = sZ * b02 + cZ * b12;
                m20 = b20; m21 = b21; m22 = b22;
            }

            public Equatorial ToDate(Equatorial e)
            {
                ToVec(e, out double x, out double y, out double z);
                return FromVec(m00 * x + m01 * y + m02 * z, m10 * x + m11 * y + m12 * z, m20 * x + m21 * y + m22 * z);
            }

            // The rotation is orthogonal, so the inverse is the transpose.
            public Equatorial ToJ2000(Equatorial e)
            {
                ToVec(e, out double x, out double y, out double z);
                return FromVec(m00 * x + m10 * y + m20 * z, m01 * x + m11 * y + m21 * z, m02 * x + m12 * y + m22 * z);
            }

            private static void ToVec(Equatorial e, out double x, out double y, out double z)
            {
                double a = e.RaDeg * D2R, d = e.DecDeg * D2R, cd = Math.Cos(d);
                x = cd * Math.Cos(a); y = cd * Math.Sin(a); z = Math.Sin(d);
            }

            private static Equatorial FromVec(double x, double y, double z)
            {
                double ra = Math.Atan2(y, x) * R2D;
                double dec = Math.Atan2(z, Math.Sqrt(x * x + y * y)) * R2D;
                return new Equatorial(Coords.Norm360(ra), dec);
            }
        }
    }
}
