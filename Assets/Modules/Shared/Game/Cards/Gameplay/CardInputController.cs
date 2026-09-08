using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using Vesolovsky.Core.Services;
using Vesolovsky.Core.Services.Input;
using Vesolovsky.Core.Services.Settings;
using Vesolovsky.Game.Utils;
using Zenject;

namespace CardsChaos.Cards
{
    /// <summary>
    /// Mouse and keyboard driver for everything outside the close-up: the Interact action either
    /// picks a card up off the floor or opens the one in hand, Throw discards the selected card (or
    /// stores it while a container slot is targeted), Toggle Hand spreads the hand out and the
    /// wheel walks through it.
    ///
    /// A fanned-out card can be chosen two ways - pointed at, or reached with the wheel - and the
    /// choice sticks either way, so the cursor is free to wander off without the hand forgetting
    /// what was picked. A pile is different: its top card is always the one in play, so the cursor
    /// cannot pick a card out of it at all - only the wheel, turning the stack over, can. Either
    /// way clicking a held card opens the close-up on whatever the selection is.
    /// </summary>
    public class CardInputController : ITickable
    {
        private const float MaxPickDistance = 50f;

        private readonly ICameraService _cameraService;
        private readonly CardHand _hand;
        private readonly ICardInspector _inspector;
        private readonly ICardOutlinePresenter _outline;
        private readonly IWorldInteractionLock _worldLock;

        // Optional: the duplicate rewards live in the game module, and the card table is expected
        // to work in a test scene that has no upgrade system at all.
        private readonly IDuplicateCards _duplicates;

        // Optional for the same reason the duplicates are: a test scene with no settings service
        // still thumbs the pile, at the sensitivity the game ships with.
        private readonly IGameSettingsService _gameSettings;

        // Optional for the same reason the two above are: a bare test scene has no pad service and
        // simply goes without the buzz.
        private readonly IRumble _rumble;

        private readonly WheelStepper _wheel = new WheelStepper();

        private readonly InputAction _throw;
        private readonly InputAction _toggleHand;
        private readonly InputAction _interact;
        private readonly InputAction _inspectCard;
        private readonly InputAction _handStepUp;
        private readonly InputAction _handStepDown;
        private readonly InputAction _revealLabels;

        // See the note in Tick: a tap of the back button only switches the hand when the room was
        // already the player's when the button went down.
        private bool _toggleHandArmed = true;

        private Card _target;
        private Card _outlined;

        [Inject]
        public CardInputController(
            ICameraService cameraService,
            CardHand hand,
            ICardInspector inspector,
            ICardOutlinePresenter outline,
            IWorldInteractionLock worldLock,
            IInputActions input,
            [InjectOptional] IDuplicateCards duplicates,
            [InjectOptional] IGameSettingsService gameSettings = null,
            [InjectOptional] IRumble rumble = null)
        {
            _rumble = rumble;
            _cameraService = cameraService;
            _hand = hand;
            _inspector = inspector;
            _outline = outline;
            _worldLock = worldLock;
            _duplicates = duplicates;
            _gameSettings = gameSettings;

            _throw = input.Find(GameInputActions.Throw);
            _toggleHand = input.Find(GameInputActions.ToggleHand);
            _interact = input.Find(GameInputActions.Interact);
            _inspectCard = input.Find(GameInputActions.InspectCard);
            _handStepUp = input.Find(GameInputActions.HandStepUp);
            _handStepDown = input.Find(GameInputActions.HandStepDown);
            _revealLabels = input.Find(GameInputActions.Info);
        }

        public void Tick()
        {
            // The back button does three things, and two of them can collide. It backs out of a
            // panel, and a quick tap of it switches the hand between its pile and its fan - but a
            // tap performs on release, by which time the panel it just closed has already handed
            // the room back. Without this, every panel closed with that button would also reshuffle
            // the hand on the way out. Tracked here, above the early return below, so it keeps
            // running while a panel is up.
            //
            // The release frame is deliberately not a re-arming frame. The button reads as no
            // longer held on exactly the frame the tap performs, so re-arming on "not held" would
            // hand the tap back its permission in the very frame it was meant to be refused - which
            // is the whole thing this exists to prevent.
            // Only on a pad, where this action and switching the hand are the same physical
            // button. On the keyboard they are two separate keys with nothing to disentangle, and
            // reading it there would have holding Info quietly refuse Tab.
            bool onPad = ActiveInputScheme.IsGamepad;
            bool backHeld = onPad && _revealLabels != null && _revealLabels.IsPressed();
            bool backReleased = onPad && _revealLabels != null && _revealLabels.WasReleasedThisFrame();

            if (_worldLock.IsLocked)
                _toggleHandArmed = false;
            else if (!backHeld && !backReleased)
                _toggleHandArmed = true;

            // Whoever holds the room owns the input - the close-up, the album. This runs before
            // the close-up does (see the execution order in CardsInstaller), so the click that
            // closes it is swallowed here instead of also grabbing whatever sits under the cursor.
            if (_worldLock.IsLocked)
            {
                Aim(null);
                return;
            }

            Mouse mouse = Mouse.current;

            if (!ActiveInputScheme.IsGamepad)
            {
                if (mouse == null)
                {
                    Aim(null);
                    return;
                }

                // The right button is the camera's. While it is down the pointer is parked in the
                // middle of the screen, so anything it appears to be over is an accident. On a pad
                // the camera needs no button and the aim is the middle of the screen by design, so
                // there is nothing here to stand aside for - and the same is true under mouse look,
                // where the button has been given back and the aim is the crosshair.
                if (!AimPoint.MouseLookActive && mouse.rightButton.isPressed)
                {
                    Aim(null);
                    return;
                }
            }

            // A HUD button (a skill icon, say) can sit right over a floor card. When the pointer
            // rests on an interactable UI element the click belongs to the button, so aim at nothing:
            // that stops the pickup below - it needs a target - and hides the card's hover outline,
            // while Throw, Toggle Hand and the wheel still work off the keyboard as before.
            // On a pad this is always false: there is no cursor to rest on a button, the HUD is not
            // reachable there at all, and a mouse left parked over a skill icon must not go on
            // blocking pickups from underneath it. See AimPoint.
            bool pointerOverUi = AimPoint.IsOverUi();
            bool interactPressed = _interact != null && _interact.WasPressedThisFrame();
            bool throwPressed = _throw != null && _throw.WasPressedThisFrame();

            // The cursor on keyboard and mouse, the middle of the screen on a pad - where the
            // crosshair is, and the only place a pad player can aim.
            Ray cursorRay = !pointerOverUi
                ? _cameraService.SceenPointToRay(AimPoint.Screen)
                : default;
            RaycastHit cursorHit = default;
            bool hasWorldHit = !pointerOverUi && TryFindWorldHit(cursorRay, out cursorHit);
            Card cursorCard = hasWorldHit
                ? cursorHit.collider.GetComponentInParent<Card>()
                : null;

            bool containerOwnsPointer = false;
            Card selected = _hand.SelectedCard;

            if (!pointerOverUi && selected != null)
            {
                // The open part of a basket has no collider of its own. Its component intersects
                // the same cursor ray at each stack's actual landing height, while the ordinary
                // physics hit guards against selecting a container hidden behind another object.
                // A hit on the basket or one of its child cards belongs to that basket and is not
                // an obstruction.
                float obstructionDistance = hasWorldHit
                    ? cursorHit.distance
                    : float.PositiveInfinity;
                CardStackContainer obstructionOwner = hasWorldHit
                    ? cursorHit.collider.GetComponentInParent<CardStackContainer>()
                    : null;

                if (CardStackContainer.TryFindTarget(
                        cursorRay,
                        obstructionDistance,
                        obstructionOwner,
                        out CardStackContainer container,
                        out CardStackContainer.SlotTarget slot))
                {
                    containerOwnsPointer = true;

                    // A stack remains an ordinary source of cards even while another card is
                    // selected in hand. Physics gives us its topmost collider, so LMB naturally
                    // peels the stack one card at a time instead of the container swallowing the
                    // click after the first pickup.
                    //
                    // Any card the ray found counts, not only one filed into a slot: the open
                    // interior has no collider of its own, so a card that was simply thrown into
                    // the box lies loose in there under the same ray. Refusing it because it is not
                    // parented to the container left such a card unreachable for as long as the
                    // player was holding another one.
                    bool pointsAtCard = cursorCard != null && !cursorCard.IsHeld;
                    Aim(pointsAtCard ? cursorCard : null);

                    bool pickedFromStack = false;
                    if (!throwPressed && interactPressed && pointsAtCard)
                    {
                        pickedFromStack = _hand.PickUp(cursorCard);
                        if (pickedFromStack)
                        {
                            // No buzz for a card that comes up. See RumbleId.CardPicked.
                            Aim(null);
                        }
                        else
                        {
                            // The only reason a card refuses to come up is a full hand, and that is
                            // worth saying on a pad, where there is no cursor resting on the card to
                            // make it obvious which one was refused.
                            _rumble?.Play(RumbleId.Denied);
                        }
                    }

                    if (slot.IsValid)
                    {
                        // F is contextual: over a legal container slot it stores the selected
                        // card; everywhere else the same action keeps its ordinary throw meaning.
                        if (throwPressed)
                            container.TryStore(_hand, selected, slot);
                        else if (!pickedFromStack)
                            container.ShowGhost(selected, slot, _cameraService.MainCamera);
                    }
                }
            }

            if (!containerOwnsPointer)
                Aim(pointerOverUi ? null : cursorCard);

            if (!containerOwnsPointer && interactPressed && _target != null)
            {
                if (_target.IsHeld)
                {
                    _inspector.TryOpen();
                }
                else if (_hand.PickUp(_target))
                {
                    // No buzz for a card that comes up. See RumbleId.CardPicked.
                    Aim(null);
                }
                else
                {
                    _rumble?.Play(RumbleId.Denied);
                }
            }

            if (throwPressed && !containerOwnsPointer)
            {
                // A free throw of a duplicate is filed for the player once the reward is owned -
                // but only a free one. Aiming at a box is handled above, and there the player is
                // choosing the slot themselves, which is a choice the reward must not take away.
                if (_duplicates == null || !_duplicates.TryAutoStore(_hand, _hand.SelectedCard))
                    _hand.ThrowSelected();

                // The thrown card is very likely still under the cursor. Forgetting it here lets
                // the next frame notice it again as a floor card instead of retaining stale aim.
                Aim(null);
            }

            // Performed rather than pressed: on a pad this shares its button with bringing out the
            // HUD labels and only answers a quick tap, which is an interaction the plain "was it
            // pushed down" reading does not see. On the keyboard a tap-less button performs on the
            // press, so Tab behaves exactly as it always did.
            if (_toggleHandArmed && _toggleHand != null && _toggleHand.WasPerformedThisFrame())
                _hand.ToggleLayout();

            // A pad cannot look at the cards in the player's own hand - they are authored below
            // where the crosshair points - so opening the close-up gets a button of its own rather
            // than the mouse's "click the card you are holding".
            if (_inspectCard != null && _inspectCard.WasPressedThisFrame())
                _inspector.TryOpen();

            int steps = ReadHandSteps(mouse);
            int direction = steps > 0 ? 1 : -1;

            for (int i = 0; i < Mathf.Abs(steps); i++)
                _hand.Step(direction);
        }

        /// <summary>
        /// How many cards to carry across the hand this frame, and which way.
        ///
        /// On a mouse this is read the way a stack of paper is thumbed through: pushing the wheel
        /// away sends the card on top under the rest and brings up the next one, and how much wheel
        /// that takes is the player's to set - see WheelStepper, which the album's fan reads the
        /// same way. On a pad the shoulder buttons stand in, one card a press, with no sensitivity
        /// to set because a button has nothing to be sensitive about.
        /// </summary>
        private int ReadHandSteps(Mouse mouse)
        {
            if (ActiveInputScheme.IsGamepad)
            {
                int steps = 0;

                if (_handStepUp != null && _handStepUp.WasPressedThisFrame())
                    steps++;

                if (_handStepDown != null && _handStepDown.WasPressedThisFrame())
                    steps--;

                return steps;
            }

            return mouse != null ? _wheel.Read(mouse.scroll.ReadValue().y, WheelSensitivity) : 0;
        }

        private float WheelSensitivity =>
            _gameSettings?.Current?.WheelSensitivity ?? GameSettingsData.DEFAULT_WHEEL_SENSITIVITY;

        private static bool TryFindWorldHit(Ray ray, out RaycastHit hit)
        {
            // Triggers count here: a card in hand is one, so that it can be pointed at without
            // barging the floor around as it rides along with the camera. The player-only blockers
            // are left out: they are invisible walls the player walks around, and a click aimed at
            // the floor past one belongs to the floor. See GameLayers.
            return Physics.Raycast(
                ray,
                out hit,
                MaxPickDistance,
                GameLayers.WorldPick,
                QueryTriggerInteraction.Collide);
        }

        private void Aim(Card card)
        {
            _target = card;

            // A card in hand communicates selection by being lifted out of the pile. The outline
            // is a floor-only affordance and exists only while the cursor rests on that card.
            Card floorCard = card != null && !card.IsHeld ? card : null;

            if (_outlined != floorCard)
            {
                _outlined = floorCard;

                if (_outlined != null)
                    _outline.SetTarget(_outlined);
                else
                    _outline.Clear();
            }
            else if (floorCard == null)
            {
                // Keep the presenter authoritative even if its target was changed or invalidated
                // outside this controller between two frames with no floor card under the cursor.
                _outline.Clear();
            }

            // Pointing at a fanned-out card claims the selection. Pointing away deliberately does
            // not give it back, so a card reached with the wheel survives the cursor drifting off
            // it on the way to pressing F. In the pile the cursor has no say at all - the top card
            // is always the selected one, and only the wheel changes which card that is.
            if (card != null && card.IsHeld && _hand.Layout == CardHandLayout.Fan)
                _hand.Select(card);
        }
    }
}
