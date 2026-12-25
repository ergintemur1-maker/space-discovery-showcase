using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using StarDiscovery.Core;
using StarDiscovery.Game;
using StarDiscovery.Game.Sky;
using StarDiscovery.Game.Telescope;
using StarDiscovery.Game.UI;
using UnityEngine;

namespace StarDiscovery.Tests
{
    public class TelescopeTests
    {
        private readonly List<GameObject> _gos = new List<GameObject>();
        private string _save;
        private GameRoot _root;
        private LookController _look;
        private JudgePanel _judge;
        private TelescopeController _tc;

        private static readonly DateTime Evening = new DateTime(2026, 12, 15, 21, 0, 0);
        private static readonly DateTime Night = new DateTime(2026, 12, 16, 2, 30, 0);
        private static readonly DateTime Noon = new DateTime(2026, 12, 16, 12, 30, 0);

        [SetUp]
        public void SetUp()
        {
            _save = Path.Combine(Path.GetTempPath(), "sd_scope_" + Guid.NewGuid().ToString("N") + ".json");
            var go = Make("GameRoot");
            go.AddComponent<GameClock>();
            _root = go.AddComponent<GameRoot>();
            _root.SavePath = _save;
            _root.Boot();
            // Plan 2b: these tests log through a focused telescope and do not test the one-time flip tip.
            FocusAll(_root.Progress);
            _root.Progress.SeenFlipTip = true;
            _look = Make("Cam").AddComponent<LookController>();
            _judge = Make("Judge").AddComponent<JudgePanel>();
            _tc = Make("Telescope").AddComponent<TelescopeController>();
            _tc.Configure(_look, null, _judge, null);
            _tc.Root = _root;
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var g in _gos) if (g != null) UnityEngine.Object.DestroyImmediate(g);
            _gos.Clear();
            if (File.Exists(_save)) File.Delete(_save);
            if (File.Exists(_save + ".tmp")) File.Delete(_save + ".tmp");
            foreach (var extra in Directory.GetFiles(Path.GetDirectoryName(_save), Path.GetFileName(_save) + ".*")) File.Delete(extra);
        }

        private GameObject Make(string name) { var g = new GameObject(name); _gos.Add(g); return g; }

        /// <summary>Every scope/eyepiece/finder focus key of the content at 0 (sharp).</summary>
        internal static void FocusAll(PlayerProgress p)
        {
            foreach (var t in new[] { "scope_50", "scope_80" })
                foreach (var e in new[] { "ep_25", "ep_10", "ep_6" })
                    p.Focus[TelescopeOptics.FocusKey(t, e)] = 0.0;
        }

        private SkySnapshot At(DateTime local)
        {
            _root.Progress.LocationId = "istanbul_street";
            _root.Progress.JdUt = _root.CurrentLocation.LocalToJdUt(local);
            _root.RebuildSnapshot();
            return _root.Snapshot;
        }

        private static SkyBody Find(SkySnapshot s, string id)
        {
            foreach (var b in s.Bodies) if (b.Id == id) return b;
            throw new ArgumentException(id);
        }

        /// <summary>
        /// The naked eye looks down to -45 (the telescope beside you); the telescope's own aim stops at its old -10, also
        /// when it is entered from a low look.
        /// </summary>
        [Test]
        public void NakedLookGoesLowerThanTheTelescopeAim()
        {
            At(Evening);
            Assert.AreEqual(-45f, LookController.MinPitch);
            Assert.AreEqual(-10f, TelescopeController.MinAimAltDeg);
            _look.SetAim(new Horizontal(-60.0, 150.0));
            Assert.AreEqual(-45.0, _look.CurrentAim.AltDeg, 1e-4, "naked eye clamps at -45");
            _look.SetAim(new Horizontal(-40.0, 150.0));
            Assert.AreEqual(-40.0, _look.CurrentAim.AltDeg, 1e-4, "-40 is allowed");

            _tc.SetAim(new Horizontal(-60.0, 150.0));
            Assert.AreEqual(-10.0, _tc.ScopeAim.AltDeg, 1e-4, "the telescope aim keeps its -10 floor");

            _look.SetAim(new Horizontal(-40.0, 150.0)); // looking down at the scope, then T
            _tc.ToggleTelescope();
            Assert.AreNotEqual(TelescopeMode.NakedEye, _tc.Mode);
            Assert.AreEqual(-10.0, _tc.Aim.AltDeg, 1e-4, "entered from a low look: the scope starts at its floor");
            Assert.AreEqual(150.0, _tc.Aim.AzDeg, 1e-4);
            _tc.ToggleTelescope();
            Assert.AreEqual(-10.0, _look.CurrentAim.AltDeg, 1e-4, "back to the naked eye at the scope's aim");
        }

        [Test]
        public void LogMoon_NakedEyeThenEyepiece_Entry1_LargeDisc_JudgeWritesFields()
        {
            var s = At(Evening);
            Assert.AreEqual(0, _root.Progress.Logbook.Entries.Count);
            _look.SetAim(s.Moon.Horizontal);
            var e = _tc.LogNow();
            Assert.IsNotNull(e);
            Assert.AreEqual(1, e.Number);
            Assert.AreEqual("moon", e.BodyId);
            var o = e.Observations[0];
            Assert.IsNull(o.TelescopeId);
            Assert.AreEqual(VisibleShape.LargeDisc, o.TrueShape);
            Assert.IsTrue(File.Exists(_save), "GameRoot.Save ran");
            Debug.Log($"Moon naked eye: entry #{e.Number} {e.BodyId} TrueShape {o.TrueShape} mag {o.Magnification}");

            Assert.IsTrue(_judge.IsOpen);
            Assert.AreSame(o, _judge.Current);
            _judge.PickColour(ColorClue.White);
            _judge.PickShape(ShapeSeen.Ball);
            _judge.PickTwinkle(TwinkleClue.No);
            _judge.PickTwinkle(null); // "—"
            _judge.Done();
            Assert.IsFalse(_judge.IsOpen);
            Assert.AreEqual(ColorClue.White, o.JudgedColor);
            Assert.IsNull(o.JudgedTwinkle);
            Assert.AreEqual(ShapeSeen.Ball, o.JudgedShape);
            var saved = SaveGame.FromJson(File.ReadAllText(_save));
            Assert.AreEqual(ColorClue.White, saved.Logbook.Entries[0].Observations[0].JudgedColor, "Done saved the judgement");

            _root.Progress.EyepieceId = "ep_25";
            _tc.SetMode(TelescopeMode.Eyepiece);
            _tc.SetAim(s.Moon.Horizontal);
            var e2 = _tc.LogNow();
            Assert.AreSame(e, e2);
            Assert.AreEqual(1, _root.Progress.Logbook.Entries.Count);
            Assert.AreEqual(2, e.Observations.Count);
            var o2 = e.Observations[1];
            Assert.AreEqual("scope_50", o2.TelescopeId);
            Assert.AreEqual("ep_25", o2.EyepieceId);
            Assert.AreEqual(24.0, o2.Magnification, 1e-9);
            Assert.AreEqual(VisibleShape.LargeDisc, o2.TrueShape);
            Debug.Log($"Moon 24x: entry #{e2.Number} obs {e.Observations.Count} TrueShape {o2.TrueShape} mag {o2.Magnification}");
        }

        [Test]
        public void LogMars_Eyepiece60x_SmallDisc_Finder()
        {
            var s = At(Night);
            var mars = Find(s, "planet:mars");
            _root.Progress.EyepieceId = "ep_10";
            _tc.SetMode(TelescopeMode.Eyepiece);
            _tc.SetAim(mars.Horizontal);
            var e = _tc.LogNow();
            Assert.IsNotNull(e);
            Assert.AreEqual("planet:mars", e.BodyId);
            var o = e.Observations[0];
            Assert.AreEqual(60.0, o.Magnification, 1e-9);
            Assert.AreEqual(VisibleShape.SmallDisc, o.TrueShape);
            _judge.Done();

            _tc.SetMode(TelescopeMode.Finder);
            _tc.SetAim(mars.Horizontal);
            var e2 = _tc.LogNow();
            Assert.AreSame(e, e2);
            var f = e.Observations[1];
            Assert.AreEqual("scope_50", f.TelescopeId, "finder observations are telescope observations");
            Assert.AreEqual(TelescopeController.FinderEyepieceId, f.EyepieceId);
            Assert.AreEqual(5.0, f.Magnification, 1e-9);
            // 5x on a ~11" disc is about 1' apparent: Optics.Shape decides (24 mm aperture, the site's seeing).
            Assert.AreEqual(Optics.Shape(mars.AngularDiameterArcsec, 5.0, 24.0, s.Location.SeeingArcsec), f.TrueShape);
            Debug.Log($"Mars {mars.AngularDiameterArcsec:F1}\": 60x {o.TrueShape}, finder {f.Magnification}x {f.TrueShape}");
        }

        [Test]
        public void LogBehindSkyline_NoEntry_AndMessage()
        {
            var s = At(Evening);
            var loc = s.Location;
            // A bright star that is above the true horizon but behind the wall.
            SkyBody hidden = null;
            foreach (var b in s.Bodies)
                if (b.Type == BodyType.Star && b.Magnitude < 2.5 && b.Horizontal.AltDeg > 2.0 && b.Horizontal.AltDeg < loc.MaskAltAt(b.Horizontal.AzDeg) - 3.0)
                { hidden = b; break; }
            Assert.IsNotNull(hidden, "a bright star behind the skyline");
            Debug.Log($"Behind the wall: {hidden.Id} mag {hidden.Magnitude:F2} alt {hidden.Horizontal.AltDeg:F1} az {hidden.Horizontal.AzDeg:F1} mask {loc.MaskAltAt(hidden.Horizontal.AzDeg):F0}");

            _root.Progress.EyepieceId = "ep_25";
            _tc.SetMode(TelescopeMode.Eyepiece);
            _tc.SetAim(hidden.Horizontal);
            Assert.IsNull(_tc.LogNow());
            Assert.AreEqual(TelescopeController.NothingMessage, _tc.LastToast);
            Assert.AreEqual("Nothing there you can see.", _tc.Message);
            Assert.AreEqual(0, _root.Progress.Logbook.Entries.Count);
            Assert.IsFalse(_judge.IsOpen);

            _tc.SetMode(TelescopeMode.NakedEye);
            _look.SetAim(new Horizontal(5.0, 0.0)); // low north: the wall is 35 degrees high there
            Assert.IsNull(_tc.LogNow());
            Assert.AreEqual(0, _root.Progress.Logbook.Entries.Count);
            Assert.IsFalse(File.Exists(_save), "nothing logged, nothing saved");
        }

        [Test]
        public void Sun_WithoutFilter_Black_WithFilter_Viewable()
        {
            var s = At(Noon);
            _root.Progress.EyepieceId = "ep_25";
            _tc.SetMode(TelescopeMode.Eyepiece);
            _tc.SetAim(s.Sun.Horizontal);
            _tc.Refresh();
            Assert.IsFalse(SunSafety.CanView(false, 0.0, _tc.Optics.FovDeg));
            Assert.IsTrue(_tc.SunBlocked);
            Assert.AreEqual("Never look at the Sun without a filter.", _tc.Message);
            Assert.IsNull(_tc.LogNow());
            Assert.AreEqual(0, _root.Progress.Logbook.Entries.Count);

            // G does nothing until the filter is owned.
            Assert.IsFalse(_tc.ToggleFilter());
            Assert.IsFalse(_root.Progress.SolarFilterOn);
            _root.Progress.Owned.Add(TelescopeController.SolarFilterId);
            Assert.IsTrue(_tc.ToggleFilter());
            _tc.Refresh();
            Assert.IsTrue(SunSafety.CanView(true, 0.0, _tc.Optics.FovDeg));
            Assert.IsFalse(_tc.SunBlocked);
            Assert.IsNull(_tc.Message);
            var e = _tc.LogNow();
            Assert.IsNotNull(e);
            Assert.AreEqual("sun", e.BodyId);
            Assert.IsTrue(e.Observations[0].SolarFilter);

            // Filter off again, aimed 3 degrees away (outside the 2.2 degree field): safe.
            Assert.IsFalse(_tc.ToggleFilter());
            _tc.SetAim(new Horizontal(s.Sun.Horizontal.AltDeg + 3.0, s.Sun.Horizontal.AzDeg));
            _tc.Refresh();
            Assert.IsFalse(_tc.SunBlocked);
        }

        [Test]
        public void FinderAndEyepieceLimitingMagnitudes()
        {
            var s = At(Evening);
            var scope = _root.Content.Telescope("scope_50");
            var ep = _root.Content.Eyepiece("ep_25");
            var aim = new Horizontal(60.0, 180.0); // no glare
            var finder = TelescopeController.OpticsFor(TelescopeMode.Finder, scope, ep, 60);
            var eyepiece = TelescopeController.OpticsFor(TelescopeMode.Eyepiece, scope, ep, 60);
            var naked = TelescopeController.OpticsFor(TelescopeMode.NakedEye, scope, ep, 60);
            double nelm = s.EffectiveNelm;
            double lf = TelescopeController.LimitFor(s, aim, finder);
            double le = TelescopeController.LimitFor(s, aim, eyepiece);
            double ln = TelescopeController.LimitFor(s, aim, naked);
            Debug.Log($"NELM {nelm:F2}: naked {ln:F2}, finder (24 mm, {finder.FovDeg} deg, {finder.Magnification}x) {lf:F2}, eyepiece (50 mm, {eyepiece.FovDeg:F3} deg, {eyepiece.Magnification}x) {le:F2}");
            Assert.AreEqual(nelm, ln, 1e-9);
            Assert.AreEqual(nelm + 5.0 * Math.Log10(24.0 / 7.0), lf, 1e-9);
            Assert.AreEqual(nelm + 5.0 * Math.Log10(50.0 / 7.0), le, 1e-9);
            Assert.Less(lf, le);
            Assert.AreEqual(6.0, finder.FovDeg, 1e-9);
            Assert.AreEqual(5.0, finder.Magnification, 1e-9);
            Assert.AreEqual(52.0 / 24.0, eyepiece.FovDeg, 1e-9);

            // Glare: low toward the near streetlight costs a magnitude in every view.
            var low = new Horizontal(20.0, s.Location.StreetlightAzDeg[0]);
            Assert.AreEqual(nelm - 1.0 + 5.0 * Math.Log10(24.0 / 7.0), TelescopeController.LimitFor(s, low, finder), 1e-9);

            // The finder gear pair reproduces the finder for Core.
            var g = TelescopeController.FinderGear(scope, false);
            Assert.AreEqual(5.0, Optics.Magnification(g.Telescope, g.Eyepiece), 1e-9);
            Assert.AreEqual(6.0, Optics.TrueFovDeg(g.Telescope, g.Eyepiece), 1e-9);
            Assert.AreEqual(24.0, g.Telescope.ApertureMm, 1e-9);
        }

        [Test]
        public void SolarFilter_Takes6MagOffTheTelescopeLimit_ForDrawingAndLogging()
        {
            var s = At(Evening);
            var scope = _root.Content.Telescope("scope_50");
            var ep = _root.Content.Eyepiece("ep_25");
            var aim = new Horizontal(60.0, 180.0);
            var eyepiece = TelescopeController.OpticsFor(TelescopeMode.Eyepiece, scope, ep, 60);
            var naked = TelescopeController.OpticsFor(TelescopeMode.NakedEye, scope, ep, 60);
            double open = TelescopeController.LimitFor(s, aim, eyepiece);
            Assert.AreEqual(open - Optics.SolarFilterDimMag, TelescopeController.LimitFor(s, aim, eyepiece, true), 1e-9);
            Assert.AreEqual(5.995, open - TelescopeController.LimitFor(s, aim, eyepiece, true), 0.01);
            Assert.AreEqual(TelescopeController.LimitFor(s, aim, naked), TelescopeController.LimitFor(s, aim, naked, true), 1e-9, "the naked eye has no filter");
            Assert.AreEqual((float)Optics.SolarFilterTransmission, TelescopeView.FilterTransmission);

            // the controller uses it: with the filter on, a faint star under the crosshair is not logged
            _root.Progress.Owned.Add(TelescopeController.SolarFilterId);
            _root.Progress.EyepieceId = "ep_25";
            _tc.SetMode(TelescopeMode.Eyepiece);
            double lim = TelescopeController.LimitFor(s, aim, eyepiece);
            SkyBody faint = null;
            foreach (var b in s.Bodies)
                if (b.Type == BodyType.Star && b.Horizontal.AltDeg > 40 && b.Magnitude > lim - 2.5 && b.Magnitude < lim - 0.5) { faint = b; break; }
            Assert.IsNotNull(faint);
            _tc.SetAim(faint.Horizontal);
            Assert.AreEqual(TelescopeController.LimitFor(s, faint.Horizontal, eyepiece), _tc.LimitingMagnitude, 1e-9);
            _root.Progress.SolarFilterOn = true;
            Assert.AreEqual(TelescopeController.LimitFor(s, faint.Horizontal, eyepiece, true), _tc.LimitingMagnitude, 1e-9);
            var e = _tc.LogNow();
            Assert.IsTrue(e == null || e.BodyId != faint.Id, "too faint through the filter");
        }

        /// <summary>A real TelescopeView (own camera rendering 1000 px high) wired to the controller.</summary>
        private TelescopeView BuildView()
        {
            var scopeCam = Make("ScopeCam").AddComponent<Camera>();
            scopeCam.targetTexture = new RenderTexture(1600, 1000, 16);
            var starsGo = Make("ScopeStars");
            starsGo.AddComponent<MeshFilter>();
            starsGo.AddComponent<MeshRenderer>();
            var stars = starsGo.AddComponent<StarFieldRenderer>();
            var solar = Make("ScopeSolar").AddComponent<SolarSystemRenderer>();
            var view = Make("ScopeView").AddComponent<TelescopeView>();
            view.Configure(_look.Camera, scopeCam, stars, solar, null, null, new GameObject[0]);
            view.WobbleEnabled = false;
            _tc.Configure(_look, view, _judge, null);
            return view;
        }

        [Test]
        public void Mars60x_StoresTheDrawnDiscSize_UnderFourPx_PointIsNotWrong_AndStarsStayPoints()
        {
            var s = At(Night);
            var view = BuildView();
            try
            {
                var mars = Find(s, "planet:mars");
                _root.Progress.EyepieceId = "ep_10";
                _tc.SetMode(TelescopeMode.Eyepiece);
                _tc.SetAim(mars.Horizontal);
                var e = _tc.LogNow();
                Assert.IsNotNull(e);
                Assert.AreEqual("planet:mars", e.BodyId);
                var o = e.Observations[0];
                Assert.AreEqual(60.0, o.Magnification, 1e-9);
                Assert.AreEqual(VisibleShape.SmallDisc, o.TrueShape);
                Assert.Greater(view.PxPerArcsec, 0f);
                Assert.AreEqual(mars.AngularDiameterArcsec * view.PxPerArcsec, o.RenderedDiscPx, 0.05);
                Assert.Greater(o.RenderedDiscPx, 0.5);
                Assert.Less(o.RenderedDiscPx, ClueTruth.ResolvedDiscPx, "Mars at 60x is a few pixels on screen");
                Assert.IsTrue(ClueTruth.ShapeOk(o, ShapeSeen.Dot), "an honest Dot is not Wrong");
                Assert.IsTrue(ClueTruth.ShapeOk(o, ShapeSeen.Ball));
                var saved = SaveGame.FromJson(File.ReadAllText(_save)).Logbook.Entries[0].Observations[0];
                Assert.AreEqual(o.RenderedDiscPx, saved.RenderedDiscPx, 1e-9, "saved with the observation");
                Debug.Log($"Mars {mars.AngularDiameterArcsec:F1}\" at 60x: drawn {o.RenderedDiscPx:F2} px ({view.PxPerArcsec:F3} px/arcsec)");

                // the star glow is capped: a point is never drawn wider than ~6 px in the telescope
                Assert.LessOrEqual(view.Stars.MaxSigmaPx * StarFieldRenderer.QuadSigmas, TelescopeView.MaxPointPx + 1e-4);
                Assert.LessOrEqual(TelescopeView.MaxPointPx, 6f);
                var mpb = new MaterialPropertyBlock();
                view.Stars.GetComponent<MeshRenderer>().GetPropertyBlock(mpb);
                Assert.AreEqual(TelescopeView.MaxPointPx / StarFieldRenderer.QuadSigmas, mpb.GetFloat(StarFieldRenderer.MaxSigmaId), 1e-5);
                Assert.AreEqual(TelescopeView.MaxPointPx, view.Solar.MaxPointPx, 1e-5, "planet points too");

                // naked eye: nothing is drawn as a disc size
                _tc.SetMode(TelescopeMode.NakedEye);
                Assert.AreEqual(0.0, _tc.RenderedDiscPx(mars));
            }
            finally
            {
                var rt = view.Camera.targetTexture;
                view.Camera.targetTexture = null;
                if (rt != null) UnityEngine.Object.DestroyImmediate(rt);
            }
        }

        [Test]
        public void TelescopeMaterials_CapThePointGlowAt6Px()
        {
#if UNITY_EDITOR
            foreach (var path in new[] { "Assets/Art/Materials/Mat_TelescopeStars.mat", "Assets/Art/Materials/Mat_TelescopePoints.mat" })
            {
                var m = UnityEditor.AssetDatabase.LoadAssetAtPath<Material>(path);
                Assert.IsNotNull(m, path);
                Assert.LessOrEqual(m.GetFloat("_MaxSigmaPx") * StarFieldRenderer.QuadSigmas, 6f + 1e-4, path);
            }
#endif
        }

        [Test]
        public void FilteredSun_TintIsNearNeutral_WhiteYellow()
        {
            var c = SolarSystemRenderer.FilteredSunTint;
            Assert.AreEqual(1f, c.r, 1e-6);
            Assert.GreaterOrEqual(c.g, 0.95f, "not tan");
            Assert.GreaterOrEqual(c.b, 0.85f, "not orange");
            Assert.GreaterOrEqual(c.g, c.b);
        }

        [Test]
        public void E_CyclesOnlyOwnedEyepieces()
        {
            At(Evening);
            var p = _root.Progress;
            p.Owned.Add("ep_bogus"); // owned but not in content: never chosen
            p.EyepieceId = "ep_25";
            var seen = new List<string>();
            for (int i = 0; i < 4; i++) seen.Add(_tc.CycleEyepiece());
            CollectionAssert.AreEqual(new[] { "ep_10", "ep_25", "ep_10", "ep_25" }, seen);
            p.Owned.Add("ep_6");
            Assert.AreEqual("ep_10", _tc.CycleEyepiece());
            Assert.AreEqual("ep_6", _tc.CycleEyepiece());
            Assert.AreEqual("ep_25", _tc.CycleEyepiece());
            p.EyepieceId = "ep_6";
            p.Owned.Remove("ep_6"); // not owned any more: falls back to the first owned
            Assert.AreEqual("ep_25", _tc.Eyepiece.Id);
        }

        [Test]
        public void T_And_F_Modes_AimCarriesOver_Slew()
        {
            At(Evening);
            _root.Progress.TelescopeId = null;
            _tc.ToggleTelescope();
            Assert.AreEqual(TelescopeMode.NakedEye, _tc.Mode, "no telescope, no telescope view");
            _root.Progress.TelescopeId = "scope_50";

            _look.SetAim(new Horizontal(30.0, 180.0));
            _tc.ToggleTelescope();
            Assert.AreEqual(TelescopeMode.Finder, _tc.Mode);
            Assert.AreEqual(30.0, _tc.Aim.AltDeg, 1e-6);
            Assert.AreEqual(180.0, _tc.Aim.AzDeg, 1e-6);
            Assert.IsFalse(_look.enabled);

            _tc.Slew(0.0, 1.0); // one field up = 6 degrees
            Assert.AreEqual(36.0, _tc.Aim.AltDeg, 1e-6);
            _tc.Slew(1.0, 0.0); // one field right at alt 36: 6 / cos 36 in azimuth
            Assert.AreEqual(180.0 + 6.0 / Math.Cos(36.0 * Math.PI / 180.0), _tc.Aim.AzDeg, 1e-4);

            _tc.ToggleFinder();
            Assert.AreEqual(TelescopeMode.Eyepiece, _tc.Mode);
            _tc.ToggleFinder();
            Assert.AreEqual(TelescopeMode.Finder, _tc.Mode);

            var aim = _tc.Aim;
            _tc.ToggleTelescope();
            Assert.AreEqual(TelescopeMode.NakedEye, _tc.Mode);
            Assert.IsTrue(_look.enabled);
            Assert.AreEqual(aim.AltDeg, _look.CurrentAim.AltDeg, 1e-4);
            Assert.AreEqual(aim.AzDeg, _look.CurrentAim.AzDeg, 1e-4);
        }

        [Test]
        public void LiveBodiesFollowTheClock()
        {
            var s = At(Evening);
            var same = SkyMath.SolarSystemAt(s.JdUt, s.Location);
            Assert.Less(Coords.SeparationDeg(same[1].Horizontal, s.Moon.Horizontal), 1e-9);
            var later = SkyMath.SolarSystemAt(s.JdUt + 60.0 / 86400.0, s.Location);
            double moved = Coords.SeparationDeg(later[1].Horizontal, s.Moon.Horizontal);
            Debug.Log($"Moon moves {moved:F4} deg in 60 game-s");
            Assert.That(moved, Is.InRange(0.1, 0.3));
        }

        [Test]
        public void RingPoleGeometry()
        {
            var dir = new Vector3(0f, 0f, -1f);   // looking south
            var north = new Vector3(0f, 1f, 0f);
            Assert.Less(Vector3.Angle(SolarSystemRenderer.RingPole(dir, north, 0, 0), north), 0.01f);
            Assert.Less(Vector3.Angle(SolarSystemRenderer.RingPole(dir, north, 0, 90), Vector3.right), 0.01f, "P = 90: pole toward east");
            Assert.Less(Vector3.Angle(SolarSystemRenderer.RingPole(dir, north, 90, 0), -dir), 0.01f, "B = 90: pole toward us");
            var r = SaturnRing.Compute(AstroTime.TT(2461390.25));
            Debug.Log($"Saturn ring 2026-12-15: B {r.B_deg:F2} P {r.P_deg:F2} a {r.MajorAxisArcsec:F1}\" b {r.MinorAxisArcsec:F2}\"");
        }

        [Test]
        public void SunBoundary_SlewAcrossFovHalfPlusRadiusPlusMargin()
        {
            var s = At(Noon);
            _root.Progress.EyepieceId = "ep_25";
            _tc.SetMode(TelescopeMode.Eyepiece);
            var sun = SkyMath.SolarSystemAt(_root.Progress.JdUt, s.Location)[0];
            double r = sun.AngularDiameterArcsec / 7200.0;
            double edge = _tc.Optics.FovDeg / 2.0 + r + SunSafety.MarginDeg;
            Debug.Log($"Sun radius {r:F4} deg, FOV {_tc.Optics.FovDeg:F4}: safe beyond {edge:F4} deg");
            double[] offsets = { 0.0, edge - 0.3, edge - 0.005, edge + 0.005, edge + 0.3 };
            bool[] blocked = { true, true, true, false, false };
            for (int i = 0; i < offsets.Length; i++)
            {
                _tc.SetAim(new Horizontal(sun.Horizontal.AltDeg + offsets[i], sun.Horizontal.AzDeg));
                _tc.Refresh();
                Assert.AreEqual(blocked[i], _tc.SunBlocked, "offset " + offsets[i]);
                Assert.AreEqual(blocked[i] ? TelescopeController.SunMessage : null, _tc.Message);
            }
        }

        [Test]
        public void LogNow_UsesLiveBodies_At600x()
        {
            var s = At(Evening);
            _root.Clock.Scale = 600;
            // 1 real second at 600x, no snapshot rebuild (5 s took the Moon behind the Galata roofline in the west).
            _root.Progress.JdUt += 1.0 * 600.0 / 86400.0;
            Assert.AreSame(s, _root.Snapshot);
            var liveMoon = SkyMath.SolarSystemAt(_root.Progress.JdUt, s.Location)[1];
            double stale = Coords.SeparationDeg(liveMoon.Horizontal, s.Moon.Horizontal);
            Debug.Log($"Live Moon is {stale:F3} deg from the snapshot Moon");
            Assert.Greater(stale, 1.0);

            _root.Progress.EyepieceId = "ep_10";
            _tc.SetMode(TelescopeMode.Eyepiece);
            _tc.SetAim(liveMoon.Horizontal);
            var e = _tc.LogNow();
            Assert.IsNotNull(e, "the Moon drawn under the crosshair is found");
            Assert.AreEqual("moon", e.BodyId);
            Assert.AreEqual(_root.Progress.JdUt, e.Observations[0].JdUt, 1e-12);
        }
    }
}
