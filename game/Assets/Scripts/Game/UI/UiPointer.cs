using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace StarDiscovery.Game.UI
{
    /// <summary>
    /// Whether the pointer is on the game's UI (any HUD element that takes the pointer: a button, the guide's skip,
    /// anything not set to picking-mode Ignore), so a click there is a UI click and never a click on the sky or on the
    /// 3D telescope. The HUD, the telescope HUD and the guide track their UIDocuments here; the pick runs on each
    /// distinct panel they are drawn in (the game's UI shares one panel).
    /// </summary>
    public static class UiPointer
    {
        private static readonly List<UIDocument> Docs = new List<UIDocument>();
        private static readonly List<IPanel> Panels = new List<IPanel>();

        public static void Track(UIDocument doc)
        {
            if (doc != null && !Docs.Contains(doc)) Docs.Add(doc);
        }

        public static void Untrack(UIDocument doc) => Docs.Remove(doc);

        /// <summary>Whether the pointer at screenPos (pixels, origin bottom left) is on a UI element of a tracked document's panel.</summary>
        public static bool Over(Vector2 screenPos)
        {
            Panels.Clear();
            for (int i = Docs.Count - 1; i >= 0; i--)
            {
                var d = Docs[i];
                if (d == null) { Docs.RemoveAt(i); continue; }
                if (!d.isActiveAndEnabled) continue;
                var root = d.rootVisualElement;
                var panel = root != null ? root.panel : null;
                if (panel != null && !Panels.Contains(panel)) Panels.Add(panel);
            }
            foreach (var p in Panels)
                if (Over(p, screenPos)) return true;
            return false;
        }

        /// <summary>
        /// Whether the pointer at screenPos (pixels, origin bottom left) is on an element of panel: the panel's pick finds
        /// anything that takes the pointer (roots and decoration are picking-mode Ignore, hidden screens are not drawn).
        /// </summary>
        public static bool Over(IPanel panel, Vector2 screenPos)
        {
            if (panel == null) return false;
            Vector2 p = RuntimePanelUtils.ScreenToPanel(panel, new Vector2(screenPos.x, Screen.height - screenPos.y));
            return panel.Pick(p) != null;
        }

        /// <summary>Forgets every tracked document (tests).</summary>
        public static void Reset() => Docs.Clear();
    }
}
