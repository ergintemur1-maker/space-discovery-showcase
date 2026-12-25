using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace StarDiscovery.Core
{
    /// <summary>
    /// An Almanac reminder: the event id, the place it was set at and a copy of the Almanac row (times, kind, bodies),
    /// so it still fires when the row is no longer listed. Its words are made at fire time for the mode then.
    /// </summary>
    public sealed class Reminder
    {
        public string Id { get; set; }
        public string LocationId { get; set; }
        public AlmanacEntry Event { get; set; }
        public bool Fired { get; set; }
    }

    /// <summary>Setting, firing and wording reminders. Time is Julian Day UT; a place's own clock (career or Live sky).</summary>
    public static class Reminders
    {
        /// <summary>The notice comes 10 min of game time before the start.</summary>
        public const double LeadDays = 10.0 / 1440.0;

        /// <summary>
        /// Julian Days near 2.46e6 only resolve to ~0.5 ns of a day; "exactly 10 min before" must still count. The one
        /// tolerance for reminder times (GameClock's stops, ReminderRunner's checks).
        /// </summary>
        public const double Eps = 1e-8;

        /// <summary>Whether the reminder for this event is set at this place (a shower or eclipse has one id everywhere).</summary>
        public static bool IsSet(PlayerProgress p, string eventId, string locationId) =>
            p.Reminders.Any(r => r.Id == eventId && r.LocationId == locationId);

        /// <summary>Sets the reminder at this place (a copy of the row) or removes it; returns the new state.</summary>
        public static bool Toggle(PlayerProgress p, AlmanacEntry e, string locationId)
        {
            int at = p.Reminders.FindIndex(r => r.Id == e.Id && r.LocationId == locationId);
            if (at >= 0) { p.Reminders.RemoveAt(at); return false; }
            p.Reminders.Add(new Reminder { Id = e.Id, LocationId = locationId, Event = Copy(e) });
            return true;
        }

        public static double FireJdUt(Reminder r) => r.Event.JdUt - LeadDays;

        /// <summary>The unfired reminders of this place whose notice time has come and whose event has not ended, by start; marks them Fired.</summary>
        public static List<Reminder> Due(PlayerProgress p, string locationId, double nowJdUt)
        {
            var due = p.Reminders
                .Where(r => !r.Fired && r.LocationId == locationId && FireJdUt(r) <= nowJdUt + Eps && nowJdUt <= r.Event.EndJdUt + Eps)
                .OrderBy(r => r.Event.JdUt).ToList();
            foreach (var r in due) r.Fired = true;
            return due;
        }

        /// <summary>The earliest unfired notice time of this place in (from, to]; null when none.</summary>
        public static double? NextFire(PlayerProgress p, string locationId, double fromJdUt, double toJdUt)
        {
            double? best = null;
            foreach (var r in p.Reminders)
            {
                if (r.Fired || r.LocationId != locationId) continue;
                double f = FireJdUt(r);
                if (f > fromJdUt && f <= toJdUt && (best == null || f < best)) best = f;
            }
            return best;
        }

        /// <summary>Drops reminders that ended on their own clock (Live sky ones on the live clock).</summary>
        public static void Prune(PlayerProgress p, double careerJdUt, double liveJdUt) =>
            p.Reminders.RemoveAll(r => r.Event.EndJdUt < (r.LocationId == LiveSky.LocationId ? liveJdUt : careerJdUt));

        /// <summary>"Station passes in 10 min, west." / "... now, west."; null when the mode hides the event.</summary>
        public static string NoticeText(Reminder r, double nowJdUt, GameMode m, PlayerProgress p, ContentDb c)
        {
            string title = EventLines.AlmanacTitle(r.Event, m, p, c);
            if (title == null) return null;
            string where = EventLines.Where(r.Event.AzDeg);
            string tail = where == null ? "." : ", " + where + ".";
            if (nowJdUt >= r.Event.JdUt) return title + " now" + tail;
            int n = Math.Max(1, (int)Math.Ceiling((r.Event.JdUt - nowJdUt) * 1440.0 - 1e-6));
            return title + " in " + n.ToString(CultureInfo.InvariantCulture) + " min" + tail;
        }

        private static AlmanacEntry Copy(AlmanacEntry e) => new AlmanacEntry
        {
            Id = e.Id, Kind = e.Kind, BodyIds = (e.BodyIds ?? new string[0]).ToArray(),
            AzDeg = e.AzDeg, EndAzDeg = e.EndAzDeg, Title = e.Title, JdUt = e.JdUt, EndJdUt = e.EndJdUt,
            LogJdUt = e.LogJdUt, Line = e.Line,
        };
    }
}
