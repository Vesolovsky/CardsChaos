using System;
using System.Collections.Generic;
using CardsChaos.Cards;
using UnityEngine.Localization.Settings;
using Vesolovsky.Core.Services.Save;
using Vesolovsky.Core.Services.Settings;
using Vesolovsky.Game.Services.Album;
using Vesolovsky.Game.Services.Save;
using Vesolovsky.Game.Services.Upgrades;
using Zenject;

namespace Vesolovsky.Game.Services.Achievements
{
    /// <summary>
    /// The A-to-Z run as the save file has it, for the main menu - where the settings screen can be
    /// opened, the language changed, and a run lost, with no album and no gameplay services
    /// anywhere in the scene.
    ///
    /// This matters because there is exactly one save. A player who opens Options from the menu and
    /// switches language is reordering the very album their run is being measured against, and
    /// until now nothing here would have noticed: no warning, and no break either - the run would
    /// have stayed "intact" while the order underneath it moved, and the achievement would have
    /// fired on a collection that was never built in that order.
    ///
    /// So this does both halves itself: it answers the screen's questions before the change, and it
    /// gives the run up afterwards, on the same <see cref="IAlbumSetOrder.Changed"/> the in-game
    /// watch listens to. Same rule either side - see <see cref="AlphabeticalRunRule"/>.
    /// </summary>
    public class SavedAlphabeticalRunGuard : IAlphabeticalRunGuard, IInitializable, IDisposable
    {
        private readonly ISaveService<GameSave> _saveService;
        private readonly IAlbumSetOrder _setOrder;
        private readonly IGameSettingsService _gameSettings;
        private readonly ISaveCoordinator _saveCoordinator;

        [Inject]
        public SavedAlphabeticalRunGuard(
            ISaveService<GameSave> saveService,
            IAlbumSetOrder setOrder,
            [InjectOptional] IGameSettingsService gameSettings,
            [InjectOptional] ISaveCoordinator saveCoordinator)
        {
            _saveService = saveService;
            _setOrder = setOrder;
            _gameSettings = gameSettings;
            _saveCoordinator = saveCoordinator;
        }

        public void Initialize() => _setOrder.Changed += OnOrderChanged;

        public void Dispose() => _setOrder.Changed -= OnOrderChanged;

        private GameSave Save => _saveService?.CurrentSave;

        /// <summary>
        /// The same test the main menu uses for its Continue card, for the same reason: a save file
        /// is written by quitting from the menu and by answering the analytics prompt, so its
        /// existence is not evidence that anybody has played.
        /// </summary>
        public bool IsGameStarted
        {
            get
            {
                GameSave save = Save;

                if (save == null)
                    return false;

                return save.World != null
                       || (save.Album != null && save.Album.Count > 0)
                       || (save.PlayerStats != null && save.PlayerStats.SessionsPlayed > 0);
            }
        }

        /// <summary>
        /// Read-only, unlike the in-game watch: an unrecorded run is judged the same way - an
        /// untouched album keeps it, anything else has lost it - but the answer is not written
        /// back. Settling a save's run is the watch's job, in the scene that can see the album;
        /// doing it from the menu would mean the menu deciding something about a game it is not
        /// in.
        /// </summary>
        public bool IsIntact
        {
            get
            {
                GameSave save = Save;

                if (save == null)
                    return false;

                if (save.AlphabeticalRun != AlphabeticalRunState.Unknown)
                    return save.AlphabeticalRun == AlphabeticalRunState.Intact;

                return save.Album == null || save.Album.Count == 0;
            }
        }

        public bool IsWorthProtecting => IsIntact && HasFiledAnything;

        public bool SurvivesLanguage(string localeCode) => Survives(localeCode, TranslateNames);

        public bool SurvivesTranslateNames(bool translateNames) =>
            Survives(CurrentLocaleCode, translateNames);

        private bool TranslateNames =>
            _gameSettings?.Current != null && _gameSettings.Current.TranslateCardSetNames;

        private static string CurrentLocaleCode =>
            LocalizationSettings.SelectedLocale?.Identifier.Code
            ?? AlbumSetOrderTable.SourceLocaleCode;

        private bool Survives(string localeCode, bool translateNames) =>
            SurvivesOrder(_setOrder.PreviewOrderedSets(localeCode, translateNames));

        private bool SurvivesOrder(IReadOnlyList<CardSetDefinition> order) =>
            AlphabeticalRunRule.SurvivesOrder(order, IsSetComplete, HasAnyFiledIn);

        private bool HasFiledAnything
        {
            get
            {
                GameSave save = Save;

                if (save?.Album == null)
                    return false;

                foreach (AlbumPlacement placement in save.Album)
                {
                    if (IsCorrect(placement))
                        return true;
                }

                return false;
            }
        }

        /// <summary>
        /// A filed card, as opposed to one dropped in the wrong slot: the same test
        /// <c>CardRef.BelongsAt</c> makes, spelled out against the saved row. A misfile is
        /// something the player can lift straight back out and has never been filed into anything.
        /// </summary>
        private static bool IsCorrect(AlbumPlacement placement) =>
            placement != null
            && !string.IsNullOrEmpty(placement.PageSetId)
            && placement.CardSetId == placement.PageSetId
            && placement.CardNumber == placement.Slot + 1;

        private bool HasAnyFiledIn(string setId)
        {
            GameSave save = Save;

            if (save?.Album == null)
                return false;

            foreach (AlbumPlacement placement in save.Album)
            {
                if (IsCorrect(placement) && placement.PageSetId == setId)
                    return true;
            }

            return false;
        }

        private bool IsSetComplete(string setId)
        {
            GameSave save = Save;

            return save?.CompletedSets != null && save.CompletedSets.Contains(setId);
        }

        /// <summary>
        /// The album has been reordered from the menu. Give the run up if what is in the save can
        /// no longer be the start of the new order - whether or not the screen managed to ask
        /// first, for the same reason the in-game watch does it here rather than at the call site.
        /// </summary>
        private void OnOrderChanged()
        {
            if (!IsIntact)
                return;

            if (SurvivesOrder(_setOrder.GetOrderedSets()))
                return;

            GameSave save = Save;

            if (save == null)
                return;

            save.AlphabeticalRun = AlphabeticalRunState.Broken;
            _saveCoordinator?.MarkDirty();
        }
    }
}
