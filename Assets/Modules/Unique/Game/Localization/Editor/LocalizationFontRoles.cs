using System.Collections.Generic;

namespace Vesolovsky.Game.Localization.Editor
{
    /// <summary>
    /// The font roles CardsChaos actually has, and which font plays each one in each language.
    ///
    /// This replaces the taxonomy inherited from the previous project - Regular / Outlined /
    /// BlueOutline / YellowOutline / RuleOutline - which described material presets that do not
    /// exist here. A survey of every TMP_Text in the game found each font used with exactly one
    /// material, its own default, so there is nothing for an "outline" key to point at. What the
    /// game does have is six jobs a font is hired for, listed in <see cref="FontRole"/>.
    ///
    /// A role is the unit the UI is wired against: a label says "I am body text" by carrying the
    /// <see cref="Key"/> of the Body role, and the fonts table answers with whatever font that
    /// language uses for body text. Adding a language is filling a column here; it never touches
    /// a prefab.
    /// </summary>
    public enum FontRole
    {
        /// <summary>Ordinary interface text - the overwhelming majority of labels (111 of them).</summary>
        Body,

        /// <summary>Headers and titles, the loud display face (28 labels).</summary>
        Display,

        /// <summary>Letters and the endgame certificate - handwriting, not a typeface (11 labels).</summary>
        Handwriting,

        /// <summary>Body text with more weight behind it (4 labels).</summary>
        BodySemiBold,

        /// <summary>Body text at full weight (1 label).</summary>
        BodyBold,

        /// <summary>Slanted body text (1 label). CJK has no italic tradition, so it falls back to Body there.</summary>
        BodyItalic,
    }

    /// <summary>
    /// The role-to-font mapping, one row per role and one column per language, plus the paths the
    /// setup tool reads and writes. Kept as plain data away from the tool logic so that adding a
    /// language or swapping a face is editing a table rather than reading code.
    /// </summary>
    public static class LocalizationFontRoles
    {
        /// <summary>The key a role carries in the fonts table. Stable - prefabs are wired to these.</summary>
        public static string Key(FontRole role) => "ID_Font_" + role;

        public const string FontsTableName = "FontsTable";

        public const string StringsTableName = "StringsLocalizationTable";

        private const string FontsRoot = "Assets/Modules/Shared/Game/CommonUI/Fonts";

        /// <summary>Where the generated <c>TMPFontStyle</c> assets are written, one folder per language.</summary>
        public const string FontStylesRoot = "Assets/Modules/Unique/Game/Localization/FontStyles";

        /// <summary>
        /// The languages this game ships. English is the source language and its fonts are the ones
        /// already on the prefabs, so wiring English must be a no-op by construction - see the
        /// English column below, which names exactly the existing assets.
        ///
        /// Polish is a shipping language as well as the one the author can proof-read, so its fonts
        /// are chosen with the same care as the CJK ones. It is the language that needed a font
        /// discovery - see the Display and Handwriting rows, and the note on Static atlases above.
        ///
        /// German, French and Spanish were added last and cost no new fonts at all: every face the
        /// game already ships was checked against their alphabets, and Montserrat, Patrick Hand and
        /// Alex Brush each cover all three completely. Only the Display row moves - see below.
        /// </summary>
        /// <remarks>
        /// Italian, Dutch, Turkish and both Portuguese variants were added last and, like German,
        /// French and Spanish, cost no new fonts: Montserrat, Patrick Hand and Alex Brush were each
        /// checked against their alphabets and cover them completely, Turkish dotless i and the
        /// Portuguese tilde vowels included.
        ///
        /// Russian is the first Latin-alphabet-free language that is not CJK. Montserrat carries
        /// the whole Cyrillic range, so the body of the interface is free; the two hand-lettered
        /// roles are not, and take Caveat and Marck Script - see the rows below.
        ///
        /// Portuguese ships as two locales rather than one. Steam lists them separately and the two
        /// audiences do not read each other's wording as native, so they are separate columns in
        /// the CSV and separate tables here, never a copy of one another.
        /// </remarks>
        public static readonly string[] LocaleCodes =
        {
            "en", "ja", "zh", "pl", "de", "fr", "es",
            "it", "nl", "tr", "pt-PT", "pt-BR", "ru",
        };

        /// <summary>
        /// Source font files that need a TMP font asset generated for them. The English faces
        /// already have theirs - generated long ago and referenced by every prefab - so they are
        /// deliberately absent: regenerating them would hand the prefabs a new GUID and change how
        /// English renders, which is the one thing this work must not do.
        ///
        /// The atlas is sized per script. Latin fits comfortably in 1024; a CJK page pulls hundreds
        /// of dense glyphs, so 2048 keeps the count of atlas textures - and therefore draw calls -
        /// down.
        ///
        /// <c>DisableFauxBold</c> is only for the CJK faces. TMP thickens a glyph outward when it
        /// meets a &lt;b&gt; on a font with no bold weight, which on a dense CJK character closes the
        /// gaps between strokes and turns it into a blot. Latin has the room, so the Latin faces here
        /// keep their synthetic bold like every other one in the project.
        /// </summary>
        public static readonly (string SourceFont, int AtlasSize, bool DisableFauxBold)[] FontsToGenerate =
        {
            ($"{FontsRoot}/NotoSansJP/NotoSansJP-Regular.otf", 2048, true),
            ($"{FontsRoot}/NotoSansJP/NotoSansJP-Bold.otf", 2048, true),
            ($"{FontsRoot}/NotoSansJP/NotoSansJP-Black.otf", 2048, true),
            ($"{FontsRoot}/NotoSansSC/NotoSansSC-Regular.otf", 2048, true),
            ($"{FontsRoot}/NotoSansSC/NotoSansSC-Bold.otf", 2048, true),
            ($"{FontsRoot}/NotoSansSC/NotoSansSC-Black.otf", 2048, true),
            ($"{FontsRoot}/KleeOne/KleeOne-Regular.ttf", 2048, true),
            ($"{FontsRoot}/MaShanZheng/MaShanZheng-Regular.ttf", 2048, true),

            // Polish needs its own display face. Embolism Spark has no Polish letters at all -
            // checked against the font's own character map, which is missing eight of the nine -
            // and being hand-lettered in Fontself with 103 glyphs, no fuller build of it exists.
            // Patrick Hand is the nearest thing on Google Fonts: upright hand-printed, same stroke
            // weight, same casual voice, and complete Polish including capitals.
            ($"{FontsRoot}/PatrickHand/PatrickHand-Regular.ttf", 1024, false),

            // Russian's two hand-lettered roles. Patrick Hand and Alex Brush have no Cyrillic at
            // all - checked against their character maps - so Russian is the one language that
            // needed new faces, and these two were picked to sit in the same seats: Caveat is
            // upright hand-printing like Patrick Hand, Marck Script is a calligraphic hand like
            // Alex Brush. Both cover Latin as well, which matters because names printed on the
            // cards stay Latin inside Russian sentences.
            ($"{FontsRoot}/Caveat/Caveat-Regular.ttf", 1024, false),
            ($"{FontsRoot}/MarckScript/MarckScript-Regular.ttf", 1024, false),

            // These two already have assets; they are listed so the tool corrects them rather than
            // creates them. Both were authored Static with ~95 glyphs baked in, which is why
            // swapping in a fuller AlexBrush on its own would have achieved nothing: Static mode
            // cannot rasterise a character that is not already in the atlas. Switching them to
            // Dynamic leaves every baked glyph in place and adds the missing ones on demand - so
            // English renders from the same atlas, and a character nobody baked stops being a box.
            ($"{FontsRoot}/AlexBrushRegular/AlexBrush-Regular.ttf", 1024, false),
            ($"{FontsRoot}/EmbolismSpark/Embolism Spark.ttf", 1024, false),
        };

        /// <summary>
        /// Fallback faces, for the one place where a label has to show several scripts at once.
        ///
        /// The language dropdown lists every language in its own words - English, polski, 日本語,
        /// 简体中文 - so whichever font the interface is currently using has to draw all four. In
        /// Polish it is Montserrat, which has no CJK at all, and the two Japanese and Chinese
        /// entries came out as empty boxes. A player who cannot read the current language is
        /// exactly the person who needs that list, so it is the one control that must never do
        /// this.
        ///
        /// TMP falls through to these only for characters the main face does not have, so English
        /// and Polish still render from Montserrat exactly as before. The fallbacks are Dynamic and
        /// start empty, so the cost is the handful of glyphs actually drawn.
        /// </summary>
        public static readonly Dictionary<string, string[]> FontFallbacks = new()
        {
            [$"{FontsRoot}/Montserrat/Montserrat-Regular SDF.asset"] = new[]
            {
                $"{FontsRoot}/NotoSansJP/NotoSansJP-Regular SDF.asset",
                $"{FontsRoot}/NotoSansSC/NotoSansSC-Regular SDF.asset",
            },

            // Each CJK face covers its own script and Latin, but not reliably the other's, so they
            // point at each other for the two entries neither can draw alone.
            [$"{FontsRoot}/NotoSansJP/NotoSansJP-Regular SDF.asset"] = new[]
            {
                $"{FontsRoot}/NotoSansSC/NotoSansSC-Regular SDF.asset",
            },
            [$"{FontsRoot}/NotoSansSC/NotoSansSC-Regular SDF.asset"] = new[]
            {
                $"{FontsRoot}/NotoSansJP/NotoSansJP-Regular SDF.asset",
            },
        };

        /// <summary>
        /// Which font asset plays each role in each language.
        ///
        /// The English column names the assets the prefabs already point at, so switching a label to
        /// the localized font style leaves it rendering exactly as before. The Japanese and Chinese
        /// columns are separate families on purpose: Han characters take different shapes in the two
        /// scripts and a Japanese player reads Chinese glyph forms as wrong.
        ///
        /// Two roles have no CJK equivalent and borrow deliberately. BodyBold takes the same Bold
        /// face as BodySemiBold, because CJK families do not ship the intermediate weight. BodyItalic
        /// takes plain Regular, because slanting CJK is not a thing typography does - TMP's faux
        /// italic on a dense glyph is a smear.
        /// </summary>
        public static readonly Dictionary<FontRole, Dictionary<string, string>> RoleFonts = new()
        {
            [FontRole.Body] = new()
            {
                ["en"] = $"{FontsRoot}/Montserrat/Montserrat-Regular SDF.asset",
                ["ja"] = $"{FontsRoot}/NotoSansJP/NotoSansJP-Regular SDF.asset",
                ["zh"] = $"{FontsRoot}/NotoSansSC/NotoSansSC-Regular SDF.asset",
                ["pl"] = $"{FontsRoot}/Montserrat/Montserrat-Regular SDF.asset",

                // Montserrat carries all three: checked against each font's own character map,
                // it has every German, French and Spanish letter in every weight, guillemets and
                // the oe ligature included. So these columns are the English asset itself, which
                // makes the body of the interface render identically in five languages.
                ["de"] = $"{FontsRoot}/Montserrat/Montserrat-Regular SDF.asset",
                ["fr"] = $"{FontsRoot}/Montserrat/Montserrat-Regular SDF.asset",
                ["es"] = $"{FontsRoot}/Montserrat/Montserrat-Regular SDF.asset",
                ["it"] = $"{FontsRoot}/Montserrat/Montserrat-Regular SDF.asset",
                ["nl"] = $"{FontsRoot}/Montserrat/Montserrat-Regular SDF.asset",
                ["tr"] = $"{FontsRoot}/Montserrat/Montserrat-Regular SDF.asset",
                ["pt-PT"] = $"{FontsRoot}/Montserrat/Montserrat-Regular SDF.asset",
                ["pt-BR"] = $"{FontsRoot}/Montserrat/Montserrat-Regular SDF.asset",

                // Russian rides the same asset: Montserrat's character map holds the full Cyrillic
                // block in every weight, so the body of the interface is one font in eleven
                // languages.
                ["ru"] = $"{FontsRoot}/Montserrat/Montserrat-Regular SDF.asset",
            },
            // English keeps its heavy display face. Japanese and Chinese deliberately do not get a
            // heavy one: a CJK glyph packs a dozen strokes into the same square a Latin letter has
            // to itself, and at Black weight those strokes close up the counters and the character
            // reads as a blot. The Latin eye reads weight as emphasis; here it reads as mud. Regular
            // is the right display weight for these scripts even though it looks light beside
            // Embolism Spark.
            [FontRole.Display] = new()
            {
                ["en"] = $"{FontsRoot}/EmbolismSpark/Embolism Spark SDF.asset",
                ["ja"] = $"{FontsRoot}/NotoSansJP/NotoSansJP-Regular SDF.asset",
                ["zh"] = $"{FontsRoot}/NotoSansSC/NotoSansSC-Regular SDF.asset",
                ["pl"] = $"{FontsRoot}/PatrickHand/PatrickHand-Regular SDF.asset",

                // The one row where German, French and Spanish cannot keep the English face.
                // Embolism Spark is a 103-glyph hand-lettering and its character map is missing
                // exactly what these three need: no eszett for German, no oe ligature or
                // guillemets for French, and - worst of all - neither inverted question mark nor
                // inverted exclamation mark for Spanish, where they open every question and
                // exclamation there is. Falling back per-character would swap face mid-word, so
                // all three join Polish on Patrick Hand, which covers them completely.
                ["de"] = $"{FontsRoot}/PatrickHand/PatrickHand-Regular SDF.asset",
                ["fr"] = $"{FontsRoot}/PatrickHand/PatrickHand-Regular SDF.asset",
                ["es"] = $"{FontsRoot}/PatrickHand/PatrickHand-Regular SDF.asset",
                ["it"] = $"{FontsRoot}/PatrickHand/PatrickHand-Regular SDF.asset",
                ["nl"] = $"{FontsRoot}/PatrickHand/PatrickHand-Regular SDF.asset",
                ["tr"] = $"{FontsRoot}/PatrickHand/PatrickHand-Regular SDF.asset",
                ["pt-PT"] = $"{FontsRoot}/PatrickHand/PatrickHand-Regular SDF.asset",
                ["pt-BR"] = $"{FontsRoot}/PatrickHand/PatrickHand-Regular SDF.asset",

                // Caveat is Russian's Patrick Hand: upright hand-printing at the same stroke
                // weight and the same casual voice, with the Cyrillic Patrick Hand does not have.
                ["ru"] = $"{FontsRoot}/Caveat/Caveat-Regular SDF.asset",
            },
            [FontRole.Handwriting] = new()
            {
                ["en"] = $"{FontsRoot}/AlexBrushRegular/AlexBrush-Regular SDF.asset",
                ["ja"] = $"{FontsRoot}/KleeOne/KleeOne-Regular SDF.asset",
                ["zh"] = $"{FontsRoot}/MaShanZheng/MaShanZheng-Regular SDF.asset",
                ["pl"] = $"{FontsRoot}/AlexBrushRegular/AlexBrush-Regular SDF.asset",

                // The v1.111 Alex Brush that went in for Polish carries 617 glyphs, which turned
                // out to cover these three as well - so the letters are written in the same hand
                // in five languages, which is the point of a letter having a hand at all.
                ["de"] = $"{FontsRoot}/AlexBrushRegular/AlexBrush-Regular SDF.asset",
                ["fr"] = $"{FontsRoot}/AlexBrushRegular/AlexBrush-Regular SDF.asset",
                ["es"] = $"{FontsRoot}/AlexBrushRegular/AlexBrush-Regular SDF.asset",
                ["it"] = $"{FontsRoot}/AlexBrushRegular/AlexBrush-Regular SDF.asset",
                ["nl"] = $"{FontsRoot}/AlexBrushRegular/AlexBrush-Regular SDF.asset",
                ["tr"] = $"{FontsRoot}/AlexBrushRegular/AlexBrush-Regular SDF.asset",
                ["pt-PT"] = $"{FontsRoot}/AlexBrushRegular/AlexBrush-Regular SDF.asset",
                ["pt-BR"] = $"{FontsRoot}/AlexBrushRegular/AlexBrush-Regular SDF.asset",

                // Marck Script is Russian's Alex Brush - a slanted calligraphic hand with the same
                // ceremony to it, which is what the certificate and the letters are asking for.
                ["ru"] = $"{FontsRoot}/MarckScript/MarckScript-Regular SDF.asset",
            },
            // Both weighted body roles fall back to Regular in Japanese and Chinese, for the reason
            // given on Display. English still gets its SemiBold and Bold, because Latin letters
            // have the room to carry weight.
            [FontRole.BodySemiBold] = new()
            {
                ["en"] = $"{FontsRoot}/Montserrat/Montserrat-SemiBold SDF.asset",
                ["ja"] = $"{FontsRoot}/NotoSansJP/NotoSansJP-Regular SDF.asset",
                ["zh"] = $"{FontsRoot}/NotoSansSC/NotoSansSC-Regular SDF.asset",
                ["pl"] = $"{FontsRoot}/Montserrat/Montserrat-SemiBold SDF.asset",
                ["de"] = $"{FontsRoot}/Montserrat/Montserrat-SemiBold SDF.asset",
                ["fr"] = $"{FontsRoot}/Montserrat/Montserrat-SemiBold SDF.asset",
                ["es"] = $"{FontsRoot}/Montserrat/Montserrat-SemiBold SDF.asset",
                ["it"] = $"{FontsRoot}/Montserrat/Montserrat-SemiBold SDF.asset",
                ["nl"] = $"{FontsRoot}/Montserrat/Montserrat-SemiBold SDF.asset",
                ["tr"] = $"{FontsRoot}/Montserrat/Montserrat-SemiBold SDF.asset",
                ["pt-PT"] = $"{FontsRoot}/Montserrat/Montserrat-SemiBold SDF.asset",
                ["pt-BR"] = $"{FontsRoot}/Montserrat/Montserrat-SemiBold SDF.asset",
                ["ru"] = $"{FontsRoot}/Montserrat/Montserrat-SemiBold SDF.asset",
            },
            [FontRole.BodyBold] = new()
            {
                ["en"] = $"{FontsRoot}/Montserrat/Montserrat-Bold SDF.asset",
                ["ja"] = $"{FontsRoot}/NotoSansJP/NotoSansJP-Regular SDF.asset",
                ["zh"] = $"{FontsRoot}/NotoSansSC/NotoSansSC-Regular SDF.asset",
                ["pl"] = $"{FontsRoot}/Montserrat/Montserrat-Bold SDF.asset",
                ["de"] = $"{FontsRoot}/Montserrat/Montserrat-Bold SDF.asset",
                ["fr"] = $"{FontsRoot}/Montserrat/Montserrat-Bold SDF.asset",
                ["es"] = $"{FontsRoot}/Montserrat/Montserrat-Bold SDF.asset",
                ["it"] = $"{FontsRoot}/Montserrat/Montserrat-Bold SDF.asset",
                ["nl"] = $"{FontsRoot}/Montserrat/Montserrat-Bold SDF.asset",
                ["tr"] = $"{FontsRoot}/Montserrat/Montserrat-Bold SDF.asset",
                ["pt-PT"] = $"{FontsRoot}/Montserrat/Montserrat-Bold SDF.asset",
                ["pt-BR"] = $"{FontsRoot}/Montserrat/Montserrat-Bold SDF.asset",
                ["ru"] = $"{FontsRoot}/Montserrat/Montserrat-Bold SDF.asset",
            },
            [FontRole.BodyItalic] = new()
            {
                ["en"] = $"{FontsRoot}/Montserrat/Montserrat-Italic SDF.asset",
                ["ja"] = $"{FontsRoot}/NotoSansJP/NotoSansJP-Regular SDF.asset",
                ["zh"] = $"{FontsRoot}/NotoSansSC/NotoSansSC-Regular SDF.asset",
                ["pl"] = $"{FontsRoot}/Montserrat/Montserrat-Italic SDF.asset",
                ["de"] = $"{FontsRoot}/Montserrat/Montserrat-Italic SDF.asset",
                ["fr"] = $"{FontsRoot}/Montserrat/Montserrat-Italic SDF.asset",
                ["es"] = $"{FontsRoot}/Montserrat/Montserrat-Italic SDF.asset",
                ["it"] = $"{FontsRoot}/Montserrat/Montserrat-Italic SDF.asset",
                ["nl"] = $"{FontsRoot}/Montserrat/Montserrat-Italic SDF.asset",
                ["tr"] = $"{FontsRoot}/Montserrat/Montserrat-Italic SDF.asset",
                ["pt-PT"] = $"{FontsRoot}/Montserrat/Montserrat-Italic SDF.asset",
                ["pt-BR"] = $"{FontsRoot}/Montserrat/Montserrat-Italic SDF.asset",
                ["ru"] = $"{FontsRoot}/Montserrat/Montserrat-Italic SDF.asset",
            },
        };
    }
}
