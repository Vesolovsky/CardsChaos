using System.Collections.Generic;
using System.Threading;
using CardsChaos.Cards;
using UnityEngine.Localization.Settings;
using Vesolovsky.Core.Services.Save;
using Vesolovsky.Core.Services.Settings;
using Vesolovsky.Game.Services.Save;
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
    ///
    /// The run being played is read live, off the watch. The other save slots' runs are read off
    /// their files (<see cref="OtherSlotAlphabeticalRuns"/>), because the language is global and a
    /// switch made here reorders their albums just as surely as this one's.
    /// </summary>
    public class AlphabeticalRunGuard : IAlphabeticalRunGuard
    {
        private readonly IAlphabeticalRun _run;
        private readonly IAlbumSetOrder _setOrder;
        private readonly ISaveService<GameSave> _saveService;
        private readonly IGameSettingsService _gameSettings;
        private readonly OtherSlotAlphabeticalRuns _otherSlots;

        [Inject]
        public AlphabeticalRunGuard(
            IAlphabeticalRun run,
            IAlbumSetOrder setOrder,
            ISaveService<GameSave> saveService,
            [InjectOptional] IGameSettingsService gameSettings,
            [InjectOptional] ISaveSlots saveSlots)
        {
            _run = run;
            _setOrder = setOrder;
            _saveService = saveService;
            _gameSettings = gameSettings;
            _otherSlots = new OtherSlotAlphabeticalRuns(saveSlots, saveService);

            // Asked for here rather than in an Initialize: this is bound as the screen's interface
            // alone, so nothing would call one - and it is built when the settings screen is first
            // opened, which is the moment the answer starts to matter. Usually the menu's guard has
            // already had the slots read for this same active slot, and this finds them waiting.
            //
            // Only once the save is in, though, as in the menu: before that the active slot is not
            // yet the one boot loads, and a read would be of the wrong slots. A game reached through
            // the menu always has it in by now, so this asks at once; a game scene entered straight
            // from the editor can be set up first, and then this asks the moment the save lands.
            // No token: nothing disposes this, and the wait only ever lasts until boot has loaded
            // the save, which it always does.
            _otherSlots.RequestReadWhenLoaded(CancellationToken.None).Forget();
        }

        // In a game there is, by definition, a game.
        public bool IsGameStarted => true;

        /// <summary>
        /// Read off the save rather than the watch: the watch already reports a Discovery game's
        /// run as broken, but a broken run is a thing to report, and this is the question of
        /// whether there is one to report at all.
        /// </summary>
        public bool IsApplicable
        {
            get
            {
                GameSave save = _saveService?.CurrentSave;
                return save == null || save.Mode == GameMode.Classic;
            }
        }

        public bool IsIntact => _run.IsIntact;

        public bool IsWorthProtecting =>
            ActiveIsWorthProtecting
            || _otherSlots.AnyAtStake(_setOrder.CurrentOrderKey, _setOrder.GetOrderedSets());

        public bool SurvivesLanguage(string localeCode) =>
            Survives(LanguageKey(localeCode), PreviewLanguage(localeCode));

        public bool SurvivesTranslateNames(bool translateNames) =>
            Survives(TranslateNamesKey(translateNames), PreviewTranslateNames(translateNames));

        public bool OtherSavesSurviveLanguage(string localeCode) =>
            OtherSavesSurvive(LanguageKey(localeCode), PreviewLanguage(localeCode));

        public bool OtherSavesSurviveTranslateNames(bool translateNames) =>
            OtherSavesSurvive(TranslateNamesKey(translateNames), PreviewTranslateNames(translateNames));

        /// <summary>
        /// Never true of a Discovery game: it has no run of its own to lose - the watch reads it
        /// as broken, and this does not even ask. The other slots' Classic games are still
        /// counted, through <see cref="OtherSlotAlphabeticalRuns"/>.
        /// </summary>
        private bool ActiveIsWorthProtecting =>
            IsApplicable && _run.IsIntact && _run.HasFiledAnything;

        /// <summary>
        /// Whether this game's run comes through the album moving to the order
        /// <paramref name="key"/> - asked exactly the way the watch will judge it when the order
        /// moves (see <see cref="AlphabeticalRunRule.IsJudgedOnReorder"/>), so the warning and the
        /// outcome cannot disagree.
        /// </summary>
        private bool ActiveSurvivesReorderTo(string key, IReadOnlyList<CardSetDefinition> order)
        {
            GameSave save = _saveService?.CurrentSave;
            string heldAgainst = save == null ? null : save.AlphabeticalRunOrder;

            return !AlphabeticalRunRule.IsJudgedOnReorder(heldAgainst, key)
                   || _run.SurvivesOrder(order);
        }

        private bool TranslateNames =>
            _gameSettings?.Current != null && _gameSettings.Current.TranslateCardSetNames;

        private static string CurrentLocaleCode =>
            LocalizationSettings.SelectedLocale?.Identifier.Code ?? AlbumSetOrderTable.SourceLocaleCode;

        private IReadOnlyList<CardSetDefinition> PreviewLanguage(string localeCode) =>
            _setOrder.PreviewOrderedSets(localeCode, TranslateNames);

        private IReadOnlyList<CardSetDefinition> PreviewTranslateNames(bool translateNames) =>
            _setOrder.PreviewOrderedSets(CurrentLocaleCode, translateNames);

        private string LanguageKey(string localeCode) =>
            _setOrder.PreviewOrderKey(localeCode, TranslateNames);

        private string TranslateNamesKey(bool translateNames) =>
            _setOrder.PreviewOrderKey(CurrentLocaleCode, translateNames);

        /// <summary>
        /// Whether no run worth protecting - this game's or another slot's - would be lost to the
        /// order <paramref name="key"/>. This game's only counts when it is worth protecting: asked
        /// of a broken run the rule can say no, and that "no" must not set off a warning that is
        /// really about another slot. A Discovery game being played is left out the same way,
        /// while the other slots' Classic games are still asked about.
        /// </summary>
        private bool Survives(string key, IReadOnlyList<CardSetDefinition> order)
        {
            if (ActiveIsWorthProtecting && !ActiveSurvivesReorderTo(key, order))
                return false;

            return OtherSavesSurvive(key, order);
        }

        private bool OtherSavesSurvive(string key, IReadOnlyList<CardSetDefinition> order) =>
            _otherSlots.AllSurvive(_setOrder.CurrentOrderKey, _setOrder.GetOrderedSets(), key, order);
    }
}
