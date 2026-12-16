using System;
using System.Collections;
using System.Linq;
using CardsChaos.Cards;
using Newtonsoft.Json.Linq;
using UnityEngine;
using Vesolovsky.Core.Services;
using Vesolovsky.Game.Services.Achievements;
using Vesolovsky.Core.Services.Wallet;
using Vesolovsky.Game.Levels;
using Vesolovsky.Game.Services.Hud;
using Vesolovsky.Game.Services.Save;
using Vesolovsky.Game.Services.Stats;
using Vesolovsky.Game.Views;
using Vesolovsky.Game.Views.Album;

namespace ClaudeRegression
{
    /// <summary>
    /// Plan "oldsave" (Piotr, 12-16): most players finished level 1 before level 2 existed and get it
    /// as an update. Run on an old-format COMPLETED level-1 save (fixtures v0.52 / v0.50 / v0.1 from
    /// _ClaudeTest/old-save-update/make_fixtures.py: no CurrentLevel, no Levels, Endgame without
    /// AllLevelsStats): the slot says Completed with level 1's totals, Continue lands in level 1 with
    /// no finale or credits, the door and portal are open with the "back in time" hint on mouse and
    /// pad, the album is level 1's finished one; through the portal to a fresh level 2, Continue
    /// lands there again, back to level 1 still open, and a restart lands where it was left.
    /// </summary>
    public static partial class ClaudeReg
    {
        private static Plan BuildOldSavePlan(string name)
        {
            switch ((name ?? string.Empty).Trim().ToLowerInvariant())
            {
                case "oldsave":
                    return new Plan { Name = "oldsave" }
                        .Add("old completed level 1 save: menu, level 1, portal both ways", OldSaveSession1, after: OldSaveBetween)
                        .Add("fresh start: Continue lands where it was left", OldSaveSession2);
            }

            return null;
        }

        private static readonly Vector2Int[] OldSaveShotSizes = { new Vector2Int(1920, 1080) };

        /// <summary>
        /// No "every level" achievement may be newly unlocked by loading an old save or by entering
        /// level 2 (PR #45): an old finished save only gets its level 1 notes. Steam is off here, so
        /// the offline service starts with nothing earned.
        /// </summary>
        private static void OldSaveNoEverythingAwarded(string when)
        {
            var service = Achievements;
            var earned = ((AchievementId[])Enum.GetValues(typeof(AchievementId)))
                .Where(id => GameAchievements.AsksEveryLevel(id) && service.IsUnlocked(id)).ToList();
            Check(earned.Count == 0, $"{when}: no 'every level' achievement unlocked ({(earned.Count == 0 ? "none" : string.Join(", ", earned))})");

            GameSave save = CurrentSave;
            string notes = save?.AchievementLevels == null ? "none"
                : string.Join("; ", save.AchievementLevels.Select(kv => $"{kv.Key}=[{string.Join(",", kv.Value ?? new System.Collections.Generic.List<int>())}]"));
            Note("INFO", $"{when}: AchievementLevels {notes}");
        }

        private static IEnumerator OldSaveSession1()
        {
            yield return BootStep("1");
            yield return Guarded(OldSaveSlot, "2", "Menu: the old save is slot 1, Completed, level 1's totals");
            yield return Guarded(OldSaveContinue, "3", "Continue: level 1, no finale or credits, door and portal open, hint");
            yield return Guarded(OldSaveAlbum, "4", "Album: level 1's finished collection and cover");
            yield return Guarded(OldSaveToLevel2, "5", "Through the portal: a fresh level 2, written to disk");
            yield return Guarded(OldSaveContinueLevel2, "6", "Menu, Continue lands in level 2");
            yield return Guarded(OldSaveBackToLevel1, "7", "Portal back: level 1 still finished, door open, hint");
            yield return Guarded(OldSaveSlotAfter, "8", "Menu: slot totals for both levels, sane");
        }

        private static IEnumerator OldSaveSlot()
        {
            BeginStep("2", "Menu: the old save is slot 1, Completed, level 1's totals");
            GameSave save = CurrentSave;
            Check(Slots.ActiveSlot == 1, $"Boot loads slot 1 (is {Slots.ActiveSlot})");
            Check(save.CurrentLevel == 0 && save.Levels == null, $"The save is the old format in memory (CurrentLevel {save.CurrentLevel}, Levels {(save.Levels == null ? "null" : save.Levels.Count.ToString())})");
            Check(GameLevels.Of(save) == GameLevels.First, $"Read as level {GameLevels.Of(save)}");
            Check(save.Endgame != null && save.EpilogueCardReleased, "Level 1 finished in the save (Endgame + epilogue released)");
            Check(save.IsStarted(), "The save counts as a started game");
            Note("INFO", $"Save BuildVersion '{save.BuildVersion}', mode {save.Mode}, run {save.AlphabeticalRun}, letters {save.CollectedLetters?.Count}, " +
                         $"completed sets {save.CompletedSets?.Count}, stats {save.PlayerStats?.CorrectlyPlacedCards}/{save.PlayerStats?.TotalCards}");

            yield return Shot("oldsave_menu", OldSaveShotSizes);
            Totals expected = ExpectedTotals(save, null);
            Note("INFO", "Expected slot totals: " + expected.Levels);
            Check(expected.Total > 0 && expected.Collected == expected.Total, $"Level 1 totals complete ({expected.Collected}/{expected.Total})");
            yield return LoadSlotTotals("start", "oldsave_slot", expected, expectBadge: true, OldSaveShotSizes);
            yield return Wait(MenuReady, 20, "menu ready");
            EndStep();
        }

        private static IEnumerator OldSaveContinue()
        {
            BeginStep("3", "Continue: level 1, no finale or credits, door and portal open, hint");
            yield return ContinueFromMenu("Continue (old save, level 1)");
            if (_fatal)
            {
                EndStep();
                yield break;
            }

            Check(RoomLevel == GameLevels.First, $"Room level {RoomLevel} == 1");

            LevelPortal portal = PortalTo(GameLevels.Second);
            if (Check(portal != null, "Level 1 has a portal to level 2"))
            {
                // Opened in Start for a finished level: no waiting.
                Check(GetOr(portal, "_open", false), "The portal is open as soon as the room is ready");
                Transform door = GetOr<Transform>(portal, "door", null);
                if (door != null)
                {
                    Quaternion closed = GetOr(portal, "_doorClosed", door.localRotation);
                    float angle = Quaternion.Angle(closed, door.localRotation);
                    Check(angle > 45f, $"The door stands open ({angle:0} deg from closed)");
                }
                else
                {
                    Note("INFO", "This portal has no door authored");
                }

                GameObject surface = GetOr<GameObject>(portal, "portal", null);
                Check(surface == null || surface.activeInHierarchy, "The portal surface is shown");
            }

            // Nothing of the ending plays again: no credits, the album not held up over the room.
            yield return Sleep(5f);
            Check(!SceneLoaded(CreditsSceneName), "Credits did not load");
            Check(RoomLevel == GameLevels.First, $"Still in level 1 after 5 s (room level {RoomLevel})");
            CardAlbumView album = RoomAlbum();
            Check(album == null || !album.IsShown, "The album is not up over the room (handed back)");
            Check(WorldInteractionLock.RoomIsLive, "The room is live");
            Check(CurrentSave.Endgame != null, "The ending is still on record");
            OldSaveNoEverythingAwarded("After Continue on level 1");
            var notesL1 = CurrentSave.AchievementLevels;
            Check(notesL1 != null && notesL1.Values.Any(l => l != null && l.Contains(GameLevels.First)),
                "Loading level 1 caught up its own notes (AchievementLevels has level 1 entries)");
            yield return Shot("oldsave_level1_after_continue", OldSaveShotSizes);

            if (portal != null)
            {
                yield return PortalHintCheck(portal, GameLevels.Second, "Old save, level 1", withPad: true);
                yield return Shot("oldsave_level1_portal_hint", OldSaveShotSizes);
            }

            EndStep();
        }

        private static IEnumerator OldSaveAlbum()
        {
            BeginStep("4", "Album: level 1's finished collection and cover");
            IPlayerStats stats = Resolve<IPlayerStats>();
            if (stats != null)
                Check(stats.TotalCards > 0 && stats.CorrectlyPlacedCards >= stats.TotalCards,
                    $"Level 1 collection complete ({stats.CorrectlyPlacedCards}/{stats.TotalCards})");

            CardAlbumView album = RoomAlbum();
            if (!Check(album != null, "Room album found"))
            {
                EndStep();
                yield break;
            }

            yield return OpenAlbum(album);
            yield return Sleep(1.5f);
            var layout = GetOr<AlbumFinalCardLayout>(album, "finalLayout", null);
            if (layout != null && layout.gameObject.activeInHierarchy)
                CheckCover(layout, "Old save, level 1 album");
            else
                Note("INFO", "The album opened on a page, not the closing spread");
            CheckNoRawText(album.gameObject, "old save album");
            yield return Shot("oldsave_level1_album", OldSaveShotSizes);
            yield return CloseAlbum(album);
            EndStep();
        }

        private static IEnumerator OldSaveToLevel2()
        {
            BeginStep("5", "Through the portal: a fresh level 2, written to disk");
            yield return TravelThroughPortal(GameLevels.Second, "Old save, portal 1 -> 2 (first visit)");
            if (_fatal)
            {
                EndStep();
                yield break;
            }

            GameSave save = CurrentSave;
            Check((save.Album?.Count ?? 0) == 0, $"Level 2 starts with an empty album ({save.Album?.Count})");
            Check(save.Endgame == null && !save.EpilogueCardReleased, "Level 2 starts unfinished");
            long points = save.Currencies != null && save.Currencies.TryGetValue(CurrencyType.SkillPoints, out long p) ? p : -1;
            Check(points == 0, $"Level 2 starts with 0 skill points ({points})");
            Check((save.CollectedLetters?.Count ?? 0) == 0, $"No letters read in level 2 yet ({save.CollectedLetters?.Count})");
            Check((save.UnlockedOneTimeUpgrades?.Count ?? 0) == 0, $"No level 2 tasks claimed ({save.UnlockedOneTimeUpgrades?.Count})");

            IPlayerStats stats = Resolve<IPlayerStats>();
            ICardCatalog catalog = Resolve<ICardCatalog>();
            // The count the game shows is album cards plus duplicate-box slots (PlayerStatsService).
            int level2Album = catalog?.Sets?.Where(s => s != null && s.CountsTowardCollection).Sum(s => s.CardCount) ?? -1;
            int level2Boxes = catalog != null ? CardDuplicates.TotalQuota(catalog) : -1;
            if (stats != null)
                Check(stats.CorrectlyPlacedCards == 0 && stats.TotalCards > 0 && stats.TotalCards == level2Album + level2Boxes,
                    $"Level 2's own count: {stats.CorrectlyPlacedCards}/{stats.TotalCards} (level 2 catalog: {level2Album} album + {level2Boxes} box slots)");

            LevelProgress level1 = save.Levels != null && save.Levels.TryGetValue(GameLevels.First, out LevelProgress l) ? l : null;
            Check(level1 != null && level1.Endgame != null && level1.EpilogueCardReleased, "Level 1 stashed with its ending");
            Check(level1 != null && (level1.Album?.Count ?? 0) > 0, $"Level 1's album stashed ({level1?.Album?.Count})");
            Check(level1 != null && (level1.CollectedLetters?.Count ?? 0) > 0, $"Level 1's letters stashed ({level1?.CollectedLetters?.Count})");

            JObject disk = ParseJson(SlotFile(1));
            if (Check(disk != null, "Slot 1 on disk parses"))
            {
                Check((int?)disk["CurrentLevel"] == 2, $"On disk: CurrentLevel {(int?)disk["CurrentLevel"]} == 2");
                var stashed = (disk["Levels"] as JObject)?["1"] as JObject;
                Check(stashed != null && stashed["Endgame"] != null && stashed["Endgame"].Type != JTokenType.Null, "On disk: level 1's ending stashed");
                Check(((stashed?["Album"] as JArray)?.Count ?? 0) > 0, $"On disk: level 1's album stashed ({(stashed?["Album"] as JArray)?.Count})");
            }

            OldSaveNoEverythingAwarded("On the first visit to level 2");
            yield return Shot("oldsave_level2_first_visit", OldSaveShotSizes);
            IGameplayPanels panels = SceneResolve<IGameplayPanels>();
            if (panels != null)
            {
                panels.ToggleUpgrades();
                yield return Sleep(1.5f);
                yield return Shot("oldsave_level2_upgrades", OldSaveShotSizes);
                panels.ToggleUpgrades();
                yield return Sleep(1f);
            }

            EndStep();
        }

        private static IEnumerator OldSaveContinueLevel2()
        {
            BeginStep("6", "Menu, Continue lands in level 2");
            yield return ReturnToMenuThroughPause();
            if (_fatal)
            {
                EndStep();
                yield break;
            }

            Check(GameLevels.Of(CurrentSave) == GameLevels.Second, $"The save is on level 2 in the menu (is {GameLevels.Of(CurrentSave)})");
            yield return ContinueFromMenu("Continue (level 2)");
            if (!_fatal)
                Check(RoomLevel == GameLevels.Second, $"Room level {RoomLevel} == 2");
            EndStep();
        }

        private static IEnumerator OldSaveBackToLevel1()
        {
            BeginStep("7", "Portal back: level 1 still finished, door open, hint");
            yield return TravelThroughPortal(GameLevels.First, "Old save, portal 2 -> 1");
            if (_fatal)
            {
                EndStep();
                yield break;
            }

            GameSave save = CurrentSave;
            Check(save.Endgame != null && save.EpilogueCardReleased, "Level 1 is still finished after the trip");
            Check((save.Album?.Count ?? 0) > 0, $"Level 1's album is back ({save.Album?.Count})");
            Check(save.Levels != null && save.Levels.ContainsKey(GameLevels.Second), "Level 2 stashed");
            yield return Sleep(4f);
            Check(!SceneLoaded(CreditsSceneName), "No credits on the way back");

            LevelPortal portal = PortalTo(GameLevels.Second);
            Check(portal != null && GetOr(portal, "_open", false), "Level 1's portal is open on arrival");
            if (portal != null)
                yield return PortalHintCheck(portal, GameLevels.Second, "Old save, back in level 1", withPad: false);
            OldSaveNoEverythingAwarded("Back in level 1");
            yield return Shot("oldsave_level1_back", OldSaveShotSizes);
            EndStep();
        }

        private static IEnumerator OldSaveSlotAfter()
        {
            BeginStep("8", "Menu: slot totals for both levels, sane");
            yield return ReturnToMenuThroughPause();
            if (_fatal)
            {
                EndStep();
                yield break;
            }

            GameSave save = CurrentSave;
            Totals expected = ExpectedTotals(save, null);
            Note("INFO", "Expected slot totals: " + expected.Levels);
            Check(expected.Total > 0 && !double.IsNaN(expected.Playtime) && !double.IsInfinity(expected.Playtime) && expected.Playtime > 0,
                $"Totals sane: {expected.Collected}/{expected.Total}, {expected.Playtime:0} s");

            // Back on level 1, whose ending is on record, so the slot says Completed again.
            yield return LoadSlotTotals("after", "oldsave_slot_after", expected, expectBadge: save.Endgame != null, OldSaveShotSizes);
            yield return Wait(MenuReady, 20, "menu ready");
            EndStep();
        }

        private static void OldSaveBetween()
        {
            BeginStep("9", "Save on disk after the first session");
            Note("INFO", "Save folder:\n" + ListFolder(SaveDir));
            JObject save = ParseJson(SlotFile(1));
            if (Check(save != null, "gameSave.json parses"))
            {
                Check((int?)save["CurrentLevel"] == 1, $"CurrentLevel {(int?)save["CurrentLevel"]} == 1");
                Check(save["Endgame"] != null && save["Endgame"].Type != JTokenType.Null, "Level 1's ending on disk");
                var level2 = (save["Levels"] as JObject)?["2"] as JObject;
                Check(level2 != null, "Level 2 stashed on disk");
            }

            Note("INFO", "gameSaveSlots.json: " + SafeRead(IndexFile));
            EndStep();
        }

        private static IEnumerator OldSaveSession2()
        {
            yield return BootStep("10");
            yield return Guarded(OldSaveSession2Body, "11", "Fresh start: Continue lands in level 1, portal open");
        }

        private static IEnumerator OldSaveSession2Body()
        {
            BeginStep("11", "Fresh start: Continue lands in level 1, portal open");
            Check(GameLevels.Of(CurrentSave) == GameLevels.First && CurrentSave.Endgame != null, "Boot: level 1 save with its ending");
            yield return ContinueFromMenu("Continue after a restart");
            if (!_fatal)
            {
                Check(RoomLevel == GameLevels.First, $"Room level {RoomLevel} == 1");
                LevelPortal portal = PortalTo(GameLevels.Second);
                Check(portal != null && GetOr(portal, "_open", false), "The portal is open after a restart");
                yield return Sleep(3f);
                Check(!SceneLoaded(CreditsSceneName), "No credits after a restart");
                yield return Shot("oldsave_after_restart", OldSaveShotSizes);
                yield return ReturnToMenuThroughPause();
            }

            EndStep();
        }
    }
}
