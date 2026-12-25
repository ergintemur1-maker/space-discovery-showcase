using System;
using System.IO;
using System.Text;
using NUnit.Framework;

namespace StarDiscovery.Core.Tests
{
    /// <summary>The tile loader against damaged files: it must refuse them up front with InvalidDataException.</summary>
    public class StarTilesFileTests
    {
        static string BinPath => Path.Combine(TestPaths.RepoRoot, "game", "Assets", "StreamingAssets", "Stars", "tycho2.bin");
        static byte[] _good;
        static byte[] Good() => _good ?? (_good = File.ReadAllBytes(BinPath));

        // Layout of the shipped file (nside 16, 3 layers): header 104 bytes, frames 122,880, index 73,728.
        const int NsideAt = 12, LayersAt = 20, IndexAt = 104 + 3072 * 40, RecordsAt = IndexAt + 3 * 3072 * 8;

        static byte[] Copy(int length = -1)
        {
            var g = Good();
            var b = new byte[length < 0 ? g.Length : length];
            Array.Copy(g, b, Math.Min(g.Length, b.Length));
            return b;
        }

        static void Put(byte[] b, int at, uint v) { var x = BitConverter.GetBytes(v); Array.Copy(x, 0, b, at, 4); }

        static InvalidDataException Refused(byte[] b) =>
            Assert.Throws<InvalidDataException>(() => StarTiles.Open(new MemoryStream(b, false)));

        [Test]
        public void TheShippedFileOpens_AndItsIndexEndsAtTheFileEnd()
        {
            using (var t = StarTiles.Open(new MemoryStream(Good(), false)))
                Assert.AreEqual(Good().Length, RecordsAt + t.TotalStars * StarTiles.RecordSize);
        }

        [Test]
        public void GitLfsPointer_IsRefusedWithAHint()
        {
            var ptr = Encoding.ASCII.GetBytes("version https://git-lfs.github.com/spec/v1\n" +
                "oid sha256:0000000000000000000000000000000000000000000000000000000000000000\nsize 12641378\n");
            StringAssert.Contains("LFS", Refused(ptr).Message);
        }

        [Test]
        public void TruncatedRecords_AreRefused() => StringAssert.Contains("truncated", Refused(Copy(Good().Length - 6000)).Message);

        [Test]
        public void TruncatedHeaderOrIndex_AreRefused()
        {
            Refused(Copy(40));
            Refused(Copy(50000));
            Refused(Copy(RecordsAt - 3));
            Refused(new byte[0]);
        }

        [Test]
        public void AbsurdCounts_AreRefused()
        {
            var b = Copy(); Put(b, IndexAt + 4, 0x7FFFFFFF);         // layer 1, tile 0 count
            Refused(b);
            b = Copy(); Put(b, IndexAt + 4, 0xFFFFFFFF);
            Refused(b);
            b = Copy(); Put(b, IndexAt + 8 * 100 + 4, 5000);          // a plausible count that breaks contiguity / overruns
            Refused(b);
            b = Copy(); Put(b, IndexAt + 8 * 7, 123456);              // a chunk starting in the wrong place
            Refused(b);
        }

        [Test]
        public void AbsurdHeader_IsRefused()
        {
            var b = Copy(); Put(b, NsideAt, 1u << 20);
            Refused(b);
            b = Copy(); Put(b, LayersAt, 1000);
            Refused(b);
            b = Copy(); Put(b, LayersAt, 0);
            Refused(b);
            b = Copy(); Put(b, 24, 7);                                // record size
            Refused(b);
            b = Copy(); b[0] = (byte)'X';
            Refused(b);
            b = Copy(); Put(b, 28, BitConverter.ToUInt32(BitConverter.GetBytes(float.NaN), 0)); // posScale NaN
            Refused(b);
        }

        [Test]
        public void OpenFile_ClosesTheFileWhenItRefusesIt()
        {
            string path = Path.Combine(Path.GetTempPath(), "sd_tiles_" + Guid.NewGuid().ToString("N") + ".bin");
            File.WriteAllBytes(path, Copy(Good().Length - 600));
            Assert.Throws<InvalidDataException>(() => StarTiles.OpenFile(path));
            File.Delete(path); // would fail on Windows if the refused stream had been left open
            Assert.IsFalse(File.Exists(path));
        }

        [Test]
        public void FileShrunkAfterOpen_ThrowsCleanly_AndBadArgumentsAreRejected()
        {
            var ms = new MemoryStream();
            ms.Write(Good(), 0, Good().Length);
            using (var t = StarTiles.Open(ms))
            {
                ms.SetLength(RecordsAt + 600);
                var chunk = new TileStarChunk();
                Assert.Throws<EndOfStreamException>(() => t.LoadInto(3000, 3, chunk));
                Assert.Throws<ArgumentOutOfRangeException>(() => t.LoadInto(-1, 1, chunk));
                Assert.Throws<ArgumentOutOfRangeException>(() => t.LoadInto(3072, 1, chunk));
                Assert.Throws<ArgumentOutOfRangeException>(() => t.LoadInto(0, 4, chunk));
                Assert.Throws<ArgumentOutOfRangeException>(() => t.LoadRangeInto(3060, 16, 1, chunk));
                Assert.Throws<ArgumentOutOfRangeException>(() => t.LoadRangeInto(int.MaxValue, 2, 1, chunk));
            }
        }

        // ---- the bright gap (layer 0)

        [Test]
        public void BrightGap_IsTheV65PrefixOfLayer1()
        {
            using (var t = StarTiles.Open(new MemoryStream(Good(), false)))
            {
                Assert.That(t.BrightestV, Is.InRange(5.7, 6.0));
                Assert.IsTrue(t.ReachesBrightGap(6.4));   // Alqueva naked eye
                Assert.IsFalse(t.ReachesBrightGap(5.75));
                Assert.IsFalse(t.ReachesBrightGap(3.0));
                Assert.IsFalse(t.ReachesBrightGap(6.6));   // layer 1 itself holds them then
                Assert.AreEqual(0, t.LayersReached(6.4));
                int total = 0;
                var gap = new TileStarChunk();
                var l1 = new TileStarChunk();
                for (int tile = 0; tile < t.TileCount; tile++)
                {
                    int n = t.BrightCount(tile);
                    total += n;
                    if (n == 0) continue;
                    t.LoadInto(tile, 0, gap);
                    t.LoadInto(tile, 1, l1);
                    Assert.AreEqual(n, gap.Count);
                    for (int i = 0; i < n; i++)
                    {
                        Assert.LessOrEqual(gap.V[i], 6.5f);
                        Assert.AreEqual(l1.V[i], gap.V[i]); Assert.AreEqual(l1.X[i], gap.X[i]);
                    }
                    if (l1.Count > n) Assert.Greater(l1.V[n], 6.5f);
                }
                Assert.That(total, Is.InRange(500, 800));
                // A 16-tile group read of layer 0 equals its tiles' gaps.
                int g = 0;
                for (int k = 0; k < 192 && g == 0; k++) { int s = 0; for (int i = 0; i < 16; i++) s += t.BrightCount(k * 16 + i); if (s > 1) g = k; }
                var group = t.LoadRangeInto(g * 16, 16, 0, new TileStarChunk());
                int expect = 0; for (int i = 0; i < 16; i++) expect += t.BrightCount(g * 16 + i);
                Assert.AreEqual(expect, group.Count);
            }
        }
    }
}
