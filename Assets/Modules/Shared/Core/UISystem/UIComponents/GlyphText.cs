using TMPro;

namespace Vesolovsky.Core.UISystem.UIComponents
{
    /// <summary>
    /// Writes a line that may carry an inline button glyph.
    ///
    /// A glyph is a rich-text tag, so the label has to be parsing rich text for it to draw at all -
    /// and plenty of labels in this game have it switched off, which is a perfectly reasonable
    /// thing to author for a line that was only ever going to be words. Switching it on across the
    /// project by hand would be error-prone and would quietly change how any label that happens to
    /// contain an angle bracket reads.
    ///
    /// So it is switched on here, and only for a line that actually contains a glyph. A sprite tag
    /// is unambiguous - nothing writes one by accident and nobody wants one shown as text - which
    /// makes it a safe thing to key off. A line of plain words is written exactly as before and the
    /// label keeps whatever setting it was authored with.
    /// </summary>
    public static class GlyphText
    {
        private const string SpriteTag = "<sprite";

        public static void Write(TMP_Text target, string value)
        {
            if (target == null)
                return;

            string line = value ?? string.Empty;

            if (!target.richText && line.Contains(SpriteTag))
                target.richText = true;

            target.SetText(line);
        }

        /// <summary>Whether a line carries a glyph, for a label that writes its own text.</summary>
        public static bool CarriesGlyph(string value) =>
            !string.IsNullOrEmpty(value) && value.Contains(SpriteTag);
    }
}
