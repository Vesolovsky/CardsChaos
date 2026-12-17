using System.Collections.Generic;
using Vesolovsky.Core.UISystem;

namespace Vesolovsky.Game.Views
{
    /// <summary>
    /// The archive's read side: one row per letter in the game, in the order they were written, and
    /// the two ways out - opening one to read it again, or closing the shelf.
    ///
    /// It knows nothing about letters as objects in the room. The rows arrive already written, which
    /// is what lets the same list stand for notes that are lying about, notes that have been read
    /// and put away, and notes the player has never seen.
    /// </summary>
    public interface ILetterArchiveViewModel : IViewModel
    {
        /// <summary>Every letter there is, read or not, in the order the story tells them.</summary>
        IReadOnlyList<LetterArchiveEntry> Entries { get; }

        /// <summary>
        /// True when the shelf is read down its columns (left column top to bottom, then the next)
        /// rather than across its lines. Only where the entries stand changes, not their order.
        /// </summary>
        bool FillColumnsFirst { get; }

        /// <summary>How many of them the player has read.</summary>
        int ReadCount { get; }

        /// <summary>How many there are to find.</summary>
        int TotalCount { get; }

        /// <summary>Opens the letter at that row for reading again. A no-op for an unread row.</summary>
        void Open(int index);

        void RequestClose();
    }
}
