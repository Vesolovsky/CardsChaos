using System.IO;
using UnityEditor;
using UnityEngine;
using Vesolovsky.Game.Services.Save;

namespace Vesolovsky.Core.Services.Save.Editor
{
    public class SaveServiceEditorTools
    {
        [MenuItem("Vesolovsky/Clear Save", false)]
        public static void ClearSaveEditor()
        {
            ClearSave();
        }

        /// <summary>
        /// Back to a brand-new player: every slot empty, no last-played pointer, no settings.
        ///
        /// Slot 1 is emptied rather than deleted, as it always was - an empty file reads as a new
        /// game. Every other slot, the pointer and every helper file beside them (the temp file of a
        /// write, the backup a write keeps, the damaged copies kept aside) are deleted outright. The
        /// backups matter most: a slot whose file is gone but whose backup is still there is read
        /// back from the backup, so leaving them would bring the "cleared" games straight back.
        /// </summary>
        private static void ClearSave()
        {
            PlayerPrefs.DeleteAll();
            var savePath = SaveService<IGameSave>.SAVED_FILE_PATH;
            var dirName = Path.GetDirectoryName(savePath);
            if (Directory.Exists(dirName) == false)
            {
                Directory.CreateDirectory(dirName);
            }

            File.WriteAllText(savePath, "");
            DeleteHelperFiles(savePath);

            for (int slot = 2; slot <= GameSaveService.SLOT_COUNT; slot++)
            {
                string slotPath = SaveFileIo.SlotPath(slot);
                SaveFileIo.TryDelete(slotPath);
                DeleteHelperFiles(slotPath);
            }

            string indexPath = SaveFileIo.IndexPath;
            SaveFileIo.TryDelete(indexPath);
            DeleteHelperFiles(indexPath);
        }

        private static void DeleteHelperFiles(string path)
        {
            SaveFileIo.TryDelete(path + SaveFileIo.TempSuffix);
            SaveFileIo.TryDelete(path + SaveFileIo.BackupSuffix);
            SaveFileIo.TryDelete(path + SaveFileIo.CorruptSuffix);
            SaveFileIo.TryDelete(path + SaveFileIo.CorruptBackupSuffix);
        }

        //TODO: Add to the core
        [MenuItem("Vesolovsky/Open Save Location", false)]
        public static void OpenSaveLocation()
        {
            string path = GameSaveService.SAVED_FILE_PATH;

            EditorUtility.RevealInFinder(path);
        }
    }
}
