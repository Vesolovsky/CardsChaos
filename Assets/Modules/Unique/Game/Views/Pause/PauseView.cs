using UnityEngine.Localization;
using UnityEngine.Localization.Settings;
using Vesolovsky.Core.Localization;
using System;
using Cysharp.Threading.Tasks;
using RoboRyanTron.SceneReference;
using UnityEngine;
using UnityEngine.InputSystem;
using Vesolovsky.Core.Audio;
using Vesolovsky.Core.Services;
using Vesolovsky.Core.Services.Input;
using Vesolovsky.Core.Services.Save;
using Vesolovsky.Core.Services.Settings;
using Vesolovsky.Core.UISystem;
using Vesolovsky.Core.UISystem.UIComponents;
using Vesolovsky.Game.Services.Pause;
using Vesolovsky.Game.Services.Skills;
using Vesolovsky.Game.Services.Stats;
using Zenject;

namespace Vesolovsky.Game.Views
{
    /// <summary>
    /// The pause menu. Its contents are wired elsewhere; this half is how Escape brings it up and
    /// takes it away, and what pausing does to the rest of the game.
    ///
    /// Escape is shared. While the player is inside something that owns it - a card close-up, the
    /// album, the upgrades screen - Escape backs out of that, and only once none of them holds the
    /// room does Escape mean "pause". The world-interaction lock is that "something owns the room"
    /// signal, so the pause comes up only while it is free; and it is read a frame in arrears as
    /// well, so the very Escape that closes a section can never also raise the pause behind it.
    ///
    /// While it is up it takes the room itself - freezing the camera and the card table and shutting
    /// the album and upgrades screen out - silences the skills, and stops the clock so cooldowns
    /// hold exactly where they were.
    /// </summary>
    public class PauseView : View<IPauseViewModel>
    {
        [Tooltip("Closes the pause menu. Escape does the same thing.")]
        [SerializeField] private VButton resumeButton;

        [Tooltip("Spawns SettingsView on the DynamicViewsCanvas.")]
        [SerializeField] private VButton settingsButton;

        [Tooltip("Visible only while the applied Auto Save setting is Off.")]
        [SerializeField] private VButton saveButton;

        [Tooltip("The sentence under the pause-menu buttons describing the applied save mode.")]
        [SerializeField] private VText autoSaveStatusText;

        [Tooltip("Reads \"Collection progress: X / Y\" - cards correctly filed over the whole deck. " +
                 "Filled in each time the menu opens from the saved collection snapshot.")]
        [SerializeField] private VText collectionProgressText;

        [Tooltip("Reads \"Playtime: HH:MM:SS\" for this save - the same figure, written the same " +
                 "way, as the one the closing spread shows when the game is finished. Refreshed " +
                 "each time the menu opens; the clock does not run while it is up.")]
        [SerializeField] private VText playtimeText;

        [Tooltip("Saves the room, hands it back, and returns to the main menu scene. With auto-save " +
                 "off it asks first whether to save.")]
        [SerializeField] private VButton mainMenuButton;

        [Tooltip("The scene the Main Menu button leads to. Must be in Build Settings.")]
        [SerializeField] private SceneReference mainMenuScene;

        [Tooltip("Saves fully, then quits the game. With auto-save off it asks first whether to save.")]
        [SerializeField] private VButton quitButton;

        private IWorldInteractionLock _worldLock;
        private ISkillGate _skillGate;
        private IPauseState _pauseState;
        private ISaveCoordinator _saveCoordinator;
        private IGameSettingsService _gameSettings;
        private DynamicViewsCanvas _dynamicViewsCanvas;
        private IPlayerStats _playerStats;
        private ISceneTransition _sceneTransition;
        private InputAction _cancelAction;
        private InputAction _backAction;
        private InputAction _leaveAction;

        private IDisposable _worldHandle;
        private bool _isOpen;
        private bool _isOpeningSettings;
        private bool _isSaving;
        private bool _isAskingToSave;

        // Set once the player has answered the "save before quitting?" question, so the quit it
        // starts is let through rather than stopped to ask again.
        private bool _quitConfirmed;

        // A leave question is being put up. Only guards the building of it - see ConfirmLeave.
        private bool _isConfirmingLeave;

        // The titles of the two leave questions, shared by the "leave?" popup and the save question
        // that replaces it while auto-save is off. English, looked up in the string table on use.
        private const string MainMenuQuestion = "Return to main menu?";
        private const string QuitQuestion = "Quit the game?";

        // Set the moment the player commits to leaving for the menu, and only cleared if that
        // turns out to be impossible. Escape stands down while it is set: the room is on its way
        // out and there is nothing left here to pause.
        private bool _isLeaving;

        // The room was free on the previous frame. Required as well as "free now" so a section that
        // releases the room on this very Escape does not hand the same press straight to the pause.
        private bool _worldFreeLastFrame = true;

        [Inject]
        private void InjectPause(
            IWorldInteractionLock worldLock,
            [InjectOptional] ISkillGate skillGate,
            [InjectOptional] IPauseState pauseState,
            [InjectOptional] ISaveCoordinator saveCoordinator,
            [InjectOptional] IGameSettingsService gameSettings,
            [InjectOptional] DynamicViewsCanvas dynamicViewsCanvas,
            [InjectOptional] IPlayerStats playerStats,
            [InjectOptional] ISceneTransition sceneTransition,
            [InjectOptional] IInputActions input = null)
        {
            _worldLock = worldLock;
            _skillGate = skillGate;
            _pauseState = pauseState;
            _saveCoordinator = saveCoordinator;
            _gameSettings = gameSettings;
            _dynamicViewsCanvas = dynamicViewsCanvas;
            _playerStats = playerStats;
            _sceneTransition = sceneTransition;
            // Pause rather than Cancel: on a pad the two are different buttons, and only Start
            // raises the menu. Back is left to mean "out of whatever I am inside".
            _cancelAction = input?.Find(GameInputActions.Pause);
            _backAction = input?.Find(GameInputActions.Back);
            _leaveAction = input?.Find(GameInputActions.Cancel);
        }

        protected override void InitialViewSetup(IViewInitData viewInitData)
        {
            base.InitialViewSetup(viewInitData);

            if (resumeButton != null)
                resumeButton.Bind(Close);

            settingsButton?.Bind(() => OpenSettings().Forget());
            saveButton?.Bind(() => SaveProgress().Forget());

            // Both of these end the session, and both sit a few pixels from Resume. A slipped
            // click should not be able to take the room away, so each asks first.
            mainMenuButton?.Bind(() => RequestLeave(
                MainMenuQuestion,
                "Your progress will be saved before you leave.",
                () => OpenMainMenu().Forget()));

            quitButton?.Bind(() => RequestLeave(
                QuitQuestion,
                "Your progress will be saved before the game closes.",
                QuitGame));

            // Covers the window's close button and Alt+F4 as well as the Quit button: with
            // auto-save off the player is asked before anything is written or thrown away.
            Application.wantsToQuit += OnWantsToQuit;

            if (_gameSettings != null)
                _gameSettings.Applied += OnSettingsApplied;

            RefreshSaveUi(StatusLineAutoSave());

            // GameplayScene currently has one persistent pause view, so it is also the natural
            // scene-level place to start the configured gameplay music state.
            AudioService.SetState(AudioStateKey.Music_Level);
        }

        private void Update()
        {
            // The room is on its way out; there is nothing here left to pause or resume.
            if (_isLeaving)
                return;

            bool worldFree = _worldLock == null || !_worldLock.IsLocked;

            // Two ways out, neither of which is a way in. B is the album out in the room and Back
            // means "out of whatever I am inside" - pressing either of them out there must not
            // raise the pause menu, which is Start's job and only Start's.
            bool backPressed = _isOpen
                               && ActiveInputScheme.IsGamepad
                               && ((_backAction != null && _backAction.WasPressedThisFrame())
                                   || (_leaveAction != null && _leaveAction.WasPressedThisFrame()));

            if (backPressed && !HasSettingsOverlay())
            {
                Close();
                _worldFreeLastFrame = worldFree;
                return;
            }

            if (CancelPressed())
            {
                // Settings and its rebinding popup own Escape while they are on top of Pause.
                // In particular, canceling a rebind must not also close the pause menu behind it.
                if (HasSettingsOverlay())
                {
                    _worldFreeLastFrame = worldFree;
                    return;
                }

                if (_isOpen)
                    Close();
                else if (worldFree && _worldFreeLastFrame)
                    Open();
            }

            _worldFreeLastFrame = worldFree;
        }

        /// <summary>
        /// Escape on the keyboard, Start on a pad. On the keyboard the key is shared with backing
        /// out of a panel, which is why the room-is-free checks around the call site exist; on a pad
        /// it is not shared at all, and Start means only this.
        ///
        /// The bare Escape read is kept as a fallback rather than dropped: this view is the player's
        /// only way to save and leave, and a scene that somehow came up without the input asset must
        /// not strand them in a room they cannot pause.
        /// </summary>
        private bool CancelPressed()
        {
            if (_cancelAction != null)
                return _cancelAction.WasPressedThisFrame();

            Keyboard keyboard = Keyboard.current;
            return keyboard != null && keyboard.escapeKey.wasPressedThisFrame;
        }

        /// <summary>Brings the pause menu up and pauses the game behind it.</summary>
        public void Open()
        {
            if (_isOpen)
                return;

            _isOpen = true;

            // Take the room the way the album and upgrades screen do, so the camera, the cards and
            // both of those panels fall quiet behind the menu. The gate silences even the skills
            // that ignore the room lock, and the pause state stops the clock.
            _worldHandle = _worldLock?.Acquire(this);

            if (_skillGate != null)
                _skillGate.Blocked = true;

            if (_pauseState != null)
                _pauseState.IsPaused = true;

            // The collection snapshot is kept in step with the album while the room is loaded, so
            // by the time the menu can come up it is current; reading it on open is enough. The
            // playtime clock stops while the game is paused, so the same is true of that.
            RefreshCollectionProgress();
            RefreshPlaytime();

            // Written again on every open, like the two lines above, so it is in the current
            // language whatever changed it while the menu was closed.
            RefreshSaveUi(StatusLineAutoSave());

            // These lines and the autosave line under the buttons are written in code, so nothing
            // else refreshes them when the language changes - the language picker in Settings sets
            // the locale straight away, not through the settings' Apply, so OnSettingsApplied never
            // hears of it. Held only while the menu is up (Close lets go): subscribing on every open
            // without that piled up one more handler per pause, each keeping this view alive after
            // its scene was gone.
            LocalizationSettings.SelectedLocaleChanged -= OnSelectedLocaleChanged;
            LocalizationSettings.SelectedLocaleChanged += OnSelectedLocaleChanged;

            AudioService.Play(AudioSFXKey.PauseOpen);

            // Music and the environmental ambient keep playing behind the menu, only muffled - a
            // low-pass eased shut over the mix, which reads as the room going quiet while it is held.
            AudioService.SetMuffled(true);

            Show(destroyCancellationToken).Forget();
        }

        /// <summary>Takes the pause menu away and hands the game back. Wired to the Resume button.</summary>
        public void Close()
        {
            if (!_isOpen)
                return;

            _isOpen = false;
            ReleaseRoom();

            LocalizationSettings.SelectedLocaleChanged -= OnSelectedLocaleChanged;

            // Open the filters back up, so music and ambient swell back to full behind the closing menu.
            AudioService.SetMuffled(false);

            Hide(destroyCancellationToken).Forget();
        }

        private void RefreshCollectionProgress()
        {
            if (collectionProgressText == null || _playerStats == null)
                return;

            collectionProgressText.SetText(LocalizedText.Format(
                "Collection progress: {0}/{1}",
                _playerStats.CorrectlyPlacedCards,
                _playerStats.TotalCards));
        }

        /// <summary>
        /// How long this save has been played, written exactly as the closing spread writes it.
        /// The player needs to be able to see the clock as they go, not only once the game is
        /// over - it is what a run measured against a time is played against.
        /// </summary>
        private void RefreshPlaytime()
        {
            if (playtimeText == null || _playerStats == null)
                return;

            playtimeText.SetText(LocalizedText.Format(
                "Time played: {0}", StatsFormat.Playtime(_playerStats.PlaytimeSeconds)));
        }

        private void QuitGame()
        {
            if (_isLeaving)
                return;

            if (IsAutoSaveEnabled() || !CanAskToSave())
            {
                // Full synchronous save before the process leaves. ApplicationSaveHandler also
                // saves on OnApplicationQuit, so a window-close from outside the menu is covered.
                _saveCoordinator?.SaveBlocking();
                Application.Quit();
                return;
            }

            AskToSave(
                QuitQuestion,
                onSave: () => QuitAfterAnswer(save: true),
                onDontSave: () => QuitAfterAnswer(save: false)).Forget();
        }

        private void QuitAfterAnswer(bool save)
        {
            if (save)
                _saveCoordinator?.SaveBlocking();

            // The question has been answered for this quit - the quit handler must not write the
            // live room over a "don't save", and the wantsToQuit hook must not ask again.
            if (_saveCoordinator != null)
                _saveCoordinator.SkipSaveOnQuit = true;

            _quitConfirmed = true;
            Application.Quit();
        }

        /// <summary>
        /// Stops a quit that did not come through the menu (the window's close button, Alt+F4)
        /// while auto-save is off, so the player gets the same save question as the Quit button.
        /// </summary>
        private bool OnWantsToQuit()
        {
            if (_quitConfirmed || _isLeaving || IsAutoSaveEnabled())
                return true;

            // No popup to ask with - let the quit through and the quit handler save as before.
            if (!CanAskToSave())
                return true;

            if (!_isOpen)
                Open();

            QuitGame();
            return false;
        }

        private bool CanAskToSave() => _dynamicViewsCanvas != null && SceneViewsService != null;

        private bool IsAutoSaveEnabled()
        {
            if (_saveCoordinator == null)
                return true;

            return _gameSettings != null
                ? _gameSettings.Current.AutoSave
                : _saveCoordinator.IsAutoSaveEnabled;
        }

        /// <summary>
        /// "Save before leaving?" with Save / Don't save / Cancel. Cancel just closes the popup
        /// and leaves the pause menu where it was.
        ///
        /// Everything on it goes through the string table: the popup shows its text and button
        /// labels as given, so English handed in is English on screen in every language.
        /// </summary>
        private async UniTask AskToSave(string title, Action onSave, Action onDontSave)
        {
            if (_isAskingToSave || !CanAskToSave() || this == null)
                return;

            // Already asking (a second Alt+F4, say) - one question on screen is enough.
            if (IsPopupShown())
                return;

            var definition = new ConfirmationPopupViewDefinition
            {
                ViewModelInitData = new ConfirmationPopupViewModelInitData(
                    LocalizedText.Get(title),
                    LocalizedText.Get("Auto-save is off. Do you want to save your progress before leaving?"),
                    ConfirmationPopupButtons.ConfirmAndDecline | ConfirmationPopupButtons.Alternate,
                    confirmAction: onSave,
                    declineAction: null)
                {
                    ConfirmLabel = LocalizedText.Get("Save"),
                    AlternateLabel = LocalizedText.Get("Don't save"),
                    DeclineLabel = LocalizedText.Get("Cancel"),
                    AlternateAction = onDontSave,
                }
            };

            _isAskingToSave = true;
            try
            {
                // On the shared DynamicViewsCanvas like the "Progress saved" popup;
                // HasSettingsOverlay() already treats it as owning Escape while it is up.
                await SceneViewsService.AddView(
                    definition,
                    _dynamicViewsCanvas.transform,
                    throughQueue: false);
            }
            finally
            {
                _isAskingToSave = false;
            }
        }

        private async UniTask OpenMainMenu()
        {
            if (_isLeaving)
                return;

            if (mainMenuScene == null || string.IsNullOrEmpty(mainMenuScene.SceneName))
            {
                Debug.LogError($"[{nameof(PauseView)}] No main menu scene assigned, so the Main " +
                               "Menu button has nowhere to go.", this);

                return;
            }

            if (IsAutoSaveEnabled() || !CanAskToSave())
            {
                await LeaveForMainMenu(save: true);
                return;
            }

            await AskToSave(
                MainMenuQuestion,
                onSave: () => LeaveForMainMenu(save: true).Forget(),
                onDontSave: () => LeaveForMainMenu(save: false).Forget());
        }

        private async UniTask LeaveForMainMenu(bool save)
        {
            if (_isLeaving)
                return;

            _isLeaving = true;

            // The room's save contributors are torn down with the gameplay scene, so the world has
            // to be captured while they are still alive - before the load below.
            // Only when the player chose to keep the progress; a save that fails keeps them in the
            // room, so nothing is lost on the way out.
            if (save && _saveCoordinator != null && !await _saveCoordinator.SaveNow(force: true))
            {
                _isLeaving = false;
                return;
            }

            // Hand the room back before leaving it, rather than trusting teardown order to do it.
            // The muffle in particular is not the room's - the audio service lives on the project
            // context and outlives this scene - so a menu reached through a pause that was never
            // closed would come up with its music behind a low-pass filter.
            Close();

            await SceneViewsService.HideScene();

            try
            {
                if (_sceneTransition != null)
                    await _sceneTransition.FadeIn();

                if (!save && _saveCoordinator != null)
                {
                    // Hold the room still so nothing ticks progress back into the save between the
                    // discard and the scene going away (both are the room's own, not the project's).
                    if (_pauseState != null)
                        _pauseState.IsPaused = true;

                    if (_skillGate != null)
                        _skillGate.Blocked = true;

                    // "Don't save": back to what is on disk, so the menu's Continue - and any later
                    // write - picks up the last save rather than this session's unsaved progress.
                    await _saveCoordinator.DiscardUnsavedChanges();
                }

                AsyncOperation operation = mainMenuScene.LoadSceneAsync();
                Core.Utils.LoadTiming.Track($"Pause -> {mainMenuScene.SceneName}", operation);

                // The wipe is closed by now, so the load can have the whole frame.
                Core.Utils.LoadingBoost.During(operation);
                await UniTask.WaitUntil(() => operation.isDone);

                if (_sceneTransition != null)
                    await _sceneTransition.FadeOut();
            }
            catch (Exception exception)
            {
                // Nearly always the menu scene missing from Build Settings. The HUD and the pause
                // menu have already been taken away by this point, so leaving it there would strand
                // the player looking at a room they can neither play nor leave - the menu is put
                // back up instead, and the reason said out loud.
                Debug.LogError($"[{nameof(PauseView)}] Could not reach the main menu scene " +
                               $"'{mainMenuScene.SceneName}'; staying in the room.", this);

                Debug.LogException(exception, this);

                await SceneViewsService.ShowScene();

                _isLeaving = false;
                Open();
            }
        }

        private async UniTask SaveProgress()
        {
            if (_saveCoordinator == null || _isSaving)
                return;

            _isSaving = true;
            try
            {
                if (await _saveCoordinator.SaveNow())
                    await ShowSavedConfirmation();
            }
            finally
            {
                _isSaving = false;
            }
        }

        /// <summary>
        /// The Main Menu and Quit buttons: one question before the session ends.
        ///
        /// With auto-save on that is "leave?" - the room is saved on the way out, as its text says.
        /// With auto-save off the save question is the confirmation: it already has a Cancel, and
        /// putting "leave?" in front of it would be two popups in a row, the first one promising a
        /// save the second then asks about.
        /// </summary>
        private void RequestLeave(string question, string savedOnLeaveText, Action leave)
        {
            if (_isLeaving || HasSettingsOverlay())
                return;

            if (!IsAutoSaveEnabled() && CanAskToSave())
            {
                leave?.Invoke();
                return;
            }

            ConfirmLeave(question, savedOnLeaveText, leave).Forget();
        }

        /// <summary>
        /// Asks before doing something that ends the session. Nothing happens on decline; the popup
        /// simply goes and the menu is still there.
        ///
        /// The popup lives on the same shared canvas as the saved-progress one, and
        /// <see cref="HasSettingsOverlay"/> already counts it as owning Escape - so the key that
        /// dismisses the question cannot also close the pause menu behind it.
        /// </summary>
        private async UniTask ConfirmLeave(string title, string description, Action onConfirm)
        {
            if (_isLeaving || _isConfirmingLeave || _dynamicViewsCanvas == null || this == null)
                return;

            // Settings, or a question already up. Either way it owns the screen.
            if (HasSettingsOverlay())
                return;

            _isConfirmingLeave = true;

            // Cleared by whichever button is pressed rather than once the popup is up: the menu
            // behind stays clickable, and a second click on Quit must not stack a second question
            // on top of the first.
            var definition = new ConfirmationPopupViewDefinition
            {
                ViewModelInitData = new ConfirmationPopupViewModelInitData(
                    LocalizedText.Get(title),
                    LocalizedText.Get(description),
                    ConfirmationPopupButtons.ConfirmAndDecline,
                    confirmAction: () =>
                    {
                        _isConfirmingLeave = false;
                        onConfirm?.Invoke();
                    },
                    declineAction: () => _isConfirmingLeave = false)
            };

            try
            {
                await SceneViewsService.AddView(
                    definition,
                    _dynamicViewsCanvas.transform,
                    throughQueue: false);
            }
            catch (Exception exception)
            {
                // A question that never came up has no button to clear the flag, and leaving it set
                // would make Quit and Main Menu dead for the rest of the session.
                _isConfirmingLeave = false;

                Debug.LogError($"[{nameof(PauseView)}] Could not open the leave confirmation.", this);
                Debug.LogException(exception, this);
            }
        }

        private async UniTask ShowSavedConfirmation()
        {
            if (_dynamicViewsCanvas == null || this == null)
                return;

            var definition = new ConfirmationPopupViewDefinition
            {
                ViewModelInitData = new ConfirmationPopupViewModelInitData(
                    LocalizedText.Get("Progress saved"),
                    LocalizedText.Get("Your progress has been saved."),
                    ConfirmationPopupButtons.Confirm)
            };

            // Lives on the shared DynamicViewsCanvas and unloads itself when its single button is
            // pressed; HasSettingsOverlay() already treats it as owning Escape while it is up.
            await SceneViewsService.AddView(
                definition,
                _dynamicViewsCanvas.transform,
                throughQueue: false);
        }

        private async UniTask OpenSettings()
        {
            if (_isOpeningSettings || _dynamicViewsCanvas == null || HasSettingsOverlay())
                return;

            _isOpeningSettings = true;
            try
            {
                await SceneViewsService.AddView(
                    new SettingsViewDefinition(),
                    _dynamicViewsCanvas.transform);
            }
            finally
            {
                _isOpeningSettings = false;
            }
        }

        private bool HasSettingsOverlay()
        {
            if (_isOpeningSettings)
                return true;

            if (SceneViewsService == null)
                return false;

            foreach (IView view in SceneViewsService.LoadedViews)
            {
                if (view.IsShown && (view is SettingsView || view is ConfirmationPopupView))
                    return true;
            }

            return false;
        }

        private bool IsPopupShown()
        {
            if (SceneViewsService == null)
                return false;

            foreach (IView view in SceneViewsService.LoadedViews)
            {
                if (view.IsShown && view is ConfirmationPopupView)
                    return true;
            }

            return false;
        }

        private void OnSettingsApplied(GameSettingsData settings)
        {
            RefreshSaveUi(settings.AutoSave);
        }

        private void RefreshSaveUi(bool autoSaveEnabled)
        {
            autoSaveStatusText?.SetText(LocalizedText.Get(autoSaveEnabled
                ? "Your progress is saved automatically."
                : "Your progress is NOT saved automatically!"));

            if (saveButton != null)
                saveButton.gameObject.SetActive(!autoSaveEnabled);
        }

        private void ReleaseRoom()
        {
            _worldHandle?.Dispose();
            _worldHandle = null;

            if (_skillGate != null)
                _skillGate.Blocked = false;

            if (_pauseState != null)
                _pauseState.IsPaused = false;
        }

        private void OnSelectedLocaleChanged(Locale locale)
        {
            RefreshCollectionProgress();
            RefreshPlaytime();

            // Without this the autosave line kept the language it was first written in: English
            // under a Polish menu, or a Japanese line too tall for its box under an English one.
            RefreshSaveUi(StatusLineAutoSave());
        }

        /// <summary>
        /// The auto-save state the line under the buttons reports: the applied settings, or the save
        /// coordinator's own flag in a scene without the settings service.
        /// </summary>
        private bool StatusLineAutoSave() => _gameSettings != null
            ? _gameSettings.Current.AutoSave
            : _saveCoordinator == null || _saveCoordinator.IsAutoSaveEnabled;

        protected override void OnDestroy()
        {
            Application.wantsToQuit -= OnWantsToQuit;

            if (_gameSettings != null)
                _gameSettings.Applied -= OnSettingsApplied;

            LocalizationSettings.SelectedLocaleChanged -= OnSelectedLocaleChanged;

            // A menu torn down while it is up must not leave the room locked, the skills gated, the
            // clock stopped or the music stuck behind its muffle filter.
            if (_isOpen)
            {
                ReleaseRoom();
                AudioService.SetMuffled(false);
            }

            base.OnDestroy();
        }
    }
}
