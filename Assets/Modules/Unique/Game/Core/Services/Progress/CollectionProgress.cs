using System;
using System.Collections.Generic;
using CardsChaos.Cards;
using CardsChaos.Cards.Album;
using UnityEngine;
using Vesolovsky.Core.Services.Save;
using Vesolovsky.Game.Services.Save;
using Zenject;

namespace Vesolovsky.Game.Services.Progress
{
    /// <summary>
    /// Watches the album and keeps the permanent tally of completed pages and sets, backed by the
    /// save.
    ///
    /// It listens to <see cref="ICardAlbum.PageChanged"/> and, whenever a set's page becomes
    /// correct in full for the first time, records it and announces it. Recording is one-way: a
    /// page that has ever been completed is never taken off the list, so the events fire exactly
    /// once each and the counts only ever grow.
    ///
    /// Sets are recorded the same way but judged differently: a set counts only once every one of
    /// its cards is in its own slot at the same moment. Read off the page tally instead it would
    /// count a set the player never actually had - finish page one, lift that card straight back
    /// out and file it into page two, and both pages sit on the permanent list while the album is
    /// still a card short. So the pages are asked how they stand right now, and only the answer
    /// "all of them, together" is written down - permanently, exactly as a page is.
    /// </summary>
    public class CollectionProgress : ICollectionProgress, IDisposable
    {
        public event Action<string, int> PageCompleted;
        public event Action<string> SetCompleted;
        public event Action Changed;

        private readonly ICardAlbum _album;
        private readonly ICardCatalog _catalog;
        private readonly ISaveService<GameSave> _saveService;
        private readonly ISaveCoordinator _saveCoordinator;

        // Handed out while the save is still loading, so nothing has to guard against a null tally.
        // Never written to: OnPageChanged is the only writer and it stands down until the save is in.
        private static readonly HashSet<string> Empty = new HashSet<string>();

        private HashSet<string> _completedPages;
        private HashSet<string> _completedSets;

        [Inject]
        public CollectionProgress(
            ICardAlbum album,
            ICardCatalog catalog,
            ISaveService<GameSave> saveService,
            ISaveCoordinator saveCoordinator)
        {
            _album = album;
            _catalog = catalog;
            _saveService = saveService;
            _saveCoordinator = saveCoordinator;

            // Subscribed here, but the tally is not read until the save is loaded - see Completed.
            // Filing a card is the only thing that raises this, and that cannot happen before the
            // player is in the room, long after the save is in.
            _album.PageChanged += OnPageChanged;
        }

        // Built on first use rather than in the constructor: the container assembles this well
        // before the async save load has run, exactly as LocalCardAlbum does with its pages.
        private HashSet<string> Completed
        {
            get
            {
                if (_completedPages != null)
                    return _completedPages;

                // If the async save load has not run yet, answer "nothing finished" but do NOT
                // cache it: the upgrades screen builds its task rows at scene start and asks this
                // straight away, and caching there would freeze the tally empty for the whole
                // session - every completed set reading as untouched and every finished task as
                // still to do. Rebuild on the next access, once CurrentSave is in.
                if (_saveService.CurrentSave == null)
                    return Empty;

                return _completedPages = LoadCompleted();
            }
        }

        // The same lazy, save-backed tally as Completed above, and lazy for the same reasons.
        private HashSet<string> CompletedSets
        {
            get
            {
                if (_completedSets != null)
                    return _completedSets;

                if (_saveService.CurrentSave == null)
                    return Empty;

                return _completedSets = LoadCompletedSets();
            }
        }

        public int CompletedPageCount => Completed.Count;

        public int CompletedSetCount
        {
            get
            {
                int count = 0;
                foreach (CardSetDefinition set in _catalog.Sets)
                {
                    if (set != null && IsSetCompleted(set.SetId))
                        count++;
                }

                return count;
            }
        }

        /// <summary>
        /// Read straight off the tally the stats service keeps in the save rather than counted
        /// here. The containers are scene objects and this tally has to answer the same outside the
        /// room; the save is the one place both sides already meet. Injecting the stats service
        /// instead would close a loop - it reaches the upgrade service, which reaches this.
        /// </summary>
        public int StoredDuplicateCount =>
            _saveService.CurrentSave?.PlayerStats?.PeakDuplicatesStored ?? 0;

        public bool HasSet(string setId) =>
            !string.IsNullOrEmpty(setId) && _catalog.FindSet(setId) != null;

        /// <summary>
        /// Read off the recorded list rather than worked out from the pages - see the note on the
        /// class. The catalog is still asked first: an id the game no longer has is not a set the
        /// player can have finished, whatever an older save has written down about it.
        /// </summary>
        public bool IsSetCompleted(string setId)
        {
            if (_catalog.FindSet(setId) == null)
                return false;

            return CompletedSets.Contains(setId);
        }

        public void Dispose()
        {
            _album.PageChanged -= OnPageChanged;
        }

        private void OnPageChanged(string setId)
        {
            // Nothing can be filed before the save is in, and without one there is nowhere to
            // record a completed page - so a change this early is left alone rather than written
            // into the shared empty tally the getter hands out until then.
            if (_saveService.CurrentSave == null)
                return;

            CardSetDefinition set = _catalog.FindSet(setId);
            if (set == null)
                return;

            bool anyNewPage = false;
            int pages = AlbumLayout.PageCount(set.CardCount);

            for (int page = 0; page < pages; page++)
            {
                string key = PageKey(setId, page);

                if (Completed.Contains(key) || !IsPageCorrect(setId, page, set.CardCount))
                    continue;

                Completed.Add(key);
                _saveService.CurrentSave.CompletedPages.Add(key);
                anyNewPage = true;

                PageCompleted?.Invoke(setId, page);
            }

            // Asked on every change, not only when a page has just been finished. The card that
            // completes a set is not always a card that completes a page: a page emptied and
            // refilled is already on the tally, so the move that finally puts the whole set
            // together raises nothing above - and the set would never be recorded.
            bool newSet = TryRecordSet(set);

            if (!anyNewPage && !newSet)
                return;

            _saveCoordinator.MarkDirty();
            Changed?.Invoke();

            // Announced after the page events and the flush, so a listener that reacts to a set
            // finishing sees a fully written-through tally.
            if (newSet)
                SetCompleted?.Invoke(setId);
        }

        /// <summary>
        /// Writes a set down as completed the first time every one of its cards is in its own slot
        /// at once, and says whether that has just happened. Once written down it stays, exactly as
        /// a page does, so everything that rewards a finished set keeps its answer afterwards.
        /// </summary>
        private bool TryRecordSet(CardSetDefinition set)
        {
            if (CompletedSets.Contains(set.SetId) || !IsSetFullyFiled(set))
                return false;

            CompletedSets.Add(set.SetId);
            _saveService.CurrentSave.CompletedSets.Add(set.SetId);
            return true;
        }

        /// <summary>Whether every page of a set is correct right now, all at the same time.</summary>
        private bool IsSetFullyFiled(CardSetDefinition set)
        {
            int pages = AlbumLayout.PageCount(set.CardCount);
            for (int page = 0; page < pages; page++)
            {
                if (!IsPageCorrect(set.SetId, page, set.CardCount))
                    return false;
            }

            return true;
        }

        /// <summary>
        /// Whether every card slot on a page currently holds the card that belongs in it. The last
        /// page of a set can be short, so it stops at the set's card count rather than the full
        /// page width.
        /// </summary>
        private bool IsPageCorrect(string setId, int page, int cardCount)
        {
            int start = AlbumLayout.FirstSlotOfPage(page);
            int end = Mathf.Min(start + AlbumLayout.CardsPerPage, cardCount);

            // A page with no slots is not a page the player can complete; guarding it keeps an
            // empty or miscounted set from reporting a phantom completed page.
            if (end <= start)
                return false;

            for (int slot = start; slot < end; slot++)
            {
                if (!_album.GetPlacement(setId, slot).BelongsAt(setId, slot))
                    return false;
            }

            return true;
        }

        private HashSet<string> LoadCompleted()
        {
            GameSave save = _saveService.CurrentSave;
            List<string> saved = save?.CompletedPages;

            // A save written before this feature existed has no list at all. Rather than leave it
            // null (which the recorder would trip over) it is created and seeded with whatever is
            // already correctly filed, silently: those pages were finished before there was a
            // reward to earn, so they must not suddenly pay out on the next card the player moves.
            if (save != null && saved == null)
            {
                saved = save.CompletedPages = new List<string>();
                SeedFromCurrentAlbum(saved);
            }

            return saved == null ? new HashSet<string>() : new HashSet<string>(saved);
        }

        private HashSet<string> LoadCompletedSets()
        {
            GameSave save = _saveService.CurrentSave;
            List<string> saved = save?.CompletedSets;

            // A save written before sets were recorded in their own right. Every set it counted as
            // finished under the old rule - every page of it on the page tally - is carried across
            // as finished, silently. Judging those afresh would take a set back off a player who
            // has already been paid for it, and pay them again for putting the card back.
            if (save != null && saved == null)
            {
                saved = save.CompletedSets = new List<string>();
                SeedSetsFromCompletedPages(saved);
            }

            return saved == null ? new HashSet<string>() : new HashSet<string>(saved);
        }

        private void SeedSetsFromCompletedPages(List<string> into)
        {
            foreach (CardSetDefinition set in _catalog.Sets)
            {
                if (set == null)
                    continue;

                bool all = true;
                int pages = AlbumLayout.PageCount(set.CardCount);

                for (int page = 0; page < pages; page++)
                {
                    if (Completed.Contains(PageKey(set.SetId, page)))
                        continue;

                    all = false;
                    break;
                }

                if (all)
                    into.Add(set.SetId);
            }
        }

        private void SeedFromCurrentAlbum(List<string> into)
        {
            foreach (CardSetDefinition set in _catalog.Sets)
            {
                if (set == null)
                    continue;

                int pages = AlbumLayout.PageCount(set.CardCount);
                for (int page = 0; page < pages; page++)
                {
                    if (IsPageCorrect(set.SetId, page, set.CardCount))
                        into.Add(PageKey(set.SetId, page));
                }
            }
        }

        private static string PageKey(string setId, int page) => $"{setId}#{page}";
    }
}
