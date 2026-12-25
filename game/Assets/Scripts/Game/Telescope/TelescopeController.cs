using System.Collections.Generic;
using StarDiscovery.Core;
using StarDiscovery.Game.UI;
using UnityEngine;
using UnityEngine.InputSystem;

namespace StarDiscovery.Game.Telescope
{
    /// <summary>
    /// Naked eye / finder / eyepiece, aiming and logging.
    /// Keys: T enters/leaves the telescope (entering starts in the finder, at the naked-eye aim), F finder/eyepiece,
    /// E cycles owned eyepieces, G solar filter (only if owned), L logs. In the telescope the aim is fixed in alt/az
    /// (no tracking, so the sky drifts); mouse drag (either button) and arrow keys slew at 0.5 x FOV per second
    /// (a drag of DragPxPerSecond pixels counts as one second).
    /// Logging: SkyQuery.NearestVisible(aim, 0.25 x FOV, limit) over the snapshot's stars and the live-clock Sun, Moon
    /// and planets (LiveSnapshot), so a body drawn under the crosshair is the one found; nothing -> "Nothing there you can see." and no entry;
    /// else ObservationFactory.Create with the current gear, a picture of the view (Snapshots.Take on ViewCamera),
    /// Logbook.Log, GameRoot.Save, then the JudgePanel.
    /// TargetInView is the same pick for the look line (Plan 5 Task 9), silent on the Sun without the filter.
    /// Finder observations are telescope observations: the finder is passed to Core as a TelescopeSpec/EyepieceSpec
    /// pair (FinderGear) that reproduces its 24 mm aperture, FinderMagnification and FinderFovDeg.
    /// Real telescope (Plan 2b): the view is turned as Core TelescopeOptics.Orientation says (finder upside down, a
    /// refractor with a star diagonal mirrored); arrows and drag still move the image the way you press (SlewScreen
    /// converts the screen motion through the orientation). Focus (eyepieces only; the finder is fixed-focus): mouse
    /// scroll and [ / ] step FocusStep per notch,
    /// clamped to -1..1, kept per scope and eyepiece (TelescopeOptics.FocusKey) in PlayerProgress.Focus and saved a
    /// moment after the last step; logging out of focus is refused with OutOfFocusMessage. The first eyepiece view of a
    /// save shows FlipTipMessage once (PlayerProgress.SeenFlipTip).
    /// Saved spots (Plan 4 Task 2): P in the telescope saves where it points (SaveSpot: SavedSpots.Make with the names the
    /// player knows, at most 30), GoToSpot swings the telescope to a spot at the tube's own turn rate (TelescopeRig's
    /// TurnDegPerSecond, easing out at the end) and, from the naked eye, walks up to it; arrows or a drag stop the swing.
    /// Walking up (Plan 3 Task 8): in Play, T walks up to the telescope and looks through it (ScopeApproach), aimed at
    /// the look as before; a click on the 3D telescope (LookThroughPrompt shows while the pointer is on it) does the
    /// same but keeps the telescope's own aim (LookThrough), and so do T and F pressed with the pointer on it (the player
    /// is looking at the telescope, not the sky); F from the naked eye walks up to the finder; T in the telescope walks
    /// back. The mode switches at the dark moment of the move. While moving, T or Esc jumps to the end (Esc does not open
    /// the menu then); walking up, F, E, G and L are kept and done when the move ends (in order); walking back they
    /// are dropped. Without a ScopeApproach
    /// (edit mode, tests, a place without a 3D telescope) the view switches at once, as before.
    /// </summary>
    public sealed class TelescopeController : MonoBehaviour
    {
        public const string NothingMessage = "Nothing there you can see.";
        public const string SunMessage = "Never look at the Sun without a filter.";
        public const string SolarFilterId = "solar_filter";
        public const string FinderEyepieceId = "finder";
        public const double FinderApertureMm = 24.0;
        public const double FinderEyepieceFocalMm = 20.0;
        public const double SlewFovPerSecond = 0.5;
        public const float DragPxPerSecond = 200f;
        public const float ToastSeconds = 2f;
        public const double LogRadiusFovFraction = 0.25;
        public const string OutOfFocusMessage = "Out of focus. Scroll to focus.";
        /// <summary>The HUD line while the eyepiece view is out of focus (not in the finder, which is fixed-focus).</summary>
        public const string FocusHint = "Scroll to focus.";
        public const string FlipTipMessage = "The view is flipped, like a real telescope.";
        public const float TipSeconds = 4f;
        /// <summary>
        /// The telescope's aim limits, degrees: not as low as the naked-eye look (LookController.MinPitch), which goes
        /// down to the telescope beside you; a telescope pointed at the cobbles is no use.
        /// </summary>
        public const float MinAimAltDeg = -10f, MaxAimAltDeg = 90f;
        /// <summary>Focus change per scroll notch or [ / ] press.</summary>
        public const double FocusStep = 0.04;
        /// <summary>Focus is saved this long (real seconds) after the last step, not on every notch.</summary>
        public const float FocusSaveDelay = 1f;
        /// <summary>Shown beside the pointer while it is on the 3D telescope (naked eye).</summary>
        public const string LookThroughPrompt = "Look through (T)";
        /// <summary>The pointer counts as on the telescope within this distance (m) of the eye.</summary>
        public const float HoverReachM = 6f;
        /// <summary>P from the naked eye: spots are saved through the telescope.</summary>
        public const string SpotNeedsScopeMessage = "Look through the telescope first.";
        public const string SpotsFullMessage = "30 spots saved. Delete one first.";
        /// <summary>"Spot saved: Near Sirius."</summary>
        public static string SpotSavedMessage(string name) => "Spot saved: " + name + ".";

        [SerializeField] private LookController look;
        [SerializeField] private TelescopeView view;
        [SerializeField] private JudgePanel judge;
        [SerializeField] private TelescopeHud hud;
        [SerializeField] private ScopeApproach approach;
        [SerializeField] private TelescopeRig rig;

        private GameRoot _root;
        private Horizontal _aim = new Horizontal(30.0, 180.0);
        private string _toast;
        private float _toastUntil;
        private TelescopeMode _lastScopeMode = TelescopeMode.Finder;
        private bool _focusDirty;
        private float _focusSaveAt;
        private float _scrollNotches;
        private readonly List<char> _held = new List<char>();
        private Ray _hoverRay;
        private Horizontal _hoverTube;
        private bool _hoverKnown, _hoverHit;
        private string _hoverModel;
        private bool _swinging;
        private Horizontal _swingTo;

        public GameRoot Root { get => _root != null ? _root : GameRoot.Instance; set => _root = value; }
        public TelescopeMode Mode { get; private set; } = TelescopeMode.NakedEye;
        public LookController Look => look;
        public TelescopeView View => view;
        public JudgePanel Judge => judge;
        public ScopeApproach Approach => approach;
        /// <summary>The camera the player looks through now: the eyepiece camera with the scope on, else the naked eye's.</summary>
        public Camera ViewCamera => Mode != TelescopeMode.NakedEye ? (view != null ? view.Camera : null) : (look != null ? look.Camera : null);
        /// <summary>The pointer is on the 3D telescope (naked eye, not moving): LookThroughPrompt shows.</summary>
        public bool Hovering { get; private set; }
        /// <summary>True while walking up to or back from the telescope.</summary>
        public bool Moving => approach != null && approach.Moving;
        public bool SunBlocked { get; private set; }
        /// <summary>Last toast shown (stays set after it fades; tests read it).</summary>
        public string LastToast { get; private set; }
        /// <summary>
        /// What the HUD shows now: the Sun warning while it applies, else a live toast, else FocusHint while the eyepiece
        /// is out of focus (TelescopeOptics.InFocus), else null.
        /// </summary>
        public string Message => SunBlocked ? SunMessage
            : _toast != null && Time.realtimeSinceStartup < _toastUntil ? _toast
            : Mode == TelescopeMode.Eyepiece && FocusKey != null && !TelescopeOptics.InFocus(Focus) ? FocusHint
            : null;

        public void Configure(LookController l, TelescopeView v, JudgePanel j, TelescopeHud h)
        {
            look = l; view = v; judge = j; hud = h;
        }

        /// <summary>
        /// The walk-up (Plan 3 Task 8): a ScopeApproach on this object for that rig (found in the scene when null).
        /// Play mode calls it on start; tests call it to use the walk-up in edit mode.
        /// </summary>
        public ScopeApproach EnsureApproach(TelescopeRig r = null)
        {
            if (r != null) rig = r;
            if (rig == null) rig = FindFirstObjectByType<TelescopeRig>();
            if (approach == null) approach = GetComponent<ScopeApproach>();
            if (approach == null) approach = gameObject.AddComponent<ScopeApproach>();
            approach.Configure(this, look, rig, view);
            return approach;
        }

        private void Start()
        {
            if (Application.isPlaying) EnsureApproach();
        }

        /// <summary>The aim of the current view (naked eye: the look direction).</summary>
        public Horizontal Aim => Mode == TelescopeMode.NakedEye && look != null ? look.CurrentAim : _aim;

        /// <summary>Where the telescope itself points (the 3D tube follows it); stays put while you look around.</summary>
        public Horizontal ScopeAim => _aim;

        /// <summary>Points the telescope (alt clamped to MinAimAltDeg..MaxAimAltDeg, az wrapped). In naked eye it turns the look.</summary>
        public void SetAim(Horizontal aim)
        {
            _aim = ClampAim(aim);
            if (Mode == TelescopeMode.NakedEye && look != null) look.SetAim(_aim);
        }

        /// <summary>An aim the telescope can take: alt clamped to MinAimAltDeg..MaxAimAltDeg, az wrapped to 0..360.</summary>
        public static Horizontal ClampAim(Horizontal aim) =>
            new Horizontal(Mathf.Clamp((float)aim.AltDeg, MinAimAltDeg, MaxAimAltDeg), Coords.Norm360(aim.AzDeg));

        // ---- gear and optics ----

        public TelescopeSpec Scope => Root?.Content.Telescope(Root.Progress.TelescopeId);

        public EyepieceSpec Eyepiece
        {
            get
            {
                var p = Root.Progress;
                var ep = p.EyepieceId != null && p.Owned.Contains(p.EyepieceId) ? Root.Content.Eyepiece(p.EyepieceId) : null;
                if (ep != null) return ep;
                // First owned eyepiece in content order, without building a list (the 3D rig reads this every frame).
                foreach (var e in Root.Content.Data.Eyepieces)
                    if (p.Owned.Contains(e.Id)) return e;
                return null;
            }
        }

        public bool FilterOwned => Root.Progress.Owned.Contains(SolarFilterId);
        public bool FilterOn => FilterOwned && Root.Progress.SolarFilterOn;

        /// <summary>Eyepieces in Progress.Owned that exist in Content, in content order.</summary>
        public List<EyepieceSpec> OwnedEyepieces()
        {
            var list = new List<EyepieceSpec>();
            var owned = Root.Progress.Owned;
            foreach (var e in Root.Content.Data.Eyepieces)
                if (owned.Contains(e.Id)) list.Add(e);
            return list;
        }

        /// <summary>
        /// The finder as a Core gear pair: objective focal = FinderMagnification x 20 mm with a 20 mm eyepiece whose
        /// apparent field is FinderFovDeg x FinderMagnification, aperture 24 mm. Optics.Magnification and TrueFovDeg
        /// then give the finder's values, and the observation records TelescopeId = the scope, EyepieceId "finder".
        /// </summary>
        public static GearState FinderGear(TelescopeSpec scope, bool filter)
        {
            var finder = new TelescopeSpec
            {
                Id = scope.Id, Name = scope.Name + " finder", ApertureMm = FinderApertureMm,
                FocalLengthMm = scope.FinderMagnification * FinderEyepieceFocalMm,
                FinderFovDeg = scope.FinderFovDeg, FinderMagnification = scope.FinderMagnification,
            };
            var ep = new EyepieceSpec
            {
                Id = FinderEyepieceId, Name = "Finder", FocalLengthMm = FinderEyepieceFocalMm,
                ApparentFovDeg = scope.FinderFovDeg * scope.FinderMagnification,
            };
            return new GearState { Telescope = finder, Eyepiece = ep, SolarFilter = filter };
        }

        public GearState CurrentGear()
        {
            switch (Mode)
            {
                case TelescopeMode.Finder: return FinderGear(Scope, FilterOn);
                case TelescopeMode.Eyepiece: return new GearState { Telescope = Scope, Eyepiece = Eyepiece, SolarFilter = FilterOn };
                default: return new GearState();
            }
        }

        public ViewOptics Optics => OpticsFor(Mode, Scope, Eyepiece, look != null ? look.Camera.fieldOfView : LookController.DefaultFov);

        public static ViewOptics OpticsFor(TelescopeMode mode, TelescopeSpec scope, EyepieceSpec ep, double nakedFovDeg)
        {
            switch (mode)
            {
                case TelescopeMode.Finder:
                    return new ViewOptics(mode, scope.FinderFovDeg, FinderApertureMm, scope.FinderMagnification);
                case TelescopeMode.Eyepiece:
                    return new ViewOptics(mode, Core.Optics.TrueFovDeg(scope, ep), scope.ApertureMm, Core.Optics.Magnification(scope, ep));
                default:
                    return new ViewOptics(mode, nakedFovDeg, Core.Optics.EyePupilMm, 1.0);
            }
        }

        /// <summary>
        /// LimitingMagnitude(EffectiveNelm - GlarePenalty(loc, aim), aperture); the naked eye gets the NELM itself.
        /// Through the telescope the solar filter takes Optics.SolarFilterDimMag (about 6 mag) off, for drawing and
        /// for logging alike.
        /// </summary>
        public static double LimitFor(SkySnapshot s, Horizontal aim, ViewOptics o, bool filterOn = false) =>
            Core.Optics.FilteredLimit(
                Core.Optics.LimitingMagnitude(s.EffectiveNelm - Core.Optics.GlarePenalty(s.Location, aim), o.ApertureMm),
                filterOn && o.Mode != TelescopeMode.NakedEye);

        public double LimitingMagnitude => LimitFor(Root.Snapshot, Aim, Optics, FilterOn);

        // ---- real-telescope optics ----

        /// <summary>The spec's "show upright" option (no UI yet): the scope view is drawn upright when set.</summary>
        public bool ForceUpright { get; set; }

        /// <summary>How the current view turns the image (naked eye: Upright).</summary>
        public ImageOrientation Orientation =>
            Mode == TelescopeMode.NakedEye || ForceUpright || Scope == null ? ImageOrientation.Upright
            : TelescopeOptics.Orientation(Scope, Mode == TelescopeMode.Finder);

        /// <summary>Colour fringe strength of the gear in use: the finder is a small achromat of its own.</summary>
        public double FringeStrength
        {
            get
            {
                var scope = Scope;
                if (Mode == TelescopeMode.NakedEye || scope == null) return 0.0;
                if (Mode == TelescopeMode.Eyepiece) return TelescopeOptics.FringeStrength(scope);
                // Finder: FinderGear allocates, so its fringe is cached per scope (read every frame by Refresh).
                if (!ReferenceEquals(_finderFringeFor, scope))
                {
                    _finderFringe = TelescopeOptics.FringeStrength(FinderGear(scope, false).Telescope);
                    _finderFringeFor = scope;
                }
                return _finderFringe;
            }
        }

        private TelescopeSpec _finderFringeFor;
        private double _finderFringe;
        private string _focusKeyScope, _focusKeyEp, _focusKey;

        /// <summary>
        /// TelescopeOptics.FocusKey of the current eyepiece view; null in the naked eye and in the finder, which is
        /// fixed-focus (always sharp, like a real small finder). Cached per (scope, eyepiece): no string per frame.
        /// </summary>
        public string FocusKey
        {
            get
            {
                var scope = Scope;
                if (Mode != TelescopeMode.Eyepiece || scope == null) return null;
                var ep = Eyepiece;
                if (ep == null) return null;
                if (!ReferenceEquals(_focusKeyScope, scope.Id) || !ReferenceEquals(_focusKeyEp, ep.Id) || _focusKey == null)
                {
                    _focusKey = TelescopeOptics.FocusKey(scope.Id, ep.Id);
                    _focusKeyScope = scope.Id;
                    _focusKeyEp = ep.Id;
                }
                return _focusKey;
            }
        }

        /// <summary>Focus position of the current view (0 = sharp; the naked eye and the finder are always sharp).</summary>
        public double Focus
        {
            get { var k = FocusKey; return k == null ? 0.0 : TelescopeOptics.GetFocus(Root.Progress, k); }
        }

        /// <summary>Turns the focus knob of the current view by delta (clamped to -1..1); returns the new position.</summary>
        public double AdjustFocus(double delta)
        {
            var k = FocusKey;
            if (k == null) return 0.0;
            var p = Root.Progress;
            if (p.Focus == null) p.Focus = new Dictionary<string, double>();
            double v = System.Math.Round(System.Math.Max(-1.0, System.Math.Min(1.0, TelescopeOptics.GetFocus(p, k) + delta)), 6);
            p.Focus[k] = v;
            _focusDirty = true;
            _focusRoot = Root;
            _focusSaveAt = Time.realtimeSinceStartup + FocusSaveDelay;
            if (TelescopeOptics.InFocus(v)) GuideHooks.Raise(GuideEvent.InFocus, Root);
            return v;
        }

        /// <summary>Saves a pending focus change now (otherwise saved FocusSaveDelay after the last step).</summary>
        public void SaveFocus()
        {
            if (!_focusDirty) return;
            _focusDirty = false;
            if (_focusRoot != null) _focusRoot.Save(); // the root whose progress changed (never a stand-in)
        }

        private GameRoot _focusRoot;

        /// <summary>
        /// Aim motion (right, up, in fields) that moves the image on screen as an upright view would: a mirrored image
        /// runs left-right the other way, a turned one both ways.
        /// </summary>
        public static (double right, double up) ScreenToAim(ImageOrientation o, double right, double up)
        {
            switch (o)
            {
                case ImageOrientation.Mirrored: return (-right, up);
                case ImageOrientation.Rotated180: return (-right, -up);
                default: return (right, up);
            }
        }

        /// <summary>Slews so the image moves on screen as pressed: "right" moves the view right in every orientation.</summary>
        public void SlewScreen(double rightFov, double upFov)
        {
            var (r, u) = ScreenToAim(Orientation, rightFov, upFov);
            Slew(r, u);
        }

        // ---- modes ----

        /// <summary>
        /// T: from the naked eye into the telescope (the last scope view, the finder at first), from the telescope back to
        /// the naked eye; walking (ScopeApproach) when there is one; while walking, jumps to the end of the move. With the
        /// pointer on the 3D telescope (Hovering, the prompt says T) it is a click on it: the telescope keeps its aim.
        /// </summary>
        public void ToggleTelescope()
        {
            if (Moving) { approach.Skip(); return; }
            if (Mode != TelescopeMode.NakedEye)
            {
                if (approach == null || !approach.Leave()) SetMode(TelescopeMode.NakedEye);
                return;
            }
            if (Scope == null) return;
            EnterScope(_lastScopeMode == TelescopeMode.Eyepiece && Eyepiece != null ? TelescopeMode.Eyepiece : TelescopeMode.Finder, Hovering);
        }

        /// <summary>
        /// F: finder and eyepiece swap; from the naked eye, walks up to the finder (aimed as T aims: at the look, or kept
        /// with the pointer on the telescope).
        /// </summary>
        public void ToggleFinder()
        {
            if (Moving) return;
            if (Mode == TelescopeMode.Finder && Eyepiece != null) SetMode(TelescopeMode.Eyepiece);
            else if (Mode == TelescopeMode.Eyepiece) SetMode(TelescopeMode.Finder);
            else if (Mode == TelescopeMode.NakedEye && Scope != null) EnterScope(TelescopeMode.Finder, Hovering);
        }

        /// <summary>
        /// A click on the 3D telescope: walks up and looks through it where it points now (the player was looking at
        /// the telescope, not at the sky), the last scope view used.
        /// </summary>
        public void LookThrough()
        {
            if (Moving || Mode != TelescopeMode.NakedEye || Scope == null) return;
            EnterScope(_lastScopeMode == TelescopeMode.Eyepiece && Eyepiece != null ? TelescopeMode.Eyepiece : TelescopeMode.Finder, true);
        }

        /// <summary>
        /// The telescope takes the naked-eye look as its aim (keepAim: it stays where it points), then the walk-up starts
        /// (or the view switches).
        /// </summary>
        private void EnterScope(TelescopeMode m, bool keepAim = false)
        {
            if (look != null && !keepAim) _aim = ClampAim(look.CurrentAim);
            SetHover(false, default);
            if (approach == null || !approach.Begin(m)) SetMode(m);
        }

        /// <summary>Next owned eyepiece (content order, wrapping). Returns the new eyepiece id, or null if none owned.</summary>
        public string CycleEyepiece()
        {
            var owned = OwnedEyepieces();
            if (owned.Count == 0) return null;
            var cur = Eyepiece;
            int i = cur != null ? owned.FindIndex(e => e.Id == cur.Id) : -1;
            var next = owned[(i + 1) % owned.Count];
            Root.Progress.EyepieceId = next.Id;
            return next.Id;
        }

        /// <summary>Flips Progress.SolarFilterOn if the filter is owned; returns the new state.</summary>
        public bool ToggleFilter()
        {
            if (!FilterOwned) return false;
            Root.Progress.SolarFilterOn = !Root.Progress.SolarFilterOn;
            if (Root.Progress.SolarFilterOn) GuideHooks.Raise(GuideEvent.FilterOn, Root);
            return Root.Progress.SolarFilterOn;
        }

        public void SetMode(TelescopeMode m)
        {
            if (m == TelescopeMode.Eyepiece && (Scope == null || Eyepiece == null)) m = Scope != null ? TelescopeMode.Finder : TelescopeMode.NakedEye;
            if (m == TelescopeMode.Finder && Scope == null) m = TelescopeMode.NakedEye;
            var was = Mode;
            Mode = m;
            if (m != TelescopeMode.NakedEye) _lastScopeMode = m;
            // Entering takes the look as the aim; a walk-up already set the aim when it started (EnterScope).
            bool walked = approach != null && approach.Switching;
            if (was == TelescopeMode.NakedEye && m != TelescopeMode.NakedEye && look != null && !walked) _aim = ClampAim(look.CurrentAim);
            if (was != TelescopeMode.NakedEye && m == TelescopeMode.NakedEye && look != null) look.SetAim(_aim);
            if (look != null) look.enabled = m == TelescopeMode.NakedEye;
            if (view != null) view.SetActive(m != TelescopeMode.NakedEye);
            if (approach != null) approach.ModeSetElsewhere(m); // a switch not made by the walk-up stops it
            if (m != TelescopeMode.NakedEye) SetHover(false, default);
            if (m == TelescopeMode.NakedEye) { SaveFocus(); _swinging = false; }
            // the flip line is about the eyepiece: it goes when the eyepiece does
            if (was == TelescopeMode.Eyepiece && m != TelescopeMode.Eyepiece && ReferenceEquals(_toast, FlipTipMessage)) _toastUntil = 0f;
            // The first eyepiece view of a save: one line about the flipped image (kept with the next save).
            if (m == TelescopeMode.Eyepiece && was != TelescopeMode.Eyepiece && Root != null && !Root.Progress.SeenFlipTip)
            {
                Root.Progress.SeenFlipTip = true;
                Toast(FlipTipMessage, TipSeconds);
            }
            Refresh();
            // the guide: at the telescope (the walk-up, when there is one, ends here), and an eyepiece already sharp
            if (m != TelescopeMode.NakedEye && Root != null)
            {
                GuideHooks.Raise(GuideEvent.TelescopeOpened, Root);
                if (m == TelescopeMode.Eyepiece && TelescopeOptics.InFocus(Focus)) GuideHooks.Raise(GuideEvent.InFocus, Root);
            }
        }

        // ---- slewing ----

        /// <summary>Moves the telescope aim by (right, up) in units of the field of view, true angle on the sky.</summary>
        public void Slew(double rightFov, double upFov)
        {
            double fov = Optics.FovDeg;
            double dAlt = upFov * fov;
            double cosAlt = Mathf.Max(0.05f, Mathf.Cos((float)(_aim.AltDeg * Mathf.Deg2Rad)));
            double dAz = rightFov * fov / cosAlt;
            SetAim(new Horizontal(_aim.AltDeg + dAlt, _aim.AzDeg + dAz));
        }

        private void Update()
        {
            if (Root == null || Root.Snapshot == null) return;
            // A pending focus change is saved after FocusSaveDelay even while a screen is open.
            if (_focusDirty && Time.realtimeSinceStartup >= _focusSaveAt) SaveFocus();
            if (_swinging) TickSwing(GameControls.FrameTime);
            if (StandDownForUi()) return;
            var kb = Keyboard.current;
            if (Moving)
            {
                // Walking: T (or Esc with no game menu) jumps to the end; walking up, the other keys wait for the end of the move;
                // walking back they are dropped (they would act on the naked eye).
                HoldKeys(GameControls.Finder.Pressed(kb), GameControls.Eyepiece.Pressed(kb), GameControls.Filter.Pressed(kb), GameControls.Log.Pressed(kb));
                // Esc goes to the game menu when there is one: it ends the walk there (GameMenu.Open), not here.
                bool esc = GameControls.Menu.Pressed(kb) && !UiScreens.IsRegistered(UiScreens.MenuId);
                if (GameControls.Telescope.Pressed(kb) || esc) approach.Skip();
                return;
            }
            if (_held.Count > 0) PlayHeldKeys();
            // (the controls read the keyboard, or GameControls.Fake in tests; no keyboard reads as nothing pressed)
            if (GameControls.Telescope.Pressed(kb)) ToggleTelescope();
            if (GameControls.Finder.Pressed(kb)) ToggleFinder();
            if (GameControls.Eyepiece.Pressed(kb)) CycleEyepiece();
            if (GameControls.Filter.Pressed(kb)) ToggleFilter();
            if (GameControls.Log.Pressed(kb)) LogNow();
            if (GameControls.SaveSpot.Pressed(kb)) SaveSpot();
            if (Mode == TelescopeMode.NakedEye)
            {
                if (Moving) return; // T just started the walk-up
                var m = Mouse.current;
                if (m == null) return;
                Vector2 pos = m.position.ReadValue();
                bool on = !UiPointer.Over(pos) && (hud == null || !hud.PointerOverUi(pos)) && HoverAt(pos);
                if (!on && Hovering) SetHover(false, default);
                if (on && GameControls.LookThrough.Clicked(m)) LookThrough();
                return;
            }

            // Focus (eyepiece; the finder ignores it): [ / ] and the scroll wheel, one step per notch.
            if (GameControls.Focus.Pressed(kb, 1)) AdjustFocus(FocusStep);  // ]
            if (GameControls.Focus.Pressed(kb, 0)) AdjustFocus(-FocusStep); // [
            var wheel = Mouse.current;
            if (wheel != null)
            {
                float y = GameControls.FocusScroll.Scroll(wheel);
                if (y != 0f)
                {
                    // Platform range (120 per notch) or the Input System's normalised one (1 per notch); trackpads add up.
                    _scrollNotches += Mathf.Abs(y) > 10f ? y / 120f : y;
                    int n = (int)_scrollNotches;
                    if (n != 0) { _scrollNotches -= n; AdjustFocus(n * FocusStep); }
                }
            }

            float dt = GameControls.FrameTime;
            double right = 0, up = 0;
            if (GameControls.Arrows.Held(kb, 0)) right -= SlewFovPerSecond * dt;
            if (GameControls.Arrows.Held(kb, 1)) right += SlewFovPerSecond * dt;
            if (GameControls.Arrows.Held(kb, 2)) up += SlewFovPerSecond * dt;
            if (GameControls.Arrows.Held(kb, 3)) up -= SlewFovPerSecond * dt;
            var mouse = Mouse.current;
            if (GameControls.ScopeDrag.Held(mouse))
            {
                Vector2 d = mouse.delta.ReadValue();
                right += d.x / DragPxPerSecond * SlewFovPerSecond;
                up += d.y / DragPxPerSecond * SlewFovPerSecond;
            }
            if (right != 0 || up != 0) { _swinging = false; SlewScreen(right, up); } // the hand takes over from a swing
        }

        /// <summary>
        /// True while the judge or a screen (logbook, report, card...) is open: input is theirs, and the look-through
        /// prompt is taken away (it would stand beside the pointer over the screen).
        /// </summary>
        public bool StandDownForUi()
        {
            if ((judge == null || !judge.IsOpen) && !UiScreens.AnyOpen) return false;
            if (Hovering || (hud != null && hud.PromptText != null)) SetHover(false, default);
            return true;
        }

        /// <summary>
        /// F, E, G and L pressed while moving: kept (in F, E, G, L order) while walking up, done when the move ends;
        /// dropped while walking back (Leaving).
        /// </summary>
        public void HoldKeys(bool f, bool e, bool g, bool l)
        {
            if (approach == null || approach.State != ScopeApproach.Phase.Approaching) return;
            if (f) _held.Add('F');
            if (e) _held.Add('E');
            if (g) _held.Add('G');
            if (l) _held.Add('L');
        }

        /// <summary>Keys kept for the end of the walk (tests).</summary>
        public int HeldKeyCount => _held.Count;

        /// <summary>The keys pressed while walking, in order, now the move is over.</summary>
        private void PlayHeldKeys()
        {
            var keys = _held.ToArray();
            _held.Clear();
            for (int i = 0; i < keys.Length; i++)
            {
                char k = keys[i];
                if (k == 'F') ToggleFinder();
                else if (k == 'E') CycleEyepiece();
                else if (k == 'G') ToggleFilter();
                else if (k == 'L') LogNow();
                // F from the naked eye starts a walk-up: the rest wait for its end.
                if (Moving) { for (int j = i + 1; j < keys.Length; j++) _held.Add(keys[j]); return; }
            }
        }

        /// <summary>
        /// Whether the pointer at screenPos is on the 3D telescope (naked eye, not walking; the shown model's triangles
        /// within HoverReachM), and shows or hides LookThroughPrompt by it.
        /// </summary>
        public bool HoverAt(Vector2 screenPos)
        {
            bool on = false;
            if (Mode == TelescopeMode.NakedEye && !Moving && rig != null && look != null && look.Camera != null)
            {
                var ray = look.Camera.ScreenPointToRay(screenPos);
                var tube = rig.CurrentAim;
                // Unchanged pointer, view, tube and model: the last answer stands (no triangle tests every frame).
                if (_hoverKnown && ray.origin == _hoverRay.origin && ray.direction == _hoverRay.direction
                    && tube.AltDeg == _hoverTube.AltDeg && tube.AzDeg == _hoverTube.AzDeg
                    && ReferenceEquals(rig.ShownTelescopeId, _hoverModel)) on = _hoverHit;
                else on = rig.Raycast(ray, HoverReachM, out _);
                _hoverRay = ray; _hoverTube = tube; _hoverKnown = true; _hoverHit = on;
                _hoverModel = rig.ShownTelescopeId;
            }
            else _hoverKnown = false;
            SetHover(on, screenPos);
            return on;
        }

        private void SetHover(bool on, Vector2 screenPos)
        {
            Hovering = on;
            if (hud != null) hud.SetPrompt(on ? LookThroughPrompt : null, screenPos);
        }

        // A pending focus change is never lost: saved when the controller goes away or the game quits.
        private void OnDisable() => SaveFocus();

        private void OnApplicationQuit() => SaveFocus();

        private void LateUpdate()
        {
            if (Root == null || Root.Snapshot == null) return;
            Refresh();
        }

        /// <summary>Recomputes Sun safety and drives the telescope view and HUD for the live clock.</summary>
        public void Refresh()
        {
            var root = Root;
            if (root == null || root.Snapshot == null) return;
            var s = root.Snapshot;
            var o = Optics;
            SunBlocked = false;
            if (Mode != TelescopeMode.NakedEye)
            {
                var sun = Sky.SkyMath.SolarSystemAt(root.NowJdUt, s.Location)[0];
                // The mask counts: a Sun wholly behind a roof cannot reach the eyepiece. In totality (and only then) the
                // corona needs no filter; the eclipse is only computed when the Sun would otherwise blank the view.
                double sep = Coords.SeparationDeg(_aim, sun.Horizontal), r = sun.AngularDiameterArcsec / 7200.0;
                bool safe = SunSafety.CanView(FilterOn, sep, o.FovDeg, r, s.Location, sun.Horizontal);
                if (!safe) safe = SunSafety.CanView(FilterOn, sep, o.FovDeg, r, s.Location, sun.Horizontal,
                    Eclipses.SolarObscuration(root.NowJdUt, s.Location));
                SunBlocked = !safe;
                if (view != null && view.Camera != null)
                    view.Apply(s, root.Catalog, root.NowJdUt, _aim, o, LimitFor(s, _aim, o, FilterOn), FilterOn, SunBlocked,
                        Orientation, Focus, FringeStrength);
            }
            if (hud != null)
            {
                string label = o.Label;
                if (Mode != TelescopeMode.NakedEye && FilterOn) label += "  Filter on";
                hud.SetMode(label);
                hud.SetReticle(Mode);
                hud.SetMessage(Message);
            }
        }

        // ---- saved spots ----

        /// <summary>
        /// P: saves where the telescope points now (finder or eyepiece, not walking) as a spot named from what is there,
        /// using only names the player knows (UiText.KnownBodyName), live-clock positions for the Sun, Moon and planets.
        /// Saves the game and raises the guide's SavedSpot. Null (with a message) in the naked eye or when the list is full.
        /// </summary>
        public SavedSpot SaveSpot()
        {
            var root = Root;
            if (root == null || root.Snapshot == null || root.Progress == null) return null;
            if (Mode == TelescopeMode.NakedEye || Moving) { Toast(SpotNeedsScopeMessage); return null; }
            var p = root.Progress;
            if (p.SavedSpots == null) p.SavedSpots = new List<SavedSpot>();
            if (p.SavedSpots.Count >= SavedSpots.Max) { Toast(SpotsFullMessage); return null; }
            var content = root.Content;
            var spot = SavedSpots.Make(_aim, root.NowJdUt, root.CurrentLocation, LiveSnapshot(root), id => UiText.KnownBodyName(id, p, content));
            if (!SavedSpots.Add(p.SavedSpots, spot)) { Toast(SpotsFullMessage); return null; }
            root.Save();
            Toast(SpotSavedMessage(spot.Name));
            GuideHooks.Raise(GuideEvent.SavedSpot, root);
            return spot;
        }

        /// <summary>True while the telescope swings to a saved spot (GoToSpot) in the scope view.</summary>
        public bool Swinging => _swinging;

        /// <summary>
        /// Go to a saved spot (SavedSpots.Resolve at the live clock and place). Not up (below the horizon or the roofline,
        /// or saved at another place): its message, nothing moves, false. Otherwise the telescope swings there (a spot
        /// saved on the Moon or a planet that has moved on says so and still goes to the fixed place): in the telescope it
        /// swings at the tube's turn rate (TickSwing); from the naked eye the tube turns while the player walks up to it
        /// (the last scope view used, as T), or without a walk-up the view opens at once and swings from the look.
        /// </summary>
        public bool GoToSpot(SavedSpot spot)
        {
            var root = Root;
            if (spot == null || root == null || root.Progress == null || root.CurrentLocation == null) return false;
            if (Moving) approach.Skip();
            var r = SavedSpots.Resolve(spot, root.NowJdUt, root.CurrentLocation);
            if (!r.Up) { Toast(r.Message ?? SavedSpots.NotUpText); return false; }
            if (r.Message != null) Toast(r.Message, TipSeconds);
            var target = ClampAim(r.Aim);
            if (Mode != TelescopeMode.NakedEye) { StartSwing(target); return true; }
            if (Scope == null) return false;
            _swinging = false;
            _aim = target; // the tube turns there while the player walks up
            EnterScope(_lastScopeMode == TelescopeMode.Eyepiece && Eyepiece != null ? TelescopeMode.Eyepiece : TelescopeMode.Finder, true);
            if (!Moving && Mode != TelescopeMode.NakedEye) StartSwing(target); // no walk-up: opened at the look, swing from there
            return true;
        }

        private void StartSwing(Horizontal target)
        {
            _swingTo = target;
            _swinging = true;
            TickSwing(0f);
        }

        /// <summary>
        /// Moves the aim toward the GoToSpot target for dt seconds as the 3D tube turns (TelescopeRig.Tick's rule): a
        /// straight line in (az, alt), at most TurnDegPerSecond, easing out at EaseRate, snapping on within SnapDeg.
        /// </summary>
        public void TickSwing(float dt)
        {
            if (!_swinging) return;
            if (Mode == TelescopeMode.NakedEye) { _swinging = false; return; }
            double dAz = Mathf.DeltaAngle((float)_aim.AzDeg, (float)_swingTo.AzDeg), dAlt = _swingTo.AltDeg - _aim.AltDeg;
            double dist = System.Math.Sqrt(dAz * dAz + dAlt * dAlt);
            double step = System.Math.Min(TelescopeRig.TurnDegPerSecond * dt, dist * (1.0 - System.Math.Exp(-TelescopeRig.EaseRate * dt)));
            if (dist - step <= TelescopeRig.SnapDeg) { _aim = _swingTo; _swinging = false; return; }
            double f = step / dist;
            _aim = ClampAim(new Horizontal(_aim.AltDeg + dAlt * f, _aim.AzDeg + dAz * f));
        }

        // ---- logging ----

        /// <summary>
        /// The body under the crosshair that LogNow would log (the look line names it): SkyQuery.NearestVisible over
        /// LiveSnapshot within 0.25 x FOV and the current limit. Null when the Sun rule blacks out the view, the scope is
        /// out of focus, nothing is there, or it is the Sun without the solar filter on in the finder or eyepiece (the
        /// Sun's line needs the filter, spec §5). Reads SunBlocked as the last Refresh left it (LateUpdate, each frame).
        /// Allocates nothing while the snapshot and the live clock stay.
        /// </summary>
        public SkyBody TargetInView()
        {
            var body = PickInView();
            if (body != null && body.Id == "sun" && (Mode == TelescopeMode.NakedEye || !FilterOn)) return null;
            return body;
        }

        // The pick LogNow and TargetInView share.
        private SkyBody PickInView()
        {
            var root = Root;
            if (root == null || root.Snapshot == null || SunBlocked) return null;
            if (Mode != TelescopeMode.NakedEye && !TelescopeOptics.InFocus(Focus)) return null;
            var s = LiveSnapshot(root);
            var aim = Aim;
            var o = Optics;
            return SkyQuery.NearestVisible(s, aim, LogRadiusFovFraction * o.FovDeg, LimitFor(s, aim, o, FilterOn));
        }

        /// <summary>
        /// Logs what is under the crosshair. Returns the entry, or null (with the message) when nothing visible is within
        /// 0.25 x FOV, the view is blacked out by the Sun rule, or the telescope is out of focus (TelescopeOptics.InFocus).
        /// The pick is TargetInView's (PickInView). In Easy the logged body is named (EasyMode.Name: a named star's
        /// entry learns its name) before the guide hears of the log.
        /// </summary>
        public LogEntry LogNow()
        {
            var root = Root;
            if (root == null || root.Snapshot == null) return null;
            Refresh();
            if (SunBlocked) return null; // the Sun warning is already on screen for as long as it applies
            if (Mode != TelescopeMode.NakedEye && !TelescopeOptics.InFocus(Focus)) { Toast(OutOfFocusMessage); return null; }
            var s = LiveSnapshot(root);
            var body = PickInView();
            if (body == null) { Toast(NothingMessage); return null; }
            var obs = ObservationFactory.Create(s, body, CurrentGear());
            obs.RenderedDiscPx = RenderedDiscPx(body);
            obs.SnapshotFile = Snapshots.Take(root, ViewCamera); // null when there is no picture: the look still counts
            var entry = root.Progress.Logbook.Log(body.Id, obs);
            if (root.Progress.Mode == GameMode.Easy) EasyMode.Name(root.Progress, root.Content, body.Id);
            // the first career find of something taught in Live sky pays what Live sky kept
            int paid = root.IsLive ? 0 : LiveSky.PayOnCareerLog(root.Progress, root.Content, body.Id);
            string paidText = paid > 0 ? LiveSky.PaidText(paid) : null;
            // An eclipsed Moon (or Sun) is logged as usual; the eclipse itself gets its logbook line, and the first one
            // teaches "Eclipse" (card after the judge panel). Live sky: knowledge only, no money.
            var seen = EclipseSighting.Showing(body, s.JdUt, s.Location);
            var sighting = seen.HasValue ? EclipseSighting.Record(root.Progress, root.Content, seen.Value, s.JdUt, s.Location.Id, root.IsLive) : null;
            LastSighting = sighting;
            // a body on Tonight's card pays its bonus once: one notice with the Live sky reward before it (ruling R10),
            // shown once the judge panel closes when one opens (so the panel never hides it)
            int bonus = TonightHooks.BodyLogged(root, body.Id, s.JdUt, paidText, judge == null);
            string bonusNotice = bonus > 0 && judge != null ? TonightHooks.NoticeText(bonus, paidText) : null;
            if (bonus <= 0 && paidText != null) Toast(paidText);
            root.Save();
            GuideHooks.Raise(GuideEvent.Logged, root);
            if (LoggedOnAnEarlierNight(entry, obs)) GuideHooks.Raise(GuideEvent.LoggedPlanetAgain, root);
            if (judge != null)
                judge.Open(obs, _ =>
                {
                    root.Save();
                    if (bonusNotice != null) UiScreens.ShowNotice(bonusNotice);
                    ShowSighting(sighting);
                });
            else ShowSighting(sighting);
            return entry;
        }

        /// <summary>A planet entry with an observation at least a night (GuideFlow.NightGapDays) before obs.</summary>
        private static bool LoggedOnAnEarlierNight(LogEntry entry, Observation obs)
        {
            if (entry?.Observations == null || entry.BodyId == null || !entry.BodyId.StartsWith("planet:", System.StringComparison.Ordinal)) return false;
            foreach (var o in entry.Observations)
                if (!ReferenceEquals(o, obs) && obs.JdUt - o.JdUt >= GuideFlow.NightGapDays) return true;
            return false;
        }

        /// <summary>The eclipse recorded by the last LogNow (null when none).</summary>
        public SightingResult LastSighting { get; private set; }

        /// <summary>The first eclipse: its card; a later one: a short toast.</summary>
        private void ShowSighting(SightingResult r)
        {
            if (r == null) return;
            if (!r.NewWord) { Toast(r.MoneyDelta > 0 ? LiveSky.PaidText(r.MoneyDelta) : r.Entry.Title + " logged."); return; }
            var card = FindFirstObjectByType<CongratsCard>();
            if (card != null) card.Show(r.CardTitle, r.CardLine, r.ArticleId);
        }

        /// <summary>Diameter of the body's disc as the current view draws it, pixels (0 in naked eye).</summary>
        public double RenderedDiscPx(SkyBody body)
        {
            if (Mode == TelescopeMode.NakedEye || view == null || body == null) return 0.0;
            return body.AngularDiameterArcsec * view.PxPerArcsec;
        }

        private SkySnapshot _liveFor;
        private double _liveJd = double.NaN;
        private SkySnapshot _live;

        /// <summary>
        /// The snapshot with its Sun, Moon and planets replaced by the live-clock positions the view draws
        /// (SkyMath.SolarSystemAt), stamped with the live JD; stars stay on the snapshot (they move 0.25 deg at most
        /// between snapshots, at 600x). So what is under the crosshair is what gets logged.
        /// </summary>
        public static SkySnapshot LiveSnapshot(SkySnapshot s, double jdUt)
        {
            var live = Sky.SkyMath.SolarSystemAt(jdUt, s.Location);
            var bodies = new List<SkyBody>(s.Bodies.Count);
            bodies.AddRange(live);
            foreach (var b in s.Bodies) if (b.Type == BodyType.Star) bodies.Add(b);
            return new SkySnapshot
            {
                JdUt = jdUt, Location = s.Location, Bodies = bodies, Sun = live[0], Moon = live[1], EffectiveNelm = s.EffectiveNelm,
            };
        }

        private SkySnapshot LiveSnapshot(GameRoot root)
        {
            double jd = root.NowJdUt;
            if (jd == root.Snapshot.JdUt) return root.Snapshot;
            if (_live == null || !ReferenceEquals(_liveFor, root.Snapshot) || jd != _liveJd)
            {
                _live = LiveSnapshot(root.Snapshot, jd);
                _liveFor = root.Snapshot;
                _liveJd = jd;
            }
            return _live;
        }

        private void Toast(string text, float seconds = ToastSeconds)
        {
            _toast = text;
            LastToast = text;
            _toastUntil = Time.realtimeSinceStartup + seconds;
            if (hud != null) hud.SetMessage(Message);
        }
    }
}
