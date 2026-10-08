using System;
using System.Collections.Generic;
using CardsChaos.Cards;
using CardsChaos.Cards.Album;
using UniRx;
using Vesolovsky.Core.UISystem;
using Vesolovsky.Game.Views.Album;

namespace Vesolovsky.Game.Views
{
    public interface ICardAlbumViewModel : IViewModel, IAlbumMoves
    {
        /// <summary>
        /// Whether the album has the room. While it is true the player cannot walk, turn the
        /// camera, or pick anything up off the floor.
        /// </summary>
        IReadOnlyReactiveProperty<bool> IsOpen { get; }

        /// <summary>Raised with the id of the set whose page just changed.</summary>
        event Action<string> AlbumChanged;

        /// <summary>
        /// The sets listed down the left-hand side, top to bottom. In a Classic game that is every
        /// set, alphabetically - the endgame set included, for the view to leave out. In a
        /// Discovery game it is only the sets found so far, in the order the player arranged them.
        /// </summary>
        IReadOnlyList<CardSetDefinition> Sets { get; }

        /// <summary>
        /// Whether this is a Discovery game: the category list starts empty, fills as the album is
        /// opened with cards in hand, and is the player's to arrange. False until the save has
        /// loaded, and always false where no set list service is bound.
        /// </summary>
        bool IsDiscovery { get; }

        /// <summary>How many categories are on the list - the "3" of the "3/50" counter.</summary>
        int DiscoveredCount { get; }

        /// <summary>How many categories there are to find - the "50" of the counter.</summary>
        int TotalCount { get; }

        /// <summary>
        /// Whether the player may move categories about the list. A Discovery game's list only -
        /// and in the menu's display case as well, where nothing else can be changed: the order is
        /// not a card, and arranging it from the menu is as harmless as from the room.
        /// </summary>
        bool CanReorderSets { get; }

        /// <summary>
        /// Discovers the set of every card in the hand, adding any not already listed to the bottom
        /// of the list (several at once in alphabetical order among themselves). Returns the sets
        /// that were added, in the order they were added - empty in a Classic game, in the read-only
        /// album, with an empty hand, or when everything in hand was already listed.
        /// </summary>
        IReadOnlyList<CardSetDefinition> DiscoverFromHand();

        /// <summary>
        /// Moves a set to <paramref name="index"/> on the list (clamped) and keeps the move in the
        /// save - marked for the next write in the room, written at once from the menu's display
        /// case, where nothing else is about to write it. False, changing nothing, when the list
        /// cannot be reordered, the set is not on it, or it is already there.
        /// </summary>
        bool MoveSet(string setId, int index);

        /// <summary>
        /// The set with this id, straight from the catalog - whether or not it is on the list. For
        /// naming a card's set, which must not depend on whether the player has found it yet.
        /// </summary>
        CardSetDefinition FindSet(string setId);

        /// <summary>
        /// The endgame set - the one flagged out of the collection, holding the single final card.
        /// Null when the game has no such set.
        /// </summary>
        CardSetDefinition EndgameSet { get; }

        /// <summary>
        /// Whether the player is holding the final card right now. When they open the album holding
        /// it, the album opens straight into its endgame state.
        /// </summary>
        bool HoldsEndgameCard { get; }

        /// <summary>
        /// The album as a display case: cards can be looked at and turned over, never moved. What
        /// the main menu's album is, and what the album falls back to wherever the room's half of
        /// it - the hand, the card factory - is not present to make a move with.
        /// </summary>
        bool IsReadOnly { get; }

        /// <summary>The final card as filed, or <see cref="CardRef.None"/> while it is still out there.</summary>
        CardRef EndgameCard { get; }

        /// <summary>
        /// Whether the final card has been filed - the game finished. The read-only album opens on
        /// the closing spread when it has.
        /// </summary>
        bool IsEndgameCardFiled { get; }

        /// <summary>The hand the pile is a view of.</summary>
        CardHand Hand { get; }

        ICardAlbum Album { get; }

        CardArtworkResolver Artwork { get; }

        void Open();

        void Close();

        /// <summary>
        /// Whether the player has ever turned a card over in the close-up. False means the close-up
        /// still names the key on every card it opens; the first flip turns this true for good and
        /// the nudge is never seen again. Persisted, so it survives the session.
        /// </summary>
        bool HasFlippedCard { get; }

        /// <summary>
        /// Records that a card has just been turned over. Idempotent, and it only touches the save
        /// the first time - every flip after that finds the flag already set.
        /// </summary>
        void MarkCardFlipped();

        /// <summary>The X of a set button's "X / Y".</summary>
        int CountFiled(string setId);

        /// <summary>
        /// Whether a set's button down the left-hand side should breathe, because the player is
        /// holding a card the set still wants - a card already filed does not count, or a hand
        /// carrying duplicates would leave half the list breathing at pages with nothing to do on
        /// them. Off entirely until the "Set sense" upgrade is bought, and always off where there
        /// is no hand to read - the menu's display-case album. Cheap to ask for every set whenever
        /// the hand changes.
        /// </summary>
        bool ShouldPulseSet(string setId);
    }
}
