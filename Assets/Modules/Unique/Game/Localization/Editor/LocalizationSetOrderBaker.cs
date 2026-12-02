using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using CardsChaos.Cards;
using UnityEditor;
using UnityEngine;
using Vesolovsky.Game.Services.Upgrades;

namespace Vesolovsky.Game.Localization.Editor
{
    /// <summary>
    /// Bakes the album's set order, once per language, into the text asset the game reads.
    ///
    /// Why the order is baked rather than sorted at runtime: it decides the A-to-Z achievement. A
    /// runtime <c>string.Compare</c> hands that decision to whatever collation the player's build
    /// happens to carry - two players in the same language could be shown different orders, and an
    /// engine upgrade could quietly reorder the album and kill a run in progress with nothing to
    /// warn them. Baked, it is the same everywhere for ever, and a change shows up in a diff.
    ///
    /// Japanese does not sort from its own names at all: a name beginning with a kanji orders by
    /// code point, not by how it is read, so the list came out in no order a Japanese reader would
    /// recognise. Readings are authored in <c>Docs/AlbumSetSortKeys.csv</c> and sorted on instead.
    /// Chinese needs nothing - pinyin collation handles the Han characters - and neither does any
    /// Latin language.
    ///
    /// <b>Read the report.</b> This re-sorts with the editor's collation, which is not necessarily
    /// the one the shipped file was baked with. Any line it reports as moved has moved the
    /// achievement too, and is worth looking at rather than committing blind.
    /// </summary>
    public static class LocalizationSetOrderBaker
    {
        private const string LogPrefix = "[Album Set Order]";

        private const string MenuRoot = "Tools/Localization/";

        private const string TranslationsPath = "Docs/LocalizationTranslations.csv";

        private const string SortKeysPath = "Docs/AlbumSetSortKeys.csv";

        private const string OutputPath =
            "Assets/Modules/Unique/Game/Localization/Resources/AlbumSetOrder.txt";

        /// <summary>
        /// Language, and the culture whose alphabet decides its order. Kept here rather than taken
        /// from the locale list because a locale code is not a collation: "zh" alone does not say
        /// pinyin, and the order must not drift with how a locale asset happens to be named.
        /// </summary>
        private static readonly (string Locale, string Culture)[] Cultures =
        {
            ("en", "en-US"), ("pl", "pl-PL"), ("de", "de-DE"), ("fr", "fr-FR"),
            ("es", "es-ES"), ("zh", "zh-CN"), ("ja", "ja-JP"),

            // Turkish is the one below that sorts by rules an English eye would call wrong:
            // dotless i comes before dotted i, and that is exactly why the culture decides rather
            // than an ordinal compare. Both Portuguese locales collate identically, but they are
            // baked separately because their set names are translated separately.
            ("it", "it-IT"), ("nl", "nl-NL"), ("tr", "tr-TR"),
            ("pt-PT", "pt-PT"), ("pt-BR", "pt-BR"), ("ru", "ru-RU"),
        };

        [MenuItem(MenuRoot + "13 - Bake Album Set Order", false, 84)]
        public static void BakeOrder()
        {
            if (!File.Exists(TranslationsPath) || !File.Exists(SortKeysPath))
            {
                Debug.LogError($"{LogPrefix} Need both '{TranslationsPath}' and '{SortKeysPath}'.");
                return;
            }

            Dictionary<string, string> englishBySetId = LoadSets();

            if (englishBySetId.Count == 0)
            {
                Debug.LogError($"{LogPrefix} No CardSetDefinition assets found.");
                return;
            }

            Dictionary<string, Dictionary<string, string>> translations = LoadTranslations();
            Dictionary<string, string> japanese = LoadSortKeys();

            var missing = englishBySetId.Keys.Where(id => !japanese.ContainsKey(id)).ToList();

            if (missing.Count > 0)
            {
                Debug.LogError(
                    $"{LogPrefix} No Japanese reading in '{SortKeysPath}' for: " +
                    $"{string.Join(", ", missing)}. Japanese cannot be ordered without one - add " +
                    "the reading in hiragana and run this again.");

                return;
            }

            string previous = File.Exists(OutputPath)
                ? File.ReadAllText(OutputPath, Encoding.UTF8)
                : string.Empty;

            var lines = new List<string>();
            var moved = new List<string>();

            foreach ((string locale, string cultureName) in Cultures)
            {
                CompareInfo compare = CultureInfo.GetCultureInfo(cultureName).CompareInfo;

                var keys = new Dictionary<string, string>();
                foreach (string setId in englishBySetId.Keys)
                {
                    keys[setId] = StripLeadingPunctuation(
                        SortKeyFor(setId, locale, englishBySetId, translations, japanese));
                }

                List<string> ordered = englishBySetId.Keys.ToList();
                ordered.Sort((a, b) => compare.Compare(keys[a], keys[b], CompareOptions.IgnoreCase));

                string line = locale + ":" + string.Join(",", ordered);
                lines.Add(line);

                if (previous.Length > 0 && !previous.Contains(line))
                    moved.Add(locale);
            }

            Directory.CreateDirectory(Path.GetDirectoryName(OutputPath) ?? ".");
            File.WriteAllText(OutputPath, Header() + string.Join("\n", lines) + "\n",
                new UTF8Encoding(false));

            AssetDatabase.ImportAsset(OutputPath);
            AlbumSetOrderTable.Clear();

            var report = new StringBuilder();
            report.AppendLine($"{LogPrefix} baked {lines.Count} language(s), " +
                              $"{englishBySetId.Count} sets each.");

            if (previous.Length == 0)
                report.AppendLine("  (no previous file to compare against)");
            else if (moved.Count == 0)
                report.AppendLine("  order unchanged in every language.");
            else
                report.AppendLine(
                    $"  ORDER CHANGED: {string.Join(", ", moved)}. The A-to-Z achievement follows " +
                    "this order, so check the diff before committing - a change here reorders the " +
                    "album for players who are part-way through a run.");

            Debug.Log(report.ToString());
        }

        /// <summary>
        /// The string a set is ordered by in one language: the authored Japanese reading, else the
        /// translated name, else the English name. English always orders by English.
        /// </summary>
        private static string SortKeyFor(
            string setId,
            string locale,
            Dictionary<string, string> englishBySetId,
            Dictionary<string, Dictionary<string, string>> translations,
            Dictionary<string, string> japanese)
        {
            string english = englishBySetId[setId];

            if (locale == "ja" && japanese.TryGetValue(setId, out string reading)
                               && !string.IsNullOrWhiteSpace(reading))
            {
                return reading;
            }

            if (locale == AlbumSetOrderTable.SourceLocaleCode)
                return english;

            if (translations.TryGetValue(english, out Dictionary<string, string> row)
                && row.TryGetValue(locale, out string translated)
                && !string.IsNullOrWhiteSpace(translated))
            {
                return translated;
            }

            return english;
        }

        /// <summary>
        /// Drops punctuation from the front of a sort key. A Spanish player looks for
        /// "¡Mi primer cuadro!" under M; left alone, the inverted exclamation sorts it ahead of
        /// the entire alphabet, which is correct collation and useless to a reader.
        /// </summary>
        private static string StripLeadingPunctuation(string key)
        {
            if (string.IsNullOrEmpty(key))
                return key;

            int i = 0;
            while (i < key.Length && !char.IsLetterOrDigit(key[i]))
                i++;

            // All punctuation: keep it as it was rather than sorting an empty string.
            return i >= key.Length ? key : key.Substring(i);
        }

        private static Dictionary<string, string> LoadSets()
        {
            var sets = new Dictionary<string, string>();

            foreach (string guid in AssetDatabase.FindAssets("t:" + nameof(CardSetDefinition)))
            {
                var set = AssetDatabase.LoadAssetAtPath<CardSetDefinition>(
                    AssetDatabase.GUIDToAssetPath(guid));

                if (set != null && !string.IsNullOrEmpty(set.SetId))
                    sets[set.SetId] = set.SetName;
            }

            return sets;
        }

        /// <summary>English text to that row's translations, since the CSV keys sets by English.</summary>
        private static Dictionary<string, Dictionary<string, string>> LoadTranslations()
        {
            List<string[]> rows = LocalizationTranslationImporter.ReadTranslationCsv(
                File.ReadAllText(TranslationsPath, Encoding.UTF8));

            var byEnglish = new Dictionary<string, Dictionary<string, string>>();

            if (rows.Count < 2)
                return byEnglish;

            string[] header = rows[0];
            int englishColumn = Array.FindIndex(
                header, h => h.Equals("English", StringComparison.OrdinalIgnoreCase));

            if (englishColumn < 0)
                return byEnglish;

            for (int r = 1; r < rows.Count; r++)
            {
                string[] row = rows[r];
                if (row.Length <= englishColumn) continue;

                string english = row[englishColumn];
                if (string.IsNullOrWhiteSpace(english)) continue;

                var cells = new Dictionary<string, string>();

                for (int c = 0; c < header.Length && c < row.Length; c++)
                {
                    if (c == englishColumn) continue;
                    cells[header[c].Trim()] = row[c];
                }

                byEnglish[english] = cells;
            }

            return byEnglish;
        }

        private static Dictionary<string, string> LoadSortKeys()
        {
            var keys = new Dictionary<string, string>();

            foreach (string raw in File.ReadAllLines(SortKeysPath, Encoding.UTF8))
            {
                string line = raw.Trim();

                if (line.Length == 0 || line[0] == '#' || line.StartsWith("SetId,"))
                    continue;

                int comma = line.IndexOf(',');
                if (comma <= 0) continue;

                keys[line.Substring(0, comma).Trim()] = line.Substring(comma + 1).Trim();
            }

            return keys;
        }

        private static string Header() =>
            "# Baked album set order, one line per language: <locale>:<setId>,<setId>,...\n" +
            "# Generated by Tools/Localization/13 - Bake Album Set Order. Do not hand-edit.\n" +
            "# The order decides the A-to-Z achievement, so it is data rather than a runtime sort:\n" +
            "# identical on every platform, unchanged by an engine upgrade, and visible in a diff.\n";
    }
}
