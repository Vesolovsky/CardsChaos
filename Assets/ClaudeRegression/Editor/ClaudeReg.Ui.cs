using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using CardsChaos.Cards;
using TMPro;
using UnityEngine;
using UnityEngine.Localization;
using UnityEngine.Localization.Settings;
using UnityEngine.UI;
using Vesolovsky.Core.Localization;
using Vesolovsky.Core.Services;
using Vesolovsky.Core.UISystem.UIComponents;
using Vesolovsky.Game.Letters;
using Vesolovsky.Game.Services.Hud;
using Vesolovsky.Game.Views;
using Vesolovsky.Game.Views.Album;
using Vesolovsky.Game.Views.MainMenu;

namespace ClaudeRegression
{
    /// <summary>
    /// The "ui" plan: every screen of the menu and of the level 2 room in every language, at the
    /// Steam Deck's 1280x800 and at 1920x1080 (and ultrawide and 720p for four languages). Every
    /// shot measures its labels (cut, overflowing, off screen, missing glyphs, overlapping other
    /// labels - the FIT lines), and every text that reads the same as in English is listed in
    /// untranslated.txt for a look.
    /// </summary>
    public static partial class ClaudeReg
    {
        private static readonly Dictionary<string, string> EnglishTexts = new Dictionary<string, string>();
        private static readonly Dictionary<string, int> SameAsEnglish = new Dictionary<string, int>();

        private static IEnumerator UiSession()
        {
            yield return BootStep("1");
            yield return Guarded(UiMenus, "2", "Menu screens in every language");
            yield return Guarded(UiRoom, "3", "Level 2 room screens in every language");
        }

        private static Vector2Int[] UiSizes(string code)
        {
            if (!string.IsNullOrWhiteSpace(Arg("-claudeRes")))
                return ShotSizes();

            var sizes = new List<Vector2Int> { new Vector2Int(1920, 1080), new Vector2Int(1280, 800) };
            if (code == "en" || code == "de" || code == "ru" || code == "ja")
            {
                sizes.Add(new Vector2Int(2560, 1080));
                sizes.Add(new Vector2Int(1280, 720));
            }

            return sizes.ToArray();
        }

        /// <summary>Remembers the English texts of a screen; in another language lists the ones still the same.</summary>
        private static void RecordTexts(string screen, GameObject root, string code)
        {
            if (root == null)
                return;

            foreach (TMP_Text text in root.GetComponentsInChildren<TMP_Text>(false))
            {
                if (!IsVisible(text) || string.IsNullOrWhiteSpace(text.text))
                    continue;

                string key = screen + "|" + PathOf(text.transform);
                string value = text.text.Trim();
                if (code == "en")
                {
                    EnglishTexts[key] = value;
                    continue;
                }

                if (!EnglishTexts.TryGetValue(key, out string english) || english != value || value.Count(char.IsLetter) < 4)
                    continue;

                SameAsEnglish.TryGetValue(code, out int n);
                SameAsEnglish[code] = n + 1;
                Append("untranslated.txt", $"{code}\t{screen}\t{PathOf(text.transform)}\t{value.Replace("\n", "\\n")}");
            }
        }

        // =========================================================================================
        // Menu
        // =========================================================================================

        private static IEnumerator UiMenus()
        {
            BeginStep("2", "Menu screens in every language");
            string original = LocalizationSettings.SelectedLocale?.Identifier.Code;
            SetBag("ui.original", original ?? "");

            // English first: it is what the other languages are compared with.
            List<string> codes = LocalesArg(AllLocales).ToList();
            if (codes.Remove("en"))
                codes.Insert(0, "en");

            foreach (string code in codes)
            {
                yield return SetLanguage(code);
                yield return Wait(MenuReady, 20, "menu ready", quiet: true);
                Vector2Int[] sizes = UiSizes(code);

                MainMenuView menu = MenuView();
                CheckNoRawText(menu?.gameObject, $"main menu [{code}]");
                RecordTexts("menu", menu?.gameObject, code);
                yield return Shot($"menu_{code}", sizes);

                yield return UiSettings(code, sizes, inRoom: false);

                // New Game: the slots, then the modes.
                yield return ClickMenuCard(MainMenuAction.NewGame, () => SlotsView() != null);
                yield return Wait(SlotsViewReady, 20, "slot popup ready");
                SaveSlotsView slots = SlotsView();
                if (Check(_lastWaitOk && slots != null, $"[{code}] New Game slots shown"))
                {
                    RecordTexts("new_game_slots", slots.gameObject, code);
                    CheckNoRawText(slots.gameObject, $"New Game slots [{code}]");
                    yield return Shot($"new_game_slots_{code}", sizes);

                    // A slot holding a game asks first: "Overwrite slot N?", Confirm / Cancel.
                    SaveSlotCard taken = ((SaveSlotCard[])Get(slots, "slotCards"))
                        .FirstOrDefault(c => c.IsOccupied && c.IsClickable);
                    if (taken != null && Click(taken.Button))
                    {
                        ConfirmationPopupView ask = null;
                        yield return Wait(() => (ask = ShownPopup()) != null, 8, "overwrite question");
                        if (Check(ask != null, $"[{code}] New Game on slot {taken.Slot} asks before overwriting"))
                        {
                            yield return Sleep(0.5f);
                            RecordTexts("new_game_overwrite", ask.gameObject, code);
                            CheckNoRawText(ask.gameObject, $"overwrite question [{code}]");
                            Note("INFO", $"[{code}] overwrite question: {PopupTexts(ask)}");
                            CheckPopupButtonRoom(ask, code, "overwrite question");
                            yield return Shot($"new_game_overwrite_{code}", sizes);
                            Click(PopupButton(ask, "decline"));
                            yield return Wait(() => !ask.IsShown || GetOr(ask, "_answered", false), 8, "overwrite question answered", quiet: true);
                            yield return Sleep(0.5f);
                        }
                    }

                    SaveSlotCard empty = ((SaveSlotCard[])Get(slots, "slotCards")).FirstOrDefault(c => c.IsEmpty);
                    if (empty != null && Click(empty.Button))
                    {
                        SaveSlotsView view = slots;
                        yield return Wait(() => Get(view, "_page").ToString() == "Modes" && !GetOr(view, "_pageTransition", true), 10, "modes page");
                        yield return Sleep(0.4f);
                        RecordTexts("new_game_modes", slots.gameObject, code);
                        CheckNoRawText(slots.gameObject, $"New Game modes [{code}]");
                        yield return Shot($"new_game_modes_{code}", sizes);
                    }

                    yield return CloseSlots(slots);
                }

                // Load Game.
                yield return ClickMenuCard(MainMenuAction.LoadGame, () => SlotsView() != null);
                yield return Wait(SlotsViewReady, 20, "load popup ready");
                slots = SlotsView();
                if (Check(_lastWaitOk && slots != null, $"[{code}] Load Game shown"))
                {
                    RecordTexts("load_game", slots.gameObject, code);
                    CheckNoRawText(slots.gameObject, $"Load Game [{code}]");
                    yield return Shot($"load_game_{code}", sizes);
                    yield return CloseSlots(slots);
                }

                // The album as a display case.
                yield return ClickMenuCard(MainMenuAction.Album, () => FindAll<CardAlbumView>().Any(v => v.IsShown));
                CardAlbumView album = null;
                yield return Wait(() => (album = FindAll<CardAlbumView>().FirstOrDefault(v => v.IsShown)) != null && GetOr(album, "_isSetUp", false), 20, "menu album shown");
                if (Check(album != null, $"[{code}] Menu album shown"))
                {
                    yield return Sleep(1.2f);
                    RecordTexts("menu_album", album.gameObject, code);
                    CheckNoRawText(album.gameObject, $"menu album [{code}]");
                    yield return Shot($"menu_album_{code}", sizes);
                    Click(GetOr<VButton>(album, "closeButton", null));
                    yield return Wait(() => album == null || !album.IsShown, 10, "menu album closed");
                    yield return Wait(MenuReady, 20, "menu ready", quiet: true);
                }

                // The credits: every line of the roll passes the skip hint's corner on its way up.
                yield return ClickMenuCard(MainMenuAction.Credits, () => SceneLoaded(CreditsSceneName));
                yield return Wait(() => SceneLoaded(CreditsSceneName), 60, "Credits scene loaded");
                if (Check(_lastWaitOk, $"[{code}] Credits shown"))
                {
                    yield return Sleep(2.5f);
                    yield return Shot($"credits_{code}", sizes);
                    yield return LeaveCreditsWithAKey();
                }

                yield return Sleep(0.3f);
            }

            foreach (KeyValuePair<string, int> kv in SameAsEnglish.OrderBy(k => k.Key))
                Note("INFO", $"[{kv.Key}] menu texts identical to English so far: {kv.Value} (see untranslated.txt)");

            EndStep();
        }

        private static IEnumerator CloseSlots(SaveSlotsView view)
        {
            for (int i = 0; i < 3 && view != null && view.IsShown && !GetOr(view, "_closing", false); i++)
            {
                if (!Click(GetOr<VButton>(view, "backButton", null)))
                    break;
                yield return Sleep(0.9f);
            }

            yield return Wait(() => view == null || !view.IsShown || GetOr(view, "_closing", false), 6, "slot popup closed", quiet: true);
            yield return Wait(MenuReady, 15, "menu ready", quiet: true);
            yield return Sleep(0.3f);
        }

        private static readonly string[] SettingsTabs = { "generalTab", "videoTab", "inputTab", "audioTab", "gamepadTab" };

        /// <summary>
        /// In the game the language can only change in Settings, which opens over the pause menu, so
        /// the pause's own lines must follow the switch while the menu is up under it. The loop above
        /// switches between visits instead, so this walks the player's path: pause, Settings, the
        /// locale set the way the language picker sets it, and the lines read back at once.
        /// </summary>
        private static IEnumerator PauseFollowsLanguageUnderSettings(List<string> codes)
        {
            string[] order = { "pl", "ja", "de", "zh", "en" };
            List<string> targets = order.Where(codes.Contains).ToList();
            if (targets.Count == 0)
                yield break;

            yield return OpenPause();
            PauseView pause = FindAny<PauseView>();
            if (!Check(pause != null && pause.IsShown, "Pause menu open for the language switch under Settings"))
                yield break;

            Click(GetOr<VButton>(pause, "settingsButton", null));
            SettingsView settings = null;
            yield return Wait(() => (settings = FindAll<SettingsView>().FirstOrDefault(v => v.IsShown)) != null, 8, "settings shown");
            if (!Check(settings != null, "Settings opened over the pause menu for the language switch"))
                yield break;

            yield return Sleep(0.6f);
            var autoSave = GetOr<TMP_Text>(pause, "autoSaveStatusText", null);
            var collection = GetOr<TMP_Text>(pause, "collectionProgressText", null);

            foreach (string code in targets)
            {
                Locale locale = FindLocale(code);
                if (locale == null)
                    continue;

                // What the picker does once it has its locale (SettingsView.OnLanguageChanged).
                LocalizationSettings.SelectedLocale = locale;
                yield return Wait(() => LocalizationSettings.SelectedLocaleAsync.IsDone, 30, "locale loaded", quiet: true);
                yield return Frames(3);

                string on = LocalizedText.Get("Your progress is saved automatically.");
                string off = LocalizedText.Get("Your progress is NOT saved automatically!");
                string shown = autoSave != null ? autoSave.text : null;
                Check(shown == on || shown == off,
                    $"[{code}] Pause autosave line follows a language switch made in Settings: '{shown}' (expected '{on}')");

                string collectionWord = LocalizedText.Get("Collection progress: {0}/{1}");
                string prefix = collectionWord.Split('{')[0];
                string collectionShown = collection != null ? collection.text : null;
                Check(collectionShown != null && collectionShown.StartsWith(prefix, StringComparison.Ordinal),
                    $"[{code}] Pause collection line follows the switch: '{collectionShown}' (expected to start '{prefix}')");
            }

            yield return Shot("pause_after_switch_under_settings", UiSizes("en").Take(1).ToArray());

            Click(GetOr<VButton>(settings, "closeButton", null));
            yield return Sleep(0.6f);
            ConfirmationPopupView popup = ShownPopup();
            if (popup != null)
            {
                Check(false, $"Closing settings after the language switch asked: {PopupTexts(popup)}");
                Click(PopupButton(popup, "confirm"));
            }

            yield return Wait(() => !settings.IsShown, 6, "settings closed", quiet: true);
            yield return Wait(() => pause.IsShown, 5, "pause menu back", quiet: true);
            if (pause.IsShown)
                pause.Close();
            yield return Wait(() => !pause.IsShown, 5, "pause closed", quiet: true);
            yield return Sleep(0.4f);
        }

        /// <summary>Settings, every tab (the room: the General tab, which has the room-only rows).</summary>
        private static IEnumerator UiSettings(string code, Vector2Int[] sizes, bool inRoom)
        {
            SettingsView settings = null;
            if (!inRoom)
            {
                yield return ClickMenuCard(MainMenuAction.Settings, () => FindAll<SettingsView>().Any(v => v.IsShown));
            }
            else
            {
                PauseView pause = FindAny<PauseView>();
                Click(GetOr<VButton>(pause, "settingsButton", null));
            }

            yield return Wait(() => (settings = FindAll<SettingsView>().FirstOrDefault(v => v.IsShown)) != null, 8, "settings shown");
            if (!Check(settings != null, $"[{code}] Settings opened{(inRoom ? " from the pause menu" : "")}"))
                yield break;

            yield return Sleep(0.8f);
            int tabs = inRoom ? 1 : SettingsTabs.Length;
            for (int i = 0; i < tabs; i++)
            {
                var tab = GetOr<SettingsTabButton>(settings, SettingsTabs[i], null);
                if (tab == null || !tab.gameObject.activeInHierarchy)
                {
                    Note("INFO", $"[{code}] settings tab {SettingsTabs[i]} not shown here");
                    continue;
                }

                if (!Click(tab.Button))
                    TryCall(settings, "SelectTab", i);
                yield return Sleep(0.6f);

                string screen = "settings_" + SettingsTabs[i].Replace("Tab", "") + (inRoom ? "_room" : "");
                RecordTexts(screen, settings.gameObject, code);
                CheckNoRawText(settings.gameObject, $"{screen} [{code}]");
                yield return Shot($"{screen}_{code}", sizes);

                if (SettingsTabs[i] == "inputTab")
                    CheckMouseLookRow(settings, code);

                var scroll = GetOr<ScrollRect>(settings, "settingsScrollRect", null);
                RectTransform viewport = scroll != null ? (scroll.viewport != null ? scroll.viewport : (RectTransform)scroll.transform) : null;
                if (scroll != null && scroll.content != null && viewport != null && scroll.content.rect.height > viewport.rect.height + 10f)
                {
                    scroll.verticalNormalizedPosition = 0f;
                    Canvas.ForceUpdateCanvases();
                    yield return Sleep(0.4f);
                    RecordTexts(screen + "_bottom", settings.gameObject, code);
                    yield return Shot($"{screen}_bottom_{code}", sizes);
                    scroll.verticalNormalizedPosition = 1f;
                }
            }

            Click(GetOr<VButton>(settings, "closeButton", null));
            yield return Sleep(0.6f);
            ConfirmationPopupView popup = ShownPopup();
            if (popup != null)
            {
                // Nothing was changed, so this should not be asked; leave without saving if it is.
                Check(false, $"[{code}] Closing untouched settings asked: {PopupTexts(popup)}");
                Click(PopupButton(popup, "confirm"));
            }

            yield return Wait(() => !settings.IsShown, 6, "settings closed");
            yield return Sleep(0.4f);
        }

        /// <summary>
        /// The "Turn camera without holding RMB" row (cut in Dutch and Italian before PR #29's wider
        /// label): whole, on one line, at the size of the other rows.
        /// </summary>
        private static void CheckMouseLookRow(SettingsView settings, string code)
        {
            List<TMP_Text> labels = settings.GetComponentsInChildren<TMP_Text>(false)
                .Where(t => t.name == "Label" && t.transform.parent != null && t.transform.parent.name.StartsWith("Setting_", StringComparison.Ordinal))
                .ToList();
            TMP_Text mouseLook = labels.FirstOrDefault(t => t.transform.parent.name == "Setting_MouseLook");
            if (mouseLook == null)
            {
                Note("INFO", $"[{code}] no Setting_MouseLook/Label on this tab (labels: {string.Join(",", labels.Select(l => l.transform.parent.name))})");
                return;
            }

            mouseLook.ForceMeshUpdate();
            float others = labels.Where(l => l != mouseLook).Select(l => l.fontSize).DefaultIfEmpty(mouseLook.fontSize).Max();
            Check(!mouseLook.isTextTruncated && mouseLook.textInfo.lineCount == 1 && Mathf.Abs(mouseLook.fontSize - others) < 0.5f,
                $"[{code}] '{mouseLook.text}' whole on one line at the rows' size (truncated {mouseLook.isTextTruncated}, lines {mouseLook.textInfo.lineCount}, " +
                $"size {mouseLook.fontSize:0.#} vs {others:0.#}, needs {mouseLook.preferredWidth:0} of {mouseLook.rectTransform.rect.width:0})");
        }

        // =========================================================================================
        // Room
        // =========================================================================================

        private static IEnumerator UiRoom()
        {
            BeginStep("3", "Level 2 room screens in every language");
            SetAutoSave(true);
            yield return ContinueFromMenu("Continue");
            if (_fatal)
            {
                EndStep();
                yield break;
            }

            if (RoomLevel != 2)
                yield return TravelThroughPortal(2, "Portal to level 2");
            if (_fatal)
            {
                EndStep();
                yield break;
            }

            CheckCurtainColliders();

            // A full shelf of letters and a few cards in hand, so those screens have something on them.
            ILetterCollection collection = Resolve<ILetterCollection>();
            if (collection != null)
            {
                foreach (LetterId id in LetterShelf.Level2)
                {
                    if (!collection.IsCollected(id))
                        collection.MarkCollected(id);
                }
            }

            yield return Sleep(1f);
            yield return DismissLetters();
            CardHand hand = FindAny<CardHand>();
            foreach (Card card in FloorCards().Take(3))
            {
                if (hand != null && hand.FreeSlots > 0)
                    hand.PickUp(card);
            }

            List<string> codes = LocalesArg(AllLocales).ToList();
            if (codes.Remove("en"))
                codes.Insert(0, "en");

            IGameplayPanels panels = SceneResolve<IGameplayPanels>();
            foreach (string code in codes)
            {
                yield return SetLanguage(code);
                yield return DismissLetters();
                Vector2Int[] sizes = UiSizes(code);

                // The HUD.
                GameObject hud = FindAll<GameplayHudView>().FirstOrDefault()?.gameObject;
                RecordTexts("hud", hud, code);
                CheckNoRawText(hud, $"HUD [{code}]");
                yield return Shot($"room_hud_{code}", sizes);

                // Pause, its settings, and the save question (auto-save off).
                yield return OpenPause();
                PauseView pause = FindAny<PauseView>();
                RecordTexts("pause", pause.gameObject, code);
                CheckNoRawText(pause.gameObject, $"pause menu [{code}]");
                yield return Shot($"pause_{code}", sizes);

                yield return UiSettings(code, sizes, inRoom: true);
                yield return Wait(() => pause.IsShown, 5, "pause menu back", quiet: true);

                SetAutoSave(false);
                Click(GetOr<VButton>(pause, "mainMenuButton", null));
                ConfirmationPopupView popup = null;
                yield return Wait(() => (popup = ShownPopup()) != null, 6, "save question");
                if (Check(popup != null, $"[{code}] The save question came up"))
                {
                    yield return Sleep(0.4f);
                    RecordTexts("save_question", popup.gameObject, code);
                    CheckNoRawText(popup.gameObject, $"save question [{code}]");
                    CheckPopupButtonRoom(popup, code, "save question");
                    yield return Shot($"save_question_{code}", sizes);
                    Click(PopupButton(popup, "decline"));
                    yield return Wait(() => !popup.IsShown || GetOr(popup, "_answered", false), 5, "question answered", quiet: true);
                    yield return Sleep(0.4f);
                }

                SetAutoSave(true);
                if (pause.IsShown)
                    pause.Close();
                yield return Wait(() => !pause.IsShown, 5, "pause closed", quiet: true);
                yield return Sleep(0.4f);

                // The album: the index, then a set's page.
                CardAlbumView album = RoomAlbum();
                yield return OpenAlbum(album);
                RecordTexts("album", album.gameObject, code);
                CheckNoRawText(album.gameObject, $"album [{code}]");
                yield return Shot($"album_{code}", sizes);
                var setButtons = GetOr<System.Collections.IList>(album, "_setButtons", null);
                AlbumSetButton firstSet = setButtons?.Cast<object>().OfType<AlbumSetButton>().FirstOrDefault(b => b != null && b.gameObject.activeInHierarchy);
                if (firstSet != null && Click(GetOr<VButton>(firstSet, "button", null)))
                {
                    yield return Sleep(1.2f);
                    RecordTexts("album_set", album.gameObject, code);
                    yield return Shot($"album_set_{code}", sizes);
                }

                yield return CloseAlbum(album);

                // Upgrades, top and bottom.
                panels?.ToggleUpgrades();
                UpgradesView upgrades = null;
                yield return Wait(() => (upgrades = FindAll<UpgradesView>().FirstOrDefault(v => v.IsShown)) != null, 5, "upgrades shown");
                if (Check(upgrades != null, $"[{code}] Upgrades screen shown"))
                {
                    yield return Sleep(0.8f);
                    RecordTexts("upgrades", upgrades.gameObject, code);
                    CheckNoRawText(upgrades.gameObject, $"upgrades [{code}]");
                    CheckUpgradesHeaderGap(upgrades, code);
                    yield return Shot($"upgrades_{code}", sizes);
                    ScrollRect scroll = upgrades.GetComponentInChildren<ScrollRect>(true);
                    if (scroll != null)
                    {
                        scroll.verticalNormalizedPosition = 0f;
                        Canvas.ForceUpdateCanvases();
                        yield return Sleep(0.4f);
                        RecordTexts("upgrades_bottom", upgrades.gameObject, code);
                        yield return Shot($"upgrades_bottom_{code}", sizes);
                        scroll.verticalNormalizedPosition = 1f;
                    }

                    panels?.ToggleUpgrades();
                    yield return Wait(() => !upgrades.IsShown, 5, "upgrades closed", quiet: true);
                    yield return Sleep(0.4f);
                }

                // The letter shelf and one letter.
                ILetterArchive archive = Resolve<ILetterArchive>();
                if (archive != null && archive.TryOpen())
                {
                    LetterArchiveView shelf = null;
                    yield return Wait(() => (shelf = FindAll<LetterArchiveView>().FirstOrDefault(v => v.IsShown)) != null, 8, "letter shelf shown");
                    if (shelf != null)
                    {
                        yield return Sleep(1f);
                        RecordTexts("letter_shelf", shelf.gameObject, code);
                        CheckNoRawText(shelf.gameObject, $"letter shelf [{code}]");
                        yield return Shot($"letter_shelf_{code}", sizes);

                        var vm = GetOr<ILetterArchiveViewModel>(shelf, "ViewModel", null);
                        if (vm != null && vm.Entries.Count > 0)
                        {
                            vm.Open(vm.Entries.Count - 1);
                            LetterView letter = null;
                            yield return Wait(() => (letter = FindAll<LetterView>().FirstOrDefault(v => v.IsShown)) != null, 8, "letter shown");
                            if (letter != null)
                            {
                                yield return Sleep(0.8f);
                                RecordTexts("letter", letter.gameObject, code);
                                yield return Shot($"letter_last_{code}", sizes);
                                GetOr<ILetterViewModel>(letter, "ViewModel", null)?.RequestClose();
                                yield return Wait(() => !letter.IsShown, 6, "letter closed", quiet: true);
                                yield return Sleep(0.4f);
                            }
                        }

                        archive.Close();
                        yield return Wait(() => !shelf.IsShown, 6, "letter shelf closed", quiet: true);
                        yield return Sleep(0.4f);
                    }
                }
            }

            yield return PauseFollowsLanguageUnderSettings(codes);

            foreach (KeyValuePair<string, int> kv in SameAsEnglish.OrderBy(k => k.Key))
                Note("INFO", $"[{kv.Key}] texts identical to English in all: {kv.Value} (see untranslated.txt)");

            string original = Bag("ui.original", "");
            if (!string.IsNullOrEmpty(original))
                yield return SetLanguage(original);

            if (hand != null)
                EmptyHand(hand);
            yield return ReturnToMenuThroughPause();
            EndStep();
        }
    }
}
