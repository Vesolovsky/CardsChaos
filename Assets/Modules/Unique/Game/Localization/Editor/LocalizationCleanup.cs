using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Settings;
using UnityEditor.Localization;
using UnityEngine;
using UnityEngine.Localization;
using UnityEngine.Localization.Tables;

namespace Vesolovsky.Game.Localization.Editor
{
    /// <summary>
    /// Strips the localization setup back to what CardsChaos actually ships.
    ///
    /// The localization module arrived here as a copy of another project's, and most of it describes
    /// that project rather than this one: thirteen languages nobody has translated, a font-style
    /// taxonomy built around material presets this game does not have, and a Google Sheets
    /// connection to a spreadsheet that is not ours. None of it is harmless - every one of those
    /// languages is a column in the table editor and a group in Addressables, and the font styles
    /// all point at font files that no longer exist, so the table looks wired when it is not.
    ///
    /// What survives is English, Japanese and Chinese, and the role-based font styles that
    /// <see cref="LocalizationFontSetup"/> builds. Adding a language later means adding it cleanly,
    /// which is the point.
    ///
    /// This deletes assets. It asks first, and it prints everything it is about to do, but the
    /// undo is git.
    /// </summary>
    public static class LocalizationCleanup
    {
        private const string LogPrefix = "[Localization Cleanup]";

        private const string MenuRoot = "Tools/Localization/";

        /// <summary>The keys the previous project's font taxonomy used. None describe anything here.</summary>
        private static readonly string[] LegacyFontKeys =
        {
            "ID_Regular", "ID_Outlined", "ID_BlueOutline", "ID_YellowOutline", "ID_RuleOutline",
        };

        /// <summary>
        /// The old style folders, one per legacy key, holding four scripts each. Every asset in them
        /// points at a font GUID that is not in this project.
        /// </summary>
        private static readonly string[] LegacyStyleFolders =
        {
            "Regular", "Outlined", "BlueOutline", "YellowOutline", "RuleOutline",
        };

        private const string GoogleSheetsServicePath =
            "Assets/Modules/Unique/Game/Localization/GoogleSheetsLocalizationService.asset";

        /// <summary>
        /// Lists what a cleanup would remove, and changes nothing. Worth running first - the list is
        /// the only chance to notice that something on it is actually wanted.
        /// </summary>
        [MenuItem(MenuRoot + "4 - Preview Cleanup", false, 20)]
        public static void PreviewCleanup()
        {
            Debug.Log(BuildPlan().Report);
        }

        /// <summary>
        /// Performs the cleanup described by <see cref="PreviewCleanup"/>.
        /// </summary>
        [MenuItem(MenuRoot + "5 - Run Cleanup (destructive)", false, 21)]
        public static void RunCleanup()
        {
            CleanupPlan plan = BuildPlan();

            Debug.Log(plan.Report);

            bool confirmed = EditorUtility.DisplayDialog(
                "Clean up localization?",
                $"This removes {plan.LocalesToRemove.Count} language(s), " +
                $"{plan.AssetsToDelete.Count} asset(s) and " +
                $"{plan.LegacyKeysPresent.Count} legacy table key(s).\n\n" +
                "The full list has just been written to the console. This cannot be undone from " +
                "the editor - git is the way back.",
                "Clean up",
                "Cancel");

            if (!confirmed)
            {
                Debug.Log($"{LogPrefix} Cancelled.");
                return;
            }

            RemoveGoogleSheetsExtension();
            RemoveLocales(plan.LocalesToRemove);
            RemoveLegacyFontKeys(plan.LegacyKeysPresent);
            DeleteAssets(plan.AssetsToDelete);
            RemoveEmptyLocalizationGroups();

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            Debug.Log($"{LogPrefix} Done. Re-run \"1 - Report Font Setup\" to confirm the result.");
        }

        #region Plan

        private class CleanupPlan
        {
            public readonly List<Locale> LocalesToRemove = new();
            public readonly List<string> AssetsToDelete = new();
            public readonly List<string> LegacyKeysPresent = new();
            public string Report;
        }

        private static CleanupPlan BuildPlan()
        {
            var plan = new CleanupPlan();
            var keep = new HashSet<string>(LocalizationFontRoles.LocaleCodes);

            foreach (Locale locale in LocalizationEditorSettings.GetLocales())
            {
                if (keep.Contains(locale.Identifier.Code)) continue;

                plan.LocalesToRemove.Add(locale);

                string localePath = AssetDatabase.GetAssetPath(locale);
                if (!string.IsNullOrEmpty(localePath))
                    plan.AssetsToDelete.Add(localePath);
            }

            // Each removed language also has a per-language table in every collection.
            foreach (LocalizationTableCollection collection in AllCollections())
            {
                foreach (LazyLoadReference<LocalizationTable> reference in collection.Tables)
                {
                    LocalizationTable table = reference.asset;
                    if (table == null || keep.Contains(table.LocaleIdentifier.Code)) continue;

                    string tablePath = AssetDatabase.GetAssetPath(table);
                    if (!string.IsNullOrEmpty(tablePath))
                        plan.AssetsToDelete.Add(tablePath);
                }
            }

            AssetTableCollection fonts =
                LocalizationEditorSettings.GetAssetTableCollection(LocalizationFontRoles.FontsTableName);

            if (fonts != null)
            {
                plan.LegacyKeysPresent.AddRange(LegacyFontKeys.Where(k => fonts.SharedData.Contains(k)));
            }

            foreach (string folder in LegacyStyleFolders)
            {
                string path = $"{LocalizationFontRoles.FontStylesRoot}/{folder}";
                if (AssetDatabase.IsValidFolder(path))
                    plan.AssetsToDelete.Add(path);
            }

            if (AssetDatabase.LoadAssetAtPath<Object>(GoogleSheetsServicePath) != null)
                plan.AssetsToDelete.Add(GoogleSheetsServicePath);

            var report = new StringBuilder();
            report.AppendLine($"{LogPrefix} Cleanup plan\n");
            report.AppendLine($"Languages kept: {string.Join(", ", LocalizationFontRoles.LocaleCodes)}");
            report.AppendLine($"Languages removed ({plan.LocalesToRemove.Count}): " +
                              string.Join(", ", plan.LocalesToRemove.Select(l => l.Identifier.Code)));
            report.AppendLine($"\nLegacy fonts-table keys removed ({plan.LegacyKeysPresent.Count}): " +
                              string.Join(", ", plan.LegacyKeysPresent));
            report.AppendLine($"\nAssets and folders deleted ({plan.AssetsToDelete.Count}):");

            foreach (string path in plan.AssetsToDelete)
                report.AppendLine($"  {path}");

            plan.Report = report.ToString();
            return plan;
        }

        private static IEnumerable<LocalizationTableCollection> AllCollections() =>
            LocalizationEditorSettings.GetStringTableCollections()
                .Cast<LocalizationTableCollection>()
                .Concat(LocalizationEditorSettings.GetAssetTableCollections());

        #endregion

        #region Steps

        /// <summary>
        /// Detaches the Google Sheets extension before its asset is deleted. Deleting the asset with
        /// the extension still attached leaves the collection holding a broken reference, which the
        /// table editor reports as an error every time it opens.
        /// </summary>
        private static void RemoveGoogleSheetsExtension()
        {
            foreach (LocalizationTableCollection collection in AllCollections())
            {
                // Copied first: RemoveExtension mutates the list being walked.
                var extensions = collection.Extensions.ToList();

                foreach (CollectionExtension extension in extensions)
                {
                    if (extension == null) continue;
                    if (!extension.GetType().FullName!.Contains("Google")) continue;

                    collection.RemoveExtension(extension);
                    Debug.Log($"{LogPrefix} Removed {extension.GetType().Name} from '{collection.TableCollectionName}'.");
                }

                EditorUtility.SetDirty(collection);
            }
        }

        private static void RemoveLocales(List<Locale> locales)
        {
            foreach (Locale locale in locales)
            {
                // Detach every per-language table first, so no collection is left pointing at an
                // asset that is about to be deleted.
                foreach (LocalizationTableCollection collection in AllCollections())
                {
                    var tables = collection.Tables
                        .Select(t => t.asset)
                        .Where(t => t != null && t.LocaleIdentifier == locale.Identifier)
                        .ToList();

                    foreach (LocalizationTable table in tables)
                        collection.RemoveTable(table);
                }

                // Only unregisters the locale from Addressables; the asset file is deleted with the
                // rest of the plan.
                LocalizationEditorSettings.RemoveLocale(locale);
            }
        }

        private static void RemoveLegacyFontKeys(List<string> keys)
        {
            AssetTableCollection fonts =
                LocalizationEditorSettings.GetAssetTableCollection(LocalizationFontRoles.FontsTableName);

            if (fonts == null) return;

            foreach (string key in keys)
                fonts.SharedData.RemoveKey(key);

            EditorUtility.SetDirty(fonts.SharedData);
        }

        private static void DeleteAssets(List<string> paths)
        {
            var failed = new List<string>();
            AssetDatabase.DeleteAssets(paths.Distinct().ToArray(), failed);

            if (failed.Count > 0)
                Debug.LogWarning($"{LogPrefix} Could not delete:\n  {string.Join("\n  ", failed)}");
        }

        /// <summary>
        /// Removing a language empties its Addressables groups but leaves them behind, and the
        /// project already carries a few from languages that were gone before this ran.
        /// Only groups that are both empty and localization's own are touched.
        /// </summary>
        private static void RemoveEmptyLocalizationGroups()
        {
            AddressableAssetSettings settings = AddressableAssetSettingsDefaultObject.GetSettings(false);
            if (settings == null) return;

            var empty = settings.groups
                .Where(g => g != null && g.entries.Count == 0 && g.Name.StartsWith("Localization-"))
                .ToList();

            foreach (AddressableAssetGroup group in empty)
            {
                Debug.Log($"{LogPrefix} Removing empty Addressables group '{group.Name}'.");
                settings.RemoveGroup(group);
            }
        }

        #endregion
    }
}
