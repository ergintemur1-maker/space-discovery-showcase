using StarDiscovery.Game.UI;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace StarDiscovery.EditorTools
{
    /// <summary>
    /// Adds the game UI (Task 18) to every location scene, under the existing "UI" object (made by
    /// "Set Up Telescope In Location Scenes"): game HUD ("GameHud", not Task 16's "Hud"), guide, logbook, report, card and the UiScreens hub. Sorting
    /// order, one per document: telescope HUD 0 and judge 10 (SceneSetup), HUD 1, guide 2, live sky 3, almanac 4,
    /// logbook 5, chart 6, tables 7, shop 8, encyclopedia 9, wait until 11, saved spots 12, look line 13, Tonight's card 14 (with the reminder runner), game menu 15 (with How to
    /// play, Controls and Goals), report 20, card 30, mode picker 40. Safe to re-run.
    /// </summary>
    public static class UiSetup
    {
        private static readonly string[] LocationIds = { "istanbul_street", "alqueva", "live_home" };
        private static readonly string[] Names = { "GameHud", "Tutorial", "Guide", "Logbook", "Report", "Card", "Chart", "Tables", "Shop", "Encyclopedia", "Almanac", "LiveSky", "WaitUntil", "Spots", "LookLine", "Tonight", "Menu", "ModePicker" };

        [MenuItem("Star Discovery/Set Up Game UI In Location Scenes")]
        public static void SetupAll()
        {
            string previous = EditorSceneManager.GetActiveScene().path;
            for (int i = 0; i < SceneManager.sceneCount; i++)
                if (SceneManager.GetSceneAt(i).isDirty)
                    throw new System.InvalidOperationException("Save or discard changes in " + SceneManager.GetSceneAt(i).path + " first.");
            foreach (var id in LocationIds)
            {
                string path = "Assets/Scenes/Loc_" + id + ".unity";
                if (AssetDatabase.LoadAssetAtPath<SceneAsset>(path) != null) Setup(path); // live_home: made by Live Sky: Home Scene
            }
            AssetDatabase.SaveAssets();
            if (!string.IsNullOrEmpty(previous)) EditorSceneManager.OpenScene(previous, OpenSceneMode.Single);
        }

        private static void Setup(string path)
        {
            var scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
            var ui = GameObject.Find("UI");
            if (ui == null) throw new System.InvalidOperationException("No UI object in " + path + " (run Set Up Telescope In Location Scenes first)");
            foreach (var n in Names)
            {
                var old = ui.transform.Find(n);
                if (old != null) Object.DestroyImmediate(old.gameObject);
            }
            if (ui.GetComponent<UiScreens>() == null) ui.AddComponent<UiScreens>();

            var panel = AssetDatabase.LoadAssetAtPath<PanelSettings>(StarDiscovery.EditorTools.SceneSetup.UiDir + "/GamePanel.asset");
            if (panel == null) throw new System.IO.FileNotFoundException("UI/GamePanel.asset");

            var judge = ui.GetComponentInChildren<JudgePanel>(true);
            var hud = Doc(ui, "GameHud", "Hud", panel, 1, out var hudDoc);
            hud.AddComponent<Hud>().Configure(hudDoc);
            // Plan 4 Task 4: the guided first nights (replaces the old "Tutorial" object), 2
            var guide = Doc(ui, "Guide", "Guide", panel, 2, out var guideDoc);
            guide.AddComponent<Guide>().Configure(guideDoc);
            var book = Doc(ui, "Logbook", "Logbook", panel, 5, out var bookDoc);
            book.AddComponent<LogbookScreen>().Configure(bookDoc, judge);
            var card = Doc(ui, "Card", "Card", panel, 30, out var cardDoc);
            var cardScreen = card.AddComponent<CongratsCard>();
            cardScreen.Configure(cardDoc);
            var rep = Doc(ui, "Report", "Report", panel, 20, out var repDoc);
            rep.AddComponent<ReportScreen>().Configure(repDoc, cardScreen);
            // Task 19: chart 6, tables 7, shop 8, encyclopedia 9 (under the judge panel at 10)
            var chart = Doc(ui, "Chart", "Chart", panel, 6, out var chartDoc);
            chart.AddComponent<StarChartScreen>().Configure(chartDoc);
            var tables = Doc(ui, "Tables", "Tables", panel, 7, out var tablesDoc);
            tables.AddComponent<PlanetTablesScreen>().Configure(tablesDoc);
            var shop = Doc(ui, "Shop", "Shop", panel, 8, out var shopDoc);
            shop.AddComponent<ShopScreen>().Configure(shopDoc);
            var enc = Doc(ui, "Encyclopedia", "Encyclopedia", panel, 9, out var encDoc);
            enc.AddComponent<EncyclopediaScreen>().Configure(encDoc);
            // Plan 3: the Almanac book, 4 (opened from the HUD on its own)
            var alm = Doc(ui, "Almanac", "Almanac", panel, 4, out var almDoc);
            alm.AddComponent<AlmanacScreen>().Configure(almDoc);
            // Plan 3 Task 6: Live sky (spot picker, night gate), 3
            var live = Doc(ui, "LiveSky", "LiveSky", panel, 3, out var liveDoc);
            var map = AssetDatabase.LoadAssetAtPath<Texture2D>(LiveSkySetup.MapPath);
            if (map == null) throw new System.IO.FileNotFoundException(LiveSkySetup.MapPath);
            live.AddComponent<LiveSkyScreen>().Configure(liveDoc, map);
            // Plan 4 Task 2: Wait until… (11) and the saved spots (12)
            var wait = Doc(ui, "WaitUntil", "WaitUntil", panel, 11, out var waitDoc);
            wait.AddComponent<WaitUntilMenu>().Configure(waitDoc);
            var spots = Doc(ui, "Spots", "Spots", panel, 12, out var spotsDoc);
            spots.AddComponent<SavedSpotsScreen>().Configure(spotsDoc, Object.FindFirstObjectByType<StarDiscovery.Game.Telescope.TelescopeController>());
            // Plan 5 Task 9: the look line (what you look at, near the bottom), 13
            var lookLine = Doc(ui, "LookLine", "LookLine", panel, 13, out var lookDoc);
            lookLine.AddComponent<LookLinePanel>().Configure(lookDoc, Object.FindFirstObjectByType<StarDiscovery.Game.Telescope.TelescopeController>());
            // Plan 6 Task 8: Tonight's card (top left, under the HUD), 14
            var tonight = Doc(ui, "Tonight", "Tonight", panel, 14, out var tonightDoc);
            tonight.AddComponent<TonightCard>().Configure(tonightDoc);
            tonight.AddComponent<ReminderRunner>(); // Plan 6 Task 9: the Almanac's reminders
            // Plan 4 Task 3: the game menu (Esc) with How to play, Controls and Goals on the same document, 15
            var menu = Doc(ui, "Menu", "Menu", panel, 15, out var menuDoc);
            menu.AddComponent<GameMenu>().Configure(menuDoc, Object.FindFirstObjectByType<StarDiscovery.Game.Telescope.TelescopeController>());
            menu.AddComponent<HowToPlayScreen>().Configure(menuDoc);
            menu.AddComponent<ControlsScreen>().Configure(menuDoc);
            menu.AddComponent<GoalsScreen>().Configure(menuDoc);
            // Plan 5 Task 8: the mode picker (new game, and Mode in the menu), above everything, 40
            var modePicker = Doc(ui, "ModePicker", "ModePicker", panel, 40, out var modeDoc);
            modePicker.AddComponent<ModePicker>().Configure(modeDoc);

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, path);
        }

        private static GameObject Doc(GameObject ui, string name, string uxml, PanelSettings panel, int order, out UIDocument doc)
        {
            var tree = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(StarDiscovery.EditorTools.SceneSetup.UiDir + "/" + uxml + ".uxml");
            if (tree == null) throw new System.IO.FileNotFoundException("UI/" + uxml + ".uxml");
            var go = new GameObject(name);
            go.transform.SetParent(ui.transform, false);
            doc = go.AddComponent<UIDocument>();
            doc.panelSettings = panel;
            doc.visualTreeAsset = tree;
            doc.sortingOrder = order;
            return go;
        }
    }
}
