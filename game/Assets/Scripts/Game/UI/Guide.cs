using System;
using System.Collections.Generic;
using StarDiscovery.Core;
using StarDiscovery.Game.Telescope;
using UnityEngine;
using UnityEngine.UIElements;

namespace StarDiscovery.Game.UI
{
    /// <summary>The HUD button the guide lights for the current goal.</summary>
    public enum GuideGlow { None, NextNight, Daytime, WaitUntil, PlusHour, Logbook, Chart, Shop, Spots }

    /// <summary>
    /// Where the game tells the guide what the player did (spec §1). The telescope, root, HUD, shop and chart call
    /// Raise; it moves the save's guide (GuideFlow.Advance: Next, then CatchUp) and saves when the step changed. Works
    /// with or without the Guide overlay in the scene. The guide only listens: it never changes rewards or rules.
    /// </summary>
    public static class GuideHooks
    {
        /// <summary>USS class for whatever the guide lights: a HUD button, the filter's Buy, the report's Send.</summary>
        public const string GlowClass = "guide-glow";

        /// <summary>Every event raised (after the save's guide moved), for listeners such as tests.</summary>
        public static event Action<GuideEvent> Raised;

        /// <summary>Realtime when play finished the guide (its goodbye line shows a while); NaN when it did not. Tests move it back.</summary>
        public static float FinishedAt { get; set; } = float.NaN;

        /// <summary>Counts what the player did (every Raise and Refresh): the overlay looks at the save again when it moves.</summary>
        public static int Version { get; private set; }

        private static GameRoot Of(GameRoot root) => root != null ? root : GameRoot.Instance;

        public static void Raise(GuideEvent e, GameRoot root = null)
        {
            root = Of(root);
            var p = root != null ? root.Progress : null;
            Version++;
            if (p != null && !p.GuideDone && GuideFlow.Advance(p, e)) Moved(root, p);
            Raised?.Invoke(e);
        }

        /// <summary>CatchUp on the save alone (time passed, a report that taught nothing new...).</summary>
        public static void Refresh(GameRoot root = null)
        {
            root = Of(root);
            var p = root != null ? root.Progress : null;
            Version++;
            if (p != null && !p.GuideDone && GuideFlow.Refresh(p)) Moved(root, p);
        }

        /// <summary>After the menu's Skip guide / Replay guide: no goodbye line; a replay starts where it should.</summary>
        public static void Reapply(GameRoot root = null)
        {
            FinishedAt = float.NaN;
            Refresh(root);
        }

        /// <summary>A report was judged: one that taught the word (or named the body) is the guide's report event.</summary>
        public static void Reported(GameRoot root, LogEntry entry, ReportResult r)
        {
            if (entry == null || r == null) return;
            bool taught = r.Verdict == Verdict.NewWord || r.Verdict == Verdict.Correct;
            if (taught && entry.BodyId == "moon") Raise(GuideEvent.ReportedMoon, root);
            else if (taught && entry.BodyId == "sun") Raise(GuideEvent.ReportedSun, root);
            else if (taught && entry.BodyId != null && entry.BodyId.StartsWith("planet:", StringComparison.Ordinal)) Raise(GuideEvent.ReportedPlanet, root);
            else Refresh(root);
        }

        /// <summary>The guide is on and at step.</summary>
        public static bool AtStep(int step, GameRoot root = null)
        {
            root = Of(root);
            var p = root != null ? root.Progress : null;
            return p != null && !p.GuideDone && p.GuideStep == step;
        }

        /// <summary>
        /// The logbook's Report (and the report's Send) glows for this entry: the report step's own body (the Moon, the
        /// planet whose logs show it moved, the Sun). Not for other entries, and not while the planet has not moved yet.
        /// </summary>
        public static bool ReportGlows(LogEntry e, GameRoot root = null)
        {
            root = Of(root);
            var p = root != null ? root.Progress : null;
            if (e == null || e.BodyId == null || p == null || p.GuideDone || root.IsLive) return false;
            return string.Equals(e.BodyId, GuideFlow.ReportBody(p), StringComparison.Ordinal);
        }

        /// <summary>The logbook's Chart glows for this entry: the star the guide asks to name (logged, not named yet).</summary>
        public static bool ChartGlows(LogEntry e, GameRoot root = null)
        {
            root = Of(root);
            if (e == null || e.BodyId == null || root == null || root.IsLive || root.Progress.Mode == GameMode.Easy || !AtStep(GuideFlow.NameStar, root)) return false;
            return string.Equals(e.BodyId, StarToName(root.Progress, StarNames(root)), StringComparison.Ordinal);
        }

        private static ContentDb _namesOf;
        private static Dictionary<string, string> _names;

        /// <summary>Named stars of the content (body id to name), worked out once per content.</summary>
        public static Dictionary<string, string> StarNames(GameRoot root)
        {
            if (_names != null && ReferenceEquals(_namesOf, root.Content)) return _names;
            var names = new Dictionary<string, string>();
            foreach (var o in root.Content.Data.Objects)
                if (o.BodyId != null && o.Name != null && o.BodyId.StartsWith("hr:", StringComparison.Ordinal)) names[o.BodyId] = o.Name;
            _namesOf = root.Content;
            _names = names;
            return names;
        }

        /// <summary>The first logged named star not named yet in the logbook (the chart step's star), or null.</summary>
        public static string StarToName(PlayerProgress p, Dictionary<string, string> names)
        {
            var entries = p?.Logbook?.Entries;
            if (entries == null) return null;
            for (int i = 0; i < entries.Count; i++)
            {
                var e = entries[i];
                if (e?.BodyId == null || e.Observations == null || e.Observations.Count == 0 || !names.ContainsKey(e.BodyId)) continue;
                if (e.LearnedNames != null && e.LearnedNames.Count > 0) continue; // already named
                return e.BodyId;
            }
            return null;
        }

        /// <summary>
        /// Easy: the first logged named star not reported yet (not discovered), named or not: the Easy log names it at
        /// once (EasyMode.Name), so this, not StarToName, is the star the filter step's "Report X for more." means. Null
        /// when none.
        /// </summary>
        public static string StarToReport(PlayerProgress p, Dictionary<string, string> names)
        {
            var entries = p?.Logbook?.Entries;
            if (entries == null) return null;
            for (int i = 0; i < entries.Count; i++)
            {
                var e = entries[i];
                if (e?.BodyId == null || e.Observations == null || e.Observations.Count == 0 || !names.ContainsKey(e.BodyId)) continue;
                if (p.Discovered.Contains(e.BodyId)) continue; // already reported
                return e.BodyId;
            }
            return null;
        }

        /// <summary>Tests: forget the goodbye time.</summary>
        public static void Reset() => FinishedAt = float.NaN;

        private static void Moved(GameRoot root, PlayerProgress p)
        {
            if (p.GuideDone) FinishedAt = Time.realtimeSinceStartup;
            root.Save();
        }
    }

    /// <summary>
    /// The guided first nights (spec §1): the current goal in a small panel at the top with a small Skip guide link, an
    /// arrow at the screen edge (or a ring on the target) for where to look, and the HUD button to press lit
    /// (CurrentGlow). It waits: the step moves only when the player does it (GuideHooks), never on a timer. Replaces the
    /// old tutorial. Works without a UIDocument (tests call Tick and read Line, Glow and Arrow). Nothing per frame
    /// allocates: the line is worked out again only when what it says changes.
    /// </summary>
    public sealed class Guide : MonoBehaviour
    {
        /// <summary>How long the goodbye line stays after the last goal.</summary>
        public const float DoneSeconds = 8f;
        /// <summary>Within this of the Moon the naked-eye look counts as finding it (spec §1).</summary>
        public const double AimToleranceDeg = 10.0;
        /// <summary>The focus step while the finder is up (it is always sharp): the eyepiece first.</summary>
        public const string EyepieceLine = "Press F for the eyepiece.";
        /// <summary>The planet again, but less than a night (GuideFlow.NightGapDays) since it was logged: not moved yet.</summary>
        public const string TooSoonLine = "Wait a little. Then log it.";
        public const string SkipText = GameMenu.SkipGuideText;
        public const string SiriusId = "hr:2491";
        public const string SiriusName = "Sirius";

        [SerializeField] private UIDocument document;

        /// <summary>The lit HUD button (None with the guide off or no guide in the scene).</summary>
        public static GuideGlow CurrentGlow { get; private set; }

        private VisualElement _boundTo, _panel;
        private Label _label;
        private Button _skip;
        private bool _looked;
        private readonly GuideArrow _arrow = new GuideArrow();
        private readonly GuideContext _ctx = new GuideContext();

        // what the line and the target were worked out from
        private int _step = -1;
        private SkySnapshot _snap;
        private long _hour = long.MinValue;
        private int _lineStep = -1, _lineVariant = -1, _lineMoney = -1;
        private bool _lineEasy, _lineStarDone;
        private bool _lineUp, _lineStarLogged, _lineShown, _lineAbove, _lineLive, _lineSunAbove;
        private string _lineStar;
        // the rise search (Wait until or Next night): its answer holds for a game hour, a step and a planet
        private bool _waitTonight;
        private long _waitHour = long.MinValue;
        private int _waitStep = -1;
        private string _waitOnly;
        private Location _waitLoc;
        private readonly List<string> _riseIds = new List<string>();
        private int _version = -1;

        public TelescopeController Controller { get; set; }
        /// <summary>The line on screen (null when the guide shows nothing).</summary>
        public string Line { get; private set; }
        public GuideGlow Glow { get; private set; }
        public GuideArrow Arrow => _arrow;
        /// <summary>The body the guide points at for this step (null when none).</summary>
        public SkyBody Target { get; private set; }
        /// <summary>The step's target can be seen now (else the line is the skip that brings it up).</summary>
        public bool TargetUp { get; private set; } = true;
        /// <summary>The target is above the horizon and the roofs but too faint to see (a daytime crescent Moon).</summary>
        public bool TargetAboveRoofs { get; private set; }
        /// <summary>How many times the rise search ran (tests: once per game hour and step, not per snapshot).</summary>
        public int RiseSearches { get; private set; }
        public string StarName { get; private set; } = SiriusName;
        public bool StarLogged { get; private set; }
        /// <summary>The star to name was already reported (Star word learned or the star discovered).</summary>
        public bool StarDiscovered { get; private set; }
        /// <summary>"Find it again": the last log of the planet is less than a night ago (it cannot have moved yet).</summary>
        public bool TooSoon { get; private set; }
        /// <summary>"Report it." for the planet, but no planet's logs show it moved yet: another night first.</summary>
        public bool NotMovedYet { get; private set; }
        /// <summary>
        /// While NotMovedYet: the planet to log again (null = the brightest planet up that shows it moves, because the
        /// planet logged is slow and would not show it in a night).
        /// </summary>
        public string Chase { get; private set; }

        /// <summary>A planet moving at least this far in a day shows it moved after one night (Logbook: 0.2 degrees).</summary>
        public const double MoverDegPerDay = 0.25;
        private readonly HashSet<string> _movers = new HashSet<string>();
        private long _moversDay = long.MinValue;

        public void Configure(UIDocument doc) { document = doc; Bind(); }

        private void OnEnable() => Bind();

        private void OnDisable()
        {
            UiPointer.Untrack(document);
            CurrentGlow = GuideGlow.None;
            _looked = false;
        }

        private void Bind()
        {
            if (document == null || document.rootVisualElement == null) return;
            UiPointer.Track(document); // its Skip guide link is not the sky
            var r = document.rootVisualElement;
            if (ReferenceEquals(_boundTo, r)) return;
            _boundTo = r;
            _panel = r.Q<VisualElement>("guide-panel");
            _label = r.Q<Label>("line");
            _skip = r.Q<Button>("skip");
            if (_skip != null) { _skip.text = SkipText; _skip.clicked += SkipGuide; }
            var arrows = r.Q<VisualElement>("guide-arrows");
            _arrow.Bind(arrows ?? r);
            _lineShown = false;
            Show(Line);
        }

        /// <summary>The Skip guide link: the guide ends now (no goodbye line), saved.</summary>
        public void SkipGuide()
        {
            var root = GameRoot.Instance;
            if (root == null || root.Progress == null) return;
            GuideFlow.Skip(root.Progress);
            GuideHooks.Reapply(root);
            root.Save();
            Tick();
        }

        private void Update() => Tick();

        /// <summary>One frame of the guide (public so tests can drive it).</summary>
        public void Tick()
        {
            for (int i = 0; i < 4; i++) if (!TickOnce()) break; // a goal met this frame shows the next one at once
        }

        // True when the step moved (run again for the new step).
        private bool TickOnce()
        {
            var root = GameRoot.Instance;
            if (root == null || root.Progress == null || root.Snapshot == null) { Off(null); return false; }
            var p = root.Progress;
            if (!_looked)
            {
                _looked = true; // once per enable, not every frame
                if (Controller == null) Controller = FindFirstObjectByType<TelescopeController>();
            }
            if (p.GuideDone)
            {
                bool bye = !float.IsNaN(GuideHooks.FinishedAt) && Time.realtimeSinceStartup - GuideHooks.FinishedAt < DoneSeconds;
                Off(bye ? GuideFlow.DoneLine : null);
                return false;
            }
            int step = p.GuideStep;
            // a night passing with the planet logged moves the guide on (the only fact that changes with time alone)
            if (step == GuideFlow.LogPlanet || step == GuideFlow.NextNightStep)
            {
                long hour = (long)Math.Floor(p.JdUt * 24.0);
                if (hour != _hour) { _hour = hour; GuideHooks.Refresh(root); if (p.GuideStep != step || p.GuideDone) return true; }
            }
            if (step != _step || !ReferenceEquals(root.Snapshot, _snap) || GuideHooks.Version != _version)
            {
                _step = step;
                _snap = root.Snapshot;
                _version = GuideHooks.Version;
                PickTarget(root, p, step);
            }
            var tc = Controller;
            Poll(root, step, tc);
            if (p.GuideDone || p.GuideStep != step) return true;

            Glow = root.IsLive ? GuideGlow.None : GlowFor(root, step); // Live sky: no skips; the arrow still points
            CurrentGlow = Glow;
            // Live sky, the Sun's step: the Sun above the horizon but behind the roofs is "not up now", not "by day"
            bool sunAbove = root.IsLive && root.Snapshot.Sun != null && root.Snapshot.Sun.Horizontal.AltDeg > 0.0;
            UpdateLine(p, step, tc, root.IsLive, sunAbove);
            UpdateArrow(step, tc, p.Mode == GameMode.Easy);
            return false;
        }

        private void Off(string line)
        {
            Show(line);
            Glow = GuideGlow.None;
            CurrentGlow = GuideGlow.None;
            Target = null;
            _step = -1;
            _snap = null;
            _arrow.Hide();
        }

        // ---- the target of the step ----

        private void PickTarget(GameRoot root, PlayerProgress p, int step)
        {
            var s = root.Snapshot;
            SkyBody t = null;
            bool up;
            TooSoon = false;
            NotMovedYet = false;
            Chase = null;
            switch (step)
            {
                case GuideFlow.FindMoon: case GuideFlow.OpenScope: case GuideFlow.Focus: case GuideFlow.LogMoon:
                    t = s.Moon; break;
                case GuideFlow.LogPlanet:
                    t = BrightestPlanetUp(root, s); break; // the brightest planet above the roofs now (one that shows it moves)
                case GuideFlow.LogPlanetAgain:
                {
                    string id = GuideFlow.PlanetToFind(p);
                    t = FindBody(s, id);
                    TooSoon = id != null && Recent(root, LastLog(p, id));
                    break;
                }
                case GuideFlow.ReportPlanet:
                {
                    // no planet's logs show it moved yet: another night, then log it again. A slow planet (one that
                    // barely moves now) would never show it: the brightest planet up that does is chased instead.
                    string id = GuideFlow.PlanetToFind(p);
                    NotMovedYet = p.Mode != GameMode.Easy && id != null && !p.KnownWords.Contains("Planet") && GuideFlow.MovedPlanet(p) == null;
                    if (NotMovedYet)
                    {
                        Movers(root);
                        if (_movers.Contains(id)) { Chase = id; t = FindBody(s, id); }
                        else t = BrightestPlanetUp(root, s);
                        TooSoon = t != null && Recent(root, LastLog(p, t.Id));
                    }
                    break;
                }
                case GuideFlow.LookAtSun: case GuideFlow.LogSun:
                    t = s.Sun; break;
                case GuideFlow.NameStar:
                    t = PickStar(root, p, s); break;
                case GuideFlow.BuyFilter:
                    PickStar(root, p, s); // only the star state, for the Easy "Report Sirius for more." line: not the arrow's target
                    break;
            }
            up = t != null && SkyQuery.IsVisible(s, t, s.EffectiveNelm);
            Target = t;
            TargetUp = up;
            TargetAboveRoofs = !up && t != null && SkyQuery.AboveRoofs(s, t);
        }

        /// <summary>
        /// Logged less than a night (GuideFlow.NightGapDays) before now: it cannot have moved yet. In Live sky a career
        /// log dated after the live clock does not count (it would be "too soon" all session).
        /// </summary>
        private static bool Recent(GameRoot root, double lastLog)
        {
            double now = root.NowJdUt;
            return lastLog > now - GuideFlow.NightGapDays && (!root.IsLive || lastLog <= now);
        }

        private static double LastLog(PlayerProgress p, string bodyId)
        {
            double last = double.NegativeInfinity;
            var entries = p.Logbook?.Entries;
            if (entries == null) return last;
            for (int i = 0; i < entries.Count; i++)
            {
                var e = entries[i];
                if (e?.Observations == null || !string.Equals(e.BodyId, bodyId, StringComparison.Ordinal)) continue;
                for (int j = 0; j < e.Observations.Count; j++) if (e.Observations[j].JdUt > last) last = e.Observations[j].JdUt;
            }
            return last;
        }

        private SkyBody BrightestPlanetUp(GameRoot root, SkySnapshot s)
        {
            Movers(root);
            SkyBody best = null;
            var bodies = s.Bodies;
            for (int i = 0; i < bodies.Count; i++)
            {
                var b = bodies[i];
                if (b.Type != BodyType.Planet || !_movers.Contains(b.Id) || !SkyQuery.IsVisible(s, b, s.EffectiveNelm)) continue;
                if (best == null || b.Magnitude < best.Magnitude) best = b;
            }
            return best;
        }

        /// <summary>
        /// The planets that move far enough among the stars in a day to show it after one night (once per game day). A
        /// planet near its turning point barely moves for weeks: the guide does not send a new player to it.
        /// </summary>
        private void Movers(GameRoot root)
        {
            long day = (long)Math.Floor(root.NowJdUt);
            if (day == _moversDay) return;
            _moversDay = day;
            _movers.Clear();
            var loc = root.CurrentLocation;
            var a = SkyModel.SolarSystem(root.NowJdUt, loc, 1.0);
            var b = SkyModel.SolarSystem(root.NowJdUt + 1.0, loc, 1.0);
            for (int i = 0; i < a.Count && i < b.Count; i++)
                if (a[i].Type == BodyType.Planet && Coords.SeparationDeg(a[i].Position, b[i].Position) >= MoverDegPerDay) _movers.Add(a[i].Id);
        }

        /// <summary>Planets that show they move after one night (tests).</summary>
        public IReadOnlyCollection<string> MovingPlanets(GameRoot root) { Movers(root); return _movers; }

        private static SkyBody FindBody(SkySnapshot s, string id)
        {
            if (id == null) return null;
            var bodies = s.Bodies;
            for (int i = 0; i < bodies.Count; i++) if (string.Equals(bodies[i].Id, id, StringComparison.Ordinal)) return bodies[i];
            return null;
        }

        /// <summary>
        /// The star to name: one already logged (a named star with a logbook entry not named yet; in Easy, where the log
        /// names it, also one named but not reported yet), else Sirius when it is up, else the brightest named star up
        /// now (Sirius when none is: the line then says to skip to tonight).
        /// </summary>
        private SkyBody PickStar(GameRoot root, PlayerProgress p, SkySnapshot s)
        {
            var names = GuideHooks.StarNames(root);
            string id = GuideHooks.StarToName(p, names);
            if (id == null && p.Mode == GameMode.Easy) id = GuideHooks.StarToReport(p, names);
            StarLogged = id != null;
            SkyBody t = null;
            StarDiscovered = false;
            if (id == null)
            {
                t = FindBody(s, SiriusId);
                if (t == null || !SkyQuery.IsVisible(s, t, s.EffectiveNelm))
                {
                    SkyBody best = null;
                    var bodies = s.Bodies;
                    for (int i = 0; i < bodies.Count; i++)
                    {
                        var b = bodies[i];
                        if (b.Type != BodyType.Star || !names.ContainsKey(b.Id) || !SkyQuery.IsVisible(s, b, s.EffectiveNelm)) continue;
                        if (best == null || b.Magnitude < best.Magnitude) best = b;
                    }
                    if (best != null) t = best;
                }
                id = t != null ? t.Id : SiriusId;
            }
            else t = FindBody(s, id);
            StarName = names.TryGetValue(id, out var n) ? n : SiriusName;
            StarDiscovered = p.KnownWords.Contains("Star") || p.Discovered.Contains(id);
            return t;
        }

        // ---- what the player is doing now ----

        private void Poll(GameRoot root, int step, TelescopeController tc)
        {
            if (tc == null) return;
            var t = Target;
            switch (step)
            {
                case GuideFlow.FindMoon:
                    if (TargetUp && t != null && Coords.SeparationDeg(tc.Aim, t.Horizontal) <= AimToleranceDeg) GuideHooks.Raise(GuideEvent.AimedAtMoon, root);
                    break;
                case GuideFlow.OpenScope:
                    if (tc.Mode != TelescopeMode.NakedEye && !tc.Moving) GuideHooks.Raise(GuideEvent.TelescopeOpened, root);
                    break;
                case GuideFlow.Focus:
                    if (tc.Mode == TelescopeMode.Eyepiece && !tc.Moving && TelescopeOptics.InFocus(tc.Focus)) GuideHooks.Raise(GuideEvent.InFocus, root);
                    break;
                case GuideFlow.LookAtSun:
                    if (TargetUp && t != null && tc.Mode != TelescopeMode.NakedEye && !tc.Moving && tc.FilterOn
                        && Coords.SeparationDeg(tc.ScopeAim, t.Horizontal) <= tc.Optics.FovDeg * 0.5)
                        GuideHooks.Raise(GuideEvent.AimedAtSun, root);
                    break;
            }
        }

        // ---- the line ----

        private void UpdateLine(PlayerProgress p, int step, TelescopeController tc, bool live, bool sunAbove)
        {
            int variant = 0; // the focus step away from the eyepiece: 1 = in the finder, 2 = back in the naked eye
            if (step == GuideFlow.Focus && tc != null)
                variant = tc.Mode == TelescopeMode.Finder ? 1 : tc.Mode == TelescopeMode.NakedEye && !tc.Moving ? 2 : 0;
            if (step == GuideFlow.LogPlanetAgain && TooSoon) variant = 3; // 3 = the planet again, too soon
            // not moved yet: 4 = too soon, 5 = log it again, 6 = not up, 7 = a planet that moves, not logged yet
            if (step == GuideFlow.ReportPlanet && NotMovedYet)
                variant = TooSoon ? 4 : !TargetUp ? 6 : Chase == null && double.IsNegativeInfinity(LastLog(p, Target.Id)) ? 7 : 5;
            // 8 = the planet rises later tonight: the line says what the lit Wait until does (not "Skip to tonight.")
            if (Glow == GuideGlow.WaitUntil && !TargetUp && !TooSoon
                && (step == GuideFlow.LogPlanet || step == GuideFlow.LogPlanetAgain || (step == GuideFlow.ReportPlanet && NotMovedYet)))
                variant = 8;
            int money = step == GuideFlow.BuyFilter ? p.Money : 0;
            if (step == _lineStep && variant == _lineVariant && money == _lineMoney && TargetUp == _lineUp && TargetAboveRoofs == _lineAbove
                && live == _lineLive && sunAbove == _lineSunAbove && StarLogged == _lineStarLogged && (p.Mode == GameMode.Easy) == _lineEasy && StarDiscovered == _lineStarDone && ReferenceEquals(StarName, _lineStar)
                && Line != null)
                return;
            _lineStep = step; _lineVariant = variant; _lineMoney = money; _lineUp = TargetUp; _lineAbove = TargetAboveRoofs;
            _lineLive = live; _lineSunAbove = sunAbove; _lineStarLogged = StarLogged; _lineStar = StarName;
            _lineEasy = p.Mode == GameMode.Easy; _lineStarDone = StarDiscovered;
            _ctx.Money = money;
            _ctx.TargetUp = TargetUp;
            _ctx.AboveRoofs = TargetAboveRoofs;
            _ctx.StarName = StarName;
            _ctx.StarLogged = StarLogged;
            _ctx.Easy = p.Mode == GameMode.Easy;
            _ctx.StarDiscovered = StarDiscovered;
            string line;
            switch (variant)
            {
                case 1: line = EyepieceLine; break;
                case 2: line = GuideFlow.OpenScopeLine; break;
                case 3: line = TooSoonLine; break;
                case 4: line = GuideFlow.NextNightLine; break;
                case 5: line = GuideFlow.LogPlanetAgainLine; break;
                case 6: line = GuideFlow.SkipToTonightLine; break;
                case 7: line = GuideFlow.LogPlanetLine; break;
                case 8: line = GuideFlow.RisesLaterLine; break;
                default: line = GuideFlow.Line(step, _ctx); break;
            }
            Show(live ? GuideFlow.ForLive(line, TargetUp, sunAbove) : line); // Live sky: no line asks for a time skip
        }

        private void Show(string line)
        {
            if (!ReferenceEquals(line, Line)) { Line = line; _lineShown = false; }
            if (line == null) _lineStep = -1;
            if (_lineShown || _label == null) return;
            _lineShown = true;
            _label.text = line ?? "";
            if (_panel != null) _panel.style.display = string.IsNullOrEmpty(line) ? DisplayStyle.None : DisplayStyle.Flex;
            if (_skip != null) _skip.style.display = line == null || line == GuideFlow.DoneLine ? DisplayStyle.None : DisplayStyle.Flex;
        }

        // ---- the button to press ----

        private GuideGlow GlowFor(GameRoot root, int step)
        {
            var s = root.Snapshot;
            bool day = s.LightAltDeg > -6.0;
            switch (step)
            {
                case GuideFlow.FindMoon: case GuideFlow.LogMoon:
                    // "Wait until moonrise.", or "Skip to tonight." when it is up but too faint (a daytime crescent)
                    return TargetUp ? GuideGlow.None : TargetAboveRoofs ? GuideGlow.NextNight : GuideGlow.WaitUntil;
                case GuideFlow.ReportPlanet when NotMovedYet:
                    if (TooSoon) return GuideGlow.NextNight;
                    if (TargetUp) return GuideGlow.None;
                    return day || !RisesTonight(root, step, Chase) ? GuideGlow.NextNight : GuideGlow.WaitUntil;
                case GuideFlow.ReportMoon: case GuideFlow.ReportPlanet: case GuideFlow.ReportSun:
                    return GuideGlow.Logbook;
                case GuideFlow.LogPlanet: case GuideFlow.LogPlanetAgain:
                    if (TooSoon) return GuideGlow.PlusHour;
                    if (TargetUp) return GuideGlow.None;
                    return day || !RisesTonight(root, step, step == GuideFlow.LogPlanetAgain ? GuideFlow.PlanetToFind(root.Progress) : null)
                        ? GuideGlow.NextNight : GuideGlow.WaitUntil;
                case GuideFlow.NextNightStep:
                    return GuideGlow.NextNight;
                case GuideFlow.BuyFilter:
                    return GuideGlow.Shop;
                case GuideFlow.LookAtSun: case GuideFlow.LogSun:
                    // the Sun up but behind the roofs: Daytime would land behind them again; Wait until's Daytime clears them
                    if (TargetUp) return GuideGlow.None;
                    return s.Sun != null && s.Sun.Horizontal.AltDeg > 0.0 ? GuideGlow.WaitUntil : GuideGlow.Daytime;
                case GuideFlow.NameStar:
                    if (StarLogged && root.Progress.Mode != GameMode.Easy) return GuideGlow.Chart;
                    return TargetUp ? GuideGlow.None : day ? GuideGlow.NextNight : GuideGlow.WaitUntil;
                case GuideFlow.SaveSpot:
                    return GuideGlow.Spots;
                default:
                    return GuideGlow.None;
            }
        }

        /// <summary>
        /// The planet (only, or any that shows it moves) rises above the roofs before dawn: Wait until, not Next night.
        /// One shared scan, once per game hour, step and planet (not per snapshot).
        /// </summary>
        private bool RisesTonight(GameRoot root, int step, string only)
        {
            long hour = (long)Math.Floor(root.NowJdUt * 24.0);
            var loc = root.CurrentLocation;
            if (hour == _waitHour && step == _waitStep && string.Equals(only, _waitOnly, StringComparison.Ordinal) && ReferenceEquals(loc, _waitLoc))
                return _waitTonight;
            _waitHour = hour; _waitStep = step; _waitOnly = only; _waitLoc = loc;
            RiseSearches++;
            _riseIds.Clear();
            if (only != null) _riseIds.Add(only);
            else
            {
                Movers(root);
                foreach (var id in WaitTargets.PlanetIds) if (_movers.Contains(id)) _riseIds.Add(id);
            }
            _waitTonight = WaitTargets.AnyRisesBeforeDawn(root.NowJdUt, loc, _riseIds);
            return _waitTonight;
        }

        // ---- where to look ----

        private static bool Points(int step) =>
            step == GuideFlow.FindMoon || step == GuideFlow.OpenScope || step == GuideFlow.Focus || step == GuideFlow.LogMoon
            || step == GuideFlow.LogPlanet || step == GuideFlow.LogPlanetAgain || step == GuideFlow.LookAtSun || step == GuideFlow.LogSun
            || step == GuideFlow.NameStar || step == GuideFlow.ReportPlanet;

        /// <summary>easy: the chart step's line says "Find X. Log it." even with the star logged, so the arrow still points.</summary>
        private void UpdateArrow(int step, TelescopeController tc, bool easy)
        {
            var t = Target;
            if (!Points(step) || t == null || !TargetUp || TooSoon || (step == GuideFlow.NameStar && StarLogged && !easy)
                || (step == GuideFlow.ReportPlanet && !NotMovedYet)
                || UiScreens.AnyOpen || (tc != null && tc.Moving))
            {
                _arrow.Hide();
                return;
            }
            float w = GuideArrow.DefaultWidth, h = GuideArrow.DefaultHeight;
            if (_boundTo != null)
            {
                var r = _boundTo.layout;
                if (!float.IsNaN(r.width) && r.width > 1f && r.height > 1f) { w = r.width; h = r.height; }
            }
            bool scope = tc != null && tc.Mode != TelescopeMode.NakedEye;
            double pxPerTan, discDeg = t.AngularDiameterArcsec / 3600.0;
            float field = 0f;
            Horizontal centre;
            ImageOrientation o = ImageOrientation.Upright;
            if (scope)
            {
                field = TelescopeView.FieldFrac * Mathf.Min(w, h) * 0.5f;
                pxPerTan = field / Math.Tan(tc.Optics.FovDeg * Math.PI / 360.0);
                centre = tc.ScopeAim;
                o = tc.Orientation;
            }
            else
            {
                double vfov = tc != null && tc.Look != null && tc.Look.Camera != null ? tc.Look.Camera.fieldOfView : LookController.DefaultFov;
                pxPerTan = h * 0.5 / Math.Tan(vfov * Math.PI / 360.0);
                centre = tc != null ? tc.Aim : new Horizontal(30.0, 180.0);
            }
            float discPx = (float)(discDeg * Math.PI / 180.0 * pxPerTan);
            _arrow.Point(centre, t.Horizontal, pxPerTan, o, w, h, field, discPx);
        }
    }
}
