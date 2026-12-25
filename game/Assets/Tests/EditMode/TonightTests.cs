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

namespace StarDiscovery.Tests
{
    /// <summary>
    /// Plan 6 Task 8: Tonight's card in the game (spec §4, §6b): it comes once per night and place after dusk, hides
    /// while a screen is open, follows the mode, opens from the HUD and the menu, and logging a listed thing pays its
    /// bonus once (none in Live sky). Temp saves only, Istanbul street unless a test moves.
    /// </summary>
    public class TonightTests
    {
        /// <summary>15 Dec 2026 on the Istanbul street: daylight at 15:00, dark from about 18:40 (Sun below -12 deg). The card: the Moon, the Geminids, Jupiter, Mars, Venus.</summary>
        private static readonly DateTime Afternoon = new DateTime(2026, 12, 15, 15, 0, 0);
        private static readonly DateTime Evening = new DateTime(2026, 12, 15, 19, 0, 0);
        /// <summary>The Geminids' peak night of 2026 (peak 14 Dec 13:45 UT), 22:00 on the street.</summary>
        private static readonly DateTime GeminidsEvening = new DateTime(2026, 12, 14, 22, 0, 0);
        /// <summary>Live sky: the PC clock at 19:00 UTC on 15 Dec 2026 (22:00 at the spot, UTC+3): dark.</summary>
        private static readonly DateTime LiveNightUtc = new DateTime(2026, 12, 15, 19, 0, 0, DateTimeKind.Utc);

        private static readonly TonightKind[] EventKinds = { TonightKind.Pass, TonightKind.Shower, TonightKind.Eclipse, TonightKind.Algol };

        private readonly List<GameObject> _gos = new List<GameObject>();
        private readonly List<string> _notices = new List<string>();
        private string _save, _tleDir;
        private GameRoot _root;
        private LookController _look;
        private TelescopeController _tc;
        private TonightCard _card;

        [SetUp]
        public void SetUp()
        {
            UiScreens.Reset();
            GuideHooks.Reset();
            UiScreens.Notice += OnNotice;
            _save = Path.Combine(Path.GetTempPath(), "sd_tonight_" + Guid.NewGuid().ToString("N") + ".json");
            _tleDir = Path.Combine(Path.GetTempPath(), "sd_tonight_tle_" + Guid.NewGuid().ToString("N"));
        }

        [TearDown]
        public void TearDown()
        {
            if (_root != null && _root.IsLive) _root.Live.Leave();
            TonightCard.Current = null;
            UiScreens.Notice -= OnNotice;
            UiScreens.Reset();
            GuideHooks.Reset();
            foreach (var g in _gos) if (g != null) UnityEngine.Object.DestroyImmediate(g);
            _gos.Clear();
            _notices.Clear();
            foreach (var f in Directory.GetFiles(Path.GetDirectoryName(_save), Path.GetFileName(_save) + "*")) File.Delete(f);
            if (Directory.Exists(_tleDir)) Directory.Delete(_tleDir, true);
        }

        private void OnNotice(string t) => _notices.Add(t);

        private GameObject Make(string name) { var g = new GameObject(name); _gos.Add(g); return g; }

        /// <summary>No network: every fetch answers nothing (an empty feed).</summary>
        private sealed class NoNet : ITleFetcher
        {
            public void Fetch(string url, Action<string> done) => done(null);
        }

        private sealed class FakeScreen : IScreen
        {
            private readonly string _id;
            public FakeScreen(string id) { _id = id; }
            public bool IsOpen { get; private set; }
            public void Open(string arg) { IsOpen = true; UiScreens.NotifyOpened(_id); }
            public void Close() { IsOpen = false; UiScreens.NotifyClosed(_id); }
        }

        /// <summary>A new save in mode on the Istanbul street at local time t: look, telescope (no judge), the card; an empty satellite feed.</summary>
        private void Boot(DateTime local, GameMode mode)
        {
            var go = Make("GameRoot");
            go.AddComponent<GameClock>();
            _root = go.AddComponent<GameRoot>();
            _root.SavePath = _save;
            _root.Boot();
            _root.EnsureReady();
            _root.Satellites.Folder = _tleDir;
            _root.Satellites.Fetcher = new NoNet();
            var p = _root.Progress;
            ModeRules.SetMode(p, mode);
            p.LocationId = "istanbul_street";
            p.SeenFlipTip = true;
            TelescopeTests.FocusAll(p);
            At(local);
            _look = Make("Cam").AddComponent<LookController>();
            _tc = Make("Telescope").AddComponent<TelescopeController>();
            _tc.Configure(_look, null, null, null);
            _tc.Root = _root;
            _card = Make("Tonight").AddComponent<TonightCard>();
            _card.Root = _root;
            TonightCard.Current = _card; // edit mode: OnEnable did not run
        }

        private Location Loc => _root.CurrentLocation;

        private void At(DateTime local) => AtJd(_root.CurrentLocation.LocalToJdUt(local));

        private void AtJd(double jdUt)
        {
            _root.Progress.JdUt = jdUt;
            _root.RebuildSnapshot();
        }

        private SkyBody Body(string id)
        {
            foreach (var b in _root.Snapshot.Bodies) if (b.Id == id) return b;
            throw new ArgumentException(id);
        }

        /// <summary>The card's rows for the mode now, worked out from the items as the card should.</summary>
        private List<string> ExpectedRows()
        {
            var p = _root.Progress;
            var rows = TonightHooks.Items(_root).Select(i => EventLines.TonightRow(i, p.Mode, p, _root.Content, Loc))
                .Where(r => !string.IsNullOrEmpty(r)).ToList();
            if (rows.Count == 0) rows.Add(EventLines.NothingText);
            return rows;
        }

        private int BonusNotices(int amount) => _notices.Count(n => n == EventLines.BonusNotice(amount));

        // ---- when the card comes ----

        [Test]
        public void CardShowsAtDuskOnce()
        {
            Boot(Afternoon, GameMode.Normal);
            _card.Tick();
            Assert.IsFalse(_card.Shown, "15:00: the Sun is up");
            Assert.IsEmpty(_root.Progress.TonightSeen);

            At(Evening);
            _card.Tick();
            Assert.IsTrue(_card.Shown, "after dusk the card comes");
            Assert.IsTrue(_card.Visible);
            Assert.AreEqual("Tonight · Istanbul street", _card.TitleText);
            CollectionAssert.AreEquivalent(new[] { Tonight.SeenKey("istanbul_street", MeteorShowers.NightKey(_root.NowJdUt, Loc)) }, _root.Progress.TonightSeen);
            StringAssert.Contains("istanbul_street:", File.ReadAllText(_save), "saved as shown");
            CollectionAssert.AreEqual(ExpectedRows(), _card.Rows);
            Assert.AreEqual(_card.Rows.Count, _card.Bonuses.Count, "a bonus cell per row");

            _card.Hide();
            Assert.IsFalse(_card.Shown, "one click closes it");
            _root.Clock.AdvanceHours(1);
            _card.Tick();
            Assert.IsFalse(_card.Shown, "+1 h in the same night: not again");

            _root.Clock.SkipToNextDusk();
            Assert.AreEqual(16, Loc.JdUtToLocal(_root.NowJdUt).Day, "the next night");
            _card.Tick();
            Assert.IsTrue(_card.Shown, "the next dusk brings it again");
        }

        [Test]
        public void MoveBringsCardAgain()
        {
            Boot(Evening, GameMode.Normal);
            _card.Tick();
            Assert.IsTrue(_card.Shown);
            _card.Hide();

            _root.Progress.LocationId = "alqueva";
            At(new DateTime(2026, 12, 15, 21, 0, 0)); // 21:00 in Portugal (UTC+0): dark there too
            _card.Tick();
            Assert.IsTrue(_card.Shown, "the same night at another place brings it again");
            Assert.AreEqual("Tonight · Alqueva office", _card.TitleText);
            CollectionAssert.Contains(_root.Progress.TonightSeen, Tonight.SeenKey("alqueva", MeteorShowers.NightKey(_root.NowJdUt, Loc)));
            CollectionAssert.AreEqual(ExpectedRows(), _card.Rows, "the rows for the new place");
            Assert.AreEqual("alqueva", Loc.Id);
            _card.Hide();

            // back at the street the same night (01:00 there): seen there already, so not again (once per night per place)
            _root.Progress.LocationId = "istanbul_street";
            At(new DateTime(2026, 12, 16, 1, 0, 0));
            _card.Tick();
            Assert.IsFalse(_card.Shown, "street, Alqueva, street in one night: the street's card is not shown twice");
            Assert.AreEqual(2, _root.Progress.TonightSeen.Count, "both places kept");
            _root.Clock.SkipToNextDusk();
            _card.Tick();
            Assert.IsTrue(_card.Shown, "the next night at the street");
        }

        [Test]
        public void HiddenWhileScreenOpen()
        {
            Boot(Evening, GameMode.Normal);
            _card.Tick();
            Assert.IsTrue(_card.Visible);
            var book = new FakeScreen(UiScreens.LogbookId);
            UiScreens.Register(UiScreens.LogbookId, book);
            UiScreens.Open(UiScreens.LogbookId);
            Assert.IsTrue(_card.Shown);
            Assert.IsFalse(_card.Visible, "hidden while the logbook is open");
            UiScreens.Close(UiScreens.LogbookId);
            Assert.IsTrue(_card.Visible, "back when it closes");
            _card.Hide();

            // the next night's card is due while the mode picker is open: it waits
            var seen = _root.Progress.TonightSeen.ToList();
            var picker = Make("ModePicker").AddComponent<ModePicker>();
            UiScreens.Register(ModePicker.Id, picker);
            _root.Clock.SkipToNextDusk();
            UiScreens.Open(ModePicker.Id + ":" + ModePicker.ChangeArg);
            Assert.IsTrue(picker.IsOpen);
            _card.Tick();
            Assert.IsFalse(_card.Shown, "not over the picker");
            CollectionAssert.AreEquivalent(seen, _root.Progress.TonightSeen, "not marked shown while it waits");
            picker.Close();
            _card.Tick();
            Assert.IsTrue(_card.Shown, "comes once the picker closes");
            CollectionAssert.Contains(_root.Progress.TonightSeen, Tonight.SeenKey("istanbul_street", MeteorShowers.NightKey(_root.NowJdUt, Loc)));
            CollectionAssert.AreNotEquivalent(seen, _root.Progress.TonightSeen);
        }

        // ---- what it lists ----

        [Test]
        public void RowsFollowMode()
        {
            Boot(Evening, GameMode.Normal);
            foreach (var m in new[] { GameMode.Easy, GameMode.Normal, GameMode.Hard })
            {
                ModeRules.SetMode(_root.Progress, m);
                _card.Show();
                var items = TonightHooks.Items(_root);
                TestContext.Out.WriteLine(m + ": " + string.Join(" | ", _card.Rows));
                CollectionAssert.AreEqual(ExpectedRows(), _card.Rows, m + ": the rows for the mode now");
                Assert.AreEqual(_card.Rows.Count, _card.Bonuses.Count);
                if (m == GameMode.Hard)
                    foreach (var i in items) CollectionAssert.Contains(EventKinds, i.Kind, "Hard lists events only");
                else
                    Assert.IsTrue(items.Any(i => i.Kind == TonightKind.Planet || i.Kind == TonightKind.Moon), m + ": the Moon or a planet listed");
            }

            // the items are kept while nothing changes, and worked out again for a new mode or a bigger telescope
            var a = TonightHooks.Items(_root);
            Assert.AreSame(a, TonightHooks.Items(_root), "cached");
            ModeRules.SetMode(_root.Progress, GameMode.Normal);
            var b = TonightHooks.Items(_root);
            Assert.AreNotSame(a, b, "a new mode");
            _root.Progress.Owned.Add("scope_80");
            Assert.Greater(Tonight.BestApertureMm(_root.Progress, _root.Content), 50.0);
            Assert.AreNotSame(b, TonightHooks.Items(_root), "a bigger telescope");
        }

        /// <summary>A mode picked while the card is up: the very next frame draws the new mode's rows (review: no old-mode flash).</summary>
        [Test]
        public void ModeChangeRedrawsBeforeDrawn()
        {
            Boot(Evening, GameMode.Easy);
            _card.Tick();
            Assert.IsTrue(_card.Shown);
            var easyRows = _card.Rows.ToList();
            CollectionAssert.AreEqual(ExpectedRows(), easyRows);
            var picker = Make("ModePicker").AddComponent<ModePicker>();
            UiScreens.Register(ModePicker.Id, picker);
            UiScreens.Open(ModePicker.Id + ":" + ModePicker.ChangeArg);
            _card.Frame();
            Assert.IsFalse(_card.Visible, "hidden under the picker");
            picker.Pick(GameMode.Normal);
            Assert.IsFalse(picker.IsOpen);
            _card.Frame();
            Assert.IsTrue(_card.Visible);
            var normalRows = ExpectedRows();
            CollectionAssert.AreEqual(normalRows, _card.Rows, "Normal rows on the first frame after the pick");
            CollectionAssert.AreNotEqual(easyRows, normalRows, "Normal hides the names Easy gave");

            // Normal to Hard: no planet or Moon line on the next frame
            ModeRules.SetMode(_root.Progress, GameMode.Hard);
            _card.Frame();
            CollectionAssert.AreEqual(ExpectedRows(), _card.Rows, "Hard rows");

            ModeRules.SetMode(_root.Progress, GameMode.Normal);
            _card.Frame();

            // a new night (Next night): the old night's rows go at once; the new card comes with its check
            _root.Clock.SkipToNextDusk();
            _card.Frame();
            Assert.IsFalse(_card.Shown, "the old night's card is put away");
            Assert.IsFalse(_card.Visible);
            _card.Tick();
            Assert.IsTrue(_card.Shown, "the new night's card");
            CollectionAssert.AreEqual(ExpectedRows(), _card.Rows);

            // a new place: put away on the next frame too
            _root.Progress.LocationId = "alqueva";
            _root.RebuildSnapshot();
            _card.Frame();
            Assert.IsFalse(_card.Shown, "another place: put away");
        }

        [Test]
        public void HudAndMenuOpenIt()
        {
            Boot(Evening, GameMode.Normal);
            var hud = Make("Hud").AddComponent<Hud>();
            Assert.IsFalse(_card.Shown);
            hud.Tonight();
            Assert.IsTrue(_card.Shown, "the HUD's Tonight button");
            Assert.AreEqual("Tonight · Istanbul street", _card.TitleText);
            _card.Hide();

            var menu = Make("Menu").AddComponent<GameMenu>();
            UiScreens.Register(GameMenu.Id, menu);
            menu.Open(null);
            Assert.IsTrue(menu.IsOpen);
            CollectionAssert.AreEqual(new[]
            {
                "Resume", "How to play", "Controls", "Goals", "Tonight", "Shop", "Saved spots", "Mode", "Skip guide", "New game", "Exit",
            }, menu.Items, "the eleven items, in order");
            Assert.AreEqual(GameMenu.TonightText, menu.Items[4]);
            menu.Tonight();
            Assert.IsFalse(menu.IsOpen, "the menu closes");
            Assert.IsTrue(_card.Shown);
            Assert.IsTrue(_card.Visible, "and the card is in view");
        }

        // ---- the bonus ----

        [Test]
        public void LoggingListedPlanetPays()
        {
            Boot(Evening, GameMode.Normal);
            var p = _root.Progress;
            var planet = TonightHooks.Items(_root).FirstOrDefault(i => i.Kind == TonightKind.Planet);
            Assert.IsNotNull(planet, "a planet listed on 15 Dec 2026");
            string id = planet.BodyIds[0];

            // Easy pays half: its bonus shows "+$5"
            ModeRules.SetMode(p, GameMode.Easy);
            _card.Show();
            int row = _card.Rows.ToList().IndexOf(EventLines.TonightRow(TonightHooks.Items(_root).First(i => i.Id == planet.Id), GameMode.Easy, p, _root.Content, Loc));
            Assert.GreaterOrEqual(row, 0);
            Assert.AreEqual("+$5", _card.Bonuses[row]);

            ModeRules.SetMode(p, GameMode.Normal);
            _card.Show();
            row = _card.Rows.ToList().IndexOf(EventLines.TonightRow(TonightHooks.Items(_root).First(i => i.Id == planet.Id), GameMode.Normal, p, _root.Content, Loc));
            Assert.AreEqual("+$10", _card.Bonuses[row]);

            AtJd(planet.JdUt);
            var b = Body(id);
            Assert.IsTrue(SkyQuery.AboveRoofs(_root.Snapshot, b), id + " above the roofs at its listed time");
            _look.SetAim(b.Horizontal);
            int money = p.Money;
            var e = _tc.LogNow();
            Assert.IsNotNull(e);
            Assert.AreEqual(id, e.BodyId);
            Assert.AreEqual(money + 10, p.Money, "the Tonight bonus");
            Assert.AreEqual(1, BonusNotices(10));
            Assert.AreEqual("Tonight bonus: +$10.", _notices.Last(n => n.StartsWith("Tonight", StringComparison.Ordinal)));
            Assert.IsTrue(Tonight.IsPaid(p, "istanbul_street", MeteorShowers.NightKey(planet.JdUt, Loc), planet.Id));
            Assert.AreEqual("✓", _card.Bonuses[row], "the shown card marks it paid");

            _tc.LogNow();
            Assert.AreEqual(money + 10, p.Money, "once");
            Assert.AreEqual(1, BonusNotices(10));
        }

        /// <summary>
        /// The first evening from 15 Dec 2026 with a Halden Station pass on the card (24 Dec 2026, 19:17-19:19): the clock
        /// at its peak, the station's point there, and a satellite renderer.
        /// </summary>
        private (TonightItem Pass, SatellitePoint Point, SatelliteRenderer Renderer) HaldenAtPeak()
        {
            TonightItem pass = null;
            for (int d = 0; d < 14 && pass == null; d++)
            {
                At(Evening.AddDays(d));
                pass = TonightHooks.Items(_root).FirstOrDefault(i => i.Kind == TonightKind.Pass);
            }
            Assert.IsNotNull(pass, "a station pass listed within two weeks");
            double n0 = MeteorShowers.NightStartJdUt(MeteorShowers.NightKey(_root.NowJdUt, Loc), Loc); // the window the hooks scan
            var full = StationPasses.At(Loc, n0, n0 + 1.0, null).Single(x => x.LogId == pass.SatelliteLogId && x.StartJdUt == pass.StartJdUt);
            TestContext.Out.WriteLine($"pass {Loc.JdUtToLocal(full.StartJdUt):dd MMM HH:mm:ss} to {Loc.JdUtToLocal(full.EndJdUt):HH:mm:ss}, peak {Loc.JdUtToLocal(full.PeakJdUt):HH:mm:ss}");
            AtJd(full.PeakJdUt);
            var pts = new List<SatellitePoint>();
            SatelliteSim.Fill(full.PeakJdUt, Loc, MeteorShowers.NelmAt(full.PeakJdUt, Loc), pts);
            var pt = pts.Single(x => x.LogId == pass.SatelliteLogId);
            var go = Make("Satellites");
            go.AddComponent<MeshFilter>();
            go.AddComponent<MeshRenderer>().sharedMaterial = AssetDatabase.LoadAssetAtPath<Material>("Assets/Art/Materials/Mat_Satellite.mat");
            return (pass, pt, go.AddComponent<SatelliteRenderer>());
        }

        /// <summary>
        /// A listed planet logged with the judge panel: the bonus and the Live sky reward kept for it come as one notice,
        /// shown when the panel closes (none while it is open, none on the telescope line).
        /// </summary>
        [Test]
        public void LogNowOneNoticeAfterJudge()
        {
            Boot(Evening, GameMode.Normal);
            var p = _root.Progress;
            var judge = Make("Judge").AddComponent<JudgePanel>();
            _tc.Configure(_look, null, judge, null);
            var planet = TonightHooks.Items(_root).First(i => i.Kind == TonightKind.Planet);
            string id = planet.BodyIds[0];
            p.PendingCareerRewards[LiveSky.DiscoveryKey(id)] = 20; // found in Live sky first: its money waits for the career
            AtJd(planet.JdUt);
            _look.SetAim(Body(id).Horizontal);
            int money = p.Money;
            _notices.Clear();
            Assert.IsNotNull(_tc.LogNow());
            Assert.AreEqual(money + 20 + 10, p.Money, "the kept reward and the Tonight bonus");
            Assert.IsTrue(judge.IsOpen, "the judge panel opened");
            CollectionAssert.IsEmpty(_notices, "nothing under the panel");
            Assert.AreNotEqual(LiveSky.PaidText(20), _tc.LastToast, "not split onto the telescope line");
            judge.Done();
            CollectionAssert.AreEqual(new[] { LiveSky.PaidText(20) + " " + EventLines.BonusNotice(10) }, _notices, "one notice once it closes");
            Assert.AreEqual("Live sky reward paid: $20. Tonight bonus: +$10.", _notices[0]);
        }

        [Test]
        public void StationClickAgainStillCounts()
        {
            Boot(Evening, GameMode.Normal);
            var p = _root.Progress;
            var (pass, pt, sr) = HaldenAtPeak();
            // logged on an earlier night already
            p.Logbook.Events.Add(new EventSighting { Id = pt.LogId, Title = pt.Name, JdUt = _root.NowJdUt - 3, LocationId = Loc.Id });
            int money = p.Money;
            string again = SatelliteSighting.AgainText(pt.Name), both = again + " " + EventLines.BonusNotice(15);
            _notices.Clear();
            Assert.IsNull(sr.Log(pt), "logged already");
            Assert.AreEqual(money + 15, p.Money, "the pass pays its bonus");
            CollectionAssert.AreEqual(new[] { both }, _notices, "one notice: still \"… again.\", with the bonus (ruling R10)");
            Assert.AreEqual("Halden Station again. Tonight bonus: +$15.", both);
            sr.Log(pt);
            Assert.AreEqual(money + 15, p.Money, "once");
            CollectionAssert.AreEqual(new[] { both, again }, _notices, "then the plain \"again\"");
        }

        /// <summary>The first log of a listed station (the word known already): one notice, "Halden Station logged. Tonight bonus: +$15."</summary>
        [Test]
        public void StationFirstLogOneNotice()
        {
            Boot(Evening, GameMode.Normal);
            var p = _root.Progress;
            var (pass, pt, sr) = HaldenAtPeak();
            p.KnownWords.Add(EventWords.Satellite); // not the first satellite ever (no card)
            int money = p.Money;
            _notices.Clear();
            var r = sr.Log(pt);
            Assert.IsNotNull(r, "logged");
            Assert.IsFalse(r.NewWord);
            Assert.AreEqual(money + 15, p.Money, "the pass pays its bonus");
            CollectionAssert.AreEqual(new[] { SatelliteSighting.LoggedText(pt.Name) + " " + EventLines.BonusNotice(15) }, _notices,
                "one notice: the log line with the bonus after it");
            Assert.AreEqual("Halden Station logged. Tonight bonus: +$15.", _notices[0]);
        }

        [Test]
        public void MeteorNotedPaysShowerOnce()
        {
            Boot(GeminidsEvening, GameMode.Normal);
            var p = _root.Progress;
            var shower = TonightHooks.Items(_root).FirstOrDefault(i => i.Kind == TonightKind.Shower);
            Assert.IsNotNull(shower, "the Geminids listed on their peak night");
            double t0 = _root.NowJdUt;
            var two = MeteorShowers.SeenBetween(t0, t0 + 0.05, Loc).Take(2).ToList();
            Assert.AreEqual(2, two.Count);
            var go = Make("Meteors");
            go.AddComponent<MeshFilter>();
            go.AddComponent<MeshRenderer>().sharedMaterial = AssetDatabase.LoadAssetAtPath<Material>("Assets/Art/Materials/Mat_Meteor.mat");
            var mr = go.AddComponent<MeteorRenderer>();
            int money = p.Money, own = 0;
            foreach (var m in two)
            {
                var r = mr.Note(m);
                Assert.IsNotNull(r);
                own += r.MoneyDelta;
            }
            Assert.AreEqual(money + own + 10, p.Money, "one shower bonus for two meteors");
            Assert.AreEqual(1, BonusNotices(10));
        }

        /// <summary>A meteor noted (the word known already) on a shower night: one notice, "Meteor noted. Tonight bonus: +$10."</summary>
        [Test]
        public void MeteorNotedOneNotice()
        {
            Boot(GeminidsEvening, GameMode.Normal);
            var p = _root.Progress;
            p.KnownWords.Add(EventWords.Meteor);
            Assert.IsTrue(TonightHooks.Items(_root).Any(i => i.Kind == TonightKind.Shower));
            double t0 = _root.NowJdUt;
            var two = MeteorShowers.SeenBetween(t0, t0 + 0.05, Loc).Take(2).ToList();
            var go = Make("Meteors");
            go.AddComponent<MeshFilter>();
            go.AddComponent<MeshRenderer>().sharedMaterial = AssetDatabase.LoadAssetAtPath<Material>("Assets/Art/Materials/Mat_Meteor.mat");
            var mr = go.AddComponent<MeteorRenderer>();
            _notices.Clear();
            foreach (var m in two) Assert.IsNotNull(mr.Note(m));
            CollectionAssert.AreEqual(new[] { MeteorSighting.NotedText + " " + EventLines.BonusNotice(10), MeteorSighting.NotedText }, _notices,
                "one notice for the first (with the bonus), the plain line for the second");
            Assert.AreEqual("Meteor noted. Tonight bonus: +$10.", _notices[0]);
        }

        // ---- Live sky ----

        private void EnterLive()
        {
            _root.Live.UtcNow = () => LiveNightUtc;
            _root.Live.UtcOffsetHours = () => 3.0;
            _root.Live.LoadScenes = false;
            Assert.IsTrue(LiveSky.SetSpot(_root.Progress, 41.0263, 28.9741, SkyChoice.Suburb, LiveNightUtc));
            Assert.IsTrue(_root.Live.Enter());
            Assert.IsTrue(_root.IsLive);
        }

        [Test]
        public void LiveShowsNoMoney()
        {
            Boot(Afternoon, GameMode.Normal);
            EnterLive();
            _card.Tick();
            Assert.IsTrue(_card.Shown, "Tonight shows in Live sky");
            Assert.AreEqual("Tonight · Live sky", _card.TitleText);
            Assert.Greater(_card.Rows.Count, 0);
            foreach (var b in _card.Bonuses) Assert.AreEqual("", b, "no money in Live sky");

            var p = _root.Progress;
            int money = p.Money;
            var items = TonightHooks.Items(_root);
            Assert.Greater(items.Count, 0);
            foreach (var i in items)
            {
                foreach (var id in i.BodyIds) TonightHooks.BodyLogged(_root, id, i.JdUt);
                if (i.SatelliteLogId != null) TonightHooks.SatelliteLogged(_root, i.SatelliteLogId, i.JdUt);
            }
            TonightHooks.MeteorNoted(_root, _root.NowJdUt);
            Assert.AreEqual(money, p.Money, "logs pay nothing");
            Assert.AreEqual(0, p.TonightPaid.Count, "nothing stored");
            Assert.IsFalse(_notices.Any(n => n.StartsWith("Tonight bonus", StringComparison.Ordinal)));
        }

        [Test]
        public void LiveWithoutFeedNoStationRow()
        {
            Boot(Afternoon, GameMode.Normal);
            EnterLive();
            Assert.IsNull(StationPasses.LiveStations?.Invoke(), "no fresh feed");
            var items = TonightHooks.Items(_root);
            Assert.IsFalse(items.Any(i => i.Kind == TonightKind.Pass), "no station line without the feed");
            Assert.AreEqual(LiveSky.LocationId, Loc.Id);
        }

        private const string IssText =
            "ISS (ZARYA)\n" +
            "1 25544U 98067A   08264.51782528 -.00002182  00000-0 -11606-4 0  2927\n" +
            "2 25544  51.6416 247.4627 0006703 130.5360 325.0288 15.72125391563537\n";

        /// <summary>
        /// Live sky with the 2008 ISS elements (FixWaveTests): the PC clock at 17:30 UTC on 22 Sep 2008 (20:30 at the
        /// spot, UTC+3: dark from 20:00); from those elements the ISS passes there 20:39:54-20:43:20, west to north.
        /// The card is up before the feed comes; when it comes the card is redrawn with the pass, worked out through
        /// GameRoot's feed (StationPasses.LiveStations), StationPasses.At and Tonight.Build.
        /// </summary>
        [Test]
        public void LiveFeedArrivingBringsStationRow()
        {
            Boot(Afternoon, GameMode.Normal);
            var utc = new DateTime(2008, 9, 22, 17, 30, 0, DateTimeKind.Utc);
            _root.Live.UtcNow = () => utc;
            _root.Live.UtcOffsetHours = () => 3.0;
            _root.Live.LoadScenes = false;
            Assert.IsTrue(LiveSky.SetSpot(_root.Progress, 41.0263, 28.9741, SkyChoice.Suburb, utc));
            Assert.IsTrue(_root.Live.Enter());
            Assert.IsNull(StationPasses.LiveStations?.Invoke(), "no feed yet");
            _card.Tick();
            Assert.IsTrue(_card.Shown, "dark at the spot: the card");
            Assert.IsFalse(_card.Rows.Any(r => r.StartsWith(StationPasses.AlmanacTitle, StringComparison.Ordinal)), "no station row without the feed");

            // the feed arrives (a fresh download of every group)
            foreach (var g in SatelliteFeed.Groups) Assert.IsTrue(_root.Satellites.Feed.Accept(g, IssText, utc));
            var live = StationPasses.LiveStations?.Invoke();
            Assert.IsNotNull(live, "GameRoot gives the feed's satellites");
            var iss = live.Single(s => s.Tle.CatalogNumber == RealSatellites.IssCatalog);
            double n0 = MeteorShowers.NightStartJdUt(MeteorShowers.NightKey(_root.NowJdUt, Loc), Loc);
            var pass = StationPasses.At(Loc, n0, n0 + 1.0, live).Single(x => x.LogId == iss.LogId && x.EndJdUt >= _root.NowJdUt);
            Assert.AreEqual("20:39", Loc.JdUtToLocal(pass.StartJdUt).ToString("HH:mm"));
            var item = Tonight.Build(_root.NowJdUt, Loc, _root.Progress, _root.Content, _root.NamedStars, StationPasses.At(Loc, n0, n0 + 1.0, live))
                .Single(i => i.Kind == TonightKind.Pass);
            Assert.AreEqual(iss.LogId, item.SatelliteLogId);
            Assert.AreEqual(pass.StartJdUt, item.StartJdUt, 1e-9);

            _card.Frame(); // the next frame
            Assert.IsTrue(_card.Shown);
            CollectionAssert.AreEqual(ExpectedRows(), _card.Rows, "redrawn with the feed");
            Assert.Contains("Station passes · 20:39 · west to north", _card.Rows.ToList(), "the pass row (spec: \"Station passes\")");
            Assert.IsTrue(TonightHooks.Items(_root).Any(i => i.Kind == TonightKind.Pass && i.SatelliteLogId == iss.LogId));
        }

        // ---- cost ----

        [Test]
        public void TickAllocatesNothing()
        {
            Boot(Evening, GameMode.Normal);
            _card.Tick();
            Assert.IsTrue(_card.Shown);
            object sink = null;
            // Plan 4's counter (GuideTests.NoPerFrameAlloc): GC.GetAllocatedBytesForCurrentThread reads 0 in the Editor's Mono.
            long Measure(Action a)
            {
                for (int i = 0; i < 10; i++) a();
                using (var rec = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Memory, "GC Allocated In Frame"))
                {
                    long b = rec.CurrentValue;
                    for (int i = 0; i < 100; i++) a();
                    return rec.CurrentValue - b;
                }
            }
            long control = Measure(() => sink = new object[4]);
            Assert.Greater(control, 1600, "control: the counter sees allocations");
            long bytes = Measure(() => { _card.Frame(); _card.Tick(); });
            TestContext.Out.WriteLine($"tonight card: {bytes} bytes / 100 ticks (control {control})");
            Assert.IsTrue(_card.Shown);
            Assert.Less(bytes, 200, "no allocation per check (0 expected; any per-tick object is over 2,000)");
            _ = sink;
        }
    }
}
