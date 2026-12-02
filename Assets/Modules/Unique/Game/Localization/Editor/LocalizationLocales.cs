using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.Localization;
using UnityEngine;
using UnityEngine.Localization;

namespace Vesolovsky.Game.Localization.Editor
{
    /// <summary>
    /// Brings the project's locales in line with <see cref="LocalizationFontRoles.LocaleCodes"/>:
    /// creates the Locale asset for any language on that list the project does not have yet, and a
    /// table in every collection to go with it.
    ///
    /// That list is the single source of truth for which languages exist. Adding one is adding a
    /// code there and running this - which is the whole reason the cleanup step was willing to
    /// delete ten languages: getting one back is a menu click, not an archaeology exercise.
    ///
    /// Nothing here is destructive. A language already present is left exactly as it is, tables
    /// included, so this is safe to re-run and safe to run after hand-editing a table.
    /// </summary>
    public static class LocalizationLocales
    {
        private const string LogPrefix = "[Localization Locales]";

        private const string MenuRoot = "Tools/Localization/";

        private const string LocalesFolder = "Assets/Modules/Unique/Game/Localization/Locales";

        [MenuItem(MenuRoot + "12 - Ensure Locales", false, 3)]
        public static void EnsureLocales()
        {
            var created = new List<string>();
            var tablesAdded = new List<string>();

            foreach (string code in LocalizationFontRoles.LocaleCodes)
            {
                Locale locale = FindLocale(code);

                if (locale == null)
                {
                    locale = CreateLocaleAsset(code);

                    if (locale == null) continue;

                    created.Add(code);
                }

                foreach (LocalizationTableCollection collection in AllCollections())
                {
                    if (HasTableFor(collection, locale)) continue;

                    // The overload that takes no path is the one to use: it puts the table beside
                    // the collection asset and names it "<collection>_<code>.asset", which is the
                    // convention the existing tables already follow. The overload that takes a path
                    // wants the asset's full file path, not a folder.
                    collection.AddNewTable(locale.Identifier);
                    tablesAdded.Add($"{collection.TableCollectionName} / {code}");
                }
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            Report(created, tablesAdded);
        }

        private static Locale FindLocale(string code) =>
            LocalizationEditorSettings.GetLocales()
                .FirstOrDefault(l => l != null && l.Identifier.Code == code);

        /// <summary>
        /// Creates the Locale asset and registers it.
        ///
        /// Registering is the part that is easy to miss: an asset sitting in the folder is not a
        /// language the game can select. <see cref="LocalizationEditorSettings.AddLocale"/> is what
        /// puts it in Addressables, which is where the runtime looks.
        /// </summary>
        private static Locale CreateLocaleAsset(string code)
        {
            Locale locale = Locale.CreateLocale(code);

            if (locale == null)
            {
                Debug.LogError($"{LogPrefix} '{code}' is not a locale code Unity recognises.");
                return null;
            }

            if (!AssetDatabase.IsValidFolder(LocalesFolder))
            {
                Debug.LogError($"{LogPrefix} No folder at '{LocalesFolder}'.");
                return null;
            }

            // Matching how the existing locale assets are named - "Polish (pl)" - so the folder
            // stays readable and sorts the way the table editor lists them.
            string name = $"{locale.LocaleName} ({code})";
            string path = $"{LocalesFolder}/{Sanitize(name)}.asset";

            AssetDatabase.CreateAsset(locale, path);
            LocalizationEditorSettings.AddLocale(locale);

            Debug.Log($"{LogPrefix} Created locale '{name}'.", locale);
            return locale;
        }

        private static bool HasTableFor(LocalizationTableCollection collection, Locale locale) =>
            collection.Tables.Any(t => t.asset != null
                                       && t.asset.LocaleIdentifier == locale.Identifier);

        private static IEnumerable<LocalizationTableCollection> AllCollections() =>
            LocalizationEditorSettings.GetStringTableCollections()
                .Cast<LocalizationTableCollection>()
                .Concat(LocalizationEditorSettings.GetAssetTableCollections());

        private static string Sanitize(string name) =>
            new(name.Where(c => !Path.GetInvalidFileNameChars().Contains(c)).ToArray());

        private static void Report(List<string> created, List<string> tablesAdded)
        {
            var report = new StringBuilder();
            report.AppendLine($"{LogPrefix} done\n");
            report.AppendLine($"  wanted: {string.Join(", ", LocalizationFontRoles.LocaleCodes)}");
            report.AppendLine($"  locales created: {created.Count}" +
                              (created.Count > 0 ? $" ({string.Join(", ", created)})" : string.Empty));
            report.AppendLine($"  tables added:    {tablesAdded.Count}");

            foreach (string entry in tablesAdded)
                report.AppendLine($"    {entry}");

            report.AppendLine("\nProject locales now: " + string.Join(", ",
                LocalizationEditorSettings.GetLocales().Select(l => l.Identifier.Code)));

            report.AppendLine(
                "\nRun \"2 - Generate CJK Font Assets\" and \"3 - Build Font Styles And Wire Table\" " +
                "next, so the new language gets its font styles, then \"10 - Import Translations\".");

            Debug.Log(report.ToString());
        }
    }
}
