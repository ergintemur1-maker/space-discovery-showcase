using System;
using System.IO;
using StarDiscovery.Core;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace StarDiscovery.Game
{
    [RequireComponent(typeof(GameClock))]
    public sealed class GameRoot : MonoBehaviour
    {
        public const float AutosaveSeconds = 30f;
        public const double SnapshotGameSeconds = 0.25;
        public const float SnapshotRealSecondsFast = 0.1f;

        public static GameRoot Instance { get; private set; }

        public ContentDb Content { get; private set; }
        public StarCatalog Catalog { get; private set; }
        /// <summary>Per-star facts for the look line (Resources/Data/star_facts.csv); null when the file is missing.</summary>
        public StarFacts Facts { get; private set; }
        /// <summary>The named stars a close meeting can be about (NamedStar.FromContent); Tonight and the Almanac use them.</summary>
        public System.Collections.Generic.IReadOnlyList<NamedStar> NamedStars { get; private set; } = new NamedStar[0];
        public SkyModel Sky { get; private set; }
        public PlayerProgress Progress { get; private set; }
        public SkySnapshot Snapshot { get; private set; }
        public GameClock Clock { get; private set; }
        /// <summary>Live sky (Plan 3 Task 6): the real-clock mode at the player's own spot; on this object.</summary>
        public LiveSkyController Live { get; private set; }
        /// <summary>True while Live sky is on: the sky is the real now at the player's spot, the career is not touched.</summary>
        public bool IsLive => Live != null && Live.Active;
        /// <summary>Real satellites for Live sky (Plan 3 Task 7): the CelesTrak cache; on this object.</summary>
        public StarDiscovery.Game.Sky.TleCache Satellites { get; private set; }
        /// <summary>The instant the sky shows: the real clock in Live sky, else the career clock (Progress.JdUt).</summary>
        public double NowJdUt => IsLive ? Live.JdUt : Progress.JdUt;
        /// <summary>The player's spot in Live sky, else the career location.</summary>
        public Location CurrentLocation => IsLive ? Live.Location : Content.Location(Progress.LocationId);

        /// <summary>The logbook's search, sort, place and group: kept while the game runs (across scenes), not saved.</summary>
        public LogQuery LogbookQuery { get; } = new LogQuery();

        /// <summary>Overridable (tests). Defaults to persistentDataPath/save.json.</summary>
        public string SavePath { get; set; }

        /// <summary>
        /// Editor only: a SessionState string that, when set, replaces the default save path in Play mode, so a test
        /// run (MCP, playtest) plays a temp save and never touches the real one. Clear it after the run.
        /// </summary>
        public const string EditorSavePathKey = "StarDiscovery.SavePathOverride";

        public event Action<ReportResult> OnReport;

        private float _sinceAutosave;
        private float _sinceSnapshotReal;
        private bool _booted;
        private bool _duplicate;
        private bool _recoveryFailed;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                _duplicate = true;
                Destroy(gameObject);
                return;
            }
            Instance = this;
            if (Application.isPlaying) DontDestroyOnLoad(gameObject);
            Boot();
        }

        private void Start()
        {
            // The Boot scene only holds GameRoot: go on to the saved location's scene.
            if (!Application.isPlaying || Instance != this) return;
            if (SceneManager.GetActiveScene().name != "Boot") return;
            string scene = "Loc_" + Progress.LocationId;
            if (Application.CanStreamedLevelBeLoaded(scene)) SceneManager.LoadScene(scene);
            else Debug.LogError("Scene " + scene + " is not in Build Settings.");
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        // After a script reload in Play mode the statics are reset and the non-serialized state (Progress, Snapshot,
        // Content...) is gone while the GameObject lives on: recover as soon as the component is enabled again.
        private void OnEnable()
        {
            if (Application.isPlaying && !_duplicate) EnsureReady();
        }

        /// <summary>
        /// True when this is the live GameRoot with all state loaded. If the state was lost (a script reload in Play
        /// mode keeps the object but drops Instance, Progress, Snapshot and the loaded data), it re-registers as
        /// Instance and boots again from the save file. Never throws; a failed recovery is logged once.
        /// </summary>
        public bool EnsureReady()
        {
            if (_duplicate) return false;
            if (Instance == null) Instance = this;
            if (Instance != this) return false;
            if (_booted && Progress != null && Snapshot != null && Content != null && Catalog != null && Sky != null && Clock != null)
                return true;
            if (_recoveryFailed) return false;
            Debug.LogWarning("GameRoot lost its state (script reload?); loading again from the save.");
            _booted = false;
            try
            {
                Boot();
                return true;
            }
            catch (Exception e)
            {
                _recoveryFailed = true;
                Debug.LogException(e);
                return false;
            }
        }

        /// <summary>Loads data, save and first snapshot. Runs once; public so tests can drive it without Awake.</summary>
        public void Boot()
        {
            if (_booted) return;
            Clock = GetComponent<GameClock>();
            Live = GetComponent<LiveSkyController>();
            if (Live == null) Live = gameObject.AddComponent<LiveSkyController>();
            Satellites = GetComponent<StarDiscovery.Game.Sky.TleCache>();
            if (Satellites == null) Satellites = gameObject.AddComponent<StarDiscovery.Game.Sky.TleCache>();
#if UNITY_EDITOR
            if (string.IsNullOrEmpty(SavePath))
            {
                string over = UnityEditor.SessionState.GetString(EditorSavePathKey, "");
                if (!string.IsNullOrEmpty(over)) SavePath = over;
            }
#endif
            if (string.IsNullOrEmpty(SavePath)) SavePath = Path.Combine(Application.persistentDataPath, "save.json");
            LoadData();
            MeteorShowers.RegisterAlmanac(); // the shower peaks join the Almanac (Register keeps one copy)
            SkyEvents.RegisterAlmanac(NamedStars); // meetings, Algol's dips, planets at their best
            StationPasses.RegisterAlmanac();
            StationPasses.LiveStations = LiveStations; // Live sky passes: the feed's fresh satellites
            SkyEvents.BestApertureMm = BestApertureMm; // the Almanac sees what Tonight sees (ruling R11)
            LoadOrNew();
            RebuildSnapshot();
            _booted = true;
        }

        /// <summary>The satellites of the feed's current fresh source; null when there is none (or this root is gone).</summary>
        private System.Collections.Generic.IReadOnlyList<RealSatellite> LiveStations()
        {
            if (this == null || Satellites == null) return null;
            var src = Satellites.LiveSource as RealSatelliteSource;
            return src != null && src.Count > 0 ? src.Satellites : null;
        }

        /// <summary>The best telescope owned, aperture mm (Tonight.BestApertureMm); 0 without a game (or this root is gone).</summary>
        private double BestApertureMm() => this != null ? Tonight.BestApertureMm(Progress, Content) : 0.0;

        private void LoadData()
        {
            var contentAsset = Resources.Load<TextAsset>("Data/content");
            var starsAsset = Resources.Load<TextAsset>("Data/bsc5");
            if (contentAsset == null || starsAsset == null)
                throw new InvalidOperationException("Missing Resources/Data/content.json or bsc5.csv");
            Content = ContentDb.FromJson(contentAsset.text);
            using (var reader = new StringReader(starsAsset.text))
                Catalog = StarCatalog.LoadCsv(reader);
            Sky = new SkyModel(Catalog);
            // The look line's star facts: optional (without them plain stars get no line).
            var factsAsset = Resources.Load<TextAsset>("Data/star_facts");
            Facts = null;
            if (factsAsset != null)
                using (var reader = new StringReader(factsAsset.text))
                    Facts = StarFacts.Load(reader, Catalog);
            NamedStars = NamedStar.FromContent(Content, Catalog);
        }

        public void LoadOrNew()
        {
            Progress = null;
            if (File.Exists(SavePath))
            {
                try
                {
                    var p = SaveGame.FromJson(File.ReadAllText(SavePath));
                    if (Content.Location(p.LocationId) == null)
                        throw new InvalidDataException("Unknown location " + p.LocationId);
                    Progress = p;
                }
                catch (Exception e)
                {
                    string kept = SetAsideUnreadable(SavePath);
                    Debug.LogWarning("Save file unreadable, starting a new game: " + e.Message
                        + (kept != null ? " The old file is kept as " + kept : " The old file could not be moved."));
                }
            }
            if (Progress == null) Progress = NewGame.Create(Content);
            GuideFlow.Refresh(Progress); // the guide catches up with the save (an old save, or one from before a fix)
        }

        /// <summary>
        /// Moves an unreadable save to "save.json.corrupt-N" (the first free N, from 1) so the next autosave cannot
        /// overwrite it. Returns the new path, or null when the move failed.
        /// </summary>
        public static string SetAsideUnreadable(string savePath)
        {
            try
            {
                for (int n = 1; n < 10000; n++)
                {
                    string dest = savePath + ".corrupt-" + n;
                    if (File.Exists(dest)) continue;
                    File.Move(savePath, dest);
                    return dest;
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("Could not set the unreadable save aside: " + e.Message);
            }
            return null;
        }

        /// <summary>Writes the save; never throws. Returns false (and logs a warning) on failure.</summary>
        public bool Save()
        {
            _sinceAutosave = 0f; // always reset so a failing disk does not retry every frame
            if (Progress == null) return false;
            try
            {
                string dir = Path.GetDirectoryName(SavePath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                string tmp = SavePath + ".tmp";
                File.WriteAllText(tmp, SaveGame.ToJson(Progress));
                if (File.Exists(SavePath)) File.Replace(tmp, SavePath, SavePath + ".bak");
                else File.Move(tmp, SavePath);
                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning("Save failed: " + e.Message);
                return false;
            }
        }

        /// <summary>savePath + ".backup-N", the first N from 1 that is free (".bak" stays File.Replace's own).</summary>
        public static string BackupPathFor(string savePath)
        {
            for (int n = 1; ; n++)
            {
                string dest = savePath + ".backup-" + n;
                if (!File.Exists(dest)) return dest;
            }
        }

        /// <summary>
        /// Starts over: saves, keeps that save as BackupPathFor (never overwriting a file), leaves Live sky, makes a new
        /// game (no mode chosen: the picker opens in the new scene), saves it. Returns the backup path, null when there
        /// was no save file. Throws IOException when the first save fails (the backup would hold older progress) or the
        /// backup cannot be copied; either way before anything is changed (same game, still in Live sky if it was).
        /// </summary>
        public string StartNewGame()
        {
            bool hadSave = File.Exists(SavePath); // before the save below makes one
            if (!Save()) throw new IOException("Could not save before starting over; nothing changed.");
            string backup = null;
            if (hadSave)
            {
                backup = BackupPathFor(SavePath);
                File.Copy(SavePath, backup, false);
            }
            if (IsLive) Live.Leave();
            Progress = NewGame.Create(Content);
            if (Clock != null) Clock.Scale = 1.0;
            GuideFlow.Refresh(Progress);
            Save();
            RebuildSnapshot();
            StarDiscovery.Game.UI.GuideHooks.Reapply(this);
            if (Application.isPlaying)
            {
                string scene = "Loc_" + Progress.LocationId;
                if (Application.CanStreamedLevelBeLoaded(scene)) SceneManager.LoadScene(scene);
            }
            return backup;
        }

        /// <summary>Call after a purchase (or any other progress change) to persist immediately.</summary>
        public void NotifyProgressChanged() => Save();

        public void RebuildSnapshot()
        {
            Snapshot = Sky.At(NowJdUt, CurrentLocation);
            _sinceSnapshotReal = 0f;
        }

        /// <summary>True when the location exists and its scene "Loc_id" is in the build (MoveTo would work).</summary>
        public bool CanMoveTo(string locationId) =>
            Content != null && Content.Location(locationId) != null && SceneInBuild("Loc_" + locationId);

        private static bool SceneInBuild(string scene)
        {
#if UNITY_EDITOR
            // Edit mode (tests): CanStreamedLevelBeLoaded is false there, so read the build settings instead.
            if (!Application.isPlaying)
            {
                foreach (var s in UnityEditor.EditorBuildSettings.scenes)
                    if (s.enabled && System.IO.Path.GetFileNameWithoutExtension(s.path) == scene) return true;
                return false;
            }
#endif
            return Application.CanStreamedLevelBeLoaded(scene);
        }

        public void MoveTo(string locationId)
        {
            if (Content.Location(locationId) == null) throw new ArgumentException("Unknown location " + locationId);
            string scene = "Loc_" + locationId;
            if (!CanMoveTo(locationId))
            {
                Debug.LogError("Scene " + scene + " is not in Build Settings; staying put.");
                return;
            }
            if (IsLive)                           // no office moves in Live sky (knowledge only)
            {
                StarDiscovery.Game.UI.UiScreens.ShowNotice(LiveSky.NotInLiveText);
                return;
            }
            Progress.LocationId = locationId;
            RebuildSnapshot();
            Save();
            SceneManager.LoadScene(scene);
        }

        public ReportResult SubmitReport(Report r)
        {
            var entry = Progress.Logbook.Find(r.EntryNumber);
            if (entry == null) throw new ArgumentException("No logbook entry " + r.EntryNumber);
            // Submit follows the entry: Live-only entries pay later, in the career; tries count on the entry's night
            var result = ReportJudge.Submit(r, Progress, Content, TypeOf(entry.BodyId), Live.ChartNight(entry));
            Save();
            OnReport?.Invoke(result);
            StarDiscovery.Game.UI.GuideHooks.Reported(this, entry, result);
            return result;
        }

        /// <summary>A logbook entry was deleted (its number): screens holding it let go.</summary>
        public static event Action<int> EntryDeleted;

        /// <summary>Tests: drops every EntryDeleted listener (screens destroyed by earlier tests).</summary>
        public static void ResetEntryDeleted() => EntryDeleted = null;

        /// <summary>
        /// Deletes logbook entry number for good (Logbook.Delete: rewards, names and tries already earned stay) with the
        /// pictures of its looks (Snapshots.Delete). On a delete: saves, tells the screens (EntryDeleted), then lets the
        /// guide look at the save again. False when there is no such entry.
        /// </summary>
        public bool DeleteEntry(int number)
        {
            var entry = Progress?.Logbook.Find(number);
            if (entry == null) return false;
            Snapshots.Delete(this, entry);
            if (!Progress.Logbook.Delete(number)) return false;
            Save();
            EntryDeleted?.Invoke(number);
            StarDiscovery.Game.UI.GuideHooks.Refresh(this);
            return true;
        }

        public static BodyType TypeOf(string bodyId)
        {
            if (bodyId == "sun") return BodyType.Sun;
            if (bodyId == "moon") return BodyType.Moon;
            if (bodyId != null && bodyId.StartsWith("planet:", StringComparison.Ordinal)) return BodyType.Planet;
            if (bodyId != null && bodyId.StartsWith("hr:", StringComparison.Ordinal)) return BodyType.Star;
            throw new ArgumentException("Unknown body id: " + bodyId);
        }

        private void LateUpdate()
        {
            if (!EnsureReady()) return; // recovers after a script reload in Play mode; false for a destroyed duplicate
            _sinceSnapshotReal += Time.unscaledDeltaTime;
            double gameSecSince = (NowJdUt - Snapshot.JdUt) * 86400.0;
            bool due = Clock.EffectiveScale > 1.0
                ? _sinceSnapshotReal >= SnapshotRealSecondsFast
                : gameSecSince >= SnapshotGameSeconds;
            if (due) RebuildSnapshot();

            _sinceAutosave += Time.unscaledDeltaTime;
            if (_sinceAutosave >= AutosaveSeconds) Save();
        }

        private void OnApplicationPause(bool paused) { if (paused && _booted) Save(); }
        private void OnApplicationQuit() { if (_booted) Save(); }
    }
}
