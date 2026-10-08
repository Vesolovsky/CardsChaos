using System;
using System.Collections.Generic;
using CardsChaos.Cards;

namespace Vesolovsky.Game.Services.Upgrades
{
    /// <summary>
    /// Decides the order the album lists its sets in - always alphabetical, but alphabetical in the
    /// language the player is reading.
    ///
    /// While set names show in English the order is the English one. Switch the names to the
    /// player's language and the order follows them, so the list is still A to Z for whoever is
    /// looking at it - which is the whole point of listing it alphabetically. A player reading
    /// Polish should not have to know that "Ciężarówki przyszłości" files under E.
    /// </summary>
    public interface IAlbumSetOrder
    {
        /// <summary>The order the album is listing right now.</summary>
        IReadOnlyList<CardSetDefinition> GetOrderedSets();

        /// <summary>
        /// The order the album <em>would</em> list under another language or another setting,
        /// changing nothing. For asking "would this switch cost the player their A-to-Z run?"
        /// before making it.
        /// </summary>
        IReadOnlyList<CardSetDefinition> PreviewOrderedSets(string localeCode, bool translateNames);

        /// <summary>
        /// Which order <see cref="GetOrderedSets"/> is, named by the language it is alphabetical
        /// in: the interface language's code while set names are translated, English's while they
        /// are not - that pair is all the order is decided by. Same key, same order.
        ///
        /// For remembering in a save which order its A-to-Z run was last held against, so a run
        /// is judged again only when the order it is filed under has actually moved - not every
        /// time its game is loaded.
        /// </summary>
        string CurrentOrderKey { get; }

        /// <summary>
        /// The key of the order <see cref="PreviewOrderedSets"/> would list for the same
        /// arguments, changing nothing.
        /// </summary>
        string PreviewOrderKey(string localeCode, bool translateNames);

        /// <summary>
        /// The order has changed: the language moved, or the translate-set-names setting did.
        /// Anything holding the order - the album's own list, the A-to-Z watch - has to re-read it.
        /// </summary>
        event Action Changed;
    }
}
