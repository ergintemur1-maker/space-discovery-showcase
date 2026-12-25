using System.Collections.Generic;
using StarDiscovery.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace StarDiscovery.Game.UI
{
    /// <summary>
    /// Goals (game menu): Core's Goals.List for the save, each with a box ticked when done. Worked out on open. A page
    /// over the menu: Back or Esc returns to it. Works without a UIDocument.
    /// </summary>
    public sealed class GoalsScreen : MonoBehaviour, IScreen
    {
        public const string Id = "goals";
        public const string Title = "Goals";
        public const string DoneText = "Done";

        [SerializeField] private UIDocument document;

        private VisualElement _root, _boundTo, _list;
        private readonly List<(string Text, bool Done)> _rows = new List<(string Text, bool Done)>();

        public bool IsOpen { get; private set; }
        public IReadOnlyList<(string Text, bool Done)> Rows => _rows;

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
            _root = r.Q<VisualElement>("goals-root");
            _list = r.Q<VisualElement>("goals-list");
            var back = r.Q<Button>("goals-back");
            if (back != null) back.clicked += Close;
            Rebuild();
        }

        public void Open(string arg)
        {
            var root = GameRoot.Instance;
            _rows.Clear();
            _rows.AddRange(Goals.List(root != null ? root.Progress : null));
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
            foreach (var g in _rows)
            {
                var row = new VisualElement();
                row.AddToClassList("goal-row");
                if (g.Done) row.AddToClassList("goal-row--done");
                var box = new VisualElement();
                box.AddToClassList("goal-box");
                var text = new Label(g.Text);
                text.AddToClassList("goal-text");
                var done = new Label(g.Done ? DoneText : "");
                done.AddToClassList("goal-done");
                row.Add(box);
                row.Add(text);
                row.Add(done);
                _list.Add(row);
            }
        }
    }
}
