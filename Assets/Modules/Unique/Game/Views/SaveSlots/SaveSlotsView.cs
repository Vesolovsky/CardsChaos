using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using PrimeTween;
using RoboRyanTron.SearchableEnum;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.Localization;
using UnityEngine.Localization.Settings;
using UnityEngine.UI;
using Vesolovsky.Core.Localization;
using Vesolovsky.Core.Services.Input;
using Vesolovsky.Core.UISystem;
using Vesolovsky.Core.UISystem.UIComponents;
using Vesolovsky.Game.Services.Save;
using Zenject;

namespace Vesolovsky.Game.Views
{
    /// <summary>
    /// The save-slot popup the main menu opens for New Game and for Load Game.
    ///
    /// Two pages in one view rather than two stacked views, because the second page is only ever
    /// a continuation of the first: the slots, and - for a new game only - the modes. Backing out
    /// of the modes returns to the slots; backing out of the slots closes the popup. One modal
    /// claim, one backdrop, and no second view loading in between the two choices.
    ///
    /// <list type="bullet">
    /// <item><b>New Game.</b> Every slot can be picked. An empty one goes straight to the modes. One
    /// holding a game - or a damaged file, which may well be a game the player cares about - is
    /// asked about first, with the shared confirmation popup stacked over this one. Nothing touches
    /// the disk until a mode is clicked: that click is the whole commitment, and up to it every
    /// step can be backed out of without a trace.</item>
    /// <item><b>Load Game.</b> Only slots holding a game answer, and a click loads at once - there
    /// is nothing to lose by loading, so nothing to ask.</item>
    /// </list>
    ///
    /// All of the save work goes through <see cref="ISaveSlots"/> (by way of the view model). Once a
    /// game is in place the popup reports it and the menu loads the room; the popup stays up, inert,
    /// until that scene change takes it away with the menu. If either step fails it says so in the
    /// log, nothing has changed, and the player is left where they were.
    ///
    /// <para><b>Input.</b> B on a pad and Escape back out, as does the Back button. All of it is
    /// ignored while something is in flight, while the popup or a page is still animating, and
    /// while the overwrite question is up - that popup takes B and Escape itself (as Decline), and
    /// it does so in LateUpdate precisely so that this view, reading in Update, has already seen
    /// the question still standing on the frame it is answered.</para>
    ///
    /// <para><b>Pad focus.</b> Claimed for this popup before it starts to open, like every popup in
    /// the game, and placed explicitly: on New Game the first empty slot (else slot 1), on Load
    /// Game the last-played slot (else the first that holds a game), on the modes page Classic.
    /// Coming back from the modes or from the overwrite question, it returns to the slot that was
    /// picked. Navigation is wired explicitly - left and right along the row, down to Back - so
    /// the stick can never walk off the popup onto the menu behind it, or onto a slot that cannot
    /// be picked.</para>
    ///
    /// Every word on the popup is written in code, so no label in it carries a LocalizeStringEvent;
    /// each keeps its LocalizeTMPFontStyleEvent for the font.
    ///
    /// Expected layout (the prefab copies the confirmation popup's frame):
    /// <code>
    /// SaveSlotsView                 &lt;- GameObjectContext, ContextInitializator, Canvas, GraphicRaycaster,
    ///                                  SaveSlotsView, SaveSlotsViewInstaller
    ///   Root                        &lt;- ViewTweenAnimation
    ///     Visual                    &lt;- CanvasGroup + ViewFadeTween
    ///       Darkening               &lt;- full-screen Image, raycast target (blocks the menu)
    ///       Frame                   &lt;- AspectFrame
    ///         Panel
    ///           Title               &lt;- VText
    ///           SlotsPage           &lt;- CanvasGroup
    ///             Subtitle          &lt;- VText
    ///             SlotCards         &lt;- CanvasGroup + HorizontalLayoutGroup
    ///               SlotCard x3     &lt;- SaveSlotCard
    ///           ModesPage           &lt;- CanvasGroup, inactive
    ///             Subtitle          &lt;- VText
    ///             Tiles             &lt;- HorizontalLayoutGroup
    ///               ModeTile x2     &lt;- GameModeTile (Classic, Discovery)
    ///           BackButton          &lt;- VButton
    ///             Label             &lt;- VText
    /// </code>
    /// </summary>
    public class SaveSlotsView : View<ISaveSlotsViewModel>, IPopup
    {
        // The English is the string table's lookup key (see LocalizedText), so each of these has to
        // match its row's English column exactly. The title and BACK are the menu's own strings.
        private const string NewGameTitle = "<b>New Game</b>";
        private const string LoadGameTitle = "<b>Load Game</b>";
        private const string ChooseSlotText = "Choose a save slot";
        private const string ChooseModeText = "Choose a game mode";
        private const string BackText = "BACK";
        private const string OverwriteTitleFormat = "Overwrite slot {0}?";
        private const string OverwriteDescription = "The game saved in this slot will be erased.";

        [Header("Header")]
        [Tooltip("\"New Game\" or \"Load Game\", by what the popup was opened for.")]
        [SerializeField] private VText titleLabel;

        [Header("Slots page")]
        [Tooltip("The first page. Its alpha is faded to switch pages, and it is switched off " +
                 "while the modes page is up.")]
        [SerializeField] private CanvasGroup slotsPage;

        [Tooltip("\"Choose a save slot\".")]
        [SerializeField] private VText slotsSubtitleLabel;

        [Tooltip("Optional. Holds the slot cards and is kept hidden until the slots have been " +
                 "read, then faded in - so a card never shows \"Empty slot\" for the moment before " +
                 "its game is read. Must not be the page itself.")]
        [SerializeField] private CanvasGroup slotCardsGroup;

        [Tooltip("One card per slot, slot 1 first, left to right.")]
        [SerializeField] private SaveSlotCard[] slotCards = Array.Empty<SaveSlotCard>();

        [Header("Modes page")]
        [Tooltip("The second page, for a new game only. Author it inactive at alpha 0.")]
        [SerializeField] private CanvasGroup modesPage;

        [Tooltip("\"Choose a game mode\".")]
        [SerializeField] private VText modesSubtitleLabel;

        [Tooltip("One tile per mode, left to right. The pad's focus starts on the Classic one.")]
        [SerializeField] private GameModeTile[] modeTiles = Array.Empty<GameModeTile>();

        [Header("Back")]
        [Tooltip("Shared by both pages, outside them: on the modes it goes back to the slots, on " +
                 "the slots it closes the popup.")]
        [SerializeField] private VButton backButton;

        [Tooltip("The Back button's label, written from code - no LocalizeStringEvent on it.")]
        [SerializeField] private VText backLabel;

        [Header("Animation")]
        [Tooltip("How long one page takes to cross-fade into the other, in unscaled seconds. Also " +
                 "how long the new page ignores clicks, which is what stops a double-click on a " +
                 "slot from landing on whichever mode tile sits under the cursor.")]
        [SerializeField] private float pageFadeDuration = 0.25f;

        [Tooltip("How long the slot cards take to fade in once the slots have been read.")]
        [SerializeField] private float cardsRevealDuration = 0.2f;

        [SerializeField, SearchableEnum] private Ease fadeEase = Ease.OutQuad;

        private enum Page
        {
            Slots,
            Modes,
        }

        private DynamicViewsCanvas _dynamicViewsCanvas;
        private InputAction _cancelAction;
        private InputAction _backAction;

        [NonSerialized] private Page _page = Page.Slots;

        // The open animation has finished and the popup has not started leaving. Clicks and Back
        // are ignored outside it.
        [NonSerialized] private bool _shownFully;

        // The slots have been read and the cards hold real answers.
        [NonSerialized] private bool _slotsReady;

        // The opening focus has not been placed yet. Placed once the slots are read, which can be
        // before or after the popup has finished opening - whichever comes second places it.
        [NonSerialized] private bool _initialFocusPending;

        [NonSerialized] private bool _pageTransition;
        [NonSerialized] private int _pageVersion;
        [NonSerialized] private int _readVersion;

        // A game is being started or loaded. Stays set once one has been, until the scene change
        // takes the popup away: there is nothing left for it to do.
        [NonSerialized] private bool _busy;
        [NonSerialized] private bool _closing;

        // The overwrite question has been asked and not yet answered. Covers the stretch before the
        // question has even loaded, when it holds no modal claim of its own yet.
        [NonSerialized] private bool _confirmPending;

        // The slot picked for a new game, while its mode is being chosen.
        [NonSerialized] private SaveSlotCard _chosenCard;

        // Where the pad's focus last was on each page - where Up from the Back button returns to.
        [NonSerialized] private Selectable _lastSlotFocus;
        [NonSerialized] private Selectable _lastTileFocus;

        [NonSerialized] private Tween _slotsPageTween;
        [NonSerialized] private Tween _modesPageTween;
        [NonSerialized] private Tween _pageSwitchDelay;
        [NonSerialized] private Tween _cardsRevealTween;

        [Inject]
        private void InjectSaveSlots(
            [InjectOptional] DynamicViewsCanvas dynamicViewsCanvas,
            [InjectOptional] IInputActions input)
        {
            _dynamicViewsCanvas = dynamicViewsCanvas;

            if (input == null)
                return;

            // Backing out, from either kind of hardware: Escape on the keyboard, B on a pad.
            _cancelAction = input.Find(GameInputActions.Cancel);
            _backAction = input.Find(GameInputActions.Back);
        }

        /// <summary>
        /// Where the overwrite question goes: beside this popup on the dynamic canvas, which puts
        /// it after this one and so over it. This view's own parent when the scene has no dynamic
        /// canvas - the same place the menu put this popup.
        /// </summary>
        private Transform QuestionParent
        {
            get
            {
                if (_dynamicViewsCanvas != null)
                    return _dynamicViewsCanvas.transform;

                return transform.parent != null ? transform.parent : transform;
            }
        }

        protected override void InitialViewSetup(IViewInitData viewInitData)
        {
            foreach (SaveSlotCard card in slotCards)
            {
                if (card == null)
                    continue;

                card.Clicked += OnSlotClicked;
                card.Focused += OnSlotFocused;
            }

            foreach (GameModeTile tile in modeTiles)
            {
                if (tile == null)
                    continue;

                tile.Clicked += OnTileClicked;
                tile.Focused += OnTileFocused;
            }

            if (backButton != null)
                backButton.Bind(OnBackButton);

            RefreshTexts();

            // The header, the subtitles and Back are written here in code, so nothing refreshes
            // them on its own. The cards and tiles keep their own lines up to date.
            LocalizationSettings.SelectedLocaleChanged += OnSelectedLocaleChanged;

            ApplyTileNavigation();
            ShowPage(Page.Slots, immediately: true);

            base.InitialViewSetup(viewInitData);
        }

        /// <summary>
        /// Opens the popup on its slots page and reads the slots alongside the open animation.
        ///
        /// The pad's focus is claimed for this popup before the animation, as every popup does, so
        /// the menu behind is never driveable for the frames this spends fading in. The slots are
        /// read without being waited for: a slow disk must not hold the popup shut, and Back works
        /// as soon as it is open even if the cards are still to come.
        /// </summary>
        public override async UniTask Show(CancellationToken ct, bool immediately = false)
        {
            if (IsShown)
                return;

            GamepadModalFocus.Claim(transform);

            // Back to the start: a popup shown again - the menu brought back after a failed scene
            // load re-shows everything it had - begins on the slots with nothing picked.
            _busy = false;
            _closing = false;
            _confirmPending = false;
            _chosenCard = null;
            _lastSlotFocus = null;
            _initialFocusPending = true;

            ShowPage(Page.Slots, immediately: true);

            // Started first, so the view already counts as shown when the read is kicked off: a
            // read that answers on the spot then finds an open popup to write into, not a shut one.
            UniTask opening = base.Show(ct, immediately);

            ReadSlots(hideWhileReading: true).Forget();

            await opening;

            if (this == null || !IsShown)
                return;

            _shownFully = true;
            TryPlaceInitialFocus();
        }

        public override async UniTask Hide(CancellationToken ct, bool immediately = false)
        {
            // Released as the popup starts leaving rather than once it has gone: the menu behind is
            // the player's again from the moment they have backed out.
            GamepadModalFocus.Release(transform);

            _shownFully = false;
            _initialFocusPending = false;

            await base.Hide(ct, immediately);
        }

        protected override void OnDestroy()
        {
            // Also here, because a view can be torn down without ever being hidden - a scene
            // change, a container disposing what it built - and a claim nothing releases would
            // leave every menu after it unselectable.
            GamepadModalFocus.Release(transform);

            LocalizationSettings.SelectedLocaleChanged -= OnSelectedLocaleChanged;

            foreach (SaveSlotCard card in slotCards)
            {
                if (card == null)
                    continue;

                card.Clicked -= OnSlotClicked;
                card.Focused -= OnSlotFocused;
            }

            foreach (GameModeTile tile in modeTiles)
            {
                if (tile == null)
                    continue;

                tile.Clicked -= OnTileClicked;
                tile.Focused -= OnTileFocused;
            }

            StopPageTweens();

            if (_cardsRevealTween.isAlive)
                _cardsRevealTween.Stop();

            base.OnDestroy();
        }

        #region Reading the slots

        /// <summary>
        /// Reads what is in every slot and puts it on the cards.
        ///
        /// On open the cards are held back until the answer is in, so none of them ever claims to
        /// be empty for the moment before its game is read. A re-read - after a load that failed -
        /// leaves the cards where they are and only corrects them.
        ///
        /// A read that never answers leaves every card unclickable, which is the safe way to be
        /// wrong: guessing would mean offering to overwrite a slot that may hold a game, or to
        /// load one that does not. Back still works.
        /// </summary>
        private async UniTaskVoid ReadSlots(bool hideWhileReading)
        {
            int version = ++_readVersion;

            if (hideWhileReading)
            {
                _slotsReady = false;
                ShowCardsPending();
            }

            IReadOnlyList<SaveSlotSummary> summaries = null;

            try
            {
                summaries = await ViewModel.ReadSummariesAsync();
            }
            catch (Exception exception)
            {
                Debug.LogException(exception, this);
            }

            // Closed, re-opened or destroyed while reading: this answer belongs to a popup that is
            // no longer the one on screen.
            if (this == null || version != _readVersion || !IsShown)
                return;

            if (summaries == null)
            {
                Debug.LogError($"[{nameof(SaveSlotsView)}] The save slots could not be read; " +
                               "every slot is left unclickable.", this);

                return;
            }

            ApplySummaries(summaries);
            _slotsReady = true;

            // Only a first read hid the cards; a re-read has nothing to fade back in.
            RevealCards(animated: hideWhileReading);

            if (_initialFocusPending)
                TryPlaceInitialFocus();
            else
                KeepFocusOnSomethingUsable();
        }

        private void ShowCardsPending()
        {
            for (int i = 0; i < slotCards.Length; i++)
            {
                if (slotCards[i] != null)
                    slotCards[i].ShowPending(i + 1);
            }

            if (_cardsRevealTween.isAlive)
                _cardsRevealTween.Stop();

            if (slotCardsGroup != null)
                slotCardsGroup.alpha = 0f;

            ApplySlotNavigation();
        }

        /// <summary>
        /// Hands each card its slot's summary. Matched on the slot number rather than on position
        /// in the list, so a list that comes back short or out of order still puts every game on
        /// the right card - and a card with no slot behind it is taken away rather than left
        /// claiming to be an empty one.
        /// </summary>
        private void ApplySummaries(IReadOnlyList<SaveSlotSummary> summaries)
        {
            SaveSlotsPurpose purpose = ViewModel.Purpose;

            for (int i = 0; i < slotCards.Length; i++)
            {
                SaveSlotCard card = slotCards[i];
                if (card == null)
                    continue;

                SaveSlotSummary summary = FindSummary(summaries, i + 1);

                card.gameObject.SetActive(summary != null);

                if (summary != null)
                    card.Bind(summary, purpose);
            }

            ApplySlotNavigation();
        }

        private static SaveSlotSummary FindSummary(IReadOnlyList<SaveSlotSummary> summaries, int slot)
        {
            for (int i = 0; i < summaries.Count; i++)
            {
                if (summaries[i] != null && summaries[i].Slot == slot)
                    return summaries[i];
            }

            return null;
        }

        private void RevealCards(bool animated)
        {
            if (slotCardsGroup == null)
                return;

            if (_cardsRevealTween.isAlive)
                _cardsRevealTween.Stop();

            if (!animated || cardsRevealDuration <= 0f)
            {
                slotCardsGroup.alpha = 1f;
                return;
            }

            _cardsRevealTween = Tween.Alpha(slotCardsGroup, 1f, cardsRevealDuration, fadeEase,
                useUnscaledTime: true);
        }

        #endregion

        #region Clicks

        /// <summary>
        /// Whether a click on <paramref name="page"/> should do anything right now. Everything the
        /// popup does starts here, so one list of reasons to wait covers all of them: still
        /// opening or already leaving, a game already being started or loaded, a page still
        /// fading in (the double-click guard), or the overwrite question standing over it.
        /// </summary>
        private bool CanAct(Page page)
        {
            return _shownFully
                   && !_busy
                   && !_closing
                   && !_pageTransition
                   && _page == page
                   && !QuestionIsUp;
        }

        /// <summary>
        /// Whether something stacked over this popup holds it. The question's own modal claim says
        /// so once it is up; <see cref="_confirmPending"/> covers it while it is still loading.
        /// </summary>
        private bool QuestionIsUp => _confirmPending || GamepadModalFocus.Current != transform;

        private void OnSlotClicked(SaveSlotCard card)
        {
            if (!CanAct(Page.Slots) || !_slotsReady || card == null || !card.HasSummary)
                return;

            if (ViewModel.Purpose == SaveSlotsPurpose.LoadGame)
            {
                if (card.IsOccupied)
                    LoadSlot(card).Forget();

                return;
            }

            if (card.NeedsOverwriteConfirm)
            {
                AskToOverwrite(card).Forget();
                return;
            }

            GoToModes(card);
        }

        private void OnTileClicked(GameModeTile tile)
        {
            if (!CanAct(Page.Modes) || tile == null || _chosenCard == null || !_chosenCard.HasSummary)
                return;

            StartNewGame(_chosenCard.Slot, tile.Mode, tile.HiddenCards).Forget();
        }

        /// <summary>
        /// Asks before a new game goes over one already in the slot - or over a file that cannot
        /// be read, which may still be one the player cares about. Yes leads on to the modes, and
        /// even then nothing is written until a mode is picked; no leaves the slots as they were,
        /// with the pad's focus back on the slot that was asked about.
        /// </summary>
        private async UniTaskVoid AskToOverwrite(SaveSlotCard card)
        {
            _confirmPending = true;

            var definition = new ConfirmationPopupViewDefinition
            {
                ViewModelInitData = new ConfirmationPopupViewModelInitData(
                    LocalizedText.Format(OverwriteTitleFormat, card.Slot),
                    LocalizedText.Get(OverwriteDescription),
                    ConfirmationPopupButtons.ConfirmAndDecline,
                    confirmAction: () => OnOverwriteAnswered(card, overwrite: true),
                    declineAction: () => OnOverwriteAnswered(card, overwrite: false))
            };

            try
            {
                await SceneViewsService.AddView(definition, QuestionParent, throughQueue: false);
            }
            catch (Exception exception)
            {
                // A question that never came up has no button to clear the flag, and leaving it set
                // would leave this popup deaf to everything for good.
                _confirmPending = false;

                Debug.LogError($"[{nameof(SaveSlotsView)}] Could not open the overwrite question.", this);
                Debug.LogException(exception, this);
            }
        }

        /// <summary>
        /// The question's answer. It arrives while the question still holds the pad - its claim is
        /// let go straight after, as it starts to leave - so focus set here is already in place by
        /// the time the focus keeper next looks, and the question's own buttons are out of bounds
        /// to it by then.
        /// </summary>
        private void OnOverwriteAnswered(SaveSlotCard card, bool overwrite)
        {
            _confirmPending = false;

            if (this == null || _closing || _busy || !IsShown)
                return;

            if (overwrite)
                GoToModes(card);
            else
                Focus(card != null ? card.Button : null);
        }

        private void GoToModes(SaveSlotCard card)
        {
            _chosenCard = card;

            ShowPage(Page.Modes, immediately: false);
            Focus(InitialTileTarget());
        }

        /// <summary>
        /// Starts the game. The one step in the whole popup that writes anything: the slot service
        /// overwrites the slot, records it as the last played and loads it, or - if any of that
        /// fails - leaves everything exactly as it was. Only once it has succeeded does the menu
        /// hear about it.
        /// </summary>
        private async UniTaskVoid StartNewGame(int slot, GameMode mode, bool hiddenCards)
        {
            _busy = true;

            bool started = false;

            try
            {
                started = await ViewModel.StartNewGameAsync(slot, mode, hiddenCards);
            }
            catch (Exception exception)
            {
                Debug.LogException(exception, this);
            }

            if (this == null)
                return;

            if (!started)
            {
                Debug.LogError($"[{nameof(SaveSlotsView)}] Could not start a new {mode} game in " +
                               $"slot {slot}; nothing was changed.", this);

                _busy = false;
                return;
            }

            ViewModel.ReportReadyToPlay();
        }

        private async UniTaskVoid LoadSlot(SaveSlotCard card)
        {
            _busy = true;

            int slot = card.Slot;
            bool loaded = false;

            try
            {
                loaded = await ViewModel.LoadSlotAsync(slot);
            }
            catch (Exception exception)
            {
                Debug.LogException(exception, this);
            }

            if (this == null)
                return;

            if (!loaded)
            {
                Debug.LogError($"[{nameof(SaveSlotsView)}] Could not load slot {slot}; nothing " +
                               "was changed.", this);

                _busy = false;

                // Read again, so a slot that turned out to be damaged says so on its card instead
                // of quietly refusing every click.
                ReadSlots(hideWhileReading: false).Forget();
                return;
            }

            ViewModel.ReportReadyToPlay();
        }

        #endregion

        #region Back

        private void Update()
        {
            if (!CanGoBack())
                return;

            bool backPressed = (_cancelAction != null && _cancelAction.WasPressedThisFrame())
                               || (_backAction != null && _backAction.WasPressedThisFrame());

            if (backPressed)
                GoBack();
        }

        private void OnBackButton()
        {
            if (CanGoBack())
                GoBack();
        }

        /// <summary>
        /// Like <see cref="CanAct"/>, but on whichever page is up - and without waiting for the
        /// slots to be read, so a slow disk never traps the player in here.
        /// </summary>
        private bool CanGoBack()
        {
            return _shownFully
                   && !_busy
                   && !_closing
                   && !_pageTransition
                   && !QuestionIsUp;
        }

        private void GoBack()
        {
            if (_page == Page.Modes)
            {
                ShowPage(Page.Slots, immediately: false);
                Focus(_chosenCard != null ? _chosenCard.Button : InitialSlotTarget());
                return;
            }

            Close();
        }

        /// <summary>
        /// Takes the popup away without starting or loading anything, and tells the menu.
        ///
        /// The menu is told once this popup has already let go of the pad, so it can hand the
        /// focus straight back to the card the player came from. For the frames this spends fading
        /// out its buttons are still on screen, and the focus keeper would happily take them as
        /// the front surface and drag the focus back onto a popup that is leaving - so the whole
        /// popup is marked as none of its business first.
        /// </summary>
        private void Close()
        {
            if (_closing)
                return;

            _closing = true;
            _shownFully = false;

            if (GetComponent<GamepadFocusIgnore>() == null)
                gameObject.AddComponent<GamepadFocusIgnore>();

            // Unload hides first, and hiding lets go of the modal claim before its first await.
            UniTask unloading = Unload();

            ViewModel.ReportClosed();

            unloading.Forget();
        }

        #endregion

        #region Pages

        /// <summary>
        /// Brings a page up and takes the other one away, cross-faded.
        ///
        /// The page coming in is switched on at once, so the pad's focus can be put on it straight
        /// away, but it takes no clicks until it has faded all the way in. That wait is the
        /// double-click guard: the second click of a double-click on a slot would otherwise land on
        /// whichever mode tile happened to be under the cursor, and start a game. The page going out
        /// stops taking clicks at once, and is switched off when it has faded, which also takes it
        /// out of the focus keeper's reach for good.
        /// </summary>
        private void ShowPage(Page page, bool immediately)
        {
            int version = ++_pageVersion;
            _page = page;

            CanvasGroup incoming = PageGroup(page);
            CanvasGroup outgoing = PageGroup(page == Page.Slots ? Page.Modes : Page.Slots);

            StopPageTweens();

            if (outgoing != null)
                outgoing.blocksRaycasts = false;

            if (incoming != null)
            {
                incoming.gameObject.SetActive(true);
                incoming.blocksRaycasts = false;
            }

            ApplyBackNavigation();

            if (immediately || pageFadeDuration <= 0f)
            {
                if (outgoing != null)
                    outgoing.alpha = 0f;

                if (incoming != null)
                    incoming.alpha = 1f;

                FinishPageSwitch(version);
                return;
            }

            _pageTransition = true;

            if (outgoing != null)
                SetPageTween(outgoing, Tween.Alpha(outgoing, 0f, pageFadeDuration, fadeEase,
                    useUnscaledTime: true));

            if (incoming != null)
                SetPageTween(incoming, Tween.Alpha(incoming, 1f, pageFadeDuration, fadeEase,
                    useUnscaledTime: true));

            _pageSwitchDelay = Tween.Delay(this, pageFadeDuration,
                view => view.FinishPageSwitch(version), useUnscaledTime: true);
        }

        private void FinishPageSwitch(int version)
        {
            // A newer switch has taken over; it will finish for itself.
            if (version != _pageVersion)
                return;

            _pageTransition = false;

            CanvasGroup incoming = PageGroup(_page);
            CanvasGroup outgoing = PageGroup(_page == Page.Slots ? Page.Modes : Page.Slots);

            if (outgoing != null)
            {
                outgoing.alpha = 0f;
                outgoing.gameObject.SetActive(false);
            }

            if (incoming != null)
            {
                incoming.alpha = 1f;
                incoming.blocksRaycasts = true;
            }
        }

        private CanvasGroup PageGroup(Page page) => page == Page.Slots ? slotsPage : modesPage;

        private void SetPageTween(CanvasGroup group, Tween tween)
        {
            if (group == slotsPage)
                _slotsPageTween = tween;
            else
                _modesPageTween = tween;
        }

        private void StopPageTweens()
        {
            if (_slotsPageTween.isAlive)
                _slotsPageTween.Stop();

            if (_modesPageTween.isAlive)
                _modesPageTween.Stop();

            if (_pageSwitchDelay.isAlive)
                _pageSwitchDelay.Stop();
        }

        #endregion

        #region Pad focus and navigation

        private void OnSlotFocused(SaveSlotCard card)
        {
            _lastSlotFocus = card != null ? card.Button : null;
            ApplyBackNavigation();
        }

        private void OnTileFocused(GameModeTile tile)
        {
            _lastTileFocus = tile != null ? tile.Button : null;
            ApplyBackNavigation();
        }

        /// <summary>
        /// Places the opening focus once both halves are in - the popup open and the slots read -
        /// whichever arrives second. Placing it while the popup is still fading in is fine and is
        /// in fact the better moment: it is inside the modal claim, so the focus keeper keeps it,
        /// and it is there before the keeper could pick a control of its own.
        /// </summary>
        private void TryPlaceInitialFocus()
        {
            if (!_initialFocusPending || !_slotsReady || !IsShown)
                return;

            _initialFocusPending = false;

            Selectable target = InitialSlotTarget();
            _lastSlotFocus = target;
            ApplyBackNavigation();

            Focus(target);
        }

        /// <summary>
        /// After a re-read, puts the focus back on a slot if the one it was on can no longer be
        /// picked - a load that failed because the save turned out to be damaged leaves that card
        /// unclickable, and a focus left on it would be one the stick cannot move off.
        /// </summary>
        private void KeepFocusOnSomethingUsable()
        {
            if (!ActiveInputScheme.IsGamepad || EventSystem.current == null || _page != Page.Slots)
                return;

            GameObject selected = EventSystem.current.currentSelectedGameObject;
            Selectable current = selected != null ? selected.GetComponent<Selectable>() : null;

            if (current != null && current.gameObject.activeInHierarchy && current.IsInteractable())
                return;

            Focus(InitialSlotTarget());
        }

        /// <summary>
        /// Where the pad starts on the slots. A new game starts on the first empty slot, since that
        /// is the one that loses nothing, else on slot 1. Loading starts on the slot that was
        /// played last - the likeliest one to want, and the one Continue would have picked - else
        /// on the first that holds a game.
        /// </summary>
        private Selectable InitialSlotTarget()
        {
            if (ViewModel.Purpose == SaveSlotsPurpose.LoadGame)
            {
                foreach (SaveSlotCard card in slotCards)
                {
                    if (IsPickable(card) && card.IsOccupied && card.Summary.IsActive)
                        return card.Button;
                }

                foreach (SaveSlotCard card in slotCards)
                {
                    if (IsPickable(card) && card.IsOccupied)
                        return card.Button;
                }

                return null;
            }

            foreach (SaveSlotCard card in slotCards)
            {
                if (IsPickable(card) && card.IsEmpty)
                    return card.Button;
            }

            foreach (SaveSlotCard card in slotCards)
            {
                if (IsPickable(card))
                    return card.Button;
            }

            return null;
        }

        /// <summary>Classic - the game as it shipped - else whichever tile comes first.</summary>
        private Selectable InitialTileTarget()
        {
            foreach (GameModeTile tile in modeTiles)
            {
                if (tile != null && tile.Button != null && tile.gameObject.activeSelf
                    && tile.Mode == GameMode.Classic)
                    return tile.Button;
            }

            foreach (GameModeTile tile in modeTiles)
            {
                if (tile != null && tile.Button != null && tile.gameObject.activeSelf)
                    return tile.Button;
            }

            return null;
        }

        private static bool IsPickable(SaveSlotCard card) =>
            card != null && card.HasSummary && card.IsClickable;

        /// <summary>
        /// Gives the pad's focus to a control on this popup. Pad only: on a mouse nothing is meant
        /// to be selected, and a lit button the cursor is not on reads as a stuck hover.
        /// </summary>
        private void Focus(Selectable target)
        {
            if (target == null || !ActiveInputScheme.IsGamepad || EventSystem.current == null)
                return;

            if (!target.gameObject.activeInHierarchy || !target.IsInteractable())
                return;

            EventSystem.current.SetSelectedGameObject(target.gameObject);
        }

        /// <summary>
        /// Wires the slot cards to each other and to Back, and to nothing else.
        ///
        /// Only the cards that can actually be picked are in the row: on Load Game an empty slot
        /// sits between two games, and the stick should step straight over it rather than land on
        /// a card that does nothing. Unity's automatic navigation would also happily walk off the
        /// end of the row onto the menu behind the popup - see the confirmation popup for that
        /// story - so every link here is explicit, and an end of the row simply goes nowhere.
        /// </summary>
        private void ApplySlotNavigation()
        {
            var row = new List<Selectable>(slotCards.Length);

            foreach (SaveSlotCard card in slotCards)
            {
                if (card == null || card.Button == null)
                    continue;

                if (IsPickable(card))
                    row.Add(card.Button);
                else
                    card.Button.navigation = DeadEnd();
            }

            ApplyRowNavigation(row);
            ApplyBackNavigation();
        }

        private void ApplyTileNavigation()
        {
            var row = new List<Selectable>(modeTiles.Length);

            foreach (GameModeTile tile in modeTiles)
            {
                if (tile != null && tile.Button != null && tile.gameObject.activeSelf)
                    row.Add(tile.Button);
            }

            ApplyRowNavigation(row);
        }

        private void ApplyRowNavigation(List<Selectable> row)
        {
            for (int i = 0; i < row.Count; i++)
            {
                row[i].navigation = new Navigation
                {
                    mode = Navigation.Mode.Explicit,
                    selectOnLeft = i > 0 ? row[i - 1] : null,
                    selectOnRight = i < row.Count - 1 ? row[i + 1] : null,
                    selectOnUp = null,
                    selectOnDown = backButton,
                };
            }
        }

        /// <summary>
        /// Back sits under both pages, so where Up takes it depends on which page is up: back to the
        /// control the player came down from, or the page's opening control if they never were on
        /// one.
        /// </summary>
        private void ApplyBackNavigation()
        {
            if (backButton == null)
                return;

            Selectable up = _page == Page.Slots
                ? UsableOr(_lastSlotFocus, InitialSlotTarget())
                : UsableOr(_lastTileFocus, InitialTileTarget());

            backButton.navigation = new Navigation
            {
                mode = Navigation.Mode.Explicit,
                selectOnUp = up,
                selectOnDown = null,
                selectOnLeft = null,
                selectOnRight = null,
            };
        }

        private static Selectable UsableOr(Selectable preferred, Selectable fallback)
        {
            if (preferred != null && preferred.gameObject.activeSelf && preferred.interactable)
                return preferred;

            return fallback;
        }

        private static Navigation DeadEnd() => new Navigation
        {
            mode = Navigation.Mode.Explicit,
            selectOnLeft = null,
            selectOnRight = null,
            selectOnUp = null,
            selectOnDown = null,
        };

        #endregion

        #region Text

        private void RefreshTexts()
        {
            SetText(titleLabel, LocalizedText.Get(
                ViewModel.Purpose == SaveSlotsPurpose.LoadGame ? LoadGameTitle : NewGameTitle));

            SetText(slotsSubtitleLabel, LocalizedText.Get(ChooseSlotText));
            SetText(modesSubtitleLabel, LocalizedText.Get(ChooseModeText));
            SetText(backLabel, LocalizedText.Get(BackText));
        }

        private static void SetText(VText label, string text)
        {
            if (label != null)
                label.SetText(text);
        }

        private void OnSelectedLocaleChanged(Locale locale) => RefreshTexts();

        #endregion
    }
}
