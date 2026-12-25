using System;
using System.IO;
using System.Linq;
using NUnit.Framework;

namespace StarDiscovery.Core.Tests
{
    /// <summary>
    /// Plan 3 Task 4: meteor showers. Peaks from our table (IMO values, solar longitude J2000), the hourly-rate formula,
    /// the seeded meteors of a night, the word "Meteor", tracing a shower to its radiant and the Almanac's peaks.
    /// </summary>
    public class MeteorTests
    {
        private static double Jd(int y, int mo, int d, int h = 0, int mi = 0) => AstroTime.JulianDay(y, mo, d + (h + mi / 60.0) / 24.0);

        private static ContentDb Db() => ContentDb.FromJson(File.ReadAllText(Path.Combine(TestPaths.DataDir, "content.json")));

        private static MeteorShower S(string id) => MeteorShowers.Find(id);

        [Test]
        public void Table_IsTheBriefs()
        {
            Assert.AreEqual(8, MeteorShowers.All.Count);
            var p = S("perseids");
            Assert.AreEqual((140.0, 48.0, 58.0, 100.0, 5.0, 59.0, 2.5), (p.PeakSolarLonDeg, p.RaDeg, p.DecDeg, p.Zhr, p.HalfWidthDays, p.SpeedKms, p.PopulationIndex));
            var q = S("quadrantids");
            Assert.AreEqual((283.15, 230.0, 49.0, 110.0, 0.6, 41.0, 2.2), (q.PeakSolarLonDeg, q.RaDeg, q.DecDeg, q.Zhr, q.HalfWidthDays, q.SpeedKms, q.PopulationIndex));
            var e = S("eta_aquariids");
            Assert.AreEqual((45.5, 338.0, -1.0, 50.0, 4.0, 66.0), (e.PeakSolarLonDeg, e.RaDeg, e.DecDeg, e.Zhr, e.HalfWidthDays, e.SpeedKms));
            var g = S("geminids");
            Assert.AreEqual((262.2, 112.0, 33.0, 150.0, 2.0, 35.0), (g.PeakSolarLonDeg, g.RaDeg, g.DecDeg, g.Zhr, g.HalfWidthDays, g.SpeedKms));
            Assert.AreEqual(6.0, MeteorShowers.SporadicPerHour);
        }

        [Test]
        public void Perseids_PeakDate_2026()
        {
            double peak = MeteorShowers.PeakNear(S("perseids"), Jd(2026, 8, 12));
            var utc = AstroTime.ToDateTimeUtc(peak);
            TestContext.Out.WriteLine("Perseids 2026 peak " + utc.ToString("u"));
            Assert.AreEqual(140.0, MeteorShowers.SolarLongitudeDeg(peak), 1e-5);
            // The night of 12-13 August 2026 (IMO: maximum near 13 Aug, ~01h UT, lambda 140.0 J2000).
            Assert.That(peak, Is.InRange(Jd(2026, 8, 12, 18), Jd(2026, 8, 13, 8)));
            // Activity: 1 at the peak, half 5 days away.
            Assert.AreEqual(1.0, MeteorShowers.Activity(S("perseids"), peak), 1e-6);
            // (the Gaussian is in solar longitude; the Sun moves 0.958 deg a day in August, not the mean 0.986)
            Assert.AreEqual(0.5, MeteorShowers.Activity(S("perseids"), peak + 5.0), 0.03);
            Assert.AreEqual(0.5, MeteorShowers.Activity(S("perseids"), peak - 5.0), 0.03);
            // Geminids 2026: 14 Dec.
            double gem = MeteorShowers.PeakNear(S("geminids"), Jd(2026, 12, 14));
            TestContext.Out.WriteLine("Geminids 2026 peak " + AstroTime.ToDateTimeUtc(gem).ToString("u"));
            Assert.AreEqual(14, AstroTime.ToDateTimeUtc(gem).Day);
        }

        [Test]
        public void RateFormula_Values()
        {
            Assert.AreEqual(100.0, MeteorShowers.HourlyRate(100, 90, 6.5, 2.5), 1e-9, "the ZHR's own conditions");
            Assert.AreEqual(50.0, MeteorShowers.HourlyRate(100, 30, 6.5, 2.5), 1e-9, "radiant at 30 deg: half");
            Assert.AreEqual(40.0, MeteorShowers.HourlyRate(100, 90, 5.5, 2.5), 1e-9, "one magnitude brighter limit: / r");
            Assert.AreEqual(150.0 / Math.Pow(2.2, 3.5), MeteorShowers.HourlyRate(150, 90, 3.0, 2.2), 1e-9, "a city sky: about 9");
            Assert.AreEqual(0.0, MeteorShowers.HourlyRate(150, -5, 6.5, 2.2), "radiant below the horizon");
            // The Geminids' peak from Alqueva, radiant high: ~150 x sin h / 2.2^0.1.
            var alq = Db().Location("alqueva");
            double peak = MeteorShowers.PeakNear(S("geminids"), Jd(2026, 12, 14));
            double t = MeteorShowers.NightStartJdUt(MeteorShowers.NightKey(peak, alq), alq) + 14.0 / 24; // 02:00 local
            double h = MeteorShowers.RadiantAltDeg(S("geminids"), t, alq);
            Assert.Greater(h, 60);
            Assert.AreEqual(150 * MeteorShowers.Activity(S("geminids"), t) * Math.Sin(h * Math.PI / 180) / Math.Pow(2.2, 0.1),
                MeteorShowers.SeenRate(S("geminids"), t, alq, 6.4), 1e-9);
        }

        [Test]
        public void SameNightSameMeteors()
        {
            var alq = Db().Location("alqueva");
            int night = MeteorShowers.NightKey(Jd(2026, 12, 14, 0), alq);
            var a = MeteorShowers.Generate(night, alq);
            var b = MeteorShowers.Generate(night, alq);
            Assert.Greater(a.Count, 500, "the Geminids' night, faint ones included");
            Assert.AreEqual(a.Count, b.Count);
            for (int i = 0; i < a.Count; i++)
            {
                Assert.AreEqual(a[i].JdUt, b[i].JdUt);
                Assert.AreEqual(a[i].Start.RaDeg, b[i].Start.RaDeg);
                Assert.AreEqual(a[i].End.DecDeg, b[i].End.DecDeg);
                Assert.AreEqual(a[i].PeakMag, b[i].PeakMag);
                Assert.AreEqual(a[i].ShowerId, b[i].ShowerId);
            }
            Assert.AreSame(MeteorShowers.Night(night, alq), MeteorShowers.Night(night, alq), "cached");
            var next = MeteorShowers.Generate(night + 1, alq);
            Assert.AreNotEqual(a[0].JdUt, next[0].JdUt - 1.0, "another night, other meteors");

            // Shapes: durations 0.2-1 s, slower Geminids last longer than fast sporadic ones on average; paths point
            // away from the radiant; only dark-ish times.
            Assert.IsTrue(a.All(m => m.DurationSec >= 0.2 && m.DurationSec <= 1.0));
            Assert.IsTrue(a.All(m => m.PeakMag <= MeteorShowers.FaintestMag));
            var gem = a.Where(m => m.ShowerId == "geminids").ToList();
            Assert.Greater(gem.Count, a.Count / 2);
            foreach (var m in gem.Take(200))
                Assert.Greater(Coords.SeparationDeg(m.End, S("geminids").Radiant), Coords.SeparationDeg(m.Start, S("geminids").Radiant));
            Assert.IsTrue(a.All(m => MeteorShowers.SunAltDeg(m.JdUt, alq) < 1.0));
            Assert.IsTrue(a.Where(m => m.PeakMag < MeteorShowers.TrainMag).All(m => m.TrainSec >= 1.0 && m.TrainSec <= 2.0));
            Assert.IsTrue(a.Where(m => m.PeakMag >= MeteorShowers.TrainMag).All(m => m.TrainSec == 0.0));
        }

        [Test]
        public void CityShowsFewerThanDarkSite()
        {
            var c = Db();
            var alq = c.Location("alqueva");
            var ist = c.Location("istanbul_street");
            double peak = MeteorShowers.PeakNear(S("geminids"), Jd(2026, 12, 14));
            var (a0, a1) = MeteorShowers.DarkPart(MeteorShowers.NightKey(peak, alq), alq);
            var (i0, i1) = MeteorShowers.DarkPart(MeteorShowers.NightKey(peak, ist), ist);
            int dark = MeteorShowers.SeenBetween(a0, a1, alq).Count;
            int city = MeteorShowers.SeenBetween(i0, i1, ist).Count;
            TestContext.Out.WriteLine($"Geminids night: Alqueva {dark} seen ({(a1 - a0) * 24:0.0} h), Galata street {city} ({(i1 - i0) * 24:0.0} h)");
            Assert.Greater(dark, 300, "a dark site on the Geminids' night");
            Assert.Less(city, dark / 10, "few from the city street");
            Assert.Greater(city, 0, "but a few");

            // Each hour at the dark site: the formula's rate, a little less for extinction near the horizon.
            double t = a0 + 4.0 / 24;
            int hour = MeteorShowers.SeenBetween(t, t + 1.0 / 24, alq).Count;
            double hr = MeteorShowers.TotalSeenRate(t + 0.5 / 24, alq, MeteorShowers.NelmAt(t + 0.5 / 24, alq));
            TestContext.Out.WriteLine($"one hour: {hour} seen, HR formula {hr:0.0}");
            Assert.That(hour, Is.InRange(0.7 * hr - 3 * Math.Sqrt(hr), 1.0 * hr + 3 * Math.Sqrt(hr)));
        }

        [Test]
        public void Pick_NearThePath_WithinFiveSeconds()
        {
            var alq = Db().Location("alqueva");
            double peak = MeteorShowers.PeakNear(S("geminids"), Jd(2026, 12, 14));
            int night = MeteorShowers.NightKey(peak, alq);
            var list = MeteorShowers.Night(night, alq);
            var m = list.First(x => x.JdUt > MeteorShowers.DarkPart(night, alq).Start + 0.1 && x.PeakMag < 2 && MeteorShowers.IsSeen(x, alq, 6.4));
            var mid = MeteorShowers.Eq((MeteorShowers.Vec(m.Start) + MeteorShowers.Vec(m.End)).Normalized());
            Assert.AreSame(m, MeteorShowers.Pick(list, mid, m.EndJdUt + 4.0 / 86400, alq, 6.4, 5, 4));
            Assert.IsNull(MeteorShowers.Pick(list, mid, m.EndJdUt + 6.0 / 86400, alq, 6.4, 5, 4), "too late");
            var far = new Equatorial(mid.RaDeg + 30, Math.Max(-80, Math.Min(80, mid.DecDeg)));
            Assert.AreNotSame(m, MeteorShowers.Pick(list, far, m.EndJdUt + 1.0 / 86400, alq, 6.4, 5, 4), "far from the path");
            Assert.AreEqual(0.0, MeteorShowers.DistanceToPathDeg(m.Start, m.Start, m.End), 1e-6);
            var behind = MeteorShowers.Eq(MeteorShowers.Vec(m.Start) * 2 - MeteorShowers.Vec(m.End));
            Assert.AreEqual(Coords.SeparationDeg(behind, m.Start), MeteorShowers.DistanceToPathDeg(behind, m.Start, m.End), 1e-6, "behind the start: distance to the start");
            Assert.AreEqual(0.0, MeteorShowers.DistanceToPathDeg(mid, m.Start, m.End), 1e-6, "the middle is on the path");
        }

        [Test]
        public void MeteorWordTaughtOnce()
        {
            var c = Db();
            var alq = c.Location("alqueva");
            var p = NewGame.Create(c);
            int money = p.Money;
            int night = MeteorShowers.NightKey(Jd(2026, 12, 14), alq);
            var list = MeteorShowers.Night(night, alq);
            var r = MeteorSighting.Record(p, c, list[10], night, alq.Id, false);
            Assert.IsTrue(r.NewWord);
            Assert.AreEqual(MeteorSighting.CardTitle, r.CardTitle);
            Assert.AreEqual("A grain of dust burning up.", r.CardLine);
            Assert.AreEqual("meteor", r.ArticleId);
            Assert.AreEqual(80, r.MoneyDelta);
            Assert.AreEqual(money + 80, p.Money);
            Assert.IsTrue(p.KnownWords.Contains("Meteor"));
            Assert.IsTrue(EventWords.IsEvent("Meteor"), "never a report answer");
            Assert.IsNull(MeteorSighting.Record(p, c, list[10], night, alq.Id, false), "the same meteor again");
            var r2 = MeteorSighting.Record(p, c, list[11], night, alq.Id, false);
            Assert.IsFalse(r2.NewWord);
            Assert.AreEqual(0, r2.MoneyDelta);
            Assert.AreEqual(money + 80, p.Money);
            Assert.AreEqual(2, p.MeteorNotes.Count);
            // Another night: the old notes go.
            MeteorSighting.Record(p, c, MeteorShowers.Night(night + 1, alq)[0], night + 1, alq.Id, false);
            Assert.AreEqual(1, p.MeteorNotes.Count);
            // Saved and loaded.
            var back = SaveGame.FromJson(SaveGame.ToJson(p));
            Assert.AreEqual(1, back.MeteorNotes.Count);
            Assert.AreEqual(p.MeteorNotes[0].Start.RaDeg, back.MeteorNotes[0].Start.RaDeg);
            Assert.IsNotNull(SaveGame.FromJson("{\"Money\": 5}").MeteorNotes, "an old save");
            // Live sky: knowledge only.
            var q = NewGame.Create(c);
            var lr = MeteorSighting.Record(q, c, list[10], night, alq.Id, true);
            Assert.IsTrue(lr.NewWord);
            Assert.AreEqual(0, lr.MoneyDelta);
            Assert.AreEqual(c.Kind("Meteor").FirstFindReward, 80);
        }

        [Test]
        public void ThreeMeteorsTraceTheRadiant()
        {
            var c = Db();
            var alq = c.Location("alqueva");
            var p = NewGame.Create(c);
            int money = p.Money;
            double peak = MeteorShowers.PeakNear(S("geminids"), Jd(2026, 12, 14));
            int night = MeteorShowers.NightKey(peak, alq);
            var list = MeteorShowers.Night(night, alq);
            var gem = list.Where(m => m.ShowerId == "geminids").Take(3).ToList();
            var spo = list.First(m => m.ShowerId == null);
            var radiant = S("geminids").Radiant;
            double now = gem[2].JdUt + 0.01;

            MeteorSighting.Record(p, c, gem[0], night, alq.Id, false);
            MeteorSighting.Record(p, c, spo, night, alq.Id, false);
            Assert.AreEqual(MeteorSighting.NeedMoreText, MeteorSighting.Trace(p, c, radiant, now, alq, false).Message);
            MeteorSighting.Record(p, c, gem[1], night, alq.Id, false);
            var two = MeteorSighting.Trace(p, c, radiant, now, alq, false);
            Assert.AreEqual(MeteorSighting.MissText, two.Message, "3 notes, but only 2 from the Geminids");
            Assert.IsNull(two.Shower);
            MeteorSighting.Record(p, c, gem[2], night, alq.Id, false);
            int before = p.Money;

            // Their paths, traced back, meet at the radiant.
            foreach (var m in gem)
            {
                var back = MeteorShowers.Eq(MeteorShowers.Vec(m.Start) * 2 - MeteorShowers.Vec(m.End)); // a step backwards
                Assert.Less(Coords.SeparationDeg(back, radiant), Coords.SeparationDeg(m.Start, radiant));
            }
            var miss = MeteorSighting.Trace(p, c, new Equatorial(radiant.RaDeg + 40, radiant.DecDeg), now, alq, false);
            Assert.AreEqual(MeteorSighting.MissText, miss.Message);
            var near = new Equatorial(radiant.RaDeg + 5, radiant.DecDeg + 3);
            var hit = MeteorSighting.Trace(p, c, near, now, alq, false);
            Assert.AreEqual("Geminids", hit.Shower.Name);
            Assert.AreEqual("The Geminids.", hit.Message);
            Assert.AreEqual(MeteorSighting.ShowerReward, hit.Sighting.MoneyDelta);
            Assert.AreEqual(120, MeteorSighting.ShowerReward);
            Assert.AreEqual(before + 120, p.Money);
            Assert.AreEqual("Congrats! You found the Geminids", hit.Sighting.CardTitle);
            var ev = p.Logbook.Events.Single();
            Assert.AreEqual("shower:geminids:2026", ev.Id);
            Assert.AreEqual("Geminids", ev.Title);
            var again = MeteorSighting.Trace(p, c, radiant, now, alq, false);
            Assert.AreEqual("The Geminids again.", again.Message);
            Assert.IsNull(again.Sighting);
            Assert.AreEqual(before + 120, p.Money);
            Assert.AreEqual(money + 80 + 120, p.Money, "the word and the shower");
        }

        [Test]
        public void AlmanacListsShowerPeaks()
        {
            var c = Db();
            var ist = c.Location("istanbul_street");
            double from = Jd(2026, 12, 15, 18);
            Assert.IsFalse(Almanac.Upcoming(from, ist, 365).Any(e => e.Title.EndsWith(" meteors")), "not registered: eclipses only");
            MeteorShowers.RegisterAlmanac();
            try
            {
                MeteorShowers.RegisterAlmanac(); // once only
                Assert.AreEqual(1, Almanac.ExtraSources.Count(s => s == MeteorShowers.AlmanacSource));
                var list = Almanac.Upcoming(from, ist, 365);
                var showers = list.Where(e => e.Title.EndsWith(" meteors")).ToList();
                TestContext.Out.WriteLine(string.Join("\n", list.Select(e => e.Title + "  " + e.Line)));
                // A year from 15 Dec 2026: Ursids, Quadrantids ... Geminids 2027 (the 2026 Geminids peaked on the 14th).
                Assert.AreEqual(8, showers.Count);
                Assert.AreEqual("Ursids meteors", showers[0].Title);
                var per = showers.Single(e => e.Title == "Perseids meteors");
                Assert.AreEqual("12 Aug 2027", per.Line.Substring(0, 11));
                double perPeak = MeteorShowers.PeakNear(S("perseids"), Jd(2027, 8, 12));
                Assert.LessOrEqual(per.JdUt, perPeak + 0.5);
                Assert.Greater(per.EndJdUt, per.JdUt);
                Assert.Less(MeteorShowers.SunAltDeg(per.JdUt + 0.01, ist), -12, "from dusk");
                Assert.Less(MeteorShowers.SunAltDeg(per.EndJdUt - 0.01, ist), -12, "to dawn");
                foreach (var e in list) Assert.LessOrEqual(e.Title.Split(' ').Length, 3, e.Title);
                for (int i = 1; i < list.Count; i++) Assert.LessOrEqual(list[i - 1].JdUt, list[i].JdUt);
                // The night under way is still listed: from 23:00 on the Geminids' night 2026.
                double gemPeak = MeteorShowers.PeakNear(S("geminids"), Jd(2026, 12, 14));
                var (d0, _) = MeteorShowers.DarkPart(MeteorShowers.NightKey(gemPeak, ist), ist);
                Assert.IsTrue(Almanac.Upcoming(d0 + 0.1, ist, 30).Any(e => e.Title == "Geminids meteors" && e.JdUt == d0));
            }
            finally { Almanac.ExtraSources.Remove(MeteorShowers.AlmanacSource); }
            Assert.AreEqual(0, Almanac.ExtraSources.Count);
        }
    }
}
