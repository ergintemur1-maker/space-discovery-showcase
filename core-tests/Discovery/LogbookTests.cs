using System;
using System.IO;
using System.Linq;
using NUnit.Framework;

namespace StarDiscovery.Core.Tests
{
    public class LogbookTests
    {
        static StarCatalog _cat;
        static SkyModel Model() => new SkyModel(_cat ??= StarCatalog.LoadCsv(File.OpenText(Path.Combine(TestPaths.DataDir, "bsc5.csv"))));
        static Location Ist() => new Location { Id = "ist", LatDeg = 41.0082, LonDegEast = 28.9784, UtcOffsetHours = 3, BaseNelm = 5.0, SeeingArcsec = 3, HorizonMaskDeg = new double[36], StreetlightAzDeg = new double[0] };

        static Observation Obs(double days, double ra = 0, double dec = 0) =>
            new Observation { JdUt = 2461000.5 + days, TruePosition = new Equatorial(ra, dec) };
        static LogEntry Entry(params Observation[] obs) { var e = new LogEntry(); e.Observations.AddRange(obs); return e; }

        internal static SkySnapshot SnapWithMoonUp()
        {
            double jd0 = AstroTime.JulianDay(new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc));
            for (int h = 0; h < 24 * 30; h++)
            {
                var s = Model().At(jd0 + h / 24.0, Ist());
                if (s.Moon.Horizontal.AltDeg > 20.0) return s;
            }
            Assert.Fail("no Moon-up snapshot found");
            return null;
        }

        [Test] public void SameBodyLinks() { var lb = new Logbook(); var a = lb.Log("planet:mars", Obs(0)); var b = lb.Log("planet:mars", Obs(1)); Assert.AreSame(a, b); Assert.AreEqual(1, a.Number); Assert.AreEqual(2, a.Observations.Count); }
        [Test] public void NewBodyNewNumber() { var lb = new Logbook(); lb.Log("moon", Obs(0)); Assert.AreEqual(2, lb.Log("hr:424", Obs(0)).Number); }
        [Test] public void Find_ReturnsEntryOrNull() { var lb = new Logbook(); var e = lb.Log("moon", Obs(0)); Assert.AreSame(e, lb.Find(1)); Assert.IsNull(lb.Find(2)); }
        [Test] public void Moved_Unknown_SingleOrClose() { var e = Entry(Obs(0, 10, 0)); Assert.AreEqual(MovedClue.Unknown, Logbook.Moved(e)); e.Observations.Add(Obs(10 / 24.0, 10.5, 0)); Assert.AreEqual(MovedClue.Unknown, Logbook.Moved(e)); }
        [Test] public void Moved_Yes() => Assert.AreEqual(MovedClue.Yes, Logbook.Moved(Entry(Obs(0, 10, 0), Obs(1, 10.5, 0))));
        [Test] public void Moved_No() => Assert.AreEqual(MovedClue.No, Logbook.Moved(Entry(Obs(0, 10, 0), Obs(1, 10.05, 0))));
        [Test] public void LocalMidnight_StoresUt()
        {
            var loc = Ist(); var local = new DateTime(2026, 12, 2, 1, 0, 0);
            Assert.AreEqual(AstroTime.JulianDay(2026, 12, 1.0 + 22 / 24.0), loc.LocalToJdUt(local), 1e-9);
            
            Assert.LessOrEqual(Math.Abs((loc.JdUtToLocal(loc.LocalToJdUt(local)) - local).TotalSeconds), 1.0);
        }
        [Test] public void Moved_AcrossLocalMidnight()
        {
            var loc = Ist();
            var e = Entry(Obs(0, 10, 0), Obs(0, 10.5, 0));
            e.Observations[0].JdUt = loc.LocalToJdUt(new DateTime(2026, 12, 1, 23, 30, 0));
            e.Observations[1].JdUt = loc.LocalToJdUt(new DateTime(2026, 12, 2, 23, 30, 0));
            Assert.AreEqual(MovedClue.Yes, Logbook.Moved(e));
        }
        [Test] public void Create_TelescopeWithoutEyepiece_Throws()
        {
            var s = SnapWithMoonUp();
            var ex = Assert.Throws<ArgumentException>(() => ObservationFactory.Create(s, s.Moon, new GearState { Telescope = new TelescopeSpec { Id = "t", ApertureMm = 100, FocalLengthMm = 1000 } }));
            Assert.AreEqual("A telescope needs an eyepiece.", ex.Message);
            Assert.Throws<ArgumentNullException>(() => ObservationFactory.Create(s, s.Moon, null));
        }
        [Test] public void NakedEyeMoonIsLargeDisc() { var s = SnapWithMoonUp(); var o = ObservationFactory.Create(s, s.Moon, new GearState()); Assert.AreEqual(VisibleShape.LargeDisc, o.TrueShape); }

        [Test] public void Create_NakedEye_CopiesFacts()
        {
            var s = SnapWithMoonUp(); var o = ObservationFactory.Create(s, s.Moon, new GearState());
            Assert.AreEqual(1.0, o.Magnification); Assert.IsNull(o.TelescopeId); Assert.IsNull(o.EyepieceId);
            Assert.AreEqual("ist", o.LocationId); Assert.AreEqual(s.JdUt, o.JdUt);
            Assert.AreEqual(BodyType.Moon, o.BodyType); Assert.AreEqual(s.Moon.Position.RaDeg, o.TruePosition.RaDeg);
            Assert.AreEqual(s.Moon.Horizontal.AltDeg, o.AltDeg); Assert.IsNull(o.JudgedColor); Assert.IsNotNull(o.Sketch);
        }

        [Test] public void Create_Telescope_SketchOffsetsWithin5Deg()
        {
            var s = Model().At(AstroTime.JulianDay(new DateTime(2026, 12, 1, 20, 0, 0, DateTimeKind.Utc)), Ist());
            var p = s.Bodies.First(b => b.Id == "hr:424");
            var scope = new TelescopeSpec { Id = "t", ApertureMm = 100, FocalLengthMm = 1000 };
            var ep = new EyepieceSpec { Id = "e", FocalLengthMm = 25, ApparentFovDeg = 50 };
            var o = ObservationFactory.Create(s, p, new GearState { Telescope = scope, Eyepiece = ep });
            Assert.AreEqual(40.0, o.Magnification, 1e-9); Assert.AreEqual("t", o.TelescopeId); Assert.AreEqual("e", o.EyepieceId);
            Assert.IsTrue(o.Sketch.Count > 0);
            foreach (var st in o.Sketch) Assert.LessOrEqual(Math.Sqrt(st.DxDeg * st.DxDeg + st.DyDeg * st.DyDeg), 5.2);
            Assert.AreEqual(0.0, o.RenderedDiscPx, "Core leaves the drawn size to the game");
        }

        [Test] public void Create_SolarFilter_DimsTheSketchLimitBy6Mag()
        {
            var s = Model().At(AstroTime.JulianDay(new DateTime(2026, 12, 1, 20, 0, 0, DateTimeKind.Utc)), Ist());
            var p = s.Bodies.First(b => b.Id == "hr:424");
            var scope = new TelescopeSpec { Id = "t", ApertureMm = 100, FocalLengthMm = 1000 };
            var ep = new EyepieceSpec { Id = "e", FocalLengthMm = 25, ApparentFovDeg = 50 };
            var open = ObservationFactory.Create(s, p, new GearState { Telescope = scope, Eyepiece = ep });
            var filtered = ObservationFactory.Create(s, p, new GearState { Telescope = scope, Eyepiece = ep, SolarFilter = true });
            double lim = Optics.LimitingMagnitude(s.EffectiveNelm - Optics.GlarePenalty(s.Location, p.Horizontal), 100) - Optics.SolarFilterDimMag;
            Assert.Less(filtered.Sketch.Count, open.Sketch.Count);
            foreach (var st in filtered.Sketch) Assert.LessOrEqual(st.Mag, lim + 1e-9);
        }

        [Test] public void Create_LowMoon_DoesNotTwinkle()
        {
            var s = SnapWithMoonUp();
            var low = new SkyBody { Id = "moon", Type = BodyType.Moon, Position = s.Moon.Position, Horizontal = new Horizontal(5, s.Moon.Horizontal.AzDeg), AngularDiameterArcsec = 1800 };
            Assert.IsFalse(ObservationFactory.Create(s, low, new GearState()).TrueTwinkles);
        }
    }
}
