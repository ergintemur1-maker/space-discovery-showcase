using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using StarDiscovery.Core;
using StarDiscovery.Game;
using StarDiscovery.Game.Sky;
using StarDiscovery.Game.UI;
using UnityEditor;
using UnityEngine;

namespace StarDiscovery.Tests
{
    /// <summary>
    /// Plan 3 Task 7, the game side of real satellites: the TleCache on GameRoot downloads only in Live sky, the renderer
    /// shows only real satellites in Live sky (none without data, never the simulated ones) and the simulation in game
    /// time. The fetcher is a fake: no test touches the network. Core: core-tests/Events/Sgp4Tests.
    /// </summary>
    public class RealSatelliteTests
    {
        private const string IssText =
            "ISS (ZARYA)\n" +
            "1 25544U 98067A   08264.51782528 -.00002182  00000-0 -11606-4 0  2927\n" +
            "2 25544  51.6416 247.4627 0006703 130.5360 325.0288 15.72125391563537\n";

        private static readonly DateTime NightUtc = new DateTime(2026, 12, 15, 19, 0, 0, DateTimeKind.Utc);

        private readonly List<GameObject> _gos = new List<GameObject>();
        private string _save, _dir;
        private GameRoot _root;
        private DateTime _now;
        private FakeFetcher _net;

        private sealed class FakeFetcher : ITleFetcher
        {
            public Func<string, string> Answer = url => IssText;
            public readonly List<string> Urls = new List<string>();
            public void Fetch(string url, Action<string> done) { Urls.Add(url); done(Answer(url)); }
        }

        private sealed class OnePointSource : ISatelliteSource
        {
            public SatellitePoint Point;
            public void Fill(double jdUt, Location loc, double nelm, List<SatellitePoint> into) { into.Clear(); into.Add(Point); }
        }

        [SetUp]
        public void SetUp()
        {
            UiScreens.Reset();
            _save = Path.Combine(Path.GetTempPath(), "sd_real_" + Guid.NewGuid().ToString("N") + ".json");
            _dir = Path.Combine(Path.GetTempPath(), "sd_real_tle_" + Guid.NewGuid().ToString("N"));
            var go = new GameObject("GameRoot");
            _gos.Add(go);
            go.AddComponent<GameClock>();
            _root = go.AddComponent<GameRoot>();
            _root.SavePath = _save;
            _root.Boot();
            _root.EnsureReady();
            _root.Progress.LocationId = "alqueva";
            _root.RebuildSnapshot();
            _now = NightUtc;
            _root.Live.UtcNow = () => _now;
            _root.Live.UtcOffsetHours = () => 3.0;
            _root.Live.LoadScenes = false;
            _net = new FakeFetcher();
            Assert.IsNotNull(_root.Satellites, "GameRoot carries the TleCache");
            _root.Satellites.Folder = _dir;
            _root.Satellites.Fetcher = _net;
        }

        [TearDown]
        public void TearDown()
        {
            if (_root != null && _root.IsLive) _root.Live.Leave();
            UiScreens.Reset();
            foreach (var g in _gos) if (g != null) UnityEngine.Object.DestroyImmediate(g);
            _gos.Clear();
            foreach (var f in Directory.GetFiles(Path.GetDirectoryName(_save), Path.GetFileName(_save) + "*")) File.Delete(f);
            if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
        }

        private SatelliteRenderer MakeRenderer()
        {
            var go = new GameObject("Satellites");
            _gos.Add(go);
            go.AddComponent<MeshFilter>();
            go.AddComponent<MeshRenderer>().sharedMaterial = AssetDatabase.LoadAssetAtPath<Material>("Assets/Art/Materials/Mat_Satellite.mat");
            return go.AddComponent<SatelliteRenderer>();
        }

        private void EnterLive()
        {
            if (_root.Progress.LiveSpot == null)
                Assert.IsTrue(LiveSky.SetSpot(_root.Progress, 41.0263, 28.9741, SkyChoice.Suburb, _now));
            Assert.IsTrue(_root.Live.Enter());
            Assert.IsTrue(_root.IsLive);
        }

        [Test]
        public void NeverDownloadsInGameTime()
        {
            // game time, no cache at all: never a download
            for (int i = 0; i < 5; i++) _root.Satellites.Check();
            Assert.AreEqual(0, _net.Urls.Count);
            Assert.IsFalse(Directory.Exists(_dir));
            // Live sky: the three groups from celestrak.org over HTTPS
            EnterLive();
            Assert.AreEqual(3, _root.Satellites.Check());
            foreach (var u in _net.Urls) Assert.IsTrue(TleCache.Allowed(u), u);
            // back in game time, days later: nothing more
            _root.Live.Leave();
            _now = NightUtc.AddDays(5);
            _root.Satellites.Check();
            Assert.AreEqual(3, _net.Urls.Count);
            // only https://celestrak.org
            Assert.IsFalse(TleCache.Allowed("http://celestrak.org/NORAD/elements/gp.php?GROUP=stations&FORMAT=tle"));
            Assert.IsFalse(TleCache.Allowed("https://celestrak.org.example.com/x"));
            Assert.IsFalse(TleCache.Allowed("https://example.com/celestrak.org"));
        }

        [Test]
        public void LiveSkyShowsOnlyRealSatellites()
        {
            var r = MakeRenderer();
            Assert.AreSame(SatelliteSim.GameTime, r.ActiveSource, "game time: the simulation");

            // Live sky with no data (offline): an empty real source, not the simulation
            _net.Answer = url => null;
            EnterLive();
            _root.Satellites.Check();
            Assert.AreNotSame(SatelliteSim.GameTime, r.ActiveSource);
            var pts = new List<SatellitePoint>();
            r.ActiveSource.Fill(_root.NowJdUt, _root.CurrentLocation, 7.0, pts);
            Assert.AreEqual(0, pts.Count, "offline: no satellites");
            r.Apply(_root.Snapshot, _root.NowJdUt, null, true);
            Assert.AreEqual(0, r.Drawn.Count);
            _root.Live.Leave();

            // with data: the feed's source (one object in three groups = one satellite)
            var root2 = _root.Satellites;
            _net.Answer = url => IssText;
            _now = NightUtc.AddHours(3); // past the 2 h retry after the failure
            EnterLive();
            root2.Check();
            var src = r.ActiveSource as RealSatelliteSource;
            Assert.IsNotNull(src);
            Assert.AreEqual(1, src.Count);
            Assert.AreEqual("ISS (ZARYA)", src.Satellites[0].Name);
        }

        [Test]
        public void LiveSourceIsDrawnAndClicked_WithTheRealName()
        {
            var r = MakeRenderer();
            var stub = new OnePointSource
            {
                Point = new SatellitePoint
                {
                    LogId = "satellite:norad-25544", Name = "ISS (ZARYA)", Kind = SatelliteKind.Real,
                    Pos = new Horizontal(45, 180), RangeKm = 550, HeightKm = 420, PhaseDeg = 60, Lit = 1, Mag = -3,
                },
            };
            r.LiveSource = stub;
            // game time ignores the Live source
            r.Apply(_root.Snapshot, _root.NowJdUt, null, true);
            Assert.IsFalse(r.Drawn.Exists(p => p.LogId == stub.Point.LogId));
            EnterLive();
            r.Apply(_root.Snapshot, _root.NowJdUt, null, true);
            Assert.AreEqual(1, r.Drawn.Count);
            Assert.AreEqual("ISS (ZARYA)", r.Drawn[0].Name);
            Assert.AreEqual(4, r.Mesh.vertexCount);
            var aim = new Horizontal(45 + Coords.RefractionDeg(45), 180.5);
            var res = r.ClickDirection(aim);
            Assert.IsNotNull(res);
            var e = _root.Progress.Logbook.Events.Find(x => x.Id == "satellite:norad-25544");
            Assert.IsNotNull(e, "logged under its catalog number");
            Assert.AreEqual("ISS (ZARYA)", e.Title);
            Assert.AreEqual(LiveSky.LocationId, e.LocationId);
            Assert.AreEqual(0, res.MoneyDelta, "Live sky: no money");
        }
    }
}
