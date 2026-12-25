using System;

namespace StarDiscovery.Core
{
    public readonly struct Equatorial
    {
        public readonly double RaDeg;
        public readonly double DecDeg;
        public Equatorial(double raDeg, double decDeg) { RaDeg = raDeg; DecDeg = decDeg; }
    }

    /// <summary>Azimuth is degrees from North through East (0 = N, 90 = E).</summary>
    public readonly struct Horizontal
    {
        public readonly double AltDeg;
        public readonly double AzDeg;
        public Horizontal(double altDeg, double azDeg) { AltDeg = altDeg; AzDeg = azDeg; }
    }

    /// <summary>Distance in AU (km for the Moon).</summary>
    public readonly struct Ecliptic
    {
        public readonly double LonDeg;
        public readonly double LatDeg;
        public readonly double Distance;
        public Ecliptic(double lonDeg, double latDeg, double distance) { LonDeg = lonDeg; LatDeg = latDeg; Distance = distance; }
    }

    public readonly struct Vec3d
    {
        public readonly double X;
        public readonly double Y;
        public readonly double Z;
        public Vec3d(double x, double y, double z) { X = x; Y = y; Z = z; }

        public static Vec3d operator +(Vec3d a, Vec3d b) => new Vec3d(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static Vec3d operator -(Vec3d a, Vec3d b) => new Vec3d(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static Vec3d operator *(Vec3d a, double s) => new Vec3d(a.X * s, a.Y * s, a.Z * s);
        public static Vec3d operator *(double s, Vec3d a) => a * s;

        public double Dot(Vec3d o) => X * o.X + Y * o.Y + Z * o.Z;
        public double Length => Math.Sqrt(Dot(this));
        public Vec3d Normalized() { double l = Length; return l > 0 ? this * (1.0 / l) : this; }
    }
}
