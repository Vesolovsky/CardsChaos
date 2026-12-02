using System;
using System.Collections.Generic;
using CardsChaos.Cards;

namespace Vesolovsky.Game.Services.Upgrades
{
    /// <summary>
    /// The sets the album's category list shows, top to bottom - which, since game modes, is no
    /// longer always "every set, alphabetically".
    ///
    /// In a <see cref="Vesolovsky.Game.Services.Save.GameMode.Classic"/> game this is exactly
    /// <see cref="IAlbumSetOrder"/>, passed straight through, so a Classic album behaves as it did
    /// before modes existed. In a <see cref="Vesolovsky.Game.Services.Save.GameMode.Discovery"/>
    /// game it is the sets the player has discovered, in the order the player arranged them, kept
    /// in the save.
    ///
    /// Deliberately a separate service rather than a different <see cref="IAlbumSetOrder"/>: that
    /// order is what the A-to-Z achievement is measured against, and a list the player can drag
    /// about must never be mistaken for it.
    ///
    /// Bound per scene, next to <see cref="IAlbumSetOrder"/>, in the gameplay scene and the menu.
    /// Reads the save lazily, because the save may still be loading when the scene is built.
    /// </summary>
    public interface IAlbumSetList
    {
        /// <summary>
        /// Whether the loaded game is a Discovery game. False until the save has loaded.
        /// </summary>
        bool IsDiscovery { get; }

        /// <summary>
        /// The sets the list shows, top to bottom. Classic: <see cref="IAlbumSetOrder.GetOrderedSets"/>
        /// unchanged - the endgame set included, as before, for the view to leave out. Discovery:
        /// the discovered sets only, in the player's order; never the endgame set. Do not modify.
        /// </summary>
        IReadOnlyList<CardSetDefinition> Sets { get; }

        /// <summary>
        /// How many sets that count toward the collection are on the list: every one of them in
        /// Classic, the ones found so far in Discovery. The "3" of the "3/50" counter.
        /// </summary>
        int DiscoveredCount { get; }

        /// <summary>Every set that counts toward the collection. The "50" of the counter.</summary>
        int TotalCount { get; }

        /// <summary>
        /// <see cref="Sets"/> has to be read again for a reason other than
        /// <see cref="Discover"/> or <see cref="Move"/>, whose callers already know what they did.
        /// In Classic that is <see cref="IAlbumSetOrder.Changed"/> (the language, or the
        /// translate-set-names setting). A Discovery list belongs to the player and no setting
        /// reorders it.
        /// </summary>
        event Action Changed;

        /// <summary>
        /// Discovery only - returns an empty list in Classic. Adds every set among
        /// <paramref name="setIds"/> that is not on the list yet to the bottom of it, in
        /// alphabetical order among themselves; ignores unknown ids and sets that do not count
        /// toward the collection; marks the save dirty when anything was added. Returns the sets
        /// added, in the order they were added.
        /// </summary>
        IReadOnlyList<CardSetDefinition> Discover(IEnumerable<string> setIds);

        /// <summary>
        /// Discovery only. Moves a set on the list to <paramref name="newIndex"/> (clamped to the
        /// list) and marks the save dirty. False, changing nothing, in Classic, for a set that is
        /// not on the list, or when the set is already there.
        /// </summary>
        bool Move(string setId, int newIndex);
    }
}
