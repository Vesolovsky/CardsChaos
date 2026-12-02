using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using UnityEngine;
using Vesolovsky.Core.UISystem;
using Vesolovsky.Game.Services.Save;
using Zenject;

namespace Vesolovsky.Game.Views
{
    /// <summary>
    /// The save-slot popup's way to the slots. A thin layer over <see cref="ISaveSlots"/>, which
    /// does every piece of real work - reading the slots, starting a game, switching the loaded
    /// save - so that the one thing in the game allowed to replace the save stays the only one.
    ///
    /// The one thing added on top is a guaranteed return to the main thread. The slot service reads
    /// files off the main thread, and the popup writes every answer straight into labels and
    /// buttons; a continuation that came back on a worker would take the editor down with it. It
    /// costs nothing when the answer is already on the main thread, which is the normal case.
    /// </summary>
    public class SaveSlotsViewModel : ViewModel, ISaveSlotsViewModel
    {
        private readonly ISaveSlots _slots;

        private Action _onReadyToPlay;
        private Action _onClosed;

        public SaveSlotsPurpose Purpose { get; private set; } = SaveSlotsPurpose.NewGame;

        [Inject]
        public SaveSlotsViewModel(ISaveSlots slots)
        {
            _slots = slots;
        }

        public override UniTask Initialize(IViewModelInitData viewModelInitData)
        {
            if (viewModelInitData is SaveSlotsViewModelInitData initData)
            {
                Purpose = initData.Purpose;
                _onReadyToPlay = initData.OnReadyToPlay;
                _onClosed = initData.OnClosed;
            }
            else
            {
                // Opened from a default definition rather than by the menu. It still works as a New
                // Game picker, but with nobody to load the room once a game is ready - which is a
                // wiring mistake worth saying out loud rather than a state to quietly run in.
                Debug.LogError($"[{nameof(SaveSlotsViewModel)}] Opened without " +
                               $"{nameof(SaveSlotsViewModelInitData)}; nothing will load the room " +
                               "once a game is started.");
            }

            return base.Initialize(viewModelInitData);
        }

        public async UniTask<IReadOnlyList<SaveSlotSummary>> ReadSummariesAsync()
        {
            IReadOnlyList<SaveSlotSummary> summaries = await _slots.ReadSummariesAsync();
            await UniTask.SwitchToMainThread();

            return summaries;
        }

        public async UniTask<bool> StartNewGameAsync(int slot, GameMode mode, bool hiddenCards)
        {
            bool started = await _slots.StartNewGameAsync(slot, mode, hiddenCards);
            await UniTask.SwitchToMainThread();

            return started;
        }

        public async UniTask<bool> LoadSlotAsync(int slot)
        {
            bool loaded = await _slots.LoadSlotAsync(slot);
            await UniTask.SwitchToMainThread();

            return loaded;
        }

        public void ReportReadyToPlay()
        {
            if (_onReadyToPlay == null)
            {
                Debug.LogError($"[{nameof(SaveSlotsViewModel)}] A game is ready but nothing was " +
                               "given to load the room.");

                return;
            }

            _onReadyToPlay.Invoke();
        }

        public void ReportClosed() => _onClosed?.Invoke();
    }
}
