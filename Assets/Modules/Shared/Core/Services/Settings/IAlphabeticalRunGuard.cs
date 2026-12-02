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
    /// The language is global but the runs are not: every save slot has a run of its own, and one
    /// switch reorders the album of all of them at once. So "the run" here means every run the
    /// change could cost - the active slot's, which is given up on the spot, and those of the other
    /// slots, which are held against the new order the next time they are loaded. The screen is told
    /// which of the two it is, because the warning has to say whose achievement is at stake.
    ///
    /// It lives here, beside <see cref="GameSettingsData"/>, because the settings screen is shared
    /// and the album is not: the implementation belongs to the game, and the screen only ever sees
    /// this. Absent - a settings scene with no save behind it - there is no run to protect and the
    /// controls behave as they always did.
    /// </summary>
    public interface IAlphabeticalRunGuard
    {
        /// <summary>
        /// Whether a game has actually been started in the active slot. A save file on its own
        /// proves nothing - one gets written by quitting from the menu - so this asks whether the
        /// room has been captured, a card filed, or a session counted: the one test the game uses
        /// for "started" everywhere, the main menu's Continue and the save slots included.
        ///
        /// With no game there is no run, and the line reporting on it has nothing to say: the
        /// whole section it sits in is taken away rather than left saying something vacuous.
        /// </summary>
        bool IsGameStarted { get; }

        /// <summary>
        /// Whether the game in the active slot can earn the A-to-Z achievement at all. False for a
        /// Discovery game: its album starts with no categories and the player arranges them as they
        /// like, so there is no alphabetical order for a run to follow and the achievement is not
        /// offered there.
        ///
        /// Not the same thing as <see cref="IsIntact"/> being false. A broken run is something the
        /// player had and lost, and is worth telling them; a game that never had one has nothing to
        /// report, so the section is taken away exactly as it is before any game has started.
        ///
        /// It only decides that line. Whether a language change is worth stopping for is
        /// <see cref="IsWorthProtecting"/>'s question, and a Discovery game being played does not
        /// silence it: the other slots' Classic games are reordered by the switch all the same,
        /// so the screen still warns on their behalf. The guard never counts the Discovery game
        /// itself as having anything at stake.
        /// </summary>
        bool IsApplicable { get; }

        /// <summary>
        /// Whether there is a run anywhere worth warning about: still unbroken, and with something
        /// already filed - in the active slot's Classic game, or in any other slot's. An untouched
        /// album has nothing to lose, a broken run has nothing left, and a Discovery game never had
        /// one.
        /// </summary>
        bool IsWorthProtecting { get; }

        /// <summary>
        /// Whether every run worth protecting would survive switching to this language, with the
        /// translate-set-names setting as it currently stands - the active slot's and every other
        /// slot's alike.
        /// </summary>
        bool SurvivesLanguage(string localeCode);

        /// <summary>
        /// Whether every run worth protecting would survive the translate-set-names setting taking
        /// this value, with the language as it currently stands - the active slot's and every
        /// other slot's alike.
        /// </summary>
        bool SurvivesTranslateNames(bool translateNames);

        /// <summary>
        /// The other-slots half of <see cref="SurvivesLanguage"/> on its own: false when switching
        /// to this language would cost a save other than the active one its run. For choosing the
        /// warning's wording - "this save" when only the game being played is at stake, "some of
        /// your saves" as soon as another one is.
        /// </summary>
        bool OtherSavesSurviveLanguage(string localeCode);

        /// <summary>
        /// The other-slots half of <see cref="SurvivesTranslateNames"/> on its own, for the same
        /// choice of wording as <see cref="OtherSavesSurviveLanguage"/>.
        /// </summary>
        bool OtherSavesSurviveTranslateNames(bool translateNames);

        /// <summary>
        /// Whether the active slot's run is still unbroken, for the line on the General tab that
        /// tells the player where they stand. Unlike <see cref="IsWorthProtecting"/> this is true of
        /// an untouched album too - it has not been spoiled, it simply has not started - and it is
        /// only ever about the game being played: the line says "this save".
        /// </summary>
        bool IsIntact { get; }
    }
}
