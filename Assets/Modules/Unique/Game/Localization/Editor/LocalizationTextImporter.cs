using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.Localization;
using UnityEngine;
using UnityEngine.Localization;
using UnityEngine.Localization.Tables;

namespace Vesolovsky.Game.Localization.Editor
{
    /// <summary>
    /// Takes what <see cref="LocalizationTextScanner"/> found and writes it into the string table:
    /// one key per unique piece of English text, with the English column filled in and the others
    /// left for a translator.
    ///
    /// This creates rows. It does not touch a single prefab - the labels still read their text from
    /// where they always did, and will keep doing so until they are wired up, which is a separate
    /// step. That ordering is deliberate: after this runs the table can be reviewed and translated
    /// while the game carries on working exactly as before, so a mistake here costs a re-import
    /// rather than a broken build.
    ///
    /// English is written from the scan rather than left empty, because it is the source text - it
    /// is what a translator reads to know what they are translating, and what every other language
    /// falls back to. Set names are the one exception and are not imported here; their rows hold
    /// only translations and are managed by <see cref="LocalizationSetKeys"/>.
    /// </summary>
    public static class LocalizationTextImporter
    {
        private const string LogPrefix = "[Localization Import]";

        private const string MenuRoot = "Tools/Localization/";

        private const string SourceLocaleCode = "en";

        [MenuItem(MenuRoot + "8 - Import Scanned Text Into Table", false, 61)]
        public static void ImportScannedText()
        {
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
                .FirstOrDefault(t => t != null && t.LocaleIdentifier.Code == SourceLocaleCode);

            if (english == null)
            {
                Debug.LogError($"{LogPrefix} The collection has no '{SourceLocaleCode}' table.");
                return;
            }

            // One row per distinct piece of text. The scanner has already agreed the keys, so the
            // same words found on five screens arrive here as one entry.
            var rows = LocalizationTextScanner.Scan()
                .Where(e => e.Disposition == TextDisposition.Localize)
                .GroupBy(e => e.Key)
                .Select(g => (Key: g.Key, Text: g.First().Text, Occurrences: g.Count()))
                .OrderBy(r => r.Key)
                .ToList();

            if (rows.Count == 0)
            {
                Debug.LogWarning($"{LogPrefix} The scan found nothing to import.");
                return;
            }

            bool confirmed = EditorUtility.DisplayDialog(
                "Import scanned text?",
                $"{rows.Count} key(s) will be added to '{collection.TableCollectionName}', with the " +
                $"English column filled in from the scan.\n\n" +
                "No prefab or scene is modified. Existing English values that differ from the scan " +
                "are left alone and listed in the console.",
                "Import",
                "Cancel");

            if (!confirmed)
            {
                Debug.Log($"{LogPrefix} Cancelled.");
                return;
            }

            var added = new List<string>();
            var conflicts = new List<string>();
            int unchanged = 0;

            int shared = rows.Count(r => r.Occurrences > 1);

            foreach ((string key, string text, int _) in rows)
            {
                bool isNew = !collection.SharedData.Contains(key);

                if (isNew)
                {
                    collection.SharedData.AddKey(key);
                    added.Add(key);
                }

                StringTableEntry entry = english.GetEntry(key);

                if (entry == null)
                {
                    english.AddEntry(key, text);
                    continue;
                }

                if (string.IsNullOrEmpty(entry.Value))
                {
                    entry.Value = text;
                    continue;
                }

                // Someone - a person or an earlier import from different source text - already put
                // something here. Overwriting would throw away a correction and, worse, silently
                // desynchronise the translations that were made against the old wording. Reported
                // instead, so the difference is a decision rather than an accident.
                if (entry.Value == text)
                    unchanged++;
                else
                    conflicts.Add($"{key}\n      table: {entry.Value}\n      scan:  {text}");
            }

            EditorUtility.SetDirty(collection.SharedData);
            EditorUtility.SetDirty(english);
            AssetDatabase.SaveAssets();

            Report(collection, rows.Count, shared, added, conflicts, unchanged);
        }

        private static void Report(
            StringTableCollection collection,
            int scanned,
            int shared,
            List<string> added,
            List<string> conflicts,
            int unchanged)
        {
            var report = new StringBuilder();
            report.AppendLine($"{LogPrefix} {scanned} unique string(s) in the scan\n");
            report.AppendLine($"  keys added:        {added.Count}");
            report.AppendLine($"  shared by 2+ places: {shared}");
            report.AppendLine($"  already identical: {unchanged}");
            report.AppendLine($"  conflicts:         {conflicts.Count}");

            foreach (StringTable table in collection.StringTables)
            {
                if (table == null) continue;

                int filled = table.Values.Count(e => e != null && !string.IsNullOrWhiteSpace(e.Value));
                string code = table.LocaleIdentifier.Code;

                report.AppendLine($"  {code,-4} filled: {filled}/{collection.SharedData.Entries.Count}");
            }

            if (conflicts.Count > 0)
            {
                report.AppendLine(
                    "\nLeft untouched - the table already said something different:\n    " +
                    string.Join("\n    ", conflicts));
            }

            report.AppendLine(
                "\nNothing in any prefab or scene was changed. The labels still show their own text; " +
                "wiring them to these keys is the next step.");

            Debug.Log(report.ToString());
        }
    }
}
