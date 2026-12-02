using System;
using CardsChaos.Cards;
using CardsChaos.Cards.Album;
using UnityEngine;
using Vesolovsky.Core.Services.Save;
using Vesolovsky.Game.Services.Save;
using Zenject;

namespace Vesolovsky.Game.Services.Hidden
{
    /// <summary>
    /// The hidden-card challenge: every card in the room wears one cover until the player picks it
    /// up, and what they pick up they keep.
    ///
    /// Written as a pass that re-states the answer for every card rather than as something that
    /// tracks changes, for the same reason the duplicate shading next door is: there is then no
    /// second copy of the truth here to drift away from the cards themselves. The pass is cheap to
    /// the point of being hard to measure - a card that is already right costs a bool compare, and
    /// a card that is wrong costs one reference assignment on its renderer - and it only runs on
    /// the frames something says it might matter.
    ///
    /// The pass can also be run in any order relative to the save load, which is what makes it
    /// safe. Loading marks the cards the player had already turned over as known, and a known card
    /// refuses to be hidden; so whether the load happens before this pass or after it, the room
    /// settles on the same answer, and the save never has to be sequenced against the room.
    ///
    /// Every read goes to the save afresh rather than being taken at construction, because the
    /// scene is built before the load finishes - the same reason <see cref="Upgrades.AlbumSetList"/>
    /// gives. Until there is a save to ask, the answer is "not a hidden game", which leaves the
    /// room exactly as authored.
    /// </summary>
    public class HiddenCardMode : IHiddenCards, IInitializable, IDisposable, ITickable
    {
        private readonly ISaveService<GameSave> _saveService;
        private readonly ICardCatalog _catalog;
        private readonly CardHiddenLook _look;

        // Cached so walking the room does not allocate a delegate per pass, the same reason the
        // duplicate shading caches its own.
        private readonly Action<CardRef, Card> _applyToCard;

        private bool _dirty = true;

        // So the one thing that can silently defeat the whole mode - no cover material assigned -
        // is said once, loudly, instead of looking like the option simply not working.
        private bool _warnedAboutMaterial;

        // Read once at the top of a pass rather than per card: the whole room gets one answer.
        private bool _enabledThisPass;

        [Inject]
        public HiddenCardMode(
            ISaveService<GameSave> saveService,
            ICardCatalog catalog,
            [InjectOptional] CardHiddenLook look)
        {
            _saveService = saveService;
            _catalog = catalog;
            _look = look;

            _applyToCard = ApplyToCard;
        }

        public bool Enabled
        {
            get
            {
                GameSave save = _saveService?.CurrentSave;
                return save != null && save.HiddenCards;
            }
        }

        public void Initialize()
        {
            // A card joining or leaving the room, which includes the whole room arriving as a save
            // is applied. Static, so it is unsubscribed in Dispose or it outlives the scene - and
            // with domain reload off, the play session too.
            CardRegistry.Changed += MarkDirty;

            // The save service's own events, not the slot service's: a slot only ever changes
            // from the menu, so ActiveSlotChanged can never fire while a room is alive. These two
            // are raised wherever the loaded save is replaced or dropped - including the one case
            // that matters here, a save finishing its load after the scene has already been
            // built, which is what pressing Play straight into the room does.
            if (_saveService != null)
            {
                _saveService.SlotChanged += OnSaveReplaced;
                _saveService.Cleared += OnSaveReplaced;
            }

            MarkDirty();
        }

        public void Dispose()
        {
            CardRegistry.Changed -= MarkDirty;

            if (_saveService != null)
            {
                _saveService.SlotChanged -= OnSaveReplaced;
                _saveService.Cleared -= OnSaveReplaced;
            }
        }

        public void MarkDirty() => _dirty = true;

        public void Tick()
        {
            if (!_dirty)
                return;

            _dirty = false;
            Apply();
        }

        public bool ShouldHide(Card card)
        {
            if (card == null || !Enabled)
                return false;

            return IsHideable(card);
        }

        private void OnSaveReplaced() => MarkDirty();

        private void Apply()
        {
            _enabledThisPass = Enabled;

            // An ordinary game never visits the room at all. This is the common case by a long
            // way, and it is the reason the pass can afford to be unconditional in the other.
            if (!_enabledThisPass)
                return;

            // Hiding a card points its renderer at the shared cover material. Without one there
            // is nothing to point at, so every card would quietly stay as it is and the option
            // would look broken rather than unconfigured.
            if (_look?.Material == null && !_warnedAboutMaterial)
            {
                _warnedAboutMaterial = true;
                Debug.LogError(
                    $"[{nameof(HiddenCardMode)}] This game is being played with hidden cards, but " +
                    $"the {nameof(CardHiddenLook)} on the scene's CardsInstaller has no Material, " +
                    "so nothing can be hidden. Assign M_Card_Hidden to Hidden Look > Material.");
            }

            CardRegistry.ForEach(_applyToCard);
        }

        private void ApplyToCard(CardRef key, Card card)
        {
            // A card in the player's hands belongs to the reveal, which keeps it covered for the
            // whole flight and uncovers it under its own burning shell. This pass stating an
            // answer for it would pull the cover off mid-air.
            if (card.IsHeld || card.IsRevealing)
                return;

            card.SetHidden(IsHideable(card));
        }

        /// <summary>
        /// Whether this card is one the challenge covers, assuming the challenge is on. A card the
        /// player is holding is theirs; a card they have already held is known, and the card itself
        /// refuses to go back under in any case; and a card that is not part of the collection is
        /// not part of the puzzle.
        /// </summary>
        private bool IsHideable(Card card)
        {
            if (card.IsHeld || card.IsKnown || card.Identity == null)
                return false;

            // The endgame card sits in the room behind its door, active, with an identity like any
            // other - so a blanket pass would put the finale under a cover and slide it into reach
            // as a question mark. CountsTowardCollection is the project's existing word for "not
            // part of the sorting game" and already singles it out, so no new flag is authored.
            CardSetDefinition set = _catalog?.FindSet(card.Identity.SetId);
            return set == null || set.CountsTowardCollection;
        }
    }
}
