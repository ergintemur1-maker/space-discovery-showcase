using System;
using StarDiscovery.Core;
using UnityEngine;

namespace StarDiscovery.Game
{
    /// <summary>
    /// Advances game time (Progress.JdUt) and provides time skips. In Live sky the time is the real clock
    /// (LiveSkyController): the career clock stands still and the skips do nothing.
    /// Neither the running clock nor a skip (+1 h, Next night, Daytime, a jump) goes past an Almanac reminder's notice
    /// time here (Reminders.NextFire) shown in the mode now: it stops there at 1x, so the notice is not skipped past.
    /// </summary>
    public sealed class GameClock : MonoBehaviour
    {
        public const double StepDays = 5.0 / 1440.0; // 5-minute search step
        public const double MaxSearchDays = 2.0;      // 48 h cap
        public const double DuskSunAltDeg = -12.0;
        public const double DaySunAltDeg = 20.0;

        private double _scale = 1.0;
        private bool _stopped; // the last move stopped at a reminder (ReminderStop is raised once time is set)

        /// <summary>
        /// Raised when the clock or a skip has just stopped at a reminder's notice time (time and snapshot already set):
        /// ReminderRunner fires it at once, so a second skip right after cannot pass it.
        /// </summary>
        public static event Action ReminderStop;

        /// <summary>Valid values: 1, 60, 600. Anything else snaps to 1.</summary>
        public double Scale
        {
            get => _scale;
            set => _scale = !Live && (value == 1.0 || value == 60.0 || value == 600.0) ? value : 1.0;
        }

        private GameRoot Root => GameRoot.Instance != null ? GameRoot.Instance : GetComponent<GameRoot>();

        public double JdUt
        {
            get => Root != null && Root.Progress != null ? Root.NowJdUt : 0.0;
            set { if (Root != null && Root.Progress != null && !Root.IsLive) Root.Progress.JdUt = value; }
        }

        private bool Live => Root != null && Root.IsLive;

        public DateTime LocalTime => Root.CurrentLocation.JdUtToLocal(JdUt);

        private readonly System.Collections.Generic.List<UnityEngine.Object> _heldBy = new System.Collections.Generic.List<UnityEngine.Object>();

        /// <summary>
        /// True while something (the game menu) holds the clock: no game time passes. Scale, the chosen speed, is kept, so
        /// letting go restores it exactly. A holder that was destroyed (a scene change) holds nothing.
        /// </summary>
        public bool Paused
        {
            get
            {
                for (int i = _heldBy.Count - 1; i >= 0; i--)
                    if (_heldBy[i] == null) _heldBy.RemoveAt(i);
                return _heldBy.Count > 0;
            }
        }

        /// <summary>The speed the clock runs at now: 0 while paused, else Scale.</summary>
        public double EffectiveScale => Paused ? 0.0 : _scale;

        /// <summary>Holds the clock for by (once per holder).</summary>
        public void Pause(UnityEngine.Object by)
        {
            if (by != null && !_heldBy.Contains(by)) _heldBy.Add(by);
        }

        /// <summary>Lets go of by's hold; the clock runs again when no one holds it.</summary>
        public void Unpause(UnityEngine.Object by) => _heldBy.Remove(by);

        private void Update() => Tick(Time.deltaTime);

        /// <summary>Advances the career clock by dt real seconds at EffectiveScale (nothing in Live sky: the real clock runs).</summary>
        public void Tick(float dt)
        {
            var root = Root;
            if (root == null || root.Progress == null || root.IsLive) return; // Live sky runs on the real clock
            double scale = EffectiveScale;
            if (scale <= 0.0) return;
            double from = root.Progress.JdUt;
            root.Progress.JdUt = StopAt(from, from + dt * scale / 86400.0);
            RaiseStop();
        }

        public void AdvanceHours(double h)
        {
            if (Live) return;
            JdUt = StopAt(JdUt, JdUt + h / 24.0);
            Root.RebuildSnapshot();
            RaiseStop();
        }

        /// <summary>
        /// Jumps to jdUt (the Almanac's "Go"). Forward only: a moment at or before now leaves time unchanged.
        /// Rebuilds the snapshot at once. Returns whether time moved, true also when it stopped at a reminder (early, or
        /// at once when one is due now).
        /// </summary>
        public bool JumpTo(double jdUt)
        {
            if (Live || double.IsNaN(jdUt) || jdUt <= JdUt) return false;
            JdUt = StopAt(JdUt, jdUt);
            Root.RebuildSnapshot();
            RaiseStop();
            return true;
        }

        public void SkipToNextDusk() => SkipUntil(alt => alt < DuskSunAltDeg);

        public void SkipToDaytime() => SkipUntil(alt => alt > DaySunAltDeg);

        /// <summary>
        /// Moves to the next moment the condition becomes true (a crossing): pressed while it already holds (Next night
        /// at 21:00, Daytime at noon), it goes on to the next one instead of moving 5 minutes.
        /// </summary>
        private void SkipUntil(Func<double, bool> reached)
        {
            if (Live) return;
            var loc = Root.CurrentLocation;
            double start = JdUt;
            bool was = reached(SunAltDeg(start, loc));
            for (double t = StepDays; t <= MaxSearchDays + 1e-9; t += StepDays)
            {
                bool now = reached(SunAltDeg(start + t, loc));
                if (now && !was)
                {
                    JdUt = StopAt(start, start + t);
                    break;
                }
                was = now;
            }
            // If the condition is never met within 48 h (e.g. polar sites) time is left unchanged.
            Root.RebuildSnapshot();
            RaiseStop();
        }

        /// <summary>
        /// Where moving from fromJdUt toward toJdUt stops: at the first reminder notice time in (from, to] of this place
        /// shown in the mode now (Scale drops to 1x), else at toJdUt. A shown one not fired yet whose notice time is
        /// from itself (a skip that just stopped there, before the runner's check) keeps time at from. A reminder hidden
        /// in the mode (its NoticeText is null: a meeting in Hard) does not stop anything.
        /// </summary>
        private double StopAt(double fromJdUt, double toJdUt)
        {
            var root = Root;
            var p = root != null ? root.Progress : null;
            if (p == null || p.Reminders.Count == 0 || root.Content == null) return toJdUt;
            var loc = root.CurrentLocation;
            if (loc == null) return toJdUt;
            if (ShownAt(p, loc, root.Content, fromJdUt)) return Stop(fromJdUt);
            double from = fromJdUt;
            double? f;
            while ((f = Reminders.NextFire(p, loc.Id, from, toJdUt)) != null)
            {
                if (ShownAt(p, loc, root.Content, f.Value)) return Stop(f.Value);
                from = f.Value; // only hidden ones at this moment: go on
            }
            return toJdUt;
        }

        private double Stop(double jdUt)
        {
            _scale = 1.0;
            _stopped = true;
            return jdUt;
        }

        // An unfired reminder of this place whose notice time is jdUt (within Reminders.Eps), shown in the mode now.
        private static bool ShownAt(PlayerProgress p, Location loc, ContentDb c, double jdUt)
        {
            foreach (var r in p.Reminders)
                if (!r.Fired && r.LocationId == loc.Id && Math.Abs(Reminders.FireJdUt(r) - jdUt) <= Reminders.Eps
                    && Reminders.NoticeText(r, jdUt, p.Mode, p, c) != null)
                    return true;
            return false;
        }

        private void RaiseStop()
        {
            if (!_stopped) return;
            _stopped = false;
            ReminderStop?.Invoke();
        }

        /// <summary>Geometric sun altitude; cheap (no star list), accurate enough for twilight thresholds.</summary>
        public static double SunAltDeg(double jdUt, Location loc)
        {
            var eq = SunEphemeris.Position(AstroTime.TT(jdUt));
            double lst = AstroTime.LstDeg(jdUt, loc.LonDegEast);
            return Coords.FromHourAngle(lst - eq.RaDeg, eq.DecDeg, loc.LatDeg).AltDeg;
        }
    }
}
