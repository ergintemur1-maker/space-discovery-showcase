using StarDiscovery.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace StarDiscovery.Game.UI
{
    /// <summary>
    /// The shop: every item with its name, price and Buy; messages "Bought.", "Not enough money." and "Owned.".
    /// Buying the office asks "Move to Alqueva?" first (Yes buys, then GameRoot.MoveTo; No does nothing). If the
    /// scene cannot be loaded (GameRoot.CanMoveTo) nothing is bought: "Can't go there yet.". An owned location that is
    /// not the current one shows "Go" instead of Buy. Every purchase saves. Works without a UIDocument.
    /// </summary>
    public sealed class ShopScreen : MonoBehaviour, IScreen
    {
        public const string Id = "shop";

        [SerializeField] private UIDocument document;

        private VisualElement _root, _boundTo, _confirm;
        private ScrollView _list;
        private Label _message, _money, _question;
        /// <summary>The balance as shown (for tests).</summary>
        public string MoneyText { get; private set; } = "";

        public bool IsOpen { get; private set; }
        public string Message { get; private set; } = "";
        /// <summary>The item waiting for a Yes/No (the office), or null.</summary>
        public string PendingItemId { get; private set; }
        public string Question { get; private set; } = "";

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
            _root = r.Q<VisualElement>("shop-root");
            _list = r.Q<ScrollView>("list");
            _message = r.Q<Label>("message");
            _money = r.Q<Label>("money");
            _confirm = r.Q<VisualElement>("confirm-root");
            _question = r.Q<Label>("question");
            var close = r.Q<Button>("close");
            if (close != null) close.clicked += Close;
            var yes = r.Q<Button>("yes");
            if (yes != null) yes.clicked += () => Confirm(true);
            var no = r.Q<Button>("no");
            if (no != null) no.clicked += () => Confirm(false);
            Rebuild();
        }

        public void Open(string arg)
        {
            if (Root == null || Root.Progress == null) return;
            if (Root.IsLive) { UiScreens.ShowNotice(LiveSky.NotInLiveText); return; } // Live sky: knowledge only
            IsOpen = true;
            Message = "";
            PendingItemId = null;
            Rebuild();
            UiScreens.NotifyOpened(Id);
        }

        public void Close()
        {
            if (!IsOpen) return;
            IsOpen = false;
            PendingItemId = null;
            Rebuild();
            UiScreens.NotifyClosed(Id);
        }

        /// <summary>
        /// The Buy button. A normal item is bought at once. The office: if it is owned or too dear the message says so,
        /// otherwise the "Move to Alqueva?" question is asked and nothing is bought until Confirm(true).
        /// </summary>
        public void Buy(string itemId)
        {
            var root = Root;
            if (root == null || root.Progress == null) return;
            var item = root.Content.Item(itemId);
            if (item == null) return;
            string loc = ResearchText.LocationOf(item);
            if (loc != null && !root.Progress.Owned.Contains(item.Id) && root.Progress.Money >= item.Price)
            {
                if (!root.CanMoveTo(loc)) { Message = ResearchText.CantGo; Rebuild(); return; }
                PendingItemId = item.Id;
                Question = ResearchText.MoveQuestion(root.Content.Location(loc));
                Message = "";
                Rebuild();
                return;
            }
            Complete(item);
        }

        /// <summary>Answers the "Move to ...?" question.</summary>
        public void Confirm(bool yes)
        {
            var root = Root;
            string id = PendingItemId;
            PendingItemId = null;
            if (!yes || id == null || root == null) { Rebuild(); return; }
            Complete(root.Content.Item(id));
        }

        private void Complete(ShopItem item)
        {
            var root = Root;
            var p = root.Progress;
            string loc0 = ResearchText.LocationOf(item);
            // an unreachable office is never bought (owned / too dear still answer with their own message)
            if (loc0 != null && !p.Owned.Contains(item.Id) && p.Money >= item.Price && !root.CanMoveTo(loc0))
            {
                Message = ResearchText.CantGo;
                Rebuild();
                return;
            }
            var result = Shop.Buy(item.Id, p, root.Content);
            Message = ResearchText.BuyMessage(result);
            if (result == BuyResult.Ok)
            {
                string loc = ResearchText.LocationOf(item);
                if (loc != null) root.MoveTo(loc);
                root.Save();
                if (item.Id == GuideFlow.FilterItemId) GuideHooks.Raise(GuideEvent.BoughtFilter, root);
            }
            Rebuild();
        }

        /// <summary>The Go button of an owned location that is not the current one.</summary>
        public void Go(string locationId)
        {
            var root = Root;
            if (root == null || root.Progress == null) return;
            if (!root.CanMoveTo(locationId)) { Message = ResearchText.CantGo; Rebuild(); return; }
            root.MoveTo(locationId);
        }

        /// <summary>The location an owned location item would take the player to, or null (not a location, not owned, or already there).</summary>
        public static string GoTarget(ShopItem item, PlayerProgress p)
        {
            string loc = ResearchText.LocationOf(item);
            return loc != null && p.Owned.Contains(item.Id) && p.LocationId != loc ? loc : null;
        }

        public void Rebuild()
        {
            if (_root == null) return;
            _root.style.display = IsOpen ? DisplayStyle.Flex : DisplayStyle.None;
            if (!IsOpen) return;
            var root = Root;
            if (root == null || root.Progress == null) return;
            var p = root.Progress;
            if (_money != null) _money.text = MoneyText = StarDiscovery.Core.MoneyText.Format(p.Money);
            if (_message != null) _message.text = Message;
            if (_confirm != null) _confirm.style.display = PendingItemId != null ? DisplayStyle.Flex : DisplayStyle.None;
            if (_question != null) _question.text = Question;
            _list.Clear();
            foreach (var item in root.Content.Data.Shop)
            {
                string id = item.Id;
                bool owned = p.Owned.Contains(id);
                var row = new VisualElement();
                row.AddToClassList("shop-row");
                if (owned) row.AddToClassList("shop-row--owned");
                var name = new Label(item.Name);
                name.AddToClassList("shop-name");
                var price = new Label(StarDiscovery.Core.MoneyText.Format(item.Price));
                price.AddToClassList("shop-price");
                string go = GoTarget(item, p);
                var buy = go != null ? new Button(() => Go(go)) { text = "Go" } : new Button(() => Buy(id)) { text = "Buy" };
                buy.AddToClassList("btn");
                if (go == null && !owned && id == GuideFlow.FilterItemId && GuideHooks.AtStep(GuideFlow.BuyFilter, root))
                    buy.AddToClassList(GuideHooks.GlowClass); // the guide's "Buy the solar filter."
                row.Add(name);
                row.Add(price);
                row.Add(buy);
                _list.Add(row);
            }
        }
    }
}
