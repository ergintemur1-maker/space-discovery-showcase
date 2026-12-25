using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace StarDiscovery.Game.UI
{
    /// <summary>
    /// How to play (game menu): one short page per topic of the spec, a few plain words per line, no pictures. The
    /// topics sit in a list on the left; the keys named come from GameControls, so they match the Controls page.
    /// A page over the menu: Back or Esc returns to it. Works without a UIDocument.
    /// </summary>
    public sealed class HowToPlayScreen : MonoBehaviour, IScreen
    {
        public const string Id = "howto";
        public const string Title = "How to play";

        public sealed class Page
        {
            public readonly string Title;
            public readonly string[] Lines;
            public Page(string title, params string[] lines) { Title = title; Lines = lines; }
        }

        private static Page[] _pages;

        /// <summary>The pages, in the spec's order.</summary>
        public static IReadOnlyList<Page> Pages => _pages ?? (_pages = Build());

        private static Page[] Build()
        {
            return new[]
            {
                new Page("Looking around",
                    GameControls.LookDrag.Input + " to look around.",
                    "Or use the arrow keys.",
                    "Find the Moon, stars and planets."),
                new Page("The telescope",
                    "Press " + GameControls.Telescope.Input + " to walk up and look in.",
                    "Or click the telescope.",
                    GameControls.Finder.Input + ": finder or eyepiece.",
                    "The finder is wide. The eyepiece is close.",
                    "Scroll or " + GameControls.Focus.Input + " to focus.",
                    "The view is flipped, like a real one."),
                new Page("Logging and clues",
                    "Aim at something you can see.",
                    "Press " + GameControls.Log.Input + " to write it down.",
                    "Say what you saw: colour, twinkle, shape.",
                    "Shape: zoom in. Does it grow into a ball?",
                    "Each look goes in your logbook."),
                new Page("Reports and words",
                    "Open the logbook (" + GameControls.Logbook.Input + "). Pick an entry.",
                    "Report what you think it is.",
                    "Not sure? Pick Unknown.",
                    "Right answers teach you new words.",
                    "New finds earn money.",
                    "Wrong guesses cost nothing."),
                new Page("Modes",
                    "Easy: the game tells you what you see.",
                    "Normal: hints help you work it out.",
                    "Hard: no hints.",
                    "Easy pays half.",
                    "Change it in the menu."),
                new Page("Star chart",
                    "Open the chart for a logbook entry.",
                    "Click where you saw it.",
                    "Drag to move. Scroll to zoom.",
                    "Three wrong clicks a night."),
                new Page("Shop and upgrades",
                    "Reports earn money.",
                    "Spend it in the Shop.",
                    "A solar filter, books, a bigger telescope.",
                    "Filter on (" + GameControls.Filter.Input + ") to look at the Sun.",
                    "Later: an office under darker skies."),
                new Page("Saving spots",
                    "In the telescope, press " + GameControls.SaveSpot.Input + ".",
                    "Spots shows your list.",
                    "Go turns the telescope there.",
                    "Stars stay. The Moon and planets move on."),
                new Page("Time and waiting",
                    "1×, 60× and 600× set the clock speed.",
                    "Next night and Daytime skip ahead.",
                    "Wait until… jumps to dark or moonrise.",
                    "The menu stops the clock."),
                new Page("Sky events",
                    "Meteors and eclipses come at real times.",
                    "The Almanac lists what's coming.",
                    "Click a meteor to note it.",
                    "Satellites too.",
                    "Trace meteors on the chart.",
                    "They point back to their shower."),
                new Page("Live sky",
                    "The real sky, right now, over your home.",
                    "Only at night there.",
                    "No money. Words you learn stay.",
                    "Back to office returns you."),
            };
        }

        [SerializeField] private UIDocument document;

        private VisualElement _root, _boundTo, _topics, _lines;
        private Label _title;

        public bool IsOpen { get; private set; }
        public int PageIndex { get; private set; }
        public Page Current => Pages[PageIndex];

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
            _root = r.Q<VisualElement>("howto-root");
            _topics = r.Q<VisualElement>("howto-topics");
            _lines = r.Q<VisualElement>("howto-lines");
            _title = r.Q<Label>("howto-title");
            var back = r.Q<Button>("howto-back");
            if (back != null) back.clicked += Close;
            if (_topics != null)
            {
                _topics.Clear();
                for (int i = 0; i < Pages.Count; i++)
                {
                    int index = i;
                    var b = new Button(() => ShowPage(index)) { text = Pages[i].Title };
                    b.AddToClassList("btn");
                    b.AddToClassList("topic");
                    _topics.Add(b);
                }
            }
            Rebuild();
        }

        /// <summary>Opens at the first page.</summary>
        public void Open(string arg)
        {
            PageIndex = 0;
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

        public void ShowPage(int index)
        {
            PageIndex = Mathf.Clamp(index, 0, Pages.Count - 1);
            Rebuild();
        }

        public void Rebuild()
        {
            if (_root == null) return;
            _root.style.display = IsOpen ? DisplayStyle.Flex : DisplayStyle.None;
            if (!IsOpen) return;
            var page = Current;
            if (_title != null) _title.text = page.Title;
            if (_topics != null)
                for (int i = 0; i < _topics.childCount; i++) _topics[i].EnableInClassList("topic--on", i == PageIndex);
            if (_lines == null) return;
            _lines.Clear();
            foreach (var line in page.Lines)
            {
                var l = new Label(line);
                l.AddToClassList("page-line");
                _lines.Add(l);
            }
        }
    }
}
