using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace StarDiscovery.Core
{
    /// <summary>What we know about one catalogue star beyond its position: colour, distance, brightness rank.</summary>
    public readonly struct StarFact
    {
        public readonly int Hr;
        public readonly double Bv;
        public readonly bool BvKnown;
        public readonly bool HasParallax;
        public readonly double ParallaxMas, ParallaxErrMas;
        /// <summary>Brightness rank among all catalogue stars: 1 = brightest (VMag ascending, ties by HR).</summary>
        public readonly int Rank;

        public StarFact(int hr, double bv, bool bvKnown, bool hasParallax, double parallaxMas, double parallaxErrMas, int rank)
        { Hr = hr; Bv = bv; BvKnown = bvKnown; HasParallax = hasParallax; ParallaxMas = parallaxMas; ParallaxErrMas = parallaxErrMas; Rank = rank; }
    }

    /// <summary>Per-star facts from star_facts.csv (tools/convert_star_facts.py) joined with the BSC5 catalogue.</summary>
    public sealed class StarFacts
    {
        readonly Dictionary<int, StarFact> _byHr;

        StarFacts(Dictionary<int, StarFact> byHr) { _byHr = byHr; }

        public int Count => _byHr.Count;

        public bool TryGet(int hr, out StarFact f) => _byHr.TryGetValue(hr, out f);

        public static StarFacts Load(TextReader factsCsv, StarCatalog catalog)
        {
            var inv = CultureInfo.InvariantCulture;
            var rank = new Dictionary<int, int>(catalog.Stars.Count);
            var sorted = new List<StarRecord>(catalog.Stars);
            sorted.Sort((a, b) => a.VMag != b.VMag ? a.VMag.CompareTo(b.VMag) : a.Hr.CompareTo(b.Hr));
            for (int i = 0; i < sorted.Count; i++) rank[sorted[i].Hr] = i + 1;

            var map = new Dictionary<int, StarFact>(catalog.Stars.Count);
            factsCsv.ReadLine(); // header
            string line;
            int lineNo = 1;
            while ((line = factsCsv.ReadLine()) != null)
            {
                lineNo++;
                if (line.Length == 0) continue;
                var p = line.Split(',');
                if (p.Length != 4) throw new InvalidDataException("star_facts line " + lineNo + ": expected 4 fields, got " + p.Length + ": " + line);
                int hr = int.Parse(p[0], inv);
                if (map.ContainsKey(hr)) throw new InvalidDataException("star_facts line " + lineNo + ": duplicate HR " + hr);
                if (!catalog.TryGet(hr, out var star)) continue;
                bool has = p[1].Length > 0;
                double plx = has ? double.Parse(p[1], inv) : 0;
                double err = p[2].Length > 0 ? double.Parse(p[2], inv) : 0;
                map[hr] = new StarFact(hr, star.Bv, p[3] == "1", has, plx, err, rank[hr]);
            }
            return new StarFacts(map);
        }
    }
}
