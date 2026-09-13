using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.Localization;
using UnityEngine;
using UnityEngine.Localization.Tables;

namespace Vesolovsky.Game.Localization.Editor
{
    /// <summary>
    /// Writes the CSV's English column into the English string table, for keys that already exist.
    ///
    /// This closes the one gap in the pipeline. <see cref="LocalizationTranslationImporter"/>
    /// deliberately refuses to touch English on an existing key - English is source text, and
    /// silently overwriting it from a file would be the wrong default. But that means a reworded
    /// English string cannot reach the table at all, and English is not decoration: it is the key
    /// <see cref="Vesolovsky.Core.Localization.LocalizedText"/> looks every code-written string up
    /// by. Change "Correctly placed streak: {0}" in a prefab and in the CSV, leave the table alone,
    /// and that line reads English in every language for ever - silently, because falling back to
    /// English is exactly what a miss looks like.
    ///
    /// So this is the same operation, made explicit and separate: one menu item whose whole job is
    /// "I meant to change the source text", which lists every cell it rewrote.
    ///
    /// The rule it cannot check for you: the table's English must equal the text the *source*
    /// holds - the literal in the C# call, or the serialized string on the prefab, scene object or
    /// ScriptableObject the code reads its format from. Change one without the other and the
    /// lookup misses. Change the CSV, the source and then run this, in that order.
    /// </summary>
    public static class LocalizationEnglishSync
    {
        private const string LogPrefix = "[Localization English]";

        private const string MenuRoot = "Tools/Localization/";

        private const string TranslationsPath = "Docs/LocalizationTranslations.csv";

        [MenuItem(MenuRoot + "11 - Sync English Source", false, 81)]
        public static void SyncEnglish()
        {
            if (!File.Exists(TranslationsPath))
            {
                Debug.LogError($"{LogPrefix} No file at '{TranslationsPath}'.");
                return;
            }

            StringTableCollection collection =
                LocalizationEditorSettings.GetStringTableCollection(
                    LocalizationFontRoles.StringsTableName);

            if (collection == null)
            {
                Debug.LogError(
                    $"{LogPrefix} No string table collection named " +
                    $"'{LocalizationFontRoles.StringsTableName}'.");
                return;
            }

            StringTable english = collection.StringTables
                .FirstOrDefault(t => t != null && t.LocaleIdentifier.Code == "en");

            if (english == null)
            {
                Debug.LogError($"{LogPrefix} No English string table.");
                return;
            }

            List<string[]> rows = LocalizationTranslationImporter.ReadTranslationCsv(
                File.ReadAllText(TranslationsPath, Encoding.UTF8));

            if (rows.Count < 2)
            {
                Debug.LogError($"{LogPrefix} '{TranslationsPath}' has no rows under its header.");
                return;
            }

            string[] header = rows[0];
            int keyColumn = Array.FindIndex(
                header, h => h.Equals("Key", StringComparison.OrdinalIgnoreCase));
            int englishColumn = Array.FindIndex(
                header, h => h.Equals("English", StringComparison.OrdinalIgnoreCase));

            if (keyColumn < 0 || englishColumn < 0)
            {
                Debug.LogError($"{LogPrefix} '{TranslationsPath}' needs a 'Key' and an 'English' column.");
                return;
            }

            var changed = new List<string>();
            var unknown = new List<string>();
            int same = 0;

            for (int r = 1; r < rows.Count; r++)
            {
                string[] row = rows[r];
                if (row.Length <= keyColumn || row.Length <= englishColumn) continue;

                string key = row[keyColumn].Trim();
                if (key.Length == 0) continue;

                string value = row[englishColumn];
                if (string.IsNullOrWhiteSpace(value)) continue;

                StringTableEntry entry = english.GetEntry(key);

                // A key the table does not have is the importer's job, not this one: it is the
                // step that knows how to create a key and register it in the shared data.
                if (entry == null)
                {
                    unknown.Add(key);
                    continue;
                }

                if (entry.Value == value)
                {
                    same++;
                    continue;
                }

                changed.Add($"{key}\n      was: {Oneline(entry.Value)}\n      now: {Oneline(value)}");
                entry.Value = value;
            }

            if (changed.Count > 0)
            {
                EditorUtility.SetDirty(english);
                EditorUtility.SetDirty(collection.SharedData);
                AssetDatabase.SaveAssets();
            }

            var report = new StringBuilder();
            report.AppendLine($"{LogPrefix} done\n");
            report.AppendLine($"  already correct: {same}");
            report.AppendLine($"  rewritten:       {changed.Count}");

            foreach (string entry in changed)
                report.AppendLine($"    {entry}");

            if (unknown.Count > 0)
            {
                report.AppendLine(
                    $"\n  {unknown.Count} key(s) are in the CSV but not in the table - run " +
                    "\"10 - Import Translations\" first, which creates them:");

                foreach (string key in unknown)
                    report.AppendLine($"    {key}");
            }

            if (changed.Count > 0)
            {
                report.AppendLine(
                    "\nCheck that each rewritten string matches what the source holds - the C# " +
                    "literal, or the serialized text on the prefab or asset the code reads. If the " +
                    "two disagree the lookup misses and that line reads English everywhere.");
            }

            Debug.Log(report.ToString());
        }

        private static string Oneline(string value) =>
            value == null ? "<null>" : value.Replace("\r", string.Empty).Replace("\n", "\\n");
    }
}
