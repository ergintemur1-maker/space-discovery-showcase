using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using StarDiscovery.Core;
using StarDiscovery.Game;
using StarDiscovery.Game.Sky;
using StarDiscovery.Game.Telescope;
using StarDiscovery.Game.UI;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace StarDiscovery.Tests
{
    /// <summary>
    /// Plan 3 Task 3: how eclipses look. Lunar: the 2028-12-31 total eclipse from the Galata street (the Moon clears the
    /// roofs late in totality). Solar: the 2 August 2027 eclipse, partial from the street, total from the Alqueva
    /// office moved to Luxor in memory (this test's own content copy; nothing is saved but the temp save).
    /// GPU readbacks draw the renderer's own bodies and materials in render-queue order.
    /// </summary>
    public class EclipseLookTests
    {
        private const string MatDir = "Assets/Art/Materials/";
        private readonly List<GameObject> _gos = new List<GameObject>();
        private readonly List<UnityEngine.Object> _objs = new List<UnityEngine.Object>();
        private string _save;
        private GameRoot _root;
        private LookController _look;
        private JudgePanel _judge;
        private TelescopeController _tc;

        [SetUp]
        public void SetUp()
        {
            _save = Path.Combine(Path.GetTempPath(), "sd_eclipse_" + Guid.NewGuid().ToString("N") + ".json");
            var go = Make("GameRoot");
            go.AddComponent<GameClock>();
            _root = go.AddComponent<GameRoot>();
            _root.SavePath = _save;
            _root.Boot();
            TelescopeTests.FocusAll(_root.Progress);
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
            foreach (var o in _objs) if (o != null) UnityEngine.Object.DestroyImmediate(o);
            _objs.Clear();
            foreach (var f in Directory.GetFiles(Path.GetDirectoryName(_save), Path.GetFileName(_save) + "*")) File.Delete(f);
        }

        private GameObject Make(string name) { var g = new GameObject(name); _gos.Add(g); return g; }

        private static double LunarMax() => Eclipses.LunarBetween(AstroTime.JulianDay(2028, 12, 31), AstroTime.JulianDay(2029, 1, 1))[0].MaxJdUt;

        private static EclipseEvent Solar2027(Location loc) => Eclipses.SolarBetween(AstroTime.JulianDay(2027, 8, 2), AstroTime.JulianDay(2027, 8, 3), loc)[0];

        private SkySnapshot At(string locId, double jdUt)
        {
            _root.Progress.LocationId = locId;
            _root.Progress.JdUt = jdUt;
            _root.RebuildSnapshot();
            return _root.Snapshot;
        }

        /// <summary>The Alqueva office, moved to Luxor (inside the 2027 path) with a flat horizon, in this test's content only.</summary>
        private Location Luxor()
        {
            _root.Progress.LocationId = "alqueva";
            var loc = _root.CurrentLocation;
            loc.LatDeg = 25.69; loc.LonDegEast = 32.64; loc.UtcOffsetHours = 2;
            loc.HorizonMaskDeg = new double[36];
            return loc;
        }

        /// <summary>Second and third contact (Sun wholly covered), to the second.</summary>
        private static (double c2, double c3) Totality(EclipseEvent e, Location loc)
        {
            const double sec = 1.0 / 86400.0;
            double c2 = e.MaxJdUt, c3 = e.MaxJdUt;
            Assert.AreEqual(1.0, Eclipses.SolarObscuration(e.MaxJdUt, loc), 0.0, "total at maximum");
            while (Eclipses.SolarObscuration(c2 - sec, loc) >= 1.0) c2 -= sec;
            while (Eclipses.SolarObscuration(c3 + sec, loc) >= 1.0) c3 += sec;
            return (c2, c3);
        }

        private static Material Mat(string name)
        {
            var m = AssetDatabase.LoadAssetAtPath<Material>(MatDir + name + ".mat");
            Assert.IsNotNull(m, name);
            return m;
        }

        private SolarSystemRenderer Renderer()
        {
            var r = Make("Solar").AddComponent<SolarSystemRenderer>();
            r.Configure(Mat("Mat_SolarBody"), Mat("Mat_PlanetPoints"), new[]
            {
                new SolarSystemRenderer.BodyMap { id = "sun", map = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Art/Planets/2k_sun.jpg") },
                new SolarSystemRenderer.BodyMap
                {
                    id = "moon", map = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Art/Planets/moon_lroc_8k.jpg"),
                    normal = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Art/Planets/moon_normal_4k.png"),
                },
            });
            r.SetCoronaMaterial(Mat("Mat_Corona"));
            return r;
        }

        private void Apply(SolarSystemRenderer r, SkySnapshot s, double jdUt, float fov = 2f)
        {
            r.Apply(s, jdUt, Vector3.zero, 6.0, fov, SkyMath.HorizonRotation(jdUt, s.Location));
            foreach (var id in new[] { "sun", "moon", "corona", "planet:mercury", "planet:venus", "planet:mars", "planet:jupiter", "planet:saturn" })
            {
                var m = r.MaterialFor(id);
                if (m != null && !_objs.Contains(m)) _objs.Add(m);
            }
        }

        /// <summary>
        /// Draws the given renderers (their meshes, transforms and materials, pass 0) in render-queue order into a
        /// size x size linear target, camera at the origin looking at aim with a vertical field of fovDeg.
        /// </summary>
        private Color[] Draw(Horizontal aim, float fovDeg, int size, params Renderer[] rs)
        {
            var rt = RenderTexture.GetTemporary(size, size, 24, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
            var read = new Texture2D(size, size, TextureFormat.RGBAHalf, false, true); _objs.Add(read);
            var prev = RenderTexture.active;
            var cmd = new CommandBuffer { name = "EclipseLookTests" };
            bool asyncWas = ShaderUtil.allowAsyncCompilation;
            ShaderUtil.allowAsyncCompilation = false; // the real shaders, not the placeholder
            try
            {
                var view = Matrix4x4.TRS(Vector3.zero, Quaternion.Euler(-(float)aim.AltDeg, (float)aim.AzDeg, 0f), new Vector3(1f, 1f, -1f)).inverse;
                cmd.SetRenderTarget(rt);
                cmd.ClearRenderTarget(true, true, Color.black);
                cmd.SetViewProjectionMatrices(view, Matrix4x4.Perspective(fovDeg, 1f, 10f, 2000f));
                cmd.SetGlobalVector("_WorldSpaceCameraPos", Vector4.zero);
                foreach (var r in rs.Where(x => x != null && x.enabled && x.gameObject.activeInHierarchy).OrderBy(x => x.sharedMaterial.renderQueue))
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

        private static Color Mean(Color[] px, int size, int cx, int cy, int half)
        {
            var sum = new Color(0, 0, 0, 0); int n = 0;
            for (int y = cy - half; y <= cy + half; y++)
                for (int x = cx - half; x <= cx + half; x++) { sum += px[y * size + x]; n++; }
            return sum / n;
        }

        private static Renderer R(SolarSystemRenderer r, string id) => r.Body(id).GetComponent<MeshRenderer>();

        // ------------------------------------------------------------------ lunar

        /// <summary>
        /// Mid-totality, 31 Dec 2028: the Moon's disc reads dim copper-red (red over green over blue, a few per cent of
        /// the full Moon's brightness at the centre, as EclipseTint says), and with the Moon dimmed the sky around it is
        /// darker and the limit higher than under the same full Moon after the eclipse.
        /// </summary>
        [Test]
        public void LunarTotalityIsCopperAndDim()
        {
            double max = LunarMax();
            var s = At("istanbul_street", max);
            var r = Renderer();
            Apply(r, s, max);
            Assert.IsTrue(r.LunarShadowOn, "Earth's shadow on the Moon");
            var moon = R(r, "moon");
            const int size = 128;
            Color eclipsed = Mean(Draw(s.Moon.Horizontal, 1f, size, moon), size, size / 2, size / 2, 2);
            var m = moon.sharedMaterial;
            Vector4 sd = m.GetVector(SolarSystemRenderer.ShadowDirId);
            m.SetVector(SolarSystemRenderer.ShadowDirId, new Vector4(sd.x, sd.y, sd.z, 0f));
            Color full = Mean(Draw(s.Moon.Horizontal, 1f, size, moon), size, size / 2, size / 2, 2);
            m.SetVector(SolarSystemRenderer.ShadowDirId, sd);

            Vector3 centreDir = SkyMath.ToUnity(s.Moon.Horizontal);
            double d = Vector3.Angle(centreDir, r.LastShadowDir) * Math.PI / 180.0;
            Vector3 twin = SolarSystemRenderer.EclipseTint(d, r.LastShadowRadii.x, r.LastShadowRadii.y);
            float twinLum = 0.2126f * twin.x + 0.7152f * twin.y + 0.0722f * twin.z;
            float ratio = Lum(eclipsed) / Lum(full);
            Debug.Log($"[T3] eclipsed Moon centre {eclipsed} vs uneclipsed {full}: ratio {ratio:0.000} (twin {twinLum:0.000}, d/umbra {d / r.LastShadowRadii.x:0.00})");
            Assert.Less(d, r.LastShadowRadii.x, "the disc centre is inside the umbra");
            Assert.That(ratio, Is.InRange(0.01f, 0.25f), "dim");
            Assert.AreEqual(twinLum, ratio, 0.25f * twinLum, "as the C# twin");
            Assert.Greater(eclipsed.r, 2f * eclipsed.g, "copper-red");
            Assert.Greater(eclipsed.g, eclipsed.b, "copper, not magenta");
            Assert.Greater(Lum(eclipsed), 0.003f, "still visible");

            // The sky: moonlight follows the Moon's real brightness.
            var after = At("istanbul_street", max + 0.2); // 21:40 local: eclipse over, full Moon high
            Assert.Greater(after.Moon.Horizontal.AltDeg, s.Moon.Horizontal.AltDeg);
            Assert.Less(SkyBackground.MoonSkyBrightness(s.Moon, s.Location), 1e-3 * SkyBackground.MoonSkyBrightness(after.Moon, after.Location));
            Assert.Greater(s.EffectiveNelm, after.EffectiveNelm + 0.9, "more stars in totality");
            Assert.AreEqual(s.Location.BaseNelm, s.EffectiveNelm, 0.01);
        }

        // ------------------------------------------------------------------ solar

        /// <summary>
        /// 2 Aug 2027 from the street (partial, 0.59 covered at maximum): the Moon drawn in front of the Sun takes out of
        /// the drawn disc the share Eclipses.SolarObscuration computes, naked and through the solar filter.
        /// </summary>
        [Test]
        public void SolarBiteMatchesObscuration()
        {
            var street = _root.Content.Location("istanbul_street");
            var e = Solar2027(street);
            var r = Renderer();
            Assert.Less(SolarSystemRenderer.MoonQueue, 2000, "the Moon before the Sun");
            const int size = 512;
            foreach (bool filter in new[] { false, true })
                foreach (double t in new[] { e.MaxJdUt, e.MaxJdUt - 0.02 })
                {
                    var s = At("istanbul_street", t);
                    r.SetSolarFilter(filter);
                    Apply(r, s, t);
                    float thr = filter ? 0.2f : 0.5f;
                    var sun = R(r, "sun"); var moon = R(r, "moon");
                    Assert.Less(moon.sharedMaterial.renderQueue, sun.sharedMaterial.renderQueue);
                    int Bright(Color[] px) => px.Count(c => Lum(c) > thr);
                    int n0 = Bright(Draw(s.Sun.Horizontal, 1.5f, size, sun));
                    int n1 = Bright(Draw(s.Sun.Horizontal, 1.5f, size, sun, moon));
                    double bite = 1.0 - (double)n1 / n0;
                    double core = Eclipses.SolarObscuration(t, s.Location);
                    Debug.Log($"[T3] bite filter {filter} t {t:0.000}: drawn {bite:0.000}, core {core:0.000}, renderer {r.LastObscuration:0.000} (disc {n0} px)");
                    Assert.Greater(n0, 15000, "the disc fills enough pixels");
                    Assert.AreEqual(core, r.LastObscuration, 1e-9);
                    Assert.Greater(core, 0.3);
                    Assert.AreEqual(core, bite, 0.02, "drawn bite = SolarObscuration");
                    Assert.IsFalse(r.Corona.enabled, "no corona in a partial eclipse");
                }
        }

        /// <summary>
        /// Totality from Luxor: the Moon covers the Sun, the corona shows round it (bright at 1.4 Sun radii, black at the
        /// centre), the limit is 2.5 so bright stars come out, the sky is deep twilight; an hour before, none of it.
        /// </summary>
        [Test]
        public void TotalityShowsCoronaAndStars()
        {
            var loc = Luxor();
            var e = Solar2027(loc);
            Assert.AreEqual(EclipseKind.SolarTotal, e.Kind);
            var bg = Make("Sky").AddComponent<SkyBackground>();
            bg.gameObject.GetComponent<MeshRenderer>().sharedMaterial = Mat("Mat_SkyDome");
            var r = Renderer();

            var s = At("alqueva", e.MaxJdUt);
            Apply(r, s, e.MaxJdUt);
            bg.Apply(s);
            int stars = s.Bodies.Count(b => b.Type == BodyType.Star && SkyQuery.IsVisible(s, b, s.EffectiveNelm));
            float zen = Lum(bg.CurrentZenith);
            Debug.Log($"[T3] totality: NELM {s.EffectiveNelm:0.00}, {stars} stars, zenith {bg.CurrentZenith}, light alt {s.LightAltDeg:0.0}, corona {r.LastCoronaWeight}");
            Assert.AreEqual(1.0, s.SunObscuration, 0.0);
            Assert.AreEqual(EclipseLight.TotalityNelm, s.EffectiveNelm, 1e-3);
            Assert.GreaterOrEqual(stars, 10, "bright stars out");
            Assert.Less(zen, 0.1f, "deep twilight overhead");
            Assert.IsTrue(r.Corona.enabled);
            Assert.AreEqual(1f, r.LastCoronaWeight);

            // The corona round the black Moon (pixels: Sun radius = r px).
            const int size = 256; const float fov = 3f;
            var px = Draw(s.Sun.Horizontal, fov, size, R(r, "sun"), R(r, "moon"), r.Corona);
            float sunRpx = (float)(s.Sun.AngularDiameterArcsec / 7200.0 / fov * size);
            float centre = Lum(Mean(px, size, size / 2, size / 2, 2));
            float ring = 0f;
            for (int k = 0; k < 8; k++)
            {
                float a = k * Mathf.PI / 4f;
                ring += Lum(Mean(px, size, size / 2 + Mathf.RoundToInt(1.4f * sunRpx * Mathf.Cos(a)), size / 2 + Mathf.RoundToInt(1.4f * sunRpx * Mathf.Sin(a)), 1));
            }
            ring /= 8f;
            float far = Lum(Mean(px, size, 4, 4, 2));
            Debug.Log($"[T3] corona: centre {centre:0.0000}, ring at 1.4 R {ring:0.000}, frame corner {far:0.0000}");
            Assert.Less(centre, 0.01f, "the black Moon");
            Assert.Greater(ring, 0.2f, "the corona");
            Assert.Less(far, 0.5f * ring, "fading outward");

            // An hour before: daylight, no corona, no stars.
            var before = At("alqueva", e.MaxJdUt - 1.0 / 24.0);
            Apply(r, before, before.JdUt);
            bg.Apply(before);
            int starsBefore = before.Bodies.Count(b => b.Type == BodyType.Star && SkyQuery.IsVisible(before, b, before.EffectiveNelm));
            Assert.AreEqual(0, starsBefore);
            Assert.IsFalse(r.Corona.enabled);
            Assert.Greater(Lum(bg.CurrentZenith), 0.3f, "blue day sky");
        }

        /// <summary>
        /// Through the eyepiece without a filter, aimed at the Sun from Luxor: blanked before second contact, the corona
        /// allowed through totality, blanked again one second after third contact.
        /// </summary>
        [Test]
        public void SunSafetyDuringAndAfterTotality()
        {
            var loc = Luxor();
            var e = Solar2027(loc);
            var (c2, c3) = Totality(e, loc);
            Debug.Log($"[T3] Luxor totality {(c3 - c2) * 86400:0} s");
            Assert.That((c3 - c2) * 86400.0, Is.InRange(370.0, 395.0), "about 6 min 23 s");
            Assert.IsFalse(_tc.FilterOn);
            _tc.SetMode(TelescopeMode.Eyepiece);
            const double sec = 1.0 / 86400.0;
            foreach (var (t, blocked, what) in new[]
            {
                (c2 - 2 * sec, true, "before second contact"), (c2 + sec, false, "just after second contact"),
                (e.MaxJdUt, false, "mid-totality"), (c3 - sec, false, "just before third contact"),
                (c3 + sec, true, "one second after third contact"), (c3 + 600 * sec, true, "ten minutes later"),
            })
            {
                var s = At("alqueva", t);
                _tc.SetAim(s.Sun.Horizontal);
                _tc.Refresh();
                Assert.AreEqual(blocked, _tc.SunBlocked, what);
                if (blocked) Assert.AreEqual(TelescopeController.SunMessage, _tc.Message, what);
            }
            Assert.IsTrue(SunSafety.CanView(false, 0, 1, 0.27, loc, new Horizontal(80, 180), 1.0), "Core: totality");
            Assert.IsFalse(SunSafety.CanView(false, 0, 1, 0.27, loc, new Horizontal(80, 180), 0.99999), "Core: a sliver is not totality");
        }

        /// <summary>
        /// Jump to date and +1 h land with the eclipse state already right: the snapshot (limit, light, Moon) at once,
        /// and the renderer's next Apply (corona, Earth's shadow), not a frame of the old sky.
        /// </summary>
        [Test]
        public void EclipseStateCorrectAfterSkip()
        {
            var r = Renderer();
            var bg = Make("Sky").AddComponent<SkyBackground>();
            bg.gameObject.GetComponent<MeshRenderer>().sharedMaterial = Mat("Mat_SkyDome");
            var clock = _root.Clock;

            // Solar: Luxor, the evening before, then jump into totality.
            var loc = Luxor();
            var e = Solar2027(loc);
            var (c2, _) = Totality(e, loc);
            At("alqueva", e.MaxJdUt - 0.6);
            Assert.AreEqual(0.0, _root.Snapshot.SunObscuration);
            Assert.IsTrue(clock.JumpTo(c2 + 60.0 / 86400.0));
            var s = _root.Snapshot;
            Assert.AreEqual(_root.Progress.JdUt, s.JdUt, 0.0, "snapshot rebuilt at once");
            Assert.AreEqual(1.0, s.SunObscuration, 0.0);
            Assert.AreEqual(EclipseLight.TotalityAltDeg, s.LightAltDeg, 1e-9);
            Assert.AreEqual(EclipseLight.TotalityNelm, s.EffectiveNelm, 1e-3);
            Apply(r, s, _root.Progress.JdUt);
            bg.Apply(s);
            Assert.IsTrue(r.Corona.enabled, "corona on the first Apply");
            Assert.Less(Lum(bg.CurrentZenith), 0.1f);
            clock.AdvanceHours(1.0);
            s = _root.Snapshot;
            Assert.Less(s.SunObscuration, 0.5);
            Apply(r, s, _root.Progress.JdUt);
            bg.Apply(s);
            Assert.IsFalse(r.Corona.enabled, "+1 h: corona gone");
            Assert.Greater(Lum(bg.CurrentZenith), 0.3f);

            // Lunar: the street, jump to mid-totality of 31 Dec 2028, then +1 h... until it is over.
            double max = LunarMax();
            _root.Progress.LocationId = "istanbul_street";
            _root.RebuildSnapshot();
            Assert.IsTrue(clock.JumpTo(max));
            s = _root.Snapshot;
            Assert.Less(s.MoonLight, 1e-3);
            Assert.Greater(s.Moon.Magnitude, -3.0, "the Moon dimmed in the snapshot itself");
            Apply(r, s, _root.Progress.JdUt);
            Assert.IsTrue(r.LunarShadowOn);
            Assert.AreEqual(1f, r.MaterialFor("moon").GetVector(SolarSystemRenderer.ShadowDirId).w);
            clock.AdvanceHours(4.0);
            s = _root.Snapshot;
            Assert.AreEqual(1.0, s.MoonLight, 0.0);
            Apply(r, s, _root.Progress.JdUt);
            Assert.IsFalse(r.LunarShadowOn);
            Assert.AreEqual(0f, r.MaterialFor("moon").GetVector(SolarSystemRenderer.ShadowDirId).w);
        }

        // ------------------------------------------------------------------ discovery

        /// <summary>A moment in the 2028 totality with the Moon clear of the street's roofs and still eclipsed.</summary>
        private double EclipsedMoonOverTheRoofs()
        {
            double max = LunarMax();
            var street = _root.Content.Location("istanbul_street");
            for (double t = max; t < max + 0.1; t += 1.0 / 1440.0)
            {
                var m = SkyModel.SolarSystem(t, street)[1];
                if (m.Horizontal.AltDeg > street.MaskAltAt(m.Horizontal.AzDeg) + 0.6 && Eclipses.LunarLight(t) < 1e-3) return t;
            }
            Assert.Fail("no moment with the eclipsed Moon over the roofs");
            return 0;
        }

        /// <summary>
        /// Logging the eclipsed Moon is an ordinary log of the Moon (entry "moon", a large disc, reportable as the Moon);
        /// on top the eclipse gets its logbook line, and being the first eclipse it teaches "Eclipse" (150) with its card
        /// after the judge panel.
        /// </summary>
        [Test]
        public void LoggingTheEclipsedMoon()
        {
            var card = Make("Card").AddComponent<CongratsCard>();
            double t = EclipsedMoonOverTheRoofs();
            var s = At("istanbul_street", t);
            int money = _root.Progress.Money;
            _look.SetAim(s.Moon.Horizontal);
            var entry = _tc.LogNow();
            Assert.IsNotNull(entry, "the eclipsed Moon can be logged");
            Assert.AreEqual("moon", entry.BodyId);
            var o = entry.Observations[0];
            Assert.AreEqual(BodyType.Moon, o.BodyType);
            Assert.AreEqual(VisibleShape.LargeDisc, o.TrueShape);
            Assert.IsNotNull(_tc.LastSighting);
            Assert.IsTrue(_tc.LastSighting.NewWord);
            Assert.IsTrue(_root.Progress.KnownWords.Contains("Eclipse"));
            Assert.AreEqual(money + 150, _root.Progress.Money);
            var ev = _root.Progress.Logbook.Events.Single();
            Assert.AreEqual("Total lunar eclipse", ev.Title);
            StringAssert.StartsWith("Total lunar eclipse  31 Dec 2028  20:", UiText.EventLine(ev, _root.Content, _root.CurrentLocation));
            Assert.IsFalse(card.IsOpen, "the card waits for the judge panel");
            _judge.PickShape(ShapeSeen.Ball);
            _judge.Done();
            Assert.IsTrue(card.IsOpen);
            Assert.AreEqual(EclipseSighting.CardTitle, card.Title);
            Assert.AreEqual("Congrats! You saw an eclipse", card.Title);
            Assert.AreEqual("eclipse", card.ArticleId);
            Assert.IsTrue(SaveGame.FromJson(File.ReadAllText(_save)).Logbook.Events.Count == 1, "saved");

            // Still the Moon: reported as Unknown it is the Moon, and "Eclipse" is never a report answer.
            CollectionAssert.DoesNotContain(UiText.Words(_root.Progress), "Eclipse");
            var res = _root.SubmitReport(new Report { EntryNumber = entry.Number, Word = Report.Unknown });
            Assert.AreEqual(Verdict.NewWord, res.Verdict);
            Assert.AreEqual("Moon", res.NewWord);
        }

        /// <summary>
        /// The word comes once: the first eclipse (the 2027 Sun through the filter) teaches it; logging it again adds
        /// nothing; the next eclipse (the 2028 Moon) adds its own logbook line with no second card or reward.
        /// </summary>
        [Test]
        public void EclipseWordTaughtOnce()
        {
            var card = Make("Card").AddComponent<CongratsCard>();
            var p = _root.Progress;
            p.Owned.Add(TelescopeController.SolarFilterId);
            p.SolarFilterOn = true;
            var street = _root.Content.Location("istanbul_street");
            var e = Solar2027(street);
            var s = At("istanbul_street", e.MaxJdUt);
            _tc.SetMode(TelescopeMode.Eyepiece);
            _tc.SetAim(s.Sun.Horizontal);
            int money = p.Money;
            var entry = _tc.LogNow();
            Assert.IsNotNull(entry, "the filtered Sun logged");
            Assert.AreEqual("sun", entry.BodyId);
            Assert.IsTrue(_tc.LastSighting.NewWord, "first eclipse");
            Assert.AreEqual("Partial solar eclipse", _tc.LastSighting.Entry.Title);
            _judge.Done();
            Assert.IsTrue(card.IsOpen);
            card.Close();
            Assert.AreEqual(money + 150, p.Money);

            // Same eclipse, twenty minutes later: nothing more.
            At("istanbul_street", e.MaxJdUt + 20.0 / 1440.0);
            _tc.SetAim(_root.Snapshot.Sun.Horizontal);
            Assert.IsNotNull(_tc.LogNow());
            Assert.IsNull(_tc.LastSighting);
            _judge.Done();
            Assert.IsFalse(card.IsOpen);

            // Next eclipse: its own line, no second word, card or reward.
            p.SolarFilterOn = false;
            _tc.SetMode(TelescopeMode.NakedEye);
            double t = EclipsedMoonOverTheRoofs();
            s = At("istanbul_street", t);
            _look.SetAim(s.Moon.Horizontal);
            Assert.IsNotNull(_tc.LogNow());
            Assert.IsNotNull(_tc.LastSighting);
            Assert.IsFalse(_tc.LastSighting.NewWord);
            _judge.Done();
            Assert.IsFalse(card.IsOpen, "no second card");
            Assert.AreEqual("Total lunar eclipse logged.", _tc.LastToast);
            Assert.AreEqual(money + 150, p.Money);
            Assert.AreEqual(2, p.Logbook.Events.Count);
            Assert.AreEqual(1, p.KnownWords.Count(w => w == "Eclipse"));
            Assert.IsTrue(ResearchText.Unlocked(p, _root.Content).Any(a => a.Id == "eclipse"), "the encyclopedia explains why");
        }

        /// <summary>Both location scenes give their naked-eye and telescope renderers the corona.</summary>
        [Test]
        public void LocationScenes_HaveTheCorona()
        {
            string guid = AssetDatabase.AssetPathToGUID(MatDir + "Mat_Corona.mat");
            Assert.IsFalse(string.IsNullOrEmpty(guid));
            Assert.AreEqual("StarDiscovery/Corona", Mat("Mat_Corona").shader.name);
            Assert.IsNotNull(Mat("Mat_Corona").GetTexture("_MainTex"), "the NASA photo");
            Assert.Less(Mat("Mat_Corona").renderQueue, TelescopeView.DimmerQueue, "a filter dims the corona away");
            foreach (var scene in new[] { "Assets/Scenes/Loc_istanbul_street.unity", "Assets/Scenes/Loc_alqueva.unity" })
            {
                string text = File.ReadAllText(scene);
                int n = 0, idx = 0;
                while ((idx = text.IndexOf("coronaMaterial: {fileID: 2100000, guid: " + guid, idx, StringComparison.Ordinal)) >= 0) { n++; idx++; }
                Assert.AreEqual(2, n, scene);
            }
        }
    }
}
