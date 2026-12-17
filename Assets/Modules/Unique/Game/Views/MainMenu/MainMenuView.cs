using System;
using System.Collections.Generic;
using System.Globalization;
using Cysharp.Threading.Tasks;
using RoboRyanTron.SceneReference;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Localization;
using UnityEngine.Localization.Settings;
using UnityEngine.SceneManagement;
using Vesolovsky.Core;
using Vesolovsky.Core.Audio;
using Vesolovsky.Core.Localization;
using Vesolovsky.Core.Services.Input;
using Vesolovsky.Core.UISystem;
using Vesolovsky.Core.UISystem.UIComponents;
using Vesolovsky.Game.Localization;
using Vesolovsky.Game.MainMenu;
using Vesolovsky.Game.Services.Save;
using Vesolovsky.Game.Views.MainMenu;
using Zenject;

namespace Vesolovsky.Game.Views
{
    /// <summary>
    /// The main menu. A fan of cards, and each one is a way out of this screen.
    ///
    /// The cards are authored in the prefab, one object each, and this only says what a click on
    /// each of them means. A few of them are more than a fixed destination:
    /// <list type="bullet">
    /// <item>Continue and Load Game are only in the fan when the last-played slot holds a game to
    /// go back to - one rule for both, so they come and go together. Continue carries when that
    /// game was last played.</item>
    /// <item>New Game and Load Game both open the save-slot popup, which does the choosing - a slot,
    /// and for a new game a mode - and asks before it overwrites anything. New Game opens it even
    /// for a player with no game at all: the slots are the first decision, and skipping the popup
    /// would quietly make it for them.</item>
    /// <item>Album carries the collection count of the last-played slot.</item>
    /// </list>
    ///
    /// Settings, the album and the slot popup come up over the menu as their own views on the
    /// dynamic canvas, the same way the pause menu opens its panels; everything else either loads a
    /// scene or leaves the process. Scenes are left through the shared transition, and the fan is
    /// dealt back off the table first, so the menu never simply blinks out.
    /// </summary>
    public class MainMenuView : View<IMainMenuViewModel>
    {
        [SerializeField] private MainMenuCardFan fan;

        [Header("Scenes")]
        [Tooltip("Loaded by Continue, and by the save-slot popup once it has a game ready - a new " +
                 "one started, or another slot loaded.")]
        [SerializeField] private SceneReference gameplayScene;

        [SerializeField] private SceneReference creditsScene;

        [Header("Card lines")]
        [Tooltip("The second line on the Continue card. {0} is when the save was last played. " +
                 "Formatted invariantly, so the separators come out exactly as written here " +
                 "whatever the player's regional settings are.")]
        [SerializeField] private string lastPlayedFormat = "Last played: {0:yyyy-MM-dd HH:mm}";

        [Tooltip("The second line on the Album card. {0} is the cards placed correctly, {1} " +
                 "every card there is to place.")]
        [SerializeField] private string albumProgressFormat = "Cards collected {0}/{1}";

        [Header("Links")]
        [Tooltip("Opened by the Discord card. Left empty the card does nothing but say so in the " +
                 "log - which is where it stands until the server exists.")]
        [SerializeField] private string discordUrl = string.Empty;

        [Tooltip("Opened by the Feedback card - the form the player is asked to fill in. Filled " +
                 "in here so the card works out of the box; change it and the card follows.")]
        [SerializeField] private string feedbackUrl = "https://forms.gle/rGMr3Z3yW263bL8U9";

        private ISceneTransition _sceneTransition;
        private DynamicViewsCanvas _dynamicViewsCanvas;

        private bool _isLeaving;
        private bool _isOpeningPanel;

        [Header("News")]
        [Tooltip("Optional. The panel of announcements in the corner of the menu. Left empty the " +
                 "menu simply has no news on it - everything else works unchanged.")]
        [SerializeField] private MainMenuNewsCarousel news;

        // Continue is writing down the last-played slot and the room has not started loading yet.
        [NonSerialized] private bool _isContinuing;

        // The menu's cards are not loaded with the menu (see LoadedLevelCardCatalog): the album
        // waits on this for them. Optional - without it the album opens straight away, as before.
        private IMenuCardCatalogLoading _cardCatalogLoading;

        [Inject]
        private void InjectMenu(
            ISceneTransition sceneTransition,
            [InjectOptional] DynamicViewsCanvas dynamicViewsCanvas,
            [InjectOptional] IMenuCardCatalogLoading cardCatalogLoading)
        {
            _sceneTransition = sceneTransition;
            _dynamicViewsCanvas = dynamicViewsCanvas;
            _cardCatalogLoading = cardCatalogLoading;
        }

        /// <summary>
        /// Where Settings, the album and the save-slot popup are put. The dynamic canvas when the
        /// scene has one - it draws over the menu and is what every other screen in the game
        /// uses - and this view's own transform as a fallback so a bare test scene still works.
        /// </summary>
        private Transform PanelParent =>
            _dynamicViewsCanvas != null ? _dynamicViewsCanvas.transform : transform;

        protected override void InitialViewSetup(IViewInitData viewInitData)
        {
            base.InitialViewSetup(viewInitData);

            if (fan == null)
            {
                Debug.LogError($"[{nameof(MainMenuView)}] No card fan assigned; the menu has no " +
                               "buttons.", this);

                return;
            }

            AudioService.SetState(AudioStateKey.Music_MainMenu);

            ApplyCardLines();

            // Both card lines are built in code - a formatted date and a formatted count - so no
            // localize component refreshes them. Without this they keep the wording of whatever
            // language the menu was opened in, which is what sent the player back here to check.
            LocalizationSettings.SelectedLocaleChanged += OnSelectedLocaleChanged;

            fan.CardClicked += OnCardClicked;

            // The panel keeps itself: its own catalog, its own stepping. All the menu does is
            // say where a click on it goes, and put it back into the right language.
            if (news != null)
            {
                news.TileActivated += OnNewsTileActivated;
                news.Rebuild();
                news.FadeIn();
            }

            // Settled before the deal so the arc is struck around the cards that are actually
            // there - with Continue and Load Game away, the rest close the fan up rather than
            // leaving a hole at the left-hand end.
            fan.ApplyLayout();
        }

        /// <summary>
        /// The cards that depend on the save behind them, rather than only naming where they go:
        /// Continue and Load Game are there only when there is a game to go back to, Continue
        /// carries when it was last played, and Album carries how much of the collection is in.
        /// The lines simply do not appear when the save cannot answer - an empty line is better
        /// than a made-up date or an invented "0/0".
        ///
        /// Showing or hiding a card only marks the fan as needing a new arc; whoever calls this is
        /// what strikes it, before the deal, so a card never pops in or out of a fan already laid.
        /// </summary>
        private void ApplyCardLines()
        {
            // Continue and Load Game are in the fan only when there is something to continue. One
            // rule for both: a Load Game card with nothing to load would open a popup of empty
            // slots, none of which can be clicked.
            bool hasSave = ViewModel.HasStartedGame;
            fan.SetCardShown(MainMenuAction.Continue, hasSave);
            fan.SetCardShown(MainMenuAction.LoadGame, hasSave);

            // No album in the menu. Its cards are no longer loaded with the menu - that load is
            // what kept the menu from appearing for over a minute - and they cannot be loaded
            // behind it either: Unity runs loads one after another, so every other screen of the
            // menu would wait for them. Opening the album would then hold the whole fan until the
            // cards were in. The album is in the game, where its cards already are (Piotr, 12-17).
            fan.SetCardShown(MainMenuAction.Album, false);

            // The Load Game card is authored as a copy of Continue, sub-line object and all, and
            // has nothing of its own to say there. Cleared explicitly so the copied line - or
            // whatever placeholder text it was authored with - never shows on it.
            SetCardLine(MainMenuAction.LoadGame, string.Empty);

            if (hasSave)
            {
                DateTime? lastPlayed = ViewModel.LastPlayedAt;

                SetCardLine(MainMenuAction.Continue, lastPlayed.HasValue
                    ? string.Format(CultureInfo.InvariantCulture, LocalizedText.Get(lastPlayedFormat), lastPlayed.Value)
                    : string.Empty);
            }

            SetCardLine(MainMenuAction.Album, ViewModel.HasCollectionProgress
                ? string.Format(CultureInfo.InvariantCulture,
                    LocalizedText.Get(albumProgressFormat),
                    ViewModel.CardsCollected, ViewModel.TotalCards)
                : string.Empty);
        }

        private void SetCardLine(MainMenuAction action, string text)
        {
            MainMenuCard card = fan.Find(action);
            if (card != null)
                card.SetSubLabel(text);
        }

        private void OnCardClicked(MainMenuCard card)
        {
            // No card answers while the menu is on its way out, while Continue is still writing
            // down the slot, or while a panel is coming up or standing over the fan - not only the
            // cards that open panels. A panel covers the fan and holds the pad's focus, so once it
            // is up no click gets here anyway; what this closes is the few frames a panel spends
            // loading before it covers anything. A Continue or Credits clicked in that window used
            // to start a scene load that the popup then opened over, fully live - and a slot
            // switched in it would have been swapping the save under the gameplay scene being
            // built from it.
            if (_isLeaving || _isContinuing || _isOpeningPanel || HasPanelOpen())
                return;

            switch (card.Action)
            {
                case MainMenuAction.Continue:
                    ContinueGame().Forget();
                    break;

                case MainMenuAction.NewGame:
                    OpenSaveSlots(SaveSlotsPurpose.NewGame, card).Forget();
                    break;

                case MainMenuAction.LoadGame:
                    OpenSaveSlots(SaveSlotsPurpose.LoadGame, card).Forget();
                    break;

                case MainMenuAction.Settings:
                    OpenPanel(new SettingsViewDefinition()).Forget();
                    break;

                case MainMenuAction.Album:
                    OpenAlbum().Forget();
                    break;

                case MainMenuAction.Credits:
                    LoadScene(creditsScene?.SceneName).Forget();
                    break;

                case MainMenuAction.Discord:
                    OpenLink(discordUrl, "Discord");
                    break;

                case MainMenuAction.Feedback:
                    OpenLink(feedbackUrl, "feedback form");
                    break;

                case MainMenuAction.Quit:
                    Application.Quit();
                    break;

                default:
                    Debug.LogError($"[{nameof(MainMenuView)}] Card '{card.name}' has no action " +
                                   "assigned, so nothing happens when it is clicked.", card);
                    break;
            }
        }

        /// <summary>
        /// Continue: into the room with the slot that is already loaded, once that slot has been
        /// written down as the last played (see <see cref="IMainMenuViewModel.PrepareContinueAsync"/>
        /// for when that matters).
        ///
        /// The note is a nicety and Continue is the card that must always work, so a refusal - or a
        /// disk too slow to answer - is a warning in the log and the room loads exactly as it
        /// always has. The fan ignores every card while the note is written, so a second click
        /// cannot start a second load and nothing can open over a menu about to leave.
        /// </summary>
        private async UniTaskVoid ContinueGame()
        {
            _isContinuing = true;

            bool recorded = false;

            try
            {
                recorded = await ViewModel.PrepareContinueAsync();
            }
            catch (Exception exception)
            {
                Debug.LogException(exception, this);
            }

            // Cleared before the load rather than after: LoadScene marks the menu as leaving before
            // its first await, so the fan never has a frame in between - and if the load cannot even
            // start (no scene assigned) the menu is left answering, as it always was.
            _isContinuing = false;

            if (this == null)
                return;

            if (!recorded)
            {
                Debug.LogWarning($"[{nameof(MainMenuView)}] Could not record the loaded slot as the " +
                                 "last played before continuing; continuing anyway. The next launch " +
                                 "may open the slot the last-played note still names.", this);
            }

            LoadScene(RoomSceneName()).Forget();
        }

        /// <summary>
        /// The album opened from the menu is a display case: every card the player has filed, and
        /// no way to move any of them. Same view, same prefab - the read-only flag is the only
        /// difference, and the album's own dependencies on the room are simply not there to
        /// resolve in this scene anyway.
        /// </summary>
        private static CardAlbumViewDefinition CreateReadOnlyAlbumDefinition()
        {
            return new CardAlbumViewDefinition
            {
                ViewModelInitData = new CardAlbumViewModelInitData { ReadOnly = true }
            };
        }

        /// <summary>
        /// The album, once the loaded game's cards are in. The menu no longer loads them with the
        /// scene (that is what kept the menu from appearing for over a minute), so the first visit
        /// to the album loads them here - asynchronously, with the menu still drawing, rather than
        /// freezing the window while the album reads them. The fan ignores every card meanwhile,
        /// exactly as it does while any panel is coming up, so nothing can be opened twice or
        /// leave the menu under a load in progress.
        /// </summary>
        private async UniTaskVoid OpenAlbum()
        {
            if (_isOpeningPanel || HasPanelOpen())
                return;

            if (_cardCatalogLoading != null && !_cardCatalogLoading.IsCurrentLoaded)
            {
                _isOpeningPanel = true;
                bool canceled;

                try
                {
                    canceled = await _cardCatalogLoading
                        .WhenCurrentLoaded(destroyCancellationToken)
                        .SuppressCancellationThrow();
                }
                finally
                {
                    _isOpeningPanel = false;
                }

                if (canceled || this == null || _isLeaving)
                    return;
            }

            OpenPanel(CreateReadOnlyAlbumDefinition()).Forget();
        }

        /// <summary>
        /// Brings up the save-slot popup, for a new game or for loading one.
        ///
        /// The popup does all of the choosing and all of the save work itself, through the slot
        /// service - this view never touches the save. It only answers the popup's two outcomes,
        /// handed over as callbacks because a view cannot reach another view's container: a game
        /// is ready, so the room is loaded exactly as Continue loads it; or the player backed out,
        /// so the pad's focus goes back to the card they came from.
        /// </summary>
        private async UniTaskVoid OpenSaveSlots(SaveSlotsPurpose purpose, MainMenuCard openedFrom)
        {
            if (_isOpeningPanel || HasPanelOpen())
                return;

            bool popupStartedTheGame = false;

            var definition = new SaveSlotsViewDefinition
            {
                ViewModelInitData = new SaveSlotsViewModelInitData
                {
                    Purpose = purpose,
                    OnReadyToPlay = () =>
                    {
                        popupStartedTheGame = true;
                        LoadScene(RoomSceneName()).Forget();
                    },
                    OnClosed = () => FocusCard(openedFrom),
                }
            };

            _isOpeningPanel = true;
            try
            {
                // Straight in rather than through the loading queue: the popup is an answer to a
                // click and should be on screen on the next frame, not behind whatever else the
                // queue happens to be chewing through.
                await SceneViewsService.AddView(definition, PanelParent, throughQueue: false);
            }
            finally
            {
                _isOpeningPanel = false;
            }

            // The fan answers nothing while the popup is coming up, so nothing should have set the
            // menu leaving in the meantime. Should anything ever manage it, the popup is not left
            // standing over the scene change - the scene hide may have taken its list of views
            // before this one was on it, and then nothing else takes it down - where a slot
            // switched in it would be swapping the save under the gameplay scene being built from
            // it. Unless the popup is itself the reason the menu is leaving: that one stays, inert,
            // until the scene change takes it away with the menu, as it always does.
            if (this != null && _isLeaving && !popupStartedTheGame)
                UnloadSaveSlotsPopups();
        }

        private void UnloadSaveSlotsPopups()
        {
            if (SceneViewsService == null)
                return;

            // Copied first: unloading takes a view off the very list being walked.
            var popups = new List<SaveSlotsView>();

            foreach (IView view in SceneViewsService.LoadedViews)
            {
                if (view is SaveSlotsView popup && popup != null)
                    popups.Add(popup);
            }

            foreach (SaveSlotsView popup in popups)
                popup.Unload(immediately: true).Forget();
        }

        /// <summary>
        /// Hands the pad's focus back to a card, once the popup it opened has gone.
        ///
        /// Without this the focus keeper finds the menu with nothing selected and picks the card
        /// that sits highest on screen - the middle of the bowed fan - so a player who backed out
        /// of New Game lands on Settings or the album instead of where they were. Pad only: on a
        /// mouse nothing is meant to be selected, and lighting a card the cursor is not on would
        /// leave it raised under nothing.
        /// </summary>
        private void FocusCard(MainMenuCard card)
        {
            if (_isLeaving || !ActiveInputScheme.IsGamepad || EventSystem.current == null)
                return;

            if (card == null || !card.IsShown)
                return;

            GameObject target = card.FocusTarget;
            if (target == null || !target.activeInHierarchy)
                return;

            EventSystem.current.SetSelectedGameObject(target);
        }

        /// <summary>
        /// The room of the level the loaded game is on: the house for level 1, the scene of a later
        /// level for a game that has gone through a portal. Asked at the moment of loading, after
        /// the save-slot popup has switched to the slot being played.
        ///
        /// A scene name, not a SceneReference. A SceneReference only knows it is in the build list
        /// because the editor writes that into it when it is serialized; one made here in code has
        /// none of that, so it always claimed "not in the build settings" - which is what kept a
        /// game on level 2 from being continued or loaded. Level 1 keeps its reference on the
        /// prefab, and falls back to the level's own scene name if that is ever left empty.
        /// </summary>
        private string RoomSceneName()
        {
            int level = ViewModel.CurrentLevel;
            if (level == GameLevels.First && !string.IsNullOrEmpty(gameplayScene?.SceneName))
                return gameplayScene.SceneName;

            return GameLevels.SceneName(level);
        }

        private async UniTask LoadScene(string sceneName)
        {
            if (_isLeaving)
                return;

            if (string.IsNullOrEmpty(sceneName))
            {
                Debug.LogError($"[{nameof(MainMenuView)}] No scene assigned for that card.", this);
                return;
            }

            _isLeaving = true;

            // The cards are dealt back off the table by the scene hide, and the transition covers
            // the load itself - the same two steps every other scene change in the game takes.
            await SceneViewsService.HideScene();
            await Cover(fadeIn: true);

            AsyncOperation operation;
            try
            {
                // By name, straight from the live build list - the same call the portal makes - so
                // there is no baked copy of the build list to go stale. Null is Unity's answer for
                // a scene that is not in the build (it logs why itself).
                operation = SceneManager.LoadSceneAsync(sceneName, LoadSceneMode.Single);
                if (operation == null)
                    throw new InvalidOperationException($"Scene '{sceneName}' is not in the build settings.");

                Core.Utils.LoadTiming.Track($"Main menu -> {sceneName}", operation);

                // The wipe is closed by now, so the load can have the whole frame.
                Core.Utils.LoadingBoost.During(operation);
            }
            catch (Exception exception)
            {
                // Nearly always the scene missing from Build Settings. The menu has already dealt
                // itself off the table by this point, so leaving it there would strand the player
                // in a screen that no longer answers - it is brought back instead, and the reason
                // said out loud.
                Debug.LogError($"[{nameof(MainMenuView)}] Could not load scene " +
                               $"'{sceneName}'; returning to the menu.", this);

                Debug.LogException(exception, this);

                await Cover(fadeIn: false);
                await SceneViewsService.ShowScene();

                _isLeaving = false;
                return;
            }

            await UniTask.WaitUntil(() => operation.isDone);

            await Cover(fadeIn: false);
        }

        /// <summary>
        /// Runs one half of the wipe over a scene change, and swallows it if it fails.
        ///
        /// The wipe is decoration over the load; the load is the point. A transition wired to an
        /// asset that is no longer in the project must not be the reason a player cannot get into
        /// their game, so it is reported and the change carries on uncovered.
        /// </summary>
        private async UniTask Cover(bool fadeIn)
        {
            try
            {
                await (fadeIn ? _sceneTransition.FadeIn() : _sceneTransition.FadeOut());
            }
            catch (Exception exception)
            {
                Debug.LogException(exception, this);
            }
        }

        private async UniTaskVoid OpenPanel(IViewDefinition definition)
        {
            if (_isOpeningPanel || HasPanelOpen())
                return;

            _isOpeningPanel = true;
            try
            {
                await SceneViewsService.AddView(definition, PanelParent);
            }
            finally
            {
                _isOpeningPanel = false;
            }
        }

        /// <summary>
        /// Whether something is already up over the menu. Without it a second click while a panel
        /// is loading - or while one is open behind its own backdrop - would stack a duplicate on
        /// top of it. Mirrors the guard the pause menu uses for the same reason. Every panel this
        /// menu can raise has to be named here; one that is missing can be opened twice.
        /// </summary>
        private bool HasPanelOpen()
        {
            if (SceneViewsService == null)
                return false;

            foreach (IView view in SceneViewsService.LoadedViews)
            {
                if (view.IsShown &&
                    (view is SettingsView
                     || view is CardAlbumView
                     || view is ConfirmationPopupView
                     || view is SaveSlotsView))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Sends the player to one of the menu's outside links. Through <see cref="WebLink"/>, so
        /// it lands in the Steam overlay rather than dropping a fullscreen game to raise a browser
        /// behind it. An address that has not been filled in is a line in the log and nothing else -
        /// a card that has nowhere to send anyone should sit there quietly, not throw.
        /// </summary>
        /// <summary>
        /// A news tile opened. Behind the very guard the cards are behind, and through the very
        /// opener the Discord card uses - a tile is a way out of the menu like any other, and a
        /// link fired while the menu is already loading a scene would be one more thing arriving
        /// over a game that is being built.
        /// </summary>
        private void OnNewsTileActivated(MainMenuNewsItem item)
        {
            if (item == null || _isLeaving || _isContinuing || _isOpeningPanel || HasPanelOpen())
                return;

            OpenLink(item.Url, "news link");
        }

        private void OpenLink(string url, string what)
        {
            if (string.IsNullOrWhiteSpace(url))
            {
                Debug.Log($"[{nameof(MainMenuView)}] No {what} address set yet, so the card has " +
                          "nowhere to send the player.", this);

                return;
            }

            WebLink.Open(url);
        }

        private void OnSelectedLocaleChanged(Locale locale)
        {
            ApplyCardLines();

            // Written from code for the same reason the card lines are, and refreshed here for
            // the same reason: no localize component is watching it.
            if (news != null)
                news.Refresh();
        }

        protected override void OnDestroy()
        {
            if (fan != null)
                fan.CardClicked -= OnCardClicked;

            if (news != null)
                news.TileActivated -= OnNewsTileActivated;

            LocalizationSettings.SelectedLocaleChanged -= OnSelectedLocaleChanged;

            base.OnDestroy();
        }
    }
}
