using System;
using StarDiscovery.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace StarDiscovery.Game.UI
{
    /// <summary>
    /// The guide's pointer: a ring on the target when it is in view, else an arrow at the edge of the view pointing
    /// the way to turn. The naked eye uses the screen (kept clear of the HUD at the top), the telescope its round field
    /// (with the image flipped as the telescope flips it). Pure maths in Project and Point (tests read the state);
    /// the two elements only change when the numbers move, and nothing per frame allocates.
    /// </summary>
    public sealed class GuideArrow
    {
        public const float ArrowPx = 56f;
        public const float RingMinPx = 64f;
        public const float RingPadPx = 30f;
        /// <summary>The arrow keeps this far inside the screen; the top clears the HUD and the guide's panel.</summary>
        public const float EdgeLeft = 70f, EdgeRight = 70f, EdgeTop = 240f, EdgeBottom = 80f;
        /// <summary>In the telescope the arrow sits this far inside the field's rim.</summary>
        public const float FieldInsetPx = 42f;
        /// <summary>Panel size used before the panel has a layout (tests).</summary>
        public const float DefaultWidth = 1920f, DefaultHeight = 1080f;
        /// <summary>A target this big (fraction of the view) already fills it: no ring, no arrow.</summary>
        public const float FillsViewFraction = 0.6f;

        public bool ArrowVisible { get; private set; }
        public bool RingVisible { get; private set; }
        /// <summary>Centre of the arrow or the ring, panel pixels (y down).</summary>
        public Vector2 Position { get; private set; }
        /// <summary>Arrow direction on screen, degrees (0 = right, 90 = down).</summary>
        public float AngleDeg { get; private set; }
        public float RingSize { get; private set; }

        private VisualElement _arrowEl, _ringEl;
        private bool _shownArrow, _shownRing;
        private Vector2 _shownPos = new Vector2(float.NaN, float.NaN);
        private float _shownAngle = float.NaN, _shownSize = float.NaN;
        private static readonly Color Fill = new Color(1f, 0.85f, 0.5f, 0.95f);
        private static readonly Color Edge = new Color(0.08f, 0.08f, 0.1f, 0.85f);

        /// <summary>Adds the arrow and ring elements under parent (hidden).</summary>
        public void Bind(VisualElement parent)
        {
            if (parent == null) return;
            _arrowEl = new VisualElement { name = "guide-arrow", pickingMode = PickingMode.Ignore };
            _arrowEl.AddToClassList("guide-arrow");
            _arrowEl.style.width = ArrowPx;
            _arrowEl.style.height = ArrowPx;
            _arrowEl.generateVisualContent += DrawArrow;
            _ringEl = new VisualElement { name = "guide-ring", pickingMode = PickingMode.Ignore };
            _ringEl.AddToClassList("guide-ring");
            parent.Add(_ringEl);
            parent.Add(_arrowEl);
            _shownArrow = _shownRing = true; // force the first push
            _shownPos = new Vector2(float.NaN, float.NaN);
            _shownAngle = _shownSize = float.NaN;
            Push();
        }

        public void Hide()
        {
            ArrowVisible = RingVisible = false;
            Push();
        }

        /// <summary>
        /// Where target lands relative to the view centre, pixels (x right, y up), for a view pointing at centre with
        /// pxPerTan pixels per unit of tan(angle), flipped as the telescope flips. False when the target is behind the
        /// viewer (then only the direction is meaningful).
        /// </summary>
        public static bool Project(Horizontal centre, Horizontal target, double pxPerTan, ImageOrientation o, out Vector2 offset)
        {
            Vector3 d = Quaternion.Inverse(LookController.RotationFor(centre)) * Sky.SkyMath.ToUnity(target);
            bool front = d.z > 1e-4f;
            float x, y;
            if (front)
            {
                x = (float)(d.x / d.z * pxPerTan);
                y = (float)(d.y / d.z * pxPerTan);
            }
            else
            {
                float len = Mathf.Sqrt(d.x * d.x + d.y * d.y);
                if (len < 1e-6f) { d.x = 0f; d.y = -1f; len = 1f; } // straight behind: turn round via down
                x = d.x / len * 1e6f;
                y = d.y / len * 1e6f;
            }
            if (o == ImageOrientation.Mirrored) x = -x;
            else if (o == ImageOrientation.Rotated180) { x = -x; y = -y; }
            offset = new Vector2(x, y);
            return front;
        }

        /// <summary>
        /// Points at target: a ring when it is in view (inside the screen margins, or inside the telescope field of
        /// radius fieldRadius when that is above 0), else an arrow at the edge. discPx = the target's drawn size.
        /// </summary>
        public void Point(Horizontal centre, Horizontal target, double pxPerTan, ImageOrientation o, float w, float h, float fieldRadius, float discPx)
        {
            bool front = Project(centre, target, pxPerTan, o, out var off);
            var c = new Vector2(w * 0.5f, h * 0.5f);
            var scr = new Vector2(off.x, -off.y);
            bool inView;
            if (fieldRadius > 0f) inView = front && scr.magnitude <= fieldRadius - FieldInsetPx * 0.5f;
            else
            {
                float px = c.x + scr.x, py = c.y + scr.y;
                inView = front && px >= EdgeLeft && px <= w - EdgeRight && py >= EdgeTop && py <= h - EdgeBottom;
            }
            if (inView)
            {
                float view = fieldRadius > 0f ? fieldRadius * 2f : Mathf.Min(w, h);
                ArrowVisible = false;
                if (discPx >= view * FillsViewFraction) RingVisible = false; // it fills the view: you are there
                else
                {
                    RingVisible = true;
                    RingSize = Mathf.Max(RingMinPx, discPx + RingPadPx);
                    Position = c + scr;
                }
            }
            else
            {
                RingVisible = false;
                ArrowVisible = true;
                float len = scr.magnitude;
                var dir = len > 1e-6f ? scr / len : new Vector2(0f, 1f);
                AngleDeg = Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg;
                if (fieldRadius > 0f) Position = c + dir * (fieldRadius - FieldInsetPx);
                else
                {
                    // from the centre along dir to the edge of the inset box
                    float t = float.MaxValue;
                    if (dir.x > 1e-6f) t = Mathf.Min(t, (w - EdgeRight - c.x) / dir.x);
                    else if (dir.x < -1e-6f) t = Mathf.Min(t, (EdgeLeft - c.x) / dir.x);
                    if (dir.y > 1e-6f) t = Mathf.Min(t, (h - EdgeBottom - c.y) / dir.y);
                    else if (dir.y < -1e-6f) t = Mathf.Min(t, (EdgeTop - c.y) / dir.y);
                    if (t == float.MaxValue || t < 0f) t = 0f;
                    Position = c + dir * t;
                }
            }
            Push();
        }

        private void Push()
        {
            if (_arrowEl == null) return;
            if (_shownArrow != ArrowVisible || _shownRing != RingVisible)
            {
                _shownPos = new Vector2(float.NaN, float.NaN); // the other element now: place it afresh
                _shownAngle = float.NaN;
            }
            if (_shownArrow != ArrowVisible)
            {
                _shownArrow = ArrowVisible;
                _arrowEl.style.display = ArrowVisible ? DisplayStyle.Flex : DisplayStyle.None;
            }
            if (_shownRing != RingVisible)
            {
                _shownRing = RingVisible;
                _ringEl.style.display = RingVisible ? DisplayStyle.Flex : DisplayStyle.None;
            }
            if (!ArrowVisible && !RingVisible) return;
            if (RingVisible && !(Mathf.Abs(RingSize - _shownSize) < 0.5f))
            {
                _shownSize = RingSize;
                _ringEl.style.width = RingSize;
                _ringEl.style.height = RingSize;
                float rad = RingSize * 0.5f;
                _ringEl.style.borderTopLeftRadius = rad;
                _ringEl.style.borderTopRightRadius = rad;
                _ringEl.style.borderBottomLeftRadius = rad;
                _ringEl.style.borderBottomRightRadius = rad;
                _shownPos = new Vector2(float.NaN, float.NaN);
            }
            if (!((Position - _shownPos).sqrMagnitude < 0.25f))
            {
                _shownPos = Position;
                float half = ArrowVisible ? ArrowPx * 0.5f : RingSize * 0.5f;
                var el = ArrowVisible ? _arrowEl : _ringEl;
                el.style.left = Position.x - half;
                el.style.top = Position.y - half;
            }
            if (ArrowVisible && !(Mathf.Abs(AngleDeg - _shownAngle) < 0.5f))
            {
                _shownAngle = AngleDeg;
                _arrowEl.style.rotate = new Rotate(new Angle(AngleDeg, AngleUnit.Degree));
            }
        }

        // An arrowhead pointing right (+x), drawn once; turned with style.rotate.
        private static void DrawArrow(MeshGenerationContext ctx)
        {
            var p = ctx.painter2D;
            float s = ArrowPx;
            p.lineWidth = 3f;
            p.strokeColor = Edge;
            p.fillColor = Fill;
            p.lineJoin = LineJoin.Round;
            p.BeginPath();
            p.MoveTo(new Vector2(s * 0.92f, s * 0.5f));
            p.LineTo(new Vector2(s * 0.18f, s * 0.12f));
            p.LineTo(new Vector2(s * 0.36f, s * 0.5f));
            p.LineTo(new Vector2(s * 0.18f, s * 0.88f));
            p.ClosePath();
            p.Fill();
            p.Stroke();
        }
    }
}
