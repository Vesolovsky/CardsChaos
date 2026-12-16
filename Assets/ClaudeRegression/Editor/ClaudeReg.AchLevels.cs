using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CardsChaos.Cards;
using CardsChaos.Cards.Album;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using Vesolovsky.Core.Services;
using Vesolovsky.Core.Services.Achievements;
using Vesolovsky.Core.Services.Wallet;
using Vesolovsky.Game;
using Vesolovsky.Game.Letters;
using Vesolovsky.Game.Levels;
using Vesolovsky.Game.Services.Achievements;
using Vesolovsky.Game.Services.Save;
using Vesolovsky.Game.Services.Stats;
using Vesolovsky.Game.Services.Upgrades;
using Vesolovsky.Game.Upgrades;
using Vesolovsky.Game.Views;
using Vesolovsky.Game.Views.Album;
using Object = UnityEngine.Object;

namespace ClaudeRegression
{
    /// <summary>
    /// The "achlevels" plan: the "everything" achievements (every letter, every task, every skill
    /// maxed, every duplicate, the collection) award only once BOTH levels have done it, each level
    /// is noted in the save, the note survives the portal and a restart, and an older save that has
    /// no note yet catches up level by level - the returning player's path.
    ///
    /// Steam never initialises in these runs (the harness refuses with steam_appid.txt present), so
    /// awards are read off the offline achievement service: what it would have sent to Steam.
    /// </summary>
    public static partial class ClaudeReg
    {
        private static readonly AchievementId[] AchEveryLevel =
        {
            AchievementId.AllLetters,
            AchievementId.AllTasks,
            AchievementId.AllSkillsMaxed,
            AchievementId.AllDuplicates,
            AchievementId.TheCollector,
            AchievementId.AlbumAlphabetical,
        };

        // The ones the plan drives to done on both levels (A-Z is not: F3 files out of order).
        private static readonly AchievementId[] AchDriven =
        {
            AchievementId.AllLetters,
            AchievementId.AllTasks,
            AchievementId.AllSkillsMaxed,
            AchievementId.AllDuplicates,
            AchievementId.TheCollector,
        };

        private static IAchievementService Achievements => Resolve<IAchievementService>();

        private static bool AchUnlocked(AchievementId id) => Achievements != null && Achievements.IsUnlocked(GameAchievements.ApiName(id));

        private static string AchLevelsOf(GameSave save, AchievementId id)
        {
            string key = GameAchievements.ApiName(id);
            if (save?.AchievementLevels == null || !save.AchievementLevels.TryGetValue(key, out List<int> levels) || levels == null)
                return "[]";
            return "[" + string.Join(",", levels) + "]";
        }

        private static string AchSummary(GameSave save)
        {
            return string.Join("; ", ((AchievementId[])Enum.GetValues(typeof(AchievementId)))
                .Select(id => $"{GameAchievements.ApiName(id)} {(AchUnlocked(id) ? "EARNED" : "-")} {(GameAchievements.AsksEveryLevel(id) ? AchLevelsOf(save, id) : "")}".Trim()));
        }

        private static IEnumerator AchLevelsSession1()
        {
            yield return BootStep("1");
            yield return Guarded(AchLogic, "2", "Save note logic: mark, every level, clone, JSON round trip");
            yield return Guarded(AchNewGame, "3", "New Game (Classic) into level 1");
            yield return Guarded(AchLevel1Everything, "4", "Level 1: every letter, task, skill; nothing 'every level' awards yet");
            yield return Guarded(AchLevel1Finale, "5", "Level 1 finale: collection + duplicates noted for level 1, milestones still award at once");
            yield return Guarded(AchToLevel2, "6", "Portal to level 2: the level 1 notes travel along, still nothing awarded");
            yield return Guarded(AchLevel2Everything, "7", "Level 2: letters, tasks, skills done -> those three award now");
            yield return Guarded(AchLevel2Finale, "8", "Level 2: F3 + final card -> duplicates and The Collector award");
        }

        private static IEnumerator AchNewGame() => NewGameStep("3", "ach.slot");

        // -----------------------------------------------------------------------------------------

        private static IEnumerator AchLogic()
        {
            BeginStep("2", "Save note logic: mark, every level, clone, JSON round trip");

            foreach (AchievementId id in (AchievementId[])Enum.GetValues(typeof(AchievementId)))
            {
                bool expected = AchEveryLevel.Contains(id);
                Check(GameAchievements.AsksEveryLevel(id) == expected, $"{id} asks every level: {GameAchievements.AsksEveryLevel(id)} (expected {expected})");
            }

            Check(GameAchievements.EndgameSetId(1) == "TheCollector" && GameAchievements.EndgameSetId(2) == "Level2FinalCard",
                $"Endgame sets: 1 '{GameAchievements.EndgameSetId(1)}', 2 '{GameAchievements.EndgameSetId(2)}'");

            var save = GameSaveService.NewGame();
            Check(save.AchievementLevels == null, "A new game has no notes");
            Check(!save.IsEveryLevelDone(AchievementId.AllLetters), "Nothing done on a new game");
            Check(save.MarkLevelDone(AchievementId.AllLetters, 2), "Level 2 noted (news)");
            Check(!save.MarkLevelDone(AchievementId.AllLetters, 2), "Level 2 noted again (not news)");
            Check(!save.MarkLevelDone(AchievementId.AllLetters, 3), "Level 3 is not a level");
            Check(!save.IsEveryLevelDone(AchievementId.AllLetters), "Only level 2: not every level");
            Check(save.MarkLevelDone(AchievementId.AllLetters, 1), "Level 1 noted");
            Check(save.IsEveryLevelDone(AchievementId.AllLetters), "Levels 1 and 2: every level");
            Check(AchLevelsOf(save, AchievementId.AllLetters) == "[1,2]", $"Stored sorted: {AchLevelsOf(save, AchievementId.AllLetters)}");
            Check(!save.IsEveryLevelDone(AchievementId.AllTasks), "Another achievement is untouched");

            var clone = (GameSave)save.Clone();
            Check(clone.IsEveryLevelDone(AchievementId.AllLetters), "Clone keeps the notes");
            clone.MarkLevelDone(AchievementId.AllTasks, 1);
            clone.AchievementLevels[GameAchievements.ApiName(AchievementId.AllLetters)].Remove(1);
            Check(!save.IsLevelDone(AchievementId.AllTasks, 1) && save.IsLevelDone(AchievementId.AllLetters, 1),
                "Clone is deep: changing it leaves the original alone");

            string json = JsonConvert.SerializeObject(save, Formatting.None);
            var back = JsonConvert.DeserializeObject<GameSave>(json);
            Check(back != null && back.IsEveryLevelDone(AchievementId.AllLetters), "JSON round trip keeps the notes");
            Check(json.Contains("\"AchievementLevels\":{\"LETTERS_ALL\":[1,2]}"), $"JSON shape: {Excerpt(json, "AchievementLevels")}");

            // A save from before the field: no key at all.
            JObject old = JObject.Parse(json);
            old.Remove("AchievementLevels");
            var oldSave = old.ToObject<GameSave>();
            Check(oldSave != null && oldSave.AchievementLevels == null && !oldSave.IsEveryLevelDone(AchievementId.AllLetters),
                "An old save without the field reads as nothing noted");
            Check(oldSave.MarkLevelDone(AchievementId.AllLetters, 1), "An old save can be noted into");

            yield return null;
            EndStep();
        }

        private static string Excerpt(string text, string around)
        {
            int at = text.IndexOf(around, StringComparison.Ordinal);
            if (at < 0)
                return "(not found)";
            return text.Substring(at, Math.Min(80, text.Length - at));
        }

        /// <summary>
        /// The level's final card, once it is out: letters that arrived with the full collection
        /// closed, the room live again, the card picked up, the album opened on the closing spread
        /// and the card dragged into its slot. Hands back the album view and layout (null when the
        /// closing spread never came up).
        /// </summary>
        private static IEnumerator AchFileFinalCard(Action<CardAlbumView, AlbumFinalCardLayout> done)
        {
            EpilogueCard epilogue = null;
            yield return Wait(() => (epilogue = FinalCardInRoom()) != null && epilogue.gameObject.activeInHierarchy, 20, "final card out");
            Card card = epilogue != null ? epilogue.GetComponent<Card>() : null;
            CardHand hand = FindAny<CardHand>();
            if (!Check(card != null && hand != null, $"Level {RoomLevel}'s final card is in the room"))
            {
                done(null, null);
                yield break;
            }

            yield return Sleep(1.5f);
            yield return DismissLetters();
            yield return Wait(() => WorldInteractionLock.RoomIsLive, 30, "room live before the pickup");
            if (!card.IsHeld)
                Check(hand.PickUp(card), $"Picked up level {RoomLevel}'s final card");
            yield return Sleep(1.5f);
            yield return DismissLetters();
            yield return Wait(() => WorldInteractionLock.RoomIsLive, 30, "room live after the pickup");
            Check(_lastWaitOk, $"Room live again after picking up the final card");

            CardAlbumView view = RoomAlbum();
            yield return OpenAlbum(view);
            var layout = (AlbumFinalCardLayout)Get(view, "finalLayout");
            yield return Wait(() => layout != null && layout.AwaitingSlot != null, 10, "final layout awaiting the card");
            if (!Check(layout != null && layout.AwaitingSlot != null, "The album opens on the closing spread with its slot waiting"))
            {
                done(view, null);
                yield break;
            }

            bool filed = false;
            yield return DragFromHandOntoSlot(view, card, layout.AwaitingSlot, r => filed = r);
            Check(filed, $"Level {RoomLevel}'s final card filed");
            done(view, layout);
        }

        /// <summary>F3 (every card but the last filed, every duplicate boxed), then the last card filed.</summary>
        private static IEnumerator AchFill()
        {
            ICardCatalog catalog = Resolve<ICardCatalog>();
            IPlayerStats stats = Resolve<IPlayerStats>();
            CardSetDefinition lastSet = catalog?.Sets.LastOrDefault(s => s != null && s.CountsTowardCollection && s.CardCount > 0);
            Cheats cheats = AddCheats();
            if (!Check(cheats != null && lastSet != null && stats != null, $"Cheats ready; last counting set {lastSet?.SetId}"))
                yield break;

            Call(cheats, "FillAllExceptLast");
            yield return Sleep(2f);
            int lastSlot = lastSet.CardCount - 1;
            var lastRef = new CardRef(lastSet.SetId, lastSlot + 1);
            Card last = FindCard(lastRef);
            Check(last != null, $"Last card {lastRef} in the room");
            Call(cheats, "FileCorrect", lastSet.SetId, lastSlot, BuildSceneCardsFor(last, lastRef));
            yield return Sleep(2f);
            Check(stats.CorrectlyPlacedCards >= stats.TotalCards, $"Collection complete ({stats.CorrectlyPlacedCards} / {stats.TotalCards})");
            Note("INFO", $"Duplicates: peak boxed {stats.PeakDuplicatesStored}, quota {CardDuplicates.TotalQuota(catalog)}");
        }

        // -----------------------------------------------------------------------------------------

        /// <summary>Every letter of the level read, every task claimed, every sold skill at its top.</summary>
        private static IEnumerator AchDoEverything(int level)
        {
            ILetterCollection letters = Resolve<ILetterCollection>();
            IUpgradeService upgrades = Resolve<IUpgradeService>();
            UpgradeCatalog catalog = Resolve<UpgradeCatalog>();
            IWalletService wallet = Resolve<IWalletService>();
            if (!Check(letters != null && upgrades != null && catalog != null && wallet != null, "Letters, upgrades, catalog, wallet resolved"))
                yield break;

            foreach (LetterId id in LetterShelf.For(level))
                letters.MarkCollected(id);
            yield return Sleep(0.5f);
            yield return DismissLetters();
            Check(LetterShelf.For(level).All(letters.IsCollected), $"All {LetterShelf.For(level).Count} letters of level {level} read");

            // In passes: a task can become available only once an earlier one is claimed.
            int claimed = 0;
            for (int pass = 0; pass < 10; pass++)
            {
                int before = claimed;
                foreach (OneTimeUpgradeDefinition task in catalog.OneTimes)
                {
                    if (task == null || !upgrades.IsAvailable(task) || upgrades.IsUnlocked(task))
                        continue;
                    upgrades.DebugForceUnlock(task);
                    claimed++;
                }

                if (claimed == before)
                    break;
                yield return null;
            }

            yield return Sleep(0.5f);
            int open = catalog.OneTimes.Count(t => t != null && upgrades.IsAvailable(t) && !upgrades.IsUnlocked(t));
            Check(open == 0, $"Every task of level {level} claimed ({claimed} claimed now, {open} open)");

            int bought = 0;
            for (int pass = 0; pass < 3; pass++)
            {
                foreach (SkillDefinition skill in catalog.Skills)
                {
                    if (skill == null || skill.IsTaskUnlocked || skill.MaxLevel <= 0)
                        continue;
                    for (int guard = 0; guard < 20 && upgrades.GetLevel(skill) < skill.MaxLevel; guard++)
                    {
                        wallet.AddRealCurrency(CurrencyType.SkillPoints, 1000);
                        if (!upgrades.TryLevelUp(skill))
                            break;
                        bought++;
                    }
                }

                yield return null;
            }

            yield return Sleep(0.5f);
            var short_ = catalog.Skills.Where(s => s != null && !s.IsTaskUnlocked && s.MaxLevel > 0 && upgrades.GetLevel(s) < s.MaxLevel)
                .Select(s => $"{s.name} {upgrades.GetLevel(s)}/{s.MaxLevel}").ToList();
            Check(short_.Count == 0, $"Every sold skill of level {level} at its top ({bought} levels bought){(short_.Count == 0 ? "" : ": short " + string.Join(", ", short_))}");
        }

        private static IEnumerator AchLevel1Everything()
        {
            BeginStep("4", "Level 1: every letter, task, skill; nothing 'every level' awards yet");
            GameSave save = CurrentSave;
            Check(save.AchievementLevels == null || save.AchievementLevels.Count == 0, $"New game starts with no notes ({AchSummary(save)})");

            yield return AchDoEverything(GameLevels.First);
            yield return Sleep(1f);

            save = CurrentSave;
            foreach (AchievementId id in new[] { AchievementId.AllLetters, AchievementId.AllTasks, AchievementId.AllSkillsMaxed })
            {
                Check(AchLevelsOf(save, id) == "[1]", $"{id} noted for level 1: {AchLevelsOf(save, id)}");
                Check(!AchUnlocked(id), $"{id} NOT awarded on level 1 alone");
            }

            Note("INFO", "Achievements: " + AchSummary(save));
            EndStep();
        }

        private static IEnumerator AchLevel1Finale()
        {
            BeginStep("5", "Level 1 finale: collection + duplicates noted for level 1, milestones still award at once");
            yield return AchFill();
            if (!Check(FinalCardInRoom() != null, "Level 1's final card is in the room"))
            {
                EndStep();
                yield break;
            }

            // Picked up and filed directly rather than through PickUpAndFileFinalCard: step 4 has
            // already read every level 1 letter, the certificate included, so that helper's
            // "certificate comes with the final card" check cannot hold here.
            AlbumFinalCardLayout layout1 = null;
            CardAlbumView view1 = null;
            yield return AchFileFinalCard((v, l) => { view1 = v; layout1 = l; });
            if (layout1 != null)
            {
                yield return Wait(() => !layout1.IsSealed, 90, "album handed back");
                Check(_lastWaitOk && RoomLevel == GameLevels.First, $"Level 1: the album is handed back, no Credits (scene {ActiveSceneName})");
                yield return CloseAlbum(view1);
                LevelPortal portal1 = PortalTo(GameLevels.Second);
                yield return Wait(() => portal1 != null && GetOr(portal1, "_open", false), 15, "portal opens");
                Check(_lastWaitOk, "Level 1: the portal to level 2 opens");
            }

            yield return DismissLetters();
            yield return Sleep(1f);

            GameSave save = CurrentSave;
            foreach (AchievementId id in new[] { AchievementId.TheCollector, AchievementId.AllDuplicates })
            {
                Check(AchLevelsOf(save, id) == "[1]", $"{id} noted for level 1: {AchLevelsOf(save, id)}");
                Check(!AchUnlocked(id), $"{id} NOT awarded on level 1 alone");
            }

            // What still awards on the spot, as before.
            foreach (AchievementId id in new[] { AchievementId.AlbumHundred, AchievementId.AlbumThousand, AchievementId.DuplicatesHundred, AchievementId.SetsBirds })
                Check(AchUnlocked(id), $"{id} still awards on level 1 at once");

            Note("INFO", $"A-Z noted for {AchLevelsOf(save, AchievementId.AlbumAlphabetical)} (F3 files out of order, so not expected)");
            Note("INFO", "Achievements: " + AchSummary(save));
            EndStep();
        }

        private static IEnumerator AchToLevel2()
        {
            BeginStep("6", "Portal to level 2: the level 1 notes travel along, still nothing awarded");
            yield return TravelThroughPortal(GameLevels.Second, "Portal 1 -> 2 (first visit)");
            if (_fatal)
            {
                EndStep();
                yield break;
            }

            yield return Sleep(1f);
            GameSave save = CurrentSave;
            foreach (AchievementId id in AchDriven)
            {
                Check(AchLevelsOf(save, id) == "[1]", $"{id} still noted for level 1 only after the portal: {AchLevelsOf(save, id)}");
                Check(!AchUnlocked(id), $"{id} not awarded on arrival in level 2");
            }

            Note("INFO", "Achievements: " + AchSummary(save));
            EndStep();
        }

        private static IEnumerator AchLevel2Everything()
        {
            BeginStep("7", "Level 2: letters, tasks, skills done -> those three award now");
            yield return AchDoEverything(GameLevels.Second);
            yield return Sleep(1f);

            GameSave save = CurrentSave;
            foreach (AchievementId id in new[] { AchievementId.AllLetters, AchievementId.AllTasks, AchievementId.AllSkillsMaxed })
            {
                Check(AchLevelsOf(save, id) == "[1,2]", $"{id} noted for both levels: {AchLevelsOf(save, id)}");
                Check(AchUnlocked(id), $"{id} awarded once level 2 is done too");
            }

            foreach (AchievementId id in new[] { AchievementId.TheCollector, AchievementId.AllDuplicates })
                Check(!AchUnlocked(id), $"{id} still waits for level 2");

            Note("INFO", "Achievements: " + AchSummary(save));
            EndStep();
        }

        private static IEnumerator AchLevel2Finale()
        {
            BeginStep("8", "Level 2: F3 + final card -> duplicates and The Collector award");

            yield return AchFill();

            GameSave save = CurrentSave;
            Check(AchLevelsOf(save, AchievementId.AllDuplicates) == "[1,2]", $"AllDuplicates noted for both levels: {AchLevelsOf(save, AchievementId.AllDuplicates)}");
            Check(AchUnlocked(AchievementId.AllDuplicates), "AllDuplicates awarded once level 2's duplicates are boxed too");
            Check(!AchUnlocked(AchievementId.TheCollector), "The Collector waits for level 2's final card");

            // The final card, picked up directly (the real click is pr29's business), into its slot.
            yield return AchFileFinalCard((v, l) => { });
            yield return Sleep(1f);

            save = CurrentSave;
            Check(AchLevelsOf(save, AchievementId.TheCollector) == "[1,2]", $"The Collector noted for both levels: {AchLevelsOf(save, AchievementId.TheCollector)}");
            Check(AchUnlocked(AchievementId.TheCollector), "The Collector awarded with level 2's final card");
            Note("INFO", "Achievements: " + AchSummary(save));

            yield return Wait(() => SceneLoaded(CreditsSceneName), 90, "Credits after the finale");
            Check(_lastWaitOk, "Level 2's finale rolls the Credits");
            if (_lastWaitOk)
                yield return LeaveCreditsWithAKey();
            EndStep();
        }

        // -----------------------------------------------------------------------------------------

        /// <summary>
        /// Between the sessions: the save on disk carries the notes; then they are taken out of the
        /// file, so the next session plays it as a save written before this build - every level
        /// finished, nothing noted, nothing on the (offline) account.
        /// </summary>
        private static void AchLevelsBetween()
        {
            BeginStep("9", "Save on disk: notes written; then stripped to play it as an older save");
            int slot = BagInt("ach.slot", 2);
            string path = SlotFile(slot);
            JObject save = ParseJson(path);
            if (Check(save != null, $"Slot {slot} save parses"))
            {
                var notes = save["AchievementLevels"] as JObject;
                Check(notes != null, $"AchievementLevels written: {notes?.ToString(Formatting.None)}");
                foreach (AchievementId id in AchDriven)
                {
                    var levels = notes?[GameAchievements.ApiName(id)] as JArray;
                    string got = levels == null ? "none" : levels.ToString(Formatting.None);
                    Check(got == "[1,2]", $"{GameAchievements.ApiName(id)} on disk: {got}");
                }

                Check((int?)save["CurrentLevel"] == 2, $"CurrentLevel on disk 2 ({save["CurrentLevel"]})");
                save.Remove("AchievementLevels");
                File.WriteAllText(path, save.ToString(Formatting.None));
                JObject again = ParseJson(path);
                Check(again != null && again["AchievementLevels"] == null, "Notes stripped from the file (an older save now)");
            }

            EndStep();
        }

        private static IEnumerator AchLevelsSession2()
        {
            yield return BootStep("10");
            yield return Guarded(AchOldSaveLevel2, "11", "Older save, Continue on level 2: level 2 noted again, nothing awarded yet");
            yield return Guarded(AchOldSaveLevel1, "12", "Portal back to level 1: level 1 noted again -> everything awards");
        }

        private static IEnumerator AchOldSaveLevel2()
        {
            BeginStep("11", "Older save, Continue on level 2: level 2 noted again, nothing awarded yet");
            Check(Slots.ActiveSlot == BagInt("ach.slot", 2), $"Boot lands on the test slot {Slots.ActiveSlot}");
            yield return ContinueFromMenu("Continue (level 2)");
            if (_fatal)
            {
                EndStep();
                yield break;
            }

            yield return Sleep(2f);
            GameSave save = CurrentSave;
            Check(GameLevels.Of(save) == GameLevels.Second, $"On level 2 ({GameLevels.Of(save)})");
            foreach (AchievementId id in AchDriven)
            {
                Check(AchLevelsOf(save, id) == "[2]", $"{id} noted again for level 2 on load: {AchLevelsOf(save, id)}");
                Check(!AchUnlocked(id), $"{id} not awarded while level 1 has not been seen by this build");
            }

            Note("INFO", "Achievements: " + AchSummary(save));
            EndStep();
        }

        private static IEnumerator AchOldSaveLevel1()
        {
            BeginStep("12", "Portal back to level 1: level 1 noted again -> everything awards");
            yield return TravelThroughPortal(GameLevels.First, "Portal 2 -> 1");
            if (_fatal)
            {
                EndStep();
                yield break;
            }

            yield return Sleep(2f);
            GameSave save = CurrentSave;
            foreach (AchievementId id in AchDriven)
            {
                Check(AchLevelsOf(save, id) == "[1,2]", $"{id} noted for both levels: {AchLevelsOf(save, id)}");
                Check(AchUnlocked(id), $"{id} awarded on returning to the finished level 1");
            }

            LevelPortal portal = PortalTo(GameLevels.Second);
            Check(portal != null && GetOr(portal, "_open", false), "Level 1's portal is still open");
            Note("INFO", "Achievements: " + AchSummary(save));
            yield return ReturnToMenuThroughPause();
            EndStep();
        }
    }
}
