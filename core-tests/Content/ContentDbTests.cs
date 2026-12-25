using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using NUnit.Framework;

namespace StarDiscovery.Core.Tests
{
    public class ContentDbTests
    {
        private static ContentDb Db()
        {
            var d = new ContentData
            {
                Kinds = new List<KindDef>
                {
                    new KindDef { Word = "Moon", FirstFindReward = 50, CanonicalBodyId = "moon" },
                    new KindDef { Word = "Star", FirstFindReward = 20 },
                    new KindDef { Word = "Planet", FirstFindReward = 30 },
                },
                Objects = new List<CuratedObject>
                {
                    new CuratedObject { BodyId = "moon", Name = "The Moon", Word = "Moon", Reward = 10 },
                    new CuratedObject { BodyId = "sun", Name = "The Sun", Word = "Star", Reward = 10 },
                    new CuratedObject { BodyId = "planet:mars", Name = "Mars", Word = "Planet", Reward = 40, AcceptedColors = new[] { ColorClue.Orange, ColorClue.Red } },
                    new CuratedObject { BodyId = "planet:venus", Name = "Venus", Word = "Planet", Reward = 40 },
                },
                Shop = new List<ShopItem> { new ShopItem { Id = "scope2", Name = "Scope", Kind = ItemKind.Telescope, Price = 100, Grants = new[] { "t2" } } },
                Locations = new List<Location> { new Location { Id = "ist", Name = "Istanbul" } },
                Telescopes = new List<TelescopeSpec> { new TelescopeSpec { Id = "t1", Name = "T1", ApertureMm = 60 } },
                Eyepieces = new List<EyepieceSpec> { new EyepieceSpec { Id = "e1", Name = "E1", FocalLengthMm = 25 } },
                Config = new GameConfig { StartMoney = 100, StartUtc = new DateTime(2026, 6, 1, 20, 0, 0, DateTimeKind.Utc) },
            };
            return new ContentDb(d);
        }

        private static Observation Obs(double alt, bool twinkles, VisibleShape shape = VisibleShape.Point) =>
            new Observation { AltDeg = alt, TrueTwinkles = twinkles, TrueShape = shape };

        [Test] public void TrueWords() { var c = Db(); Assert.AreEqual("Moon", c.TrueWord("moon")); Assert.AreEqual("Star", c.TrueWord("sun")); Assert.AreEqual("Planet", c.TrueWord("planet:mars")); Assert.AreEqual("Star", c.TrueWord("hr:2491")); }
        [Test] public void TrueWordUnknownThrows() { Assert.Throws<ArgumentException>(() => Db().TrueWord("comet:x")); }
        [Test] public void Bands() { Assert.AreEqual(ColorClue.White, ClueTruth.ColorBand(0.0)); Assert.AreEqual(ColorClue.Red, ClueTruth.ColorBand(1.85)); Assert.AreEqual(ColorClue.Blue, ClueTruth.ColorBand(-0.2)); }
        [Test] public void NearBoundaryAcceptsBoth() { var s = ClueTruth.AcceptedColors(1.3); Assert.IsTrue(s.Contains(ColorClue.Orange) && s.Contains(ColorClue.Red)); }
        [Test] public void CuratedColorsWin() { var c = Db(); Assert.IsTrue(ClueTruth.ColorOk(c, "planet:mars", 1.36, ColorClue.Red)); Assert.IsFalse(ClueTruth.ColorOk(c, "planet:mars", 1.36, ColorClue.Blue)); }
        [Test] public void UncuratedFallsBackToBv() { var c = Db(); Assert.IsTrue(ClueTruth.ColorOk(c, "hr:1", 0.0, ColorClue.White)); Assert.IsFalse(ClueTruth.ColorOk(c, "hr:1", 0.0, ColorClue.Red)); Assert.IsTrue(ClueTruth.ColorOk(c, "planet:venus", 0.0, ColorClue.White)); }
        [Test] public void JsonRoundTrip() { var c = Db(); var back = ContentDb.FromJson(JsonConvert.SerializeObject(c.Data)); Assert.AreEqual(c.Data.Kinds.Count, back.Data.Kinds.Count); }

        [Test] public void Lookups()
        {
            var c = Db();
            Assert.AreEqual("Mars", c.Curated("planet:mars").Name);
            Assert.IsNull(c.Curated("hr:1"));
            Assert.AreEqual(50, c.Kind("Moon").FirstFindReward);
            Assert.IsNull(c.Kind("Comet"));
            Assert.AreEqual(100, c.Item("scope2").Price);
            Assert.AreEqual("Istanbul", c.Location("ist").Name);
            Assert.AreEqual(60, c.Telescope("t1").ApertureMm);
            Assert.AreEqual("E1", c.Eyepiece("e1").Name);
            Assert.IsNull(c.Item("nope")); Assert.IsNull(c.Location("nope")); Assert.IsNull(c.Telescope("nope")); Assert.IsNull(c.Eyepiece("nope"));
        }

        [Test] public void DuplicateIdThrowsNamingIt()
        {
            var d = new ContentData { Shop = new List<ShopItem> { new ShopItem { Id = "dup" }, new ShopItem { Id = "dup" } } };
            var ex = Assert.Throws<InvalidOperationException>(() => new ContentDb(d));
            StringAssert.Contains("dup", ex.Message);
        }

        [Test] public void MissingFieldsLoadAsEmpty()
        {
            var c = ContentDb.FromJson("{}");
            Assert.IsNotNull(c.Data.Kinds); Assert.AreEqual(0, c.Data.Objects.Count);
            Assert.IsNotNull(c.Data.Config);
            Assert.IsNotNull(c.Data.Config.StarterEyepieceIds);
        }

        [Test] public void FromJsonUsesEnumNamesAndUtc()
        {
            var c = ContentDb.FromJson(@"{ ""Shop"": [ { ""Id"": ""s"", ""Kind"": ""Telescope"", ""Price"": 5 } ],
                ""Objects"": [ { ""BodyId"": ""planet:mars"", ""AcceptedColors"": [ ""Orange"", ""Red"" ] } ],
                ""Config"": { ""StartUtc"": ""2026-06-01T20:00:00Z"" } }");
            Assert.AreEqual(ItemKind.Telescope, c.Item("s").Kind);
            CollectionAssert.AreEqual(new[] { ColorClue.Orange, ColorClue.Red }, c.Curated("planet:mars").AcceptedColors);
            Assert.AreEqual(DateTimeKind.Utc, c.Data.Config.StartUtc.Kind);
            Assert.AreEqual(20, c.Data.Config.StartUtc.Hour);
        }

        [Test] public void EnumsSerializeAsNamesAndUtcRoundTrips()
        {
            var c = Db();
            var json = JsonConvert.SerializeObject(c.Data, new Newtonsoft.Json.Converters.StringEnumConverter());
            StringAssert.Contains("\"Telescope\"", json);
            var back = ContentDb.FromJson(json);
            Assert.AreEqual(c.Data.Config.StartUtc, back.Data.Config.StartUtc);
            Assert.AreEqual(DateTimeKind.Utc, back.Data.Config.StartUtc.Kind);
        }

        [Test] public void TwinkleLowPlanetAcceptsBoth()
        {
            var o = Obs(10, false);
            Assert.IsTrue(ClueTruth.TwinkleOk(o, BodyType.Planet, TwinkleClue.Yes));
            Assert.IsTrue(ClueTruth.TwinkleOk(o, BodyType.Planet, TwinkleClue.No));
        }
        [Test] public void TwinkleHighPlanetMustMatch()
        {
            var o = Obs(45, false);
            Assert.IsTrue(ClueTruth.TwinkleOk(o, BodyType.Planet, TwinkleClue.No));
            Assert.IsFalse(ClueTruth.TwinkleOk(o, BodyType.Planet, TwinkleClue.Yes));
        }
        [Test] public void TwinkleStarMustMatchEvenLow()
        {
            var o = Obs(10, true);
            Assert.IsTrue(ClueTruth.TwinkleOk(o, BodyType.Star, TwinkleClue.Yes));
            Assert.IsFalse(ClueTruth.TwinkleOk(o, BodyType.Star, TwinkleClue.No));
        }
        [Test] public void ShapeOk_DiscDrawnBig_IsABall()
        {
            var o = Obs(30, false, VisibleShape.SmallDisc);
            o.RenderedDiscPx = 12;
            Assert.IsTrue(ClueTruth.ShapeOk(o, ShapeSeen.Ball));
            Assert.IsFalse(ClueTruth.ShapeOk(o, ShapeSeen.Dot));
        }
        [Test] public void ShapeOk_SmallDiscDrawnUnder4Px_AcceptsDotOrBall()
        {
            // Mars at 60x: a SmallDisc by the optics, but 2-3 px on screen
            var o = Obs(30, false, VisibleShape.SmallDisc);
            o.RenderedDiscPx = 2.5;
            Assert.IsTrue(ClueTruth.ShapeOk(o, ShapeSeen.Dot));
            Assert.IsTrue(ClueTruth.ShapeOk(o, ShapeSeen.Ball));
            o.RenderedDiscPx = 4.0;
            Assert.IsFalse(ClueTruth.ShapeOk(o, ShapeSeen.Dot));
        }
        [Test] public void ShapeOk_OldSaveOrNakedEye_ZeroPx_AcceptsDotForSmallDisc()
        {
            var o = Obs(30, false, VisibleShape.SmallDisc);
            Assert.AreEqual(0.0, o.RenderedDiscPx);
            Assert.IsTrue(ClueTruth.ShapeOk(o, ShapeSeen.Dot));
        }
        [Test] public void ShapeOk_LargeDiscIsABall_AndAPointIsADot()
        {
            var big = Obs(30, false, VisibleShape.LargeDisc);
            big.RenderedDiscPx = 2;
            Assert.IsTrue(ClueTruth.ShapeOk(big, ShapeSeen.Ball));
            Assert.IsFalse(ClueTruth.ShapeOk(big, ShapeSeen.Dot));
            var pt = Obs(30, true, VisibleShape.Point);
            Assert.IsTrue(ClueTruth.ShapeOk(pt, ShapeSeen.Dot));
            Assert.IsFalse(ClueTruth.ShapeOk(pt, ShapeSeen.Ball));
        }
        [Test] public void CuratedObject_DiscoveryTitle_UsesCardTitleOrName()
        {
            Assert.AreEqual("Congrats! You discovered the Sun", new CuratedObject { Name = "Sun", CardTitle = "Congrats! You discovered the Sun" }.DiscoveryTitle);
            Assert.AreEqual("Congrats! You discovered Mars", new CuratedObject { Name = "Mars" }.DiscoveryTitle);
        }
    }
}
