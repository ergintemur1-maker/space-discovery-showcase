using System;
using System.Collections.Generic;
using StarDiscovery.Core;
using UnityEngine;
using UnityEngine.InputSystem;

namespace StarDiscovery.Game.UI
{
    /// <summary>A full screen the hub can open (logbook, report, card, chart, tables, shop, encyclopedia).</summary>
    public interface IScreen
    {
        bool IsOpen { get; }
        /// <summary>arg is whatever follows "id:" in Open("id:arg"), or null.</summary>
        void Open(string arg);
        void Close();
    }

    /// <summary>
    /// Hub for the UI screens. Screens register under an id and call NotifyOpened/NotifyClosed; the hub keeps the open
    /// stack (Esc closes the top one, B toggles the logbook) and tells the input scripts when to stand down (AnyOpen).
    /// Open("encyclopedia:moon") opens the screen "encyclopedia" with arg "moon". Ids with no registered screen
    /// (chart, tables, shop, encyclopedia, e.g. in a scene without that UI) show "Soon." instead.
    /// </summary>
    public sealed class UiScreens : MonoBehaviour
    {
        public const string SoonText = "Soon.";
        public const string LogbookId = "logbook";
        /// <summary>The game menu (GameMenu.Id): Esc opens it when nothing else is open.</summary>
        public const string MenuId = "menu";
        /// <summary>Open(MenuId + ":" + EscArg): opened by Esc (during the telescope walk-up Esc only ends the walk).</summary>
        public const string EscArg = "esc";
        public static readonly string[] PlaceholderIds = { "chart", "tables", "shop", "encyclopedia" };

        private static readonly Dictionary<string, IScreen> Screens = new Dictionary<string, IScreen>();
        private static readonly List<string> Stack = new List<string>();

        /// <summary>A screen opened (id).</summary>
        public static event Action<string> ScreenOpened;
        /// <summary>A short notice for the HUD ("Soon.").</summary>
        public static event Action<string> Notice;

        /// <summary>True while a screen or the judge panel is open: look, slew and key input must be ignored.</summary>
        public static bool AnyOpen
        {
            get
            {
                Prune();
                return Stack.Count > 0 || JudgePanel.AnyOpen;
            }
        }

        public static string Top
        {
            get { Prune(); return Stack.Count > 0 ? Stack[Stack.Count - 1] : null; }
        }

        public static void Register(string id, IScreen screen) => Screens[id] = screen;

        public static void Unregister(string id, IScreen screen)
        {
            if (Screens.TryGetValue(id, out var s) && ReferenceEquals(s, screen))
            {
                Screens.Remove(id);
                Stack.Remove(id);
            }
        }

        public static bool IsRegistered(string id) => Screens.ContainsKey(id);

        /// <summary>Opens a screen; "id:arg" passes arg. Returns false (and shows "Soon.") when there is no screen for id yet.</summary>
        public static bool Open(string screenId)
        {
            if (string.IsNullOrEmpty(screenId)) return false;
            string id = screenId, arg = null;
            int colon = screenId.IndexOf(':');
            if (colon >= 0) { id = screenId.Substring(0, colon); arg = screenId.Substring(colon + 1); }
            if (Screens.TryGetValue(id, out var screen))
            {
                screen.Open(arg);
                return true;
            }
            if (Array.IndexOf(PlaceholderIds, id) >= 0) Notice?.Invoke(SoonText);
            return false;
        }

        public static void Close(string id)
        {
            if (Screens.TryGetValue(id, out var s) && s.IsOpen) s.Close();
            // a screen that stays open (the first mode pick cannot be closed) stays on the stack: input keeps standing down
            if (!Screens.TryGetValue(id, out s) || !s.IsOpen) Stack.Remove(id);
        }

        public static void CloseTop()
        {
            string top = Top;
            if (top != null) Close(top);
        }

        public static void NotifyOpened(string id)
        {
            Stack.Remove(id);
            Stack.Add(id);
            ScreenOpened?.Invoke(id);
        }

        public static void NotifyClosed(string id) => Stack.Remove(id);

        public static void ShowNotice(string text) => Notice?.Invoke(text);

        /// <summary>Closes every open screen but keep (top first).</summary>
        public static void CloseAllExcept(string keep)
        {
            Prune();
            for (int i = Stack.Count - 1; i >= 0; i--)
            {
                if (i >= Stack.Count || Stack[i] == keep) continue;
                Close(Stack[i]);
            }
        }

        /// <summary>
        /// Esc closes the top screen (a menu page first, then the menu), or with nothing open opens the game menu (never
        /// over the judge panel); B opens or closes the logbook (not while typing in its search box). Returns true when a key
        /// did something.
        /// </summary>
        public static bool HandleKeys(bool esc, bool b)
        {
            if (esc && !JudgePanel.AnyOpen)
            {
                Prune();
                if (Stack.Count > 0) { CloseTop(); return true; }
                if (Screens.TryGetValue(MenuId, out var menu)) { menu.Open(EscArg); return true; }
            }
            if (b && !JudgePanel.AnyOpen)
            {
                if (Top == LogbookId)
                {
                    // typing in the logbook's search box: B is a letter
                    if (Screens.TryGetValue(LogbookId, out var s) && s is LogbookScreen book && book.Typing) return false;
                    Close(LogbookId);
                    return true;
                }
                if (Stack.Count == 0) return Open(LogbookId);
            }
            return false;
        }

        /// <summary>Clears registry and stack (tests).</summary>
        public static void Reset()
        {
            Screens.Clear();
            Stack.Clear();
        }

        private static void Prune()
        {
            for (int i = Stack.Count - 1; i >= 0; i--)
                if (!Screens.TryGetValue(Stack[i], out var s) || !s.IsOpen) Stack.RemoveAt(i);
        }

        private void Update()
        {
            var kb = Keyboard.current;
            if (kb == null) return;
            HandleKeys(GameControls.Menu.Pressed(kb), GameControls.Logbook.Pressed(kb));
        }
    }
}
