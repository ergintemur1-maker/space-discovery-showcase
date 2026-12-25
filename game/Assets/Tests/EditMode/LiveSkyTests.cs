using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using StarDiscovery.Core;
using StarDiscovery.Game;
using StarDiscovery.Game.Locations;
using StarDiscovery.Game.Telescope;
using StarDiscovery.Game.UI;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace StarDiscovery.Tests
{
    /// <summary>
    /// Plan 3 Task 6, the game side of Live sky: the real clock, the night gate and dawn exit with the career left as it
    /// was, no money, the spot picker, the HUD button and the home view scene. Core rules: core-tests/LiveSkyTests.
    /// </summary>
    public class LiveSkyTests
    {
        private readonly List<GameObject> _gos = new List<GameObject>();
        private readonly List<string> _notices = new List<string>();
        private string _save;
        private GameRoot _root;
        private DateTime _now;

        // The spot: 41.0 N 29.0 E (Istanbul), the PC on UTC+3. 15 Dec 2026: the Sun sinks past -12 deg ~15:42 UTC
        // (18:42 at the spot) and rises past it ~04:17 UTC on the 16th (07:17).
        private static readonly DateTime NightUtc = new DateTime(2026, 12, 15, 19, 0, 0, DateTimeKind.Utc);
        private static readonly DateTime NoonUtc = new DateTime(2026, 12, 15, 9, 0, 0, DateTimeKind.Utc);
        private static readonly DateTime CareerLocal = new DateTime(2027, 3, 2, 21, 30, 0);

        [SetUp]
        public void SetUp()
        {
            UiScreens.Reset();
            UiScreens.Notice += OnNotice;
            _save = Path.Combine(Path.GetTempPath(), "sd_live_" + Guid.NewGuid().ToString("N") + ".json");
            var go = Make("GameRoot");
            go.AddComponent<GameClock>();
            _root = go.AddComponent<GameRoot>();
            _root.SavePath = _save;
            _root.Boot();
            _root.EnsureReady();
            _root.Progress.LocationId = "istanbul_street";
            _root.Progress.JdUt = _root.CurrentLocation.LocalToJdUt(CareerLocal);
            _root.Progress.Money = 480;
            _root.RebuildSnapshot();
            _now = NightUtc;
            _root.Live.UtcNow = () => _now;
            _root.Live.UtcOffsetHours = () => 3.0;
            _root.Live.LoadScenes = false;
        }

        [TearDown]
        public void TearDown()
        {
            UiScreens.Notice -= OnNotice;
            UiScreens.Reset();
            foreach (var g in _gos) if (g != null) UnityEngine.Object.DestroyImmediate(g);
            _gos.Clear();
            foreach (var f in Directory.GetFiles(Path.GetDirectoryName(_save), Path.GetFileName(_save) + "*")) File.Delete(f);
        }

        private void OnNotice(string t) => _notices.Add(t);

        private GameObject Make(string name) { var g = new GameObject(name); _gos.Add(g); return g; }

        private void SetSpot(SkyChoice sky = SkyChoice.Suburb) =>
            Assert.IsTrue(LiveSky.SetSpot(_root.Progress, 41.0263, 28.9741, sky, _now));

        private LiveSkyScreen MakeScreen()
        {
            var s = Make("LiveSky").AddComponent<LiveSkyScreen>();
            UiScreens.Register(LiveSkyScreen.Id, s); // edit mode: OnEnable did not run
            return s;
        }

        private static double Jd(DateTime utc) => LiveSky.JdUtNow(utc);

        [Test]
        public void RealClockUsed()
        {
            SetSpot();
            double career = _root.Progress.JdUt;
            Assert.IsTrue(_root.Live.Enter());
            Assert.IsTrue(_root.IsLive);
            Assert.AreEqual(Jd(NightUtc), _root.NowJdUt, 1e-9, "the PC clock, not the career clock");
            Assert.AreEqual(Jd(NightUtc), _root.Clock.JdUt, 1e-9);
            Assert.AreEqual(Jd(NightUtc), _root.Snapshot.JdUt, 1e-9);
            Assert.AreEqual(LiveSky.LocationId, _root.CurrentLocation.Id);
            Assert.AreEqual(41.0, _root.CurrentLocation.LatDeg);
            Assert.AreEqual(29.0, _root.CurrentLocation.LonDegEast);
            Assert.AreEqual(4.5, _root.Snapshot.Location.BaseNelm);
            Assert.AreEqual(3.0, _root.CurrentLocation.UtcOffsetHours, "the PC's clock is shown");

            // the real clock runs on; the time buttons do nothing
            _now = NightUtc.AddMinutes(10);
            Assert.IsTrue(_root.Live.Tick());
            Assert.AreEqual(Jd(NightUtc.AddMinutes(10)), _root.NowJdUt, 1e-9);
            _root.Clock.AdvanceHours(1);
            _root.Clock.SkipToDaytime();
            _root.Clock.SkipToNextDusk();
            Assert.IsFalse(_root.Clock.JumpTo(_root.NowJdUt + 10));
            _root.Clock.Scale = 600;
            Assert.AreEqual(1.0, _root.Clock.Scale);
            Assert.AreEqual(Jd(NightUtc.AddMinutes(10)), _root.NowJdUt, 1e-9);
            Assert.AreEqual(career, _root.Progress.JdUt, "the career clock stands still");

            // the HUD: "Live sky" where the place was, the button says back, the time row is off
            var hud = Make("Hud").AddComponent<Hud>();
            hud.Refresh();
            Assert.AreEqual(Hud.LiveText, hud.WhereText);
            Assert.AreEqual(Hud.BackText, hud.LiveButtonText);
            Assert.IsFalse(hud.TimeButtonsEnabled);
            Assert.AreEqual("15 Dec 2026  22:10", hud.TimeText, "real time at the spot, PC offset");
        }

        [Test]
        public void GateNightOnly()
        {
            var screen = MakeScreen();
            screen.Open(null);
            Assert.AreEqual(LiveSkyScreen.Mode.Picker, screen.Showing, "no spot yet: the picker");
            Assert.AreEqual(LiveSkyController.Gate.NeedSpot, _root.Live.Check(out _));
            Assert.IsFalse(_root.Live.Enter());
            screen.Close();

            SetSpot();
            _now = NoonUtc;
            Assert.AreEqual(LiveSkyController.Gate.Closed, _root.Live.Check(out string text));
            Assert.AreEqual("Night falls at 18:4", text.Substring(0, text.Length - 1), text);
            Assert.IsFalse(_root.Live.Enter());
            Assert.IsFalse(_root.IsLive);
            screen.Open(null);
            Assert.AreEqual(LiveSkyScreen.Mode.Home, screen.Showing);
            Assert.AreEqual("Home: 41.0 N, 29.0 E. Suburb sky.", screen.SpotText);
            Assert.IsFalse(screen.GoEnabled);
            Assert.AreEqual(text, screen.GateText);
            Assert.IsFalse(screen.Go());

            // twilight is not night yet (Sun ~ -8 deg at 15:20 UTC)
            _now = new DateTime(2026, 12, 15, 15, 20, 0, DateTimeKind.Utc);
            Assert.That(LiveSky.SunAltDeg(Jd(_now), 41.0, 29.0), Is.InRange(-11.9, -2.0));
            Assert.AreEqual(LiveSkyController.Gate.Closed, _root.Live.Check(out _));

            _now = NightUtc;
            screen.Rebuild();
            Assert.IsTrue(screen.GoEnabled);
            Assert.IsTrue(screen.Go());
            Assert.IsTrue(_root.IsLive);
            Assert.IsFalse(screen.IsOpen, "Go closes the screen");
        }

        [Test]
        public void LiveSkyExitsAtDawnWithoutTouchingCareer()
        {
            SetSpot(SkyChoice.DarkCountryside);
            _root.Save();
            var p = _root.Progress;
            double career = p.JdUt;
            string where = p.LocationId;
            int money = p.Money, rep = p.Reputation;
            Assert.IsTrue(_root.Live.Enter());

            // a long night: the real clock passes 03:00 UTC (06:00 at the spot), still night
            _now = new DateTime(2026, 12, 16, 3, 0, 0, DateTimeKind.Utc);
            Assert.IsTrue(_root.Live.Tick());
            Assert.IsTrue(_root.IsLive);
            _root.Save(); // autosave in Live sky

            // dawn: the Sun past -12 deg -> back to the office, all as it was
            _now = new DateTime(2026, 12, 16, 4, 40, 0, DateTimeKind.Utc);
            Assert.Greater(LiveSky.SunAltDeg(Jd(_now), 41.0, 29.0), LiveSky.GateSunAltDeg);
            Assert.IsFalse(_root.Live.Tick());
            Assert.IsFalse(_root.IsLive);
            Assert.AreEqual(LiveSky.MorningText, _root.Live.LastLeaveText);
            CollectionAssert.Contains(_notices, "Morning. Back to your office.");
            Assert.AreEqual(career, p.JdUt, "career clock untouched");
            Assert.AreEqual(where, p.LocationId);
            Assert.AreEqual(money, p.Money);
            Assert.AreEqual(rep, p.Reputation);
            Assert.AreEqual("istanbul_street", _root.CurrentLocation.Id);
            Assert.AreEqual(career, _root.NowJdUt);
            Assert.AreEqual(career, _root.Snapshot.JdUt, 1e-9, "the office sky at once");
            Assert.AreEqual("istanbul_street", _root.Snapshot.Location.Id);
            var saved = SaveGame.FromJson(File.ReadAllText(_save));
            Assert.AreEqual(career, saved.JdUt, 1e-12);
            Assert.AreEqual(where, saved.LocationId);
            Assert.AreEqual(money, saved.Money);
            Assert.AreEqual(41.0, saved.LiveSpot.LatDeg);

            // the career clock goes on from where it was; Live sky stays shut until night falls again
            _root.Clock.AdvanceHours(1);
            Assert.AreEqual(career + 1.0 / 24.0, p.JdUt, 1e-9);
            Assert.IsFalse(_root.Live.Enter());
        }

        [Test]
        public void NoMoneyInLiveSky()
        {
            SetSpot();
            Assert.IsTrue(_root.Live.Enter());
            CollectionAssert.Contains(_notices, LiveSky.NoMoneyText, "said the first time");
            Assert.IsTrue(_root.Progress.SeenLiveNoMoney);
            _root.Live.Leave();
            _notices.Clear();
            Assert.IsTrue(_root.Live.Enter());
            CollectionAssert.DoesNotContain(_notices, LiveSky.NoMoneyText, "only the first time");

            // a sighting in Live sky: the word, no money
            var p = _root.Progress;
            int money = p.Money;
            var point = new SatellitePoint { LogId = "satellite:station", Name = "Halden Station" };
            var r = SatelliteSighting.Record(p, _root.Content, point, _root.NowJdUt, _root.CurrentLocation.Id, _root.IsLive);
            Assert.IsTrue(r.NewWord);
            Assert.AreEqual(money, p.Money);

            // a report on a Live-only entry: no money and no reputation either way
            p.KnownWords.Add("Star");
            int rep = p.Reputation;
            var obs = new Observation { JdUt = _root.NowJdUt, LocationId = _root.CurrentLocation.Id, BodyType = BodyType.Planet };
            var entry = p.Logbook.Log("planet:jupiter", obs);
            var res = _root.SubmitReport(new Report { EntryNumber = entry.Number, Word = "Star" });
            Assert.AreEqual(Verdict.Wrong, res.Verdict);
            Assert.AreEqual(0, res.MoneyDelta);
            Assert.AreEqual(money, p.Money);
            Assert.AreEqual(rep, p.Reputation);

            // a report on a career entry is judged as usual (no fine any more), even filed in Live sky
            var careerObs = new Observation { JdUt = p.JdUt, LocationId = "istanbul_street", BodyType = BodyType.Planet };
            var careerEntry = p.Logbook.Log("planet:mars", careerObs);
            var fine = _root.SubmitReport(new Report { EntryNumber = careerEntry.Number, Word = "Star" });
            Assert.AreEqual(Verdict.Wrong, fine.Verdict);
            Assert.AreEqual(0, fine.MoneyDelta);
            Assert.AreEqual(money, p.Money);
            Assert.AreEqual(rep, p.Reputation);
        }

        [Test]
        public void KnowledgeOnly_NoShopNoMovesNoMoveOfTheSpot()
        {
            SetSpot();
            var hud = Make("Hud").AddComponent<Hud>();
            var shop = Make("Shop").AddComponent<ShopScreen>();
            UiScreens.Register(ShopScreen.Id, shop);
            var screen = MakeScreen();
            Assert.IsTrue(_root.Live.Enter());
            hud.Refresh();
            Assert.IsFalse(hud.ShopVisible);
            _notices.Clear();
            UiScreens.Open(ShopScreen.Id);
            Assert.IsFalse(shop.IsOpen);
            CollectionAssert.Contains(_notices, LiveSky.NotInLiveText);
            _root.MoveTo("alqueva");
            Assert.IsTrue(_root.IsLive, "no office moves from Live sky");
            Assert.AreEqual("istanbul_street", _root.Progress.LocationId);

            // the spot cannot be moved while in use, even after 30 days
            _now = NightUtc.AddDays(31).AddHours(1);
            screen.Open(null);
            Assert.IsFalse(screen.MoveEnabled);
            Assert.AreEqual(LiveSky.NotInLiveText, screen.MoveText);
            Assert.IsFalse(screen.StartMove());
            _root.Live.Leave();
            hud.Refresh();
            Assert.IsTrue(hud.ShopVisible);
            screen.Rebuild();
            Assert.IsTrue(screen.MoveEnabled);
        }

        [Test]
        public void ChartTries_FollowTheEntryNotTheMode()
        {
            SetSpot();
            var p = _root.Progress;
            var far = new Equatorial(0, -80);
            var career = p.Logbook.Log("planet:mars", new Observation { JdUt = p.JdUt, LocationId = "istanbul_street", TruePosition = new Equatorial(100, 20) });
            for (int i = 0; i < 3; i++) StarChart.Click(career, far, p, _root.Content, _root.Catalog, _root.Live.ChartNight(career));
            Assert.AreEqual(0, StarChart.TriesLeft(career, _root.Live.ChartNight(career)));
            Assert.IsTrue(_root.Live.Enter());
            Assert.AreEqual(0, StarChart.TriesLeft(career, _root.Live.ChartNight(career)), "Live sky gives no fresh tries");

            var live = p.Logbook.Log("planet:jupiter", new Observation { JdUt = _root.NowJdUt, LocationId = LiveSky.LocationId, TruePosition = new Equatorial(100, 20) });
            for (int i = 0; i < 3; i++) StarChart.Click(live, far, p, _root.Content, _root.Catalog, _root.Live.ChartNight(live));
            _root.Live.Leave();
            _root.Clock.SkipToNextDusk();
            _root.Clock.SkipToNextDusk();
            Assert.AreEqual(0, StarChart.TriesLeft(live, _root.Live.ChartNight(live)), "career nights give a Live entry no fresh tries");
            Assert.AreEqual(3, StarChart.TriesLeft(career, _root.Live.ChartNight(career)), "the career entry: a new career night");
            _now = NightUtc.AddDays(1);
            Assert.AreEqual(3, StarChart.TriesLeft(live, _root.Live.ChartNight(live)), "the Live entry: the next real night");
        }

        [Test]
        public void LiveTimes_UseThePcClock()
        {
            SetSpot();
            _root.Progress.LocationId = "alqueva"; // career clock UTC+0; the PC is UTC+3
            _root.RebuildSnapshot();
            var ev = new EventSighting { Id = "satellite:x", Title = "Orvel-1", JdUt = Jd(NightUtc), LocationId = LiveSky.LocationId };
            Assert.AreEqual("Orvel-1  15 Dec 2026  22:00", UiText.EventLine(ev, _root.Content, _root.CurrentLocation));
            var careerEv = new EventSighting { Id = "satellite:y", Title = "Orvel-2", JdUt = Jd(NightUtc), LocationId = "alqueva" };
            Assert.AreEqual("Orvel-2  15 Dec 2026  19:00", UiText.EventLine(careerEv, _root.Content, _root.CurrentLocation));
            Assert.AreEqual(3.0, UiText.TimeLocation(LiveSky.LocationId, _root.Content, _root.CurrentLocation).UtcOffsetHours);
        }

        [Test]
        public void SpotPicker_ClickZoomSkySet_ThenLockedFor30Days()
        {
            var screen = MakeScreen();
            screen.Open(null);
            Assert.IsFalse(screen.SetSpot(), "needs a click and a sky");
            // whole map: x 0..1 = 180 W..180 E, y 0..1 = 90 N..90 S
            screen.ClickMap((float)((29.0 + 180.0) / 360.0), (float)((90.0 - 41.0) / 180.0));
            Assert.AreEqual(LiveSkyScreen.Zoom, screen.MapZoom, "the first click zooms in");
            Assert.AreEqual(29.0, screen.PickLon, 0.01);
            Assert.AreEqual(41.0, screen.PickLat, 0.01);
            // zoomed 6x around the click: the centre is the pick, a step of 0.1 of the width is 6 deg
            screen.ClickMap(0.5f + 0.0013f, 0.5f);
            Assert.AreEqual(29.0 + 0.0013 * 60.0, screen.PickLon, 0.01);
            screen.ChooseSky(SkyChoice.Village);
            Assert.AreEqual("41.0 N, 29.1 E", screen.CoordsText);
            Assert.IsTrue(screen.SetSpot());
            Assert.AreEqual(LiveSkyScreen.Mode.Home, screen.Showing);
            var p = _root.Progress;
            Assert.AreEqual(41.0, p.LiveSpot.LatDeg);
            Assert.AreEqual(29.1, p.LiveSpot.LonDegEast, 1e-12, "rounded to 0.1 deg");
            Assert.AreEqual(5.8, p.LiveSkyNelm);
            Assert.AreEqual(NightUtc, p.LiveSpotSetUtc);
            Assert.IsTrue(File.Exists(_save), "saved at once");
            StringAssert.Contains("\"LonDegEast\": 29.1", File.ReadAllText(_save));

            _now = NightUtc.AddDays(18);
            screen.Rebuild();
            Assert.IsFalse(screen.MoveEnabled);
            Assert.AreEqual("You can move again in 12 days.", screen.MoveText);
            Assert.IsFalse(screen.StartMove());

            _now = NightUtc.AddDays(31);
            screen.Rebuild();
            Assert.IsTrue(screen.MoveEnabled);
            Assert.IsTrue(screen.StartMove());
            Assert.AreEqual(LiveSkyScreen.Mode.Picker, screen.Showing);
            screen.ClickMap(0.5f, 0.3f);
            screen.ChooseSky(SkyChoice.CityCentre);
            Assert.IsTrue(screen.SetSpot());
            Assert.AreEqual(3.0, p.LiveSkyNelm);
            Assert.AreEqual("Your spot is set for good.", screen.MoveText);
            Assert.IsFalse(screen.MoveEnabled);
        }

        [Test]
        public void HudLiveButton_OpensTheScreen_ThenGoesBack()
        {
            var hud = Make("Hud").AddComponent<Hud>();
            var screen = MakeScreen();
            hud.Refresh();
            Assert.AreEqual(Hud.LiveText, hud.LiveButtonText);
            Assert.IsTrue(hud.TimeButtonsEnabled);
            hud.LiveButton();
            Assert.IsTrue(screen.IsOpen);
            screen.Close();
            SetSpot();
            Assert.IsTrue(_root.Live.Enter());
            hud.LiveButton();
            Assert.IsFalse(_root.IsLive, "Back to office");
            Assert.AreEqual(Hud.LiveText, hud.LiveButtonText);
            Assert.AreEqual("istanbul_street", _root.CurrentLocation.Id);
        }

        [Test]
        public void HomeScene_IsBuiltForLiveSky()
        {
            const string path = "Assets/Scenes/Loc_live_home.unity";
            Assert.IsTrue(EditorBuildSettings.scenes.Any(s => s.enabled && s.path == path), "in the build");
            Assert.AreEqual(LiveSkyController.SceneName, Path.GetFileNameWithoutExtension(path));
            var scene = UnityEditor.SceneManagement.EditorSceneManager.OpenScene(path, UnityEditor.SceneManagement.OpenSceneMode.Additive);
            try
            {
                var all = scene.GetRootGameObjects();
                var pano = all.SelectMany(g => g.GetComponentsInChildren<PanoramaRig>(true)).Single();
                Assert.AreEqual("home_night", pano.Night.name);
                Assert.AreEqual("home_night_alpha", pano.NightAlpha.name);
                Assert.AreEqual("home_dusk", pano.Dusk.name);
                Assert.AreEqual("home_day", pano.Day.name);
                Assert.IsFalse(pano.ScopeReady, "no telescope panorama: the roofline ring covers the ground");
                Assert.AreEqual(LiveSky.LocationId, all.SelectMany(g => g.GetComponentsInChildren<RooflineMesh>(true)).Single().LocationId);
                Assert.AreEqual(LiveSky.LocationId, all.SelectMany(g => g.GetComponentsInChildren<TelescopeRig>(true)).Single().LocationId);
                var sl = all.SelectMany(g => g.GetComponentsInChildren<StreetLighting>(true)).Single();
                Assert.AreEqual(0, sl.Baked.Length, "no street props");
                Assert.IsNotNull(sl.Lamp, "the kiosk wall lamp");
                Assert.AreEqual(1, all.SelectMany(g => g.GetComponentsInChildren<LiveSkyScreen>(true)).Count());
                Assert.AreEqual(1, all.SelectMany(g => g.GetComponentsInChildren<Hud>(true)).Count());
            }
            finally { UnityEditor.SceneManagement.EditorSceneManager.CloseScene(scene, true); }
            // the career scenes have the screen and the HUD button too
            var hudUxml = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>("Assets/UI/Hud.uxml");
            Assert.IsNotNull(hudUxml.CloneTree().Q<Button>("live"));
            foreach (var p in new[] { "Assets/Scenes/Loc_istanbul_street.unity", "Assets/Scenes/Loc_alqueva.unity" })
            {
                var s = UnityEditor.SceneManagement.EditorSceneManager.OpenScene(p, UnityEditor.SceneManagement.OpenSceneMode.Additive);
                try { Assert.AreEqual(1, s.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<LiveSkyScreen>(true)).Count(), p); }
                finally { UnityEditor.SceneManagement.EditorSceneManager.CloseScene(s, true); }
            }
        }

        [Test]
        public void HomePanorama_MaskMatchesWhatIsDrawn()
        {
            // The 1 deg mask (raycast in Blender) against the night alpha's edge: never below what is drawn by more than
            // 0.5 deg (no star shows over the drawn roofs), close in general, and the open horizon <= 5 deg.
            var home = _root.Content.LiveHome;
            var png = File.ReadAllBytes(Path.Combine(Application.dataPath, "Art/Panoramas/home_night_alpha.png"));
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
            try
            {
                Assert.IsTrue(tex.LoadImage(png, false), "LoadImage failed (LFS pointer not pulled?)");
                int w = tex.width, h = tex.height;
                Assert.AreEqual(4096, w);
                Assert.AreEqual(2048, h);
                int bpp, ch = 0;
                switch (tex.format)
                {
                    case TextureFormat.R8: case TextureFormat.Alpha8: bpp = 1; break;
                    case TextureFormat.RGB24: bpp = 3; break;
                    case TextureFormat.RGBA32: bpp = 4; break;
                    case TextureFormat.ARGB32: bpp = 4; ch = 1; break;
                    default: Assert.Fail("Unexpected format after LoadImage: " + tex.format); return;
                }
                var raw = tex.GetRawTextureData<byte>().ToArray();
                var px = new byte[w * h];
                for (int i = 0; i < px.Length; i++) px[i] = raw[i * bpp + ch];
                var diffs = new List<double>();
                for (int az = 0; az < 360; az++)
                {
                    double xc = az / 360.0 * w - 0.5;
                    double edge = Math.Max(EdgeAlt(px, w, h, ((int)Math.Floor(xc) + w) % w), EdgeAlt(px, w, h, ((int)Math.Ceiling(xc) + w) % w));
                    double d = home.HorizonMaskDeg[az] - edge;
                    Assert.GreaterOrEqual(d, -0.5, "az " + az + ": mask " + home.HorizonMaskDeg[az] + " below the drawn edge " + edge);
                    diffs.Add(Math.Abs(d));
                }
                diffs.Sort();
                Assert.Less(diffs[180], 0.1, "median");
                Assert.LessOrEqual(home.HorizonMaskDeg.Max(), 5.0);
            }
            finally { UnityEngine.Object.DestroyImmediate(tex); }
        }

        /// <summary>First alpha 0.5 crossing from the top in column x (rows top-down), altitude in degrees.</summary>
        private static double EdgeAlt(byte[] px, int w, int h, int x)
        {
            // Texture2D rows are bottom-up: image row y is texture row h - 1 - y
            float A(int y) => px[(h - 1 - y) * w + x] / 255f;
            for (int y = 1; y < h; y++)
            {
                float a1 = A(y);
                if (a1 < 0.5f) continue;
                float a0 = A(y - 1);
                double f = a1 == a0 ? 0 : (0.5 - a0) / (a1 - a0);
                return 90.0 - (y - 1 + f + 0.5) / h * 180.0;
            }
            return -90.0;
        }
    }
}
