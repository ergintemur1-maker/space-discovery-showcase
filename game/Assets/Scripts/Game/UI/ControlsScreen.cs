using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace StarDiscovery.Game.UI
{
    /// <summary>
    /// Controls (game menu): every key and mouse action on one page, built from GameControls.All, the bindings the game
    /// reads, so it cannot go stale. A page over the menu: Back or Esc returns to it. Works without a UIDocument.
    /// </summary>
    public sealed class ControlsScreen : MonoBehaviour, IScreen
    {
        public const string Id = "controls";
        public const string Title = "Controls";

        [SerializeField] private UIDocument document;

        private VisualElement _root, _boundTo, _list;
        private readonly List<(string Input, string Action)> _rows = new List<(string Input, string Action)>();

        public bool IsOpen { get; private set; }
        /// <summary>The rows shown: input ("T", "Right drag") and what it does.</summary>
        public IReadOnlyList<(string Input, string Action)> Rows => _rows;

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
            _root = r.Q<VisualElement>("controls-root");
            _list = r.Q<VisualElement>("controls-list");
            var back = r.Q<Button>("controls-back");
            if (back != null) back.clicked += Close;
            Rebuild();
        }

        public void Open(string arg)
        {
            _rows.Clear();
            foreach (var c in GameControls.All) _rows.Add((c.Input, c.Action));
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

        public void Rebuild()
        {
            if (_root == null) return;
            _root.style.display = IsOpen ? DisplayStyle.Flex : DisplayStyle.None;
            if (!IsOpen || _list == null) return;
            _list.Clear();
            for (int i = 0; i < _rows.Count; i++)
            {
                var row = new VisualElement();
                row.AddToClassList("ctl-row");
                if (i % 2 == 1) row.AddToClassList("ctl-row--alt");
                var input = new Label(_rows[i].Input);
                input.AddToClassList("ctl-input");
                var action = new Label(_rows[i].Action);
                action.AddToClassList("ctl-action");
                row.Add(input);
                row.Add(action);
                _list.Add(row);
            }
        }
    }
}
