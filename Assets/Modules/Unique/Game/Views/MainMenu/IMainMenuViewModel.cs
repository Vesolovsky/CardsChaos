using System;
using Cysharp.Threading.Tasks;
using Vesolovsky.Core.UISystem;

namespace Vesolovsky.Game.Views
{
    public interface IMainMenuViewModel : IViewModel
    {
        /// <summary>
        /// Whether the last-played slot holds a game to go back to. This is what decides if the
        /// Continue and Load Game cards are part of the fan at all.
        /// </summary>
        bool HasStartedGame { get; }

        /// <summary>The level the loaded game is on - which room Continue opens.</summary>
        int CurrentLevel { get; }

        /// <summary>
        /// Whether the save carries a usable collection count. Saves written before the collection
        /// snapshot existed do not, and the Album card then simply shows no progress line rather
        /// than an invented "0/0".
        /// </summary>
        bool HasCollectionProgress { get; }

        /// <summary>Cards correctly placed - the X of the Album card's "X / Y".</summary>
        int CardsCollected { get; }

        /// <summary>Every card and duplicate there is to place - the Y.</summary>
        int TotalCards { get; }

        /// <summary>
        /// When the save was last played, for the line on the Continue card. Null on a save
        /// written before that was recorded, which shows no line rather than a made-up date.
        /// </summary>
        DateTime? LastPlayedAt { get; }

        /// <summary>
        /// Writes the loaded slot down as the last played, for Continue, before the room loads.
        ///
        /// Continue plays the slot that is already loaded, and on nearly every launch that is the
        /// one the last-played pointer names anyway. Not when boot could not open the pointer's
        /// slot - another program holding the file for a moment - and fell back to another
        /// started slot for this session alone, leaving the pointer where it was so the next
        /// launch tries the right game again. A player who continues into the fallback has made
        /// it their last-played game, and this is where that gets recorded; without it the next
        /// launch would quietly take them back to the other one.
        ///
        /// Returns the slot service's answer (see <c>ISaveSlots.LoadSlotAsync</c>), and false as
        /// well when it has not answered within a moment. Never throws. Continue goes on into the
        /// game whatever this returns - it is a nicety, and Continue is the card that must always
        /// work.
        /// </summary>
        UniTask<bool> PrepareContinueAsync();
    }
}
