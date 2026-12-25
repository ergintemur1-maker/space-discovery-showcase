using System;
using System.Globalization;
using StarDiscovery.Core;
using StarDiscovery.Game.Sky;
using UnityEngine.UIElements;

namespace StarDiscovery.Game.UI
{
    /// <summary>
    /// The logbook's rows (LogbookScreen's left pane): entries "#7 — Jupiter" / "#4" with a short sub line and the
    /// distance as light-time, sightings by their title. Also the words and icons the detail pane shares with them.
    /// </summary>
    public static class LogbookRows
    {
        /// <summary>"#7 — Jupiter" once named, "#4" before.</summary>
        public static string EntryTitle(LogRow row) => "#" + row.Number + (row.Name != null ? " — " + row.Name : "");

        /// <summary>"Not identified yet"; the kind once proven ("Star"); named: the kind and, past one look, "· 3 looks".</summary>
        public static string EntrySub(LogRow row, BodyType firstLook)
        {
            if (row.Group == LogGroup.NotIdentified) return LogbookScreen.NotIdentifiedYet;
            string word = KindText(row, firstLook);
            return row.Name != null && row.Looks > 1 ? word + " · " + row.Looks + " looks" : word;
        }

        /// <summary>
        /// The kind a row shows: the word a report proved while it is unnamed (the Sun proven is a "Star" until named),
        /// else the first look's body type word.
        /// </summary>
        public static string KindText(LogRow row, BodyType firstLook) =>
            !row.Named && row.ProvenKind != null ? row.ProvenKind : KindWord(firstLook);

        /// <summary>"Sun", "Moon", "Planet" or "Star".</summary>
        public static string KindWord(BodyType t)
        {
            switch (t)
            {
                case BodyType.Sun: return "Sun";
                case BodyType.Moon: return "Moon";
                case BodyType.Planet: return "Planet";
                default: return "Star";
            }
        }

        /// <summary>The icon class of a sighting: a satellite or a sky event.</summary>
        public static string SightingIcon(bool satellite) => satellite ? "logbook-icon--satellite" : "logbook-icon--event";

        /// <summary>An entry's row; title = the text it shows.</summary>
        public static Button EntryRow(LogRow row, LogEntry e, Action click, out string title)
        {
            var b = RowButton(click);
            Observation first = null, newest = null;
            if (e != null)
                foreach (var o in e.Observations)
                {
                    if (o == null) continue;
                    if (first == null) first = o;
                    if (newest == null || o.JdUt >= newest.JdUt) newest = o;
                }
            // a dot in the colour the gear measured on the newest look (measured, so it gives nothing away)
            var icon = Icon(null);
            if (newest != null) icon.style.backgroundColor = SkyMath.BvToColor(newest.ColorBV);
            b.Add(icon);
            title = EntryTitle(row);
            var (num, unit) = row.LightSeconds != null ? LightTime.Short(row.LightSeconds.Value) : ("", "");
            AddText(b, title, EntrySub(row, first != null ? first.BodyType : BodyType.Star), num, unit);
            return b;
        }

        /// <summary>A sighting's row (satellite or sky event); title = the text it shows.</summary>
        public static Button SightingRow(LogRow row, EventSighting ev, GameRoot root, Action click, out string title)
        {
            var b = RowButton(click);
            bool sat = row.Group == LogGroup.Satellites;
            b.Add(Icon(SightingIcon(sat)));
            var loc = ev != null ? UiText.TimeLocation(ev.LocationId, root.Content, root.CurrentLocation) : null;
            DateTime? local = loc != null ? loc.JdUtToLocal(row.FirstJdUt) : (DateTime?)null;
            string sub;
            string num = "", unit = "";
            if (sat)
            {
                sub = "Satellite" + (local != null ? " · " + UiText.ClockTime(local.Value) : "");
                if (row.HeightKm != null)
                {
                    num = HeightText(row.HeightKm.Value);
                    unit = "km up";
                }
            }
            else sub = "Event" + (local != null ? " · " + UiText.DayMonth(local.Value) : "");
            title = row.Name ?? "";
            AddText(b, title, sub, num, unit);
            return b;
        }

        /// <summary>"420": a height in whole km.</summary>
        public static string HeightText(double km) =>
            Math.Round(km, MidpointRounding.AwayFromZero).ToString("N0", CultureInfo.InvariantCulture);

        private static Button RowButton(Action click)
        {
            var b = new Button(click);
            b.AddToClassList("logbook-entry");
            b.AddToClassList("logbook-row");
            return b;
        }

        /// <summary>A round icon ("logbook-icon"), with cls added when given.</summary>
        public static VisualElement Icon(string cls)
        {
            var icon = new VisualElement { pickingMode = PickingMode.Ignore };
            icon.AddToClassList("logbook-icon");
            if (cls != null) icon.AddToClassList(cls);
            return icon;
        }

        // Title over the sub line; the distance (number over unit) on the right.
        private static void AddText(Button b, string title, string sub, string num, string unit)
        {
            var text = new VisualElement { pickingMode = PickingMode.Ignore };
            text.AddToClassList("logbook-row-text");
            text.Add(RowLabel(title, "logbook-row-title"));
            text.Add(RowLabel(sub, "logbook-row-sub"));
            b.Add(text);
            var dist = new VisualElement { pickingMode = PickingMode.Ignore };
            dist.AddToClassList("logbook-row-dist");
            dist.Add(RowLabel(num, "logbook-row-dist-num"));
            dist.Add(RowLabel(unit, "logbook-row-dist-unit"));
            b.Add(dist);
        }

        private static Label RowLabel(string text, string cls)
        {
            var l = new Label(text) { pickingMode = PickingMode.Ignore };
            l.AddToClassList(cls);
            return l;
        }
    }
}
