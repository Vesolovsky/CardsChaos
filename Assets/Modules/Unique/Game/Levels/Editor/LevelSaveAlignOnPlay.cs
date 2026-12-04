using System;
using System.IO;
using Newtonsoft.Json;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Vesolovsky.Core.Services.Save;
using Vesolovsky.Game.Services.Save;

namespace Vesolovsky.Game.Views.Editor
{
    /// <summary>
    /// Pressing Play in one level's room with a save that is on another level moves the save over
    /// to the room's level first - the same switch the portal makes - so the two never mix.
    ///
    /// Without it the room would load the other level's save as its own: level 2's apartment
    /// restoring level 1's player pose and album, and the next save writing the apartment's pose
    /// and cards back as level 1's. Going through the portal afterwards then lands the player
    /// wherever they stood in the wrong room - outside level 1's house.
    ///
    /// Editor only: a build reaches a room only through the menu or a portal, both of which load
    /// the room the save is on. The file is backed up beside itself (.levelswitch.bak) first.
    /// </summary>
    [InitializeOnLoad]
    internal static class LevelSaveAlignOnPlay
    {
        static LevelSaveAlignOnPlay()
        {
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        private static void OnPlayModeChanged(PlayModeStateChange change)
        {
            if (change != PlayModeStateChange.ExitingEditMode)
                return;

            try
            {
                Align();
            }
            catch (Exception exception)
            {
                Debug.LogError("[LevelSaveAlignOnPlay] Could not move the save to this room's level; " +
                               "playing on with the save as it is.");
                Debug.LogException(exception);
            }
        }

        private static void Align()
        {
            int sceneLevel = GameLevels.OfScene(EditorSceneManager.GetActiveScene().name);
            if (sceneLevel == 0)
                return;

            string path = SaveFileIo.SlotPath(ActiveSlot());
            if (!File.Exists(path))
                return;

            var save = JsonConvert.DeserializeObject<GameSave>(File.ReadAllText(path));
            if (save == null)
                return;

            int saveLevel = GameLevels.Of(save);
            if (saveLevel == sceneLevel)
                return;

            GameSave switched = save.SwitchedTo(sceneLevel, GameSaveService.NewGame());

            File.Copy(path, path + ".levelswitch.bak", overwrite: true);
            SaveFileIo.WriteAtomic(path, JsonConvert.SerializeObject(switched, Formatting.None));

            Debug.LogWarning($"[LevelSaveAlignOnPlay] The save was on level {saveLevel} but this room is " +
                             $"level {sceneLevel}; moved the save to level {sceneLevel}, as the portal would. " +
                             $"Level {saveLevel} is kept in the save unchanged. Backup: {path}.levelswitch.bak");
        }

        private static int ActiveSlot()
        {
            string index = SaveFileIo.IndexPath;
            if (!File.Exists(index))
                return 1;

            return SaveFileIo.TryParseIndex(File.ReadAllText(index), GameSaveService.SLOT_COUNT, out int slot)
                ? slot
                : 1;
        }
    }
}
