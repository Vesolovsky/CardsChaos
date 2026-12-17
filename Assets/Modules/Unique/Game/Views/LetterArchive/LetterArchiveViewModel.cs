using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using Vesolovsky.Core.UISystem;

namespace Vesolovsky.Game.Views
{
    /// <summary>
    /// One row of the archive: who signed the letter and how it opens, or nothing at all when the
    /// player has not read it yet.
    ///
    /// An unread row carries no text on purpose. The list has to say how many letters there are -
    /// that is the whole reason it exists - without saying what is in the ones still out there, so
    /// the row is a gap with a shape rather than a blurred-out summary.
    /// </summary>
    public class LetterArchiveEntry
    {
        /// <summary>The name that signs the note, on one line. Empty on an unread row.</summary>
        public string Signature { get; }

        /// <summary>What the note is called. Empty on an unread row.</summary>
        public string Title { get; }

        public bool IsRead { get; }

        public LetterArchiveEntry(string signature, string title, bool isRead)
        {
            Signature = signature;
            Title = title;
            IsRead = isRead;
        }
    }

    /// <summary>
    /// What the archive is handed when it opens: the rows to draw, and the two things the player can
    /// ask of whoever opened it.
    /// </summary>
    public class LetterArchiveViewModelInitData : IViewModelInitData
    {
        public IReadOnlyList<LetterArchiveEntry> Entries { get; set; }

        /// <summary>
        /// True to stand the entries down the left column first and then the next, so the story
        /// reads top to bottom; false for the authored order, across then down.
        /// </summary>
        public bool FillColumnsFirst { get; set; }

        /// <summary>Invoked with the row index when the player asks to read one again.</summary>
        public Action<int> OpenRequested { get; set; }

        /// <summary>Invoked when the view asks to be closed - the back button or the backdrop.</summary>
        public Action CloseRequested { get; set; }
    }

    public class LetterArchiveViewModel : ViewModel, ILetterArchiveViewModel
    {
        private static readonly LetterArchiveEntry[] NoEntries = Array.Empty<LetterArchiveEntry>();

        private Action<int> _openRequested;
        private Action _closeRequested;

        public IReadOnlyList<LetterArchiveEntry> Entries { get; private set; } = NoEntries;

        public bool FillColumnsFirst { get; private set; }

        public int TotalCount => Entries.Count;

        public int ReadCount
        {
            get
            {
                int read = 0;
                for (int i = 0; i < Entries.Count; i++)
                {
                    if (Entries[i] != null && Entries[i].IsRead)
                        read++;
                }

                return read;
            }
        }

        public override async UniTask Initialize(IViewModelInitData viewModelInitData)
        {
            if (viewModelInitData is LetterArchiveViewModelInitData data)
            {
                Entries = data.Entries ?? NoEntries;
                FillColumnsFirst = data.FillColumnsFirst;
                _openRequested = data.OpenRequested;
                _closeRequested = data.CloseRequested;
            }

            await base.Initialize(viewModelInitData);
        }

        public void Open(int index)
        {
            if (index < 0 || index >= Entries.Count)
                return;

            // Asked here rather than left to the row, so every way into a letter - a click, the pad,
            // a future keyboard shortcut - runs through the same answer.
            if (Entries[index] == null || !Entries[index].IsRead)
                return;

            _openRequested?.Invoke(index);
        }

        public void RequestClose() => _closeRequested?.Invoke();
    }
}
