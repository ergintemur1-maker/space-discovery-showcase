using System;
using System.IO;
using System.Linq;
using NUnit.Framework;

namespace StarDiscovery.Core.Tests
{
    public class SliceContentTests
    {
        static StarCatalog _cat;
        static StarCatalog Cat() => _cat ??= StarCatalog.LoadCsv(File.OpenText(Path.Combine(TestPaths.DataDir, "bsc5.csv")));
        static SkyModel Model() => new SkyModel(Cat());
        static ContentDb Db() => ContentDb.FromJson(File.ReadAllText(Path.Combine(TestPaths.DataDir, "content.json")));

        [Test] public void Sun_AcceptsOrange_ThroughTheFilter_AndHasCardTitles()
        {
            var c = Db();
            Assert.IsTrue(ClueTruth.ColorOk(c, "sun", 0.65, ColorClue.Orange));
            Assert.IsTrue(ClueTruth.ColorOk(c, "sun", 0.65, ColorClue.White));
            Assert.IsTrue(ClueTruth.ColorOk(c, "sun", 0.65, ColorClue.Yellow));
            Assert.IsFalse(ClueTruth.ColorOk(c, "sun", 0.65, ColorClue.Blue));
            Assert.AreEqual("Congrats! You discovered the Sun", c.Curated("sun").DiscoveryTitle);
            Assert.AreEqual("Congrats! You discovered the Moon", c.Curated("moon").DiscoveryTitle);
        }

        static readonly DateTime From = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);

        // Independent of StartDate: recomputes the three rules for one night from raw snapshots.
        static (bool moon, bool venus, bool mars) NightReport(SkyModel m, Location loc, DateTime startUtc)
        {
            var day = loc.JdUtToLocal(AstroTime.JulianDay(startUtc)).Date;
            var s21 = m.At(loc.LocalToJdUt(day.AddHours(21)), loc);
            var mh = s21.Moon.Horizontal;
            bool moon = mh.AltDeg > Math.Max(15.0, loc.MaskAltAt(mh.AzDeg)) && s21.Moon.IlluminatedFraction >= 0.3 && s21.Moon.IlluminatedFraction <= 0.9;
            bool venus = false, mars = false;
            for (int h = 17; h <= 30; h++)
            {
                var s = m.At(loc.LocalToJdUt(day.AddHours(h)), loc);
                var v = s.Bodies.First(b => b.Id == "planet:venus").Horizontal;
                var r = s.Bodies.First(b => b.Id == "planet:mars").Horizontal;
                if (v.AltDeg > Math.Max(10.0, loc.MaskAltAt(v.AzDeg)) && s.Sun.Horizontal.AltDeg < -6.0) venus = true;
                if (r.AltDeg > Math.Max(10.0, loc.MaskAltAt(r.AzDeg)) && s.Sun.Horizontal.AltDeg < -12.0) mars = true;
            }
            return (moon, venus, mars);
        }

        static Location WithMask(Location l, Func<int, double, double> f)
        {
            var mask = (double[])l.HorizonMaskDeg.Clone();
            for (int i = 0; i < mask.Length; i++) mask[i] = f(i * 360 / mask.Length, mask[i]); // f gets the whole degree (bin) of sample i
            return new Location { Id = l.Id, Name = l.Name, Country = l.Country, LatDeg = l.LatDeg, LonDegEast = l.LonDegEast, UtcOffsetHours = l.UtcOffsetHours, BaseNelm = l.BaseNelm, SeeingArcsec = l.SeeingArcsec, HorizonMaskDeg = mask, StreetlightAzDeg = l.StreetlightAzDeg, GlarePenalty = l.GlarePenalty };
        }

        [Test] public void ShippedNightQualifiesForEachBodyIndependently()
        {
            var c = Db(); var loc = c.Location("istanbul_street");
            var r = NightReport(Model(), loc, c.Data.Config.StartUtc);
            Assert.IsTrue(r.moon, "moon"); Assert.IsTrue(r.venus, "venus"); Assert.IsTrue(r.mars, "mars");
        }
        [Test] public void EasternRoofRaisedToSixtyMovesTheDate()
        {
            var c = Db(); var loc = c.Location("istanbul_street");
            var tall = WithMask(loc, (az, v) => az >= 60 && az <= 130 ? 60.0 : v);
            var r = StartDate.Find(Model(), tall, From, 760);
            Assert.IsTrue(!r.HasValue || r.Value > c.Data.Config.StartUtc, "date must move later or vanish");
            // On the shipped night Venus only clears the mask at 06:00, at az ~120, so the eastern roof hides it.
            Assert.IsFalse(NightReport(Model(), tall, c.Data.Config.StartUtc).venus);
        }
        [Test] public void MarsOnlyWall_HidesMarsKeepsVenus_FindMoves()
        {
            var c = Db(); var loc = c.Location("istanbul_street");
            // Whole-degree bins (all ten 0.1 deg samples of each) Mars uses on the shipped night (06:00-hour sweep: az 100.6, 112.8, 128.5, 150.2, 178.4)
            // are raised; bins 120/121 (Venus at 06:00, az 120.3) keep the street mask.
            var marsBins = new[] { 100, 101, 112, 113, 128, 129, 150, 151, 178, 179 };
            var wall = WithMask(loc, (az, v) => marsBins.Contains(az) ? 65.0 : v);
            var rep = NightReport(Model(), wall, c.Data.Config.StartUtc);
            Assert.IsTrue(rep.moon); Assert.IsTrue(rep.venus, "venus must still qualify"); Assert.IsFalse(rep.mars, "mars must be hidden");
            var r = StartDate.Find(Model(), wall, From, 760);
            Assert.AreNotEqual(c.Data.Config.StartUtc, r);
        }
        [Test] public void VenusOnlyWall_HidesVenusKeepsMars_FindMoves()
        {
            var c = Db(); var loc = c.Location("istanbul_street");
            var wall = WithMask(loc, (az, v) => (az == 120 || az == 121) ? 65.0 : v);
            var rep = NightReport(Model(), wall, c.Data.Config.StartUtc);
            Assert.IsTrue(rep.moon); Assert.IsFalse(rep.venus, "venus must be hidden"); Assert.IsTrue(rep.mars, "mars must still qualify");
            var r = StartDate.Find(Model(), wall, From, 760);
            Assert.AreNotEqual(c.Data.Config.StartUtc, r);
        }
        [Test] public void WallEastToSouthHidesMarsOnShippedNight()
        {
            var c = Db(); var loc = c.Location("istanbul_street");
            var wall = WithMask(loc, (az, v) => az >= 60 && az <= 190 ? 65.0 : v);
            Assert.IsFalse(NightReport(Model(), wall, c.Data.Config.StartUtc).mars);
            var r = StartDate.Find(Model(), wall, From, 760);
            Assert.IsTrue(!r.HasValue || r.Value > c.Data.Config.StartUtc);
        }

        [Test] public void StartDateFindReturnsUtcNightAtLocal21()
        {
            var loc = new Location { Id = "t", LatDeg = 41.0082, LonDegEast = 28.9784, UtcOffsetHours = 3, BaseNelm = 3, SeeingArcsec = 3, HorizonMaskDeg = new double[36] };
            var r = StartDate.Find(Model(), loc, From, 760);
            Console.WriteLine("START " + (r.HasValue ? r.Value.ToString("o") : "null"));
            Assert.IsTrue(r.HasValue);
            Assert.AreEqual(DateTimeKind.Utc, r.Value.Kind);
            Assert.AreEqual(18, r.Value.Hour);
            var s = Model().At(loc.LocalToJdUt(r.Value.AddHours(3)), loc);
            Assert.That(s.Moon.Horizontal.AltDeg, Is.GreaterThan(15));
            Assert.That(s.Moon.IlluminatedFraction, Is.InRange(0.3, 0.9));
        }
        [Test] public void StartDateNullWhenEverythingIsBehindTheMask()
        {
            var loc = new Location { Id = "w", LatDeg = 41.0082, LonDegEast = 28.9784, UtcOffsetHours = 3, BaseNelm = 3, SeeingArcsec = 3, HorizonMaskDeg = Enumerable.Repeat(90.0, 36).ToArray() };
            Assert.IsNull(StartDate.Find(Model(), loc, From, 760));
        }
        [Test] public void StartDateNoneWhenZeroDays() { var loc = new Location { LatDeg = 41, LonDegEast = 29, UtcOffsetHours = 3, HorizonMaskDeg = new double[36] }; Assert.IsNull(StartDate.Find(Model(), loc, From, 0)); }

        [Test] public void AllCuratedStarsExistAndAreBright() { foreach (var o in Db().Data.Objects.Where(x => x.BodyId.StartsWith("hr:"))) { Assert.IsTrue(Cat().TryGet(int.Parse(o.BodyId.Substring(3)), out var s), o.Name); Assert.That(s.VMag, Is.LessThanOrEqualTo(2.5), o.Name); } }
        [Test] public void GrantsReferToRealIds() { var c = Db(); foreach (var g in c.Data.Shop.SelectMany(i => i.Grants)) { if (g.StartsWith("telescope:")) Assert.IsNotNull(c.Telescope(g.Substring(10))); if (g.StartsWith("eyepiece:")) Assert.IsNotNull(c.Eyepiece(g.Substring(9))); if (g.StartsWith("location:")) Assert.IsNotNull(c.Location(g.Substring(9))); } }
        [Test] public void EveryArticleExists() { var c = Db(); var ids = c.Data.Encyclopedia.Select(e => e.Id).ToHashSet(); foreach (var a in c.Data.Kinds.Select(k => k.ArticleId).Concat(c.Data.Objects.Select(o => o.ArticleId))) Assert.IsTrue(ids.Contains(a), a); }
        [Test] public void CardLinesAreShort() { var c = Db(); foreach (var line in c.Data.Kinds.Select(k => k.CardLine).Concat(c.Data.Objects.Select(o => o.CardLine))) Assert.That(line.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length, Is.LessThanOrEqualTo(8), line); }
        [Test] public void RewardsCoverShop() { var c = Db(); int rewards = c.Data.Kinds.Sum(k => k.FirstFindReward) + c.Data.Objects.Sum(o => o.Reward); Assert.That(rewards, Is.GreaterThanOrEqualTo(c.Data.Shop.Sum(i => i.Price))); }
        [Test] public void StartDateMeetsCriteria() { var c = Db(); var loc = c.Location("istanbul_street"); Assert.AreEqual(StartDate.Find(Model(), loc, new DateTime(2026,12,1,0,0,0,DateTimeKind.Utc), 760), c.Data.Config.StartUtc); }

        [Test] public void ArticlesAreSensibleLength()
        {
            foreach (var e in Db().Data.Encyclopedia)
            {
                int n = e.Article.Split(new[] { ' ', '\n' }, StringSplitOptions.RemoveEmptyEntries).Length;
                Assert.That(n, Is.InRange(120, 250), e.Id);
                StringAssert.Contains("Sources:", e.Article, e.Id);
            }
        }
        [Test] public void IstanbulMaskHas3600Entries()
        {
            // 0.1 deg samples of the night panorama's alpha edge (tools/mask_from_alpha.py).
            var m = Db().Location("istanbul_street").HorizonMaskDeg;
            Assert.AreEqual(3600, m.Length);
            Assert.IsTrue(m.All(v => v >= 0 && v <= 90));
        }
        [Test] public void TowerBlocksItsAzimuth()
        {
            // The Galata tower is the street's most prominent peak: the 0.1 deg sample that stands highest above the
            // roofs 8 deg either side, searched all the way round (no hard-coded window), must stand 3 deg above both
            // and sit in the tower's sector (the scope inset covers az 150-170).
            var loc = Db().Location("istanbul_street");
            var m = loc.HorizonMaskDeg;
            double Prominence(int i) => m[i] - Math.Max(loc.MaskAltAt(i * 0.1 - 8.0), loc.MaskAltAt(i * 0.1 + 8.0));
            int t = Enumerable.Range(0, m.Length).OrderByDescending(Prominence).First();
            Assert.That(t * 0.1, Is.InRange(150.0, 170.0), "tower azimuth");
            Assert.That(Prominence(t), Is.GreaterThan(3.0));
        }
        [Test] public void ScopeStandFrontLeftOfDefaultView()
        {
            // The telescope stands 1 m away, 35 deg left of the default view (az 180, south) at both locations.
            var c = Db();
            foreach (var id in new[] { "istanbul_street", "alqueva" })
            {
                var st = c.Location(id).ScopeStand;
                Assert.IsNotNull(st, id);
                Assert.AreEqual(180.0 - 35.0, st.AzDeg, 1e-9, id);
                Assert.AreEqual(1.0, st.DistM, 1e-9, id);
                var (east, north) = st.OffsetEastNorth();
                Assert.AreEqual(Math.Sin(145.0 * Math.PI / 180.0), east, 1e-12, id);
                Assert.AreEqual(Math.Cos(145.0 * Math.PI / 180.0), north, 1e-12, id);
            }
            Assert.IsNull(new Location().ScopeStand, "a location without a stand has none");
        }
        [Test] public void MasksAndWordsAreSane()
        {
            var c = Db();
            Assert.AreEqual(3600, c.Location("istanbul_street").HorizonMaskDeg.Length);
            Assert.AreEqual(36, c.Location("alqueva").HorizonMaskDeg.Length);
            foreach (var o in c.Data.Objects) Assert.AreEqual(c.TrueWord(o.BodyId), o.Word, o.BodyId);
        }
    }
}
