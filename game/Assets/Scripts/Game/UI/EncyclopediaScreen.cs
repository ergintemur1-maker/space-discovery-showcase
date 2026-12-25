using System.Collections.Generic;
using StarDiscovery.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace StarDiscovery.Game.UI
{
    /// <summary>
    /// The encyclopedia: only what the player has unlocked (articles of the words they know and of the objects they
    /// discovered). Open("encyclopedia:moon") shows that article; if it is not unlocked the list opens instead.
    /// Works without a UIDocument.
    /// </summary>
    public sealed class EncyclopediaScreen : MonoBehaviour, IScreen
    {
        public const string Id = "encyclopedia";

        [SerializeField] private UIDocument document;

        private VisualElement _root, _boundTo;
        private ScrollView _list, _detail;

        public bool IsOpen { get; private set; }
        /// <summary>Id of the article on show, or null.</summary>
        public string SelectedId { get; private set; }
        public List<EncyclopediaEntry> Entries { get; private set; } = new List<EncyclopediaEntry>();

        private static GameRoot Root => GameRoot.Instance;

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
            _root = r.Q<VisualElement>("encyclopedia-root");
            _list = r.Q<ScrollView>("list");
            _detail = r.Q<ScrollView>("detail");
            var close = r.Q<Button>("close");
            if (close != null) close.clicked += Close;
            Rebuild();
        }

        /// <summary>arg = an article id, or null for the list.</summary>
        public void Open(string arg)
        {
            var root = Root;
            if (root == null || root.Progress == null) return;
            Entries = ResearchText.Unlocked(root.Progress, root.Content);
            SelectedId = null;
            if (!string.IsNullOrEmpty(arg) && Entries.Exists(e => e.Id == arg)) SelectedId = arg;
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

        public void Select(string id)
        {
            if (!Entries.Exists(e => e.Id == id)) return;
            SelectedId = id;
            Rebuild();
        }

        public void Rebuild()
        {
            if (_root == null) return;
            _root.style.display = IsOpen ? DisplayStyle.Flex : DisplayStyle.None;
            if (!IsOpen) return;
            _list.Clear();
            if (Entries.Count == 0) _list.Add(Text("Nothing yet.", "line"));
            foreach (var e in Entries)
            {
                string id = e.Id;
                var b = new Button(() => Select(id)) { text = e.Title };
                b.AddToClassList("btn");
                b.AddToClassList("logbook-entry");
                if (id == SelectedId) b.AddToClassList("logbook-entry--on");
                _list.Add(b);
            }
            _detail.Clear();
            var sel = Entries.Find(e => e.Id == SelectedId);
            if (sel == null) return;
            _detail.Add(Text(sel.Title, "article-title"));
            _detail.Add(Text(sel.CardLine, "article-line"));
            _detail.Add(Text(sel.Article, "article-text"));
        }

        private static Label Text(string text, string cls)
        {
            var l = new Label(text);
            l.AddToClassList(cls);
            return l;
        }
    }
}
