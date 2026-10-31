using System.Collections.Generic;
using PrimeTween;
using RoboRyanTron.SearchableEnum;
using UnityEngine;
using UnityEngine.Serialization;
using Vesolovsky.Core.Audio;
using Zenject;

namespace CardsChaos.Cards
{
    public enum CardHandLayout
    {
        /// <summary>Squared up in a corner, one card on top of the next. The resting state.</summary>
        Pile,

        /// <summary>Spread out to be read. Costs most of the bottom of the screen.</summary>
        Fan,
    }

    /// <summary>
    /// Holds picked up cards, either squared into a corner pile or fanned out for reading.
    ///
    /// Index 0 is the top of the pile and the leftmost card of the fan; new cards enter there.
    /// The selection is kept as a reference rather than an index because the order changes under
    /// it - cycling the pile moves every card by one slot, and a selection tied to a slot would
    /// appear to jump to a different card each notch of the wheel.
    /// </summary>
    [AddComponentMenu("CardsChaos/Card Hand")]
    public class CardHand : MonoBehaviour
    {
        [Header("Anchors")]
        [Tooltip("Where the pile rests. Its +Z must point away from the viewer.")]
        [SerializeField] private Transform pileAnchor;

        [FormerlySerializedAs("anchor")]
        [Tooltip("Where the fan sits once TAB opens it. Same +Z rule as the pile.")]
        [SerializeField] private Transform fanAnchor;

        [Tooltip("Where a card sits while being inspected. Same +Z rule again; " +
                 "the closer it is to the camera the larger the card reads.")]
        [SerializeField] private Transform inspectAnchor;

        [Header("Pile Layout")]
        [Tooltip("How far each card is nudged along from the one below it. Enough that every " +
                 "card in the pile shows an edge, not so much that the pile becomes a fan.")]
        [SerializeField] private Vector2 pileStep = new Vector2(0.0022f, 0.0016f);

        [Tooltip("Degrees each card is turned from the one below it, so the stack looks put " +
                 "down by hand rather than machined.")]
        [SerializeField] private float pileAngleStep = 1.1f;

        [SerializeField] private float pileDepthStep = 0.0008f;

        [Header("Fan Layout")]
        [SerializeField] private int slotCount = 10;
        [SerializeField] private float arcRadius = 0.25f;
        [SerializeField] private float anglePerCard = 9f;
        [SerializeField] private float maxFanAngle = 40f;
        [SerializeField] private float depthStep = 0.004f;

        [Header("Selection")]
        [SerializeField] private float selectedLift = 0.015f;
        [SerializeField] private float selectedPull = 0.01f;

        [Header("Animation")]
        [SerializeField] private float moveDuration = 0.35f;
        [SerializeField, SearchableEnum] private Ease moveEase = Ease.OutQuint;

        [Header("Cycling")]
        [Tooltip("How long a card takes to travel from one end of the pile to the other.")]
        [SerializeField] private float cycleDuration = 0.4f;

        [Tooltip("How far the travelling card swings clear of the stack on its way round, in " +
                 "the anchor's own space. Mostly sideways, so the card passes beside the pile " +
                 "rather than through it.")]
        [SerializeField] private Vector3 cycleArc = new Vector3(0.05f, 0.015f, -0.02f);

        [SerializeField, SearchableEnum] private Ease cycleEase = Ease.InOutQuad;

        [Header("Throw")]
        [SerializeField] private float throwSpeed = 1.2f;
        [SerializeField] private float throwLift = 0.35f;
        [SerializeField] private float throwSpin = 6f;

        private readonly List<Card> _cards = new List<Card>();
        private Card _selected;
        private CardHandLayout _layout = CardHandLayout.Pile;

        private IAudioService _audioService;

        [Inject]
        private void Inject(IAudioService audioService)
        {
            _audioService = audioService;
        }

        /// <summary>
        /// Raised whenever the hand gains, loses or reorders a card. The album mirrors the pile
        /// as UI while it is open and has no other way to notice a card leaving.
        /// </summary>
        public event System.Action Changed;

        /// <summary>
        /// Raised when the wheel carries one card from one end of the hand to the other, with the
        /// card that made the journey. The album animates that card travelling across rather than
        /// sliding straight through the others, the way the room's pile does.
        /// </summary>
        public event System.Action<Card> Cycled;

        /// <summary>
        /// Raised when a pickup is turned away because the hand is already full. Nothing changes in
        /// the hand; it exists so the HUD can flinch the count and say why the card stayed down.
        /// </summary>
        public event System.Action PickUpRejected;

        /// <summary>
        /// Raised with the card just thrown out of the hand and back onto the floor. Fires only on
        /// an actual throw, not on the many other ways a card leaves the hand (filed, inspected).
        /// </summary>
        public event System.Action<Card> Thrown;

        /// <summary>Raised with a card just taken off the floor into the hand by a successful pickup.</summary>
        public event System.Action<Card> PickedUp;

        public bool IsFull => _cards.Count >= slotCount;

        public bool HasRoom => _cards.Count < slotCount;

        /// <summary>
        /// How many cards the hand can hold. The Extra Card Slot upgrade raises it; the base value
        /// is the one authored on the prefab. Lowering it below what is already held is allowed -
        /// nothing is thrown away, the hand just refuses new cards until it drains back under.
        /// </summary>
        public int SlotCount
        {
            get => slotCount;
            set => slotCount = Mathf.Max(0, value);
        }

        /// <summary>Free slots right now - what the magnet may fill.</summary>
        public int FreeSlots => Mathf.Max(0, slotCount - _cards.Count);

        /// <summary>Index 0 is the top of the pile, same order the pile is drawn in.</summary>
        public IReadOnlyList<Card> Cards => _cards;

        public CardHandLayout Layout => _layout;

        public Card SelectedCard => _selected;

        private Transform ActiveAnchor => _layout == CardHandLayout.Fan ? fanAnchor : pileAnchor;

        /// <summary>
        /// Takes a card off the floor. Returns false when there is no room - the hand never
        /// throws one away to make space, because the player did not ask for that.
        /// </summary>
        public bool PickUp(Card card)
        {
            if (card == null || card.IsHeld)
                return false;

            Transform anchor = ActiveAnchor;
            if (anchor == null)
            {
                Debug.LogError($"No anchor assigned for the {_layout} layout; cards cannot be " +
                               "picked up until one is.", this);

                return false;
            }

            if (IsFull)
            {
                Debug.LogWarning(
                    $"Hand is full ({_cards.Count}/{slotCount}); '{card.name}' stays on the floor.",
                    this);

                PickUpRejected?.Invoke();
                return false;
            }

            // Lifting a card out of a standing house of cards brings the rest of it down. Fired
            // before the card is reparented into the hand, while it is still sitting in the house
            // at its authored pose so the house can tell it is being taken from a whole structure.
            card.House?.OnMemberPickedUp(card);

            card.AttachTo(anchor);
            _cards.Insert(0, card);

            // The newest card takes the selection at once. A card picked up into an empty hand, or
            // taken back out of the album, is the one the player means to act on next, and leaving
            // the hand with nothing selected until the cursor happened to find a card was a gap -
            // the wheel and the skills all read the selection.
            Claim(card);
            Relayout();
            Changed?.Invoke();
            PickedUp?.Invoke(card);
            _audioService?.Play(AudioSFXKey.CardPickUp);

            // A card that was lying hidden turns over on the way in. Handed the flight time
            // because the hand is the only thing that knows it, and because the turn should be
            // finishing as the card arrives rather than starting then. Does nothing at all for an
            // ordinary card, which is every card in every game not playing the hidden
            // challenge - and nothing for a hand restored from a save, which comes in through
            // AttachTo without ever passing here.
            card.PlayReveal(moveDuration);
            return true;
        }

        /// <summary>
        /// Lifts a card out of the hand without throwing it, for something else to take
        /// ownership of - the album filing it away, and giving it back later.
        ///
        /// The card is left parentless, still kinematic and still where it was: the caller is
        /// expected to destroy it or drive it somewhere, and until it does nothing else will.
        /// </summary>
        public bool TryRemove(Card card)
        {
            int index = _cards.IndexOf(card);
            if (index < 0)
                return false;

            _cards.RemoveAt(index);

            // Same rule as throwing: the card that slid into the gap is what the player is
            // looking at now, and an empty hand has nothing to look at.
            if (_selected == card)
                Claim(_cards.Count > 0 ? _cards[Mathf.Min(index, _cards.Count - 1)] : null);

            card.StopAnimation();
            card.transform.SetParent(null, worldPositionStays: true);

            Relayout();
            Changed?.Invoke();
            return true;
        }

        /// <summary>Points the selection at a card the cursor found, or clears it on null.</summary>
        public void Select(Card card)
        {
            SetSelected(card != null && _cards.Contains(card) ? card : null);
        }

        /// <summary>Steps the selection along the hand. Used by the close-up to look at the next card.</summary>
        public void SelectNeighbour(int delta)
        {
            int count = _cards.Count;
            if (count == 0)
                return;

            int index = _selected != null ? _cards.IndexOf(_selected) : -1;

            // No selection yet, so a step in either direction should land on an end card rather
            // than on whatever sits next to slot zero.
            index = index < 0
                ? (delta > 0 ? 0 : count - 1)
                : ((index + delta) % count + count) % count;

            SetSelected(_cards[index]);
        }

        public void ThrowSelected()
        {
            int index = _selected != null ? _cards.IndexOf(_selected) : -1;
            if (index < 0)
                return;

            Card thrown = _cards[index];
            _selected = null;
            ThrowAt(index);

            // The card behind the one just thrown slides into the empty slot, and that is what
            // the player is looking at next - so clearing out a run of cards never has to go back
            // to the mouse between throws. At the end of the hand there is nothing behind, so the
            // new last card takes over instead.
            if (_cards.Count > 0)
                Claim(_cards[Mathf.Min(index, _cards.Count - 1)]);

            Relayout();
            Changed?.Invoke();
            Thrown?.Invoke(thrown);
            _audioService?.Play(AudioSFXKey.CardThrow);
        }

        /// <summary>
        /// Walks the wheel one card through the hand.
        ///
        /// In the pile that means turning the stack over, which brings a different card to the
        /// top - and the top of the pile is what the player is looking at, so it takes the
        /// selection with it. The fan has no stack to turn, so there the selection simply walks
        /// along the spread. Either way one notch means one card, and either way the wheel is a
        /// way to pick a card out without having to point at it.
        /// </summary>
        public void Step(int direction)
        {
            if (direction == 0 || _cards.Count == 0)
                return;

            if (_layout == CardHandLayout.Fan)
            {
                // Fanned out, the wheel walks the selection along the spread; SelectNeighbour ->
                // SetSelected plays the fan's own select sound, not the pile's scroll tick.
                SelectNeighbour(direction);
                return;
            }

            // In the pile the wheel turns the stack over. Only a real turn - more than one card -
            // gets the scroll tick; a single card has nowhere to travel but the wheel still claims it.
            if (_cards.Count > 1)
                _audioService?.Play(AudioSFXKey.CardScroll);

            Card traveller = _cards.Count > 1 ? Rotate(direction) : null;

            // Claimed before the layout is issued, so the arc the traveller gets already includes
            // the lift of being selected. Setting it afterwards would re-issue that slot as a
            // straight move and the card would cut through the stack instead of swinging past it.
            Claim(_cards[0]);
            Relayout(traveller);
            Changed?.Invoke();
        }

        /// <summary>
        /// Walks the whole hand round by one card.
        ///
        /// <see cref="Step"/> is the wheel as the room understands it, and there its meaning
        /// depends on the layout - the fan has no stack to turn, so it moves the selection
        /// instead. The album has no such choice to make: it draws the hand one way, the wheel
        /// there always means "bring a different card round", and it would be a poor joke if
        /// that stopped working because the player happened to press TAB before opening it.
        ///
        /// A pile takes the selection with it, exactly as <see cref="Step"/> does: the top of the
        /// stack is the card in play, so leaving the selection behind on a card now buried in the
        /// middle would send the player back to the room pointed at one card while holding up
        /// another. The fan does keep its selection, because there the player chose that card by
        /// pointing at it and turning the order over is not a change of mind.
        /// </summary>
        public void Cycle(int direction)
        {
            if (direction == 0 || _cards.Count < 2)
                return;

            _audioService?.Play(AudioSFXKey.CardScroll);

            Card traveller = Rotate(direction);

            // Claimed before the layout is issued, for the same reason Step does it: the arc the
            // traveller is given has to already include the lift of being the selected card.
            if (_layout == CardHandLayout.Pile)
                Claim(_cards[0]);

            Relayout(traveller);
            Cycled?.Invoke(traveller);
            Changed?.Invoke();
        }

        /// <summary>
        /// Moves a card to the top of the hand (index 0), where new and just-handled cards belong.
        /// A no-op when the card is already on top or not in the hand.
        /// </summary>
        public void BringToTop(Card card)
        {
            int index = _cards.IndexOf(card);
            if (index <= 0)
                return;

            _cards.RemoveAt(index);
            _cards.Insert(0, card);

            Relayout();
            Changed?.Invoke();
        }

        /// <summary>
        /// Rearranges the hand into a given order, animating each card to its new slot. The order
        /// must be a permutation of the cards currently held - the Hand Sort skill works out what
        /// the order should be and hands it over, keeping the sorting rule out of the hand itself.
        ///
        /// The selection is a reference, not a slot, so it survives the shuffle pointing at the
        /// same card; that card simply ends up somewhere else in the spread.
        /// </summary>
        public void Reorder(IReadOnlyList<Card> order)
        {
            if (order == null || order.Count != _cards.Count)
            {
                Debug.LogError(
                    $"[{nameof(CardHand)}] Reorder needs a permutation of the {_cards.Count} cards " +
                    $"held; got {order?.Count.ToString() ?? "null"}.", this);

                return;
            }

            // Rejected wholesale rather than partly applied: a run that repeats or drops a card
            // would leave the hand holding a different multiset than it started with, and a
            // half-sorted hand is worse than an unsorted one.
            foreach (Card card in order)
            {
                if (card == null || !_cards.Contains(card))
                {
                    Debug.LogError(
                        $"[{nameof(CardHand)}] Reorder was given a card the hand is not holding.", this);

                    return;
                }
            }

            _cards.Clear();
            _cards.AddRange(order);

            // The sort settles the selection on the top of the pile rather than following the old
            // selection off to wherever its card landed in the new order.
            Claim(_cards.Count > 0 ? _cards[0] : null);

            Relayout();
            Changed?.Invoke();
        }

        /// <summary>
        /// Rebuilds the hand from a loaded save: these cards, in this order (index 0 is the top),
        /// under this layout. Unlike <see cref="PickUp"/> this bypasses the slot limit and the
        /// one-at-a-time selection churn - it is a restore, not a run of pickups.
        /// </summary>
        public void Restore(IReadOnlyList<Card> cards, CardHandLayout layout)
        {
            _cards.Clear();
            _selected = null;
            _layout = layout;

            Transform anchor = ActiveAnchor;
            if (anchor == null)
            {
                Debug.LogError(
                    $"[{nameof(CardHand)}] No anchor for the {_layout} layout; the hand cannot be restored.",
                    this);

                return;
            }

            if (cards != null)
            {
                foreach (Card card in cards)
                {
                    if (card == null)
                        continue;

                    card.AttachTo(anchor);
                    _cards.Add(card);
                }
            }

            Claim(_cards.Count > 0 ? _cards[0] : null);

            // Snap each card straight to its slot instead of tweening: a restored hand should
            // already be arranged, not seen flying in from the anchor on the first frame.
            for (int i = 0; i < _cards.Count; i++)
                _cards[i].MoveTo(SlotPosition(i, _cards[i] == _selected), SlotRotation(i), 0f, moveEase);

            Changed?.Invoke();
        }

        /// <summary>Swaps between the corner pile and the spread out fan.</summary>
        public void ToggleLayout()
        {
            _layout = _layout == CardHandLayout.Pile ? CardHandLayout.Fan : CardHandLayout.Pile;

            _audioService?.Play(_layout == CardHandLayout.Fan
                ? AudioSFXKey.HandToFan
                : AudioSFXKey.HandToPile);

            // The pile has one rule about the selection: the card on top is the one the player is
            // looking at, which is why turning the stack over takes the selection with it. Coming
            // back from the fan with a card from along the spread still selected would break that,
            // leaving the lift on a card buried in the stack - so the top takes it back.
            //
            // Claimed rather than selected, and before the relayout below, so the lift is part of
            // the move the cards are about to make instead of a second one issued on top of it.
            if (_layout == CardHandLayout.Pile && _cards.Count > 0)
                Claim(_cards[0]);

            Transform anchor = ActiveAnchor;
            if (anchor == null)
                return;

            // Reparented where they stand, so the relayout below tweens them across from wherever
            // the old anchor had them rather than snapping them to the new one first.
            foreach (Card card in _cards)
                card.transform.SetParent(anchor, worldPositionStays: true);

            Relayout();
        }

        /// <summary>
        /// Lifts the selected card out of the hand and onto the inspect anchor. The caller
        /// drives its transform from there, so any running slot tween is cancelled.
        /// </summary>
        public Card PresentForInspect()
        {
            Card card = _selected;
            if (card == null || inspectAnchor == null)
                return null;

            card.StopAnimation();

            // Going up to be read, so any turn still running is finished rather than played out
            // under the reading light. Card.SetInspected does this too; doing it here as well
            // means the card is already whole by the time the close-up measures it.
            card.FinishReveal();

            card.transform.SetParent(inspectAnchor, worldPositionStays: true);

            return card;
        }

        /// <summary>Drops the inspected card back into the hand.</summary>
        public void ReturnFromInspect(Card card)
        {
            Transform anchor = ActiveAnchor;

            if (card == null || anchor == null)
                return;

            card.transform.SetParent(anchor, worldPositionStays: true);
            Relayout();
        }

        /// <summary>
        /// Turns the stack over by one card and hands back the one that made the journey. The
        /// caller lays the hand out afterwards, so the selection can be settled first - the
        /// travelling card is usually the newly selected one, and re-issuing its slot to add the
        /// lift would throw away the arc it was given.
        /// </summary>
        private Card Rotate(int direction)
        {
            // One card has nowhere to go, and none at all has nothing to send.
            if (_cards.Count < 2)
                return null;

            Card traveller;

            if (direction > 0)
            {
                traveller = _cards[0];
                _cards.RemoveAt(0);
                _cards.Add(traveller);
            }
            else
            {
                int last = _cards.Count - 1;
                traveller = _cards[last];
                _cards.RemoveAt(last);
                _cards.Insert(0, traveller);
            }

            return traveller;
        }

        private void SetSelected(Card card)
        {
            if (_selected == card)
                return;

            Card previous = _selected;
            Claim(card);

            // Selecting a card in the fan - reached by the wheel or by pointing at it - gets the
            // fan's own select sound. The pile has no per-card select sound like this; its wheel
            // plays the scroll tick in Step instead, so this is gated to the fan layout.
            if (card != null && _layout == CardHandLayout.Fan)
                _audioService?.Play(AudioSFXKey.CardSelectFan);

            // Only the two cards whose lift changed are re-issued. A full relayout here would
            // restart the slot tween on every card in hand every time the cursor crossed one,
            // and the hand would feel like it was wading.
            ReissueSlot(previous);
            ReissueSlot(card);
        }

        /// <summary>
        /// Moves the selection, leaving every slot tween alone.
        ///
        /// No outline goes with it. A card in hand is already picked out by being lifted out of
        /// the pile, and a ring on top of that only competes with the artwork the player is
        /// trying to read. The outline stays a floor-only affordance.
        /// </summary>
        private void Claim(Card card)
        {
            _selected = card;
        }

        private void ReissueSlot(Card card)
        {
            if (card == null)
                return;

            int index = _cards.IndexOf(card);
            if (index < 0)
                return;

            card.MoveTo(SlotPosition(index, card == _selected), SlotRotation(index),
                moveDuration, moveEase);
        }

        private void ThrowAt(int index)
        {
            if (index < 0 || index >= _cards.Count)
                return;

            Transform anchor = ActiveAnchor;
            Card card = _cards[index];
            _cards.RemoveAt(index);

            Vector3 direction = (anchor.forward + anchor.up * throwLift).normalized;
            card.Release(direction * throwSpeed, Random.onUnitSphere * throwSpin);
        }

        /// <param name="traveller">
        /// The one card taking the long way round, if any. Everything else slides straight to
        /// its slot.
        /// </param>
        private void Relayout(Card traveller = null)
        {
            for (int i = 0; i < _cards.Count; i++)
            {
                Card card = _cards[i];
                bool selected = card == _selected;

                Vector3 position = SlotPosition(i, selected);
                Quaternion rotation = SlotRotation(i);

                if (card == traveller)
                    card.ArcTo(position, rotation, cycleArc, cycleDuration, cycleEase);
                else
                    card.MoveTo(position, rotation, moveDuration, moveEase);
            }
        }

        private Vector3 SlotPosition(int index, bool selected)
        {
            Vector3 position = _layout == CardHandLayout.Fan
                ? FanPosition(index)
                : PilePosition(index);

            if (selected)
                position += new Vector3(0f, selectedLift, -selectedPull);

            return position;
        }

        private Quaternion SlotRotation(int index)
        {
            // Face the viewer (the mesh front is +Z), then tilt along the layout. The pile turns
            // by stack level rather than by index, for the same reason PilePosition places by it -
            // so index 0 lands where the top card sits.
            float roll = _layout == CardHandLayout.Fan
                ? -FanAngle(index)
                : -pileAngleStep * StackLevel(index);

            return Quaternion.AngleAxis(roll, Vector3.forward)
                   * Quaternion.AngleAxis(180f, Vector3.up);
        }

        private Vector3 PilePosition(int index)
        {
            // Placed by stack level, not by index: the pile is drawn from the bottom up, so the
            // top of it - index 0, the newest card, the one the selection and the throw target -
            // ends up at the front, nearest the camera and drawn over the rest. The cards occupy
            // exactly the same set of slots either way; laying them out by index just puts the
            // top card at the back, where it is buried and where F throws the card the player
            // cannot see.
            int level = StackLevel(index);
            return new Vector3(
                pileStep.x * level,
                pileStep.y * level,
                -level * pileDepthStep);
        }

        /// <summary>
        /// How high a card sits in the pile, counting from the bottom. Index 0 is the top, so it
        /// gets the highest level; the last card gets zero. This is what keeps the newest card on
        /// top of the stack and undisturbed as cards come and go - a throw or a pick-up leaves
        /// every other card's level unchanged.
        /// </summary>
        private int StackLevel(int index) => _cards.Count - 1 - index;

        private Vector3 FanPosition(int index)
        {
            float radians = FanAngle(index) * Mathf.Deg2Rad;

            return new Vector3(
                Mathf.Sin(radians) * arcRadius,
                Mathf.Cos(radians) * arcRadius - arcRadius,
                -index * depthStep);
        }

        private float FanAngle(int index)
        {
            int count = _cards.Count;
            if (count <= 1)
                return 0f;

            float totalAngle = Mathf.Min(maxFanAngle, anglePerCard * (count - 1));
            return -totalAngle * 0.5f + totalAngle * index / (count - 1);
        }
    }
}
