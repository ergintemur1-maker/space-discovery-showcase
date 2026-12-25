using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using NUnit.Framework;
using StarDiscovery.Core;
using StarDiscovery.Game;
using StarDiscovery.Game.UI;
using UnityEngine;

namespace StarDiscovery.Tests
{
    /// <summary>
    /// Plan 6 Task 9: the richer Almanac (spec §5, §6b): rows grouped by date with what, when and where, "Wait until",
    /// a bell per row; a reminder's notice 10 min of game time before the start, the clock dropping to 1× and every
    /// skip stopping there. Temp saves only, the Istanbul street, the Almanac owned.
    /// From 24 Dec 2026 17:00 on the street the Halden Station passes on Thu 24 Dec 19:16:55–19:18:35 (northwest to
    /// east), Fri 25 Dec 18:30:44 (north), Fri 25 Dec 20:07:55–20:07:59 (southwest) and Sat 26 Dec 19:20:51 (west); the
    /// next one, Sun 27 Dec 18:34, is past the 3 days. On Mon 28 Dec at 00:38:05 two meetings start at once: the Moon
    /// with Jupiter and with Regulus (hr:3982). Eclipses past the 60 days: 2 Aug 2027 (partial solar).
    /// </summary>
    public class AlmanacRemindersTests
    {
        private static readonly DateTime Base = new DateTime(2026, 12, 24, 17, 0, 0);
        /// <summary>Live sky: the PC clock at 21:00 UTC on 27 Dec 2026 (00:00 on 28 Dec at the spot, UTC+3): dark.</summary>
        private static readonly DateTime LiveNightUtc = new DateTime(2026, 12, 27, 21, 0, 0, DateTimeKind.Utc);
        private const double Minute = 1.0 / 1440.0, Hour = 1.0 / 24.0, Second = 1.0 / 86400.0;

        private readonly List<GameObject> _gos = new List<GameObject>();
        private string _save, _tleDir;
        private GameRoot _root;
        private AlmanacScreen _alm;
        private ReminderRunner _runner;
        private Hud _hud;
        private double _real = 1000.0;

        [SetUp]
        public void SetUp()
        {
            UiScreens.Reset();
            _save = Path.Combine(Path.GetTempPath(), "sd_almrem_" + Guid.NewGuid().ToString("N") + ".json");
            _tleDir = Path.Combine(Path.GetTempPath(), "sd_almrem_tle_" + Guid.NewGuid().ToString("N"));
        }

        [TearDown]
        public void TearDown()
        {
            if (_runner != null) Call(_runner, "OnDisable"); // edit mode: Unity does not call it
            if (_root != null && _root.IsLive) _root.Live.Leave();
            UiScreens.Reset();
            foreach (var g in _gos) if (g != null) UnityEngine.Object.DestroyImmediate(g);
            _gos.Clear();
            foreach (var f in Directory.GetFiles(Path.GetDirectoryName(_save), Path.GetFileName(_save) + "*")) File.Delete(f);
            if (Directory.Exists(_tleDir)) Directory.Delete(_tleDir, true);
        }

        private GameObject Make(string name) { var g = new GameObject(name); _gos.Add(g); return g; }

        /// <summary>Calls a MonoBehaviour message Unity does not send in edit mode (OnEnable, OnDisable).</summary>
        private static void Call(object target, string method) =>
            target.GetType().GetMethod(method, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(target, null);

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

        /// <summary>A new save in mode on the Istanbul street at Base, the Almanac owned; the HUD, the Almanac and the runner.</summary>
        private void Boot(GameMode mode = GameMode.Normal)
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
            p.Owned.Add(Hud.AlmanacItemId);
            AtJd(Loc.LocalToJdUt(Base));
            _hud = Make("Hud").AddComponent<Hud>();
            _alm = Make("Almanac").AddComponent<AlmanacScreen>();
            UiScreens.Register(AlmanacScreen.Id, _alm); // edit mode: OnEnable did not run
            _runner = Make("Tonight").AddComponent<ReminderRunner>();
            _runner.Root = _root;
            _runner.Hud = _hud;
        }

        private Location Loc => _root.CurrentLocation;
        private PlayerProgress P => _root.Progress;
        private GameClock Clock => _root.Clock;

        private void AtJd(double jdUt)
        {
            _root.Progress.JdUt = jdUt;
            _root.RebuildSnapshot();
        }

        private void Open()
        {
            UiScreens.Open(AlmanacScreen.Id);
            Assert.IsTrue(_alm.IsOpen);
        }

        /// <summary>One runner check, NoticeSeconds and more after the last on the real clock.</summary>
        private void Tick() { _real += 10.0; _runner.Tick(_real); }

        private int RowAt(AlmanacKind kind, string localHm, int day)
        {
            for (int i = 0; i < _alm.Rows.Count; i++)
            {
                var e = _alm.Rows[i].Entry;
                var t = Loc.JdUtToLocal(e.JdUt);
                if (e.Kind == kind && t.Day == day && t.ToString("HH:mm", CultureInfo.InvariantCulture) == localHm) return i;
            }
            Assert.Fail("no " + kind + " row at " + day + " " + localHm);
            return -1;
        }

        private static string Ten(string title, string where) => title + " in 10 min, " + where + ".";

        // ---- the list ----

        [Test]
        public void RowsGroupedByDate()
        {
            Boot();
            Open();
            var rows = _alm.Rows;
            double now = P.JdUt;
            Assert.Greater(rows.Count, 10);
            Assert.AreEqual(rows.Count, _alm.Entries.Count);
            for (int i = 0; i < rows.Count; i++)
            {
                var r = rows[i];
                if (i > 0) Assert.GreaterOrEqual(r.Entry.JdUt, rows[i - 1].Entry.JdUt, "time order");
                Assert.AreEqual(Loc.JdUtToLocal(r.Entry.JdUt).ToString("ddd d MMM", CultureInfo.InvariantCulture), r.Date);
                Assert.AreEqual(Almanac.Times(r.Entry.JdUt, r.Entry.EndJdUt, Loc), r.Time);
                Assert.AreEqual(EventLines.AlmanacTitle(r.Entry, P.Mode, P, _root.Content), r.Title);
                Assert.IsFalse(string.IsNullOrEmpty(r.Title), "no row hidden in the mode is listed");
            }
            // one header per date, in time order
            var dates = new List<string>();
            foreach (var r in rows) if (dates.Count == 0 || dates[dates.Count - 1] != r.Date) dates.Add(r.Date);
            CollectionAssert.AreEqual(dates, _alm.Headers);
            Assert.AreEqual(dates.Count, dates.Distinct().Count(), "a date is never split");

            var pass = rows[RowAt(AlmanacKind.StationPass, "19:16", 24)];
            Assert.AreEqual("Thu 24 Dec", pass.Date);
            Assert.AreEqual("Station passes", pass.Title);
            Assert.AreEqual("19:16–19:18", pass.Time);
            Assert.AreEqual("northwest to east", pass.Where);
            Assert.AreEqual("southwest", rows[RowAt(AlmanacKind.StationPass, "20:07", 25)].Where, "one word when both ends match");
            Assert.AreEqual("east", rows[RowAt(AlmanacKind.Meeting, "00:38", 28)].Where, "other rows: one direction");

            foreach (var r in rows)
            {
                var e = r.Entry;
                if (e.Kind == AlmanacKind.StationPass) Assert.Less(e.JdUt, now + 3, "no pass past 3 days");
                if (e.Kind == AlmanacKind.Meeting || e.Kind == AlmanacKind.Algol || e.Kind == AlmanacKind.PlanetBest)
                    Assert.Less(e.JdUt, now + 60, "no " + e.Kind + " past 60 days");
            }
            Assert.AreEqual(4, rows.Count(r => r.Entry.Kind == AlmanacKind.StationPass), "the four passes of the 3 days");
            Assert.IsTrue(rows.Any(r => r.Entry.Kind == AlmanacKind.PlanetBest));
            Assert.IsTrue(rows.Any(r => r.Entry.Kind == AlmanacKind.Eclipse && r.Entry.JdUt > now + 60), "eclipses past 60 days");
            Assert.IsTrue(rows.Any(r => r.Entry.Kind == AlmanacKind.Shower && r.Entry.JdUt > now + 60), "showers past 60 days");
        }

        [Test]
        public void WaitUntilJumps()
        {
            Boot();
            Open();
            Assert.AreEqual("Wait until", AlmanacScreen.GoText);
            int i = RowAt(AlmanacKind.StationPass, "19:16", 24);
            var e = _alm.Rows[i].Entry;
            Assert.AreEqual("Wait until", AlmanacScreen.Action(e, P.JdUt));
            Assert.IsTrue(_alm.Go(i));
            Assert.AreEqual(e.LogJdUt - 30 * Minute, P.JdUt, 1e-9, "30 min before it");
            Assert.AreEqual(P.JdUt, _root.Snapshot.JdUt);
            Assert.IsFalse(_alm.IsOpen, "closed to show the sky");
        }

        [Test]
        public void HardHidesMeetingsAndPlanets()
        {
            Boot();
            Open();
            Assert.IsTrue(_alm.Rows.Any(r => r.Entry.Kind == AlmanacKind.Meeting), "Normal lists meetings");
            Assert.IsTrue(_alm.Rows.Any(r => r.Entry.Kind == AlmanacKind.PlanetBest), "Normal lists planets at their best");
            _alm.Close();
            ModeRules.SetMode(P, GameMode.Hard);
            Open();
            Assert.IsFalse(_alm.Rows.Any(r => r.Entry.Kind == AlmanacKind.Meeting || r.Entry.Kind == AlmanacKind.PlanetBest), "Hard: events only");
            Assert.IsTrue(_alm.Rows.Any(r => r.Entry.Kind == AlmanacKind.StationPass));
            Assert.IsTrue(_alm.Rows.Any(r => r.Entry.Kind == AlmanacKind.Shower));
            Assert.IsTrue(_alm.Rows.Any(r => r.Entry.Kind == AlmanacKind.Eclipse));
            Assert.AreEqual(_alm.Rows.Count, _alm.Entries.Count);
        }

        private void EnterLive(DateTime utc)
        {
            _root.Live.UtcNow = () => utc;
            _root.Live.UtcOffsetHours = () => 3.0;
            _root.Live.LoadScenes = false;
            Assert.IsTrue(LiveSky.SetSpot(P, 41.0263, 28.9741, SkyChoice.Suburb, utc));
            Assert.IsTrue(_root.Live.Enter());
            Assert.IsTrue(_root.IsLive);
        }

        [Test]
        public void LiveHidesWaitUntil()
        {
            Boot();
            EnterLive(LiveNightUtc);
            Open();
            Assert.Greater(_alm.Rows.Count, 0);
            double now = _root.NowJdUt;
            for (int i = 0; i < _alm.Rows.Count; i++)
            {
                var e = _alm.Rows[i].Entry;
                string act = AlmanacScreen.Action(e, now, true);
                Assert.AreNotEqual(AlmanacScreen.GoText, act, "no Wait until in Live sky");
                if (now < e.LogJdUt - AlmanacScreen.LeadDays) Assert.AreEqual("", act);
            }
            Assert.IsFalse(_alm.Go(0), "the real clock runs");
            Assert.IsTrue(_alm.IsOpen);
            Assert.IsTrue(_alm.ToggleBell(0), "bells work in Live sky");
            Assert.IsTrue(_alm.IsReminded(0));
            var r = SaveGame.FromJson(File.ReadAllText(_save)).Reminders.Single();
            Assert.AreEqual(_alm.Rows[0].Entry.Id, r.Id);
            Assert.AreEqual(LiveSky.LocationId, r.LocationId, "set at the Live sky home");
            Assert.IsFalse(_alm.ToggleBell(0));
        }

        [Test]
        public void BellTogglesAndSaves()
        {
            Boot();
            Open();
            int i = RowAt(AlmanacKind.StationPass, "19:16", 24);
            string id = _alm.Rows[i].Entry.Id;
            Assert.IsFalse(_alm.IsReminded(i));
            Assert.IsTrue(_alm.ToggleBell(i));
            Assert.IsTrue(_alm.IsReminded(i));
            var saved = SaveGame.FromJson(File.ReadAllText(_save)).Reminders;
            Assert.AreEqual(1, saved.Count);
            Assert.AreEqual(id, saved[0].Id, "the temp save holds the row's id");
            Assert.AreEqual("istanbul_street", saved[0].LocationId);
            Assert.AreEqual(_alm.Rows[i].Entry.JdUt, saved[0].Event.JdUt, 1e-9, "with a copy of the row");

            // open again: still on
            _alm.Close();
            Open();
            Assert.IsTrue(_alm.IsReminded(RowAt(AlmanacKind.StationPass, "19:16", 24)));
            Assert.IsFalse(_alm.ToggleBell(RowAt(AlmanacKind.StationPass, "19:16", 24)), "again: off");
            Assert.IsFalse(_alm.IsReminded(RowAt(AlmanacKind.StationPass, "19:16", 24)));
            Assert.AreEqual(0, SaveGame.FromJson(File.ReadAllText(_save)).Reminders.Count);
        }

        /// <summary>
        /// A shower has the same id everywhere: the Perseids' bell set at the street shows off at Alqueva, and turning it
        /// on and off there leaves the street's reminder alone.
        /// </summary>
        [Test]
        public void BellIsPerPlace()
        {
            Boot();
            Open();
            int i = _alm.Rows.ToList().FindIndex(r => r.Entry.Kind == AlmanacKind.Shower && r.Entry.Id.StartsWith("shower:perseids:", StringComparison.Ordinal));
            Assert.GreaterOrEqual(i, 0, "the Perseids within the year");
            string id = _alm.Rows[i].Entry.Id;
            Assert.IsTrue(_alm.ToggleBell(i), "set at the street");
            _alm.Close();

            P.LocationId = "alqueva";
            AtJd(P.JdUt);
            Open();
            int j = _alm.Rows.ToList().FindIndex(r => r.Entry.Id == id);
            Assert.GreaterOrEqual(j, 0, "the same shower id at Alqueva");
            Assert.IsFalse(_alm.IsReminded(j), "not set at Alqueva");
            Assert.IsTrue(_alm.ToggleBell(j), "set at Alqueva too");
            Assert.AreEqual(2, P.Reminders.Count);
            Assert.IsFalse(_alm.ToggleBell(j), "off at Alqueva");
            var left = SaveGame.FromJson(File.ReadAllText(_save)).Reminders.Single();
            Assert.AreEqual(id, left.Id);
            Assert.AreEqual("istanbul_street", left.LocationId, "the street's reminder stays");
            _alm.Close();

            P.LocationId = "istanbul_street";
            AtJd(P.JdUt);
            Open();
            Assert.IsTrue(_alm.IsReminded(_alm.Rows.ToList().FindIndex(r => r.Entry.Id == id)), "still on at the street");
        }

        /// <summary>
        /// The Almanac is worked out once per place and night: a second open later the same night is quick, with the
        /// same rows less those that ended meanwhile, titled for the mode now.
        /// </summary>
        [Test]
        public void SecondOpenSameNightIsQuick()
        {
            Boot();
            Open();
            var first = _alm.Entries.ToList();
            _alm.Close();
            AtJd(P.JdUt + 2 * Hour + 21 * Minute); // 19:21: the 19:16 pass is over
            ModeRules.SetMode(P, GameMode.Easy);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            Open();
            watch.Stop();
            TestContext.Out.WriteLine($"second open: {watch.Elapsed.TotalMilliseconds:0.0} ms, {_alm.Rows.Count} rows");
            Assert.Less(watch.Elapsed.TotalSeconds, 0.05, "the second open the same night");
            double now = P.JdUt;
            CollectionAssert.AreEqual(first.Where(e => e.EndJdUt >= now).ToList(), _alm.Entries.ToList(), "the same rows, less the ended ones");
            Assert.Less(_alm.Entries.Count, first.Count, "the 19:16 pass is gone");
            foreach (var r in _alm.Rows) Assert.AreEqual(EventLines.AlmanacTitle(r.Entry, GameMode.Easy, P, _root.Content), r.Title, "titled for Easy");

            // a new night: worked out again
            _alm.Close();
            _root.Clock.SkipToNextDusk();
            Open();
            Assert.Greater(_alm.Entries.Count, 0);
            Assert.IsFalse(_alm.Entries.Any(e => first.Contains(e)), "a new list for the new night");
        }

        [Test]
        public void OpenPrunesEndedReminders()
        {
            Boot();
            Open();
            int i = RowAt(AlmanacKind.StationPass, "19:16", 24);
            var e = _alm.Rows[i].Entry;
            _alm.ToggleBell(i);
            _alm.Close();
            AtJd(e.EndJdUt + Hour);
            Open();
            Assert.AreEqual(0, P.Reminders.Count, "an ended reminder goes when the Almanac opens");
        }

        // ---- reminders ----

        /// <summary>The bell on row i set; returns its event.</summary>
        private AlmanacEntry Bell(int i)
        {
            Assert.IsTrue(_alm.ToggleBell(i));
            return _alm.Rows[i].Entry;
        }

        [Test]
        public void ReminderFiresTenMinutesBefore()
        {
            Boot();
            Open();
            var e = Bell(RowAt(AlmanacKind.StationPass, "19:16", 24));
            _alm.Close();
            double s = e.JdUt;
            AtJd(s - 12 * Minute);
            Clock.Scale = 600;
            Tick();
            Assert.AreEqual("", _hud.NoticeText, "not yet");
            Assert.AreEqual(600.0, Clock.Scale);

            P.JdUt = s - 10 * Minute; // the clock reaches S - 10 min
            Tick();
            Assert.AreEqual("Station passes in 10 min, northwest.", _hud.NoticeText);
            Assert.AreEqual("Station passes in 10 min, northwest.", _runner.LastShown);
            Assert.AreEqual(1.0, Clock.Scale, "normal speed at once");
            Assert.IsTrue(SaveGame.FromJson(File.ReadAllText(_save)).Reminders.Single().Fired, "saved after firing");

            Clock.Tick(60f); // a minute later
            Tick();
            Assert.AreEqual(1.0, Clock.Scale, "and stays");
            Assert.AreEqual(s - 9 * Minute, P.JdUt, 1e-7);
            Assert.AreEqual(0, _runner.Queued, "once");
        }

        [Test]
        public void ClockAtSpeedStopsAtReminder()
        {
            Boot();
            Open();
            var e = Bell(RowAt(AlmanacKind.StationPass, "19:16", 24));
            _alm.Close();
            AtJd(e.JdUt - 12 * Minute);
            Clock.Scale = 600;
            Clock.Tick(1f); // 10 min of game time would pass
            Assert.AreEqual(e.JdUt - 10 * Minute, P.JdUt, Second, "the clock stops at the notice time");
            Assert.AreEqual(1.0, Clock.Scale);
            Tick();
            Assert.AreEqual("Station passes in 10 min, northwest.", _hud.NoticeText);
        }

        [Test]
        public void ReminderWaitsForClosedScreen()
        {
            Boot();
            Open();
            var e = Bell(RowAt(AlmanacKind.StationPass, "19:16", 24));
            _alm.Close();
            AtJd(e.JdUt - 10 * Minute);
            Clock.Scale = 600;
            var book = new FakeScreen(UiScreens.LogbookId);
            UiScreens.Register(UiScreens.LogbookId, book);
            UiScreens.Open(UiScreens.LogbookId);
            Assert.IsTrue(UiScreens.AnyOpen);
            Tick();
            Assert.AreEqual(1.0, Clock.Scale, "fires with the logbook open: normal speed");
            Assert.AreEqual("", _hud.NoticeText, "no notice over a screen");
            Assert.AreEqual(1, _runner.Queued);
            Tick();
            Assert.AreEqual("", _hud.NoticeText, "still waiting");
            book.Close();
            Tick();
            Assert.AreEqual("Station passes in 10 min, northwest.", _hud.NoticeText, "shown once the screen closes");
            Assert.AreEqual(0, _runner.Queued);
        }

        [Test]
        public void RemindersOneAfterAnother()
        {
            Boot();
            Open();
            int a = RowAt(AlmanacKind.Meeting, "00:38", 28);
            int b = a + 1;
            Assert.AreEqual(AlmanacKind.Meeting, _alm.Rows[b].Entry.Kind);
            Assert.AreEqual(_alm.Rows[a].Entry.JdUt, _alm.Rows[b].Entry.JdUt, "two meetings start at once");
            string first = Ten(_alm.Rows[a].Title, EventLines.Where(_alm.Rows[a].Entry.AzDeg));
            string second = Ten(_alm.Rows[b].Title, EventLines.Where(_alm.Rows[b].Entry.AzDeg));
            Assert.AreNotEqual(first, second);
            var e = Bell(a);
            Bell(b);
            _alm.Close();
            AtJd(e.JdUt - 10 * Minute);
            Clock.Scale = 60;
            _runner.Tick(100.0);
            Assert.AreEqual(first, _hud.NoticeText);
            Assert.AreEqual(1.0, Clock.Scale);
            Assert.AreEqual(1, _runner.Queued);
            _runner.Tick(100.0 + ReminderRunner.NoticeSeconds - 0.5);
            Assert.AreEqual(first, _hud.NoticeText, "the first stays its NoticeSeconds");
            _runner.Tick(100.0 + ReminderRunner.NoticeSeconds);
            Assert.AreEqual(second, _hud.NoticeText, "then the second");
            Assert.AreEqual(0, _runner.Queued);
        }

        [Test]
        public void SkipsStopAtReminder()
        {
            Boot();
            Open();
            int late = RowAt(AlmanacKind.StationPass, "20:07", 25);
            var e = Bell(late);
            _alm.Close();
            var r = P.Reminders.Single();
            double fire = Reminders.FireJdUt(r);
            Assert.AreEqual(e.JdUt - 10 * Minute, fire, 1e-9);
            const string Text = "Station passes in 10 min, southwest.";
            var wait = Make("Wait").AddComponent<WaitUntilMenu>();
            UiScreens.Register(WaitUntilMenu.Id, wait);

            void From(double hoursBefore = 2)
            {
                r.Fired = false;
                AtJd(e.JdUt - hoursBefore * Hour);
                Clock.Scale = 600;
                _hud.ShowNotice("");
            }
            void Stopped(string what)
            {
                Assert.AreEqual(fire, P.JdUt, Second, what + " ends at the reminder");
                Assert.AreEqual(1.0, Clock.Scale, what + ": normal speed");
                Assert.AreEqual(P.JdUt, _root.Snapshot.JdUt, what + ": the sky is rebuilt");
                Tick();
                Assert.AreEqual(Text, _hud.NoticeText, what + ": the notice");
            }

            From();
            Clock.AdvanceHours(1);
            Assert.AreEqual(e.JdUt - Hour, P.JdUt, 1e-9, "the first +1 h crosses nothing");
            Assert.AreEqual(600.0, Clock.Scale);
            Clock.AdvanceHours(1);
            Stopped("+1 h");

            // 2 h before (18:07) it is not dark yet: Next night goes to tonight's dusk, short of the reminder
            From();
            Assert.Greater(GameClock.SunAltDeg(P.JdUt, Loc), GameClock.DuskSunAltDeg);
            Clock.SkipToNextDusk();
            Assert.Less(P.JdUt, fire, "tonight's dusk comes first");
            Assert.AreEqual(600.0, Clock.Scale, "nothing crossed");
            // 1 h before (19:07) it is dark: Next night is tomorrow's dusk, past the reminder
            From(1);
            Assert.Less(GameClock.SunAltDeg(P.JdUt, Loc), GameClock.DuskSunAltDeg, "dark already");
            Clock.SkipToNextDusk();
            Stopped("Next night");

            From();
            wait.Open(null);
            int dawn = wait.IndexOf(WaitKind.Dawn);
            Assert.GreaterOrEqual(dawn, 0);
            Assert.IsTrue(wait.Rows[dawn].CanGo);
            Assert.Greater(wait.Rows[dawn].Entry.Jd.Value, fire);
            Assert.IsTrue(wait.Go(dawn));
            Assert.IsFalse(wait.IsOpen);
            Stopped("Wait until Dawn");

            From();
            Open();
            int later = RowAt(AlmanacKind.StationPass, "19:20", 26);
            Assert.AreEqual(AlmanacScreen.GoText, AlmanacScreen.Action(_alm.Rows[later].Entry, P.JdUt));
            Assert.IsTrue(_alm.Go(later), "still true: time moved");
            Assert.IsFalse(_alm.IsOpen);
            Stopped("The Almanac's Wait until");
        }

        [Test]
        public void SecondSkipRightAfterAStopStillFires()
        {
            Boot();
            Open();
            var e = Bell(RowAt(AlmanacKind.StationPass, "20:07", 25));
            _alm.Close();
            var r = P.Reminders.Single();
            double fire = Reminders.FireJdUt(r);
            const string Text = "Station passes in 10 min, southwest.";

            // the runner listens (as in the game): the stop fires it at once, no check needed
            Call(_runner, "OnEnable");
            AtJd(e.JdUt - 2 * Hour);
            Clock.Scale = 600;
            Clock.AdvanceHours(1);
            Clock.AdvanceHours(1);
            Assert.AreEqual(fire, P.JdUt, Second);
            Assert.IsTrue(r.Fired, "fired by the stop itself");
            Assert.AreEqual(Text, _hud.NoticeText, "shown at once");
            Assert.AreEqual(Text, _runner.LastShown);
            Call(_runner, "OnDisable");

            // no runner check between two skips (safety net): the second one stays at the reminder
            r.Fired = false;
            _hud.ShowNotice("");
            _real = 1e9; // far past the last notice on the real clock
            AtJd(e.JdUt - 2 * Hour);
            Clock.Scale = 600;
            Clock.AdvanceHours(1);
            Clock.AdvanceHours(1);
            Assert.AreEqual(fire, P.JdUt, Second, "stopped at the reminder");
            Assert.IsFalse(r.Fired, "not checked yet");
            Clock.AdvanceHours(1);
            Assert.AreEqual(fire, P.JdUt, Second, "a second +1 h at once does not pass it");
            Assert.Less(P.JdUt, e.EndJdUt, "not past the pass");
            Clock.SkipToNextDusk();
            Assert.AreEqual(fire, P.JdUt, Second, "nor does Next night");
            Tick();
            Assert.IsTrue(r.Fired);
            Assert.AreEqual(Text, _hud.NoticeText, "the notice still comes");
            Clock.AdvanceHours(1);
            Assert.AreEqual(fire + Hour, P.JdUt, 1e-9, "once fired, skips go on");
        }

        [Test]
        public void TurnedOffWhileWaitingShowsNothing()
        {
            Boot();
            Open();
            int i = RowAt(AlmanacKind.StationPass, "19:16", 24);
            var e = Bell(i);
            _alm.Close();
            AtJd(e.JdUt - 10 * Minute);
            var book = new FakeScreen(UiScreens.LogbookId);
            UiScreens.Register(UiScreens.LogbookId, book);
            UiScreens.Open(UiScreens.LogbookId);
            Tick();
            Assert.AreEqual(1, _runner.Queued, "fired, waiting for the screen");
            Assert.IsFalse(_alm.ToggleBell(i), "the bell turned off meanwhile");
            book.Close();
            Tick();
            Assert.AreEqual("", _hud.NoticeText, "no notice for a reminder no longer set");
            Assert.AreEqual(0, _runner.Queued);
        }

        [Test]
        public void HiddenReminderStaysQuiet()
        {
            // a meeting belled in Normal, then Hard (meetings hidden): no notice, no 1x, no stop
            Boot();
            Open();
            var e = Bell(RowAt(AlmanacKind.Meeting, "00:38", 28));
            _alm.Close();
            ModeRules.SetMode(P, GameMode.Hard);
            var r = P.Reminders.Single();
            Assert.IsNull(Reminders.NoticeText(r, e.JdUt - 10 * Minute, GameMode.Hard, P, _root.Content));

            AtJd(e.JdUt - Hour);
            Clock.Scale = 600;
            Clock.AdvanceHours(2);
            Assert.AreEqual(e.JdUt + Hour, P.JdUt, 1e-9, "+1 h is not stopped");
            Assert.AreEqual(600.0, Clock.Scale);

            AtJd(e.JdUt - 12 * Minute);
            Clock.Tick(1f);
            Assert.AreEqual(e.JdUt - 2 * Minute, P.JdUt, 1e-6, "the clock runs on");
            Assert.AreEqual(600.0, Clock.Scale);

            AtJd(e.JdUt - 10 * Minute);
            Tick();
            Assert.AreEqual("", _hud.NoticeText, "nothing shown");
            Assert.IsNull(_runner.LastShown);
            Assert.AreEqual(0, _runner.Queued);
            Assert.AreEqual(600.0, Clock.Scale, "the speed is kept");
        }

        [Test]
        public void LiveReminderOnRealClock()
        {
            Boot();
            DateTime utc = LiveNightUtc;
            EnterLive(LiveNightUtc);
            _root.Live.UtcNow = () => utc;
            Open();
            int i = -1;
            for (int k = 0; k < _alm.Rows.Count; k++)
            {
                var x = _alm.Rows[k].Entry;
                if (x.JdUt - 10 * Minute > _root.NowJdUt + Minute && LiveSky.IsNight(x.JdUt - 10 * Minute, Loc)) { i = k; break; }
            }
            Assert.GreaterOrEqual(i, 0, "a row ahead in the dark");
            var row = _alm.Rows[i];
            Bell(i);
            _alm.Close();
            Tick();
            Assert.AreEqual("", _hud.NoticeText, "not yet");

            utc = AstroTime.ToDateTimeUtc(row.Entry.JdUt - 10 * Minute); // the PC clock reaches S - 10 min
            Assert.IsTrue(_root.Live.Tick(), "still night");
            Tick();
            Assert.AreEqual(Ten(row.Title, EventLines.Where(row.Entry.AzDeg)), _hud.NoticeText);
            Assert.AreEqual(1.0, Clock.Scale, "Live sky: the real clock, untouched");
            Assert.IsTrue(_root.IsLive);
        }

        // ---- the scenes ----

        [TestCase("Assets/Scenes/Loc_istanbul_street.unity")]
        [TestCase("Assets/Scenes/Loc_alqueva.unity")]
        [TestCase("Assets/Scenes/Loc_live_home.unity")]
        public void LocationScene_HasTheReminderRunner(string path)
        {
            var scene = UnityEditor.SceneManagement.EditorSceneManager.OpenScene(path, UnityEditor.SceneManagement.OpenSceneMode.Additive);
            try
            {
                var runners = scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<ReminderRunner>(true)).ToList();
                Assert.AreEqual(1, runners.Count);
                Assert.AreEqual("Tonight", runners[0].gameObject.name);
                Assert.IsNotNull(runners[0].GetComponent<TonightCard>());
            }
            finally { UnityEditor.SceneManagement.EditorSceneManager.CloseScene(scene, true); }
        }
    }
}
