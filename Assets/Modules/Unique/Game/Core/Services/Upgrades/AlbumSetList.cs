using System;
using System.Collections.Generic;
using CardsChaos.Cards;
using UnityEngine;
using Vesolovsky.Core.Services.Save;
using Vesolovsky.Game.Services.Album;
using Vesolovsky.Game.Services.Save;
using Zenject;

namespace Vesolovsky.Game.Services.Upgrades
{
    /// <summary>
    /// The <see cref="IAlbumSetList"/>: in a Classic game, <see cref="IAlbumSetOrder"/> passed
    /// straight through; in a Discovery game, the sets the player has found, in the order the player
    /// put them in, read out of and written back into <see cref="GameSave.DiscoveredSets"/>.
    ///
    /// Every read goes to the save afresh rather than being taken once at construction. The service
    /// is built with the scene, and the scene can be built before the async save load has finished -
    /// which is also why "is this a Discovery game?" answers no until there is a save to ask. The
    /// mapped list is cached, because the album reads it on every open and a Smart Album Open, but
    /// the cache is keyed on the save object and the id list it was built from, so a save that is
    /// swapped underneath it (a slot loaded from the menu) is noticed even if nobody says so.
    ///
    /// The Classic half never touches the save at all. That is deliberate: a Classic album has to
    /// behave exactly as it did before modes existed, and the surest way to keep that true is for
    /// this service to have nothing of its own to say about it.
    /// </summary>
    public class AlbumSetList : IAlbumSetList, IInitializable, IDisposable
    {
        private static readonly IReadOnlyList<CardSetDefinition> Nothing = Array.Empty<CardSetDefinition>();

        private readonly ICardCatalog _catalog;
        private readonly IAlbumSetOrder _setOrder;
        private readonly ISaveService<GameSave> _saveService;
        private readonly ISaveCoordinator _saveCoordinator;
        private readonly ISaveSlots _saveSlots;

        // The Discovery list as sets, in the player's order - what Sets hands out. Rebuilt whenever
        // the key below stops matching, never patched in place, so a reader can never be handed a
        // list that is half old and half new.
        private readonly List<CardSetDefinition> _discovered = new List<CardSetDefinition>();

        // What the cached list was built from. The save object and the id list are compared by
        // reference and the count by value: Discover and Move both invalidate explicitly, so the
        // count is only there to catch a list some other code has added to behind this one's back.
        private bool _cacheValid;
        private GameSave _cachedSave;
        private List<string> _cachedIds;
        private int _cachedIdCount;

        // Every set that counts toward the collection. The catalog does not change while the game
        // runs, so this is counted once, on first ask.
        private int _totalCount = -1;

        [Inject]
        public AlbumSetList(
            ICardCatalog catalog,
            IAlbumSetOrder setOrder,
            [InjectOptional] ISaveService<GameSave> saveService,
            [InjectOptional] ISaveCoordinator saveCoordinator,
            [InjectOptional] ISaveSlots saveSlots)
        {
            _catalog = catalog;
            _setOrder = setOrder;
            _saveService = saveService;
            _saveCoordinator = saveCoordinator;
            _saveSlots = saveSlots;
        }

        public event Action Changed;

        public void Initialize()
        {
            if (_setOrder != null)
                _setOrder.Changed += OnOrderChanged;

            // Both mean "the save under this list is a different game now": a slot loaded from the
            // menu, or the save wiped in place for a new game. The cache key would notice either on
            // the next read anyway; these are what tell the album it should read again.
            if (_saveService != null)
                _saveService.Cleared += OnSaveReplaced;

            if (_saveSlots != null)
                _saveSlots.ActiveSlotChanged += OnSaveReplaced;
        }

        public void Dispose()
        {
            if (_setOrder != null)
                _setOrder.Changed -= OnOrderChanged;

            if (_saveService != null)
                _saveService.Cleared -= OnSaveReplaced;

            if (_saveSlots != null)
                _saveSlots.ActiveSlotChanged -= OnSaveReplaced;
        }

        private GameSave CurrentSave => _saveService?.CurrentSave;

        public bool IsDiscovery
        {
            get
            {
                GameSave save = CurrentSave;
                return save != null && save.Mode == GameMode.Discovery;
            }
        }

        public IReadOnlyList<CardSetDefinition> Sets
        {
            get
            {
                GameSave save = CurrentSave;

                if (save == null || save.Mode != GameMode.Discovery)
                    return ClassicSets;

                return DiscoveredSets(save);
            }
        }

        public int DiscoveredCount
        {
            get
            {
                GameSave save = CurrentSave;

                // Every set is on a Classic list - and every set is what "nothing has loaded yet"
                // shows as well, which is the same list the album builds in that moment.
                if (save == null || save.Mode != GameMode.Discovery)
                    return TotalCount;

                return DiscoveredSets(save).Count;
            }
        }

        public int TotalCount
        {
            get
            {
                if (_totalCount >= 0)
                    return _totalCount;

                var counted = new HashSet<string>(StringComparer.Ordinal);

                if (_catalog != null)
                {
                    foreach (CardSetDefinition set in _catalog.Sets)
                    {
                        if (set != null && set.CountsTowardCollection && !string.IsNullOrEmpty(set.SetId))
                            counted.Add(set.SetId);
                    }
                }

                _totalCount = counted.Count;
                return _totalCount;
            }
        }

        public IReadOnlyList<CardSetDefinition> Discover(IEnumerable<string> setIds)
        {
            GameSave save = CurrentSave;
            if (save == null || save.Mode != GameMode.Discovery || setIds == null)
                return Nothing;

            // Brought up to date first, which also makes sure the saved list exists and that the
            // safety net below has had its say - so "already on the list" is asked of the real list.
            DiscoveredSets(save);

            List<string> ids = save.DiscoveredSets;
            var onList = new HashSet<string>(ids, StringComparer.Ordinal);
            var wanted = new HashSet<string>(StringComparer.Ordinal);

            foreach (string setId in setIds)
            {
                if (string.IsNullOrEmpty(setId) || onList.Contains(setId))
                    continue;

                // The endgame set is never a category - it is reached only through the album's own
                // closing spread - and an id the catalog has never heard of has nothing to show.
                CardSetDefinition set = _catalog.FindSet(setId);
                if (set == null || !set.CountsTowardCollection)
                    continue;

                wanted.Add(setId);
            }

            if (wanted.Count == 0)
                return Nothing;

            List<CardSetDefinition> added = InAlphabeticalOrder(wanted);

            foreach (CardSetDefinition set in added)
                ids.Add(set.SetId);

            Invalidate();
            _saveCoordinator?.MarkDirty();

            return added;
        }

        public bool Move(string setId, int newIndex)
        {
            GameSave save = CurrentSave;
            if (save == null || save.Mode != GameMode.Discovery || string.IsNullOrEmpty(setId))
                return false;

            IReadOnlyList<CardSetDefinition> shown = DiscoveredSets(save);

            int from = -1;
            for (int i = 0; i < shown.Count; i++)
            {
                if (shown[i].SetId == setId)
                {
                    from = i;
                    break;
                }
            }

            if (from < 0 || shown.Count < 2)
                return false;

            int to = Mathf.Clamp(newIndex, 0, shown.Count - 1);
            if (to == from)
                return false;

            // Worked out on the list as the player sees it - the index the album hands in is a row
            // on screen - and only then written back over the saved ids.
            var order = new List<string>(shown.Count);
            foreach (CardSetDefinition set in shown)
                order.Add(set.SetId);

            order.RemoveAt(from);
            order.Insert(to, setId);

            // Anything saved that is not on screen - a set a later update dropped from the catalog -
            // is kept, behind the ones that are, rather than silently thrown away by a reorder. If
            // the set ever comes back, so does the player's discovery of it.
            List<string> ids = save.DiscoveredSets;
            var kept = new HashSet<string>(order, StringComparer.Ordinal);

            foreach (string id in ids)
            {
                if (!string.IsNullOrEmpty(id) && kept.Add(id))
                    order.Add(id);
            }

            // In place rather than swapped for a new list: the save is cloned for the off-thread
            // write on the main thread, and this runs on the main thread, so there is no reader that
            // could see the list half rewritten.
            ids.Clear();
            ids.AddRange(order);

            Invalidate();
            _saveCoordinator?.MarkDirty();

            return true;
        }

        /// <summary>
        /// The Classic list: the alphabetical order the A-to-Z achievement is measured against,
        /// endgame set and all, exactly as the album read it before this service existed.
        /// </summary>
        private IReadOnlyList<CardSetDefinition> ClassicSets =>
            _setOrder != null ? _setOrder.GetOrderedSets()
            : _catalog != null ? _catalog.Sets
            : Nothing;

        /// <summary>
        /// The Discovery list for <paramref name="save"/>, from the cache when nothing it was built
        /// from has moved.
        ///
        /// A Discovery save with no list yet is read as one with an empty list, and given one - so
        /// everything downstream can add to it without asking first. That is not a change worth a
        /// write on its own, so it marks nothing dirty.
        /// </summary>
        private IReadOnlyList<CardSetDefinition> DiscoveredSets(GameSave save)
        {
            if (save.DiscoveredSets == null)
                save.DiscoveredSets = new List<string>();

            List<string> ids = save.DiscoveredSets;

            if (_cacheValid
                && ReferenceEquals(_cachedSave, save)
                && ReferenceEquals(_cachedIds, ids)
                && _cachedIdCount == ids.Count)
            {
                return _discovered;
            }

            bool repaired = AppendSetsAlreadyInAlbum(save, ids);

            _discovered.Clear();
            var seen = new HashSet<string>(StringComparer.Ordinal);

            foreach (string setId in ids)
            {
                if (string.IsNullOrEmpty(setId) || !seen.Add(setId))
                    continue;

                CardSetDefinition set = _catalog.FindSet(setId);
                if (set == null || !set.CountsTowardCollection)
                    continue;

                _discovered.Add(set);
            }

            _cachedSave = save;
            _cachedIds = ids;
            _cachedIdCount = ids.Count;
            _cacheValid = true;

            if (repaired)
                _saveCoordinator?.MarkDirty();

            return _discovered;
        }

        /// <summary>
        /// The safety net: any set with a card already lying on one of its pages counts as found,
        /// whatever the list says. Nothing in normal play can get a card onto a page the list does
        /// not show - a page is only reachable through its category - so this only ever acts on a
        /// list that has been lost or damaged. Without it such a save would hide filed cards behind
        /// categories the player could never get back, which is the one outcome worse than the
        /// list being a little out of order.
        ///
        /// Appended at the bottom in alphabetical order, the same as a batch found by opening the
        /// album, so a repaired list reads like one the player could have made.
        /// </summary>
        private bool AppendSetsAlreadyInAlbum(GameSave save, List<string> ids)
        {
            List<AlbumPlacement> placements = save.Album;
            if (placements == null || placements.Count == 0)
                return false;

            var onList = new HashSet<string>(ids, StringComparer.Ordinal);
            var missing = new HashSet<string>(StringComparer.Ordinal);

            foreach (AlbumPlacement placement in placements)
            {
                string pageSetId = placement?.PageSetId;
                if (string.IsNullOrEmpty(pageSetId) || onList.Contains(pageSetId))
                    continue;

                CardSetDefinition set = _catalog.FindSet(pageSetId);
                if (set == null || !set.CountsTowardCollection)
                    continue;

                missing.Add(pageSetId);
            }

            if (missing.Count == 0)
                return false;

            foreach (CardSetDefinition set in InAlphabeticalOrder(missing))
                ids.Add(set.SetId);

            Debug.LogWarning(
                $"[{nameof(AlbumSetList)}] {missing.Count} set(s) with cards already in the album " +
                "were missing from the discovered list and have been added back.");

            return true;
        }

        /// <summary>
        /// Puts a handful of set ids into the order <see cref="IAlbumSetOrder"/> lists them in -
        /// alphabetical, in the language the player is reading. Read from the order service rather
        /// than sorted here so "alphabetical" means exactly what it means everywhere else. Any id
        /// the order somehow does not name (it names every catalog set) goes after, by id, so the
        /// result is at least stable.
        /// </summary>
        private List<CardSetDefinition> InAlphabeticalOrder(HashSet<string> setIds)
        {
            var remaining = new HashSet<string>(setIds, StringComparer.Ordinal);
            var ordered = new List<CardSetDefinition>(remaining.Count);

            IReadOnlyList<CardSetDefinition> alphabetical = ClassicSets;

            foreach (CardSetDefinition set in alphabetical)
            {
                if (set != null && remaining.Remove(set.SetId))
                    ordered.Add(set);
            }

            if (remaining.Count > 0)
            {
                var leftovers = new List<string>(remaining);
                leftovers.Sort(string.CompareOrdinal);

                foreach (string setId in leftovers)
                {
                    CardSetDefinition set = _catalog.FindSet(setId);
                    if (set != null)
                        ordered.Add(set);
                }
            }

            return ordered;
        }

        private void Invalidate() => _cacheValid = false;

        /// <summary>
        /// The language or the translate-set-names setting moved the alphabetical order. A Classic
        /// list is that order, so it has to be read again; a Discovery list is the player's own and
        /// no setting reorders it, so nothing is said - the album would otherwise throw away and
        /// rebuild a list whose order has not changed.
        /// </summary>
        private void OnOrderChanged()
        {
            if (!IsDiscovery)
                Changed?.Invoke();
        }

        private void OnSaveReplaced()
        {
            Invalidate();
            Changed?.Invoke();
        }
    }
}
