using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using NUnit.Framework;

namespace StarDiscovery.Core.Tests
{
    /// <summary>
    /// Plan 3 Task 7: real satellites in Live sky. SGP4 against the published test vectors (Vallado et al. 2006,
    /// AIAA 2006-6753: SGP4-VER.TLE and the C++ reference output tcppver.out, from celestrak.org, in Data/sgp4), the TLE
    /// parser, the CelesTrak cache (3 days, Live sky only, offline = no satellites) and the real-satellite source.
    /// No test touches the network: the fetcher is a fake.
    /// </summary>
    public class Sgp4Tests
    {
        private static string Sgp4Dir => Path.Combine(TestPaths.RepoRoot, "core-tests", "Data", "sgp4");

        // The classic ISS element set (2008-09-20), checksums as published.
        private const string IssName = "ISS (ZARYA)";
        private const string IssL1 = "1 25544U 98067A   08264.51782528 -.00002182  00000-0 -11606-4 0  2927";
        private const string IssL2 = "2 25544  51.6416 247.4627 0006703 130.5360 325.0288 15.72125391563537";
        private static string IssText => IssName + "\n" + IssL1 + "\n" + IssL2 + "\n";

        private static readonly DateTime T0 = new DateTime(2026, 11, 25, 18, 0, 0, DateTimeKind.Utc);

        // ---------------- SGP4 against the published vectors ----------------

        [Test]
        public void Sgp4_MatchesPublishedVectors()
        {
            string tleFile = Path.Combine(Sgp4Dir, "SGP4-VER.TLE");
            string outFile = Path.Combine(Sgp4Dir, "tcppver.out");
            // Controller ruling 2026-11-25: until the vectors are downloaded (celestrak.org was unavailable) this is
            // ignored, not passed; once both files exist it runs in full.
            if (!File.Exists(tleFile) || !File.Exists(outFile))
                Assert.Ignore("SGP4-VER.TLE not downloaded yet (celestrak.org was unavailable)");

            // the verification TLEs: comment lines start with '#', line 2 carries start/stop/step after column 69
            var tles = new Dictionary<int, Tle>();
            var lines = File.ReadAllLines(tleFile);
            for (int i = 0; i + 1 < lines.Length; i++)
            {
                if (!lines[i].StartsWith("1 ") || !lines[i + 1].StartsWith("2 ")) continue;
                Assert.That(TleParser.TryParse(null, lines[i], lines[i + 1], out var t, out string err, checkChecksum: false),
                    "verification TLE rejected: " + err + "\n" + lines[i] + "\n" + lines[i + 1]);
                tles[t.CatalogNumber] = t;
                i++;
            }
            Assert.That(tles.Count, Is.GreaterThanOrEqualTo(30), "verification TLE count");

            // the expected output: "<satnum> xx" starts a satellite, then "tsince x y z vx vy vz [...]" lines
            int compared = 0, sats = 0;
            double worstKm = 0.0, worstKms = 0.0;
            string worstAt = "";
            Sgp4 orbit = null;
            int cat = -1;
            foreach (string raw in File.ReadAllLines(outFile))
            {
                string l = raw.Trim();
                if (l.Length == 0) continue;
                var tok = l.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
                if (tok.Length >= 2 && tok[1] == "xx")
                {
                    cat = int.Parse(tok[0], CultureInfo.InvariantCulture);
                    Assert.That(tles.ContainsKey(cat), "no TLE for " + cat);
                    orbit = new Sgp4(tles[cat]);
                    sats++;
                    continue;
                }
                if (orbit == null || tok.Length < 7) continue;
                if (!double.TryParse(tok[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double tsince)) continue;
                var exp = new double[6];
                bool ok = true;
                for (int k = 0; k < 6; k++)
                    ok &= double.TryParse(tok[k + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out exp[k]);
                if (!ok) continue;
                bool good = orbit.Propagate(tsince, out var r, out var v);
                // The reference prints the state even when it flags a decay on that step (error 6): compare that too.
                Assert.That(good || orbit.Error == 6, $"sat {cat} t {tsince}: SGP4 error {orbit.Error}");
                double dr = (r - new Vec3d(exp[0], exp[1], exp[2])).Length;
                double dv = (v - new Vec3d(exp[3], exp[4], exp[5])).Length;
                if (dr > worstKm) { worstKm = dr; worstAt = $"sat {cat} t {tsince}"; }
                worstKms = Math.Max(worstKms, dv);
                compared++;
            }
            TestContext.WriteLine($"SGP4 vectors: {sats} satellites, {compared} states; worst position {worstKm * 1000.0:0.######} m ({worstAt}), worst velocity {worstKms * 1e6:0.######} mm/s");
            Assert.That(sats, Is.GreaterThanOrEqualTo(30));
            Assert.That(compared, Is.GreaterThanOrEqualTo(500));
            Assert.That(worstKm, Is.LessThanOrEqualTo(1.0), "worst position error, km (" + worstAt + ")");
            Assert.That(worstKms, Is.LessThanOrEqualTo(1e-3), "worst velocity error, km/s");
        }

        [Test]
        public void Sgp4_IssAtEpoch_IsInLowOrbit()
        {
            Assert.That(TleParser.TryParse(IssName, IssL1, IssL2, out var t, out _));
            var o = new Sgp4(t);
            Assert.That(o.Error, Is.EqualTo(0));
            Assert.That(o.IsDeepSpace, Is.False);
            for (int m = 0; m <= 1440; m += 30)
            {
                Assert.That(o.Propagate(m, out var r, out var v));
                double h = r.Length - Sgp4.RadiusEarthKm;
                Assert.That(h, Is.InRange(330.0, 380.0), "height at " + m + " min");
                Assert.That(v.Length, Is.InRange(7.6, 7.8), "speed at " + m + " min");
            }
        }

        // ---------------- TLE parser ----------------

        /// <summary>Line with its checksum digit recomputed (to test one fault at a time).</summary>
        private static string Fix(string line)
        {
            int sum = 0;
            for (int i = 0; i < 68; i++)
            {
                char c = line[i];
                if (c >= '0' && c <= '9') sum += c - '0';
                else if (c == '-') sum += 1;
            }
            return line.Substring(0, 68) + (char)('0' + sum % 10);
        }

        private static string Put(string line, int col0, string s) => Fix(line.Substring(0, col0) + s + line.Substring(col0 + s.Length));

        [Test]
        public void TleParserRejectsBadLines()
        {
            // the good one, read right
            Assert.That(TleParser.TryParse(IssName, IssL1, IssL2, out var t, out string err), err);
            Assert.That(t.Name, Is.EqualTo(IssName));
            Assert.That(t.CatalogNumber, Is.EqualTo(25544));
            Assert.That(t.EpochJd, Is.EqualTo(AstroTime.JulianDay(2008, 9, 20) + 0.51782528).Within(1e-8));
            Assert.That(t.InclinationDeg, Is.EqualTo(51.6416));
            Assert.That(t.RaanDeg, Is.EqualTo(247.4627));
            Assert.That(t.Eccentricity, Is.EqualTo(0.0006703).Within(1e-12));
            Assert.That(t.ArgPerigeeDeg, Is.EqualTo(130.5360));
            Assert.That(t.MeanAnomalyDeg, Is.EqualTo(325.0288));
            Assert.That(t.MeanMotionRevPerDay, Is.EqualTo(15.72125391));
            Assert.That(t.BStar, Is.EqualTo(-0.11606e-4).Within(1e-15));
            Assert.That(t.NDot, Is.EqualTo(-0.00002182).Within(1e-15));
            Assert.That(Fix(IssL1), Is.EqualTo(IssL1), "Fix keeps a good checksum");
            Assert.That(Fix(IssL2), Is.EqualTo(IssL2));

            var bad = new (string why, string l1, string l2)[]
            {
                ("checksum 1", IssL1.Substring(0, 68) + "0", IssL2),
                ("checksum 2", IssL1, IssL2.Substring(0, 68) + "0"),
                ("digit changed, checksum kept", IssL1.Replace("51782528", "51782529"), IssL2),
                ("short line 1", IssL1.Substring(0, 60), IssL2),
                ("short line 2", IssL1, IssL2.Substring(0, 60)),
                ("long line 1", IssL1 + "9", IssL2),
                ("lines swapped", IssL2, IssL1),
                ("not line 1", Put(IssL1, 0, "3"), IssL2),
                ("other object on line 2", IssL1, Put(IssL2, 2, "25545")),
                ("letters in the inclination", IssL1, Put(IssL2, 8, " 51.64x6")),
                ("eccentricity with a sign", IssL1, Put(IssL2, 26, "-006703")),
                ("blank eccentricity", IssL1, Put(IssL2, 26, "       ")),
                ("inclination over 180", IssL1, Put(IssL2, 8, "181.6416")),
                ("node over 360", IssL1, Put(IssL2, 17, "361.4627")),
                ("mean motion 0", IssL1, Put(IssL2, 52, " 0.00000000")),
                ("bad epoch day", Put(IssL1, 20, "000.51782528"), IssL2),
                ("bad bstar", Put(IssL1, 53, " 1x606-4"), IssL2),
                ("missing line", IssL1, null),
                ("tabs for spaces", IssL1.Replace(' ', '\t'), IssL2),
            };
            foreach (var b in bad)
                Assert.That(TleParser.TryParse("X", b.l1, b.l2, out _, out _), Is.False, b.why);

            // whole texts: only good pairs come out; an error page, HTML or junk gives none
            Assert.That(TleParser.ParseMany(IssText).Count, Is.EqualTo(1));
            Assert.That(TleParser.ParseMany(IssL1 + "\r\n" + IssL2 + "\r\n")[0].Name, Is.EqualTo("25544"), "no name line: the number");
            Assert.That(TleParser.ParseMany("0 ISS (ZARYA)\n" + IssL1 + "\n" + IssL2)[0].Name, Is.EqualTo(IssName), "3LE name");
            string mixed = "JUNK\n" + IssL1.Substring(0, 68) + "0\n" + IssL2 + "\n" + IssText + "1 garbage\n2 garbage\n";
            Assert.That(TleParser.ParseMany(mixed).Count, Is.EqualTo(1), "good pair kept, bad ones skipped");
            Assert.That(TleParser.ParseMany(ErrorPage).Count, Is.EqualTo(0));
            Assert.That(TleParser.ParseMany("No GP data found").Count, Is.EqualTo(0));
            Assert.That(TleParser.ParseMany("").Count, Is.EqualTo(0));
            Assert.That(TleParser.ParseMany(null).Count, Is.EqualTo(0));

            // Alpha-5 catalog numbers (past 99999): A0001 = 100001, Z9999 = 339999
            string a1 = Put(IssL1, 2, "A0001"), a2 = Put(IssL2, 2, "A0001");
            Assert.That(TleParser.TryParse("X", a1, a2, out var ta, out err), err);
            Assert.That(ta.CatalogNumber, Is.EqualTo(100001));
            Assert.That(TleParser.TryParse("X", Put(IssL1, 2, "I0001"), Put(IssL2, 2, "I0001"), out _, out _), Is.False, "no I in Alpha-5");
        }

        private const string ErrorPage =
            "<!DOCTYPE HTML PUBLIC \"-//W3C//DTD HTML 4.01//EN\">\n<HTML><HEAD><TITLE>Service Unavailable</TITLE></HEAD>\n" +
            "<BODY><h2>Service Unavailable</h2><hr><p>HTTP Error 503. The service is unavailable.</p></BODY></HTML>\n";

        // ---------------- the cache ----------------

        private sealed class FakeFetcher : ITleFetcher
        {
            public Func<string, string> Answer = url => null;
            public readonly List<string> Urls = new List<string>();
            public void Fetch(string url, Action<string> done)
            {
                Urls.Add(url);
                done(Answer(url));
            }
        }

        private static string TempDir()
        {
            string d = Path.Combine(Path.GetTempPath(), "sd-tle-" + Guid.NewGuid().ToString("N"));
            return d; // not created: the feed makes it when it keeps something
        }

        private static void Clean(string dir)
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }

        /// <summary>A night moment over the ISS's ground track near its 2008 epoch, and the place under it.</summary>
        private static (double jd, Location loc) IssOverheadAtNight()
        {
            Assert.That(TleParser.TryParse(IssName, IssL1, IssL2, out var t, out _));
            var o = new Sgp4(t);
            for (double m = 0; m < 2880; m += 1.0)
            {
                double jd = t.EpochJd + m / 1440.0;
                Assert.That(o.Propagate(m, out var r, out _));
                double lat = Math.Asin(r.Z / r.Length) * 180.0 / Math.PI;
                double lon = Coords.Norm360(Math.Atan2(r.Y, r.X) * 180.0 / Math.PI - AstroTime.GmstDeg(jd));
                if (lon > 180.0) lon -= 360.0;
                var loc = new Location { Id = "test", Name = "Test", LatDeg = lat, LonDegEast = lon, ExtinctionV = 0.2 };
                var f = SatelliteSim.Frame(jd, loc);
                if (f.SunAltDeg < -8.0 && f.SunAltDeg > -14.0 && SatelliteSim.LitFraction(r, f.Sun) >= 1.0) return (jd, loc);
            }
            Assert.Fail("no night pass found");
            return default;
        }

        [Test]
        public void RealSource_ShowsTheStationOverhead_WithItsRealName()
        {
            var (jd, loc) = IssOverheadAtNight();
            var src = new RealSatelliteSource(RealSatellites.Build(new[]
            {
                new KeyValuePair<string, List<Tle>>("stations", TleParser.ParseMany(IssText)),
            }));
            var pts = new List<SatellitePoint>();
            src.Fill(jd, loc, 6.0, pts);
            Assert.That(pts.Count, Is.EqualTo(1));
            Assert.That(pts[0].Name, Is.EqualTo(IssName));
            Assert.That(pts[0].Kind, Is.EqualTo(SatelliteKind.Real));
            Assert.That(pts[0].LogId, Is.EqualTo("satellite:norad-25544"));
            Assert.That(pts[0].Pos.AltDeg, Is.GreaterThan(80.0));
            Assert.That(pts[0].Mag, Is.InRange(-5.0, -2.0), "the ISS overhead in twilight is about -3 to -4");
            // in daylight nothing is seen
            pts.Clear();
            src.Fill(jd + 0.5, loc, 6.0, pts);
            var f = SatelliteSim.Frame(jd + 0.5, loc);
            if (f.SunAltDeg > SatelliteSim.SunDownDeg) Assert.That(pts.Count, Is.EqualTo(0));
        }

        [Test]
        public void RealSource_DockedShipShowsAsTheStation()
        {
            var (jd, loc) = IssOverheadAtNight();
            // a second object on the same orbit (a docked ship): one point, the station's
            string ship = "SOYUZ-MS 99\n" + Put(IssL1, 2, "99001") + "\n" + Put(IssL2, 2, "99001") + "\n";
            var src = new RealSatelliteSource(RealSatellites.Build(new[]
            {
                new KeyValuePair<string, List<Tle>>("stations", TleParser.ParseMany(ship + IssText)),
            }));
            Assert.That(src.Count, Is.EqualTo(2));
            var pts = new List<SatellitePoint>();
            src.Fill(jd, loc, 6.0, pts);
            Assert.That(pts.Count, Is.EqualTo(1));
            Assert.That(pts[0].Name, Is.EqualTo(IssName));
        }

        [Test]
        public void RealSource_TrainBeadsStaySeparate()
        {
            var (jd, loc) = IssOverheadAtNight();
            // a fresh Starlink train: beads ~3 km apart along the orbit (mean anomaly 0.0248 deg apart), all in the
            // starlink group: every bead is its own point (only stations-group objects are merged)
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < 5; i++)
            {
                string cat = (70000 + i).ToString("00000");
                string anom = (325.0288 + 0.0248 * i).ToString("000.0000", CultureInfo.InvariantCulture);
                sb.Append("STARLINK-").Append(70000 + i).Append('\n').Append(Put(IssL1, 2, cat)).Append('\n')
                  .Append(Put(Put(IssL2, 2, cat), 43, anom)).Append('\n');
            }
            var src = new RealSatelliteSource(RealSatellites.Build(new[]
            {
                new KeyValuePair<string, List<Tle>>("starlink", TleParser.ParseMany(sb.ToString())),
            }));
            var pts = new List<SatellitePoint>();
            src.Fill(jd, loc, 7.0, pts);
            Assert.That(pts.Count, Is.EqualTo(5), "five beads, five points");
            Assert.That(pts.Select(p => p.LogId).Distinct().Count(), Is.EqualTo(5));
        }

        /// <summary>
        /// The observer stands on the WGS-84 ellipsoid: a look angle computed here independently (geocentric latitude
        /// and radius of the ellipsoid point) matches Observe within 0.05 deg; a spherical Earth would be degrees off for
        /// a low satellite near the zenith.
        /// </summary>
        [Test]
        public void Observer_OnTheEllipsoid_LookAngleMatches()
        {
            const double a = 6378.137, f = 1.0 / 298.257223563, d2r = Math.PI / 180.0;
            double b = a * (1.0 - f);
            double jd = AstroTime.JulianDay(2026, 12, 15) + 19.0 / 24.0;
            foreach (double latDeg in new[] { 0.0, 41.0, -33.9, 60.0 })
            {
                var loc = new Location { Id = "t", Name = "t", LatDeg = latDeg, LonDegEast = 29.0 };
                var f0 = SatelliteSim.Frame(jd, loc);
                double th = AstroTime.LstDeg(jd, loc.LonDegEast) * d2r, ph = latDeg * d2r;
                // the ellipsoid point: geocentric latitude psi, radius rho
                double psi = Math.Atan((b * b) / (a * a) * Math.Tan(ph));
                double cp = Math.Cos(ph), sp = Math.Sin(ph);
                double rho = Math.Sqrt((Math.Pow(a * a * cp, 2) + Math.Pow(b * b * sp, 2)) / (Math.Pow(a * cp, 2) + Math.Pow(b * sp, 2)));
                var site = new Vec3d(rho * Math.Cos(psi) * Math.Cos(th), rho * Math.Cos(psi) * Math.Sin(th), rho * Math.Sin(psi));
                var up = new Vec3d(cp * Math.Cos(th), cp * Math.Sin(th), sp);
                var east = new Vec3d(-Math.Sin(th), Math.Cos(th), 0.0);
                var north = new Vec3d(-sp * Math.Cos(th), -sp * Math.Sin(th), cp);
                foreach (var (dLat, dLst, h) in new[] { (2.0, 1.0, 420.0), (-6.0, 4.0, 550.0), (10.0, -12.0, 1200.0) })
                {
                    // a satellite h km over a point near the observer (geocentric direction)
                    double sl = (latDeg + dLat) * d2r, st = th + dLst * d2r;
                    var r = new Vec3d(Math.Cos(sl) * Math.Cos(st), Math.Cos(sl) * Math.Sin(st), Math.Sin(sl)) * (a + h);
                    var v = r - site;
                    double alt = Math.Asin(v.Dot(up) / v.Length) / d2r;
                    double az = Coords.Norm360(Math.Atan2(v.Dot(east), v.Dot(north)) / d2r);
                    Assert.That(SatelliteSim.Observe(r, 3.0, f0, loc, out var p), $"lat {latDeg}");
                    Assert.That(p.Pos.AltDeg, Is.EqualTo(alt).Within(0.05), $"alt, lat {latDeg} {dLat}/{dLst}");
                    Assert.That(Coords.SeparationDeg(p.Pos, new Horizontal(alt, az)), Is.LessThan(0.05), $"direction, lat {latDeg}");
                    // a sphere of radius a at the geodetic latitude: degrees off at mid latitudes for a low satellite
                    if (latDeg == 41.0 && h < 500.0)
                    {
                        var vs = r - up * a;
                        double altS = Math.Asin(vs.Dot(up) / vs.Length) / d2r;
                        double azS = Coords.Norm360(Math.Atan2(vs.Dot(east), vs.Dot(north)) / d2r);
                        Assert.That(Coords.SeparationDeg(new Horizontal(altS, azS), new Horizontal(alt, az)), Is.GreaterThan(1.0), "the test bites");
                    }
                }
            }
        }

        [Test]
        public void Cache_WritesAtomically_AndReusesUnchangedOrbits()
        {
            string dir = TempDir();
            try
            {
                var feed = new SatelliteFeed(dir, null);
                string ship = "SOYUZ-MS 99\n" + Put(IssL1, 2, "99001") + "\n" + Put(IssL2, 2, "99001") + "\n";
                Assert.That(feed.Accept("stations", IssText + ship, T0));
                Assert.That(feed.Source(T0).Count, Is.EqualTo(2));
                Assert.That(feed.ReusedOrbits, Is.EqualTo(0));
                // a stale .tmp from a crash is cleaned; the file is replaced as a whole
                File.WriteAllText(Path.Combine(dir, "stations.tle.tmp"), "half a file");
                // refreshed with the ISS unchanged and the ship's elements changed: only the ship is set up again
                string ship2 = "SOYUZ-MS 99\n" + Put(IssL1, 2, "99001") + "\n" + Put(Put(IssL2, 2, "99001"), 43, "100.0000") + "\n";
                Assert.That(feed.Accept("stations", IssText + ship2, T0.AddDays(1)));
                Assert.That(Directory.GetFiles(dir, "*.tmp"), Is.Empty, "no temp file left");
                Assert.That(File.ReadAllText(Path.Combine(dir, "stations.tle")), Does.Contain("100.0000"));
                var src = feed.Source(T0.AddDays(1));
                Assert.That(src.Count, Is.EqualTo(2));
                Assert.That(feed.ReusedOrbits, Is.EqualTo(1), "the unchanged ISS keeps its orbit");
                // the parsed list is kept: the same source while nothing changes
                Assert.That(feed.Source(T0.AddDays(1.5)), Is.SameAs(src));
                // a new session reads the replaced files
                Assert.That(new SatelliteFeed(dir, null).Source(T0.AddDays(1)).Count, Is.EqualTo(2));
            }
            finally { Clean(dir); }
        }

        [Test]
        public void RealSource_CandidateSweepMissesNothing()
        {
            // 300 objects on the ISS's orbit shape spread around (nodes and anomalies): the per-frame candidates must
            // give exactly what a full propagation gives, second by second over 15 minutes
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < 300; i++)
            {
                string cat = (90000 + i).ToString("00000");
                string node = ((i * 37.0) % 360.0).ToString("000.0000", CultureInfo.InvariantCulture);
                string anom = ((i * 113.0) % 360.0).ToString("000.0000", CultureInfo.InvariantCulture);
                string l2 = Put(IssL2, 2, cat);
                l2 = Put(l2, 17, node);
                l2 = Put(l2, 43, anom);
                sb.Append("OBJ ").Append(i).Append('\n').Append(Put(IssL1, 2, cat)).Append('\n').Append(l2).Append('\n');
            }
            var tles = TleParser.ParseMany(sb.ToString());
            Assert.That(tles.Count, Is.EqualTo(300));
            var groups = new[] { new KeyValuePair<string, List<Tle>>("visual", tles) };
            var swept = new RealSatelliteSource(RealSatellites.Build(groups));
            var (jd0, loc) = IssOverheadAtNight();
            var a = new List<SatellitePoint>();
            var b = new List<SatellitePoint>();
            int seen = 0;
            for (int s = 0; s < 900; s++)
            {
                double jd = jd0 + s / 86400.0;
                swept.Fill(jd, loc, 7.0, a);
                var full = new RealSatelliteSource(RealSatellites.Build(groups)); // a fresh source sweeps everything
                full.Fill(jd, loc, 7.0, b);
                Assert.That(a.Select(p => p.LogId).OrderBy(x => x), Is.EqualTo(b.Select(p => p.LogId).OrderBy(x => x)), "second " + s);
                seen += a.Count;
                if (s == 0) Assert.That(swept.CandidateCount, Is.LessThan(300), "only those near the sky are propagated each frame");
            }
            Assert.That(seen, Is.GreaterThan(0));
        }

        [Test]
        public void BadOrMissingTlesMeanNoSatellites()
        {
            var (jd, loc) = IssOverheadAtNight();
            var pts = new List<SatellitePoint>();

            // nothing cached, offline: no satellites, nothing written
            string dir = TempDir();
            try
            {
                var off = new FakeFetcher { Answer = url => null };
                var feed = new SatelliteFeed(dir, off);
                feed.Tick(true, T0);
                Assert.That(off.Urls.Count, Is.EqualTo(3), "tried each group once");
                Assert.That(feed.Source(T0).Count, Is.EqualTo(0));
                feed.Source(T0).Fill(jd, loc, 6.0, pts);
                Assert.That(pts.Count, Is.EqualTo(0));
                Assert.That(Directory.Exists(dir), Is.False, "nothing cached");

                // an error page or junk instead of TLEs: refused, nothing cached
                var junk = new FakeFetcher { Answer = url => url.Contains("stations") ? ErrorPage : "1 nonsense\n2 nonsense\n<html>" };
                feed = new SatelliteFeed(dir, junk);
                feed.Tick(true, T0);
                Assert.That(junk.Urls.Count, Is.EqualTo(3));
                Assert.That(feed.Source(T0).Count, Is.EqualTo(0));
                Assert.That(Directory.Exists(dir) && Directory.GetFiles(dir).Length > 0, Is.False, "nothing cached");

                // a recent cache whose file was damaged: stale (fetched again), no satellites; a failed refetch waits 2 h
                Directory.CreateDirectory(dir);
                File.WriteAllText(Path.Combine(dir, "stations.tle"), "garbage\n" + IssL1.Substring(0, 40) + "\n");
                File.WriteAllText(Path.Combine(dir, "stations.fetched"), T0.ToString("o", CultureInfo.InvariantCulture));
                var again = new FakeFetcher { Answer = url => null };
                feed = new SatelliteFeed(dir, again);
                Assert.That(feed.IsFresh("stations", T0), Is.False, "parses to no TLEs: stale");
                Assert.That(feed.Source(T0).Count, Is.EqualTo(0));
                feed.Tick(true, T0.AddMinutes(1));
                Assert.That(again.Urls.Any(u => u.Contains("GROUP=stations")), "a damaged cache is fetched again");
                int n = again.Urls.Count;
                feed.Tick(true, T0.AddMinutes(30));
                Assert.That(again.Urls.Count, Is.EqualTo(n), "the 2 h wait after a failure still applies");
                // a damaged time stamp: treated as no cache
                File.WriteAllText(Path.Combine(dir, "stations.tle"), IssText);
                File.WriteAllText(Path.Combine(dir, "stations.fetched"), "not a time");
                feed = new SatelliteFeed(dir, null);
                Assert.That(feed.IsFresh("stations", T0), Is.False);
                Assert.That(feed.Source(T0).Count, Is.EqualTo(0));
                // a download that is too large is refused
                Assert.That(feed.Accept("stations", new string('1', SatelliteFeed.MaxChars + 1), T0), Is.False);
                // only the three groups
                Assert.That(feed.Accept("active", IssText, T0), Is.False);
            }
            finally { Clean(dir); }

            // a folder that cannot exist: still no crash, no satellites
            var nowhere = new SatelliteFeed(Path.Combine(TempDir(), "a\0b"), new FakeFetcher { Answer = url => IssText });
            Assert.DoesNotThrow(() => nowhere.Tick(true, T0));
            Assert.That(nowhere.Source(T0).Count, Is.EqualTo(0));
        }

        [Test]
        public void CacheRefreshesAfter3Days()
        {
            string dir = TempDir();
            try
            {
                var net = new FakeFetcher { Answer = url => IssText };
                var feed = new SatelliteFeed(dir, net);
                feed.Tick(true, T0);
                Assert.That(net.Urls, Is.EquivalentTo(SatelliteFeed.Groups.Select(SatelliteFeed.Url)));
                foreach (var u in net.Urls)
                {
                    var uri = new Uri(u);
                    Assert.That(uri.Scheme, Is.EqualTo("https"));
                    Assert.That(uri.Host, Is.EqualTo("celestrak.org"));
                }
                Assert.That(net.Urls.Any(u => u.Contains("GROUP=stations")) && net.Urls.Any(u => u.Contains("GROUP=visual")) && net.Urls.Any(u => u.Contains("GROUP=starlink")));
                Assert.That(feed.Source(T0).Count, Is.EqualTo(1), "one object in three groups is one satellite");
                var iss = feed.Source(T0).Satellites[0];
                Assert.That(iss.InStations && iss.InVisual && iss.InStarlink);
                Assert.That(iss.StdMag, Is.EqualTo(RealSatellites.IssStdMag));

                // within 3 days: no new download, from a new session too (the cache is on disk)
                feed.Tick(true, T0.AddDays(2.9));
                Assert.That(net.Urls.Count, Is.EqualTo(3));
                var later = new SatelliteFeed(dir, net);
                later.Tick(true, T0.AddDays(3.0));
                Assert.That(net.Urls.Count, Is.EqualTo(3), "exactly 3 days old still counts");
                Assert.That(later.Source(T0.AddDays(3.0)).Count, Is.EqualTo(1));

                // older than 3 days: downloaded again, and the new data is used
                later.Tick(true, T0.AddDays(3.01));
                Assert.That(net.Urls.Count, Is.EqualTo(6));
                Assert.That(later.FetchedUtc("stations"), Is.EqualTo(T0.AddDays(3.01)));
                Assert.That(later.Source(T0.AddDays(3.01)).Count, Is.EqualTo(1));

                // over 3 days old and the download fails: no satellites (old data is not used), and no retry for 2 hours
                var off = new FakeFetcher { Answer = url => null };
                var stale = new SatelliteFeed(dir, off);
                var t1 = T0.AddDays(6.5);
                stale.Tick(true, t1);
                Assert.That(off.Urls.Count, Is.EqualTo(3));
                Assert.That(stale.Source(t1).Count, Is.EqualTo(0));
                stale.Tick(true, t1.AddMinutes(30));
                Assert.That(off.Urls.Count, Is.EqualTo(3), "no hammering after a failure");
                stale.Tick(true, t1.AddHours(2.01));
                Assert.That(off.Urls.Count, Is.EqualTo(6), "tried again after 2 hours");
            }
            finally { Clean(dir); }
        }

        [Test]
        public void NeverDownloadsInGameTime()
        {
            string dir = TempDir();
            try
            {
                var net = new FakeFetcher { Answer = url => IssText };
                var feed = new SatelliteFeed(dir, net);
                for (int h = 0; h < 24 * 10; h += 6) feed.Tick(false, T0.AddHours(h));
                Assert.That(net.Urls.Count, Is.EqualTo(0));
                Assert.That(feed.FetchCount, Is.EqualTo(0));
                Assert.That(Directory.Exists(dir), Is.False);
                // Live sky on: now it downloads
                feed.Tick(true, T0);
                Assert.That(net.Urls.Count, Is.EqualTo(3));
                // back to game time with a stale cache: still nothing
                feed.Tick(false, T0.AddDays(10));
                Assert.That(net.Urls.Count, Is.EqualTo(3));
            }
            finally { Clean(dir); }
        }

        [Test]
        public void Brightness_ByClass()
        {
            Assert.That(TleParser.TryParse(IssName, IssL1, IssL2, out var iss, out _));
            Assert.That(RealSatellites.StdMag(iss, false, false), Is.EqualTo(-1.8));
            Assert.That(TleParser.TryParse("STARLINK-1007", Put(IssL1, 2, "44713"), Put(IssL2, 2, "44713"), out var low, out _));
            Assert.That(RealSatellites.PerigeeKm(low), Is.LessThan(450.0));
            Assert.That(RealSatellites.StdMag(low, false, true), Is.EqualTo(RealSatellites.StarlinkLowStdMag), "a low Starlink (fresh train) is brighter");
            var shell = Put(Put(IssL2, 2, "44713"), 52, "15.06400000");
            Assert.That(TleParser.TryParse("STARLINK-1007", Put(IssL1, 2, "44713"), shell, out var up, out _));
            Assert.That(RealSatellites.PerigeeKm(up), Is.InRange(500.0, 600.0));
            Assert.That(RealSatellites.StdMag(up, false, true), Is.EqualTo(RealSatellites.StarlinkStdMag));
            Assert.That(RealSatellites.StdMag(up, true, false), Is.EqualTo(RealSatellites.VisualStdMag), "the visual list's objects are bright");
            Assert.That(RealSatellites.StdMag(up, false, false), Is.EqualTo(RealSatellites.StarlinkStdMag), "known by its name too");
            Assert.That(TleParser.TryParse("CUBESAT", Put(IssL1, 2, "55555"), Put(shell, 2, "55555"), out var small, out _));
            Assert.That(RealSatellites.StdMag(small, false, false), Is.EqualTo(RealSatellites.SmallStdMag));
        }
    }
}
