namespace Vesolovsky.Core.Localization
{
    /// <summary>
    /// The names of the localization tables, in the one place both the core helpers and the game
    /// can read them.
    ///
    /// They live here rather than beside the game's other constants because the helpers that need
    /// them - <see cref="LocalizedText"/> and <see cref="LocalizedFonts"/> - are core, and a core
    /// type reaching up into the game for a string would put the dependency the wrong way round.
    /// </summary>
    public static class LocalizationTables
    {
        public const string Strings = "StringsLocalizationTable";

        public const string Fonts = "FontsTable";
    }
}
