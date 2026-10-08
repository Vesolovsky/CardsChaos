using System.Collections.Generic;
using CardsChaos.Cards.Album;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using Vesolovsky.Core.Services.Input;
using Vesolovsky.Game.CommonUI;

namespace Vesolovsky.Game.Views.Album
{
    /// <summary>
    /// The album, driven with a pad.
    ///
    /// The screen keeps a pointer - the same one a mouse would move, drawn in the same place - but
    /// the player never carries it anywhere. It jumps between the only places it could usefully be:
    /// the pile - the card on top of it, or the bare pile when the hand is empty and a card is only
    /// going back there - and each slot on the spread. That is the whole reason aiming a card into
    /// a slot needs no help here, which the free-moving version would have: there is nowhere in
    /// between two slots for the pointer to be, so it cannot miss one.
    ///
    /// Everything below drives the album's existing drag controller through the same three calls a
    /// mouse makes - begin, move, end - so filing a card, taking one back and every animation
    /// around them is the code that was already there and already worked. Nothing here knows what a
    /// card is; it only knows where the pointer is and which of the two buttons is down.
    /// </summary>
    public class AlbumGamepadCursor
    {
        /// <summary>How far the stick has to go over to step the focus, and fall back under to re-arm.</summary>
        private const float StepThreshold = 0.55f;

        private const float ReArmThreshold = 0.35f;

        /// <summary>
        /// How sharply the carried card chases the slot the focus has moved to. It travels rather
        /// than teleporting, so the drag controller's own lean-into-the-motion still reads.
        /// </summary>
        private const float CarrySmoothing = 18f;

        /// <summary>
        /// A neighbour straight ahead beats a nearer one off to the side by this much. High enough
        /// that pushing the stick along a row of slots never wanders onto the row below.
        /// </summary>
        private const float OffAxisPenalty = 2.5f;

        private readonly AlbumDragController _drag;
        private readonly AlbumPageStrip _pages;
        private readonly AlbumHandFan _fan;
        private readonly AlbumFinalCardLayout _finalLayout;
        private readonly IAlbumCardInspector _inspector;
        private readonly Canvas _canvas;

        private readonly InputAction _move;
        private readonly InputAction _grab;
        private readonly InputAction _inspect;

        private readonly List<AlbumCardSlot> _slots = new List<AlbumCardSlot>();
        private readonly List<IAlbumCardSource> _anchors = new List<IAlbumCardSource>();

        // Kept for the life of the cursor rather than made each rebuild, so the focus can be held
        // on it across one - see RebuildAnchors, which recognises the anchor it was on by identity.
        private readonly EmptyPileAnchor _emptyPile = new EmptyPileAnchor();

        // Where the slots begin in the anchor list, read by FocusPile - which must not park the
        // pointer on a pile with nothing on it.
        private int _firstSlot;

        private int _focus;
        private bool _stepArmed = true;
        private bool _active;

        // The frame this cursor last took the screen over. See Tick.
        private int _activatedFrame = -1;

        private IAlbumCardSource _dragSource;
        private Vector2 _carriedAt;

        public AlbumGamepadCursor(
            AlbumDragController drag,
            AlbumPageStrip pages,
            AlbumHandFan fan,
            AlbumFinalCardLayout finalLayout,
            IAlbumCardInspector inspector,
            Canvas canvas,
            IInputActions input)
        {
            _drag = drag;
            _pages = pages;
            _fan = fan;
            _finalLayout = finalLayout;
            _inspector = inspector;
            _canvas = canvas;

            _move = input?.Find(GameInputActions.Move);
            _grab = input?.Find(GameInputActions.Interact);
            _inspect = input?.Find(GameInputActions.InspectCard);
        }

        /// <summary>True while a card is being carried, so the album can leave paging alone.</summary>
        public bool IsCarrying => _dragSource != null;

        /// <summary>
        /// While true the pointer keeps the screen but answers none of its buttons: the stick does
        /// not move it, the grab does not lift and the inspect does not open. Set by the album for
        /// as long as a category is being picked up or moved, when A means "put it down here" and
        /// the same press must not also open the card the pointer happens to rest on.
        ///
        /// Holding rather than not ticking at all, so the pointer stays drawn where it was and the
        /// button navigator stays stood down - a cursor that is simply never ticked looks exactly
        /// like one that has handed the screen back.
        /// </summary>
        public bool InputHeld { get; set; }

        /// <summary>
        /// Runs one frame of the pad's album. Call it only while the album is open and the close-up
        /// is not - the close-up is a layer above this one and owns the buttons while it is up.
        /// </summary>
        public void Tick()
        {
            if (!ActiveInputScheme.IsGamepad || _drag == null)
            {
                Deactivate();
                return;
            }

            // The finale seals the album: a full-screen blocker goes up and nothing in it may be
            // touched again. That blocker stops raycasts, which means a mouse - and means nothing
            // to this cursor, which drives the drag controller directly. So the seal is honoured
            // here by hand, or a pad could still shuffle cards about over the ending.
            if (_finalLayout != null && _finalLayout.IsSealed)
            {
                Deactivate();
                return;
            }

            RebuildAnchors();

            if (_anchors.Count == 0)
            {
                Deactivate();
                return;
            }

            if (!_active)
            {
                _active = true;

                // The album takes the pointer over from the room: it is drawn again, and the
                // navigator's button-to-button selection stands down, because on this screen the
                // thing being moved is a pointer and not a highlight.
                CustomCursor.ShowPointerOnGamepad = true;
                GamepadUiNavigator.Suspended = true;

                // Opened on the pile, every time. The card on top of it is the one the player came
                // here to file, and starting anywhere else is a walk back before they can begin.
                // Where the hand is empty this is the first slot instead, which is the only other
                // thing on the screen worth being on.
                FocusPile();

                _carriedAt = FocusPosition();
                _activatedFrame = Time.frameCount;
            }

            // See InputHeld. Nothing can be in the air here: a category cannot be picked up while a
            // card is being carried, so there is no carry for this to leave stranded.
            if (InputHeld)
            {
                CustomCursor.PointerOverridePosition = IsCarrying ? _carriedAt : FocusPosition();
                return;
            }

            StepFocus();

            // No buttons on the frame this cursor took the screen over. Whatever press brought it
            // here is still being reported for the rest of that frame, and on a pad the inspect
            // button is the button the UI submits with - so coming back to the collection from the
            // finished album's closing spread, the very press that worked the button opened the
            // close-up on whichever slot the pointer had just landed on. The album spends the
            // frame it opens on for the same reason, one level up in CardAlbumView.
            if (Time.frameCount != _activatedFrame)
            {
                DriveDrag();
                DriveInspect();
            }

            // Drawn where the focus is, or where the carried card has got to on its way there.
            CustomCursor.PointerOverridePosition = IsCarrying ? _carriedAt : FocusPosition();
        }

        /// <summary>
        /// Hands the pointer and the selection back. Called when the album closes, and whenever the
        /// player puts the pad down.
        /// </summary>
        public void Deactivate()
        {
            // A card still in the air goes home rather than vanishing with the screen.
            if (_active && _dragSource != null)
            {
                _drag.End(_dragSource, EventAt(_carriedAt));
                _dragSource = null;
            }

            _active = false;

            // Cleared whether or not this cursor thought it was running. The menu's album closes by
            // destroying itself, and anything left set here would outlive it - a menu with no card
            // selected and a pad that appears to do nothing is exactly what that looks like.
            CustomCursor.ShowPointerOnGamepad = false;
            CustomCursor.PointerOverridePosition = null;
            GamepadUiNavigator.Suspended = false;
        }

        /// <summary>
        /// The places the pointer is allowed to be: the pile, then the slots of the spread on
        /// screen - the page being read, or the closing spread's one slot. Rebuilt every frame
        /// because all of it changes underneath - a page turns, the last card leaves the hand - and
        /// ten slots is nothing to gather.
        /// </summary>
        private void RebuildAnchors()
        {
            IAlbumCardSource previous = _focus >= 0 && _focus < _anchors.Count
                ? _anchors[_focus]
                : null;

            _anchors.Clear();

            AlbumHandCard top = _fan != null ? _fan.TopCard : null;

            if (top != null)
            {
                _anchors.Add(top);
            }
            else if (_fan != null && _fan.isActiveAndEnabled && _fan.PileRect != null)
            {
                // An empty hand still needs somewhere for a card to be carried back to. A mouse
                // has that already - the pile takes a drop anywhere on its rect, card or no card -
                // and without the same anchor here the pad can lift a filed card out of a slot and
                // then have nowhere to put it but another slot, which reads as the album refusing
                // to give the card back at all.
                //
                // Only while the pile is really on screen. The menu's album takes it away outright
                // and the closing spread hides the whole normal layout; an anchor on either would
                // hold this cursor open over a screen it has no cards on, with the button-to-button
                // navigator - the only thing that can reach a button there - still stood down.
                _emptyPile.Follow(_fan.PileRect);
                _anchors.Add(_emptyPile);
            }

            // Whatever the pile contributed, the spread starts after it.
            _firstSlot = _anchors.Count;

            if (_pages != null)
            {
                _pages.CollectVisibleSlots(_slots);

                for (int i = 0; i < _slots.Count; i++)
                    _anchors.Add(_slots[i]);
            }

            // The closing spread keeps its single slot outside the page strip and hides the strip
            // while it is up, so the loop above finds nothing there. Without this the final card
            // could be picked up off the pile and have nowhere in the album to go.
            AlbumCardSlot finalSlot = _finalLayout != null ? _finalLayout.AwaitingSlot : null;
            if (finalSlot != null)
                _anchors.Add(finalSlot);

            // An empty pile with no spread behind it is not a screen this cursor has anything to do
            // on - the closing spread, or an album still being built. Dropped, so the count falls to
            // zero and Tick hands the pointer and the button navigator straight back, exactly as it
            // did before the bare pile was an anchor at all.
            if (_anchors.Count == 1 && _anchors[0] == _emptyPile)
            {
                _anchors.Clear();
                _firstSlot = 0;
            }

            // Hold the focus on the same thing across the rebuild where it still exists, so a card
            // leaving the hand does not slide the focus onto a slot the player was not looking at.
            if (previous != null)
            {
                int index = _anchors.IndexOf(previous);
                if (index >= 0)
                {
                    _focus = index;
                    return;
                }
            }

            _focus = Mathf.Clamp(_focus, 0, Mathf.Max(0, _anchors.Count - 1));
        }

        private void StepFocus()
        {
            Vector2 stick = _move != null ? _move.ReadValue<Vector2>() : Vector2.zero;
            float magnitude = stick.magnitude;

            if (magnitude < ReArmThreshold)
            {
                _stepArmed = true;
                return;
            }

            if (!_stepArmed || magnitude < StepThreshold)
                return;

            _stepArmed = false;

            int next = FindNeighbour(_focus, stick / magnitude);
            if (next >= 0)
                _focus = next;
        }

        /// <summary>
        /// The anchor the player is pushing towards. Chosen by direction rather than by an index,
        /// so it follows however the spread happens to be laid out - and so the pile, which sits
        /// off to one side of the page rather than in the grid with it, is reachable by simply
        /// pushing towards it.
        /// </summary>
        private int FindNeighbour(int from, Vector2 direction)
        {
            if (from < 0 || from >= _anchors.Count)
                return _anchors.Count > 0 ? 0 : -1;

            Vector2 origin = PositionOf(_anchors[from]);
            int best = -1;
            float bestScore = float.MaxValue;

            for (int i = 0; i < _anchors.Count; i++)
            {
                if (i == from)
                    continue;

                Vector2 offset = PositionOf(_anchors[i]) - origin;

                float along = Vector2.Dot(offset, direction);
                if (along <= 1f)
                    continue;

                float across = Mathf.Abs(offset.x * direction.y - offset.y * direction.x);
                float score = along + across * OffAxisPenalty;

                if (score >= bestScore)
                    continue;

                bestScore = score;
                best = i;
            }

            return best;
        }

        private void DriveDrag()
        {
            if (_grab == null)
                return;

            if (_dragSource == null)
            {
                if (!_grab.WasPressedThisFrame() || !_drag.Interactive)
                    return;

                IAlbumCardSource source = Current();
                if (source == null || source.Artwork == null)
                    return;

                _carriedAt = FocusPosition();
                _drag.Begin(source, EventAt(_carriedAt));

                // Begin refuses a source it cannot lift - an empty slot, a second drag - and says
                // so by not starting one, so the controller is asked rather than assumed.
                _dragSource = _drag.IsDragging ? source : null;
                return;
            }

            // The card travels to wherever the focus has moved rather than appearing there, which
            // is what lets the drag controller's own sway lean it into the journey.
            Vector2 target = FocusPosition();
            _carriedAt = Vector2.Lerp(
                _carriedAt, target, 1f - Mathf.Exp(-CarrySmoothing * Time.unscaledDeltaTime));

            _drag.Move(_dragSource, EventAt(_carriedAt));

            if (!_grab.WasReleasedThisFrame())
                return;

            // Letting go over a slot files the card there; over the pile it goes back to the hand.
            // The same two calls a mouse makes when it releases over one or the other.
            switch (Current())
            {
                case AlbumCardSlot slot:
                    _drag.TryDropOn(slot);
                    break;

                case AlbumHandCard:
                case EmptyPileAnchor:
                    _drag.TryDropOnPile();
                    break;
            }

            // Whether this card came off the pile, read before the drag is ended and the hand is
            // told about it.
            bool fromPile = _dragSource is AlbumHandCard;

            bool filedCorrectly = _drag.End(_dragSource, EventAt(target));
            _dragSource = null;

            // A card off the pile that has found its own slot is a card the player is finished
            // with, and what they want next is on the pile - so the pointer goes back there rather
            // than staying on a slot they have no more business at.
            //
            // Only that ending. A card filed in the wrong slot is a card they will want to pick
            // straight back up, and one a slot refused leaves them still holding it and still
            // aiming; both want the pointer left where it is. A card moved between slots belongs
            // where it landed too, which is what the pile test is for.
            if (fromPile && filedCorrectly)
                FocusPile();
        }

        /// <summary>
        /// Puts the pointer on the card on top of the pile.
        ///
        /// The pile is the first anchor whenever there is one - see <see cref="RebuildAnchors"/> -
        /// so this is index zero, and it stays index zero across the rebuild that follows: the next
        /// rebuild either finds the same card object still on top and holds the focus on it, or
        /// finds it gone and clamps, which lands on zero from here either way.
        ///
        /// An empty pile is passed over for the first slot. There is nothing to pick up there, so
        /// leaving the pointer on it would strand the player one push away from everything - which
        /// is the wrong place for someone who has just filed their last card.
        /// </summary>
        private void FocusPile()
        {
            if (_anchors.Count == 0)
            {
                _focus = -1;
                return;
            }

            // The hand is asked rather than the anchor list, which is a frame behind here: this
            // is called the instant a card is filed, and the card it just left the hand from is
            // still sitting at index 0 until the next rebuild. Asking the list would put the
            // pointer on a pile that has already emptied.
            bool pileHasCard = _fan != null && _fan.TopCard != null;

            _focus = pileHasCard ? 0 : Mathf.Min(_firstSlot, _anchors.Count - 1);
        }

        private void DriveInspect()
        {
            // Never while a card is in the air: the button that opens the close-up would take the
            // screen away from underneath the card being carried.
            if (IsCarrying || _inspect == null || _inspector == null)
                return;

            if (!_inspect.WasPressedThisFrame())
                return;

            IAlbumCardSource source = Current();
            if (source != null && source.Artwork != null)
                _inspector.Inspect(source);
        }

        private IAlbumCardSource Current() =>
            _focus >= 0 && _focus < _anchors.Count ? _anchors[_focus] : null;

        private Vector2 FocusPosition()
        {
            IAlbumCardSource source = Current();
            return source != null ? PositionOf(source) : Vector2.zero;
        }

        private Vector2 PositionOf(IAlbumCardSource source)
        {
            RectTransform rect = source?.Rect;
            if (rect == null)
                return Vector2.zero;

            // An overlay canvas already works in screen space, so it has no camera to project
            // through; anything else does.
            Camera camera = _canvas != null && _canvas.renderMode != RenderMode.ScreenSpaceOverlay
                ? _canvas.worldCamera
                : null;

            // The middle of the rect, not its transform position - which is the pivot, and only
            // the same thing on a rect pivoted at its centre. Every card and slot is; the hand
            // pile's panel is pivoted at its bottom-left corner, so aiming at its position sent a
            // card carried there to the corner of the screen and half out of frame.
            Vector3 centre = rect.TransformPoint(rect.rect.center);

            return RectTransformUtility.WorldToScreenPoint(camera, centre);
        }

        /// <summary>
        /// The drag controller reads one thing off the event it is handed - where the pointer is -
        /// so that is all this fills in.
        /// </summary>
        private PointerEventData EventAt(Vector2 position)
        {
            return new PointerEventData(EventSystem.current) { position = position };
        }

        /// <summary>
        /// Stands in for the pile while the hand is empty: a place the pointer can go and a card
        /// can be dropped, but never one a card can be taken from.
        ///
        /// It says it holds nothing, which is all it takes for the grab and the close-up to pass
        /// over it - both already refuse a source with no artwork - and it is never handed to the
        /// drag controller as a source, so the three callbacks below have nothing to do.
        /// </summary>
        private class EmptyPileAnchor : IAlbumCardSource
        {
            private RectTransform _rect;

            public CardRef Card => CardRef.None;

            public Sprite Artwork => null;

            public RectTransform Rect => _rect;

            /// <summary>Points the anchor at the pile, which the album rebuilds underneath it.</summary>
            public void Follow(RectTransform rect) => _rect = rect;

            public void OnCardLifted()
            {
            }

            public void OnCardReturned()
            {
            }

            public void OnCardTaken()
            {
            }
        }
    }
}
