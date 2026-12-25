using System.Collections.Generic;
using StarDiscovery.Core;
using StarDiscovery.Game.Telescope;
using UnityEngine;
using UnityEngine.UIElements;

namespace StarDiscovery.Game.UI
{
    /// <summary>
    /// Saved telescope spots (spec §3): each spot's name (edit it to rename), a short state ("Not up now.", "The Moon has
    /// moved on.", "Saved at another place."), Go and Delete. Go closes the screen and swings the telescope there
    /// (TelescopeController.GoToSpot: from the naked eye through the walk-up); a spot that is not up has no Go. The
    /// states are worked out when the screen opens (SavedSpots.Resolve). P at the telescope saves a spot. Every change
    /// saves the game. Works without a UIDocument.
    /// </summary>
    public sealed class SavedSpotsScreen : MonoBehaviour, IScreen
    {
        public const string Id = "spots";
        public const string Title = "Saved spots";
        public const string EmptyText = "No spots yet.";
        public const string HintText = "At the telescope, press P to save a spot.";
        public const string GoText = "Go";
        public const string DeleteText = "Delete";

        /// <summary>One spot as shown: whether the telescope can go there now and why not.</summary>
        public readonly struct Row
        {
            public readonly SavedSpot Spot;
            public readonly bool Up;
            public readonly string State;
            public Row(SavedSpot s, bool up, string state) { Spot = s; Up = up; State = state; }
        }

        [SerializeField] private UIDocument document;
        [SerializeField] private TelescopeController controller;

        private VisualElement _root, _boundTo;
        private ScrollView _list;
        private Label _count;
        private readonly List<Row> _rows = new List<Row>();
        private readonly List<TextField> _names = new List<TextField>();

        public bool IsOpen { get; private set; }
        public IReadOnlyList<Row> Rows => _rows;

        /// <summary>The telescope Go drives (found in the scene when not set).</summary>
        public TelescopeController Controller
        {
            get
            {
                if (controller == null) controller = FindFirstObjectByType<TelescopeController>();
                return controller;
            }
            set => controller = value;
        }

        private static GameRoot Root => GameRoot.Instance;

        public void Configure(UIDocument doc, TelescopeController c = null) { document = doc; controller = c; Bind(); }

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
            _root = r.Q<VisualElement>("spots-root");
            _list = r.Q<ScrollView>("list");
            _count = r.Q<Label>("count");
            var close = r.Q<Button>("close");
            if (close != null) close.clicked += Close;
            Rebuild();
        }

        public void Open(string arg)
        {
            var root = Root;
            if (root == null || root.Progress == null) return;
            Build(root);
            IsOpen = true;
            Rebuild();
            UiScreens.NotifyOpened(Id);
        }

        public void Close()
        {
            if (!IsOpen) return;
            // a name being typed is kept (its focus-out renames) and the keys go back to the game
            _root?.panel?.focusController?.focusedElement?.Blur();
            IsOpen = false;
            Rebuild();
            UiScreens.NotifyClosed(Id);
        }

        private void Build(GameRoot root)
        {
            _rows.Clear();
            var spots = root.Progress.SavedSpots;
            if (spots == null) return;
            var loc = root.CurrentLocation;
            double jd = root.NowJdUt;
            foreach (var s in spots)
            {
                if (s == null) continue;
                if (loc == null) { _rows.Add(new Row(s, false, SavedSpots.NotUpText)); continue; }
                var r = SavedSpots.Resolve(s, jd, loc);
                _rows.Add(new Row(s, r.Up, r.Message ?? ""));
            }
        }

        /// <summary>Go: closes the screen and sends the telescope to the spot. False when it is not up (or no telescope).</summary>
        public bool Go(int index)
        {
            if (!IsOpen || index < 0 || index >= _rows.Count || !_rows[index].Up) return false;
            var tc = Controller;
            if (tc == null) return false;
            var spot = _rows[index].Spot;
            Close(); // the telescope takes input again
            return tc.GoToSpot(spot);
        }

        /// <summary>
        /// Renames spot index (SavedSpots.Rename: trimmed, short, unique) and saves. The row stays as it is (only its field
        /// shows the name as saved), so a Go or Delete click that ends the typing is not lost to a rebuilt list.
        /// </summary>
        public bool Rename(int index, string name)
        {
            var root = Root;
            if (root == null || index < 0 || index >= _rows.Count) return false;
            var spot = _rows[index].Spot;
            bool changed = SavedSpots.Rename(root.Progress.SavedSpots, spot, name);
            if (changed) root.Save();
            if (index < _names.Count) _names[index].SetValueWithoutNotify(spot.Name);
            return changed;
        }

        /// <summary>Deletes spot index and saves.</summary>
        public bool Delete(int index)
        {
            var root = Root;
            if (root == null || index < 0 || index >= _rows.Count) return false;
            root.Progress.SavedSpots.Remove(_rows[index].Spot);
            _rows.RemoveAt(index);
            root.Save();
            Rebuild();
            return true;
        }

        public void Rebuild()
        {
            if (_root == null) return;
            _root.style.display = IsOpen ? DisplayStyle.Flex : DisplayStyle.None;
            if (!IsOpen || _list == null) return;
            if (_count != null) _count.text = _rows.Count + " / " + SavedSpots.Max;
            _list.Clear();
            _names.Clear();
            if (_rows.Count == 0)
            {
                var none = new Label(EmptyText);
                none.AddToClassList("line");
                _list.Add(none);
                return;
            }
            for (int i = 0; i < _rows.Count; i++)
            {
                var r = _rows[i];
                int index = i;
                var row = new VisualElement();
                row.AddToClassList("spot-row");
                var name = new TextField { value = r.Spot.Name, maxLength = SavedSpots.MaxNameLength };
                name.AddToClassList("spot-name");
                _names.Add(name);
                name.RegisterCallback<FocusOutEvent>(_ => { if (name.value != r.Spot.Name) Rename(index, name.value); });
                name.RegisterCallback<KeyDownEvent>(e =>
                {
                    if (GameControls.DoneNaming.Pressed(e)) name.Blur();
                }, TrickleDown.TrickleDown);
                var state = new Label(r.State);
                state.AddToClassList("spot-state");
                var go = new Button(() => Go(index)) { text = GoText };
                go.AddToClassList("btn");
                go.AddToClassList("spot-go");
                go.SetEnabled(r.Up);
                var del = new Button(() => Delete(index)) { text = DeleteText };
                del.AddToClassList("btn");
                del.AddToClassList("spot-del");
                row.Add(name);
                row.Add(state);
                row.Add(go);
                row.Add(del);
                _list.Add(row);
            }
        }
    }
}
