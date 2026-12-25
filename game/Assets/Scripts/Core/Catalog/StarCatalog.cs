using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace StarDiscovery.Core
{
    public readonly struct StarRecord
    {
        public readonly int Hr;
        public readonly double RaDeg, DecDeg, VMag, Bv;
        public StarRecord(int hr, double raDeg, double decDeg, double vMag, double bv)
        { Hr = hr; RaDeg = raDeg; DecDeg = decDeg; VMag = vMag; Bv = bv; }
    }

    /// <summary>Yale Bright Star Catalogue (J2000), loaded from the bsc5.csv made by tools/convert_bsc5.py.</summary>
    public sealed class StarCatalog
    {
        readonly List<StarRecord> _stars;
        readonly Dictionary<int, int> _byHr;

        StarCatalog(List<StarRecord> stars)
        {
            _stars = stars;
            _byHr = new Dictionary<int, int>(stars.Count);
            for (int i = 0; i < stars.Count; i++) _byHr[stars[i].Hr] = i;
        }

        public IReadOnlyList<StarRecord> Stars => _stars;

        public bool TryGet(int hr, out StarRecord s)
        {
            if (_byHr.TryGetValue(hr, out int i)) { s = _stars[i]; return true; }
            s = default;
            return false;
        }

        public static StarCatalog LoadCsv(TextReader r)
        {
            var list = new List<StarRecord>(9200);
            var inv = CultureInfo.InvariantCulture;
            string line = r.ReadLine(); // header
            while ((line = r.ReadLine()) != null)
            {
                if (line.Length == 0) continue;
                var p = line.Split(',');
                list.Add(new StarRecord(int.Parse(p[0], inv), double.Parse(p[1], inv), double.Parse(p[2], inv), double.Parse(p[3], inv), double.Parse(p[4], inv)));
            }
            return new StarCatalog(list);
        }
    }
}
