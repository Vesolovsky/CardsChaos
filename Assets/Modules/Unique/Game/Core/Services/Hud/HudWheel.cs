using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using Vesolovsky.Core.Audio;
using Vesolovsky.Core.Localization;
using Vesolovsky.Core.Services;
using Vesolovsky.Core.Services.Input;
using Vesolovsky.Game.Letters;
using Vesolovsky.Game.Services.Skills;
using Vesolovsky.Game.Upgrades;
using CardsChaos.Cards;
using Zenject;

namespace Vesolovsky.Game.Services.Hud
{
    /// <summary>What a slot on the wheel does.</summary>
    public enum HudWheelAction
    {
        Skill,
        Letters,
        Album,
        Upgrades,
        HandLayout,
    }

    /// <summary>How a slot reads right now. Each state mirrors one the HUD already draws.</summary>
    public enum HudWheelSlotState
    {
        /// <summary>Not bought. Shown anyway, dim, so the ring never changes shape.</summary>
        Unowned,

        /// <summary>Owned, off cooldown, and its handler would take the cast.</summary>
        Ready,

        /// <summary>Owned and off cooldown, but it would refuse - no card in hand, a full hand.</summary>
        WouldRefuse,

        /// <summary>Waiting out its cooldown.</summary>
        Cooling,

        /// <summary>A timed skill doing its work. Muscle Memory only.</summary>
        Active,
    }

    /// <summary>Which of the HUD's nine things a slot is.</summary>
    public readonly struct HudWheelSlot
    {
        public readonly HudWheelAction Action;
        public readonly SkillId Skill;

        public HudWheelSlot(HudWheelAction action, SkillId skill = default)
        {
            Action = action;
            Skill = skill;
        }
    }

    /// <summary>Everything the ring needs to draw one slot this frame.</summary>
    public readonly struct HudWheelSlotInfo
    {
        public readonly HudWheelSlotState State;
        public readonly string Label;

        /// <summary>The cooldown ring, 0 to 1, filling as the wait runs down. Zero when not waiting.</summary>
        public readonly float Fill;

        /// <summary>The seconds left, already formatted, or empty when there is nothing to count.</summary>
        public readonly string Countdown;

        public HudWheelSlotInfo(HudWheelSlotState state, string label, float fill, string countdown)
        {
            State = state;
            Label = label;
            Fill = fill;
            Countdown = countdown;
        }

    }

    /// <summary>
    /// Whatever draws the wheel. One implementation, the presenter under the HUD; the wheel only
    /// needs to be able to show it, hide it, and know that it is there at all.
    /// </summary>
    public interface IHudWheelPresenter
    {
        void SetWheelVisible(bool visible);

        /// <summary>
        /// Where the mouse is on the wheel, measured from the middle in the wheel's own units.
        ///
        /// Asked of whatever draws the wheel, because only that knows where the wheel actually is on
        /// screen and how big it is drawn - the player aims at what they can see, so the answer has
        /// to be measured there.
        ///
        /// False when there is no mouse to read: a pad with none attached, or the frame the camera
        /// still holds the cursor.
        /// </summary>
        bool TryGetPointerOffset(out Vector2 offset);

        /// <summary>
        /// How far from the middle still counts as choosing nothing - the radius of the small circle
        /// drawn there. The wheel measures both devices against it, so the zone the player sees is
        /// the zone both of them get.
        /// </summary>
        float CancelRadius { get; }
    }

    /// <summary>
    /// The wheel of everything the HUD can do, and the only way two of the game's audiences can
    /// reach any of it.
    /// </summary>
    public interface IHudWheel
    {
        bool IsOpen { get; }

        /// <summary>How many slots the ring has right now - only what the player can actually use.</summary>
        int SlotCount { get; }

        /// <summary>
        /// How many degrees one slot covers. Falls out of <see cref="SlotCount"/>, so whatever drives
        /// the ring and whatever draws it share one answer and cannot disagree about where a slot is.
        /// </summary>
        float AngleStep { get; }

        /// <summary>The slot the player is pointing at, or -1 when they are pointing at nothing.</summary>
        int Selected { get; }

        /// <summary>Raised when the wheel opens and when it closes.</summary>
        event Action OpenChanged;

        /// <summary>Raised with a slot the player tried to take that would not have taken.</summary>
        event Action<int> Refused;

        HudWheelSlot Slot(int index);

        HudWheelSlotInfo Describe(int index);

        /// <summary>The hub's first line: the selected slot's name, or the wheel's own.</summary>
        string HubName { get; }

        /// <summary>
        /// The hub's second line: why the selected slot would not take, how long it has left, or
        /// the key that closes the wheel when nothing is selected.
        /// </summary>
        string HubDetail { get; }

        /// <summary>Whether the hand is drawn as a fan, so the layout slot can offer the other one.</summary>
        bool HandIsFan { get; }

        void Register(IHudWheelPresenter presenter);

        void Unregister(IHudWheelPresenter presenter);

        /// <summary>Opens the wheel. False when something already holds the room, or there is nothing to draw it with.</summary>
        bool TryOpen();

        void Close();
    }

    /// <summary>
    /// The wheel of everything on the HUD: the five skills, the album, the upgrades screen, the
    /// letters shelf and the hand's pile-or-fan.
    ///
    /// It exists because two audiences cannot reach the HUD with a pointer. A pad has no cursor and
    /// the HUD is deliberately beyond its focus - <c>GameplayHudView</c> marks itself
    /// <see cref="GamepadFocusIgnore"/>, and <see cref="GamepadUiNavigator"/> stands down entirely
    /// while the room is live. And a player with the mouse-look option on has no cursor either: the
    /// camera takes it for as long as the room is theirs. Both get the same ring, on a button of
    /// their own, and the pad's north button - which used to cast Levitate - is now that button.
    ///
    /// WHY IT TAKES THE ROOM. Not for drama: taking the world-interaction lock is the only lever in
    /// this codebase that lifts either of those two gates. It also stops the camera and card pickup,
    /// which is what the wheel wants anyway, and it hands the mouse-look player their cursor back -
    /// at the middle of the screen, which is the hub.
    ///
    /// WHY A PICK WAITS TWO FRAMES. Seven of the nine things on the wheel refuse while the lock is
    /// held, and every one of them refuses SILENTLY: the four skills that check it return false from
    /// <c>TryActivate</c> with no log, no cooldown charged and no event raised, and the album, the
    /// upgrades screen and the letters shelf simply <c>return</c>. So a pick releases the room first
    /// and acts afterwards. One frame is not enough for the album, which asks whether the room was
    /// also free on the frame before (<c>CardAlbumView._roomFreeLastFrame</c>), and nothing in this
    /// project pins its Update against this Tick. Two frames is 33 ms and is spent inside the close
    /// animation, so there is one code path for all nine rather than a special case per item.
    ///
    /// WHY ONE PRESS CANNOT DO TWO THINGS. Three things, none of them luck. The frame the wheel
    /// opens on is remembered, so the opening press cannot also close it. Because the wheel held the
    /// room on the previous frame, the pause menu's and the album's own "was the room free last
    /// frame too" guards are false on the frame it closes - so Escape closes the wheel without also
    /// pausing, and B closes it without also opening the album. And <c>CardInputController</c> runs
    /// at execution order -10 against this Tick's 0, so on any frame this reads a button that
    /// controller has already seen the room as taken and bailed - which is why Interact and Inspect
    /// Card can confirm a pick without also picking a card up off the floor.
    /// </summary>
    public class HudWheel : ITickable, IHudWheel, IDisposable
    {
        // Straight up, then clockwise. Levitate leads because it is the one thing that LOST a pad
        // button to the wheel and the one thing that says "now" by pulsing, and straight up is the
        // direction a thumb finds without looking; the letters shelf - the other thing a pad could
        // never reach - sits just off straight down. Skills take the top and right arc, screens the
        // bottom and left: the grouping is the thing a ring can actually teach.
        //
        // Written out rather than derived, because the slot order is not the SkillId order and an
        // implicit index-is-the-enum mapping is exactly how a mis-wire hides.
        private static readonly HudWheelSlot[] Slots =
        {
            new HudWheelSlot(HudWheelAction.Skill, SkillId.Levitate),
            new HudWheelSlot(HudWheelAction.Skill, SkillId.CardMagnet),
            new HudWheelSlot(HudWheelAction.Skill, SkillId.SmartAlbumOpen),
            new HudWheelSlot(HudWheelAction.Skill, SkillId.HandSort),
            new HudWheelSlot(HudWheelAction.Skill, SkillId.MuscleMemory),
            new HudWheelSlot(HudWheelAction.Letters),
            new HudWheelSlot(HudWheelAction.Album),
            new HudWheelSlot(HudWheelAction.Upgrades),
            new HudWheelSlot(HudWheelAction.HandLayout),
        };

        /// <summary>
        /// The most slots the ring can ever hold - every entry in <see cref="Slots"/>, whether the
        /// player owns it or not. Published because the prefab needs that many sectors authored and
        /// its preview needs to know what it is allowed to ask for. Keep it in step with the table
        /// above; the presenter warns at run time if the prefab has fewer sectors than the wheel has
        /// slots, which is the other half of the same mistake.
        /// </summary>
        public const int MaxSlots = 9;

        // What the ring is made of this time round. Indices into Slots, rebuilt on every open: a
        // skill the player has not bought is not on the wheel at all, so the ring is as wide as what
        // they can actually do and no wider.
        private readonly List<int> _active = new List<int>();

        // How far the stick has to be pushed before it moves the pointer at all. One threshold, not
        // two: the pointer keeps where it was put, so there is no boundary for a resting stick to
        // flicker across.
        private const float StickThreshold = 0.25f;

        // What the stick does, as multiples of the middle circle's radius - so a designer who resizes
        // that circle gets a pad that still feels the same relative to it.
        //
        // The speed is what one second of full deflection covers, and the reach is how far from the
        // middle the pointer may get. Together they set the only two timings that matter: a flick
        // from the middle into a slice, and a flick from one slice across the middle into the
        // opposite one.
        private const float PadPointerSpeed = 10f;
        private const float PadPointerReach = 1.6f;

        // Frames to wait after handing the room back before a pick is performed. See the class doc.
        private const int RoomFreeFramesBeforePick = 2;

        private readonly IWorldInteractionLock _worldLock;
        private readonly CardHand _hand;
        private readonly ISkillService _skills;
        private readonly UpgradeCatalog _catalog;
        private readonly IGameplayPanels _panels;
        private readonly ILetterArchive _letters;
        private readonly ISkillGate _skillGate;
        private readonly IAudioService _audio;

        private readonly InputAction _toggle;
        private readonly InputAction _cancel;
        private readonly InputAction _back;
        private readonly InputAction _confirm;
        private readonly InputAction _confirmPad;
        private readonly InputAction _move;

        private readonly List<IHudWheelPresenter> _presenters = new List<IHudWheelPresenter>();

        private IDisposable _worldHandle;
        private int _openedFrame = -1;
        private int _selected = -1;

        // Where the pad has put the pointer, in the wheel's own units from its middle.
        //
        // A pointer rather than a direction, and that is the whole of it: a direction is only true
        // while the stick is held, so letting go meant letting go of the choice as well - the player
        // had to keep the stick pushed right through the release, and anything less cancelled. This
        // moves while the stick is pushed and stays where it was left. Backing out is then a real
        // movement rather than an absence of one: bring it back through the middle, which is where
        // choosing nothing lives for the mouse too.
        private Vector2 _padPointer;

        private bool _skillGateHeld;
        private bool _navigatorSuspended;

        // A pick the player has committed to, waiting for the room to be theirs again. -1 for none.
        private int _pending = -1;
        private int _pendingFrames;

        public bool IsOpen => _worldHandle != null;

        public float AngleStep => 360f / Mathf.Max(1, _active.Count);

        /// <summary>
        /// Whether a pick has been committed and is waiting for the room to settle. The camera asks,
        /// because the room is formally the player's again for those two frames and mouse look would
        /// otherwise re-open its drag and turn the view on the residue of the flick that picked -
        /// permanently, and right as the panel they picked appears over it.
        /// </summary>
        public bool PickPending => _pending >= 0;

        public int SlotCount => _active.Count;

        public int Selected => _selected;

        public bool HandIsFan => _hand != null && _hand.Layout == CardHandLayout.Fan;

        public event Action OpenChanged;
        public event Action<int> Refused;

        [Inject]
        public HudWheel(
            IWorldInteractionLock worldLock,
            CardHand hand,
            ISkillService skills,
            UpgradeCatalog catalog,
            IInputActions input,
            [InjectOptional] IGameplayPanels panels,
            [InjectOptional] ILetterArchive letters,
            [InjectOptional] ISkillGate skillGate,
            [InjectOptional] IAudioService audio)
        {
            _worldLock = worldLock;
            _hand = hand;
            _skills = skills;
            _catalog = catalog;
            _panels = panels;
            _letters = letters;
            _skillGate = skillGate;
            _audio = audio;

            _toggle = input.Find(GameInputActions.ToggleSkillWheel);
            _cancel = input.Find(GameInputActions.Cancel);
            _back = input.Find(GameInputActions.Back);
            _confirm = input.Find(GameInputActions.Interact);
            _confirmPad = input.Find(GameInputActions.InspectCard);
            _move = input.Find(GameInputActions.Move);
        }

        public HudWheelSlot Slot(int index) =>
            index >= 0 && index < _active.Count ? Slots[_active[index]] : default;

        /// <summary>
        /// Works out what the ring carries this time: everything except a skill the player has not
        /// bought yet.
        ///
        /// Read once, when the wheel opens, and not again while it is up - nothing that could change
        /// the answer can happen behind it, because buying a skill needs the upgrades screen and the
        /// upgrades screen cannot open while the wheel holds the room. A cooldown is not a reason to
        /// leave a slot out: a skill the player owns keeps its place and winds down in it, so the ring
        /// they learnt does not rearrange itself every time they cast something.
        /// </summary>
        private void RebuildActive()
        {
            _active.Clear();

            for (int i = 0; i < Slots.Length; i++)
            {
                HudWheelSlot slot = Slots[i];

                if (slot.Action == HudWheelAction.Skill && !_skills.IsUnlocked(slot.Skill))
                    continue;

                _active.Add(i);
            }
        }

        public void Register(IHudWheelPresenter presenter)
        {
            if (presenter != null && !_presenters.Contains(presenter))
                _presenters.Add(presenter);
        }

        public void Unregister(IHudWheelPresenter presenter)
        {
            if (presenter == null)
                return;

            _presenters.Remove(presenter);

            // Nothing left to draw it with - the HUD has been torn down with the wheel up, which is
            // what leaving for the main menu does. Hand the room back now rather than leaving a lock
            // held over a blank screen; the lock itself says nothing when it leaks.
            if (_presenters.Count == 0 && IsOpen)
                Close();
        }

        public bool TryOpen()
        {
            if (IsOpen)
                return false;

            // Refused, not stacked, while anything at all holds the room. One line and it is
            // complete: every screen in the game that takes the room takes this same lock - the
            // album, the upgrades screen, the pause menu, a card close-up, a letter, the letters
            // shelf - so there is no list of cases here to fall out of date.
            if (_worldLock.IsLocked)
                return false;

            // Nothing to draw it with. An explicit refusal rather than a lock held over a HUD that
            // is not there.
            if (_presenters.Count == 0)
                return false;

            RebuildActive();

            _openedFrame = Time.frameCount;
            _selected = -1;
            _padPointer = Vector2.zero;
            _pending = -1;

            _worldHandle = _worldLock.Acquire(this);

            // The d-pad that reaches a slot is also four live skill bindings, and Hand Sort in
            // particular looks past the world lock on purpose - so without this, pointing at a slot
            // would cast skills. Latched, so releasing it can never clear a hold that is not ours.
            SetSkillGate(true);

            // The lock makes the pad's focus keeper start running. Left alone it would hunt for a
            // Selectable and could light one up on a screen behind the wheel; suspended, it clears
            // the selection every frame, which is what a ring driven by angle wants.
            SetNavigatorSuspended(true);

            foreach (IHudWheelPresenter presenter in _presenters)
                presenter.SetWheelVisible(true);

            _audio?.Play(AudioSFXKey.UpgradesOpen);

            OpenChanged?.Invoke();

            return true;
        }

        public void Close()
        {
            if (!IsOpen)
                return;

            _selected = -1;
            _padPointer = Vector2.zero;

            foreach (IHudWheelPresenter presenter in _presenters)
                presenter.SetWheelVisible(false);

            SetNavigatorSuspended(false);
            SetSkillGate(false);

            // Released last, so nothing above reads a room that is already live again.
            _worldHandle.Dispose();
            _worldHandle = null;

            OpenChanged?.Invoke();
        }

        public void Tick()
        {
            // A pick is already committed. Nothing else is read, so a press landing inside those two
            // settling frames cannot re-open the wheel over a pick that is about to happen.
            if (_pending >= 0)
            {
                TickPendingPick();
                return;
            }

            if (IsOpen)
            {
                TickOpen();
                return;
            }

            if (Pressed(_toggle) && !_worldLock.IsLocked)
                TryOpen();
        }

        public void Dispose()
        {
            _pending = -1;
            WorldInteractionLock.MouseLookSuppressed = false;
            _presenters.Clear();

            SetNavigatorSuspended(false);
            SetSkillGate(false);

            // The room is handed back here as well as in Close, because the scene can go away with
            // the wheel still up. RoomIsLive is static and outlives the scene, so a handle left held
            // leaves the next screen with a crosshair over it that a pad cannot select anything on -
            // and the lock reports nothing at all when that happens.
            _worldHandle?.Dispose();
            _worldHandle = null;
        }

        // --- While it is up ---

        /// <summary>
        /// The wheel is up for exactly as long as its button is down.
        ///
        /// Letting go is the choice: pointing at a slot takes it, pointing at nothing - the middle of
        /// the ring, where the player started - simply closes. That is the one gesture, so there is no
        /// mode to be in and nothing to dismiss; a flick out and back costs nothing.
        /// </summary>
        private void TickOpen()
        {
            // The press that opened it is still being reported this frame; read nothing, so that same
            // press cannot also close it or take whatever the stick happened to be resting on.
            if (Time.frameCount == _openedFrame)
                return;

            TickSelection();

            if (Cancelled())
            {
                Close();
                return;
            }

            // Confirming without letting go, for a player who reaches for it. The button is still
            // down, so a slot that will not take leaves the wheel up and they can point somewhere
            // else - which is the one case where staying open is any use.
            if (_selected >= 0 && (Pressed(_confirm) || Pressed(_confirmPad)))
            {
                Take(_selected, closeOnRefusal: false);
                return;
            }

            if (_toggle != null && _toggle.IsPressed())
                return;

            // Let go. Nothing under the thumb means nothing was wanted - and a slot that will not take
            // still ends the wheel, because the button is up and there is nothing left to hold it
            // open. Anything else leaves it on screen flinching at a press that is already over.
            if (_selected >= 0)
                Take(_selected, closeOnRefusal: true);
            else
                Close();
        }

        /// <summary>
        /// Where the player is pointing, from the stick or from how far the mouse has travelled since
        /// the wheel opened. One answer, whichever device moved.
        /// </summary>
        private void TickSelection()
        {
            Vector2 stick = ActiveInputScheme.IsGamepad && _move != null
                ? _move.ReadValue<Vector2>()
                : Vector2.zero;

            // Gated on the scheme, which is this project's own rule for reading Move: a worn stick
            // resting just above its deadzone would otherwise creep the pointer across the wheel
            // while the player is holding a mouse.
            //
            // The reading is already deadzoned by the player's own setting - GamepadUiNavigator
            // writes it into the Input System's default - so the threshold below is a second, higher
            // bar for "pushed on purpose", not a replacement for it.
            if (_presenters.Count == 0)
                return;

            // One pointer and one hit test, whatever moved it. The wheel is a circle cut into slices:
            // inside the middle circle the pointer is in none of them, and anywhere else it is in
            // exactly one, however far out it has got.
            float cancelRadius = _presenters[0].CancelRadius;

            if (ActiveInputScheme.IsGamepad)
            {
                MovePadPointer(stick, cancelRadius);
                Select(Resolve(_padPointer, cancelRadius));
                return;
            }

            for (int i = 0; i < _presenters.Count; i++)
            {
                if (!_presenters[i].TryGetPointerOffset(out Vector2 offset))
                    continue;

                Select(Resolve(offset, cancelRadius));
                return;
            }

            // Nothing could say where the pointer is - no mouse at all, or the frame the camera still
            // holds the cursor. Leaving the last answer standing would strand a slot lit up and
            // unchangeable, which is indistinguishable from the wheel having stopped working.
            Select(-1);
        }

        /// <summary>
        /// Which slice a point on the wheel is in, or -1 for the circle in the middle. The one rule
        /// both devices are judged by.
        /// </summary>
        private int Resolve(Vector2 point, float cancelRadius) =>
            point.magnitude <= cancelRadius ? -1 : SlotAt(point);

        /// <summary>
        /// Carries the pad's pointer under the stick. Pushed, it travels; let go, it stays exactly
        /// where it was left, which is what makes a choice survive the release.
        ///
        /// Kept on a short leash rather than allowed out to the rim: the leash is the distance back,
        /// and crossing the middle to reach the far side is the one journey the player makes most.
        /// </summary>
        private void MovePadPointer(Vector2 stick, float cancelRadius)
        {
            if (stick.magnitude < StickThreshold)
                return;

            _padPointer += stick * (cancelRadius * PadPointerSpeed * Time.unscaledDeltaTime);
            _padPointer = Vector2.ClampMagnitude(_padPointer, cancelRadius * PadPointerReach);
        }

        /// <summary>
        /// The slot a direction points at. Zero is straight up and the ring runs clockwise, which is
        /// why this is Atan2(x, y) and not the usual (y, x) - the presenter places the slots with
        /// Sin for x and Cos for y for the same reason. These two are one convention written twice,
        /// and they are the first thing to check if the wheel ever takes the wrong slot.
        /// </summary>
        private int SlotAt(Vector2 direction)
        {
            if (_active.Count == 0)
                return -1;

            float step = AngleStep;
            float degrees = Mathf.Atan2(direction.x, direction.y) * Mathf.Rad2Deg;
            if (degrees < 0f)
                degrees += 360f;

            return Mathf.FloorToInt((degrees + step * 0.5f) / step) % _active.Count;
        }

        private void Select(int index)
        {
            if (_selected == index)
                return;

            _selected = index;

            // Only on a real change: at full deflection the direction is read every frame, and a
            // sound per frame is a buzz. The ring holds no Selectable, so there is no free hover
            // sound to inherit from a button.
            if (index >= 0)
                _audio?.Play(AudioSFXKey.ButtonHover);
        }

        // --- Taking a slot ---

        /// <summary>
        /// Commits to a slot, or refuses it.
        ///
        /// A refusal the wheel could see coming - a skill still cooling, one that wants a card in hand
        /// - flinches the slot and says so. Whether the wheel then goes depends on whether the player
        /// is still holding it open: on a release there is nothing left to hold it, so it closes; on a
        /// confirm button pressed mid-hold it stays, and they can point somewhere else.
        /// </summary>
        private void Take(int index, bool closeOnRefusal)
        {
            if (!CanTake(index))
            {
                _audio?.Play(AudioSFXKey.ButtonHover);
                Refused?.Invoke(index);

                if (closeOnRefusal)
                    Close();

                return;
            }

            _audio?.Play(AudioSFXKey.ButtonClick);

            _pending = index;
            _pendingFrames = 0;

            // Set before the room is handed back, so the camera never sees a frame that is both free
            // and unguarded.
            WorldInteractionLock.MouseLookSuppressed = true;

            Close();
        }

        private bool CanTake(int index)
        {
            HudWheelSlot slot = Slot(index);
            if (slot.Action != HudWheelAction.Skill)
                return true;

            // Owned, off cooldown, and nothing about the hand in the way. NOT asked of the handler:
            // four of the five answer with the world lock, and the wheel is the one holding it - so
            // asking them here would refuse every cast the wheel exists to make. The handler is the
            // authority at the one moment its answer means anything, which is inside Perform, after
            // the room has been handed back. See SkillRefusal.
            return _skills.IsReady(slot.Skill) && SkillRefusal(slot.Skill).Length == 0;
        }

        private void TickPendingPick()
        {
            // Something else took the room in the meantime - the endgame leaving for the credits is
            // the real case. Drop the pick rather than firing it into a room that is not ours.
            if (!WorldInteractionLock.RoomIsLive)
            {
                _pending = -1;
                WorldInteractionLock.MouseLookSuppressed = false;
                return;
            }

            // Counted from the frame AFTER the release: the room only turned live partway through
            // the release frame, and whether the album's own Update had already run by then is not
            // something this project pins down.
            if (++_pendingFrames < RoomFreeFramesBeforePick)
                return;

            int index = _pending;
            _pending = -1;
            WorldInteractionLock.MouseLookSuppressed = false;

            Perform(index);
        }

        private void Perform(int index)
        {
            HudWheelSlot slot = Slot(index);

            switch (slot.Action)
            {
                case HudWheelAction.Skill:
                    if (!_skills.CanActivate(slot.Skill) || !_skills.TryActivate(slot.Skill))
                        WarnRefused(slot.Skill.ToString());

                    break;

                case HudWheelAction.Letters:
                    if (_letters != null && !_letters.TryOpen())
                        WarnRefused(nameof(HudWheelAction.Letters));

                    break;

                // The one pick with nothing to report: the panel channel is an event and the album
                // decides for itself. Its own guard is what the two settling frames are for.
                case HudWheelAction.Album:
                    _panels?.ToggleAlbum();
                    break;

                case HudWheelAction.Upgrades:
                    _panels?.ToggleUpgrades();
                    break;

                case HudWheelAction.HandLayout:
                    _hand?.ToggleLayout();
                    break;
            }
        }

        // Never silent. A pick that lands on nothing is indistinguishable from a broken wheel, and
        // every one of the seven things that can refuse here refuses without a word of its own.
        private static void WarnRefused(string what) =>
            Debug.LogWarning($"[{nameof(HudWheel)}] '{what}' refused the pick after the wheel closed.");

        // --- What the ring draws ---

        public HudWheelSlotInfo Describe(int index)
        {
            HudWheelSlot slot = Slot(index);

            if (slot.Action != HudWheelAction.Skill)
                return new HudWheelSlotInfo(
                    HudWheelSlotState.Ready, LabelFor(slot), 0f, string.Empty);

            SkillId id = slot.Skill;
            string label = LabelFor(slot);

            if (!_skills.IsUnlocked(id))
                return new HudWheelSlotInfo(HudWheelSlotState.Unowned, label, 0f, string.Empty);

            // A timed skill sweeps the same normalized value twice - once as it works, once as it
            // recovers - so the two phases are told apart by asking, exactly as the HUD's own button
            // does. Without that the ring appears to reset halfway through the wait.
            if (_skills.IsActive(id))
                return new HudWheelSlotInfo(
                    HudWheelSlotState.Active, label,
                    1f - _skills.GetCooldownNormalized(id), Countdown(_skills.GetActiveRemaining(id)));

            float cooldown = _skills.GetCooldownRemaining(id);
            if (cooldown > 0f)
                return new HudWheelSlotInfo(
                    HudWheelSlotState.Cooling, label,
                    1f - _skills.GetCooldownNormalized(id), Countdown(cooldown));

            return new HudWheelSlotInfo(
                SkillRefusal(id).Length == 0
                    ? HudWheelSlotState.Ready
                    : HudWheelSlotState.WouldRefuse,
                label, 0f, string.Empty);
        }

        // Pointing at nothing is itself a choice - letting go there shuts the wheel and does nothing
        // else - so the middle says so in the same place every slot says its own name.
        public string HubName =>
            _selected < 0 ? LocalizedText.Get(CloseName) : LabelFor(Slot(_selected));

        public string HubDetail
        {
            get
            {
                if (_selected < 0)
                    return string.Empty;

                HudWheelSlot slot = Slot(_selected);
                if (slot.Action == HudWheelAction.Letters && _letters != null)
                    return $"{_letters.ReadCount}/{_letters.TotalCount}";

                if (slot.Action != HudWheelAction.Skill)
                    return string.Empty;

                HudWheelSlotInfo info = Describe(_selected);

                switch (info.State)
                {
                    // What the player would be buying, in the catalog's own words.
                    case HudWheelSlotState.Unowned:
                        return DefinitionFor(slot.Skill)?.Description ?? string.Empty;

                    case HudWheelSlotState.Cooling:
                    case HudWheelSlotState.Active:
                        return info.Countdown;

                    case HudWheelSlotState.WouldRefuse:
                        return LocalizedText.Get(SkillRefusal(slot.Skill));

                    default:
                        return string.Empty;
                }
            }
        }

        /// <summary>
        /// Why a skill that is owned and off cooldown would still not fire - in the player's terms,
        /// and empty when it would. The English of the line, not the translation: whoever shows it
        /// looks it up, and whoever only wants a yes or no reads its length.
        ///
        /// This mirrors each handler's own conditions MINUS the world lock, and that omission is the
        /// whole point. Four of the five handlers open with <c>!_worldLock.IsLocked</c>, and the wheel
        /// is the thing holding that lock - so asking them directly would have the wheel refuse every
        /// cast it exists to make. The lock is not a reason to refuse here; it is handed back before
        /// the cast, which is what the two settling frames in TickPendingPick are for.
        ///
        /// Written against these handlers, which are the authority and will drift if they change:
        /// CardMagnetSkill wants a selected card and a free slot, SmartAlbumOpenSkill and
        /// LevitateSkill a selected card, HandSortSkill more than one card, MuscleMemorySkill nothing
        /// at all beyond the room.
        /// </summary>
        private string SkillRefusal(SkillId id)
        {
            if (_hand == null)
                return string.Empty;

            switch (id)
            {
                // Only ever refused by the room, which the wheel hands back before casting.
                case SkillId.MuscleMemory:
                    return string.Empty;

                // The one that does not want a card chosen - it wants more than one to put in order.
                case SkillId.HandSort:
                    return _hand.Cards.Count > 1 ? string.Empty : NothingToSort;

                // Pulls cards in, so it needs a set to read and somewhere to put them.
                case SkillId.CardMagnet:
                    if (_hand.SelectedCard == null)
                        return PickUpACardFirst;

                    return _hand.FreeSlots > 0 ? string.Empty : YourHandIsFull;

                case SkillId.SmartAlbumOpen:
                case SkillId.Levitate:
                    return _hand.SelectedCard == null ? PickUpACardFirst : string.Empty;

                default:
                    return string.Empty;
            }
        }

        private string LabelFor(HudWheelSlot slot)
        {
            switch (slot.Action)
            {
                case HudWheelAction.Skill:
                    return DefinitionFor(slot.Skill)?.DisplayName ?? slot.Skill.ToString();

                case HudWheelAction.Letters:
                    return LocalizedText.Get(LettersName);

                case HudWheelAction.Album:
                    return LocalizedText.Get(AlbumName);

                case HudWheelAction.Upgrades:
                    return LocalizedText.Get(UpgradesName);

                case HudWheelAction.HandLayout:
                    return LocalizedText.Get(HandIsFan ? SwitchToPileName : SwitchToHandName);

                default:
                    return string.Empty;
            }
        }

        private SkillDefinition DefinitionFor(SkillId id) => _catalog?.FindSkill(id);

        // Copied in behaviour from the HUD's own skill button, so the two readouts round the same
        // second the same way and never disagree by one.
        private static string Countdown(float seconds)
        {
            int whole = Mathf.CeilToInt(Mathf.Max(0f, seconds));

            return whole >= 60
                ? $"{whole / 60}:{whole % 60:00}"
                : whole.ToString();
        }

        // --- Borrowed state, latched so it is never cleared on someone else's behalf ---

        private void SetSkillGate(bool blocked)
        {
            if (_skillGate == null || _skillGateHeld == blocked)
                return;

            _skillGateHeld = blocked;
            _skillGate.Blocked = blocked;
        }

        private void SetNavigatorSuspended(bool suspended)
        {
            if (_navigatorSuspended == suspended)
                return;

            _navigatorSuspended = suspended;

            // A flag of its own rather than GamepadUiNavigator.Suspended, which the album's cursor
            // clears unconditionally on every frame the album is shut - one write from here would be
            // undone within the same frame, and re-asserting it per frame would only be a coin flip
            // over which component wrote last.
            GamepadUiNavigator.SuspendedByRoomUi = suspended;
        }

        // --- Input ---

        private bool Cancelled() =>
            Pressed(_cancel) || ActiveInputScheme.IsGamepad && Pressed(_back);

        private static bool Pressed(InputAction action) =>
            action != null && action.WasPressedThisFrame();

        // --- The words the wheel owns ---
        //
        // English in the source, looked up by that English at read time - the project's own scheme,
        // which answers with the English itself when a translation is missing. The nine slot labels
        // are NOT here: the skills carry their own localized names in the catalog, and the other four
        // reuse strings the HUD and the letters shelf already have.

        private const string CloseName = "Close";
        private const string LettersName = "Letters";
        private const string AlbumName = "Album";
        private const string UpgradesName = "Upgrades";
        private const string SwitchToHandName = "Switch to hand";
        private const string SwitchToPileName = "Switch to pile";
        private const string PickUpACardFirst = "Pick up a card first";
        private const string YourHandIsFull = "Your hand is full";
        private const string NothingToSort = "Nothing to sort";
    }
}
