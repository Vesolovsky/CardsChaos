using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Vesolovsky.Game.Localization.Editor
{
    /// <summary>How a scanned string should be treated.</summary>
    public enum TextDisposition
    {
        /// <summary>Player-facing prose. Gets a key and goes into the string table.</summary>
        Localize,

        /// <summary>A number, a counter or a bare format placeholder - "9999", "10/10", "{0}".</summary>
        Numeric,

        /// <summary>Authoring filler left in a prefab - "Text", "Option A", "Popup title".</summary>
        Placeholder,

        /// <summary>A person's or company's name. Credits do not get translated.</summary>
        ProperName,

        /// <summary>A card set or category name. Handled separately - see the set-name decision.</summary>
        SetName,

        /// <summary>
        /// Player-facing, but conventionally left alone - the controller glyph labels ("RT", "LB",
        /// "Right Stick"). Reported rather than dropped, so the call can be overruled.
        /// </summary>
        Convention,

        /// <summary>
        /// Prose with dummy data baked in - "Cards picked up: 9999". The real line is built in code,
        /// so this needs the code to take a format string from the table before there is anything
        /// worth translating. Held out of the import; listed in the report as work to do.
        /// </summary>
        NeedsFormatString,

        /// <summary>An identifier, action name or path. Not for human eyes.</summary>
        Technical,
    }

    /// <summary>
    /// The judgement calls the text scanner makes, kept apart from the walking of the project so
    /// they can be argued with and corrected without touching the scan.
    ///
    /// Every rule here is a heuristic and every one of them will be wrong about something. That is
    /// why the scanner reports rather than acts: a string classified as anything other than
    /// <see cref="TextDisposition.Localize"/> still appears in the report with its reason attached,
    /// so a wrong call is visible rather than silently swallowed.
    /// </summary>
    public static class LocalizationScanRules
    {
        /// <summary>
        /// Serialized fields whose contents are never shown to a player. Matched case-insensitively
        /// against the field name. These are the ones that survive the namespace filter - ids the
        /// save writes, input action names the glyph system resolves, and asset paths.
        /// </summary>
        private static readonly HashSet<string> TechnicalFields = new(StringComparer.OrdinalIgnoreCase)
        {
            "id", "setId", "cardId", "key", "path", "sourceFolder", "actionName",
            "secondActionName", "thirdActionName", "m_Name", "sceneName", "prefKey", "url",
        };

        /// <summary>
        /// Components whose strings are skipped whole, because the type - not the field name -
        /// is what makes them uninteresting.
        ///
        /// <c>CardIdentity</c> is the one that matters: its <c>displayName</c> sits on all 1500
        /// placed cards and accounted for 2001 of the first scan's 3481 rows. Nothing reads it -
        /// card generation fills it from the artwork's filename, spaces inserted before capitals,
        /// which is why some read "Arctic_ Fox". It is authoring metadata. Note that the field name
        /// alone cannot be blacklisted: <c>displayName</c> on an upgrade definition is exactly the
        /// kind of text that must be translated.
        ///
        /// <c>InputGlyphSettings</c> is handled here too, as <see cref="TextDisposition.Convention"/>.
        /// </summary>
        private static readonly HashSet<string> SkippedComponents = new(StringComparer.Ordinal)
        {
            "CardIdentity",
        };

        /// <summary>Components whose text is player-facing but conventionally untranslated.</summary>
        private static readonly HashSet<string> ConventionComponents = new(StringComparer.Ordinal)
        {
            "InputGlyphSettings",
        };

        /// <summary>
        /// Whether a whole component is skipped, and if so how it is reported. Returns
        /// <see langword="null"/> for a component whose fields should be walked normally.
        /// </summary>
        public static TextDisposition? ClassifyComponent(string componentName)
        {
            if (SkippedComponents.Contains(componentName)) return TextDisposition.Technical;
            if (ConventionComponents.Contains(componentName)) return TextDisposition.Convention;

            return null;
        }

        /// <summary>
        /// Whether a serialized property belongs to Unity rather than to this game.
        ///
        /// Unity names its own serialized fields with an <c>m_</c> prefix and the game's classes
        /// never do - checked across the whole of Assets/Modules. So any path segment starting
        /// <c>m_</c> came from a base class or a built-in struct, and none of it is player text.
        /// This is what removes the 770 rows of <c>Selectable</c> animation trigger names
        /// ("Normal", "Highlighted", "Pressed") that every VButton in the project carries, and the
        /// UnityEvent method names and table GUIDs behind them.
        ///
        /// A segment rather than a prefix check, because a game field can hold a Unity struct:
        /// <c>onClick.m_PersistentCalls...m_MethodName</c> does not start with <c>m_</c> but is
        /// still none of our business. The one <c>m_</c> field that is player text - a TMP label's
        /// <c>m_text</c> - never comes through here; it is read straight off the component.
        /// </summary>
        public static bool IsUnityOwnedField(string propertyPath)
        {
            foreach (string segment in propertyPath.Split('.'))
            {
                if (segment.StartsWith("m_", StringComparison.Ordinal))
                    return true;
            }

            return false;
        }

        /// <summary>
        /// Filler text left behind while laying a prefab out. Compared whole, case-insensitively -
        /// a real label that happens to start with one of these words is not caught.
        /// </summary>
        private static readonly HashSet<string> Placeholders = new(StringComparer.OrdinalIgnoreCase)
        {
            "text", "new text", "option a", "option b", "popup title", "set name", "sample text",
            "label", "title", "description", "lorem ipsum",
        };

        /// <summary>
        /// The credits roll. These are people and companies, and a name is the same in every
        /// language. Matched whole so that a sentence mentioning someone is still caught.
        /// </summary>
        private static readonly HashSet<string> ProperNames = new(StringComparer.OrdinalIgnoreCase)
        {
            "Piotr Wesolowski", "Marta Wesolowska", "Michal Wesolowski", "Aleksandra Durska",
            "Bartosz Sek", "Damian Sek", "Olaf Biedrawa", "Zofia Ulman", "Donat Baracsi",
            "Wladyslaw Myslinski", "Joao Pedro Ferreira", "Kenney", "Bloobees", "Prosie",
            "Sara", "Mira Finch", "FlukierJupiter",
        };

        /// <summary>
        /// A string is a number, a counter or a pure placeholder: digits, separators, percent signs
        /// and format braces, with no prose around them. Catches "9999", "10/10", "99 / 99",
        /// "100%", "0", "{0}", "2000/2000" and "31.31.9999".
        /// </summary>
        private static readonly Regex NumericOnly = new(
            @"^[\s\d\{\}\[\]:/\\\.,%\-\+×x]*$", RegexOptions.Compiled);

        /// <summary>
        /// A web address. Never translated, and one was sitting in a label on the main menu where
        /// the field-name rules could not see it - those catch a field called "url", not a URL that
        /// happens to be a label's text.
        /// </summary>
        private static readonly Regex Url = new(
            @"^\s*(https?://|www\.)\S+\s*$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        /// <summary>
        /// Prose carrying dummy data - "Cards picked up: 9999", "Collection progress: 2000/2000",
        /// "Completion date: 31.31.9999".
        ///
        /// These read as sentences, so they sailed past every other rule, but they are not the text
        /// the player sees: the label is a stand-in showing the widest number that has to fit, and
        /// the real line is built in code by interpolation. Translating one would produce
        /// "拾取的卡牌：9999" - a translated sentence with a fake number welded into it and nowhere
        /// for the real one to go. What these need is for the code to take a format string from the
        /// table instead, which is a code change, not a translation. Held back so the table is not
        /// filled with text that has to be redone.
        ///
        /// Two signals, because designers size these labels two ways. Three or more digits in a row
        /// catches "9999" and "2000/2000"; a run of nines catches "99:99:99" and "99 / 99", where no
        /// single group is long enough. Real UI prose contains neither.
        /// </summary>
        private static readonly Regex DummyData = new(@"\d{3,}|9{2,}", RegexOptions.Compiled);

        /// <summary>
        /// Rich-text tags and format braces, stripped before a string is judged on its prose. A
        /// label reading only "&lt;b&gt;{0}&lt;/b&gt;" carries no words to translate.
        /// </summary>
        private static readonly Regex Markup = new(
            @"<[^>]{1,40}>|\{\d+(:[^\}]*)?\}", RegexOptions.Compiled);

        /// <summary>
        /// Classifies one scanned string. <paramref name="setNames"/> is the set of card set names
        /// read off the catalog, so they can be routed to <see cref="TextDisposition.SetName"/>
        /// wherever they turn up rather than being listed by hand here.
        /// </summary>
        public static TextDisposition Classify(
            string fieldName,
            string value,
            HashSet<string> setNames)
        {
            if (TechnicalFields.Contains(fieldName))
                return TextDisposition.Technical;

            string trimmed = value.Trim();

            if (trimmed.Length == 0)
                return TextDisposition.Placeholder;

            if (Placeholders.Contains(trimmed))
                return TextDisposition.Placeholder;

            if (ProperNames.Contains(trimmed))
                return TextDisposition.ProperName;

            if (setNames.Contains(trimmed))
                return TextDisposition.SetName;

            if (Url.IsMatch(trimmed))
                return TextDisposition.Technical;

            // Before the prose checks below, because these read as perfectly good sentences.
            if (DummyData.IsMatch(trimmed))
                return TextDisposition.NeedsFormatString;

            // A single glyph is a keycap or an icon stand-in ("F", "0"), never a sentence.
            if (trimmed.Length == 1)
                return TextDisposition.Numeric;

            string withoutMarkup = Markup.Replace(trimmed, string.Empty).Trim();

            if (withoutMarkup.Length == 0 || NumericOnly.IsMatch(withoutMarkup))
                return TextDisposition.Numeric;

            // Two or more letters in a row is the floor for "this is words". Rules out "9999m",
            // "1/5" and "+1" while keeping every real label.
            if (!Regex.IsMatch(withoutMarkup, "[A-Za-z]{2}"))
                return TextDisposition.Numeric;

            return TextDisposition.Localize;
        }

        /// <summary>
        /// Builds the table key a string will be filed under: <c>ID_Context_Slug</c>, matching the
        /// shape of the keys already in the table (<c>ID_MainMenu_Play</c>,
        /// <c>ID_PauseView_Resume</c>).
        ///
        /// The slug is the first few words of the English text rather than the field or object name,
        /// because a key is read far more often in the table editor than in code, and
        /// <c>ID_PauseView_AreYouSureYouWantToQuit</c> tells a translator what they are looking at
        /// while <c>ID_PauseView_Label7</c> does not.
        /// </summary>
        public static string BuildKey(string context, string text)
        {
            string cleaned = Markup.Replace(text, " ");
            var slug = new StringBuilder();
            int words = 0;
            bool inWord = false;

            foreach (char c in cleaned)
            {
                if (char.IsLetterOrDigit(c))
                {
                    if (!inWord)
                    {
                        words++;
                        if (words > 6) break;

                        inWord = true;
                        slug.Append(char.ToUpperInvariant(c));
                        continue;
                    }

                    slug.Append(c);
                }
                else
                {
                    inWord = false;
                }
            }

            string body = slug.ToString();

            if (body.Length == 0)
                body = "Text";
            else if (body.Length > 40)
                body = body[..40];

            return $"ID_{Sanitize(context)}_{body}";
        }

        /// <summary>Strips a prefab or scene name down to something usable inside a key.</summary>
        private static string Sanitize(string context) =>
            new(context.Where(char.IsLetterOrDigit).ToArray());
    }
}
