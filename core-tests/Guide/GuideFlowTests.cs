using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace StarDiscovery.Core.Tests
{
    /// <summary>
    /// A small make-believe game for the guide: actions change the save the way the real game does and send the
    /// events the UI will send (state events whenever the state holds). Money follows the real rules: reports pay
    /// through ModeRules.Pay (half in Easy), a wrong report costs nothing, only the shop takes money.
    /// </summary>
    internal sealed class GuideWorld
    {
        public enum Act
        {
            AimMoon, OpenScope, Focus, Log, OpenLogbook, ReportMoon, AimPlanet, NextNight, ReportPlanet, BuyFilter,
            GoDaytime, FilterOn, AimSun, ReportSun, OpenChart, AimStar, NameStar, SaveSpot, WrongReport, EarnMoney, BuyOther,
        }

        public readonly PlayerProgress P;
        private string _aim;
        private bool _scope, _day;
        public int Actions;

        public GuideWorld(PlayerProgress p = null, GameMode mode = GameMode.Normal)
        {
            P = p ?? new PlayerProgress { JdUt = 2461390.25, Money = 0, Mode = mode };
        }

        public void Do(Act a)
        {
            Actions++;
            foreach (var e in Effects(a)) GuideFlow.Advance(P, e);
            GuideFlow.Refresh(P); // the UI refreshes after anything that changes the save
        }

        private LogEntry Entry(string id) => P.Logbook.Entries.Find(x => x.BodyId == id);

        private IEnumerable<GuideEvent> Effects(Act a)
        {
            switch (a)
            {
                case Act.AimMoon: _aim = "moon"; yield return GuideEvent.AimedAtMoon; break;
                case Act.OpenScope: _scope = true; yield return GuideEvent.TelescopeOpened; break;
                case Act.Focus:
                    if (!_scope) yield break;
                    P.Focus["scope_50:ep_25"] = 0.0;
                    yield return GuideEvent.InFocus;
                    break;
                case Act.Log:
                {
                    if (_aim == null) yield break;
                    var e = Entry(_aim);
                    bool again = _aim.StartsWith("planet:") && e != null && e.Observations.Any(o => P.JdUt - o.JdUt >= 20.0 / 24.0);
                    // the planet moves 0.5 degrees a day among the stars
                    P.Logbook.Log(_aim, new Observation { JdUt = P.JdUt, TruePosition = new Equatorial(100 + 0.5 * (P.JdUt - 2461390), 10) });
                    yield return GuideEvent.Logged;
                    if (again) yield return GuideEvent.LoggedPlanetAgain;
                    break;
                }
                case Act.OpenLogbook: yield return GuideEvent.LogbookOpened; break;
                case Act.ReportMoon:
                    if (Entry("moon") == null || P.KnownWords.Contains("Moon")) yield break;
                    P.KnownWords.Add("Moon"); P.Discovered.Add("moon"); ModeRules.Pay(P, 50, "moon");
                    yield return GuideEvent.ReportedMoon;
                    break;
                case Act.AimPlanet: _aim = "planet:jupiter"; yield return GuideEvent.AimedAtPlanet; break;
                case Act.NextNight: P.JdUt += 1.0; _day = false; yield return GuideEvent.NextNight; break;
                case Act.ReportPlanet:
                {
                    var e = Entry("planet:jupiter");
                    // Easy skips the proof: one log is enough
                    if (e == null || (P.Mode != GameMode.Easy && Logbook.Moved(e) != MovedClue.Yes) || P.KnownWords.Contains("Planet")) yield break;
                    P.KnownWords.Add("Planet"); ModeRules.Pay(P, 150, "planet:jupiter");
                    yield return GuideEvent.ReportedPlanet;
                    break;
                }
                case Act.BuyFilter:
                    if (P.Owned.Contains("solar_filter") || P.Money < 120) yield break;
                    P.Money -= 120; P.Owned.Add("solar_filter");
                    yield return GuideEvent.BoughtFilter;
                    break;
                case Act.GoDaytime: _day = true; P.JdUt += 0.5; yield return GuideEvent.Daytime; break;
                case Act.FilterOn:
                    if (!P.Owned.Contains("solar_filter")) yield break;
                    P.SolarFilterOn = true;
                    yield return GuideEvent.FilterOn;
                    break;
                case Act.AimSun:
                    if (!_day || !P.SolarFilterOn) yield break;
                    _aim = "sun";
                    yield return GuideEvent.AimedAtSun;
                    break;
                case Act.ReportSun:
                    if (Entry("sun") == null || P.Discovered.Contains("sun")) yield break;
                    P.KnownWords.Add("Star"); P.Discovered.Add("sun"); ModeRules.Pay(P, 100, "sun");
                    yield return GuideEvent.ReportedSun;
                    break;
                case Act.OpenChart: yield return GuideEvent.ChartOpened; break;
                case Act.AimStar: _aim = "hr:2491"; break;
                case Act.NameStar:
                {
                    var e = Entry("hr:2491");
                    if (e == null || e.LearnedNames.Contains("Sirius")) yield break; // already named: nothing new to hear
                    e.LearnedNames.Add("Sirius");
                    yield return GuideEvent.NamedStar;
                    break;
                }
                case Act.SaveSpot:
                    if (!_scope || !SavedSpots.Add(P.SavedSpots, new SavedSpot { Name = "Spot" })) yield break; // full: nothing saved
                    yield return GuideEvent.SavedSpot;
                    break;
                case Act.WrongReport: break; // a miss uses a try, never money
                case Act.EarnMoney: ModeRules.Pay(P, 50, "hr:1713"); break; // names and reports another star
                case Act.BuyOther: if (P.Money >= 20) P.Money -= 20; break; // something else from the shop
            }
        }

        /// <summary>What a player who reads the guide's line does.</summary>
        public Act[] Follow(int step)
        {
            switch (step)
            {
                case GuideFlow.FindMoon: return new[] { Act.AimMoon };
                case GuideFlow.OpenScope: return new[] { Act.OpenScope };
                case GuideFlow.Focus: return new[] { Act.Focus };
                case GuideFlow.LogMoon: return new[] { Act.AimMoon, Act.Log };
                case GuideFlow.ReportMoon: return new[] { Act.OpenLogbook, Act.ReportMoon };
                case GuideFlow.LogPlanet: return new[] { Act.AimPlanet, Act.Log };
                case GuideFlow.NextNightStep: return new[] { Act.NextNight };
                case GuideFlow.LogPlanetAgain: return new[] { Act.AimPlanet, Act.Log };
                case GuideFlow.ReportPlanet: return new[] { Act.OpenLogbook, Act.ReportPlanet };
                case GuideFlow.BuyFilter: return P.Money < GuideFlow.FilterPrice ? new[] { Act.EarnMoney, Act.BuyFilter } : new[] { Act.BuyFilter };
                case GuideFlow.LookAtSun: return new[] { Act.GoDaytime, Act.FilterOn, Act.AimSun };
                case GuideFlow.LogSun: return new[] { Act.AimSun, Act.Log };
                case GuideFlow.ReportSun: return new[] { Act.ReportSun };
                case GuideFlow.NameStar: return new[] { Act.AimStar, Act.Log, Act.OpenChart, Act.NameStar };
                case GuideFlow.SaveSpot: return new[] { Act.OpenScope, Act.SaveSpot };
                default: return new Act[0];
            }
        }

        /// <summary>Follows the guide until it ends; false when it does not end within maxActions.</summary>
        public bool FollowToEnd(int maxActions = 200)
        {
            int start = Actions;
            while (!P.GuideDone)
            {
                if (Actions - start > maxActions) return false;
                Assert.IsNotNull(GuideFlow.Line(P.GuideStep), "step " + P.GuideStep + " has a line");
                foreach (var a in Follow(P.GuideStep)) Do(a);
            }
            return P.GuideStep == GuideFlow.DoneStep;
        }

        public static readonly Act[] Realistic =
        {
            Act.AimMoon, Act.OpenScope, Act.Focus, Act.Log, Act.OpenLogbook, Act.ReportMoon,
            Act.AimPlanet, Act.Log, Act.NextNight, Act.AimPlanet, Act.Log, Act.OpenLogbook, Act.ReportPlanet,
            Act.BuyFilter, Act.GoDaytime, Act.FilterOn, Act.AimSun, Act.Log, Act.ReportSun,
            Act.AimStar, Act.Log, Act.OpenChart, Act.NameStar, Act.SaveSpot,
        };
    }

    public class GuideFlowTests
    {
        private static ContentDb Db() => ContentDb.FromJson(File.ReadAllText(Path.Combine(TestPaths.DataDir, "content.json")));

        [Test]
        public void GuideLinesExact()
        {
            var c = new GuideContext { Money = 200 };
            Assert.AreEqual("Look up. Find the Moon.", GuideFlow.Line(GuideFlow.FindMoon, c));
            Assert.AreEqual("Walk up to the telescope. Press T.", GuideFlow.Line(GuideFlow.OpenScope, c));
            Assert.AreEqual("Scroll until it's sharp.", GuideFlow.Line(GuideFlow.Focus, c));
            Assert.AreEqual("Press L to write down what you see.", GuideFlow.Line(GuideFlow.LogMoon, c));
            Assert.AreEqual("Open your logbook (B). Report it.", GuideFlow.Line(GuideFlow.ReportMoon, c));
            Assert.AreEqual("This bright star is different. Log it.", GuideFlow.Line(GuideFlow.LogPlanet, c));
            Assert.AreEqual("Skip to the next night.", GuideFlow.Line(GuideFlow.NextNightStep, c));
            Assert.AreEqual("Find it again. Log it.", GuideFlow.Line(GuideFlow.LogPlanetAgain, c));
            Assert.AreEqual("Report it.", GuideFlow.Line(GuideFlow.ReportPlanet, c));
            Assert.AreEqual("You have $200. Buy the solar filter.", GuideFlow.Line(GuideFlow.BuyFilter, c));
            Assert.AreEqual("Skip to daytime. Filter on (G). Look at the Sun.", GuideFlow.Line(GuideFlow.LookAtSun, c));
            Assert.AreEqual("Press L to write down what you see.", GuideFlow.Line(GuideFlow.LogSun, c));
            Assert.AreEqual("Report it.", GuideFlow.Line(GuideFlow.ReportSun, c));
            Assert.AreEqual("Find Sirius. Log it.", GuideFlow.Line(GuideFlow.NameStar, c));
            Assert.AreEqual("Open the star chart. Name Sirius.", GuideFlow.Line(GuideFlow.NameStar, new GuideContext { StarLogged = true }));
            Assert.AreEqual("Open the star chart. Name Vega.", GuideFlow.Line(GuideFlow.NameStar, new GuideContext { StarLogged = true, StarName = "Vega" }));
            Assert.AreEqual("Save this spot.", GuideFlow.Line(GuideFlow.SaveSpot, c));
            Assert.AreEqual("You're on your own now. Good skies.", GuideFlow.Line(GuideFlow.DoneStep, c));
            Assert.IsNull(GuideFlow.Line(GuideFlow.DoneStep + 1, c));
            Assert.IsNull(GuideFlow.Line(-1, c));

            // the target is not up: the line becomes the skip that brings it up
            var down = new GuideContext { TargetUp = false, Money = 5 };
            Assert.AreEqual("The Moon is down. Wait until moonrise.", GuideFlow.Line(GuideFlow.FindMoon, down));
            Assert.AreEqual("The Moon is down. Wait until moonrise.", GuideFlow.Line(GuideFlow.LogMoon, down));
            Assert.AreEqual("Skip to tonight.", GuideFlow.Line(GuideFlow.LogPlanet, down));
            Assert.AreEqual("Skip to tonight.", GuideFlow.Line(GuideFlow.LogPlanetAgain, down));
            Assert.AreEqual("Skip to daytime. Filter on (G). Look at the Sun.", GuideFlow.Line(GuideFlow.LogSun, down));
            Assert.AreEqual("Skip to tonight.", GuideFlow.Line(GuideFlow.NameStar, down));
            Assert.AreEqual("Open the star chart. Name Sirius.", GuideFlow.Line(GuideFlow.NameStar, new GuideContext { TargetUp = false, StarLogged = true }),
                "a logged star is named on the chart, up or not");
            Assert.AreEqual("Walk up to the telescope. Press T.", GuideFlow.Line(GuideFlow.OpenScope, down));

            for (int s = 0; s <= GuideFlow.DoneStep; s++)
                foreach (var ctx in new[] { c, down, null })
                {
                    var line = GuideFlow.Line(s, ctx);
                    Assert.IsNotNull(line, "step " + s);
                    Assert.LessOrEqual(line.Split(' ').Length, 10, line);
                }
        }

        /// <summary>The Moon above the roofs but too faint (a daytime crescent): the next night, not moonrise.</summary>
        [Test]
        public void MoonAboveRoofsButFaint_SkipsToTonight()
        {
            var faint = new GuideContext { TargetUp = false, AboveRoofs = true };
            Assert.AreEqual("Skip to tonight.", GuideFlow.Line(GuideFlow.FindMoon, faint));
            Assert.AreEqual("Skip to tonight.", GuideFlow.Line(GuideFlow.LogMoon, faint));
            Assert.AreEqual("Look up. Find the Moon.", GuideFlow.Line(GuideFlow.FindMoon, new GuideContext { AboveRoofs = true }));
        }

        /// <summary>Live sky cannot skip time: no line asks for a skip there.</summary>
        [Test]
        public void LiveLines_NoSkips()
        {
            Assert.AreEqual("It's not up now. Try later.", GuideFlow.ForLive("Skip to tonight.", false));
            Assert.AreEqual("It's not up now. Try later.", GuideFlow.ForLive("The Moon is down. Wait until moonrise.", false));
            Assert.AreEqual("Come back tomorrow night.", GuideFlow.ForLive("Skip to the next night.", true));
            Assert.AreEqual("Filter on (G). Look at the Sun.", GuideFlow.ForLive(GuideFlow.LookAtSunLine, true));
            Assert.AreEqual("Come back by day.", GuideFlow.ForLive(GuideFlow.LookAtSunLine, false));
            Assert.AreEqual("Find it again. Log it.", GuideFlow.ForLive("Find it again. Log it.", true));
            Assert.IsNull(GuideFlow.ForLive(null, true));
            var c = new GuideContext { Money = 300 };
            var down = new GuideContext { TargetUp = false };
            for (int s = 0; s <= GuideFlow.DoneStep; s++)
                foreach (var ctx in new[] { c, down })
                    foreach (bool up in new[] { true, false })
                    {
                        string line = GuideFlow.ForLive(GuideFlow.Line(s, ctx), up);
                        StringAssert.DoesNotContain("Skip", line);
                        StringAssert.DoesNotContain("Wait until", line);
                        Assert.LessOrEqual(line.Split(' ').Length, 10, line);
                    }
        }

        /// <summary>
        /// Live sky, the Sun step: the Sun above the horizon but behind the roofs is "not up now", never "Come back by
        /// day." in daylight. The planet that rises later is "not up now" too (no Wait until there).
        /// </summary>
        [Test]
        public void LiveSun_BehindRoofsInDaylight_IsNotUp()
        {
            Assert.AreEqual("It's not up now. Try later.", GuideFlow.ForLive(GuideFlow.LookAtSunLine, false, true));
            Assert.AreEqual("Come back by day.", GuideFlow.ForLive(GuideFlow.LookAtSunLine, false, false));
            Assert.AreEqual("Filter on (G). Look at the Sun.", GuideFlow.ForLive(GuideFlow.LookAtSunLine, true, true));
            Assert.AreEqual("It rises later. Wait until it rises.", GuideFlow.RisesLaterLine);
            Assert.AreEqual("It's not up now. Try later.", GuideFlow.ForLive(GuideFlow.RisesLaterLine, false));
        }

        /// <summary>The report step names its own body: the Moon, the planet that moved (none yet: null), the Sun.</summary>
        [Test]
        public void ReportBody_IsTheStepsOwn()
        {
            var p = new PlayerProgress { JdUt = 2461390.25 };
            p.GuideStep = GuideFlow.ReportMoon;
            Assert.AreEqual("moon", GuideFlow.ReportBody(p));
            p.GuideStep = GuideFlow.ReportSun;
            Assert.AreEqual("sun", GuideFlow.ReportBody(p));
            p.GuideStep = GuideFlow.LogPlanet;
            Assert.IsNull(GuideFlow.ReportBody(p));

            // a slow planet logged twice (it did not move), then a mover logged twice (it moved)
            p.GuideStep = GuideFlow.ReportPlanet;
            p.Logbook.Log("planet:jupiter", new Observation { JdUt = 2461390.25, TruePosition = new Equatorial(100, 10) });
            p.Logbook.Log("planet:jupiter", new Observation { JdUt = 2461391.25, TruePosition = new Equatorial(100.01, 10) });
            Assert.AreEqual(MovedClue.No, Logbook.Moved(p.Logbook.Entries[0]));
            Assert.IsNull(GuideFlow.MovedPlanet(p));
            Assert.IsNull(GuideFlow.ReportBody(p), "nothing moved yet: nothing to report");
            p.Logbook.Log("planet:mars", new Observation { JdUt = 2461391.30, TruePosition = new Equatorial(150, 10) });
            Assert.IsNull(GuideFlow.ReportBody(p));
            p.Logbook.Log("planet:mars", new Observation { JdUt = 2461392.30, TruePosition = new Equatorial(150.6, 10) });
            Assert.AreEqual("planet:mars", GuideFlow.MovedPlanet(p));
            Assert.AreEqual("planet:mars", GuideFlow.ReportBody(p));
            p.GuideDone = true;
            Assert.IsNull(GuideFlow.ReportBody(p));
        }

        [Test]
        public void Next_OnlyTheStepsOwnEventMovesIt()
        {
            Assert.AreEqual(GuideFlow.FindMoon, GuideFlow.Next(GuideFlow.FindMoon, GuideEvent.Logged));
            Assert.AreEqual(GuideFlow.OpenScope, GuideFlow.Next(GuideFlow.FindMoon, GuideEvent.AimedAtMoon));
            Assert.AreEqual(GuideFlow.LookAtSun, GuideFlow.Next(GuideFlow.LookAtSun, GuideEvent.Daytime), "hint events never gate");
            Assert.AreEqual(GuideFlow.LookAtSun, GuideFlow.Next(GuideFlow.LookAtSun, GuideEvent.FilterOn));
            Assert.AreEqual(GuideFlow.LogSun, GuideFlow.Next(GuideFlow.LookAtSun, GuideEvent.AimedAtSun));
            Assert.AreEqual(GuideFlow.DoneStep, GuideFlow.Next(GuideFlow.SaveSpot, GuideEvent.SavedSpot));
            foreach (GuideEvent e in Enum.GetValues(typeof(GuideEvent)))
                Assert.AreEqual(GuideFlow.DoneStep, GuideFlow.Next(GuideFlow.DoneStep, e));

            // every step 0..SaveSpot has exactly one way on among the gate events, so the realistic order walks it
            var p = new GuideWorld();
            foreach (var a in GuideWorld.Realistic) p.Do(a);
            Assert.IsTrue(p.P.GuideDone);
            Assert.AreEqual(GuideFlow.DoneStep, p.P.GuideStep);
        }

        [Test]
        public void GuideWalksTheRealisticOrderStepByStep()
        {
            var w = new GuideWorld();
            var seen = new List<int> { w.P.GuideStep };
            foreach (var a in GuideWorld.Realistic)
            {
                w.Do(a);
                if (seen[seen.Count - 1] != w.P.GuideStep) seen.Add(w.P.GuideStep);
            }
            CollectionAssert.AreEqual(Enumerable.Range(0, GuideFlow.DoneStep + 1).ToList(), seen, "every step shown, in order");
        }

        /// <summary>
        /// Whatever order a player does things in (every permutation of eight early actions, then thousands of random
        /// orders of the whole first-nights sequence, with stray wrong reports), following the guide from there always
        /// reaches the end.
        /// </summary>
        [TestCase(GameMode.Normal)]
        [TestCase(GameMode.Easy)]
        [TestCase(GameMode.Hard)]
        public void GuideNeverStuck(GameMode mode)
        {
            var acts = new[]
            {
                GuideWorld.Act.AimMoon, GuideWorld.Act.OpenScope, GuideWorld.Act.Focus, GuideWorld.Act.Log,
                GuideWorld.Act.ReportMoon, GuideWorld.Act.AimPlanet, GuideWorld.Act.NextNight, GuideWorld.Act.SaveSpot,
            };
            int runs = 0;
            foreach (var perm in Permutations(acts))
            {
                var w = new GuideWorld(mode: mode);
                foreach (var a in perm) w.Do(a);
                Assert.IsTrue(w.FollowToEnd(), "stuck at step " + w.P.GuideStep + " after " + string.Join(",", perm));
                runs++;
            }
            Assert.AreEqual(40320, runs);

            var rng = new Random(20261125);
            var all = Enum.GetValues(typeof(GuideWorld.Act)).Cast<GuideWorld.Act>().ToArray();
            for (int i = 0; i < 3000; i++)
            {
                var seq = GuideWorld.Realistic.OrderBy(_ => rng.Next()).ToList();
                // and some random extra actions (wrong reports, daytime, the chart...) anywhere
                for (int k = rng.Next(6); k > 0; k--) seq.Insert(rng.Next(seq.Count + 1), all[rng.Next(all.Length)]);
                if (i % 3 == 0) // a low-money world: shop buys drain what the reports paid (and wrong reports, which cost nothing)
                    for (int k = 4 + rng.Next(8); k > 0; k--)
                        seq.Insert(rng.Next(seq.Count + 1), k % 2 == 0 ? GuideWorld.Act.BuyOther : GuideWorld.Act.WrongReport);
                var w = new GuideWorld(mode: mode);
                int cut = rng.Next(seq.Count + 1); // stop doing things on their own at any point
                foreach (var a in seq.Take(cut)) w.Do(a);
                Assert.IsTrue(w.FollowToEnd(), "stuck at step " + w.P.GuideStep + " after " + string.Join(",", seq.Take(cut)));
            }

            // other shop buys spent the money before the filter: chart and spot first, then back for the filter and the Sun
            var poor = new GuideWorld(mode: mode);
            foreach (var a in GuideWorld.Realistic.TakeWhile(a => a != GuideWorld.Act.BuyFilter)) poor.Do(a);
            for (int k = 0; k < 5; k++) poor.Do(GuideWorld.Act.BuyOther);
            Assert.IsTrue(poor.FollowToEnd(), "stuck at step " + poor.P.GuideStep + " with " + poor.P.Money);
            Assert.IsTrue(poor.P.Owned.Contains("solar_filter"));
            Assert.IsTrue(poor.P.Discovered.Contains("sun"), "the Sun is never skipped");

            // replays: of a finished save (from any point), and with the spot list full
            for (int i = 0; i < 500; i++)
            {
                var w = new GuideWorld(mode: mode);
                foreach (var a in GuideWorld.Realistic) w.Do(a);
                if (i % 2 == 1) while (w.P.SavedSpots.Count < SavedSpots.Max) w.P.SavedSpots.Add(new SavedSpot { Name = "s" + w.P.SavedSpots.Count });
                GuideFlow.Replay(w.P);
                var seq = GuideWorld.Realistic.OrderBy(_ => rng.Next()).Take(rng.Next(GuideWorld.Realistic.Length + 1)).ToList();
                foreach (var a in seq) w.Do(a);
                Assert.IsTrue(w.FollowToEnd(), "replay stuck at step " + w.P.GuideStep + " after " + string.Join(",", seq));
                Assert.IsFalse(w.P.GuideReplay);
            }
        }

        private static IEnumerable<T[]> Permutations<T>(T[] items)
        {
            var a = (T[])items.Clone();
            var c = new int[a.Length];
            yield return (T[])a.Clone();
            int i = 0;
            while (i < a.Length)
            {
                if (c[i] < i)
                {
                    int j = i % 2 == 0 ? 0 : c[i];
                    (a[j], a[i]) = (a[i], a[j]);
                    yield return (T[])a.Clone();
                    c[i]++;
                    i = 0;
                }
                else { c[i] = 0; i++; }
            }
        }

        [Test]
        public void CatchUp_SkipsWhatTheSaveShowsDone()
        {
            var p = new PlayerProgress { JdUt = 2461390.25 };
            Assert.AreEqual(GuideFlow.FindMoon, GuideFlow.CatchUp(GuideFlow.FindMoon, p), "a new game starts at the start");
            Assert.AreEqual(GuideFlow.OpenScope, GuideFlow.CatchUp(GuideFlow.OpenScope, p));

            p.Focus["scope_50:ep_25"] = 0.01;
            Assert.AreEqual(GuideFlow.FindMoon, GuideFlow.CatchUp(GuideFlow.FindMoon, p), "focus done does not skip finding the Moon");
            Assert.AreEqual(GuideFlow.LogMoon, GuideFlow.CatchUp(GuideFlow.Focus, p), "already sharp");

            p.Logbook.Log("moon", new Observation { JdUt = p.JdUt });
            Assert.AreEqual(GuideFlow.ReportMoon, GuideFlow.CatchUp(GuideFlow.FindMoon, p), "the Moon already logged");

            p.KnownWords.Add("Moon"); p.Discovered.Add("moon");
            Assert.AreEqual(GuideFlow.LogPlanet, GuideFlow.CatchUp(GuideFlow.FindMoon, p));

            p.Logbook.Log("planet:venus", new Observation { JdUt = p.JdUt, TruePosition = new Equatorial(10, 0) });
            Assert.AreEqual(GuideFlow.NextNightStep, GuideFlow.CatchUp(GuideFlow.FindMoon, p));
            p.JdUt += 1.0; // the next night came (any way: Next night, Wait until, the Almanac)
            Assert.AreEqual(GuideFlow.LogPlanetAgain, GuideFlow.CatchUp(GuideFlow.FindMoon, p));
            p.Logbook.Log("planet:venus", new Observation { JdUt = p.JdUt, TruePosition = new Equatorial(11, 0) });
            Assert.AreEqual(GuideFlow.ReportPlanet, GuideFlow.CatchUp(GuideFlow.FindMoon, p));
            Assert.AreEqual("planet:venus", GuideFlow.PlanetToFind(p));

            p.KnownWords.Add("Planet"); p.Money = 200;
            Assert.AreEqual(GuideFlow.BuyFilter, GuideFlow.CatchUp(GuideFlow.FindMoon, p));
            p.Owned.Add("solar_filter");
            Assert.AreEqual(GuideFlow.LookAtSun, GuideFlow.CatchUp(GuideFlow.FindMoon, p));
            p.Logbook.Log("sun", new Observation { JdUt = p.JdUt });
            Assert.AreEqual(GuideFlow.ReportSun, GuideFlow.CatchUp(GuideFlow.FindMoon, p));
            p.Discovered.Add("sun");
            Assert.AreEqual(GuideFlow.NameStar, GuideFlow.CatchUp(GuideFlow.FindMoon, p));
            p.Logbook.Log("hr:7001", new Observation { JdUt = p.JdUt }).LearnedNames.Add("Vega"); // any named star counts
            Assert.AreEqual(GuideFlow.SaveSpot, GuideFlow.CatchUp(GuideFlow.FindMoon, p));
            p.SavedSpots.Add(new SavedSpot { Name = "x" });
            Assert.AreEqual(GuideFlow.DoneStep, GuideFlow.CatchUp(GuideFlow.FindMoon, p));
        }

        [Test]
        public void CatchUp_ReportWithNothingLoggedGoesBackToLogIt()
        {
            var p = new PlayerProgress { JdUt = 2461390.25 };
            // the player pressed L on a star while the guide asked for the Moon
            p.Logbook.Log("hr:2491", new Observation { JdUt = p.JdUt });
            Assert.AreEqual(GuideFlow.LogMoon, GuideFlow.CatchUp(GuideFlow.Next(GuideFlow.LogMoon, GuideEvent.Logged), p));
            Assert.AreEqual(GuideFlow.LogPlanet, GuideFlow.CatchUp(GuideFlow.Next(GuideFlow.LogPlanet, GuideEvent.Logged), p));
            Assert.AreEqual(GuideFlow.LogPlanet, GuideFlow.CatchUp(GuideFlow.ReportPlanet, p));
            Assert.AreEqual(GuideFlow.LogSun, GuideFlow.CatchUp(GuideFlow.Next(GuideFlow.LogSun, GuideEvent.Logged), p));

            // a planet logged once only: report waits for the next night
            p.Logbook.Log("planet:mars", new Observation { JdUt = p.JdUt });
            Assert.AreEqual(GuideFlow.NextNightStep, GuideFlow.CatchUp(GuideFlow.ReportPlanet, p));
        }

        [Test]
        public void CatchUp_FilterOutOfReach_ChartFirstThenBackForTheSun()
        {
            var w = new GuideWorld();
            foreach (var a in GuideWorld.Realistic.TakeWhile(a => a != GuideWorld.Act.BuyFilter)) w.Do(a);
            Assert.AreEqual(GuideFlow.BuyFilter, w.P.GuideStep);
            for (int k = 0; k < 5; k++) w.Do(GuideWorld.Act.WrongReport);
            Assert.AreEqual(200, w.P.Money, "wrong reports cost nothing");
            for (int k = 0; k < 5; k++) w.Do(GuideWorld.Act.BuyOther);
            Assert.AreEqual(100, w.P.Money);
            Assert.AreEqual(GuideFlow.NameStar, w.P.GuideStep, "short of money: the star chart first");

            foreach (var a in new[] { GuideWorld.Act.AimStar, GuideWorld.Act.Log, GuideWorld.Act.OpenChart, GuideWorld.Act.NameStar })
                w.Do(a);
            Assert.AreEqual(GuideFlow.SaveSpot, w.P.GuideStep);
            w.Do(GuideWorld.Act.SaveSpot);
            Assert.AreEqual(GuideFlow.BuyFilter, w.P.GuideStep, "then back to the filter, not the end");
            Assert.IsFalse(w.P.GuideDone);
            Assert.IsFalse(GuideFlow.Refresh(w.P), "still short: the buy line waits");
            Assert.AreEqual("You have $100. Buy the solar filter.", GuideFlow.Line(w.P.GuideStep, new GuideContext { Money = w.P.Money }));

            w.Do(GuideWorld.Act.EarnMoney);
            w.Do(GuideWorld.Act.BuyFilter);
            Assert.AreEqual(GuideFlow.LookAtSun, w.P.GuideStep);
            foreach (var a in new[] { GuideWorld.Act.GoDaytime, GuideWorld.Act.FilterOn, GuideWorld.Act.AimSun, GuideWorld.Act.Log })
                w.Do(a);
            Assert.AreEqual(GuideFlow.ReportSun, w.P.GuideStep);
            w.Do(GuideWorld.Act.ReportSun);
            Assert.AreEqual(GuideFlow.DoneStep, w.P.GuideStep, "chart and spot already done: the guide ends");
            Assert.IsTrue(w.P.GuideDone);

            // in CatchUp terms
            var p = new PlayerProgress { JdUt = 2461390.25, Money = GuideFlow.FilterPrice - 1 };
            Assert.AreEqual(GuideFlow.NameStar, GuideFlow.CatchUp(GuideFlow.BuyFilter, p));
            Assert.AreEqual(GuideFlow.NameStar, GuideFlow.CatchUp(GuideFlow.DoneStep, p), "never done without the Sun");
            p.Logbook.Log("hr:2491", new Observation { JdUt = p.JdUt }).LearnedNames.Add("Sirius");
            p.SavedSpots.Add(new SavedSpot { Name = "x" });
            Assert.AreEqual(GuideFlow.BuyFilter, GuideFlow.CatchUp(GuideFlow.DoneStep, p), "chart done: waits at the filter");
            Assert.AreEqual(GuideFlow.BuyFilter, GuideFlow.CatchUp(GuideFlow.NameStar, p));
            p.Money = GuideFlow.FilterPrice;
            Assert.AreEqual(GuideFlow.BuyFilter, GuideFlow.CatchUp(GuideFlow.BuyFilter, p));
        }

        [Test]
        public void CatchUpFromOldSave()
        {
            // finished the old tutorial: the guide is done
            var done = Load(Old(new PlayerProgress { TutorialStep = 6 }));
            Assert.IsTrue(done.GuideDone);
            Assert.AreEqual(GuideFlow.DoneStep, done.GuideStep);
            Assert.IsNotNull(done.SavedSpots);
            Assert.AreEqual(0, done.SavedSpots.Count);
            Assert.IsFalse(GuideFlow.Advance(done, GuideEvent.AimedAtMoon));

            // half-way through the old tutorial: the guide starts and catches up on what the save shows
            var mid = new PlayerProgress { TutorialStep = 2, JdUt = 2461390.25 };
            mid.Logbook.Log("moon", new Observation { JdUt = mid.JdUt });
            var m = Load(Old(mid));
            Assert.IsFalse(m.GuideDone);
            Assert.AreEqual(GuideFlow.FindMoon, m.GuideStep);
            Assert.IsTrue(GuideFlow.Refresh(m));
            Assert.AreEqual(GuideFlow.ReportMoon, m.GuideStep);

            // old tutorial at its last line, Moon found, planets and filter too
            var late = new PlayerProgress { TutorialStep = 5, JdUt = 2461390.25, Money = 30 };
            late.KnownWords.Add("Moon"); late.Discovered.Add("moon"); late.KnownWords.Add("Planet"); late.Owned.Add("solar_filter");
            var l = Load(Old(late));
            GuideFlow.Refresh(l);
            Assert.AreEqual(GuideFlow.LookAtSun, l.GuideStep);

            // a save made with the guide keeps its own step, whatever the old field says
            var now = new PlayerProgress { TutorialStep = 6, GuideStep = GuideFlow.Focus };
            var n = SaveGame.FromJson(SaveGame.ToJson(now));
            Assert.AreEqual(GuideFlow.Focus, n.GuideStep);
            Assert.IsFalse(n.GuideDone);

            // "SavedSpots": null
            var o = JObject.Parse(SaveGame.ToJson(new PlayerProgress()));
            o["SavedSpots"] = null;
            Assert.IsNotNull(SaveGame.FromJson(o.ToString()).SavedSpots);
        }

        private static string Old(PlayerProgress p)
        {
            var o = JObject.Parse(SaveGame.ToJson(p));
            foreach (var k in new[] { "GuideStep", "GuideDone", "GuideReplay", "GuideFacts", "SavedSpots" }) o.Remove(k);
            Assert.IsFalse(o.ToString().Contains("Guide"));
            return o.ToString();
        }

        private static PlayerProgress Load(string json) => SaveGame.FromJson(json);

        [Test]
        public void SaveRoundTrip_GuideAndSpots()
        {
            var p = new PlayerProgress { GuideStep = GuideFlow.NameStar, GuideReplay = true };
            p.SavedSpots.Add(new SavedSpot { Name = "Near Sirius", Kind = SpotKind.Sky, RaDeg = 101.3, DecDeg = -16.7, SavedJdUt = 2461390.5, LocationId = "istanbul_street" });
            p.SavedSpots.Add(new SavedSpot { Name = "Toward the east", Kind = SpotKind.Landmark, AltDeg = 3, AzDeg = 90, BodyIdAtSave = null });
            var q = SaveGame.FromJson(SaveGame.ToJson(p));
            Assert.AreEqual(GuideFlow.NameStar, q.GuideStep);
            Assert.IsTrue(q.GuideReplay);
            Assert.AreEqual(2, q.SavedSpots.Count);
            Assert.AreEqual(SpotKind.Landmark, q.SavedSpots[1].Kind);
            Assert.AreEqual(-16.7, q.SavedSpots[0].DecDeg, 1e-12);
            Assert.AreEqual("istanbul_street", q.SavedSpots[0].LocationId);
            StringAssert.Contains("\"Kind\": \"Landmark\"", SaveGame.ToJson(p), "enum saved by name");
        }

        [Test]
        public void SkipAndReplay()
        {
            var w = new GuideWorld();
            foreach (var a in GuideWorld.Realistic) w.Do(a);
            Assert.IsTrue(w.P.GuideDone);

            GuideFlow.Replay(w.P);
            Assert.IsFalse(w.P.GuideDone);
            Assert.AreEqual(GuideFlow.FindMoon, w.P.GuideStep);
            Assert.IsFalse(GuideFlow.Refresh(w.P), "a replay shows the first step even though it was done");
            w.Do(GuideWorld.Act.AimMoon); w.Do(GuideWorld.Act.OpenScope); w.Do(GuideWorld.Act.Focus);
            Assert.AreEqual(GuideFlow.LogMoon, w.P.GuideStep);
            w.Do(GuideWorld.Act.AimMoon); w.Do(GuideWorld.Act.Log);
            Assert.AreEqual(GuideFlow.LogPlanet, w.P.GuideStep, "the Moon's word is known: its report is skipped");
            w.Do(GuideWorld.Act.AimPlanet); w.Do(GuideWorld.Act.Log);
            Assert.AreEqual(GuideFlow.NextNightStep, w.P.GuideStep, "the replay waits for the next night again");
            Assert.IsTrue(w.FollowToEnd());
            Assert.IsFalse(w.P.GuideReplay);

            GuideFlow.Skip(w.P);
            Assert.IsTrue(w.P.GuideDone);
            Assert.AreEqual(GuideFlow.DoneStep, w.P.GuideStep);
            Assert.IsFalse(GuideFlow.Advance(w.P, GuideEvent.AimedAtMoon));

            var fresh = new GuideWorld();
            GuideFlow.Skip(fresh.P);
            Assert.IsTrue(fresh.P.GuideDone, "skip works from the first step");
        }

        [Test]
        public void ContentMatchesTheGuide()
        {
            var c = Db();
            Assert.AreEqual(GuideFlow.FilterPrice, c.Item(GuideFlow.FilterItemId).Price);
            Assert.IsNotNull(c.Item(Goals.Scope80Id));
            Assert.IsNotNull(c.Location(Goals.DarkSkyLocationId));
            Assert.IsTrue(c.Item("office_alqueva").Grants.Contains("location:" + Goals.DarkSkyLocationId));
            Assert.IsNotNull(c.Curated("hr:2491"));
            Assert.AreEqual("Sirius", c.Curated("hr:2491").Name);
            var p = NewGame.Create(c);
            Assert.AreEqual(GuideFlow.FindMoon, p.GuideStep);
            Assert.IsFalse(p.GuideDone);
            Assert.AreEqual(0, p.SavedSpots.Count);
        }

        [Test]
        public void GoalsList()
        {
            var p = new PlayerProgress();
            var g = Goals.List(p);
            CollectionAssert.AreEqual(new[] { "Name all five planets", "Save for the 80 mm", "See a meteor", "See an eclipse", "Reach the dark-sky office" },
                g.Select(x => x.Text).ToArray());
            Assert.IsTrue(g.All(x => !x.Done));

            foreach (var id in new[] { "planet:mercury", "planet:venus", "planet:mars", "planet:jupiter" }) p.Discovered.Add(id);
            Assert.IsFalse(Goals.List(p)[0].Done, "four of five");
            p.Discovered.Add("planet:saturn");
            p.Owned.Add("scope_80");
            p.KnownWords.Add("Meteor");
            p.KnownWords.Add("Eclipse");
            p.Owned.Add("alqueva");
            Assert.IsTrue(Goals.List(p).All(x => x.Done));
            Assert.AreEqual(5, Goals.List(null).Count);
        }

        /// <summary>The goals read what a real purchase stores: buying the office adds "office_alqueva" and, by its grant, "alqueva".</summary>
        [Test]
        public void GoalsDoneFromRealPurchases()
        {
            var c = Db();
            var p = NewGame.Create(c);
            p.Money = 100000;
            Assert.AreEqual(BuyResult.Ok, Shop.Buy(Goals.Scope80Id, p, c));
            Assert.AreEqual(BuyResult.Ok, Shop.Buy("office_alqueva", p, c));
            var g = Goals.List(p);
            Assert.IsTrue(g.Single(x => x.Text == Goals.SaveFor80).Done, "80 mm bought in the shop");
            Assert.IsTrue(g.Single(x => x.Text == Goals.DarkSkyOffice).Done, "office bought in the shop");
            Assert.IsTrue(p.Owned.Contains("office_alqueva"));
            Assert.IsTrue(p.Owned.Contains(Goals.DarkSkyLocationId));
        }
    }
}
