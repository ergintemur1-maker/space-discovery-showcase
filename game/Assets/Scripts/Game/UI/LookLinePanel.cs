using System;
using System.Collections.Generic;
using StarDiscovery.Core;
using StarDiscovery.Game.Telescope;
using UnityEngine;
using UnityEngine.UIElements;

namespace StarDiscovery.Game.UI
{
    /// <summary>
    /// The look line (Plan 5 spec §5): one small panel near the bottom of the view with a line about what the player
    /// is looking at, the body Log would log (TelescopeController.TargetInView). It shows after the target is held half
    /// a second and goes a second after it leaves (LookTimer, on the unscaled real clock, so menus and pause never
    /// stall it), checked every CheckSeconds, fading over FadeSeconds. Easy names the body (LookLines.For) and teaches
    /// the name (EasyMode.Name, once per showing); Normal gives the hint; Hard shows nothing. Hidden while a screen or
    /// the judge panel is open. Never takes the pointer. Works without a UIDocument (tests call Tick and read Line).
    /// The line is worked out once per body and mode: nothing allocates while the target stays.
    /// </summary>
    public sealed class LookLinePanel : MonoBehaviour
    {
        public const float CheckSeconds = 0.2f;
        public const float FadeSeconds = 0.25f;
        /// <summary>USS class on the panel while a line shows (opacity 1; without it 0).</summary>
        public const string OnClass = "look-panel--on";

        [SerializeField] private UIDocument document;
        [SerializeField] private TelescopeController controller;

        private readonly LookTimer _timer = new LookTimer();
        private GameRoot _root;
        private bool _looked;
        private double _nextCheck = double.NegativeInfinity;
        private VisualElement _boundTo, _panel;
        private Label _label;
        private bool _on;
        // the line was worked out for this body, mode, content and facts
        private string _lineId, _line;
        private GameMode _lineMode;
        private ContentDb _lineContent;
        private StarFacts _lineFacts;
        // the body Easy last named while shown (named once per showing)
        private string _namedId;

        public GameRoot Root { get => _root != null ? _root : GameRoot.Instance; set => _root = value; }
        public TelescopeController Controller { get => controller; set { controller = value; _looked = true; } }
        /// <summary>The line on screen, or null.</summary>
        public string Line { get; private set; }
        /// <summary>The body whose line is up (LookTimer.Shown), or null.</summary>
        public string ShownId { get; private set; }

        public void Configure(UIDocument doc, TelescopeController tc)
        {
            document = doc;
            controller = tc;
            Bind();
        }

        private void OnEnable() => Bind();

        private void Bind()
        {
            if (document == null || document.rootVisualElement == null) return;
            var r = document.rootVisualElement;
            if (ReferenceEquals(_boundTo, r)) return;
            _boundTo = r;
            _label = r.Q<Label>(className: "look-line");
            _panel = _label != null ? _label.parent : null;
            if (_panel == null) return;
            _panel.style.transitionProperty = new List<StylePropertyName> { new StylePropertyName("opacity") };
            _panel.style.transitionDuration = new List<TimeValue> { new TimeValue(FadeSeconds, TimeUnit.Second) };
            _on = !string.IsNullOrEmpty(Line);
            _label.text = Line ?? "";
            _panel.EnableInClassList(OnClass, _on);
        }

        private void Update()
        {
            double now = Time.realtimeSinceStartupAsDouble;
            if (now < _nextCheck) return;
            _nextCheck = now + CheckSeconds;
            Tick(now);
        }

        /// <summary>One check of the line at nowSec (a monotonic real clock, seconds); public so tests can drive it.</summary>
        public void Tick(double nowSec)
        {
            var root = Root;
            var p = root != null ? root.Progress : null;
            bool hidden = p == null || !ModeRules.HasLookLine(p.Mode) || UiScreens.AnyOpen;
            string target = null;
            if (!hidden)
            {
                var tc = FindController();
                if (tc != null) target = tc.TargetInView()?.Id;
            }
            ShownId = _timer.Update(target, nowSec);
            if (ShownId == null) _namedId = null;
            else if (!hidden && p.Mode == GameMode.Easy && !string.Equals(ShownId, _namedId, StringComparison.Ordinal))
            {
                _namedId = ShownId;
                EasyMode.Name(p, root.Content, ShownId);
                GuideHooks.Refresh(root); // a star the line named may be the guide's star to name
            }
            Line = hidden || ShownId == null ? null : LineFor(p.Mode, ShownId, root.Content, root.Facts);
            Show(Line);
        }

        private TelescopeController FindController()
        {
            if (controller == null && !_looked)
            {
                _looked = true; // once, not every check
                controller = FindFirstObjectByType<TelescopeController>();
            }
            return controller;
        }

        private string LineFor(GameMode mode, string id, ContentDb content, StarFacts facts)
        {
            if (!string.Equals(id, _lineId, StringComparison.Ordinal) || mode != _lineMode
                || !ReferenceEquals(content, _lineContent) || !ReferenceEquals(facts, _lineFacts))
            {
                _lineId = id;
                _lineMode = mode;
                _lineContent = content;
                _lineFacts = facts;
                _line = LookLines.For(mode, id, content, facts);
            }
            return _line;
        }

        // Fades in with the new text; fading out keeps the old text until it is gone.
        private void Show(string line)
        {
            if (_panel == null) return;
            bool on = !string.IsNullOrEmpty(line);
            if (on && !ReferenceEquals(_label.text, line)) _label.text = line;
            if (on == _on) return;
            _on = on;
            _panel.EnableInClassList(OnClass, on);
        }
    }
}
