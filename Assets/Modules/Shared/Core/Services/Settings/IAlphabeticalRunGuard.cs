namespace Vesolovsky.Core.Services.Settings
{
    /// <summary>
    /// What the settings screen needs to know about the album's A-to-Z run before it changes the
    /// interface language or the translate-set-names setting.
    ///
    /// The album lists its sets alphabetically in whatever language the player is reading them in,
    /// so both of those controls can reorder the album - and a run that has already filed some sets
    /// in one order may not be a legal beginning of another. The run is given up automatically
    /// wherever the reorder happens; this exists only so the screen can warn the player first,
    /// which needs answering *before* the change rather than after.
    ///
    /// It lives here, beside <see cref="GameSettingsData"/>, because the settings screen is shared
    /// and the album is not: the implementation belongs to the game, and the screen only ever sees
    /// this. Absent - in the main menu, or a settings scene with no save behind it - there is no
    /// run to protect and the controls behave as they always did.
    /// </summary>
    public interface IAlphabeticalRunGuard
    {
        /// <summary>
        /// Whether a game has actually been started. A save file on its own proves nothing - one
        /// gets written by quitting from the menu - so this asks whether the room has been
        /// captured, a card filed, or a session counted, the same test the main menu uses to
        /// decide whether to offer Continue.
        ///
        /// With no game there is no run, and the line reporting on it has nothing to say: the
        /// whole section it sits in is taken away rather than left saying something vacuous.
        /// </summary>
        bool IsGameStarted { get; }

        /// <summary>
        /// Whether there is a run worth warning about: still unbroken, and with something already
        /// filed. An untouched album has nothing to lose, and a broken run has nothing left.
        /// </summary>
        bool IsWorthProtecting { get; }

        /// <summary>
        /// Whether the run would survive switching to this language, with the translate-set-names
        /// setting as it currently stands.
        /// </summary>
        bool SurvivesLanguage(string localeCode);

        /// <summary>
        /// Whether the run would survive the translate-set-names setting taking this value, with
        /// the language as it currently stands.
        /// </summary>
        bool SurvivesTranslateNames(bool translateNames);

        /// <summary>
        /// Whether the run is still unbroken, for the line on the General tab that tells the player
        /// where they stand. Unlike <see cref="IsWorthProtecting"/> this is true of an untouched
        /// album too - it has not been spoiled, it simply has not started.
        /// </summary>
        bool IsIntact { get; }
    }
}
