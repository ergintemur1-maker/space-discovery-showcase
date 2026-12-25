using System;
using System.Collections.Generic;
using System.IO;
using StarDiscovery.Core;
using UnityEngine;
using UnityEngine.Networking;

namespace StarDiscovery.Game.Sky
{
    /// <summary>
    /// Real satellites for Live sky (Plan 3 Task 7), on the GameRoot object: keeps SatelliteFeed's CelesTrak cache under
    /// Application.persistentDataPath/satellites and gives SatelliteRenderer its real-satellite source while Live sky is
    /// on. Downloads (HTTPS, celestrak.org only, no redirects) start only while Live sky is on and a group's cache is
    /// missing or older than 3 days; game time never downloads. Offline or bad data: no satellites.
    /// The clock and the fetcher are injectable (tests never touch the network).
    /// </summary>
    public sealed class TleCache : MonoBehaviour
    {
        /// <summary>How often (real seconds) the cache is checked while Live sky is on.</summary>
        public const float CheckSeconds = 5f;
        public const int TimeoutSeconds = 30;

        /// <summary>The real clock (UTC): Live sky's own (LiveSkyController.UtcNow) by default. Tests replace it.</summary>
        public Func<DateTime> UtcNow { get; set; }

        private DateTime Now()
        {
            if (UtcNow != null) return UtcNow();
            var root = GetComponent<GameRoot>();
            return root != null && root.Live != null ? root.Live.UtcNow() : DateTime.UtcNow;
        }
        /// <summary>Replace before first use (tests): the folder and the fetcher.</summary>
        public string Folder { get; set; }
        public ITleFetcher Fetcher { get; set; }
        /// <summary>
        /// Parsing, orbit set-up and the first sweep on worker threads (SatelliteFeed.Background), so no frame waits for
        /// them: on in Play, off in edit mode (tests get everything at once). Replace before first use.
        /// </summary>
        public bool? Background { get; set; }

        private SatelliteFeed _feed;
        private float _sinceCheck = CheckSeconds;

        public SatelliteFeed Feed
        {
            get
            {
                if (_feed == null)
                {
                    if (string.IsNullOrEmpty(Folder)) Folder = Path.Combine(Application.persistentDataPath, "satellites");
                    if (Fetcher == null) Fetcher = new WebFetcher(this);
                    _feed = new SatelliteFeed(Folder, Fetcher) { Background = Background ?? Application.isPlaying };
                }
                return _feed;
            }
        }

        /// <summary>
        /// The real satellites to show now (empty when there is no fresh data, or while the first build still runs on a
        /// worker: never a frame spent parsing or setting up orbits).
        /// </summary>
        public ISatelliteSource LiveSource => Current();

        private RealSatelliteSource Current()
        {
            var root = GetComponent<GameRoot>();
            bool live = root != null && root.IsLive;
            return Feed.Current(Now(), live ? root.NowJdUt : 0.0, live ? root.CurrentLocation : null);
        }

        /// <summary>
        /// Warms the real satellites when Live sky opens (LiveSkyController.Enter): the build for the spot and the real
        /// now starts on a worker while the home scene loads, so the first Live frame finds it ready.
        /// </summary>
        public void Warm()
        {
            Check();
            Current();
        }

        /// <summary>Starts the downloads that are due, if Live sky is on. Returns how many fetches have started so far.</summary>
        public int Check()
        {
            var root = GetComponent<GameRoot>();
            bool live = root != null && root.IsLive;
            Feed.Tick(live, Now());
            return Feed.FetchCount;
        }

        private void Update()
        {
            _sinceCheck += Time.unscaledDeltaTime;
            if (_sinceCheck < CheckSeconds) return;
            _sinceCheck = 0f;
            var root = GetComponent<GameRoot>();
            if (root == null || !root.IsLive) return; // game time: never even looks
            Check();
            Current(); // a refreshed group is built on a worker straight away
        }

        /// <summary>UnityWebRequest GET, HTTPS to celestrak.org only, no redirects, a timeout; text or null.</summary>
        private sealed class WebFetcher : ITleFetcher
        {
            private readonly MonoBehaviour _host;
            public WebFetcher(MonoBehaviour host) { _host = host; }

            public void Fetch(string url, Action<string> done)
            {
                if (!Application.isPlaying || !Allowed(url)) { done(null); return; }
                _host.StartCoroutine(Get(url, done));
            }

            private static System.Collections.IEnumerator Get(string url, Action<string> done)
            {
                using (var req = UnityWebRequest.Get(url))
                {
                    req.timeout = TimeoutSeconds;
                    req.redirectLimit = 0;
                    yield return req.SendWebRequest();
                    string text = req.result == UnityWebRequest.Result.Success && req.responseCode == 200 ? req.downloadHandler.text : null;
                    if (text == null) Debug.Log("Satellite data: " + url + " failed (" + req.responseCode + " " + req.error + "); no satellites from it.");
                    done(text);
                }
            }
        }

        /// <summary>Only https://celestrak.org/... URLs are ever requested.</summary>
        public static bool Allowed(string url) =>
            Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps && u.Host == SatelliteFeed.Host;
    }
}
