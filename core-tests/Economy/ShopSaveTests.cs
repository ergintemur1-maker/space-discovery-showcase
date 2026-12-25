using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace StarDiscovery.Core.Tests
{
    public class ShopSaveTests
    {
        private static (PlayerProgress, ContentDb) Fresh(int money)
        {
            var d = new ContentData
            {
                Shop = new List<ShopItem>
                {
                    new ShopItem { Id = "solar_filter", Name = "Solar filter", Kind = ItemKind.Filter, Price = 120, Grants = new[] { "solar_filter" } },
                    new ShopItem { Id = "book_planet_tables", Name = "Planet tables", Kind = ItemKind.Book, Price = 200, Grants = new[] { "names:Mercury,Venus,Mars,Jupiter,Saturn" } },
                    new ShopItem { Id = "scope_80", Name = "80 mm scope", Kind = ItemKind.Telescope, Price = 600, Grants = new[] { "telescope:scope_80", "eyepiece:ep_6" } },
                    new ShopItem { Id = "office_alqueva", Name = "Alqueva office", Kind = ItemKind.Location, Price = 1400, Grants = new[] { "location:alqueva" } },
                    new ShopItem { Id = "bad", Name = "Bad", Kind = ItemKind.Book, Price = 1, Grants = new[] { "wat:x" } },
                },
                Telescopes = new List<TelescopeSpec> { new TelescopeSpec { Id = "scope_50" }, new TelescopeSpec { Id = "scope_80" } },
                Eyepieces = new List<EyepieceSpec> { new EyepieceSpec { Id = "ep_25" }, new EyepieceSpec { Id = "ep_10" }, new EyepieceSpec { Id = "ep_6" } },
                Locations = new List<Location> { new Location { Id = "istanbul_street" }, new Location { Id = "alqueva" } },
                Config = new GameConfig
                {
                    StartMoney = 0, StartLocationId = "istanbul_street", StarterTelescopeId = "scope_50",
                    StarterEyepieceIds = new[] { "ep_25", "ep_10" },
                    StartUtc = new DateTime(2026, 12, 1, 18, 0, 0, DateTimeKind.Utc),
                },
            };
            var c = new ContentDb(d);
            var p = NewGame.Create(c);
            p.Money = money;
            return (p, c);
        }

        internal static PlayerProgress PlayedSome()
        {
            var (p, c) = Fresh(0);
            var o = new Observation
            {
                JdUt = 2461381.25, LocationId = "istanbul_street", TelescopeId = "scope_50", EyepieceId = "ep_25", Magnification = 12,
                TruePosition = new Equatorial(123.5, -20.25), AltDeg = 40, ColorBV = 0.6,
                BodyType = BodyType.Planet, TrueShape = VisibleShape.SmallDisc,
                JudgedColor = ColorClue.Orange, JudgedTwinkle = null, JudgedShape = ShapeSeen.Ball,
                Sketch = new List<SketchStar> { new SketchStar { DxDeg = 0.1, DyDeg = -0.2, Mag = 7 } },
            };
            var e = p.Logbook.Log("planet:mars", o);
            e.ChartPosition = new Equatorial(10.5, 20.5);
            e.LearnedNames.Add("Mars");
            p.KnownWords.Add("Planet");
            p.Discovered.Add("planet:mars");
            p.JdUt = 2461400.123456;
            p.Money = 77;
            return p;
        }

        [Test] public void Buy_NotEnoughMoney() { var (p, c) = Fresh(100); Assert.AreEqual(BuyResult.NotEnoughMoney, Shop.Buy("book_planet_tables", p, c)); Assert.AreEqual(100, p.Money); }
        [Test] public void Buy_Book_GrantsNames() { var (p, c) = Fresh(250); Assert.AreEqual(BuyResult.Ok, Shop.Buy("book_planet_tables", p, c)); Assert.AreEqual(50, p.Money); Assert.IsTrue(p.KnownNames.Contains("Mars")); Assert.AreEqual(BuyResult.AlreadyOwned, Shop.Buy("book_planet_tables", p, c)); Assert.AreEqual(50, p.Money); }
        [Test] public void Buy_Office_Moves() { var (p, c) = Fresh(5000); Shop.Buy("office_alqueva", p, c); Assert.AreEqual("alqueva", p.LocationId); Assert.IsTrue(p.Owned.Contains("alqueva")); }
        [Test] public void Buy_Telescope_Equips() { var (p, c) = Fresh(5000); Shop.Buy("scope_80", p, c); Assert.AreEqual("scope_80", p.TelescopeId); Assert.IsTrue(p.Owned.Contains("ep_6")); Assert.AreEqual("ep_25", p.EyepieceId); Assert.IsTrue(p.Owned.Contains("scope_80")); }
        [Test] public void Buy_SolarFilter_Owned() { var (p, c) = Fresh(500); Shop.Buy("solar_filter", p, c); Assert.IsTrue(p.Owned.Contains("solar_filter")); Assert.AreEqual(380, p.Money); }
        [Test] public void Buy_UnknownItemThrows() { var (p, c) = Fresh(500); Assert.Throws<ArgumentException>(() => Shop.Buy("nope", p, c)); }
        [Test] public void Buy_UnknownGrantThrows() { var (p, c) = Fresh(500); var ex = Assert.Throws<InvalidOperationException>(() => Shop.Buy("bad", p, c)); StringAssert.Contains("wat", ex.Message); }

        [Test] public void NewGame_Values()
        {
            var (p, c) = Fresh(0);
            Assert.AreEqual("istanbul_street", p.LocationId); Assert.AreEqual("scope_50", p.TelescopeId); Assert.AreEqual("ep_25", p.EyepieceId);
            CollectionAssert.AreEquivalent(new[] { "istanbul_street", "scope_50", "ep_25", "ep_10" }, p.Owned);
            CollectionAssert.AreEquivalent(new[] { "Sun", "Moon" }, p.KnownNames);
            Assert.AreEqual(AstroTime.JulianDay(new DateTime(2026, 12, 1, 18, 0, 0, DateTimeKind.Utc)), p.JdUt);
            Assert.AreEqual(0, p.TutorialStep); Assert.IsFalse(p.SolarFilterOn);
        }

        [Test] public void NewGame_NonUtcThrows()
        {
            var (_, c) = Fresh(0);
            c.Data.Config.StartUtc = new DateTime(2026, 12, 1, 18, 0, 0, DateTimeKind.Local);
            Assert.Throws<ArgumentException>(() => NewGame.Create(c));
        }

        [Test] public void Save_RoundTrip() { var p = PlayedSome(); var back = SaveGame.FromJson(SaveGame.ToJson(p)); Assert.AreEqual(p.JdUt, back.JdUt); Assert.AreEqual(p.Logbook.Entries[0].Observations[0].JudgedColor, back.Logbook.Entries[0].Observations[0].JudgedColor); CollectionAssert.AreEquivalent(p.KnownWords, back.KnownWords); }

        [Test] public void Save_KeepsNullsAndPositions()
        {
            var back = SaveGame.FromJson(SaveGame.ToJson(PlayedSome()));
            var e = back.Logbook.Entries[0]; var o = e.Observations[0];
            Assert.IsNull(o.JudgedTwinkle); Assert.AreEqual(ShapeSeen.Ball, o.JudgedShape);
            Assert.IsTrue(e.ChartPosition.HasValue); Assert.AreEqual(10.5, e.ChartPosition.Value.RaDeg); Assert.AreEqual(20.5, e.ChartPosition.Value.DecDeg);
            Assert.AreEqual(123.5, o.TruePosition.RaDeg); Assert.AreEqual(-20.25, o.TruePosition.DecDeg);
            Assert.AreEqual(1, o.Sketch.Count); Assert.AreEqual(-0.2, o.Sketch[0].DyDeg);
            Assert.AreEqual(BodyType.Planet, o.BodyType);
        }

        [Test] public void Save_NullChartPositionStaysNull()
        {
            var p = PlayedSome(); p.Logbook.Entries[0].ChartPosition = null;
            Assert.IsFalse(SaveGame.FromJson(SaveGame.ToJson(p)).Logbook.Entries[0].ChartPosition.HasValue);
        }

        [Test] public void Save_ReplacesDefaultKnownNames()
        {
            var p = PlayedSome(); p.KnownNames.Clear(); p.KnownNames.Add("Mars");
            CollectionAssert.AreEquivalent(new[] { "Mars" }, SaveGame.FromJson(SaveGame.ToJson(p)).KnownNames);
            var q = PlayedSome(); q.Owned.Add("x");
            var back = SaveGame.FromJson(SaveGame.ToJson(q));
            CollectionAssert.AreEquivalent(q.Owned, back.Owned);
            Assert.AreEqual(q.Money, back.Money); Assert.AreEqual(q.LocationId, back.LocationId);
        }

        [Test] public void Save_NumberingContinues()
        {
            var back = SaveGame.FromJson(SaveGame.ToJson(PlayedSome()));
            var e = back.Logbook.Log("moon", new Observation());
            Assert.AreEqual(2, e.Number);
            Assert.AreSame(back.Logbook.Entries[0], back.Logbook.Find(1));
        }
    }
}
