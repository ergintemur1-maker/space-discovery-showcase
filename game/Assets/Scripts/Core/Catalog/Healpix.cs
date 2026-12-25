using System;

namespace StarDiscovery.Core
{
    /// <summary>
    /// HEALPix (Gorski et al. 2005, ApJ 622, 759) in the NESTED scheme: the sphere split into 12 nside^2 equal-area
    /// pixels. Same arithmetic as healpix_base.cc loc2pix / pix2loc (NEST) and tools/convert_tycho2.py, which tiles the
    /// Tycho-2 file with it. Directions are J2000 equatorial unit vectors (x to RA 0, z to the north pole).
    /// </summary>
    public static class Healpix
    {
        private static readonly int[] Jrll = { 2, 2, 2, 2, 3, 3, 3, 3, 4, 4, 4, 4 };
        private static readonly int[] Jpll = { 1, 3, 5, 7, 0, 2, 4, 6, 1, 3, 5, 7 };
        private const double HalfPi = Math.PI / 2.0;

        public static int PixelCount(int nside) => 12 * nside * nside;

        /// <summary>The pixel holding direction (x, y, z) (need not be normalised).</summary>
        public static int VecToPixNest(int nside, double x, double y, double z)
        {
            double n = Math.Sqrt(x * x + y * y + z * z);
            z /= n;
            double za = Math.Abs(z);
            double tt = Math.Atan2(y, x) / HalfPi;
            tt %= 4.0;
            if (tt < 0) tt += 4.0;
            if (tt >= 4.0) tt = 0.0;
            int face, ix, iy;
            if (za <= 2.0 / 3.0)
            {
                double t1 = nside * (0.5 + tt), t2 = nside * (z * 0.75);
                int jp = (int)Math.Floor(t1 - t2), jm = (int)Math.Floor(t1 + t2);
                int ifp = jp / nside, ifm = jm / nside;
                face = ifp == ifm ? (ifp | 4) : (ifp < ifm ? ifp : ifm + 8);
                ix = jm & (nside - 1);
                iy = nside - (jp & (nside - 1)) - 1;
            }
            else
            {
                int ntt = Math.Min(3, (int)Math.Floor(tt));
                double tp = tt - ntt;
                double tmp = nside * Math.Sqrt(Math.Max(0.0, 3.0 * (1.0 - za)));
                int jp = Math.Min((int)Math.Floor(tp * tmp), nside - 1);
                int jm = Math.Min((int)Math.Floor((1.0 - tp) * tmp), nside - 1);
                if (z > 0) { face = ntt; ix = nside - jm - 1; iy = nside - jp - 1; }
                else { face = ntt + 8; ix = jp; iy = jm; }
            }
            return face * nside * nside + Spread(ix) + (Spread(iy) << 1);
        }

        /// <summary>Unit vector of the centre of pixel pix.</summary>
        public static Vec3d PixToVecNest(int nside, int pix)
        {
            int npface = nside * nside;
            int face = pix / npface;
            int p = pix & (npface - 1);
            int ix = Compress(p), iy = Compress(p >> 1);
            int jr = Jrll[face] * nside - ix - iy - 1;
            double fact2 = 4.0 / (12.0 * npface), fact1 = 2 * nside * fact2;
            int nr;
            double z;
            if (jr < nside) { nr = jr; z = 1.0 - nr * (double)nr * fact2; }
            else if (jr > 3 * nside) { nr = 4 * nside - jr; z = nr * (double)nr * fact2 - 1.0; }
            else { nr = nside; z = (2 * nside - jr) * fact1; }
            int t = Jpll[face] * nr + ix - iy;
            if (t < 0) t += 8 * nr;
            double phi = nr == nside ? 0.75 * HalfPi * t * fact1 : 0.5 * HalfPi * t / nr;
            double st = Math.Sqrt(Math.Max(0.0, 1.0 - z * z));
            return new Vec3d(st * Math.Cos(phi), st * Math.Sin(phi), z);
        }

        private static int Spread(int v)
        {
            int r = 0;
            for (int b = 0; b < 16; b++) r |= ((v >> b) & 1) << (2 * b);
            return r;
        }

        private static int Compress(int v)
        {
            int r = 0;
            for (int b = 0; b < 16; b++) r |= ((v >> (2 * b)) & 1) << b;
            return r;
        }
    }
}
