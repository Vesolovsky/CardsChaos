using TMPro;
using UnityEngine.Localization.Settings;


namespace Vesolovsky.Core.Localization
{
    /// <summary>
    /// Runtime access to the fonts table, for the places that pick a font in code rather than
    /// through a <see cref="LocalizeTMPFontStyleEvent"/> on the label.
    ///
    /// There is one such place and it matters: a letter is drawn in its author's handwriting, chosen
    /// per author rather than per label, so the component that follows the language never gets a
    /// say. AlexBrush has no CJK glyphs at all, so a translated letter in Japanese would come out as
    /// a page of boxes - the translation is there, the shapes are not.
    ///
    /// The role keys are spelled here rather than shared with the editor's
    /// <c>LocalizationFontRoles</c>, which lives in an editor-only assembly the game cannot
    /// reference. They have to agree; the fonts table is what would complain, by answering with
    /// nothing.
    /// </summary>
    public static class LocalizedFonts
    {
        // Kept as a forwarding name so call sites read as fonts-table access.
        public const string FontsTableName = LocalizationTables.Fonts;

        public const string HandwritingKey = "ID_Font_Handwriting";

        /// <summary>
        /// Whether the game is showing a language whose script the authored fonts cannot draw.
        ///
        /// Asked rather than assumed: English keeps its authored handwriting, which is the whole
        /// character of the letters, and only a language that needs different shapes gives it up.
        /// </summary>
        public static bool NeedsLocalizedFont =>
            LocalizationSettings.HasSettings
            && LocalizationSettings.SelectedLocale != null
            && LocalizationSettings.SelectedLocale.Identifier.Code != "en";

        /// <summary>
        /// The handwriting face for the current language, or <see langword="null"/> in English and
        /// whenever the table has nothing - in which case the caller keeps whatever it had.
        /// </summary>
        public static TMP_FontAsset Handwriting()
        {
            if (!NeedsLocalizedFont) return null;

            TMPFontStyle style = LocalizationSettings.AssetDatabase
                ?.GetLocalizedAsset<TMPFontStyle>(FontsTableName, HandwritingKey);

            return style != null ? style.Font : null;
        }
    }
}
