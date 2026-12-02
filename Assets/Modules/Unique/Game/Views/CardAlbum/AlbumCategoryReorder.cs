using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using Vesolovsky.Core.Services.Input;

namespace Vesolovsky.Game.Views.Album
{
    /// <summary>
    /// What <see cref="AlbumCategoryReorder"/> needs from the album it rearranges. The album keeps
    /// the list of rows and decides what a move means; the reorder only moves rows about on screen
    /// and says when the player has let go.
    /// </summary>
    public interface IAlbumCategoryReorderHost
    {
        /// <summary>The category rows, top to bottom, exactly as the list shows them.</summary>
        IReadOnlyList<AlbumSetButton> SetButtons { get; }

        /// <summary>The row of the set the spread is showing - the one a pad picks up.</summary>
        AlbumSetButton OpenSetButton { get; }

        /// <summary>
        /// Whether a row may be picked up right now. Asked before a hold starts and on every frame
        /// of it, so anything that comes up mid-hold - a card drag, the close-up - ends the hold.
        /// </summary>
        bool MayReorder();

        /// <summary>
        /// The player let go of <paramref name="button"/> with it showing at
        /// <paramref name="newIndex"/>. True once the move is made and kept; false leaves the row
        /// going back to where it came from.
        /// </summary>
        bool CommitReorder(AlbumSetButton button, int newIndex);

        /// <summary>A row has just been picked up.</summary>
        void OnReorderLifted();

        /// <summary>
        /// The row has been let go of - put down somewhere new when <paramref name="moved"/>, or sent
        /// back. Raised as it starts sliding into place, not once it gets there.
        /// </summary>
        void OnReorderEnded(bool moved);
    }

    /// <summary>
    /// Moving a Discovery album's categories up and down the list, with a mouse or a pad.
    ///
    /// <b>Mouse.</b> Press and hold a row. A ring appears around the pointer after a moment and
    /// fills; when it is full the row lifts and follows the pointer up and down, the rows it passes
    /// slide out of its way, and the list scrolls by itself when the pointer nears either end of it.
    /// Letting go puts the row down where it is. Letting go before the ring is full is a plain click
    /// - the set opens, as it always has - and moving off the row before then abandons the hold.
    /// Escape or the right button sends a lifted row back.
    ///
    /// <b>Pad.</b> Hold Y: the same ring fills on the open category's row, and when it is full the
    /// row lifts and stays lifted with Y let go. The d-pad and the right stick then move it a row at a
    /// time - the album routes its usual category stepping here while a row is up, wind-up and all -
    /// and Y again, or A, puts it down. B sends it back. Y is a fixed binding the settings screen
    /// cannot see, so the moment the player re-binds one of the album's own actions onto it, the pad
    /// gesture stands down and leaves Y to that action (see <see cref="PadMoveAvailable"/>).
    ///
    /// <b>Letting go.</b> Once a row is put down or sent back it is the player's no longer: it slides
    /// home on its own, and the album's buttons are the album's again from the very next frame. Only
    /// the frame the row was let go on is kept back, so the press that let go of it is not read a
    /// second time as something else. Anything that cannot wait for the slide - a close, a step to
    /// another set, a fresh hold on either device, the card close-up coming up - snaps it home first
    /// (<see cref="FinishSettling"/>) and then goes ahead in the same frame.
    ///
    /// <b>Why the layout is switched off.</b> The rows sit in a vertical layout group, which puts
    /// each one exactly where its sibling index says, instantly. Rows that slide out of the way
    /// cannot be had from that, so while a row is up the group (and the size fitter above it, which
    /// would otherwise measure a list with no layout as zero tall) is switched off, every row is
    /// moved by hand between the places the layout had given them, and on the way out the rows are
    /// put in their new sibling order and the layout is switched back on. The rows are all the same
    /// height, so the places it gives them then are exactly where they have just slid to.
    ///
    /// <b>Why raycasts are switched off.</b> While a row is up the whole list stops catching the
    /// pointer. That is what keeps every row the dragged one passes from playing its hover sound,
    /// and it is also what stops the release from counting as a click on the row: the event system
    /// only clicks a release that lands on the object pressed. Only while it is up, though - they
    /// come back on the frame it is let go of, not once it has slid home. A press on a row during
    /// the slide has to reach that row or it is simply lost (see <see cref="OnRowPointerDown"/>);
    /// the price is that a row sliding under a pointer held still may play its hover sound, as any
    /// row moving under the pointer does. <see cref="SwallowsClick"/> covers the one release the
    /// switched-off list no longer catches on its own.
    ///
    /// A plain class rather than a component, ticked by the album the same way its pad cursor is,
    /// so it reads its buttons in the album's own frame order - in particular before the album
    /// decides whether Escape or B means "close". The rows reach it through
    /// <see cref="AlbumCategoryRowGrip"/>, which the album adds to each one.
    /// </summary>
    public sealed class AlbumCategoryReorder
    {
        /// <summary>The feel of it, authored on the album view.</summary>
        [Serializable]
        public sealed class Tuning
        {
            [Tooltip("Seconds of holding before the ring shows at all. A click is over long before " +
                     "this, so a plain click never flashes a ring at the player.")]
            [Min(0f)]
            public float ringDelay = 0.15f;

            [Tooltip("Seconds of holding until the ring is full and the row lifts. The same on a " +
                     "mouse and a pad.")]
            [Min(0.05f)]
            public float holdDuration = 0.25f;

            [Tooltip("How much bigger a lifted row is drawn, so it reads as above the list.")]
            [Min(1f)]
            public float liftScale = 1.05f;

            [Tooltip("How sharply rows slide to their new places. Higher snaps; lower glides.")]
            [Min(1f)]
            public float slideSharpness = 18f;

            [Tooltip("The longest a row is given to slide home after it is let go, before the " +
                     "layout simply takes over.")]
            [Min(0.05f)]
            public float settleTimeout = 0.4f;

            [Tooltip("How close to the top or bottom of the list, in the list's own units, the " +
                     "pointer has to be for the list to start scrolling by itself.")]
            [Min(1f)]
            public float edgeZone = 80f;

            [Tooltip("How fast the list scrolls by itself with the pointer right at its edge, in the " +
                     "list's own units per second. Slower the further in from the edge.")]
            [Min(0f)]
            public float edgeScrollSpeed = 1100f;

            [Tooltip("Pad only. How much room is kept between a row being moved and the edge of the " +
                     "list as the list follows it.")]
            [Min(0f)]
            public float keepInViewMargin = 20f;
        }

        private enum State
        {
            Idle,
            MouseHold,
            PadHold,
            MouseLifted,
            PadLifted,
            Settling,
        }

        // A frame's worth of time at worst, so a hitch does not teleport a sliding row.
        private const float MaxStep = 0.1f;

        private readonly IAlbumCategoryReorderHost _host;
        private readonly RectTransform _container;
        private readonly ScrollRect _scroll;
        private readonly Image _ring;
        private readonly Canvas _canvas;
        private readonly Tuning _tuning;
        private readonly IInputActions _input;

        private readonly InputAction _move;
        private readonly InputAction _place;
        private readonly InputAction _back;
        private readonly InputAction _cancel;
        private readonly InputAction _toggle;

        // The rows as they stood when one was lifted, and the height the layout had put each place
        // at. Place i is where whichever row ends up i-th goes.
        private readonly List<AlbumSetButton> _rows = new List<AlbumSetButton>();
        private readonly List<float> _slotY = new List<float>();

        // The rows in the order they are showing this frame: the lifted one taken out and put back
        // in at the place it is currently over.
        private readonly List<AlbumSetButton> _order = new List<AlbumSetButton>();

        // Reused to read a row's corners when deciding whether the list is showing it.
        private readonly Vector3[] _corners = new Vector3[4];

        private State _state;
        private AlbumSetButton _row;
        private float _holdStartedAt;
        private float _settleStartedAt;
        private int _origin;
        private int _target;
        private float _grabOffset;
        private bool _moved;

        // The frame a gesture last ended on - see OwnsInputThisFrame.
        private int _endedFrame = -1;

        private bool _layoutSuspended;
        private LayoutGroup _layoutGroup;
        private bool _layoutGroupWasEnabled;
        private ContentSizeFitter _sizeFitter;
        private bool _sizeFitterWasEnabled;
        private CanvasGroup _raycastGroup;
        private bool _raycastsWereBlocked;

        // Raycasts come back as the row is let go of, the layout only once it has slid home, so
        // the two are owed back separately - see BeginSettle and ResumeLayout.
        private bool _raycastsSuspended;

        /// <param name="container">The rows' parent, with the vertical layout group on it.</param>
        /// <param name="scroll">The list the container scrolls in. Optional - without it nothing scrolls by itself.</param>
        /// <param name="holdRing">Optional. A radially filled image drawn over the album; without one the row still lifts, just with nothing filling up first.</param>
        public AlbumCategoryReorder(
            IAlbumCategoryReorderHost host,
            RectTransform container,
            ScrollRect scroll,
            Image holdRing,
            Canvas canvas,
            Tuning tuning,
            IInputActions input,
            InputAction toggle)
        {
            _host = host;
            _container = container;
            _scroll = scroll;
            _ring = holdRing;
            _canvas = canvas != null ? canvas.rootCanvas : null;
            _tuning = tuning ?? new Tuning();
            _input = input;

            _move = input?.Find(GameInputActions.AlbumCategoryMove);
            _place = input?.Find(GameInputActions.InspectCard);
            _back = input?.Find(GameInputActions.Back);
            _cancel = input?.Find(GameInputActions.Cancel);
            _toggle = toggle;

            if (_ring != null)
            {
                // Drawn over the very row it is filling on, so it must never be what the pointer
                // lands on instead of that row.
                _ring.raycastTarget = false;
                _ring.gameObject.SetActive(false);
            }
        }

        /// <summary>
        /// Whether the list is anything but at rest: a row held, up, or still sliding home. While it
        /// is, its layout may be switched off and its rows standing where they were dragged to, so
        /// nothing may rebuild the list or take rows out of it. Not a question about input - see
        /// <see cref="OwnsInputThisFrame"/> for that.
        /// </summary>
        public bool IsActive => _state != State.Idle;

        /// <summary>A row is up on a pad: the category steps move it rather than the open set.</summary>
        public bool IsLiftedOnPad => _state == State.PadLifted;

        /// <summary>
        /// Whether this frame's presses belong to the reorder: true while a row is held or up, and
        /// on the frame one was let go of. That last frame is the one that matters - B or Escape
        /// sent the row back, and the album reading the same press a moment later must not take it
        /// as "close".
        ///
        /// Not while a row merely slides home afterwards. That used to count too, and for up to the
        /// whole settle timeout every Escape, B and close click was read by nobody and lost - a
        /// double-tap of Escape (cancel, then leave) left the album open. The slide is decoration;
        /// whatever cannot wait for it calls <see cref="FinishSettling"/> and goes ahead.
        /// </summary>
        public bool OwnsInputThisFrame => IsHoldingOrLifted || _endedFrame == Time.frameCount;

        /// <summary>
        /// Whether a pad may pick the open category up with its move button (Y) at all.
        ///
        /// Y is a fixed binding, and the settings screen only checks the re-bindable ones against
        /// each other - so a player can move, say, Next Page onto Y without a word of warning. Were
        /// the reorder to go on claiming Y regardless, that press would be swallowed by a hold that
        /// starts, the page would never turn, and the same binding would work in a Classic game and
        /// not in a Discovery one. So the moment any re-bindable action the album listens to shares
        /// a button with the move, the player's own binding wins and the pad gesture stands down.
        /// The mouse is untouched either way.
        ///
        /// Read from the live bindings every time it is asked rather than cached, so a re-bind (or a
        /// reset) is in effect from the next press with nothing to invalidate. It is asked only when
        /// the move button goes down and when the album's hint is written, both rare.
        /// </summary>
        public bool PadMoveAvailable => _move != null && !IsMoveShadowed();

        private bool IsHoldingOrLifted =>
            _state == State.MouseHold || _state == State.PadHold
            || _state == State.MouseLifted || _state == State.PadLifted;

        /// <summary>
        /// Whether a click on a row should be ignored. A release that put a row down is never also a
        /// click on it. A release the event system hears while the row is still up lands on a list
        /// that catches no pointer, so it clicks nothing anyway (see the class comment). But the
        /// album reads the mouse in its own frame as well, and which of the two runs first is not
        /// fixed: when the album hears the button come up first, the row is let go of, the list
        /// catches the pointer again, and the event system then hears the same release land on the
        /// very row it pressed. This is what stops that one.
        ///
        /// It stays true for the whole slide home, which costs a genuine click nothing: every press
        /// on a row during the slide puts the rows in place before anything else (see
        /// <see cref="OnRowPointerDown"/>), so a click begun then is heard with the list at rest and
        /// goes through. A click heard mid-slide can only be the release of a press made before the
        /// row was let go of - the press that lifted it, still down after Escape or the right button
        /// sent the row back - and that is not a request to open anything.
        ///
        /// A release before the row lifted is a click, and is not swallowed.
        /// </summary>
        public bool SwallowsClick =>
            _state == State.MouseLifted || _state == State.PadLifted || _state == State.Settling
            || _endedFrame == Time.frameCount;

        private Camera EventCamera =>
            _canvas != null && _canvas.renderMode != RenderMode.ScreenSpaceOverlay
                ? _canvas.worldCamera
                : null;

        /// <summary>
        /// A press on a row. Only the left button, only on a mouse, and only when the album says a
        /// row may be picked up - otherwise the press is the row's ordinary click and nothing else.
        ///
        /// A press that lands while a row let go of a moment ago is still sliding home first puts
        /// the slide where it is going, and is then taken exactly as it would be at rest. Refusing
        /// it until the rows had settled lost it outright: a press is only ever reported once, so a
        /// hold begun a fraction too soon never lifted however long the button stayed down, and a
        /// quick click opened nothing. The slide is cut short for any left press, before asking
        /// whether this one can become a hold, so that whatever click it turns into is heard with
        /// the list at rest - see <see cref="SwallowsClick"/>. The rows can shift under the pointer
        /// as they snap; a hold whose row has moved off the pointer ends on its first frame, the
        /// same as one the player slid off.
        /// </summary>
        public void OnRowPointerDown(AlbumSetButton button, PointerEventData eventData)
        {
            if (button == null || eventData == null
                || eventData.button != PointerEventData.InputButton.Left)
            {
                return;
            }

            FinishSettling();

            if (_state != State.Idle || !ActiveInputScheme.IsKeyboardMouse)
                return;

            if (!IsListed(button) || !_host.MayReorder())
                return;

            _row = button;
            _holdStartedAt = Time.unscaledTime;
            _state = State.MouseHold;
        }

        /// <summary>
        /// The button came up. Before the ring is full that is a click, which the event system is
        /// about to deliver to the row on its own; after, it puts the lifted row down.
        /// </summary>
        public void OnRowPointerUp(AlbumSetButton button, PointerEventData eventData)
        {
            if (eventData == null || eventData.button != PointerEventData.InputButton.Left)
                return;

            if (_state == State.MouseHold && button == _row)
            {
                EndHold(swallowInput: false);
                return;
            }

            if (_state == State.MouseLifted)
                Drop();
        }

        /// <summary>One frame. Called by the album only while it is open and its close-up is not.</summary>
        public void Tick()
        {
            switch (_state)
            {
                case State.Idle:
                    TryStartPadHold();
                    break;

                case State.MouseHold:
                    TickMouseHold();
                    break;

                case State.PadHold:
                    TickPadHold();
                    break;

                case State.MouseLifted:
                    TickMouseLifted();
                    break;

                case State.PadLifted:
                    TickPadLifted();
                    break;

                case State.Settling:
                    // A fresh Y while the last row is still sliding home is the player going
                    // straight back in - after a cancel, to try again, or after a drop, for the
                    // next one. A press is only reported on the frame it happens and a hold only
                    // starts from rest, so waiting out the slide lost it for good: the Y still down
                    // when the rows came to rest no longer counted as pressed, and nothing lifted
                    // however long it was held. So the slide is put in place at once and the hold
                    // starts in this same frame, exactly as it would from rest.
                    if (IsFreshPadMovePress())
                    {
                        FinishLayout();
                        StartPadHold();
                    }
                    else
                    {
                        TickSettling();
                    }

                    break;
            }
        }

        /// <summary>
        /// Moves a row lifted on a pad by <paramref name="delta"/> places, clamped to the list. The
        /// album calls this in place of stepping the open set while <see cref="IsLiftedOnPad"/>, so
        /// the d-pad and the right stick - with the stick's wind-up - move the row exactly as they
        /// would have moved the selection.
        /// </summary>
        public void StepLifted(int delta)
        {
            if (_state != State.PadLifted || delta == 0 || _rows.Count == 0)
                return;

            _target = Mathf.Clamp(_target + delta, 0, _rows.Count - 1);
        }

        /// <summary>
        /// Stops whatever is happening at once and gives the list its layout back, with any move not
        /// yet let go of thrown away. For the album going away or shutting mid-gesture, for the card
        /// close-up coming up over it (nothing ticks the reorder while that is open), and for
        /// anything that is about to rebuild the rows - none of which can wait for a row to slide.
        /// </summary>
        public void Abort()
        {
            switch (_state)
            {
                case State.Idle:
                    return;

                case State.MouseHold:
                case State.PadHold:
                    EndHold(swallowInput: false);
                    return;

                case State.MouseLifted:
                case State.PadLifted:
                    _target = _origin;
                    _moved = false;
                    FinishLayout();

                    // A row the player was still holding up, taken away from them: whatever press
                    // brought that about is spent on it, as a cancel's is.
                    _endedFrame = Time.frameCount;
                    _host.OnReorderEnded(false);
                    return;

                case State.Settling:
                    FinishLayout();
                    return;
            }
        }

        /// <summary>
        /// Puts a row that is sliding home straight where it is going. For anything the player
        /// asks for while it slides that cannot wait for it - closing the album, stepping to another
        /// set, pressing on a row - so the request goes ahead at once instead of being lost. A fresh
        /// pad hold does the same from inside <see cref="Tick"/>. The move itself was kept
        /// (or refused) when the row was let go of; this only cuts the animation short. Does nothing
        /// at any other time.
        /// </summary>
        public void FinishSettling()
        {
            if (_state == State.Settling)
                FinishLayout();
        }

        private void TryStartPadHold()
        {
            if (IsFreshPadMovePress())
                StartPadHold();
        }

        /// <summary>The move button went down on a pad this frame, and it is the reorder's to take.</summary>
        private bool IsFreshPadMovePress()
        {
            if (!ActiveInputScheme.IsGamepad || _move == null || !_move.WasPressedThisFrame())
                return false;

            // Y belongs to the player's own re-bind; see PadMoveAvailable. Saying no before anything
            // is claimed - or a settling row snapped - leaves the press to the album, which reads it
            // as that action.
            return PadMoveAvailable;
        }

        private void StartPadHold()
        {
            AlbumSetButton open = _host.OpenSetButton;
            if (open == null || !IsListed(open) || !_host.MayReorder())
                return;

            _row = open;
            _holdStartedAt = Time.unscaledTime;
            _state = State.PadHold;

            // The ring is drawn on this row, outside every mask - and the open category need not be
            // on screen: the wheel scrolls the list without changing it, and a row sent back home
            // leaves the list wherever it had followed the row to. So the list is brought round to
            // it first, at once, by no more than it takes. Nothing moves if it is already in view.
            if (IsUsable(_row))
            {
                var rowRect = (RectTransform)_row.transform;
                ScrollToShow(rowRect.TransformPoint(rowRect.rect.center), rowRect.rect.height * 0.5f,
                    step: 0f, immediately: true);
            }
        }

        private void TickMouseHold()
        {
            if (!IsUsable(_row) || !ActiveInputScheme.IsKeyboardMouse || !_host.MayReorder())
            {
                EndHold(swallowInput: false);
                return;
            }

            if (BackPressed(onPad: false))
            {
                EndHold(swallowInput: true);
                return;
            }

            // The release is normally heard first, through the row's grip. Read here as well for
            // the release that never reaches it - the row switched off under the pointer, say.
            Mouse mouse = Mouse.current;
            if (mouse == null || !mouse.leftButton.isPressed)
            {
                EndHold(swallowInput: false);
                return;
            }

            Vector2 pointer = mouse.position.ReadValue();

            // Off the row before the ring filled: the player changed their mind, or was never
            // holding on purpose. Either way it is not a lift.
            if (!RectTransformUtility.RectangleContainsScreenPoint(
                    (RectTransform)_row.transform, pointer, EventCamera))
            {
                EndHold(swallowInput: false);
                return;
            }

            float held = Time.unscaledTime - _holdStartedAt;

            ShowRing(ScreenToRingSpace(pointer), held);

            if (held >= _tuning.holdDuration)
                Lift(onPad: false, pointer);
        }

        private void TickPadHold()
        {
            // The hold is on the open category, so it ends if the open category stops being that
            // row - however that came about.
            if (!IsUsable(_row) || !ActiveInputScheme.IsGamepad || !_host.MayReorder()
                || _host.OpenSetButton != _row)
            {
                EndHold(swallowInput: false);
                return;
            }

            if (BackPressed(onPad: true))
            {
                EndHold(swallowInput: true);
                return;
            }

            if (_move == null || !_move.IsPressed())
            {
                EndHold(swallowInput: false);
                return;
            }

            float held = Time.unscaledTime - _holdStartedAt;

            // The hold brought the row into view as it started, but the ring is drawn outside every
            // mask, so it is kept off whenever the list is not showing the whole row all the same -
            // a ring over the header or the page is worse than no ring. The hold still counts.
            if (IsRowInView((RectTransform)_row.transform))
            {
                RectTransform anchor = _row.RingAnchor;
                ShowRing(anchor.TransformPoint(anchor.rect.center), held);
            }
            else
            {
                HideRing();
            }

            if (held >= _tuning.holdDuration)
                Lift(onPad: true, Vector2.zero);
        }

        private void Lift(bool onPad, Vector2 pointer)
        {
            _rows.Clear();

            IReadOnlyList<AlbumSetButton> buttons = _host.SetButtons;
            for (int i = 0; i < buttons.Count; i++)
            {
                if (buttons[i] != null)
                    _rows.Add(buttons[i]);
            }

            _origin = _rows.IndexOf(_row);

            if (_origin < 0 || _container == null)
            {
                EndHold(swallowInput: false);
                return;
            }

            // Measured while the layout is still in charge, so each place is exactly where the
            // layout will put a row again once it is switched back on.
            Canvas.ForceUpdateCanvases();
            LayoutRebuilder.ForceRebuildLayoutImmediate(_container);

            _slotY.Clear();
            for (int i = 0; i < _rows.Count; i++)
                _slotY.Add(_rows[i].transform.localPosition.y);

            _target = _origin;
            _moved = false;

            SuspendLayout();

            // Last among its siblings so it is drawn over the rows it passes. With the layout off,
            // the sibling order moves nothing; the real order is restored on the way out.
            _row.transform.SetAsLastSibling();
            _row.transform.localScale = new Vector3(_tuning.liftScale, _tuning.liftScale, 1f);

            // Where on the row it was held, so the row hangs from the pointer at that point rather
            // than jumping to centre itself on it.
            _grabOffset = !onPad && ScreenToLocal(_container, pointer, out Vector2 local)
                ? local.y - _slotY[_origin]
                : 0f;

            HideRing();

            _state = onPad ? State.PadLifted : State.MouseLifted;
            _host.OnReorderLifted();
        }

        private void TickMouseLifted()
        {
            if (!IsUsable(_row) || !ActiveInputScheme.IsKeyboardMouse)
            {
                Cancel();
                return;
            }

            if (BackPressed(onPad: false))
            {
                Cancel();
                return;
            }

            Mouse mouse = Mouse.current;
            if (mouse == null || !mouse.leftButton.isPressed)
            {
                Drop();
                return;
            }

            float step = Mathf.Min(Time.unscaledDeltaTime, MaxStep);
            Vector2 pointer = mouse.position.ReadValue();

            // Scrolled first, then followed: the row is placed against the list as it now stands,
            // so it stays under a pointer that is holding still while the list runs beneath it.
            ScrollAtEdges(pointer, step);

            if (ScreenToLocal(_container, pointer, out Vector2 local))
            {
                float y = Mathf.Clamp(local.y - _grabOffset, LowestSlot, HighestSlot);
                SetY((RectTransform)_row.transform, y);
                _target = NearestSlot(y);
            }

            Slide(step, includeLifted: false);
        }

        private void TickPadLifted()
        {
            if (!IsUsable(_row) || !ActiveInputScheme.IsGamepad)
            {
                Cancel();
                return;
            }

            if (BackPressed(onPad: true))
            {
                Cancel();
                return;
            }

            // A fresh press of Y - the one that lifted the row is long since held, not pressed - or
            // A, which is "confirm" everywhere else on a pad.
            if ((_move != null && _move.WasPressedThisFrame())
                || (_place != null && _place.WasPressedThisFrame()))
            {
                Drop();
                return;
            }

            float step = Mathf.Min(Time.unscaledDeltaTime, MaxStep);

            Slide(step, includeLifted: true);
            KeepTargetInView(step);
        }

        private void TickSettling()
        {
            float step = Mathf.Min(Time.unscaledDeltaTime, MaxStep);
            bool settled = Slide(step, includeLifted: true);

            if (IsUsable(_row))
            {
                Transform lifted = _row.transform;
                float scale = Mathf.Lerp(lifted.localScale.x, 1f, Sharpness(step));
                if (Mathf.Abs(scale - 1f) < 0.002f)
                    scale = 1f;
                else
                    settled = false;

                lifted.localScale = new Vector3(scale, scale, 1f);
            }

            if (settled || Time.unscaledTime - _settleStartedAt >= _tuning.settleTimeout)
                FinishLayout();
        }

        private void Drop()
        {
            if (_target != _origin)
                _moved = _host.CommitReorder(_row, _target);

            // A move the album would not keep goes back where it came from, like a cancel.
            if (!_moved)
                _target = _origin;

            BeginSettle();
        }

        private void Cancel()
        {
            _target = _origin;
            _moved = false;
            BeginSettle();
        }

        private void BeginSettle()
        {
            _state = State.Settling;
            _settleStartedAt = Time.unscaledTime;
            _endedFrame = Time.frameCount;

            // The list catches the pointer again now, while the rows are still sliding, and not
            // once they have arrived: a press on a row in that time must reach the row to snap the
            // slide and be taken (see OnRowPointerDown), and with the list switched off it fell
            // through to nothing - no hold, no click. The release that let go of the row is still
            // not a click; see SwallowsClick.
            RestoreRaycasts();

            HideRing();
            _host.OnReorderEnded(_moved);
        }

        private void EndHold(bool swallowInput)
        {
            HideRing();

            _row = null;
            _state = State.Idle;

            if (swallowInput)
                _endedFrame = Time.frameCount;
        }

        /// <summary>
        /// Puts the rows in their final sibling order and hands them back to the layout. Every row
        /// is moved to the end in turn, in order, rather than given an index: the container also
        /// holds the prefab's switched-off preview row, which the layout skips but sibling indices
        /// count, and the rows end up in the right order after it whatever was there before.
        ///
        /// Does not mark the frame as one the reorder owns. A row that has finished sliding home
        /// was let go of frames ago, and that frame was marked then; marking this one as well would
        /// eat a press that has nothing to do with it. The one caller that does end a gesture here -
        /// <see cref="Abort"/> on a row still up - marks it itself.
        /// </summary>
        private void FinishLayout()
        {
            if (_rows.Count > 0)
            {
                BuildOrder();

                for (int i = 0; i < _order.Count; i++)
                {
                    AlbumSetButton row = _order[i];
                    if (row == null)
                        continue;

                    row.transform.SetAsLastSibling();
                    row.transform.localScale = Vector3.one;
                }
            }

            ResumeLayout();

            _rows.Clear();
            _order.Clear();
            _slotY.Clear();
            _row = null;

            HideRing();

            _state = State.Idle;
        }

        private void SuspendLayout()
        {
            if (_layoutSuspended || _container == null)
                return;

            _layoutSuspended = true;

            _layoutGroup = _container.GetComponent<LayoutGroup>();
            _layoutGroupWasEnabled = _layoutGroup != null && _layoutGroup.enabled;
            if (_layoutGroupWasEnabled)
                _layoutGroup.enabled = false;

            // Off with the layout group, in the same frame, before anything rebuilds: with no group
            // to ask, the fitter measures the list as nothing and would fold it shut under the
            // player's pointer. Switched off, it leaves the size exactly as it is.
            _sizeFitter = _container.GetComponent<ContentSizeFitter>();
            _sizeFitterWasEnabled = _sizeFitter != null && _sizeFitter.enabled;
            if (_sizeFitterWasEnabled)
                _sizeFitter.enabled = false;

            _raycastGroup = _container.GetComponent<CanvasGroup>();
            if (_raycastGroup == null)
                _raycastGroup = _container.gameObject.AddComponent<CanvasGroup>();

            _raycastsWereBlocked = _raycastGroup.blocksRaycasts;
            _raycastGroup.blocksRaycasts = false;
            _raycastsSuspended = true;
        }

        private void ResumeLayout()
        {
            if (!_layoutSuspended)
                return;

            _layoutSuspended = false;

            if (_layoutGroup != null)
                _layoutGroup.enabled = _layoutGroupWasEnabled;

            if (_sizeFitter != null)
                _sizeFitter.enabled = _sizeFitterWasEnabled;

            // Normally given back already, as the row was let go of. Not when a row still up is
            // taken away from the player (Abort), which comes straight here.
            RestoreRaycasts();

            // Now rather than at the end of the frame, so there is no frame in which the rows stand
            // where they were dragged to with the layout already claiming them.
            if (_container != null)
                LayoutRebuilder.ForceRebuildLayoutImmediate(_container);

            _layoutGroup = null;
            _sizeFitter = null;
        }

        /// <summary>
        /// Lets the list catch the pointer again, as it did before the row was lifted. Once per
        /// lift, whichever of letting go and the layout coming back gets here first.
        /// </summary>
        private void RestoreRaycasts()
        {
            if (!_raycastsSuspended)
                return;

            _raycastsSuspended = false;

            if (_raycastGroup != null)
                _raycastGroup.blocksRaycasts = _raycastsWereBlocked;
        }

        /// <summary>
        /// Moves every row - the lifted one too when <paramref name="includeLifted"/> - a step
        /// closer to the place it now belongs in. True once every one of them is there.
        /// </summary>
        private bool Slide(float step, bool includeLifted)
        {
            BuildOrder();

            float sharpness = Sharpness(step);
            bool settled = true;

            for (int i = 0; i < _order.Count && i < _slotY.Count; i++)
            {
                AlbumSetButton row = _order[i];
                if (row == null || (!includeLifted && row == _row))
                    continue;

                var rect = (RectTransform)row.transform;
                float target = _slotY[i];
                float y = Mathf.Lerp(rect.localPosition.y, target, sharpness);

                if (Mathf.Abs(y - target) < 0.5f)
                    y = target;
                else
                    settled = false;

                SetY(rect, y);
            }

            return settled;
        }

        private void BuildOrder()
        {
            _order.Clear();

            for (int i = 0; i < _rows.Count; i++)
            {
                if (_rows[i] != _row)
                    _order.Add(_rows[i]);
            }

            if (_row != null && _rows.Contains(_row))
                _order.Insert(Mathf.Clamp(_target, 0, _order.Count), _row);
        }

        /// <summary>
        /// Scrolls the list while a lifted row is held near either end of it, faster the nearer the
        /// edge. The list cannot be dragged (see NoDragScrollRect), so without this a row could
        /// never be carried further than the part of the list that happens to be on screen.
        /// </summary>
        private void ScrollAtEdges(Vector2 pointer, float step)
        {
            if (!TryGetScrollRects(out RectTransform viewport, out float scrollable))
                return;

            if (!ScreenToLocal(viewport, pointer, out Vector2 local))
                return;

            Rect area = viewport.rect;
            float zone = Mathf.Max(1f, _tuning.edgeZone);
            float fromTop = area.yMax - local.y;
            float fromBottom = local.y - area.yMin;
            float speed = 0f;

            if (fromTop < zone)
                speed = Mathf.Clamp01(1f - fromTop / zone) * _tuning.edgeScrollSpeed;
            else if (fromBottom < zone)
                speed = -Mathf.Clamp01(1f - fromBottom / zone) * _tuning.edgeScrollSpeed;

            if (Mathf.Approximately(speed, 0f))
                return;

            // One at the top: scrolling towards the top of the list raises it.
            _scroll.velocity = Vector2.zero;
            _scroll.verticalNormalizedPosition =
                Mathf.Clamp01(_scroll.verticalNormalizedPosition + speed * step / scrollable);
        }

        /// <summary>
        /// Keeps a row being moved on a pad on screen as it walks past the end of what the list is
        /// showing. Eased rather than jumped, so the list visibly follows the row instead of the
        /// row appearing somewhere else.
        /// </summary>
        private void KeepTargetInView(float step)
        {
            if (_target < 0 || _target >= _slotY.Count || !IsUsable(_row) || _container == null)
                return;

            var rowRect = (RectTransform)_row.transform;

            // The place is in the rows' parent's space; ScrollToShow measures it against the
            // scrolling content's own, which in the album is the same object - but going through
            // the world costs nothing and stops that from being an assumption.
            Vector3 placeCentre = _container.TransformPoint(
                new Vector3(0f, _slotY[_target] + rowRect.rect.center.y, 0f));

            ScrollToShow(placeCentre, rowRect.rect.height * 0.5f, step, immediately: false);
        }

        /// <summary>
        /// Scrolls the list by the least it takes for a row-sized stretch of it - centred on
        /// <paramref name="worldCentre"/>, <paramref name="halfHeight"/> either side - to sit inside
        /// the visible part with the keep-in-view margin to spare. Eased by
        /// <paramref name="step"/>, or <paramref name="immediately"/> all the way there. Does
        /// nothing when that stretch is already in view or the list does not scroll.
        /// </summary>
        private void ScrollToShow(Vector3 worldCentre, float halfHeight, float step, bool immediately)
        {
            if (!TryGetScrollRects(out RectTransform viewport, out float scrollable))
                return;

            RectTransform content = _scroll.content;

            float centre = content.InverseTransformPoint(worldCentre).y;
            float belowTop = content.rect.yMax - centre;

            float viewTop = (1f - _scroll.verticalNormalizedPosition) * scrollable;
            float viewHeight = viewport.rect.height;
            float margin = _tuning.keepInViewMargin;

            float desired = viewTop;

            if (belowTop - halfHeight - margin < viewTop)
                desired = belowTop - halfHeight - margin;
            else if (belowTop + halfHeight + margin > viewTop + viewHeight)
                desired = belowTop + halfHeight + margin - viewHeight;

            desired = Mathf.Clamp(desired, 0f, scrollable);

            if (Mathf.Abs(desired - viewTop) < 0.5f)
                return;

            float next = immediately ? desired : Mathf.Lerp(viewTop, desired, Sharpness(step));
            if (Mathf.Abs(next - desired) < 0.5f)
                next = desired;

            _scroll.velocity = Vector2.zero;
            _scroll.verticalNormalizedPosition = 1f - Mathf.Clamp01(next / scrollable);
        }

        /// <summary>
        /// Whether the list is showing all of <paramref name="row"/> - top to bottom inside the
        /// visible part of it, the part its mask does not clip. With no list to be clipped by, every
        /// row counts as shown.
        /// </summary>
        private bool IsRowInView(RectTransform row)
        {
            RectTransform viewport = Viewport;
            if (viewport == null || row == null)
                return true;

            row.GetWorldCorners(_corners);

            // Corners 0 and 1 are the bottom-left and top-left, which is all a vertical list needs.
            float bottom = viewport.InverseTransformPoint(_corners[0]).y;
            float top = viewport.InverseTransformPoint(_corners[1]).y;
            Rect visible = viewport.rect;

            // Half a unit of slack, so a row resting exactly on the edge is not called clipped.
            return bottom >= visible.yMin - 0.5f && top <= visible.yMax + 0.5f;
        }

        private RectTransform Viewport =>
            _scroll == null ? null
            : _scroll.viewport != null ? _scroll.viewport
            : (RectTransform)_scroll.transform;

        private bool TryGetScrollRects(out RectTransform viewport, out float scrollable)
        {
            viewport = null;
            scrollable = 0f;

            if (_scroll == null || _scroll.content == null)
                return false;

            viewport = Viewport;
            scrollable = _scroll.content.rect.height - viewport.rect.height;

            return scrollable > 0f;
        }

        /// <summary>
        /// Whether a re-bindable action the album listens to sits on the same button as the move.
        /// See <see cref="PadMoveAvailable"/>. Every binding is compared, not only the pad's: a
        /// button path cannot be a keyboard binding's, so the extra ones simply never match.
        /// </summary>
        private bool IsMoveShadowed()
        {
            InputActionAsset asset = _input != null ? _input.Asset : null;
            if (asset == null || _move == null)
                return false;

            return AnyShadowsMove(asset, GameInputActions.GamepadRebindableActionNames)
                   || AnyShadowsMove(asset, GameInputActions.RebindableActionNames);
        }

        private bool AnyShadowsMove(InputActionAsset asset, IReadOnlyList<string> actionNames)
        {
            for (int i = 0; i < actionNames.Count; i++)
            {
                string actionName = actionNames[i];

                // Only an action that can fire while the album is up competes for the button - Y's
                // default, Levitate, lives in the room, which the album never shares a moment with.
                if ((GameInputActions.ContextsOf(actionName) & InputActionContext.Album) == 0)
                    continue;

                // Asked of the asset directly rather than through the service's Find, which logs
                // an error for a name it cannot find; this is a question, not a lookup that must work.
                InputAction action = asset.FindAction(actionName);
                if (action == null || action == _move)
                    continue;

                for (int b = 0; b < action.bindings.Count; b++)
                {
                    InputBinding binding = action.bindings[b];
                    if (!binding.isComposite && SharesMoveButton(binding.effectivePath))
                        return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Whether <paramref name="path"/> is one of the move's own buttons, as each now stands -
        /// effective paths on both sides, so an override is what is compared. An empty path is an
        /// unbound action and shares nothing.
        /// </summary>
        private bool SharesMoveButton(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                return false;

            path = path.Trim();

            for (int i = 0; i < _move.bindings.Count; i++)
            {
                InputBinding own = _move.bindings[i];
                if (own.isComposite || string.IsNullOrWhiteSpace(own.effectivePath))
                    continue;

                if (string.Equals(own.effectivePath.Trim(), path, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }

        private void ShowRing(Vector3 worldPosition, float held)
        {
            if (_ring == null)
                return;

            float delay = _tuning.ringDelay;
            float full = Mathf.Max(delay + 0.01f, _tuning.holdDuration);

            if (held < delay)
            {
                HideRing();
                return;
            }

            if (!_ring.gameObject.activeSelf)
                _ring.gameObject.SetActive(true);

            _ring.transform.position = worldPosition;
            _ring.fillAmount = Mathf.Clamp01((held - delay) / (full - delay));
        }

        private void HideRing()
        {
            if (_ring != null && _ring.gameObject.activeSelf)
                _ring.gameObject.SetActive(false);
        }

        /// <summary>Where a point on the screen is, in the plane the ring is drawn in.</summary>
        private Vector3 ScreenToRingSpace(Vector2 screen)
        {
            if (_ring == null)
                return Vector3.zero;

            RectTransform plane = _ring.rectTransform.parent as RectTransform;
            if (plane == null)
                plane = _ring.rectTransform;

            return RectTransformUtility.ScreenPointToWorldPointInRectangle(
                plane, screen, EventCamera, out Vector3 world)
                ? world
                : _ring.transform.position;
        }

        private bool ScreenToLocal(RectTransform rect, Vector2 screen, out Vector2 local)
        {
            local = Vector2.zero;

            return rect != null
                   && RectTransformUtility.ScreenPointToLocalPointInRectangle(
                       rect, screen, EventCamera, out local);
        }

        private float HighestSlot => _slotY.Count > 0 ? Mathf.Max(_slotY[0], _slotY[_slotY.Count - 1]) : 0f;

        private float LowestSlot => _slotY.Count > 0 ? Mathf.Min(_slotY[0], _slotY[_slotY.Count - 1]) : 0f;

        private int NearestSlot(float y)
        {
            int best = 0;
            float bestDistance = float.MaxValue;

            for (int i = 0; i < _slotY.Count; i++)
            {
                float distance = Mathf.Abs(_slotY[i] - y);
                if (distance >= bestDistance)
                    continue;

                bestDistance = distance;
                best = i;
            }

            return best;
        }

        private bool IsListed(AlbumSetButton button)
        {
            IReadOnlyList<AlbumSetButton> buttons = _host.SetButtons;

            for (int i = 0; i < buttons.Count; i++)
            {
                if (buttons[i] == button)
                    return true;
            }

            return false;
        }

        /// <summary>
        /// Esc, B, the pad's Select, the album key, and - on a mouse - the right button: everything
        /// that would otherwise close the album sends the row back instead.
        /// </summary>
        private bool BackPressed(bool onPad)
        {
            if (WasPressed(_cancel) || WasPressed(_back) || WasPressed(_toggle))
                return true;

            if (onPad)
                return false;

            Mouse mouse = Mouse.current;
            return mouse != null && mouse.rightButton.wasPressedThisFrame;
        }

        private float Sharpness(float step) => 1f - Mathf.Exp(-_tuning.slideSharpness * step);

        private static bool WasPressed(InputAction action) =>
            action != null && action.WasPressedThisFrame();

        private static bool IsUsable(AlbumSetButton button) =>
            button != null && button.gameObject.activeInHierarchy;

        private static void SetY(RectTransform rect, float y)
        {
            Vector3 position = rect.localPosition;
            position.y = y;
            rect.localPosition = position;
        }
    }
}
