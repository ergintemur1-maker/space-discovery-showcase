using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using StarDiscovery.Core;
using StarDiscovery.Game;
using StarDiscovery.Game.Sky;
using StarDiscovery.Game.Telescope;
using StarDiscovery.Game.UI;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;

namespace StarDiscovery.Tests
{
    /// <summary>
    /// Logbook filter, Task 3: every look saves a small JPG of what the view camera shows, next to the (temp) save in
    /// "snapshots"; the file name is kept on the look (or the satellite sighting); deleting an entry deletes its
    /// pictures only; a missing or broken file loads nothing and never throws. Temp saves in a fresh temp folder only.
    /// </summary>
    public class SnapshotTests
    {
        /// <summary>15 Dec 2026, 21:00 on the Istanbul street: the Moon is up.</summary>
        private static readonly DateTime Evening = new DateTime(2026, 12, 15, 21, 0, 0);
        private const string ScenePath = "Assets/Scenes/Loc_istanbul_street.unity";

        private readonly List<GameObject> _gos = new List<GameObject>();
        private string _dir, _save, _previous;
        private bool _openedScene;
        private GameRoot _root;

        [SetUp]
        public void SetUp()
        {
            UiScreens.Reset();
            _previous = EditorSceneManager.GetActiveScene().path;
            _openedScene = false;
            _dir = Path.Combine(Path.GetTempPath(), "sd_snap_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
            _save = Path.Combine(_dir, "save.json");
        }

        [TearDown]
        public void TearDown()
        {
            UiScreens.Reset();
            GameRoot.ResetEntryDeleted();
            Snapshots.ClearCache();
            foreach (var g in _gos) if (g != null) UnityEngine.Object.DestroyImmediate(g);
            _gos.Clear();
            if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
            if (_openedScene && !string.IsNullOrEmpty(_previous)) EditorSceneManager.OpenScene(_previous, OpenSceneMode.Single);
        }

        private GameObject Make(string name) { var g = new GameObject(name); _gos.Add(g); return g; }

        /// <summary>The UiTests boot: a GameRoot on the temp save, the Istanbul street at Evening.</summary>
        private void Boot()
        {
            var go = Make("GameRoot");
            go.AddComponent<GameClock>();
            _root = go.AddComponent<GameRoot>();
            _root.SavePath = _save;
            _root.Boot();
            _root.EnsureReady(); // edit mode: Awake did not run, so register as Instance
            TelescopeTests.FocusAll(_root.Progress);
            _root.Progress.SeenFlipTip = true;
            _root.Progress.LocationId = "istanbul_street";
            _root.Progress.JdUt = _root.CurrentLocation.LocalToJdUt(Evening);
            _root.RebuildSnapshot();
        }

        /// <summary>The real street scene (its cameras, telescope view and sky), then the boot; its controller.</summary>
        private TelescopeController OpenStreet()
        {
            _openedScene = true;
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            Boot();
            var tc = UnityEngine.Object.FindFirstObjectByType<TelescopeController>();
            Assert.IsNotNull(tc);
            tc.Root = _root;
            tc.Configure(tc.Look, tc.View, null, null); // no judge panel or HUD in edit mode
            return tc;
        }

        private string Folder => Path.Combine(_dir, "snapshots");

        /// <summary>A layer no scene uses (TagManager: 31 is unnamed).</summary>
        private const int OwnLayer = 31;

        private static byte[] Jpg()
        {
            var t = new Texture2D(8, 8, TextureFormat.RGB24, false);
            try { return t.EncodeToJPG(75); }
            finally { UnityEngine.Object.DestroyImmediate(t); }
        }

        private string Pic(string name)
        {
            Directory.CreateDirectory(Folder);
            File.WriteAllBytes(Path.Combine(Folder, name), Jpg());
            return name;
        }

        /// <summary>A file name only, in the temp snapshots folder, a JPG (FF D8) under 200 KB.</summary>
        private void AssertPicture(string name)
        {
            Assert.IsNotNull(name);
            Assert.AreEqual(Path.GetFileName(name), name, "a file name only");
            string path = Path.Combine(Folder, name);
            Assert.IsTrue(File.Exists(path), path);
            var bytes = File.ReadAllBytes(path);
            Assert.Greater(bytes.Length, 2);
            Assert.AreEqual(0xFF, bytes[0]);
            Assert.AreEqual(0xD8, bytes[1]);
            Assert.Less(bytes.Length, 200 * 1024, "small");
            TestContext.Out.WriteLine($"{name}: {bytes.Length / 1024.0:0.0} KB");
        }

        [Test]
        public void LogTakesASnapshot()
        {
            var tc = OpenStreet();
            var s = _root.Snapshot;
            tc.Look.SetAim(s.Moon.Horizontal);
            Assert.AreSame(tc.Look.Camera, tc.ViewCamera, "naked eye: the naked-eye camera");
            var e = tc.LogNow();
            Assert.IsNotNull(e);
            Assert.AreEqual("moon", e.BodyId);
            string first = e.Observations[0].SnapshotFile;
            AssertPicture(first);
            StringAssert.Contains(first, File.ReadAllText(_save), "the save keeps the file name");

            _root.Progress.EyepieceId = "ep_25";
            tc.SetMode(TelescopeMode.Eyepiece);
            Assert.AreEqual(TelescopeMode.Eyepiece, tc.Mode);
            Assert.AreSame(tc.View.Camera, tc.ViewCamera, "scope on: the eyepiece camera");
            tc.SetAim(s.Moon.Horizontal);
            var e2 = tc.LogNow();
            Assert.AreSame(e, e2);
            Assert.AreEqual(2, e.Observations.Count);
            string second = e.Observations[1].SnapshotFile;
            AssertPicture(second);
            Assert.AreNotEqual(first, second, "each look its own picture");
            StringAssert.Contains(second, File.ReadAllText(_save));

            var tex = Snapshots.Load(_root, first);
            Assert.IsNotNull(tex);
            Assert.AreEqual(Snapshots.Width, tex.width);
            Assert.AreEqual(Snapshots.Height, tex.height);
            Assert.AreSame(tex, Snapshots.Load(_root, first), "kept in the cache");
        }

        /// <summary>
        /// The telescope turns its image with a projection set by hand, made for the screen's shape: on a 4:3 screen the
        /// 16:9 picture still shows a round ball round, and the camera is left as it was.
        /// </summary>
        [Test]
        public void TurnedViewKeepsItsShape()
        {
            Boot();
            var cam = Make("Cam").AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Color.black;
            cam.fieldOfView = 30f;
            cam.cullingMask = 1 << OwnLayer; // only the ball, whatever scene an earlier test left open
            cam.aspect = 4f / 3f; // a screen that is not 16:9
            cam.projectionMatrix = Matrix4x4.Scale(new Vector3(-1f, 1f, 1f)) * cam.projectionMatrix; // mirrored, as a diagonal
            var ball = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            _gos.Add(ball);
            ball.transform.position = new Vector3(0f, 0f, 10f);
            ball.transform.localScale = Vector3.one * 2f;
            ball.layer = OwnLayer;
            var mat = new Material(Shader.Find("Universal Render Pipeline/Unlit")) { color = Color.white };
            var read = new Texture2D(2, 2);
            try
            {
                ball.GetComponent<Renderer>().sharedMaterial = mat;
                var before = cam.projectionMatrix;
                string name = Snapshots.Take(_root, cam);
                AssertPicture(name);
                Assert.AreEqual(before, cam.projectionMatrix, "the camera is left as it was");
                Assert.IsNull(cam.targetTexture, "still drawing to the screen");
                Assert.IsTrue(read.LoadImage(File.ReadAllBytes(Path.Combine(Folder, name))));
                int minX = int.MaxValue, maxX = -1, minY = int.MaxValue, maxY = -1;
                var px = read.GetPixels32();
                for (int y = 0; y < read.height; y++)
                    for (int x = 0; x < read.width; x++)
                        if (px[y * read.width + x].r > 128)
                        {
                            minX = Math.Min(minX, x); maxX = Math.Max(maxX, x);
                            minY = Math.Min(minY, y); maxY = Math.Max(maxY, y);
                        }
                Assert.GreaterOrEqual(maxX, 0, "the ball is in the picture");
                double w = maxX - minX + 1, h = maxY - minY + 1;
                TestContext.Out.WriteLine($"ball {w} x {h} px");
                Assert.That(w / h, Is.InRange(0.93, 1.07), "round, not stretched");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(mat);
                UnityEngine.Object.DestroyImmediate(read);
            }
        }

        /// <summary>
        /// Pixel-sized things (star points, Airy rings) are set from the camera's pixel height: the picture is rendered
        /// at that height (16:9 wide) and scaled down to 960 x 540, so they keep their size against the frame. A camera
        /// drawing into its own target keeps it.
        /// </summary>
        [Test]
        public void RendersAtTheCamerasHeight()
        {
            Boot();
            var cam = Make("Cam").AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Color.gray;
            Assert.AreEqual(cam.pixelHeight, Snapshots.RenderSize(cam).y, "the screen's height");
            foreach (var (w, h) in new[] { (1920, 1080), (2560, 1440), (3840, 2160), (640, 360) })
            {
                var own = new RenderTexture(w, h, 24);
                try
                {
                    cam.targetTexture = own;
                    var size = Snapshots.RenderSize(cam);
                    Assert.AreEqual(h, size.y, $"{w}x{h}: rendered at its height");
                    Assert.AreEqual(Mathf.RoundToInt(h * 16f / 9f), size.x, "16:9");
                    string name = Snapshots.Take(_root, cam);
                    AssertPicture(name);
                    Assert.AreSame(own, cam.targetTexture, "its own target is given back");
                    var tex = Snapshots.Load(_root, name);
                    Assert.AreEqual(Snapshots.Width, tex.width);
                    Assert.AreEqual(Snapshots.Height, tex.height);
                }
                finally
                {
                    cam.targetTexture = null;
                    UnityEngine.Object.DestroyImmediate(own);
                }
            }
        }

        [Test]
        public void NeverNextToTheRealSave()
        {
            Boot();
            string folder = Snapshots.Folder(_root);
            Assert.AreEqual(Path.GetFullPath(Folder), Path.GetFullPath(folder));
            string real = Path.GetFullPath(Application.persistentDataPath);
            Assert.IsFalse(Path.GetFullPath(folder).StartsWith(real, StringComparison.OrdinalIgnoreCase), "not beside the real save");

            var cam = Make("Cam").AddComponent<Camera>();
            string name = Snapshots.Take(_root, cam);
            AssertPicture(name);
            Assert.IsFalse(File.Exists(Path.Combine(real, "snapshots", name)));
        }

        [Test]
        public void MissingFileLoadsNothing()
        {
            Boot();
            Directory.CreateDirectory(Folder);
            File.WriteAllBytes(Path.Combine(Folder, "empty.jpg"), new byte[0]);
            File.WriteAllText(Path.Combine(Folder, "text.jpg"), "not a picture at all");
            File.WriteAllBytes(Path.Combine(_dir, "outside.jpg"), Jpg());

            Assert.IsNull(Snapshots.Load(_root, null));
            Assert.IsNull(Snapshots.Load(_root, ""));
            Assert.IsNull(Snapshots.Load(_root, "nope.jpg"));
            Assert.IsNull(Snapshots.Load(_root, "empty.jpg"), "zero bytes");
            Assert.IsNull(Snapshots.Load(_root, "text.jpg"), "a text file named .jpg");
            Assert.IsNull(Snapshots.Load(_root, "../outside.jpg"), "never outside the folder");
            Assert.IsNull(Snapshots.Load(null, "nope.jpg"));
            Assert.IsNull(Snapshots.Load(_root, "a|b.jpg"), "a name edited by hand: a character no file name holds");
            Assert.IsNull(Snapshots.Load(_root, "a?b.jpg"));
            LogAssert.NoUnexpectedReceived();

            Assert.IsNotNull(Snapshots.Load(_root, Pic("real.jpg")), "a real picture beside them loads");
        }

        [Test]
        public void CacheKeepsAtMost24()
        {
            Boot();
            for (int i = 0; i < 25; i++) Pic("p" + i + ".jpg");
            var p0 = Snapshots.Load(_root, "p0.jpg");
            var p1 = Snapshots.Load(_root, "p1.jpg");
            for (int i = 2; i < 24; i++) Assert.IsNotNull(Snapshots.Load(_root, "p" + i + ".jpg"));
            Assert.AreSame(p0, Snapshots.Load(_root, "p0.jpg"), "24 fit; p0 is now the most recent");
            Assert.IsNotNull(Snapshots.Load(_root, "p24.jpg"));
            Assert.IsTrue(p1 == null, "the least recently used one is dropped and destroyed");
            Assert.IsTrue(p0 != null, "a recently used one stays");
        }

        [Test]
        public void DeleteRemovesOnlyItsPictures()
        {
            Boot();
            var book = _root.Progress.Logbook;
            double jd = _root.Progress.JdUt;
            Observation Look(string pic, double dt) =>
                new Observation { JdUt = jd + dt, LocationId = "istanbul_street", BodyType = BodyType.Moon, SnapshotFile = pic };
            var a = book.Log("moon", Look(Pic("a1.jpg"), 0.0));
            book.Log("moon", Look(Pic("a2.jpg"), 0.01));
            book.Log("moon", Look(null, 0.02)); // an old look without a picture
            var b = book.Log("planet:mars", new Observation
                { JdUt = jd, LocationId = "istanbul_street", BodyType = BodyType.Planet, SnapshotFile = Pic("b1.jpg") });
            book.Events.Add(new EventSighting
                { Id = "satellite:test", Title = "Halden Station", JdUt = jd, LocationId = "istanbul_street", HeightKm = 420, SnapshotFile = Pic("s1.jpg") });
            Pic("other.jpg");
            var shown = Snapshots.Load(_root, "a1.jpg");
            Assert.IsNotNull(shown);

            Assert.IsTrue(_root.DeleteEntry(a.Number));
            Assert.IsFalse(File.Exists(Path.Combine(Folder, "a1.jpg")));
            Assert.IsFalse(File.Exists(Path.Combine(Folder, "a2.jpg")));
            Assert.IsTrue(File.Exists(Path.Combine(Folder, "b1.jpg")), "another entry's picture stays");
            Assert.IsTrue(File.Exists(Path.Combine(Folder, "s1.jpg")), "the sighting's picture stays");
            Assert.IsTrue(File.Exists(Path.Combine(Folder, "other.jpg")));
            Assert.IsTrue(shown == null, "its cached picture is let go");
            Assert.IsNull(Snapshots.Load(_root, "a1.jpg"));

            // a picture deleted by hand: the delete still goes through
            File.Delete(Path.Combine(Folder, "b1.jpg"));
            Assert.IsTrue(_root.DeleteEntry(b.Number));
            Assert.IsNull(book.Find(b.Number));
            Assert.IsTrue(File.Exists(Path.Combine(Folder, "s1.jpg")));
            Assert.IsFalse(File.Exists(Path.Combine(Path.GetFullPath(Application.persistentDataPath), "snapshots", "s1.jpg")), "nothing beside the real save");

            // a picture name edited by hand into one no file can have: the delete still goes through
            var c = book.Log("planet:jupiter", new Observation
                { JdUt = jd, LocationId = "istanbul_street", BodyType = BodyType.Planet, SnapshotFile = "a|b.jpg" });
            Assert.DoesNotThrow(() => Assert.IsTrue(_root.DeleteEntry(c.Number)));
            Assert.IsNull(book.Find(c.Number));
            Assert.IsTrue(File.Exists(Path.Combine(Folder, "s1.jpg")), "nothing else deleted");
            Assert.IsTrue(File.Exists(Path.Combine(Folder, "other.jpg")));
        }

        [Test]
        public void SatelliteSnapshot()
        {
            OpenStreet();
            _root.Progress.KnownWords.Add(EventWords.Satellite); // a notice, not the first card
            var rig = UnityEngine.Object.FindFirstObjectByType<SkyRig>();
            Assert.IsNotNull(rig);
            var sat = rig.Satellites;
            Assert.IsNotNull(sat, "the street has satellites");
            rig.Init(_root.Catalog, _root.CurrentLocation);
            rig.Apply(_root.Snapshot, _root.NowJdUt, rig.Look.CurrentAim); // as each frame: the naked-eye camera goes along

            var pts = new List<SatellitePoint>();
            for (int min = 0; min < 180 && pts.Count == 0; min++)
                SatelliteSim.Fill(_root.NowJdUt + min / 1440.0, _root.CurrentLocation, 9, pts, false);
            Assert.Greater(pts.Count, 0);
            var p = pts[0];
            var r = sat.Log(p);
            Assert.IsNotNull(r);
            AssertPicture(r.Entry.SnapshotFile);
            Assert.IsTrue(r.Entry.HeightKm.HasValue);
            Assert.AreEqual(p.HeightKm, r.Entry.HeightKm.Value, 1e-9);
            StringAssert.Contains(r.Entry.SnapshotFile, File.ReadAllText(_save), "saved with the sighting");
        }

        [Test]
        public void TakeNeverBreaksLogging()
        {
            Boot();
            Assert.IsNull(Snapshots.Take(_root, null));
            var cam = Make("Cam").AddComponent<Camera>();
            Assert.IsNull(Snapshots.Take(null, cam));

            var tc = Make("Telescope").AddComponent<TelescopeController>();
            tc.Configure(null, null, null, null);
            tc.Root = _root;
            Assert.IsNull(tc.ViewCamera);
            tc.SetAim(_root.Snapshot.Moon.Horizontal);
            var e = tc.LogNow();
            Assert.IsNotNull(e, "logged without a camera");
            Assert.AreEqual("moon", e.BodyId);
            Assert.IsNull(e.Observations[0].SnapshotFile);
            Assert.IsTrue(File.Exists(_save));
        }
    }
}
