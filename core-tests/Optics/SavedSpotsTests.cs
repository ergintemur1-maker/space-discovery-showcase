using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;

namespace StarDiscovery.Core.Tests
{
    public class SavedSpotsTests
    {
        // Istanbul without buildings; the game's start: 15 Dec 2026 21:00 local (Moon up in the southwest, Saturn in the south).
        private static readonly Location Open = new Location { Id = "open", Name = "Open", LatDeg = 41.026, LonDegEast = 28.974, UtcOffsetHours = 3 };
        private static readonly double Start = AstroTime.JulianDay(new DateTime(2026, 12, 15, 18, 0, 0, DateTimeKind.Utc));
        private const double SiderealDay = 0.99726957;

        private static ContentDb Db() => ContentDb.FromJson(File.ReadAllText(Path.Combine(TestPaths.DataDir, "content.json")));

        private static SkySnapshot Snap(double jd, Location loc, params SkyBody[] extra)
        {
            var bodies = SkyModel.SolarSystem(jd, loc);
            bodies.AddRange(extra);
            return new SkySnapshot { JdUt = jd, Location = loc, Bodies = bodies, Sun = bodies[0], Moon = bodies[1] };
        }

        private static string Names(string id) => id == "hr:2491" ? "Sirius" : SavedSpots.DefaultName(id);

        [Test]
        public void SpotAutoNames()
        {
            var snap = Snap(Start, Open);
            var moon = snap.Moon.Horizontal;
            Assert.Greater(moon.AltDeg, 10.0, "the Moon is up at the start");

            var s = SavedSpots.Make(moon, Start, Open, snap, Names);
            Assert.AreEqual("Moon (15 Dec)", s.Name);
            Assert.AreEqual(SpotKind.Sky, s.Kind);
            Assert.AreEqual("moon", s.BodyIdAtSave);
            Assert.AreEqual(Start, s.SavedJdUt);
            Assert.AreEqual("open", s.LocationId);

            // a planet whose name the player does not know yet: the direction, not the name
            var saturn = snap.Bodies.First(b => b.Id == "planet:saturn").Horizontal;
            var u = SavedSpots.Make(saturn, Start, Open, snap, id => id == "moon" ? "Moon" : null);
            Assert.AreEqual("planet:saturn", u.BodyIdAtSave);
            StringAssert.EndsWith(" (15 Dec)", u.Name);
            StringAssert.DoesNotContain("Saturn", u.Name);
            Assert.AreEqual("Saturn (15 Dec)", SavedSpots.Make(saturn, Start, Open, snap, Names).Name);

            // near a named star (a made-up place for it, away from the Moon and Saturn)
            var sirius = new SkyBody { Id = "hr:2491", Type = BodyType.Star, Horizontal = new Horizontal(30, 120), Magnitude = -1.46 };
            var other = new SkyBody { Id = "hr:1", Type = BodyType.Star, Horizontal = new Horizontal(31, 121), Magnitude = 3 };
            var snap2 = Snap(Start, Open, other, sirius);
            var n = SavedSpots.Make(new Horizontal(32, 123), Start, Open, snap2, Names);
            Assert.AreEqual("Near Sirius", n.Name, "the nearest NAMED star; an unnamed one nearer does not count");
            Assert.IsNull(n.BodyIdAtSave);
            Assert.AreEqual("In the southeast", SavedSpots.Make(new Horizontal(32, 123), Start, Open, snap2).Name, "no star names known");

            // nothing near: the direction
            Assert.AreEqual("High in the north", SavedSpots.Make(new Horizontal(60, 5), Start, Open, snap, Names).Name);
            Assert.AreEqual("Low in the west", SavedSpots.Make(new Horizontal(10, 275), Start, Open, snap, Names).Name);
            Assert.AreEqual("Overhead", SavedSpots.Make(new Horizontal(85, 40), Start, Open, snap, Names).Name);

            // a used name gets a number; rename; at most 30
            var list = new List<SavedSpot>();
            Assert.IsTrue(SavedSpots.Add(list, n));
            Assert.IsTrue(SavedSpots.Add(list, SavedSpots.Make(new Horizontal(32, 123), Start, Open, snap2, Names)));
            Assert.AreEqual("Near Sirius 2", list[1].Name);
            Assert.IsTrue(SavedSpots.Rename(list, list[1], "  Dog star  "));
            Assert.AreEqual("Dog star", list[1].Name);
            Assert.IsFalse(SavedSpots.Rename(list, list[1], "   "), "blank keeps the name");
            Assert.IsTrue(SavedSpots.Rename(list, list[1], "Near Sirius"));
            Assert.AreEqual("Near Sirius 2", list[1].Name, "rename cannot copy another spot's name");
            SavedSpots.Rename(list, list[0], new string('x', 80));
            Assert.AreEqual(SavedSpots.MaxNameLength, list[0].Name.Length);
            while (list.Count < SavedSpots.Max) Assert.IsTrue(SavedSpots.Add(list, new SavedSpot { Name = "s" }));
            Assert.AreEqual(30, list.Count);
            Assert.IsFalse(SavedSpots.Add(list, new SavedSpot { Name = "one too many" }));
            Assert.AreEqual(30, list.Select(x => x.Name).Distinct().Count());
        }

        [Test]
        public void SpotLandmarkBelow5()
        {
            var flat8 = new Location { Id = "roofs", LatDeg = 41, LonDegEast = 29, UtcOffsetHours = 3, HorizonMaskDeg = Enumerable.Repeat(8.0, 36).ToArray() };
            var snap = Snap(Start, Open);
            var low = SavedSpots.Make(new Horizontal(4.9, 91), Start, Open, snap);
            Assert.AreEqual(SpotKind.Landmark, low.Kind);
            Assert.AreEqual("Toward the east", low.Name);
            Assert.AreEqual(91, low.AzDeg, 1e-9);
            Assert.AreEqual(4.9, low.AltDeg, 1e-9);
            Assert.AreEqual(SpotKind.Sky, SavedSpots.Make(new Horizontal(5.1, 91), Start, Open, snap).Kind);

            Assert.AreEqual(SpotKind.Landmark, SavedSpots.Make(new Horizontal(6, 200), Start, flat8, snap).Kind, "under the roofs");
            Assert.AreEqual(SpotKind.Landmark, SavedSpots.Make(new Horizontal(8.9, 200), Start, flat8, snap).Kind, "on the roofline");
            Assert.AreEqual(SpotKind.Sky, SavedSpots.Make(new Horizontal(9.1, 200), Start, flat8, snap).Kind);

            // a landmark stays put over the ground, any time
            foreach (var dt in new[] { 0.0, 0.3, 7.7 })
            {
                var r = SavedSpots.Resolve(low, Start + dt, Open);
                Assert.IsTrue(r.Up);
                Assert.IsNull(r.Message);
                Assert.AreEqual(4.9, r.Aim.AltDeg, 1e-9);
                Assert.AreEqual(91, r.Aim.AzDeg, 1e-9);
            }

            // the street's real roofline: 28 degrees in the west
            var street = Db().Location("istanbul_street");
            Assert.AreEqual(SpotKind.Landmark, SavedSpots.Make(new Horizontal(20, 270), Start, street, snap).Kind);
        }

        [Test]
        public void SkySpotIsFixedAmongTheStars()
        {
            var snap = Snap(Start, Open);
            var aim = new Horizontal(40, 150);
            var s = SavedSpots.Make(aim, Start, Open, snap);
            Assert.AreEqual(SpotKind.Sky, s.Kind);

            var now = SavedSpots.Resolve(s, Start, Open);
            Assert.IsTrue(now.Up);
            Assert.IsNull(now.Message);
            Assert.Less(Coords.SeparationDeg(aim, now.Aim), 0.005, "goes back to the same place at once");

            var dayLater = SavedSpots.Resolve(s, Start + SiderealDay, Open);
            Assert.Less(Coords.SeparationDeg(aim, dayLater.Aim), 0.02, "one sidereal day later the stars stand where they did");

            var later = SavedSpots.Resolve(s, Start + 2.0 / 24.0, Open);
            Assert.Greater(Coords.SeparationDeg(aim, later.Aim), 20.0, "two hours later it has turned with the sky");

            // a real star's place: the spot saved on it follows it, not the ground
            var eq = new Equatorial(101.2872, -16.7161); // Sirius J2000
            var h0 = Coords.ToHorizontal(Precession.J2000ToDate(eq, AstroTime.TT(Start + 0.2)), Start + 0.2, Open.LatDeg, Open.LonDegEast);
            Assert.Greater(h0.AltDeg, 10, "Sirius is up at 01:48");
            var sp = SavedSpots.Make(new Horizontal(h0.AltDeg + Coords.RefractionDeg(h0.AltDeg), h0.AzDeg), Start + 0.2, Open, null);
            Assert.AreEqual(eq.RaDeg, sp.RaDeg, 0.01);
            Assert.AreEqual(eq.DecDeg, sp.DecDeg, 0.01);
        }

        [Test]
        public void MovingBodyMessage()
        {
            var snap = Snap(Start, Open);
            var s = SavedSpots.Make(snap.Moon.Horizontal, Start, Open, snap);
            Assert.AreEqual("moon", s.BodyIdAtSave);
            Assert.IsNull(SavedSpots.Resolve(s, Start + 5.0 / 1440.0, Open).Message, "five minutes on: still there");

            var r = SavedSpots.Resolve(s, Start + SiderealDay, Open);
            Assert.IsTrue(r.Up);
            Assert.AreEqual("The Moon has moved on.", r.Message);
            Assert.Less(Coords.SeparationDeg(snap.Moon.Horizontal, r.Aim), 0.05, "still goes to the fixed place");
            var moonThen = SkyModel.SolarSystem(Start + SiderealDay, Open)[1].Horizontal;
            Assert.Greater(Coords.SeparationDeg(moonThen, r.Aim), 5, "while the Moon is elsewhere");

            // a planet barely moves in a day: no message
            var saturn = snap.Bodies.First(b => b.Id == "planet:saturn");
            var p = SavedSpots.Make(saturn.Horizontal, Start, Open, snap);
            Assert.AreEqual("planet:saturn", p.BodyIdAtSave);
            Assert.IsNull(SavedSpots.Resolve(p, Start + SiderealDay, Open).Message);
            Assert.AreEqual("It has moved on.", SavedSpots.Resolve(p, Start + 30 * SiderealDay, Open).Message, "a month on it has");
            Assert.AreEqual("The Sun has moved on.", SavedSpots.MovedText("sun"));
        }

        [Test]
        public void SavedAtAnotherPlace()
        {
            var snap = Snap(Start, Open);
            var alqueva = new Location { Id = "alqueva", LatDeg = 38.2, LonDegEast = -7.5, UtcOffsetHours = 0 };
            var landmark = SavedSpots.Make(new Horizontal(3, 90), Start, Open, snap);
            var sky = SavedSpots.Make(new Horizontal(40, 150), Start, Open, snap);
            foreach (var s in new[] { landmark, sky })
            {
                var r = SavedSpots.Resolve(s, Start, alqueva);
                Assert.IsFalse(r.Up, s.Kind.ToString());
                Assert.AreEqual("Saved at another place.", r.Message);
                Assert.IsTrue(SavedSpots.Resolve(s, Start, Open).Up, "fine where it was saved");
            }
        }

        [Test]
        public void NotUpNow()
        {
            var snap = Snap(Start, Open);
            var s = SavedSpots.Make(new Horizontal(30, 180), Start, Open, snap);
            var r = SavedSpots.Resolve(s, Start + 0.5, Open); // twelve hours on it is under the ground
            Assert.Less(r.Aim.AltDeg, 0);
            Assert.IsFalse(r.Up);
            Assert.AreEqual("Not up now.", r.Message);

            // above the horizon but behind the roofs
            var street = Db().Location("istanbul_street");
            var hidden = new SavedSpot { Kind = SpotKind.Sky, RaDeg = s.RaDeg, DecDeg = s.DecDeg, SavedJdUt = Start };
            for (double dt = 0; dt < 1; dt += 1.0 / 96)
            {
                var q = SavedSpots.Resolve(hidden, Start + dt, street);
                bool behind = q.Aim.AltDeg > 0 && q.Aim.AltDeg <= street.MaskAltAt(q.Aim.AzDeg);
                if (!behind) continue;
                Assert.IsFalse(q.Up);
                Assert.AreEqual("Not up now.", q.Message);
                return;
            }
            Assert.Fail("never behind the roofs");
        }
    }
}
