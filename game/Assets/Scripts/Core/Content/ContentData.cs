using System;
using System.Collections.Generic;

namespace StarDiscovery.Core
{
    /// <summary>A kind of object = a word the player learns (Star, Planet, Moon...).</summary>
    public sealed class KindDef
    {
        public string Word { get; set; }
        public int FirstFindReward { get; set; }
        public string CardLine { get; set; }
        public string ArticleId { get; set; }
        /// <summary>E.g. "moon"; null when the kind has no single canonical body.</summary>
        public string CanonicalBodyId { get; set; }
    }

    public sealed class CuratedObject
    {
        public string BodyId { get; set; }
        public string Name { get; set; }
        public string Word { get; set; }
        public int Reward { get; set; }
        /// <summary>Empty = derive accepted colours from B-V.</summary>
        public ColorClue[] AcceptedColors { get; set; } = new ColorClue[0];
        public string CardLine { get; set; }
        /// <summary>Congrats card title on discovery; null = "Congrats! You discovered " + Name.</summary>
        public string CardTitle { get; set; }
        public string ArticleId { get; set; }
        /// <summary>Easy look line after the name; null = none.</summary>
        public string WowLine { get; set; }
        /// <summary>Normal look line; null = none.</summary>
        public string HintLine { get; set; }
        /// <summary>Tonight / Almanac line in place of an unknown name ("A steady golden light"); null = none.</summary>
        public string TonightHint { get; set; }
        /// <summary>Its colour to the eye, 1-2 lower-case words ("golden", "blue-white"), for meeting lines; null = none.</summary>
        public string Colour { get; set; }

        public string DiscoveryTitle => !string.IsNullOrEmpty(CardTitle) ? CardTitle : "Congrats! You discovered " + Name;
    }

    public enum ItemKind { Telescope, Eyepiece, Filter, Book, Location }

    public sealed class ShopItem
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public ItemKind Kind { get; set; }
        public int Price { get; set; }
        public string[] Grants { get; set; } = new string[0];
    }

    public sealed class EncyclopediaEntry
    {
        public string Id { get; set; }
        public string Title { get; set; }
        public string CardLine { get; set; }
        public string Article { get; set; }
    }

    public sealed class GameConfig
    {
        public int StartMoney { get; set; }
        public string StartLocationId { get; set; }
        public string StarterTelescopeId { get; set; }
        public string[] StarterEyepieceIds { get; set; } = new string[0];
        public DateTime StartUtc { get; set; }
    }

    public sealed class ContentData
    {
        public List<KindDef> Kinds { get; set; } = new List<KindDef>();
        public List<CuratedObject> Objects { get; set; } = new List<CuratedObject>();
        public List<ShopItem> Shop { get; set; } = new List<ShopItem>();
        public List<Location> Locations { get; set; } = new List<Location>();
        /// <summary>Live sky's home view (mask, scope stand, glare); LiveSky.LocationFor puts it at the player's spot.</summary>
        public Location LiveHome { get; set; }
        public List<TelescopeSpec> Telescopes { get; set; } = new List<TelescopeSpec>();
        public List<EyepieceSpec> Eyepieces { get; set; } = new List<EyepieceSpec>();
        public List<EncyclopediaEntry> Encyclopedia { get; set; } = new List<EncyclopediaEntry>();
        public GameConfig Config { get; set; } = new GameConfig();
    }
}
