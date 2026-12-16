using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CardsChaos.Cards;
using CardsChaos.Cards.Album;
using Newtonsoft.Json.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.Localization.Settings;
using UnityEngine.UI;
using Vesolovsky.Core.Localization;
using Vesolovsky.Core.Services;
using Vesolovsky.Core.Services.Save;
using Vesolovsky.Core.Services.Wallet;
using Vesolovsky.Core.UISystem.UIComponents;
using Vesolovsky.Game;
using Vesolovsky.Game.Credits;
using Vesolovsky.Game.Letters;
using Vesolovsky.Game.Levels;
using Vesolovsky.Game.Services.Hud;
using Vesolovsky.Game.Services.Save;
using Vesolovsky.Game.Services.Stats;
using Vesolovsky.Game.Views;
using Vesolovsky.Game.Views.Album;
using Vesolovsky.Game.Views.MainMenu;
using Object = UnityEngine.Object;

namespace ClaudeRegression
{
    public static partial class ClaudeReg
    {
        private static Plan BuildPlan(string name)
        {
            switch ((name ?? string.Empty).Trim().ToLowerInvariant())
            {
                case "smoke":
                    return new Plan { Name = "smoke" }
                        .Add("harness smoke: boot, continue, shot, back to menu", SmokeSession);

                case "pr28":
                    return new Plan { Name = "pr28" }
                        .Add("menu: news, continue, load game, portal both ways, credits", Pr28Session1, after: Pr28Between)
                        .Add("fresh start: continue into the saved level", Pr28Session2);

                case "pr29":
                    return new Plan { Name = "pr29" }
                        .Add("level 2: pause questions, wallet after don't save, letters, finale to credits", Pr29Session1, after: Pr29Between)
                        .Add("fresh start after the ending", Pr29Session2);

                case "level1":
                    return new Plan { Name = "level1" }
                        .Add("new game: level 1 finale, portal opens, first visit to level 2", Level1Session1, after: Level1Between)
                        .Add("fresh start: continue on level 2, portal back to the finished level 1", Level1Session2);
            }

            return BuildExtraPlan(name);
        }

        // =========================================================================================
        // smoke
        // =========================================================================================

        private static IEnumerator SmokeSession()
        {
            yield return BootStep("1");
            yield return Guarded(SmokeStep2, "2", "Continue, screenshot, back to the menu");
        }

        private static IEnumerator SmokeStep2()
        {
            BeginStep("2", "Continue, screenshot, back to the menu");
            yield return Shot("menu");
            yield return ContinueFromMenu("Continue");
            if (_fatal)
            {
                EndStep();
                yield break;
            }

            yield return Shot("room");
            yield return ReturnToMenuThroughPause();
            EndStep();
        }

        // =========================================================================================
        // pr28: Continue / Load Game into level 2, news, portal both ways, credits
        // =========================================================================================

        private static IEnumerator Pr28Session1()
        {
            yield return BootStep("1");
            yield return Guarded(Pr28News, "2", "Main menu news: only Must be Feng Shui");
            yield return Guarded(Pr28Continue, "3", "Continue loads the saved level's room");
            yield return Guarded(Pr28LoadGame, "4", "Back to the menu, Load Game loads the same room");
            yield return Guarded(Pr28PortalAway, "5", "Portal to the other level");
            yield return Guarded(Pr28ContinueOther, "6", "Menu, Continue loads the other level's room");
            yield return Guarded(Pr28PortalBack, "7", "Portal back");
            yield return Guarded(Pr28Credits, "8", "Credits card, any key back to the menu");
        }

        private static IEnumerator Pr28News()
        {
            BeginStep("2", "Main menu news: only Must be Feng Shui");

            // A known state for the pause menu's questions; PlayerPrefs are restored at the end.
            SetAutoSave(true);

            MainMenuNewsCarousel carousel = FindAll<MainMenuNewsCarousel>().FirstOrDefault();
            if (Check(carousel != null, "News carousel exists in the menu"))
            {
                var shown = GetOr<System.Collections.IList>(carousel, "_shown", null);
                int count = shown?.Count ?? -1;
                string urls = shown == null ? "?" : string.Join(" | ", shown.Cast<object>().Select(i => GetOr<string>(i, "Url", "?")));
                Check(count == 1, $"Exactly one news item shown (got {count}: {urls})");
                Check(urls.IndexOf("Must_be_Feng_Shui", StringComparison.OrdinalIgnoreCase) >= 0, "The shown item is Must be Feng Shui");
                Check(urls.IndexOf("702155125711437860", StringComparison.Ordinal) < 0, "The 'new level coming' news is not shown");

                var prev = GetOr<VButton>(carousel, "previousButton", null);
                var next = GetOr<VButton>(carousel, "nextButton", null);
                Check((prev == null || !prev.gameObject.activeInHierarchy) && (next == null || !next.gameObject.activeInHierarchy),
                    "No previous/next arrows for a single item");
                Note("INFO", $"Carousel active {carousel.gameObject.activeInHierarchy}, texts: {ActiveTexts(carousel.gameObject)}");
            }

            CheckNoRawText(MenuView()?.gameObject, "main menu");
            yield return Shot("menu");

            // The menu in English too (Piotr plays in Polish).
            string original = LocalizationSettings.SelectedLocale?.Identifier.Code;
            yield return SetLanguage("en");
            yield return Shot("menu_en", new Vector2Int(1920, 1080));
            if (!string.IsNullOrEmpty(original))
                yield return SetLanguage(original);

            EndStep();
        }

        private static IEnumerator Pr28Continue()
        {
            BeginStep("3", "Continue loads the saved level's room");
            int level = GameLevels.Of(CurrentSave);
            SetBag("pr28.level", level);
            yield return ContinueFromMenu($"Continue (level {level})");
            if (!_fatal)
            {
                Check(RoomLevel == level, $"Room level {RoomLevel} == save level {level}");
                yield return Shot($"room_level{level}_after_continue");

                // The same moment without the UI: a room that reads darker with the HUD over it
                // than without is being dimmed by something on a canvas.
                try
                {
                    ShootNow($"room_level{level}_after_continue_world", 1280, 800, MainCamera(), withUi: false);
                }
                catch (Exception e)
                {
                    Note("INFO", $"(world-only room shot failed: {e.GetType().Name}: {e.Message})");
                }

                yield return InspectProbe("after Continue");
            }

            EndStep();
        }

        private static IEnumerator Pr28LoadGame()
        {
            BeginStep("4", "Back to the menu, Load Game loads the same room");
            int level = BagInt("pr28.level");
            yield return ReturnToMenuThroughPause();
            if (_fatal)
            {
                EndStep();
                yield break;
            }

            int slot = Slots.ActiveSlot;
            yield return LoadSlotFromMenu(slot, $"Load Game slot {slot}");
            if (!_fatal)
                Check(RoomLevel == level, $"Room level {RoomLevel} == save level {level}");

            EndStep();
        }

        private static IEnumerator Pr28PortalAway()
        {
            BeginStep("5", "Portal to the other level");
            int level = BagInt("pr28.level");
            int other = level == GameLevels.Second ? GameLevels.First : GameLevels.Second;
            yield return TravelThroughPortal(other, $"Portal {level} -> {other}");
            if (!_fatal)
            {
                yield return Shot($"room_level{other}_after_portal");
                yield return InspectProbe("after the portal");
            }

            EndStep();
        }

        private static IEnumerator Pr28ContinueOther()
        {
            BeginStep("6", "Menu, Continue loads the other level's room");
            int level = BagInt("pr28.level");
            int other = level == GameLevels.Second ? GameLevels.First : GameLevels.Second;
            yield return ReturnToMenuThroughPause();
            if (_fatal)
            {
                EndStep();
                yield break;
            }

            Check(GameLevels.Of(CurrentSave) == other, $"The save is on level {other} in the menu (is {GameLevels.Of(CurrentSave)})");
            yield return ContinueFromMenu($"Continue (level {other})");
            if (!_fatal)
            {
                Check(RoomLevel == other, $"Room level {RoomLevel} == {other}");
                yield return InspectProbe("after Continue");
            }

            EndStep();
        }

        private static IEnumerator Pr28PortalBack()
        {
            BeginStep("7", "Portal back");
            int level = BagInt("pr28.level");
            yield return TravelThroughPortal(level, $"Portal back to {level}");
            if (!_fatal)
                yield return InspectProbe("after the portal back");
            EndStep();
        }

        private static IEnumerator Pr28Credits()
        {
            BeginStep("8", "Credits card, any key back to the menu");
            yield return ReturnToMenuThroughPause();
            if (_fatal)
            {
                EndStep();
                yield break;
            }

            double t0 = Now;
            yield return ClickMenuCard(MainMenuAction.Credits, () => SceneLoaded(CreditsSceneName));
            yield return Wait(() => SceneLoaded(CreditsSceneName), 60, "Credits scene loaded");
            if (Check(_lastWaitOk, $"Credits loaded from the menu card {Now - t0:0.0} s after the click"))
            {
                yield return Sleep(3f);
                yield return Shot("credits");
                yield return LeaveCreditsWithAKey();
            }

            EndStep();
        }

        private static IEnumerator LeaveCreditsWithAKey()
        {
            yield return PressKey(Key.Space);
            yield return Wait(() => SceneLoaded(MainMenuSceneName), 15, "menu after a key on the credits");
            if (!Check(_lastWaitOk, "A key press on the credits goes back to the main menu"))
            {
                CreditsController credits = FindAny<CreditsController>();
                if (credits != null)
                {
                    Note("INFO", "Leaving the credits through CreditsController.GoToMenu instead.");
                    Call(credits, "GoToMenu");
                    yield return Wait(() => SceneLoaded(MainMenuSceneName), 30, "menu after GoToMenu");
                }
            }

            yield return Wait(MenuReady, 60, "menu ready after the credits");
            Check(_lastWaitOk, "Menu ready after the credits");
        }

        private static void Pr28Between()
        {
            BeginStep("9", "Save folder after quitting play mode");
            Note("INFO", "Save folder:\n" + ListFolder(SaveDir));

            JObject save = ParseJson(SlotFile(1));
            int level = BagInt("pr28.level");
            if (Check(save != null, "gameSave.json parses"))
            {
                Check((int?)save["CurrentLevel"] == level, $"gameSave.json CurrentLevel {(int?)save["CurrentLevel"]} == {level}");
                var levels = save["Levels"] as JObject;
                Check(levels != null && levels.Count >= 1, $"gameSave.json keeps the other level stashed ({(levels == null ? "none" : string.Join(",", levels.Properties().Select(p => p.Name)))})");
            }

            Check(Directory.GetFiles(SaveDir, "*.tmp").Length == 0, "No .tmp left behind");
            Check(Directory.GetFiles(SaveDir, "*.corrupt").Length == 0, "No .corrupt files");
            Note("INFO", "gameSaveSlots.json: " + SafeRead(IndexFile));
            EndStep();
        }

        private static IEnumerator Pr28Session2()
        {
            yield return BootStep("10");
            yield return Guarded(Pr28Session2Continue, "11", "Fresh domain: Continue into the saved level");
            yield return InspectCompare("12");
        }

        private static IEnumerator Pr28Session2Continue()
        {
            BeginStep("11", "Fresh domain: Continue into the saved level");
            int level = BagInt("pr28.level");
            Check(GameLevels.Of(CurrentSave) == level, $"Boot loads the save on level {level} (is {GameLevels.Of(CurrentSave)})");
            yield return ContinueFromMenu("Continue after a restart");
            if (!_fatal)
            {
                Check(RoomLevel == level, $"Room level {RoomLevel} == {level}");
                yield return Shot("room_after_restart");
                yield return InspectProbe("after a restart");
                yield return ReturnToMenuThroughPause();
            }

            EndStep();
        }

        // =========================================================================================
        // pr29: level 2 - pause questions, wallet after Don't save, letters, the finale to Credits
        // =========================================================================================

        private static IEnumerator Pr29Session1()
        {
            yield return BootStep("1");
            yield return Guarded(EnterLevel2, "2", "Into level 2");
            yield return Guarded(UpgradesGlance, "2b", "Upgrades screen, top and bottom, at 1280x800 and 1920x1080");
            yield return Guarded(Pr29PauseQuestions, "3", "Pause: one save question with auto-save off, localized");
            yield return Guarded(Pr29WalletAfterDontSave, "4", "Wallet after Don't save");
            yield return Guarded(Pr29LeaveQuestionAutoSaveOn, "5", "Pause with auto-save on: the old leave question");
            yield return Guarded(Pr29LetterArchive, "6", "Letter archive with every level 2 letter");
            yield return Guarded(Pr29LettersInLanguages, "7", "Level 2 letters in several languages");
            yield return Guarded(Pr29MirasHelp, "7b", "Mira's help with ten cards missing: two grids on the coffee table, or the rug");
            yield return Guarded(Pr29FileLastRegularCard, "8", "F3, then file the last ordinary card by hand");
            yield return Guarded(Pr29FinalCardInRoom, "9", "The final card lies in the room, reachable");
            yield return Guarded(Pr29FileFinalCard, "10", "Pick up the final card and file it: finale to Credits");
            yield return Guarded(Pr29AfterCredits, "11", "After the credits: menu album, Continue");
        }

        private static IEnumerator EnterLevel2()
        {
            BeginStep("2", "Into level 2");
            SetAutoSave(true);
            yield return ContinueFromMenu("Continue");
            if (!_fatal && RoomLevel != GameLevels.Second)
                yield return TravelThroughPortal(GameLevels.Second, "Portal to level 2");

            if (!_fatal)
                Check(RoomLevel == GameLevels.Second, $"In level 2 (room level {RoomLevel})");
            EndStep();
        }

        private static IEnumerator Pr29PauseQuestions()
        {
            BeginStep("3", "Pause: one save question with auto-save off, localized");
            SetAutoSave(false);
            string original = LocalizationSettings.SelectedLocale?.Identifier.Code;

            foreach (string lang in new[] { "pl", "en", "ja" })
            {
                yield return SetLanguage(lang);
                yield return OpenPause();
                if (_fatal)
                    break;

                PauseView pause = FindAny<PauseView>();
                yield return Shot($"pause_{lang}", new Vector2Int(1920, 1080), new Vector2Int(1280, 800));

                foreach (string button in new[] { "mainMenuButton", "quitButton" })
                {
                    Check(Click((VButton)Get(pause, button)), $"[{lang}] Clicked Pause > {button}");
                    ConfirmationPopupView popup = null;
                    yield return Wait(() => (popup = ShownPopup()) != null && GetOr(popup, "_acceptsBackOut", false), 10, "save question");
                    if (!Check(popup != null, $"[{lang}] {button}: a popup came up"))
                        continue;

                    yield return Sleep(0.5f);
                    int shownPopups = FindAll<ConfirmationPopupView>().Count(p => p.IsShown);
                    Check(shownPopups == 1, $"[{lang}] {button}: exactly one popup on screen ({shownPopups})");
                    Check(HasAlternate(popup), $"[{lang}] {button}: it is the save question (Save / Don't save / Cancel)");

                    string title = TextOf(GetOr<object>(popup, "titleText", null));
                    string body = TextOf(GetOr<object>(popup, "descriptionText", null));
                    string save = ButtonLabel(PopupButton(popup, "confirm"));
                    string dontSave = ButtonLabel(PopupButton(popup, "alternate"));
                    string cancel = ButtonLabel(PopupButton(popup, "decline"));
                    Note("INFO", $"[{lang}] {button} popup: title '{title}', body '{body}', buttons '{save}' / '{dontSave}' / '{cancel}'");

                    string expectedTitle = LocalizedText.Get(button == "mainMenuButton" ? "Return to main menu?" : "Quit the game?");
                    Check(title == expectedTitle, $"[{lang}] {button}: title is the localized question ('{title}' == '{expectedTitle}')");
                    Check(body == LocalizedText.Get("Auto-save is off. Do you want to save your progress before leaving?"),
                        $"[{lang}] {button}: body localized");
                    Check(save == LocalizedText.Get("Save") && dontSave == LocalizedText.Get("Don't save") && cancel == LocalizedText.Get("Cancel"),
                        $"[{lang}] {button}: button labels localized");
                    if (lang != "en")
                        Check(title != "Return to main menu?" && title != "Quit the game?" && save != "Save",
                            $"[{lang}] {button}: not English");
                    CheckNoRawText(popup.gameObject, $"save question ({lang})");

                    yield return Shot($"save_question_{button}_{lang}", new Vector2Int(1920, 1080), new Vector2Int(1280, 800));

                    Check(Click(PopupButton(popup, "decline")), $"[{lang}] {button}: clicked Cancel");
                    yield return Wait(() => !popup.IsShown, 10, "popup closed after Cancel");
                    Check(_lastWaitOk && pause.IsShown && RoomLevel == GameLevels.Second,
                        $"[{lang}] {button}: Cancel closes only the popup; pause menu still up, still in the room");
                    yield return Sleep(0.5f);
                }

                pause.Close();
                yield return Wait(() => !pause.IsShown, 10, "pause closed");
                yield return Sleep(0.5f);
            }

            if (!string.IsNullOrEmpty(original))
                yield return SetLanguage(original);
            EndStep();
        }

        private static string TextOf(object label) => label is TMP_Text text ? text.text : null;

        private static string ButtonLabel(VButton button) =>
            button == null ? null : button.GetComponentsInChildren<TMP_Text>(true).Select(t => t.text).FirstOrDefault(t => !string.IsNullOrEmpty(t));

        private static IEnumerator Pr29WalletAfterDontSave()
        {
            BeginStep("4", "Wallet after Don't save");
            SetAutoSave(false);

            IWalletService wallet = Resolve<IWalletService>();
            if (!Check(wallet != null, "Wallet service bound"))
            {
                EndStep();
                yield break;
            }

            yield return SaveNow("before earning");
            long saved = wallet.GetRealCurrencyBalance(CurrencyType.SkillPoints);

            wallet.AddRealCurrency(CurrencyType.SkillPoints, 7);
            yield return Sleep(0.5f);
            Note("INFO", $"Saved SP {saved}; after +7 (unsaved): real {wallet.GetRealCurrencyBalance(CurrencyType.SkillPoints)}, shown {wallet.GetDisplayCurrency(CurrencyType.SkillPoints).Value}");

            yield return OpenPause();
            PauseView pause = FindAny<PauseView>();
            Check(Click((VButton)Get(pause, "mainMenuButton")), "Clicked Pause > Main Menu");
            ConfirmationPopupView popup = null;
            yield return Wait(() => (popup = ShownPopup()) != null && GetOr(popup, "_acceptsBackOut", false), 10, "save question");
            if (!Check(popup != null && HasAlternate(popup), "The save question came up"))
            {
                Fatal("no save question");
                EndStep();
                yield break;
            }

            Check(Click(PopupButton(popup, "alternate")), "Clicked Don't save");
            yield return Wait(() => SceneLoaded(MainMenuSceneName), 120, "menu after Don't save");
            yield return Wait(MenuReady, 60, "menu ready");
            if (!Check(_lastWaitOk, "In the menu after Don't save"))
            {
                Fatal("never reached the menu");
                EndStep();
                yield break;
            }

            yield return ContinueFromMenu("Continue after Don't save");
            if (_fatal)
            {
                EndStep();
                yield break;
            }

            wallet = Resolve<IWalletService>();
            long real = wallet.GetRealCurrencyBalance(CurrencyType.SkillPoints);
            long shown = wallet.GetDisplayCurrency(CurrencyType.SkillPoints).Value;
            Check(real == saved, $"Real SP after Don't save + Continue is the saved {saved} (is {real})");
            Check(shown == saved, $"Shown SP after Don't save + Continue is the saved {saved} (is {shown})");

            IGameplayPanels panels = SceneResolve<IGameplayPanels>();
            panels?.ToggleUpgrades();
            yield return Sleep(1.5f);

            UpgradesView upgrades = FindAll<UpgradesView>().FirstOrDefault(v => v.IsShown);
            if (Check(upgrades != null, "Upgrades screen opened"))
            {
                string label = TextOf(GetOr<object>(upgrades, "skillPointsText", null)) ?? "(none)";
                string digits = new string(label.Where(char.IsDigit).ToArray());
                Check(digits == saved.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    $"The upgrades screen shows the saved {saved} SP (label '{label}')");
            }

            yield return Shot("upgrades_after_dont_save", new Vector2Int(1920, 1080));
            panels?.ToggleUpgrades();
            yield return Sleep(1f);

            SetAutoSave(true);
            EndStep();
        }

        private static IEnumerator Pr29LeaveQuestionAutoSaveOn()
        {
            BeginStep("5", "Pause with auto-save on: the old leave question");
            SetAutoSave(true);
            yield return OpenPause();
            PauseView pause = FindAny<PauseView>();
            Check(Click((VButton)Get(pause, "mainMenuButton")), "Clicked Pause > Main Menu");
            ConfirmationPopupView popup = null;
            yield return Wait(() => (popup = ShownPopup()) != null && GetOr(popup, "_acceptsBackOut", false), 10, "leave question");
            if (Check(popup != null, "A popup came up"))
            {
                string title = TextOf(GetOr<object>(popup, "titleText", null));
                Check(!HasAlternate(popup), "It is the leave question (no Don't save)");
                Check(title == LocalizedText.Get("Return to main menu?"), $"Title '{title}'");
                yield return Shot("leave_question_autosave_on", new Vector2Int(1920, 1080));
                Check(Click(PopupButton(popup, "decline")), "Clicked No");
                yield return Wait(() => !popup.IsShown, 10, "popup closed");
                Check(pause.IsShown && RoomLevel == GameLevels.Second, "Still paused in the room");
            }

            pause.Close();
            yield return Wait(() => !pause.IsShown, 10, "pause closed");
            yield return Sleep(0.5f);
            EndStep();
        }

        private static IEnumerator Pr29LetterArchive()
        {
            BeginStep("6", "Letter archive with every level 2 letter");

            ILetterCollection collection = Resolve<ILetterCollection>();
            ILetterArchive archive = Resolve<ILetterArchive>();
            if (!Check(collection != null && archive != null, "Letter collection and archive bound"))
            {
                EndStep();
                yield break;
            }

            foreach (LetterId id in LetterShelf.Level2)
            {
                if (!collection.IsCollected(id))
                    collection.MarkCollected(id);
            }

            yield return Sleep(1f);
            // A letter that arrived because of the marking would sit over the room; read it away.
            yield return DismissLetters();

            Check(archive.TryOpen(), "Letter archive opens");
            LetterArchiveView view = null;
            yield return Wait(() => (view = FindAll<LetterArchiveView>().FirstOrDefault(v => v.IsShown)) != null, 10, "archive view shown");
            if (!Check(view != null, "Archive view shown"))
            {
                EndStep();
                yield break;
            }

            yield return Sleep(1.2f);
            var rows = view.GetComponentsInChildren<LetterArchiveRow>(false).Where(r => r.gameObject.activeInHierarchy).ToList();
            Check(rows.Count == LetterShelf.Level2.Count, $"{rows.Count} rows for {LetterShelf.Level2.Count} level 2 letters");
            int columns = rows.Select(r => Mathf.RoundToInt(((RectTransform)r.transform).position.x)).Distinct().Count();
            Check(columns == 2, $"Rows in 2 columns (distinct x: {columns})");

            var scroll = GetOr<ScrollRect>(view, "_scroll", null);
            if (Check(scroll != null, "The shelf scrolls (ScrollRect built)"))
            {
                Scrollbar bar = scroll.verticalScrollbar;
                Check(bar != null && bar.gameObject.activeInHierarchy, "Vertical scrollbar shown");
                if (bar != null)
                {
                    var viewport = scroll.viewport != null ? scroll.viewport : (RectTransform)scroll.transform;
                    Vector3[] vp = new Vector3[4];
                    viewport.GetWorldCorners(vp);
                    Vector3[] sb = new Vector3[4];
                    ((RectTransform)bar.transform).GetWorldCorners(sb);
                    Check(sb[0].x >= vp[2].x - 1f, $"Scrollbar sits right of the rows (bar x {sb[0].x:0}, rows end {vp[2].x:0})");
                }

                yield return Shot("archive_top_pl");

                // The mouse wheel, as the event system delivers it.
                for (int i = 0; i < 30 && scroll.verticalNormalizedPosition > 0.001f; i++)
                {
                    var ped = new PointerEventData(EventSystem.current) { scrollDelta = new Vector2(0f, -1f) };
                    ExecuteEvents.Execute(scroll.gameObject, ped, ExecuteEvents.scrollHandler);
                    yield return Frames(2);
                }

                yield return Sleep(0.5f);
                Check(scroll.verticalNormalizedPosition <= 0.01f, $"The wheel scrolls to the end ({scroll.verticalNormalizedPosition:0.000})");
                LetterArchiveRow last = rows.OrderBy(r => r.transform.position.y).First();
                Check(FullyInside((RectTransform)last.transform, scroll.viewport), "The last row is fully visible at the end of the scroll");
                yield return Shot("archive_bottom_pl");

                // The rows past the authored fourteen are clones: press the very last one as the
                // mouse does and its letter must open, then hand the shelf back.
                LetterArchiveRow lastRow = rows[rows.Count - 1];
                if (Check(Click(lastRow.Button), $"Clicked the last row ({lastRow.name}) at the end of the scroll"))
                {
                    LetterView opened = null;
                    yield return Wait(() => (opened = FindAll<LetterView>().FirstOrDefault(v => v.IsShown)) != null, 8, "letter from the last row");
                    if (Check(opened != null, $"The last row opens its letter ({lastRow.name})"))
                    {
                        yield return Sleep(0.8f);
                        yield return Shot("archive_last_letter_pl");
                        yield return DismissLetters();
                        yield return Sleep(0.5f);
                        Check(view != null && view.IsShown, "The archive is still open after that letter closes");
                    }
                }
            }

            CheckNoRawText(view.gameObject, "letter archive");
            Note("INFO", "Archive texts: " + ActiveTexts(view.gameObject));
            EndStep();
        }

        private static bool FullyInside(RectTransform rect, RectTransform viewport)
        {
            if (rect == null || viewport == null)
                return false;

            Vector3[] r = new Vector3[4];
            Vector3[] v = new Vector3[4];
            rect.GetWorldCorners(r);
            viewport.GetWorldCorners(v);
            return r[0].y >= v[0].y - 1f && r[2].y <= v[2].y + 1f;
        }

        private static IEnumerator DismissLetters()
        {
            for (int i = 0; i < 20; i++)
            {
                LetterView letter = FindAll<LetterView>().FirstOrDefault(v => v.IsShown);
                if (letter == null)
                    yield break;

                var vm = GetOr<ILetterViewModel>(letter, "ViewModel", null);
                vm?.RequestClose();
                yield return Wait(() => !letter.IsShown, 5, "letter closed", quiet: true);
                yield return Sleep(0.3f);
            }
        }

        private static IEnumerator Pr29LettersInLanguages()
        {
            BeginStep("7", "Level 2 letters in several languages");

            LetterArchiveView view = FindAll<LetterArchiveView>().FirstOrDefault(v => v.IsShown);
            if (view == null)
            {
                ILetterArchive archive = Resolve<ILetterArchive>();
                archive?.TryOpen();
                yield return Wait(() => (view = FindAll<LetterArchiveView>().FirstOrDefault(v => v.IsShown)) != null, 10, "archive view shown");
            }

            if (!Check(view != null, "Archive open"))
            {
                EndStep();
                yield break;
            }

            string original = LocalizationSettings.SelectedLocale?.Identifier.Code;
            var signatures = new Dictionary<string, List<string>>();

            foreach (string lang in LocalesArg(new[] { "pl", "en", "de", "fr", "ru", "ja", "zh" }))
            {
                yield return SetLanguage(lang);
                view = FindAll<LetterArchiveView>().FirstOrDefault(v => v.IsShown);
                if (view == null)
                {
                    Check(false, $"[{lang}] archive still open after the language change");
                    break;
                }

                yield return Shot($"archive_{lang}", new Vector2Int(1280, 800));
                var vm = (ILetterArchiveViewModel)Get(view, "ViewModel");
                var sigs = new List<string>();

                for (int i = 0; i < vm.Entries.Count; i++)
                {
                    vm.Open(i);
                    LetterView letter = null;
                    yield return Wait(() => (letter = FindAll<LetterView>().FirstOrDefault(v => v.IsShown)) != null, 8, $"letter {i} shown");
                    if (!Check(letter != null, $"[{lang}] letter {i + 1} opens from the archive"))
                        continue;

                    yield return Sleep(0.8f);
                    var body = GetOr<TMP_Text>(letter, "bodyText", null);
                    var signature = GetOr<TMP_Text>(letter, "signatureText", null);
                    string sig = signature != null && signature.gameObject.activeInHierarchy ? signature.text : "(none)";
                    sigs.Add(sig);

                    if (body != null)
                    {
                        body.ForceMeshUpdate();
                        bool fits = !body.isTextOverflowing && !body.isTextTruncated;
                        Check(fits, $"[{lang}] letter {i + 1}: body fits the paper (font {body.font?.name}, size {body.fontSize:0.#}, lines {body.textInfo?.lineCount})");
                    }

                    if (signature != null && signature.gameObject.activeInHierarchy && !string.IsNullOrEmpty(signature.text))
                    {
                        signature.ForceMeshUpdate();
                        Observe(signature.textInfo.lineCount <= 1 || signature.text.Contains("\n"),
                            $"[{lang}] letter {i + 1}: signature '{signature.text.Replace("\n", "\\n")}' on {signature.textInfo.lineCount} line(s)");
                    }

                    yield return Shot($"letter{i + 1:00}_{lang}", new Vector2Int(1280, 800));

                    var letterVm = GetOr<ILetterViewModel>(letter, "ViewModel", null);
                    letterVm?.RequestClose();
                    yield return Wait(() => !letter.IsShown, 6, "letter closed");
                    yield return Sleep(0.4f);
                }

                signatures[lang] = sigs;
            }

            foreach (var kv in signatures)
                Note("INFO", $"Signatures [{kv.Key}]: {string.Join(" | ", kv.Value.Select(s => s.Replace("\n", "\\n")))}");

            // Piotr (12-16): an author's name is not translated, so every letter opened from the
            // archive is signed exactly as in English, in every language.
            if (signatures.TryGetValue("en", out List<string> en))
            {
                foreach (var kv in signatures.Where(k => k.Key != "en"))
                {
                    var differ = kv.Value
                        .Select((s, i) => (s, i))
                        .Where(p => p.i < en.Count && p.s != en[p.i])
                        .Select(p => $"letter {p.i + 1} '{p.s.Replace("\n", "\\n")}' vs '{en[p.i].Replace("\n", "\\n")}'")
                        .ToList();
                    Check(differ.Count == 0 && kv.Value.Count == en.Count,
                        $"[{kv.Key}] every signature is the English one, untranslated ({kv.Value.Count - differ.Count} of {en.Count})" +
                        (differ.Count > 0 ? ": " + string.Join("; ", differ) : ""));
                }
            }

            if (!string.IsNullOrEmpty(original))
                yield return SetLanguage(original);

            Resolve<ILetterArchive>()?.Close();
            yield return Sleep(1f);
            EndStep();
        }

        private static IEnumerator Pr29FileLastRegularCard()
        {
            BeginStep("8", "F3, then file the last ordinary card by hand");

            ICardCatalog catalog = Resolve<ICardCatalog>();
            ICardAlbum album = Resolve<ICardAlbum>();
            IPlayerStats stats = Resolve<IPlayerStats>();
            if (!Check(catalog != null && album != null && stats != null, "Catalog, album and stats bound"))
            {
                Fatal("no catalog");
                EndStep();
                yield break;
            }

            CardSetDefinition lastSet = catalog.Sets.LastOrDefault(s => s != null && s.CountsTowardCollection && s.CardCount > 0);
            Check(lastSet != null, $"Last counting set: {lastSet?.SetId}");
            var endgame = catalog.Sets.Where(s => s != null && !s.CountsTowardCollection && s.CardCount > 0).ToList();
            Check(endgame.Count == 1, $"Exactly one endgame set in the level 2 catalog ({string.Join(", ", endgame.Select(s => s.SetId))})");

            Cheats cheats = AddCheats();
            if (!Check(cheats != null, "Cheats component added and injected"))
            {
                Fatal("no cheats");
                EndStep();
                yield break;
            }

            NoteWaitingFinalCard("level2");
            double t0 = Now;
            Call(cheats, "FillAllExceptLast");
            Note("TIMING", $"FillAllExceptLast took {Now - t0:0.0} s");
            yield return Sleep(2f);

            Note("INFO", $"Stats after F3: correctly placed {stats.CorrectlyPlacedCards} / total {stats.TotalCards}");
            Dictionary<string, int> boxes = BoxCounts(out int boxCount);
            Note("INFO", $"Duplicate boxes after F3: {FormatCounts(boxes)}");
            Check(boxes.Count == boxCount, $"Every duplicate box has its own id ({boxCount} box(es), {boxes.Count} id(s))");
            SetBag("pr29.boxes", FormatCounts(boxes));
            Check(stats.CorrectlyPlacedCards == stats.TotalCards - 1,
                $"One card short of complete after F3 ({stats.CorrectlyPlacedCards} / {stats.TotalCards})");

            int lastSlot = lastSet.CardCount - 1;
            var lastRef = new CardRef(lastSet.SetId, lastSlot + 1);
            Card card = FindCard(lastRef, includeHeld: true);
            if (!Check(card != null, $"The last card {lastRef} is in the room ({Describe(card)})"))
            {
                Fatal("last card missing");
                EndStep();
                yield break;
            }

            CardHand hand = FindAny<CardHand>();
            if (!card.IsHeld)
            {
                Note("INFO", $"Hand before pickup: {hand.Cards.Count}/{hand.SlotCount}");
                Check(hand.PickUp(card), $"Picked up the last card {lastRef}");
                yield return Sleep(0.6f);
            }

            CardAlbumView view = RoomAlbum();
            yield return OpenAlbum(view);

            List<AlbumSetButton> buttons = ((List<AlbumSetButton>)Get(view, "_setButtons")).Where(b => b != null).ToList();
            AlbumSetButton setButton = buttons.FirstOrDefault(b => b.Set != null && b.Set.SetId == lastSet.SetId);
            if (!Check(setButton != null, $"The album lists {lastSet.SetId}"))
            {
                EndStep();
                yield break;
            }

            Click((VButton)Get(setButton, "button"));
            yield return Sleep(0.8f);

            var pages = (AlbumPageStrip)Get(view, "pages");
            AlbumCardSlot slot = null;
            var visible = new List<AlbumCardSlot>();
            for (int page = 0; page < Math.Max(1, pages.PageCount) && slot == null; page++)
            {
                pages.GoToPage(page, immediately: true);
                yield return Frames(3);
                visible.Clear();
                pages.CollectVisibleSlots(visible);
                slot = visible.FirstOrDefault(s => s.PageSetId == lastSet.SetId && s.SlotIndex == lastSlot);
            }

            if (!Check(slot != null && slot.IsEmpty, $"Found the empty slot {lastSet.SetId}[{lastSlot}] on page {pages.PageIndex + 1}/{pages.PageCount}"))
            {
                EndStep();
                yield break;
            }

            yield return Shot("album_last_slot", new Vector2Int(1920, 1080));
            bool filed = false;
            yield return DragFromHandOntoSlot(view, card, slot, r => filed = r);
            Check(filed, "The last ordinary card filed by drag into its slot");
            yield return Sleep(1.5f);
            Check(stats.CorrectlyPlacedCards >= stats.TotalCards, $"Collection complete ({stats.CorrectlyPlacedCards} / {stats.TotalCards})");

            yield return CloseAlbum(view);
            EndStep();
        }

        private static EpilogueCard FinalCardInRoom() => FindAll<EpilogueCard>().FirstOrDefault();

        /// <summary>Stored cards per duplicate box id in the loaded room; boxCount is how many boxes there are.</summary>
        private static Dictionary<string, int> BoxCounts(out int boxCount)
        {
            var counts = new Dictionary<string, int>();
            List<CardStackContainer> boxes = CardStackContainer.All
                .Where(b => b != null && b.gameObject.scene.IsValid() && b.gameObject.scene.isLoaded).ToList();
            boxCount = boxes.Count;
            foreach (CardStackContainer box in boxes)
            {
                string id = string.IsNullOrEmpty(box.ContainerId) ? "(no id)" : box.ContainerId;
                int stored = box.GetComponentsInChildren<Card>(false).Count(c => c != null && CardStackContainer.IsStored(c));
                counts.TryGetValue(id, out int before);
                counts[id] = before + stored;
            }

            return counts;
        }

        private static string FormatCounts(Dictionary<string, int> counts) =>
            string.Join(";", counts.OrderBy(k => k.Key, StringComparer.Ordinal).Select(k => $"{k.Key}={k.Value}"));

        /// <summary>
        /// After a load: every box keeps its own id, holds what it held when the game was saved
        /// (as counted after F3), and the load neither refused an id nor dropped a boxed card in the room.
        /// </summary>
        private static IEnumerator CheckBoxesRestored(string when, int clashesBefore, int missesBefore)
        {
            yield return Sleep(1f);
            Dictionary<string, int> now = BoxCounts(out int boxCount);
            string actual = FormatCounts(now);
            Check(now.Count == boxCount, $"Every duplicate box has its own id {when} ({boxCount} box(es), {now.Count} id(s))");
            string expected = Bag("pr29.boxes", string.Empty);
            if (!string.IsNullOrEmpty(expected))
                Check(actual == expected, $"Boxed duplicates restored {when}: {actual} (saved: {expected})");
            else
                Note("INFO", $"Duplicate boxes {when}: {actual}");

            Check(_boxIdClashes == clashesBefore, $"No 'more than one container uses id' error {when} ({_boxIdClashes - clashesBefore})");
            Check(_boxRestoreMisses == missesBefore, $"No boxed card put back in the room {when} ({_boxRestoreMisses - missesBefore})");
        }

        private static IEnumerator Pr29FinalCardInRoom()
        {
            BeginStep("9", "The final card lies in the room, reachable");
            yield return FinalCardChecks("level2");
            EndStep();
        }

        /// <summary>The released final card: in the save, on the floor, reachable from where the player can stand.</summary>
        private static IEnumerator FinalCardChecks(string tag)
        {
            EpilogueCard epilogue = null;
            yield return Wait(() => (epilogue = FinalCardInRoom()) != null && epilogue.IsReleased, 15, "final card released");
            if (!Check(epilogue != null && epilogue.IsReleased, "The final card was released when the collection completed"))
            {
                Fatal("final card never released");
                yield break;
            }

            Check(CurrentSave.EpilogueCardReleased, "save.EpilogueCardReleased set");
            yield return Sleep(2.5f);

            Card card = epilogue.GetComponent<Card>();
            Vector3 at = epilogue.transform.position;
            Note("INFO", $"Final card {Describe(card)}, active {epilogue.gameObject.activeInHierarchy}");
            Check(epilogue.gameObject.activeInHierarchy, "The final card is active in the room");

            Collider[] own = epilogue.GetComponentsInChildren<Collider>(true);
            Check(own.Any(c => c.enabled), $"The final card has an enabled collider ({own.Length})");
            Bounds bounds = own.Length > 0 ? own[0].bounds : new Bounds(at, Vector3.one * 0.01f);
            foreach (Collider c in own)
                bounds.Encapsulate(c.bounds);

            // The floor under it: the first thing below that is not the card itself.
            RaycastHit[] down = Physics.RaycastAll(at + Vector3.up * 0.6f, Vector3.down, 3f, ~0, QueryTriggerInteraction.Ignore)
                .OrderBy(h => h.distance).ToArray();
            RaycastHit floor = down.FirstOrDefault(h => h.collider != null && !own.Contains(h.collider) && h.collider.GetComponentInParent<Card>() == null);
            if (floor.collider != null)
            {
                float gap = bounds.min.y - floor.point.y;
                Note("INFO", $"Under the final card: '{PathOf(floor.collider.transform)}' at y {floor.point.y:0.###}; card bottom {bounds.min.y:0.###}, top {bounds.max.y:0.###} (gap {gap * 100f:0.0} cm)");
                Check(gap > -0.01f && gap < 0.05f, $"The final card rests on the surface under it (gap {gap * 100f:0.0} cm)");
            }
            else
            {
                Check(false, "Something is under the final card");
            }

            yield return Sleep(2f);
            Check((epilogue.transform.position - at).magnitude < 0.01f, $"The final card stays put ({F(at)} -> {F(epilogue.transform.position)})");
            FinalCardPlacementChecks(tag, epilogue, card, bounds);

            // Reachable: from a spot the player can stand at, at eye height, a pick ray hits it first.
            Camera cam = MainCamera();
            float eyeY = cam != null ? cam.transform.position.y : at.y + 1.5f;
            Vector3? eye = FindViewpoint(at, eyeY, own, out string why);
            if (Check(eye.HasValue, $"The final card can be aimed at from a free spot at eye height ({why})"))
            {
                ShootFrom($"{tag}_final_card_in_room", eye.Value, bounds.center);
                Vector3 far = eye.Value + (eye.Value - bounds.center).normalized * 1.2f;
                far.y = eyeY;
                ShootFrom($"{tag}_final_card_wide", far, bounds.center);
            }
        }

        /// <summary>
        /// A spot at eye height around a target, where the camera's collision sphere fits and a pick
        /// ray (WorldPick, triggers included, other cards ignored) reaches the target first.
        /// </summary>
        private static Vector3? FindViewpoint(Vector3 target, float eyeY, Collider[] own, out string why)
        {
            int pick = Vesolovsky.Game.Utils.GameLayers.WorldPick;
            why = "no free spot";
            foreach (float radius in new[] { 0.9f, 1.3f, 0.6f, 1.8f, 2.5f })
            {
                for (int i = 0; i < 24; i++)
                {
                    float a = i * Mathf.PI * 2f / 24f;
                    var eye = new Vector3(target.x + Mathf.Cos(a) * radius, eyeY, target.z + Mathf.Sin(a) * radius);
                    if (Physics.CheckSphere(eye, 0.15f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                        continue;

                    Vector3 dir = target - eye;
                    RaycastHit[] hits = Physics.RaycastAll(eye, dir.normalized, dir.magnitude + 0.3f, pick, QueryTriggerInteraction.Collide)
                        .OrderBy(h => h.distance).ToArray();
                    foreach (RaycastHit h in hits)
                    {
                        if (own.Contains(h.collider))
                        {
                            why = $"from {F(eye)}, {radius:0.0} m away";
                            return eye;
                        }

                        Card other = h.collider.GetComponentInParent<Card>();
                        if (other != null)
                            continue;

                        why = $"blocked by '{PathOf(h.collider.transform)}'{(h.collider.isTrigger ? " (trigger)" : "")}";
                        break;
                    }
                }
            }

            return null;
        }

        private static IEnumerator Pr29FileFinalCard()
        {
            BeginStep("10", "Pick up the final card and file it: finale to Credits");
            yield return PickUpAndFileFinalCard(expectCredits: true);
            EndStep();
        }

        private static IEnumerator PickUpAndFileFinalCard(bool expectCredits)
        {
            EpilogueCard epilogue = FinalCardInRoom();
            Card card = epilogue != null ? epilogue.GetComponent<Card>() : null;
            if (!Check(card != null, "The final card is a card"))
            {
                Fatal("no final card");
                yield break;
            }

            int warningsBefore = WarningTotal();
            CardHand hand = FindAny<CardHand>();
            // Level 2: picked up the way a player does it, with a click from where a pad could aim
            // at it too. Level 1 keeps the direct pickup (its card is not what PR #37 changed).
            if (expectCredits)
                yield return ClickFinalCard(card, hand);
            if (!card.IsHeld)
                Check(hand.PickUp(card), $"Picked up the final card ({hand.Cards.Count}/{hand.SlotCount} in hand)");
            yield return Sleep(2f);
            yield return FinalCardCloseUp(card, hand, strict: expectCredits);

            bool certificateUp = FindAll<Letter>().Any(l => l.IsCertificate && l.gameObject.activeInHierarchy);
            bool certificateQueued = CurrentSave.PendingLetters?.Contains(LetterId.CertificateLetter.ToString()) == true;
            Note("INFO", $"After picking up the final card: certificate letter shown {certificateUp}, queued {certificateQueued}, warnings +{WarningTotal() - warningsBefore}");
            if (expectCredits)
            {
                Check(!certificateUp && !certificateQueued, "No certificate letter on level 2");
                Check(WarningTotal() == warningsBefore, $"No warnings from picking up the final card (+{WarningTotal() - warningsBefore})");
            }
            else
            {
                Check(certificateUp || certificateQueued, "The certificate letter comes with the final card on level 1");
            }

            CardAlbumView view = RoomAlbum();
            yield return OpenAlbum(view);
            var layout = (AlbumFinalCardLayout)Get(view, "finalLayout");
            yield return Wait(() => layout != null && layout.AwaitingSlot != null, 5, "final layout awaiting the card");
            if (!Check(layout != null && layout.gameObject.activeInHierarchy && layout.AwaitingSlot != null, "The album opens on the closing spread with its slot waiting"))
            {
                Fatal("no closing spread");
                yield break;
            }

            yield return Shot("closing_spread");
            CheckCover(layout, "Closing spread");
            bool filed = false;
            yield return DragFromHandOntoSlot(view, card, layout.AwaitingSlot ?? (AlbumCardSlot)Get(layout, "slot"), r => filed = r);
            Check(filed && layout.IsSealed, $"Final card filed; the finale sealed the album (filed {filed}, sealed {layout.IsSealed})");

            IEndgameRecord record = Resolve<IEndgameRecord>();
            Check(record != null && record.IsRecorded, "The ending is recorded");

            double t0 = Now;
            if (expectCredits)
            {
                yield return Sleep(8f);
                yield return Shot("finale_stats", new Vector2Int(1920, 1080));
                yield return Wait(() => SceneLoaded(CreditsSceneName), 90, "Credits after the finale");
                if (Check(_lastWaitOk, $"The finale rolls the Credits ({Now - t0:0.0} s after filing)"))
                {
                    yield return Sleep(3f);
                    yield return Shot("credits_after_finale");
                }
            }
            else
            {
                yield return Wait(() => !layout.IsSealed, 90, "album handed back");
                Check(_lastWaitOk && RoomLevel == GameLevels.First, $"Level 1: the album is handed back, no Credits ({Now - t0:0.0} s; scene {ActiveSceneName})");
                yield return Shot("level1_finale_done");
                yield return CloseAlbum(view);
                LevelPortal portal = PortalTo(GameLevels.Second);
                yield return Wait(() => portal != null && GetOr(portal, "_open", false), 15, "portal opens");
                Check(_lastWaitOk, "Level 1: the portal to level 2 opens once the album is closed");
                yield return Sleep(2f);
                Camera cam = MainCamera();
                if (portal != null && cam != null)
                    ShootFrom("level1_portal_open", cam.transform.position, portal.transform.position);
            }
        }

        private static int WarningTotal()
        {
            lock (FileGate)
                return WarningCounts.Values.Sum();
        }

        private static IEnumerator Pr29AfterCredits()
        {
            BeginStep("11", "After the credits: menu album, Continue");
            if (!SceneLoaded(CreditsSceneName))
            {
                Check(false, "On the Credits (precondition)");
                EndStep();
                yield break;
            }

            yield return LeaveCreditsWithAKey();
            if (!MenuReady())
            {
                Fatal("no menu after the credits");
                EndStep();
                yield break;
            }

            Check(GameLevels.Of(CurrentSave) == GameLevels.Second, $"The save is still on level 2 ({GameLevels.Of(CurrentSave)})");
            Check(CurrentSave.Endgame != null, "The level 2 ending is in the save");
            yield return Shot("menu_after_ending");

            yield return MenuAlbumMemento("menu_album_after_level2");

            int clashes = _boxIdClashes, misses = _boxRestoreMisses;
            yield return ContinueFromMenu("Continue after the ending");
            if (!_fatal)
            {
                yield return CheckBoxesRestored("after Continue", clashes, misses);
                EpilogueCard epilogue = FinalCardInRoom();
                Card finalCard = epilogue != null ? epilogue.GetComponent<Card>() : null;
                bool lyingAbout = finalCard != null && finalCard.gameObject.activeInHierarchy && !finalCard.IsHeld;
                Check(!lyingAbout, $"The filed final card is not lying in the room again ({Describe(finalCard)})");
                LevelPortal back = PortalTo(GameLevels.First);
                Check(back != null && GetOr(back, "_open", false), "The portal back to level 1 is open");
                yield return PortalHintCheck(back, GameLevels.First, "Level 2 portal back, after the ending", withPad: true);
                yield return Shot("level2_after_ending");
                yield return ReturnToMenuThroughPause();
            }

            EndStep();
        }

        private static IEnumerator MenuAlbumMemento(string shot)
        {
            yield return ClickMenuCard(MainMenuAction.Album, () => FindAll<CardAlbumView>().Any(v => v.IsShown));
            CardAlbumView menuAlbum = null;
            yield return Wait(() => (menuAlbum = FindAll<CardAlbumView>().FirstOrDefault(v => v.IsShown)) != null && GetOr(menuAlbum, "_isSetUp", false), 20, "menu album shown");
            if (!Check(menuAlbum != null, "Menu album opened"))
                yield break;

            yield return Sleep(1.5f);
            var layout = (AlbumFinalCardLayout)Get(menuAlbum, "finalLayout");
            bool memento = layout != null && layout.gameObject.activeInHierarchy;
            Check(memento, "The menu album opens on the finished closing spread");
            if (memento)
                CheckCover(layout, "Menu album memento");
            var see = layout != null ? GetOr<VButton>(layout, "seeCollectionButton", null) : null;
            Check(see != null && see.gameObject.activeInHierarchy, "It offers See Collection");
            CheckNoRawText(menuAlbum.gameObject, "menu album memento");
            yield return Shot(shot);

            if (see != null && Click(see))
            {
                yield return Sleep(1.2f);
                yield return Shot(shot + "_collection", new Vector2Int(1920, 1080));
            }

            VButton close = GetOr<VButton>(menuAlbum, "closeButton", null);
            Check(Click(close), "Closed the menu album");
            yield return Wait(() => menuAlbum == null || !menuAlbum.IsShown, 10, "menu album closed");
            yield return Wait(MenuReady, 20, "menu ready");
            yield return Sleep(0.5f);
        }

        private static void Pr29Between()
        {
            BeginStep("12", "Save on disk after the level 2 ending");
            Note("INFO", "Save folder:\n" + ListFolder(SaveDir));
            JObject save = ParseJson(SlotFile(1));
            if (Check(save != null, "gameSave.json parses"))
            {
                Check((int?)save["CurrentLevel"] == 2, $"CurrentLevel 2 ({save["CurrentLevel"]})");
                Check(save["Endgame"] != null && save["Endgame"].Type != JTokenType.Null, "Level 2 Endgame recorded on disk");
                Check((bool?)save["EpilogueCardReleased"] == true, "EpilogueCardReleased on disk");
                var level1 = (save["Levels"] as JObject)?["1"] as JObject;
                Check(level1 != null && level1["Endgame"] != null && level1["Endgame"].Type != JTokenType.Null, "Level 1's ending still stashed");
            }

            EndStep();
        }

        private static IEnumerator Pr29Session2()
        {
            yield return BootStep("13");
            yield return Guarded(Pr29Session2Body, "14", "Fresh start after the ending: Continue, album");
        }

        private static IEnumerator Pr29Session2Body()
        {
            BeginStep("14", "Fresh start after the ending: Continue, album");
            Check(GameLevels.Of(CurrentSave) == 2 && CurrentSave.Endgame != null, "Boot: level 2 save with its ending");
            yield return MenuAlbumMemento("menu_album_after_restart");
            int clashes = _boxIdClashes, misses = _boxRestoreMisses;
            yield return ContinueFromMenu("Continue after a restart");
            if (!_fatal)
            {
                yield return CheckBoxesRestored("after a restart", clashes, misses);
                CardAlbumView album = RoomAlbum();
                yield return OpenAlbum(album);
                yield return Shot("room_album_after_restart");
                yield return CloseAlbum(album);
                yield return ReturnToMenuThroughPause();
            }

            EndStep();
        }

        // =========================================================================================
        // level1: new game -> level 1 finale -> portal -> first visit to level 2 -> restart
        // =========================================================================================

        private static IEnumerator Level1Session1()
        {
            yield return BootStep("1");
            yield return Guarded(Level1NewGame, "2", "New Game in an empty slot (Classic)");
            yield return Guarded(Level1Fill, "3", "F3, file the last ordinary card");
            yield return Guarded(Level1FinalCardInRoom, "4", "The level 1 final card slides out, reachable");
            yield return Guarded(Level1Finale, "5", "File the final card: album handed back, portal opens");
            yield return Guarded(Level1ToLevel2, "6", "Through the portal: first visit to level 2");
        }

        private static IEnumerator Level1NewGame() => NewGameStep("2", "level1.slot");

        /// <summary>New Game in the first empty slot, Classic, into level 1; the slot goes into the bag.</summary>
        private static IEnumerator NewGameStep(string id, string bagKey)
        {
            BeginStep(id, "New Game in an empty slot (Classic)");
            SetAutoSave(true);

            yield return ClickMenuCard(MainMenuAction.NewGame, () => SlotsView() != null);
            yield return Wait(SlotsViewReady, 30, "slot popup ready");
            if (!Check(_lastWaitOk, "New Game slot popup ready"))
            {
                Fatal("no slot popup");
                EndStep();
                yield break;
            }

            SaveSlotsView view = SlotsView();
            SaveSlotCard[] cards = (SaveSlotCard[])Get(view, "slotCards");
            SaveSlotCard empty = cards.FirstOrDefault(c => c.IsEmpty);
            if (!Check(empty != null, "An empty slot exists"))
            {
                Fatal("no empty slot");
                EndStep();
                yield break;
            }

            SetBag(bagKey, empty.Slot);
            Check(Click(empty.Button), $"Clicked empty slot {empty.Slot}");
            yield return Wait(() => Get(view, "_page").ToString() == "Modes" && !GetOr(view, "_pageTransition", true), 10, "modes page");
            yield return Shot("new_game_modes");

            GameModeTile classic = ((GameModeTile[])Get(view, "modeTiles")).FirstOrDefault(t => t.Mode == GameMode.Classic);
            double t0 = Now;
            Check(Click(classic != null ? classic.Button : null), "Clicked Classic");
            // The new save is written first; only then does the menu start to leave. Until it does,
            // the menu is still up and not leaving, which WaitForRoom would read as "nothing happened".
            yield return Wait(() => MenuLeaving() || !SceneLoaded(MainMenuSceneName) || SceneLoaded(GameLevels.SceneName(GameLevels.First)),
                60, "new game leaving the menu");
            yield return WaitForRoom(GameLevels.SceneName(GameLevels.First), t0, "New Game");
            if (!_fatal)
            {
                Check(Slots.ActiveSlot == empty.Slot && GameLevels.Of(CurrentSave) == 1, $"Slot {Slots.ActiveSlot}, level {GameLevels.Of(CurrentSave)}");
                yield return Shot("level1_new_game");
            }

            EndStep();
        }

        private static IEnumerator Level1Fill()
        {
            BeginStep("3", "F3, file the last ordinary card");

            ICardCatalog catalog = Resolve<ICardCatalog>();
            IPlayerStats stats = Resolve<IPlayerStats>();
            CardSetDefinition lastSet = catalog.Sets.LastOrDefault(s => s != null && s.CountsTowardCollection && s.CardCount > 0);
            Cheats cheats = AddCheats();
            if (!Check(cheats != null && lastSet != null, $"Cheats ready; last counting set {lastSet?.SetId}"))
            {
                Fatal("no cheats");
                EndStep();
                yield break;
            }

            NoteWaitingFinalCard("level1");
            Call(cheats, "FillAllExceptLast");
            yield return Sleep(2f);
            Check(stats.CorrectlyPlacedCards == stats.TotalCards - 1, $"One short after F3 ({stats.CorrectlyPlacedCards} / {stats.TotalCards})");
            NoteMirasWording("Level 1");

            // The last one through the cheat's own filing path (the drag is tested on level 2).
            ICardAlbum album = Resolve<ICardAlbum>();
            int lastSlot = lastSet.CardCount - 1;
            var lastRef = new CardRef(lastSet.SetId, lastSlot + 1);
            Card card = FindCard(lastRef);
            Check(card != null, $"Last card {lastRef} in the room ({Describe(card)})");
            Call(cheats, "FileCorrect", lastSet.SetId, lastSlot, BuildSceneCardsFor(card, lastRef));
            yield return Sleep(1.5f);
            Check(stats.CorrectlyPlacedCards >= stats.TotalCards, $"Collection complete ({stats.CorrectlyPlacedCards} / {stats.TotalCards})");
            EndStep();
        }

        private static Dictionary<CardRef, Card> BuildSceneCardsFor(Card card, CardRef key)
        {
            var map = new Dictionary<CardRef, Card>();
            if (card != null)
                map[key] = card;
            return map;
        }

        private static IEnumerator Level1FinalCardInRoom()
        {
            BeginStep("4", "The level 1 final card slides out, reachable");
            yield return FinalCardChecks("level1");
            EndStep();
        }

        private static IEnumerator Level1Finale()
        {
            BeginStep("5", "File the final card: album handed back, portal opens");
            yield return PickUpAndFileFinalCard(expectCredits: false);
            yield return DismissLetters();
            EndStep();
        }

        private static IEnumerator Level1ToLevel2()
        {
            BeginStep("6", "Through the portal: first visit to level 2");
            yield return TravelThroughPortal(GameLevels.Second, "Portal 1 -> 2 (first visit)");
            if (!_fatal)
            {
                GameSave save = CurrentSave;
                Check((save.Album?.Count ?? 0) == 0, $"Level 2 starts with an empty album ({save.Album?.Count})");
                Check(save.EpilogueCardReleased == false && save.Endgame == null, "Level 2 starts unfinished");
                yield return Shot("level2_first_visit");
                IGameplayPanels panels = SceneResolve<IGameplayPanels>();
                panels?.ToggleUpgrades();
                yield return Sleep(1.5f);
                yield return Shot("level2_first_visit_upgrades");
                panels?.ToggleUpgrades();
                yield return Sleep(1f);
                yield return ReturnToMenuThroughPause();
            }

            EndStep();
        }

        private static void Level1Between()
        {
            BeginStep("7", "Save folder after the first session");
            int slot = BagInt("level1.slot", 2);
            JObject save = ParseJson(SlotFile(slot));
            if (Check(save != null, $"Slot {slot} save parses"))
            {
                Check((int?)save["CurrentLevel"] == 2, $"CurrentLevel 2 ({save["CurrentLevel"]})");
                var level1 = (save["Levels"] as JObject)?["1"] as JObject;
                Check(level1 != null && level1["Endgame"] != null && level1["Endgame"].Type != JTokenType.Null, "Level 1 ending stashed");
            }

            Note("INFO", "gameSaveSlots.json: " + SafeRead(IndexFile));
            EndStep();
        }

        private static IEnumerator Level1Session2()
        {
            yield return BootStep("8");
            yield return Guarded(Level1Session2Body, "9", "Continue on level 2, portal back to level 1");
        }

        private static IEnumerator Level1Session2Body()
        {
            BeginStep("9", "Continue on level 2, portal back to level 1");
            Check(Slots.ActiveSlot == BagInt("level1.slot", 2), $"Boot lands on the last-played slot {Slots.ActiveSlot}");
            yield return ContinueFromMenu("Continue (level 2)");
            if (!_fatal)
                yield return TravelThroughPortal(GameLevels.First, "Portal 2 -> 1");
            if (!_fatal)
            {
                GameSave save = CurrentSave;
                Check(save.Endgame != null && save.EpilogueCardReleased, "Level 1 is still finished after the trip");
                LevelPortal on = PortalTo(GameLevels.Second);
                Check(on != null && GetOr(on, "_open", false), "Level 1's portal is open on arrival");
                yield return Shot("level1_back_from_level2");
                yield return ReturnToMenuThroughPause();
            }

            EndStep();
        }

        // =========================================================================================
        // Helpers
        // =========================================================================================

        private static JObject ParseJson(string path)
        {
            try
            {
                return path != null && File.Exists(path) ? JObject.Parse(File.ReadAllText(path)) : null;
            }
            catch (Exception)
            {
                return null;
            }
        }
    }
}
