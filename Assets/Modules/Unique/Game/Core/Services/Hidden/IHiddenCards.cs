using CardsChaos.Cards;

namespace Vesolovsky.Game.Services.Hidden
{
    /// <summary>
    /// Whether this game is being played as the hidden-card challenge, and which cards that hides.
    ///
    /// The challenge is an option on the save, chosen once when the game is started and fixed for
    /// its lifetime, exactly like the game mode beside it. With it on, every card lying in the room
    /// shows one cover instead of its own face - the same picture whichever way up it landed - and
    /// stays that way until the player picks it up. Picking it up is the whole of the reveal: the
    /// card turns over on its way to the hand and is known from then on, in the room, in a box, and
    /// across saving and loading.
    ///
    /// Most of the game never needs this interface. A card knows whether its own face is hidden
    /// (<see cref="Card.IsHidden"/>), and the handful of features that would otherwise give the
    /// answer away - the magnet, levitate, the tidying grids - ask the card rather than the mode.
    /// This exists for the two jobs only the mode can do: saying whether the option is on at all,
    /// and deciding which cards it covers.
    /// </summary>
    public interface IHiddenCards
    {
        /// <summary>
        /// Whether the loaded game is being played with hidden cards. False for every game before
        /// the option existed, and for every game started without ticking it.
        /// </summary>
        bool Enabled { get; }

        /// <summary>
        /// Whether this card should be lying in the room with its face hidden right now. False
        /// once the player has held it, false for a card that is not part of the collection, and
        /// false throughout any game not playing the challenge.
        /// </summary>
        bool ShouldHide(Card card);

        /// <summary>
        /// Asks for the room to be re-stated on the next frame. Cheap and coalescing: a load that
        /// marks a hundred cards known raises it a hundred times and costs one pass.
        /// </summary>
        void MarkDirty();
    }
}
