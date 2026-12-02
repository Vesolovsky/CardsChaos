using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Cysharp.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.Localization;
using UnityEngine.Localization.Settings;
using UnityEngine.UI;
using Vesolovsky.Core.Audio;
using Vesolovsky.Core.Localization;
using Vesolovsky.Core.Services.Input;
using Vesolovsky.Core.Services.Settings;
using Vesolovsky.Core.UISystem;
using Vesolovsky.Core.UISystem.UIComponents;
using Zenject;

namespace Vesolovsky.Game.Views
{
    /// <summary>
    /// Authored Settings UI over two transactional drafts: regular settings and Input System
    /// binding overrides. Nothing in the running game changes until Apply is pressed.
    /// </summary>
    public class SettingsView : View<ISettingsViewModel>
    {
        private static readonly FullScreenMode[] DisplayModes =
        {
            FullScreenMode.FullScreenWindow,
            FullScreenMode.ExclusiveFullScreen,
            FullScreenMode.Windowed,
        };

        private static readonly string[] DisplayModeLabels =
        {
            "Fullscreen (Borderless)",
            "Fullscreen (Exclusive)",
            "Windowed",
        };

        private static readonly int[] FpsLimits = { -1, 30, 60, 120, 144, 165, 240 };

        [Header("Tabs")]
        [SerializeField] private SettingsTabButton generalTab;
        [SerializeField] private SettingsTabButton videoTab;
        [SerializeField] private SettingsTabButton inputTab;
        [SerializeField] private SettingsTabButton audioTab;

        [Tooltip("The pad's own tab: its bindings and the four numbers that go with them. Kept " +
                 "apart from Input because the two are separate lists over separate hardware, and " +
                 "one screen with both on it would not fit.")]
        [SerializeField] private SettingsTabButton gamepadTab;

        [Tooltip("The single ScrollRect wrapping the tab body; its Content follows the active tab.")]
        [SerializeField] private ScrollRect settingsScrollRect;

        [Header("General")]
        [SerializeField] private Slider mouseSensitivitySlider;
        [SerializeField] private VText mouseSensitivityValueText;
        [SerializeField] private Toggle invertMouseXToggle;
        [SerializeField] private VText invertMouseXValueText;
        [SerializeField] private Toggle invertMouseYToggle;
        [SerializeField] private VText invertMouseYValueText;

        [Tooltip("Turn the camera with the bare mouse instead of holding the right button. Off - " +
                 "the default - is the drag the game has always used; on, the pointer is taken " +
                 "away and a crosshair in the middle of the screen becomes the aim, the way a pad " +
                 "already plays. Sits with the mouse rows on the Input tab.")]
        [SerializeField] private Toggle mouseLookToggle;

        [SerializeField] private VText mouseLookValueText;

        [Tooltip("How many cards one notch of the wheel carries, on the pile and in the album. " +
                 "1 is a card per notch; below that a notch is only part of a card, which is what " +
                 "a free-spinning wheel or a trackpad needs.")]
        [SerializeField] private Slider wheelSensitivitySlider;
        [SerializeField] private VText wheelSensitivityValueText;
        [SerializeField] private Toggle autoSaveToggle;
        [SerializeField] private VText autoSaveValueText;
        [SerializeField] private Toggle showHintsToggle;
        [SerializeField] private VText showHintsValueText;

        [SerializeField] private Toggle translateSetNamesToggle;

        [SerializeField] private VText translateSetNamesValueText;

        [Tooltip("Optional. Says whether the save being played - the active slot's - can still " +
                 "earn the A-to-Z achievement. Shown wherever this screen is opened from, the menu " +
                 "included - the menu's save is the active slot's too, so the answer is the same " +
                 "either way. Needs room for two lines of small text: it has to explain what it " +
                 "is telling the player, not just label it.")]
        [SerializeField] private VText alphabeticalRunText;

        [Tooltip("The row the line above sits in - its own label, spacing and background. Taken " +
                 "away whole when no game has been started yet, or when the active slot's game is " +
                 "a Discovery one that cannot earn the achievement, because there is no run to " +
                 "report on and an empty row with a heading over it reads as something failing to " +
                 "load. Leave empty to hide only the text.")]
        [SerializeField] private GameObject alphabeticalRunSection;

        [Tooltip("Optional. \"Ask Mira to help find the missing cards\": gathers every card still " +
                 "lying loose in the room onto the Missing Cards Drop Spot. Its label is written " +
                 "from code in every language, so the label must NOT carry a LocalizeStringEvent - " +
                 "remove it if this button was copied from another one, or that event will " +
                 "overwrite the text.")]
        [SerializeField] private VButton missingCardsButton;

        [Tooltip("Optional. The row the button sits in. It only appears once few enough cards are " +
                 "missing for Mira to help - and never in the main menu, or in a room with no drop " +
                 "spot. Leave empty to show and hide only the button.")]
        [SerializeField] private GameObject missingCardsSection;

        [Tooltip("The interface language. Unlike every other control on this screen it takes " +
                 "effect the moment it is changed rather than waiting for Apply - see " +
                 "OnLanguageChanged for why. Its options are filled in at runtime from the " +
                 "languages the project ships, so leave the list empty in the inspector.")]
        [SerializeField] private TMP_Dropdown languageDropdown;

        [SerializeField] private VButton generalResetButton;

        [Header("Input")]
        [SerializeField] private KeyBindEntry[] keyBindEntries;

        [Header("Gamepad")]
        [Tooltip("One KeyBind row per action the pad can re-bind, same prefab as the Input tab. " +
                 "Each row's Action Name must match one of GameInputActions.GamepadRebindableActionNames.")]
        [SerializeField] private KeyBindEntry[] gamepadKeyBindEntries;

        [Tooltip("How fast the right stick turns the camera.")]
        [SerializeField] private Slider gamepadSensitivitySlider;

        [SerializeField] private Toggle invertGamepadXToggle;
        [SerializeField] private Toggle invertGamepadYToggle;

        [Tooltip("How far a stick has to leave the middle before the game listens.")]
        [SerializeField] private Slider gamepadDeadzoneSlider;

        [SerializeField] private Toggle vibrationToggle;

        [SerializeField] private VText gamepadSensitivityValueText;
        [SerializeField] private VText gamepadDeadzoneValueText;
        [SerializeField] private VText invertGamepadXValueText;
        [SerializeField] private VText invertGamepadYValueText;
        [SerializeField] private VText vibrationValueText;

        [SerializeField] private VButton gamepadResetButton;
        [SerializeField] private VButton inputResetButton;

        [Header("Video")]
        [Tooltip("Vertical field of view, in degrees.")]
        [SerializeField] private Slider fieldOfViewSlider;
        [SerializeField] private VText fieldOfViewValueText;
        [SerializeField] private GameObject qualityEntry;
        [SerializeField] private TMP_Dropdown qualityDropdown;
        [SerializeField] private TMP_Dropdown displayModeDropdown;
        [SerializeField] private GameObject resolutionEntry;
        [SerializeField] private TMP_Dropdown resolutionDropdown;
        [SerializeField] private Toggle vSyncToggle;
        [SerializeField] private VText vSyncValueText;
        [SerializeField] private GameObject fpsTargetEntry;
        [SerializeField] private TMP_Dropdown fpsLimitDropdown;
        [SerializeField] private VButton videoResetButton;

        [Header("Audio")]
        [SerializeField] private Slider masterVolumeSlider;
        [SerializeField] private VText masterVolumeValueText;
        [SerializeField] private Slider musicVolumeSlider;
        [SerializeField] private VText musicVolumeValueText;
        [SerializeField] private Slider sfxVolumeSlider;
        [SerializeField] private VText sfxVolumeValueText;
        [SerializeField] private Slider ambientVolumeSlider;
        [SerializeField] private VText ambientVolumeValueText;
        [SerializeField] private VButton audioResetButton;

        [Header("Bottom bar")]
        [SerializeField] private VButton applyButton;
        [SerializeField] private VButton closeButton;

        private readonly List<ResolutionOption> _resolutions = new List<ResolutionOption>();

        private DynamicViewsCanvas _dynamicViewsCanvas;

        // Bound in a game and in the main menu (which reads the run off the save); absent only
        // where there is no save behind this screen at all, and then there is no run to protect.
        private IAlphabeticalRunGuard _alphabeticalRun;
        private IMissingCardsHelp _missingCards;
        private IView _activePopup;
        private KeyBindEntry _pendingRebindEntry;

        // The row to hand the pad's focus back to once its rebind prompt is out of the way. Kept
        // apart from _pendingRebindEntry, which is cleared the moment a binding is settled - the
        // focus still has to go somewhere after that.
        private KeyBindEntry _rebindFocusRow;
        private bool _listenersBound;
        private bool _isClosing;
        private bool _popupFlowBusy;
        private int _popupRequestVersion;

        private InputAction _backAction;
        private InputAction _leaveAction;
        private InputAction _tabNextAction;
        private InputAction _tabPreviousAction;
        private int _activeTab;

        // Which tabs exist and where they sit on the strip; see BuildTabOrder.
        private readonly List<int> _tabOrder = new List<int>();
        private readonly List<Selectable> _tabSelectables = new List<Selectable>();
        private readonly List<TMP_Dropdown> _dropdowns = new List<TMP_Dropdown>();

        // The languages behind the language dropdown, in the order its options are listed, so a
        // chosen index maps back to a locale without matching on the displayed name.
        private readonly List<Locale> _locales = new List<Locale>();

        [Inject]
        private void InjectSettingsInput([InjectOptional] IInputActions input)
        {
            if (input == null)
                return;

            _backAction = input.Find(GameInputActions.Back);
            _leaveAction = input.Find(GameInputActions.Cancel);

            // The shoulder buttons walk the tabs. They carry a card across the hand out in the
            // room, which this screen has nothing to do with, so they are free here - and reaching
            // for a new pair of buttons when two obvious ones are idle is how a pad ends up with
            // more bindings than a player can hold in their head.
            _tabNextAction = input.Find(GameInputActions.HandStepUp);
            _tabPreviousAction = input.Find(GameInputActions.HandStepDown);
        }

        /// <summary>
        /// The pad's way around the screen: the shoulder buttons change tab, Back leaves. Both
        /// stand down while a popup is up - a rebind prompt owns the whole pad while it waits for
        /// a button, and backing out of the screen behind it would be a surprise.
        /// </summary>
        private void Update()
        {
            if (!ActiveInputScheme.IsGamepad || _isClosing)
                return;

            // Backing out of a rebind prompt, which is the one popup in this screen with no button
            // on it to press. Read ahead of the guard below precisely because that guard is what
            // stands the rest of this down while a popup is up.
            if (IsCapturing && InputRebindDraft.GamepadCancelPressedThisFrame())
            {
                CancelPendingRebind();
                return;
            }

            if (_activePopup != null || _popupFlowBusy)
                return;

            // The prompt has gone; give the row it belonged to the focus back. Without this the
            // focus keeper picks the screen up again from the top, and a player who has just
            // rebound the last row is walked all the way back down to it.
            if (_rebindFocusRow != null && !IsCapturing)
                RestoreRebindFocus();

            // An open dropdown list is a layer over this screen and gets the buttons first. Cancel
            // reaches its options through the event system on its own; this is what stops the same
            // press from also walking off the tab or closing the screen behind it.
            TMP_Dropdown expanded = ExpandedDropdown();
            if (expanded != null)
            {
                if ((_backAction != null && _backAction.WasPressedThisFrame())
                    || (_leaveAction != null && _leaveAction.WasPressedThisFrame()))
                    expanded.Hide();

                return;
            }

            if (_tabNextAction != null && _tabNextAction.WasPressedThisFrame())
            {
                StepTab(1);
                return;
            }

            if (_tabPreviousAction != null && _tabPreviousAction.WasPressedThisFrame())
            {
                StepTab(-1);
                return;
            }

            if ((_backAction != null && _backAction.WasPressedThisFrame())
                || (_leaveAction != null && _leaveAction.WasPressedThisFrame()))
                OnClose();
        }

        /// <summary>How many tabs this screen knows about, whether or not each one was authored.</summary>
        private const int TabSlots = 5;

        /// <summary>
        /// Walks to the next tab along the strip.
        ///
        /// Along the strip, not down the list of fields. The two are not the same thing and nothing
        /// keeps them in step: the fields are declared in the order the tabs were written, while the
        /// strip is in whatever order they were laid out, and moving one in the prefab does not
        /// touch the other. Stepping by field order sends the shoulder buttons jumping about the
        /// strip - and where the mismatch is at the end of it, the last tab reads as simply
        /// unreachable, which is exactly how this was reported.
        /// </summary>
        private void StepTab(int delta)
        {
            if (_tabOrder.Count == 0)
                return;

            int position = _tabOrder.IndexOf(_activeTab);
            if (position < 0)
                position = 0;

            position = (position + delta + _tabOrder.Count) % _tabOrder.Count;

            SelectTab(_tabOrder[position]);
        }

        /// <summary>
        /// The tabs that exist, in the order they sit on screen.
        ///
        /// Read off the hierarchy rather than written down here, because the hierarchy is where the
        /// answer actually lives - the strip is laid out left to right by sibling order, so that is
        /// what the player sees and what the shoulder buttons should follow. Re-ordering the tabs
        /// in the prefab, or adding one in the middle, then needs nothing here at all.
        /// </summary>
        private void BuildTabOrder()
        {
            _tabOrder.Clear();

            for (int slot = 0; slot < TabSlots; slot++)
            {
                if (TabAt(slot) != null)
                    _tabOrder.Add(slot);
            }

            _tabOrder.Sort((left, right) =>
                SiblingIndexOf(TabAt(left)).CompareTo(SiblingIndexOf(TabAt(right))));

            WarnIfTabsAreNotOneStrip();
        }

        /// <summary>
        /// Sibling order only says anything about tabs that share a parent. They do, and are meant
        /// to - the strip is one row - but if one is ever moved out into a container of its own the
        /// ordering above quietly becomes nonsense, which is the same shape of bug this ordering
        /// was written to fix. Better to say so than to reorder the strip at random.
        /// </summary>
        private void WarnIfTabsAreNotOneStrip()
        {
            Transform strip = null;

            for (int i = 0; i < _tabOrder.Count; i++)
            {
                SettingsTabButton tab = TabAt(_tabOrder[i]);
                if (tab == null)
                    continue;

                Transform parent = tab.transform.parent;

                if (strip == null)
                {
                    strip = parent;
                    continue;
                }

                if (parent == strip)
                    continue;

                Debug.LogWarning(
                    $"[{nameof(SettingsView)}] The tab buttons are not all children of one object, " +
                    "so the order the shoulder buttons walk them in may not match the order they " +
                    "appear in. Keep the strip as one row of siblings.", this);

                return;
            }
        }

        private static int SiblingIndexOf(SettingsTabButton tab) =>
            tab != null ? tab.transform.GetSiblingIndex() : int.MaxValue;

        /// <summary>
        /// Says which tabs were found, once, when the screen is built. A tab left unassigned is
        /// otherwise indistinguishable from one the shoulder buttons refuse to reach.
        /// </summary>
        private void ReportTabs()
        {
            var missing = new List<string>();

            if (generalTab == null) missing.Add("General");
            if (videoTab == null) missing.Add("Video");
            if (inputTab == null) missing.Add("Input");
            if (audioTab == null) missing.Add("Audio");
            if (gamepadTab == null) missing.Add("Gamepad");

            if (missing.Count > 0)
            {
                Debug.LogWarning(
                    $"[{nameof(SettingsView)}] These tabs have no button assigned and cannot be " +
                    $"reached at all: {string.Join(", ", missing)}.", this);
            }
        }

        private SettingsTabButton TabAt(int index)
        {
            switch (index)
            {
                case 0: return generalTab;
                case 1: return videoTab;
                case 2: return inputTab;
                case 3: return audioTab;
                case 4: return gamepadTab;
                default: return null;
            }
        }

        [Inject]
        private void InjectSettings(
            DynamicViewsCanvas dynamicViewsCanvas,
            [InjectOptional] IAlphabeticalRunGuard alphabeticalRun,
            [InjectOptional] IMissingCardsHelp missingCards)
        {
            _dynamicViewsCanvas = dynamicViewsCanvas;
            _alphabeticalRun = alphabeticalRun;
            _missingCards = missingCards;
        }

        protected override void InitialViewSetup(IViewInitData viewInitData)
        {
            base.InitialViewSetup(viewInitData);

            BuildVideoOptions();
            BindControls();
            RefreshAllControls();
            ReportTabs();
            BuildTabOrder();

            // The leftmost tab rather than the first field, for the same reason the stepping
            // follows the strip.
            SelectTab(_tabOrder.Count > 0 ? _tabOrder[0] : 0);
        }

        private void BindControls()
        {
            generalTab?.Bind(() => SelectTab(0));
            videoTab?.Bind(() => SelectTab(1));
            inputTab?.Bind(() => SelectTab(2));
            audioTab?.Bind(() => SelectTab(3));
            gamepadTab?.Bind(() => SelectTab(4));

            if (mouseSensitivitySlider != null)
            {
                mouseSensitivitySlider.minValue = GameSettingsData.MIN_MOUSE_SENSITIVITY;
                mouseSensitivitySlider.maxValue = GameSettingsData.MAX_MOUSE_SENSITIVITY;
                mouseSensitivitySlider.onValueChanged.AddListener(OnMouseSensitivityChanged);
            }

            invertMouseXToggle?.onValueChanged.AddListener(OnInvertMouseXChanged);
            invertMouseYToggle?.onValueChanged.AddListener(OnInvertMouseYChanged);
            mouseLookToggle?.onValueChanged.AddListener(OnMouseLookChanged);

            if (wheelSensitivitySlider != null)
            {
                wheelSensitivitySlider.minValue = GameSettingsData.MIN_WHEEL_SENSITIVITY;
                wheelSensitivitySlider.maxValue = GameSettingsData.MAX_WHEEL_SENSITIVITY;
                wheelSensitivitySlider.onValueChanged.AddListener(OnWheelSensitivityChanged);
            }

            if (fieldOfViewSlider != null)
            {
                fieldOfViewSlider.minValue = GameSettingsData.MIN_FIELD_OF_VIEW;
                fieldOfViewSlider.maxValue = GameSettingsData.MAX_FIELD_OF_VIEW;
                fieldOfViewSlider.wholeNumbers = true;
                fieldOfViewSlider.onValueChanged.AddListener(OnFieldOfViewChanged);
            }

            autoSaveToggle?.onValueChanged.AddListener(OnAutoSaveChanged);
            showHintsToggle?.onValueChanged.AddListener(OnShowHintsChanged);
            translateSetNamesToggle?.onValueChanged.AddListener(OnTranslateSetNamesChangedChecked);

            generalResetButton?.Bind(OnResetGeneral);
            missingCardsButton?.Bind(OnMissingCardsClicked);

            if (keyBindEntries != null)
            {
                foreach (KeyBindEntry entry in keyBindEntries)
                {
                    if (entry != null)
                        entry.Bind(OnRebindRequested, OnSingleBindResetRequested);
                }
            }

            inputResetButton?.Bind(OnResetInput);

            if (gamepadKeyBindEntries != null)
            {
                foreach (KeyBindEntry entry in gamepadKeyBindEntries)
                {
                    if (entry != null)
                        entry.Bind(OnRebindRequested, OnSingleBindResetRequested);
                }
            }

            if (gamepadSensitivitySlider != null)
            {
                gamepadSensitivitySlider.minValue = GameSettingsData.MIN_GAMEPAD_SENSITIVITY;
                gamepadSensitivitySlider.maxValue = GameSettingsData.MAX_GAMEPAD_SENSITIVITY;
                gamepadSensitivitySlider.onValueChanged.AddListener(OnGamepadSensitivityChanged);
            }

            if (gamepadDeadzoneSlider != null)
            {
                gamepadDeadzoneSlider.minValue = GameSettingsData.MIN_GAMEPAD_DEADZONE;
                gamepadDeadzoneSlider.maxValue = GameSettingsData.MAX_GAMEPAD_DEADZONE;
                gamepadDeadzoneSlider.onValueChanged.AddListener(OnGamepadDeadzoneChanged);
            }

            invertGamepadXToggle?.onValueChanged.AddListener(OnInvertGamepadXChanged);
            invertGamepadYToggle?.onValueChanged.AddListener(OnInvertGamepadYChanged);
            vibrationToggle?.onValueChanged.AddListener(OnVibrationChanged);
            gamepadResetButton?.Bind(OnResetGamepad);

            qualityDropdown?.onValueChanged.AddListener(OnQualityChanged);
            displayModeDropdown?.onValueChanged.AddListener(OnDisplayModeChanged);
            resolutionDropdown?.onValueChanged.AddListener(OnResolutionChanged);
            vSyncToggle?.onValueChanged.AddListener(OnVSyncChanged);
            fpsLimitDropdown?.onValueChanged.AddListener(OnFpsLimitChanged);
            languageDropdown?.onValueChanged.AddListener(OnLanguageChanged);

            // Everything a LocalizeStringEvent drives refreshes itself when the language changes.
            // Everything this view writes by hand does not: the On/Off beside a toggle, and the
            // option lists of the quality, display-mode and FPS dropdowns, are all built in code
            // and would sit in the old language until the screen was closed and reopened. Which is
            // exactly what was happening.
            LocalizationSettings.SelectedLocaleChanged += OnSelectedLocaleChanged;
            videoResetButton?.Bind(OnResetVideo);

            PrepareVolumeSlider(masterVolumeSlider, OnMasterVolumeChanged);
            PrepareVolumeSlider(musicVolumeSlider, OnMusicVolumeChanged);
            PrepareVolumeSlider(sfxVolumeSlider, OnSfxVolumeChanged);
            PrepareVolumeSlider(ambientVolumeSlider, OnAmbientVolumeChanged);
            audioResetButton?.Bind(OnResetAudio);

            applyButton?.Bind(OnApply);
            closeButton?.Bind(OnClose);

            // Sliders and dropdowns are plain Unity controls with no sound of their own; give them
            // the same hover/click feedback VButton has built in. The buttons above already carry it.
            // Sliders hover off the handle only, so sweeping the cursor along the track stays quiet;
            // dropdowns sound off the whole control.
            AddSliderAudio(mouseSensitivitySlider);
            AddSliderAudio(wheelSensitivitySlider);
            AddSliderAudio(fieldOfViewSlider);
            AddSliderAudio(masterVolumeSlider);
            AddSliderAudio(musicVolumeSlider);
            AddSliderAudio(sfxVolumeSlider);
            AddSliderAudio(ambientVolumeSlider);
            AddControlAudio(qualityDropdown);
            AddControlAudio(displayModeDropdown);
            AddControlAudio(resolutionDropdown);
            AddControlAudio(fpsLimitDropdown);
            AddControlAudio(languageDropdown);

            AddGamepadNavigation(qualityDropdown);
            AddGamepadNavigation(displayModeDropdown);
            AddGamepadNavigation(resolutionDropdown);
            AddGamepadNavigation(fpsLimitDropdown);
            AddGamepadNavigation(languageDropdown);

            if (ViewModel.InputDraft != null)
                ViewModel.InputDraft.BindingChanged += OnDraftBindingChanged;

            if (ViewModel.GamepadDraft != null)
                ViewModel.GamepadDraft.BindingChanged += OnGamepadDraftBindingChanged;

            _listenersBound = true;
        }

        /// <summary>
        /// Attaches the shared pointer hover/click sound to a control at runtime, so the settings
        /// prefab does not have to carry the component on every slider and dropdown by hand.
        /// </summary>
        /// <summary>Hover + click sound on the whole control - fine for compact controls like dropdowns.</summary>
        /// <summary>
        /// Lets a pad reach inside an open dropdown. TextMeshPro links the options to each other but
        /// never selects one, because a mouse selects them by passing over them - see
        /// <see cref="DropdownGamepadNavigation"/>. Attached here rather than on the prefab so the
        /// four dropdowns cannot be left half-wired.
        /// </summary>
        private void AddGamepadNavigation(TMP_Dropdown dropdown)
        {
            if (dropdown == null)
                return;

            _dropdowns.Add(dropdown);

            if (dropdown.GetComponent<DropdownGamepadNavigation>() == null)
                dropdown.gameObject.AddComponent<DropdownGamepadNavigation>();
        }

        /// <summary>
        /// The dropdown whose list is open, if one is. While a list is up it owns the whole pad:
        /// the buttons that would change tab or leave the screen have to back out of the list
        /// first, the way clicking off an open list does nothing but close it.
        /// </summary>
        private TMP_Dropdown ExpandedDropdown()
        {
            for (int i = 0; i < _dropdowns.Count; i++)
            {
                if (_dropdowns[i] != null && _dropdowns[i].IsExpanded)
                    return _dropdowns[i];
            }

            return null;
        }

        private void AddControlAudio(Component control)
        {
            if (control == null)
                return;

            control.gameObject.AddComponent<PointerHoverAudio>().Initialize(AudioService);
            control.gameObject.AddComponent<PointerClickAudio>().Initialize(AudioService);
        }

        /// <summary>
        /// Sounds a slider without the whole track answering the cursor: the hover lives on the
        /// grabbable handle alone, while the click sits on the slider root - next to the Slider
        /// itself, where both pointer-down handlers run - rather than on the handle, where it would
        /// swallow the press the Slider needs to start a drag.
        /// </summary>
        private void AddSliderAudio(Slider slider)
        {
            if (slider == null)
                return;

            RectTransform handle = slider.handleRect;
            if (handle != null)
            {
                // The handle must be a raycast target to receive the hover; a handle you can grab
                // normally already is, but assert it so the hover cannot silently miss.
                if (handle.TryGetComponent(out Graphic handleGraphic))
                    handleGraphic.raycastTarget = true;

                handle.gameObject.AddComponent<PointerHoverAudio>().Initialize(AudioService);
            }

            slider.gameObject.AddComponent<PointerClickAudio>().Initialize(AudioService);
        }

        private static void PrepareVolumeSlider(Slider slider, UnityEngine.Events.UnityAction<float> listener)
        {
            if (slider == null)
                return;

            slider.minValue = 0f;
            slider.maxValue = 1f;
            slider.wholeNumbers = false;
            slider.onValueChanged.AddListener(listener);
        }

        /// <summary>
        /// Wires the pad's way around this screen by hand, rather than letting Unity work it out.
        ///
        /// Automatic navigation picks whatever is nearest in the direction pushed, which on a screen
        /// laid out like this one means the stick wanders sideways onto the tab strip, skips rows
        /// whose controls happen to sit at different widths, and can never reach Apply at all
        /// because it is outside the scrolling list. Written out, the screen reads as one column:
        /// down the settings of the open tab, off the end of them onto Apply, across to Close.
        ///
        /// Rebuilt on every tab change because each tab has its own rows, and they only exist while
        /// their tab is the one switched on.
        /// </summary>
        private void BuildTabNavigation(SettingsTabButton tab)
        {
            // The tabs belong to the shoulder buttons. Left out of the stick's reach entirely, so
            // there is no way to steer onto them and get stranded off the list.
            SetNavigationNone(generalTab?.Button);
            SetNavigationNone(videoTab?.Button);
            SetNavigationNone(inputTab?.Button);
            SetNavigationNone(audioTab?.Button);
            SetNavigationNone(gamepadTab?.Button);

            // The scrollbar and its two arrows are a mouse affordance. On a pad the list scrolls
            // itself to follow the focus and the right stick moves it freely, so they are nothing
            // the stick should ever be able to land on - and they sit outside the tab, where the
            // column written below could never reach them anyway.
            ExcludeFromNavigation(settingsScrollRect != null
                ? settingsScrollRect.verticalScrollbar
                : null);

            _tabSelectables.Clear();

            if (tab != null && tab.ContentRect != null)
            {
                tab.ContentRect.GetComponentsInChildren(false, _tabSelectables);

                // A keybinding row carries its rebind button and its reset button side by side, and
                // both belong in the walk - but so does everything else, in the order the screen is
                // authored in, which is the order the player reads it.
                for (int i = _tabSelectables.Count - 1; i >= 0; i--)
                {
                    Selectable candidate = _tabSelectables[i];
                    if (candidate == null || !candidate.IsActive() || !candidate.IsInteractable())
                        _tabSelectables.RemoveAt(i);
                }
            }

            for (int i = 0; i < _tabSelectables.Count; i++)
            {
                Selectable current = _tabSelectables[i];

                // Sideways within a row: two controls that sit on the same line are reachable from
                // each other, and everything else is a single column.
                Selectable left = null;
                Selectable right = null;

                if (i > 0 && SameRow(_tabSelectables[i - 1], current))
                    left = _tabSelectables[i - 1];

                if (i < _tabSelectables.Count - 1 && SameRow(current, _tabSelectables[i + 1]))
                    right = _tabSelectables[i + 1];

                Selectable up = FindNeighbour(i, -1);
                Selectable down = FindNeighbour(i, 1) ?? applyButton;

                Apply(current, up, down, left, right);
            }

            Selectable last = _tabSelectables.Count > 0
                ? _tabSelectables[_tabSelectables.Count - 1]
                : null;

            // Apply and Close sit under the list rather than in it, so they are the one place the
            // column forks: down off the last row lands on Apply, right crosses to Close, and up
            // from either goes back to where the player came from.
            Apply(applyButton, last, null, null, closeButton);
            Apply(closeButton, last, null, applyButton, null);
        }

        /// <summary>
        /// Whether two controls sit on the same line of the screen, which is what decides if left
        /// and right should reach between them. Measured against the taller of the two, so a small
        /// reset button beside a wide row still counts as being on it.
        /// </summary>
        private static bool SameRow(Selectable a, Selectable b)
        {
            if (a == null || b == null)
                return false;

            var rectA = a.transform as RectTransform;
            var rectB = b.transform as RectTransform;
            if (rectA == null || rectB == null)
                return false;

            float tolerance = Mathf.Max(rectA.rect.height, rectB.rect.height) * 0.5f;

            return Mathf.Abs(rectA.position.y - rectB.position.y) <= tolerance;
        }

        /// <summary>
        /// The next control up or down the column from <paramref name="index"/>, skipping over
        /// anything that shares its row - those are reached sideways, not vertically.
        /// </summary>
        private Selectable FindNeighbour(int index, int step)
        {
            Selectable from = _tabSelectables[index];

            for (int i = index + step; i >= 0 && i < _tabSelectables.Count; i += step)
            {
                if (!SameRow(from, _tabSelectables[i]))
                    return _tabSelectables[i];
            }

            return null;
        }

        private static void Apply(
            Selectable target, Selectable up, Selectable down, Selectable left, Selectable right)
        {
            if (target == null)
                return;

            target.navigation = new Navigation
            {
                mode = Navigation.Mode.Explicit,
                selectOnUp = up,
                selectOnDown = down,
                selectOnLeft = left,
                selectOnRight = right,
            };
        }

        private static void SetNavigationNone(Selectable target)
        {
            if (target == null)
                return;

            target.navigation = new Navigation { mode = Navigation.Mode.None };
        }

        /// <summary>Takes a control and everything under it out of the stick's reach.</summary>
        private static void ExcludeFromNavigation(Component root)
        {
            if (root == null)
                return;

            Selectable[] selectables = root.GetComponentsInChildren<Selectable>(true);

            for (int i = 0; i < selectables.Length; i++)
                SetNavigationNone(selectables[i]);
        }

        /// <summary>
        /// Puts the focus on the first row of the tab that has just opened. A tab change on a pad is
        /// a move to a different screenful, and leaving the focus wherever it happened to be - or
        /// nowhere - would make the player hunt for it every time they pressed a shoulder button.
        /// </summary>
        private void FocusFirstOfTab()
        {
            if (!ActiveInputScheme.IsGamepad || EventSystem.current == null)
                return;

            Selectable first = _tabSelectables.Count > 0 ? _tabSelectables[0] : applyButton;

            EventSystem.current.SetSelectedGameObject(first != null ? first.gameObject : null);
        }

        private void SelectTab(int index)
        {
            _activeTab = index;

            generalTab?.SetSelected(index == 0);
            videoTab?.SetSelected(index == 1);
            inputTab?.SetSelected(index == 2);
            audioTab?.SetSelected(index == 3);
            gamepadTab?.SetSelected(index == 4);

            // All tabs share one ScrollRect and viewport; SetSelected only toggles which group is
            // visible, so the ScrollRect's Content must be pointed at that group too - otherwise the
            // scrollbar keeps sizing itself against whichever group it was authored with.
            SettingsTabButton activeTab = TabAt(index);

            if (activeTab != null && activeTab.ContentRect == null)
            {
                Debug.LogError(
                    $"[{nameof(SettingsView)}] Tab {index} has no content group assigned, so " +
                    "switching to it shows nothing. Assign its Content on the SettingsTabButton.",
                    this);
            }

            BindScrollContentToActiveTab(activeTab);

            // After the groups have been switched over, so the rows being wired are the ones now
            // on screen, and after the layout rebuild inside BindScrollContentToActiveTab, so the
            // positions the row test reads are the ones the player will see.
            BuildTabNavigation(activeTab);
            FocusFirstOfTab();
        }

        private void BindScrollContentToActiveTab(SettingsTabButton tab)
        {
            if (settingsScrollRect == null || tab == null)
                return;

            RectTransform content = tab.ContentRect;
            if (content == null)
                return;

            settingsScrollRect.content = content;

            // Rebuild first so the new group's height is current when the ScrollRect sizes the
            // handle, then start at the top instead of inheriting the previous tab's scroll offset.
            Canvas.ForceUpdateCanvases();
            settingsScrollRect.verticalNormalizedPosition = 1f;
        }

        #region General

        private void OnMouseSensitivityChanged(float value)
        {
            ViewModel.Draft.MouseSensitivity = Mathf.Clamp(
                value,
                GameSettingsData.MIN_MOUSE_SENSITIVITY,
                GameSettingsData.MAX_MOUSE_SENSITIVITY);
            RefreshSensitivityText();
        }

        private void OnInvertMouseXChanged(bool value)
        {
            ViewModel.Draft.InvertMouseX = value;
            SetToggleText(invertMouseXValueText, value);
        }

        private void OnInvertMouseYChanged(bool value)
        {
            ViewModel.Draft.InvertMouseY = value;
            SetToggleText(invertMouseYValueText, value);
        }

        private void OnMouseLookChanged(bool value)
        {
            ViewModel.Draft.MouseLook = value;
            SetToggleText(mouseLookValueText, value);
        }

        private void OnWheelSensitivityChanged(float value)
        {
            ViewModel.Draft.WheelSensitivity = Mathf.Clamp(
                value,
                GameSettingsData.MIN_WHEEL_SENSITIVITY,
                GameSettingsData.MAX_WHEEL_SENSITIVITY);
            RefreshWheelSensitivityText();
        }

        private void OnAutoSaveChanged(bool value)
        {
            ViewModel.Draft.AutoSave = value;
            SetToggleText(autoSaveValueText, value);
        }

        private void OnShowHintsChanged(bool value)
        {
            ViewModel.Draft.ShowHints = value;
            SetToggleText(showHintsValueText, value);
        }

        private void OnTranslateSetNamesChanged(bool value)
        {
            ViewModel.Draft.TranslateCardSetNames = value;
            SetToggleText(translateSetNamesValueText, value);
        }

        private void OnResetGeneral()
        {
            ViewModel.ResetGeneral();
            RefreshGeneralControls();
        }

        private void RefreshGeneralControls()
        {
            GameSettingsData draft = ViewModel.Draft;

            mouseSensitivitySlider?.SetValueWithoutNotify(draft.MouseSensitivity);
            invertMouseXToggle?.SetIsOnWithoutNotify(draft.InvertMouseX);
            invertMouseYToggle?.SetIsOnWithoutNotify(draft.InvertMouseY);
            mouseLookToggle?.SetIsOnWithoutNotify(draft.MouseLook);
            wheelSensitivitySlider?.SetValueWithoutNotify(draft.WheelSensitivity);
            autoSaveToggle?.SetIsOnWithoutNotify(draft.AutoSave);
            showHintsToggle?.SetIsOnWithoutNotify(draft.ShowHints);
            translateSetNamesToggle?.SetIsOnWithoutNotify(draft.TranslateCardSetNames);

            RefreshSensitivityText();
            RefreshWheelSensitivityText();
            SetToggleText(invertMouseXValueText, draft.InvertMouseX);
            SetToggleText(invertMouseYValueText, draft.InvertMouseY);
            SetToggleText(mouseLookValueText, draft.MouseLook);
            SetToggleText(autoSaveValueText, draft.AutoSave);
            SetToggleText(showHintsValueText, draft.ShowHints);
            SetToggleText(translateSetNamesValueText, draft.TranslateCardSetNames);
            RefreshAlphabeticalRunLine();
            RefreshLanguageDropdown();
        }

        #region Language

        /// <summary>
        /// Fills the language list from the locales the project ships and selects the one in use.
        ///
        /// The options are built here rather than authored in the prefab so that adding a language
        /// is adding a locale asset and nothing else - an authored list would have to be kept in
        /// step by hand, and the failure when it drifts is a dropdown that offers a language the
        /// game cannot load.
        ///
        /// Each language is named in its own words - 日本語, not "Japanese" - because the player
        /// most in need of this control is the one who cannot read the current language.
        /// </summary>
        private void RefreshLanguageDropdown()
        {
            if (languageDropdown == null) return;

            _locales.Clear();
            _locales.AddRange(LocalizationSettings.AvailableLocales.Locales);

            var names = new List<string>(_locales.Count);
            int selected = 0;

            for (int i = 0; i < _locales.Count; i++)
            {
                Locale locale = _locales[i];
                names.Add(NativeName(locale));

                if (locale == LocalizationSettings.SelectedLocale)
                    selected = i;
            }

            languageDropdown.ClearOptions();
            languageDropdown.AddOptions(names);
            languageDropdown.SetValueWithoutNotify(selected);
            languageDropdown.RefreshShownValue();
        }

        /// <summary>
        /// The language's name in its own script, falling back to the locale's own name.
        ///
        /// Capitalised for the list even where the language would not capitalise it in running
        /// text - Polish writes "polski" in a sentence, but a picker sitting next to "English"
        /// reading "polski" looks like an oversight rather than orthography. Scripts without case,
        /// which is both of the CJK ones, are unaffected.
        /// </summary>
        private static string NativeName(Locale locale)
        {
            string native = locale.Identifier.CultureInfo?.NativeName;
            string name = string.IsNullOrWhiteSpace(native) ? locale.LocaleName : native;

            if (string.IsNullOrEmpty(name)) return name;

            return char.ToUpper(name[0], CultureInfo.InvariantCulture) + name[1..];
        }

        /// <summary>
        /// Switches language immediately, rather than putting it in the draft the Apply button
        /// commits.
        ///
        /// Everything else on this screen is drafted because it lives in <c>GameSettingsData</c>,
        /// which the view model owns. The locale does not: it belongs to Unity's localization
        /// settings, and it is saved by the PlayerPrefLocaleSelector in the startup chain, which
        /// writes the choice the moment the locale changes. Drafting it would mean holding the same
        /// value in two places and deciding which of them is true - so it is not drafted, and
        /// assigning the locale is the whole of the work, persistence included.
        ///
        /// The visible consequence is that language does not wait for Apply and is not undone by
        /// leaving the screen. For a control whose whole point is that the player can read the
        /// screen again, seeing it change at once is the better behaviour anyway.
        /// </summary>
        private void OnLanguageChanged(int index)
        {
            if (index < 0 || index >= _locales.Count) return;

            Locale target = _locales[index];
            if (target == null || target == LocalizationSettings.SelectedLocale) return;

            // While set names are translated the album is listed alphabetically in the player's
            // language, so changing language reorders it - and a run that has already filed sets
            // in one order may not be a legal beginning of another. Asked before the switch, not
            // after, because afterwards there is nothing left to ask about.
            if (WouldCostTheRun(_alphabeticalRun?.SurvivesLanguage(target.Identifier.Code)))
            {
                ConfirmReorder(
                    () => LocalizationSettings.SelectedLocale = target,
                    RefreshLanguageDropdown,
                    _alphabeticalRun.OtherSavesSurviveLanguage(target.Identifier.Code)).Forget();

                return;
            }

            LocalizationSettings.SelectedLocale = target;
        }

        private void OnTranslateSetNamesChangedChecked(bool value)
        {
            if (WouldCostTheRun(_alphabeticalRun?.SurvivesTranslateNames(value)))
            {
                ConfirmReorder(
                    () => OnTranslateSetNamesChanged(value),
                    () => translateSetNamesToggle?.SetIsOnWithoutNotify(!value),
                    _alphabeticalRun.OtherSavesSurviveTranslateNames(value)).Forget();

                return;
            }

            OnTranslateSetNamesChanged(value);
        }

        /// <summary>
        /// Whether a reorder is about to cost the player something worth stopping for: there is a
        /// run still going with cards already in it - in the game being played or in another save
        /// slot - and the new order would not accept them. A null answer means nobody is tracking a
        /// run - no save behind this screen - which is never a reason to interrupt.
        ///
        /// Asked the same way whatever the active slot holds - a Discovery game included. That game
        /// has no run of its own and the guard never counts it, but the language is global: the
        /// switch reorders the album of every other slot too, and a Classic game in one of them
        /// can lose its run to it. The warning then says "some of your saves", which is the truth
        /// for a player whose open game could not have lost anything. Only the A-to-Z line is
        /// hidden for a Discovery game (<see cref="RefreshAlphabeticalRunLine"/>), because that
        /// line is about the open game alone.
        /// </summary>
        private bool WouldCostTheRun(bool? survives) =>
            _alphabeticalRun != null
            && _alphabeticalRun.IsWorthProtecting
            && survives == false;

        /// <summary>
        /// Asks before reordering the album under a run in progress. Confirming makes the change
        /// and gives up the achievement for every save it costs - the run is broken by whoever
        /// notices the order moved, not here (the game being played at once, any other slot when
        /// it is next loaded), so this only has to make the change. Declining puts the control
        /// back where it was, since neither the dropdown nor the toggle has been told to wait.
        ///
        /// The wording depends on whose run it is. While only the game being played would lose
        /// its run the warning says "this save", as it always has; as soon as another slot's would,
        /// it says "some of your saves" - which covers this one too, and does not leave a player
        /// with one game open wondering why it talks about others they cannot see.
        /// </summary>
        private async UniTask ConfirmReorder(Action proceed, Action revert, bool otherSavesSurvive)
        {
            string body = otherSavesSurvive
                ? LocalizedText.Get(
                    "The album lists its sets alphabetically in the language you are reading. " +
                    "Changing this reorders them, and the cards you have already filed would no " +
                    "longer be in order - so this save could no longer earn the A-to-Z " +
                    "achievement. Change it anyway?")
                : LocalizedText.Get(
                    "The album lists its sets alphabetically in the language you are reading. " +
                    "Changing this reorders them, and the cards already filed in some of your " +
                    "saves would no longer be in order - so those saves could no longer earn the " +
                    "A-to-Z achievement. Change it anyway?");

            await ShowPopup(
                LocalizedText.Get("Alphabetical run at risk"),
                body,
                ConfirmationPopupButtons.ConfirmAndDecline,
                confirmAction: () =>
                {
                    _activePopup = null; // The popup unloads itself after this callback.
                    proceed?.Invoke();

                    // The run has just been given up - by whoever noticed the order move, inside
                    // proceed. Re-read the line now rather than leaving it saying "still possible"
                    // until the screen is closed and opened again.
                    RefreshAlphabeticalRunLine();
                },
                declineAction: () =>
                {
                    _activePopup = null;
                    revert?.Invoke();
                });
        }

        /// <summary>
        /// Tells the player where this save stands on the A-to-Z achievement, because nothing else
        /// does and the answer is a latch they cannot see: one card filed out of turn, at any point
        /// in the run, and it is gone for that save. Worth saying plainly on the screen that can
        /// cost it.
        ///
        /// Hidden outside a game, and for a Discovery game, where there is no run to report on.
        /// </summary>
        private void RefreshAlphabeticalRunLine()
        {
            // About the active slot's save only - the one being played, or the one Continue would
            // load - and the menu holds that same save, so the answer is the same whether this
            // screen was opened from the room or from the menu. A save nobody has played yet has
            // nothing to say, and neither has a Discovery game, which cannot earn the achievement
            // at all - and then the whole row goes, heading and all.
            bool hasRun = _alphabeticalRun != null
                          && _alphabeticalRun.IsGameStarted
                          && _alphabeticalRun.IsApplicable;

            if (alphabeticalRunSection != null)
                alphabeticalRunSection.SetActive(hasRun);
            else
                alphabeticalRunText?.gameObject.SetActive(hasRun);

            if (!hasRun || alphabeticalRunText == null)
                return;

            alphabeticalRunText.SetText(LocalizedText.Get(_alphabeticalRun.IsIntact
                ? "A to Z: still possible in this save - every card so far went in alphabetical order."
                : "A to Z: no longer possible in this save - a card went in out of alphabetical order."));
        }

        /// <summary>
        /// The "ask Mira" row. It only appears once few enough cards are missing for the cards
        /// still lying around to be the lost ones - before that it is nothing the player needs, and
        /// in the menu or a room with no drop spot it is nothing they could use at all.
        /// </summary>
        private void RefreshMissingCardsRow()
        {
            bool show = _missingCards != null && _missingCards.CanHelp;

            if (missingCardsSection != null)
                missingCardsSection.SetActive(show);
            else
                missingCardsButton?.gameObject.SetActive(show);

            if (!show || missingCardsButton == null)
                return;

            missingCardsButton.SetText(LocalizedText.Get("Ask Mira to help find the missing cards"));
            missingCardsButton.interactable = true;
        }

        private void OnMissingCardsClicked()
        {
            if (_missingCards == null || !_missingCards.CanHelp || _activePopup != null || _isClosing)
                return;

            AskMiraForHelp().Forget();
        }

        /// <summary>
        /// Asks first, because the cards move for good, then gathers them and says how it went.
        /// The answer waits for the question to leave the screen, so the two popups never stand on
        /// top of each other.
        /// </summary>
        private async UniTask AskMiraForHelp()
        {
            if (!TryBeginPopupFlow())
                return;

            int? gathered = null;
            IView question;

            try
            {
                question = await ShowPopup(
                    LocalizedText.Get("Ask Mira for help?"),
                    LocalizedText.Get(
                        "Mira will gather every card still lying loose in the room and leave them " +
                        "on the coffee table next to the TV. Cards in your hand, in the album and in " +
                        "the duplicates box stay where they are."),
                    ConfirmationPopupButtons.ConfirmAndDecline,
                    confirmAction: () =>
                    {
                        _activePopup = null; // The popup unloads itself after this callback.

                        try
                        {
                            gathered = _missingCards?.GatherLooseCards() ?? 0;
                        }
                        catch (Exception exception)
                        {
                            // Reported rather than left to escape into the popup's button handler;
                            // with no count to report, no answer is shown either.
                            Debug.LogException(exception, this);
                        }
                    },
                    declineAction: () => _activePopup = null);
            }
            finally
            {
                _popupFlowBusy = false;
            }

            if (question == null)
                return;

            bool cancelled = await UniTask
                .WaitUntil(() => _isClosing || !IsStillLoaded(question),
                    cancellationToken: destroyCancellationToken)
                .SuppressCancellationThrow();

            if (cancelled || _isClosing || gathered == null)
                return;

            await ShowPopup(
                LocalizedText.Get("Mira searched the room"),
                gathered.Value > 0
                    ? LocalizedText.Format(
                        "Mira left the cards she found on the coffee table next to the TV. Cards found: {0}",
                        gathered.Value)
                    : LocalizedText.Get(
                        "Mira found no cards lying around the room. If your collection is still " +
                        "incomplete, check the cards in your hand and look for gray cards in the " +
                        "album - those are in the wrong place."),
                ConfirmationPopupButtons.Confirm,
                confirmAction: () => _activePopup = null);
        }

        private bool IsStillLoaded(IView view)
        {
            if (view is UnityEngine.Object unityObject && unityObject == null)
                return false;

            IReadOnlyList<IView> loaded = SceneViewsService.LoadedViews;
            for (int i = 0; i < loaded.Count; i++)
            {
                if (ReferenceEquals(loaded[i], view))
                    return true;
            }

            return false;
        }

        /// <summary>
        /// Rebuilds everything this screen writes in code, in the new language.
        ///
        /// The option lists have to be rebuilt, not just re-read: their text is baked into the
        /// dropdown when the options are added, so translating them means adding them again.
        /// Rebuilding clears the selection, which is why the refresh that restores it follows -
        /// the same order the screen is built in.
        /// </summary>
        private void OnSelectedLocaleChanged(Locale locale)
        {
            BuildVideoOptions();
            RefreshAllControls();
        }

        #endregion

        private void RefreshSensitivityText()
        {
            mouseSensitivityValueText?.SetText(
                ViewModel.Draft.MouseSensitivity.ToString("F2", CultureInfo.InvariantCulture));
        }

        private void RefreshWheelSensitivityText()
        {
            wheelSensitivityValueText?.SetText(
                ViewModel.Draft.WheelSensitivity.ToString("F2", CultureInfo.InvariantCulture));
        }

        #endregion

        #region Input

        /// <summary>
        /// Which set of bindings a row edits. The two tabs are two separate lists over two separate
        /// kinds of hardware - a key taken on one says nothing about a button taken on the other -
        /// so every rebind, conflict check and reset has to be asked of the right one.
        /// </summary>
        private InputRebindDraft DraftFor(KeyBindEntry entry)
        {
            return IsGamepadRow(entry) ? ViewModel.GamepadDraft : ViewModel.InputDraft;
        }

        private bool IsGamepadRow(KeyBindEntry entry)
        {
            if (entry == null || gamepadKeyBindEntries == null)
                return false;

            for (int i = 0; i < gamepadKeyBindEntries.Length; i++)
            {
                if (gamepadKeyBindEntries[i] == entry)
                    return true;
            }

            return false;
        }

        private void OnRebindRequested(KeyBindEntry entry)
        {
            if (entry == null || DraftFor(entry) == null || _isClosing)
                return;

            OpenRebindPrompt(entry).Forget();
        }

        private async UniTask OpenRebindPrompt(KeyBindEntry entry)
        {
            if (!TryBeginPopupFlow())
                return;

            try
            {
                _pendingRebindEntry = entry;
                _rebindFocusRow = entry;
                await CloseActivePopup(immediately: true);

                if (_isClosing || this == null)
                    return;

                bool gamepadRow = IsGamepadRow(entry);

                IView popup = await ShowPopup(
                    LocalizedText.Format("Rebind {0}", entry.DisplayName),
                    gamepadRow
                        ? LocalizedText.Format(
                            "Press any button to rebind {0}. Press {1} to cancel.",
                            entry.DisplayName,
                            GamepadGlyphs.Format(InputRebindDraft.GamepadCancelPath))
                        : LocalizedText.Format(
                            "Press any key to rebind {0}. Press Escape to cancel.",
                            entry.DisplayName),
                    ConfirmationPopupButtons.None);

                if (popup == null)
                    return;

                // VButton invokes on pointer-up, but waiting one player-loop iteration also protects
                // keyboard-triggered UI clicks from becoming the candidate themselves.
                await UniTask.Yield();

                if (_isClosing || this == null || _pendingRebindEntry != entry)
                    return;

                DraftFor(entry).BeginCapture(
                    entry.ActionName,
                    path => OnRebindCandidate(entry, path).Forget(),
                    OnRebindCanceled,
                    error => OnRebindFailed(error).Forget());
            }
            finally
            {
                _popupFlowBusy = false;
            }
        }

        private async UniTask OnRebindCandidate(KeyBindEntry entry, string candidatePath)
        {
            if (_isClosing || DraftFor(entry) == null)
                return;

            if (!TryBeginPopupFlow())
                return;

            try
            {
                RebindConflictInfo conflict = DraftFor(entry).FindConflict(entry.ActionName, candidatePath);
                if (!conflict.HasConflict)
                {
                    DraftFor(entry).CommitCandidate(entry.ActionName, candidatePath);
                    _pendingRebindEntry = null;
                    await CloseActivePopup();
                    return;
                }

                await CloseActivePopup();
                await ShowConflictPopup(entry, conflict, resumeCaptureOnCancel: true);
            }
            finally
            {
                _popupFlowBusy = false;
            }
        }

        /// <summary>
        /// Puts the focus back on the row whose prompt has just closed, and forgets it either way -
        /// a row that has gone, or a screen the player is no longer driving with a pad, is not
        /// something to keep trying at.
        /// </summary>
        private void RestoreRebindFocus()
        {
            KeyBindEntry row = _rebindFocusRow;
            _rebindFocusRow = null;

            if (EventSystem.current == null || row == null)
                return;

            Selectable target = row.FocusTarget;
            if (target == null || !target.gameObject.activeInHierarchy || !target.IsInteractable())
                return;

            EventSystem.current.SetSelectedGameObject(target.gameObject);
        }

        /// <summary>Whether either draft is currently waiting for a button.</summary>
        private bool IsCapturing =>
            ViewModel != null
            && ((ViewModel.InputDraft != null && ViewModel.InputDraft.IsCapturing)
                || (ViewModel.GamepadDraft != null && ViewModel.GamepadDraft.IsCapturing));

        /// <summary>
        /// Drops whatever capture is running and takes the prompt down with it. Cancelling a draft
        /// normally arrives back here through <see cref="OnRebindCanceled"/>; the popup is closed
        /// again afterwards regardless, so this also gets the player out of a prompt whose capture
        /// has already ended without anyone hearing about it.
        /// </summary>
        private void CancelPendingRebind()
        {
            _pendingRebindEntry = null;

            if (ViewModel?.InputDraft != null && ViewModel.InputDraft.IsCapturing)
                ViewModel.InputDraft.CancelCapture();

            if (ViewModel?.GamepadDraft != null && ViewModel.GamepadDraft.IsCapturing)
                ViewModel.GamepadDraft.CancelCapture();

            CloseActivePopup().Forget();
        }

        private void OnRebindCanceled()
        {
            if (_isClosing)
                return;

            _pendingRebindEntry = null;
            CloseActivePopup().Forget();
        }

        private async UniTask OnRebindFailed(string error)
        {
            if (!string.IsNullOrWhiteSpace(error))
                Debug.LogWarning($"[{nameof(SettingsView)}] Rebinding failed: {error}", this);

            _pendingRebindEntry = null;
            await CloseActivePopup();
        }

        private void OnSingleBindResetRequested(KeyBindEntry entry)
        {
            if (entry == null || DraftFor(entry) == null || _isClosing)
                return;

            RebindConflictInfo conflict = DraftFor(entry).Reset(entry.ActionName);
            if (conflict.HasConflict)
                ShowResetConflict(entry, conflict).Forget();
        }

        private async UniTask ShowResetConflict(KeyBindEntry entry, RebindConflictInfo conflict)
        {
            if (!TryBeginPopupFlow())
                return;

            try
            {
                await CloseActivePopup(immediately: true);
                await ShowConflictPopup(entry, conflict, resumeCaptureOnCancel: false);
            }
            finally
            {
                _popupFlowBusy = false;
            }
        }

        /// <summary>
        /// Spells an action's name out as words - "AlbumCategoryPrevious" reads as "Album category
        /// previous". The last resort for naming a control that has no row of its own, and the only
        /// text here that is not translated: everything the player reads in the ordinary course of
        /// things comes from a row's own label.
        /// </summary>
        private static string Humanize(string actionName)
        {
            if (string.IsNullOrEmpty(actionName))
                return string.Empty;

            var words = new StringBuilder(actionName.Length + 8);

            for (int i = 0; i < actionName.Length; i++)
            {
                char character = actionName[i];

                if (i == 0)
                {
                    words.Append(char.ToUpperInvariant(character));
                    continue;
                }

                // A capital starts a new word, except inside a run of them - so "UiScroll" does not
                // come apart into "U i scroll".
                if (char.IsUpper(character) && !char.IsUpper(actionName[i - 1]))
                {
                    words.Append(' ');
                    words.Append(char.ToLowerInvariant(character));
                    continue;
                }

                words.Append(character);
            }

            return words.ToString();
        }

        private async UniTask ShowConflictPopup(
            KeyBindEntry entry,
            RebindConflictInfo conflict,
            bool resumeCaptureOnCancel)
        {
            // Looked up on the tab the clash is on. The two lists name the same actions but are
            // separate rows with separate labels, and asking the keyboard list about a pad conflict
            // simply misses - which showed the player the raw action name instead of its label.
            KeyBindEntry conflicting = IsGamepadRow(entry)
                ? FindGamepadEntry(conflict.ConflictingActionName)
                : FindInputEntry(conflict.ConflictingActionName);

            // A clash can also be with a control that has no row at all - one the player may not
            // re-bind, and so has nothing to show them. There is no label to borrow in that case,
            // so the action's own name is spelled out as words rather than handed over as the
            // identifier it is written as in the project.
            string conflictingName = conflicting?.DisplayName
                                     ?? Humanize(conflict.ConflictingActionName);

            await ShowPopup(
                LocalizedText.Get("Binding conflict"),
                LocalizedText.Format(
                    "{0} is already assigned to {1}. Are you sure you want to override it?",
                    conflict.CandidateDisplay,
                    conflictingName),
                ConfirmationPopupButtons.ConfirmAndDecline,
                confirmAction: () =>
                {
                    _activePopup = null; // The popup unloads itself after this callback.
                    DraftFor(entry).CommitCandidate(entry.ActionName, conflict.CandidatePath);
                    _pendingRebindEntry = null;
                },
                declineAction: () =>
                {
                    _activePopup = null; // The popup unloads itself after this callback.
                    if (resumeCaptureOnCancel)
                        ResumeRebindAfterConflict(entry).Forget();
                    else
                        _pendingRebindEntry = null;
                });
        }

        private async UniTask ResumeRebindAfterConflict(KeyBindEntry entry)
        {
            // Let the conflict popup process its own Unload before placing the waiting popup under
            // the same DynamicViewsCanvas.
            await UniTask.Yield();
            if (!_isClosing && this != null)
                await OpenRebindPrompt(entry);
        }

        private void OnResetInput()
        {
            ViewModel.ResetInput();
            RefreshInputControls();

            // The mouse rows sit on this tab now, and they are drawn by the General refresh
            // because that is where their fields have always been declared.
            RefreshGeneralControls();
        }

        private void OnGamepadSensitivityChanged(float value)
        {
            ViewModel.Draft.GamepadSensitivity = Mathf.Clamp(
                value,
                GameSettingsData.MIN_GAMEPAD_SENSITIVITY,
                GameSettingsData.MAX_GAMEPAD_SENSITIVITY);

            RefreshGamepadValueTexts();
        }

        private void OnGamepadDeadzoneChanged(float value)
        {
            ViewModel.Draft.GamepadDeadzone = Mathf.Clamp(
                value,
                GameSettingsData.MIN_GAMEPAD_DEADZONE,
                GameSettingsData.MAX_GAMEPAD_DEADZONE);

            RefreshGamepadValueTexts();
        }

        private void OnInvertGamepadXChanged(bool value)
        {
            ViewModel.Draft.InvertGamepadX = value;
            SetToggleText(invertGamepadXValueText, value);
        }

        private void OnInvertGamepadYChanged(bool value)
        {
            ViewModel.Draft.InvertGamepadY = value;
            SetToggleText(invertGamepadYValueText, value);
        }

        private void OnVibrationChanged(bool value)
        {
            ViewModel.Draft.Vibration = value;
            SetToggleText(vibrationValueText, value);
        }

        /// <summary>
        /// The numbers beside the two pad sliders. Both are fractions the player never sees in
        /// their own units, so they read as percentages - which is what "half sensitivity" and "a
        /// dead zone of an eighth" actually mean to someone setting them.
        /// </summary>
        private void RefreshGamepadValueTexts()
        {
            GameSettingsData draft = ViewModel.Draft;

            gamepadSensitivityValueText?.SetText(
                Mathf.RoundToInt(draft.GamepadSensitivity * 100f) + "%");

            gamepadDeadzoneValueText?.SetText(
                Mathf.RoundToInt(draft.GamepadDeadzone * 100f) + "%");
        }

        private void OnResetGamepad()
        {
            ViewModel.ResetGamepad();
            RefreshGamepadControls();
        }

        /// <summary>
        /// Writes the pad tab back from the draft: its four numbers and every one of its bindings.
        /// The same shape as RefreshInputControls, over the other list.
        /// </summary>
        private void RefreshGamepadControls()
        {
            GameSettingsData draft = ViewModel.Draft;

            SetSliderWithoutNotify(gamepadSensitivitySlider, draft.GamepadSensitivity);
            SetSliderWithoutNotify(gamepadDeadzoneSlider, draft.GamepadDeadzone);
            SetToggleWithoutNotify(invertGamepadXToggle, draft.InvertGamepadX);
            SetToggleWithoutNotify(invertGamepadYToggle, draft.InvertGamepadY);
            SetToggleWithoutNotify(vibrationToggle, draft.Vibration);

            RefreshGamepadValueTexts();
            SetToggleText(invertGamepadXValueText, draft.InvertGamepadX);
            SetToggleText(invertGamepadYValueText, draft.InvertGamepadY);
            SetToggleText(vibrationValueText, draft.Vibration);

            if (gamepadKeyBindEntries == null || ViewModel.GamepadDraft == null)
                return;

            foreach (KeyBindEntry entry in gamepadKeyBindEntries)
                RefreshBindingRow(entry, ViewModel.GamepadDraft, InputScheme.Gamepad);
        }

        /// <summary>
        /// Writes one row's control into it. An editable row reads the draft it is being edited
        /// through, so it shows what the player has chosen but not yet applied; an info row reads
        /// the live binding instead, because there is no draft for a control that cannot be
        /// changed - and falls back to its authored words for a control that is not an action at
        /// all, like walking or the mouse wheel.
        /// </summary>
        private void RefreshBindingRow(
            KeyBindEntry entry, InputRebindDraft draft, InputScheme scheme)
        {
            if (entry == null)
                return;

            if (entry.IsInfoOnly)
            {
                entry.SetBindingText(InfoRowDisplay(entry, scheme));
                return;
            }

            if (draft == null || string.IsNullOrWhiteSpace(entry.ActionName))
                return;

            try
            {
                entry.SetBindingText(draft.GetDisplay(entry.ActionName));
            }
            catch (ArgumentException exception)
            {
                Debug.LogError($"[{nameof(SettingsView)}] {exception.Message}", entry);
                entry.SetBindingText("-");
            }
        }

        private string InfoRowDisplay(KeyBindEntry entry, InputScheme scheme)
        {
            if (!string.IsNullOrWhiteSpace(entry.ActionName))
            {
                string bound = ViewModel.GetBindingDisplay(entry.ActionName, scheme);
                if (!string.IsNullOrEmpty(bound))
                    return bound;
            }

            // Either the row names no action, or it names one this device does not bind - the pad
            // has no Escape and the keyboard no Start. Its own words are the answer then, in the
            // player's language: an info row's text is authored in English on the prefab and looked
            // up by that English, the same as every other line written from code.
            return LocalizedText.Get(entry.InfoText);
        }

        private static void SetSliderWithoutNotify(Slider slider, float value)
        {
            if (slider != null)
                slider.SetValueWithoutNotify(Mathf.Clamp(value, slider.minValue, slider.maxValue));
        }

        private static void SetToggleWithoutNotify(Toggle toggle, bool value)
        {
            if (toggle != null)
                toggle.SetIsOnWithoutNotify(value);
        }

        private void OnDraftBindingChanged(string actionName)
        {
            KeyBindEntry entry = FindInputEntry(actionName);

            // An info row can name the same action as an editable one somewhere else; a draft it
            // is not part of has nothing to say about it.
            if (entry != null && !entry.IsInfoOnly)
                entry.SetBindingText(ViewModel.InputDraft.GetDisplay(actionName));
        }

        private void OnGamepadDraftBindingChanged(string actionName)
        {
            KeyBindEntry entry = FindGamepadEntry(actionName);
            if (entry != null && !entry.IsInfoOnly)
                entry.SetBindingText(ViewModel.GamepadDraft.GetDisplay(actionName));
        }

        private KeyBindEntry FindGamepadEntry(string actionName)
        {
            if (gamepadKeyBindEntries == null)
                return null;

            foreach (KeyBindEntry entry in gamepadKeyBindEntries)
            {
                if (entry != null && entry.ActionName == actionName)
                    return entry;
            }

            return null;
        }

        private void RefreshInputControls()
        {
            if (keyBindEntries == null)
                return;

            foreach (KeyBindEntry entry in keyBindEntries)
                RefreshBindingRow(entry, ViewModel.InputDraft, InputScheme.KeyboardMouse);
        }

        private KeyBindEntry FindInputEntry(string actionName)
        {
            if (keyBindEntries == null)
                return null;

            foreach (KeyBindEntry entry in keyBindEntries)
            {
                if (entry != null && string.Equals(
                        entry.ActionName,
                        actionName,
                        StringComparison.Ordinal))
                    return entry;
            }

            return null;
        }

        #endregion

        #region Video

        private void BuildVideoOptions()
        {
            if (qualityDropdown != null)
            {
                qualityDropdown.ClearOptions();
                qualityDropdown.AddOptions(Localized(QualitySettings.names));
            }

            if (displayModeDropdown != null)
            {
                displayModeDropdown.ClearOptions();
                displayModeDropdown.AddOptions(Localized(DisplayModeLabels));
            }

            BuildResolutionOptions();

            if (fpsLimitDropdown != null)
            {
                var labels = new List<string>(FpsLimits.Length);
                foreach (int limit in FpsLimits)
                    labels.Add(limit < 0 ? LocalizedText.Get("Unlimited") : limit.ToString());

                fpsLimitDropdown.ClearOptions();
                fpsLimitDropdown.AddOptions(labels);
            }
        }

        private void BuildResolutionOptions()
        {
            _resolutions.Clear();
            var seen = new HashSet<string>();

            Resolution[] available = Screen.resolutions;
            if (available != null)
            {
                foreach (Resolution resolution in available)
                {
                    int refreshRate = Mathf.Max(1,
                        Mathf.RoundToInt((float)resolution.refreshRateRatio.value));
                    string key = $"{resolution.width}x{resolution.height}@{refreshRate}";
                    if (seen.Add(key))
                        _resolutions.Add(new ResolutionOption(
                            resolution.width,
                            resolution.height,
                            refreshRate));
                }
            }

            if (_resolutions.Count == 0)
            {
                Resolution current = Screen.currentResolution;
                _resolutions.Add(new ResolutionOption(
                    Mathf.Max(1, current.width),
                    Mathf.Max(1, current.height),
                    Mathf.Max(1, Mathf.RoundToInt((float)current.refreshRateRatio.value))));
            }

            _resolutions.Sort(ResolutionOption.Compare);

            if (resolutionDropdown != null)
            {
                var labels = new List<string>(_resolutions.Count);
                foreach (ResolutionOption option in _resolutions)
                    labels.Add(option.Label);

                resolutionDropdown.ClearOptions();
                resolutionDropdown.AddOptions(labels);
            }
        }

        private void OnFieldOfViewChanged(float value)
        {
            ViewModel.Draft.FieldOfView = Mathf.Clamp(
                value,
                GameSettingsData.MIN_FIELD_OF_VIEW,
                GameSettingsData.MAX_FIELD_OF_VIEW);
            RefreshFieldOfViewText();
        }

        private void RefreshFieldOfViewText()
        {
            fieldOfViewValueText?.SetText(
                Mathf.RoundToInt(ViewModel.Draft.FieldOfView).ToString(CultureInfo.InvariantCulture));
        }

        private void OnQualityChanged(int index)
        {
            AudioService.Play(AudioSFXKey.ButtonClick);

            if (QualitySettings.names.Length == 0)
                return;

            ViewModel.Draft.QualityLevel = Mathf.Clamp(index, 0, QualitySettings.names.Length - 1);
        }

        private void OnDisplayModeChanged(int index)
        {
            AudioService.Play(AudioSFXKey.ButtonClick);

            if (index < 0 || index >= DisplayModes.Length)
                return;

            ViewModel.Draft.FullScreenMode = DisplayModes[index];

            if (ViewModel.Draft.FullScreenMode == FullScreenMode.FullScreenWindow)
            {
                GameSettingsData defaults = GameSettingsData.CreateDefaults();
                ViewModel.Draft.ResolutionWidth = defaults.ResolutionWidth;
                ViewModel.Draft.ResolutionHeight = defaults.ResolutionHeight;
                ViewModel.Draft.RefreshRate = defaults.RefreshRate;
            }

            RefreshVideoAvailability();
            RefreshResolutionSelection();
        }

        private void OnResolutionChanged(int index)
        {
            AudioService.Play(AudioSFXKey.ButtonClick);

            if (index < 0 || index >= _resolutions.Count)
                return;

            ResolutionOption resolution = _resolutions[index];
            ViewModel.Draft.ResolutionWidth = resolution.Width;
            ViewModel.Draft.ResolutionHeight = resolution.Height;
            ViewModel.Draft.RefreshRate = resolution.RefreshRate;
        }

        private void OnVSyncChanged(bool enabled)
        {
            ViewModel.Draft.VSync = enabled;
            SetToggleText(vSyncValueText, enabled);
            RefreshVideoAvailability();
        }

        private void OnFpsLimitChanged(int index)
        {
            AudioService.Play(AudioSFXKey.ButtonClick);

            if (index >= 0 && index < FpsLimits.Length)
                ViewModel.Draft.FpsLimit = FpsLimits[index];
        }

        private void OnResetVideo()
        {
            ViewModel.ResetVideo();
            RefreshVideoControls();
        }

        private void RefreshVideoControls()
        {
            GameSettingsData draft = ViewModel.Draft;

            fieldOfViewSlider?.SetValueWithoutNotify(draft.FieldOfView);
            RefreshFieldOfViewText();

            qualityDropdown?.SetValueWithoutNotify(Mathf.Clamp(
                draft.QualityLevel,
                0,
                Mathf.Max(0, QualitySettings.names.Length - 1)));
            displayModeDropdown?.SetValueWithoutNotify(IndexOfDisplayMode(draft.FullScreenMode));
            RefreshResolutionSelection();
            vSyncToggle?.SetIsOnWithoutNotify(draft.VSync);
            SetToggleText(vSyncValueText, draft.VSync);
            fpsLimitDropdown?.SetValueWithoutNotify(IndexOfFpsLimit(draft.FpsLimit));

            RefreshVideoAvailability();
        }

        private void RefreshResolutionSelection()
        {
            GameSettingsData draft = ViewModel.Draft;
            int index = 0;

            for (int i = 0; i < _resolutions.Count; i++)
            {
                ResolutionOption option = _resolutions[i];
                if (option.Width == draft.ResolutionWidth &&
                    option.Height == draft.ResolutionHeight &&
                    option.RefreshRate == draft.RefreshRate)
                {
                    index = i;
                    break;
                }
            }

            resolutionDropdown?.SetValueWithoutNotify(index);
        }

        private void RefreshVideoAvailability()
        {
            if (qualityEntry != null)
                qualityEntry.SetActive(QualitySettings.names.Length > 1);

            if (resolutionEntry != null)
            {
                bool resolutionCanBeChanged =
                    ViewModel.Draft.FullScreenMode != FullScreenMode.FullScreenWindow &&
                    _resolutions.Count > 0;
                resolutionEntry.SetActive(resolutionCanBeChanged);
            }

            if (fpsTargetEntry != null)
                fpsTargetEntry.SetActive(!ViewModel.Draft.VSync);
        }

        private static int IndexOfDisplayMode(FullScreenMode mode)
        {
            for (int i = 0; i < DisplayModes.Length; i++)
            {
                if (DisplayModes[i] == mode)
                    return i;
            }

            return 0;
        }

        private static int IndexOfFpsLimit(int limit)
        {
            for (int i = 0; i < FpsLimits.Length; i++)
            {
                if (FpsLimits[i] == limit)
                    return i;
            }

            return 0;
        }

        #endregion

        #region Audio

        private void OnMasterVolumeChanged(float value)
        {
            ViewModel.Draft.MasterVolume = Mathf.Clamp01(value);
            SetVolumeText(masterVolumeValueText, ViewModel.Draft.MasterVolume);
        }

        private void OnMusicVolumeChanged(float value)
        {
            ViewModel.Draft.MusicVolume = Mathf.Clamp01(value);
            SetVolumeText(musicVolumeValueText, ViewModel.Draft.MusicVolume);
        }

        private void OnSfxVolumeChanged(float value)
        {
            ViewModel.Draft.SfxVolume = Mathf.Clamp01(value);
            SetVolumeText(sfxVolumeValueText, ViewModel.Draft.SfxVolume);
        }

        private void OnAmbientVolumeChanged(float value)
        {
            ViewModel.Draft.AmbientVolume = Mathf.Clamp01(value);
            SetVolumeText(ambientVolumeValueText, ViewModel.Draft.AmbientVolume);
        }

        private void OnResetAudio()
        {
            ViewModel.ResetAudio();
            RefreshAudioControls();
        }

        private void RefreshAudioControls()
        {
            GameSettingsData draft = ViewModel.Draft;

            masterVolumeSlider?.SetValueWithoutNotify(draft.MasterVolume);
            musicVolumeSlider?.SetValueWithoutNotify(draft.MusicVolume);
            sfxVolumeSlider?.SetValueWithoutNotify(draft.SfxVolume);
            ambientVolumeSlider?.SetValueWithoutNotify(draft.AmbientVolume);

            SetVolumeText(masterVolumeValueText, draft.MasterVolume);
            SetVolumeText(musicVolumeValueText, draft.MusicVolume);
            SetVolumeText(sfxVolumeValueText, draft.SfxVolume);
            SetVolumeText(ambientVolumeValueText, draft.AmbientVolume);
        }

        private static void SetVolumeText(VText text, float normalizedValue)
        {
            text?.SetText($"{Mathf.RoundToInt(Mathf.Clamp01(normalizedValue) * 100f)}%");
        }

        #endregion

        private void OnApply()
        {
            ViewModel.Apply();

            // Apply can sanitize monitor-specific values. Re-read the accepted snapshot so the UI
            // always shows precisely what the runtime stored.
            BuildResolutionOptions();
            RefreshAllControls();

            ShowAppliedConfirmation().Forget();
        }

        private async UniTask ShowAppliedConfirmation()
        {
            await ShowPopup(
                LocalizedText.Get("Settings saved"),
                LocalizedText.Get("Your changes have been applied and saved."),
                ConfirmationPopupButtons.Confirm,
                confirmAction: () => _activePopup = null); // The popup unloads itself after this.
        }

        private void OnClose()
        {
            if (_isClosing)
                return;

            // Closing with pending edits would silently drop them, so make the player confirm first.
            if (ViewModel.HasUnsavedChanges)
            {
                ConfirmDiscardAndClose().Forget();
                return;
            }

            CloseImmediately();
        }

        private async UniTask ConfirmDiscardAndClose()
        {
            await ShowPopup(
                LocalizedText.Get("Unsaved changes"),
                LocalizedText.Get("You have unsaved changes. Are you sure you want to leave without saving them?"),
                ConfirmationPopupButtons.ConfirmAndDecline,
                confirmAction: () =>
                {
                    _activePopup = null; // The popup unloads itself after this callback.
                    CloseImmediately();
                },
                declineAction: () => _activePopup = null); // Stay in settings; only the popup closes.
        }

        private void CloseImmediately()
        {
            if (_isClosing)
                return;

            _isClosing = true;
            _popupRequestVersion++;

            if (ViewModel.InputDraft != null && ViewModel.InputDraft.IsCapturing)
                ViewModel.InputDraft.CancelCapture();

            if (ViewModel.GamepadDraft != null && ViewModel.GamepadDraft.IsCapturing)
                ViewModel.GamepadDraft.CancelCapture();

            CloseActivePopup(immediately: true).Forget();
            Unload().Forget();
        }

        private void RefreshAllControls()
        {
            RefreshGeneralControls();
            RefreshAlphabeticalRunLine();
            RefreshMissingCardsRow();
            RefreshInputControls();
            RefreshVideoControls();
            RefreshAudioControls();
            RefreshGamepadControls();
        }

        private static void SetToggleText(VText text, bool enabled)
        {
            text?.SetText(LocalizedText.Get(enabled ? "On" : "Off"));
        }

        /// <summary>
        /// A dropdown's options, translated.
        ///
        /// These lists are built in code rather than authored on a label, so no localize component
        /// can reach them - the quality names come from the project's quality settings and the rest
        /// are string arrays up at the top of this file. Each one goes through the table by its
        /// English text like every other authored string, and any without an entry stay as they are.
        /// </summary>
        private static List<string> Localized(IReadOnlyList<string> options)
        {
            var localized = new List<string>(options.Count);

            foreach (string option in options)
                localized.Add(LocalizedText.Get(option));

            return localized;
        }

        private async UniTask<IView> ShowPopup(
            string title,
            string description,
            ConfirmationPopupButtons buttons,
            Action confirmAction = null,
            Action declineAction = null)
        {
            if (_dynamicViewsCanvas == null || _isClosing)
                return null;

            int requestVersion = ++_popupRequestVersion;

            var previouslyLoaded = new HashSet<IView>(SceneViewsService.LoadedViews);
            var definition = new ConfirmationPopupViewDefinition
            {
                ViewModelInitData = new ConfirmationPopupViewModelInitData(
                    title,
                    description,
                    buttons,
                    confirmAction,
                    declineAction)
            };

            await SceneViewsService.AddView(
                definition,
                _dynamicViewsCanvas.transform,
                throughQueue: false);

            IReadOnlyList<IView> loadedViews = SceneViewsService.LoadedViews;
            IView createdPopup = null;
            for (int i = loadedViews.Count - 1; i >= 0; i--)
            {
                IView view = loadedViews[i];
                if (view is ConfirmationPopupView && !previouslyLoaded.Contains(view))
                {
                    createdPopup = view;
                    break;
                }
            }

            if (createdPopup == null)
            {
                Debug.LogError($"[{nameof(SettingsView)}] Confirmation popup was not registered.", this);
                return null;
            }

            if (_isClosing || this == null || requestVersion != _popupRequestVersion)
            {
                await createdPopup.Unload(immediately: true);
                return null;
            }

            _activePopup = createdPopup;
            return createdPopup;
        }

        private bool TryBeginPopupFlow()
        {
            if (_popupFlowBusy || _isClosing)
                return false;

            _popupFlowBusy = true;
            return true;
        }

        private async UniTask CloseActivePopup(bool immediately = false)
        {
            IView popup = _activePopup;
            _activePopup = null;

            if (popup == null)
                return;

            if (popup is UnityEngine.Object unityObject && unityObject == null)
                return;

            await popup.Unload(immediately);
        }

        protected override void OnDestroy()
        {
            _isClosing = true;

            if (ViewModel?.InputDraft != null)
            {
                ViewModel.InputDraft.BindingChanged -= OnDraftBindingChanged;
                if (ViewModel.InputDraft.IsCapturing)
                    ViewModel.InputDraft.CancelCapture();
            }

            if (ViewModel.GamepadDraft != null)
            {
                ViewModel.GamepadDraft.BindingChanged -= OnGamepadDraftBindingChanged;
                if (ViewModel.GamepadDraft.IsCapturing)
                    ViewModel.GamepadDraft.CancelCapture();
            }

            if (_listenersBound)
            {
                mouseSensitivitySlider?.onValueChanged.RemoveListener(OnMouseSensitivityChanged);
                invertMouseXToggle?.onValueChanged.RemoveListener(OnInvertMouseXChanged);
                invertMouseYToggle?.onValueChanged.RemoveListener(OnInvertMouseYChanged);
                mouseLookToggle?.onValueChanged.RemoveListener(OnMouseLookChanged);
                wheelSensitivitySlider?.onValueChanged.RemoveListener(OnWheelSensitivityChanged);
                fieldOfViewSlider?.onValueChanged.RemoveListener(OnFieldOfViewChanged);
                autoSaveToggle?.onValueChanged.RemoveListener(OnAutoSaveChanged);
                showHintsToggle?.onValueChanged.RemoveListener(OnShowHintsChanged);
                translateSetNamesToggle?.onValueChanged.RemoveListener(OnTranslateSetNamesChangedChecked);
                qualityDropdown?.onValueChanged.RemoveListener(OnQualityChanged);
                displayModeDropdown?.onValueChanged.RemoveListener(OnDisplayModeChanged);
                resolutionDropdown?.onValueChanged.RemoveListener(OnResolutionChanged);
                vSyncToggle?.onValueChanged.RemoveListener(OnVSyncChanged);
                fpsLimitDropdown?.onValueChanged.RemoveListener(OnFpsLimitChanged);
                languageDropdown?.onValueChanged.RemoveListener(OnLanguageChanged);
                LocalizationSettings.SelectedLocaleChanged -= OnSelectedLocaleChanged;
                masterVolumeSlider?.onValueChanged.RemoveListener(OnMasterVolumeChanged);
                musicVolumeSlider?.onValueChanged.RemoveListener(OnMusicVolumeChanged);
                sfxVolumeSlider?.onValueChanged.RemoveListener(OnSfxVolumeChanged);
                ambientVolumeSlider?.onValueChanged.RemoveListener(OnAmbientVolumeChanged);
            }

            if (_activePopup != null)
                _activePopup.Unload(immediately: true).Forget();

            base.OnDestroy();
        }

        private readonly struct ResolutionOption
        {
            public int Width { get; }
            public int Height { get; }
            public int RefreshRate { get; }
            public string Label => $"{Width} x {Height} @ {RefreshRate} Hz";

            public ResolutionOption(int width, int height, int refreshRate)
            {
                Width = width;
                Height = height;
                RefreshRate = refreshRate;
            }

            public static int Compare(ResolutionOption left, ResolutionOption right)
            {
                int width = left.Width.CompareTo(right.Width);
                if (width != 0)
                    return width;

                int height = left.Height.CompareTo(right.Height);
                return height != 0 ? height : left.RefreshRate.CompareTo(right.RefreshRate);
            }
        }
    }
}
