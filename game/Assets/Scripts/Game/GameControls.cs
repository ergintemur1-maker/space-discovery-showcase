using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine.InputSystem;

namespace StarDiscovery.Game
{
    /// <summary>What a mouse control does with the buttons.</summary>
    public enum MouseInput { None, Click, RightDrag, Drag, Scroll }

    /// <summary>
    /// One control: its keys or mouse action and what it does, in a few words. The game reads input only through these
    /// (Pressed, Held, Clicked, Scroll), so the Controls page, built from GameControls.All, always shows the real keys.
    /// </summary>
    public sealed class GameControl
    {
        public readonly string Action;
        public readonly Key[] Keys;
        public readonly MouseInput Mouse;
        /// <summary>Where it works when not everywhere ("Star chart"), else null.</summary>
        public readonly string Where;
        /// <summary>The input as the Controls page shows it ("T", "[ ]", "Arrows", "Right drag").</summary>
        public readonly string Input;
        /// <summary>The field name in GameControls (set by All).</summary>
        public string Name { get; internal set; }

        public GameControl(string action, params Key[] keys)
        {
            Action = action;
            Keys = keys ?? new Key[0];
            Input = KeysText(Keys);
        }

        public GameControl(string action, MouseInput mouse, string what = null, string where = null)
        {
            Action = action;
            Keys = new Key[0];
            Mouse = mouse;
            Where = where;
            Input = MouseText(mouse) + (what != null ? " " + what : "") + (where != null ? " (" + where + ")" : "");
        }

        /// <summary>Any of the keys went down this frame.</summary>
        public bool Pressed(Keyboard kb)
        {
            for (int i = 0; i < Keys.Length; i++)
                if (Pressed(kb, i)) return true;
            return false;
        }

        /// <summary>Key i went down this frame ([ ] is 0 = "[", 1 = "]").</summary>
        public bool Pressed(Keyboard kb, int i)
        {
            if (i < 0 || i >= Keys.Length) return false;
            var f = GameControls.Fake;
            if (f != null) return f.IsPressed(Keys[i]);
            return kb != null && kb[Keys[i]].wasPressedThisFrame;
        }

        /// <summary>Key i is held (Arrows: 0 left, 1 right, 2 up, 3 down).</summary>
        public bool Held(Keyboard kb, int i)
        {
            if (i < 0 || i >= Keys.Length) return false;
            var f = GameControls.Fake;
            if (f != null) return f.IsHeld(Keys[i]);
            return kb != null && kb[Keys[i]].isPressed;
        }

        /// <summary>The mouse buttons this control drags with are down.</summary>
        public bool Held(UnityEngine.InputSystem.Mouse m)
        {
            if (m == null || GameControls.Fake != null) return false;
            switch (Mouse)
            {
                case MouseInput.RightDrag: return m.rightButton.isPressed;
                case MouseInput.Drag: return m.leftButton.isPressed || m.rightButton.isPressed;
                case MouseInput.Click: return m.leftButton.isPressed;
                default: return false;
            }
        }

        /// <summary>A click (left button down this frame).</summary>
        public bool Clicked(UnityEngine.InputSystem.Mouse m) => m != null && GameControls.Fake == null && Mouse == MouseInput.Click && m.leftButton.wasPressedThisFrame;

        /// <summary>The wheel this frame (0 when this is not a scroll control).</summary>
        public float Scroll(UnityEngine.InputSystem.Mouse m) => m != null && GameControls.Fake == null && Mouse == MouseInput.Scroll ? m.scroll.ReadValue().y : 0f;

        /// <summary>A UI Toolkit wheel event as this control's scroll (0 when this is not a scroll control).</summary>
        public float Scroll(UnityEngine.UIElements.WheelEvent e) => e != null && Mouse == MouseInput.Scroll ? e.delta.y : 0f;

        /// <summary>A UI Toolkit key event is one of this control's keys (Enter counts the keypad's too).</summary>
        public bool Pressed(UnityEngine.UIElements.KeyDownEvent e)
        {
            if (e == null) return false;
            for (int i = 0; i < Keys.Length; i++)
                if (Matches(Keys[i], e.keyCode)) return true;
            return false;
        }

        private static bool Matches(Key k, UnityEngine.KeyCode c)
        {
            switch (k)
            {
                case Key.Enter: return c == UnityEngine.KeyCode.Return || c == UnityEngine.KeyCode.KeypadEnter;
                case Key.NumpadEnter: return c == UnityEngine.KeyCode.KeypadEnter;
                case Key.Escape: return c == UnityEngine.KeyCode.Escape;
                default: return Enum.TryParse(k.ToString(), out UnityEngine.KeyCode code) && code == c;
            }
        }

        /// <summary>The UI Toolkit button index this control uses (0 = left), for screens that read pointer events.</summary>
        public int UiButton => Mouse == MouseInput.RightDrag ? 1 : 0;

        private static string KeysText(Key[] keys)
        {
            if (keys.Length == 4 && Array.IndexOf(keys, Key.LeftArrow) >= 0 && Array.IndexOf(keys, Key.RightArrow) >= 0
                && Array.IndexOf(keys, Key.UpArrow) >= 0 && Array.IndexOf(keys, Key.DownArrow) >= 0) return "Arrows";
            var parts = new string[keys.Length];
            for (int i = 0; i < keys.Length; i++) parts[i] = KeyName(keys[i]);
            return string.Join(" ", parts);
        }

        public static string KeyName(Key k)
        {
            switch (k)
            {
                case Key.LeftBracket: return "[";
                case Key.RightBracket: return "]";
                case Key.Escape: return "Esc";
                case Key.LeftArrow: return "Left";
                case Key.RightArrow: return "Right";
                case Key.UpArrow: return "Up";
                case Key.DownArrow: return "Down";
                case Key.Space: return "Space";
                case Key.Enter: return "Enter";
                default: return k.ToString();
            }
        }

        private static string MouseText(MouseInput m)
        {
            switch (m)
            {
                case MouseInput.Click: return "Click";
                case MouseInput.RightDrag: return "Right drag";
                case MouseInput.Drag: return "Drag";
                case MouseInput.Scroll: return "Scroll";
                default: return "";
            }
        }
    }

    /// <summary>
    /// Tests only (GameControls.Fake): while set, the real keyboard and mouse are not read. A key counts as pressed this
    /// frame or held only as set here, the mouse does nothing, and the frame takes DeltaTime seconds.
    /// </summary>
    public sealed class FakeInput
    {
        private readonly List<Key> _pressed = new List<Key>(), _held = new List<Key>();
        public float DeltaTime = 1f / 60f;

        /// <summary>Key i of the control goes down (pressed this frame, and held, until Clear).</summary>
        public void Press(GameControl c, int i = 0) => _pressed.Add(c.Keys[i]);
        /// <summary>Key i of the control is held (until Clear).</summary>
        public void Hold(GameControl c, int i = 0) => _held.Add(c.Keys[i]);
        public void Clear() { _pressed.Clear(); _held.Clear(); }
        public bool IsPressed(Key k) => _pressed.Contains(k);
        public bool IsHeld(Key k) => _held.Contains(k) || _pressed.Contains(k);
    }

    /// <summary>
    /// Every key and mouse action in the game. Input scripts read these, never a key directly (a test scans the scripts),
    /// and the Controls page lists All, in this order.
    /// </summary>
    public static class GameControls
    {
        // ---- looking and the telescope ----
        public static readonly GameControl Arrows = new GameControl("Look around. Move the telescope.", Key.LeftArrow, Key.RightArrow, Key.UpArrow, Key.DownArrow);
        public static readonly GameControl LookDrag = new GameControl("Look around", MouseInput.RightDrag);
        public static readonly GameControl Telescope = new GameControl("Walk up to the telescope, or back", Key.T);
        public static readonly GameControl LookThrough = new GameControl("Look through it", MouseInput.Click, "the telescope");
        public static readonly GameControl Finder = new GameControl("Finder or eyepiece", Key.F);
        public static readonly GameControl Eyepiece = new GameControl("Next eyepiece", Key.E);
        public static readonly GameControl ScopeDrag = new GameControl("Move the telescope", MouseInput.Drag, null, "telescope");
        public static readonly GameControl Focus = new GameControl("Focus", Key.LeftBracket, Key.RightBracket);
        public static readonly GameControl FocusScroll = new GameControl("Focus", MouseInput.Scroll, null, "eyepiece");
        public static readonly GameControl Filter = new GameControl("Solar filter on or off", Key.G);
        public static readonly GameControl Log = new GameControl("Write down what you see", Key.L);
        public static readonly GameControl SaveSpot = new GameControl("Save this spot", Key.P);
        public static readonly GameControl SkyClick = new GameControl("Note it", MouseInput.Click, "a meteor or satellite");
        // ---- screens ----
        public static readonly GameControl Logbook = new GameControl("Logbook", Key.B);
        public static readonly GameControl Menu = new GameControl("Menu. Back.", Key.Escape);
        public static readonly GameControl ChartDrag = new GameControl("Move the chart", MouseInput.Drag, null, "chart");
        public static readonly GameControl ChartScroll = new GameControl("Zoom", MouseInput.Scroll, null, "chart");
        public static readonly GameControl ChartClick = new GameControl("Point to where you saw it", MouseInput.Click, null, "chart");
        public static readonly GameControl DoneNaming = new GameControl("Done naming a spot", Key.Enter);

        // ---- tests ----

        /// <summary>Tests only: a stand-in for the keyboard and mouse (null in play: the real devices).</summary>
        public static FakeInput Fake;

        /// <summary>This frame's real time (the stand-in's while it is set).</summary>
        public static float FrameTime => Fake != null ? Fake.DeltaTime : UnityEngine.Time.unscaledDeltaTime;

        private static List<GameControl> _all;

        /// <summary>Every control, in the order above (reflected, so a new one is listed without more code).</summary>
        public static IReadOnlyList<GameControl> All
        {
            get
            {
                if (_all != null) return _all;
                var fields = typeof(GameControls).GetFields(BindingFlags.Public | BindingFlags.Static);
                Array.Sort(fields, (a, b) => a.MetadataToken.CompareTo(b.MetadataToken));
                var list = new List<GameControl>();
                foreach (var f in fields)
                {
                    if (f.FieldType != typeof(GameControl)) continue;
                    var c = (GameControl)f.GetValue(null);
                    c.Name = f.Name;
                    list.Add(c);
                }
                _all = list;
                return _all;
            }
        }
    }
}
