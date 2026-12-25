using StarDiscovery.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace StarDiscovery.Game.UI
{
    /// <summary>
    /// "Congrats! You discovered the Moon": CardTitle, CardLine and Read more (opens the encyclopedia entry through
    /// UiScreens.Open("encyclopedia:&lt;articleId&gt;")). Works without a UIDocument.
    /// </summary>
    public sealed class CongratsCard : MonoBehaviour, IScreen
    {
        public const string Id = "card";

        [SerializeField] private UIDocument document;

        private VisualElement _root, _boundTo;
        private Label _title, _line;
        private Button _more;

        public bool IsOpen { get; private set; }
        public string Title { get; private set; }
        public string Line { get; private set; }
        public string ArticleId { get; private set; }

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
            if (ReferenceEquals(_boundTo, r)) return; // already wired to this tree
            _boundTo = r;
            _root = r.Q<VisualElement>("card-root");
            _title = r.Q<Label>("title");
            _line = r.Q<Label>("line");
            _more = r.Q<Button>("more");
            var close = r.Q<Button>("close");
            if (close != null) close.clicked += Close;
            if (_more != null) _more.clicked += ReadMore;
            Push();
        }

        /// <summary>Shows a card for a report result (NewWord or Correct).</summary>
        public void Show(ReportResult r, ContentDb content) => Show(r.CardTitle, r.CardLine, UiText.ArticleFor(r, content));

        public void Show(string title, string line, string articleId)
        {
            Title = title;
            Line = line;
            ArticleId = articleId;
            IsOpen = true;
            Push();
            UiScreens.NotifyOpened(Id);
        }

        void IScreen.Open(string arg) { } // only opened by Show

        public void Close()
        {
            if (!IsOpen) return;
            IsOpen = false;
            Push();
            UiScreens.NotifyClosed(Id);
        }

        public void ReadMore()
        {
            string article = ArticleId;
            Close();
            if (!string.IsNullOrEmpty(article)) UiScreens.Open("encyclopedia:" + article);
        }

        private void Push()
        {
            if (_root == null) return;
            _root.style.display = IsOpen ? DisplayStyle.Flex : DisplayStyle.None;
            if (_title != null) _title.text = Title ?? "";
            if (_line != null) _line.text = Line ?? "";
            if (_more != null) _more.style.display = string.IsNullOrEmpty(ArticleId) ? DisplayStyle.None : DisplayStyle.Flex;
        }
    }
}
