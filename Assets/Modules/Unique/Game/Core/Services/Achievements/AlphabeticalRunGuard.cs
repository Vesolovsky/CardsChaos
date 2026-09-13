using UnityEngine.Localization.Settings;
using Vesolovsky.Core.Services.Settings;
using Vesolovsky.Game.Services.Upgrades;
using Zenject;

namespace Vesolovsky.Game.Services.Achievements
{
    /// <summary>
    /// Answers the settings screen's questions about the A-to-Z run by putting the run and the
    /// album's order side by side: what would the order be under that language or that setting,
    /// and could what is already filed still be the start of it?
    ///
    /// Two pieces rather than one because the two controls move different halves of the same pair -
    /// the dropdown changes the language with the setting standing still, the toggle the other way
    /// round - and the screen should not have to know which half it is holding.
    /// </summary>
    public class AlphabeticalRunGuard : IAlphabeticalRunGuard
    {
        private readonly IAlphabeticalRun _run;
        private readonly IAlbumSetOrder _setOrder;
        private readonly IGameSettingsService _gameSettings;

        [Inject]
        public AlphabeticalRunGuard(
            IAlphabeticalRun run,
            IAlbumSetOrder setOrder,
            [InjectOptional] IGameSettingsService gameSettings)
        {
            _run = run;
            _setOrder = setOrder;
            _gameSettings = gameSettings;
        }

        // In a game there is, by definition, a game.
        public bool IsGameStarted => true;

        public bool IsIntact => _run.IsIntact;

        public bool IsWorthProtecting => _run.IsIntact && _run.HasFiledAnything;

        public bool SurvivesLanguage(string localeCode) =>
            Survives(localeCode, TranslateNames);

        public bool SurvivesTranslateNames(bool translateNames) =>
            Survives(CurrentLocaleCode, translateNames);

        private bool TranslateNames =>
            _gameSettings?.Current != null && _gameSettings.Current.TranslateCardSetNames;

        private static string CurrentLocaleCode =>
            LocalizationSettings.SelectedLocale?.Identifier.Code ?? AlbumSetOrderTable.SourceLocaleCode;

        private bool Survives(string localeCode, bool translateNames) =>
            _run.SurvivesOrder(_setOrder.PreviewOrderedSets(localeCode, translateNames));
    }
}
