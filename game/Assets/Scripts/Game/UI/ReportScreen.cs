using System.Collections.Generic;
using System.Globalization;
using StarDiscovery.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace StarDiscovery.Game.UI
{
    /// <summary>
    /// Report on a logbook entry. Word = the words the player knows + "Unknown"; Name = the names the player knows
    /// + "No name", hidden while the word is Unknown (UiText guards both lists: a name the player has not learned is
    /// never offered). Submit sends it to GameRoot.SubmitReport and shows the verdict, or the congrats card.
    /// Works without a UIDocument (tests call SelectWord / SelectName / Submit).
    /// </summary>
    public sealed class ReportScreen : MonoBehaviour, IScreen
    {
        public const string Id = "report";
        public const string CantReport = "Can't report that.";

        [SerializeField] private UIDocument document;
        [SerializeField] private CongratsCard card;

        private VisualElement _root, _nameRow, _boundTo;
        private Label _title, _message;
        private DropdownField _word, _name;

        public bool IsOpen { get; private set; }
        public int EntryNumber { get; private set; }
        public string Word { get; private set; } = Report.Unknown;
        public string NameChoice { get; private set; } = UiText.NoName;
        public string Message { get; private set; } = "";
        public List<string> WordChoices { get; private set; } = new List<string>();
        public List<string> NameChoices { get; private set; } = new List<string>();
        public bool NameRowVisible => UiText.NamesVisible(Word);
        public ReportResult LastResult { get; private set; }

        private static GameRoot Root => GameRoot.Instance;

        public void Configure(UIDocument doc, CongratsCard c)
        {
            document = doc;
            card = c;
            Listen();
            Bind();
        }

        private void OnEnable()
        {
            UiScreens.Register(Id, this);
            Listen();
            Bind();
        }

        private void OnDisable()
        {
            UiScreens.Unregister(Id, this);
            GameRoot.EntryDeleted -= OnEntryDeleted;
            IsOpen = false;
        }

        private void Listen()
        {
            GameRoot.EntryDeleted -= OnEntryDeleted;
            GameRoot.EntryDeleted += OnEntryDeleted;
        }

        // The entry on show was deleted: nothing left to report, so the screen closes.
        private void OnEntryDeleted(int number)
        {
            if (this == null) { GameRoot.EntryDeleted -= OnEntryDeleted; return; } // destroyed without OnDisable (edit mode)
            if (IsOpen && EntryNumber == number) Close();
        }

        private void Bind()
        {
            if (document == null || document.rootVisualElement == null) return;
            var r = document.rootVisualElement;
            if (ReferenceEquals(_boundTo, r)) return;
            _boundTo = r;
            _root = r.Q<VisualElement>("report-root");
            _nameRow = r.Q<VisualElement>("name-row");
            _title = r.Q<Label>("title");
            _message = r.Q<Label>("message");
            _word = r.Q<DropdownField>("word");
            _name = r.Q<DropdownField>("name");
            if (_word != null) _word.RegisterValueChangedCallback(e => { if (e.newValue != Word) SelectWord(e.newValue); });
            if (_name != null) _name.RegisterValueChangedCallback(e => { if (e.newValue != NameChoice) SelectName(e.newValue); });
            var close = r.Q<Button>("close");
            if (close != null) close.clicked += Close;
            _submit = r.Q<Button>("submit");
            if (_submit != null) _submit.clicked += () => Submit();
            Push();
        }

        /// <summary>arg = the logbook entry number.</summary>
        public void Open(string arg)
        {
            if (!int.TryParse(arg, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n)) return;
            OpenFor(n);
        }

        public void OpenFor(int entryNumber)
        {
            var root = Root;
            if (root == null || root.Progress == null) return;
            var entry = root.Progress.Logbook.Find(entryNumber);
            if (entry == null) return; // a deleted (or unknown) entry: stays closed
            EntryNumber = entryNumber;
            WordChoices = UiText.Words(root.Progress);
            NameChoices = UiText.Names(root.Progress);
            Word = Report.Unknown;
            NameChoice = UiText.NoName;
            if (root.Progress.Mode == GameMode.Easy)
            {
                // Easy: the report is pre-picked (the name is learned first, so the choices offer it); Send is still the player's
                var pre = EasyMode.Prefill(entry, root.Progress, root.Content);
                WordChoices = UiText.Words(root.Progress);
                NameChoices = UiText.Names(root.Progress);
                if (WordChoices.Contains(pre.Word)) Word = pre.Word;
                if (pre.Name != null && NameChoices.Contains(pre.Name)) NameChoice = pre.Name;
            }
            Message = "";
            LastResult = null;
            IsOpen = true;
            Push();
            UiScreens.NotifyOpened(Id);
        }

        public void Close()
        {
            if (!IsOpen) return;
            IsOpen = false;
            Push();
            UiScreens.NotifyClosed(Id);
        }

        public void SelectWord(string word)
        {
            if (!WordChoices.Contains(word)) return;
            Word = word;
            Message = "";
            Push();
        }

        public void SelectName(string name)
        {
            if (!NameChoices.Contains(name)) return; // never a name the player does not know
            NameChoice = name;
            Message = "";
            Push();
        }

        /// <summary>Sends the report. Verdict text goes to Message; NewWord and Correct close this screen and show the card.</summary>
        public ReportResult Submit()
        {
            var root = Root;
            if (root == null || !IsOpen) return null;
            var report = UiText.BuildReport(EntryNumber, Word, NameChoice);
            ReportResult result;
            try { result = root.SubmitReport(report); }
            catch (System.ArgumentException e)
            {
                Debug.LogException(e);
                Message = CantReport;
                Push();
                return null;
            }
            LastResult = result;
            if (UiText.ShowsCard(result))
            {
                Close();
                if (card == null) card = FindFirstObjectByType<CongratsCard>();
                if (card != null) card.Show(result, root.Content);
            }
            else
            {
                Message = UiText.Verdict(result) ?? "";
                // a changed word list (never happens without a card) would show here; refresh anyway
                WordChoices = UiText.Words(root.Progress);
                NameChoices = UiText.Names(root.Progress);
                Push();
            }
            return result;
        }

        private void Push()
        {
            if (_root == null) return;
            _root.style.display = IsOpen ? DisplayStyle.Flex : DisplayStyle.None;
            var root = Root;
            if (_title != null && root != null && root.Progress != null)
            {
                var e = root.Progress.Logbook.Find(EntryNumber);
                _title.text = e != null ? "Report " + UiText.EntryTitle(e, root.Progress, root.Content) : "Report";
            }
            if (_word != null) { _word.choices = WordChoices; _word.SetValueWithoutNotify(Word); }
            if (_name != null) { _name.choices = NameChoices; _name.SetValueWithoutNotify(NameChoice); }
            if (_nameRow != null) _nameRow.style.display = NameRowVisible ? DisplayStyle.Flex : DisplayStyle.None;
            if (_message != null) _message.text = Message;
            // the guide's "Report it.": a new word comes from Unknown, so Send glows while Unknown is picked (the step's own body)
            if (_submit != null)
                _submit.EnableInClassList(GuideHooks.GlowClass, IsOpen && Word == Report.Unknown && root != null && root.Progress != null
                    && GuideHooks.ReportGlows(root.Progress.Logbook.Find(EntryNumber), root));
        }

        private Button _submit;
    }
}
