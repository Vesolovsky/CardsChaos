using System.Collections.Generic;
using CardsChaos.Cards;
using CardsChaos.Cards.Album;
using Cysharp.Threading.Tasks;
using PrimeTween;
using UniRx;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.Localization;
using UnityEngine.Localization.Settings;
using UnityEngine.UI;
using Vesolovsky.Core.Audio;
using Vesolovsky.Core.Services;
using Vesolovsky.Core.Services.Input;
using Vesolovsky.Core.Services.Settings;
using Vesolovsky.Core.UISystem;
using Vesolovsky.Core.UISystem.UIComponents;
using Vesolovsky.Game.Services.Hud;
using Vesolovsky.Game.Services.Skills;
using Vesolovsky.Game.Services.Stats;
using Vesolovsky.Game.Services.Upgrades;
using Vesolovsky.Game.Localization;
using Vesolovsky.Game.Views.Album;
using VInspector;
using Zenject;

namespace Vesolovsky.Game.Views
{
    /// <summary>
    /// The album: the sets down one side, the open set's pages in the middle, and the cards
    /// currently in hand piled up ready to be filed.
    ///
    /// The view owns the wiring and nothing else. Which set is open and which page is showing are
    /// its business because they are about looking; what a card is and where it is allowed to go
    /// belong to the view model.
    ///
    /// The same album serves two places. In the room it is a panel the player toggles, holding the
    /// room still while it is up. Opened from the main menu it is a display case instead: the hand
    /// is not drawn, nothing can be dragged, and closing it means the view is gone rather than
    /// hidden. Everything else - the sets, the pages, the close-up - is the one implementation.
    ///
    /// It is also the close-up's <see cref="IFlipHintState"/>: the close-up teaches how to turn a
    /// card over, and whether that still needs teaching is a question about the save, which the
    /// view already has a view model to ask.
    /// </summary>
    public class CardAlbumView : View<ICardAlbumViewModel>, IFlipHintState
    {
        [Header("Sets")]
        [Tooltip("The vertical layout the set buttons are spawned into.")]
        [SerializeField] private RectTransform setButtonsContainer;

        [SerializeField] private AlbumSetButton setButtonPrefab;

        [Tooltip("The list the set buttons scroll inside. Leave empty to take the one the buttons " +
                 "container already sits in.")]
        [SerializeField] private ScrollRect setButtonsScroll;

        [Header("Pages")]
        [SerializeField] private AlbumPageStrip pages;

        [Tooltip("Optional until the paging buttons exist. Without them the album still opens; " +
                 "it just cannot be turned past the first page.")]
        [SerializeField] private VButton nextPageButton;

        [SerializeField] private VButton previousPageButton;

        [Tooltip("Optional. The two paging labels, which type their key onto themselves for a " +
                 "moment when the album opens - see AlbumPageKeyHint. Left empty the labels simply " +
                 "read what they were authored to read.")]
        [SerializeField] private AlbumPageKeyHint previousPageKeyHint;

        [SerializeField] private AlbumPageKeyHint nextPageKeyHint;

        [Tooltip("Optional. Shuts the album, the same as Escape does. Only ever shown on the " +
                 "album opened from the main menu, where there is no HUD button and no key the " +
                 "player has been taught yet - in the room the album is a panel the player " +
                 "toggles, and a button to close it would be clutter. Switched on and off from " +
                 "code, so whether it is enabled in the prefab makes no difference.")]
        [SerializeField] private VButton closeButton;

        [Header("Hand")]
        [SerializeField] private AlbumHandFan handPile;

        [Tooltip("Names the set of the card on top of the hand pile, sitting under the pile. Blank " +
                 "while the hand is empty. Follows the \"Translate card set names\" setting, so it " +
                 "says the same thing as the category list beside it and as the header above the " +
                 "spread - a player filing a card should never be reading two names for one set.")]
        [SerializeField] private VText handSetNameText;

        [Header("Dragging")]
        [SerializeField] private AlbumDragController drag;

        [Header("Inspect")]
        [SerializeField] private AlbumCardInspector inspector;

        [Header("Endgame")]
        [Tooltip("The normal album layout (BG): categories, pages, top and bottom panels. Switched " +
                 "off when the album opens into its endgame state.")]
        [SerializeField] private GameObject normalLayout;

        [Tooltip("The endgame layout: the one final-card slot and the closing stat lines. Switched " +
                 "on instead of the normal layout while the player holds the final card.")]
        [SerializeField] private AlbumFinalCardLayout finalLayout;

        [Header("Header labels")]
        [Tooltip("Current page over total, as X / Y.")]
        [SerializeField] private VText pageText;

        [Tooltip("The open set's name. Typed out letter by letter whenever the set changes.")]
        [SerializeField] private TypewriterText setName;

        [Tooltip("The open set's collection progress, correctly filed over total, as Z / K.")]
        [SerializeField] private VText collectionProgressText;

        [Tooltip("The little kick the progress label takes when its number changes. Keep it " +
                 "small - this is meant to be felt, not seen.")]
        [SerializeField] private Vector3 progressPunch = new Vector3(0.12f, 0.12f, 0f);

        [SerializeField] private float progressPunchDuration = 0.3f;

        [Tooltip("How many times the kick oscillates. Lower is gentler - a single settle rather " +
                 "than a buzz. This is the vibrato.")]
        [SerializeField] private float progressPunchFrequency = 3f;

        [Header("Skill points")]
        [Tooltip("Optional. The line that drops into the top panel to say a skill point has just " +
                 "been earned. Left empty the points are still paid, just never announced here.")]
        [SerializeField] private AlbumSkillPointLabel skillPointLabel;

        private readonly List<AlbumSetButton> _setButtons = new List<AlbumSetButton>();

        // The same accumulate-then-step rule the pile out in the room uses, so one notch means one
        // card in both places and one setting governs both.
        private readonly WheelStepper _wheel = new WheelStepper();

        // Reused each scroll to find what the cursor is over, so a wheel notch over a scrolling
        // list is not also spent cycling the hand.
        private readonly List<RaycastResult> _scrollRaycast = new List<RaycastResult>();

        private DiContainer _container;
        private IAlbumFocusRequest _albumFocus;
        private IGameplayPanels _panels;
        private IPlayerStats _playerStats;
        private ISkillPointAwards _skillPointAwards;
        private IInputActions _input;
        private IGameSettingsService _gameSettings;

        // The album lists its sets alphabetically in the language they are shown in, so this is
        // what says the list has to be built again in a different order.
        private IAlbumSetOrder _setOrder;
        private InputAction _toggleAction;
        private InputAction _flipCardAction;
        private InputAction _previousPageAction;
        private InputAction _nextPageAction;
        private InputAction _cancelAction;
        private InputAction _backAction;
        private InputAction _handStepUpAction;
        private InputAction _handStepDownAction;
        private InputAction _categoryScrollAction;

        private AlbumGamepadCursor _gamepadCursor;
        private InputAction _categoryPreviousAction;
        private InputAction _categoryNextAction;

        // The room was the player's on the previous frame; see Toggle.
        private bool _roomFreeLastFrame = true;

        // The frame the album last came up on. Whatever opened it is still reported as pressed for
        // the rest of that frame, and some of the buttons the album reads are buttons the room
        // reads too - see the guard in Update.
        private int _openedFrame = -1;

        // How long the stick has been held over, which is what the acceleration below is built on.
        private float _categoryHeldFor;

        // True while this view is the one holding the skills quiet; see ApplySkillGate.
        private bool _skillsHeldByAlbum;
        private ISkillGate _skillGate;

        // How far the stick has to go over before the set list starts moving.
        private const float CategoryStickDeadzone = 0.25f;

        // Sets stepped per second at full deflection, before the stick has been held long enough
        // to start winding up.
        private const float CategoryStepsPerSecond = 7f;

        // Seconds of holding before the wind-up starts, so a nudge stays a nudge.
        private const float CategoryWindUpDelay = 0.25f;

        // Seconds from there to full speed.
        private const float CategoryWindUpDuration = 0.9f;

        // How much faster the wound-up list runs. Seven a second becomes forty-two, which crosses
        // fifty-one sets in about a second and a half of holding.
        private const float CategoryMaxWindUp = 6f;

        // The right stick walks the set list. It is analogue, so it accelerates on its own the
        // longer it is held over - which is what fifty-one sets needs and what a d-pad tapped
        // fifty-one times does not give.
        private float _categoryScrollCharge;
        private AlbumSetButton _openSet;

        // The scroll view found above the buttons container when none was authored. NonSerialized
        // because Unity keeps private serializable fields across an edit-to-play domain reload, and
        // a cache filled in play mode has no business surviving into the next one.
        [System.NonSerialized] private ScrollRect _resolvedSetButtonsScroll;

        // What the collection label currently reads, so the punch only fires when the number
        // actually moves - filing the wrong card raises the change event without changing the
        // count, and that should not kick the label.
        private int _shownCollectionCount = -1;

        // Read once, at setup, and then trusted: whether the room's half of the album exists is
        // settled by which scene we are in and cannot change while the view is alive.
        private bool _readOnly;

        // A display-case album closes by destroying itself, and Escape can be pressed again while
        // the closing animation is still running.
        private bool _isUnloading;

        // How many opens still get the paging keys typed onto their labels. It is a nudge for a
        // player who has not found the keys yet, so it is spent over the first few opens and then
        // never seen again.
        private const int KeyHintOpens = 3;

        // Static, and so counted across the whole run rather than per album: walking out to the
        // menu and back in builds a new view, and three more announcements would then follow every
        // trip. Deliberately not saved - a session is exactly the span over which the player either
        // notices the keys or does not.
        private static int _keyHintOpensSpent;

        // Whether this album has ever written the paging keys onto its labels. Once it has, the
        // keys simply live there (see AlbumPageKeyHint's Keep Key Shown), which means they have to
        // be rewritten whenever what they should read changes - a rebind, or the player putting the
        // mouse down and picking a pad up. Per view rather than static: it is about these labels.
        private bool _pagingKeysAnnounced;

        // The focus channel is optional so the album still builds while the upgrade system is
        // being wired up; Smart Album Open simply does nothing until its installer is present.
        [Inject]
        private void InjectContainer(
            DiContainer container,
            [InjectOptional] IAlbumFocusRequest albumFocus,
            [InjectOptional] IGameplayPanels panels,
            [InjectOptional] IPlayerStats playerStats,
            [InjectOptional] ISkillPointAwards skillPointAwards,
            [InjectOptional] IInputActions input,
            [InjectOptional] ISkillGate skillGate,
            [InjectOptional] IGameSettingsService gameSettings,
            [InjectOptional] IAlbumSetOrder setOrder)
        {
            _setOrder = setOrder;

            _container = container;
            _albumFocus = albumFocus;
            _panels = panels;
            _playerStats = playerStats;
            _skillPointAwards = skillPointAwards;
            _input = input;
            _skillGate = skillGate;
            _gameSettings = gameSettings;

            if (_gameSettings != null)
                _gameSettings.Applied += OnSettingsApplied;

            // The set buttons look after themselves, but the header beside them is written here -
            // so with set names being translated, a language changed with the album open would
            // leave the header naming the set in the language before last.
            LocalizationSettings.SelectedLocaleChanged += OnSelectedLocaleChanged;

            // The list's order, not just its words. Separate from the locale hook above because
            // the setting moves it too, and because the order service is the one thing that knows
            // whether the order actually changed.
            if (_setOrder != null)
                _setOrder.Changed += RebuildSetButtons;
        }

        private void OnSelectedLocaleChanged(Locale locale)
        {
            RefreshSetNameHeader(TranslateSetNames);
            RefreshHandSetName();
        }

        /// <summary>
        /// Starts the key-hint budget over with each run of the game. Statics outlive a play
        /// session in the editor when domain reloading is switched off, which would have the hints
        /// already spent the second time Play is pressed.
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetKeyHintBudget() => _keyHintOpensSpent = 0;

        protected override void InitialViewSetup(IViewInitData viewInitData)
        {
            base.InitialViewSetup(viewInitData);

            _readOnly = ViewModel.IsReadOnly;

            drag.Initialize(ViewModel, ViewModel.Artwork);
            drag.SetInteractive(!_readOnly);
            inspector.Initialize(ViewModel.Artwork, this);
            pages.Initialize(drag, inspector, ViewModel.Album, ViewModel.Artwork);

            if (_readOnly)
            {
                // The pile is a view of the hand out in the room, and in the menu there is no
                // room and no hand. Taken away rather than left empty: an empty pile invites a
                // drag that could never land anywhere.
                if (handPile != null)
                    handPile.gameObject.SetActive(false);
            }
            else
            {
                handPile.Initialize(drag, inspector, ViewModel.Hand);
            }

            BuildSetButtons();
            BindPagingButtons();

            pages.PageChanged += RefreshPaging;
            drag.CardFiledCorrectly += pages.OnCardFiledCorrectly;
            ViewModel.AlbumChanged += OnAlbumChanged;

            // "Set sense" marks the sets the player is carrying a card from, so the marking moves
            // exactly when the hand does - filing a card, taking one back out, cycling the pile.
            // The name under the pile rides the same event, for the same reason.
            if (ViewModel.Hand != null)
            {
                ViewModel.Hand.Changed += RefreshSetPulses;
                ViewModel.Hand.Changed += RefreshHandSetName;
            }

            // Announced by whoever pays the points rather than worked out here from a finished
            // page: what a page or a set is worth is the rewarder's business, and this only reads
            // the number out.
            if (_skillPointAwards != null)
                _skillPointAwards.Awarded += OnSkillPointsAwarded;

            if (_albumFocus != null)
                _albumFocus.OpenRequested += OnAlbumFocusRequested;

            // The HUD's album button pulls the same lever the toggle key does.
            if (_panels != null)
                _panels.AlbumToggleRequested += Toggle;

            if (_input != null)
            {
                // The room's album key toggles a panel the player carries around with them. The
                // menu's album is not that: it was asked for by name and Escape is the way back
                // out, so the key is left unbound there rather than quietly doing something the
                // player has never been taught in a screen that never mentions it.
                if (!_readOnly)
                    _toggleAction = _input.Find(GameInputActions.ToggleAlbum);

                // Turning a card over in the close-up works however the album was opened.
                _flipCardAction = _input.Find(GameInputActions.FlipCard);

                // Paging from the keyboard, so the hand can stay on the wheel and the cards
                // instead of travelling to the arrows at the edge of the spread. Read only while
                // the album is open and the close-up is not, so they cost the room nothing.
                _previousPageAction = _input.Find(GameInputActions.AlbumPreviousPage);
                _nextPageAction = _input.Find(GameInputActions.AlbumNextPage);

                // Backing out, from either kind of hardware: Escape on the keyboard, Start on a pad.
                _cancelAction = _input.Find(GameInputActions.Cancel);
                _backAction = _input.Find(GameInputActions.Back);

                // What the wheel does for a mouse: carry a card across the hand.
                _handStepUpAction = _input.Find(GameInputActions.HandStepUp);
                _handStepDownAction = _input.Find(GameInputActions.HandStepDown);
                _categoryScrollAction = _input.Find(GameInputActions.UiScroll);
                _categoryPreviousAction = _input.Find(GameInputActions.AlbumCategoryPrevious);
                _categoryNextAction = _input.Find(GameInputActions.AlbumCategoryNext);

                // A key written onto a label stays there, so it has to be redrawn when it stops
                // being the right key. The service raises this for a rebind and for a change of
                // hardware alike, which is the case that had the labels still offering Q and E to
                // a player who had just picked up a pad.
                _input.BindingsChanged += RefreshPagingKeys;
            }

            if (drag != null && pages != null)
            {
                _gamepadCursor = new AlbumGamepadCursor(
                    drag, pages, handPile, finalLayout, inspector,
                    GetComponentInParent<Canvas>(), _input);
            }

            ViewModel.IsOpen
                .Subscribe(OnIsOpenChanged)
                .AddTo(this);

            // Something has to be showing, and the first set is as good a guess as any - the
            // album has no notion yet of which one the player was last looking at.
            if (_setButtons.Count > 0)
                OpenSet(_setButtons[0]);

            if (_readOnly)
                OpenAsDisplayCase();
        }

        /// <summary>
        /// Brings the menu's album up. There is no room to ask and no toggle to wait for - it was
        /// added to the screen to be looked at, so it is already open by the time anything else
        /// runs, and the state is set here so Escape and the endgame check both read it correctly.
        /// </summary>
        private void OpenAsDisplayCase()
        {
            ViewModel.Open();

            AudioService.Play(AudioSFXKey.AlbumOpen);

            RefreshAlbumDisplay();

            // A finished game opens on the closing spread rather than on the sets.
            ApplyEndgameMode();

            ScrollToOpenSet();

            if (pages != null)
                pages.SetFullResolutionEnabled(true);

            AnnouncePagingKeys();
        }

        /// <summary>
        /// What the close-up's flip nudge names, or nothing at all - which is how the close-up is
        /// told not to nudge. Nothing once the player has turned a card over, which retires the
        /// nudge for good and across sessions; nothing while hints are switched off, the same
        /// setting that silences the room's HUD nudges; and nothing where there is no input
        /// service to ask what the key even is.
        ///
        /// Asked for on every open rather than read once, so a rebind, a pad being picked up, the
        /// setting being changed and the lesson being learned are all picked up with nothing to
        /// refresh.
        /// </summary>
        public string FlipKeyDisplay()
        {
            if (_input == null || ViewModel == null || ViewModel.HasFlippedCard)
                return null;

            bool hintsEnabled = _gameSettings?.Current == null || _gameSettings.Current.ShowHints;

            return hintsEnabled ? _input.Display(GameInputActions.FlipCard) : null;
        }

        /// <summary>
        /// Whether set buttons show the translated name rather than the English one printed on the
        /// cards. Off unless the player has asked for it, and off when there are no settings at all
        /// - a bare test scene should show the names the artwork uses.
        /// </summary>
        private bool TranslateSetNames =>
            _gameSettings?.Current != null && _gameSettings.Current.TranslateCardSetNames;

        /// <summary>
        /// Re-states the setting on every set button. Subscribed to the settings service rather than
        /// read once at build time, so toggling it with the album open changes the list under the
        /// player instead of waiting for the album to be reopened.
        /// </summary>
        private void OnSettingsApplied(GameSettingsData settings)
        {
            bool translate = settings != null && settings.TranslateCardSetNames;

            foreach (AlbumSetButton button in _setButtons)
                button?.SetTranslateName(translate);

            RefreshSetNameHeader(translate);
            RefreshHandSetName();
        }

        /// <summary>
        /// Re-states the header over the spread. It names the same set as the highlighted button,
        /// so it has to move with them or the two disagree while the album is open. SetImmediate
        /// rather than Play: the set did not change, only how its name is written, and typing it
        /// out again would read as the album having switched sets.
        /// </summary>
        private void RefreshSetNameHeader(bool translate)
        {
            if (setName != null && _openSet != null && _openSet.Set != null)
                setName.SetImmediate(CardSetDisplayName.For(_openSet.Set, translate));
        }

        /// <summary>
        /// A card has just been turned over in the close-up. Written down through the view model,
        /// which puts it in the save: the flip is simple enough that a player who has done it once
        /// does not need telling again, in this session or any later one.
        /// </summary>
        public void OnCardFlipped() => ViewModel?.MarkCardFlipped();

        /// <summary>
        /// Types the paging keys onto their labels for a moment, for the first few opens of the
        /// session. Skipped once the budget is spent, and skipped for an album that has opened onto
        /// the closing spread, where the paging labels are not even on screen - an announcement
        /// nobody can see should not be one of the three.
        /// </summary>
        private void AnnouncePagingKeys()
        {
            if (_input == null || _keyHintOpensSpent >= KeyHintOpens)
                return;

            if (previousPageKeyHint == null && nextPageKeyHint == null)
                return;

            if (normalLayout != null && !normalLayout.activeSelf)
                return;

            _keyHintOpensSpent++;

            WritePagingKeys();
        }

        /// <summary>
        /// Redraws the keys already on the paging labels, for a rebind or a change of hardware.
        /// Not an announcement: it spends none of the budget and does nothing to labels that have
        /// never carried a key, so a player who has used up their three nudges is not handed a
        /// fourth by picking up a pad.
        /// </summary>
        private void RefreshPagingKeys()
        {
            if (_pagingKeysAnnounced)
                WritePagingKeys();
        }

        private void WritePagingKeys()
        {
            if (_input == null)
                return;

            _pagingKeysAnnounced = true;

            previousPageKeyHint?.Announce(_input.Display(GameInputActions.AlbumPreviousPage));
            nextPageKeyHint?.Announce(_input.Display(GameInputActions.AlbumNextPage));
        }

        private void Update()
        {
            if (ViewModel == null)
                return;

            // The inspect is a layer over the album, so while it is open it owns the input: the
            // same inputs that would page or close the album turn and shut the card instead. Routed
            // through here rather than read in the inspector's own Update so that a single Escape
            // can never close the card and the album in one frame - only one place reads it.
            if (inspector != null && inspector.IsOpen)
            {
                // The close-up owns the pad while it is up. This cursor is not ticked on these
                // frames, so on a screen where the button navigator is running instead of it - the
                // finished album's closing spread - nothing else would stop the navigator stepping
                // the selection about behind the card, or submitting a button underneath it. Handed
                // back by the cursor's own next tick, which either takes the screen over again or
                // stands the navigator back up.
                GamepadUiNavigator.Suspended = true;

                DriveInspector();
                return;
            }

            if (_toggleAction != null && _toggleAction.WasPressedThisFrame())
            {
                Toggle();
                _roomFreeLastFrame = WorldInteractionLock.RoomIsLive;
                return;
            }

            // Nothing at all on the frame the album came up on.
            //
            // Whatever opened it is still reported as pressed for the rest of that frame, and the
            // album deliberately reads buttons the room also reads - the two are never listening at
            // once, which is exactly what lets them share. The seam is the moment one hands over to
            // the other, and one action crosses it: Smart Album Open shares the pad's d-pad right
            // with turning to the next page, so the skill's own press arrived here and paged
            // straight off the spread it had just picked out. Right set, wrong page.
            //
            // A frame rather than the one action, because the pairing is not fixed - a player may
            // re-bind either side onto the other, which the conflict check now allows on purpose
            // (see GameInputActions.MayShareBinding). Anything that opens this screen is spent by
            // the time it is open.
            if (ViewModel.IsOpen.Value && Time.frameCount != _openedFrame)
            {
                // The pad drives the album through a pointer that jumps between the pile and the
                // slots; see AlbumGamepadCursor. Ticked before the paging below so a card being
                // carried can hold the pages still while it is in the air.
                _gamepadCursor?.Tick();

                HandleGamepadHandStep();
                HandleGamepadCategories();

                // The wheel reorders the hand from anywhere on the album, not only while the cursor
                // rests on the fan - the order is the whole point of the screen, so it stays to
                // hand however far the cursor has wandered. The room owns the wheel only while the
                // album is shut (this view holds the world lock while it is open), so the two never
                // both act on one notch.
                HandleHandScroll();
                HandlePagingKeys();

                // Escape only ever closes. Bound the other way round it would fight every other
                // panel that wants the same key to back out of itself. Refused once the endgame has
                // sealed the album.
                //
                // The right button closes as well, so the hand already resting on it - it turns the
                // camera out in the room and backs out of a card close-up - has the same way out of
                // the album. Only in the room: the menu's album was asked for by name and closing it
                // destroys the view, so there it keeps Escape and its close button. The camera only
                // ever starts a turn on a fresh press and it ticks before this view does, so by the
                // time the room is listening again the press spent here is already stale.
                bool closePressed = (_cancelAction != null && _cancelAction.WasPressedThisFrame())
                                    || (ActiveInputScheme.IsGamepad && _backAction != null
                                        && _backAction.WasPressedThisFrame())
                                    || (!_readOnly && !ActiveInputScheme.IsGamepad
                                        && Mouse.current != null
                                        && Mouse.current.rightButton.wasPressedThisFrame);

                if (closePressed)
                    TryClose();
            }
            else if (!ViewModel.IsOpen.Value)
            {
                // The album is shut; the pointer belongs to the room again. Asked explicitly rather
                // than left as a bare else, which the guard above would otherwise send the opening
                // frame down - handing the pointer back on the very frame the album took it.
                _gamepadCursor?.Deactivate();
            }

            ApplySkillGate(ViewModel.IsOpen.Value);
            _roomFreeLastFrame = WorldInteractionLock.RoomIsLive;
        }

        /// <summary>
        /// Holds the skills quiet while the album is open on a pad.
        ///
        /// Every skill but Hand Sort already refuses while something holds the room, and Hand Sort
        /// deliberately does not - it is meant to be usable from inside the album. That is right for
        /// a keyboard, where sorting sits on its own key. On a pad it is on the d-pad, and the d-pad
        /// is how the set list is stepped here, so one press would both change the set and reshuffle
        /// the hand. Sorting is still a button away out in the room.
        /// </summary>
        private void ApplySkillGate(bool albumOpen)
        {
            bool shouldHold = albumOpen && ActiveInputScheme.IsGamepad && _skillGate != null;

            if (shouldHold == _skillsHeldByAlbum)
                return;

            _skillsHeldByAlbum = shouldHold;

            // Only ever released by whoever set it: the pause menu uses the same gate, and it can
            // never be up at the same time as this view, which holds the room while it is open.
            if (_skillGate != null)
                _skillGate.Blocked = shouldHold;
        }

        /// <summary>
        /// The menu''s album closes by destroying itself, so nothing else would ever hand the
        /// pointer and the menu''s own focus back. Without this the main menu comes back with no
        /// card selected and a pad that appears to do nothing.
        /// </summary>
        protected override void OnDisable()
        {
            base.OnDisable();

            _gamepadCursor?.Deactivate();
            ApplySkillGate(false);
        }

        /// <summary>
        /// The shoulder buttons carry a card across the hand, exactly as the wheel does above and
        /// as the same two buttons do out in the room - so reordering the hand is one gesture
        /// wherever the player happens to be doing it.
        /// </summary>
        private void HandleGamepadHandStep()
        {
            if (!ActiveInputScheme.IsGamepad || ViewModel.Hand == null)
                return;

            if (_handStepUpAction != null && _handStepUpAction.WasPressedThisFrame())
                ViewModel.Hand.Cycle(1);
            else if (_handStepDownAction != null && _handStepDownAction.WasPressedThisFrame())
                ViewModel.Hand.Cycle(-1);
        }

        /// <summary>
        /// Walks the set list with the right stick.
        ///
        /// It is a stick rather than the d-pad for two reasons. The d-pad is already the pages, and
        /// its up is Hand Sort out in the room - a skill that deliberately keeps working while the
        /// album is open, so pressing up here would sort the hand as well as change the set. And
        /// with fifty-one sets, an analogue push that speeds up the further it is held over covers
        /// the list in a way that tapping ever cannot.
        /// </summary>
        private void HandleGamepadCategories()
        {
            if (!ActiveInputScheme.IsGamepad || _categoryScrollAction == null
                || _setButtons.Count == 0)
            {
                _categoryScrollCharge = 0f;
                return;
            }

            // The d-pad steps one set at a time, for picking out a neighbour without leaning on a
            // stick. It is free here because the album takes the skills off it - see ApplySkillGate.
            if (_categoryPreviousAction != null && _categoryPreviousAction.WasPressedThisFrame())
            {
                StepCategory(-1);
                return;
            }

            if (_categoryNextAction != null && _categoryNextAction.WasPressedThisFrame())
            {
                StepCategory(1);
                return;
            }

            float push = _categoryScrollAction.ReadValue<Vector2>().y;

            if (Mathf.Abs(push) < CategoryStickDeadzone)
            {
                // Reset rather than decay, and pre-charged so the very first push steps at once
                // instead of making the player wait out the interval before anything happens.
                _categoryScrollCharge = 1f;
                _categoryHeldFor = 0f;
                return;
            }

            _categoryHeldFor += Time.unscaledDeltaTime;

            // Held over, the list winds up. A player who nudges the stick wants the next set along;
            // a player who pushes it and keeps pushing wants the far end of fifty-one of them, and
            // making them wait out the same rate for both is what made it feel stuck. The ramp is
            // on how long the stick has been held rather than on how far it is pushed, because the
            // stick is already at the stop by the time the intent is obvious.
            float windUp = Mathf.Lerp(
                1f,
                CategoryMaxWindUp,
                Mathf.Clamp01((_categoryHeldFor - CategoryWindUpDelay) / CategoryWindUpDuration));

            // Squared, so easing the stick over walks the list one set at a time.
            _categoryScrollCharge +=
                push * push * CategoryStepsPerSecond * windUp * Time.unscaledDeltaTime;

            if (_categoryScrollCharge < 1f)
                return;

            // Whole steps only, and however many the wind-up earned this frame - at the top speed
            // one frame is worth more than one set, and dropping the remainder would cap it.
            int steps = Mathf.FloorToInt(_categoryScrollCharge);
            _categoryScrollCharge -= steps;

            // Down the stick is down the list, which is the way the list is drawn.
            StepCategory(push < 0f ? steps : -steps);
        }

        private void StepCategory(int delta)
        {
            if (delta == 0 || _setButtons.Count == 0)
                return;

            int current = _openSet != null ? _setButtons.IndexOf(_openSet) : -1;
            if (current < 0)
                current = 0;

            int next = Mathf.Clamp(current + delta, 0, _setButtons.Count - 1);
            if (next == current)
                return;

            OpenSet(_setButtons[next]);
            ScrollToOpenSet();
        }

        /// <summary>
        /// Turns one notch of the wheel into one card carried across the fan, read straight off the
        /// mouse rather than from a pointer-over event so it works with the cursor anywhere on the
        /// screen.
        /// </summary>
        private void HandleHandScroll()
        {
            Mouse mouse = Mouse.current;
            if (mouse == null || ViewModel.Hand == null)
                return;

            float scroll = mouse.scroll.ReadValue().y;
            if (Mathf.Approximately(scroll, 0f))
                return;

            // A wheel notch over a list that scrolls itself - the set list down the side - belongs
            // to that list. Cycling the hand as well would have the wheel doing two things at once,
            // which is the irritating part, so when the cursor is over any ScrollRect the hand
            // keeps still and the list scrolls alone. Asked before the movement is counted, so a
            // notch spent on the list is not also half a card banked towards the next flick.
            if (IsPointerOverScrollRect(mouse.position.ReadValue()))
                return;

            // Accumulated rather than acted on frame by frame, so one notch is one card however
            // finely the wheel reports - and at whatever the player has set a notch to be worth.
            // Shared with the pile out in the room; see WheelStepper.
            int steps = _wheel.Read(scroll, WheelSensitivity);
            if (steps == 0)
                return;

            int direction = steps > 0 ? 1 : -1;

            for (int i = 0; i < Mathf.Abs(steps); i++)
                ViewModel.Hand.Cycle(direction);
        }

        private float WheelSensitivity =>
            _gameSettings?.Current?.WheelSensitivity ?? GameSettingsData.DEFAULT_WHEEL_SENSITIVITY;

        /// <summary>
        /// Turns the page from the keyboard. The same two calls the arrows at the edge of the
        /// spread make, and refused at the ends of the set for the same reason they are: paging
        /// past the last page would only shake an empty spread at the player.
        ///
        /// Not read while the close-up is open - the caller returns before this - so the keys mean
        /// one thing at a time.
        /// </summary>
        private void HandlePagingKeys()
        {
            if (pages == null)
                return;

            if (_previousPageAction != null && _previousPageAction.WasPressedThisFrame()
                                            && pages.CanGoPrevious)
            {
                pages.GoToPreviousPage();
                return;
            }

            if (_nextPageAction != null && _nextPageAction.WasPressedThisFrame() && pages.CanGoNext)
                pages.GoToNextPage();
        }

        /// <summary>
        /// Whether the cursor is over a <see cref="ScrollRect"/> - the set list, or anything else
        /// that scrolls. Read off the same UI raycast the EventSystem uses to deliver the scroll,
        /// so the hand stands aside exactly when a list would take the wheel.
        /// </summary>
        private bool IsPointerOverScrollRect(Vector2 screenPosition)
        {
            EventSystem eventSystem = EventSystem.current;
            if (eventSystem == null)
                return false;

            var pointer = new PointerEventData(eventSystem) { position = screenPosition };
            _scrollRaycast.Clear();
            eventSystem.RaycastAll(pointer, _scrollRaycast);

            foreach (RaycastResult result in _scrollRaycast)
            {
                if (result.gameObject != null &&
                    result.gameObject.GetComponentInParent<ScrollRect>() != null)
                    return true;
            }

            return false;
        }

        /// <summary>Opens the album if it is shut and shuts it if it is open - the B key and the
        /// HUD's album button both land here.</summary>
        private void Toggle()
        {
            if (ViewModel == null)
                return;

            if (ViewModel.IsOpen.Value)
            {
                TryClose();
                return;
            }

            // The room has to have been the player's on the previous frame as well as this one.
            // On a pad the same button leaves the card close-up and opens the album, and the
            // close-up gives the room back on the very frame it is left - so without the frame in
            // arrears, one press would back out of the card and open the album behind it. The
            // pause menu guards its own key the same way and for the same reason.
            if (WorldInteractionLock.RoomIsLive && _roomFreeLastFrame)
                ViewModel.Open();
        }

        /// <summary>
        /// Closes the album unless the endgame has sealed it. Once the final card is filed the album
        /// can no longer be shut - the closing sequence is playing and the ending takes over from
        /// there - so every way of closing routes through here.
        /// </summary>
        private void TryClose()
        {
            if (finalLayout != null && finalLayout.IsSealed)
                return;

            // The menu's album is a view in its own right rather than a panel the room keeps
            // around, so closing it means it is gone. Guarded because the close animation gives
            // Escape a few more frames in which it would otherwise be pressed again.
            if (_readOnly)
            {
                if (_isUnloading)
                    return;

                _isUnloading = true;
                Unload().Forget();
                return;
            }

            ViewModel.Close();
        }

        /// <summary>
        /// Swaps the album between its normal layout and its endgame layout for this open, by whether
        /// the player is holding the final card. The endgame layout reuses the shared drag and
        /// inspector, so its one slot files exactly like a page slot.
        /// </summary>
        private void ApplyEndgameMode()
        {
            if (finalLayout == null)
            {
                // No closing spread authored, so the normal album is the only thing there is.
                if (normalLayout != null)
                    normalLayout.SetActive(true);

                return;
            }

            // Two ways into the closing spread. In the room it is the player walking in still
            // holding the final card, with the ending ahead of them. From the menu it is the same
            // spread kept as a memento of an ending that has already happened - so it comes up
            // finished, without replaying itself, and offers a way through to the collection.
            bool completed = _readOnly && ViewModel.IsEndgameCardFiled;
            bool endgame = completed || (!_readOnly && ViewModel.HoldsEndgameCard);

            if (normalLayout != null)
                normalLayout.SetActive(!endgame);

            finalLayout.gameObject.SetActive(endgame);

            if (!endgame)
                return;

            if (completed)
            {
                CardRef finalCard = ViewModel.EndgameCard;

                finalLayout.ShowCompleted(
                    drag, inspector, ViewModel.EndgameSet, finalCard,
                    ViewModel.Artwork.Resolve(finalCard), _playerStats, ShowCollection);
            }
            else
            {
                finalLayout.Initialize(drag, inspector, ViewModel.EndgameSet, _playerStats);
            }
        }

        /// <summary>
        /// Shuts the finished album's closing spread and lets the player through to the collection
        /// behind it. Wired to the See Collection button, which only the menu's album has.
        /// </summary>
        private void ShowCollection()
        {
            if (finalLayout != null)
                finalLayout.gameObject.SetActive(false);

            if (normalLayout != null)
                normalLayout.SetActive(true);

            // The set list has been off screen the whole time, so nothing has ever measured it.
            // Bringing the open set into view has to wait until it is actually up.
            ScrollToOpenSet();
        }

        /// <summary>
        /// The card close-up's controls, the same as the room's inspector so a card reads the
        /// same however it was opened: the right button and Escape close it, the Flip Card action
        /// turns it over, and the left button flips on-card or leaves when it lands off-card.
        /// </summary>
        private void DriveInspector()
        {
            Mouse mouse = Mouse.current;

            bool rightClick = !ActiveInputScheme.IsGamepad && mouse != null
                              && mouse.rightButton.wasPressedThisFrame;

            if (rightClick
                || (_cancelAction != null && _cancelAction.WasPressedThisFrame())
                || (ActiveInputScheme.IsGamepad && _backAction != null
                    && _backAction.WasPressedThisFrame()))
            {
                inspector.Close();
                return;
            }

            // The rebindable flip action works wherever the cursor is.
            if (_flipCardAction != null && _flipCardAction.WasPressedThisFrame()
                && !inspector.JustOpened)
            {
                inspector.Flip();
                return;
            }

            // JustOpened swallows the very click that opened the card - without it the card would
            // flip or close on the same press that brought it up.
            if (mouse == null || !mouse.leftButton.wasPressedThisFrame || inspector.JustOpened)
                return;

            if (inspector.IsPointerOverCard(mouse.position.ReadValue()))
                inspector.Flip();
            else
                inspector.Close();
        }

        /// <summary>
        /// Plays the page-completion celebration on the open page, to preview it from the album
        /// object itself rather than hunting down the page strip in play mode.
        /// </summary>
        [Button]
        private void TestPageCompletion() => pages.PlayCompletionEffect();

        /// <summary>
        /// Builds the category list again, in the order it is now in.
        ///
        /// Needed because the list is built once, when the view is set up, and in the room this
        /// view is not reloaded - it is a panel that gets shown and hidden. So a language changed
        /// from the pause menu left the buttons standing in the order they were built in, with
        /// their names translated but their places not: the album said "Apteka" at the top while
        /// the run was being measured against a Chinese order. Nothing on screen disagreed with
        /// itself, which is exactly what made it hard to see.
        ///
        /// The open set is kept by id rather than by button, because every button here is about to
        /// be destroyed. A set that somehow is not in the new order falls back to the first, so the
        /// spread is never left pointing at nothing.
        /// </summary>
        private void RebuildSetButtons()
        {
            if (setButtonsContainer == null || setButtonPrefab == null || ViewModel == null)
                return;

            string openSetId = _openSet != null && _openSet.Set != null ? _openSet.Set.SetId : null;

            // Dropped before the buttons are, so nothing can be asked of a destroyed one - and so
            // OpenSet below does not early-return on a button that no longer exists.
            _openSet = null;

            foreach (AlbumSetButton button in _setButtons)
            {
                if (button != null)
                    Destroy(button.gameObject);
            }

            _setButtons.Clear();

            BuildSetButtons();

            if (_setButtons.Count == 0)
                return;

            AlbumSetButton reopen = openSetId == null
                ? _setButtons[0]
                : _setButtons.Find(b => b != null && b.Set != null && b.Set.SetId == openSetId)
                  ?? _setButtons[0];

            OpenSet(reopen);
            ScrollToOpenSet();
            RefreshSetPulses();
        }

        private void BuildSetButtons()
        {
            foreach (CardSetDefinition set in ViewModel.Sets)
            {
                if (set == null)
                {
                    Debug.LogError($"[{nameof(CardAlbumView)}] The catalog has a null set.", this);
                    continue;
                }

                // The endgame set sits outside the collection and gets no category here - it is
                // reached only through its own special album state, never the normal set list.
                if (!set.CountsTowardCollection)
                    continue;

                AlbumSetButton button = _container.InstantiatePrefabForComponent<AlbumSetButton>(
                    setButtonPrefab, setButtonsContainer);

                button.Bind(set, OpenSet, TranslateSetNames);
                button.SetProgress(ViewModel.CountFiled(set.SetId));

                _setButtons.Add(button);
            }
        }

        private void BindPagingButtons()
        {
            if (nextPageButton != null)
                nextPageButton.Bind(pages.GoToNextPage);

            if (previousPageButton != null)
                previousPageButton.Bind(pages.GoToPreviousPage);

            if (closeButton != null)
            {
                // The room's album is closed with the key that opened it or the HUD button that
                // did; only the menu's, which has neither, needs one of its own.
                closeButton.gameObject.SetActive(_readOnly);

                // Routed through TryClose like every other way out, so the endgame seal refuses
                // it too.
                closeButton.Bind(TryClose);
            }

            RefreshPaging();
        }

        private void OpenSet(AlbumSetButton button)
        {
            if (_openSet == button)
                return;

            // The glow is the only thing saying which set the grid belongs to, so the one being
            // left has to give it up in the same breath the new one takes it.
            if (_openSet != null)
                _openSet.SetSelected(false);

            _openSet = button;
            _openSet.SetSelected(true);

            // Show the pages first: it settles the page count that the page label then reads.
            pages.Show(button.Set);
            RefreshPaging();

            // Through the display-name rule rather than straight off the set, so the header obeys
            // the same "translate set names" setting the list down the side does. Reading SetName
            // here was why the header stayed English while the buttons beside it translated.
            if (setName != null)
                setName.Play(CardSetDisplayName.For(button.Set, TranslateSetNames));

            // No punch on a set switch - the number is jumping to a different set's total, not
            // being earned.
            SetCollectionProgress(button.Set, punch: false);
        }

        /// <summary>
        /// Carries out a Smart Album Open: opens the album if it is shut, turns to the requested
        /// set and jumps straight to the page the skill worked out. The jump is immediate - the
        /// point of the skill is to be already there, not to watch the pages flick past.
        /// </summary>
        private void OnAlbumFocusRequested(string setId, int pageIndex)
        {
            if (ViewModel == null)
                return;

            AlbumSetButton button = _setButtons.Find(b => b.Set != null && b.Set.SetId == setId);
            if (button == null)
                return;

            if (!ViewModel.IsOpen.Value)
                ViewModel.Open();

            OpenSet(button);
            ScrollToOpenSet();
            pages.GoToPage(pageIndex, immediately: true);
        }

        /// <summary>
        /// Only the set counters are refreshed here. The slots themselves are left to the drag
        /// controller, which fills one at the moment the card actually lands on it - redrawing
        /// the page the instant the album changed would put the card in the slot while it is
        /// still visibly in the air.
        /// </summary>
        private void OnAlbumChanged(string setId)
        {
            foreach (AlbumSetButton button in _setButtons)
            {
                if (button.Set.SetId == setId)
                {
                    button.SetProgress(ViewModel.CountFiled(setId));
                    break;
                }
            }

            // The open set's own label tracks the same count, and here it may punch: a card was
            // just filed, so a change in the number is something the player earned.
            if (_openSet != null && _openSet.Set.SetId == setId)
                SetCollectionProgress(_openSet.Set, punch: true);
        }

        /// <summary>
        /// Brings the open set's button into view in the category list.
        ///
        /// The list is long enough to scroll and keeps wherever it was left, so a set reached with
        /// the wheel, with Smart Album Open, or simply left open from the last time would otherwise
        /// come back with the glow sitting somewhere off screen. Called when the album opens and
        /// whenever a set is opened from outside the list.
        /// </summary>
        private void ScrollToOpenSet()
        {
            ScrollRect scroll = SetButtonsScroll;
            if (scroll == null || _openSet == null || !_openSet.gameObject.activeInHierarchy)
                return;

            RectTransform content = scroll.content;
            RectTransform viewport = scroll.viewport != null
                ? scroll.viewport
                : scroll.transform as RectTransform;

            if (content == null || viewport == null)
                return;

            // The album is shown and hidden rather than rebuilt, so on the first open the list has
            // never been laid out and every rect still reads as zero. Settle it before measuring.
            Canvas.ForceUpdateCanvases();
            LayoutRebuilder.ForceRebuildLayoutImmediate(content);

            float scrollable = content.rect.height - viewport.rect.height;
            if (scrollable <= 0f)
                return;

            // How far the button's middle sits below the top of the content, turned into the
            // normalized position that puts it in the middle of the window. Clamped, so the sets at
            // either end simply pin the list to that end instead of scrolling past it.
            var button = (RectTransform)_openSet.transform;
            Vector3 centre = button.TransformPoint(button.rect.center);
            float belowTop = content.rect.yMax - content.InverseTransformPoint(centre).y;
            float offset = belowTop - viewport.rect.height * 0.5f;

            // Any glide left over from the player's own scrolling would drag the list straight back
            // off the set we just brought up.
            scroll.velocity = Vector2.zero;
            scroll.verticalNormalizedPosition = 1f - Mathf.Clamp01(offset / scrollable);
        }

        /// <summary>
        /// The set list's scroll view: the authored one, or the one the buttons container sits in.
        /// Found once and kept, so nothing has to be wired for the list to follow the open set.
        /// </summary>
        private ScrollRect SetButtonsScroll
        {
            get
            {
                if (setButtonsScroll != null)
                    return setButtonsScroll;

                if (_resolvedSetButtonsScroll == null && setButtonsContainer != null)
                {
                    _resolvedSetButtonsScroll =
                        setButtonsContainer.GetComponentInParent<ScrollRect>(includeInactive: true);
                }

                return _resolvedSetButtonsScroll;
            }
        }

        /// <summary>
        /// Re-reads the album into the set counters and the open set's slots. Cheap, and only run
        /// when the album opens, so it fixes the "first built before the save loaded" case without
        /// resetting which page the player was on.
        /// </summary>
        private void RefreshAlbumDisplay()
        {
            foreach (AlbumSetButton button in _setButtons)
            {
                if (button != null && button.Set != null)
                    button.SetProgress(ViewModel.CountFiled(button.Set.SetId));
            }

            if (_openSet != null)
            {
                pages.RefreshAllSlots();
                SetCollectionProgress(_openSet.Set, punch: false);
            }

            RefreshSetPulses();
            RefreshHandSetName();
        }

        /// <summary>
        /// States, for every set button, whether it should be breathing. Re-asserted wholesale
        /// rather than tracked per card: the answer is one walk of the hand per set, the buttons
        /// ignore an instruction they are already following, and there is nothing here to fall out
        /// of step with the hand.
        /// </summary>
        private void RefreshSetPulses()
        {
            foreach (AlbumSetButton button in _setButtons)
            {
                if (button != null && button.Set != null)
                    button.SetPulsing(ViewModel.ShouldPulseSet(button.Set.SetId));
            }
        }

        /// <summary>
        /// Names the set of the card sitting on top of the hand pile.
        ///
        /// The pile shows a card's face but not what it belongs to, and the whole job in the album
        /// is matching a card to a set - so the one piece of information the player is looking for
        /// while holding it is the one the pile was not saying. Blank on an empty hand rather than
        /// left on the last name, which would point at a set the player is no longer carrying.
        ///
        /// Driven from the hand's own Changed event, so it moves with cycling, filing and taking a
        /// card back out; and re-stated on a language change and on the setting, like every other
        /// place a set is named. Every path that reorders the hand raises Changed, which is what
        /// makes that enough - moving the *selection* does not, and used to leave this stale.
        /// </summary>
        private void RefreshHandSetName()
        {
            if (handSetNameText == null)
                return;

            CardSetDefinition set = FrontHandSet();

            handSetNameText.SetText(set != null
                ? CardSetDisplayName.For(set, TranslateSetNames)
                : string.Empty);
        }

        /// <summary>
        /// The set the front card of the hand belongs to, or null on an empty hand.
        ///
        /// The front card, specifically - index 0, the one the fan draws over all the others. Not
        /// <see cref="AlbumHandFan.TopCard"/>, which was what this used to ask and was wrong: that
        /// returns the hand's *selected* card, which is a different card whenever the hand is in
        /// its fanned-out layout, because pointing at any spread card out in the room claims the
        /// selection and moving the cursor away deliberately does not give it back. So the label
        /// named a card that nothing on screen pointed at - the album fan gives the selection no
        /// lift, no outline, nothing - while a different card sat on top. In the pile layout the
        /// two always agree, which is why this only showed up for a player using the fan.
        ///
        /// Read off the hand rather than off the fan's own list as well. They hold the same order,
        /// but the hand is the model: it cannot be mid-reconcile, and it does not depend on this
        /// view happening to be subscribed to Changed after the fan is.
        /// </summary>
        private CardSetDefinition FrontHandSet()
        {
            if (ViewModel?.Hand == null || ViewModel.Hand.Cards.Count == 0)
                return null;

            // Index 0 is the top of the pile, the same order the fan is drawn in.
            string setId = ViewModel.Hand.Cards[0]?.Identity?.SetId;

            if (string.IsNullOrEmpty(setId))
                return null;

            foreach (CardSetDefinition set in ViewModel.Sets)
            {
                if (set != null && set.SetId == setId)
                    return set;
            }

            return null;
        }

        private void StopSetPulses()
        {
            foreach (AlbumSetButton button in _setButtons)
            {
                if (button != null)
                    button.SetPulsing(false);
            }
        }

        private void RefreshPaging()
        {
            if (nextPageButton != null)
                nextPageButton.interactable = pages.CanGoNext;

            if (previousPageButton != null)
                previousPageButton.interactable = pages.CanGoPrevious;

            if (pageText != null)
                pageText.SetText($"{pages.PageIndex + 1}/{pages.PageCount}");
        }

        /// <summary>
        /// Writes the open set's collection count, and kicks the label when the number moves - but
        /// only when a placement caused it, not when a set switch simply swaps in a different
        /// total.
        /// </summary>
        private void SetCollectionProgress(CardSetDefinition set, bool punch)
        {
            if (collectionProgressText == null)
                return;

            int filed = ViewModel.CountFiled(set.SetId);
            collectionProgressText.SetText($"{filed}/{set.CardCount}");

            bool changed = filed != _shownCollectionCount;
            _shownCollectionCount = filed;

            if (punch && changed)
            {
                Tween.PunchScale(collectionProgressText.rectTransform, progressPunch,
                    progressPunchDuration, progressPunchFrequency);
            }
        }

        /// <summary>
        /// Says a skill point has just been earned, over the album the player earned it in. Nothing
        /// to do when no label is authored - the points are paid either way.
        /// </summary>
        private void OnSkillPointsAwarded(int points)
        {
            if (skillPointLabel != null)
                skillPointLabel.Announce(points);
        }

        private void OnIsOpenChanged(bool isOpen)
        {
            // Stamped before anything else, and for every way in - the toggle, the HUD button, Smart
            // Album Open - because the guard in Update is about the frame rather than about who
            // opened it.
            if (isOpen)
                _openedFrame = Time.frameCount;

            // The display case is put up by whoever added the view and taken away by unloading it,
            // so showing and hiding from here as well would race that and play the open animation
            // twice. Its own setup is done once, in OpenAsDisplayCase.
            if (_readOnly)
                return;

            // UI Images are not camera-driven mip-streaming renderers. Explicitly keep only the
            // current album page sharp while it is on screen, and release it as soon as the album
            // closes so the world can use the budget.
            if (pages != null)
                pages.SetFullResolutionEnabled(isOpen);

            if (isOpen)
            {
                AudioService.Play(AudioSFXKey.AlbumOpen);

                // Read the album afresh on every open. The view is built once at scene start, which
                // can be before the async save load finishes, so the slots and counters it showed
                // then may be stale-empty; opening always happens long after the save is in.
                RefreshAlbumDisplay();

                // Holding the final card opens the album straight into its endgame state instead of
                // the normal layout. Re-evaluated on every open, so a normal open stays normal.
                ApplyEndgameMode();

                // After the endgame swap, so the list is only measured while it is actually up.
                ScrollToOpenSet();

                // Also after the swap, which settles whether the paging labels are on screen at all.
                AnnouncePagingKeys();

                Show(destroyCancellationToken).Forget();
            }
            else
            {
                // A card left open when the album goes would come back both stale and, worse,
                // still holding the input the next time the album opened.
                if (inspector != null)
                    inspector.Close();

                // Nothing should be left breathing behind a closed album; the next open re-states
                // every button anyway.
                StopSetPulses();

                Hide(destroyCancellationToken).Forget();
            }
        }

        protected override void OnDestroy()
        {
            if (_gameSettings != null)
                _gameSettings.Applied -= OnSettingsApplied;

            LocalizationSettings.SelectedLocaleChanged -= OnSelectedLocaleChanged;

            if (_setOrder != null)
                _setOrder.Changed -= RebuildSetButtons;

            if (pages != null)
                pages.PageChanged -= RefreshPaging;

            if (drag != null && pages != null)
                drag.CardFiledCorrectly -= pages.OnCardFiledCorrectly;

            if (ViewModel != null)
            {
                ViewModel.AlbumChanged -= OnAlbumChanged;

                if (ViewModel.Hand != null)
                {
                    ViewModel.Hand.Changed -= RefreshSetPulses;
                    ViewModel.Hand.Changed -= RefreshHandSetName;
                }
            }

            if (_skillPointAwards != null)
                _skillPointAwards.Awarded -= OnSkillPointsAwarded;

            if (_albumFocus != null)
                _albumFocus.OpenRequested -= OnAlbumFocusRequested;

            if (_panels != null)
                _panels.AlbumToggleRequested -= Toggle;

            if (_input != null)
                _input.BindingsChanged -= RefreshPagingKeys;

            base.OnDestroy();
        }
    }
}
