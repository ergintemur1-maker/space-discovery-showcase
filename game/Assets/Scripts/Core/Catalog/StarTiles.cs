using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace StarDiscovery.Core
{
    /// <summary>
    /// The stars of one sky tile in one brightness layer: J2000 equatorial unit vectors (x to RA 0, z to the pole),
    /// V magnitude and B-V. Arrays may be longer than Count (buffers are reused).
    /// </summary>
    public sealed class TileStarChunk
    {
        public int Tile = -1, Layer = -1, Count;
        public float[] X = new float[0], Y = new float[0], Z = new float[0], V = new float[0], Bv = new float[0];

        public void Ensure(int n)
        {
            if (X.Length >= n) return;
            int cap = Math.Max(n, X.Length * 2);
            X = new float[cap]; Y = new float[cap]; Z = new float[cap]; V = new float[cap]; Bv = new float[cap];
        }
    }

    /// <summary>
    /// A source of faint field stars on the same HEALPix tiles as <see cref="StarTiles"/>, for layers deeper than
    /// Tycho-2 (later: a Gaia pack, or seeded procedural stars matched to real star counts). Interface only for now.
    /// </summary>
    public interface IDeepStarLayer
    {
        /// <summary>Stars brighter than or equal to this V are not in the layer (it continues another one).</summary>
        double BrightLimit { get; }
        /// <summary>Faintest V the layer holds.</summary>
        double FaintLimit { get; }
        /// <summary>HEALPix nside (nested) of the layer's tiles; equal to StarTiles.Nside or a power-of-two finer.</summary>
        int Nside { get; }
        /// <summary>Fills chunk with the layer's stars in tile (of this layer's nside); returns the count.</summary>
        int LoadInto(int tile, TileStarChunk chunk);
    }

    /// <summary>
    /// The faint-star file made by tools/convert_tycho2.py (Tycho-2 minus BSC5, V to 12): the sky split into HEALPix
    /// nside-16 tiles (3072, 13.4 deg2 each), each tile's stars in brightness layers (L1 V &lt;= 9, L2 9-10.5,
    /// L3 10.5-12; BSC5 is layer 0 and stays in its own CSV). Only the header and index are read on Open; Load reads
    /// one tile-layer chunk with one seek, so a view loads only the tiles in its field. Not thread-safe (one stream).
    /// </summary>
    public sealed class StarTiles : IDisposable
    {
        public const string Magic = "SDTILES1";
        /// <summary>Faint end of BSC5 (layer 0): layer 1 starts here.</summary>
        public const double Layer0Limit = 6.5;
        public const int StatCount = 12;

        public static readonly string[] StatNames =
        {
            "main_rows", "main_no_vt", "main_faint", "main_bsc_dup", "suppl_rows", "suppl_no_v", "suppl_faint",
            "suppl_bsc_dup", "suppl_main_dup", "stored", "pflag_x_used", "bt_missing",
        };

        /// <summary>Largest nside accepted (49,152 tiles); the shipped file uses 16.</summary>
        public const int MaxNside = 64;
        public const int MaxLayers = 8;
        public const int RecordSize = 6;
        /// <summary>Largest chunk read at once (records); the densest shipped chunk has 2,785.</summary>
        public const int MaxChunkRecords = 4 * 1024 * 1024;

        private readonly Stream _stream;
        private readonly long _recordsStart;
        private readonly float _posScale, _vStep, _vMin, _bvStep;
        private readonly float[] _frames;     // per tile: c(3), e1(3), e2(3), radius
        private readonly uint[] _index;       // per layer, per tile: first, count
        private readonly double[] _radius;
        private readonly int[] _brightCount;  // per tile: layer-1 stars with V <= Layer0Limit (a prefix: chunks are V-sorted)
        private byte[] _buf = new byte[0];
        private int _bufPos;

        public int Nside { get; }
        public int TileCount { get; }
        public int LayerCount { get; }
        /// <summary>Faint V bound of layers 1..LayerCount (index 0 = layer 1).</summary>
        public IReadOnlyList<float> LayerUpper { get; }
        public IReadOnlyList<int> Stats { get; }
        public int Stat(string name) => Stats[Array.IndexOf(StatNames, name)];
        public long TotalStars { get; }
        /// <summary>
        /// Brightest V in layer 1. Layer 1 holds ~650 Tycho-2 stars brighter than 6.5 that BSC5 lacks (V 5.95-6.5,
        /// nearly all isolated stars at BSC5's incomplete faint end); the "bright gap" (layer 0) draws them for limits
        /// between this and 6.5.
        /// </summary>
        public double BrightestV { get; }

        /// <summary>Validates everything the index promises against the stream before any chunk is read.</summary>
        private StarTiles(Stream s)
        {
            _stream = s;
            if (!s.CanSeek || !s.CanRead) throw new InvalidDataException("Star tile stream must be readable and seekable");
            long length = s.Length;
            s.Position = 0;
            var r = new BinaryReader(s, Encoding.ASCII, true);
            try
            {
                if (length < 64) throw Bad("file too short (" + length + " bytes)");
                var magic = Encoding.ASCII.GetString(r.ReadBytes(8));
                if (magic.StartsWith("version", StringComparison.Ordinal))
                    throw Bad("this is a Git LFS pointer, not the data (run: git lfs pull)");
                if (magic != Magic) throw Bad("not a star tile file");
                int version = r.ReadInt32();
                if (version != 1) throw Bad("version " + version);
                Nside = r.ReadInt32();
                TileCount = r.ReadInt32();
                LayerCount = r.ReadInt32();
                int recordSize = r.ReadInt32();
                if (Nside < 1 || Nside > MaxNside || (Nside & (Nside - 1)) != 0) throw Bad("nside " + Nside);
                if (TileCount != Healpix.PixelCount(Nside)) throw Bad("tile count " + TileCount);
                if (LayerCount < 1 || LayerCount > MaxLayers) throw Bad("layer count " + LayerCount);
                if (recordSize != RecordSize) throw Bad("record size " + recordSize);
                _posScale = r.ReadSingle(); _vStep = r.ReadSingle(); _vMin = r.ReadSingle(); _bvStep = r.ReadSingle();
                if (!Finite(_posScale) || _posScale <= 0f || _posScale > 1e-3f || !Finite(_vStep) || _vStep <= 0f || _vStep > 1f
                    || !Finite(_vMin) || !Finite(_bvStep) || _bvStep <= 0f || _bvStep > 1f) throw Bad("scales");

                long headerEnd = 8 + 5 * 4 + 4 * 4 + 4L * LayerCount + 4L * StatCount + 40L * TileCount + 8L * LayerCount * TileCount;
                if (headerEnd > length) throw Bad("header needs " + headerEnd + " bytes, file has " + length);

                var upper = new float[LayerCount];
                for (int i = 0; i < LayerCount; i++)
                {
                    upper[i] = r.ReadSingle();
                    if (!Finite(upper[i]) || upper[i] <= (i == 0 ? Layer0Limit : upper[i - 1])) throw Bad("layer bounds");
                }
                LayerUpper = upper;
                var stats = new int[StatCount];
                for (int i = 0; i < StatCount; i++) stats[i] = r.ReadInt32();
                Stats = stats;

                _frames = new float[TileCount * 10];
                for (int i = 0; i < _frames.Length; i++)
                {
                    _frames[i] = r.ReadSingle();
                    if (!Finite(_frames[i]) || Math.Abs(_frames[i]) > 4f) throw Bad("tile frame " + i / 10);
                }
                _radius = new double[TileCount];
                for (int t = 0; t < TileCount; t++)
                {
                    _radius[t] = _frames[t * 10 + 9];
                    if (_radius[t] <= 0.0 || _radius[t] > Math.PI) throw Bad("tile radius " + t);
                }

                // The index must be contiguous (layer-major, tile order, as the converter writes it) and end inside the file.
                _index = new uint[LayerCount * TileCount * 2];
                long running = 0;
                for (int i = 0; i < _index.Length; i += 2)
                {
                    _index[i] = r.ReadUInt32();
                    _index[i + 1] = r.ReadUInt32();
                    if (_index[i] != running) throw Bad("index entry " + i / 2 + " starts at " + _index[i] + ", expected " + running);
                    if (_index[i + 1] > MaxChunkRecords) throw Bad("index entry " + i / 2 + " count " + _index[i + 1]);
                    running += _index[i + 1];
                }
                TotalStars = running;
                _recordsStart = s.Position;
                if (_recordsStart != headerEnd) throw Bad("header length");
                long need = _recordsStart + running * RecordSize;
                if (need > length) throw Bad("records end at byte " + need + " but the file has " + length + " (truncated?)");

                // The bright gap: each tile's layer-1 chunk is V-sorted, so its V <= 6.5 stars are a prefix. One read of
                // the layer-1 block (~0.7 MB) at open.
                _brightCount = new int[TileCount];
                long l1Records = 0;
                for (int t = 0; t < TileCount; t++) l1Records += _index[t * 2 + 1];
                if (l1Records * RecordSize > int.MaxValue) throw Bad("layer 1 too large");
                var block = new byte[l1Records * RecordSize];
                s.Position = _recordsStart;
                ReadFully(block, block.Length);
                double brightest = double.PositiveInfinity;
                for (int t = 0, o = 0; t < TileCount; t++)
                {
                    int n = (int)_index[t * 2 + 1], bright = 0;
                    for (int k = 0; k < n; k++, o += RecordSize)
                    {
                        float v = _vMin + block[o + 4] * _vStep;
                        if (v < brightest) brightest = v;
                        if (v <= (float)Layer0Limit && bright == k) bright++;
                    }
                    _brightCount[t] = bright;
                }
                BrightestV = brightest;
            }
            catch (EndOfStreamException e) { throw Bad("truncated: " + e.Message); }
        }

        private static InvalidDataException Bad(string why) => new InvalidDataException("Star tile file: " + why);
        private static bool Finite(float f) => !float.IsNaN(f) && !float.IsInfinity(f);

        public static StarTiles Open(Stream seekable) => new StarTiles(seekable);

        /// <summary>Opens and validates a file; the file is closed again if it is not a valid star tile file.</summary>
        public static StarTiles OpenFile(string path)
        {
            var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536);
            try { return new StarTiles(fs); }
            catch { fs.Dispose(); throw; }
        }

        public void Dispose() => _stream.Dispose();

        /// <summary>
        /// Faint-side lower bound of layer: 6.5 for layer 1, then the previous layer's upper; layer 0 (the bright gap,
        /// layer-1 stars with V &lt;= 6.5) starts at BrightestV.
        /// </summary>
        public double LayerLower(int layer) => layer <= 0 ? BrightestV : layer == 1 ? Layer0Limit : LayerUpper[layer - 2];

        /// <summary>
        /// Layers (1-based count) a view with this limiting magnitude reaches: layer L is needed when limit &gt; its lower
        /// bound. 0 = none of the full layers (a NELM 6.4 naked eye, a city telescope at 6.3); ReachesBrightGap then says
        /// whether the few Tycho stars brighter than 6.5 that BSC5 lacks are needed.
        /// </summary>
        public int LayersReached(double limitMag)
        {
            int n = 0;
            for (int l = 1; l <= LayerCount; l++) if (limitMag > LayerLower(l)) n = l;
            return n;
        }

        /// <summary>
        /// True when BrightestV &lt; limit &lt;= 6.5: the view needs layer 0 only (a prefix of each tile's layer-1 chunk, a
        /// few stars per tile), not all of layer 1. Past 6.5 layer 1 holds them anyway.
        /// </summary>
        public bool ReachesBrightGap(double limitMag) => LayersReached(limitMag) == 0 && limitMag > BrightestV;

        /// <summary>Layer-1 stars of tile with V &lt;= 6.5 (layer 0).</summary>
        public int BrightCount(int tile) => _brightCount[tile];

        public static int TileOf(int nside, double x, double y, double z) => Healpix.VecToPixNest(nside, x, y, z);
        public int TileOf(double x, double y, double z) => Healpix.VecToPixNest(Nside, x, y, z);

        public Vec3d Centre(int tile) => new Vec3d(_frames[tile * 10], _frames[tile * 10 + 1], _frames[tile * 10 + 2]);
        /// <summary>Largest angle (deg) from the tile centre to any point of the tile.</summary>
        public double RadiusDeg(int tile) => _frames[tile * 10 + 9] * 180.0 / Math.PI;

        /// <summary>Stars of tile in layer (0 = the bright gap, 1..LayerCount).</summary>
        public int Count(int tile, int layer) => layer == 0 ? _brightCount[tile] : (int)_index[((layer - 1) * TileCount + tile) * 2 + 1];

        /// <summary>Tiles that may hold a point within radiusDeg of dir (J2000 unit vector): every tile whose centre is
        /// within radiusDeg + its own radius. Fills into (cleared first); no allocation once into has grown.</summary>
        public void TilesInCone(Vec3d dir, double radiusDeg, List<int> into)
        {
            into.Clear();
            var d = dir.Normalized();
            double r = radiusDeg * Math.PI / 180.0;
            for (int t = 0; t < TileCount; t++)
            {
                int k = t * 10;
                double c = d.X * _frames[k] + d.Y * _frames[k + 1] + d.Z * _frames[k + 2];
                double lim = r + _radius[t];
                if (lim >= Math.PI || c >= Math.Cos(lim)) into.Add(t);
            }
        }

        public List<int> TilesInCone(Vec3d dir, double radiusDeg)
        {
            var l = new List<int>();
            TilesInCone(dir, radiusDeg, l);
            return l;
        }

        /// <summary>
        /// Coarse groups (nested pixels of nside / 2^level, each 4^level tiles) with at least one tile in the cone.
        /// level 0 = tiles. Uses tiles as scratch; fills into in ascending order.
        /// </summary>
        public void GroupsInCone(Vec3d dir, double radiusDeg, int level, List<int> tiles, List<int> into)
        {
            TilesInCone(dir, radiusDeg, tiles);
            into.Clear();
            int shift = 2 * level;
            foreach (int t in tiles)
            {
                int g = t >> shift;
                if (into.Count == 0 || into[into.Count - 1] != g) into.Add(g);
            }
        }

        /// <summary>Reads the stars of one tile in one layer (1-based).</summary>
        public TileStarChunk Load(int tile, int layer) => LoadInto(tile, layer, new TileStarChunk());

        /// <summary>Reads one tile-layer chunk into chunk (its arrays are reused); one seek, one read.</summary>
        public TileStarChunk LoadInto(int tile, int layer, TileStarChunk chunk) => LoadRangeInto(tile, 1, layer, chunk);

        /// <summary>
        /// Reads tiles [firstTile, firstTile + tileCount) of one layer: in the nested scheme the 4^k tiles of a coarser
        /// (nside / 2^k) pixel P are P * 4^k .. (P + 1) * 4^k - 1, and a layer's records are stored in tile order, so a
        /// coarse group is one contiguous block (the naked eye loads such groups). Layer 0 (the bright gap) reads each
        /// tile's V &lt;= 6.5 prefix of layer 1, one read per tile. chunk.Tile is set to firstTile.
        /// Throws InvalidDataException / EndOfStreamException if the file changed under it; never overflows.
        /// </summary>
        public TileStarChunk LoadRangeInto(int firstTile, int tileCount, int layer, TileStarChunk chunk)
        {
            if (chunk == null) throw new ArgumentNullException(nameof(chunk));
            if (layer < 0 || layer > LayerCount) throw new ArgumentOutOfRangeException(nameof(layer));
            if (firstTile < 0 || tileCount < 1 || (long)firstTile + tileCount > TileCount) throw new ArgumentOutOfRangeException(nameof(firstTile));
            int indexLayer = layer == 0 ? 1 : layer;
            long i0 = ((long)(indexLayer - 1) * TileCount + firstTile) * 2;
            long n = 0;
            for (int t = 0; t < tileCount; t++) n += layer == 0 ? _brightCount[firstTile + t] : _index[i0 + t * 2 + 1];
            if (n > MaxChunkRecords) throw Bad("chunk of " + n + " records");
            chunk.Tile = firstTile; chunk.Layer = layer; chunk.Count = 0;
            chunk.Ensure((int)n);
            int s = 0;
            if (layer == 0)
            {
                for (int t = 0; t < tileCount; t++)
                {
                    int m = _brightCount[firstTile + t];
                    if (m == 0) continue;
                    ReadRecords(_index[i0 + t * 2], m);
                    Decode(firstTile + t, m, chunk, ref s);
                }
            }
            else
            {
                ReadRecords(_index[i0], (int)n);
                for (int t = 0; t < tileCount; t++) Decode(firstTile + t, (int)_index[i0 + t * 2 + 1], chunk, ref s);
            }
            chunk.Count = s;
            return chunk;
        }

        // Reads count records starting at record firstRecord into _buf[0..].
        private void ReadRecords(long firstRecord, int count)
        {
            long bytes = (long)count * RecordSize;
            if (firstRecord < 0 || firstRecord + count > TotalStars || bytes > int.MaxValue) throw Bad("read outside the records");
            if (_buf.Length < bytes) _buf = new byte[(int)Math.Min(int.MaxValue, Math.Max(bytes, 2L * _buf.Length))];
            _stream.Position = _recordsStart + firstRecord * RecordSize;
            ReadFully(_buf, (int)bytes);
            _bufPos = 0;
        }

        private void ReadFully(byte[] into, int bytes)
        {
            int got = 0;
            while (got < bytes)
            {
                int k = _stream.Read(into, got, bytes - got);
                if (k <= 0) throw new EndOfStreamException("Star tile file truncated");
                got += k;
            }
        }

        // Decodes count records of tile from _buf at _bufPos into chunk[s..].
        private void Decode(int tile, int count, TileStarChunk chunk, ref int s)
        {
            int f = tile * 10;
            double cx = _frames[f], cy = _frames[f + 1], cz = _frames[f + 2];
            double ax = _frames[f + 3], ay = _frames[f + 4], az = _frames[f + 5];
            double bx = _frames[f + 6], by = _frames[f + 7], bz = _frames[f + 8];
            int o = _bufPos;
            for (int k = 0; k < count; k++, s++, o += RecordSize)
            {
                double gx = (short)(_buf[o] | (_buf[o + 1] << 8)) * (double)_posScale;
                double gy = (short)(_buf[o + 2] | (_buf[o + 3] << 8)) * (double)_posScale;
                double x = cx + gx * ax + gy * bx, y = cy + gx * ay + gy * by, z = cz + gx * az + gy * bz;
                double inv = 1.0 / Math.Sqrt(x * x + y * y + z * z);
                chunk.X[s] = (float)(x * inv); chunk.Y[s] = (float)(y * inv); chunk.Z[s] = (float)(z * inv);
                chunk.V[s] = _vMin + _buf[o + 4] * _vStep;
                chunk.Bv[s] = (sbyte)_buf[o + 5] * _bvStep;
            }
            _bufPos = o;
        }
    }
}
