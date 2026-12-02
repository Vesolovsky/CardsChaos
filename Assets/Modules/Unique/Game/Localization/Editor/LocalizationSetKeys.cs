using System.Collections.Generic;
using System.Linq;
using System.Text;
using CardsChaos.Cards;
using UnityEditor;
using UnityEditor.Localization;
using UnityEngine;
using UnityEngine.Localization.Tables;

namespace Vesolovsky.Game.Localization.Editor
{
    /// <summary>
    /// Keeps the string table's set-name rows in step with the card catalog: one
    /// <c>ID_Set_&lt;setId&gt;</c> key per set, so a translator opening the table finds a row waiting
    /// for every set in the game.
    ///
    /// The rows hold only the translation, never the English name - see
    /// <see cref="CardSetDisplayName"/>, which puts the English name in front of whatever it finds
    /// here. So the English column stays empty on purpose, and an empty cell in Japanese or Chinese
    /// simply means that set has not been translated yet and shows in English until it is. There is
    /// no broken state to get into.
    ///
    /// Run this after adding or renaming sets. It is idempotent, and it also clears out keys for
    /// sets that no longer exist.
    /// </summary>
    public static class LocalizationSetKeys
    {
        private const string LogPrefix = "[Localization Set Keys]";

        private const string MenuRoot = "Tools/Localization/";

        [MenuItem(MenuRoot + "7 - Sync Set Name Keys", false, 60)]
        public static void SyncSetNameKeys()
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

            List<CardSetDefinition> sets = LoadSets();

            if (sets.Count == 0)
            {
                Debug.LogError($"{LogPrefix} No card sets found - nothing to do.");
                return;
            }

            var wanted = new HashSet<string>(sets.Select(s => CardSetDisplayName.KeyFor(s.SetId)));
            var added = new List<string>();

            foreach (CardSetDefinition set in sets)
            {
                string key = CardSetDisplayName.KeyFor(set.SetId);

                if (collection.SharedData.Contains(key)) continue;

                collection.SharedData.AddKey(key);
                added.Add(key);
            }

            // Sets do get retired. A key left behind for one is a row a translator would spend time
            // on for nothing.
            var stale = collection.SharedData.Entries
                .Select(e => e.Key)
                .Where(k => k != null
                            && k.StartsWith(CardSetDisplayName.KeyPrefix)
                            && !wanted.Contains(k))
                .ToList();

            foreach (string key in stale)
                collection.SharedData.RemoveKey(key);

            EditorUtility.SetDirty(collection.SharedData);
            AssetDatabase.SaveAssets();

            Report(collection, sets, added, stale);
        }

        private static List<CardSetDefinition> LoadSets()
        {
            var sets = new List<CardSetDefinition>();

            foreach (string guid in AssetDatabase.FindAssets(
                         "t:CardSetDefinition", new[] { "Assets/Modules" }))
            {
                var set = AssetDatabase.LoadAssetAtPath<CardSetDefinition>(
                    AssetDatabase.GUIDToAssetPath(guid));

                if (set != null && !string.IsNullOrEmpty(set.SetId))
                    sets.Add(set);
            }

            return sets;
        }

        /// <summary>
        /// Says what changed, and then how far the translation of set names has actually got - which
        /// is the thing worth knowing on the second and every later run.
        /// </summary>
        private static void Report(
            StringTableCollection collection,
            List<CardSetDefinition> sets,
            List<string> added,
            List<string> stale)
        {
            var report = new StringBuilder();
            report.AppendLine($"{LogPrefix} {sets.Count} set(s) in the catalog\n");
            report.AppendLine($"  keys added:   {added.Count}");
            report.AppendLine($"  keys removed: {stale.Count}");

            foreach (var table in collection.StringTables)
            {
                if (table == null) continue;

                string code = table.LocaleIdentifier.Code;

                int filled = sets.Count(s =>
                {
                    StringTableEntry entry = table.GetEntry(CardSetDisplayName.KeyFor(s.SetId));
                    return entry != null && !string.IsNullOrWhiteSpace(entry.Value);
                });

                // English is meant to be empty - the English name comes off the set definition, not
                // from here - so an empty English column is the correct result, not missing work.
                string note = code == "en" ? "  (empty by design)" : string.Empty;
                report.AppendLine($"  {code,-4} translated: {filled}/{sets.Count}{note}");
            }

            if (stale.Count > 0)
                report.AppendLine($"\nRemoved stale keys:\n  {string.Join("\n  ", stale)}");

            Debug.Log(report.ToString());
        }
    }
}
