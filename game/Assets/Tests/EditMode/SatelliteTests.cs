using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using StarDiscovery.Core;
using StarDiscovery.Game;
using StarDiscovery.Game.Sky;
using StarDiscovery.Game.UI;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace StarDiscovery.Tests
{
    /// <summary>
    /// Plan 3 Task 5: satellites in game time. Evenings of December 2026 from the Alqueva office: the renderer draws the
    /// simulation's seen satellites (none by day), allocates nothing per frame, a click on one logs it and the first
    /// teaches "Satellite"; GPU readback for the look (a steady round point, dimmer and warmer at the shadow's edge).
    /// </summary>
    public class SatelliteTests
    {
        private readonly List<GameObject> _gos = new List<GameObject>();
        private readonly List<UnityEngine.Object> _objs = new List<UnityEngine.Object>();
        private string _save;
        private GameRoot _root;

        [SetUp]
        public void SetUp()
        {
            UiScreens.Reset();
            _save = Path.Combine(Path.GetTempPath(), "sd_sat_" + Guid.NewGuid().ToString("N") + ".json");
            var go = Make("GameRoot");
            go.AddComponent<GameClock>();
            _root = go.AddComponent<GameRoot>();
            _root.SavePath = _save;
            _root.Boot();
            _root.EnsureReady();
            _root.Progress.LocationId = "alqueva";
        }

        [TearDown]
        public void TearDown()
        {
            UiScreens.Reset();
            foreach (var g in _gos) if (g != null) UnityEngine.Object.DestroyImmediate(g);
            _gos.Clear();
            foreach (var o in _objs) if (o != null) UnityEngine.Object.DestroyImmediate(o);
            _objs.Clear();
            foreach (var f in Directory.GetFiles(Path.GetDirectoryName(_save), Path.GetFileName(_save) + "*")) File.Delete(f);
        }

        private GameObject Make(string name) { var g = new GameObject(name); _gos.Add(g); return g; }

        private Location Loc => _root.CurrentLocation;

        private void At(double jdUt)
        {
            _root.Progress.JdUt = jdUt;
            _root.RebuildSnapshot();
        }

        private SatelliteRenderer MakeRenderer()
        {
            var go = Make("Satellites");
            go.AddComponent<MeshFilter>();
            go.AddComponent<MeshRenderer>().sharedMaterial = AssetDatabase.LoadAssetAtPath<Material>("Assets/Art/Materials/Mat_Satellite.mat");
            return go.AddComponent<SatelliteRenderer>();
        }

        /// <summary>Moments (20 s apart) in the evening twilights from 1 Dec 2026 with at least one satellite seen.</summary>
        private IEnumerable<(double jd, List<SatellitePoint> pts)> SeenMoments(int evenings = 10)
        {
            for (int d = 0; d < evenings; d++)
            {
                double dusk = Loc.LocalToJdUt(new DateTime(2026, 12, 1 + d, 17, 40, 0));
                for (double t = dusk; t < dusk + 2.0 / 24; t += 20.0 / 86400)
                {
                    var pts = new List<SatellitePoint>();
                    SatelliteSim.Fill(t, Loc, MeteorShowers.NelmAt(t, Loc), pts);
                    if (pts.Count > 0) yield return (t, pts);
                }
            }
        }

        [Test]
        public void RendererDrawsTheSeenSatellites()
        {
            var r = MakeRenderer();
            var (t, pts) = SeenMoments().First(m => m.pts.Count >= 2);
            At(t);
            var expected = new List<SatellitePoint>();
            SatelliteSim.Fill(t, Loc, _root.Snapshot.EffectiveNelm, expected);
            r.Apply(_root.Snapshot, t, null, true);
            TestContext.Out.WriteLine($"{Loc.JdUtToLocal(t):u}: " + string.Join(", ", r.Drawn.Select(p => $"{p.Name} {p.Mag:0.0} at {p.Pos.AltDeg:0}")));
            Assert.Greater(expected.Count, 0);
            CollectionAssert.AreEqual(expected.Select(p => p.LogId), r.Drawn.Select(p => p.LogId));
            Assert.AreEqual(4 * expected.Count, r.Mesh.vertexCount, "one round point each");

            // Moving: 2 s later the same satellite is elsewhere.
            var first = r.Drawn[0];
            r.Apply(_root.Snapshot, t + 2.0 / 86400, null, true);
            var later = r.Drawn.FirstOrDefault(p => p.LogId == first.LogId && p.Source == first.Source);
            Assert.AreEqual(first.LogId, later.LogId);
            double moved = Coords.SeparationDeg(first.Pos, later.Pos);
            Assert.That(moved, Is.InRange(0.1, 4.0), "moves across the sky");

            // Hidden (telescope, fast clock): nothing.
            r.Apply(_root.Snapshot, t, null, false);
            Assert.AreEqual(0, r.Drawn.Count);
            Assert.AreEqual(0, r.Mesh.vertexCount);

            // Broad daylight: nothing, though satellites are up and sunlit.
            double noon = Loc.LocalToJdUt(new DateTime(2026, 12, 2, 12, 0, 0));
            At(noon);
            r.Apply(_root.Snapshot, noon, null, true);
            Assert.AreEqual(0, r.Drawn.Count);
            var all = new List<SatellitePoint>();
            SatelliteSim.Fill(noon, Loc, 9, all, false);
            Assert.IsTrue(all.Any(p => p.Lit > 0), "some are up and sunlit at noon");
        }

        /// <summary>Drawing satellites allocates nothing per frame (GC Allocated In Frame, with a control).</summary>
        [Test]
        public void SatelliteRenderer_NoPerFrameAllocation()
        {
            var r = MakeRenderer();
            var (t0, _) = SeenMoments().First();
            At(t0);
            var s = _root.Snapshot;
            int frame = 0, drawnFrames = 0;
            void Frame()
            {
                r.Apply(s, t0 + (frame % 1000) * 0.05 / 86400.0, null, true);
                if (r.Drawn.Count > 0) drawnFrames++;
                frame++;
            }
            object sink = null;
            long Measure(Action a)
            {
                for (int i = 0; i < 1000; i++) a(); // warm: lists grow to size, the trains up are built
                using (var rec = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Memory, "GC Allocated In Frame"))
                {
                    long before = rec.CurrentValue;
                    for (int i = 0; i < 1000; i++) a();
                    return rec.CurrentValue - before;
                }
            }
            long control = Measure(() => sink = new object[4]);
            Assert.Greater(control, 16000, "control: the counter sees allocations");
            drawnFrames = 0;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            long bytes = Measure(Frame);
            sw.Stop();
            TestContext.Out.WriteLine($"satellite frames: {bytes} bytes / 1000 frames (control {control}), drawn in {drawnFrames / 2} of 1000, " +
                $"{sw.Elapsed.TotalMilliseconds / 2000.0:0.000} ms a frame");
            Assert.Greater(drawnFrames, 0, "satellites were drawn");
            Assert.Less(bytes, 2000, "no per-frame allocation (0 expected)");
            _ = sink;
        }

        private static Horizontal Drawn(SatellitePoint p) => new Horizontal(p.Pos.AltDeg + Coords.RefractionDeg(p.Pos.AltDeg), p.Pos.AzDeg);

        [Test]
        public void SatelliteWordTaughtOnce()
        {
            var r = MakeRenderer();
            var card = Make("Card").AddComponent<CongratsCard>();
            UiScreens.Register(CongratsCard.Id, card);
            var notices = new List<string>();
            Action<string> grab = notices.Add;
            UiScreens.Notice += grab;
            try
            {
                var moments = SeenMoments().ToList();
                var (t0, pts0) = moments.First();
                var p0 = pts0[0];
                var (t1, pts1) = moments.First(m => m.pts.Any(p => p.LogId != p0.LogId));
                var p1 = pts1.First(p => p.LogId != p0.LogId);
                int money = _root.Progress.Money;

                At(t0);
                var aim = Drawn(p0);
                Assert.IsNull(r.ClickDirection(new Horizontal(aim.AltDeg, aim.AzDeg + 30)), "empty sky");
                var res = r.ClickDirection(aim);
                Assert.IsNotNull(res);
                Assert.IsTrue(res.NewWord);
                Assert.IsTrue(card.IsOpen);
                Assert.AreEqual("Congrats! You saw a satellite", card.Title);
                Assert.AreEqual("A machine circling Earth.", card.Line);
                Assert.AreEqual("satellite", card.ArticleId);
                Assert.AreEqual(money + 60, _root.Progress.Money);
                Assert.IsTrue(_root.Progress.KnownWords.Contains("Satellite"));
                CollectionAssert.DoesNotContain(UiText.Words(_root.Progress), "Satellite", "never a report answer");
                var ev = _root.Progress.Logbook.Events.Single();
                Assert.AreEqual(p0.LogId, ev.Id);
                StringAssert.StartsWith(p0.Name + "  ", UiText.EventLine(ev, _root.Content, Loc));
                var saved = SaveGame.FromJson(File.ReadAllText(_save));
                Assert.AreEqual(1, saved.Logbook.Events.Count, "saved");
                Assert.IsTrue(saved.KnownWords.Contains("Satellite"));
                card.Close();

                Assert.IsNull(r.ClickDirection(aim), "the same satellite again");
                At(t1);
                var again = r.ClickDirection(Drawn(p1));
                Assert.IsNotNull(again);
                Assert.IsFalse(again.NewWord);
                Assert.IsFalse(card.IsOpen, "one card only");
                Assert.AreEqual(money + 60, _root.Progress.Money);
                Assert.AreEqual(2, _root.Progress.Logbook.Events.Count);
                Assert.AreEqual(0, _root.Progress.Logbook.Entries.Count, "never a logbook object");
                CollectionAssert.AreEqual(new[] { SatelliteSighting.AgainText(p0.Name), SatelliteSighting.LoggedText(p1.Name) }, notices);
            }
            finally { UiScreens.Notice -= grab; }
        }

        /// <summary>
        /// The look: a satellite is a small round point (no streak, no blink: the same light frame to frame); at the
        /// shadow's edge it is dimmer and warmer; a brighter one is bigger and brighter.
        /// </summary>
        [Test]
        public void SatelliteLook_SteadyPointThatFades()
        {
            var r = MakeRenderer();
            const int size = 256;
            const float fov = 20f;
            var aim = new Horizontal(50, 180);
            SatellitePoint P(double mag, double lit) => new SatellitePoint { LogId = "x", Name = "X", Pos = new Horizontal(aim.AltDeg - Coords.RefractionDeg(aim.AltDeg), aim.AzDeg), Mag = mag, Lit = lit };
            Color[] Shot(SatellitePoint p) { r.ApplyPoints(new[] { p }, 6.0); return Draw(aim, fov, size, r.GetComponent<MeshRenderer>()); }

            var bright = Shot(P(-3.0, 1.0));
            var again = Shot(P(-3.0, 1.0));
            var faint = Shot(P(4.0, 1.0));
            var edge = Shot(P(-1.0, 0.3));
            float Peak(Color[] px) => px.Max(Lum);
            int LitCount(Color[] px, float f) { float m = Peak(px); return px.Count(c => Lum(c) > f * m); }
            var centre = bright[(size / 2) * size + size / 2];
            TestContext.Out.WriteLine($"bright peak {Peak(bright):0.00} ({LitCount(bright, 0.1f)} px over 10 %), faint {Peak(faint):0.00} " +
                $"({LitCount(faint, 0.1f)} px), edge {Peak(edge):0.00} rgb {Max(edge)}");
            Assert.Greater(Lum(centre), 0.5f * Peak(bright), "drawn at its place");
            Assert.AreEqual(Peak(bright), Peak(again), 1e-4f, "steady: no blink");
            Assert.Less(LitCount(bright, 0.1f), 80, "a point, not a streak");
            Assert.Greater(Peak(bright), 2f * Peak(faint), "brighter by magnitude");
            Assert.GreaterOrEqual(LitCount(bright, 0.1f), LitCount(faint, 0.1f));
            Assert.Greater(Peak(faint), 0.05f, "a faint one still shows");
            var e = Max(edge);
            Assert.Greater(e.r, 1.3f * e.b, "warmer at the shadow's edge");
            var b = Max(bright);
            Assert.Less(b.r, 1.2f * b.b, "near-white in full sun");
            Assert.Less(Peak(edge), Peak(bright));

            Assert.Greater(SatelliteRenderer.PointLight(-3, 6), SatelliteRenderer.PointLight(4, 6));
            r.ApplyPoints(null, 6.0);
            Assert.AreEqual(0, r.Mesh.vertexCount);
        }

        private static Color Max(Color[] px) => px.OrderByDescending(Lum).First();

        // ---- GPU helper (as MeteorTests.Draw) ----

        private Color[] Draw(Horizontal aim, float fovDeg, int size, params Renderer[] rs)
        {
            var rt = RenderTexture.GetTemporary(size, size, 24, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
            var read = new Texture2D(size, size, TextureFormat.RGBAHalf, false, true); _objs.Add(read);
            var prev = RenderTexture.active;
            var cmd = new CommandBuffer { name = "SatelliteTests" };
            bool asyncWas = ShaderUtil.allowAsyncCompilation;
            ShaderUtil.allowAsyncCompilation = false;
            try
            {
                var view = Matrix4x4.TRS(Vector3.zero, Quaternion.Euler(-(float)aim.AltDeg, (float)aim.AzDeg, 0f), new Vector3(1f, 1f, -1f)).inverse;
                cmd.SetRenderTarget(rt);
                cmd.ClearRenderTarget(true, true, Color.black);
                cmd.SetViewProjectionMatrices(view, Matrix4x4.Perspective(fovDeg, 1f, 10f, 2000f));
                cmd.SetGlobalVector("_WorldSpaceCameraPos", Vector4.zero);
                cmd.SetGlobalVector("_ScreenParams", new Vector4(size, size, 1f + 1f / size, 1f + 1f / size));
                foreach (var r in rs)
                {
                    var t = r.transform;
                    cmd.DrawMesh(r.GetComponent<MeshFilter>().sharedMesh, Matrix4x4.TRS(t.position, t.rotation, t.lossyScale), r.sharedMaterial, 0, 0);
                }
                Graphics.ExecuteCommandBuffer(cmd);
                RenderTexture.active = rt;
                read.ReadPixels(new Rect(0, 0, size, size), 0, 0, false);
                read.Apply(false);
            }
            finally
            {
                ShaderUtil.allowAsyncCompilation = asyncWas;
                cmd.Release();
                RenderTexture.active = prev;
                RenderTexture.ReleaseTemporary(rt);
            }
            return read.GetPixels();
        }

        private static float Lum(Color c) => 0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b;

        private sealed class OnePointSource : ISatelliteSource
        {
            public SatellitePoint Point;
            public void Fill(double jdUt, Location loc, double nelm, List<SatellitePoint> into) { into.Clear(); into.Add(Point); }
        }

        private MeteorRenderer MakeMeteors()
        {
            var go = Make("Meteors");
            go.AddComponent<MeshFilter>();
            go.AddComponent<MeshRenderer>().sharedMaterial = AssetDatabase.LoadAssetAtPath<Material>("Assets/Art/Materials/Mat_Meteor.mat");
            return go.AddComponent<MeteorRenderer>();
        }

        private Horizontal ToHor(Vec3d j2000, double jd) => MeteorShowers.ToHorizontal(MeteorShowers.Eq(j2000), jd, Loc);

        /// <summary>
        /// One click, one object: with a meteor and a satellite both within reach of the same click, SkyRig gives it
        /// only to the nearer one. On the Geminids' peak night (02:00) with a satellite placed beside a meteor's path.
        /// </summary>
        [Test]
        public void OneClickLogsOnlyTheNearest()
        {
            var card = Make("Card").AddComponent<CongratsCard>();
            UiScreens.Register(CongratsCard.Id, card);
            var mr = MakeMeteors();
            var sr = MakeRenderer();
            var src = new OnePointSource();
            sr.Source = src;
            var rig = Make("Sky").AddComponent<SkyRig>();
            rig.SetMeteors(mr);
            rig.SetSatellites(sr);

            var gem = MeteorShowers.Find("geminids");
            double peak = MeteorShowers.PeakNear(gem, AstroTime.JulianDay(2026, 12, 14));
            double t0 = MeteorShowers.NightStartJdUt(MeteorShowers.NightKey(peak, Loc), Loc) + 14.0 / 24.0;
            At(t0);
            var seen = MeteorShowers.SeenBetween(t0, t0 + 0.1, Loc).Where(m => m.PeakMag < 3 && m.LengthDeg > 6).Take(2).ToList();
            Assert.AreEqual(2, seen.Count);
            var p = _root.Progress;

            SatellitePoint Sat(Horizontal drawnAt) => new SatellitePoint
            {
                LogId = "satellite:test", Name = "Test-1", Kind = SatelliteKind.Medium, Lit = 1, Mag = 2,
                Pos = new Horizontal(drawnAt.AltDeg - Coords.RefractionDeg(drawnAt.AltDeg), drawnAt.AzDeg),
            };
            void Show(double jd)
            {
                At(jd);
                mr.Apply(_root.Snapshot, jd, SkyMath.HorizonRotation(jd, Loc), null, true);
                sr.Apply(_root.Snapshot, jd, null, true);
            }

            // 1. Click on a meteor's path, a satellite 1.5 deg away (within its reach): the meteor only.
            var m0 = seen[0];
            double j0 = m0.JdUt + 0.5 * m0.DurationSec / 86400.0;
            Vec3d a0 = MeteorShowers.Vec(m0.Start), b0 = MeteorShowers.Vec(m0.End);
            var mid0 = (a0 + b0).Normalized();
            var aim = ToHor(mid0, j0);
            src.Point = Sat(new Horizontal(aim.AltDeg + 1.5, aim.AzDeg));
            Show(j0);
            Assert.AreEqual(1, sr.Drawn.Count);
            Assert.IsTrue(sr.Nearest(aim, out _, out double ds), "the satellite is within reach");
            Assert.AreEqual(1.5, ds, 0.05);
            var r = rig.ClickDirection(aim);
            Assert.IsNotNull(r);
            Assert.AreEqual(1, p.MeteorNotes.Count, "the meteor");
            Assert.IsFalse(p.Logbook.Events.Any(e => e.Id == "satellite:test"), "not the satellite too");
            Assert.IsFalse(p.KnownWords.Contains("Satellite"));
            card.Close();

            // 2. Click on a satellite 2 deg to the side of another meteor's path (within the meteor's 4 deg): the satellite only.
            var m1 = seen[1];
            double j1 = m1.JdUt + 0.5 * m1.DurationSec / 86400.0;
            Vec3d a1 = MeteorShowers.Vec(m1.Start), b1 = MeteorShowers.Vec(m1.End);
            var n = new Vec3d(a1.Y * b1.Z - a1.Z * b1.Y, a1.Z * b1.X - a1.X * b1.Z, a1.X * b1.Y - a1.Y * b1.X).Normalized();
            var mid1 = (a1 + b1).Normalized();
            double side = 2.0 * Math.PI / 180;
            var off = mid1 * Math.Cos(side) + n * Math.Sin(side);
            var geo = ToHor(off, j1);
            var aim2 = new Horizontal(geo.AltDeg + Coords.RefractionDeg(geo.AltDeg), geo.AzDeg);
            src.Point = Sat(aim2);
            Show(j1);
            Assert.IsNotNull(mr.Nearest(aim2, out double dm), "the meteor is within reach");
            Assert.AreEqual(2.0, dm, 0.1);
            var r2 = rig.ClickDirection(aim2);
            Assert.IsNotNull(r2);
            Assert.AreEqual("satellite:test", r2.Entry.Id, "the satellite");
            Assert.IsTrue(p.KnownWords.Contains("Satellite"));
            Assert.AreEqual(1, p.MeteorNotes.Count, "not the meteor too");

            // 3. Hidden renderers take no clicks.
            card.Close();
            mr.Apply(_root.Snapshot, j1, SkyMath.HorizonRotation(j1, Loc), null, false);
            sr.Apply(_root.Snapshot, j1, null, false);
            Assert.IsNull(rig.ClickDirection(ToHor(mid1, j1)));
            Assert.AreEqual(1, p.MeteorNotes.Count);
        }

        [Test]
        public void LocationScenes_HaveSatellites()
        {
            var mat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Art/Materials/Mat_Satellite.mat");
            Assert.IsNotNull(mat);
            Assert.AreEqual("StarDiscovery/Meteor", mat.shader.name);
            foreach (var path in new[] { "Assets/Scenes/Loc_istanbul_street.unity", "Assets/Scenes/Loc_alqueva.unity" })
            {
                var scene = UnityEditor.SceneManagement.EditorSceneManager.OpenScene(path, UnityEditor.SceneManagement.OpenSceneMode.Additive);
                try
                {
                    var rig = scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<SkyRig>(true)).Single();
                    Assert.IsNotNull(rig.Satellites, path);
                    Assert.AreEqual(mat, rig.Satellites.GetComponent<MeshRenderer>().sharedMaterial, path);
                }
                finally { UnityEditor.SceneManagement.EditorSceneManager.CloseScene(scene, true); }
            }
        }
    }
}
