using System.Collections.Generic;

namespace StarDiscovery.Core
{
    public sealed class PlayerProgress
    {
        public int Money { get; set; }
        /// <summary>Easy / Normal / Hard (saved as text).</summary>
        public GameMode Mode { get; set; } = GameMode.Normal;
        /// <summary>The mode picker was answered. True by default so an old save loads as chosen; NewGame sets false.</summary>
        public bool ModeChosen { get; set; } = true;
        /// <summary>Body ids the Easy line has named (career and Live sky): they pay the Easy rate in any mode.</summary>
        public HashSet<string> EasyNamed { get; set; } = new HashSet<string>();
        public int Reputation { get; set; }
        public HashSet<string> KnownWords { get; set; } = new HashSet<string>();
        public HashSet<string> KnownNames { get; set; } = new HashSet<string> { "Sun", "Moon" };
        public HashSet<string> Discovered { get; set; } = new HashSet<string>();
        public HashSet<string> Owned { get; set; } = new HashSet<string>();
        public string LocationId { get; set; }
        public string TelescopeId { get; set; }
        public string EyepieceId { get; set; }
        public bool SolarFilterOn { get; set; }
        public Logbook Logbook { get; set; } = new Logbook();
        public double JdUt { get; set; }
        /// <summary>Old tutorial (before Plan 4); kept so old saves load. 6 = finished (the guide is then marked done).</summary>
        public int TutorialStep { get; set; }
        /// <summary>The guide's current step (GuideFlow; 0 = "Look up. Find the Moon.").</summary>
        public int GuideStep { get; set; }
        /// <summary>The guide is over (finished or skipped).</summary>
        public bool GuideDone { get; set; }
        /// <summary>"Replay guide" is running: only what cannot be done twice is skipped.</summary>
        public bool GuideReplay { get; set; }
        /// <summary>Guide steps once done stay done after a delete: "sun" (the Sun done), "star" (a star named).</summary>
        public HashSet<string> GuideFacts { get; set; } = new HashSet<string>();
        /// <summary>Saved telescope spots (SavedSpots.Max at most).</summary>
        public List<SavedSpot> SavedSpots { get; set; } = new List<SavedSpot>();
        /// <summary>Where the star chart was last left (J2000); null = never opened in this game.</summary>
        public Equatorial? ChartCentre { get; set; }
        /// <summary>Focus position per scope+eyepiece (see TelescopeOptics.FocusKey); missing key = TelescopeOptics.InitialDefocus.</summary>
        public Dictionary<string, double> Focus { get; set; } = new Dictionary<string, double>();
        public bool SeenFlipTip { get; set; }
        /// <summary>Meteors clicked tonight (MeteorSighting), for tracing them back on the chart; older nights are dropped.</summary>
        public List<MeteorNote> MeteorNotes { get; set; } = new List<MeteorNote>();
        /// <summary>Live sky: the player's own spot (rounded to 0.1 deg); null until picked. Stored only here.</summary>
        public LiveSpot LiveSpot { get; set; }
        /// <summary>Live sky: NELM of the sky picked with the spot (LiveSky.Nelm); 0 until picked.</summary>
        public double LiveSkyNelm { get; set; }
        /// <summary>Live sky: when the spot was set or last moved (UTC, the PC clock).</summary>
        public System.DateTime? LiveSpotSetUtc { get; set; }
        /// <summary>Live sky: moves made after the first pick (LiveSky.MaxMoves allowed).</summary>
        public int LiveSpotMoves { get; set; }
        /// <summary>"Live sky: no money." was shown once.</summary>
        public bool SeenLiveNoMoney { get; set; }
        /// <summary>Live sky first finds whose money waits for the first career find of the same thing (LiveSky keys).</summary>
        public Dictionary<string, int> PendingCareerRewards { get; set; } = new Dictionary<string, int>();
        /// <summary>PendingCareerRewards keys earned at the Easy rate (in Easy, or for a body the Easy line named): paid half in any mode.</summary>
        public HashSet<string> PendingHalfPay { get; set; } = new HashSet<string>();
        /// <summary>Tonight bonuses paid (Tonight.PaidKey: "tonight:&lt;location&gt;:&lt;night&gt;:&lt;item&gt;").</summary>
        public HashSet<string> TonightPaid { get; set; } = new HashSet<string>();
        /// <summary>Where and which nights Tonight's card was shown (Tonight.SeenKey: "&lt;location&gt;:&lt;night&gt;"); old nights are dropped.</summary>
        public HashSet<string> TonightSeen { get; set; } = new HashSet<string>();
        /// <summary>Almanac reminders (Reminders): each fires 10 min before its event, once.</summary>
        public List<Reminder> Reminders { get; set; } = new List<Reminder>();
    }
}
