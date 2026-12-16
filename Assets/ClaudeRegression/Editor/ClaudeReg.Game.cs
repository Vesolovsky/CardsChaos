using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CardsChaos.Cards;
using CardsChaos.Cards.Album;
using Cysharp.Threading.Tasks;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.Localization;
using UnityEngine.Localization.Settings;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Vesolovsky.Core.Localization;
using Vesolovsky.Core.Services;
using Vesolovsky.Core.Services.Save;
using Vesolovsky.Core.Services.Settings;
using Vesolovsky.Core.Services.Steam;
using Vesolovsky.Core.Services.Wallet;
using Vesolovsky.Core.UISystem.UIComponents;
using Vesolovsky.Game;
using Vesolovsky.Game.Levels;
using Vesolovsky.Game.Services.Hud;
using Vesolovsky.Game.Services.Save;
using Vesolovsky.Game.Services.Stats;
using Vesolovsky.Game.Views;
using Vesolovsky.Game.Views.Album;
using Vesolovsky.Game.Views.MainMenu;
using Zenject;
using Object = UnityEngine.Object;

namespace ClaudeRegression
{
    /// <summary>Game lookups and player actions shared by the plans.</summary>
    public static partial class ClaudeReg
    {
        private const string MainMenuSceneName = "MainMenu";
        private const string CreditsSceneName = "Credits";

        // =========================================================================================
        // Services
        // =========================================================================================

        private static DiContainer ProjectContainer => ProjectContext.HasInstance ? ProjectContext.Instance.Container : null;

        private static ISaveService<GameSave> SaveService => ProjectContainer?.TryResolve<ISaveService<GameSave>>();

        private static GameSave CurrentSave => SaveService?.CurrentSave;

        private static ISaveSlots Slots => ProjectContainer?.TryResolve<ISaveSlots>();

        private static ISaveCoordinator Coordinator => ProjectContainer?.TryResolve<ISaveCoordinator>();

        private static IGameSettingsService Settings => ProjectContainer?.TryResolve<IGameSettingsService>();

        private static DiContainer SceneContainer()
        {
            Scene active = SceneManager.GetActiveScene();
            foreach (SceneContext context in Object.FindObjectsOfType<SceneContext>())
            {
                if (context != null && context.gameObject.scene == active && context.Container != null)
                    return context.Container;
            }

            return null;
        }

        /// <summary>From the active scene's container, falling back to the project's.</summary>
        private static T Resolve<T>() where T : class
        {
            T found = SceneContainer()?.TryResolve<T>();
            return found ?? ProjectContainer?.TryResolve<T>();
        }

        private static T SceneResolve<T>() where T : class => SceneContainer()?.TryResolve<T>();

        // =========================================================================================
        // Scenes and readiness
        // =========================================================================================

        private static string ActiveSceneName => SceneManager.GetActiveScene().name;

        private static bool SceneLoaded(string name)
        {
            Scene scene = SceneManager.GetActiveScene();
            return scene.isLoaded && scene.name == name;
        }

        /// <summary>The level whose room is the active scene, or 0 outside a room.</summary>
        private static int RoomLevel => GameLevels.OfScene(ActiveSceneName);

        private static CardAlbumView RoomAlbum() =>
            FindAll<CardAlbumView>().FirstOrDefault(v => Get(v, "_readOnly") is bool ro && !ro);

        private static string RoomNotReadyBecause()
        {
            if (RoomLevel == 0)
                return $"active scene is '{ActiveSceneName}'";

            CardAlbumView album = RoomAlbum();
            if (album == null)
                return "no room album";
            if (GetOr<object>(album, "ViewModel", null) == null)
                return "album has no view model";
            if (!GetOr(album, "_isSetUp", false))
                return "album not set up";
            if (FindAny<CardHand>() == null)
                return "no CardHand";
            if (FindAny<PauseView>() == null)
                return "no PauseView";
            if (SceneResolve<IGameplayPanels>() == null)
                return "no IGameplayPanels in the scene container";

            return null;
        }

        private static bool RoomReady() => RoomNotReadyBecause() == null;

        private static MainMenuView MenuView() => FindAll<MainMenuView>().FirstOrDefault(v => v.IsShown);

        private static bool MenuReady()
        {
            if (!SceneLoaded(MainMenuSceneName))
                return false;

            if (MenuView() == null)
                return false;

            MainMenuCardFan fan = FindAny<MainMenuCardFan>();
            return fan != null && FanReady(fan);
        }

        private static bool FanReady(MainMenuCardFan fan)
        {
            if (fan == null || !fan.isActiveAndEnabled)
                return false;

            CanvasGroup group = fan.GetComponent<CanvasGroup>();
            return group == null || group.blocksRaycasts;
        }

        private static SaveSlotsView SlotsView() =>
            FindAll<SaveSlotsView>().FirstOrDefault(v => v != null && !GetOr(v, "_closing", false));

        private static bool SlotsViewReady()
        {
            SaveSlotsView view = SlotsView();
            return view != null && view.IsShown && GetOr(view, "_shownFully", false) && GetOr(view, "_slotsReady", false)
                   && !GetOr(view, "_pageTransition", true);
        }

        // =========================================================================================
        // Boot
        // =========================================================================================

        /// <summary>
        /// The start of every session: the save is loaded, the save folder is the throwaway one,
        /// Steam is down, and the menu is up.
        /// </summary>
        private static IEnumerator BootStep(string id)
        {
            BeginStep(id, "Boot to the main menu (safety checks)");

            yield return Wait(() => ProjectContext.HasInstance && SaveService != null && CurrentSave != null,
                120, "ProjectContext + save loaded");
            if (!_lastWaitOk)
            {
                Fatal("the save never loaded");
                EndStep();
                yield break;
            }

            string resolved = Path.GetFullPath(SaveFileIo.SaveDirectory).TrimEnd('\\', '/');
            if (!Check(string.Equals(resolved, SaveDir.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase),
                    $"Save folder in play mode is the throwaway one ({resolved})"))
            {
                Abort("save folder is not the throwaway folder in play mode");
                yield break;
            }

            PrepareInputForTests();

            ISteamService steam = ProjectContainer.TryResolve<ISteamService>();
            bool steamUp = steam != null && steam.IsInitialized;
            if (!Check(!steamUp, $"Steam is NOT initialized (service {(steam == null ? "unbound" : "bound")})"))
            {
                Abort("Steam initialized - stopping before anything can unlock an achievement");
                yield break;
            }

            yield return Wait(MenuReady, 120, "MainMenuView shown and fan dealt");
            if (!Check(_lastWaitOk, "Main menu is up and its fan dealt"))
            {
                Fatal("menu never came up");
                EndStep();
                yield break;
            }

            ReportCoveredMenuText("boot");

            GameSave save = CurrentSave;
            Note("INFO", $"Loaded save: slot {Slots?.ActiveSlot}, level {GameLevels.Of(save)} (CurrentLevel {save.CurrentLevel}), " +
                         $"mode {save.Mode}, album {save.Album?.Count}, levels stashed [{(save.Levels == null ? "" : string.Join(",", save.Levels.Keys))}], " +
                         $"endgame {(save.Endgame == null ? "none" : "recorded")}, epilogue released {save.EpilogueCardReleased}, " +
                         $"letters {save.CollectedLetters?.Count}, locale {LocalizationSettings.SelectedLocale?.Identifier.Code}");

            EndStep();
        }

        /// <summary>Forces auto-save on or off through the settings service (restored at the end of the run).</summary>
        private static bool SetAutoSave(bool on)
        {
            IGameSettingsService settings = Settings;
            if (settings == null)
            {
                Note("INFO", "(no IGameSettingsService; auto-save left as it is)");
                return false;
            }

            GameSettingsData data = settings.Current;
            if (data.AutoSave != on)
            {
                data.AutoSave = on;
                settings.Apply(data);
            }

            Note("INFO", $"Auto-save set {(on ? "ON" : "OFF")} (coordinator says {Coordinator?.IsAutoSaveEnabled})");
            return true;
        }

        // =========================================================================================
        // Menu
        // =========================================================================================

        private static IEnumerator ClickMenuCard(MainMenuAction action, Func<bool> appeared)
        {
            MainMenuCardFan fan = FindAny<MainMenuCardFan>();
            MainMenuCard card = fan != null ? fan.Find(action) : null;
            if (card == null || card.FocusTarget == null)
            {
                Check(false, $"Menu card {action} exists");
                yield break;
            }

            var button = card.FocusTarget.GetComponent<Selectable>();

            for (int attempt = 1; attempt <= 3; attempt++)
            {
                yield return Wait(() => FanReady(fan), 15, "fan accepts clicks", quiet: true);
                bool clicked = Click(button);
                Note("INFO", $"Clicked menu card {action} (attempt {attempt}, accepted={clicked})");

                yield return Wait(() => appeared() || MenuBusy(), 8, $"result of clicking {action}", quiet: true);
                if (!appeared() && MenuBusy())
                {
                    // The menu took the click and is busy with it - writing the last-played note,
                    // bringing a panel up, dealing itself off for a scene load. It ignores every
                    // card meanwhile, so a second click would only muddle the log: wait instead.
                    Note("INFO", $"The menu is busy with the {action} click; waiting for its result");
                    yield return Wait(appeared, 240, $"result of clicking {action} (menu busy)", quiet: attempt < 3);
                }
                else if (!appeared())
                {
                    yield return Wait(appeared, 1, $"result of clicking {action}", quiet: attempt < 3);
                }

                if (appeared())
                {
                    _lastWaitOk = true;
                    yield break;
                }
            }
        }

        /// <summary>Waits for a room scene to load and become ready, failing fatally if not.</summary>
        private static IEnumerator WaitForRoom(string expectedScene, double t0, string what)
        {
            yield return Wait(() => SceneLoaded(expectedScene) || SceneLoaded(MainMenuSceneName) && !GetOr(MenuView(), "_isLeaving", true),
                240, $"{expectedScene} loaded ({what})");

            if (!Check(SceneLoaded(expectedScene), $"{what}: {expectedScene} loaded {Now - t0:0.0} s after the click (active scene '{ActiveSceneName}')"))
            {
                Fatal($"{expectedScene} never loaded");
                yield break;
            }

            yield return Wait(RoomReady, 180, $"room ready in {expectedScene}");
            if (!Check(_lastWaitOk, $"{what}: room ready {Now - t0:0.0} s after the click" +
                                    (_lastWaitOk ? string.Empty : $" (not ready: {RoomNotReadyBecause()})")))
            {
                Fatal("room never became ready");
                yield break;
            }

            yield return Wait(() => WorldInteractionLock.RoomIsLive, 60, "room live (WorldInteractionLock.RoomIsLive)", quiet: true);
            Observe(_lastWaitOk, $"Room is live (player can act) {Now - t0:0.0} s after the click");
            yield return Sleep(1f);
        }

        /// <summary>
        /// The menu is on its way out to a scene. Read off every MainMenuView, not only the shown
        /// one: the view hides itself the moment it starts leaving.
        /// </summary>
        private static bool MenuLeaving() => FindAll<MainMenuView>().Any(v => GetOr(v, "_isLeaving", false));

        /// <summary>The menu ignores clicks: leaving, writing the last-played note, or bringing a panel up.</summary>
        private static bool MenuBusy() => FindAll<MainMenuView>().Any(v =>
            GetOr(v, "_isLeaving", false) || GetOr(v, "_isContinuing", false) || GetOr(v, "_isOpeningPanel", false));

        private static IEnumerator ContinueFromMenu(string label)
        {
            int level = GameLevels.Of(CurrentSave);
            string expected = GameLevels.SceneName(level);
            Note("INFO", $"Continue: the save is on level {level}, expecting {expected}.");

            double t0 = Now;
            yield return ClickMenuCard(MainMenuAction.Continue, () => !SceneLoaded(MainMenuSceneName) || MenuLeaving());
            yield return WaitForRoom(expected, t0, label);
        }

        private static IEnumerator LoadSlotFromMenu(int slot, string label)
        {
            yield return ClickMenuCard(MainMenuAction.LoadGame, () => SlotsView() != null);
            yield return Wait(SlotsViewReady, 30, "Load Game popup ready");
            if (!Check(_lastWaitOk, "Load Game popup ready"))
            {
                Fatal("load popup never ready");
                yield break;
            }

            SaveSlotsView view = SlotsView();
            SaveSlotCard[] cards = (SaveSlotCard[])Get(view, "slotCards");
            foreach (SaveSlotCard c in cards)
                Note("INFO", $"Load popup slot {c.Slot}: occupied {c.IsOccupied}, clickable {c.IsClickable}, texts {ActiveTexts(c.gameObject)}");
            CheckNoRawText(view.gameObject, "load popup");
            yield return Shot("load_popup");

            SaveSlotCard card = cards.FirstOrDefault(c => c.Slot == slot);
            if (!Check(card != null && card.IsClickable, $"Slot {slot} is loadable"))
            {
                Fatal($"slot {slot} not loadable");
                yield break;
            }

            double t0 = Now;
            Check(Click(card.Button), $"Clicked slot {slot}");
            yield return Wait(() => Slots.ActiveSlot == slot && !SceneLoaded(MainMenuSceneName) || MenuLeaving(), 60, "leaving the menu");

            int level = GameLevels.Of(CurrentSave);
            string expected = GameLevels.SceneName(level);
            Note("INFO", $"Load Game slot {slot}: save level {level}, expecting {expected}.");
            yield return WaitForRoom(expected, t0, label);
        }

        // =========================================================================================
        // Pause menu and its popups
        // =========================================================================================

        private static ConfirmationPopupView ShownPopup() =>
            FindAll<ConfirmationPopupView>().FirstOrDefault(p => p != null && p.IsShown && !GetOr(p, "_answered", false));

        private static VButton PopupButton(ConfirmationPopupView popup, string which)
        {
            switch (which)
            {
                case "confirm": return GetOr<VButton>(popup, "confirmButton", null);
                case "decline": return GetOr<VButton>(popup, "declineButton", null);
                default: return GetOr<VButton>(popup, "_alternateButton", null);
            }
        }

        private static bool HasAlternate(ConfirmationPopupView popup)
        {
            VButton alternate = PopupButton(popup, "alternate");
            return alternate != null && alternate.gameObject.activeInHierarchy;
        }

        private static string PopupTexts(ConfirmationPopupView popup) => popup == null ? "(none)" : ActiveTexts(popup.gameObject);

        private static IEnumerator OpenPause()
        {
            PauseView pause = FindAny<PauseView>();
            if (pause == null)
            {
                Fatal("no PauseView in the room");
                yield break;
            }

            if (!pause.IsShown)
                pause.Open();

            yield return Wait(() => pause.IsShown, 10, "pause menu shown");
            Check(_lastWaitOk, "Pause menu opened");
            yield return Sleep(0.4f);
        }

        /// <summary>
        /// Pause > Main Menu, answering whatever is asked on the way so the room is saved: the leave
        /// confirmation (auto-save on) or the save question (auto-save off, Save).
        /// </summary>
        private static IEnumerator ReturnToMenuThroughPause()
        {
            yield return OpenPause();
            if (_fatal)
                yield break;

            PauseView pause = FindAny<PauseView>();
            VButton mainMenu = (VButton)Get(pause, "mainMenuButton");
            Check(Click(mainMenu), "Clicked the pause menu's Main Menu button");

            for (int popupNo = 1; popupNo <= 3; popupNo++)
            {
                ConfirmationPopupView popup = null;
                yield return Wait(() => SceneLoaded(MainMenuSceneName) || (popup = ShownPopup()) != null && GetOr(popup, "_acceptsBackOut", false),
                    20, "a leave popup or the menu");

                if (SceneLoaded(MainMenuSceneName) || popup == null)
                    break;

                Note("INFO", $"Leave popup {popupNo}: {PopupTexts(popup)} (alternate shown {HasAlternate(popup)})");
                Check(Click(PopupButton(popup, "confirm")), $"Clicked the popup's confirm button ({(HasAlternate(popup) ? "Save" : "leave")})");
                yield return Wait(() => !popup.IsShown || GetOr(popup, "_answered", false), 10, "popup answered", quiet: true);
                yield return Sleep(0.3f);
            }

            yield return Wait(() => SceneLoaded(MainMenuSceneName), 120, "MainMenu scene loaded");
            if (!Check(_lastWaitOk, "Back in the MainMenu scene"))
            {
                Fatal("never got back to the menu");
                yield break;
            }

            yield return Wait(MenuReady, 60, "menu ready after returning");
            Check(_lastWaitOk, "Menu ready after returning");
            yield return Sleep(0.5f);
        }

        private static async void SaveNowAsync(Action<bool> done, bool force = false)
        {
            try
            {
                bool result = await Coordinator.SaveNow(force);
                done(result);
            }
            catch (Exception e)
            {
                Note("FAIL", "SaveNow threw: " + e);
                done(false);
            }
        }

        private static IEnumerator SaveNow(string why)
        {
            bool? saved = null;
            SaveNowAsync(r => saved = r, force: true);
            yield return Wait(() => saved.HasValue, 60, "SaveNow " + why);
            Check(saved == true, $"SaveNow ({why}) -> {saved}");
        }

        // =========================================================================================
        // Album
        // =========================================================================================

        private static ICardAlbumViewModel AlbumVm(CardAlbumView album) => (ICardAlbumViewModel)Get(album, "ViewModel");

        private static IEnumerator OpenAlbum(CardAlbumView album)
        {
            ICardAlbumViewModel vm = AlbumVm(album);
            if (vm.IsOpen.Value)
                yield break;

            // The room must have been free on the previous frame for the toggle (see CardAlbumView.Toggle).
            yield return Sleep(0.3f);

            IGameplayPanels panels = SceneResolve<IGameplayPanels>();
            if (panels != null)
            {
                panels.ToggleAlbum();
                yield return Wait(() => vm.IsOpen.Value, 3, "album open through IGameplayPanels.ToggleAlbum", quiet: true);
            }

            if (!vm.IsOpen.Value)
            {
                Note("INFO", $"ToggleAlbum did not open the album (RoomIsLive {WorldInteractionLock.RoomIsLive}); trying the view model's Open()");
                vm.Open();
                yield return Wait(() => vm.IsOpen.Value, 3, "album open through vm.Open()");
            }

            Check(vm.IsOpen.Value, "Album opened");
            yield return Wait(() => album.IsShown, 10, "album view shown");
            yield return Sleep(1.2f);
        }

        private static IEnumerator CloseAlbum(CardAlbumView album)
        {
            ICardAlbumViewModel vm = AlbumVm(album);
            if (!vm.IsOpen.Value)
                yield break;

            IGameplayPanels panels = SceneResolve<IGameplayPanels>();
            if (panels != null)
                panels.ToggleAlbum();
            else
                vm.Close();

            yield return Wait(() => !vm.IsOpen.Value, 3, "album closed", quiet: true);
            if (!_lastWaitOk)
            {
                vm.Close();
                yield return Wait(() => !vm.IsOpen.Value, 3, "album closed (vm.Close)");
            }

            yield return Wait(() => !album.IsShown, 10, "album hidden");
            yield return Sleep(0.4f);
        }

        private static AlbumHandCard HandCardFor(CardAlbumView album, Card worldCard)
        {
            var fan = (AlbumHandFan)Get(album, "handPile");
            var cards = (System.Collections.IList)Get(fan, "_cards");
            foreach (object o in cards)
            {
                if (o is AlbumHandCard handCard && handCard != null && handCard.WorldCard == worldCard)
                    return handCard;
            }

            return null;
        }

        /// <summary>
        /// Drags a card from the album's hand pile onto a slot through the same calls the event
        /// system makes for a mouse drag, and waits for it to land. Returns through the flag
        /// whether it was filed correctly.
        /// </summary>
        private static IEnumerator DragFromHandOntoSlot(CardAlbumView album, Card worldCard, AlbumCardSlot slot, Action<bool> result)
        {
            var drag = (AlbumDragController)Get(album, "drag");
            AlbumHandCard handCard = null;
            yield return Wait(() => (handCard = HandCardFor(album, worldCard)) != null, 5, "card shown on the album's hand pile");
            if (!Check(handCard != null, $"The card {Describe(worldCard)} is on the album's hand pile"))
            {
                result(false);
                yield break;
            }

            bool filedCorrectly = false;
            Action<AlbumCardSlot> onFiled = s =>
            {
                if (s == slot)
                    filedCorrectly = true;
            };
            drag.CardFiledCorrectly += onFiled;

            var ped = new PointerEventData(EventSystem.current)
            {
                button = PointerEventData.InputButton.Left,
                position = ScreenCentre(handCard.Rect),
            };

            handCard.OnPointerDown(ped);
            handCard.OnBeginDrag(ped);
            Check(drag.IsDragging, "Drag began from the hand pile");

            yield return Frames(2);
            ped.position = ScreenCentre(slot.Rect);
            handCard.OnDrag(ped);
            yield return Frames(2);

            drag.TryDropOn(slot);
            handCard.OnEndDrag(ped);

            yield return Wait(() => filedCorrectly, 6, "card landed in its slot (CardFiledCorrectly)");
            drag.CardFiledCorrectly -= onFiled;
            result(filedCorrectly);
        }

        private static Vector2 ScreenCentre(RectTransform rect)
        {
            Canvas canvas = rect.GetComponentInParent<Canvas>();
            Canvas root = canvas != null ? canvas.rootCanvas : null;
            Camera cam = root != null && root.renderMode != RenderMode.ScreenSpaceOverlay ? root.worldCamera : null;
            return RectTransformUtility.WorldToScreenPoint(cam, rect.TransformPoint(rect.rect.center));
        }

        // =========================================================================================
        // Cards
        // =========================================================================================

        private static string Describe(Card card)
        {
            if (card == null)
                return "(null card)";

            CardRef r = card.Identity != null ? CardRef.From(card.Identity) : CardRef.None;
            return $"{(r.IsValid ? r.ToString() : card.name)} at {F(card.transform.position)}";
        }

        private static Card FindCard(CardRef wanted, bool includeHeld = true) =>
            FindAll<Card>().FirstOrDefault(c => c != null && c.Identity != null && CardRef.From(c.Identity).Equals(wanted)
                                                && (includeHeld || !c.IsHeld) && !CardStackContainer.IsStored(c));

        // =========================================================================================
        // Cheats (the editor-only debug component, injected and driven by reflection)
        // =========================================================================================

        private static Cheats AddCheats()
        {
            DiContainer container = SceneContainer();
            if (container == null)
                return null;

            var go = new GameObject("ClaudeRegCheats");
            var cheats = go.AddComponent<Cheats>();
            container.Inject(cheats);
            return cheats;
        }

        // =========================================================================================
        // Portal travel
        // =========================================================================================

        private static LevelPortal PortalTo(int level) =>
            FindAll<LevelPortal>().FirstOrDefault(p => GetOr(p, "targetLevel", -1) == level);

        /// <summary>Through the room's portal to another level, the way the portal itself leaves.</summary>
        private static IEnumerator TravelThroughPortal(int target, string label)
        {
            LevelPortal portal = PortalTo(target);
            if (!Check(portal != null, $"{label}: a portal to level {target} is in {ActiveSceneName}"))
            {
                Fatal("no portal");
                yield break;
            }

            bool open = GetOr(portal, "_open", false);
            if (!open)
            {
                // The way on opens a moment after the room is live once the level is finished.
                yield return Wait(() => GetOr(portal, "_open", false), 10, "portal open", quiet: true);
                open = GetOr(portal, "_open", false);
            }

            if (!Check(open, $"{label}: the portal to level {target} is open"))
            {
                Fatal("portal closed");
                yield break;
            }

            GameObject surface = GetOr<GameObject>(portal, "portal", null);
            Observe(surface == null || surface.activeInHierarchy, $"{label}: portal surface active ({(surface == null ? "none authored" : surface.activeInHierarchy.ToString())})");

            // What the player reads when they look at it; on the way back to an earlier level
            // (the new "back to the future" wording) on a pad as well.
            yield return PortalHintCheck(portal, target, label, withPad: RoomLevel > target);
            if (_fatal)
                yield break;

            int from = GameLevels.Of(CurrentSave);
            double t0 = Now;
            Call(portal, "Leave");

            string expected = GameLevels.SceneName(target);
            yield return Wait(() => SceneLoaded(expected), 240, $"{expected} loaded through the portal");
            if (!Check(_lastWaitOk, $"{label}: arrived in {expected} {Now - t0:0.0} s after entering the portal (active '{ActiveSceneName}')"))
            {
                Fatal("travel failed");
                yield break;
            }

            yield return Wait(RoomReady, 180, "room ready after travel");
            Check(_lastWaitOk, $"{label}: room ready after travel" + (_lastWaitOk ? "" : $" ({RoomNotReadyBecause()})"));
            yield return Wait(() => WorldInteractionLock.RoomIsLive, 60, "room live after travel", quiet: true);
            yield return Sleep(1.5f);

            GameSave save = CurrentSave;
            Check(save.CurrentLevel == target, $"{label}: save.CurrentLevel {save.CurrentLevel} == {target}");
            Check(save.Levels != null && save.Levels.ContainsKey(from), $"{label}: level {from} progress stashed in save.Levels [{(save.Levels == null ? "" : string.Join(",", save.Levels.Keys))}]");

            LevelArrivalPoint arrival = FindAny<LevelArrivalPoint>();
            Camera cam = MainCamera();
            if (arrival != null && cam != null)
            {
                Vector3 d = cam.transform.position - arrival.Position;
                d.y = 0f;
                Check(d.magnitude < 1.0f, $"{label}: player stands at the arrival point (camera {F(cam.transform.position)}, point {F(arrival.Position)}, {d.magnitude:0.00} m apart)");
            }
            else
            {
                Note("INFO", $"{label}: no LevelArrivalPoint ({arrival != null}) or camera ({cam != null}) to compare");
            }
        }

        private static Camera MainCamera()
        {
            ICameraService service = Resolve<ICameraService>();
            Camera cam = service?.MainCamera;
            return cam != null ? cam : Camera.main;
        }

        // =========================================================================================
        // Input simulation
        // =========================================================================================

        private static Keyboard _keyboard;
        private static Mouse _mouse;

        /// <summary>
        /// Batchmode has no focused game view, and by default the Input System then keeps keyboard
        /// and mouse events away from the game (and resets "background" devices). For the length of
        /// this play session an in-memory copy of the settings routes every device to the game;
        /// nothing is written to the project, and the next domain reload reads the asset again.
        /// </summary>
        private static void PrepareInputForTests()
        {
            try
            {
                InputSettings current = InputSystem.settings;
                if (current == null)
                    return;

                if (current.editorInputBehaviorInPlayMode != InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView
                    || current.backgroundBehavior != InputSettings.BackgroundBehavior.IgnoreFocus)
                {
                    InputSettings copy = Object.Instantiate(current);
                    copy.name = "ClaudeRegInputSettings (in memory only)";
                    copy.hideFlags = HideFlags.DontSave;
                    copy.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
                    copy.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
                    InputSystem.settings = copy;
                    Note("INFO", $"Input routed to the game without a focused game view (was {current.editorInputBehaviorInPlayMode}, {current.backgroundBehavior}); " +
                                 $"devices: {string.Join(", ", InputSystem.devices.Select(d => $"{d.layout} #{d.deviceId}{(DeviceBlock(d).Length == 0 ? "" : " (" + DeviceBlock(d) + ")")}"))}");
                }

                // A play session after the first finds the previous one's virtual mouse still there,
                // but put aside: under the project's own background setting an editor without focus
                // (always, in batchmode) disables keyboards and pointers "while in background" as play
                // mode starts, before the setting above takes over. The game's updates drop every
                // event queued to such a device, so the pointer never moves. A player's mouse is never
                // in that state.
                foreach (InputDevice device in InputSystem.devices.ToList())
                    WakeDevice(device, "the editor has no focus");
            }
            catch (Exception e)
            {
                Note("INFO", $"(could not adjust the input settings: {e.GetType().Name}: {e.Message})");
            }
        }

        /// <summary>
        /// What keeps a device's events from the game, from its own flags. InputDevice.enabled cannot
        /// say: read in an editor update - every tick of this tester - it calls a device disabled
        /// "while in background" enabled, though the game's updates drop every event queued to it
        /// (level1 S9, 12-15: "enabled", current, and the pointer stayed at 0,0).
        /// </summary>
        private static string DeviceBlock(InputDevice device)
        {
            if (device == null)
                return "no device";

            var flags = new List<string>();
            if (GetOr(device, "disabledInFrontend", false))
                flags.Add("disabled");
            if (GetOr(device, "disabledInRuntime", false))
                flags.Add("disabled in the runtime");
            if (GetOr(device, "disabledWhileInBackground", false))
                flags.Add("disabled while in background");
            return string.Join(", ", flags);
        }

        /// <summary>Lets the game's updates take a device's events again, whatever put it aside.</summary>
        private static void WakeDevice(InputDevice device, string why)
        {
            if (device == null || !device.added)
                return;

            string block = DeviceBlock(device);
            if (block.Length == 0)
                return;

            // Everywhere: clears "while in background" too, and enables it in the runtime and the frontend.
            InputSystem.EnableDevice(device);
            string after = DeviceBlock(device);
            Note("INFO", $"Input device {device.layout} #{device.deviceId} was {block} ({why}); enabled it for the run" +
                         (after.Length == 0 ? "" : $" - still {after}"));
        }

        /// <summary>The mouse the game reads (a virtual one is added when batchmode has none).</summary>
        private static Mouse TestMouse()
        {
            if (_mouse == null || !_mouse.added)
                _mouse = Mouse.current ?? InputSystem.AddDevice<Mouse>();

            WakeDevice(_mouse, "before a mouse event");

            if (Mouse.current != _mouse)
                _mouse.MakeCurrent();

            return _mouse;
        }

        /// <summary>
        /// A mouse state. The delta has to be given: a device fed by state events never works it out
        /// from the position, and the game reads the delta to tell a hand reaching for the mouse
        /// (ActiveInputScheme: 6 px of travel in one go).
        /// </summary>
        private static void QueueMouse(Vector2 position, bool leftDown, Vector2 delta = default)
        {
            Mouse mouse = TestMouse();
            var state = new MouseState { position = position, delta = delta };
            if (leftDown)
                state = state.WithButton(MouseButton.Left);
            InputSystem.QueueStateEvent(mouse, state);
        }

        private static IEnumerator PressKey(Key key)
        {
            if (_keyboard == null || !_keyboard.added)
                _keyboard = Keyboard.current ?? InputSystem.AddDevice<Keyboard>();

            WakeDevice(_keyboard, "before a key press");

            InputSystem.QueueStateEvent(_keyboard, new KeyboardState(key));
            yield return Frames(3);
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState());
            yield return Frames(2);
        }

        // =========================================================================================
        // Language
        // =========================================================================================

        private static readonly string[] AllLocales =
            { "en", "pl", "de", "es", "fr", "it", "ja", "nl", "pt-BR", "pt-PT", "ru", "tr", "zh" };

        private static IEnumerable<string> LocalesArg(IEnumerable<string> fallback)
        {
            string arg = Arg("-claudeLocales");
            if (string.IsNullOrWhiteSpace(arg))
                return fallback;
            return arg.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries);
        }

        private static Locale FindLocale(string code)
        {
            foreach (Locale locale in LocalizationSettings.AvailableLocales.Locales)
            {
                if (locale == null)
                    continue;

                string c = locale.Identifier.Code;
                if (string.Equals(c, code, StringComparison.OrdinalIgnoreCase))
                    return locale;
            }

            // zh may be zh-Hans / zh-CN, pt-BR may be pt-br etc.
            foreach (Locale locale in LocalizationSettings.AvailableLocales.Locales)
            {
                if (locale != null && locale.Identifier.Code.StartsWith(code, StringComparison.OrdinalIgnoreCase))
                    return locale;
            }

            return null;
        }

        private static IEnumerator SetLanguage(string code)
        {
            Locale locale = FindLocale(code);
            if (!Check(locale != null, $"Locale '{code}' is available ({string.Join(",", LocalizationSettings.AvailableLocales.Locales.Select(l => l.Identifier.Code))})"))
                yield break;

            if (LocalizationSettings.SelectedLocale != locale)
                LocalizationSettings.SelectedLocale = locale;

            yield return Wait(() => LocalizationSettings.SelectedLocaleAsync.IsDone, 30, "locale loaded");
            // String tables, font swaps and views that rebuild on the event, a few frames later.
            yield return Frames(10);
            yield return Sleep(1.5f);
            Note("INFO", $"Language now {LocalizationSettings.SelectedLocale?.Identifier.Code}; 'Continue' reads '{LocalizedText.Get("Continue")}'");
        }

        // =========================================================================================
        // UI helpers
        // =========================================================================================

        /// <summary>A real click as the event system delivers it: refused by a disabled or inactive button.</summary>
        private static bool Click(Selectable selectable)
        {
            if (selectable == null || !selectable.IsActive() || !selectable.IsInteractable())
                return false;

            var data = new PointerEventData(EventSystem.current) { button = PointerEventData.InputButton.Left };
            ExecuteEvents.Execute(selectable.gameObject, data, ExecuteEvents.pointerClickHandler);
            return true;
        }

        private static string ActiveTexts(GameObject root, bool includeInactive = false)
        {
            if (root == null)
                return "(null)";

            return string.Join(" | ", root.GetComponentsInChildren<TMP_Text>(includeInactive)
                .Where(t => includeInactive || t.gameObject.activeInHierarchy)
                .Select(t => $"{t.name}='{(t.text ?? string.Empty).Replace("\n", "\\n")}'"));
        }

        private static void CheckNoRawText(GameObject root, string where)
        {
            if (root == null)
                return;

            var bad = new List<string>();
            foreach (TMP_Text text in root.GetComponentsInChildren<TMP_Text>(false))
            {
                if (!text.gameObject.activeInHierarchy || !IsVisible(text))
                    continue;

                string s = text.text ?? string.Empty;
                if (s.IndexOf("No translation found", StringComparison.OrdinalIgnoreCase) >= 0
                    || s.Contains("{0") || s.Contains("{1}"))
                    bad.Add($"{text.name}='{s}'");
            }

            Check(bad.Count == 0, $"No 'No translation found' / raw '{{0}}' on the {where}{(bad.Count == 0 ? "" : ": " + string.Join(" | ", bad))}");
        }

        private static bool IsVisible(TMP_Text text)
        {
            if (text == null || !text.isActiveAndEnabled)
                return false;

            if (text.color.a <= 0.001f || text.alpha <= 0.001f)
                return false;

            for (Transform t = text.transform; t != null; t = t.parent)
            {
                CanvasGroup group = t.GetComponent<CanvasGroup>();
                if (group != null && group.alpha <= 0.001f)
                    return false;

                if (group != null && group.ignoreParentGroups)
                    break;
            }

            return true;
        }
    }
}
