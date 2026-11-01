namespace Vesolovsky.Game.Services.Save
{
    /// <summary>
    /// Questions about a <see cref="GameSave"/> that more than one place has to answer the same way.
    ///
    /// Kept out of <see cref="GameSave"/> itself on purpose: a public get-only property there would
    /// be written into the save file by Newtonsoft, and a method here costs nothing to keep out.
    /// </summary>
    public static class GameSaveFacts
    {
        /// <summary>
        /// Whether a game has actually been started in this save. A save file on its own proves
        /// nothing - quitting from the main menu writes one - so this asks whether the room has been
        /// captured, a card filed, or a session counted. Any one of the three is enough, so a save
        /// from before the stats block existed still counts.
        ///
        /// This is what "occupied" means for a save slot, what decides whether Continue and
        /// Load Game are offered, and what the A-to-Z guard asks before it has a run to talk about.
        /// One test, so those can never disagree.
        /// </summary>
        public static bool IsStarted(this GameSave save)
        {
            if (save == null)
                return false;

            // A game that has gone on to another level is started, even before that level's room
            // has been saved once.
            return GameLevels.Of(save) != GameLevels.First
                   || (save.Levels != null && save.Levels.Count > 0)
                   || save.World != null
                   || (save.Album != null && save.Album.Count > 0)
                   || (save.PlayerStats != null && save.PlayerStats.SessionsPlayed > 0);
        }
    }
}
