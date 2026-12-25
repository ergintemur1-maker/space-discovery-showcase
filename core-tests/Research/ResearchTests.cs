using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;

namespace StarDiscovery.Core.Tests
{
    public class ResearchTests
    {
        static StarCatalog _cat;
        static StarCatalog Cat() => _cat ??= StarCatalog.LoadCsv(File.OpenText(Path.Combine(TestPaths.DataDir, "bsc5.csv")));

        static ContentDb Db() => new ContentDb(new ContentData
        {
            Objects = new List<CuratedObject>
            {
                new CuratedObject { BodyId = "hr:2061", Name = "Betelgeuse", Word = "Star" },
                new CuratedObject { BodyId = "hr:1713", Name = "Rigel", Word = "Star" },
            },
        });


        static (PlayerProgress p, ContentDb c, StarCatalog cat, LogEntry e) EntryWith(string bodyId, Equatorial pos)
        {
            var p = new PlayerProgress();
            var e = p.Logbook.Log(bodyId, new Observation { JdUt = 2461000.5, TruePosition = pos });
            return (p, Db(), Cat(), e);
        }

        static Equatorial StarPos(int hr)
        {
            Assert.IsTrue(Cat().TryGet(hr, out var s));
            return new Equatorial(s.RaDeg, s.DecDeg);
        }

        static (PlayerProgress p, ContentDb c, StarCatalog cat, LogEntry e) StarEntry(int hr) => EntryWith("hr:" + hr, StarPos(hr));

        static (PlayerProgress p, ContentDb c, StarCatalog cat, LogEntry e) PlanetEntry(Equatorial pos) => EntryWith("planet:mars", pos);

        static Equatorial Offset(LogEntry e, double d)
        {
            var t = e.Observations.OrderByDescending(o => o.JdUt).First().TruePosition;
            return new Equatorial(t.RaDeg, t.DecDeg + d);
        }

        [Test] public void Feb2026_Has20Rows() => Assert.AreEqual(20, PlanetTables.ForMonth(2026, 2).Count);

        [Test] public void Mar2026_Has25Rows() => Assert.AreEqual(25, PlanetTables.ForMonth(2026, 3).Count);

        [Test]
        public void RowMatchesEphemeris()
        {
            var row = PlanetTables.ForMonth(2026, 3).First(r => r.Planet == Planet.Mars && r.DateUtc.Day == 15);
            var s = PlanetEphemeris.Compute(Planet.Mars, AstroTime.TT(AstroTime.JulianDay(row.DateUtc)));
            Assert.AreEqual(s.Position.RaDeg / 15, row.RaHours, 1e-9);
            Assert.AreEqual(s.Position.DecDeg, row.DecDeg, 1e-9);
            Assert.AreEqual(s.Magnitude, row.Magnitude, 1e-9);
        }

        [Test]
        public void Rows_AreOrderedByDayThenPlanet_AtMidnightUtc()
        {
            var rows = PlanetTables.ForMonth(2026, 3);
            Assert.AreEqual(new DateTime(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc), rows[0].DateUtc);
            Assert.AreEqual(DateTimeKind.Utc, rows[0].DateUtc.Kind);
            Assert.AreEqual(Planet.Mercury, rows[0].Planet);
            Assert.AreEqual(Planet.Saturn, rows[4].Planet);
            Assert.AreEqual(8, rows[5].DateUtc.Day);
            Assert.AreEqual(new[] { 1, 8, 15, 22, 29 }, rows.Select(r => r.DateUtc.Day).Distinct().ToArray());
        }

        [Test]
        public void ForMonth_BadMonth_Throws() => Assert.Throws<ArgumentOutOfRangeException>(() => PlanetTables.ForMonth(2026, 13));

        [Test]
        public void Chart_PickTheLoggedStar_FoundIt_LearnsName_StoresTheClick()
        {
            var (p, c, cat, e) = StarEntry(2061);
            var click = Offset(e, 0.3);
            var r = StarChart.Match(e, click, p, c, cat);
            Assert.IsTrue(r.Matched);
            Assert.AreEqual("Betelgeuse", r.StarName);
            Assert.IsTrue(p.KnownNames.Contains("Betelgeuse"));
            Assert.IsTrue(e.LearnedNames.Contains("Betelgeuse"));
            Assert.IsTrue(e.ChartPosition.HasValue);
            Assert.AreEqual(click.RaDeg, e.ChartPosition.Value.RaDeg, 1e-12, "the click is stored, not the truth");
            Assert.AreEqual(click.DecDeg, e.ChartPosition.Value.DecDeg, 1e-12);
            Assert.IsFalse(r.NothingCatalogued);
            Assert.IsFalse(e.ChartNothingCatalogued);
        }

        [Test]
        public void Chart_StarEntry_NearbyButNotOnAStar_IsAMiss()
        {
            // 1.5 degrees off Betelgeuse used to match (2 degree tolerance); a star must now be picked
            var (p, c, cat, e) = StarEntry(2061);
            var r = StarChart.Match(e, Offset(e, 1.5), p, c, cat);
            Assert.IsFalse(r.Matched);
            Assert.IsNull(r.StarName);
            Assert.IsNull(e.ChartPosition);
        }

        [Test]
        public void Chart_StarEntry_PickingANeighbourWithin2Deg_IsNotHere()
        {
            // Rigel (HR 1713) logged; the player picks another chart star less than 2 degrees from it
            var rigel = StarPos(1713);
            StarRecord neighbour = default;
            bool found = false;
            foreach (var s in Cat().Stars)
            {
                if (s.Hr == 1713 || s.VMag > StarChart.ChartMagLimit) continue;
                double sep = Coords.SeparationDeg(new Equatorial(s.RaDeg, s.DecDeg), rigel);
                if (sep > 0.6 && sep < 2.0) { neighbour = s; found = true; break; }
            }
            Assert.IsTrue(found, "a chart star within 2 degrees of Rigel");
            var (p, c, cat, e) = StarEntry(1713);
            var at = new Equatorial(neighbour.RaDeg, neighbour.DecDeg);
            var r = StarChart.Match(e, at, p, c, cat);
            Assert.IsFalse(r.Matched, "a different star is Not here");
            Assert.IsNull(r.StarName);
            Assert.IsFalse(p.KnownNames.Contains("Rigel"));
            var counted = StarChart.Click(e, at, p, c, cat, Night1, Istanbul);
            Assert.IsFalse(counted.Matched);
            Assert.AreEqual(1, e.ChartMisses, "the wrong pick costs a try");
        }

        [Test]
        public void Chart_TryPick_FindsNearestChartStarWithinHalfADegree()
        {
            var b = StarPos(2061);
            Assert.IsTrue(StarChart.TryPick(new Equatorial(b.RaDeg, b.DecDeg + 0.2), Cat(), out var s));
            Assert.AreEqual(2061, s.Hr);
            Assert.IsFalse(StarChart.TryPick(new Equatorial(0, -89.9), Cat(), out _));
        }

        [Test]
        public void Chart_TooFar_NoMatch()
        {
            var (p, c, cat, e) = PlanetEntry(StarPos(2061));
            var r = StarChart.Match(e, Offset(e, 3.0), p, c, cat);
            Assert.IsFalse(r.Matched);
            Assert.IsNull(r.StarName);
            Assert.IsFalse(r.NothingCatalogued);
            Assert.IsNull(e.ChartPosition);
            Assert.IsEmpty(e.LearnedNames);
            Assert.IsFalse(p.KnownNames.Contains("Betelgeuse"));
        }

        [Test]
        public void Chart_EmptySpot_NothingCatalogued()
        {
            var (p, c, cat, e) = PlanetEntry(new Equatorial(0, -89.9));
            var r = StarChart.Match(e, new Equatorial(0, -89.9), p, c, cat);
            Assert.IsTrue(r.Matched && r.NothingCatalogued);
            Assert.IsTrue(e.ChartNothingCatalogued);
            Assert.IsNull(r.StarName);
            Assert.IsEmpty(e.LearnedNames);
        }

        [Test]
        public void Chart_MatchTwice_DoesNotDuplicateName()
        {
            var (p, c, cat, e) = StarEntry(2061);
            StarChart.Match(e, Offset(e, 0.2), p, c, cat);
            StarChart.Match(e, Offset(e, 0.2), p, c, cat);
            Assert.AreEqual(1, e.LearnedNames.Count(n => n == "Betelgeuse"));
        }

        [Test]
        public void Chart_NoObservations_Throws()
        {
            var p = new PlayerProgress();
            var e = new LogEntry { BodyId = "hr:2061" };
            Assert.Throws<ArgumentException>(() => StarChart.Match(e, new Equatorial(0, 0), p, Db(), Cat()));
        }

        [Test]
        public void Chart_UsesLatestObservationAsTruth()
        {
            var (p, c, cat, e) = PlanetEntry(StarPos(2061));
            e.Observations.Add(new Observation { JdUt = 2461000.5 + 5, TruePosition = new Equatorial(0, -89.9) });
            var r = StarChart.Match(e, new Equatorial(0, -89.9), p, c, cat);
            Assert.IsTrue(r.Matched);
            Assert.IsNull(r.StarName);
        }

        [Test]
        public void Chart_PlanetOnBrightStarSpot_NotNothingCatalogued()
        {
            // a planet sitting on a catalog star that is not curated: matched, no name, but not "nothing here"
            var (p, c, cat, e) = PlanetEntry(StarPos(2491 /* Sirius, not curated in this db */));
            var r = StarChart.Match(e, Offset(e, 0.2), p, c, cat);
            Assert.IsTrue(r.Matched);
            Assert.IsNull(r.StarName);
            Assert.IsFalse(r.NothingCatalogued);
        }

        [Test]
        public void Chart_Planet_Unchanged_2DegMatch_StoresTheClick()
        {
            var (p, c, cat, e) = PlanetEntry(new Equatorial(150.0, 13.0));
            var click = new Equatorial(151.2, 13.5);
            var r = StarChart.Match(e, click, p, c, cat);
            Assert.IsTrue(r.Matched);
            Assert.AreEqual(click.RaDeg, e.ChartPosition.Value.RaDeg, 1e-12);
            Assert.AreEqual(click.DecDeg, e.ChartPosition.Value.DecDeg, 1e-12);
            Assert.IsFalse(StarChart.Match(e, new Equatorial(153.0, 13.0), p, c, cat).Matched);
        }

        [Test]
        public void Chart_StarTooFaintForTheChart_NothingCatalogued()
        {
            int faint = Cat().Stars.First(s => s.VMag > 6.0).Hr;
            var (p, c, cat, e) = StarEntry(faint);
            var r = StarChart.Match(e, Offset(e, 0.5), p, c, cat);
            Assert.IsTrue(r.Matched && r.NothingCatalogued);
            Assert.IsNull(r.StarName);
        }

        [Test]
        public void ChartCentre_IsSaved()
        {
            var p = new PlayerProgress { ChartCentre = new Equatorial(120.5, -10.25) };
            var back = SaveGame.FromJson(SaveGame.ToJson(p));
            Assert.AreEqual(120.5, back.ChartCentre.Value.RaDeg, 1e-12);
            Assert.AreEqual(-10.25, back.ChartCentre.Value.DecDeg, 1e-12);
            Assert.IsNull(SaveGame.FromJson(SaveGame.ToJson(new PlayerProgress())).ChartCentre);
        }

        const double Istanbul = 3.0;
        // 2026-12-15 19:00 UT = 22:00 local; noon local = 09:00 UT
        const double Night1 = 2461024.2917;

        [Test]
        public void Chart_ThreeMissesThenBlocked_MatchStillCountsNothing()
        {
            var (p, c, cat, e) = StarEntry(2061);
            var wrong = Offset(e, 10);
            for (int i = 0; i < 3; i++)
            {
                var r = StarChart.Click(e, wrong, p, c, cat, Night1, Istanbul);
                Assert.IsFalse(r.Matched);
                Assert.IsFalse(r.Blocked);
                Assert.AreEqual(2 - i, r.TriesLeft);
            }
            var blocked = StarChart.Click(e, Offset(e, 0.1), p, c, cat, Night1, Istanbul);
            Assert.IsTrue(blocked.Blocked, "even the right spot is ignored after three misses");
            Assert.IsFalse(blocked.Matched);
            Assert.IsNull(e.ChartPosition);
            Assert.AreEqual(3, e.ChartMisses);
        }

        [Test]
        public void Chart_MissCounterResetsNextLocalNight_NotBeforeLocalNoon()
        {
            var (p, c, cat, e) = StarEntry(2061);
            for (int i = 0; i < 3; i++) StarChart.Click(e, Offset(e, 10), p, c, cat, Night1, Istanbul);
            // 10 h later (08:00 local next morning) is still the same night
            Assert.IsTrue(StarChart.Click(e, Offset(e, 0.1), p, c, cat, Night1 + 10.0 / 24, Istanbul).Blocked);
            // after local noon the night rolls over
            var r = StarChart.Click(e, Offset(e, 0.1), p, c, cat, Night1 + 15.0 / 24, Istanbul);
            Assert.IsFalse(r.Blocked);
            Assert.IsTrue(r.Matched);
        }

        [Test]
        public void Chart_MatchAfterTwoMisses_Works_AndFoundDoesNotUseATry()
        {
            var (p, c, cat, e) = StarEntry(2061);
            StarChart.Click(e, Offset(e, 10), p, c, cat, Night1, Istanbul);
            StarChart.Click(e, Offset(e, 10), p, c, cat, Night1, Istanbul);
            var r = StarChart.Click(e, Offset(e, 0.1), p, c, cat, Night1, Istanbul);
            Assert.IsTrue(r.Matched);
            Assert.AreEqual("Betelgeuse", r.StarName);
            Assert.AreEqual(1, r.TriesLeft);
            Assert.AreEqual(2, e.ChartMisses);
        }

        [Test]
        public void Chart_MissCounterIsSaved()
        {
            var (p, c, cat, e) = StarEntry(2061);
            StarChart.Click(e, Offset(e, 10), p, c, cat, Night1, Istanbul);
            var back = SaveGame.FromJson(SaveGame.ToJson(p)).Logbook.Entries[0];
            Assert.AreEqual(1, back.ChartMisses);
            Assert.AreEqual(StarChart.NightKey(Night1, Istanbul), back.ChartMissNight);
        }
    }
}
