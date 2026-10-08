using System;
using Vesolovsky.Core.UISystem;

namespace Vesolovsky.Game.Views
{
    /// <summary>What the save-slot popup was opened to do.</summary>
    public enum SaveSlotsPurpose
    {
        /// <summary>
        /// Start a fresh game: pick a slot - every slot, empty or not, asking before overwriting
        /// one that holds a game - then pick a mode.
        /// </summary>
        NewGame = 0,

        /// <summary>Pick up a game already in a slot. Only slots holding a started game answer.</summary>
        LoadGame = 1,
    }

    /// <summary>
    /// How the main menu opens the save-slot popup, and how the popup answers it.
    ///
    /// Answers go back through callbacks rather than through anything the two views share, because
    /// they share nothing: every view is its own sub-container and cannot reach a sibling. The same
    /// shape the confirmation popup uses for Confirm and Decline.
    /// </summary>
    public class SaveSlotsViewModelInitData : IViewModelInitData
    {
        public SaveSlotsPurpose Purpose { get; set; } = SaveSlotsPurpose.NewGame;

        /// <summary>
        /// A game is in place and ready - a new one started and written, or another slot loaded.
        /// The opener loads the room. The popup stays up, inert, until the scene change takes it
        /// away with everything else, so it never blinks out ahead of the menu it sits on.
        /// </summary>
        public Action OnReadyToPlay { get; set; }

        /// <summary>
        /// The player backed out of the popup without starting or loading anything. Raised as the
        /// popup starts leaving, once it has already handed the pad's focus back, so the opener
        /// can put that focus where the player came from.
        /// </summary>
        public Action OnClosed { get; set; }
    }
}
