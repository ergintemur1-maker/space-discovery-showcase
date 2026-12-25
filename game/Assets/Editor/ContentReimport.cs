using StarDiscovery.Game.Locations;
using UnityEditor;

namespace StarDiscovery.EditorTools
{
    /// <summary>
    /// content.json reimported in the editor: drop RooflineMesh's cached content so the rings are rebuilt from the new
    /// horizon masks (its static cache would otherwise keep the old file until a domain reload).
    /// </summary>
    public sealed class ContentReimport : AssetPostprocessor
    {
        public const string ContentPath = "Assets/Resources/Data/content.json";

        private static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] movedFrom)
        {
            foreach (var p in imported)
                if (p == ContentPath) { RooflineMesh.InvalidateContent(); return; }
        }
    }
}
