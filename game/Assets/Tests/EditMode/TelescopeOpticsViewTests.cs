using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using StarDiscovery.Core;
using StarDiscovery.Game;
using StarDiscovery.Game.Sky;
using StarDiscovery.Game.Telescope;
using StarDiscovery.Game.UI;
using UnityEditor;
using UnityEngine;

namespace StarDiscovery.Tests
{
    /// <summary>
    /// Plan 2b Task 2: the telescope view behaves like a real one (flipped image, focus, colour fringe, Airy disc).
    /// GPU tests render a real TelescopeView (its own camera into an ARGBHalf target, the game's materials) on a private
    /// layer, so nothing in the open scene leaks into the readback.
    /// </summary>
    public class TelescopeOpticsViewTests
    {
        private const string MatDir = "Assets/Art/Materials/";
        private const string PlanetDir = "Assets/Art/Planets/";
        private const int TestLayer = 30;   // unnamed in TagManager: only this test's objects
        private const int W = 1600, H = 1000;

        private static readonly DateTime Night = new DateTime(2026, 12, 16, 2, 30, 0);
        private static readonly DateTime Evening = new DateTime(2026, 12, 15, 21, 0, 0);
        private static readonly DateTime Noon = new DateTime(2026, 12, 16, 12, 30, 0);

        private readonly List<UnityEngine.Object> _objs = new List<UnityEngine.Object>();
        private string _save;
        private GameRoot _root;
        private LookController _look;
        private JudgePanel _judge;
        private TelescopeController _tc;
        private TelescopeView _view;
        private RenderTexture _rt;
        private bool _asyncWas;

        [SetUp]
        public void SetUp()
        {
            _save = Path.Combine(Path.GetTempPath(), "sd_optics_" + Guid.NewGuid().ToString("N") + ".json");
            var go = Make("GameRoot");
            go.AddComponent<GameClock>();
            _root = go.AddComponent<GameRoot>();
            _root.SavePath = _save;
            _root.Boot();
            _look = Make("Cam").AddComponent<LookController>();
            _judge = Make("Judge").AddComponent<JudgePanel>();
            _tc = Make("Telescope").AddComponent<TelescopeController>();
            _tc.Configure(_look, null, _judge, null);
            _tc.Root = _root;
            _asyncWas = ShaderUtil.allowAsyncCompilation;
            ShaderUtil.allowAsyncCompilation = false; // the real shaders on first use, not the placeholder
        }

        [TearDown]
        public void TearDown()
        {
            ShaderUtil.allowAsyncCompilation = _asyncWas;
            if (_view != null && _view.Camera != null) { _view.Camera.targetTexture = null; _view.Camera.ResetProjectionMatrix(); }
            if (_rt != null) { _rt.Release(); UnityEngine.Object.DestroyImmediate(_rt); _rt = null; }
            foreach (var o in _objs) if (o != null) UnityEngine.Object.DestroyImmediate(o);
            _objs.Clear();
            Shader.SetGlobalFloat(TelescopeView.ScopeFilterDimId, 1f);
            Shader.SetGlobalFloat(TelescopeView.ScopeDefocusId, 0f);
            if (_save != null)
                foreach (var f in Directory.GetFiles(Path.GetDirectoryName(_save), Path.GetFileName(_save) + "*")) File.Delete(f);
        }

        private GameObject Make(string name) { var g = new GameObject(name); _objs.Add(g); return g; }

        private static Material Mat(string name)
        {
            var m = AssetDatabase.LoadAssetAtPath<Material>(MatDir + name + ".mat");
            Assert.IsNotNull(m, name);
            return m;
        }

        private static Texture2D Tex(string file)
        {
            var t = AssetDatabase.LoadAssetAtPath<Texture2D>(PlanetDir + file);
            Assert.IsNotNull(t, file);
            return t;
        }

        private SkySnapshot At(DateTime local)
        {
            _root.Progress.LocationId = "istanbul_street";
            _root.Progress.JdUt = _root.CurrentLocation.LocalToJdUt(local);
            _root.RebuildSnapshot();
            return _root.Snapshot;
        }

        private void FocusAll() => TelescopeTests.FocusAll(_root.Progress);

        /// <summary>A real TelescopeView (camera into a W x H ARGBHalf target, field stop and dimmer) wired to the controller.</summary>
        private TelescopeView BuildView()
        {
            var camGo = Make("ScopeCam");
            camGo.layer = TestLayer;
            var cam = camGo.AddComponent<Camera>();
            cam.allowMSAA = false;
            cam.allowHDR = true;
            _rt = new RenderTexture(W, H, 24, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear) { antiAliasing = 1 };
            _rt.Create();
            cam.targetTexture = _rt;

            Renderer Overlay(string name, string mat)
            {
                var g = new GameObject(name) { layer = TestLayer };
                _objs.Add(g);
                g.transform.SetParent(camGo.transform, false);
                g.transform.localPosition = new Vector3(0f, 0f, 20f);
                g.AddComponent<MeshFilter>();
                var r = g.AddComponent<MeshRenderer>();
                r.sharedMaterial = Mat(mat);
                return r;
            }
            var dimmer = Overlay("FilterDimmer", "Mat_FilterDimmer");
            var stop = Overlay("FieldStop", "Mat_FieldStop");

            var starsGo = Make("ScopeStars");
            starsGo.layer = TestLayer;
            starsGo.AddComponent<MeshFilter>();
            starsGo.AddComponent<MeshRenderer>().sharedMaterial = Mat("Mat_TelescopeStars");
            var stars = starsGo.AddComponent<StarFieldRenderer>();
            var solarGo = Make("ScopeSolar");
            solarGo.layer = TestLayer;
            var solar = solarGo.AddComponent<SolarSystemRenderer>();
            solar.Configure(Mat("Mat_SolarBody"), Mat("Mat_TelescopePoints"), new[]
            {
                new SolarSystemRenderer.BodyMap { id = "sun", map = Tex("2k_sun.jpg") },
                new SolarSystemRenderer.BodyMap { id = "moon", map = Tex("moon_lroc_8k.jpg"), normal = Tex("moon_normal_4k.png") },
            });
            var view = Make("ScopeView").AddComponent<TelescopeView>();
            view.Configure(_look.Camera, cam, stars, solar, dimmer, stop, new GameObject[0]);
            view.WobbleEnabled = false;
            _tc.Configure(_look, view, _judge, null);
            _view = view;
            return view;
        }

        /// <summary>Refresh (the view's Apply), then render the scope camera on the test layer only; linear rgb pixels.</summary>
        private Color[] Render()
        {
            _tc.Refresh();
            return RenderNow();
        }

        private Color[] RenderNow()
        {
            var cam = _view.Camera;
            cam.cullingMask = 1 << TestLayer;
            foreach (var m in _view.Solar.GetComponentsInChildren<Transform>(true)) m.gameObject.layer = TestLayer;
            foreach (var m in _view.Stars.GetComponentsInChildren<Transform>(true)) m.gameObject.layer = TestLayer;
            cam.Render();
            var read = new Texture2D(W, H, TextureFormat.RGBAHalf, false, true);
            _objs.Add(read);
            var prev = RenderTexture.active;
            try
            {
                RenderTexture.active = _rt;
                read.ReadPixels(new Rect(0, 0, W, H), 0, 0, false);
                read.Apply(false);
            }
            finally { RenderTexture.active = prev; }
            return read.GetPixels();
        }

        private static float Lum(Color c) => 0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b;

        /// <summary>Pixels above threshold: count and centroid relative to the image centre (px; y up as read back).</summary>
        private static (int count, float cx, float cy) Blob(Color[] px, float threshold)
        {
            int n = 0; double sx = 0, sy = 0;
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                    if (Lum(px[y * W + x]) > threshold) { n++; sx += x + 0.5; sy += y + 0.5; }
            return n == 0 ? (0, 0f, 0f) : (n, (float)(sx / n - W * 0.5), (float)(sy / n - H * 0.5));
        }

        /// <summary>Screen position (px from the centre, x right, y up) where the camera draws world point p.</summary>
        private static Vector2 ScreenPx(Camera cam, Vector3 p)
        {
            Vector4 c = cam.projectionMatrix * (cam.worldToCameraMatrix * new Vector4(p.x, p.y, p.z, 1f));
            return new Vector2(c.x / c.w * 0.5f * cam.pixelWidth, c.y / c.w * 0.5f * cam.pixelHeight);
        }

        /// <summary>A first-quarter Moon (40-60 % lit, waxing) well up in a dark sky from the street, searched hourly.</summary>
        private DateTime FirstQuarterMoon()
        {
            _root.Progress.LocationId = "istanbul_street";
            var loc = _root.CurrentLocation;
            for (var t = new DateTime(2026, 12, 1, 17, 0, 0); t < new DateTime(2027, 3, 1); t = t.AddHours(1))
            {
                double jd = loc.LocalToJdUt(t);
                var b = SkyMath.SolarSystemAt(jd, loc);
                var later = SkyMath.SolarSystemAt(jd + 1.0 / 24.0, loc);
                var moon = b[1];
                if (moon.IlluminatedFraction < 0.4 || moon.IlluminatedFraction > 0.6) continue;
                if (later[1].IlluminatedFraction <= moon.IlluminatedFraction) continue; // waxing
                if (moon.Horizontal.AltDeg < 30 || b[0].Horizontal.AltDeg > -10) continue;
                if (moon.Horizontal.AltDeg < loc.MaskAltAt(moon.Horizontal.AzDeg) + 5) continue;
                return t;
            }
            Assert.Fail("no first-quarter Moon found");
            return default;
        }

        // ------------------------------------------------------------------ orientation

        [Test]
        public void OrientationFollowsScopeAndMode()
        {
            At(Evening);
            FocusAll();
            var view = BuildView();
            _root.Progress.EyepieceId = "ep_25";

            _tc.SetMode(TelescopeMode.Finder);
            Assert.AreEqual(ImageOrientation.Rotated180, _tc.Orientation);
            Assert.AreEqual(ImageOrientation.Rotated180, view.Orientation);
            Assert.Less(view.Camera.projectionMatrix[0, 0], 0f, "finder: x flipped");
            Assert.Less(view.Camera.projectionMatrix[1, 1], 0f, "finder: y flipped (turned 180)");

            _tc.SetMode(TelescopeMode.Eyepiece);
            Assert.AreEqual("scope_50", _tc.Scope.Id);
            Assert.AreEqual(ImageOrientation.Mirrored, _tc.Orientation, "25 mm on scope_50 (refractor + diagonal)");
            Assert.AreEqual(ImageOrientation.Mirrored, view.Orientation);
            Assert.Less(view.Camera.projectionMatrix[0, 0], 0f, "eyepiece: x flipped");
            Assert.Greater(view.Camera.projectionMatrix[1, 1], 0f, "eyepiece: y as is");

            _tc.ForceUpright = true;
            _tc.Refresh();
            Assert.AreEqual(ImageOrientation.Upright, view.Orientation, "the upright option");
            Assert.Greater(view.Camera.projectionMatrix[0, 0], 0f);
            _tc.ForceUpright = false;

            _tc.SetMode(TelescopeMode.NakedEye);
            Assert.AreEqual(ImageOrientation.Upright, _tc.Orientation, "the naked eye is unchanged");
            Assert.AreEqual(ImageOrientation.Upright, view.Orientation);
        }

        /// <summary>
        /// GPU: a first-quarter Moon at 24x, mirrored vs upright. The lit side lands on the other side of the screen, at
        /// the same height, with the same lit area (an inside-out sphere would shade and cover differently); the field
        /// stop stays a centred circle of FieldFrac.
        /// </summary>
        [Test]
        public void MirroredViewKeepsGeometryAndHud()
        {
            var when = FirstQuarterMoon();
            At(when);
            FocusAll();
            _root.Progress.SeenFlipTip = true;
            BuildView();
            var moon = SkyMath.SolarSystemAt(_root.Progress.JdUt, _root.Snapshot.Location)[1];
            _root.Progress.EyepieceId = "ep_25";
            _tc.SetMode(TelescopeMode.Eyepiece);
            _tc.SetAim(moon.Horizontal);
            Assert.AreEqual(ImageOrientation.Mirrored, _tc.Orientation);

            var mirrored = Blob(Render(), 0.05f);
            _tc.ForceUpright = true;
            var upright = Blob(Render(), 0.05f);
            _tc.ForceUpright = false;
            Debug.Log($"[T2] Moon {when:yyyy-MM-dd HH:mm} k {moon.IlluminatedFraction:F2} alt {moon.Horizontal.AltDeg:F1}: upright lit {upright.count} px at ({upright.cx:F1}, {upright.cy:F1}); mirrored {mirrored.count} px at ({mirrored.cx:F1}, {mirrored.cy:F1})");

            Assert.Greater(upright.count, 1000, "the lit Moon is drawn");
            Assert.AreEqual(upright.count, mirrored.count, 0.02 * upright.count, "same lit area: no inside-out sphere");
            Assert.Greater(Mathf.Abs(upright.cx), 3f, "the lit side is off-centre left-right");
            Assert.AreEqual(-Mathf.Sign(upright.cx), Mathf.Sign(mirrored.cx), "the bright limb is on the other side");
            Assert.AreEqual(-upright.cx, mirrored.cx, 1.5f, "mirror image");
            Assert.AreEqual(upright.cy, mirrored.cy, 1.5f, "same height");

            // The field stop: a grey screen behind it (an unlit quad filling the view, drawn before the stop) shows as a
            // centred circle FieldFrac of the shorter side across.
            var grey = GameObject.CreatePrimitive(PrimitiveType.Quad);
            _objs.Add(grey);
            UnityEngine.Object.DestroyImmediate(grey.GetComponent<Collider>());
            grey.layer = TestLayer;
            grey.transform.SetParent(_view.Camera.transform, false);
            grey.transform.localPosition = new Vector3(0f, 0f, 500f);
            grey.transform.localScale = Vector3.one * 200f;
            var greyMat = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
            _objs.Add(greyMat);
            greyMat.SetColor("_BaseColor", new Color(0.5f, 0.5f, 0.5f));
            greyMat.SetFloat("_Cull", 0f); // both windings (the view is mirrored)
            grey.GetComponent<MeshRenderer>().sharedMaterial = greyMat;
            _tc.SetAim(new Horizontal(moon.Horizontal.AltDeg + 5.0, moon.Horizontal.AzDeg)); // off the Moon (its dark side hides the sky)
            var stop = Blob(Render(), 0.107f); // half the grey (sRGB 0.5 = linear 0.214)
            // Half-way through the soft edge (smoothstep over the outer _Soft of the radius): 1 - _Soft / 2 of the radius.
            float radius = 0.5f * TelescopeView.FieldFrac * Mathf.Min(W, H) * (1f - 0.5f * Mat("Mat_FieldStop").GetFloat("_Soft"));
            Debug.Log($"[T2] field stop (mirrored): {stop.count} px at ({stop.cx:F2}, {stop.cy:F2}); circle {Mathf.PI * radius * radius:F0} px");
            Assert.AreEqual(Mathf.PI * radius * radius, stop.count, 0.02f * Mathf.PI * radius * radius, "field stop size");
            Assert.AreEqual(0f, stop.cx, 0.75f, "field stop centred (x)");
            Assert.AreEqual(0f, stop.cy, 0.75f, "field stop centred (y)");
        }

        /// <summary>"Right" moves the view right (a fixed point shifts left on screen) and "up" moves it up, in every orientation.</summary>
        [Test]
        public void ArrowsMoveImageAsPressed()
        {
            At(Evening);
            FocusAll();
            var view = BuildView();
            _root.Progress.EyepieceId = "ep_25";
            var cases = new[]
            {
                (TelescopeMode.Eyepiece, true, ImageOrientation.Upright),
                (TelescopeMode.Eyepiece, false, ImageOrientation.Mirrored),
                (TelescopeMode.Finder, false, ImageOrientation.Rotated180),
            };
            Vector3 eye = _look.Camera.transform.position;
            foreach (var (mode, upright, expect) in cases)
            {
                _tc.ForceUpright = upright;
                _tc.SetMode(mode);
                var aim = new Horizontal(40.0, 150.0);
                _tc.SetAim(aim);
                _tc.Refresh();
                Assert.AreEqual(expect, view.Orientation);
                Vector3 point = eye + SkyMath.ToUnity(aim) * 100f; // a fixed point on the sky, centred
                var p0 = ScreenPx(view.Camera, point);
                _tc.SlewScreen(0.1, 0.0);
                _tc.Refresh();
                var p1 = ScreenPx(view.Camera, point);
                _tc.SetAim(aim);
                _tc.SlewScreen(0.0, 0.1);
                _tc.Refresh();
                var p2 = ScreenPx(view.Camera, point);
                Debug.Log($"[T2] {expect}: centre ({p0.x:F1}, {p0.y:F1}); right -> ({p1.x:F1}, {p1.y:F1}); up -> ({p2.x:F1}, {p2.y:F1})");
                Assert.AreEqual(0f, p0.x, 0.5f);
                Assert.Less(p1.x, p0.x - 20f, expect + ": right shifts the image left");
                Assert.AreEqual(p0.y, p1.y, 3f, expect + ": no vertical jump");
                Assert.Less(p2.y, p0.y - 20f, expect + ": up shifts the image down");
            }
            _tc.ForceUpright = false;
        }

        // ------------------------------------------------------------------ focus

        [Test]
        public void FocusAdjustsAndPersists()
        {
            At(Evening);
            var view = BuildView();
            var p = _root.Progress;
            p.EyepieceId = "ep_25";
            _tc.SetMode(TelescopeMode.Eyepiece);
            string k25 = TelescopeOptics.FocusKey("scope_50", "ep_25");
            Assert.AreEqual(k25, _tc.FocusKey);
            Assert.AreEqual(TelescopeOptics.InitialDefocus, _tc.Focus, 1e-12, "a new eyepiece starts out of focus");

            for (int i = 0; i < 10; i++) _tc.AdjustFocus(TelescopeController.FocusStep);
            Assert.AreEqual(0.55, _tc.Focus, 1e-9);
            for (int i = 0; i < 15; i++) _tc.AdjustFocus(TelescopeController.FocusStep);
            Assert.AreEqual(1.0, _tc.Focus, 1e-12, "clamped at 1");
            Assert.AreEqual(1.0, p.Focus[k25], 1e-12, "stored under the scope:eyepiece key");
            _tc.Refresh();
            Assert.AreEqual(TelescopeOptics.DefocusBlurArcsec(1.0, 24.0), view.FocusBlurArcsec, 1e-3, "the view blurs by it (600\" at 24x)");

            Assert.AreEqual("ep_10", _tc.CycleEyepiece());
            Assert.AreEqual(TelescopeOptics.InitialDefocus, _tc.Focus, 1e-12, "ep_10 has its own focus");
            _tc.AdjustFocus(-TelescopeController.FocusStep);
            Assert.AreEqual(0.11, p.Focus[TelescopeOptics.FocusKey("scope_50", "ep_10")], 1e-12);
            _tc.SetMode(TelescopeMode.Finder);
            Assert.IsNull(_tc.FocusKey, "the finder is fixed-focus");
            Assert.AreEqual(0.0, _tc.Focus, 1e-12, "and always sharp");
            Assert.AreEqual(0.0, _tc.AdjustFocus(TelescopeController.FocusStep), "its knob does nothing");
            _tc.Refresh();
            Assert.AreEqual(0f, view.FocusBlurArcsec, "no blur in the finder");
            _tc.SetMode(TelescopeMode.Eyepiece);
            Assert.AreEqual("ep_10", _tc.Eyepiece.Id);
            Assert.AreEqual(0.11, _tc.Focus, 1e-12);
            for (int i = 0; i < 60; i++) _tc.AdjustFocus(-TelescopeController.FocusStep);
            Assert.AreEqual(-1.0, _tc.Focus, 1e-12, "clamped at -1");

            Assert.IsFalse(File.Exists(_save), "not saved on every notch");
            _tc.SetMode(TelescopeMode.NakedEye); // leaving the telescope saves a pending focus change
            Assert.IsTrue(File.Exists(_save));
            var saved = SaveGame.FromJson(File.ReadAllText(_save));
            Assert.AreEqual(1.0, saved.Focus[k25], 1e-12);
            Assert.AreEqual(-1.0, saved.Focus[TelescopeOptics.FocusKey("scope_50", "ep_10")], 1e-12);
            Assert.IsFalse(saved.Focus.ContainsKey(TelescopeOptics.FocusKey("scope_50", TelescopeController.FinderEyepieceId)), "no finder focus");
            Assert.AreEqual(0.0, _tc.AdjustFocus(0.04), "the naked eye has no focus knob");
        }

        /// <summary>
        /// The HUD line "Scroll to focus." shows while the eyepiece view is out of focus (no toast up), never in the
        /// finder or the naked eye, and goes once in focus. A new eyepiece starts gently out of focus (0.15).
        /// </summary>
        [Test]
        public void FocusHintWhileOutOfFocus()
        {
            var s = At(Evening);
            var hud = Make("Hud").AddComponent<TelescopeHud>();
            _tc.Configure(_look, null, _judge, hud);
            _root.Progress.SeenFlipTip = true;
            _root.Progress.EyepieceId = "ep_25";
            _tc.SetMode(TelescopeMode.Finder);
            Assert.IsNull(_tc.Message, "the finder is fixed-focus");
            _tc.SetMode(TelescopeMode.Eyepiece);
            Assert.AreEqual(0.15, _tc.Focus, 1e-12);
            Assert.AreEqual("Scroll to focus.", _tc.Message);
            Assert.AreEqual(TelescopeController.FocusHint, hud.MessageText);
            _tc.AdjustFocus(-0.1);
            _tc.Refresh();
            Assert.IsNull(_tc.Message, "in focus (0.05): no hint");
            Assert.IsNull(hud.MessageText);
            _tc.AdjustFocus(-0.2);
            _tc.Refresh();
            Assert.AreEqual(TelescopeController.FocusHint, hud.MessageText, "past focus the other way: the hint again");
            _tc.SetMode(TelescopeMode.NakedEye);
            Assert.IsNull(_tc.Message);
            _ = s;
        }

        [Test]
        public void LogRefusedOutOfFocus()
        {
            var s = At(Evening);
            _root.Progress.SeenFlipTip = true;
            _root.Progress.EyepieceId = "ep_25";
            _tc.SetMode(TelescopeMode.Eyepiece);
            _tc.SetAim(s.Moon.Horizontal);
            Assert.AreEqual(TelescopeOptics.InitialDefocus, _tc.Focus, 1e-12);
            Assert.IsNull(_tc.LogNow());
            Assert.AreEqual(TelescopeController.OutOfFocusMessage, _tc.LastToast);
            Assert.AreEqual("Out of focus. Scroll to focus.", _tc.Message);
            Assert.AreEqual(0, _root.Progress.Logbook.Entries.Count);
            Assert.IsFalse(_judge.IsOpen);

            _tc.AdjustFocus(-TelescopeOptics.InitialDefocus);
            Assert.AreEqual(0.0, _tc.Focus, 1e-12);
            var e = _tc.LogNow();
            Assert.IsNotNull(e, "in focus: logged");
            Assert.AreEqual("moon", e.BodyId);

            // Just inside the tolerance still logs; the naked eye never needs focusing.
            _judge.Done();
            _tc.AdjustFocus(TelescopeOptics.InFocusTolerance);
            Assert.IsNotNull(_tc.LogNow());
            _judge.Done();
            // The finder is fixed-focus: it logs whatever the eyepiece focus is.
            for (int i = 0; i < 10; i++) _tc.AdjustFocus(TelescopeController.FocusStep);
            Assert.IsFalse(TelescopeOptics.InFocus(_tc.Focus));
            _tc.SetMode(TelescopeMode.Finder);
            _tc.SetAim(s.Moon.Horizontal);
            Assert.IsNotNull(_tc.LogNow(), "the finder never refuses for focus");
            _judge.Done();
            _tc.SetMode(TelescopeMode.NakedEye);
            _look.SetAim(s.Moon.Horizontal);
            Assert.IsNotNull(_tc.LogNow());
        }

        /// <summary>GPU: a moderately bright star at 24x, focus 0 vs 0.5: the defocused one covers more pixels at a lower peak.</summary>
        [Test]
        public void DefocusedStarIsBiggerAndDimmer()
        {
            var s = At(Night);
            _root.Progress.SeenFlipTip = true;
            BuildView();
            _root.Progress.EyepieceId = "ep_25";
            _tc.SetMode(TelescopeMode.Eyepiece);
            // A V 3.5-4.5 star high up, alone within 0.3 deg (no other star brighter than V 7 near it).
            SkyBody star = null;
            foreach (var b in s.Bodies)
            {
                if (b.Type != BodyType.Star || b.Magnitude < 3.5 || b.Magnitude > 4.5 || b.Horizontal.AltDeg < 40) continue;
                bool alone = true;
                foreach (var o in s.Bodies)
                    if (o != b && o.Magnitude < 7 && Coords.SeparationDeg(o.Horizontal, b.Horizontal) < 0.3) { alone = false; break; }
                if (alone) { star = b; break; }
            }
            Assert.IsNotNull(star, "a lone V 3.5-4.5 star high up");
            _tc.SetAim(star.Horizontal);

            (int count, float peak, float sum) Measure(Color[] px, float threshold)
            {
                int n = 0; float pk = 0f, sum = 0f;
                for (int y = H / 2 - 30; y < H / 2 + 30; y++)
                    for (int x = W / 2 - 30; x < W / 2 + 30; x++)
                    {
                        float l = Lum(px[y * W + x]);
                        pk = Mathf.Max(pk, l);
                        sum += l;
                        if (l > threshold) n++;
                    }
                return (n, pk, sum);
            }

            // Pixels the star lights at all (the background is black: only this test's layer is drawn).
            const float lit = 0.002f;
            _root.Progress.Focus[_tc.FocusKey] = 0.0;
            var sharp = Measure(Render(), lit);
            _root.Progress.Focus[_tc.FocusKey] = 0.5;
            var soft = Measure(Render(), lit);
            float blurPx = _view.FocusBlurArcsec * _view.PxPerArcsec;
            Debug.Log($"[T2] {star.Id} V {star.Magnitude:F2}: blur {_view.FocusBlurArcsec:F1}\" = {_view.FocusBlurArcsec * _view.PxPerArcsec:F2} px; " +
                      $"sharp {sharp.count} px peak {sharp.peak:F3} sum {sharp.sum:F2}; defocused {soft.count} px peak {soft.peak:F3} sum {soft.sum:F2}");
            Assert.Greater(sharp.peak, 0.05f, "the star is drawn at the centre");
            Assert.Greater(soft.count, sharp.count, "a soft disc spans more pixels");
            Assert.Less(soft.peak, 0.8f * sharp.peak, "and is dimmer at its peak");
            Assert.Greater(blurPx, 20f, "focus 0.5 is an obvious disc (240' apparent at full defocus)");
            Assert.Greater(soft.count, 0.8f * Mathf.PI * 0.25f * blurPx * blurPx, "about as wide as the blur");
        }

        /// <summary>GPU: the filtered Sun (80 mm, the strongest fringe) is never brighter with defocus and fringe on.</summary>
        [Test]
        public void FilteredSunNotBrighterWithOpticsEffects()
        {
            var s = At(Noon);
            var p = _root.Progress;
            p.SeenFlipTip = true;
            p.Owned.Add("scope_80");
            p.TelescopeId = "scope_80";
            p.Owned.Add(TelescopeController.SolarFilterId);
            p.SolarFilterOn = true;
            p.EyepieceId = "ep_25";
            BuildView();
            _tc.SetMode(TelescopeMode.Eyepiece);
            var sun = SkyMath.SolarSystemAt(p.JdUt, s.Location)[0];
            _tc.SetAim(sun.Horizontal);
            _tc.Refresh();
            Assert.IsFalse(_tc.SunBlocked);
            double fringe = TelescopeOptics.FringeStrength(_tc.Scope);
            Assert.Greater(fringe, 0.5, "scope_80 fringes");

            float MaxLum(double focus, double fr)
            {
                var o = _tc.Optics;
                _view.Apply(s, _root.Catalog, p.JdUt, sun.Horizontal, o, _tc.LimitingMagnitude, true, false, ImageOrientation.Mirrored, focus, fr);
                var px = RenderNow();
                float m = 0f;
                foreach (var c in px) m = Mathf.Max(m, Mathf.Max(c.r, Mathf.Max(c.g, c.b)));
                return m;
            }
            float off = MaxLum(0.0, 0.0);
            float on = MaxLum(0.5, fringe);
            Debug.Log($"[T2] filtered Sun max channel: effects off {off:F4}, defocus 0.5 + fringe {fringe:F2} on {on:F4}");
            Assert.Greater(off, 0.2f, "the filtered disc is drawn");
            Assert.LessOrEqual(on, off + 1e-3f, "optics effects never brighten the filtered Sun");
        }

        /// <summary>
        /// The per-frame reads of the real-telescope state (Refresh calls them every LateUpdate) allocate nothing in the
        /// finder or the eyepiece: the finder fringe and the focus key are cached. (Refresh as a whole still allocates in
        /// the existing sky code, e.g. SkyMath.SolarSystemAt, so the check is on these members.)
        /// </summary>
        [Test]
        public void OpticsReads_AllocateNothingPerFrame()
        {
            At(Evening);
            _root.Progress.SeenFlipTip = true;
            _root.Progress.EyepieceId = "ep_25";
            object sink = null;
            // Mono's GC counters read 0 in the Editor; Unity's "GC Allocated In Frame" counter (main thread, running total
            // within the frame) sees every managed allocation. 1000 "frames" of reads; one string a frame would be ~40 KB.
            long Measure(Action a)
            {
                a(); a(); // warm the caches
                using (var rec = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Memory, "GC Allocated In Frame"))
                {
                    long before = rec.CurrentValue;
                    for (int i = 0; i < 1000; i++) a();
                    return rec.CurrentValue - before;
                }
            }
            long control = Measure(() => sink = new object[4]);
            Debug.Log($"[T2] control: 1000 x new object[4] = {control} bytes");
            Assert.Greater(control, 16000, "control: the counter sees allocations");
            double acc = 0;
            foreach (var mode in new[] { TelescopeMode.Finder, TelescopeMode.Eyepiece })
            {
                _tc.SetMode(mode);
                long bytes = Measure(() =>
                {
                    acc += (int)_tc.Orientation + _tc.FringeStrength + _tc.Focus + _tc.Optics.FovDeg;
                    sink = _tc.FocusKey;
                });
                Debug.Log($"[T2] {mode}: optics reads allocate {bytes} bytes / 1000 frames (fringe {_tc.FringeStrength:F2}, key {_tc.FocusKey ?? "none"})");
                Assert.Less(bytes, 2000, mode + ": no per-frame allocation (0 expected; under 2 bytes a frame of Editor noise)");
            }
            Assert.AreSame(_tc.FocusKey, _tc.FocusKey, "cached key");
            Assert.AreEqual(TelescopeOptics.FocusKey("scope_50", "ep_25"), _tc.FocusKey);
            _tc.CycleEyepiece();
            Assert.AreEqual(TelescopeOptics.FocusKey("scope_50", "ep_10"), _tc.FocusKey, "the cache follows the eyepiece");
            _tc.SetMode(TelescopeMode.Finder);
            double finderFringe = _tc.FringeStrength;
            _root.Progress.Owned.Add("scope_80");
            _root.Progress.TelescopeId = "scope_80";
            Assert.AreEqual(TelescopeOptics.FringeStrength(TelescopeController.FinderGear(_tc.Scope, false).Telescope), _tc.FringeStrength, 1e-12, "the cache follows the scope");
            Assert.AreNotEqual(finderFringe, _tc.FringeStrength, "scope_80's finder has its own magnification, so its own fringe");
        }

        /// <summary>
        /// A pending focus change is never lost: saved after the delay even while a screen is open (the judge here),
        /// and at once on OnDisable / OnApplicationQuit. (Unity messages do not run in EditMode: invoked directly.)
        /// </summary>
        [Test]
        public void PendingFocusIsSaved_UiOpen_Disable_Quit_AndNullFocusIsRepaired()
        {
            var s = At(Evening);
            _root.Progress.SeenFlipTip = true;
            _root.Progress.EyepieceId = "ep_25";
            _tc.SetMode(TelescopeMode.Eyepiece);
            _root.Progress.Focus = null; // as loaded from a save with "Focus": null by an older loader
            Assert.AreEqual(TelescopeOptics.InitialDefocus, _tc.Focus, 1e-12);
            Assert.AreEqual(0.11, _tc.AdjustFocus(-TelescopeController.FocusStep), 1e-12, "a null dictionary is created");
            Assert.IsFalse(File.Exists(_save), "pending, not saved yet");
            void Call(string message) => typeof(TelescopeController).GetMethod(message,
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(_tc, null);
            double Saved() => SaveGame.FromJson(File.ReadAllText(_save)).Focus[TelescopeOptics.FocusKey("scope_50", "ep_25")];

            Call("OnDisable");
            Assert.IsTrue(File.Exists(_save), "saved on disable");
            Assert.AreEqual(0.11, Saved(), 1e-12);

            _tc.AdjustFocus(-TelescopeController.FocusStep);
            Call("OnApplicationQuit");
            Assert.AreEqual(0.07, Saved(), 1e-12, "saved on quit");

            // The judge opens (a log) while a change is pending: the delayed save still happens.
            _tc.AdjustFocus(-0.07);
            _tc.SetAim(s.Moon.Horizontal);
            Assert.IsNotNull(_tc.LogNow()); // saves the progress and opens the judge
            Assert.IsTrue(_judge.IsOpen);
            _tc.AdjustFocus(0.04);
            Assert.AreEqual(0.0, Saved(), 1e-12, "not yet");
            System.Threading.Thread.Sleep((int)(TelescopeController.FocusSaveDelay * 1000) + 100);
            Call("Update");
            Assert.AreEqual(0.04, Saved(), 1e-12, "saved after the delay with the judge open");
            _judge.Done();
            File.WriteAllText(_save, File.ReadAllText(_save).Replace("\"Focus\": {", "\"Focus\": null, \"FocusOld\": {"));
            StringAssert.Contains("\"Focus\": null", File.ReadAllText(_save));
            Assert.IsNotNull(SaveGame.FromJson(File.ReadAllText(_save)).Focus, "FromJson repairs \"Focus\": null");
        }

        /// <summary>The star shader's Airy core floor is the physical one (TelescopeView.AiryCoreSigma).</summary>
        [Test]
        public void StarShader_AiryCoreIsPhysical()
        {
            string src = File.ReadAllText(Path.Combine(Application.dataPath, "Shaders/StarField.shader"));
            StringAssert.Contains("#define AIRY_CORE_SIGMA " + TelescopeView.AiryCoreSigma.ToString("0.0##", System.Globalization.CultureInfo.InvariantCulture), src);
            StringAssert.Contains("float airySigma = AIRY_CORE_SIGMA * _AiryPx;", src);
            // FWHM of the core = 2.3548 sigma = 0.85 x the dark-ring radius (1.03 / 1.22 = 0.84 lambda/D).
            Assert.AreEqual(1.03 / 1.22, 2.3548 * TelescopeView.AiryCoreSigma, 0.01);
        }

        // ------------------------------------------------------------------ tip

        [Test]
        public void FlipTipShownOnce()
        {
            At(Evening);
            var p = _root.Progress;
            p.EyepieceId = "ep_25";
            Assert.IsFalse(p.SeenFlipTip);
            _tc.SetMode(TelescopeMode.Finder);
            Assert.IsNull(_tc.LastToast, "not in the finder");
            _tc.SetMode(TelescopeMode.Eyepiece);
            Assert.AreEqual("The view is flipped, like a real telescope.", _tc.LastToast);
            Assert.AreEqual(TelescopeController.FlipTipMessage, _tc.Message);
            Assert.IsTrue(p.SeenFlipTip);

            _tc.SetAim(new Horizontal(60.0, 180.0));
            _tc.LogNow(); // out of focus: replaces the toast
            Assert.AreEqual(TelescopeController.OutOfFocusMessage, _tc.LastToast);
            _tc.SetMode(TelescopeMode.Finder);
            _tc.SetMode(TelescopeMode.Eyepiece);
            _tc.SetMode(TelescopeMode.NakedEye);
            _tc.ToggleTelescope();
            _tc.SetMode(TelescopeMode.Eyepiece);
            Assert.AreEqual(TelescopeController.OutOfFocusMessage, _tc.LastToast, "the tip is not shown again");

            _root.Save();
            Assert.IsTrue(SaveGame.FromJson(File.ReadAllText(_save)).SeenFlipTip, "kept in the save");
            var other = Make("Telescope2").AddComponent<TelescopeController>();
            other.Configure(_look, null, _judge, null);
            other.Root = _root;
            other.SetMode(TelescopeMode.Eyepiece);
            Assert.IsNull(other.LastToast, "once per save");
        }
    }
}
