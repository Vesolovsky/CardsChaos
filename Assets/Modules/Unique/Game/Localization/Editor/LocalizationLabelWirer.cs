using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using TMPro;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.Localization.Components;
using UnityEngine.SceneManagement;
using Vesolovsky.Core.Localization;

namespace Vesolovsky.Game.Localization.Editor
{
    /// <summary>
    /// Puts the localization components onto the game's labels.
    ///
    /// The two are wired on different rules, and the difference matters:
    ///
    /// <see cref="LocalizeTMPFontStyleEvent"/> goes on <b>every</b> label whose font has a role. It
    /// only assigns <c>font</c> and <c>fontSharedMaterial</c> and never touches the text, so there
    /// is nothing for it to fight with code over - and a label written to from code still ends up
    /// showing translated words. The album's set button is handed "Cute spiders (可爱的蜘蛛)" by
    /// <c>CardSetDisplayName</c>; without the font style it renders that as a row of boxes, because
    /// Montserrat has no CJK glyphs.
    ///
    /// <c>LocalizeStringEvent</c> goes only on labels that <see cref="LocalizationLabelAnalyzer"/>
    /// calls static, using that class's own checks rather than a second copy of them. A label whose
    /// text is written from code must not get one: the two would overwrite each other, and which
    /// won would depend on which ran last.
    ///
    /// Prefabs are edited, scenes mostly are not. A label that belongs to a prefab instance in a
    /// scene inherits whatever the prefab has, so wiring it in the scene as well would author the
    /// same thing twice and leave an override that hides the prefab's version. Scene objects are
    /// only wired when they are not part of a prefab instance.
    ///
    /// Safe to re-run: a label that already has a component keeps it, and its reference is refreshed
    /// rather than duplicated.
    /// </summary>
    public static class LocalizationLabelWirer
    {
        private const string LogPrefix = "[Localization Wiring]";

        private const string MenuRoot = "Tools/Localization/";

        private static readonly string[] SearchFolders = { "Assets/Modules" };

        private static readonly string[] ExcludedPrefabFolders =
        {
            "Assets/Modules/Shared/Game/Cards/",
            // Template leftovers on a missing font, and not used by the game - see the notes on the
            // font audit. Wiring them would only bake the broken state in deeper.
            "Assets/Modules/Unique/Game/Views/AnalyticsConsent/",
            "Assets/Modules/Shared/Core/Utils/URLOpenButton/",
        };

        private static readonly string[] ScenePaths =
        {
            "Assets/Modules/Unique/Game/GameplayScene.unity",
            "Assets/Modules/Unique/Game/MainMenu/MainMenu.unity",
            "Assets/Modules/Unique/Game/Credits/Credits.unity",
            "Assets/Modules/Unique/Game/SplashScreen/SplashScreenScene.unity",
        };

        private class Tally
        {
            public int Wired;
            public int AlreadyWired;
            public int SkippedCodeDriven;
            public int SkippedUnknownRole;
            public int SkippedPrefabInstance;
            public readonly List<string> Touched = new();
        }

        [MenuItem(MenuRoot + "11 - Wire Static Labels", false, 81)]
        public static void WireStaticLabels()
        {
            Dictionary<string, string> textToKey = LocalizationLabelAnalyzer.BuildTextToKeyMap();

            if (textToKey.Count == 0)
            {
                Debug.LogError(
                    $"{LogPrefix} The English table is empty - run \"8 - Import Scanned Text\" first.");
                return;
            }

            bool confirmed = EditorUtility.DisplayDialog(
                "Wire static labels?",
                "Every label gets a LocalizeTMPFontStyleEvent, so its font follows the language.\n\n" +
                "Labels whose words are authored in the prefab also get a LocalizeStringEvent. " +
                "Labels written to from code do not - their text stays the code's business.\n\n" +
                "Prefabs and scenes that change are saved. Git is the way back.",
                "Wire them",
                "Cancel");

            if (!confirmed)
            {
                Debug.Log($"{LogPrefix} Cancelled.");
                return;
            }

            Dictionary<string, string> fontToRole = LocalizationLabelAnalyzer.BuildFontToRoleMap();
            var tally = new Tally();

            try
            {
                WirePrefabs(textToKey, fontToRole, tally);
                WireScenes(textToKey, fontToRole, tally);
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            Report(tally);
        }

        #region Walking

        private static void WirePrefabs(
            Dictionary<string, string> textToKey,
            Dictionary<string, string> fontToRole,
            Tally tally)
        {
            string[] guids = AssetDatabase.FindAssets("t:Prefab", SearchFolders);

            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);

                if (ExcludedPrefabFolders.Any(path.StartsWith)) continue;

                if (EditorUtility.DisplayCancelableProgressBar(
                        "Wiring prefabs", path, (float)i / guids.Length))
                    break;

                // LoadPrefabContents opens the prefab in isolation, which is the only way to change
                // an asset's own hierarchy without going through an instance and its overrides.
                GameObject root = PrefabUtility.LoadPrefabContents(path);

                if (root == null) continue;

                try
                {
                    int before = tally.Wired;
                    WireHierarchy(root, textToKey, fontToRole, tally, inScene: false);

                    if (tally.Wired > before)
                    {
                        PrefabUtility.SaveAsPrefabAsset(root, path);
                        tally.Touched.Add(path);
                    }
                }
                finally
                {
                    PrefabUtility.UnloadPrefabContents(root);
                }
            }
        }

        private static void WireScenes(
            Dictionary<string, string> textToKey,
            Dictionary<string, string> fontToRole,
            Tally tally)
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            {
                Debug.LogWarning($"{LogPrefix} Scenes skipped - unsaved changes were kept.");
                return;
            }

            string originalScene = SceneManager.GetActiveScene().path;

            foreach (string scenePath in ScenePaths)
            {
                if (!File.Exists(scenePath)) continue;

                Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
                int before = tally.Wired;

                foreach (GameObject root in scene.GetRootGameObjects())
                    WireHierarchy(root, textToKey, fontToRole, tally, inScene: true);

                if (tally.Wired > before)
                {
                    EditorSceneManager.MarkSceneDirty(scene);
                    EditorSceneManager.SaveScene(scene);
                    tally.Touched.Add(scenePath);
                }
            }

            if (!string.IsNullOrEmpty(originalScene))
                EditorSceneManager.OpenScene(originalScene, OpenSceneMode.Single);
        }

        private static void WireHierarchy(
            GameObject root,
            Dictionary<string, string> textToKey,
            Dictionary<string, string> fontToRole,
            Tally tally,
            bool inScene)
        {
            Dictionary<TMP_Text, string> inbound = LocalizationLabelAnalyzer.FindInboundReferences(root);

            foreach (TMP_Text label in root.GetComponentsInChildren<TMP_Text>(true))
            {
                if (label == null) continue;

                // In a scene, a label belonging to a prefab instance already gets its components
                // from the prefab, which the prefab pass has just wired.
                if (inScene && PrefabUtility.IsPartOfPrefabInstance(label.gameObject))
                {
                    tally.SkippedPrefabInstance++;
                    continue;
                }

                string fontPath = label.font != null ? AssetDatabase.GetAssetPath(label.font) : null;

                if (fontPath == null || !fontToRole.TryGetValue(fontPath, out string role))
                {
                    tally.SkippedUnknownRole++;
                    continue;
                }

                // Every label gets the font style, whatever writes its text.
                //
                // This is deliberately not limited to labels being localized. A label written to
                // from code still ends up showing translated words - the album's set button is
                // handed "Cute spiders (可爱的蜘蛛)" by CardSetDisplayName - and a counter showing
                // only digits today may show a word tomorrow. The font style event only assigns
                // `font` and `fontSharedMaterial`; it never touches the text, so there is nothing
                // for it to fight over. Leaving it off is what makes CJK render as boxes.
                bool localizeString = !inbound.ContainsKey(label)
                                      && !string.IsNullOrWhiteSpace(label.text)
                                      && !IsFormatString(label.text)
                                      && textToKey.TryGetValue(label.text, out _);

                if (!localizeString && !string.IsNullOrWhiteSpace(label.text))
                    tally.SkippedCodeDriven++;

                string key = localizeString ? textToKey[label.text] : null;

                // The one case where even the font style has to stay off - see FontStyleExclusions.
                bool fontFromCode = inbound.TryGetValue(label, out string reference)
                                    && LocalizationLabelAnalyzer.FontIsCodeDriven(reference);

                if (Wire(label, key, role, fontFromCode))
                    tally.Wired++;
                else
                    tally.AlreadyWired++;
            }
        }

        #endregion

        #region Wiring

        /// <summary>
        /// Adds and points both components. Returns whether anything was added - an already-wired
        /// label has its references refreshed but is not counted as new work.
        /// </summary>
        private static bool Wire(TMP_Text label, string key, string role, bool fontFromCode)
        {
            bool added = false;
            LocalizeStringEvent stringEvent = null;

            // A null key means "font only" - this label's text comes from code, so nothing should
            // be assigned to it from the table. An earlier run that got that call wrong left a
            // component behind, and leaving it would keep overwriting the code's text, so this
            // takes it off again rather than only declining to add one.
            if (key == null)
            {
                added |= RemoveStringEvent(label);
            }
            else
            {
                stringEvent = label.GetComponent<LocalizeStringEvent>();

                if (stringEvent == null)
                {
                    stringEvent = label.gameObject.AddComponent<LocalizeStringEvent>();
                    added = true;
                }

                stringEvent.StringReference.TableReference = LocalizationFontRoles.StringsTableName;
                stringEvent.StringReference.TableEntryReference = key;

                if (stringEvent.OnUpdateString.GetPersistentEventCount() == 0)
                {
                    UnityAction<string> setter = TextSetter(label);

                    if (setter != null)
                        UnityEventTools.AddPersistentListener(stringEvent.OnUpdateString, setter);
                    else
                        Debug.LogError($"{LogPrefix} No text setter on '{label.name}'.", label);
                }
            }

            // A label whose font code picks must not be handed one by the table.
            if (fontFromCode)
            {
                added |= RemoveFontStyleEvent(label);
                Persist(stringEvent);
                return added;
            }

            var fontEvent = label.GetComponent<LocalizeTMPFontStyleEvent>();

            if (fontEvent == null)
            {
                fontEvent = label.gameObject.AddComponent<LocalizeTMPFontStyleEvent>();
                added = true;
            }

            fontEvent.AssetReference.TableReference = LocalizationFontRoles.FontsTableName;
            fontEvent.AssetReference.TableEntryReference = LocalizationFontRoles.Key(ParseRole(role));

            // The component wires this itself in OnValidate, but OnValidate is not guaranteed to
            // have run on a component added to a prefab opened in isolation. Its own guard means
            // doing it here cannot double up.
            if (fontEvent.OnUpdateAsset.GetPersistentEventCount() == 0)
            {
                UnityEventTools.AddPersistentListener(
                    fontEvent.OnUpdateAsset, new UnityAction<TMPFontStyle>(fontEvent.Apply));
            }

            Persist(stringEvent);
            Persist(fontEvent);
            return added;
        }

        /// <summary>
        /// Makes a change to a component stick, whether it sits in a prefab's own hierarchy or on a
        /// nested instance of another prefab.
        ///
        /// This is what the main menu needed. Its eight cards are all instances of one CardButton
        /// prefab whose authored caption is "Settings", and each instance overrides that with its
        /// own word. Wiring gave each instance a key matching its own caption - and then threw the
        /// change away, because marking the label dirty says nothing about a component whose value
        /// differs from its prefab. Unity records that as an override only when asked, so every card
        /// fell back to the prefab's key and the whole menu read "Settings".
        ///
        /// Marking the component rather than the label matters for the same reason: the label is not
        /// what changed.
        /// </summary>
        private static void Persist(Component component)
        {
            if (component == null) return;

            if (PrefabUtility.IsPartOfPrefabInstance(component))
                PrefabUtility.RecordPrefabInstancePropertyModifications(component);

            EditorUtility.SetDirty(component);
        }

        /// <summary>
        /// A delegate for a label's <c>text</c> property setter, for the localize event to call.
        ///
        /// The obvious target would be <c>SetText</c>, but TMP has no <c>SetText(string)</c> - the
        /// nearest is <c>SetText(string, bool syncTextInputBox = true)</c>, and C# does not fill in
        /// optional parameters when converting a method group to a delegate, so it will not bind to
        /// a <see cref="UnityAction{T}"/>. The property setter is what Unity's own inspector wires
        /// when a TMP label is picked by hand, and it serializes as the same <c>set_text</c>
        /// persistent call, so what this produces is indistinguishable from hand-authored wiring.
        ///
        /// Reflection is needed because a property setter has no name in C# to take a method group
        /// from. The delegate's target is the label itself, which is what lets UnityEventTools
        /// serialize the call rather than treating it as a runtime-only listener.
        /// </summary>
        private static UnityAction<string> TextSetter(TMP_Text label)
        {
            MethodInfo setter = typeof(TMP_Text)
                .GetProperty(nameof(TMP_Text.text))?
                .GetSetMethod();

            return setter == null
                ? null
                : (UnityAction<string>)Delegate.CreateDelegate(
                    typeof(UnityAction<string>), label, setter);
        }

        /// <summary>
        /// Takes a <c>LocalizeStringEvent</c> off a label that should not have one.
        ///
        /// Only one this tool could have added is removed. A component inherited from a prefab is
        /// reported instead: removing it would have to be authored as an override on the instance,
        /// and quietly doing that to a prefab-driven label is a bigger decision than this tool
        /// should make on its own.
        /// </summary>
        /// <summary>
        /// Takes a <see cref="LocalizeTMPFontStyleEvent"/> off a label whose font code picks. Same
        /// prefab caveat as <see cref="RemoveStringEvent"/>.
        /// </summary>
        private static bool RemoveFontStyleEvent(TMP_Text label)
        {
            var fontEvent = label.GetComponent<LocalizeTMPFontStyleEvent>();

            if (fontEvent == null) return false;

            if (PrefabUtility.IsPartOfPrefabInstance(fontEvent)
                && !PrefabUtility.IsAddedComponentOverride(fontEvent))
            {
                Debug.LogWarning(
                    $"{LogPrefix} '{label.name}' has a LocalizeTMPFontStyleEvent inherited from its " +
                    "prefab but its font comes from code. Remove it on the prefab.", label);

                return false;
            }

            GameObject.DestroyImmediate(fontEvent, allowDestroyingAssets: true);
            Debug.Log($"{LogPrefix} Removed a LocalizeTMPFontStyleEvent from '{label.name}'.", label);
            return true;
        }

        private static bool RemoveStringEvent(TMP_Text label)
        {
            var stringEvent = label.GetComponent<LocalizeStringEvent>();

            if (stringEvent == null) return false;

            if (PrefabUtility.IsPartOfPrefabInstance(stringEvent)
                && !PrefabUtility.IsAddedComponentOverride(stringEvent))
            {
                Debug.LogWarning(
                    $"{LogPrefix} '{label.name}' has a LocalizeStringEvent inherited from its prefab " +
                    "but its text comes from code. Remove it on the prefab.", label);

                return false;
            }

            GameObject.DestroyImmediate(stringEvent, allowDestroyingAssets: true);
            Debug.Log($"{LogPrefix} Removed a stale LocalizeStringEvent from '{label.name}'.", label);
            return true;
        }

        /// <summary>
        /// Whether a string carries a format placeholder, and therefore must not be assigned to a
        /// label by a <c>LocalizeStringEvent</c>.
        ///
        /// The component writes its string verbatim; it cannot fill in an argument. So a label whose
        /// words are a template is filled in by code by definition, and wiring it guarantees the
        /// wrong result - the main menu showed a literal "Cards collected {0}/{1}" on the Album card
        /// because a localize component wrote the template over the line the view had computed.
        ///
        /// A stronger signal than looking for a component that references the label: the two
        /// sub-labels that broke are objects added to the scene by hand, and whether some component
        /// happens to hold a reference to one is a question about how the scene was assembled. A
        /// brace in the text is a fact about the text.
        /// </summary>
        private static bool IsFormatString(string text) => FormatPlaceholder.IsMatch(text);

        private static readonly Regex FormatPlaceholder = new(@"\{\d+(:[^\}]*)?\}", RegexOptions.Compiled);

        private static FontRole ParseRole(string role) =>
            (FontRole)Enum.Parse(typeof(FontRole), role);

        #endregion

        private static void Report(Tally tally)
        {
            var report = new StringBuilder();
            report.AppendLine($"{LogPrefix} done\n");
            report.AppendLine($"  labels wired:                    {tally.Wired}");
            report.AppendLine($"  already wired:                   {tally.AlreadyWired}");
            report.AppendLine($"  font only (text comes from code): {tally.SkippedCodeDriven}");
            report.AppendLine($"  skipped, prefab instance:        {tally.SkippedPrefabInstance}");
            report.AppendLine($"  skipped, font has no role:       {tally.SkippedUnknownRole}");
            report.AppendLine($"\n  assets changed ({tally.Touched.Count}):");

            foreach (string path in tally.Touched)
                report.AppendLine($"    {path}");

            report.AppendLine(
                "\nEnglish should look exactly as before: the English column holds the same words " +
                "the labels already had, and the English font styles name the fonts they already " +
                "used. Check a screen or two, then switch language to see it move.");

            Debug.Log(report.ToString());
        }
    }
}
