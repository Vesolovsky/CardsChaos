namespace Vesolovsky.Game.Services.Save
{
    /// <summary>
    /// How the game in a save slot is played. Chosen once, when the slot's game is started, and
    /// never changed after that.
    ///
    /// Stored by value. <see cref="Classic"/> has to stay zero: every save written before modes
    /// existed has no such field, and Newtonsoft reads a missing field as zero - so every player
    /// who already has a game keeps playing exactly the game they had. New modes go on the end.
    /// </summary>
    public enum GameMode
    {
        /// <summary>Every category listed from the start, alphabetically. The game as it shipped.</summary>
        Classic = 0,

        /// <summary>
        /// The album starts with no categories. A category appears the first time the album is
        /// opened with one of its cards in hand, and the player arranges the list however they like.
        /// </summary>
        Discovery = 1,
    }
}
