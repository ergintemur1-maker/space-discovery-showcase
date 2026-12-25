using System;
using StarDiscovery.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace StarDiscovery.Game.UI
{
    /// <summary>
    /// The Live sky screen (HUD "Live sky").
    /// - No spot yet (or moving it): the picker. A NASA Blue Marble map; the first click zooms in 6x around it, later
    ///   clicks refine; the sky choice (City centre / Suburb / Village / Dark countryside); "Set my spot" keeps it
    ///   (rounded to 0.1 deg, only in the save).
    /// - Spot set: "Home: 41.0 N, 29.0 E. Suburb sky.", Go (only at night there; else "Night falls at 18:42") and Move
    ///   (after 30 days, once; else "You can move again in 12 days." / "Your spot is set for good.").
    /// Works without a UIDocument (tests drive the public actions).
    /// </summary>
    public sealed class LiveSkyScreen : MonoBehaviour, IScreen
    {
        public const string Id = "livesky";
        public const float Zoom = 6f;
        public const string SetText = "Spot set.";

        [SerializeField] private UIDocument document;
        [SerializeField] private Texture2D map;

        private VisualElement _root, _boundTo, _home, _picker, _map, _mapImg, _pin;
        private Label _spot, _gate, _moveNote, _coords;
        private Button _go, _move, _set;
        private readonly Button[] _sky = new Button[4];

        public enum Mode { Home, Picker }

        public bool IsOpen { get; private set; }
        public Mode Showing { get; private set; } = Mode.Picker;
        public bool HasPick { get; private set; }
        public double PickLat { get; private set; }
        public double PickLon { get; private set; }
        public SkyChoice? PickSky { get; private set; }
        public float MapZoom { get; private set; } = 1f;
        public string SpotText { get; private set; } = "";
        public string GateText { get; private set; } = "";
        public bool GoEnabled { get; private set; }
        public string MoveText { get; private set; } = "";
        public bool MoveEnabled { get; private set; }
        public string CoordsText { get; private set; } = "";

        // visible map window (degrees): left longitude and top latitude
        private double _lonLeft = -180.0, _latTop = 90.0;

        private static GameRoot Root => GameRoot.Instance;
        private static DateTime Now => Root != null && Root.Live != null ? Root.Live.UtcNow() : DateTime.UtcNow;

        public void Configure(UIDocument doc, Texture2D mapTexture) { document = doc; map = mapTexture; Bind(); }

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
            _root = r.Q<VisualElement>("livesky-root");
            _home = r.Q<VisualElement>("home");
            _picker = r.Q<VisualElement>("picker");
            _map = r.Q<VisualElement>("map");
            _mapImg = r.Q<VisualElement>("map-img");
            _pin = r.Q<VisualElement>("pin");
            _spot = r.Q<Label>("spot");
            _gate = r.Q<Label>("gate");
            _moveNote = r.Q<Label>("move-note");
            _coords = r.Q<Label>("coords");
            _go = r.Q<Button>("go");
            _move = r.Q<Button>("move");
            _set = r.Q<Button>("set");
            if (_go != null) _go.clicked += () => Go();
            if (_move != null) _move.clicked += () => StartMove();
            if (_set != null) _set.clicked += () => SetSpot();
            var close = r.Q<Button>("close");
            if (close != null) close.clicked += Close;
            var world = r.Q<Button>("world");
            if (world != null) world.clicked += WholeMap;
            for (int i = 0; i < 4; i++)
            {
                var c = (SkyChoice)i;
                _sky[i] = r.Q<Button>("sky" + i);
                if (_sky[i] != null) _sky[i].clicked += () => ChooseSky(c);
            }
            if (_mapImg != null && map != null) _mapImg.style.backgroundImage = new StyleBackground(map);
            if (_map != null) _map.RegisterCallback<PointerDownEvent>(OnMapDown);
            Rebuild();
        }

        public void Open(string arg)
        {
            var root = Root;
            if (root == null || root.Progress == null) return;
            IsOpen = true;
            Showing = root.Progress.LiveSpot == null ? Mode.Picker : Mode.Home;
            ResetPick();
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

        /// <summary>Go: opens Live sky when it is night at the spot (then the screen closes).</summary>
        public bool Go()
        {
            var root = Root;
            if (!IsOpen || root == null || root.Live == null) return false;
            if (!root.Live.Enter()) { Rebuild(); return false; }
            Close();
            return true;
        }

        /// <summary>
        /// Move: back to the picker, if the 30 days are over and the one move is not used. Not while in Live sky (the spot
        /// in use would change under the player): "Not in Live sky.".
        /// </summary>
        public bool StartMove()
        {
            var root = Root;
            if (!IsOpen || root == null || root.IsLive) return false;
            var rule = LiveSky.Rule(root.Progress, Now, out _);
            if (rule != SpotRule.MoveAllowed) { Rebuild(); return false; }
            Showing = Mode.Picker;
            ResetPick();
            Rebuild();
            return true;
        }

        /// <summary>
        /// A click on the visible map at (u, v) in 0..1 (left to right, top to bottom). On the whole map it zooms in
        /// around the click; zoomed in, it moves the pick.
        /// </summary>
        public void ClickMap(float u, float v)
        {
            if (!IsOpen || Showing != Mode.Picker) return;
            double spanLon = 360.0 / MapZoom, spanLat = 180.0 / MapZoom;
            PickLon = LiveSky.WrapLon(_lonLeft + Mathf.Clamp01(u) * spanLon);
            PickLat = Math.Max(-89.9, Math.Min(89.9, _latTop - Mathf.Clamp01(v) * spanLat));
            HasPick = true;
            if (MapZoom <= 1f) { MapZoom = Zoom; CentreOn(PickLon, PickLat); }
            Rebuild();
        }

        public void ChooseSky(SkyChoice c)
        {
            if (!IsOpen || Showing != Mode.Picker) return;
            PickSky = c;
            Rebuild();
        }

        public void WholeMap()
        {
            MapZoom = 1f;
            _lonLeft = -180.0; _latTop = 90.0;
            Rebuild();
        }

        /// <summary>Keeps the pick and the sky as the player's spot (rounded, saved). Needs both.</summary>
        public bool SetSpot()
        {
            var root = Root;
            if (!IsOpen || Showing != Mode.Picker || root == null || !HasPick || !PickSky.HasValue) return false;
            if (!LiveSky.SetSpot(root.Progress, PickLat, PickLon, PickSky.Value, Now)) { Rebuild(); return false; }
            root.Save();
            UiScreens.ShowNotice(SetText);
            Showing = Mode.Home;
            ResetPick();
            Rebuild();
            return true;
        }

        public static string LatLon(double lat, double lon) =>
            Math.Abs(lat).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + (lat >= 0 ? " N, " : " S, ")
            + Math.Abs(lon).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + (lon >= 0 ? " E" : " W");

        private void ResetPick()
        {
            HasPick = false;
            PickSky = null;
            MapZoom = 1f;
            _lonLeft = -180.0; _latTop = 90.0;
        }

        private void CentreOn(double lon, double lat)
        {
            double spanLon = 360.0 / MapZoom, spanLat = 180.0 / MapZoom;
            _lonLeft = Math.Max(-180.0, Math.Min(180.0 - spanLon, lon - spanLon / 2));
            _latTop = Math.Min(90.0, Math.Max(-90.0 + spanLat, lat + spanLat / 2));
        }

        private float _nextRefresh;

        // The gate text and Go follow the clock: re-read once a second while open.
        private void Update()
        {
            if (!IsOpen || Time.unscaledTime < _nextRefresh) return;
            _nextRefresh = Time.unscaledTime + 1f;
            Rebuild();
        }

        private void OnMapDown(PointerDownEvent e)
        {
            if (_map == null) return;
            float w = _map.resolvedStyle.width, h = _map.resolvedStyle.height;
            if (w <= 0 || h <= 0) return;
            Vector2 p = _map.WorldToLocal(e.position);
            ClickMap(p.x / w, p.y / h);
            e.StopPropagation();
        }

        /// <summary>Re-reads the save and the clock into the texts (and the elements, when bound).</summary>
        public void Rebuild()
        {
            var root = Root;
            var p = root != null ? root.Progress : null;
            if (p != null && p.LiveSpot != null)
            {
                SpotText = "Home: " + LatLon(p.LiveSpot.LatDeg, p.LiveSpot.LonDegEast) + ". " + LiveSky.ChoiceName(p.LiveSpot.Sky) + " sky.";
                string t = "";
                var gate = root.Live != null ? root.Live.Check(out t) : LiveSkyController.Gate.NeedSpot;
                GoEnabled = gate == LiveSkyController.Gate.Open && !root.IsLive;
                GateText = gate == LiveSkyController.Gate.Closed ? t : root.IsLive ? "You are there." : "";
                var rule = LiveSky.Rule(p, Now, out int days);
                MoveEnabled = rule == SpotRule.MoveAllowed && !root.IsLive;
                MoveText = rule == SpotRule.Wait ? LiveSky.MoveAgainText(days) : rule == SpotRule.Locked ? LiveSky.SetForGoodText
                    : root.IsLive ? LiveSky.NotInLiveText : "";
            }
            else
            {
                SpotText = ""; GateText = ""; GoEnabled = false; MoveEnabled = false; MoveText = "";
            }
            CoordsText = HasPick ? LatLon(LiveSky.Round01(PickLat), LiveSky.Round01(LiveSky.WrapLon(PickLon))) : "";

            if (_root == null) return;
            _root.style.display = IsOpen ? DisplayStyle.Flex : DisplayStyle.None;
            if (!IsOpen) return;
            if (_home != null) _home.style.display = Showing == Mode.Home ? DisplayStyle.Flex : DisplayStyle.None;
            if (_picker != null) _picker.style.display = Showing == Mode.Picker ? DisplayStyle.Flex : DisplayStyle.None;
            Set(_spot, SpotText);
            Set(_gate, GateText);
            Set(_moveNote, MoveText);
            Set(_coords, CoordsText);
            _go?.SetEnabled(GoEnabled);
            _move?.SetEnabled(MoveEnabled);
            _set?.SetEnabled(HasPick && PickSky.HasValue);
            for (int i = 0; i < 4; i++) _sky[i]?.EnableInClassList("livesky-sky--on", PickSky.HasValue && (int)PickSky.Value == i);
            if (_mapImg != null)
            {
                _mapImg.style.width = Length.Percent(MapZoom * 100f);
                _mapImg.style.height = Length.Percent(MapZoom * 100f);
                _mapImg.style.left = Length.Percent((float)(-(_lonLeft + 180.0) / 360.0 * MapZoom * 100.0));
                _mapImg.style.top = Length.Percent((float)(-(90.0 - _latTop) / 180.0 * MapZoom * 100.0));
            }
            if (_pin != null)
            {
                _pin.style.display = HasPick ? DisplayStyle.Flex : DisplayStyle.None;
                if (HasPick)
                {
                    double lonOff = PickLon - _lonLeft;
                    if (lonOff < 0) lonOff += 360.0;
                    _pin.style.left = Length.Percent((float)(lonOff / (360.0 / MapZoom) * 100.0));
                    _pin.style.top = Length.Percent((float)((_latTop - PickLat) / (180.0 / MapZoom) * 100.0));
                }
            }
        }

        private static void Set(Label l, string text) { if (l != null && l.text != text) l.text = text; }
    }
}
