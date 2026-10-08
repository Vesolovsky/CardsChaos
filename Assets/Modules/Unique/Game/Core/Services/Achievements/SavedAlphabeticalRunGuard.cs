using System;
using System.Collections.Generic;
using System.Threading;
using CardsChaos.Cards;
using Cysharp.Threading.Tasks;
using UnityEngine.Localization.Settings;
using Vesolovsky.Core.Services.Save;
using Vesolovsky.Core.Services.Settings;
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
    /// This matters because the language is global and every save's album is listed in it. A
    /// player who opens Options from the menu and switches language is reordering the very album
    /// the active slot's run is being measured against - and the album of every other slot too.
    /// Before this existed nothing here would have noticed: no warning, and no break either - the
    /// run would have stayed "intact" while the order underneath it moved, and the achievement
    /// would have fired on a collection that was never built in that order.
    ///
    /// So this does both halves itself for the active slot: it answers the screen's questions
    /// before the change, and it gives the run up afterwards, on the same
    /// <see cref="IAlbumSetOrder.Changed"/> the in-game watch listens to. The other slots are only
    /// asked about, never written - they are held against the new order when they are next loaded.
    /// Same rule everywhere - see <see cref="AlphabeticalRunRule"/>.
    ///
    /// And one write of its own, once, as the game boots: a run from before the order was recorded
    /// is stamped with the order it is being played under (<see cref="StampUnrecordedRun"/>),
    /// so it is not left the one run a language switch made from another slot can never cost.
    /// </summary>
    public class SavedAlphabeticalRunGuard : IAlphabeticalRunGuard, IInitializable, IDisposable
    {
        private readonly ISaveService<GameSave> _saveService;
        private readonly IAlbumSetOrder _setOrder;
        private readonly IGameSettingsService _gameSettings;
        private readonly ISaveCoordinator _saveCoordinator;
        private readonly OtherSlotAlphabeticalRuns _otherSlots;

        private readonly CancellationTokenSource _loadCts = new CancellationTokenSource();

        [Inject]
        public SavedAlphabeticalRunGuard(
            ISaveService<GameSave> saveService,
            IAlbumSetOrder setOrder,
            [InjectOptional] IGameSettingsService gameSettings,
            [InjectOptional] ISaveCoordinator saveCoordinator,
            [InjectOptional] ISaveSlots saveSlots)
        {
            _saveService = saveService;
            _setOrder = setOrder;
            _gameSettings = gameSettings;
            _saveCoordinator = saveCoordinator;
            _otherSlots = new OtherSlotAlphabeticalRuns(saveSlots, saveService);
        }

        public void Initialize()
        {
            _setOrder.Changed += OnOrderChanged;

            // The save is read by the project context asynchronously, and on a cold start this
            // scene's services are set up before it lands - so this waits for it, like everything
            // else that reads the save on its own schedule.
            WhenSaveLoaded(_loadCts.Token).Forget();
        }

        public void Dispose()
        {
            _loadCts.Cancel();
            _loadCts.Dispose();

            _setOrder.Changed -= OnOrderChanged;
        }

        private GameSave Save => _saveService?.CurrentSave;

        public bool IsGameStarted => Save.IsStarted();

        /// <summary>
        /// Before the save is in there is no mode to go by, and nothing is changed by calling it
        /// Classic - there is no game for the section to describe either way.
        /// </summary>
        public bool IsApplicable
        {
            get
            {
                GameSave save = Save;
                return save == null || save.Mode == GameMode.Classic;
            }
        }

        /// <summary>
        /// Read-only, unlike the in-game watch - see <see cref="SavedAlphabeticalRun.IsIntactAsSaved"/>.
        /// </summary>
        public bool IsIntact => SavedAlphabeticalRun.IsIntactAsSaved(Save);

        public bool IsWorthProtecting =>
            ActiveRun.IsWorthProtecting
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
        /// The active slot's run, read off the save afresh each time it is asked about. Unlike the
        /// other slots' this one can change while the menu is up - the order moving gives it up -
        /// and it is one album's rows, which is nothing to walk.
        /// </summary>
        private SavedAlphabeticalRun ActiveRun => SavedAlphabeticalRun.Read(Save);

        private bool TranslateNames =>
            _gameSettings?.Current != null && _gameSettings.Current.TranslateCardSetNames;

        private static string CurrentLocaleCode =>
            LocalizationSettings.SelectedLocale?.Identifier.Code
            ?? AlbumSetOrderTable.SourceLocaleCode;

        private IReadOnlyList<CardSetDefinition> PreviewLanguage(string localeCode) =>
            _setOrder.PreviewOrderedSets(localeCode, TranslateNames);

        private IReadOnlyList<CardSetDefinition> PreviewTranslateNames(bool translateNames) =>
            _setOrder.PreviewOrderedSets(CurrentLocaleCode, translateNames);

        private string LanguageKey(string localeCode) =>
            _setOrder.PreviewOrderKey(localeCode, TranslateNames);

        private string TranslateNamesKey(bool translateNames) =>
            _setOrder.PreviewOrderKey(CurrentLocaleCode, translateNames);

        /// <summary>
        /// Whether no run worth protecting - here or in another slot - would be lost to the order
        /// <paramref name="key"/>. The active slot's only counts when it is worth protecting,
        /// because a broken or untouched run has nothing to lose: asked of a broken one the rule
        /// can say no, and that "no" must not set off a warning that is really about another slot.
        /// That is also what keeps a Discovery game in the active slot out of it - it has no run -
        /// while the other slots' Classic games are still asked about.
        ///
        /// Each is asked exactly as it will be judged: the active slot's the moment the order
        /// moves (<see cref="OnOrderChanged"/>), the others' when they are next loaded.
        /// </summary>
        private bool Survives(string key, IReadOnlyList<CardSetDefinition> order)
        {
            SavedAlphabeticalRun active = ActiveRun;

            if (active.IsWorthProtecting && !active.SurvivesReorderTo(key, order))
                return false;

            return OtherSavesSurvive(key, order);
        }

        private bool OtherSavesSurvive(string key, IReadOnlyList<CardSetDefinition> order) =>
            _otherSlots.AllSurvive(_setOrder.CurrentOrderKey, _setOrder.GetOrderedSets(), key, order);

        /// <summary>
        /// The album has been reordered from the menu. Give the active slot's run up if what is in
        /// its save can no longer be the start of the new order - whether or not the screen managed
        /// to ask first, for the same reason the in-game watch does it here rather than at the call
        /// site - and record the new order as the one the run was last held against, so loading
        /// the game does not judge it a second time.
        ///
        /// A move back onto the order the run was last held against is not judged (see
        /// <see cref="AlphabeticalRunRule.IsJudgedOnReorder"/>); one with no recorded order is,
        /// exactly as before the order was recorded.
        ///
        /// A run the file cannot judge (<see cref="SavedAlphabeticalRun.CanBeJudged"/>) is let
        /// through and left exactly as it was - no order recorded either. Stamping it would tell
        /// its next load "held against this one already" about a run nobody held against
        /// anything, and once the language moved again from another slot that load would judge it
        /// with the list it seeds while the warning, reading the file, had called it safe. Left
        /// unrecorded, all three answers agree: let through here, never warned about from another
        /// slot, and stamped without judging by the load that seeds its list.
        ///
        /// Only the active slot's. The other slots are not loaded and are not written from here:
        /// each is held against the order it finds the next time it is loaded - which is also the
        /// fairer moment, since a player who switches back before then has cost it nothing.
        /// </summary>
        private void OnOrderChanged()
        {
            GameSave save = Save;

            // A Discovery game has no run to give up - it was created broken - and no alphabetical
            // order it is being measured against, so nothing is recorded for it either. Nor has a
            // game that has not been started: it has filed nothing, so no order can cost it
            // anything, and nothing here is worth writing into its file - least of all into a
            // stand-in for a slot whose file could not be read.
            if (save == null || !IsApplicable || !save.IsStarted() || !IsIntact)
                return;

            // Read together, so the key recorded names the very order judged.
            IReadOnlyList<CardSetDefinition> order = _setOrder.GetOrderedSets();
            string key = _setOrder.CurrentOrderKey;

            SavedAlphabeticalRun run = ActiveRun;

            if (run.HeldAgainst == key || !run.CanBeJudged)
                return;

            if (!run.SurvivesReorderTo(key, order))
                save.AlphabeticalRun = AlphabeticalRunState.Broken;

            save.AlphabeticalRunOrder = key;
            _saveCoordinator?.MarkDirty();
        }

        /// <summary>
        /// The two things that wait for the save: the other slots' read, and the boot stamp.
        ///
        /// The read is asked for here rather than in <see cref="Initialize"/>, still while the
        /// player is looking at the menu, so the other slots are in long before anybody reaches the
        /// language dropdown. Not sooner: on a cold boot this scene starts while the save is still
        /// on its way, with the active slot not yet the last-played one but slot 1 by default. For
        /// a player last in slot 2, a read asked for then was of slots 2 and 3 - their own game's
        /// stale file judged as somebody else's, slot 1 never asked about, and a language switch
        /// that was going to cost slot 1 its run made without a word.
        /// </summary>
        private async UniTaskVoid WhenSaveLoaded(CancellationToken token)
        {
            bool canceled = await UniTask
                .WaitUntil(() => _saveService?.CurrentSave != null, cancellationToken: token)
                .SuppressCancellationThrow();

            if (canceled)
                return;

            _otherSlots.RequestRead();
            StampUnrecordedRun();
        }

        /// <summary>
        /// Records the order the album is in now against a run from before the order was recorded -
        /// every save a player brings into this build - once the save is in, without judging it.
        ///
        /// Without this such a run stayed unrecorded until its own game was next loaded, and an
        /// unrecorded run is exempt from the load's check (<see cref="AlphabeticalRunRule.IsJudgedOnLoad"/>).
        /// A player who went from the menu straight into another slot - to try Discovery, say -
        /// and switched language there was not warned about it, and on coming back the run was
        /// stamped with the new order unjudged: kept intact under an order its finished sets are
        /// not the start of, and the A-to-Z could then be earned on a fill alphabetical in neither
        /// language. Every existing player boots onto their old save before they can reach another
        /// slot, so stamping it here, the first time the game sees it, closes that for all of them.
        ///
        /// Not judged, for the same reason its load would not judge it: the run may have been kept
        /// under an order the album no longer has, and must not be failed against one it was never
        /// held to. This is the order it is being watched under from here on - the very stamp the
        /// in-game watch puts on it at load (see <see cref="AlphabeticalRunWatch"/>), only made
        /// before the player can leave for another slot. Both inputs of the order key are settled
        /// by now: the settings are read in their service's constructor and the selected locale
        /// loads synchronously on first read, so the key named is the order the album is listing.
        ///
        /// Only for a run the rule could ever ask about: a started Classic game, its run unbroken
        /// as saved, and a file that says which sets are finished. A run that cannot be judged
        /// stays unrecorded until the load that seeds its list - see <see cref="OnOrderChanged"/>
        /// for why. A recorded run is left alone: it was stamped or judged by whoever held it last.
        /// A stand-in for a slot whose file could not be read is not started, so it is never
        /// written to from here either.
        ///
        /// It breaks nothing itself. What it changes is that a later move of the order, made from
        /// another slot, is judged at this save's next load like any other run's - and warned
        /// about before the switch, by the same rule. With this save loaded nothing else changes:
        /// a reorder was already judged without a recorded order, so the only difference is that
        /// a move announced when nothing actually moved now asks nothing of it. Nor can the order
        /// have moved unjudged before this runs: only the settings screen moves it, and no screen
        /// is up before the save is in - and a move after that was judged and recorded on the
        /// spot, which this then finds recorded.
        ///
        /// Marked as bookkeeping rather than as a change of the game
        /// (<see cref="ISaveCoordinator.MarkBookkeepingDirty"/>). It is the one thing that dirties
        /// the save on every launch until it lands, and a file that can never be written - set
        /// read-only by the player, say - would otherwise refuse every New Game and Load Game into
        /// another slot, on every launch, over a stamp the next boot puts back anyway. Let through,
        /// the switch leaves the stamp behind unwritten, and that slot is as it was before this
        /// existed: unrecorded, so its next load stamps it unjudged, no switch can cost it the run,
        /// and the warning - reading its file - says as much. Anything that really changes the game
        /// - the run given up, or stamped as the order moves under it (<see cref="OnOrderChanged"/>)
        /// - is still a full <see cref="ISaveCoordinator.MarkDirty"/>, and holds the slot until it
        /// is written.
        /// </summary>
        private void StampUnrecordedRun()
        {
            GameSave save = Save;

            // The usual case after the first boot, answered before the album's rows are walked.
            if (save == null || save.AlphabeticalRunOrder != null)
                return;

            SavedAlphabeticalRun run = SavedAlphabeticalRun.Read(save);

            if (!run.IsStarted || !run.IsClassic || !run.IsIntact || !run.CanBeJudged)
                return;

            save.AlphabeticalRunOrder = _setOrder.CurrentOrderKey;
            _saveCoordinator?.MarkBookkeepingDirty();
        }
    }
}
