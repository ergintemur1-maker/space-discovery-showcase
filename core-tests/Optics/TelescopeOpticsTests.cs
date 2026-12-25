using NUnit.Framework;

namespace StarDiscovery.Core.Tests
{
    public class TelescopeOpticsTests
    {
        private static TelescopeSpec Scope50() => new TelescopeSpec { Id = "scope_50", ApertureMm = 50, FocalLengthMm = 600 };
        private static TelescopeSpec Scope80() => new TelescopeSpec { Id = "scope_80", ApertureMm = 80, FocalLengthMm = 880 };
        private static TelescopeSpec Newt() => new TelescopeSpec { Id = "newt", ApertureMm = 114, FocalLengthMm = 900, Design = OpticalDesign.Newtonian, HasDiagonal = false };

        [Test] public void Orientation_Finder_IsRotated180() { Assert.AreEqual(ImageOrientation.Rotated180, TelescopeOptics.Orientation(Scope50(), true)); Assert.AreEqual(ImageOrientation.Rotated180, TelescopeOptics.Orientation(Newt(), true)); }
        [Test] public void Orientation_RefractorWithDiagonal_IsMirrored() => Assert.AreEqual(ImageOrientation.Mirrored, TelescopeOptics.Orientation(Scope50(), false));
        [Test] public void Orientation_RefractorNoDiagonal_IsRotated180() { var s = Scope50(); s.HasDiagonal = false; Assert.AreEqual(ImageOrientation.Rotated180, TelescopeOptics.Orientation(s, false)); }
        [Test] public void Orientation_Newtonian_IsRotated180() => Assert.AreEqual(ImageOrientation.Rotated180, TelescopeOptics.Orientation(Newt(), false));
        [Test] public void AiryRadius_50mm_Is2p77() => Assert.That(TelescopeOptics.AiryRadiusArcsec(50), Is.EqualTo(2.768).Within(0.01));

        [Test] public void ChromaticIndex_Values()
        {
            Assert.That(TelescopeOptics.ChromaticIndex(Scope50()), Is.EqualTo(6.10).Within(0.02));
            Assert.That(TelescopeOptics.ChromaticIndex(Scope80()), Is.EqualTo(3.49).Within(0.02));
            Assert.IsTrue(double.IsPositiveInfinity(TelescopeOptics.ChromaticIndex(Newt())));
        }

        [Test] public void FringeStrength_Values()
        {
            Assert.That(TelescopeOptics.FringeStrength(Scope50()), Is.EqualTo(0.221).Within(0.01));
            Assert.That(TelescopeOptics.FringeStrength(Scope80()), Is.EqualTo(0.717).Within(0.01));
            Assert.AreEqual(0, TelescopeOptics.FringeStrength(Newt()));
        }

        [Test] public void MaxUseful_50mm_Is100() => Assert.AreEqual(100, TelescopeOptics.MaxUsefulMagnification(50));
        [Test] public void DefocusBlur_FullAt60x_Is240arcsec() => Assert.That(TelescopeOptics.DefocusBlurArcsec(1.0, 60), Is.EqualTo(240.0).Within(1e-9));
        [Test] public void InFocus_Tolerance() { Assert.IsTrue(TelescopeOptics.InFocus(0.08)); Assert.IsTrue(TelescopeOptics.InFocus(-0.05)); Assert.IsFalse(TelescopeOptics.InFocus(0.4)); }
        [Test] public void InitialDefocus_IsGentleButOutOfFocus() { Assert.AreEqual(0.15, TelescopeOptics.InitialDefocus); Assert.IsFalse(TelescopeOptics.InFocus(TelescopeOptics.InitialDefocus)); }

        [Test] public void FocusIsPerScopeAndEyepiece()
        {
            var p = new PlayerProgress();
            p.Focus[TelescopeOptics.FocusKey("scope_50", "ep_25")] = 0;
            double Get(string k) => p.Focus.TryGetValue(k, out var v) ? v : TelescopeOptics.InitialDefocus;
            Assert.AreEqual(0, Get("scope_50:ep_25"));
            Assert.AreEqual(TelescopeOptics.InitialDefocus, Get("scope_50:ep_10"));
            Assert.AreEqual(TelescopeOptics.InitialDefocus, Get("scope_80:ep_25"));
            Assert.AreEqual("scope_50:finder", TelescopeOptics.FocusKey("scope_50", "finder"));
        }

        [Test] public void GetFocus_MissingKeyIsInitialDefocus()
        {
            var p = new PlayerProgress();
            Assert.AreEqual(TelescopeOptics.InitialDefocus, TelescopeOptics.GetFocus(p, "scope_50:ep_25"));
            p.Focus["scope_50:ep_25"] = -0.12;
            Assert.AreEqual(-0.12, TelescopeOptics.GetFocus(p, "scope_50:ep_25"));
            Assert.AreEqual(TelescopeOptics.InitialDefocus, TelescopeOptics.GetFocus(p, "scope_50:ep_10"));
            p.Focus = null;
            Assert.AreEqual(TelescopeOptics.InitialDefocus, TelescopeOptics.GetFocus(p, "scope_50:ep_25"));
        }

        [Test] public void NullFocusInSaveLoadsAsEmpty()
        {
            var o = Newtonsoft.Json.Linq.JObject.Parse(SaveGame.ToJson(new PlayerProgress()));
            o["Focus"] = Newtonsoft.Json.Linq.JValue.CreateNull();
            StringAssert.Contains("\"Focus\": null", o.ToString());
            var back = SaveGame.FromJson(o.ToString());
            Assert.IsNotNull(back.Focus);
            Assert.AreEqual(0, back.Focus.Count);
            Assert.AreEqual(TelescopeOptics.InitialDefocus, TelescopeOptics.GetFocus(back, "scope_50:ep_25"));
        }

        [Test] public void OldSaveLoadsWithDefaultFocus()
        {
            var json = SaveGame.ToJson(new PlayerProgress());
            var o = Newtonsoft.Json.Linq.JObject.Parse(json);
            o.Remove("Focus"); o.Remove("SeenFlipTip");
            var back = SaveGame.FromJson(o.ToString());
            Assert.IsNotNull(back.Focus); Assert.AreEqual(0, back.Focus.Count); Assert.IsFalse(back.SeenFlipTip);
        }
    }
}
