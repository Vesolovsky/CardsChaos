using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using Vesolovsky.Core.UISystem;
using Vesolovsky.Game.Services.Save;

namespace Vesolovsky.Game.Views
{
    public interface ISaveSlotsViewModel : IViewModel
    {
        /// <summary>Whether the popup is starting a new game or loading one. Fixed for its lifetime.</summary>
        SaveSlotsPurpose Purpose { get; }

        /// <summary>
        /// What is in every slot, slot 1 first. Never throws; comes back on the main thread.
        /// See <see cref="ISaveSlots.ReadSummariesAsync"/>.
        /// </summary>
        UniTask<IReadOnlyList<SaveSlotSummary>> ReadSummariesAsync();

        /// <summary>
        /// Starts and writes a fresh game of <paramref name="mode"/> in <paramref name="slot"/>.
        /// False when that failed, and then nothing has changed. See
        /// <see cref="ISaveSlots.StartNewGameAsync"/>.
        /// </summary>
        UniTask<bool> StartNewGameAsync(int slot, GameMode mode, bool hiddenCards);

        /// <summary>
        /// Makes a slot holding a started game the loaded one. False, with nothing changed, when it
        /// could not. See <see cref="ISaveSlots.LoadSlotAsync"/>.
        /// </summary>
        UniTask<bool> LoadSlotAsync(int slot);

        /// <summary>Tells the opener a game is in place and the room can be loaded.</summary>
        void ReportReadyToPlay();

        /// <summary>Tells the opener the player backed out without starting or loading anything.</summary>
        void ReportClosed();
    }
}
