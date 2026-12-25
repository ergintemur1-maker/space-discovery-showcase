using System;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;

namespace StarDiscovery.Core
{
    public static class SaveGame
    {
        /// <summary>Equatorial is a readonly struct (get-only fields); write it explicitly rather than change its API.</summary>
        private sealed class EquatorialConverter : JsonConverter
        {
            public override bool CanConvert(Type t) => t == typeof(Equatorial);

            public override void WriteJson(JsonWriter w, object value, JsonSerializer s)
            {
                var e = (Equatorial)value;
                w.WriteStartObject();
                w.WritePropertyName("RaDeg"); w.WriteValue(e.RaDeg);
                w.WritePropertyName("DecDeg"); w.WriteValue(e.DecDeg);
                w.WriteEndObject();
            }

            public override object ReadJson(JsonReader r, Type t, object existing, JsonSerializer s)
            {
                var o = Newtonsoft.Json.Linq.JObject.Load(r);
                return new Equatorial((double)o["RaDeg"], (double)o["DecDeg"]);
            }
        }

        /// <summary>
        /// The judged shape used to be a VisibleShape: old saves hold "Point" (a dot) or "SmallDisc" / "LargeDisc"
        /// (a ball; its size is measured, not judged). Writes "Dot" or "Ball".
        /// </summary>
        private sealed class ShapeSeenConverter : JsonConverter
        {
            public override bool CanConvert(Type t) => t == typeof(ShapeSeen) || t == typeof(ShapeSeen?);

            public override void WriteJson(JsonWriter w, object value, JsonSerializer s)
            {
                if (value == null) { w.WriteNull(); return; }
                w.WriteValue(((ShapeSeen)value).ToString());
            }

            public override object ReadJson(JsonReader r, Type t, object existing, JsonSerializer s)
            {
                switch (r.TokenType)
                {
                    case JsonToken.Null:
                        if (t == typeof(ShapeSeen?)) return null;
                        break;
                    case JsonToken.String:
                        switch ((string)r.Value)
                        {
                            case "Dot": case "Point": return ShapeSeen.Dot;
                            case "Ball": case "SmallDisc": case "LargeDisc": return ShapeSeen.Ball;
                        }
                        break;
                    case JsonToken.Integer:
                        switch (Convert.ToInt64(r.Value))
                        {
                            case 0: return ShapeSeen.Dot;
                            case 1: case 2: return ShapeSeen.Ball;
                        }
                        break;
                }
                throw new JsonSerializationException("Unknown judged shape: " + (r.Value ?? "null") + ".");
            }
        }

        private static JsonSerializerSettings Settings()
        {
            var s = new JsonSerializerSettings
            {
                DateTimeZoneHandling = DateTimeZoneHandling.Utc,
                Formatting = Formatting.Indented,
                NullValueHandling = NullValueHandling.Include,
                ObjectCreationHandling = ObjectCreationHandling.Replace,
            };
            s.Converters.Add(new ShapeSeenConverter()); // before StringEnumConverter, which would also take ShapeSeen
            s.Converters.Add(new StringEnumConverter());
            s.Converters.Add(new EquatorialConverter());
            return s;
        }

        private sealed class GuideProbe { public int? GuideStep { get; set; } }

        /// <summary>The old tutorial's last step (TutorialFlow.DoneStep before Plan 4).</summary>
        public const int OldTutorialDone = 6;

        public static string ToJson(PlayerProgress p) => JsonConvert.SerializeObject(p, Settings());

        public static PlayerProgress FromJson(string json)
        {
            var p = JsonConvert.DeserializeObject<PlayerProgress>(json, Settings()) ?? throw new JsonException("Empty save.");
            // A save from before the guide: finished the old tutorial -> guide done; otherwise the guide starts (and catches up).
            var probe = JsonConvert.DeserializeObject<GuideProbe>(json, new JsonSerializerSettings { DateParseHandling = DateParseHandling.None });
            if (probe?.GuideStep == null && p.TutorialStep >= OldTutorialDone) GuideFlow.Skip(p);
            if (p.Focus == null) p.Focus = new System.Collections.Generic.Dictionary<string, double>(); // "Focus": null
            if (p.Logbook != null && p.Logbook.Events == null) p.Logbook.Events = new System.Collections.Generic.List<EventSighting>();
            if (p.Logbook != null && p.Logbook.KeptTries == null) p.Logbook.KeptTries = new System.Collections.Generic.Dictionary<string, KeptTries>();
            if (p.MeteorNotes == null) p.MeteorNotes = new System.Collections.Generic.List<MeteorNote>();
            if (p.SavedSpots == null) p.SavedSpots = new System.Collections.Generic.List<SavedSpot>();
            if (p.PendingCareerRewards == null) p.PendingCareerRewards = new System.Collections.Generic.Dictionary<string, int>();
            if (p.EasyNamed == null) p.EasyNamed = new System.Collections.Generic.HashSet<string>();
            if (p.PendingHalfPay == null) p.PendingHalfPay = new System.Collections.Generic.HashSet<string>();
            if (p.TonightPaid == null) p.TonightPaid = new System.Collections.Generic.HashSet<string>();
            if (p.TonightSeen == null) p.TonightSeen = new System.Collections.Generic.HashSet<string>();
            if (p.Reminders == null) p.Reminders = new System.Collections.Generic.List<Reminder>();
            if (p.GuideFacts == null) p.GuideFacts = new System.Collections.Generic.HashSet<string>();
            return p;
        }
    }
}
