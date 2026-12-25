using System.Collections.Generic;
using StarDiscovery.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace StarDiscovery.Game.UI
{
    /// <summary>
    /// Monthly planet tables (needs the book): a month picker (default the current game month, local time) and the
    /// rows Planet, Date, RA (h m), Dec (°), Mag from PlanetTables.ForMonth. Works without a UIDocument.
    /// </summary>
    public sealed class PlanetTablesScreen : MonoBehaviour, IScreen
    {
        public const string Id = "tables";

        [SerializeField] private UIDocument document;

        private VisualElement _root, _boundTo, _grid;
        private Label _month;

        public bool IsOpen { get; private set; }
        public int Year { get; private set; }
        public int Month { get; private set; }
        public string MonthText { get; private set; } = "";
        /// <summary>The text of each row, as shown: [planet, date, RA, Dec, mag]; the header is separate.</summary>
        public List<string[]> Rows { get; private set; } = new List<string[]>();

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
            _root = r.Q<VisualElement>("tables-root");
            _grid = r.Q<VisualElement>("grid");
            _month = r.Q<Label>("month");
            var close = r.Q<Button>("close");
            if (close != null) close.clicked += Close;
            var prev = r.Q<Button>("prev");
            if (prev != null) prev.clicked += () => Step(-1);
            var next = r.Q<Button>("next");
            if (next != null) next.clicked += () => Step(1);
            Rebuild();
        }

        public void Open(string arg)
        {
            var root = Root;
            if (root == null || root.Progress == null) return;
            if (!root.Progress.Owned.Contains(Hud.TablesItemId)) return; // the tables are a book from the shop
            var local = root.CurrentLocation.JdUtToLocal(root.NowJdUt);
            Year = local.Year;
            Month = local.Month;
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

        public void Step(int months)
        {
            int y = Year, m = Month;
            ResearchText.AddMonths(ref y, ref m, months);
            if (y < 1900 || y > 2100) return;
            Year = y;
            Month = m;
            Rebuild();
        }

        public void Rebuild()
        {
            Rows = new List<string[]>();
            MonthText = "";
            if (IsOpen)
            {
                MonthText = ResearchText.MonthTitle(Year, Month);
                foreach (var row in PlanetTables.ForMonth(Year, Month)) Rows.Add(ResearchText.TableRow(row));
            }
            if (_root == null) return;
            _root.style.display = IsOpen ? DisplayStyle.Flex : DisplayStyle.None;
            if (!IsOpen) return;
            if (_month != null) _month.text = MonthText;
            _grid.Clear();
            _grid.Add(Line(ResearchText.TableHeader, true, false));
            string lastDate = null;
            bool alt = false;
            foreach (var cells in Rows)
            {
                if (cells[1] != lastDate) { alt = !alt; lastDate = cells[1]; } // one shade per date
                _grid.Add(Line(cells, false, alt));
            }
        }

        private static VisualElement Line(string[] cells, bool head, bool alt)
        {
            var row = new VisualElement();
            row.AddToClassList("grid-row");
            if (head) row.AddToClassList("grid-row--head");
            if (alt) row.AddToClassList("grid-row--alt");
            for (int i = 0; i < cells.Length; i++)
            {
                var l = new Label(cells[i]);
                l.AddToClassList("grid-cell");
                if (i == 0) l.AddToClassList("grid-cell--first");
                if (i >= 2) l.AddToClassList("grid-cell--num");
                if (head) l.AddToClassList("grid-cell--head");
                row.Add(l);
            }
            return row;
        }
    }
}
