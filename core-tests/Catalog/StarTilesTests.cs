using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;

namespace StarDiscovery.Core.Tests
{
    public class StarTilesTests
    {
        static string BinPath => Path.Combine(TestPaths.RepoRoot, "game", "Assets", "StreamingAssets", "Stars", "tycho2.bin");

        static StarTiles _tiles;
        static StarTiles Tiles => _tiles ?? (_tiles = StarTiles.OpenFile(BinPath));

        [OneTimeTearDown] public void Close() { _tiles?.Dispose(); _tiles = null; }

        static Vec3d Dir(double raDeg, double decDeg)
        {
            double a = raDeg * Math.PI / 180, d = decDeg * Math.PI / 180;
            return new Vec3d(Math.Cos(d) * Math.Cos(a), Math.Cos(d) * Math.Sin(a), Math.Sin(d));
        }

        // chord form: acos of a float dot product would lose ~1 arcmin near 1
        static double SepArcsec(Vec3d a, double x, double y, double z)
        {
            double dx = a.X - x, dy = a.Y - y, dz = a.Z - z;
            return 2 * Math.Asin(Math.Min(1.0, Math.Sqrt(dx * dx + dy * dy + dz * dz) / 2)) * 180 / Math.PI * 3600;
        }

        // ---- HEALPix tiling

        [Test]
        public void Healpix_CentresMapBackToTheirPixel_AllNside16And1()
        {
            foreach (int nside in new[] { 1, 2, 16 })
                for (int p = 0; p < Healpix.PixelCount(nside); p++)
                {
                    var c = Healpix.PixToVecNest(nside, p);
                    Assert.AreEqual(1.0, c.Length, 1e-12);
                    Assert.AreEqual(p, Healpix.VecToPixNest(nside, c.X, c.Y, c.Z), "nside " + nside + " pix " + p);
                }
        }

        [Test]
        public void Healpix_KnownPixels()
        {
            // Nested nside 1: north pole region is base pixel 0..3 by longitude, the equator at RA 0 is pixel 4.
            Assert.AreEqual(4, Healpix.VecToPixNest(1, 1, 0, 0));
            Assert.AreEqual(0, Healpix.VecToPixNest(1, Math.Cos(Math.PI / 4), Math.Sin(Math.PI / 4), 5));
            Assert.AreEqual(8, Healpix.VecToPixNest(1, Math.Cos(Math.PI / 4), Math.Sin(Math.PI / 4), -5));
            // Children of a nested pixel are the next 4 indices: a point keeps its parent at every level.
            var rng = new Random(3);
            for (int i = 0; i < 2000; i++)
            {
                var d = Dir(rng.NextDouble() * 360, Math.Asin(rng.NextDouble() * 2 - 1) * 180 / Math.PI);
                int p16 = Healpix.VecToPixNest(16, d.X, d.Y, d.Z);
                Assert.AreEqual(Healpix.VecToPixNest(4, d.X, d.Y, d.Z), p16 >> 4);
                Assert.AreEqual(Healpix.VecToPixNest(1, d.X, d.Y, d.Z), p16 >> 8);
            }
        }

        [Test]
        public void Healpix_EqualArea_MonteCarlo()
        {
            var counts = new int[192];
            var rng = new Random(7);
            const int n = 384000;
            for (int i = 0; i < n; i++)
            {
                double z = rng.NextDouble() * 2 - 1, phi = rng.NextDouble() * 2 * Math.PI, s = Math.Sqrt(1 - z * z);
                counts[Healpix.VecToPixNest(4, s * Math.Cos(phi), s * Math.Sin(phi), z)]++;
            }
            foreach (int c in counts) Assert.AreEqual(2000, c, 200); // 2000 expected, ~4.5 sigma band
        }

        [Test]
        public void File_TileFramesMatchCoreHealpix()
        {
            var t = Tiles;
            Assert.AreEqual(16, t.Nside);
            Assert.AreEqual(3072, t.TileCount);
            Assert.AreEqual(3, t.LayerCount);
            for (int p = 0; p < t.TileCount; p++)
            {
                var a = t.Centre(p);
                var b = Healpix.PixToVecNest(16, p);
                Assert.AreEqual(0.0, (a - b).Length, 1e-6, "tile " + p);
                Assert.That(t.RadiusDeg(p), Is.InRange(2.6, 3.9));
            }
        }

        [Test]
        public void ADirectionIsInExactlyOneTile_AndConeQueryReturnsTheTileOfItsCentre()
        {
            var t = Tiles;
            var rng = new Random(11);
            var cone = new List<int>();
            for (int i = 0; i < 500; i++)
            {
                var d = Dir(rng.NextDouble() * 360, Math.Asin(rng.NextDouble() * 2 - 1) * 180 / Math.PI);
                int tile = t.TileOf(d.X, d.Y, d.Z);
                // exactly one tile: the point is inside its own tile's bounding circle and only that tile claims it
                Assert.LessOrEqual(Math.Acos(Math.Min(1, d.Dot(t.Centre(tile)))) * 180 / Math.PI, t.RadiusDeg(tile) + 1e-9);
                t.TilesInCone(d, 0.0, cone);
                CollectionAssert.Contains(cone, tile);
                Assert.That(cone.Count, Is.InRange(1, 9));
                t.TilesInCone(d, 2.0, cone);
                CollectionAssert.Contains(cone, tile);
            }
            // A 90 degree cone is about half the sky (plus the tile margins); 180 is all of it.
            t.TilesInCone(Dir(0, 90), 90, cone);
            Assert.That(cone.Count, Is.InRange(1536, 1900));
            t.TilesInCone(Dir(10, -20), 180, cone);
            Assert.AreEqual(3072, cone.Count);
        }

        [Test]
        public void ConeQuery_MissesNoStarInsideTheCone()
        {
            var t = Tiles;
            var centre = Dir(270.9, -30.0); // Sagittarius, the densest field
            var cone = t.TilesInCone(centre, 2.0);
            var inCone = new HashSet<int>(cone);
            double cosR = Math.Cos(2.0 * Math.PI / 180);
            int inside = 0;
            // Every star of every tile around: if it is inside the cone its tile must be in the query.
            var around = t.TilesInCone(centre, 12.0);
            var chunk = new TileStarChunk();
            foreach (int tile in around)
                for (int layer = 1; layer <= 3; layer++)
                {
                    t.LoadInto(tile, layer, chunk);
                    for (int i = 0; i < chunk.Count; i++)
                        if (centre.X * chunk.X[i] + centre.Y * chunk.Y[i] + centre.Z * chunk.Z[i] >= cosR)
                        {
                            inside++;
                            Assert.IsTrue(inCone.Contains(tile), "star in cone from tile " + tile + " not queried");
                        }
                }
            Assert.Greater(inside, 1000); // 12.6 deg2 of the Sagittarius star cloud
            Assert.Less(cone.Count, 12);
        }

        [Test]
        public void LayerBoundaries()
        {
            var t = Tiles;
            Assert.AreEqual(6.5, t.LayerLower(1));
            Assert.AreEqual(9.0, t.LayerLower(2), 1e-6);
            Assert.AreEqual(10.5, t.LayerLower(3), 1e-6);
            Assert.AreEqual(0, t.LayersReached(6.4));   // Alqueva naked eye: BSC5 only
            Assert.AreEqual(0, t.LayersReached(6.5));
            Assert.AreEqual(1, t.LayersReached(6.51));
            Assert.AreEqual(1, t.LayersReached(9.0));
            Assert.AreEqual(2, t.LayersReached(9.1));   // 24 mm finder at Alqueva
            Assert.AreEqual(3, t.LayersReached(11.7));  // 80 mm at Alqueva
            Assert.AreEqual(1, t.LayersReached(8.3));   // 80 mm in Beyoglu
            var rng = new Random(5);
            var chunk = new TileStarChunk();
            int total = 0, across = 0;
            for (int k = 0; k < 200; k++)
            {
                int tile = rng.Next(t.TileCount);
                for (int layer = 1; layer <= 3; layer++)
                {
                    t.LoadInto(tile, layer, chunk);
                    Assert.AreEqual(t.Count(tile, layer), chunk.Count);
                    double lo = layer == 1 ? 0.0 : t.LayerLower(layer);
                    for (int i = 0; i < chunk.Count; i++)
                    {
                        Assert.That(chunk.V[i], Is.GreaterThan(lo - 0.026).And.LessThanOrEqualTo(t.LayerUpper[layer - 1] + 0.026));
                        // in its tile; the 0.44" position step can push a star sitting on an edge just across it
                        total++;
                        if (t.TileOf(chunk.X[i], chunk.Y[i], chunk.Z[i]) != tile) across++;
                        double ang = 2 * Math.Asin(Math.Min(1.0, (new Vec3d(chunk.X[i], chunk.Y[i], chunk.Z[i]) - t.Centre(tile)).Length / 2));
                        Assert.LessOrEqual(ang * 180 / Math.PI, t.RadiusDeg(tile));
                    }
                }
            }
            Assert.Greater(total, 50000);
            Assert.Less(across, total / 2000, across + " of " + total + " decoded across a tile edge");
        }

        [Test]
        public void GroupRangeLoad_EqualsItsTiles()
        {
            var t = Tiles;
            var group = t.LoadRangeInto(37 * 16, 16, 2, new TileStarChunk());
            int n = 0;
            for (int tile = 37 * 16; tile < 38 * 16; tile++) n += t.Count(tile, 2);
            Assert.AreEqual(n, group.Count);
            var last = t.Load(38 * 16 - 1, 2);
            for (int i = 0; i < last.Count; i++)
            {
                int j = group.Count - last.Count + i;
                Assert.AreEqual(last.X[i], group.X[j]); Assert.AreEqual(last.V[i], group.V[j]);
            }
        }

        // ---- conversion spot checks (rows copied from tyc2.dat / suppl_1.dat; V = VT - 0.090 (BT - VT),
        //      B-V = 0.850 (BT - VT); BT blank -> V = VT, B-V 0.6). Stored V steps 0.05, B-V 0.02, position 0.44".

        static void AssertStar(double ra, double dec, double v, double bv, int layer, string name)
        {
            var t = Tiles;
            var d = Dir(ra, dec);
            int tile = t.TileOf(d.X, d.Y, d.Z);
            var c = t.Load(tile, layer);
            int best = -1;
            double bestSep = 1e9;
            for (int i = 0; i < c.Count; i++)
            {
                double s = SepArcsec(d, c.X[i], c.Y[i], c.Z[i]);
                if (s < bestSep) { bestSep = s; best = i; }
            }
            Assert.GreaterOrEqual(best, 0, name);
            Assert.Less(bestSep, 0.5, name + " position");
            Assert.AreEqual(v, c.V[best], 0.026, name + " V");
            Assert.AreEqual(bv, c.Bv[best], 0.011, name + " B-V");
        }

        // TYC 1-13-1: RAm 1.12558209 DEm +2.26739400 BT 10.488 VT 8.670
        [Test] public void Tyc_1_13_1() => AssertStar(1.12558209, 2.26739400, 8.670 - 0.090 * 1.818, 0.850 * 1.818, 1, "TYC 1-13-1");
        // TYC 7085-629-1: RAm 96.42690675 DEm -35.69740041 BT 7.833 VT 7.860 (a blue star, B-V < 0)
        [Test] public void Tyc_7085_629_1() => AssertStar(96.42690675, -35.69740041, 7.860 + 0.090 * 0.027, -0.850 * 0.027, 1, "TYC 7085-629-1");
        // TYC 9045-585-1: pflag X (no mean position): observed RA 246.72142333 Dec -64.03860444, BT 13.341 VT 12.074
        [Test] public void Tyc_9045_585_1_PflagX() => AssertStar(246.72142333, -64.03860444, 12.074 - 0.090 * 1.267, 0.850 * 1.267, 3, "TYC 9045-585-1");
        // TYC 3986-2028-1: BT blank, VT 11.345 -> V = VT, B-V 0.6
        [Test] public void Tyc_3986_2028_1_NoBt() => AssertStar(335.41001586, 56.16088167, 11.345, 0.6, 3, "TYC 3986-2028-1");
        // suppl_1 TYC 2-976-1 (Tycho-1, no proper motion): RA 3.43212271 Dec +1.39153181, BT 11.311 VT 10.400
        [Test] public void Suppl_Tyc_2_976_1() => AssertStar(3.43212271, 1.39153181, 10.400 - 0.090 * 0.911, 0.850 * 0.911, 2, "TYC 2-976-1");
        // suppl_1 TYC 2-1127-2 (Hipparcos, Hp 10.279, BT blank): J1991.25 4.36837051 +0.31948829, pm -32.1 / -9.1 mas/yr
        // moved 8.75 yr to J2000: 4.36829249 +0.31946617
        [Test] public void Suppl_Tyc_2_1127_2_ProperMotion() => AssertStar(4.36829249, 0.31946617, 10.279, 0.6, 2, "TYC 2-1127-2");

        [Test]
        public void BrightStarsAreLeftToBsc5()
        {
            var t = Tiles;
            Assert.AreEqual(2539913, t.Stat("main_rows"));
            Assert.That(t.Stat("main_bsc_dup") + t.Stat("suppl_bsc_dup"), Is.InRange(8000, 10000)); // ~9k of BSC5's 9096
            Assert.AreEqual(t.Stat("stored"), t.TotalStars);
            Assert.That(t.TotalStars, Is.InRange(2000000, 2200000));
            // Sirius (BSC5 HR 2491, V -1.46) is not in the faint file; nothing brighter than V 4 is.
            var d = Dir(101.287, -16.716);
            var c = t.Load(t.TileOf(d.X, d.Y, d.Z), 1);
            for (int i = 0; i < c.Count; i++)
            {
                Assert.Greater(c.V[i], 4.0);
                Assert.Greater(SepArcsec(d, c.X[i], c.Y[i], c.Z[i]), 60.0);
            }
        }
    }
}
