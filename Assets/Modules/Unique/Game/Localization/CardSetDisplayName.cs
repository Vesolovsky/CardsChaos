using CardsChaos.Cards;
using UnityEngine.Localization.Settings;
using UnityEngine.Localization.Tables;
using Vesolovsky.Core.Localization;

namespace Vesolovsky.Game.Localization
{
    /// <summary>
    /// How a card set's name is written out for the player - either the English name printed on its
    /// cards, or its translation, depending on a setting the player owns.
    ///
    /// <code>
    /// setting off (default):  Cute spiders
    /// setting on, in zh:      可爱的蜘蛛
    /// setting on, untranslated: Cute spiders
    /// </code>
    ///
    /// English is the default because the set's name is painted into the card artwork, which no
    /// translation reaches: left English, the album and the card in the player's hand agree. The
    /// setting exists because a player who reads no English needs a list they can actually use, and
    /// is willing to give up that agreement to get it.
    ///
    /// This is a display string and nothing else. In particular it is NOT what the album sorts by -
    /// see <see cref="Vesolovsky.Game.Services.Upgrades.AlbumSetOrder"/>, which sorts on
    /// <see cref="CardSetDefinition.SetName"/>, the English name, in every language. That matters
    /// beyond tidiness: the "album filled in alphabetical order" achievement takes its running order
    /// from the album's own, so a sort that shifted with the interface language would silently break
    /// a player's run when they switched languages, and would make "A to Z" mean something different
    /// in Chinese. Keep the sort key and the display string apart.
    /// </summary>
    public static class CardSetDisplayName
    {
        /// <summary>
        /// Table keys are <c>ID_Set_</c> plus the set's id - the id rather than its name, because
        /// the id is the stable thing. A set renamed in English keeps its translations.
        /// </summary>
        public const string KeyPrefix = "ID_Set_";

        /// <summary>The table key holding <paramref name="setId"/>'s translated name.</summary>
        public static string KeyFor(string setId) => KeyPrefix + setId;

        /// <summary>
        /// The set's name as the player should read it.
        ///
        /// <paramref name="translate"/> is the player's own choice, off by default. Off, the set
        /// keeps the English name printed on its cards, so the words in the album and the words in
        /// the player's hand are the same words. On, the album shows the translation instead - the
        /// whole name, not the English with a translation appended, because a list is easier to scan
        /// when every row is one thing.
        ///
        /// Either way an untranslated set falls back to English rather than to nothing, so a
        /// half-finished translation leaves a usable album rather than a column of blanks.
        /// </summary>
        public static string For(CardSetDefinition set, bool translate)
        {
            if (set == null) return string.Empty;

            string english = set.SetName;

            if (!translate) return english;

            string translation = Translation(set.SetId);

            return string.IsNullOrWhiteSpace(translation) ? english : translation;
        }

        /// <summary>
        /// Looks the translation up, and answers with nothing at all rather than complaining when
        /// there is none.
        ///
        /// Deliberately not <c>StringDatabase.GetLocalizedString</c>: that logs an error for a key
        /// it cannot find, and a missing set translation is the normal state of affairs here - every
        /// English entry is empty by design. Going through the table means a missing entry is just
        /// a null.
        ///
        /// The lookup is synchronous, which is safe because the localization settings preload their
        /// tables at startup; if that ever changes this returns empty for a beat rather than
        /// stalling, and the name shows in English until the table arrives.
        /// </summary>
        private static string Translation(string setId)
        {
            if (string.IsNullOrEmpty(setId)) return null;
            if (!LocalizationSettings.HasSettings) return null;

            StringTable table = LocalizationSettings.StringDatabase
                ?.GetTable(LocalizationTables.Strings);

            StringTableEntry entry = table?.GetEntry(KeyFor(setId));

            return entry?.GetLocalizedString();
        }
    }
}
