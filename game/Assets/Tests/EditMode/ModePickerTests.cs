using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using NUnit.Framework;
using StarDiscovery.Core;
using StarDiscovery.Game;
using StarDiscovery.Game.UI;
using UnityEngine;

namespace StarDiscovery.Tests
{
    /// <summary>Plan 5 Task 8: the mode picker, Mode and New game in the Esc menu. Temp saves only.</summary>
    public class ModePickerTests
    {
        private readonly List<GameObject> _gos = new List<GameObject>();
        private string _dir, _save;
        private GameRoot _root;
        private GameMenu _menu;
        private ModePicker _picker;

        [SetUp]
        public void SetUp()
        {
            UiScreens.Reset();
            _dir = Path.Combine(Path.GetTempPath(), "sd_mode_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
            _save = Path.Combine(_dir, "save.json");
        }

        [TearDown]
        public void TearDown()
        {
            UiScreens.Reset();
            foreach (var g in _gos) if (g != null) UnityEngine.Object.DestroyImmediate(g);
            _gos.Clear();
            if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
        }

        private GameObject Make(string name) { var g = new GameObject(name); _gos.Add(g); return g; }

        /// <summary>Boots on the temp save (an existing file is loaded), with the menu and picker registered.</summary>
        private void Boot()
        {
            var go = Make("GameRoot");
            go.AddComponent<GameClock>();
            _root = go.AddComponent<GameRoot>();
            _root.SavePath = _save;
            _root.Boot();
            _root.EnsureReady();
            var ui = Make("Menu");
            _menu = ui.AddComponent<GameMenu>();
            _picker = ui.AddComponent<ModePicker>();
            UiScreens.Register(GameMenu.Id, _menu);
            UiScreens.Register(ModePicker.Id, _picker);
        }

        private static bool Esc() => UiScreens.HandleKeys(true, false);

        /// <summary>A fresh game's progress, built on a throw-away root with its own save path.</summary>
        private PlayerProgress MakeFresh()
        {
            var go = Make("Tmp");
            go.AddComponent<GameClock>();
            var r = go.AddComponent<GameRoot>();
            r.SavePath = Path.Combine(_dir, "seed.json");
            r.Boot();
            var p = r.Progress;
            UnityEngine.Object.DestroyImmediate(go);
            return p;
        }

        /// <summary>Writes the save file: money 500, mode Hard. Returns its JSON.</summary>
        private string WriteSave()
        {
            var p = MakeFresh();
            p.Money = 500;
            ModeRules.SetMode(p, GameMode.Hard);
            string json = SaveGame.ToJson(p);
            File.WriteAllText(_save, json);
            return json;
        }

        [Test]
        public void NewGameShowsPicker()
        {
            Boot();
            Assert.IsFalse(_root.Progress.ModeChosen);
            _picker.OpenIfNeeded();
            Assert.IsTrue(_picker.IsOpen);
            Assert.IsFalse(_picker.Changing);
            Assert.IsTrue(_root.Clock.Paused);
            Assert.IsTrue(Esc(), "Esc is taken");
            Assert.IsTrue(_picker.IsOpen, "but leaves the picker open");
            _picker.Close();
            Assert.IsTrue(_picker.IsOpen, "Close does nothing before the first pick");
            _menu.Open(null);
            Assert.IsFalse(_menu.IsOpen, "no menu over the first pick");
            Assert.IsTrue(_root.Clock.Paused);
        }

        [Test]
        public void PickSetsModeAndSaves()
        {
            Boot();
            _picker.OpenIfNeeded();
            _picker.Pick(GameMode.Easy);
            Assert.AreEqual(GameMode.Easy, _root.Progress.Mode);
            Assert.IsTrue(_root.Progress.ModeChosen);
            StringAssert.Contains("\"Mode\": \"Easy\"", File.ReadAllText(_save));
            Assert.IsFalse(_picker.IsOpen);
            Assert.IsFalse(_root.Clock.Paused);
            Assert.IsFalse(UiScreens.AnyOpen);
        }

        [Test]
        public void OldSaveNoPicker()
        {
            string old = Regex.Replace(SaveGame.ToJson(MakeFresh()), "[ \\t]*\"Mode(Chosen)?\":[^\\n]*\\n", "");
            Assert.IsFalse(old.Contains("\"Mode"), "the old save has no mode fields");
            File.WriteAllText(_save, old);
            Boot();
            Assert.IsTrue(_root.Progress.ModeChosen);
            Assert.AreEqual(GameMode.Normal, _root.Progress.Mode);
            _picker.OpenIfNeeded();
            Assert.IsFalse(_picker.IsOpen);
        }

        [Test]
        public void MenuItemsWithModeAndNewGame()
        {
            WriteSave();
            Boot();
            CollectionAssert.AreEqual(new[]
            {
                "Resume", "How to play", "Controls", "Goals", "Tonight", "Shop", "Saved spots", "Mode", "Skip guide", "New game", "Exit",
            }, _menu.Items);
        }

        [Test]
        public void MenuModeOpensPickerToChange()
        {
            WriteSave();
            Boot();
            _menu.Open(null);
            _menu.Mode();
            Assert.IsFalse(_menu.IsOpen);
            Assert.IsTrue(_picker.IsOpen);
            Assert.IsTrue(_picker.Changing);
            Assert.IsTrue(_root.Clock.Paused);
            Assert.IsTrue(Esc());
            Assert.IsFalse(_picker.IsOpen);
            Assert.IsFalse(_root.Clock.Paused);
            Assert.AreEqual(GameMode.Hard, _root.Progress.Mode, "unchanged");

            _menu.Open(null);
            _menu.Mode();
            _picker.Pick(GameMode.Normal);
            Assert.AreEqual(GameMode.Normal, _root.Progress.Mode);
            Assert.IsFalse(_picker.IsOpen);
        }

        [Test]
        public void NewGameConfirmThenBackup()
        {
            string json = WriteSave();
            Boot();
            Assert.AreEqual(500, _root.Progress.Money);
            _menu.Open(null);
            _menu.NewGame();
            Assert.IsTrue(_menu.ConfirmShown);
            Assert.AreEqual(500, _root.Progress.Money, "nothing changed yet");
            Assert.IsFalse(File.Exists(_save + ".backup-1"));
            _menu.ConfirmNewGame();
            Assert.IsFalse(_menu.IsOpen);
            Assert.AreEqual(json, File.ReadAllText(_save + ".backup-1"), "the old save, as it was");
            Assert.AreEqual(_root.Content.Data.Config.StartMoney, _root.Progress.Money);
            Assert.IsFalse(_root.Progress.ModeChosen);
            Assert.IsFalse(SaveGame.FromJson(File.ReadAllText(_save)).ModeChosen, "the new game is saved");
            _picker.OpenIfNeeded();
            Assert.IsTrue(_picker.IsOpen, "it lands at the picker");
        }

        [Test]
        public void NewGameBackupNeverOverwrites()
        {
            WriteSave();
            Boot();
            File.WriteAllText(_save + ".backup-1", "KEEP1");
            File.WriteAllText(_save + ".bak", "KEEPBAK");
            string path = _root.StartNewGame();
            Assert.AreEqual(_save + ".backup-2", path);
            Assert.AreEqual("KEEP1", File.ReadAllText(_save + ".backup-1"));
            Assert.AreEqual(500, SaveGame.FromJson(File.ReadAllText(_save + ".backup-2")).Money);
            Assert.AreEqual(_save + ".backup-3", GameRoot.BackupPathFor(_save));
        }

        /// <summary>The first save fails: StartNewGame throws before anything changes (no backup of the older file, the game goes on).</summary>
        [Test]
        public void NewGameAbortsWhenTheSaveFails()
        {
            WriteSave();
            Boot();
            _root.Progress.Money = 700; // newer than the file
            Directory.CreateDirectory(_save + ".tmp"); // the save's temp file cannot be written: Save() returns false
            Assert.IsFalse(_root.Save());
            Assert.Throws<IOException>(() => _root.StartNewGame());
            Assert.AreEqual(700, _root.Progress.Money, "the game goes on");
            Assert.IsTrue(_root.Progress.ModeChosen, "no new game");
            Assert.IsFalse(File.Exists(_save + ".backup-1"), "no backup of the older file");
            Assert.AreEqual(500, SaveGame.FromJson(File.ReadAllText(_save)).Money, "the file is untouched");

            // from the menu: the same, and the menu does not throw
            _menu.Open(null);
            _menu.NewGame();
            Assert.DoesNotThrow(() => _menu.ConfirmNewGame());
            Assert.AreEqual(700, _root.Progress.Money);
            Assert.IsTrue(_root.Progress.ModeChosen);
            Assert.IsFalse(File.Exists(_save + ".backup-1"));

            Directory.Delete(_save + ".tmp");
            Assert.AreEqual(_save + ".backup-1", _root.StartNewGame(), "works again once the save does");
            Assert.AreEqual(700, SaveGame.FromJson(File.ReadAllText(_save + ".backup-1")).Money, "the newest progress is kept");
        }

        [Test]
        public void NewGameCancel()
        {
            WriteSave();
            Boot();
            _menu.Open(null);
            _menu.NewGame();
            _menu.CancelNewGame();
            Assert.IsFalse(_menu.ConfirmShown);
            _menu.ConfirmNewGame(); // no confirm showing: nothing
            Assert.AreEqual(500, _root.Progress.Money);
            Assert.IsTrue(_root.Progress.ModeChosen);
            Assert.IsFalse(File.Exists(_save + ".backup-1"));
            Assert.IsTrue(_menu.IsOpen);
        }

        [Test]
        public void NewGameWithoutSave()
        {
            Boot(); // no save file: a fresh game, nothing on disk yet
            Assert.IsFalse(File.Exists(_save));
            string path = "unset";
            Assert.DoesNotThrow(() => path = _root.StartNewGame());
            Assert.IsNull(path);
            Assert.AreEqual(_root.Content.Data.Config.StartMoney, _root.Progress.Money);
            Assert.IsFalse(_root.Progress.ModeChosen);
            Assert.IsFalse(File.Exists(_save + ".backup-1"));
            Assert.IsTrue(File.Exists(_save));
        }

        [Test]
        public void NewGameFromLiveSky()
        {
            WriteSave();
            Boot();
            var now = new DateTime(2026, 12, 15, 19, 0, 0, DateTimeKind.Utc);
            _root.Live.UtcNow = () => now;
            _root.Live.UtcOffsetHours = () => 3.0;
            _root.Live.LoadScenes = false;
            Assert.IsTrue(LiveSky.SetSpot(_root.Progress, 41.0263, 28.9741, SkyChoice.Suburb, now));
            Assert.IsTrue(_root.Live.Enter());
            Assert.IsTrue(_root.IsLive);
            _menu.Open(null);
            _menu.NewGame();
            _menu.ConfirmNewGame();
            Assert.IsFalse(_root.Live.Active);
            Assert.IsFalse(_root.Progress.ModeChosen);
            Assert.AreEqual(500, SaveGame.FromJson(File.ReadAllText(_save + ".backup-1")).Money);
        }
    }
}
