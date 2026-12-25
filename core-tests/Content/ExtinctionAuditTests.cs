using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;

namespace StarDiscovery.Core.Tests
{
    /// <summary>
    /// Fix wave A audit: does the Task 13 extinction (V + k (X - 1)) make any curated target impossible? For every
    /// object (stars and planets; the Sun and Moon are never in doubt) and each location, two years of nights from the
    /// start date (every 2nd day, half-hourly 17:00-07:00 local, Sun below -6 deg): the best margin "limit - apparent V"
    /// with the object above the location's mask, through the starter 50 mm scope, with and without extinction.
    /// Nothing may go from possible to impossible because of extinction; the table is printed for the report.
    /// </summary>
    public class ExtinctionAuditTests
    {
        static ContentDb Db() => ContentDb.FromJson(File.ReadAllText(Path.Combine(TestPaths.DataDir, "content.json")));
        static StarCatalog Cat() => StarCatalog.LoadCsv(File.OpenText(Path.Combine(TestPaths.DataDir, "bsc5.csv")));

        const double ApertureMm = 50.0;

        [Test] public void NoCuratedTargetBecameImpossible()
        {
            var db = Db(); var cat = Cat();
            var start = db.Data.Config.StartUtc;
            var sb = new StringBuilder("object, location: best margin (mag) with / without extinction, altitude at best\n");
            var broken = new List<string>();
            var objects = db.Data.Objects.Where(o => o.BodyId != "sun" && o.BodyId != "moon").ToList();
            foreach (var locId in new[] { "istanbul_street", "alqueva" })
            {
                var loc = db.Location(locId);
                double limit = Optics.LimitingMagnitude(loc.BaseNelm, ApertureMm);
                var best = objects.ToDictionary(o => o.BodyId, o => (with: double.NegativeInfinity, without: double.NegativeInfinity, alt: 0.0));
                for (int day = 0; day < 730; day += 2)
                    for (double hr = 17.0; hr <= 31.0; hr += 0.5)
                    {
                        var local = loc.JdUtToLocal(AstroTime.JulianDay(start)).Date.AddDays(day).AddHours(hr);
                        double jd = loc.LocalToJdUt(local);
                        var ss = SkyModel.SolarSystem(jd, loc);
                        if (ss[0].Horizontal.AltDeg > -6.0) continue;
                        foreach (var o in objects)
                        {
                            Horizontal h; double v;
                            if (o.BodyId.StartsWith("hr:"))
                            {
                                Assert.IsTrue(cat.TryGet(int.Parse(o.BodyId.Substring(3)), out var s), o.BodyId);
                                var g = Coords.ToHorizontal(new Equatorial(s.RaDeg, s.DecDeg), jd, loc.LatDeg, loc.LonDegEast);
                                h = new Horizontal(g.AltDeg + Coords.RefractionDeg(g.AltDeg), g.AzDeg);
                                v = s.VMag;
                            }
                            else
                            {
                                var b = ss.First(x => x.Id == o.BodyId);
                                h = b.Horizontal; v = b.Magnitude;
                            }
                            if (h.AltDeg <= 0.0 || h.AltDeg <= loc.MaskAltAt(h.AzDeg)) continue;
                            var cur = best[o.BodyId];
                            double mWith = limit - Extinction.ApparentMag(v, h.AltDeg, loc), mWithout = limit - v;
                            if (mWith > cur.with) cur.alt = h.AltDeg;
                            best[o.BodyId] = (Math.Max(cur.with, mWith), Math.Max(cur.without, mWithout), cur.alt);
                        }
                    }
                foreach (var o in objects)
                {
                    var r = best[o.BodyId];
                    bool was = r.without >= 0, now = r.with >= 0;
                    sb.AppendFormat("{0,-14} {1,-16} {2,7:0.00} / {3,7:0.00}  alt {4,5:0.0}{5}\n", o.Name, locId,
                        r.with, r.without, r.alt, !was ? "  never (mask / sky)" : !now ? "  <-- IMPOSSIBLE with extinction" : "");
                    if (was && !now) broken.Add(o.Name + " @ " + locId);
                }
            }
            Console.WriteLine(sb.ToString());
            Assert.IsEmpty(broken, sb.ToString());
        }
    }
}
