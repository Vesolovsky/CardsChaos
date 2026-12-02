using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using TMPro;
using UnityEditor;
using UnityEditor.Localization;
using UnityEngine;
using UnityEngine.Localization;
using UnityEngine.TextCore.LowLevel;
using Vesolovsky.Core.Localization;

namespace Vesolovsky.Game.Localization.Editor
{
    /// <summary>
    /// Builds the font half of localization: a TMP font asset per CJK face, a
    /// <see cref="TMPFontStyle"/> per role and language, and the fonts table wiring that lets a
    /// label ask for "body text" and get the right face for whatever language is loaded.
    ///
    /// Run the three menu items in order. Step 1 only reads and reports, so it is safe to click at
    /// any time and is the right way to check what the project currently believes.
    ///
    /// Why this exists as a tool rather than as hand-edited assets: a TMP font asset cannot be
    /// written as YAML. Its face metrics are read out of the font file by the font engine at
    /// creation time, and its atlas texture and material live inside the asset as sub-objects. Only
    /// the editor can make one. The table wiring is here too because
    /// <see cref="AssetTableCollection.AddAssetToTable"/> also registers the asset with Addressables
    /// and puts it in the right group - doing that by hand is how entries end up loading as null in
    /// a build and nowhere else.
    ///
    /// The generated fonts are Dynamic, not Static. A static atlas is baked once from a fixed
    /// character list, and the day someone writes a line containing a character the list missed, the
    /// glyph renders as a blank box until a human remembers to regenerate the atlas. Dynamic mode
    /// rasterises a missing glyph on demand at runtime, so new text simply works. The cost is that
    /// the source font file ships in the build.
    /// </summary>
    public static class LocalizationFontSetup
    {
        private const string LogPrefix = "[Localization Fonts]";

        private const string MenuRoot = "Tools/Localization/";

        // What TMP itself uses when it creates a font asset from a font file, and what the existing
        // Montserrat asset in this project was made with. Matching them keeps the new faces
        // rendering with the same stroke weight and edge softness as the ones already on screen.
        private const int SamplingPointSize = 90;
        private const int AtlasPadding = 9;

        #region Step 1 - report

        /// <summary>
        /// Prints what the font side of localization currently looks like without changing
        /// anything: which source fonts are present, which TMP assets exist, and whether every
        /// role/language pair the game needs can actually be resolved.
        /// </summary>
        [MenuItem(MenuRoot + "1 - Report Font Setup", false, 1)]
        public static void ReportFontSetup()
        {
            var report = new StringBuilder();
            report.AppendLine($"{LogPrefix} Current state\n");

            report.AppendLine("Source fonts to generate assets for:");
            foreach ((string sourcePath, int atlasSize, bool disableFauxBold) in LocalizationFontRoles.FontsToGenerate)
            {
                bool sourceExists = AssetDatabase.LoadAssetAtPath<Font>(sourcePath) != null;
                string generatedPath = GeneratedFontAssetPath(sourcePath);
                bool generated = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(generatedPath) != null;

                report.AppendLine(
                    $"  {(sourceExists ? "found" : "MISSING")}  {Path.GetFileName(sourcePath)}" +
                    $"  ->  {(generated ? $"asset exists ({atlasSize}px atlas)" : "asset NOT generated yet")}");
            }

            report.AppendLine("\nRole / language matrix:");
            foreach (FontRole role in System.Enum.GetValues(typeof(FontRole)))
            {
                report.Append($"  {LocalizationFontRoles.Key(role),-26}");

                foreach (string code in LocalizationFontRoles.LocaleCodes)
                {
                    string path = LocalizationFontRoles.RoleFonts[role][code];
                    bool present = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(path) != null;
                    report.Append($"  {code}:{(present ? "ok" : "MISSING")}");
                }

                report.AppendLine();
            }

            AssetTableCollection fonts =
                LocalizationEditorSettings.GetAssetTableCollection(LocalizationFontRoles.FontsTableName);

            if (fonts == null)
            {
                report.AppendLine($"\nFonts table '{LocalizationFontRoles.FontsTableName}' NOT FOUND.");
            }
            else
            {
                var keys = fonts.SharedData.Entries.Select(e => e.Key).ToList();
                report.AppendLine($"\nFonts table keys ({keys.Count}): {string.Join(", ", keys)}");
                report.AppendLine($"Fonts table locales: " +
                                  string.Join(", ", fonts.Tables.Select(t => t.asset?.LocaleIdentifier.Code ?? "?")));
            }

            report.AppendLine("\nProject locales: " +
                              string.Join(", ", LocalizationEditorSettings.GetLocales().Select(l => l.Identifier.Code)));

            Debug.Log(report.ToString());
        }

        #endregion

        #region Step 2 - generate font assets

        /// <summary>
        /// Creates a Dynamic TMP font asset beside each CJK source font that does not have one, and
        /// re-asserts the settings that matter on the ones that do.
        ///
        /// An existing asset is never regenerated, only corrected in place. Regenerating would mint
        /// a new object, and the font styles built in step 3 hold these by GUID - so re-running this
        /// is a repair, not a rebuild. The English faces are not in the list at all: every prefab in
        /// the game points at them, and they are already correct.
        /// </summary>
        [MenuItem(MenuRoot + "2 - Generate CJK Font Assets", false, 2)]
        public static void GenerateFontAssets()
        {
            int created = 0;
            int corrected = 0;
            int unchanged = 0;

            // Deliberately not wrapped in StartAssetEditing/StopAssetEditing. The atlas texture and
            // material are added to the font asset as sub-objects, and AddObjectToAsset is unreliable
            // while asset importing is paused. Eight assets is not worth the risk.
            foreach ((string sourcePath, int atlasSize, bool disableFauxBold) in LocalizationFontRoles.FontsToGenerate)
            {
                string generatedPath = GeneratedFontAssetPath(sourcePath);
                var existing = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(generatedPath);

                if (existing == null)
                {
                    if (CreateDynamicFontAsset(sourcePath, generatedPath, atlasSize, disableFauxBold))
                        created++;

                    continue;
                }

                if (EnforceDynamicSettings(existing, disableFauxBold))
                    corrected++;
                else
                    unchanged++;
            }

            int fallbacks = ApplyFallbacks();

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            Debug.Log(
                $"{LogPrefix} Generated {created} font asset(s), corrected {corrected}, " +
                $"{unchanged} already correct, {fallbacks} fallback list(s) set.");
        }

        /// <summary>
        /// Points each font at its fallbacks, so a label can show a script its own face lacks.
        ///
        /// Set wholesale rather than merged: the list here is the whole intent, and a fallback added
        /// by hand that this does not know about would silently come back on the next run, which is
        /// worse than it plainly not being there. See <see cref="LocalizationFontRoles.FontFallbacks"/>
        /// for why any of this is needed at all.
        /// </summary>
        private static int ApplyFallbacks()
        {
            int applied = 0;

            foreach (KeyValuePair<string, string[]> pair in LocalizationFontRoles.FontFallbacks)
            {
                var font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(pair.Key);

                if (font == null)
                {
                    Debug.LogWarning($"{LogPrefix} No font asset at '{pair.Key}' to give fallbacks to.");
                    continue;
                }

                var list = new List<TMP_FontAsset>();

                foreach (string path in pair.Value)
                {
                    var fallback = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(path);

                    if (fallback == null)
                    {
                        Debug.LogWarning(
                            $"{LogPrefix} '{font.name}' wants a fallback at '{path}', which is not " +
                            "generated yet.");

                        continue;
                    }

                    list.Add(fallback);
                }

                font.fallbackFontAssetTable = list;
                EditorUtility.SetDirty(font);
                applied++;
            }

            return applied;
        }

        /// <summary>
        /// Brings an existing font asset in line with what a generated one should look like, and
        /// reports whether anything actually had to change.
        ///
        /// Split out from creation so the two paths cannot drift, and so a settings change here can
        /// be rolled out over assets that already exist by re-running step 2 rather than deleting
        /// and rebuilding them.
        /// </summary>
        private static bool EnforceDynamicSettings(TMP_FontAsset fontAsset, bool disableFauxBold)
        {
            var serialized = new SerializedObject(fontAsset);
            bool changed = false;

            // Dynamic, and asserted on existing assets rather than only on new ones. AlexBrush and
            // Embolism Spark were authored Static with about ninety glyphs baked in - fine while the
            // game was English, useless the moment a language needs a character outside that atlas,
            // because Static mode will not rasterise one. Switching to Dynamic keeps every baked
            // glyph exactly as it is and only adds the missing ones on demand, so English renders
            // from the same atlas it always did.
            changed |= SetEnum(serialized, "m_AtlasPopulationMode", (int)AtlasPopulationMode.Dynamic);
            changed |= SetBool(serialized, "m_ClearDynamicDataOnBuild", true);
            changed |= SetBool(serialized, "m_IsMultiAtlasTexturesEnabled", true);

            // Switching the mode is not enough on its own. Dynamic rasterises missing glyphs out of
            // the font file, so it needs a live reference to one - and an asset authored Static has
            // that field empty, because a baked atlas never needed it. Left null, the mode says
            // "draw what is missing" and there is nothing to draw it from: the Polish letters in
            // the letters font came out in some other face entirely.
            changed |= SetSourceFontFile(serialized);

            if (changed)
                serialized.ApplyModifiedPropertiesWithoutUndo();

            changed |= ClearBakedAtlas(fontAsset);

            // Only the CJK faces. A Latin font has room for synthetic weight, and Montserrat-Black
            // is generated for Polish display text where <b> should still do something.
            if (disableFauxBold)
                changed |= DisableFauxBold(fontAsset);

            if (changed)
            {
                EditorUtility.SetDirty(fontAsset);
                Debug.Log($"{LogPrefix} Corrected settings on '{fontAsset.name}'.", fontAsset);
            }

            return changed;
        }

        /// <summary>
        /// Turns off synthetic bold on a CJK face.
        ///
        /// TMP fakes bold when it meets a &lt;b&gt; tag and the font has no bold weight of its own:
        /// it thickens the glyph outward by <c>boldStyle</c>. On Latin letters that passes for
        /// emphasis. On a CJK glyph - a dozen strokes inside the space one Latin letter gets to
        /// itself - the thickening closes the gaps between strokes and the character turns into a
        /// blot, which is what "the bold Chinese font looks wrong" turns out to be.
        ///
        /// Zeroed rather than left to the translations to avoid, because a &lt;b&gt; is going to
        /// survive into some future line and this makes it harmless when it does. The weight lives
        /// in two places - on the asset and on its material - and both have to agree or the shader
        /// keeps thickening what the asset says not to.
        /// </summary>
        private static bool DisableFauxBold(TMP_FontAsset fontAsset)
        {
            bool changed = false;

            if (!Mathf.Approximately(fontAsset.boldStyle, 0f))
            {
                fontAsset.boldStyle = 0f;
                changed = true;
            }

            Material material = fontAsset.material;

            if (material != null && material.HasProperty(ShaderUtilities.ID_WeightBold)
                && !Mathf.Approximately(material.GetFloat(ShaderUtilities.ID_WeightBold), 0f))
            {
                material.SetFloat(ShaderUtilities.ID_WeightBold, 0f);
                EditorUtility.SetDirty(material);
                changed = true;
            }

            return changed;
        }

        /// <summary>
        /// Sets a serialized bool, returning whether it needed setting. Reaches fields TMP keeps
        /// internal - see <see cref="CreateDynamicFontAsset"/> - and tolerates a field that is not
        /// there, so a TMP upgrade that renames one produces a warning rather than an exception.
        /// </summary>
        /// <summary>
        /// Rebuilds an atlas that cannot be written to, so a now-Dynamic asset can actually grow.
        ///
        /// The last piece of the retrofit, and the one that hides best. A Static bake produces a
        /// texture meant only for the GPU to sample, so it is imported non-readable - and TMP
        /// rasterises a new glyph by writing pixels into the atlas from the CPU. Everything else
        /// about the asset can be right, Dynamic and with a source font and plenty of free space,
        /// and not one glyph will ever be added. The symptom is silent: the glyph count simply never
        /// moves off the number the bake left behind, and the missing letters arrive from some other
        /// face.
        ///
        /// Readability is therefore the whole test. Free space is not - that was the first guess
        /// here and it was wrong; the atlas had eighty-three free rectangles, the largest 908x94.
        ///
        /// <c>ClearFontAssetData</c> is what fixes it, because on the way through it makes the
        /// texture readable. Emptying the glyphs costs nothing: Dynamic draws every one of them from
        /// the font file again as it is asked for. The asset keeps its GUID, so every prefab
        /// pointing at it is untouched.
        ///
        /// Self-limiting: once the texture is readable this declines to run, so an atlas TMP built
        /// itself is never thrown away.
        /// </summary>
        private static bool ClearBakedAtlas(TMP_FontAsset fontAsset)
        {
            Texture2D atlas = fontAsset.atlasTexture;

            // A readable atlas is one TMP can write into, which is the whole question. Everything
            // else about the asset can be right - Dynamic, source font set, room to spare - and it
            // still cannot draw a new glyph if the texture will not take one.
            if (atlas == null || atlas.isReadable) return false;

            fontAsset.ClearFontAssetData();

            Debug.Log(
                $"{LogPrefix} Cleared the baked atlas on '{fontAsset.name}' so it can grow. Its " +
                "glyphs are drawn from the font file again as they are needed.", fontAsset);

            return true;
        }

        /// <summary>
        /// Fills in the runtime reference to the font file, taking it from the GUID the asset
        /// already records. Returns whether it needed filling.
        ///
        /// TMP keeps two references to the source font: one for the editor, which a Static asset
        /// has, and one the runtime uses, which it does not. Only the second one lets Dynamic mode
        /// rasterise.
        /// </summary>
        private static bool SetSourceFontFile(SerializedObject serialized)
        {
            SerializedProperty file = serialized.FindProperty("m_SourceFontFile");
            SerializedProperty guid = serialized.FindProperty("m_SourceFontFileGUID");

            if (file == null || file.objectReferenceValue != null) return false;

            // The editor reference first - it is the same object and needs no lookup. The GUID is
            // the way back when even that is missing, which is the state a very old asset is in.
            var font = serialized.FindProperty("m_SourceFontFile_EditorRef")?.objectReferenceValue as Font;

            if (font == null && guid != null && !string.IsNullOrEmpty(guid.stringValue))
                font = AssetDatabase.LoadAssetAtPath<Font>(AssetDatabase.GUIDToAssetPath(guid.stringValue));

            if (font == null)
            {
                Debug.LogWarning(
                    $"{LogPrefix} '{serialized.targetObject.name}' is Dynamic but its source font " +
                    "cannot be found, so missing glyphs cannot be drawn. Re-assign the font file on " +
                    "the asset.");

                return false;
            }

            file.objectReferenceValue = font;
            return true;
        }

        /// <summary>
        /// Sets a serialized enum by its integer value, returning whether it needed setting. Same
        /// reach-the-private-field trick as <see cref="SetBool"/>.
        /// </summary>
        private static bool SetEnum(SerializedObject serialized, string fieldName, int value)
        {
            SerializedProperty property = serialized.FindProperty(fieldName);

            if (property == null)
            {
                Debug.LogWarning(
                    $"{LogPrefix} '{serialized.targetObject.name}' has no {fieldName} field - TMP may " +
                    "have renamed it. Check the setting by hand in the font asset inspector.");
                return false;
            }

            if (property.intValue == value) return false;

            property.intValue = value;
            return true;
        }

        private static bool SetBool(SerializedObject serialized, string fieldName, bool value)
        {
            SerializedProperty property = serialized.FindProperty(fieldName);

            if (property == null)
            {
                Debug.LogWarning(
                    $"{LogPrefix} '{serialized.targetObject.name}' has no {fieldName} field - TMP may " +
                    "have renamed it. Check the setting by hand in the font asset inspector.");
                return false;
            }

            if (property.boolValue == value) return false;

            property.boolValue = value;
            return true;
        }

        /// <summary>
        /// Creates one Dynamic font asset, matching how the English faces in this project were made
        /// but with a CJK-sized atlas.
        ///
        /// TMP's own creation menu builds the asset field by field, but it can do that because it
        /// lives inside the package's editor assembly and can reach internals - the source font GUID
        /// and the glyph rect lists are not public. From out here the public factory is the only
        /// door, and it does the same work.
        ///
        /// Two things still need doing afterwards. The factory picks the Mobile SDF shader, while
        /// every existing font in this project uses the full Distance Field one, and a CJK label
        /// sitting beside an English label should not be running a different shader. And the atlas
        /// texture and material come back as loose objects that have to be folded into the asset
        /// file, or they vanish on the next reload.
        /// </summary>
        private static bool CreateDynamicFontAsset(
            string sourcePath, string assetPath, int atlasSize, bool disableFauxBold)
        {
            var sourceFont = AssetDatabase.LoadAssetAtPath<Font>(sourcePath);

            if (sourceFont == null)
            {
                Debug.LogError($"{LogPrefix} No font file at '{sourcePath}'.");
                return false;
            }

            // Dynamic mode rasterises glyphs from the font file at runtime, which it can only do if
            // the importer kept the font data. Unity defaults this on, but a font imported with it
            // off fails inside the factory with a warning that does not obviously point here.
            EnsureFontDataIncluded(sourcePath);

            TMP_FontAsset fontAsset = TMP_FontAsset.CreateFontAsset(
                sourceFont,
                SamplingPointSize,
                AtlasPadding,
                GlyphRenderMode.SDFAA,
                atlasSize,
                atlasSize,
                AtlasPopulationMode.Dynamic,
                enableMultiAtlasSupport: true);

            if (fontAsset == null)
            {
                Debug.LogError(
                    $"{LogPrefix} TMP could not build a font asset from '{sourceFont.name}'.", sourceFont);
                return false;
            }

            string assetName = Path.GetFileNameWithoutExtension(assetPath);
            fontAsset.name = assetName;
            AssetDatabase.CreateAsset(fontAsset, assetPath);

            // Glyphs rasterised while working in the editor get written into the asset file, which
            // turns every session's stray preview into a committed diff. Clearing them at build time
            // keeps the asset the small, empty shell it should be in version control.
            //
            // TMP exposes that as an internal property, so it goes through the serialized field like
            // the rest - see EnforceDynamicSettings, which is also what repairs assets built before
            // this line existed.
            EnforceDynamicSettings(fontAsset, disableFauxBold);

            Material material = fontAsset.material;
            Shader distanceField = Shader.Find("TextMeshPro/Distance Field");

            // Shader properties carry across an assignment by name, and the mobile and full SDF
            // shaders share the ones the factory set, so nothing needs re-applying.
            if (distanceField != null && material.shader != distanceField)
                material.shader = distanceField;

            Texture2D atlasTexture = fontAsset.atlasTextures[0];
            atlasTexture.name = assetName + " Atlas";
            material.name = atlasTexture.name + " Material";

            AssetDatabase.AddObjectToAsset(atlasTexture, fontAsset);
            AssetDatabase.AddObjectToAsset(material, fontAsset);

            // Purely descriptive - it is what the font asset inspector shows under "Generation
            // Settings". The internal constructor is out of reach, but the fields are public.
            fontAsset.creationSettings = new FontAssetCreationSettings
            {
                sourceFontFileName = string.Empty,
                sourceFontFileGUID = AssetDatabase.AssetPathToGUID(sourcePath),
                pointSize = fontAsset.faceInfo.pointSize,
                pointSizeSamplingMode = 1,
                padding = AtlasPadding,
                packingMode = 0,
                atlasWidth = atlasSize,
                atlasHeight = atlasSize,
                characterSetSelectionMode = 7,
                characterSequence = string.Empty,
                referencedFontAssetGUID = string.Empty,
                referencedTextAssetGUID = string.Empty,
                renderMode = (int)GlyphRenderMode.SDFAA,
                includeFontFeatures = false,
            };

            EditorUtility.SetDirty(fontAsset);
            return true;
        }

        private static void EnsureFontDataIncluded(string sourcePath)
        {
            if (AssetImporter.GetAtPath(sourcePath) is not TrueTypeFontImporter importer) return;
            if (importer.includeFontData) return;

            importer.includeFontData = true;
            importer.SaveAndReimport();
        }

        #endregion

        #region Step 3 - build styles and wire the table

        /// <summary>
        /// Creates or refreshes one <see cref="TMPFontStyle"/> per role and language, then points
        /// the fonts table at them.
        ///
        /// Safe to re-run: an existing style asset is updated in place rather than replaced, so the
        /// GUID a prefab or table entry already holds stays valid.
        /// </summary>
        [MenuItem(MenuRoot + "3 - Build Font Styles And Wire Table", false, 3)]
        public static void BuildFontStylesAndWireTable()
        {
            AssetTableCollection fonts =
                LocalizationEditorSettings.GetAssetTableCollection(LocalizationFontRoles.FontsTableName);

            if (fonts == null)
            {
                Debug.LogError(
                    $"{LogPrefix} No asset table collection named '{LocalizationFontRoles.FontsTableName}'.");
                return;
            }

            var missing = new List<string>();
            int wired = 0;

            foreach (FontRole role in System.Enum.GetValues(typeof(FontRole)))
            {
                string key = LocalizationFontRoles.Key(role);

                if (!fonts.SharedData.Contains(key))
                    fonts.SharedData.AddKey(key);

                foreach (string code in LocalizationFontRoles.LocaleCodes)
                {
                    string fontPath = LocalizationFontRoles.RoleFonts[role][code];
                    var font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(fontPath);

                    if (font == null)
                    {
                        missing.Add($"{key} / {code} -> {fontPath}");
                        continue;
                    }

                    TMPFontStyle style = CreateOrUpdateStyle(role, code, font);
                    fonts.AddAssetToTable(new LocaleIdentifier(code), key, style);
                    wired++;
                }
            }

            EditorUtility.SetDirty(fonts.SharedData);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            if (missing.Count > 0)
            {
                Debug.LogError(
                    $"{LogPrefix} {missing.Count} role/language pair(s) could not be wired - run step 2 " +
                    $"first if the font assets are not generated yet:\n  {string.Join("\n  ", missing)}");
            }

            Debug.Log($"{LogPrefix} Wired {wired} role/language pair(s) into '{LocalizationFontRoles.FontsTableName}'.");
        }

        /// <summary>
        /// One style asset per role and language, holding the font and the material preset that go
        /// together. The material is the font asset's own default - the survey of the project found
        /// every label using exactly that, so naming it here reproduces what is already on screen.
        /// </summary>
        private static TMPFontStyle CreateOrUpdateStyle(FontRole role, string localeCode, TMP_FontAsset font)
        {
            string folder = $"{LocalizationFontRoles.FontStylesRoot}/{localeCode}";

            // AssetDatabase.CreateFolder rather than Directory.CreateDirectory: the database learns
            // about the folder immediately, so the CreateAsset below lands in it. Creating it on
            // disk would need a Refresh, and refreshing in the middle of a run that is creating
            // assets is asking for trouble.
            if (!AssetDatabase.IsValidFolder(folder))
                AssetDatabase.CreateFolder(LocalizationFontRoles.FontStylesRoot, localeCode);

            string path = $"{folder}/{localeCode}_{role}.asset";
            var style = AssetDatabase.LoadAssetAtPath<TMPFontStyle>(path);

            if (style == null)
            {
                style = ScriptableObject.CreateInstance<TMPFontStyle>();
                AssetDatabase.CreateAsset(style, path);
            }

            // The fields are private with read-only properties, which is right for runtime code -
            // a style is authored data, not something the game mutates. SerializedObject is the
            // editor's way in.
            var serialized = new SerializedObject(style);
            serialized.FindProperty("font").objectReferenceValue = font;
            serialized.FindProperty("fontMaterialPreset").objectReferenceValue = font.material;
            serialized.ApplyModifiedPropertiesWithoutUndo();

            EditorUtility.SetDirty(style);
            return style;
        }

        #endregion

        private static string GeneratedFontAssetPath(string sourceFontPath)
        {
            string folder = Path.GetDirectoryName(sourceFontPath)!.Replace('\\', '/');
            return $"{folder}/{Path.GetFileNameWithoutExtension(sourceFontPath)} SDF.asset";
        }
    }
}
