using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using TMPro;
using UnityEditor;
using UnityEditor.Localization;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Localization.Tables;
using UnityEngine.SceneManagement;

namespace Vesolovsky.Game.Localization.Editor
{
    /// <summary>
    /// Works out which TMP labels can safely be wired to the string table and which cannot, and
    /// says why for each one.
    ///
    /// The distinction this exists to draw: a label whose words are authored once in a prefab can
    /// have a <c>LocalizeStringEvent</c> put on it and be done with. A label that code writes to at
    /// runtime cannot - <c>AlbumSetButton</c> does <c>progressText.SetText($"{filed} / {count}")</c>,
    /// and a localize component on that label would overwrite the count every time the language
    /// system refreshed, or be overwritten by it, depending on which ran last. Those labels have to
    /// be fixed in code instead, by having the code fetch its format string from the table.
    ///
    /// Telling them apart: a label that some component holds a serialized reference to is assumed to
    /// be code-driven. That over-reports - a reference might exist only to tint the label or measure
    /// it - but erring that way costs a line in a report, while erring the other way silently breaks
    /// a working label. Anything flagged code-driven is listed with the component and field that
    /// point at it, so the guess can be checked in seconds.
    ///
    /// Keys come from the table rather than from re-deriving them: a label's text is looked up
    /// against the English column that the importer filled in. So this reports exactly the keys that
    /// exist, and a label whose text is not in the table shows up as unmatched rather than being
    /// quietly given a key nothing else knows about.
    /// </summary>
    public static class LocalizationLabelAnalyzer
    {
        private const string LogPrefix = "[Localization Labels]";

        private const string MenuRoot = "Tools/Localization/";

        private const string ReportPath = "Docs/LocalizationLabels.csv";

        private static readonly string[] SearchFolders = { "Assets/Modules" };

        private static readonly string[] ExcludedPrefabFolders =
        {
            "Assets/Modules/Shared/Game/Cards/",
        };

        private static readonly string[] ScenePaths =
        {
            "Assets/Modules/Unique/Game/GameplayScene.unity",
            "Assets/Modules/Unique/Game/MainMenu/MainMenu.unity",
            "Assets/Modules/Unique/Game/Credits/Credits.unity",
            "Assets/Modules/Unique/Game/SplashScreen/SplashScreenScene.unity",
        };

        /// <summary>
        /// Reference fields that do NOT mean the label is written from code.
        ///
        /// <c>VButton</c> keeps a reference to its own caption so that <c>VButton.SetText</c> can
        /// exist, and on the strength of that reference alone 64 button captions - "Apply",
        /// "Cancel", "Close" - looked code-driven. Nothing in the project calls
        /// <c>VButton.SetText</c>: checked against every VButton-typed field in Assets/Modules. The
        /// captions are authored in their prefabs like any other static label.
        ///
        /// Anything added here has to be justified the same way - by showing that no code writes
        /// through it - because a wrong entry is exactly the silent breakage the code-driven check
        /// exists to prevent. If <c>VButton.SetText</c> ever gains a caller, this entry has to go.
        /// </summary>
        private static readonly HashSet<string> NonWritingReferences = new()
        {
            // VButton keeps a reference to its caption so VButton.SetText can exist. Nothing in the
            // project calls it - checked against every VButton-typed field in Assets/Modules.
            "VButton.text.value",

            // KeyBindEntry reads this label rather than writing it: DisplayName is defined as
            // actionLabel.text, so the words on the row ARE the source. Nothing assigns to it.
            // Localizing the label therefore also localizes the name the rebind prompt quotes.
            "KeyBindEntry.actionLabel",

            // MainMenuCard.SetLabel exists but has no callers anywhere in the project - the card's
            // caption is authored in the prefab. Its subLabel is a different matter and stays off
            // this list, because MainMenuView really does write to that one.
            "MainMenuCard.label",
        };

        /// <summary>
        /// Labels whose <b>font</b> is chosen by code, so a <c>LocalizeTMPFontStyleEvent</c> would
        /// fight it.
        ///
        /// The font style event is otherwise safe everywhere, because it only ever assigns the font
        /// the current language asks for - and that is the right font, whoever writes the text. The
        /// letters are the exception: a letter is drawn in its author's own handwriting, picked per
        /// author by <c>LetterInspector</c>, which also swaps in a legible face for languages the
        /// handwriting cannot draw. A role-based font assigned on top of that replaces a chosen
        /// hand with a generic one - the signature came out in a plain sans instead of script.
        ///
        /// Keep this list short. An entry here means a label follows no language at all unless code
        /// makes it, which is a promise the code has to keep.
        /// </summary>
        private static readonly HashSet<string> FontStyleExclusions = new()
        {
            "LetterView.bodyText",
            "LetterView.signatureText",

            // The binding column of a settings row: it shows a key or button as an inline sprite,
            // and in Japanese and Chinese that sprite vanished. Not a font problem as such - it
            // needs two things at once. The settings list scrolls inside a stencil Mask, and this
            // label's font was swapped to Noto, a dynamic multi-atlas face; together they left the
            // sprite's sub-mesh drawing nothing. Either one alone is fine, which is why every
            // Latin language was unaffected (their Body role is the very Montserrat asset the
            // label is authored with, so the swap is a no-op) and why the same glyphs render in
            // Chinese in the album and the HUD (those clip with RectMask2D, not a stencil).
            //
            // So the label stays on Montserrat in every language. Nothing is lost: Montserrat's
            // fallback table holds both Noto faces, so a key with no picture - one that falls back
            // to its name, like 空格键 for Space - still draws in CJK through the fallback.
            "KeyBindEntry.currentBindingText",
        };

        /// <summary>Whether this label's font is code's business rather than the table's.</summary>
        internal static bool FontIsCodeDriven(string reference) =>
            reference != null && FontStyleExclusions.Contains(reference);

        private class LabelInfo
        {
            public string Source;
            public string ObjectPath;
            public string Text;
            public string Key;
            public string FontAsset;
            public string Role;
            public bool CodeDriven;
            public string ReferencedBy;
        }

        [MenuItem(MenuRoot + "9 - Analyze Labels For Wiring", false, 62)]
        public static void AnalyzeLabels()
        {
            Dictionary<string, string> textToKey = BuildTextToKeyMap();

            if (textToKey.Count == 0)
            {
                Debug.LogError(
                    $"{LogPrefix} The English table is empty - run \"8 - Import Scanned Text\" first.");
                return;
            }

            Dictionary<string, string> fontToRole = BuildFontToRoleMap();
            var labels = new List<LabelInfo>();
            int unmatched = 0;

            try
            {
                ScanPrefabs(labels, textToKey, fontToRole, ref unmatched);
                ScanScenes(labels, textToKey, fontToRole, ref unmatched);
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }

            WriteReport(labels);
            LogSummary(labels, unmatched);
        }

        #region Lookups

        /// <summary>
        /// English text to the key holding it. Built from the table so the report can only name keys
        /// that really exist.
        ///
        /// Duplicate English values collapse onto whichever key claims them first, which is correct:
        /// the importer already made one key per distinct string, so a genuine duplicate here would
        /// mean two keys hold the same words, and either would localize the label identically.
        /// </summary>
        internal static Dictionary<string, string> BuildTextToKeyMap()
        {
            var map = new Dictionary<string, string>();

            StringTableCollection collection =
                LocalizationEditorSettings.GetStringTableCollection(
                    LocalizationFontRoles.StringsTableName);

            StringTable english = collection?.StringTables
                .FirstOrDefault(t => t != null && t.LocaleIdentifier.Code == "en");

            if (english == null) return map;

            foreach (StringTableEntry entry in english.Values)
            {
                if (entry == null || string.IsNullOrWhiteSpace(entry.Value)) continue;

                if (!map.ContainsKey(entry.Value))
                    map[entry.Value] = entry.Key;
            }

            return map;
        }

        /// <summary>
        /// Font asset path to the role that font plays, inverted straight out of
        /// <see cref="LocalizationFontRoles.RoleFonts"/>'s English column - so a label's role is
        /// read off the font it is already using, and the two cannot disagree.
        /// </summary>
        internal static Dictionary<string, string> BuildFontToRoleMap()
        {
            var map = new Dictionary<string, string>();

            foreach (KeyValuePair<FontRole, Dictionary<string, string>> pair in LocalizationFontRoles.RoleFonts)
            {
                if (pair.Value.TryGetValue("en", out string path))
                    map[path] = pair.Key.ToString();
            }

            return map;
        }

        #endregion

        #region Walking

        private static void ScanPrefabs(
            List<LabelInfo> labels,
            Dictionary<string, string> textToKey,
            Dictionary<string, string> fontToRole,
            ref int unmatched)
        {
            string[] guids = AssetDatabase.FindAssets("t:Prefab", SearchFolders);

            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);

                if (ExcludedPrefabFolders.Any(path.StartsWith)) continue;

                if (EditorUtility.DisplayCancelableProgressBar(
                        "Analyzing prefabs", path, (float)i / guids.Length))
                    break;

                var root = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (root == null) continue;

                Collect(root, path, labels, textToKey, fontToRole, ref unmatched);
            }
        }

        private static void ScanScenes(
            List<LabelInfo> labels,
            Dictionary<string, string> textToKey,
            Dictionary<string, string> fontToRole,
            ref int unmatched)
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            {
                Debug.LogWarning($"{LogPrefix} Scene analysis skipped - unsaved changes were kept.");
                return;
            }

            string originalScene = SceneManager.GetActiveScene().path;

            foreach (string scenePath in ScenePaths)
            {
                if (!File.Exists(scenePath)) continue;

                Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);

                foreach (GameObject root in scene.GetRootGameObjects())
                    Collect(root, scenePath, labels, textToKey, fontToRole, ref unmatched);
            }

            if (!string.IsNullOrEmpty(originalScene))
                EditorSceneManager.OpenScene(originalScene, OpenSceneMode.Single);
        }

        private static void Collect(
            GameObject root,
            string source,
            List<LabelInfo> labels,
            Dictionary<string, string> textToKey,
            Dictionary<string, string> fontToRole,
            ref int unmatched)
        {
            Dictionary<TMP_Text, string> inboundRefs = FindInboundReferences(root);

            foreach (TMP_Text label in root.GetComponentsInChildren<TMP_Text>(true))
            {
                if (label == null || string.IsNullOrWhiteSpace(label.text)) continue;

                if (!textToKey.TryGetValue(label.text, out string key))
                {
                    // Text that is not in the table: a counter, a placeholder, a set name, or
                    // something the rules dropped. Counted, not listed - the scan report is where
                    // those are argued about.
                    unmatched++;
                    continue;
                }

                string fontPath = label.font != null
                    ? AssetDatabase.GetAssetPath(label.font)
                    : string.Empty;

                inboundRefs.TryGetValue(label, out string referencedBy);

                labels.Add(new LabelInfo
                {
                    Source = source,
                    ObjectPath = GetObjectPath(label.transform),
                    Text = label.text,
                    Key = key,
                    FontAsset = Path.GetFileNameWithoutExtension(fontPath),
                    Role = fontToRole.TryGetValue(fontPath, out string role) ? role : "UNKNOWN",
                    CodeDriven = referencedBy != null,
                    ReferencedBy = referencedBy ?? string.Empty,
                });
            }
        }

        /// <summary>
        /// Every TMP label that a component in this hierarchy holds a serialized reference to, and
        /// the first component and field found pointing at it.
        ///
        /// Only references from the game's own components count. Unity's own - a Button's target
        /// graphic, a layout's fields - say nothing about who writes the text.
        /// </summary>
        internal static Dictionary<TMP_Text, string> FindInboundReferences(GameObject root)
        {
            var refs = new Dictionary<TMP_Text, string>();

            foreach (Component component in root.GetComponentsInChildren<Component>(true))
            {
                if (component == null) continue;
                if (component is TMP_Text) continue;

                System.Type type = component.GetType();

                if (type.Namespace == null ||
                    !(type.Namespace.StartsWith("Vesolovsky") || type.Namespace.StartsWith("CardsChaos")))
                    continue;

                var serialized = new SerializedObject(component);
                SerializedProperty property = serialized.GetIterator();

                while (property.NextVisible(enterChildren: true))
                {
                    if (property.propertyType != SerializedPropertyType.ObjectReference) continue;
                    if (LocalizationScanRules.IsUnityOwnedField(property.propertyPath)) continue;
                    TMP_Text target = LabelBehind(property.objectReferenceValue);

                    if (target == null) continue;

                    string reference = $"{type.Name}.{property.propertyPath}";

                    if (NonWritingReferences.Contains(reference)) continue;

                    if (!refs.ContainsKey(target))
                        refs[target] = reference;
                }
            }

            return refs;
        }

        /// <summary>
        /// The label a reference ultimately points at - the TMP_Text itself, or the one sitting on
        /// the same object as whatever wrapper was referenced.
        ///
        /// Looking only for TMP_Text references was too literal, and it cost eleven labels in the
        /// album alone. Code here rarely holds a label directly: it holds a <c>TypewriterText</c>,
        /// which is a MonoBehaviour that types onto the TMP_Text beside it. So
        /// <c>AlbumPageKeyHint.typewriter</c> and the nine stat lines of the endgame layout all
        /// looked like nothing was writing them, got a LocalizeStringEvent each, and then rendered
        /// whatever placeholder had been authored - "18 Wheels of future steel" on a header whose
        /// whole job is to change.
        ///
        /// A wrapper lives on the same GameObject as the label it drives, which is what makes this
        /// answerable without knowing anything about the wrapper's type.
        /// </summary>
        private static TMP_Text LabelBehind(Object reference)
        {
            switch (reference)
            {
                case TMP_Text label:
                    return label;

                case Component component:
                    return component.GetComponent<TMP_Text>();

                default:
                    return null;
            }
        }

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

        private static void WriteReport(List<LabelInfo> labels)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ReportPath)!);

            var csv = new StringBuilder();
            csv.AppendLine("Wiring,Key,Text,Role,Font,Source,Object,ReferencedBy");

            foreach (LabelInfo label in labels
                         .OrderBy(l => l.CodeDriven)
                         .ThenBy(l => l.Source)
                         .ThenBy(l => l.Key))
            {
                csv.AppendLine(string.Join(",",
                    label.CodeDriven ? "CodeDriven" : "Static",
                    Escape(label.Key),
                    Escape(label.Text),
                    Escape(label.Role),
                    Escape(label.FontAsset),
                    Escape(label.Source),
                    Escape(label.ObjectPath),
                    Escape(label.ReferencedBy)));
            }

            File.WriteAllText(ReportPath, csv.ToString(), Encoding.UTF8);
        }

        private static string Escape(string value)
        {
            if (string.IsNullOrEmpty(value)) return string.Empty;

            return value.Contains(',') || value.Contains('"') || value.Contains('\n') ||
                   value.Contains('\r')
                ? $"\"{value.Replace("\"", "\"\"")}\""
                : value;
        }

        private static void LogSummary(List<LabelInfo> labels, int unmatched)
        {
            var report = new StringBuilder();
            int stat = labels.Count(l => !l.CodeDriven);
            int driven = labels.Count - stat;

            report.AppendLine($"{LogPrefix} {labels.Count} label(s) matched to a table key\n");
            report.AppendLine($"  Static (can be wired automatically): {stat}");
            report.AppendLine($"  CodeDriven (need a code change):     {driven}");
            report.AppendLine($"  labels whose text is not in the table: {unmatched}");

            report.AppendLine("\nBy font role:");

            foreach (var group in labels.GroupBy(l => l.Role).OrderByDescending(g => g.Count()))
                report.AppendLine($"  {group.Key,-14} {group.Count()}");

            // A label whose font reference is broken has no name to report, which printed as a
            // blank line and looked like a bug in the report rather than in the prefab.
            var unknown = labels
                .Where(l => l.Role == "UNKNOWN")
                .Select(l => string.IsNullOrEmpty(l.FontAsset) ? "(no font assigned)" : l.FontAsset)
                .Distinct()
                .ToList();

            if (unknown.Count > 0)
            {
                report.AppendLine(
                    $"\nFonts with no role - these need a row in LocalizationFontRoles before their " +
                    $"labels can be wired:\n  {string.Join("\n  ", unknown)}");
            }

            report.AppendLine($"\nReport written to {ReportPath}");
            Debug.Log(report.ToString());
        }

        #endregion
    }
}
