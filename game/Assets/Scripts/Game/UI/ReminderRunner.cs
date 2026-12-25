using System.Collections.Generic;
using StarDiscovery.Core;
using UnityEngine;

namespace StarDiscovery.Game.UI
{
    /// <summary>
    /// Almanac reminders in the game (Plan 6 spec §5, §6b), on Tonight's card object. Every CheckSeconds of real time it
    /// fires the reminders due here (Reminders.Due on the place's own clock: the career clock, or the real clock in Live
    /// sky): one shown in the mode now drops the clock to 1× at once (it stays there) and waits its turn; one hidden in
    /// the mode (a meeting in Hard) is used up quietly, with no notice and no change of speed. The firing is saved. While
    /// no screen is open the first waiting one is shown on the HUD for NoticeSeconds, the next only after that. Its words
    /// are made when it is shown (Reminders.NoticeText for the mode and the time then); one whose event is over, or now
    /// hidden, or no longer set (bell off, pruned), is dropped. A skip that stops at a reminder (GameClock.ReminderStop)
    /// runs a check at once, so a second skip right after cannot pass it. Works without a scene (tests call Tick).
    /// </summary>
    public sealed class ReminderRunner : MonoBehaviour
    {
        public const float CheckSeconds = 0.5f;
        public const float NoticeSeconds = 4f;

        private GameRoot _root;
        private Hud _hud;
        private readonly List<Reminder> _queue = new List<Reminder>();
        private double _nextCheck = double.NegativeInfinity, _nextShow = double.NegativeInfinity;

        public GameRoot Root { get => _root != null ? _root : GameRoot.Instance; set => _root = value; }

        /// <summary>The HUD the notices go to (the scene's, found once; tests set it).</summary>
        public Hud Hud
        {
            get
            {
                if (_hud == null) _hud = FindFirstObjectByType<Hud>();
                return _hud;
            }
            set => _hud = value;
        }

        /// <summary>Fired reminders waiting to be shown.</summary>
        public int Queued => _queue.Count;
        /// <summary>The last notice shown, or null.</summary>
        public string LastShown { get; private set; }

        private void OnEnable() => GameClock.ReminderStop += OnReminderStop;

        private void OnDisable() => GameClock.ReminderStop -= OnReminderStop;

        // the clock just stopped at a reminder: fire it now, not at the next check
        private void OnReminderStop()
        {
            if (this == null) return; // destroyed
            Tick(Time.realtimeSinceStartupAsDouble);
        }

        private void Update()
        {
            double now = Time.realtimeSinceStartupAsDouble;
            if (now < _nextCheck) return;
            _nextCheck = now + CheckSeconds;
            Tick(now);
        }

        /// <summary>One check at realNow (real seconds): fires what is due, then shows the next notice when it may.</summary>
        public void Tick(double realNow)
        {
            var root = Root;
            if (root == null || root.Progress == null || root.Content == null) return;
            var loc = root.CurrentLocation;
            if (loc == null) return;
            var p = root.Progress;
            double now = root.NowJdUt;
            if (AnyDue(p, loc.Id, now))
            {
                var due = Reminders.Due(p, loc.Id, now);
                bool shown = false;
                foreach (var r in due)
                {
                    if (Reminders.NoticeText(r, now, p.Mode, p, root.Content) == null) continue; // hidden in the mode
                    _queue.Add(r);
                    shown = true;
                }
                if (shown && !root.IsLive && root.Clock != null) root.Clock.Scale = 1.0;
                if (due.Count > 0) root.Save();
            }
            Show(root, realNow);
        }

        // Reminders.Due's rule without its list: an unfired one of this place whose notice time has come and whose event has not ended.
        private static bool AnyDue(PlayerProgress p, string locationId, double nowJdUt)
        {
            foreach (var r in p.Reminders)
                if (!r.Fired && r.LocationId == locationId && Reminders.FireJdUt(r) <= nowJdUt + Reminders.Eps && nowJdUt <= r.Event.EndJdUt + Reminders.Eps)
                    return true;
            return false;
        }

        private void Show(GameRoot root, double realNow)
        {
            if (realNow < _nextShow || UiScreens.AnyOpen) return;
            var p = root.Progress;
            double now = root.NowJdUt;
            while (_queue.Count > 0)
            {
                var r = _queue[0];
                _queue.RemoveAt(0);
                if (!p.Reminders.Contains(r)) continue; // the bell was turned off, or it was pruned
                if (now > r.Event.EndJdUt) continue; // over while a screen was open
                string text = Reminders.NoticeText(r, now, p.Mode, p, root.Content);
                if (text == null) continue; // the mode changed meanwhile
                var hud = Hud;
                if (hud != null) hud.ShowNotice(text, NoticeSeconds);
                else UiScreens.ShowNotice(text);
                LastShown = text;
                _nextShow = realNow + NoticeSeconds;
                return;
            }
        }
    }
}
