using StarDiscovery.Core;
using StarDiscovery.Game.UI;
using UnityEngine;
using UnityEngine.InputSystem;

namespace StarDiscovery.Game.Sky
{
    /// <summary>
    /// Wires the naked-eye sky in a location scene: each frame it takes GameRoot's snapshot and the look direction and
    /// drives the star field (orientation, limit = EffectiveNelm - GlarePenalty(aim); Tycho-2 tiles past 6.5), the Milky Way,
    /// Sun/Moon/planets, background, meteors, satellites and skyline. Apply() is public so editor tools and tests can render any snapshot without Play mode.
    /// </summary>
    public sealed class SkyRig : MonoBehaviour
    {
        [SerializeField] private LookController look;
        [SerializeField] private StarFieldRenderer stars;
        [SerializeField] private SolarSystemRenderer solar;
        [SerializeField] private SkyBackground background;
        [SerializeField] private SkylineMask skyline; // optional; Task 17 replaces it with buildings
        [SerializeField] private MilkyWayRenderer milkyWay; // optional (Task 12)
        [SerializeField] private MeteorRenderer meteors; // optional (Plan 3 Task 4)
        [SerializeField] private SatelliteRenderer satellites; // optional (Plan 3 Task 5)

        public LookController Look => look;
        public StarFieldRenderer Stars => stars;
        public SolarSystemRenderer Solar => solar;
        public SkyBackground Background => background;
        public SkylineMask Skyline => skyline;
        public MilkyWayRenderer MilkyWay => milkyWay;
        public MeteorRenderer Meteors => meteors;
        public SatelliteRenderer Satellites => satellites;

        public void SetMilkyWay(MilkyWayRenderer m) { milkyWay = m; }
        public void SetMeteors(MeteorRenderer m) { meteors = m; }
        public void SetSatellites(SatelliteRenderer s) { satellites = s; }

        /// <summary>Satellites are drawn up to this clock speed (at 600x a whole pass would last half a second).</summary>
        public const double SatelliteMaxScale = 60.0;

        /// <summary>Faint stars for the naked eye load in 16-tile groups (HEALPix nside 4, 215 deg2 each).</summary>
        public const int NakedEyeTileLevel = 2;

        /// <summary>Limit used for the last Apply (naked eye).</summary>
        public double LimitingMagnitude { get; private set; }

        private StarCatalog _builtFor;

        public void Configure(LookController l, StarFieldRenderer s, SolarSystemRenderer so, SkyBackground b, SkylineMask sk)
        {
            look = l; stars = s; solar = so; background = b; skyline = sk;
        }

        private void Awake()
        {
            // Pressing Play straight in a location scene: make the GameRoot the Boot scene would have made.
            if (Application.isPlaying && GameRoot.Instance == null)
                new GameObject("GameRoot").AddComponent<GameRoot>();
        }

        public void Init(StarCatalog catalog, Location loc)
        {
            if (_builtFor != catalog) { stars.Build(catalog); _builtFor = catalog; }
            if (skyline != null && skyline.BuiltFor != loc.Id) skyline.Build(loc);
        }

        private void LateUpdate()
        {
            var root = GameRoot.Instance;
            if (root == null || root.Snapshot == null) return;
            Init(root.Catalog, root.CurrentLocation);
            Apply(root.Snapshot, root.NowJdUt, look.CurrentAim);
        }

        // ---- clicks on the sky: one object per click ----

        private void Update()
        {
            if (!Application.isPlaying || look == null || !look.enabled) return;
            var mouse = Mouse.current;
            if (!GameControls.SkyClick.Clicked(mouse)) return;
            ClickAt(mouse.position.ReadValue());
        }

        /// <summary>
        /// A click at screenPos (pixels, origin bottom left): nothing while a screen is open, on any HUD element
        /// (UiPointer) or on the 3D telescope within its reach (a click there walks up to it); else ClickDirection
        /// along the ray. Returns the sighting, or null.
        /// </summary>
        public SightingResult ClickAt(Vector2 screenPos)
        {
            if (look == null || look.Camera == null || UiScreens.AnyOpen || UiPointer.Over(screenPos)) return null;
            var ray = look.Camera.ScreenPointToRay(screenPos);
            if (Telescope.TelescopeRig.AnyHit(ray, Telescope.TelescopeController.HoverReachM)) return null;
            return ClickDirection(SkyMath.ToHorizontal(ray.direction));
        }

        /// <summary>
        /// A naked-eye click toward aim: only the nearest of the meteor and the satellite it could take (each within its
        /// own tolerance, among those showing) is logged; a tie goes to the meteor (it is gone in a moment). Returns the
        /// sighting, or null.
        /// </summary>
        public SightingResult ClickDirection(Horizontal aim)
        {
            Meteor m = null;
            double dm = double.PositiveInfinity, ds = double.PositiveInfinity;
            SatellitePoint p = default;
            if (meteors != null && meteors.Showing) m = meteors.Nearest(aim, out dm);
            bool sat = satellites != null && satellites.Showing && satellites.Nearest(aim, out p, out ds);
            if (m != null && (!sat || dm <= ds)) return meteors.Note(m);
            return sat ? satellites.Log(p) : null;
        }

        /// <summary>Renders snapshot s; the star field is oriented for jdUt (the live clock, smoother than s.JdUt).</summary>
        public void Apply(SkySnapshot s, double jdUt, Horizontal aim)
        {
            var loc = s.Location;
            var cam = look.Camera;
            Vector3 eye = cam.transform.position;
            LimitingMagnitude = s.EffectiveNelm - Optics.GlarePenalty(loc, aim);

            stars.Orient(jdUt, loc);
            stars.ApplyVariables(s);
            stars.SetSeeing(loc.SeeingArcsec);
            stars.SetExtinction(loc);
            stars.SetFov(cam.fieldOfView);
            stars.SetLimitingMagnitude(LimitingMagnitude);
            stars.UpdateFaint(cam, NakedEyeTileLevel);
            if (milkyWay != null) milkyWay.Apply(s, stars.transform.rotation);
            solar.Apply(s, jdUt, eye, LimitingMagnitude, cam.fieldOfView, stars.transform.rotation);
            background.Apply(s);
            if (meteors != null)
            {
                // Naked eye only (the look is off in the telescope), and only at the 1x clock.
                var root = GameRoot.Instance;
                bool calm = root == null || root.Clock == null || root.Clock.Scale <= 1.0;
                meteors.Apply(s, jdUt, stars.transform.rotation, cam, look.enabled && calm);
            }
            if (satellites != null)
            {
                // Naked eye only, up to the 60x clock.
                var root = GameRoot.Instance;
                bool slow = root == null || root.Clock == null || root.Clock.Scale <= SatelliteMaxScale;
                satellites.Apply(s, jdUt, cam, look.enabled && slow);
            }
            if (skyline != null) skyline.Follow(eye);
        }
    }
}
