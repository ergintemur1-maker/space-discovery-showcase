using System.Collections.Generic;
using StarDiscovery.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace StarDiscovery.Game.UI
{
    /// <summary>
    /// "Wait until…" (spec §4), opened from the HUD's time row: Dark, Moonrise, Moonset, each planet rising above the
    /// roofline within 48 h (planets the player cannot name yet share one line, the first to rise), Dawn, Next event (with
    /// the Almanac), Daytime, each with its local time and Go, in time order. Go jumps forward to that moment
    /// (GameClock.JumpTo) and closes. A line that already holds is not pushed to tomorrow ("Next night" does that): it is
    /// off and says so ("Dark now.", "Up now.", "Down now.", "Light now." with the Sun above the roofs); a line without a time shows its reason ("Not in
    /// the next 2 days.", "Needs the Almanac."). Lines that are off come last. The whole list is worked out once when the menu opens (WaitTargets.List, about
    /// 0.1 s), never per frame; if the clock has run past a moment by the time Go is pressed the list is worked out
    /// again. Not in Live sky (the real clock runs). Works without a UIDocument.
    /// </summary>
    public sealed class WaitUntilMenu : MonoBehaviour, IScreen
    {
        public const string Id = "wait";
        public const string GoText = "Go";
        public const string DarkNowText = "Dark now.";
        public const string UpNowText = "Up now.";
        public const string DownNowText = "Down now.";
        public const string LightNowText = "Light now.";

        /// <summary>One line of the menu as shown.</summary>
        public readonly struct Row
        {
            public readonly WaitEntry Entry;
            public readonly string Label;
            /// <summary>"Tue 06:12", or why there is no Go ("Dark now.", "Needs the Almanac.").</summary>
            public readonly string When;
            public readonly bool CanGo;
            public Row(WaitEntry e, string label, string when, bool canGo) { Entry = e; Label = label; When = when; CanGo = canGo; }
        }

        [SerializeField] private UIDocument document;

        private VisualElement _root, _boundTo;
        private ScrollView _list;
        private readonly List<Row> _rows = new List<Row>();

        public bool IsOpen { get; private set; }
        public IReadOnlyList<Row> Rows => _rows;
        /// <summary>How many times the list was worked out (tests: on open, never per frame).</summary>
        public int Builds { get; private set; }

        private static GameRoot Root => GameRoot.Instance;

        public void Configure(UIDocument doc) { document = doc; Bind(); }

        private void OnEnable()
        {
            UiScreens.Register(Id, this);
            Bind();
        }

        private void OnDisable()
        {
            UiScreens.Unregister(Id, this);
            IsOpen = false;
        }

        private void Bind()
        {
            if (document == null || document.rootVisualElement == null) return;
            var r = document.rootVisualElement;
            if (ReferenceEquals(_boundTo, r)) return;
            _boundTo = r;
            _root = r.Q<VisualElement>("wait-root");
            _list = r.Q<ScrollView>("list");
            var close = r.Q<Button>("close");
            if (close != null) close.clicked += Close;
            // a click on the dimmed backdrop closes the menu
            // (on the click, i.e. the release: closing on the press would hand the rest of the click to the sky)
            if (_root != null) _root.RegisterCallback<ClickEvent>(e => { if (e.target == _root) Close(); });
            Rebuild();
        }

        public void Open(string arg)
        {
            var root = Root;
            if (root == null || root.Progress == null || root.Clock == null) return;
            if (root.IsLive) { UiScreens.ShowNotice(LiveSky.NotInLiveText); return; } // the real clock runs
            Build(root);
            IsOpen = true;
            Rebuild();
            UiScreens.NotifyOpened(Id);
        }

        public void Close()
        {
            if (!IsOpen) return;
            IsOpen = false;
            Rebuild();
            UiScreens.NotifyClosed(Id);
        }

        private void Build(GameRoot root)
        {
            var loc = root.CurrentLocation;
            var p = root.Progress;
            double now = root.NowJdUt;
            var entries = WaitTargets.List(now, loc, p.Owned.Contains(Hud.AlmanacItemId));
            // What holds now (one look at the sky): such a line is off, not pushed to tomorrow.
            var bodies = SkyModel.SolarSystem(now, loc, 1.0);
            double sunAlt = bodies[0].Horizontal.AltDeg;
            // Dawn holds only in the morning (the Sun rising); in the evening it is the next morning's dawn
            bool morning = SkyModel.SolarSystem(now + RisingCheckDays, loc, 1.0)[0].Horizontal.AltDeg > sunAlt;
            bool Up(int i)
            {
                if (i < 0 || i >= bodies.Count) return false;
                var h = bodies[i].Horizontal;
                return h.AltDeg > 0.0 && h.AltDeg > loc.MaskAltAt(h.AzDeg);
            }
            AddPlanetsUpNow(entries, id => Up(2 + System.Array.IndexOf(WaitTargets.PlanetIds, id)));
            _rows.Clear();
            int unnamed = -1; // the one line planets the player cannot name share
            foreach (var e in entries)
            {
                string nowText = null;
                switch (e.Kind)
                {
                    case WaitKind.Dark: if (sunAlt < WaitTargets.DarkSunAltDeg) nowText = DarkNowText; break;
                    case WaitKind.Moonrise: if (Up(1)) nowText = UpNowText; break;
                    case WaitKind.Moonset: if (!Up(1)) nowText = DownNowText; break;
                    case WaitKind.PlanetRise: if (Up(2 + System.Array.IndexOf(WaitTargets.PlanetIds, e.PlanetId))) nowText = UpNowText; break;
                    case WaitKind.Dawn: if (sunAlt > WaitTargets.DawnSunAltDeg && morning) nowText = LightNowText; break;
                    // the Sun above the roofs (a Sun behind them still has a Go: the guide's Sun step needs it)
                    case WaitKind.Daytime: if (Up(0)) nowText = LightNowText; break;
                }
                bool canGo = nowText == null && e.Jd.HasValue;
                var row = new Row(e, UiText.WaitLabel(e, p, root.Content),
                    nowText ?? (e.Jd.HasValue ? UiText.WaitWhen(e.Jd.Value, loc) : e.Reason ?? ""), canGo);
                // Planets the player cannot name look alike: one line, the first to rise of those not up now.
                if (e.Kind == WaitKind.PlanetRise && UiText.KnownBodyName(e.PlanetId, p, root.Content) == null)
                {
                    if (unnamed < 0) { unnamed = _rows.Count; _rows.Add(row); }
                    else if (canGo && !_rows[unnamed].CanGo) _rows[unnamed] = row;
                    continue;
                }
                _rows.Add(row);
            }
            // In time order; the lines that are off last, in list order (an insertion sort: stable).
            for (int i = 1; i < _rows.Count; i++)
            {
                var r = _rows[i];
                int j = i - 1;
                while (j >= 0 && Later(_rows[j], r)) { _rows[j + 1] = _rows[j]; j--; }
                _rows[j + 1] = r;
            }
            Builds++;
        }

        /// <summary>How far ahead the menu looks to tell a rising Sun (morning) from a setting one.</summary>
        public const double RisingCheckDays = 10.0 / 1440.0;

        /// <summary>
        /// A planet up now that does not set and rise again within 48 h has no rise in the list: it gets a line of its
        /// own (no time; the menu shows it off, "Up now."), so a planet up never goes missing.
        /// </summary>
        public static void AddPlanetsUpNow(List<WaitEntry> entries, System.Func<string, bool> upNow)
        {
            foreach (var id in WaitTargets.PlanetIds)
            {
                if (!upNow(id)) continue;
                bool listed = false;
                foreach (var e in entries) if (e.Kind == WaitKind.PlanetRise && e.PlanetId == id) { listed = true; break; }
                if (!listed) entries.Add(new WaitEntry(WaitKind.PlanetRise, id, null, null));
            }
        }

        // a goes after b: an off line after one with a Go; two with a Go by time.
        private static bool Later(Row a, Row b)
        {
            if (a.CanGo != b.CanGo) return !a.CanGo;
            return a.CanGo && a.Entry.Jd.Value > b.Entry.Jd.Value;
        }

        /// <summary>
        /// Go on line index: jumps forward to its moment and closes. False (nothing happens) in Live sky, on a line with
        /// no Go (it holds now, or has no time), or when the moment has already gone by (the list is then worked out again).
        /// </summary>
        public bool Go(int index)
        {
            var root = Root;
            if (!IsOpen || root == null || root.Clock == null || root.IsLive || index < 0 || index >= _rows.Count) return false;
            var jd = _rows[index].Entry.Jd;
            if (!_rows[index].CanGo || !jd.HasValue) return false;
            if (!root.Clock.JumpTo(jd.Value)) { Build(root); Rebuild(); return false; }
            Close();
            return true;
        }

        /// <summary>The line for a kind (the first PlanetRise for planetId), or -1.</summary>
        public int IndexOf(WaitKind kind, string planetId = null)
        {
            for (int i = 0; i < _rows.Count; i++)
                if (_rows[i].Entry.Kind == kind && (planetId == null || _rows[i].Entry.PlanetId == planetId)) return i;
            return -1;
        }

        public void Rebuild()
        {
            if (_root == null) return;
            _root.style.display = IsOpen ? DisplayStyle.Flex : DisplayStyle.None;
            if (!IsOpen || _list == null) return;
            _list.Clear();
            for (int i = 0; i < _rows.Count; i++)
            {
                var r = _rows[i];
                int index = i;
                var row = new VisualElement();
                row.AddToClassList("wait-row");
                var label = new Label(r.Label);
                label.AddToClassList("wait-label");
                var when = new Label(r.When);
                when.AddToClassList(r.CanGo ? "wait-when" : "wait-why");
                row.Add(label);
                row.Add(when);
                var go = new Button(() => Go(index)) { text = GoText };
                go.AddToClassList("btn");
                go.AddToClassList("wait-go");
                go.SetEnabled(r.CanGo);
                if (!r.CanGo) row.AddToClassList("wait-row--off");
                row.Add(go);
                _list.Add(row);
            }
        }
    }
}
