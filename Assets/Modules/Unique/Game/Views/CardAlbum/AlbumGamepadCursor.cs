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
    /// the card on top of the pile, and each slot on the spread. That is the whole reason aiming a
    /// card into a slot needs no help here, which the free-moving version would have: there is
    /// nowhere in between two slots for the pointer to be, so it cannot miss one.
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
        private readonly IAlbumCardInspector _inspector;
        private readonly Canvas _canvas;

        private readonly InputAction _move;
        private readonly InputAction _grab;
        private readonly InputAction _inspect;

        private readonly List<AlbumCardSlot> _slots = new List<AlbumCardSlot>();
        private readonly List<IAlbumCardSource> _anchors = new List<IAlbumCardSource>();

        private int _focus;
        private bool _stepArmed = true;
        private bool _active;

        private IAlbumCardSource _dragSource;
        private Vector2 _carriedAt;

        public AlbumGamepadCursor(
            AlbumDragController drag,
            AlbumPageStrip pages,
            AlbumHandFan fan,
            IAlbumCardInspector inspector,
            Canvas canvas,
            IInputActions input)
        {
            _drag = drag;
            _pages = pages;
            _fan = fan;
            _inspector = inspector;
            _canvas = canvas;

            _move = input?.Find(GameInputActions.Move);
            _grab = input?.Find(GameInputActions.Interact);
            _inspect = input?.Find(GameInputActions.InspectCard);
        }

        /// <summary>True while a card is being carried, so the album can leave paging alone.</summary>
        public bool IsCarrying => _dragSource != null;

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
            }

            StepFocus();
            DriveDrag();
            DriveInspect();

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
        /// The places the pointer is allowed to be: the card on top of the pile, then the slots of
        /// the spread on screen. Rebuilt every frame because both change underneath it - a page
        /// turns, the last card leaves the hand - and ten slots is nothing to gather.
        /// </summary>
        private void RebuildAnchors()
        {
            IAlbumCardSource previous = _focus >= 0 && _focus < _anchors.Count
                ? _anchors[_focus]
                : null;

            _anchors.Clear();

            AlbumHandCard top = _fan != null ? _fan.TopCard : null;
            if (top != null)
                _anchors.Add(top);

            if (_pages != null)
            {
                _pages.CollectVisibleSlots(_slots);

                for (int i = 0; i < _slots.Count; i++)
                    _anchors.Add(_slots[i]);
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
        /// finds it gone and clamps, which lands on zero from here either way. With an empty hand
        /// there is no pile anchor and zero is the first slot, which is the right place for a
        /// player who has just filed their last card.
        /// </summary>
        private void FocusPile()
        {
            _focus = _anchors.Count > 0 ? 0 : -1;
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

            return RectTransformUtility.WorldToScreenPoint(camera, rect.position);
        }

        /// <summary>
        /// The drag controller reads one thing off the event it is handed - where the pointer is -
        /// so that is all this fills in.
        /// </summary>
        private PointerEventData EventAt(Vector2 position)
        {
            return new PointerEventData(EventSystem.current) { position = position };
        }
    }
}
