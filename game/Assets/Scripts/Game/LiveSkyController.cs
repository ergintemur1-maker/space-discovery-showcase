using System;
using StarDiscovery.Core;
using StarDiscovery.Game.UI;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace StarDiscovery.Game
{
    /// <summary>
    /// Live sky (Plan 3 Task 6), on the GameRoot object: the real now (PC clock, UTC) at the player's own spot, only at
    /// night, in the home view scene (Loc_live_home), with the player's current telescope.
    /// - Enter: needs a spot (LiveSkyScreen picks it) and the Sun below -12 deg there; loads the home scene. The first time
    ///   it says "Live sky: no money.".
    /// - While on: GameRoot.NowJdUt is the real clock and CurrentLocation the spot; the career (Progress.JdUt,
    ///   LocationId, Money) is never written; time buttons do nothing (GameClock).
    /// - Leave: back to the career location's scene. At dawn (Sun past -12 deg) it leaves by itself:
    ///   "Morning. Back to your office.".
    /// The clock and the PC's UTC offset are injectable (tests); nothing about the spot leaves the PC.
    /// </summary>
    public sealed class LiveSkyController : MonoBehaviour
    {
        public const string SceneName = "Loc_" + LiveSky.LocationId;
        /// <summary>How often (real seconds) the dawn check runs while on.</summary>
        public const float DawnCheckSeconds = 1f;

        /// <summary>The real clock (UTC). Tests replace it.</summary>
        public Func<DateTime> UtcNow { get; set; } = () => DateTime.UtcNow;
        /// <summary>The PC's UTC offset now, hours (the clock shown at the spot). Tests replace it.</summary>
        public Func<double> UtcOffsetHours { get; set; } = () => TimeZoneInfo.Local.GetUtcOffset(DateTime.UtcNow).TotalHours;
        /// <summary>Load scenes on Enter/Leave (off in edit-mode tests).</summary>
        public bool LoadScenes { get; set; } = true;

        public bool Active { get; private set; }
        public Location Location { get; private set; }
        public double JdUt { get; private set; }
        /// <summary>The notice the last Leave gave (MorningText at dawn), or null.</summary>
        public string LastLeaveText { get; private set; }

        public event Action Changed;

        private float _sinceCheck;
        private string _pendingNotice;
        private int _noticeFrames;

        private GameRoot Root => GetComponent<GameRoot>();

        public enum Gate { NeedSpot, Open, Closed }

        /// <summary>The spot as a Location (not active yet), or null before the first pick.</summary>
        public Location SpotLocation()
        {
            var root = Root;
            if (root == null || root.Progress == null || root.Content == null) return null;
            return LiveSky.LocationFor(root.Progress, root.Content.LiveHome, UtcOffsetHours());
        }

        /// <summary>
        /// Whether Live sky can open now. Closed comes with "Night falls at 18:42" (local time at the spot) or "No night
        /// there now." (polar summer).
        /// </summary>
        public Gate Check(out string text)
        {
            text = "";
            var loc = SpotLocation();
            if (loc == null) return Gate.NeedSpot;
            double now = LiveSky.JdUtNow(UtcNow());
            if (LiveSky.IsNight(now, loc)) return Gate.Open;
            double? nf = LiveSky.NextNightfall(now, loc);
            text = nf.HasValue ? LiveSky.NightFallsText(loc.JdUtToLocal(nf.Value)) : LiveSky.NoNightText;
            return Gate.Closed;
        }

        /// <summary>Opens Live sky if the gate is open; returns whether it did.</summary>
        public bool Enter()
        {
            var root = Root;
            if (Active || root == null || root.Progress == null) return false;
            if (Check(out _) != Gate.Open) return false;
            Location = SpotLocation();
            JdUt = LiveSky.JdUtNow(UtcNow());
            Active = true;
            LastLeaveText = null;
            if (root.Clock != null) root.Clock.Scale = 1.0;
            root.RebuildSnapshot();
            if (root.Satellites != null) root.Satellites.Warm(); // real satellites built on a worker while the scene loads
            if (!root.Progress.SeenLiveNoMoney)
            {
                root.Progress.SeenLiveNoMoney = true;
                root.Save();
                Notice(LiveSky.NoMoneyText);
            }
            Changed?.Invoke();
            LoadScene(SceneName);
            return true;
        }

        /// <summary>Back to the career (its own time and place, as they were); notice is shown in the office, if any.</summary>
        public void Leave(string notice = null)
        {
            if (!Active) return;
            var root = Root;
            Active = false;
            Location = null;
            LastLeaveText = notice;
            if (root != null && root.Progress != null)
            {
                root.RebuildSnapshot();
                root.Save();
                if (notice != null) Notice(notice);
                Changed?.Invoke();
                LoadScene("Loc_" + root.Progress.LocationId);
            }
        }

        /// <summary>
        /// The night that counts chart tries for entry e (LiveSky.ChartNight): the Live night (real clock at the spot) for
        /// an entry seen only in Live sky, else the career night, whichever mode the player is in.
        /// </summary>
        public int ChartNight(LogEntry e)
        {
            var root = Root;
            var career = root.Content.Location(root.Progress.LocationId);
            return LiveSky.ChartNight(e, root.Progress, career, LiveSky.JdUtNow(UtcNow()), UtcOffsetHours());
        }

        /// <summary>A Location that only carries the Live sky clock (the PC's UTC offset), for showing local times.</summary>
        public Location ClockLocation() => Active && Location != null ? Location
            : new Location { Id = LiveSky.LocationId, Name = "Home", UtcOffsetHours = UtcOffsetHours() };

        /// <summary>Reads the real clock; leaves at dawn. Returns false when it left.</summary>
        public bool Tick()
        {
            if (!Active) return false;
            JdUt = LiveSky.JdUtNow(UtcNow());
            if (LiveSky.ShouldExit(JdUt, Location))
            {
                Leave(LiveSky.MorningText);
                return false;
            }
            return true;
        }

        private void Update()
        {
            if (Active)
            {
                JdUt = LiveSky.JdUtNow(UtcNow());
                _sinceCheck += Time.unscaledDeltaTime;
                if (_sinceCheck >= DawnCheckSeconds)
                {
                    _sinceCheck = 0f;
                    Tick();
                }
            }
            // a notice given while scenes change: show it once the new scene's HUD is up (a few frames later)
            if (_pendingNotice != null && ++_noticeFrames >= 3)
            {
                UiScreens.ShowNotice(_pendingNotice);
                _pendingNotice = null;
            }
        }

        private void Start()
        {
            // Play pressed straight in the home scene: open Live sky if it can, else go to the office.
            if (!Application.isPlaying || Active || !LoadScenes) return;
            if (SceneManager.GetActiveScene().name != SceneName) return;
            if (!Enter()) LoadScene("Loc_" + (Root != null && Root.Progress != null ? Root.Progress.LocationId : "istanbul_street"));
        }

        private void Notice(string text)
        {
            if (LoadScenes && Application.isPlaying) { _pendingNotice = text; _noticeFrames = 0; }
            else UiScreens.ShowNotice(text);
        }

        private void LoadScene(string scene)
        {
            if (!LoadScenes || !Application.isPlaying) return;
            if (SceneManager.GetActiveScene().name == scene) return;
            if (Application.CanStreamedLevelBeLoaded(scene)) SceneManager.LoadScene(scene);
            else Debug.LogError("Scene " + scene + " is not in Build Settings.");
        }
    }
}
