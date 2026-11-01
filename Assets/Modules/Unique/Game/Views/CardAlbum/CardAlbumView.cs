using System.Collections.Generic;
using CardsChaos.Cards;
using CardsChaos.Cards.Album;
using Cysharp.Threading.Tasks;
using PrimeTween;
using TMPro;
using UniRx;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.Localization;
using UnityEngine.Localization.Settings;
using UnityEngine.UI;
using Vesolovsky.Core.Audio;
using Vesolovsky.Core.Localization;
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
    ///
    /// <b>Discovery games.</b> The list down the side starts empty and gains a category each time
    /// the album is opened holding a card from a set not listed yet; the player can drag the list
    /// into any order (<see cref="AlbumCategoryReorder"/>, which this view hosts). Every path that
    /// does any of that is behind <see cref="ICardAlbumViewModel.IsDiscovery"/>, so a Classic album
    /// runs exactly the code it ran before modes existed. The one thing to keep in mind about the
    /// Discovery half: in the room this view is built once, at scene start, which can be before the
    /// save has loaded - when nothing yet says it is a Discovery game, and the list is built as a
    /// Classic one. So membership is brought in line with the save on every open
    /// (<see cref="SyncSetButtons"/>) rather than trusted from setup.
    ///
    /// Expected hierarchy for the Discovery-only pieces, all inside the categories panel and all
    /// switched off by code in a Classic game, so a Classic album looks exactly as it did:
    /// <code>
    /// DefaultAlbumLayout/CategoriesPanel   [NoDragScrollRect]
    ///   CategoriesLabel                    "CATEGORIES" (unchanged)
    ///   CategoriesCounter                  -> counterLabel: "3/50", right end of the header row
    ///   Content (viewport, RectMask2D)     exactly as authored; nothing here ever moves it
    ///     Buttons                          -> setButtonsContainer, a vertical layout group
    ///       ReorderHint                    -> reorderHintLabel: a row of the list, above the sets
    ///       EmptyState                     -> emptyStateLabel: likewise
    ///   Scrollbar Vertical                 (unchanged)
    /// ...somewhere drawn over the whole album, outside every mask:
    ///   CategoryHoldRing                   -> holdRing: Image, Filled / Radial 360, raycasts off
    /// </code>
    /// </summary>
    public class CardAlbumView : View<ICardAlbumViewModel>, IFlipHintState, IAlbumCategoryReorderHost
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

        [Header("Discovery")]
        [Tooltip("Discovery games only. Shown in the categories panel while no category has been " +
                 "found yet. Written by code (\"Pick up a card to discover its category\", " +
                 "translated) - give it a font-style event for the Body role, never a " +
                 "LocalizeStringEvent. Switched off in a Classic game.")]
        [SerializeField] private TMP_Text emptyStateLabel;

        [Tooltip("Discovery games only. \"3/50\" - categories found out of all there are - at the " +
                 "end of the CATEGORIES header row. Switched off in a Classic game.")]
        [SerializeField] private TMP_Text counterLabel;

        [Tooltip("Discovery games only. The one line under the header saying how to rearrange the " +
                 "list: \"Click and hold...\" on a mouse, \"Hold [Y]...\" on a pad, and \"[Y] to " +
                 "place, [B] to cancel\" while a category is lifted on a pad. Carries a button " +
                 "glyph, so it must sit under no stencil Mask. Switched off in a Classic game.")]
        [SerializeField] private TMP_Text reorderHintLabel;

        [Tooltip("Discovery games only. The ring that fills while a category is held, around the " +
                 "pointer on a mouse and on the category's icon on a pad. An Image set to Filled, " +
                 "Radial 360; drawn over the whole album and outside every mask; its raycasts are " +
                 "switched off by code. Optional - without it a held category still lifts.")]
        [SerializeField] private Image holdRing;

        [Tooltip("How picking a category up and moving it feels. See AlbumCategoryReorder.")]
        [SerializeField] private AlbumCategoryReorder.Tuning reorderTuning = new AlbumCategoryReorder.Tuning();

        [Tooltip("Seconds a newly discovered category takes to fade in.")]
        [SerializeField, Min(0f)] private float revealFadeDuration = 0.35f;

        [Tooltip("Seconds between one newly discovered category starting to appear and the next, " +
                 "when several are found at once.")]
        [SerializeField, Min(0f)] private float revealStagger = 0.08f;

        [Tooltip("Discovery games only. How much further down the category list (its viewport and " +
                 "its scrollbar) starts, to make room for the reorder hint under the CATEGORIES " +
                 "header. Added from code on top of the prefab's own layout, which is the Classic " +
                 "one and must stay so - author the panel for Classic and tune only this for Discovery.")]

        // The words the Discovery-only labels say, in English - which is what the string table is
        // looked up by, so they must match it to the character. Constants rather than fields, so a
        // prefab can never quietly drift away from the table.
        private const string EmptyStateLine = "Pick up a card to discover its category";
        private const string ReorderHintMouseLine = "Click and hold to reorder categories";
        private const string ReorderHintPadLine = "Hold {0} to reorder categories";
        private const string ReorderHintLiftedLine = "{0} to place, {1} to cancel";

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

        // What the list shows - the order above in a Classic game, passed straight through, so its
        // Changed is the order's Changed there. Listened to in place of the order whenever it is
        // bound; see OnSetListChanged.
        private IAlbumSetList _setList;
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

        // Picking categories up and moving them, Discovery only. Built for every album and simply
        // never started in a Classic one: whether this is a Discovery game is not known until the
        // save has loaded, which can be after this view was set up.
        [System.NonSerialized] private AlbumCategoryReorder _reorder;

        // Rows for categories just discovered, built invisible and waiting for the album's open
        // animation to finish so their arrival can be seen. Normally emptied by the same open that
        // filled it; an album shut before then keeps them for the next open.
        [System.NonSerialized] private readonly List<AlbumSetButton> _pendingReveal =
            new List<AlbumSetButton>();

        // The reveal is playing - or about to, behind the open animation - until this, unscaled.
        // Nothing may pick a row up or rebuild the list under it before then. This and the flags
        // below are NonSerialized for the same reason as the resolved scroll above: a value left
        // over from the last play session (a reveal "still waiting", a setup "already done") would
        // otherwise survive the domain reload into the next one.
        [System.NonSerialized] private float _revealEndsAt;
        [System.NonSerialized] private bool _awaitingReveal;

        // Counts Discovery opens, so a reveal waiting on an open animation that was cut short - the
        // album shut and opened again before it finished - knows it is no longer the current one.
        [System.NonSerialized] private int _openGeneration;

        // Set for the length of a Smart Album Open's own ViewModel.Open, which says "this open
        // already knows which set it wants" - so the reveal must not turn to the hand's set instead.
        [System.NonSerialized] private bool _focusRequestOpening;

        // A Classic rebuild asked for while the list was busy, run as soon as it is not. Defensive:
        // nothing makes a Classic list busy today.
        [System.NonSerialized] private bool _setListRebuildDeferred;

        // Set at the end of setup. The Discovery labels are rewritten from handlers that can fire
        // before it (a language change), and there is nothing for them to describe until then.
        [System.NonSerialized] private bool _isSetUp;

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
            [InjectOptional] IAlbumSetOrder setOrder,
            [InjectOptional] IAlbumSetList setList)
        {
            _setOrder = setOrder;
            _setList = setList;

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
            // whether the order actually changed. Heard through the set list where there is one,
            // which passes the order's changes on in a Classic game and keeps them to itself in a
            // Discovery game, whose order is the player's.
            if (_setList != null)
                _setList.Changed += OnSetListChanged;
            else if (_setOrder != null)
                _setOrder.Changed += OnSetListChanged;
        }

        private void OnSelectedLocaleChanged(Locale locale)
        {
            RefreshSetNameHeader(TranslateSetNames);
            RefreshHandSetName();
            RefreshDiscoveryChrome();
        }

        /// <summary>
        /// The list has to be read again: in a Classic game, the alphabetical order moved under a
        /// new language or the translate-names setting. Built again from scratch, exactly as before.
        ///
        /// Never in a Discovery game - the order there belongs to the player, and which sets are on
        /// it is caught up on every open (see <see cref="SyncSetButtons"/>) - and never while a row
        /// is being moved or a reveal is playing, both of which would have their rows destroyed
        /// out from under them. Neither can happen in a Classic game, so there it is never put off.
        /// </summary>
        private void OnSetListChanged()
        {
            if (ViewModel != null && ViewModel.IsDiscovery)
                return;

            if (IsSetListBusy)
            {
                _setListRebuildDeferred = true;
                return;
            }

            RebuildSetButtons();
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

                // The reorder hint names Y by its glyph, which moves with the same two things.
                _input.BindingsChanged += RefreshReorderHint;
            }

            // The hint also has a mouse wording and a pad wording, so it follows the hardware even
            // where there is no input service to say the bindings changed.
            ActiveInputScheme.Changed += OnInputSchemeChanged;

            if (drag != null && pages != null)
            {
                _gamepadCursor = new AlbumGamepadCursor(
                    drag, pages, handPile, finalLayout, inspector,
                    GetComponentInParent<Canvas>(), _input);
            }

            // Built whatever the game, and inert in a Classic one: nothing starts it there, and no
            // row ever gets the grip that lets a mouse reach it. See _reorder.
            _reorder = new AlbumCategoryReorder(
                this, setButtonsContainer, SetButtonsScroll, holdRing,
                GetComponentInParent<Canvas>(), reorderTuning, _input, _toggleAction);

            ViewModel.IsOpen
                .Subscribe(OnIsOpenChanged)
                .AddTo(this);

            // Something has to be showing, and the first set is as good a guess as any - the
            // album has no notion yet of which one the player was last looking at.
            if (_setButtons.Count > 0)
                OpenSet(_setButtons[0]);

            _isSetUp = true;

            // A Discovery list built now - the save already in - can be rearranged straight away.
            // And the Discovery-only labels are put up, or put away for a Classic game.
            if (ViewModel.IsDiscovery)
                EnsureRowGrips();

            RefreshDiscoveryChrome();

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

            // A Discovery game's display case shows what that game has found, in its player's
            // order - and nothing is discovered from here, there being no hand to discover from.
            bool discovery = ViewModel.IsDiscovery;

            if (discovery)
                SyncSetButtons();

            RefreshAlbumDisplay();

            // A finished game opens on the closing spread rather than on the sets.
            ApplyEndgameMode();

            if (discovery)
                EnsureSomeSetOpen();

            ScrollToOpenSet();

            if (pages != null)
                pages.SetFullResolutionEnabled(true);

            AnnouncePagingKeys();

            if (discovery)
                RefreshDiscoveryChrome();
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
                // Nothing ticks the category reorder while the card is up, so a row let go of a
                // moment before - on a pad the A that opened this card can follow the Y that put
                // the row down within its slide, and a mouse can click a card just as quickly -
                // would stand frozen mid-slide behind the close-up, the list's layout switched off,
                // until the card was put away. So the slide is put in place here, within a frame of
                // the card coming up, while its fade-in has barely begun. Abort rather than only
                // FinishSettling, which it includes, so that a hold or a lift - which nothing lets
                // the close-up open over, short of a mouse and a pad used at once - ends unmoved as
                // well, as MayReorder promises it does when the close-up comes up, instead of
                // resuming behind the player's back once the card goes. Does nothing in a Classic
                // album, whose reorder never leaves rest.
                _reorder?.Abort();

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

            // A category being picked up or moved owns the buttons before anything below reads
            // them - in particular before the album key, which on a pad is the same B that sends a
            // lifted category back, and before Escape and the right button further down. One press,
            // one meaning: it cancels the move and leaves the album open.
            bool reorderOwnsInput = TickCategoryReorder();

            if (!reorderOwnsInput && _toggleAction != null && _toggleAction.WasPressedThisFrame())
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
                // carried can hold the pages still while it is in the air. Held - drawn but deaf -
                // while a category is being moved, when A means "put it down" and not "open this".
                if (_gamepadCursor != null)
                    _gamepadCursor.InputHeld = reorderOwnsInput;

                _gamepadCursor?.Tick();

                if (!reorderOwnsInput)
                    HandleGamepadHandStep();

                // Still read while a category is moved: on a pad its steps move the lifted row
                // instead of the open set - see StepCategory.
                HandleGamepadCategories();

                // The wheel reorders the hand from anywhere on the album, not only while the cursor
                // rests on the fan - the order is the whole point of the screen, so it stays to
                // hand however far the cursor has wandered. The room owns the wheel only while the
                // album is shut (this view holds the world lock while it is open), so the two never
                // both act on one notch.
                if (!reorderOwnsInput)
                {
                    HandleHandScroll();
                    HandlePagingKeys();
                }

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

                if (closePressed && !reorderOwnsInput)
                    TryClose();
            }
            else if (!ViewModel.IsOpen.Value)
            {
                // The album is shut; the pointer belongs to the room again. Asked explicitly rather
                // than left as a bare else, which the guard above would otherwise send the opening
                // frame down - handing the pointer back on the very frame the album took it.
                _gamepadCursor?.Deactivate();
            }

            if (_setListRebuildDeferred && !IsSetListBusy)
            {
                _setListRebuildDeferred = false;
                OnSetListChanged();
            }

            ApplySkillGate(ViewModel.IsOpen.Value);
            _roomFreeLastFrame = WorldInteractionLock.RoomIsLive;
        }

        /// <summary>
        /// Runs the category reorder's frame and says whether this frame's presses are its. Ticked
        /// only while the album is open and past the frame it opened on - the same guard the rest of
        /// the album's input sits behind - or while a gesture is still in progress. Never started in
        /// a game whose list cannot be rearranged, so in a Classic game this is always false and
        /// everything below runs exactly as it always has.
        /// </summary>
        private bool TickCategoryReorder()
        {
            if (_reorder == null)
                return false;

            bool live = ViewModel.IsOpen.Value && Time.frameCount != _openedFrame;

            if (_reorder.IsActive || (live && ViewModel.CanReorderSets))
                _reorder.Tick();

            return _reorder.OwnsInputThisFrame;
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

            // A category still up would leave the list with its layout switched off and its rows
            // where the player had dragged them, for good. Put back, unmoved, before anything else.
            _reorder?.Abort();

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

            // While a category is up on a pad, the same steps - d-pad or stick, wind-up and all -
            // move it instead. While one is only being held they do nothing: the hold is on the
            // open set, and changing the open set would quietly drop it. Nor on the frame a row was
            // let go of, whose presses were the reorder's. A row merely sliding home is the player's
            // no longer, so it is put in place at once and the step goes ahead.
            if (_reorder != null)
            {
                if (_reorder.IsLiftedOnPad)
                {
                    _reorder.StepLifted(delta);
                    return;
                }

                if (_reorder.OwnsInputThisFrame)
                    return;

                _reorder.FinishSettling();
            }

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

            if (_reorder != null)
            {
                // Not with a category in the player's hand, nor on the frame one was let go of -
                // the press that sent it back is spent on that. Every close input is already read
                // as "send it back" while one is up; this is for the ways out that do not come
                // through there, such as the menu album's close button and the HUD's album button.
                if (_reorder.OwnsInputThisFrame)
                    return;

                // A row only sliding home has been let go of, its move already kept or refused, so
                // it is put in place at once and the album closes as asked. Refusing until it got
                // there dropped the press - nothing reads it again once the rows have settled.
                _reorder.FinishSettling();
            }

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
                finalLayout.Initialize(drag, inspector, ViewModel.EndgameSet, _playerStats, ShowCollection);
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

                button.Bind(set, OnSetButtonClicked, TranslateSetNames);
                button.SetProgress(ViewModel.CountFiled(set.SetId));

                _setButtons.Add(button);
            }
        }

        /// <summary>
        /// A click on a category row: opens its set - unless that "click" is the release that just
        /// put a lifted row down, which is a move and not a request to look at anything. In a
        /// Classic album no row is ever lifted, so this is always simply <see cref="OpenSet"/>.
        /// </summary>
        private void OnSetButtonClicked(AlbumSetButton button)
        {
            if (_reorder != null && _reorder.SwallowsClick)
                return;

            OpenSet(button);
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

            // In a Discovery game the set asked for may not be on the list yet - the skill works
            // from the card in hand, and opening the album with that card is exactly what discovers
            // its set. So the discovery happens first, here, or the lookup below would find no row,
            // the album would stay shut and the skill's cooldown would be spent on nothing. The new
            // rows are built hidden and revealed once the open animation has played, as on any open.
            bool discovery = ViewModel.IsDiscovery;

            if (discovery)
            {
                SyncSetButtons();
                DiscoverHandSets();

                // Already open (nothing opens the skill over the album today, but nothing forbids
                // it either): there is no open animation to wait for.
                if (ViewModel.IsOpen.Value)
                    RevealPending();
            }

            AlbumSetButton button = _setButtons.Find(b => b.Set != null && b.Set.SetId == setId);
            if (button == null)
                return;

            if (!ViewModel.IsOpen.Value)
            {
                _focusRequestOpening = discovery;
                ViewModel.Open();
                _focusRequestOpening = false;
            }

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
        ///
        /// The set itself comes straight from the catalog, not from the list down the side. A
        /// Discovery list holds only the sets found so far, and the card in hand is very often from
        /// one that is not on it yet - its name belongs under the pile all the same. Asking the
        /// catalog also keeps this out of the list's order altogether, which this label used to
        /// read from inside the very locale handler the order was being rebuilt in.
        /// </summary>
        private CardSetDefinition FrontHandSet()
        {
            if (ViewModel?.Hand == null || ViewModel.Hand.Cards.Count == 0)
                return null;

            // Index 0 is the top of the pile, the same order the fan is drawn in.
            string setId = ViewModel.Hand.Cards[0]?.Identity?.SetId;

            if (string.IsNullOrEmpty(setId))
                return null;

            return ViewModel.FindSet(setId);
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

            // Blank over an empty Discovery list rather than "1/0": there is no set, so no pages to
            // count - and the label's authored placeholder must not show either.
            if (pageText != null)
            {
                pageText.SetText(ShowsEmptyDiscoveryList
                    ? string.Empty
                    : $"{pages.PageIndex + 1}/{pages.PageCount}");
            }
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

            // Taken for this open and cleared at once, so it can never leak into a later one.
            bool openedByFocus = _focusRequestOpening;
            _focusRequestOpening = false;

            // Nothing closes the album with a category up - every way out is refused or read as
            // "send it back" - but a shut album must never be left with its list half rearranged.
            if (!isOpen)
                _reorder?.Abort();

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

                // A Discovery list is caught up with the save before anything reads it: the view
                // may have been built before the save loaded, as a Classic list, and only now is
                // there a save to say which sets are on it. The list's Discovery height goes in now
                // too, for the same reason, so the scroll below measures the list it will be.
                bool discovery = ViewModel.IsDiscovery;

                if (discovery)
                    SyncSetButtons();

                // Read the album afresh on every open. The view is built once at scene start, which
                // can be before the async save load finishes, so the slots and counters it showed
                // then may be stale-empty; opening always happens long after the save is in.
                RefreshAlbumDisplay();

                // Holding the final card opens the album straight into its endgame state instead of
                // the normal layout. Re-evaluated on every open, so a normal open stays normal.
                ApplyEndgameMode();

                // The set that was open may have been one the catch-up above took away.
                if (discovery)
                    EnsureSomeSetOpen();

                // After the endgame swap, so the list is only measured while it is actually up.
                ScrollToOpenSet();

                // Also after the swap, which settles whether the paging labels are on screen at all.
                AnnouncePagingKeys();

                if (discovery)
                {
                    // The sets in the hand are discovered here, on the open itself, and not once
                    // the open animation is over: an album shut again inside that animation used to
                    // discover nothing, so a card thrown away afterwards took its set with it - for
                    // an album the player did open holding it. Their rows are built invisible and
                    // only brought in, with the album turned to them, once the animation has played
                    // (see ShowThenRevealAsync); shut first, they wait for the next open.
                    //
                    // After the set-opening and scrolling above, so neither lands on a row this open
                    // has only just built: until the reveal the list shows what it showed before.
                    DiscoverHandSets();

                    RefreshDiscoveryChrome();
                    ShowThenRevealAsync(++_openGeneration, openedByFocus).Forget();
                }
                else
                {
                    Show(destroyCancellationToken).Forget();
                }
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

            if (_setList != null)
                _setList.Changed -= OnSetListChanged;
            else if (_setOrder != null)
                _setOrder.Changed -= OnSetListChanged;

            ActiveInputScheme.Changed -= OnInputSchemeChanged;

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
            {
                _input.BindingsChanged -= RefreshPagingKeys;
                _input.BindingsChanged -= RefreshReorderHint;
            }

            base.OnDestroy();
        }

        // ---------------------------------------------------------------------------------------
        // Discovery: the list catching up with the save, new categories arriving, and the labels
        // only a Discovery album shows. Nothing below is reached in a Classic game.
        // ---------------------------------------------------------------------------------------

        /// <summary>
        /// Whether the category list is in the middle of something that rebuilding it would wreck:
        /// a row held, lifted or sliding home, or new rows still appearing.
        /// </summary>
        private bool IsSetListBusy => (_reorder != null && _reorder.IsActive) || IsRevealing;

        private bool IsRevealing => _awaitingReveal || Time.unscaledTime < _revealEndsAt;

        /// <summary>
        /// A Discovery game with nothing on show yet - what the empty-state line is for. Nothing on
        /// show rather than nothing found: the first categories of a game are discovered as the
        /// album opens but stay invisible until its animation has played, and until then the panel
        /// should go on saying what it said. A set already open (Smart Album Open turns to one it
        /// has just discovered) is something on show, so the header naming it is never contradicted.
        /// </summary>
        /// <summary>
        /// Whether the "hold a row to move it" line belongs on screen - and with it the room the list
        /// gives up for it.
        ///
        /// Not before there are two categories to put in an order. One row cannot be reordered and no
        /// rows certainly cannot, so on a fresh Discovery album the line was an instruction for
        /// something the player could not do, and it was pushing the list down to say so.
        /// </summary>
        private bool ShowsReorderHint =>
            reorderHintLabel != null
            && ViewModel != null
            && ViewModel.IsDiscovery
            && ViewModel.CanReorderSets
            && ViewModel.DiscoveredCount >= 2;

        private bool ShowsEmptyDiscoveryList =>
            ViewModel != null && ViewModel.IsDiscovery && _openSet == null
            && _setButtons.Count <= PendingRevealCount;

        /// <summary>
        /// Makes the rows down the side exactly the sets the save says are found, in its order:
        /// any missing are built, any extra are taken away, and the rows are put in order. Cheap
        /// when nothing has changed, which is nearly every time.
        ///
        /// It exists for one case in particular. In the room this view is built once, at scene
        /// start, and that can be before the save has loaded - at which point nothing says this is
        /// a Discovery game, so the list is built as a full Classic one. The first open after the
        /// save is in is where that is put right, before the player can see it.
        ///
        /// Rows added here simply appear - there is nothing new about them, the player found them
        /// in an earlier session. Only sets discovered on this open get a reveal. Never run under a
        /// row being moved.
        /// </summary>
        private void SyncSetButtons()
        {
            if (ViewModel == null || !ViewModel.IsDiscovery
                || setButtonsContainer == null || setButtonPrefab == null)
            {
                return;
            }

            if (_reorder != null && _reorder.IsActive)
                return;

            IReadOnlyList<CardSetDefinition> sets = ViewModel.Sets;

            if (!ButtonsMatch(sets))
            {
                var existing = new Dictionary<string, AlbumSetButton>(System.StringComparer.Ordinal);
                var discarded = new List<AlbumSetButton>();

                foreach (AlbumSetButton button in _setButtons)
                {
                    if (button == null || button.Set == null || string.IsNullOrEmpty(button.Set.SetId)
                        || existing.ContainsKey(button.Set.SetId))
                    {
                        discarded.Add(button);
                        continue;
                    }

                    existing.Add(button.Set.SetId, button);
                }

                var ordered = new List<AlbumSetButton>(sets.Count);

                foreach (CardSetDefinition set in sets)
                {
                    if (set == null || !set.CountsTowardCollection || string.IsNullOrEmpty(set.SetId))
                        continue;

                    if (existing.TryGetValue(set.SetId, out AlbumSetButton button))
                    {
                        existing.Remove(set.SetId);
                        ordered.Add(button);
                    }
                    else
                    {
                        ordered.Add(CreateSetButton(set));
                    }
                }

                discarded.AddRange(existing.Values);

                foreach (AlbumSetButton button in discarded)
                    DiscardSetButton(button);

                _setButtons.Clear();
                _setButtons.AddRange(ordered);

                // Each moved to the end in turn, which leaves them in list order whatever else the
                // container holds - the prefab keeps a switched-off preview row in there.
                foreach (AlbumSetButton button in _setButtons)
                    button.transform.SetAsLastSibling();

                _pendingReveal.RemoveAll(b => b == null || !_setButtons.Contains(b));

                RefreshSetPulses();
            }

            EnsureRowGrips();
        }

        private bool ButtonsMatch(IReadOnlyList<CardSetDefinition> sets)
        {
            int index = 0;

            foreach (CardSetDefinition set in sets)
            {
                if (set == null || !set.CountsTowardCollection || string.IsNullOrEmpty(set.SetId))
                    continue;

                if (index >= _setButtons.Count)
                    return false;

                AlbumSetButton button = _setButtons[index];
                if (button == null || button.Set == null || button.Set.SetId != set.SetId)
                    return false;

                index++;
            }

            return index == _setButtons.Count;
        }

        /// <summary>
        /// Takes a row away. Switched off before it is destroyed, because Destroy only happens at
        /// the end of the frame and the list is measured before then - a row still standing in the
        /// layout would put the scroll in the wrong place. If it was the open set, the spread is
        /// emptied too: its pages belong to a set the player has not found.
        /// </summary>
        private void DiscardSetButton(AlbumSetButton button)
        {
            if (button == null)
                return;

            if (_openSet == button)
            {
                _openSet = null;

                if (pages != null)
                    pages.ShowNothing();
            }

            button.gameObject.SetActive(false);
            Destroy(button.gameObject);
        }

        /// <summary>
        /// Builds one row for a Discovery list. The same build <see cref="BuildSetButtons"/> does,
        /// plus the grip that lets a mouse pick the row up.
        /// </summary>
        private AlbumSetButton CreateSetButton(CardSetDefinition set)
        {
            AlbumSetButton button = _container.InstantiatePrefabForComponent<AlbumSetButton>(
                setButtonPrefab, setButtonsContainer);

            button.Bind(set, OnSetButtonClicked, TranslateSetNames);
            button.SetProgress(ViewModel.CountFiled(set.SetId));

            AttachRowGrip(button);

            return button;
        }

        private void EnsureRowGrips()
        {
            foreach (AlbumSetButton button in _setButtons)
                AttachRowGrip(button);
        }

        /// <summary>
        /// Gives a row the grip a mouse picks it up by - only where the list can be rearranged, so
        /// a Classic row never carries one (see AlbumCategoryRowGrip for why that matters).
        /// </summary>
        private void AttachRowGrip(AlbumSetButton button)
        {
            if (button == null || _reorder == null || ViewModel == null || !ViewModel.CanReorderSets)
                return;

            if (!button.TryGetComponent(out AlbumCategoryRowGrip grip))
                grip = button.gameObject.AddComponent<AlbumCategoryRowGrip>();

            grip.Attach(_reorder, button);
        }

        private void EnsureSomeSetOpen()
        {
            if (_openSet == null && _setButtons.Count > 0)
                OpenSet(_setButtons[0]);
        }

        private AlbumSetButton FindButton(CardSetDefinition set)
        {
            if (set == null)
                return null;

            foreach (AlbumSetButton button in _setButtons)
            {
                if (button != null && button.Set != null && button.Set.SetId == set.SetId)
                    return button;
            }

            return null;
        }

        /// <summary>
        /// The Discovery half of opening: the open animation plays, and only then are the rows of
        /// the sets just discovered brought in - a reveal started any earlier would play behind the
        /// fade and be missed. The discovering itself has already happened, as the album opened
        /// (see <see cref="OnIsOpenChanged"/>); only what the player sees of it waits.
        ///
        /// After a reveal the album turns to the set of the card on top of the hand, which is very
        /// likely what the player opened it to file; with nothing new to bring in it is left on
        /// whatever it was showing. An open that came from Smart Album Open has already been turned
        /// to the set the skill asked for, and is left there.
        ///
        /// Abandoned if the album was shut, or shut and opened again, before the animation finished:
        /// the rows stay built and invisible, and whichever open next gets through its animation
        /// brings them in - which is why "anything new" is asked of the rows waiting, not of what
        /// this open happened to discover.
        /// </summary>
        private async UniTask ShowThenRevealAsync(int generation, bool openedByFocus)
        {
            _awaitingReveal = true;

            try
            {
                await Show(destroyCancellationToken);
            }
            finally
            {
                if (generation == _openGeneration)
                    _awaitingReveal = false;
            }

            if (this == null || generation != _openGeneration || ViewModel == null
                || !ViewModel.IsOpen.Value || !ViewModel.IsDiscovery)
            {
                return;
            }

            // Whatever changed while the animation played - a card filed onto a set's page, which
            // the list's safety net counts as found - is caught up before the list is read.
            SyncSetButtons();

            bool revealing = PendingRevealCount > 0;

            if (revealing && !openedByFocus)
            {
                AlbumSetButton handSet = FindButton(FrontHandSet());
                if (handSet != null)
                    OpenSet(handSet);
            }

            EnsureSomeSetOpen();

            if (revealing)
                ScrollToOpenSet();

            RevealPending();
        }

        /// <summary>
        /// Discovers the sets of the cards in hand and builds a row for each one that is new, at the
        /// bottom of the list, invisible until <see cref="RevealPending"/> brings it in. Returns how
        /// many rows were built.
        /// </summary>
        private int DiscoverHandSets()
        {
            if (ViewModel == null || !ViewModel.IsDiscovery
                || setButtonsContainer == null || setButtonPrefab == null)
            {
                return 0;
            }

            IReadOnlyList<CardSetDefinition> found = ViewModel.DiscoverFromHand();
            if (found == null || found.Count == 0)
                return 0;

            int built = 0;

            foreach (CardSetDefinition set in found)
            {
                if (set == null || FindButton(set) != null)
                    continue;

                AlbumSetButton button = CreateSetButton(set);
                RowGroup(button).alpha = 0f;

                _setButtons.Add(button);
                _pendingReveal.Add(button);
                built++;
            }

            if (built > 0)
            {
                RefreshSetPulses();
                RefreshDiscoveryChrome();
            }

            return built;
        }

        /// <summary>
        /// Brings in every row waiting to be revealed: each fades up and flashes once, a beat after
        /// the one before. A one-off - nothing is left on the row afterwards to say it is new.
        /// Rows cannot be picked up, and the list cannot be rebuilt, until it has finished.
        /// </summary>
        private void RevealPending()
        {
            if (_pendingReveal.Count == 0)
                return;

            float longest = 0f;
            int order = 0;

            foreach (AlbumSetButton button in _pendingReveal)
            {
                if (button == null)
                    continue;

                float delay = order * revealStagger;
                CanvasGroup group = RowGroup(button);

                if (revealFadeDuration > 0f)
                {
                    Tween.Alpha(group, 0f, 1f, revealFadeDuration, Ease.OutQuad,
                        startDelay: delay, useUnscaledTime: true);
                }
                else
                {
                    group.alpha = 1f;
                }

                float highlight = button.PlayDiscoveredHighlight(delay);
                longest = Mathf.Max(longest, delay + revealFadeDuration, highlight);

                // One per category, on the same delay as the row it belongs to, so several found
                // together are heard as the run they are seen as rather than as a single noise
                // with three rows behind it. Unscaled like the rest of the reveal, because the
                // album can be open while the game clock is stopped.
                Tween.Delay(this, delay,
                    static view => view.AudioService?.Play(AudioSFXKey.AlbumCategoryDiscovered),
                    useUnscaledTime: true, warnIfTargetDestroyed: false);

                order++;
            }

            _pendingReveal.Clear();
            _revealEndsAt = Time.unscaledTime + longest;

            // The counter and the empty-state line describe the rows that can be seen, so they move
            // with the reveal rather than with the discovery that happened behind the open animation.
            RefreshDiscoveryChrome();
        }

        /// <summary>
        /// Rows built for sets just discovered and not brought in yet - invisible, waiting on the
        /// open animation (or, for an album shut inside it, on the next one).
        /// </summary>
        private int PendingRevealCount
        {
            get
            {
                int count = 0;

                foreach (AlbumSetButton button in _pendingReveal)
                {
                    if (button != null)
                        count++;
                }

                return count;
            }
        }

        /// <summary>
        /// The row's own fade handle. The row prefab has none, and a fade over each graphic in it
        /// would fight the glow's and the icon's own colours - so one is added, the first time a
        /// row is revealed.
        /// </summary>
        private static CanvasGroup RowGroup(AlbumSetButton button)
        {
            if (!button.TryGetComponent(out CanvasGroup group))
                group = button.gameObject.AddComponent<CanvasGroup>();

            return group;
        }

        /// <summary>
        /// Puts up or puts away everything only a Discovery album shows - the empty-state line, the
        /// "3/50" counter, the reorder hint and the room the list makes for it - and, while nothing
        /// is on show, clears the header labels that would otherwise show their authored
        /// placeholders. In a Classic game this only ever switches those three labels off, and
        /// leaves the list exactly where the prefab put it.
        /// </summary>
        private void RefreshDiscoveryChrome()
        {
            if (!_isSetUp)
                return;

            bool discovery = ViewModel != null && ViewModel.IsDiscovery;
            bool empty = ShowsEmptyDiscoveryList;

            SetShown(emptyStateLabel, empty);
            if (empty && emptyStateLabel != null)
                emptyStateLabel.SetText(LocalizedText.Get(EmptyStateLine));

            // Rows still waiting to be revealed are left out of the count until they are, so the
            // number goes up with the rows appearing rather than a moment before, behind the fade.
            SetShown(counterLabel, discovery);
            if (discovery && counterLabel != null)
            {
                int shown = Mathf.Max(0, ViewModel.DiscoveredCount - PendingRevealCount);
                counterLabel.SetText($"{shown}/{ViewModel.TotalCount}");
            }

            // Shown or hidden and nothing else: the line is a row of the list's own layout group, so
            // the rows below close over it on their own.
            SetShown(reorderHintLabel, ShowsReorderHint);
            RefreshReorderHint();

            if (empty)
                ClearSetHeader();
        }

        /// <summary>
        /// Blanks the header over the spread. With no set open nothing else ever writes these, and
        /// left alone they read what the prefab was authored with - a set name and a "10/50" for a
        /// collection the player has not started.
        /// </summary>
        private void ClearSetHeader()
        {
            if (setName != null)
                setName.SetImmediate(string.Empty);

            if (collectionProgressText != null)
                collectionProgressText.SetText(string.Empty);

            _shownCollectionCount = -1;

            RefreshPaging();
        }

        /// <summary>
        /// Writes how to rearrange the list, for whatever the player is holding: a mouse is told to
        /// click and hold; a pad is told to hold Y, and while a category is lifted on a pad, how to
        /// put it down or send it back. The glyphs are asked of the pad's own bindings by name, so
        /// they are right even on the frame the hardware changes.
        ///
        /// A pad whose Y the player has given to one of the album's own actions cannot pick a
        /// category up (see <see cref="AlbumCategoryReorder.PadMoveAvailable"/>), so it is not
        /// offered Y; it gets the mouse's line, which is still the way to do it. Rewritten on every
        /// BindingsChanged, which a re-bind raises, so the two always agree.
        /// </summary>
        private void RefreshReorderHint()
        {
            if (reorderHintLabel == null || !reorderHintLabel.gameObject.activeSelf)
                return;

            string line;

            bool liftedOnPad = _reorder != null && _reorder.IsLiftedOnPad;
            bool padCanMove = liftedOnPad || (_reorder != null && _reorder.PadMoveAvailable);

            if (ActiveInputScheme.IsGamepad && _input != null && padCanMove)
            {
                string move = _input.DisplayFor(GameInputActions.AlbumCategoryMove, InputScheme.Gamepad);

                line = liftedOnPad
                    ? LocalizedText.Format(ReorderHintLiftedLine, move,
                        _input.DisplayFor(GameInputActions.Back, InputScheme.Gamepad))
                    : LocalizedText.Format(ReorderHintPadLine, move);
            }
            else
            {
                line = LocalizedText.Get(ReorderHintMouseLine);
            }

            GlyphText.Write(reorderHintLabel, line);
        }

        private void OnInputSchemeChanged(InputScheme scheme) => RefreshReorderHint();

        private static void SetShown(Component label, bool shown)
        {
            if (label != null && label.gameObject.activeSelf != shown)
                label.gameObject.SetActive(shown);
        }

        // ---------------------------------------------------------------------------------------
        // The album as the category reorder's host. See AlbumCategoryReorder.
        // ---------------------------------------------------------------------------------------

        IReadOnlyList<AlbumSetButton> IAlbumCategoryReorderHost.SetButtons => _setButtons;

        AlbumSetButton IAlbumCategoryReorderHost.OpenSetButton => _openSet;

        /// <summary>
        /// Everything that has to be true for a category to be picked up. Only a list that is the
        /// player's to arrange; never on the frame the album came up on; never while the open
        /// animation or a reveal is still bringing rows in; never while a card is being dragged or
        /// carried, or held up close; and never on the closing spread, where the list is not even
        /// on screen and the album may be sealed.
        /// </summary>
        bool IAlbumCategoryReorderHost.MayReorder()
        {
            if (ViewModel == null || !ViewModel.CanReorderSets || !ViewModel.IsOpen.Value)
                return false;

            if (_isUnloading || Time.frameCount == _openedFrame || IsRevealing)
                return false;

            if (inspector != null && inspector.IsOpen)
                return false;

            if (drag != null && drag.IsDragging)
                return false;

            if (_gamepadCursor != null && _gamepadCursor.IsCarrying)
                return false;

            if (normalLayout != null && !normalLayout.activeInHierarchy)
                return false;

            if (finalLayout != null && (finalLayout.IsSealed || finalLayout.gameObject.activeInHierarchy))
                return false;

            return _setButtons.Count > 0;
        }

        /// <summary>
        /// Keeps a move: in the save, through the view model, and in this view's own list, which
        /// has to stay in the order the rows are drawn in for the pad's stepping to walk them right.
        /// Both clamp the index the same way, so the two cannot come out different.
        /// </summary>
        bool IAlbumCategoryReorderHost.CommitReorder(AlbumSetButton button, int newIndex)
        {
            if (ViewModel == null || button == null || button.Set == null)
                return false;

            int from = _setButtons.IndexOf(button);
            if (from < 0)
                return false;

            if (!ViewModel.MoveSet(button.Set.SetId, newIndex))
                return false;

            _setButtons.RemoveAt(from);
            _setButtons.Insert(Mathf.Clamp(newIndex, 0, _setButtons.Count), button);

            return true;
        }

        void IAlbumCategoryReorderHost.OnReorderLifted()
        {
            // The pick-up is felt as well as seen: a mouse player has been holding still for half a
            // second, and on a pad the row lifts with the button already down.
            AudioService?.Play(AudioSFXKey.ButtonClick);

            RefreshReorderHint();
        }

        void IAlbumCategoryReorderHost.OnReorderEnded(bool moved)
        {
            if (moved)
                AudioService?.Play(AudioSFXKey.ButtonClick);

            RefreshReorderHint();
        }
    }
}
