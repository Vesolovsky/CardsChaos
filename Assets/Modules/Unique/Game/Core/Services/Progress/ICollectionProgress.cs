using System;

namespace Vesolovsky.Game.Services.Progress
{
    /// <summary>
    /// The single source of truth for what the player has finished in the album, expressed in the
    /// terms the rest of the game rewards against: pages and sets.
    ///
    /// "Completed" here is permanent. A page counts the moment it is first fully and correctly
    /// filed and keeps counting for good, even if the player later lifts a card back out. That is
    /// what stops a page from paying its skill point twice, and it is what lets a one-time
    /// upgrade's unlock condition stay satisfied once it has been met.
    ///
    /// A set is permanent in the same way, but it has to be earned whole: every card of it in its
    /// own slot at one moment. Being permanent, a page can be right now and empty later, so a set
    /// counted a page at a time would let one card finish a whole collection by being moved from
    /// page to page.
    /// </summary>
    public interface ICollectionProgress
    {
        /// <summary>
        /// Raised the first time a page is completed, with the set id and the zero-based page
        /// index. Fires once per page, ever.
        /// </summary>
        event Action<string, int> PageCompleted;

        /// <summary>
        /// Raised the first time a set stands complete - every one of its cards in its own slot at
        /// the same moment - with the set id. Fires once per set, ever.
        /// </summary>
        event Action<string> SetCompleted;

        /// <summary>Raised after any change to the tallies, for anything that just wants to refresh.</summary>
        event Action Changed;

        /// <summary>How many distinct pages have ever been completed, across every set.</summary>
        int CompletedPageCount { get; }

        /// <summary>How many sets have been completed in full.</summary>
        int CompletedSetCount { get; }

        /// <summary>
        /// The most duplicates ever put away in the duplicate box at one time. Permanent in the
        /// same sense as the page tally: taking a card back out of a box does not undo the work, so
        /// a task counted in duplicates cannot come unfinished.
        /// </summary>
        int StoredDuplicateCount { get; }

        /// <summary>Whether the given set has ever stood complete, every card of it at once.</summary>
        bool IsSetCompleted(string setId);

        /// <summary>Whether the given set is one of the sets of the level being played.</summary>
        bool HasSet(string setId);
    }
}
