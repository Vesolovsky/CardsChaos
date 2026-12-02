using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using CardsChaos.Cards;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Vesolovsky.Game.Localization.Editor
{
    /// <summary>
    /// Finds every piece of player-facing text that is currently written into a prefab, a scene or
    /// a ScriptableObject, and reports it with a proposed table key.
    ///
    /// This only reads. Nothing is moved into the string table and no asset is touched - the point
    /// of a separate scanning pass is that the classification is guesswork, and guesswork should be
    /// reviewed before it edits 165 labels. The report lands as a CSV next to the project's other
    /// docs, which is the format that survives being opened in a spreadsheet and argued with.
    ///
    /// How it finds text: rather than knowing about <c>HudHint</c> or <c>Letter</c> or the dozen
    /// components carrying a "{0}" format string, it walks every serialized string field on every
    /// component written for this game, plus the text of every TMP label. That way a format string
    /// added to some component next month is picked up without anyone remembering to teach this
    /// about it. What gets kept and what gets dropped is <see cref="LocalizationScanRules"/>.
    /// </summary>
    public static class LocalizationTextScanner
    {
        private const string LogPrefix = "[Localization Scan]";

        private const string MenuRoot = "Tools/Localization/";

        private const string ReportPath = "Docs/LocalizationScan.csv";

        /// <summary>Where prefabs and ScriptableObjects worth scanning live.</summary>
        private static readonly string[] SearchFolders = { "Assets/Modules" };

        /// <summary>
        /// Folders whose prefabs are skipped.
        ///
        /// The card prefabs are 1503 of the project's 1529 - they are generated, and the only words
        /// on a card are painted into its artwork, so walking them is a minute of work per scan for
        /// nothing. Their set names are still picked up, from the set definitions in the asset pass.
        /// If text is ever authored onto a card prefab, take this out.
        /// </summary>
        private static readonly string[] ExcludedPrefabFolders =
        {
            "Assets/Modules/Shared/Game/Cards/",
        };

        /// <summary>
        /// The game's own scenes. Plugin and demo scenes are deliberately absent - they ship with
        /// third-party packages and none of their text reaches a player.
        /// </summary>
        private static readonly string[] ScenePaths =
        {
            "Assets/Modules/Unique/Game/GameplayScene.unity",
            "Assets/Modules/Unique/Game/MainMenu/MainMenu.unity",
            "Assets/Modules/Unique/Game/Credits/Credits.unity",
            "Assets/Modules/Unique/Game/SplashScreen/SplashScreenScene.unity",
        };

        /// <summary>
        /// Only components from these namespaces are searched for string fields. Without this the
        /// walk drowns in Unity's own serialized strings - sorting layer names, tags, shader
        /// keywords - none of which a player ever reads.
        /// </summary>
        private static readonly string[] GameNamespaces = { "Vesolovsky", "CardsChaos" };

        /// <summary>One string found somewhere in the project, with what should become of it.</summary>
        internal class ScannedText
        {
            public TextDisposition Disposition;
            public string Key;
            public string Text;
            public string Source;
            public string ObjectPath;
            public string Component;
            public string Field;
        }

        [MenuItem(MenuRoot + "6 - Scan Hardcoded Text", false, 40)]
        public static void ScanHardcodedText()
        {
            List<ScannedText> found = Scan();

            WriteReport(found);
            LogSummary(found);
        }

        /// <summary>
        /// Walks the project and returns everything it found, keys already assigned.
        ///
        /// Shared with the importer on purpose. The alternative - having the importer read back the
        /// CSV - would let the two disagree, and would quietly reward editing a file that the next
        /// scan overwrites. The classification lives in <see cref="LocalizationScanRules"/>, so the
        /// way to change what gets imported is to correct a rule and scan again, which is
        /// reproducible and reviewable in a diff.
        /// </summary>
        internal static List<ScannedText> Scan()
        {
            var found = new List<ScannedText>();
            HashSet<string> setNames = ReadSetNames();

            try
            {
                ScanPrefabs(found, setNames);
                ScanScriptableObjects(found, setNames);
                ScanScenes(found, setNames);
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }

            AssignKeys(found);
            return found;
        }

        #region Sources

        /// <summary>
        /// The set names as authored on the catalog, so the rules can recognise one wherever it
        /// appears without a hand-written list going stale every time a set is added.
        /// </summary>
        private static HashSet<string> ReadSetNames()
        {
            var names = new HashSet<string>();

            foreach (string guid in AssetDatabase.FindAssets("t:CardSetDefinition", SearchFolders))
            {
                var set = AssetDatabase.LoadAssetAtPath<CardSetDefinition>(
                    AssetDatabase.GUIDToAssetPath(guid));

                if (set != null && !string.IsNullOrWhiteSpace(set.SetName))
                    names.Add(set.SetName.Trim());
            }

            return names;
        }

        private static void ScanPrefabs(List<ScannedText> found, HashSet<string> setNames)
        {
            string[] guids = AssetDatabase.FindAssets("t:Prefab", SearchFolders);
            int skipped = 0;

            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);

                if (ExcludedPrefabFolders.Any(path.StartsWith))
                {
                    skipped++;
                    continue;
                }

                if (EditorUtility.DisplayCancelableProgressBar(
                        "Scanning prefabs", path, (float)i / guids.Length))
                    break;

                var root = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (root == null) continue;

                string context = Path.GetFileNameWithoutExtension(path);

                foreach (Component component in root.GetComponentsInChildren<Component>(true))
                    ScanComponent(component, context, path, found, setNames);
            }

            if (skipped > 0)
                Debug.Log($"{LogPrefix} Skipped {skipped} card prefab(s) - see ExcludedPrefabFolders.");
        }

        /// <summary>
        /// Upgrade definitions, card sets and anything else this game authors as an asset. Scanned
        /// by namespace like components are, for the same reason.
        /// </summary>
        private static void ScanScriptableObjects(List<ScannedText> found, HashSet<string> setNames)
        {
            string[] guids = AssetDatabase.FindAssets("t:ScriptableObject", SearchFolders);

            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);

                if (EditorUtility.DisplayCancelableProgressBar(
                        "Scanning assets", path, (float)i / guids.Length))
                    break;

                var asset = AssetDatabase.LoadAssetAtPath<ScriptableObject>(path);
                if (asset == null || !IsGameType(asset.GetType())) continue;

                string typeName = asset.GetType().Name;
                TextDisposition? forced = LocalizationScanRules.ClassifyComponent(typeName);

                if (forced == TextDisposition.Technical) continue;

                ScanSerializedStrings(
                    asset,
                    Path.GetFileNameWithoutExtension(path),
                    path,
                    objectPath: asset.name,
                    componentName: typeName,
                    found,
                    setNames,
                    forced);
            }
        }

        /// <summary>
        /// Opens each game scene in turn and scans it, then reopens the one that was active before.
        ///
        /// A scene cannot be read the way a prefab can - there is no asset to load, the objects only
        /// exist once the scene is open. So this asks about unsaved work first and comes back to
        /// where it started, because a tool that quietly closes what someone was editing is a tool
        /// nobody runs twice. Note that only the active scene is restored: anything that was loaded
        /// additively alongside it has to be reopened by hand.
        /// </summary>
        private static void ScanScenes(List<ScannedText> found, HashSet<string> setNames)
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            {
                Debug.LogWarning($"{LogPrefix} Scene scan skipped - unsaved changes were kept.");
                return;
            }

            string originalScene = SceneManager.GetActiveScene().path;

            foreach (string scenePath in ScenePaths)
            {
                if (!File.Exists(scenePath))
                {
                    Debug.LogWarning($"{LogPrefix} No scene at '{scenePath}'.");
                    continue;
                }

                Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
                string context = Path.GetFileNameWithoutExtension(scenePath);

                foreach (GameObject root in scene.GetRootGameObjects())
                {
                    foreach (Component component in root.GetComponentsInChildren<Component>(true))
                        ScanComponent(component, context, scenePath, found, setNames);
                }
            }

            if (!string.IsNullOrEmpty(originalScene))
                EditorSceneManager.OpenScene(originalScene, OpenSceneMode.Single);
        }

        #endregion

        #region Walking

        private static void ScanComponent(
            Component component,
            string context,
            string source,
            List<ScannedText> found,
            HashSet<string> setNames)
        {
            if (component == null) return;

            string objectPath = GetObjectPath(component.transform);

            // A TMP label carries one string a player reads and a handful of internal ones. Taking
            // just the text keeps the report clean without relying on the rules to filter the rest.
            if (component is TMP_Text label)
            {
                Record(label.text, "m_text", context, source, objectPath, "TMP_Text", found, setNames);
                return;
            }

            if (!IsGameType(component.GetType())) return;

            string typeName = component.GetType().Name;
            TextDisposition? forced = LocalizationScanRules.ClassifyComponent(typeName);

            // A component skipped outright contributes nothing, not even a reported row - these are
            // the ones that would otherwise bury the report, so listing them would defeat the point.
            if (forced == TextDisposition.Technical) return;

            ScanSerializedStrings(
                component, context, source, objectPath, typeName, found, setNames, forced);
        }

        /// <summary>
        /// Walks every serialized string on one object, descending into lists and nested classes so
        /// that a hint's text inside <c>HudHint.hints[3].Text</c> is found the same as a plain field.
        /// </summary>
        private static void ScanSerializedStrings(
            Object target,
            string context,
            string source,
            string objectPath,
            string componentName,
            List<ScannedText> found,
            HashSet<string> setNames,
            TextDisposition? forced = null)
        {
            var serialized = new SerializedObject(target);
            SerializedProperty property = serialized.GetIterator();

            while (property.NextVisible(enterChildren: true))
            {
                if (property.propertyType != SerializedPropertyType.String) continue;
                if (LocalizationScanRules.IsUnityOwnedField(property.propertyPath)) continue;

                Record(
                    property.stringValue,
                    property.name,
                    context,
                    source,
                    objectPath,
                    componentName,
                    found,
                    setNames,
                    property.propertyPath,
                    forced);
            }
        }

        private static void Record(
            string value,
            string fieldName,
            string context,
            string source,
            string objectPath,
            string componentName,
            List<ScannedText> found,
            HashSet<string> setNames,
            string propertyPath = null,
            TextDisposition? forced = null)
        {
            if (string.IsNullOrWhiteSpace(value)) return;

            TextDisposition disposition = LocalizationScanRules.Classify(fieldName, value, setNames);

            // A forced disposition says "the prose in this component is conventional", not
            // "everything in it is". Applying it on top of the classification would have swallowed
            // the field rules: the glyph settings hold Input System paths next to their labels, and
            // forcing the whole component moved 150 binding paths into the report as though they
            // were words. So it only overrides what would otherwise have been picked up as text.
            if (forced.HasValue && disposition == TextDisposition.Localize)
                disposition = forced.Value;

            // Identifiers and paths are noise in a report about words. Everything else stays, even
            // when it was dropped, so a misjudged string can be spotted.
            if (disposition == TextDisposition.Technical) return;

            found.Add(new ScannedText
            {
                Disposition = disposition,
                Text = value,
                Source = source,
                ObjectPath = objectPath,
                Component = componentName,
                Field = propertyPath ?? fieldName,
                Key = disposition == TextDisposition.Localize
                    ? LocalizationScanRules.BuildKey(context, value)
                    : string.Empty,
            });
        }

        private static bool IsGameType(System.Type type) =>
            type.Namespace != null && GameNamespaces.Any(n => type.Namespace.StartsWith(n));

        private static string GetObjectPath(Transform transform)
        {
            var parts = new List<string>();

            for (Transform t = transform; t != null; t = t.parent)
                parts.Add(t.name);

            parts.Reverse();
            return string.Join("/", parts);
        }

        #endregion

        #region Output

        /// <summary>
        /// Collapses repeats and settles key collisions.
        ///
        /// The same words in two places should be one entry - "Close" appears on half the screens in
        /// the game, and a translator should see it once. Two different strings that happen to slug
        /// the same way get numbered apart instead.
        /// </summary>
        private static void AssignKeys(List<ScannedText> found)
        {
            var keyToText = new Dictionary<string, string>();
            var textToKey = new Dictionary<string, string>();

            foreach (ScannedText entry in found.Where(e => e.Disposition == TextDisposition.Localize))
            {
                if (textToKey.TryGetValue(entry.Text, out string existing))
                {
                    entry.Key = existing;
                    continue;
                }

                string key = entry.Key;
                int suffix = 2;

                while (keyToText.TryGetValue(key, out string claimedBy) && claimedBy != entry.Text)
                    key = $"{entry.Key}_{suffix++}";

                entry.Key = key;
                keyToText[key] = entry.Text;
                textToKey[entry.Text] = key;
            }
        }

        private static void WriteReport(List<ScannedText> found)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ReportPath)!);

            var csv = new StringBuilder();
            csv.AppendLine("Disposition,Key,Text,Source,Object,Component,Field");

            foreach (ScannedText entry in found
                         .OrderBy(e => e.Disposition)
                         .ThenBy(e => e.Key)
                         .ThenBy(e => e.Text))
            {
                csv.AppendLine(string.Join(",",
                    Escape(entry.Disposition.ToString()),
                    Escape(entry.Key),
                    Escape(entry.Text),
                    Escape(entry.Source),
                    Escape(entry.ObjectPath),
                    Escape(entry.Component),
                    Escape(entry.Field)));
            }

            File.WriteAllText(ReportPath, csv.ToString(), Encoding.UTF8);
        }

        /// <summary>
        /// CSV quoting. Newlines are kept rather than flattened - a letter's body is several
        /// paragraphs and seeing it whole is the point - so the quoting has to be right.
        /// </summary>
        private static string Escape(string value)
        {
            if (string.IsNullOrEmpty(value)) return string.Empty;

            return value.Contains(',') || value.Contains('"') || value.Contains('\n') ||
                   value.Contains('\r')
                ? $"\"{value.Replace("\"", "\"\"")}\""
                : value;
        }

        private static void LogSummary(List<ScannedText> found)
        {
            var summary = new StringBuilder();
            summary.AppendLine($"{LogPrefix} {found.Count} string(s) found\n");

            foreach (var group in found.GroupBy(e => e.Disposition).OrderBy(g => g.Key))
            {
                int unique = group.Select(e => e.Text).Distinct().Count();
                summary.AppendLine($"  {group.Key,-12} {group.Count(),4} occurrence(s), {unique} unique");
            }

            int keys = found
                .Where(e => e.Disposition == TextDisposition.Localize)
                .Select(e => e.Key)
                .Distinct()
                .Count();

            summary.AppendLine($"\n{keys} table key(s) would be created.");
            summary.AppendLine($"Report written to {ReportPath}");
            summary.AppendLine(
                "\nReview the Placeholder, Numeric and ProperName rows before importing - anything " +
                "misjudged there is text that would silently stay English.");

            Debug.Log(summary.ToString());
        }

        #endregion
    }
}
