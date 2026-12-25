using System.IO;
using NUnit.Framework;
using StarDiscovery.Core;
using StarDiscovery.Game;
using UnityEngine;

namespace StarDiscovery.Tests
{
    public class GameRootBootTests
    {
        private GameObject _go;
        private string _save;

        [SetUp]
        public void SetUp()
        {
            _save = Path.Combine(Path.GetTempPath(), "sd_test_" + System.Guid.NewGuid().ToString("N") + ".json");
            _go = new GameObject("GameRoot");
            // EditMode: Awake does not run, so GetComponent/Boot are driven explicitly.
            _go.AddComponent<GameClock>();
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_go);
            if (File.Exists(_save)) File.Delete(_save);
            foreach (var extra in Directory.GetFiles(Path.GetDirectoryName(_save), Path.GetFileName(_save) + ".*")) File.Delete(extra);
        }

        private GameRoot Make()
        {
            var root = _go.AddComponent<GameRoot>();
            root.SavePath = _save;
            root.Boot();
            return root;
        }

        [Test]
        public void BootBuildsSnapshotAtStartLocation()
        {
            var root = Make();
            Debug.Log("Bodies=" + root.Snapshot.Bodies.Count + " Location=" + root.Progress.LocationId);
            Assert.Greater(root.Snapshot.Bodies.Count, 9000);
            Assert.AreEqual("istanbul_street", root.Progress.LocationId);
        }

        [Test]
        public void SaveRoundTripsAndCorruptSaveIsReplaced()
        {
            var root = Make();
            root.Progress.Money = 123;
            root.Save();
            Assert.IsTrue(File.Exists(_save));
            Assert.IsFalse(File.Exists(_save + ".tmp"));
            root.LoadOrNew();
            Assert.AreEqual(123, root.Progress.Money);

            File.WriteAllText(_save, "{ not json");
            UnityEngine.TestTools.LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("Save file unreadable"));
            root.LoadOrNew();
            Assert.AreEqual(root.Content.Data.Config.StartMoney, root.Progress.Money);
        }

        [Test]
        public void CorruptSave_IsSetAside_NotOverwritten_AndSaveKeepsABak()
        {
            string dir = Path.Combine(Path.GetTempPath(), "sd_corrupt_" + System.Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string save = Path.Combine(dir, "save.json");
                File.WriteAllText(save, "{ not json");
                File.WriteAllText(save + ".corrupt-1", "older"); // the first free number is used
                var root = _go.AddComponent<GameRoot>();
                root.SavePath = save;
                UnityEngine.TestTools.LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("Save file unreadable.*corrupt-2"));
                root.Boot();
                Assert.AreEqual(root.Content.Data.Config.StartMoney, root.Progress.Money, "a new game started");
                Assert.IsFalse(File.Exists(save), "the unreadable file was moved before anything could overwrite it");
                Assert.AreEqual("{ not json", File.ReadAllText(save + ".corrupt-2"));
                Assert.AreEqual("older", File.ReadAllText(save + ".corrupt-1"));

                root.Progress.Money = 11;
                Assert.IsTrue(root.Save());
                root.Progress.Money = 22;
                Assert.IsTrue(root.Save());
                Assert.AreEqual(22, SaveGame.FromJson(File.ReadAllText(save)).Money);
                Assert.AreEqual(11, SaveGame.FromJson(File.ReadAllText(save + ".bak")).Money, "File.Replace keeps the previous save");
                Assert.AreEqual("{ not json", File.ReadAllText(save + ".corrupt-2"));

                // an unknown location is unreadable too
                var p = SaveGame.FromJson(File.ReadAllText(save));
                p.LocationId = "atlantis";
                File.WriteAllText(save, SaveGame.ToJson(p));
                UnityEngine.TestTools.LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("Save file unreadable.*corrupt-3"));
                root.LoadOrNew();
                Assert.IsTrue(File.Exists(save + ".corrupt-3"));
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }

        // T20 playtest: at 21:00 (already night) "Next night" moved the clock 5 minutes, and "Daytime" pressed in the
        // day did the same. Each must go to the next crossing: the next dusk / the next morning.
        [Test]
        public void SkipsGoToTheNextCrossingWhenAlreadyThere()
        {
            var root = Make(); // new game: Istanbul, 2026-12-15 21:00 local, Sun far below -12
            var clock = root.Clock;
            var loc = root.CurrentLocation;
            Assert.Less(GameClock.SunAltDeg(clock.JdUt, loc), GameClock.DuskSunAltDeg);
            double start = clock.JdUt;
            clock.SkipToNextDusk();
            Assert.Greater((clock.JdUt - start) * 24.0, 18.0, "Next night at night must reach the next evening");
            Assert.Less(GameClock.SunAltDeg(clock.JdUt, loc), GameClock.DuskSunAltDeg);
            Assert.GreaterOrEqual(GameClock.SunAltDeg(clock.JdUt - GameClock.StepDays, loc), GameClock.DuskSunAltDeg);
            Assert.AreEqual(loc.JdUtToLocal(start).Day + 1, loc.JdUtToLocal(clock.JdUt).Day);

            clock.SkipToDaytime();
            double day = clock.JdUt;
            Assert.Greater(GameClock.SunAltDeg(day, loc), GameClock.DaySunAltDeg);
            clock.SkipToDaytime();
            Assert.Greater((clock.JdUt - day) * 24.0, 18.0, "Daytime in the day must reach the next morning");
            Assert.Greater(GameClock.SunAltDeg(clock.JdUt, loc), GameClock.DaySunAltDeg);
            Assert.LessOrEqual(GameClock.SunAltDeg(clock.JdUt - GameClock.StepDays, loc), GameClock.DaySunAltDeg);
        }

        [Test]
        public void SkipToNextDuskAndDaytime()
        {
            var root = Make();
            var clock = root.Clock;
            var loc = root.CurrentLocation;
            clock.SkipToDaytime();
            Assert.Greater(GameClock.SunAltDeg(clock.JdUt, loc), 20.0);
            clock.SkipToNextDusk();
            Assert.Less(GameClock.SunAltDeg(clock.JdUt, loc), -12.0);
            double before = clock.JdUt;
            clock.AdvanceHours(1);
            Assert.AreEqual(before + 1.0 / 24.0, clock.JdUt, 1e-9);
            Assert.AreEqual(clock.JdUt, root.Snapshot.JdUt, 1e-9);
            Assert.AreEqual(loc.JdUtToLocal(clock.JdUt), clock.LocalTime);
        }

        [Test]
        public void SubmitReportOnMoonGivesNewWordAndSaves()
        {
            var root = Make();
            var moon = root.Snapshot.Moon;
            var obs = ObservationFactory.Create(root.Snapshot, moon, new GearState());
            Assert.AreEqual(VisibleShape.LargeDisc, obs.TrueShape);
            obs.JudgedShape = ShapeSeen.Ball;
            obs.JudgedColor = ColorClue.White;
            var entry = root.Progress.Logbook.Log("moon", obs);

            int calls = 0;
            ReportResult raised = null;
            root.OnReport += r => { calls++; raised = r; };
            int money = root.Progress.Money;
            var res = root.SubmitReport(new Report { EntryNumber = entry.Number, Word = Report.Unknown });

            Assert.AreEqual(Verdict.NewWord, res.Verdict);
            Assert.AreEqual("Moon", res.NewWord);
            Assert.AreEqual(money + 50, root.Progress.Money);
            Assert.IsTrue(File.Exists(_save));
            Assert.AreEqual(1, calls);
            Assert.AreSame(res, raised);
        }

        [Test]
        public void SubmitReportSurvivesFailedSave()
        {
            var root = Make();
            var obs = ObservationFactory.Create(root.Snapshot, root.Snapshot.Moon, new GearState());
            obs.JudgedShape = ShapeSeen.Ball;
            obs.JudgedColor = ColorClue.White;
            var entry = root.Progress.Logbook.Log("moon", obs);

            // A save path whose parent is an existing file cannot be created.
            File.WriteAllText(_save, "x");
            root.SavePath = Path.Combine(_save, "sub", "save.json");
            UnityEngine.TestTools.LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("Save failed"));
            ReportResult res = null;
            Assert.DoesNotThrow(() => res = root.SubmitReport(new Report { EntryNumber = entry.Number, Word = Report.Unknown }));
            Assert.AreEqual(Verdict.NewWord, res.Verdict);
        }

        [Test]
        public void SkipToDuskIsNoOpWhenSunNeverSetsBelowTwelve()
        {
            var root = Make();
            var loc = root.CurrentLocation;
            loc.LatDeg = 70.0; // test-only: move the loaded location to 70N
            double jd = AstroTime.JulianDay(new System.DateTime(2026, 6, 21, 12, 0, 0, System.DateTimeKind.Utc));
            root.Progress.JdUt = jd;
            root.Clock.SkipToNextDusk();
            Assert.AreEqual(jd, root.Clock.JdUt, 0.0);
        }

        [Test]
        public void ScaleOnlyAcceptsKnownValues()
        {
            var root = Make();
            var c = root.Clock;
            Assert.AreEqual(1.0, c.Scale);
            c.Scale = 60; Assert.AreEqual(60.0, c.Scale);
            c.Scale = 600; Assert.AreEqual(600.0, c.Scale);
            c.Scale = 7; Assert.AreEqual(1.0, c.Scale);
            c.Scale = 1; Assert.AreEqual(1.0, c.Scale);
        }

        // A script reload in Play mode keeps the GameObject (and serialized flags such as _booted) but drops the static
        // Instance and every non-serialized reference. LateUpdate must recover from the save instead of throwing.
        [Test]
        public void LateUpdateRecoversAfterLostState()
        {
            var root = Make();
            root.Progress.JdUt += 0.5;
            double savedJd = root.Progress.JdUt;
            Assert.IsTrue(root.Save());
            var t = typeof(GameRoot);
            const System.Reflection.BindingFlags any = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static |
                System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            try
            {
                foreach (var name in new[] { "Progress", "Snapshot", "Content", "Catalog", "Sky" })
                    t.GetProperty(name, any).GetSetMethod(true).Invoke(root, new object[] { null });
                t.GetProperty("Instance", any).GetSetMethod(true).Invoke(null, new object[] { null });
                Assert.IsTrue((bool)t.GetField("_booted", any).GetValue(root), "booted flag survives the reload");
                Assert.IsNull(root.Progress);

                var lateUpdate = t.GetMethod("LateUpdate", any);
                UnityEngine.TestTools.LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("lost its state"));
                Assert.DoesNotThrow(() => lateUpdate.Invoke(root, null));
                Assert.DoesNotThrow(() => lateUpdate.Invoke(root, null)); // second frame: already healthy, no new warning

                Assert.AreSame(root, GameRoot.Instance);
                Assert.IsNotNull(root.Progress);
                Assert.IsNotNull(root.Snapshot);
                Assert.IsNotNull(root.Content);
                Assert.AreEqual(savedJd, root.Progress.JdUt, 1e-9, "progress came back from the save");
                Assert.AreEqual(9103, root.Snapshot.Bodies.Count);
            }
            finally
            {
                t.GetProperty("Instance", any).GetSetMethod(true).Invoke(null, new object[] { null });
            }
        }
    }
}
