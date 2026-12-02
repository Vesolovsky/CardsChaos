namespace Vesolovsky.Game.Views.MainMenu
{
    /// <summary>
    /// Which entry a menu card is. The cards are authored by hand in the prefab, so this - not
    /// their order or their name - is what the view binds behaviour to; moving a card along the
    /// fan or renaming its object changes nothing.
    /// </summary>
    public enum MainMenuAction
    {
        None = 0,

        /// <summary>
        /// Picks the last-played slot back up. Only present once a game has actually been started
        /// in it.
        /// </summary>
        Continue,

        /// <summary>
        /// Opens the save-slot popup to start a fresh game: pick a slot, then a mode. Asks before
        /// overwriting a slot that holds a game.
        /// </summary>
        NewGame,

        Settings,

        /// <summary>The album as a display case - every filed card, nothing movable.</summary>
        Album,

        Credits,

        Discord,

        Quit,

        /// <summary>
        /// Opens the feedback form in the Steam overlay, or the browser without one. New entries go
        /// on the end: the cards store this by value, so inserting one in the middle would hand
        /// every card after it somebody else's job.
        /// </summary>
        Feedback,

        /// <summary>
        /// Opens the save-slot popup to pick up any slot that holds a game, not only the last one
        /// played - which is all Continue offers. Shown under exactly the same rule as Continue.
        /// Sits right after Continue in the fan, but here at the end, for the reason above.
        /// </summary>
        LoadGame,
    }
}
