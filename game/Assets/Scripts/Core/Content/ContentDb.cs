using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;

namespace StarDiscovery.Core
{
    public sealed class ContentDb
    {
        private readonly Dictionary<string, KindDef> _kinds;
        private readonly Dictionary<string, CuratedObject> _curated;
        private readonly Dictionary<string, ShopItem> _items;
        private readonly Dictionary<string, Location> _locations;
        private readonly Dictionary<string, TelescopeSpec> _telescopes;
        private readonly Dictionary<string, EyepieceSpec> _eyepieces;

        public ContentData Data { get; }

        public ContentDb(ContentData d)
        {
            Data = d ?? throw new ArgumentNullException(nameof(d));
            _kinds = Index(d.Kinds, k => k.Word, "kind");
            _curated = Index(d.Objects, o => o.BodyId, "curated object");
            _items = Index(d.Shop, i => i.Id, "shop item");
            _locations = Index(d.Locations, l => l.Id, "location");
            _telescopes = Index(d.Telescopes, t => t.Id, "telescope");
            _eyepieces = Index(d.Eyepieces, e => e.Id, "eyepiece");
        }

        private static Dictionary<string, T> Index<T>(List<T> list, Func<T, string> key, string what)
        {
            var map = new Dictionary<string, T>(StringComparer.Ordinal);
            if (list == null) return map;
            foreach (var x in list)
            {
                var k = key(x);
                if (k == null) throw new InvalidOperationException("Missing id on " + what + ".");
                if (map.ContainsKey(k)) throw new InvalidOperationException("Duplicate " + what + " id: " + k);
                map[k] = x;
            }
            return map;
        }

        private static T Get<T>(Dictionary<string, T> map, string id) where T : class
        {
            if (id == null) return null;
            return map.TryGetValue(id, out var v) ? v : null;
        }

        public string TrueWord(string bodyId)
        {
            if (bodyId == "moon") return "Moon";
            if (bodyId == "sun") return "Star";
            if (bodyId != null && bodyId.StartsWith("planet:", StringComparison.Ordinal)) return "Planet";
            if (bodyId != null && bodyId.StartsWith("hr:", StringComparison.Ordinal)) return "Star";
            throw new ArgumentException("Unknown body id: " + bodyId, nameof(bodyId));
        }

        public CuratedObject Curated(string bodyId) => Get(_curated, bodyId);
        public KindDef Kind(string word) => Get(_kinds, word);
        public ShopItem Item(string id) => Get(_items, id);
        public Location Location(string id) => Get(_locations, id);
        /// <summary>The Live sky home view template (content "LiveHome"); null in content without it.</summary>
        public Location LiveHome => Data.LiveHome;

        /// <summary>A career location, or the Live sky home view template for LiveSky.LocationId (scenes in edit mode).</summary>
        public Location LocationOrHome(string id) => Location(id) ?? (id == LiveSky.LocationId ? LiveHome : null);
        public TelescopeSpec Telescope(string id) => Get(_telescopes, id);
        public EyepieceSpec Eyepiece(string id) => Get(_eyepieces, id);

        public static ContentDb FromJson(string json)
        {
            var settings = new JsonSerializerSettings { DateTimeZoneHandling = DateTimeZoneHandling.Utc };
            settings.Converters.Add(new StringEnumConverter());
            var data = JsonConvert.DeserializeObject<ContentData>(json, settings);
            return new ContentDb(data ?? new ContentData());
        }
    }
}
