using System;
using System.Collections.Generic;
using StarDiscovery.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace StarDiscovery.Game.UI
{
    /// <summary>
    /// "What did you see?" after a log: colour, twinkle and shape, each optional ("—" leaves it unjudged).
    /// Done writes the Judged* fields of the observation. Works without a UIDocument (tests drive Pick*/Done).
    /// </summary>
    public sealed class JudgePanel : MonoBehaviour
    {
        public const string Title = "What did you see?";
        public const string None = "—"; // em dash
        public const string ShapeHint = "Zoom in. Does it grow into a ball?";

        public static readonly (string Label, ColorClue? Value)[] Colours =
        {
            ("Blue", ColorClue.Blue), ("White", ColorClue.White), ("Yellow", ColorClue.Yellow),
            ("Orange", ColorClue.Orange), ("Red", ColorClue.Red), (None, null),
        };
        public static readonly (string Label, TwinkleClue? Value)[] Twinkles =
        {
            ("Yes", TwinkleClue.Yes), ("No", TwinkleClue.No), (None, null),
        };
        public static readonly (string Label, ShapeSeen? Value)[] Shapes =
        {
            ("A dot", ShapeSeen.Dot), ("A round ball", ShapeSeen.Ball), (None, null),
        };

        [SerializeField] private UIDocument document;

        public bool IsOpen { get; private set; }
        /// <summary>True while any judge panel is open (input scripts stand down).</summary>
        public static bool AnyOpen
        {
            get
            {
                OpenPanels.RemoveAll(x => x == null || !x.IsOpen); // destroyed or closed panels never block input
                return OpenPanels.Count > 0;
            }
        }
        private static readonly List<JudgePanel> OpenPanels = new List<JudgePanel>();
        /// <summary>The panel opened for an observation.</summary>
        public event Action<Observation> Opened;
        /// <summary>Done was pressed: the observation's Judged* fields are written.</summary>
        public event Action<Observation> Closed;
        public Observation Current { get; private set; }
        public ColorClue? Colour { get; private set; }
        public TwinkleClue? Twinkle { get; private set; }
        public ShapeSeen? Shape { get; private set; }

        private Action<Observation> _onDone;
        private VisualElement _panel;
        private readonly List<Button> _colourButtons = new List<Button>();
        private readonly List<Button> _twinkleButtons = new List<Button>();
        private readonly List<Button> _shapeButtons = new List<Button>();

        public void Configure(UIDocument doc) { document = doc; Bind(); }

        private void OnEnable() => Bind();

        private void OnDisable()
        {
            IsOpen = false;
            OpenPanels.Remove(this);
        }

        private void Bind()
        {
            if (document == null || document.rootVisualElement == null) return;
            var root = document.rootVisualElement;
            _panel = root.Q<VisualElement>("judge");
            if (_panel == null) return;
            BindRow(root.Q<VisualElement>("colour"), Colours, _colourButtons, v => PickColour(v));
            BindRow(root.Q<VisualElement>("twinkle"), Twinkles, _twinkleButtons, v => PickTwinkle(v));
            BindRow(root.Q<VisualElement>("shape"), Shapes, _shapeButtons, v => PickShape(v));
            var hint = root.Q<Label>("shape-hint");
            if (hint != null) hint.text = ShapeHint;
            var done = root.Q<Button>("done");
            if (done != null) { done.clicked -= Done; done.clicked += Done; }
            Show();
        }

        private static void BindRow<T>(VisualElement row, (string Label, T Value)[] options, List<Button> buttons, Action<T> pick)
        {
            buttons.Clear();
            if (row == null) return;
            row.Clear();
            foreach (var o in options)
            {
                var value = o.Value;
                var b = new Button(() => pick(value)) { text = o.Label };
                b.AddToClassList("chip");
                row.Add(b);
                buttons.Add(b);
            }
        }

        /// <summary>Opens the panel for o; onDone runs after Done has written the Judged* fields.</summary>
        public void Open(Observation o, Action<Observation> onDone = null)
        {
            Current = o ?? throw new ArgumentNullException(nameof(o));
            _onDone = onDone;
            Colour = o.JudgedColor; Twinkle = o.JudgedTwinkle; Shape = o.JudgedShape;
            var root = GameRoot.Instance;
            if (root != null && root.Progress != null && root.Content != null && root.Progress.Mode == GameMode.Easy)
            {
                string bodyId = null; // the entry this observation was logged in
                foreach (var e in root.Progress.Logbook.Entries)
                    if (e.Observations != null && e.Observations.Contains(o)) { bodyId = e.BodyId; break; }
                if (bodyId != null)
                {
                    var t = EasyMode.TrueClues(o, root.Content, bodyId);
                    Colour = Colour ?? t.Colour; Twinkle = Twinkle ?? t.Twinkle; Shape = Shape ?? t.Shape;
                }
            }
            IsOpen = true;
            if (!OpenPanels.Contains(this)) OpenPanels.Add(this);
            Show();
            Opened?.Invoke(o);
        }

        public void PickColour(ColorClue? c) { Colour = c; Show(); }
        public void PickTwinkle(TwinkleClue? t) { Twinkle = t; Show(); }
        public void PickShape(ShapeSeen? s) { Shape = s; Show(); }

        public void Done()
        {
            if (!IsOpen || Current == null) return;
            var o = Current;
            o.JudgedColor = Colour;
            o.JudgedTwinkle = Twinkle;
            o.JudgedShape = Shape;
            IsOpen = false;
            OpenPanels.Remove(this);
            Current = null;
            Show();
            var cb = _onDone;
            _onDone = null;
            cb?.Invoke(o);
            Closed?.Invoke(o);
        }

        private void Show()
        {
            if (_panel == null) return;
            _panel.style.display = IsOpen ? DisplayStyle.Flex : DisplayStyle.None;
            Mark(_colourButtons, Colours, Colour);
            Mark(_twinkleButtons, Twinkles, Twinkle);
            Mark(_shapeButtons, Shapes, Shape);
        }

        private static void Mark<T>(List<Button> buttons, (string Label, T? Value)[] options, T? chosen) where T : struct
        {
            for (int i = 0; i < buttons.Count && i < options.Length; i++)
                buttons[i].EnableInClassList("chip--on", Nullable.Equals(options[i].Value, chosen));
        }
    }
}
