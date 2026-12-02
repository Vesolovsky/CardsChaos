using System;
using System.Collections.Generic;
using CardsChaos.Cards;
using CardsChaos.Cards.Album;
using Cysharp.Threading.Tasks;
using UniRx;
using UnityEngine;
using Vesolovsky.Core.Services;
using Vesolovsky.Core.Services.Save;
using Vesolovsky.Core.UISystem;
using Vesolovsky.Game.Services.Save;
using Vesolovsky.Game.Services.Stats;
using Vesolovsky.Game.Services.Upgrades;
using Vesolovsky.Game.Upgrades;
using Vesolovsky.Game.Views.Album;
using Zenject;

namespace Vesolovsky.Game.Views
{
    /// <summary>
    /// How the album was asked for. Left off entirely - which is what the gameplay scene does -
    /// the album is the full thing the player files cards into.
    /// </summary>
    public sealed class CardAlbumViewModelInitData : IViewModelInitData
    {
        /// <summary>
        /// The album as a display case rather than a workspace: every card that has been filed is
        /// there to look at and turn over, and nothing can be moved. The main menu opens it this
        /// way, where there is no room, no hand and nowhere for a card taken out to go.
        /// </summary>
        public bool ReadOnly { get; set; }
    }

    /// <summary>
    /// The album's side of every move the player can make in it, and the one place that knows
    /// what filing a card actually costs.
    ///
    /// A card exists in exactly one of two places: the player's hand, as a real object out in the
    /// room, or the album, as a name in the save. Moving between them is a handover, not a copy -
    /// filing destroys the object, taking one back out builds a new one from the same prefab. The
    /// alternative, parking the object somewhere invisible, means a card that is in the album and
    /// in the room at once, and every bug that follows from that is a duplicate card.
    /// </summary>
    public class CardAlbumViewModel : ViewModel, ICardAlbumViewModel
    {
        private readonly ICardCatalog _catalog;
        private readonly ICardAlbum _album;
        private readonly CardHand _hand;
        private readonly ICardFactory _cardFactory;
        private readonly IWorldInteractionLock _worldLock;
        private readonly IAlbumSetOrder _setOrder;

        // What the list actually shows - see Sets. Optional, like the order beneath it: without it
        // the album is a Classic one and reads the order (or the bare catalog) as it always did.
        private readonly IAlbumSetList _setList;
        private readonly IPlayerStats _stats;
        private readonly IUpgradeService _upgrades;
        private readonly PermanentUpgradeDefinition _setSense;

        // The save the flip nudge is remembered in, and the coordinator told when it changes.
        // Optional the same way the room's half of the album is: a bare test scene has no save,
        // and there the nudge simply keeps offering itself.
        private readonly ISaveService<GameSave> _saveService;
        private readonly ISaveCoordinator _saveCoordinator;

        private readonly ReactiveProperty<bool> _isOpen = new ReactiveProperty<bool>(false);

        private IDisposable _worldHandle;
        private bool _readOnlyRequested;

        public event Action<string> AlbumChanged;

        public IReadOnlyReactiveProperty<bool> IsOpen => _isOpen;

        /// <summary>
        /// Whether the album may be changed at all.
        ///
        /// True either because it was asked for that way (the main menu) or because the pieces a
        /// move needs are simply not in this scene: filing a card destroys an object in the room
        /// and taking one back out builds a new one, so without a hand and a card factory there is
        /// no honest way to do either. Read as a belt-and-braces check rather than trusting the
        /// flag alone, because the failure it prevents is a null reference mid-drag.
        /// </summary>
        public bool IsReadOnly => _readOnlyRequested || _hand == null || _cardFactory == null;

        /// <summary>
        /// The final card as it sits in the endgame set's one slot, or <see cref="CardRef.None"/>
        /// while it is still out in the world. Filed, it means the game has been finished.
        /// </summary>
        public CardRef EndgameCard
        {
            get
            {
                CardSetDefinition endgame = EndgameSet;
                return endgame == null ? CardRef.None : _album.GetPlacement(endgame.SetId, 0);
            }
        }

        public bool IsEndgameCardFiled => EndgameCard.IsValid;

        // Drawn from the set list service, which in a Classic game is the alphabetical order passed
        // straight through and in a Discovery game is the sets found so far, in the player's order.
        // Read afresh each time the buttons are built. Without the list service it falls back to
        // the order, and without that to the plain catalog order, exactly as it did before modes.
        public IReadOnlyList<CardSetDefinition> Sets =>
            _setList != null ? _setList.Sets
            : _setOrder != null ? _setOrder.GetOrderedSets()
            : _catalog.Sets;

        public bool IsDiscovery => _setList != null && _setList.IsDiscovery;

        public int DiscoveredCount => _setList != null ? _setList.DiscoveredCount : CountCollectionSets();

        public int TotalCount => _setList != null ? _setList.TotalCount : CountCollectionSets();

        // Discovery only, and deliberately not refused in the read-only album: the order of the
        // list is not part of the collection, so arranging it from the menu changes nothing a
        // display case is there to protect.
        public bool CanReorderSets => IsDiscovery;

        // The one set flagged out of the collection - the endgame set. Found by the flag rather than
        // by id so nothing here has to be told which set it is.
        public CardSetDefinition EndgameSet
        {
            get
            {
                foreach (CardSetDefinition set in _catalog.Sets)
                {
                    if (set != null && !set.CountsTowardCollection && set.CardCount > 0)
                        return set;
                }

                return null;
            }
        }

        public bool HoldsEndgameCard
        {
            get
            {
                CardSetDefinition endgame = EndgameSet;
                if (endgame == null || _hand == null)
                    return false;

                foreach (Card card in _hand.Cards)
                {
                    if (card != null && card.Identity != null && card.Identity.SetId == endgame.SetId)
                        return true;
                }

                return false;
            }
        }

        public CardHand Hand => _hand;

        public ICardAlbum Album => _album;

        public CardArtworkResolver Artwork { get; }

        // The room's half of the album - the hand a card is filed from, the factory that rebuilds
        // one taken back out, the lock that holds the room still - is optional so the same view
        // model can serve the menu's read-only album, where none of it exists. In the gameplay
        // scene all three are bound and the album behaves exactly as it always has.
        [Inject]
        public CardAlbumViewModel(
            ICardCatalog catalog,
            ICardAlbum album,
            [InjectOptional] CardHand hand,
            [InjectOptional] ICardFactory cardFactory,
            [InjectOptional] IWorldInteractionLock worldLock,
            [InjectOptional] IAlbumSetOrder setOrder,
            [InjectOptional] IPlayerStats stats,
            [InjectOptional] IUpgradeService upgrades,
            [InjectOptional] UpgradeCatalog upgradeCatalog,
            [InjectOptional] ISaveService<GameSave> saveService = null,
            [InjectOptional] ISaveCoordinator saveCoordinator = null,
            [InjectOptional] IAlbumSetList setList = null)
        {
            _catalog = catalog;
            _album = album;
            _hand = hand;
            _cardFactory = cardFactory;
            _worldLock = worldLock;
            _setOrder = setOrder;
            _setList = setList;
            _stats = stats;
            _upgrades = upgrades;
            _saveService = saveService;
            _saveCoordinator = saveCoordinator;

            // Optional the same way the set order is: the menu's display-case album is built in a
            // context with no upgrade system, and there it simply never pulses.
            _setSense = upgradeCatalog != null
                ? upgradeCatalog.FindPermanent(PermanentUpgradeKind.HandSetSense)
                : null;

            Artwork = new CardArtworkResolver(catalog);
            _album.PageChanged += OnAlbumPageChanged;
        }

        public override UniTask Initialize(IViewModelInitData viewModelInitData)
        {
            if (viewModelInitData is CardAlbumViewModelInitData initData)
                _readOnlyRequested = initData.ReadOnly;

            return base.Initialize(viewModelInitData);
        }

        public void Open()
        {
            if (_isOpen.Value)
                return;

            // No room to take in the menu, so nothing to ask for and nothing to hold.
            if (_worldLock != null)
            {
                // Do not open on top of something that already holds the room - a card close-up,
                // the upgrades screen, the pause menu. Matches the upgrades screen's own guard.
                if (_worldLock.IsLocked)
                    return;

                // Taken before the view is told, so the frame the album appears on is already a
                // frame the room is not listening in.
                _worldHandle = _worldLock.Acquire(this);
            }

            _isOpen.Value = true;
        }

        public void Close()
        {
            if (!_isOpen.Value)
                return;

            _isOpen.Value = false;
            ReleaseWorld();
        }

        /// <summary>
        /// Whether the flip has already been learned. Read straight off the live save rather than
        /// cached, so the nudge goes away the moment the first flip records it - and stays away on
        /// every later launch. Reads false while there is no save to ask, which errs towards
        /// teaching rather than towards silence.
        /// </summary>
        public bool HasFlippedCard => _saveService?.CurrentSave?.HasFlippedCard ?? false;

        public void MarkCardFlipped()
        {
            GameSave save = _saveService?.CurrentSave;
            if (save == null || save.HasFlippedCard)
                return;

            save.HasFlippedCard = true;
            _saveCoordinator?.MarkDirty();
        }

        public int CountFiled(string setId) => _album.CountCorrect(setId);

        public CardSetDefinition FindSet(string setId) =>
            string.IsNullOrEmpty(setId) ? null : _catalog.FindSet(setId);

        /// <summary>
        /// Every card in the hand, not only the one on top: the player opened the album carrying
        /// all of them, and asking them to cycle each card to the top before its category would
        /// appear would turn a discovery into a chore.
        ///
        /// Refused in the read-only album, which has no hand, and wherever the hand is missing. The
        /// list service does the rest - which sets count, what is already listed, what order a batch
        /// goes in, and telling the save.
        /// </summary>
        public IReadOnlyList<CardSetDefinition> DiscoverFromHand()
        {
            if (_setList == null || !IsDiscovery || IsReadOnly || _hand == null
                || _hand.Cards.Count == 0)
            {
                return Array.Empty<CardSetDefinition>();
            }

            var setIds = new List<string>(_hand.Cards.Count);

            foreach (Card card in _hand.Cards)
            {
                string setId = card != null && card.Identity != null ? card.Identity.SetId : null;
                if (!string.IsNullOrEmpty(setId))
                    setIds.Add(setId);
            }

            return _setList.Discover(setIds);
        }

        /// <summary>
        /// The move itself is the list service's, which also marks the save dirty. In the room that
        /// is all it needs: the auto-save and the quit write pick it up, each capturing the room
        /// first, and when the room is written stays theirs to decide - not every drag's.
        ///
        /// The menu's display case is different. No game is being played behind it, so nothing else
        /// the player does there is going to make a write soon - a reorder left only marked would
        /// sit in memory until the auto-save interval or the quit, and a crash in between would
        /// quietly undo it. So there it asks for an ordinary write straight away. Not forced: it is
        /// skipped if something already wrote the change, it waits out a write in flight or a slot
        /// change, and it captures whatever contributors are registered, which in the menu is none.
        /// Not awaited either - the drop must not wait on the disk, and a failed write leaves the
        /// save dirty for the next one to retry, as every other failed write does.
        /// </summary>
        public bool MoveSet(string setId, int index)
        {
            if (!CanReorderSets || !_setList.Move(setId, index))
                return false;

            if (IsReadOnly && _saveCoordinator != null)
                _saveCoordinator.SaveNow().Forget();

            return true;
        }

        // Every set that counts toward the collection, for when no list service is bound: a bare
        // album lists all of them, so all of them are "found".
        private int CountCollectionSets()
        {
            int count = 0;

            foreach (CardSetDefinition set in _catalog.Sets)
            {
                if (set != null && set.CountsTowardCollection)
                    count++;
            }

            return count;
        }

        /// <summary>
        /// Whether a set's button should breathe - "Set sense", bought once, marking the sets the
        /// player is carrying a card from. Any card from the set counts, filed twin or not: the
        /// point is to find where what is in hand belongs, not to grade it.
        /// </summary>
        public bool ShouldPulseSet(string setId)
        {
            if (_hand == null || string.IsNullOrEmpty(setId) || !HasSetSense)
                return false;

            foreach (Card card in _hand.Cards)
            {
                if (card == null || card.Identity == null || card.Identity.SetId != setId)
                    continue;

                // Only a card the set still wants. Roughly a third of the collection is authored
                // twice, so a player walking around with a duplicate would otherwise have that
                // set breathing at them for the rest of the game, pointing at a page where there
                // is nothing left to do - and a mark that is always on stops being a mark.
                if (_album != null && _album.Contains(CardRef.From(card.Identity)))
                    continue;

                return true;
            }

            return false;
        }

        // Read live rather than cached: the upgrade can be bought while the album is closed, and
        // the answer is one dictionary lookup behind a definition found once at construction.
        private bool HasSetSense =>
            _upgrades != null && _setSense != null && _upgrades.GetLevel(_setSense) >= 1;

        public bool TryFile(IAlbumCardSource source, AlbumCardSlot slot)
        {
            // A display-case album refuses every move. The drag controller is switched off in that
            // mode as well, so this is the second lock on the same door rather than the only one.
            if (IsReadOnly)
                return false;

            if (slot == null || !slot.IsUsable)
                return false;

            // The slot's own picture and the album are kept in step, but the album is the one
            // that decides - a slot that has fallen behind must not be talked into a second card.
            if (_album.GetPlacement(slot.PageSetId, slot.SlotIndex).IsValid)
                return false;

            switch (source)
            {
                case AlbumHandCard handCard:
                    return FileFromHand(handCard, slot);

                case AlbumCardSlot origin:
                    return MoveBetweenSlots(origin, slot);

                default:
                    Debug.LogError(
                        $"[{nameof(CardAlbumViewModel)}] Nothing knows how to file a card from " +
                        $"'{source?.GetType().Name ?? "null"}'.");

                    return false;
            }
        }

        public bool TryReturnToHand(AlbumCardSlot slot)
        {
            if (IsReadOnly)
                return false;

            // Once originals and duplicate boxes are both complete the album is sealed - the game
            // is ending, so no card is ever lifted back out.
            if (IsCollectionComplete())
                return false;

            if (slot == null || slot.IsEmpty)
                return false;

            // The hand is the constraint, and it is a real one: ten cards is ten cards, and the
            // album is not allowed to hand over an eleventh. The card stays filed.
            if (!_hand.HasRoom)
                return false;

            CardRef card = slot.Card;
            Card prefab = Artwork.ResolvePrefab(card);

            if (prefab == null)
                return false;

            Card spawned = _cardFactory.Create(
                prefab, _hand.transform.position, _hand.transform.rotation);

            if (spawned == null)
                return false;

            // The album gives the card up before the hand takes it, and that order matters to
            // anything watching. The other way round there was a moment where the same card was
            // both filed and in hand, and the duplicate service - which recomputes on the hand's
            // Changed event - read it: a card is a spare when the hand holds more copies than the
            // album still needs, and the album appeared to need none because it still had this
            // one. So lifting any card back out of the album announced it as a freshly found
            // duplicate and fired the "put spares in the box" hint, on a card that was not a
            // spare at all.
            _album.Take(slot.PageSetId, slot.SlotIndex);

            if (!_hand.PickUp(spawned))
            {
                // Unreachable: HasRoom was checked above, and spawning a card cannot fill the
                // hand. Guarded all the same, and by putting the card back rather than only
                // destroying the spawn - with the take already done, dropping it here would lose
                // the card from the collection outright, which is far worse than the refusal this
                // branch is reporting.
                _album.Place(slot.PageSetId, slot.SlotIndex, card);
                UnityEngine.Object.Destroy(spawned.gameObject);
                return false;
            }

            return true;
        }

        public void PromoteToTop(Card worldCard)
        {
            if (worldCard != null && _hand != null)
                _hand.BringToTop(worldCard);
        }

        public override void Dispose()
        {
            _album.PageChanged -= OnAlbumPageChanged;
            ReleaseWorld();

            base.Dispose();
        }

        private bool FileFromHand(AlbumHandCard handCard, AlbumCardSlot slot)
        {
            Card worldCard = handCard.WorldCard;
            CardRef card = handCard.Card;

            if (worldCard == null || !card.IsValid)
                return false;

            // Out of the hand first. If this fails the card was never really held and nothing
            // has happened yet, which is the only ordering that cannot lose a card.
            if (!_hand.TryRemove(worldCard))
                return false;

            _album.Place(slot.PageSetId, slot.SlotIndex, card);
            UnityEngine.Object.Destroy(worldCard.gameObject);

            return true;
        }

        private bool MoveBetweenSlots(AlbumCardSlot origin, AlbumCardSlot slot)
        {
            if (origin == slot)
                return false;

            CardRef card = _album.Take(origin.PageSetId, origin.SlotIndex);
            if (!card.IsValid)
                return false;

            _album.Place(slot.PageSetId, slot.SlotIndex, card);
            return true;
        }

        // Every counting card sitting in its slot. Read straight off the album and catalog rather
        // than the stats snapshot, so the seal takes effect the instant the last card lands.
        private bool IsCollectionComplete()
        {
            // The stats snapshot includes both destinations and updates on album/container changes.
            // Keep the old album-only calculation as a fallback for isolated UI test scenes where
            // the gameplay stats service is intentionally absent.
            if (_stats != null && _stats.TotalCards > 0)
                return _stats.CorrectlyPlacedCards >= _stats.TotalCards;

            int total = 0;
            int correct = 0;

            foreach (CardSetDefinition set in _catalog.Sets)
            {
                if (set == null || !set.CountsTowardCollection)
                    continue;

                total += set.CardCount;
                correct += _album.CountCorrect(set.SetId);
            }

            return total > 0 && correct >= total;
        }

        private void OnAlbumPageChanged(string setId) => AlbumChanged?.Invoke(setId);

        private void ReleaseWorld()
        {
            _worldHandle?.Dispose();
            _worldHandle = null;
        }
    }
}
