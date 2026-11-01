using System;
using Cysharp.Threading.Tasks;
using UnityEngine;
using Vesolovsky.Core.Services.Save;
using Vesolovsky.Core.UISystem;
using Vesolovsky.Game.Services.Save;
using Zenject;

namespace Vesolovsky.Game.Views
{
    /// <summary>
    /// What the main menu needs to know about the save behind it - the last-played slot's, which
    /// is the one loaded while the menu is up.
    ///
    /// Everything here is read straight off the loaded save rather than worked out from the album
    /// and the catalog. That is deliberate: the menu scene has no room, no hand and no card
    /// tracker, and the collection figures are kept in the save precisely so a screen outside
    /// gameplay can read progress without any of that being present.
    ///
    /// It no longer changes the save at all. Starting a game and switching slots both belong to the
    /// save-slot popup, through <see cref="ISaveSlots"/>, which is the only thing that may swap the
    /// save under everything else - so the menu is left with nothing to do to it but read. The one
    /// write it asks for is Continue's note of which slot was played last, and that too goes
    /// through the slot service rather than round it.
    /// </summary>
    public class MainMenuViewModel : ViewModel, IMainMenuViewModel
    {
        /// <summary>
        /// How long Continue waits for the last-played slot to be written down before it goes on
        /// into the room regardless. The write is a few bytes and lands within a frame or two;
        /// this only bounds a disk that has stalled, so recording a pointer can never be the reason
        /// Continue hangs. Real time, not frames: a hitching frame rate must not stretch it. A
        /// write still running when it runs out finishes behind the scene load, which is harmless -
        /// it only ever names the slot that is already loaded.
        /// </summary>
        private static readonly TimeSpan ContinueRecordTimeout = TimeSpan.FromSeconds(1.5);

        private readonly ISaveService<GameSave> _saveService;
        private readonly ISaveSlots _saveSlots;

        // Optional so a scene without the slot service still has a Continue that works - it only
        // loses the last-played note, which Continue goes on without anyway.
        [Inject]
        public MainMenuViewModel(
            ISaveService<GameSave> saveService,
            [InjectOptional] ISaveSlots saveSlots)
        {
            _saveService = saveService;
            _saveSlots = saveSlots;
        }

        private GameSave Save => _saveService.CurrentSave;

        /// <summary>
        /// A save file on disk proves nothing on its own - quitting from this very menu writes
        /// one, and so does answering the analytics prompt. <see cref="GameSaveFacts.IsStarted"/>
        /// is the one test of whether a game was actually started, shared with the slot popup and
        /// the A-to-Z guard so the three can never disagree about it.
        /// </summary>
        public bool HasStartedGame => Save.IsStarted();

        public int CurrentLevel => GameLevels.Of(Save);

        // A legacy/corrupt snapshot must never render an impossible fraction before gameplay has
        // had a chance to reconcile its physical cards and rewrite the stats block.
        public int CardsCollected => Math.Clamp(
            Save?.PlayerStats?.CorrectlyPlacedCards ?? 0,
            0,
            TotalCards);

        public int TotalCards => Math.Max(0, Save?.PlayerStats?.TotalCards ?? 0);

        public bool HasCollectionProgress => TotalCards > 0;

        public DateTime? LastPlayedAt => Save?.PlayerStats?.LastPlayedAt;

        /// <summary>
        /// "Loading" the slot that is already loaded is exactly the note Continue needs: the slot
        /// service treats it as Continue in effect, swaps nothing, and only writes the pointer.
        ///
        /// Comes back on the main thread, as the slot popup's view model does, because the answer
        /// goes straight on to a scene load; the write itself runs on a worker.
        /// </summary>
        public async UniTask<bool> PrepareContinueAsync()
        {
            if (_saveSlots == null)
                return false;

            bool recorded = false;

            try
            {
                UniTask<bool> recording = _saveSlots.LoadSlotAsync(_saveSlots.ActiveSlot);

                (bool answeredInTime, bool loaded) = await UniTask.WhenAny(
                    recording,
                    UniTask.Delay(ContinueRecordTimeout, DelayType.Realtime));

                recorded = answeredInTime && loaded;
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
            }

            await UniTask.SwitchToMainThread();

            return recorded;
        }
    }
}
