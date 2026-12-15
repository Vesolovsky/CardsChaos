namespace Vesolovsky.Core.Services.Settings
{
    /// <summary>
    /// What the settings screen asks when the player wants Mira to round up the cards they cannot
    /// find - a card that slipped through the floor or wedged itself into the furniture would
    /// otherwise leave a collection that can never be finished.
    ///
    /// Bound only where there is a room to search. The menu has none, so it is absent there and
    /// the screen never shows the row.
    /// </summary>
    public interface IMissingCardsHelp
    {
        /// <summary>
        /// Whether the help can be asked for right now: few enough cards are missing for the ones
        /// still lying around to be the lost ones, and the room has somewhere to put them.
        /// </summary>
        bool CanHelp { get; }

        /// <summary>
        /// What the screen asks before the cards are gathered, in English: what Mira will do and
        /// where in this room she leaves them. The screen translates it.
        /// </summary>
        string QuestionText { get; }

        /// <summary>
        /// What the screen says once she has, in English, with {0} for how many cards she found.
        /// The screen translates it.
        /// </summary>
        string FoundText { get; }

        /// <summary>
        /// Gathers every card still lying loose in the room onto the drop spot and returns how many
        /// were moved. Cards in the hand, in a box, standing in a house of cards or mid-levitation are
        /// left alone - none of them is lost.
        /// </summary>
        int GatherLooseCards();
    }
}
