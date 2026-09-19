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
    /// Reads translations out of a CSV and writes them into the string table.
    ///
    /// The file is <c>Docs/LocalizationTranslations.csv</c>, with a <c>Key</c> column and one column
    /// per language code (<c>zh</c>, <c>ja</c>). An empty cell means "no translation yet" and is
    /// skipped rather than written as an empty string, because an empty entry and a missing entry
    /// behave differently: the fallback to English wants the entry absent.
    ///
    /// Why a file rather than typing into the table editor: a translator's work arrives as a file,
    /// hundreds of rows at a time, and it needs to land in the project the same way every time and
    /// be reviewable in a diff. Re-running this is how a corrected translation gets in, so it
    /// overwrites what is already there for the languages named in the file - unlike the English
    /// importer, which refuses to, because English is source text that nothing should silently
    /// replace.
    ///
    /// A key the table does not have is created, but only when the row carries English to create it
    /// from. That is how strings the scan cannot see get in: a format string built in C#, like
    /// "Rebind {0}", exists in no prefab and no asset, so this file is the one place to author it.
    /// A row with translations and no English is refused instead - a key whose source text nobody
    /// can read is not something a translator can check, and is usually a typo in the key.
    /// </summary>
    public static class LocalizationTranslationImporter
    {
        private const string LogPrefix = "[Localization Translations]";

        private const string MenuRoot = "Tools/Localization/";

        private const string TranslationsPath = "Docs/LocalizationTranslations.csv";

        [MenuItem(MenuRoot + "10 - Import Translations", false, 80)]
        public static void ImportTranslations() => Import(onlyNewKeys: false);

        /// <summary>
        /// The same import, touching only keys the table does not have yet. For adding a handful of
        /// new strings to a game that has shipped: the tables also carry corrections made straight in
        /// Unity's table editor that the file may not have caught up with, and a full import would
        /// quietly write the file's older wording back over them. Here every existing key is left
        /// exactly as it is; a new key is created from the English column and gets every language
        /// the file has for it.
        /// </summary>
        [MenuItem(MenuRoot + "10a - Import New Keys Only", false, 81)]
        public static void ImportNewKeysOnly() => Import(onlyNewKeys: true);

        private static void Import(bool onlyNewKeys)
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

            List<string[]> rows = ReadCsv(File.ReadAllText(TranslationsPath, Encoding.UTF8));

            if (rows.Count < 2)
            {
                Debug.LogError($"{LogPrefix} '{TranslationsPath}' has no rows under its header.");
                return;
            }

            string[] header = rows[0];
            int keyColumn = Array.FindIndex(header, h => h.Equals("Key", StringComparison.OrdinalIgnoreCase));

            if (keyColumn < 0)
            {
                Debug.LogError($"{LogPrefix} '{TranslationsPath}' has no 'Key' column.");
                return;
            }

            int englishColumn = Array.FindIndex(
                header, h => h.Equals("English", StringComparison.OrdinalIgnoreCase));

            StringTable english = collection.StringTables
                .FirstOrDefault(t => t != null && t.LocaleIdentifier.Code == "en");

            // Every column except Key and English is taken to be a language, matched to a table by
            // its locale code. A column naming a language the project does not have is reported
            // below rather than ignored, since that is usually a spelling of a code.
            var targets = new Dictionary<int, StringTable>();
            var unknownColumns = new List<string>();

            for (int c = 0; c < header.Length; c++)
            {
                if (c == keyColumn) continue;

                string code = header[c].Trim();

                if (code.Length == 0 || code.Equals("en", StringComparison.OrdinalIgnoreCase) ||
                    code.Equals("English", StringComparison.OrdinalIgnoreCase) ||
                    code.Equals("Text", StringComparison.OrdinalIgnoreCase))
                    continue;

                StringTable table = collection.StringTables
                    .FirstOrDefault(t => t != null &&
                                         string.Equals(t.LocaleIdentifier.Code, code,
                                             StringComparison.OrdinalIgnoreCase));

                if (table == null)
                    unknownColumns.Add(code);
                else
                    targets[c] = table;
            }

            if (targets.Count == 0)
            {
                Debug.LogError(
                    $"{LogPrefix} None of the file's columns name a language in this project. " +
                    $"Columns seen: {string.Join(", ", header)}");
                return;
            }

            var written = new Dictionary<string, int>();
            var missingKeys = new List<string>();
            var created = new List<string>();
            int blank = 0;
            int leftUntouched = 0;

            foreach (StringTable table in targets.Values)
                written[table.LocaleIdentifier.Code] = 0;

            for (int r = 1; r < rows.Count; r++)
            {
                string[] row = rows[r];
                if (row.Length <= keyColumn) continue;

                string key = row[keyColumn].Trim();
                if (key.Length == 0) continue;

                if (!collection.SharedData.Contains(key))
                {
                    // A key the scan could not have found - a format string built in C#, like
                    // "Rebind {0}" - is created here from the file's English column. That makes this
                    // CSV the one place to add a string that does not exist in any prefab, instead
                    // of needing a second tool for it. A row with no English is still refused: a key
                    // with translations and no source text is not a thing a translator can check.
                    if (englishColumn < 0 || row.Length <= englishColumn ||
                        string.IsNullOrWhiteSpace(row[englishColumn]))
                    {
                        missingKeys.Add(key);
                        continue;
                    }

                    collection.SharedData.AddKey(key);
                    created.Add(key);

                    if (english != null)
                    {
                        StringTableEntry source = english.GetEntry(key);

                        if (source == null)
                            english.AddEntry(key, row[englishColumn]);
                        else if (string.IsNullOrEmpty(source.Value))
                            source.Value = row[englishColumn];
                    }
                }
                else if (onlyNewKeys)
                {
                    leftUntouched++;
                    continue;
                }

                foreach (KeyValuePair<int, StringTable> target in targets)
                {
                    if (row.Length <= target.Key) continue;

                    string value = row[target.Key];

                    if (string.IsNullOrWhiteSpace(value))
                    {
                        blank++;
                        continue;
                    }

                    StringTableEntry entry = target.Value.GetEntry(key);

                    if (entry == null)
                        target.Value.AddEntry(key, value);
                    else
                        entry.Value = value;

                    written[target.Value.LocaleIdentifier.Code]++;
                }
            }

            foreach (StringTable table in targets.Values)
                EditorUtility.SetDirty(table);

            // The English table and the shared key list are marked before the save, not after it:
            // a key created here lives in the shared data, and marked afterwards it stayed in memory
            // until something else happened to save the project - a build could go out without it.
            if (english != null)
                EditorUtility.SetDirty(english);

            EditorUtility.SetDirty(collection.SharedData);

            AssetDatabase.SaveAssets();

            Report(collection, written, created, missingKeys, unknownColumns, blank,
                onlyNewKeys ? leftUntouched : -1);
        }

        /// <summary>
        /// A CSV reader that understands quoted fields, doubled quotes inside them, and newlines
        /// inside them. Written out rather than split on commas because the text being carried is
        /// exactly the kind that breaks that: a letter's body runs to several lines and half the
        /// sentences in the game contain a comma.
        /// </summary>
        /// <summary>
        /// The same parser, for the sibling step that syncs the English column. Shared rather than
        /// re-implemented so the two steps cannot disagree about what a quoted field or an embedded
        /// newline means.
        /// </summary>
        public static List<string[]> ReadTranslationCsv(string content) => ReadCsv(content);

        private static List<string[]> ReadCsv(string content)
        {
            var rows = new List<string[]>();
            var row = new List<string>();
            var field = new StringBuilder();
            bool quoted = false;

            for (int i = 0; i < content.Length; i++)
            {
                char c = content[i];

                if (quoted)
                {
                    if (c != '"')
                    {
                        field.Append(c);
                        continue;
                    }

                    // A doubled quote inside a quoted field is one literal quote.
                    if (i + 1 < content.Length && content[i + 1] == '"')
                    {
                        field.Append('"');
                        i++;
                        continue;
                    }

                    quoted = false;
                    continue;
                }

                switch (c)
                {
                    case '"':
                        quoted = true;
                        break;

                    case ',':
                        row.Add(field.ToString());
                        field.Clear();
                        break;

                    case '\r':
                        break;

                    case '\n':
                        row.Add(field.ToString());
                        field.Clear();
                        rows.Add(row.ToArray());
                        row.Clear();
                        break;

                    default:
                        field.Append(c);
                        break;
                }
            }

            // A file that does not end in a newline still has a last row.
            if (field.Length > 0 || row.Count > 0)
            {
                row.Add(field.ToString());
                rows.Add(row.ToArray());
            }

            return rows;
        }

        private static void Report(
            StringTableCollection collection,
            Dictionary<string, int> written,
            List<string> created,
            List<string> missingKeys,
            List<string> unknownColumns,
            int blank,
            int leftUntouched)
        {
            var report = new StringBuilder();
            report.AppendLine(leftUntouched >= 0
                ? $"{LogPrefix} imported NEW KEYS ONLY from {TranslationsPath}\n"
                : $"{LogPrefix} imported from {TranslationsPath}\n");

            if (leftUntouched >= 0)
                report.AppendLine($"  existing keys left untouched: {leftUntouched}");

            foreach (KeyValuePair<string, int> pair in written.OrderBy(p => p.Key))
                report.AppendLine($"  {pair.Key,-4} written: {pair.Value}");

            report.AppendLine($"  keys created from English: {created.Count}");
            report.AppendLine($"  blank cells skipped: {blank}");

            if (created.Count > 0)
                report.AppendLine($"\nCreated:\n  {string.Join("\n  ", created)}");

            report.AppendLine("\nTable coverage:");

            int total = collection.SharedData.Entries.Count;

            foreach (StringTable table in collection.StringTables)
            {
                if (table == null) continue;

                int filled = table.Values.Count(e => e != null && !string.IsNullOrWhiteSpace(e.Value));
                report.AppendLine($"  {table.LocaleIdentifier.Code,-4} {filled}/{total}");
            }

            if (unknownColumns.Count > 0)
            {
                report.AppendLine(
                    $"\nColumns naming no language in this project - check the locale code:\n  " +
                    string.Join("\n  ", unknownColumns));
            }

            if (missingKeys.Count > 0)
            {
                report.AppendLine(
                    $"\n{missingKeys.Count} key(s) in the file are not in the table and were skipped. " +
                    "A key has to come from the scan first:\n  " +
                    string.Join("\n  ", missingKeys.Take(30)));

                if (missingKeys.Count > 30)
                    report.AppendLine($"  ... and {missingKeys.Count - 30} more");
            }

            Debug.Log(report.ToString());
        }
    }
}
