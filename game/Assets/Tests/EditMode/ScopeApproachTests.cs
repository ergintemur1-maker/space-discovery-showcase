using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using StarDiscovery.Core;
using StarDiscovery.Game;
using StarDiscovery.Game.Locations;
using StarDiscovery.Game.Sky;
using StarDiscovery.Game.Telescope;
using StarDiscovery.Game.UI;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace StarDiscovery.Tests
{
    /// <summary>
    /// Walking up to the telescope and looking through it (Plan 3 Task 8), in the saved location scenes with a booted
    /// GameRoot (temp save): the move ends at the rig's eye point, the scope view follows it, leaving comes back to the
    /// standing eye and the look, T skips, F walks to the finder, the path never goes through the telescope, and the
    /// pointer on the telescope shows the prompt. Unity messages do not run in edit mode: the tests tick the rig and the
    /// approach themselves, at 60 frames a second.
    /// </summary>
    public class ScopeApproachTests
    {
        private const float Dt = 1f / 60f;

        private string _previous;
        private string _save;
        private readonly List<GameObject> _gos = new List<GameObject>();
        private GameRoot _root;
        private TelescopeController _tc;
        private LookController _look;
        private TelescopeRig _rig;
        private TelescopeView _view;
        private TelescopeHud _hud;
        private ScopeApproach _ap;
        private float _near;

        [SetUp]
        public void SetUp() { _previous = EditorSceneManager.GetActiveScene().path; }

        [TearDown]
        public void TearDown()
        {
            foreach (var g in _gos) if (g != null) UnityEngine.Object.DestroyImmediate(g);
            _gos.Clear();
            if (_save != null)
                foreach (var f in Directory.GetFiles(Path.GetDirectoryName(_save), Path.GetFileName(_save) + "*")) File.Delete(f);
            _save = null;
            if (!string.IsNullOrEmpty(_previous)) EditorSceneManager.OpenScene(_previous, OpenSceneMode.Single);
        }

        /// <summary>Opens the scene, boots a GameRoot on a temp save, wires the walk-up; the tube settled on aim.</summary>
        private void Open(string locId, Horizontal aim, string scope = "scope_50")
        {
            EditorSceneManager.OpenScene("Assets/Scenes/Loc_" + locId + ".unity", OpenSceneMode.Single);
            _tc = UnityEngine.Object.FindFirstObjectByType<TelescopeController>();
            _rig = UnityEngine.Object.FindFirstObjectByType<TelescopeRig>();
            Assert.IsNotNull(_tc, "TelescopeController in " + locId);
            Assert.IsNotNull(_rig, "TelescopeRig in " + locId);
            _look = _tc.Look;
            _view = _tc.View;
            _hud = UnityEngine.Object.FindFirstObjectByType<TelescopeHud>();
            _save = Path.Combine(Path.GetTempPath(), "sd_approach_" + Guid.NewGuid().ToString("N") + ".json");
            var go = new GameObject("GameRoot");
            _gos.Add(go);
            go.AddComponent<GameClock>();
            _root = go.AddComponent<GameRoot>();
            _root.SavePath = _save;
            _root.Boot();
            TelescopeTests.FocusAll(_root.Progress);
            _root.Progress.SeenFlipTip = true;
            _root.Progress.TelescopeId = scope;
            _root.Progress.Owned.Add(scope);
            _root.Progress.EyepieceId = "ep_25";
            _tc.Root = _root;
            _ap = _tc.EnsureApproach(_rig);
            _near = _look.Camera.nearClipPlane;
            _look.SetAim(aim);
            _tc.SetAim(aim);
            _rig.Sync();
            _rig.Settle();
        }

        /// <summary>The scope view to walk to next: the eyepiece (T goes to the last scope view used).</summary>
        private void PreferEyepiece()
        {
            var aim = _look.CurrentAim;
            _tc.SetMode(TelescopeMode.Eyepiece);
            _tc.SetMode(TelescopeMode.NakedEye);
            _look.SetAim(aim);
        }

        private void Run(float seconds)
        {
            for (float t = 0f; t < seconds - 1e-5f; t += Dt)
            {
                _rig.Sync();
                _rig.Tick(Dt);
                _ap.Tick(Dt);
            }
        }

        /// <summary>Runs the approach to just before the switch to the scope view (the camera at its end point).</summary>
        private void RunToArrival()
        {
            float arrive = _ap.Arrive;
            Run(Mathf.Floor((arrive - _ap.Elapsed) / Dt) * Dt);
            _ap.Tick(arrive - _ap.Elapsed - 1e-5f);
        }

        private Vector3 Cam => _look.transform.position;

        [TestCase("istanbul_street")]
        [TestCase("alqueva")]
        [TestCase("live_home")]
        public void ApproachEndsAtEyepieceEyePoint(string loc)
        {
            Open(loc, new Horizontal(30.0, 180.0));
            PreferEyepiece();
            Vector3 stand = Cam;
            _tc.ToggleTelescope();
            Assert.IsTrue(_ap.Moving, "T walks up");
            Assert.AreEqual(TelescopeMode.Eyepiece, _ap.Target);
            Assert.AreEqual(ScopeApproach.ApproachSeconds, _ap.Duration, 1e-4, "tube already there: the plain walk");
            Assert.IsFalse(_look.enabled, "no looking around while walking");
            Assert.AreEqual(ScopeApproach.NearClipM, _look.Camera.nearClipPlane, 1e-6);
            Run(0.4f);
            Assert.AreEqual(TelescopeMode.NakedEye, _tc.Mode, "still walking: the naked eye");
            Assert.Greater(Vector3.Distance(stand, Cam), 0.05f, "moving by 0.4 s");
            RunToArrival();
            Assert.IsTrue(_rig.EyePoint(false, out var eye, out var fwd, out _));
            Assert.Less(Vector3.Distance(eye, Cam), 0.002f, "at the eye point");
            Assert.Less(Vector3.Angle(fwd, _look.transform.forward), 0.5f, "looking down the eyepiece");
            Assert.Greater(Vector3.Distance(stand, eye), 0.4f, "a walk you can see");
            Assert.Greater(stand.y - eye.y, 0.2f, "bent down");
            Assert.IsTrue(_ap.VignetteOn, "the vignette has closed");
            Assert.AreEqual(TelescopeView.FieldFrac, _ap.VignetteCircle, 0.02, "on the eyepiece circle");
        }

        [TestCase("istanbul_street")]
        [TestCase("live_home")]
        public void ApproachThenScopeViewActive(string loc)
        {
            Open(loc, new Horizontal(30.0, 180.0));
            PreferEyepiece();
            Vector3 stand = Cam;
            _tc.ToggleTelescope();
            Run(_ap.Arrive - ScopeApproach.CloseSeconds - 0.05f);
            Assert.IsFalse(_ap.VignetteOn, "no vignette before the last 0.4 s of the move");
            Run(0.1f);
            Assert.IsTrue(_ap.VignetteOn, "closing over the last 0.4 s of the move");
            Assert.Greater(_ap.VignetteCircle, TelescopeView.FieldFrac, "still closing");
            Assert.Less(_ap.VignetteSoft, 1f);
            ScopeApproach.VignetteAt(0f, 1920f, 1080f, out float c0, out float s0);
            Assert.AreEqual(Mathf.Sqrt(1920f * 1920f + 1080f * 1080f) / 1080f, c0 * (1f - s0), 1e-3, "open: the dark starts at the corners");
            Run(0.4f);
            Assert.AreEqual(TelescopeMode.Eyepiece, _tc.Mode, "switched at the dark moment");
            Assert.IsTrue(_view.Active);
            Assert.Less(_view.Fade, 1f, "fading in");
            Assert.Less(Vector3.Distance(stand, Cam), 1e-4f, "the scope view is drawn from the standing eye");
            Run(0.3f);
            Assert.AreEqual(ScopeApproach.Phase.AtScope, _ap.State);
            Assert.IsFalse(_ap.Moving);
            Assert.AreEqual(1f, _view.Fade, 1e-6);
            Assert.IsFalse(_ap.VignetteOn);
            Assert.AreEqual(_near, _look.Camera.nearClipPlane, 1e-6, "near clip back");
            Assert.IsFalse(_look.enabled);

            // Tube first: looking 120 deg away from the tube, the walk waits for the turn, which ends before the vignette.
            _tc.ToggleTelescope();
            Run(2f);
            Assert.AreEqual(ScopeApproach.Phase.Standing, _ap.State);
            var away = new Horizontal(40.0, 300.0);
            _look.SetAim(away);
            _tc.ToggleTelescope();
            Assert.Greater(_ap.Duration, 2f, "a 120 deg turn takes longer than the plain walk");
            Run(_ap.Arrive - ScopeApproach.CloseSeconds);
            var tube = _rig.CurrentAim;
            Assert.Less(Coords.SeparationDeg(tube, away), ScopeApproach.TurnToleranceDeg + 0.05, "the tube is there before the vignette");
            Run(ScopeApproach.CloseSeconds + ScopeApproach.FadeInSeconds + 0.05f);
            Assert.AreEqual(ScopeApproach.Phase.AtScope, _ap.State);
            Assert.AreEqual(300.0, _tc.ScopeAim.AzDeg, 1e-4, "aiming as before: at the look");
        }

        [Test]
        public void LeaveReturnsToStandingEyeAndLook()
        {
            Open("istanbul_street", new Horizontal(30.0, 180.0));
            Vector3 stand = Cam;
            // In the scope view without a walk (switched elsewhere): walking back still ends at the standing eye.
            _tc.SetMode(TelescopeMode.Eyepiece);
            Assert.AreEqual(ScopeApproach.Phase.AtScope, _ap.State);
            _tc.ToggleTelescope();
            Assert.AreEqual(ScopeApproach.Phase.Leaving, _ap.State);
            Run(ScopeApproach.LeaveSeconds + 0.05f);
            Assert.Less(Vector3.Distance(stand, Cam), 1e-4f, "back at the standing eye");
            _look.SetAim(new Horizontal(30.0, 180.0));

            _tc.ToggleTelescope();
            Run(_ap.Duration + 0.05f);
            Assert.AreEqual(TelescopeMode.Eyepiece, _tc.Mode);
            _tc.SetAim(new Horizontal(35.0, 185.0)); // slewed a little in the telescope
            Run(1f); // the tube follows

            _tc.ToggleTelescope();
            Assert.AreEqual(ScopeApproach.Phase.Leaving, _ap.State, "T walks back");
            Assert.AreEqual(ScopeApproach.LeaveSeconds, _ap.Duration, 1e-6);
            Run(0.1f);
            Assert.AreEqual(TelescopeMode.Eyepiece, _tc.Mode, "the view fades out first");
            Assert.Less(_view.Fade, 1f);
            Run(0.15f);
            Assert.AreEqual(TelescopeMode.NakedEye, _tc.Mode);
            Assert.IsTrue(_rig.EyePoint(false, out var eye, out _, out _));
            Assert.Less(Vector3.Distance(eye, Cam), 0.05f, "rising from the eyepiece");
            Assert.IsTrue(_ap.VignetteOn, "the vignette opens");
            Assert.IsFalse(_look.enabled);
            Run(ScopeApproach.LeaveSeconds);
            Assert.AreEqual(ScopeApproach.Phase.Standing, _ap.State);
            Assert.Less(Vector3.Distance(stand, Cam), 1e-4f, "back at the standing eye");
            Assert.AreEqual(35.0, _look.CurrentAim.AltDeg, 1e-4, "looking where the telescope looked");
            Assert.AreEqual(185.0, _look.CurrentAim.AzDeg, 1e-4);
            Assert.Less(Quaternion.Angle(LookController.RotationFor(_look.CurrentAim), _look.transform.rotation), 0.01f);
            Assert.IsTrue(_look.enabled);
            Assert.IsFalse(_ap.VignetteOn);
            Assert.AreEqual(_near, _look.Camera.nearClipPlane, 1e-6);
        }

        [Test]
        public void SkipJumpsToEnd()
        {
            Open("istanbul_street", new Horizontal(30.0, 180.0));
            PreferEyepiece();
            Vector3 stand = Cam;
            _tc.ToggleTelescope();
            Run(0.3f);
            _tc.ToggleTelescope(); // T while walking
            Assert.AreEqual(ScopeApproach.Phase.AtScope, _ap.State);
            Assert.AreEqual(TelescopeMode.Eyepiece, _tc.Mode, "at the end, not back");
            Assert.IsTrue(_view.Active);
            Assert.AreEqual(1f, _view.Fade, 1e-6);
            Assert.IsFalse(_ap.VignetteOn);
            Assert.Less(Vector3.Distance(stand, Cam), 1e-4f);
            Assert.AreEqual(_near, _look.Camera.nearClipPlane, 1e-6);

            _tc.ToggleTelescope();
            Run(0.3f);
            Assert.IsTrue(_ap.Moving);
            _ap.Skip(); // Esc does the same
            Assert.AreEqual(ScopeApproach.Phase.Standing, _ap.State);
            Assert.AreEqual(TelescopeMode.NakedEye, _tc.Mode);
            Assert.Less(Vector3.Distance(stand, Cam), 1e-4f);
            Assert.IsTrue(_look.enabled);
            Assert.IsFalse(_ap.VignetteOn);

            // A switch made elsewhere (e.g. a scene change) stops a walk where the mode says.
            _tc.ToggleTelescope();
            Run(0.5f);
            _tc.SetMode(TelescopeMode.NakedEye);
            Assert.AreEqual(ScopeApproach.Phase.Standing, _ap.State);
            Assert.Less(Vector3.Distance(stand, Cam), 1e-4f);
            Assert.IsTrue(_look.enabled);
            Assert.AreEqual(_near, _look.Camera.nearClipPlane, 1e-6);
        }

        [TestCase("scope_50")]
        [TestCase("scope_80")]
        public void FinderApproachUsesFinderEye(string scope)
        {
            Open("istanbul_street", new Horizontal(30.0, 180.0), scope);
            PreferEyepiece();
            _tc.ToggleFinder(); // F from the naked eye
            Assert.IsTrue(_ap.Moving);
            Assert.AreEqual(TelescopeMode.Finder, _ap.Target);
            RunToArrival();
            Assert.IsTrue(_rig.EyePoint(true, out var eye, out var fwd, out _));
            Assert.Less(Vector3.Distance(eye, Cam), 0.002f, "behind the finder");
            Assert.Less(Vector3.Angle(fwd, _look.transform.forward), 0.5f, "looking along it");
            Assert.Less(Vector3.Angle(_rig.TubeForward, fwd), 0.5f, "the finder looks where the tube does");
            Assert.IsTrue(_rig.EyePoint(false, out var ep, out _, out _));
            Assert.Greater(Vector3.Distance(eye, ep), 0.1f, "not the eyepiece");
            Run(0.3f);
            Assert.AreEqual(TelescopeMode.Finder, _tc.Mode);
            Assert.AreEqual(ScopeApproach.Phase.AtScope, _ap.State);
        }

        /// <summary>
        /// Every path, both scopes, eyepiece (shortest and tallest) and finder, tube at alt -5..88 all round: no step of
        /// the head crosses a triangle of the telescope (both faces), and it never comes nearer than Clearance to one
        /// (the camera's near plane at NearClipM must not cut into it).
        /// </summary>
        [TestCase("istanbul_street")]
        [TestCase("live_home")]
        public void PathAvoidsRigGeometry(string loc)
        {
            const float Clearance = 0.015f;
            Open(loc, new Horizontal(30.0, 180.0));
            Vector3 stand = Cam;
            Vector3 pivot;
            var fails = new List<string>();
            int paths = 0;
            float minClear = float.MaxValue;
            string minAt = "";
            foreach (var scope in new[] { "scope_50", "scope_80" })
            {
                Assert.IsTrue(_rig.Show(scope));
                pivot = _rig.Pivot.Value;
                foreach (var view in new[] { "ep_10", "ep_6", "finder" })
                {
                    bool finder = view == "finder";
                    _rig.SetEyepiece(finder ? "ep_25" : view);
                    foreach (float alt in new[] { -5f, 10f, 30f, 50f, 70f, 88f })
                        for (float az = 0f; az < 360f; az += 30f)
                        {
                            _rig.PointAt(new Horizontal(alt, az));
                            _rig.Settle();
                            Assert.IsTrue(_rig.EyePoint(finder, out var e, out _, out var o));
                            paths++;
                            Vector3 prev = stand;
                            for (int i = 1; i <= 120; i++)
                            {
                                Vector3 p = ScopeApproach.PathPoint(stand, e, o, pivot, i / 120f);
                                Vector3 d = p - prev;
                                string at = scope + " " + view + " alt " + alt + " az " + az + " u " + (i / 120f).ToString("0.00");
                                if (d.magnitude > 1e-6f && _rig.Raycast(new Ray(prev, d), d.magnitude, out _)) fails.Add("crosses: " + at);
                                float c = Clear(p, Clearance * 4f, out string part);
                                if (c < minClear) { minClear = c; minAt = at + " (" + part + ")"; }
                                if (c < Clearance) fails.Add("within " + (c * 1000f).ToString("0.0") + " mm of " + part + ": " + at);
                                prev = p;
                            }
                        }
                }
            }
            Debug.Log("ScopeApproach paths " + paths + ", nearest " + (minClear * 1000f).ToString("0.0") + " mm at " + minAt);
            var groups = new SortedDictionary<string, int>();
            foreach (var f in fails)
            {
                string k = System.Text.RegularExpressions.Regex.Replace(f, @"within [0-9.]+ mm| az [0-9]+ u [0-9.]+", "");
                groups[k] = groups.TryGetValue(k, out int n) ? n + 1 : 1;
            }
            var lines = new List<string>();
            foreach (var g in groups) lines.Add(g.Value + " x " + g.Key);
            Assert.IsEmpty(fails, fails.Count + " failures:\n" + string.Join("\n", lines));
        }

        /// <summary>Distance from p to the nearest triangle of the shown model (capped at cap).</summary>
        private float Clear(Vector3 p, float cap, out string part)
        {
            float best = cap;
            part = "";
            foreach (var mf in _rig.Meshes)
            {
                if (mf == null || !mf.gameObject.activeInHierarchy || mf.sharedMesh == null) continue;
                var t = mf.transform;
                Vector3 lp = t.InverseTransformPoint(p);
                var b = mf.sharedMesh.bounds;
                b.Expand(2f * best);
                if (!b.Contains(lp)) continue;
                var (v, tri) = RigMeshes.Data(mf.sharedMesh);
                for (int i = 0; i + 2 < tri.Length; i += 3)
                {
                    Vector3 a = v[tri[i]], bb = v[tri[i + 1]], c = v[tri[i + 2]];
                    float d = (ClosestOnTriangle(lp, a, bb, c) - lp).magnitude;
                    if (d < best) { best = d; part = mf.name; }
                }
            }
            return best;
        }

        /// <summary>Closest point on triangle abc to p (Ericson, Real-Time Collision Detection 5.1.5).</summary>
        private static Vector3 ClosestOnTriangle(Vector3 p, Vector3 a, Vector3 b, Vector3 c)
        {
            Vector3 ab = b - a, ac = c - a, ap = p - a;
            float d1 = Vector3.Dot(ab, ap), d2 = Vector3.Dot(ac, ap);
            if (d1 <= 0f && d2 <= 0f) return a;
            Vector3 bp = p - b;
            float d3 = Vector3.Dot(ab, bp), d4 = Vector3.Dot(ac, bp);
            if (d3 >= 0f && d4 <= d3) return b;
            float vc = d1 * d4 - d3 * d2;
            if (vc <= 0f && d1 >= 0f && d3 <= 0f) return a + ab * (d1 / (d1 - d3));
            Vector3 cp = p - c;
            float d5 = Vector3.Dot(ab, cp), d6 = Vector3.Dot(ac, cp);
            if (d6 >= 0f && d5 <= d6) return c;
            float vb = d5 * d2 - d1 * d6;
            if (vb <= 0f && d2 >= 0f && d6 <= 0f) return a + ac * (d2 / (d2 - d6));
            float va = d3 * d6 - d5 * d4;
            if (va <= 0f && d4 - d3 >= 0f && d5 - d6 >= 0f) return b + (c - b) * ((d4 - d3) / ((d4 - d3) + (d5 - d6)));
            float den = 1f / (va + vb + vc);
            return a + ab * (vb * den) + ac * (vc * den);
        }

        /// <summary>
        /// The walk while the tube still turns a long way (up to ~170 deg, low to high and back), both scopes, eyepiece
        /// and finder, ticked frame by frame as in Play (the rig turns the tube, then the walk follows it): at every
        /// frame the camera is at least Clearance from the telescope (tube included, wherever it is in its turn) and no
        /// step of the head crosses it.
        /// </summary>
        [TestCase("istanbul_street")]
        [TestCase("live_home")]
        public void PathClearsTheTubeDuringALongTurn(string loc)
        {
            const float Clearance = 0.015f;
            Open(loc, new Horizontal(30.0, 180.0));
            Vector3 stand = Cam;
            var turns = new[]
            {
                (new Horizontal(10.0, 0.0), new Horizontal(80.0, 170.0)),
                (new Horizontal(85.0, 90.0), new Horizontal(-5.0, 260.0)),
                (new Horizontal(30.0, 60.0), new Horizontal(30.0, 230.0)),
                (new Horizontal(-5.0, 180.0), new Horizontal(70.0, 10.0)),
                (new Horizontal(60.0, 300.0), new Horizontal(5.0, 120.0)),
            };
            var fails = new List<string>();
            float minClear = float.MaxValue;
            string minAt = "";
            int frames = 0;
            foreach (var scope in new[] { "scope_50", "scope_80" })
            {
                _root.Progress.TelescopeId = scope;
                if (!_root.Progress.Owned.Contains(scope)) _root.Progress.Owned.Add(scope);
                foreach (bool finder in new[] { false, true })
                    foreach (var (from, to) in turns)
                    {
                        if (_tc.Mode != TelescopeMode.NakedEye) _tc.SetMode(TelescopeMode.NakedEye);
                        if (!finder) PreferEyepiece();
                        _tc.SetAim(from);
                        _rig.Sync();
                        _rig.Settle();
                        _look.SetAim(to);
                        Assert.Less(Vector3.Distance(stand, Cam), 1e-4f);
                        if (finder) _tc.ToggleFinder(); else _tc.ToggleTelescope();
                        Assert.IsTrue(_ap.Moving);
                        Assert.Greater(_ap.Duration, ScopeApproach.ApproachSeconds + 0.5f, "a long turn stretches the walk");
                        string what = scope + (finder ? " finder " : " eyepiece ") + from.AltDeg + "/" + from.AzDeg + " -> " + to.AltDeg + "/" + to.AzDeg;
                        Vector3 prev = Cam;
                        while (_ap.Moving && _tc.Mode == TelescopeMode.NakedEye)
                        {
                            _rig.Sync();
                            _rig.Tick(Dt);
                            float before = Clear(prev, Clearance * 4f, out string partB); // the tube moved, the head not yet
                            _ap.Tick(Dt);
                            if (_tc.Mode != TelescopeMode.NakedEye) break; // the switch: back at the standing eye
                            Vector3 p = Cam, d = p - prev;
                            string at = what + " t " + _ap.Elapsed.ToString("0.00");
                            if (d.magnitude > 1e-6f && _rig.Raycast(new Ray(prev, d), d.magnitude, out _)) fails.Add("crosses: " + at);
                            float c = Clear(p, Clearance * 4f, out string part);
                            if (before < c) { c = before; part = partB; }
                            if (c < minClear) { minClear = c; minAt = at + " (" + part + ")"; }
                            if (c < Clearance) fails.Add("within " + (c * 1000f).ToString("0.0") + " mm of " + part + ": " + at);
                            prev = p;
                            frames++;
                        }
                        _ap.Skip();
                        Assert.AreNotEqual(TelescopeMode.NakedEye, _tc.Mode, what);
                        Assert.Less(Coords.SeparationDeg(_rig.CurrentAim, _tc.ScopeAim), ScopeApproach.TurnToleranceDeg + 0.05, "turned: " + what);
                        _tc.SetMode(TelescopeMode.NakedEye);
                    }
            }
            Debug.Log("Long turns: " + frames + " frames, nearest " + (minClear * 1000f).ToString("0.0") + " mm at " + minAt);
            Assert.IsEmpty(fails, fails.Count + " failures:\n" + string.Join("\n", fails.Take(40)));
        }

        private sealed class FakeScreen : IScreen
        {
            public bool IsOpen { get; private set; }
            public void Open(string arg) { IsOpen = true; UiScreens.NotifyOpened("fake"); }
            public void Close() { IsOpen = false; UiScreens.NotifyClosed("fake"); }
        }

        /// <summary>
        /// Walking back, F/E/G/L are dropped (walking up they wait for the end); a long frame moves the walk on by at
        /// most MaxStepSeconds; a screen opening takes the look-through prompt away; a click reaches the telescope only
        /// within the hover reach (6 m), as the prompt does.
        /// </summary>
        [Test]
        public void HeldKeys_LongFrames_PromptAndClickReach()
        {
            Open("istanbul_street", new Horizontal(30.0, 180.0));
            _tc.SetMode(TelescopeMode.Eyepiece);
            _tc.ToggleTelescope();
            Assert.AreEqual(ScopeApproach.Phase.Leaving, _ap.State);
            _tc.HoldKeys(true, true, true, true);
            Assert.AreEqual(0, _tc.HeldKeyCount, "walking back: dropped");
            Run(ScopeApproach.LeaveSeconds + 0.05f);
            Assert.AreEqual(ScopeApproach.Phase.Standing, _ap.State);

            _tc.ToggleTelescope();
            Assert.AreEqual(ScopeApproach.Phase.Approaching, _ap.State);
            _tc.HoldKeys(false, true, false, true);
            Assert.AreEqual(2, _tc.HeldKeyCount, "walking up: kept for the end");
            float was = _ap.Elapsed;
            _ap.Tick(5f); // a hitch
            Assert.AreEqual(was + ScopeApproach.MaxStepSeconds, _ap.Elapsed, 1e-6, "at most 0.1 s per frame");
            Assert.AreEqual(ScopeApproach.Phase.Approaching, _ap.State, "still walking");
            _ap.Skip();
            _tc.ToggleTelescope();
            _ap.Skip();
            Assert.AreEqual(TelescopeMode.NakedEye, _tc.Mode);

            // the prompt goes when a screen opens
            MeshFilter tube = null;
            foreach (var mf in _rig.Meshes) if (mf.name == TelescopeRig.TubeName) tube = mf;
            Vector3 onTube = tube.transform.TransformPoint(tube.sharedMesh.bounds.center);
            _look.SetAim(SkyMath.ToHorizontal((onTube - Cam).normalized));
            Vector2 at = _look.Camera.WorldToScreenPoint(onTube);
            Assert.IsTrue(_tc.HoverAt(at));
            Assert.AreEqual(TelescopeController.LookThroughPrompt, _hud.PromptText);
            Assert.IsFalse(_tc.StandDownForUi());
            var screen = new FakeScreen();
            UiScreens.Register("fake", screen);
            try
            {
                screen.Open(null);
                Assert.IsTrue(_tc.StandDownForUi(), "a screen is open");
                Assert.IsNull(_hud.PromptText, "no prompt left over the screen");
                Assert.IsFalse(_tc.Hovering);
                screen.Close();
                Assert.IsFalse(_tc.StandDownForUi());
            }
            finally { UiScreens.Unregister("fake", screen); }

            // click reach: the telescope counts for a click within the hover reach only
            var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var enable = typeof(TelescopeRig).GetMethod("OnEnable", flags);
            var disable = typeof(TelescopeRig).GetMethod("OnDisable", flags);
            enable.Invoke(_rig, null); // edit mode: OnEnable did not run
            try
            {
                var dir = (onTube - Cam).normalized;
                Assert.IsTrue(TelescopeRig.AnyHit(new Ray(Cam, dir), TelescopeController.HoverReachM), "from the standing eye");
                var far = new Ray(onTube - dir * (TelescopeController.HoverReachM + 4f), dir);
                Assert.IsFalse(TelescopeRig.AnyHit(far, TelescopeController.HoverReachM), "10 m off: a click on the sky");
                Assert.IsTrue(TelescopeRig.AnyHit(far, 1000f), "(the ray does hit it)");
            }
            finally { disable.Invoke(_rig, null); }
        }

        [Test]
        public void HoverShowsPrompt()
        {
            Open("istanbul_street", new Horizontal(30.0, 180.0));
            Assert.IsNotNull(_hud, "TelescopeHud in the scene");
            MeshFilter tube = null;
            foreach (var mf in _rig.Meshes) if (mf.name == TelescopeRig.TubeName) tube = mf;
            Assert.IsNotNull(tube);
            Vector3 onTube = tube.transform.TransformPoint(tube.sharedMesh.bounds.center);
            _look.SetAim(SkyMath.ToHorizontal((onTube - Cam).normalized)); // looking down at the telescope
            var cam = _look.Camera;
            Vector2 at = cam.WorldToScreenPoint(onTube);
            Assert.IsTrue(_tc.HoverAt(at), "pointer on the tube");
            Assert.IsTrue(_tc.Hovering);
            Assert.AreEqual(TelescopeController.LookThroughPrompt, _hud.PromptText);
            Assert.AreEqual("Look through (T)", _hud.PromptText);

            Assert.IsFalse(_tc.HoverAt(new Vector2(cam.pixelWidth * 0.5f, cam.pixelHeight * 0.98f)), "pointer above the telescope");
            Assert.IsNull(_hud.PromptText, "no prompt off the telescope");
            Assert.IsTrue(_tc.HoverAt(at));

            // A click on it walks up and looks where the telescope points (not down at itself); the prompt goes.
            var scopeAim = _tc.ScopeAim;
            _tc.LookThrough();
            Assert.IsTrue(_ap.Moving);
            Assert.AreEqual(scopeAim.AltDeg, _tc.ScopeAim.AltDeg, 1e-9, "the telescope keeps its aim");
            Assert.AreEqual(scopeAim.AzDeg, _tc.ScopeAim.AzDeg, 1e-9);
            Assert.AreEqual(ScopeApproach.ApproachSeconds, _ap.Duration, 1e-4, "no turn");
            Assert.IsFalse(_tc.HoverAt(at), "no prompt while walking");
            Assert.IsNull(_hud.PromptText);
            Run(_ap.Duration + 0.05f);
            Assert.AreEqual(ScopeApproach.Phase.AtScope, _ap.State);
            Assert.AreEqual(scopeAim.AltDeg, _tc.Aim.AltDeg, 1e-9, "the scope view looks where the telescope pointed");
            Assert.AreEqual(scopeAim.AzDeg, _tc.Aim.AzDeg, 1e-9);
            Assert.IsFalse(_tc.HoverAt(at), "no prompt in the telescope");

            // T or F with the pointer on the telescope, as the prompt says: the telescope keeps its aim too.
            _tc.ToggleTelescope();
            Run(ScopeApproach.LeaveSeconds + 0.05f);
            Assert.AreEqual(ScopeApproach.Phase.Standing, _ap.State);
            _look.SetAim(SkyMath.ToHorizontal((onTube - Cam).normalized));
            at = cam.WorldToScreenPoint(onTube);
            Assert.IsTrue(_tc.HoverAt(at), "on the tube again after walking back " + _ap.State + " " + _tc.Mode + " " + Cam + " " + at);
            _tc.ToggleFinder();
            Assert.AreEqual(TelescopeMode.Finder, _ap.Target);
            Assert.AreEqual(scopeAim.AltDeg, _tc.ScopeAim.AltDeg, 1e-9, "F on the telescope: aim kept");
            _ap.Skip();
            _tc.ToggleTelescope();
            _ap.Skip();
            _look.SetAim(SkyMath.ToHorizontal((onTube - Cam).normalized));
            Assert.IsTrue(_tc.HoverAt(cam.WorldToScreenPoint(onTube)), "on the tube, third time " + _ap.State + " " + _tc.Mode);
            _tc.ToggleTelescope();
            Assert.IsTrue(_ap.Moving, "T on the telescope walks up");
            Assert.AreEqual(scopeAim.AltDeg, _tc.ScopeAim.AltDeg, 1e-9, "T on the telescope: aim kept");
            Assert.AreEqual(scopeAim.AzDeg, _tc.ScopeAim.AzDeg, 1e-9);
            // T off the telescope aims at the look, as before.
            _ap.Skip();
            _tc.ToggleTelescope();
            _ap.Skip();
            _look.SetAim(new Horizontal(50.0, 200.0));
            Assert.IsFalse(_tc.HoverAt(new Vector2(cam.pixelWidth * 0.5f, cam.pixelHeight * 0.5f)));
            _tc.ToggleTelescope();
            Assert.AreEqual(50.0, _tc.ScopeAim.AltDeg, 1e-6, "T at the sky: aims there");
        }
    }
}
