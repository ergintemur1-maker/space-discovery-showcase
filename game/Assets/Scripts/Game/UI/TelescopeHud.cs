using StarDiscovery.Game.Telescope;
using UnityEngine;
using UnityEngine.UIElements;

namespace StarDiscovery.Game.UI
{
    /// <summary>
    /// Telescope HUD: mode label ("Finder 5x"), one message line, the finder crosshair and a small centre mark, and
    /// the prompt beside the pointer while it is on the 3D telescope ("Look through (T)").
    /// Drawn by UI Toolkit over the camera image. Works without a UIDocument (tests read the state).
    /// </summary>
    public sealed class TelescopeHud : MonoBehaviour
    {
        [SerializeField] private UIDocument document;

        public string ModeText { get; private set; } = "";
        public string MessageText { get; private set; }
        /// <summary>The prompt beside the pointer (null: none).</summary>
        public string PromptText { get; private set; }

        /// <summary>The prompt sits this far (px) right of and below the pointer.</summary>
        public const float PromptOffsetPx = 18f;

        private Label _mode, _message, _prompt;
        private Vector2 _promptAt;
        private VisualElement _cross, _centre;
        private TelescopeMode _reticle;

        public void Configure(UIDocument doc) { document = doc; Bind(); }

        private void OnEnable() => Bind();

        private void OnDisable() => UiPointer.Untrack(document);

        private void Bind()
        {
            if (document == null || document.rootVisualElement == null) return;
            UiPointer.Track(document);
            var root = document.rootVisualElement;
            _mode = root.Q<Label>("mode");
            _message = root.Q<Label>("message");
            _prompt = root.Q<Label>("prompt");
            _cross = root.Q<VisualElement>("crosshair");
            _centre = root.Q<VisualElement>("centre");
            root.RegisterCallback<GeometryChangedEvent>(_ => SizeCross());
            Push();
        }

        public void SetMode(string text) { if (text != ModeText) { ModeText = text ?? ""; Push(); } }

        public void SetMessage(string text) { if (text != MessageText) { MessageText = text; Push(); } }

        public void SetReticle(TelescopeMode mode) { if (mode != _reticle) { _reticle = mode; Push(); } }

        /// <summary>Shows text beside the pointer at screenPos (pixels, origin bottom left); null hides it.</summary>
        public void SetPrompt(string text, Vector2 screenPos)
        {
            if (text == PromptText && (text == null || screenPos == _promptAt)) return;
            PromptText = text;
            _promptAt = screenPos;
            if (_prompt == null) return;
            _prompt.text = text ?? "";
            _prompt.style.display = text == null ? DisplayStyle.None : DisplayStyle.Flex;
            var panel = _prompt.panel;
            if (text == null || panel == null) return;
            Vector2 p = RuntimePanelUtils.ScreenToPanel(panel, new Vector2(screenPos.x, Screen.height - screenPos.y));
            _prompt.style.left = p.x + PromptOffsetPx;
            _prompt.style.top = p.y + PromptOffsetPx;
        }

        /// <summary>
        /// Whether the pointer at screenPos (pixels, origin bottom left) is on any HUD element (UiPointer: this HUD's
        /// panel and every tracked one).
        /// </summary>
        public bool PointerOverUi(Vector2 screenPos)
        {
            var panel = document != null && document.rootVisualElement != null ? document.rootVisualElement.panel : null;
            return UiPointer.Over(panel, screenPos) || UiPointer.Over(screenPos);
        }

        private void Push()
        {
            if (_mode != null) _mode.text = ModeText;
            if (_message != null)
            {
                _message.text = MessageText ?? "";
                _message.style.display = string.IsNullOrEmpty(MessageText) ? DisplayStyle.None : DisplayStyle.Flex;
            }
            if (_prompt != null)
            {
                _prompt.text = PromptText ?? "";
                _prompt.style.display = PromptText == null ? DisplayStyle.None : DisplayStyle.Flex;
            }
            if (_cross != null) _cross.style.display = _reticle == TelescopeMode.Finder ? DisplayStyle.Flex : DisplayStyle.None;
            if (_centre != null) _centre.style.display = _reticle == TelescopeMode.Finder ? DisplayStyle.None : DisplayStyle.Flex;
            SizeCross();
        }

        // The finder crosshair spans the circular field (TelescopeView.FieldFrac of the shorter side).
        private void SizeCross()
        {
            if (_cross == null || document == null || document.rootVisualElement == null) return;
            var r = document.rootVisualElement.layout;
            if (float.IsNaN(r.width) || r.width <= 0) return;
            float d = TelescopeView.FieldFrac * Mathf.Min(r.width, r.height);
            _cross.style.width = d;
            _cross.style.height = d;
            _cross.style.left = (r.width - d) * 0.5f;
            _cross.style.top = (r.height - d) * 0.5f;
        }
    }
}
