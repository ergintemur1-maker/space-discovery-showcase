using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;

namespace StarDiscovery.Core.Tests
{
    /// <summary>
    /// Tonight's sky: the night scan, bodies up, close meetings, Algol's dips and planets at their best.
    /// Real events (dates from memory, checked per ruling R1 against NASA if a test fails):
    /// the great Jupiter-Saturn conjunction of 2020-12-21, Venus-Jupiter of 2023-03-01, the Moon and Mars on 2022-12-07
    /// (Mars was occulted the next morning UT), oppositions of Mars 2022-12-08, Jupiter 2026-01-10, Saturn 2026-10-04,
    /// Venus's greatest eastern elongation 2023-06-04.
    /// </summary>
    public class SkyEventsTests
    {
        // Istanbul without buildings (flat horizon), UTC+3, a dark-sky limit.
        private static readonly Location Open = new Location { Id = "open", Name = "Open", LatDeg = 41.026, LonDegEast = 28.974, UtcOffsetHours = 3, BaseNelm = 6.0 };

        private static List<NamedStar> _stars;
        private static StarCatalog _cat;

        private static StarCatalog Cat() => _cat ??= StarCatalog.LoadCsv(File.OpenText(Path.Combine(TestPaths.DataDir, "bsc5.csv")));

        private static List<NamedStar> Stars() => _stars ??= NamedStar.FromContent(
            ContentDb.FromJson(File.ReadAllText(Path.Combine(TestPaths.DataDir, "content.json"))), Cat());

        private static double Jd(int y, int mo, int d, int h = 0) => AstroTime.JulianDay(y, mo, d + h / 24.0);

        /// <summary>The night key of the evening of a local date (20:00 local).</summary>
        private static int Night(int y, int mo, int d, Location loc) => MeteorShowers.NightKey(Jd(y, mo, d, 20) - loc.UtcOffsetHours / 24.0, loc);

        private static NightScan Scan(int y, int mo, int d) => NightScan.For(Night(y, mo, d, Open), Open, Stars());

        private static int SampleAt(NightScan s, double jd) => (int)Math.Round((jd - s.DarkStart) / NightScan.StepDays);

        private static double Limit(string a, string b)
        {
            bool aPlanet = a.StartsWith("planet:"), bPlanet = b.StartsWith("planet:");
            if (a == "moon") return SkyEvents.MoonMeetDeg;
            if (aPlanet && bPlanet) return SkyEvents.PlanetMeetDeg;
            Assert.That(aPlanet && b.StartsWith("hr:") || bPlanet && a.StartsWith("hr:"), a + " / " + b + " is not a meeting pair");
            return SkyEvents.PlanetStarDeg;
        }

        private static bool VisibleAt(NightScan s, int i, string id)
        {
            var solar = s.Solar(i).FirstOrDefault(b => b.Id == id);
            if (solar != null) return s.Visible(i, solar);
            int k = s.Stars.ToList().FindIndex(x => x.BodyId == id);
            Assert.That(k, Is.GreaterThanOrEqualTo(0), id);
            double mag = id == VariableStars.Algol.BodyId ? VariableStars.Magnitude(VariableStars.Algol, s.Stars[k].VMag, s.Time(i)) : s.Stars[k].VMag;
            return s.StarVisible(i, k, mag);
        }

        [Test]
        public void NamedStarsAreTheCuratedStars()
        {
            var stars = Stars();
            Assert.AreEqual(26, stars.Count);
            Assert.That(stars.All(s => s.BodyId.StartsWith("hr:")));
            var algol = stars.Single(s => s.BodyId == "hr:936");
            Assert.AreEqual(VariableStars.Algol.RaDeg, algol.RaDeg, 1e-6);
            Assert.AreEqual(VariableStars.Algol.DecDeg, algol.DecDeg, 1e-6);
        }

        [Test]
        public void ScanUsesTheSkyRules()
        {
            var s = Scan(2026, 12, 15);
            Assert.Greater(s.Count, 50);
            Assert.AreEqual(s.DarkStart, s.Time(0), 1e-9);
            Assert.LessOrEqual(s.Time(s.Count - 1), s.DarkEnd + 1e-9);
            var model = new SkyModel(Cat());
            foreach (int i in new[] { 0, s.Count / 2, s.Count - 1 })
            {
                double jd = s.Time(i);
                Assert.AreEqual(MeteorShowers.NelmAt(jd, Open), s.LimitAt(i), 1e-9, "the naked-eye limit is NelmAt");
                var snap = model.At(jd, Open);
                for (int k = 0; k < s.Stars.Count; k++)
                {
                    var b = snap.Bodies.First(x => x.Id == s.Stars[k].BodyId);
                    Assert.AreEqual(b.Horizontal.AltDeg, s.Star(i, k).AltDeg, 1e-9, b.Id);
                    Assert.AreEqual(b.Horizontal.AzDeg, s.Star(i, k).AzDeg, 1e-9, b.Id);
                    Assert.AreEqual(SkyQuery.IsVisible(snap, b, s.LimitAt(i)), s.StarVisible(i, k, b.Magnitude), b.Id);
                }
                for (int j = 1; j < SkyModel.SolarSystemCount; j++)
                    Assert.AreEqual(SkyQuery.IsVisible(snap, snap.Bodies[j], s.LimitAt(i)), s.Visible(i, s.Solar(i)[j]), snap.Bodies[j].Id);
            }
            var scope = NightScan.For(s.NightKey, Open, Stars(), 100.0);
            Assert.AreEqual(Optics.LimitingMagnitude(s.LimitAt(3), 100.0), scope.LimitAt(3), 1e-9, "through the telescope");
        }

        [Test]
        public void RealMeetings()
        {
            var jupSat = SkyEvents.Meetings(Scan(2020, 12, 21)).Single(w => w.BodyIds.Contains("planet:saturn") && w.BodyIds.Contains("planet:jupiter"));
            Assert.Less(jupSat.SeparationDeg, 0.3);

            var venJup = SkyEvents.Meetings(Scan(2023, 3, 1)).Single(w => w.BodyIds.Contains("planet:venus") && w.BodyIds.Contains("planet:jupiter"));
            Assert.Less(venJup.SeparationDeg, 1.0);
            CollectionAssert.AreEqual(new[] { "planet:venus", "planet:jupiter" }, venJup.BodyIds, "brighter first");

            var moonMars = SkyEvents.Meetings(Scan(2022, 12, 7)).Single(w => w.BodyIds.Contains("planet:mars") && w.BodyIds.Contains("moon"));
            CollectionAssert.AreEqual(new[] { "moon", "planet:mars" }, moonMars.BodyIds);
            Assert.Less(moonMars.SeparationDeg, 1.0);
        }

        [Test]
        public void MeetingsRespectTheirRules()
        {
            int n = 0;
            int first = Night(2026, 12, 1, Open);
            for (int night = first; night < first + 30; night++)
            {
                var s = NightScan.For(night, Open, Stars());
                var seen = new HashSet<string>();
                foreach (var w in SkyEvents.Meetings(s))
                {
                    n++;
                    Assert.AreEqual(2, w.BodyIds.Length);
                    string a = w.BodyIds[0], b = w.BodyIds[1];
                    Assert.IsTrue(seen.Add(a + "|" + b), a + " / " + b + " twice on night " + night);
                    double limit = Limit(a, b);
                    Assert.LessOrEqual(w.SeparationDeg, limit);
                    Assert.GreaterOrEqual((w.EndJdUt - w.StartJdUt) * 1440.0, SkyEvents.MinMeetMinutes - 1e-6);
                    Assert.That(w.BestJdUt, Is.InRange(w.StartJdUt, w.EndJdUt));
                    for (int i = SampleAt(s, w.StartJdUt); i <= SampleAt(s, w.EndJdUt); i++)
                    {
                        Assert.IsTrue(VisibleAt(s, i, a) && VisibleAt(s, i, b), a + " / " + b + " both visible through the window");
                        var ha = HorizontalOf(s, i, a);
                        var hb = HorizontalOf(s, i, b);
                        Assert.LessOrEqual(Coords.SeparationDeg(ha, hb), limit + 1e-9);
                        Assert.GreaterOrEqual(Coords.SeparationDeg(ha, hb), w.SeparationDeg - 1e-9, "Best is the closest");
                    }
                    Assert.AreEqual(HorizontalOf(s, SampleAt(s, w.BestJdUt), a).AzDeg, w.AzDeg, 1e-9, "where the first body is at Best");
                }
            }
            Assert.Greater(n, 0, "a month has meetings");
        }

        private static Horizontal HorizontalOf(NightScan s, int i, string id)
        {
            var solar = s.Solar(i).FirstOrDefault(b => b.Id == id);
            if (solar != null) return solar.Horizontal;
            return s.Star(i, s.Stars.ToList().FindIndex(x => x.BodyId == id));
        }

        [Test]
        public void BodiesUpNeedAnHour()
        {
            int first = Night(2026, 12, 1, Open), total = 0;
            for (int night = first; night < first + 10; night++)
            {
                var s = NightScan.For(night, Open, Stars());
                var up = SkyEvents.BodiesUp(s);
                total += up.Count;
                for (int j = 1; j < up.Count; j++) Assert.LessOrEqual(up[j - 1].Magnitude, up[j].Magnitude, "brightest first");
                foreach (var w in up)
                {
                    string id = w.BodyIds.Single();
                    Assert.That(id == "moon" || id.StartsWith("planet:"), id);
                    Assert.GreaterOrEqual((w.EndJdUt - w.StartJdUt) * 1440.0, SkyEvents.MinUpMinutes - 1e-6, id);
                    int a = SampleAt(s, w.StartJdUt), b = SampleAt(s, w.EndJdUt);
                    double best = double.NegativeInfinity;
                    for (int i = a; i <= b; i++)
                    {
                        Assert.IsTrue(VisibleAt(s, i, id), id + " visible through its window");
                        best = Math.Max(best, HorizontalOf(s, i, id).AltDeg);
                    }
                    Assert.AreEqual(best, HorizontalOf(s, SampleAt(s, w.BestJdUt), id).AltDeg, 1e-9, "Best is the highest");
                    Assert.AreEqual(a == 0, w.UpAtStart);
                    Assert.AreEqual(b == s.Count - 1, w.UpAtEnd);
                }
            }
            Assert.Greater(total, 10);
        }

        [Test]
        public void PlanetsAtTheirBest()
        {
            var best = SkyEvents.PlanetsBest(Jd(2022, 9, 1), Jd(2027, 1, 1));
            for (int i = 1; i < best.Count; i++) Assert.LessOrEqual(best[i - 1].JdUt, best[i].JdUt);
            void Near(string id, double jd, double tol)
            {
                Assert.That(best.Any(b => b.PlanetId == id && Math.Abs(b.JdUt - jd) <= tol),
                    id + " near " + AstroTime.ToDateTimeUtc(jd).ToString("yyyy-MM-dd") + ": " + string.Join(", ",
                        best.Where(b => b.PlanetId == id).Select(b => AstroTime.ToDateTimeUtc(b.JdUt).ToString("yyyy-MM-dd"))));
            }
            Near("planet:jupiter", Jd(2026, 1, 10), 2);
            Near("planet:saturn", Jd(2026, 10, 4), 2);
            Near("planet:mars", Jd(2022, 12, 8), 2);
            Near("planet:venus", Jd(2023, 6, 4), 3);
        }

        [Test]
        public void AlgolDipsInTheDark()
        {
            int first = Night(2026, 12, 1, Open), dips = 0;
            var algol = VariableStars.Algol;
            for (int night = first; night < first + 60; night++)
            {
                var s = NightScan.For(night, Open, Stars());
                var minima = VariableStars.MinimaBetween(algol, s.DarkStart, s.DarkEnd);
                var w = SkyEvents.AlgolDip(s);
                if (w == null) continue;
                dips++;
                CollectionAssert.AreEqual(new[] { algol.BodyId }, w.BodyIds);
                Assert.That(minima.Contains(w.BestJdUt), "Best is a minimum inside the dark part");
                Assert.AreEqual(5.0, (w.EndJdUt - w.StartJdUt) * 24.0, 1e-6); // JD arithmetic: ~1e-8 h
                Assert.AreEqual(w.BestJdUt, 0.5 * (w.StartJdUt + w.EndJdUt), 1e-9);
                int k = s.Stars.ToList().FindIndex(x => x.BodyId == algol.BodyId);
                Assert.AreEqual(VariableStars.Magnitude(algol, s.Stars[k].VMag, w.BestJdUt), w.Magnitude, 1e-12);
                Assert.Greater(w.Magnitude, 3.3, "at its faintest");
                Assert.IsTrue(s.StarVisible(Math.Min(s.Count - 1, SampleAt(s, w.BestJdUt)), k, w.Magnitude), "visible at its faintest");
            }
            Assert.GreaterOrEqual(dips, 5);
        }

        [Test]
        public void NoDarkNightNoWindows()
        {
            var tromso = new Location { Id = "tromso", Name = "Tromso", LatDeg = 69.65, LonDegEast = 18.96, UtcOffsetHours = 2, BaseNelm = 6.0 };
            var s = NightScan.For(Night(2026, 6, 21, tromso), tromso, Stars());
            Assert.AreEqual(0, s.Count);
            Assert.IsEmpty(SkyEvents.BodiesUp(s));
            Assert.IsEmpty(SkyEvents.Meetings(s));
            Assert.IsNull(SkyEvents.AlgolDip(s));
        }
    }
}
