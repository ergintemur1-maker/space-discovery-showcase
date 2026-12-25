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
    /// Plan 3 Task 4: meteor showers in the game. The Geminids' peak night of 2026 (14 Dec, peak 13:45 UT) from the
    /// Alqueva office: the renderer draws the night's seen meteors after a time skip, a click near a meteor notes it
    /// and the first teaches "Meteor", and tracing three on the chart identifies the shower. GPU readback for the look.
    /// </summary>
    public class MeteorTests
    {
        private readonly List<GameObject> _gos = new List<GameObject>();
        private readonly List<UnityEngine.Object> _objs = new List<UnityEngine.Object>();
        private string _save;
        private GameRoot _root;

        [SetUp]
        public void SetUp()
        {
            UiScreens.Reset();
            _save = Path.Combine(Path.GetTempPath(), "sd_meteor_" + Guid.NewGuid().ToString("N") + ".json");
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

        private static double GeminidsPeak() =>
            MeteorShowers.PeakNear(MeteorShowers.Find("geminids"), AstroTime.JulianDay(2026, 12, 14));

        /// <summary>02:00 local on the Geminids' peak night (the radiant near the meridian, the Moon down).</summary>
        private double PeakNight0200() =>
            MeteorShowers.NightStartJdUt(MeteorShowers.NightKey(GeminidsPeak(), Loc), Loc) + 14.0 / 24.0;

        private void At(double jdUt)
        {
            _root.Progress.JdUt = jdUt;
            _root.RebuildSnapshot();
        }

        private MeteorRenderer MakeRenderer()
        {
            var go = Make("Meteors");
            go.AddComponent<MeshFilter>();
            go.AddComponent<MeshRenderer>().sharedMaterial = AssetDatabase.LoadAssetAtPath<Material>("Assets/Art/Materials/Mat_Meteor.mat");
            return go.AddComponent<MeteorRenderer>();
        }

        private void Apply(MeteorRenderer r, double jdUt, bool show = true) =>
            r.Apply(_root.Snapshot, jdUt, SkyMath.HorizonRotation(jdUt, Loc), null, show);

        /// <summary>Distinct meteors the renderer draws while the clock runs from jd0 for seconds (0.1 s frames).</summary>
        private HashSet<Meteor> Watch(MeteorRenderer r, double jd0, double seconds)
        {
            var seen = new HashSet<Meteor>();
            for (double t = 0; t < seconds; t += 0.1)
            {
                Apply(r, jd0 + t / 86400.0);
                foreach (var m in r.Drawn) seen.Add(m);
            }
            return seen;
        }

        [Test]
        public void MeteorRateCorrectAfterSkip()
        {
            var r = MakeRenderer();
            // 1 Dec 2026, 22:00 local: sporadic meteors only (and a few early Geminids).
            double quiet = Loc.LocalToJdUt(new DateTime(2026, 12, 1, 22, 0, 0));
            At(quiet);
            int before = Watch(r, quiet, 300).Count;

            // Jump to the Geminids' peak night: the very next frame draws that night's meteors.
            double peak = PeakNight0200();
            Assert.IsTrue(_root.Clock.JumpTo(peak));
            var drawn = Watch(r, peak, 300);
            var expected = MeteorShowers.SeenBetween(peak, peak + 300.0 / 86400.0, Loc);
            // Meteors lit before the window but still glowing are drawn too; those that start in it are all drawn.
            int inWindow = drawn.Count(m => m.JdUt >= peak);
            Assert.That(Math.Abs(inWindow - expected.Count), Is.LessThanOrEqualTo(1), "the renderer shows the core's seen meteors");
            Assert.IsTrue(drawn.All(m => MeteorShowers.NightKey(m.JdUt, Loc) == MeteorShowers.NightKey(peak, Loc)), "the new night's list");
            Assert.Greater(drawn.Count(m => m.ShowerId == "geminids"), drawn.Count / 2, "mostly Geminids");
            // The hour from the jump, against the HR formula at its middle: two-sided, Poisson 3 sigma on ~100+ meteors.
            // Seen falls a little short of the formula (extinction near the horizon; 0.7-0.9 in the core tests).
            int hour = MeteorShowers.SeenBetween(peak, peak + 1.0 / 24.0, Loc).Count;
            double want = MeteorShowers.TotalSeenRate(peak + 0.5 / 24.0, Loc, MeteorShowers.NelmAt(peak + 0.5 / 24.0, Loc));
            int quietHour = MeteorShowers.SeenBetween(quiet, quiet + 1.0 / 24.0, Loc).Count;
            TestContext.Out.WriteLine($"quiet: {before} drawn in 5 min, {quietHour} seen in the hour; peak: {drawn.Count} drawn in 5 min " +
                $"({expected.Count} seen by core), {hour} seen in the hour, HR formula {want:0}");
            Assert.Greater(want, 50, "a big expected count");
            Assert.That(hour, Is.InRange(0.6 * want - 3 * Math.Sqrt(want), want + 3 * Math.Sqrt(want)));
            Assert.Greater(0.6 * want - 3 * Math.Sqrt(want), 0, "the lower bound means something");
            Assert.Less(quietHour * 4, hour, "far more on the peak night");

            // +1 h: still the same night's list, at the new moment's rate.
            _root.Clock.AdvanceHours(1);
            double later = _root.Progress.JdUt;
            var drawnLater = Watch(r, later, 120);
            var expLater = MeteorShowers.SeenBetween(later, later + 120.0 / 86400.0, Loc);
            Assert.That(Math.Abs(drawnLater.Count(m => m.JdUt >= later) - expLater.Count), Is.LessThanOrEqualTo(1));

            // Not drawn when hidden (telescope, fast clock).
            Apply(r, expected[0].JdUt + 0.1 / 86400.0, false);
            Assert.AreEqual(0, r.Drawn.Count);
            Assert.AreEqual(0, r.Mesh.vertexCount);
        }

        /// <summary>
        /// Drawing meteors allocates nothing per frame once the night is built (GC Allocated In Frame, with a control),
        /// through 16 s of a busy Geminids minute with meteors coming and going. Also logs how long a night takes to build.
        /// </summary>
        [Test]
        public void MeteorRenderer_NoPerFrameAllocation()
        {
            var r = MakeRenderer();
            double t0 = PeakNight0200();
            At(t0);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            int n = MeteorShowers.Generate(MeteorShowers.NightKey(t0, Loc), Loc).Count;
            sw.Stop();
            TestContext.Out.WriteLine($"Generate (Geminids peak night, {n} meteors): {sw.Elapsed.TotalMilliseconds:0} ms");
            var first = MeteorShowers.SeenBetween(t0, t0 + 0.05, Loc)[0];
            double start = first.JdUt - 2.0 / 86400.0;
            var rot = SkyMath.HorizonRotation(start, Loc);
            var s = _root.Snapshot;
            int frame = 0, drawnFrames = 0;
            void Frame()
            {
                r.Apply(s, start + (frame % 1000) * 0.016 / 86400.0, rot, null, true);
                if (r.Drawn.Count > 0) drawnFrames++;
                frame++;
            }
            object sink = null;
            long Measure(Action a)
            {
                for (int i = 0; i < 1000; i++) a(); // warm: lists grow to size, the night is built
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
            long bytes = Measure(Frame);
            TestContext.Out.WriteLine($"meteor frames: {bytes} bytes / 1000 frames (control {control}), meteors drawn in {drawnFrames / 2} of 1000");
            Assert.Greater(drawnFrames, 0, "meteors were drawn");
            Assert.Less(bytes, 2000, "no per-frame allocation (0 expected)");
            _ = sink;
        }

        [Test]
        public void MeteorWordTaughtOnce()
        {
            var r = MakeRenderer();
            var card = Make("Card").AddComponent<CongratsCard>();
            UiScreens.Register(CongratsCard.Id, card);
            var notices = new List<string>();
            Action<string> grab = notices.Add;
            UiScreens.Notice += grab;
            try
            {
                double t0 = PeakNight0200();
                At(t0);
                var seen = MeteorShowers.SeenBetween(t0, t0 + 0.1, Loc).Where(m => m.PeakMag < 3).Take(4).ToList();
                Assert.AreEqual(4, seen.Count);
                int money = _root.Progress.Money;

                // Missed: 6 s after the meteor, or far from it.
                var m0 = seen[0];
                At(m0.EndJdUt + 6.0 / 86400.0);
                Assert.IsNull(r.ClickDirection(Mid(m0, _root.Progress.JdUt)), "too late");
                At(m0.EndJdUt + 2.0 / 86400.0);
                var away = Mid(m0, _root.Progress.JdUt);
                Assert.IsNull(r.ClickDirection(new Horizontal(away.AltDeg, away.AzDeg + 40)), "nowhere near it");

                // 2 s after it ended, on its path: noted, the word and its card.
                var res = r.ClickDirection(Mid(m0, _root.Progress.JdUt));
                Assert.IsNotNull(res);
                Assert.IsTrue(res.NewWord);
                Assert.IsTrue(card.IsOpen);
                Assert.AreEqual("Congrats! You saw a meteor", card.Title);
                Assert.AreEqual("A grain of dust burning up.", card.Line);
                Assert.AreEqual("meteor", card.ArticleId);
                Assert.IsTrue(_root.Progress.KnownWords.Contains("Meteor"));
                Assert.AreEqual(money + 80 + Tonight.ShowerBonus, _root.Progress.Money, "the word, and the Geminids' Tonight bonus once (Plan 6)");
                CollectionAssert.DoesNotContain(UiText.Words(_root.Progress), "Meteor", "never a report answer");
                var saved = SaveGame.FromJson(File.ReadAllText(_save));
                Assert.AreEqual(1, saved.MeteorNotes.Count, "saved");
                Assert.IsTrue(saved.KnownWords.Contains("Meteor"));
                card.Close();

                Assert.IsNull(r.ClickDirection(Mid(m0, _root.Progress.JdUt)), "the same meteor again");
                for (int i = 1; i < 3; i++)
                {
                    At(seen[i].JdUt + 0.5 * seen[i].DurationSec / 86400.0); // while it flies
                    var again = r.ClickDirection(Mid(seen[i], _root.Progress.JdUt));
                    Assert.IsNotNull(again);
                    Assert.IsFalse(again.NewWord);
                    Assert.IsFalse(card.IsOpen, "one card only");
                }
                Assert.AreEqual(money + 80 + Tonight.ShowerBonus, _root.Progress.Money, "the word, and the Geminids' Tonight bonus once (Plan 6)");
                CollectionAssert.AreEqual(new[] { EventLines.BonusNotice(Tonight.ShowerBonus), MeteorSighting.NotedText, MeteorSighting.TraceTipText }, notices);
                Assert.AreEqual(3, _root.Progress.MeteorNotes.Count);
            }
            finally { UiScreens.Notice -= grab; }
        }

        private Horizontal Mid(Meteor m, double jdUt)
        {
            var mid = MeteorShowers.Eq((MeteorShowers.Vec(m.Start) + MeteorShowers.Vec(m.End)).Normalized());
            return MeteorShowers.ToHorizontal(mid, jdUt, Loc);
        }

        [Test]
        public void ThreeMeteorsTraceTheRadiant()
        {
            var chart = Make("Chart").AddComponent<StarChartScreen>();
            UiScreens.Register(StarChartScreen.Id, chart);
            var card = Make("Card").AddComponent<CongratsCard>();
            UiScreens.Register(CongratsCard.Id, card);
            double t0 = PeakNight0200();
            At(t0);
            var p = _root.Progress;
            int night = MeteorShowers.NightKey(t0, Loc);
            var gem = MeteorShowers.SeenBetween(t0 - 0.05, t0, Loc).Where(m => m.ShowerId == "geminids").Take(3).ToList();
            Assert.AreEqual(3, gem.Count);

            // No meteor noted: the picker has no Meteors button; meteor mode asks for 3.
            UiScreens.Open(StarChartScreen.Id);
            CollectionAssert.DoesNotContain(chart.PickerTitles, StarChartScreen.MeteorsButton);
            chart.Close();
            MeteorSighting.Record(p, _root.Content, gem[0], night, Loc.Id, false);
            UiScreens.Open(StarChartScreen.Id);
            CollectionAssert.Contains(chart.PickerTitles, StarChartScreen.MeteorsButton);
            chart.SelectMeteors();
            Assert.IsTrue(chart.MeteorMode);
            Assert.AreEqual(MeteorSighting.NeedMoreText, chart.Message);
            chart.Close();

            MeteorSighting.Record(p, _root.Content, gem[1], night, Loc.Id, false);
            MeteorSighting.Record(p, _root.Content, gem[2], night, Loc.Id, false);
            card.Close();
            int money = p.Money;
            UiScreens.Open(StarChartScreen.Id + ":" + StarChartScreen.MeteorsArg);
            Assert.IsTrue(chart.IsOpen);
            Assert.IsTrue(chart.MeteorMode);
            Assert.AreEqual(MeteorSighting.ClickTipText, chart.Message);
            Assert.AreEqual(0, chart.Selected);
            Assert.IsEmpty(chart.PickerTitles);

            var radiant = MeteorShowers.Find("geminids").Radiant;
            chart.ClickEquatorial(new Equatorial(radiant.RaDeg + 30, radiant.DecDeg - 20));
            Assert.AreEqual(MeteorSighting.MissText, chart.Message);
            Assert.AreEqual(money, p.Money);

            chart.ClickEquatorial(new Equatorial(radiant.RaDeg + 3, radiant.DecDeg + 2));
            Assert.AreEqual("The Geminids.", chart.Message);
            Assert.AreEqual("geminids", chart.LastTrace.Shower.Id);
            Assert.AreEqual(money + 120, p.Money);
            Assert.IsTrue(card.IsOpen);
            Assert.AreEqual("Congrats! You found the Geminids", card.Title);
            var ev = p.Logbook.Events.Single();
            StringAssert.StartsWith("Geminids  15 Dec 2026  02:", UiText.EventLine(ev, _root.Content, Loc));
            Assert.AreEqual(1, SaveGame.FromJson(File.ReadAllText(_save)).Logbook.Events.Count, "saved");

            card.Close();
            chart.ClickEquatorial(radiant);
            Assert.AreEqual("The Geminids again.", chart.Message);
            Assert.AreEqual(money + 120, p.Money);
            Assert.IsFalse(card.IsOpen);

            // A logbook entry still opens the ordinary chart.
            chart.Close();
            p.Logbook.Log("moon", new Observation { JdUt = t0 });
            UiScreens.Open(StarChartScreen.Id + ":1");
            Assert.IsFalse(chart.MeteorMode);
            Assert.AreEqual(1, chart.Selected);
        }

        [Test]
        public void MeteorLook_HeadTailAndTrain()
        {
            var r = MakeRenderer();
            double t0 = PeakNight0200();
            At(t0);
            var m = MeteorShowers.SeenBetween(t0, t0 + 0.05, Loc).First(x => x.PeakMag < 1.0 && x.LengthDeg > 10 && Mid(x, x.JdUt).AltDeg > 30);
            double during = m.JdUt + 0.6 * m.DurationSec / 86400.0;
            Apply(r, during);
            Assert.IsTrue(r.Drawn.Contains(m));
            const int size = 256;
            const float fov = 40f; // 6.4 px per degree
            var px = Draw(Mid(m, during), fov, size, r.GetComponent<MeshRenderer>());
            var lit = Lit(px, size, 0.01f);
            var head = Brightest(px, size);
            float headLum = Lum(px[head.y * size + head.x]);
            // The tail end: the lit pixel farthest from the head.
            var tailEnd = lit.OrderByDescending(p => (p - head).sqrMagnitude).First();
            float extent = (tailEnd - head).magnitude;
            var tailMid = Vector2.Lerp(head, tailEnd, 0.7f);
            float tailLum = MaxNear(px, size, tailMid, 2);
            TestContext.Out.WriteLine($"mag {m.PeakMag:0.0}, {m.SpeedKms} km/s, {m.LengthDeg:0.0} deg: head {headLum:0.00} at {head}, " +
                $"streak {extent:0} px, {lit.Count} lit px, tail {tailLum:0.000}");
            Assert.Greater(headLum, 0.5f, "a bright head");
            Assert.Greater(extent, 0.2f * m.LengthDeg * 6.4f, "a streak, not a dot");
            Assert.Less(extent, 0.7f * m.LengthDeg * 6.4f, "the tail is the last part of the path only");
            Assert.Greater(tailLum, 0.002f, "a tail");
            Assert.Greater(headLum, 4f * tailLum, "fading toward the tail");
            Assert.Less(lit.Count, extent * 9f + 120f, "thin");

            // Ended half a second ago: gone (no train for an ordinary one).
            Apply(r, m.EndJdUt + 0.5 / 86400.0);
            Assert.IsFalse(r.Drawn.Contains(m));
            Apply(r, during, false);
            Assert.AreEqual(0, r.Mesh.vertexCount, "hidden: nothing");

            // A fireball (mag -4.5) leaves a faint, wider train for its TrainSec.
            var fire = new Meteor
            {
                JdUt = m.JdUt, Start = m.Start, End = m.End, LengthDeg = m.LengthDeg, DurationSec = m.DurationSec,
                PeakMag = -4.5, SpeedKms = m.SpeedKms, ColorT = m.ColorT, TrainSec = 1.5,
            };
            var rot = SkyMath.HorizonRotation(during, Loc);
            r.ApplyMeteors(new[] { fire }, fire.EndJdUt + 0.3 / 86400.0, Loc, 6.4, rot);
            var train = Draw(Mid(m, during), fov, size, r.GetComponent<MeshRenderer>());
            var trainLit = Lit(train, size, 0.005f);
            float trainPeak = train.Max(c => Lum(c));
            TestContext.Out.WriteLine($"train: {trainLit.Count} lit px, peak {trainPeak:0.000}");
            Assert.Greater(trainLit.Count, 60, "a train along the path");
            Assert.Less(trainPeak, headLum, "fainter than a head");
            r.ApplyMeteors(new[] { fire }, fire.EndJdUt + 1.6 / 86400.0, Loc, 6.4, rot);
            Assert.AreEqual(0, r.Mesh.vertexCount, "the train has faded");

            Assert.Greater(MeteorRenderer.HeadLight(-4.5, 6.4), MeteorRenderer.HeadLight(m.PeakMag, 6.4));
            Assert.Less(MeteorRenderer.HeadLight(6.4, 6.4), 1f);
            Assert.AreEqual(0f, MeteorRenderer.LightCurve(0f));
            Assert.AreEqual(0f, MeteorRenderer.LightCurve(1f));
            Assert.Greater(MeteorRenderer.LightCurve(0.6f), 0.85f);
            var slow = MeteorRenderer.SpeedColor(0);
            var fast = MeteorRenderer.SpeedColor(1);
            Assert.Greater(slow.r, slow.b, "slow: warm");
            Assert.Greater(fast.g, fast.r, "fast: green-blue");
        }

        // ---- GPU helpers (as EclipseLookTests.Draw, with _ScreenParams set for pixel widths) ----

        private Color[] Draw(Horizontal aim, float fovDeg, int size, params Renderer[] rs)
        {
            var rt = RenderTexture.GetTemporary(size, size, 24, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
            var read = new Texture2D(size, size, TextureFormat.RGBAHalf, false, true); _objs.Add(read);
            var prev = RenderTexture.active;
            var cmd = new CommandBuffer { name = "MeteorTests" };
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

        private static List<Vector2> Lit(Color[] px, int size, float min)
        {
            var list = new List<Vector2>();
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                    if (Lum(px[y * size + x]) > min) list.Add(new Vector2(x, y));
            return list;
        }

        private static Vector2Int Brightest(Color[] px, int size)
        {
            int best = 0;
            for (int i = 1; i < px.Length; i++) if (Lum(px[i]) > Lum(px[best])) best = i;
            return new Vector2Int(best % size, best / size);
        }

        private static float MaxNear(Color[] px, int size, Vector2 p, int half)
        {
            float best = 0f;
            int cx = Mathf.RoundToInt(p.x), cy = Mathf.RoundToInt(p.y);
            for (int y = cy - half; y <= cy + half; y++)
                for (int x = cx - half; x <= cx + half; x++)
                    if (x >= 0 && y >= 0 && x < size && y < size) best = Mathf.Max(best, Lum(px[y * size + x]));
            return best;
        }

        private static float Lum(Color c) => 0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b;

        [Test]
        public void LocationScenes_HaveMeteors()
        {
            var mat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Art/Materials/Mat_Meteor.mat");
            Assert.IsNotNull(mat);
            Assert.AreEqual("StarDiscovery/Meteor", mat.shader.name);
            foreach (var path in new[] { "Assets/Scenes/Loc_istanbul_street.unity", "Assets/Scenes/Loc_alqueva.unity" })
            {
                var scene = UnityEditor.SceneManagement.EditorSceneManager.OpenScene(path, UnityEditor.SceneManagement.OpenSceneMode.Additive);
                try
                {
                    var rig = scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<SkyRig>(true)).Single();
                    Assert.IsNotNull(rig.Meteors, path);
                    Assert.AreEqual(mat, rig.Meteors.GetComponent<MeshRenderer>().sharedMaterial, path);
                }
                finally { UnityEditor.SceneManagement.EditorSceneManager.CloseScene(scene, true); }
            }
        }

        [Test]
        public void AlmanacListsShowerPeaks()
        {
            // GameRoot.Boot registered the shower source (once, however many boots).
            Assert.AreEqual(1, Almanac.ExtraSources.Count(s => s == MeteorShowers.AlmanacSource));
            _root.Boot();
            var other = Make("Root2").AddComponent<GameRoot>();
            Assert.AreEqual(1, Almanac.ExtraSources.Count(s => s == MeteorShowers.AlmanacSource));
            _ = other;
            _root.Progress.LocationId = "istanbul_street";
            var list = Almanac.Upcoming(_root.CurrentLocation.LocalToJdUt(new DateTime(2026, 12, 1, 20, 0, 0)), _root.CurrentLocation, 30);
            var gem = list.Single(e => e.Title == "Geminids meteors");
            StringAssert.StartsWith("14 Dec 2026  ", gem.Line);
        }
    }
}
