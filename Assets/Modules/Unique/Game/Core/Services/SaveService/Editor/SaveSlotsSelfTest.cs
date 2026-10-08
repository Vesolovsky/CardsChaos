using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using CardsChaos.Cards.Album;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using Vesolovsky.Core;
using Vesolovsky.Core.Services.Save;
using Vesolovsky.Core.Services.Wallet;
using Vesolovsky.Game.Services.Achievements;
using Vesolovsky.Game.Services.Album;
using Vesolovsky.Game.Services.Wallet;

namespace Vesolovsky.Game.Services.Save.Editor
{
    /// <summary>
    /// Batch-mode check of the save slots, the atomic writes and the tolerant load - the parts of
    /// the game that must never lose a player's progress, run against real files.
    ///
    /// <c>Unity.exe -batchmode -projectPath ... -executeMethod
    /// Vesolovsky.Game.Services.Save.Editor.SaveSlotsSelfTest.Run -logFile ...</c>
    /// (no <c>-quit</c>: this exits by itself). Logs <c>SAVESLOTS SELFTEST PASS</c> or
    /// <c>SAVESLOTS SELFTEST FAIL: ...</c> and exits 0 or 1.
    ///
    /// Everything happens in a fresh folder under the system temp directory, through
    /// <see cref="SaveFileIo.DirectoryOverride"/>; the real save in the persistent data folder is
    /// never read or written, and PlayerPrefs are not touched. The services are built by hand, no
    /// Zenject, so this runs without a scene.
    ///
    /// A batch-mode <c>-executeMethod</c> call has no player loop, so nothing here may wait on one.
    /// <see cref="SaveFileIo.InlineForTests"/> runs the services' worker-thread steps inline, which
    /// makes every operation tested here finish before it returns, and each one is checked to have
    /// finished rather than waited on - a step that ever does need the player loop fails the test
    /// instead of hanging it. A few errors are logged on purpose along the way (the damaged-file
    /// cases); the log says when they are expected. The locked-file case holds a save open itself
    /// (FileShare.None) for a moment while a boot reads it; the reads give up after their few short
    /// retries, and the hold is always released in a finally. The concurrent-write case races a real
    /// worker thread against this one, and joins it before checking anything.
    /// </summary>
    public static class SaveSlotsSelfTest
    {
        private const string LogPrefix = "[SaveSlotsSelfTest]";

        // Skill points double as a marker: each fixture save carries its own amount, so a check can
        // tell at a glance which file a loaded save came from.
        private const long LegacyMarker = 7;

        private static readonly DateTime LegacyPlayedAt = new DateTime(2026, 1, 10, 12, 0, 0);
        private static readonly DateTime Slot2PlayedAt = new DateTime(2026, 5, 1, 18, 30, 0);

        private static string _root;
        private static List<string> _failures;
        private static bool _leftPending;

        public static void Run()
        {
            string previousOverride = SaveFileIo.DirectoryOverride;
            bool previousInline = SaveFileIo.InlineForTests;

            _root = Path.Combine(Path.GetTempPath(), "CardsChaosSaveSlotsSelfTest_" + Guid.NewGuid().ToString("N"));
            _failures = new List<string>();
            _leftPending = false;

            try
            {
                Directory.CreateDirectory(_root);
                SaveFileIo.DirectoryOverride = _root;
                SaveFileIo.InlineForTests = true;

                Debug.Log($"{LogPrefix} Working in '{_root}'.");

                RunCase("legacy_single_file", LegacySingleFileBootsAsClassicSlot1);
                RunCase("clone_round_trip", CloneRoundTripsModeAndDiscoveredSets);
                RunCase("slots_end_to_end", NewGameLoadAndSummariesAcrossSlots);
                RunCase("failed_switch", FailedSwitchChangesNothing);
                RunCase("corrupt_with_backup", CorruptMainFileRecoversFromBackup);
                RunCase("corrupt_without_backup", CorruptMainFileWithoutBackupStartsFresh);
                RunCase("damaged_slot_left_for_another", DamagedActiveSlotCanBeLeftUntouched);
                RunCase("new_game_over_damaged_slot", NewGameOverAnUnreadableSlotKeepsACopy);
                RunCase("locked_slot", LockedSlotIsNeverWrittenOver);
                RunCase("empty_file", EmptyFileIsAFreshGame);
                RunCase("empty_file_with_backup", EmptyFileWithBackupIsRecovered);
                RunCase("boot_fallback", UnstartedLastSlotFallsBackToNewestStarted);
                RunCase("pointer_tolerance", BadPointerFallsBackToSlot1);
                RunCase("continue_pointer", ContinueRecordsThePointerOnlyWhenNeeded);
                RunCase("missing_main_with_backup", MissingMainFileWithBackupIsRestored);
                RunCase("concurrent_writes", ConcurrentWritesLeaveTheNewest);
                RunCase("editor_save_dir_variable", EditorDirectoryVariableMovesTheSaveFolder);
                RunCase("damaged_file_locked_backup", DamagedFileWithALockedBackupIsNotGivenUp);
                RunCase("new_game_over_damaged_slot_backup", NewGameOverADamagedSlotKeepsItsBackup);
                RunCase("bookkeeping_only_flush", BookkeepingAloneNeverHoldsASwitchHostage);
                RunCase("other_slots_follow_active_slot", OtherSlotSavesWaitForBootAndFollowTheActiveSlot);
            }
            catch (Exception e)
            {
                _failures.Add($"harness: {e.Message}");
                Debug.LogError($"{LogPrefix} Harness failure: {e}");
            }
            finally
            {
                if (_leftPending)
                {
                    // An operation is still waiting on a player loop. If it ever resumed (only
                    // possible outside batch mode) it must keep writing into the temp folder, never
                    // into the real save - so the override stays pointed there.
                    Debug.LogError(
                        $"{LogPrefix} An operation was left unfinished; the save folder override is " +
                        $"left at '{_root}' so it can never reach the real save.");
                }
                else
                {
                    SaveFileIo.DirectoryOverride = previousOverride;
                    SaveFileIo.InlineForTests = previousInline;

                    try
                    {
                        Directory.Delete(_root, true);
                    }
                    catch (Exception e)
                    {
                        Debug.LogWarning($"{LogPrefix} Could not delete '{_root}': {e.Message}");
                    }
                }
            }

            bool passed = _failures.Count == 0;
            if (passed)
                Debug.Log("SAVESLOTS SELFTEST PASS");
            else
                Debug.LogError("SAVESLOTS SELFTEST FAIL: " + string.Join(" | ", _failures));

            // Only in batch mode: run from a menu or the editor's own console it would close the editor.
            if (Application.isBatchMode)
                EditorApplication.Exit(passed ? 0 : 1);
        }

        // ---- Cases ------------------------------------------------------------------------------

        // An existing player: one gameSave.json from before slots and modes, no pointer.
        private static void LegacySingleFileBootsAsClassicSlot1()
        {
            string slot1 = SaveFileIo.SlotPath(1);
            WriteLegacySave(slot1);

            string before = File.ReadAllText(slot1);
            Check(!before.Contains("\"Mode\"") && !before.Contains("DiscoveredSets"),
                "the legacy fixture still carries the new fields");

            GameSaveService service = Boot("legacy boot");
            GameSave save = service.CurrentSave;

            Check(service.ActiveSlot == 1, $"legacy save booted into slot {service.ActiveSlot}");
            Check(save.Mode == GameMode.Classic, $"legacy save read as {save.Mode}");
            Check(save.DiscoveredSets == null, "legacy save came back with a discovered-sets list");
            Check(save.IsStarted(), "legacy save does not count as started");
            Check(Marker(save) == LegacyMarker, $"legacy save has marker {Marker(save)}");
            Check(save.BuildVersion == BuildVersion.CURRENT_VERSION, "the loaded save was not migrated");
            Check(!service.IsActiveSlotDamaged, "a readable save is flagged damaged");

            Check(File.ReadAllText(slot1) == before, "boot rewrote gameSave.json");
            Check(!File.Exists(SaveFileIo.IndexPath), "boot wrote a pointer for a single-slot player");

            // Continue records the slot being played - and with no pointer at all, slot 1 is already
            // what the folder says, so it is left exactly as it was.
            var slots = new SaveSlotService(service, new SaveCoordinator<GameSave>(service));
            Check(Complete(slots.LoadSlotAsync(1), "Continue on the legacy save"), "Continue on the legacy save failed");
            Check(service.ActiveSlot == 1 && ReferenceEquals(service.CurrentSave, save), "Continue swapped the loaded save");
            Check(!File.Exists(SaveFileIo.IndexPath), "Continue wrote a pointer for a single-slot player");
            Check(File.ReadAllText(slot1) == before, "Continue rewrote gameSave.json");

            string[] files = Directory.GetFiles(SaveFileIo.SaveDirectory);
            Check(files.Length == 1, "boot left files beside a single-slot save: " +
                                     string.Join(", ", files.Select(file => Path.GetFileName(file))));
        }

        private static void CloneRoundTripsModeAndDiscoveredSets()
        {
            GameSave save = new GameSaveService().CreateFreshSave();
            save.Mode = GameMode.Discovery;
            save.DiscoveredSets = new List<string> { "Tokyo", "Italy" };

            var clone = (GameSave)save.Clone();
            Check(clone.Mode == GameMode.Discovery, "Clone dropped the mode");
            Check(clone.DiscoveredSets != null && !ReferenceEquals(clone.DiscoveredSets, save.DiscoveredSets),
                "Clone shares the discovered-sets list with the live save");

            GameSave back = RoundTrip(clone);
            Check(back.Mode == GameMode.Discovery, $"mode read back as {back.Mode}");
            Check(back.DiscoveredSets != null && back.DiscoveredSets.SequenceEqual(new[] { "Tokyo", "Italy" }),
                "discovered sets did not survive the write");

            // Empty is not missing: an empty list is a Discovery game with nothing found yet.
            save.DiscoveredSets.Clear();
            GameSave empty = RoundTrip((GameSave)save.Clone());
            Check(empty.DiscoveredSets != null && empty.DiscoveredSets.Count == 0,
                "an empty discovered-sets list came back as null");

            GameSave classic = RoundTrip((GameSave)new GameSaveService().CreateFreshSave().Clone());
            Check(classic.Mode == GameMode.Classic && classic.DiscoveredSets == null,
                "a Classic game came back with a mode or a discovered-sets list");
        }

        private static void NewGameLoadAndSummariesAcrossSlots()
        {
            string slot1 = SaveFileIo.SlotPath(1);
            string slot2 = SaveFileIo.SlotPath(2);
            string slot3 = SaveFileIo.SlotPath(3);
            WriteLegacySave(slot1);

            GameSaveService service = Boot("boot before the new game");
            var coordinator = new SaveCoordinator<GameSave>(service);
            var slots = new SaveSlotService(service, coordinator);

            var events = new List<string>();
            service.SlotChanged += () => events.Add(nameof(ISaveLifecycle.SlotChanged));
            slots.ActiveSlotChanged += () => events.Add(nameof(ISaveSlots.ActiveSlotChanged));

            // Something changed in the menu before the player picked another slot: it belongs in
            // slot 1's own file, written before the switch.
            service.CurrentSave.Currencies[CurrencyType.SkillPoints] = LegacyMarker + 1;
            coordinator.MarkDirty();

            // --- New Game, slot 2, Discovery.
            Check(Complete(slots.StartNewGameAsync(2, GameMode.Discovery), "StartNewGame(2, Discovery)"),
                "StartNewGame(2, Discovery) failed");

            GameSave live = service.CurrentSave;
            Check(service.ActiveSlot == 2 && slots.ActiveSlot == 2, $"active slot is {service.ActiveSlot}");
            Check(live.Mode == GameMode.Discovery && slots.ActiveMode == GameMode.Discovery, $"new game is {live.Mode}");
            Check(live.AlphabeticalRun == AlphabeticalRunState.Broken, $"Discovery run is {live.AlphabeticalRun}");
            Check(live.DiscoveredSets != null && live.DiscoveredSets.Count == 0, "Discovery game has no empty list");
            Check(!live.IsStarted(), "a brand-new game counts as started");
            Check(events.SequenceEqual(new[] { nameof(ISaveLifecycle.SlotChanged), nameof(ISaveSlots.ActiveSlotChanged) }),
                "events were " + string.Join(", ", events));
            Check(!coordinator.HasUnsavedChanges, "the new slot inherited the old one's unsaved changes");

            Check(File.Exists(slot2), "gameSave_2.json was not written");
            GameSave slot2OnDisk = ReadSave(slot2);
            Check(slot2OnDisk.Mode == GameMode.Discovery
                  && slot2OnDisk.DiscoveredSets != null && slot2OnDisk.DiscoveredSets.Count == 0
                  && slot2OnDisk.AlphabeticalRun == AlphabeticalRunState.Broken,
                "gameSave_2.json does not hold the new Discovery game");
            Check(ReadPointer() == 2, $"pointer names slot {ReadPointer()}");

            Check(Marker(ReadSave(slot1)) == LegacyMarker + 1, "slot 1's unsaved change was not written before the switch");
            Check(File.Exists(slot1 + SaveFileIo.BackupSuffix), "writing slot 1 kept no backup");
            Check(Marker(ReadSave(slot1 + SaveFileIo.BackupSuffix)) == LegacyMarker,
                "slot 1's backup is not the version the write replaced");

            // --- Play slot 2 a little and save the ordinary way: the write keeps a backup.
            live.PlayerStats.SessionsPlayed = 1;
            live.PlayerStats.LastPlayedAt = Slot2PlayedAt;
            live.DiscoveredSets.Add("Tokyo");
            coordinator.MarkDirty();
            Check(Complete(coordinator.SaveNow(), "SaveNow on slot 2"), "SaveNow on slot 2 failed");

            Check(ReadSave(slot2).DiscoveredSets.SequenceEqual(new[] { "Tokyo" }), "slot 2's save did not reach its file");
            Check(File.Exists(slot2 + SaveFileIo.BackupSuffix), "saving slot 2 kept no backup");
            GameSave slot2Backup = ReadSave(slot2 + SaveFileIo.BackupSuffix);
            Check(slot2Backup.PlayerStats.SessionsPlayed == 0 && slot2Backup.DiscoveredSets.Count == 0,
                "slot 2's backup is not the version the save replaced");

            // --- A fresh launch picks up where the player left off.
            GameSaveService reboot = Boot("relaunch after the new game");
            Check(reboot.ActiveSlot == 2, $"relaunch landed on slot {reboot.ActiveSlot}");
            Check(reboot.CurrentSave.Mode == GameMode.Discovery && reboot.CurrentSave.DiscoveredSets.Contains("Tokyo"),
                "relaunch did not load slot 2's game");

            var coordinator2 = new SaveCoordinator<GameSave>(reboot);
            var slots2 = new SaveSlotService(reboot, coordinator2);
            var album = new LocalCardAlbum(reboot, coordinator2);
            var wallet = new WalletService(new LocalWallet(reboot, coordinator2), reboot);
            Complete(wallet.Initialize(), "wallet initialize");

            int slotChanges = 0;
            reboot.SlotChanged += () => slotChanges++;

            Check(album.GetPlacement("Tokyo", 0) == CardRef.None, "slot 2's album already holds slot 1's card");
            Check(wallet.GetDisplayCurrency(CurrencyType.SkillPoints).Value == 0, "slot 2 shows skill points it never earned");

            // --- An empty slot cannot be loaded, and trying changes nothing.
            Check(!Complete(slots2.LoadSlotAsync(3), "LoadSlot(3)"), "an empty slot loaded");
            Check(reboot.ActiveSlot == 2 && slotChanges == 0, "a refused load changed the slot");
            Check(!File.Exists(slot3), "trying to load slot 3 created its file");

            // --- Load slot 1.
            Check(Complete(slots2.LoadSlotAsync(1), "LoadSlot(1)"), "LoadSlot(1) failed");
            Check(reboot.ActiveSlot == 1 && slotChanges == 1, $"LoadSlot(1) left slot {reboot.ActiveSlot} active");
            Check(reboot.CurrentSave.Mode == GameMode.Classic && Marker(reboot.CurrentSave) == LegacyMarker + 1,
                "LoadSlot(1) did not load slot 1's game");
            Check(ReadPointer() == 1, $"pointer names slot {ReadPointer()} after loading slot 1");
            Check(album.GetPlacement("Tokyo", 0) == new CardRef("Tokyo", 1), "the album still shows slot 2 after the switch");
            Check(wallet.GetDisplayCurrency(CurrencyType.SkillPoints).Value == LegacyMarker + 1,
                "the wallet's displayed balance did not follow the switch");

            Check(Complete(slots2.LoadSlotAsync(1), "LoadSlot(1) again"), "loading the loaded slot failed");
            Check(slotChanges == 1, "loading the loaded slot swapped the save");

            // --- The slot picker's view of all three, with slot 3 damaged.
            File.WriteAllText(slot3, "{\"Currencies\":{\"SkillPoints\":");
            IReadOnlyList<SaveSlotSummary> summaries = Complete(slots2.ReadSummariesAsync(), "ReadSummaries");
            Check(summaries.Count == 3, $"{summaries.Count} summaries");

            SaveSlotSummary s1 = summaries[0];
            Check(s1.Slot == 1 && s1.IsActive && s1.Exists && s1.IsReadable && s1.IsStarted && s1.Mode == GameMode.Classic,
                "slot 1 summary is wrong");
            Check(s1.TotalCards == 100 && s1.CardsCollected == 100, $"slot 1 shows {s1.CardsCollected}/{s1.TotalCards}");
            Check(s1.IsCompleted, "slot 1's finished game is not marked completed");
            Check(Math.Abs(s1.PlaytimeSeconds - 3600d) < 0.001d, $"slot 1 playtime {s1.PlaytimeSeconds}");
            Check(s1.LastPlayedAt == LegacyPlayedAt, $"slot 1 last played {s1.LastPlayedAt}");

            SaveSlotSummary s2 = summaries[1];
            Check(s2.Slot == 2 && !s2.IsActive && s2.Exists && s2.IsReadable && s2.IsStarted
                  && s2.Mode == GameMode.Discovery && s2.LastPlayedAt == Slot2PlayedAt && !s2.IsCompleted,
                "slot 2 summary is wrong");

            SaveSlotSummary s3 = summaries[2];
            Check(s3.Slot == 3 && !s3.IsActive && s3.Exists && !s3.IsReadable && !s3.IsStarted,
                "a damaged slot 3 is not shown as damaged");
            Check(!File.Exists(slot3 + SaveFileIo.CorruptSuffix), "only looking at the slots copied a file aside");

            ExpectLoggedProblems("trying to load the damaged slot 3");
            Check(!Complete(slots2.LoadSlotAsync(3), "LoadSlot(3) damaged"), "a damaged slot loaded");
            Check(reboot.ActiveSlot == 1 && slotChanges == 1, "a refused load of a damaged slot changed the slot");

            // --- The other slots' saves, for the A-to-Z warning.
            Check(slots2.OtherSlotSavesIfRead == null, "other slots' saves are there before anyone read them");
            IReadOnlyList<GameSave> others = Complete(slots2.ReadOtherSlotSavesAsync(), "ReadOtherSlotSaves");
            Check(others.Count == 1 && others[0].Mode == GameMode.Discovery, $"{others.Count} other started saves");
            Check(slots2.OtherSlotSavesIfRead != null, "the other slots' saves were not kept");

            Check(Complete(slots2.LoadSlotAsync(2), "LoadSlot(2)"), "LoadSlot(2) failed");
            Check(slots2.OtherSlotSavesIfRead == null, "the other slots' saves outlived a change of slot");
        }

        // "Returns false - and then nothing has changed": a switch that cannot write what it needs
        // must leave the loaded slot, its save object, its unsaved changes and the pointer alone.
        private static void FailedSwitchChangesNothing()
        {
            string slot1 = SaveFileIo.SlotPath(1);
            WriteLegacySave(slot1);

            GameSaveService service = Boot("boot before the failed switches");
            var coordinator = new SaveCoordinator<GameSave>(service);
            var slots = new SaveSlotService(service, coordinator);
            GameSave original = service.CurrentSave;

            int slotChanges = 0;
            service.SlotChanged += () => slotChanges++;

            // Slot 3's file cannot be created: a folder sits where it would go.
            string slot3 = SaveFileIo.SlotPath(3);
            Directory.CreateDirectory(slot3);
            ExpectLoggedProblems("a new game whose slot file cannot be written");
            Check(!Complete(slots.StartNewGameAsync(3, GameMode.Classic), "StartNewGame(3) unwritable"),
                "a new game was reported started although its file could not be written");
            Check(service.ActiveSlot == 1 && ReferenceEquals(service.CurrentSave, original) && slotChanges == 0,
                "a new game that could not be written was loaded anyway");
            Check(!File.Exists(SaveFileIo.IndexPath), "the pointer moved to a slot that was never written");
            Directory.Delete(slot3);

            // The slot being left cannot be written: the switch must not happen, and the changes it
            // could not save must still be marked unsaved.
            File.SetAttributes(slot1, FileAttributes.ReadOnly);
            try
            {
                service.CurrentSave.Currencies[CurrencyType.SkillPoints] = 99;
                coordinator.MarkDirty();

                ExpectLoggedProblems("leaving a slot whose file cannot be written");
                Check(!Complete(slots.StartNewGameAsync(2, GameMode.Discovery), "StartNewGame(2) unflushable"),
                    "the switch went ahead although the slot it left could not be saved");
                Check(service.ActiveSlot == 1 && ReferenceEquals(service.CurrentSave, original) && slotChanges == 0,
                    "a refused switch changed the loaded save");
                Check(coordinator.HasUnsavedChanges, "a refused switch dropped the unsaved changes of the slot it left");
                Check(!File.Exists(SaveFileIo.SlotPath(2)), "the new game was written although the switch was refused");
            }
            finally
            {
                File.SetAttributes(slot1, FileAttributes.Normal);
            }
        }

        private static void CorruptMainFileRecoversFromBackup()
        {
            string slot1 = SaveFileIo.SlotPath(1);
            const string truncated = "{\"Currencies\":{\"SkillPoints\":4";
            File.WriteAllText(slot1, truncated);
            WriteSave(slot1 + SaveFileIo.BackupSuffix, StartedSave(42, LegacyPlayedAt));

            ExpectLoggedProblems("a damaged gameSave.json with a good backup");
            GameSaveService service = Boot("boot with a damaged file and a backup");

            Check(service.ActiveSlot == 1 && Marker(service.CurrentSave) == 42, "the backup was not loaded");
            Check(!service.IsActiveSlotDamaged, "a slot recovered from its backup is flagged damaged");
            Check(File.Exists(slot1 + SaveFileIo.CorruptSuffix)
                  && File.ReadAllText(slot1 + SaveFileIo.CorruptSuffix) == truncated,
                "the damaged file was not kept aside");
            Check(File.ReadAllText(slot1) == truncated, "boot rewrote the damaged file");

            // A file holding nothing but JSON null is just as unreadable.
            File.WriteAllText(slot1, "null");
            Check(Marker(Boot("boot with a null file").CurrentSave) == 42, "a 'null' file did not fall back to the backup");

            // The first write puts a good file back under the real name.
            var coordinator = new SaveCoordinator<GameSave>(service);
            Check(Complete(coordinator.SaveNow(force: true), "SaveNow after recovery"), "saving the recovered game failed");
            Check(Marker(ReadSave(slot1)) == 42, "the recovered game did not reach gameSave.json");
        }

        private static void CorruptMainFileWithoutBackupStartsFresh()
        {
            string slot1 = SaveFileIo.SlotPath(1);
            const string garbage = "{{{{ not a save";
            File.WriteAllText(slot1, garbage);

            ExpectLoggedProblems("a damaged gameSave.json with no backup");
            GameSaveService service = Boot("boot with a damaged file and no backup");

            Check(service.ActiveSlot == 1, $"booted into slot {service.ActiveSlot}");
            Check(!service.CurrentSave.IsStarted(), "a damaged file produced a started game");
            Check(service.IsActiveSlotDamaged, "the damaged slot is not flagged");
            Check(File.ReadAllText(slot1 + SaveFileIo.CorruptSuffix) == garbage, "the damaged file was not kept aside");

            var coordinator = new SaveCoordinator<GameSave>(service);
            var slots = new SaveSlotService(service, coordinator);

            // The new game held in memory is a stand-in. Every way a write reaches the disk - the
            // quit path, a forced save (Pause -> Main Menu, the endgame record), the auto-save's
            // SaveNow, the service directly - must leave the damaged file exactly as it is, and must
            // not report a failure either.
            ExpectLoggedProblems("writes refused over the damaged gameSave.json");
            CheckEveryWriteLeavesAlone(service, coordinator, slot1, "the damaged gameSave.json");
            Check(!File.Exists(slot1 + SaveFileIo.BackupSuffix), "a refused write still turned the damaged file into the backup");
            Check(service.IsActiveSlotDamaged, "a refused write lifted the damaged flag");

            SaveSlotSummary s1 = Complete(slots.ReadSummariesAsync(), "ReadSummaries")[0];
            Check(s1.IsActive && s1.Exists && !s1.IsReadable && !s1.IsStarted, "the damaged active slot is not shown as damaged");

            // New Game into the slot is the one write allowed over it, and it keeps a copy of what it
            // replaces first - checked from scratch, so the copy boot made does not count.
            File.Delete(slot1 + SaveFileIo.CorruptSuffix);
            Check(Complete(slots.StartNewGameAsync(1, GameMode.Classic), "StartNewGame(1, Classic)"),
                "a new game over the damaged slot failed");
            Check(ReadSave(slot1).Mode == GameMode.Classic, "the new game did not reach gameSave.json");
            Check(File.Exists(slot1 + SaveFileIo.CorruptSuffix)
                  && File.ReadAllText(slot1 + SaveFileIo.CorruptSuffix) == garbage,
                "the new game did not keep a copy of the damaged file it replaced");
            Check(!service.IsActiveSlotDamaged, "the slot is still flagged damaged after a good write");
            Check(ReadPointer() == 1, "the pointer was not written");

            // From here on the slot is an ordinary one again: the quit path writes it.
            service.CurrentSave.Currencies[CurrencyType.SkillPoints] = 77;
            coordinator.SaveBlocking();
            Check(Marker(ReadSave(slot1)) == 77, "the slot is still refused after a new game was started in it");
        }

        // The player is in the menu with a damaged slot loaded and starts a new game somewhere else.
        // The flush of the slot being left must not write the stand-in over the damaged file, and
        // must not stop the switch either.
        private static void DamagedActiveSlotCanBeLeftUntouched()
        {
            string slot1 = SaveFileIo.SlotPath(1);
            string slot2 = SaveFileIo.SlotPath(2);
            const string garbage = "{\"Album\":[{\"PageSetId\":";
            File.WriteAllText(slot1, garbage);

            ExpectLoggedProblems("a damaged gameSave.json, left for another slot");
            GameSaveService service = Boot("boot with a damaged slot and nothing else");
            Check(service.ActiveSlot == 1 && service.IsActiveSlotDamaged, "the damaged slot is not the flagged active one");

            var coordinator = new SaveCoordinator<GameSave>(service);
            var slots = new SaveSlotService(service, coordinator);
            byte[] before = File.ReadAllBytes(slot1);

            service.CurrentSave.Currencies[CurrencyType.SkillPoints] = 5;
            coordinator.MarkDirty();

            Check(Complete(slots.StartNewGameAsync(2, GameMode.Discovery), "StartNewGame(2) from a damaged slot"),
                "leaving a damaged slot for a new game failed");
            Check(service.ActiveSlot == 2 && !service.IsActiveSlotDamaged, $"the switch left slot {service.ActiveSlot} active");
            Check(ReadPointer() == 2, $"pointer names slot {ReadPointer()}");
            Check(ReadSave(slot2).Mode == GameMode.Discovery, "the new game did not reach gameSave_2.json");
            Check(File.ReadAllBytes(slot1).SequenceEqual(before), "the flush wrote over the damaged slot it left");
            Check(!File.Exists(slot1 + SaveFileIo.BackupSuffix), "the flush turned the damaged file into a backup");

            service.CurrentSave.Currencies[CurrencyType.SkillPoints] = 6;
            coordinator.SaveBlocking();
            Check(Marker(ReadSave(slot2)) == 6, "the quit path did not write the new slot");
            Check(File.ReadAllBytes(slot1).SequenceEqual(before), "the quit path wrote over the damaged slot");

            // And it still cannot be loaded - nor is it touched by trying.
            Check(!Complete(slots.LoadSlotAsync(1), "LoadSlot(1) damaged"), "the damaged slot loaded");
            Check(File.ReadAllBytes(slot1).SequenceEqual(before), "trying to load the damaged slot changed it");
        }

        // A slot other than the loaded one that cannot be read, overwritten by a new game the
        // player confirmed: its file is copied aside first, even though the picker was never asked.
        private static void NewGameOverAnUnreadableSlotKeepsACopy()
        {
            string slot2 = SaveFileIo.SlotPath(2);
            const string garbage = "{\"PlayerStats\":{\"SessionsPlayed\":";
            WriteLegacySave(SaveFileIo.SlotPath(1));
            File.WriteAllText(slot2, garbage);

            GameSaveService service = Boot("boot next to a damaged slot 2");
            Check(service.ActiveSlot == 1 && !service.IsActiveSlotDamaged, "slot 1 did not load");

            var coordinator = new SaveCoordinator<GameSave>(service);
            var slots = new SaveSlotService(service, coordinator);

            ExpectLoggedProblems("a new game over a damaged gameSave_2.json");
            Check(Complete(slots.StartNewGameAsync(2, GameMode.Classic), "StartNewGame(2) over a damaged slot"),
                "a new game over a damaged slot failed");
            Check(File.Exists(slot2 + SaveFileIo.CorruptSuffix)
                  && File.ReadAllText(slot2 + SaveFileIo.CorruptSuffix) == garbage,
                "the damaged gameSave_2.json was not copied aside before the new game replaced it");
            Check(ReadSave(slot2).Mode == GameMode.Classic && !ReadSave(slot2).IsStarted(),
                "gameSave_2.json does not hold the new game");
        }

        // A file held open by another program at boot (an antivirus scan, a sync client) is not a
        // damaged file. It must never be taken for one: no copy aside, no backup loaded in its place,
        // and above all nothing written over it once it is released - the next launch reads it.
        private static void LockedSlotIsNeverWrittenOver()
        {
            string slot1 = SaveFileIo.SlotPath(1);
            string backup1 = slot1 + SaveFileIo.BackupSuffix;

            // The backup is one write older and different, so loading it in place of the locked
            // file - and then writing it back - would show.
            WriteSave(slot1, StartedSave(11, LegacyPlayedAt));
            WriteSave(backup1, StartedSave(10, LegacyPlayedAt));
            byte[] mainBefore = File.ReadAllBytes(slot1);
            byte[] backupBefore = File.ReadAllBytes(backup1);

            FileStream hold = HoldExclusively(slot1);
            if (hold == null)
            {
                Debug.LogWarning(
                    $"{LogPrefix} A file opened with FileShare.None does not keep this process out here; " +
                    $"the locked-file checks are skipped.");
                return;
            }

            GameSaveService service;
            try
            {
                ExpectLoggedProblems("a gameSave.json held open by another program at boot");
                service = Boot("boot with gameSave.json locked");
            }
            finally
            {
                hold.Dispose();
            }

            Check(service.ActiveSlot == 1 && service.IsActiveSlotDamaged, "a locked slot is not flagged");
            Check(Marker(service.CurrentSave) != 10, "the backup was loaded in place of a file that was only locked");
            Check(!service.CurrentSave.IsStarted(), "a locked slot produced a started game");
            Check(!File.Exists(slot1 + SaveFileIo.CorruptSuffix), "a locked file was copied aside as damaged");

            // Released now - as it would be a moment later. Nothing may land on it this session.
            var coordinator = new SaveCoordinator<GameSave>(service);
            ExpectLoggedProblems("writes refused over the gameSave.json that was locked at boot");
            CheckEveryWriteLeavesAlone(service, coordinator, slot1, "the gameSave.json that was locked at boot");
            Check(File.ReadAllBytes(slot1).SequenceEqual(mainBefore), "the locked file changed");
            Check(File.ReadAllBytes(backup1).SequenceEqual(backupBefore), "the locked file's backup changed");

            GameSaveService relaunch = Boot("relaunch after the lock");
            Check(Marker(relaunch.CurrentSave) == 11 && !relaunch.IsActiveSlotDamaged,
                "the next launch did not read the once-locked save");

            // --- The last-played slot is locked while another holds a game: boot may take that one
            // up instead, but the locked file is still never written.
            UseFolder("locked_slot_fallback");
            string slotA = SaveFileIo.SlotPath(1);
            string slotB = SaveFileIo.SlotPath(2);
            WriteSave(slotA, StartedSave(1, LegacyPlayedAt));
            WriteSave(slotB, StartedSave(22, Slot2PlayedAt));
            WritePointer(2);
            byte[] slotBBefore = File.ReadAllBytes(slotB);

            hold = HoldExclusively(slotB);
            Check(hold != null, "gameSave_2.json could not be held");
            try
            {
                ExpectLoggedProblems("a locked last-played gameSave_2.json");
                service = Boot("boot with gameSave_2.json locked");
            }
            finally
            {
                hold.Dispose();
            }

            Check(service.ActiveSlot == 1 && !service.IsActiveSlotDamaged && Marker(service.CurrentSave) == 1,
                $"a locked last-played slot fell back to slot {service.ActiveSlot}");

            // Passed over for this session only: the pointer still names the locked slot, so the next
            // launch - by when whatever held it has let go - goes back to the newer game in it.
            Check(ReadPointer() == 2, $"a slot that was only locked lost the pointer to slot {ReadPointer()}");
            Check(Boot("relaunch once the last-played slot is free").ActiveSlot == 2,
                "the relaunch did not go back to the slot that was locked");

            coordinator = new SaveCoordinator<GameSave>(service);
            var slots = new SaveSlotService(service, coordinator);
            coordinator.MarkDirty();
            coordinator.SaveBlocking();
            Check(File.ReadAllBytes(slotB).SequenceEqual(slotBBefore), "the locked slot was written after the fall-back");
            Check(!File.Exists(slotB + SaveFileIo.BackupSuffix) && !File.Exists(slotB + SaveFileIo.CorruptSuffix),
                "helper files appeared beside the locked slot");

            // The player carries on in the slot taken up: Continue records it, and changes nothing else.
            int slotChanges = 0;
            service.SlotChanged += () => slotChanges++;
            Check(Complete(slots.LoadSlotAsync(service.ActiveSlot), "Continue after the fall-back"),
                "Continue after the fall-back failed");
            Check(ReadPointer() == 1, $"Continue after the fall-back left the pointer on slot {ReadPointer()}");
            Check(service.ActiveSlot == 1 && slotChanges == 0, "Continue after the fall-back changed the slot");

            IReadOnlyList<SaveSlotSummary> summaries = Complete(slots.ReadSummariesAsync(), "ReadSummaries after the lock");
            Check(summaries[1].IsReadable && summaries[1].IsStarted, "the once-locked slot is not offered once it can be read");

            // --- The picker looked while the slot was locked and showed it as unreadable; by the
            // time the player confirmed the overwrite it opened fine. The game is kept aside first.
            hold = HoldExclusively(slotB);
            Check(hold != null, "gameSave_2.json could not be held again");
            try
            {
                ExpectLoggedProblems("the slot picker reading a locked gameSave_2.json");
                summaries = Complete(slots.ReadSummariesAsync(), "ReadSummaries with slot 2 locked");
            }
            finally
            {
                hold.Dispose();
            }

            Check(summaries[1].Exists && !summaries[1].IsReadable, "a locked slot is not shown as unreadable");
            Check(Complete(slots.StartNewGameAsync(2, GameMode.Discovery), "StartNewGame(2) after the lock"),
                "a new game over the once-locked slot failed");
            Check(File.Exists(slotB + SaveFileIo.CorruptSuffix)
                  && Marker(ReadSave(slotB + SaveFileIo.CorruptSuffix)) == 22,
                "the game shown as unreadable was overwritten without a copy kept aside");
        }

        private static void EmptyFileIsAFreshGame()
        {
            string slot1 = SaveFileIo.SlotPath(1);

            // What the editor's Clear Save leaves behind.
            File.WriteAllText(slot1, "");
            GameSaveService service = Boot("boot with an empty file");
            Check(service.ActiveSlot == 1 && !service.CurrentSave.IsStarted() && !service.IsActiveSlotDamaged,
                "an empty file is not a fresh game");

            File.WriteAllText(slot1, "  \r\n ");
            Check(!Boot("boot with a blank file").IsActiveSlotDamaged, "a blank file is flagged damaged");
            Check(!File.Exists(slot1 + SaveFileIo.CorruptSuffix), "an empty file was treated as damaged");

            // A played slot put through Clear Save - the same steps SaveServiceEditorTools takes: the
            // file emptied, its backup and the other helpers deleted. That is a clean slate, and must
            // not come back as the game it was (an empty file beside a good backup would).
            UseFolder("empty_file_after_clear_save");
            slot1 = SaveFileIo.SlotPath(1);
            WriteSave(slot1, StartedSave(9, LegacyPlayedAt));
            GameSaveService played = Boot("boot on a played game");
            new SaveCoordinator<GameSave>(played).SaveBlocking();
            Check(File.Exists(slot1 + SaveFileIo.BackupSuffix), "the played game's write kept no backup to clear");

            File.WriteAllText(slot1, "");
            SaveFileIo.TryDelete(slot1 + SaveFileIo.TempSuffix);
            SaveFileIo.TryDelete(slot1 + SaveFileIo.BackupSuffix);
            SaveFileIo.TryDelete(slot1 + SaveFileIo.CorruptSuffix);

            GameSaveService cleared = Boot("boot after Clear Save");
            Check(!cleared.CurrentSave.IsStarted() && !cleared.IsActiveSlotDamaged, "Clear Save did not leave a fresh game");
        }

        // A crash can leave a slot's file empty with the real game in its backup - a power cut that
        // kept the swap but not the data, or a direct write cut off after it had emptied the file.
        // That is a game to recover, not an empty slot: taken for empty, the first write would turn
        // the empty file into the backup, and the game would be gone.
        private static void EmptyFileWithBackupIsRecovered()
        {
            string slot1 = SaveFileIo.SlotPath(1);
            string backup1 = slot1 + SaveFileIo.BackupSuffix;
            File.WriteAllText(slot1, "");
            WriteSave(backup1, StartedSave(42, LegacyPlayedAt));

            ExpectLoggedProblems("an empty gameSave.json beside a good backup");
            GameSaveService service = Boot("boot with an empty file and a backup");
            Check(service.ActiveSlot == 1 && Marker(service.CurrentSave) == 42 && service.CurrentSave.IsStarted(),
                "an empty file beside a good backup did not load the backup");
            Check(!service.IsActiveSlotDamaged, "a slot recovered from its backup is flagged damaged");
            Check(!File.Exists(slot1 + SaveFileIo.CorruptSuffix), "an empty file was copied aside as damaged");

            // The first write puts the game back under the real name.
            new SaveCoordinator<GameSave>(service).SaveBlocking();
            Check(Marker(ReadSave(slot1)) == 42, "the recovered game did not reach gameSave.json");

            File.WriteAllText(slot1, " \r\n ");
            WriteSave(backup1, StartedSave(43, LegacyPlayedAt));
            Check(Marker(Boot("boot with a blank file and a backup").CurrentSave) == 43,
                "a blank file beside a good backup did not load the backup");

            // A slot other than the loaded one: the picker shows its game, and it loads.
            UseFolder("empty_file_with_backup_other_slot");
            WriteLegacySave(SaveFileIo.SlotPath(1));
            string slot2 = SaveFileIo.SlotPath(2);
            File.WriteAllText(slot2, "");
            WriteSave(slot2 + SaveFileIo.BackupSuffix, StartedSave(5, Slot2PlayedAt));

            GameSaveService menu = Boot("boot beside an empty gameSave_2.json with a backup");
            var slots = new SaveSlotService(menu, new SaveCoordinator<GameSave>(menu));
            SaveSlotSummary s2 = Complete(slots.ReadSummariesAsync(), "ReadSummaries")[1];
            Check(s2.Exists && s2.IsReadable && s2.IsStarted && s2.LastPlayedAt == Slot2PlayedAt,
                "an empty slot file beside a good backup is not shown as the game it holds");
            Check(Complete(slots.LoadSlotAsync(2), "LoadSlot(2) from its backup") && Marker(menu.CurrentSave) == 5,
                "an empty slot file beside a good backup did not load");

            // The backup cannot be opened: nothing is known about the slot, so it is not taken for
            // empty - nothing is written over it this session, and the next launch reads it.
            UseFolder("empty_file_with_locked_backup");
            slot1 = SaveFileIo.SlotPath(1);
            backup1 = slot1 + SaveFileIo.BackupSuffix;
            File.WriteAllText(slot1, "");
            WriteSave(backup1, StartedSave(44, LegacyPlayedAt));
            byte[] backupBefore = File.ReadAllBytes(backup1);

            FileStream hold = HoldExclusively(backup1);
            if (hold == null)
            {
                Debug.LogWarning($"{LogPrefix} A file opened with FileShare.None does not keep this process out " +
                                 $"here; the locked-backup checks are skipped.");
            }
            else
            {
                GameSaveService locked;
                try
                {
                    ExpectLoggedProblems("an empty gameSave.json whose backup is held open at boot");
                    locked = Boot("boot with an empty file and a locked backup");
                }
                finally
                {
                    hold.Dispose();
                }

                Check(locked.IsActiveSlotDamaged && !locked.CurrentSave.IsStarted(),
                    "an empty file whose backup could not be opened was taken for an empty slot");

                ExpectLoggedProblems("writes refused over the slot whose backup was locked at boot");
                CheckEveryWriteLeavesAlone(locked, new SaveCoordinator<GameSave>(locked), slot1,
                    "the empty gameSave.json whose backup was locked at boot");
                Check(File.ReadAllBytes(backup1).SequenceEqual(backupBefore), "the locked backup changed");
                Check(Marker(Boot("relaunch after the backup is free").CurrentSave) == 44,
                    "the next launch did not recover the game from the backup");
            }

            // A backup with nothing usable in it: the slot really is empty, as it always was.
            UseFolder("empty_file_with_bad_backup");
            slot1 = SaveFileIo.SlotPath(1);
            backup1 = slot1 + SaveFileIo.BackupSuffix;
            File.WriteAllText(slot1, "");
            File.WriteAllText(backup1, "{{ not a save");
            GameSaveService fresh = Boot("boot with an empty file and a useless backup");
            Check(!fresh.CurrentSave.IsStarted() && !fresh.IsActiveSlotDamaged,
                "an empty file beside a useless backup is not a fresh game");
        }

        private static void UnstartedLastSlotFallsBackToNewestStarted()
        {
            // A crash between New Game in slot 3 and its first moment of play: the pointer names a
            // slot with no game in it while slots 1 and 2 have one. Slot 2 was played more recently;
            // slot 1 does not know when it was played (counts as oldest).
            GameSave undated = StartedSave(1, null);
            undated.PlayerStats.SessionsPlayed = 0;
            undated.Album.Add(new AlbumPlacement { PageSetId = "Tokyo", Slot = 0, CardSetId = "Tokyo", CardNumber = 1 });
            WriteSave(SaveFileIo.SlotPath(1), undated);
            WriteSave(SaveFileIo.SlotPath(2), StartedSave(2, Slot2PlayedAt));
            WriteSave(SaveFileIo.SlotPath(3), new GameSaveService().CreateFreshSave());
            WritePointer(3);

            GameSaveService service = Boot("boot on an unstarted slot");
            Check(service.ActiveSlot == 2 && Marker(service.CurrentSave) == 2,
                $"fell back to slot {service.ActiveSlot} instead of the newest started one");
            Check(ReadPointer() == 2, "the pointer was not moved to the slot actually loaded");

            // A tie goes to the lower slot.
            UseFolder("boot_fallback_tie");
            WriteSave(SaveFileIo.SlotPath(1), StartedSave(1, Slot2PlayedAt));
            WriteSave(SaveFileIo.SlotPath(2), StartedSave(2, Slot2PlayedAt));
            WritePointer(3);
            Check(Boot("boot on a tie").ActiveSlot == 1, "a tie did not go to the lower slot");

            // The pointer names a slot whose file never arrived (the cloud sent the pointer first).
            UseFolder("boot_fallback_missing");
            WriteSave(SaveFileIo.SlotPath(1), StartedSave(1, LegacyPlayedAt));
            WritePointer(2);
            Check(Boot("boot on a missing slot").ActiveSlot == 1, "a pointer to a missing slot was followed");
            Check(ReadPointer() == 1, "the pointer to a missing slot was not corrected");

            // The pointer names a slot whose file is damaged with no backup. Unlike a file that could
            // only not be opened, reading it again next launch changes nothing: the pointer moves.
            UseFolder("boot_fallback_damaged");
            WriteSave(SaveFileIo.SlotPath(1), StartedSave(1, LegacyPlayedAt));
            File.WriteAllText(SaveFileIo.SlotPath(2), "{{ not a save");
            WritePointer(2);
            ExpectLoggedProblems("a damaged last-played gameSave_2.json");
            Check(Boot("boot on a damaged slot").ActiveSlot == 1, "a pointer to a damaged slot was followed");
            Check(ReadPointer() == 1, "the pointer to a damaged slot was not corrected");

            // Nothing started anywhere: stay where the pointer says, on a fresh game, and leave it.
            UseFolder("boot_fallback_nothing");
            WritePointer(3);
            GameSaveService nothing = Boot("boot with nothing started");
            Check(nothing.ActiveSlot == 3 && !nothing.CurrentSave.IsStarted(), "a player with no game moved slot");
            Check(ReadPointer() == 3, "the pointer moved with no game to move to");
        }

        private static void BadPointerFallsBackToSlot1()
        {
            WriteSave(SaveFileIo.SlotPath(1), StartedSave(1, LegacyPlayedAt));
            WriteSave(SaveFileIo.SlotPath(2), StartedSave(2, Slot2PlayedAt));

            File.WriteAllText(SaveFileIo.IndexPath, "not a pointer");
            Check(Boot("boot with a garbled pointer").ActiveSlot == 1, "a garbled pointer was followed");

            WritePointer(9);
            Check(Boot("boot with an out-of-range pointer").ActiveSlot == 1, "an out-of-range pointer was followed");

            File.WriteAllText(SaveFileIo.IndexPath, "");
            Check(Boot("boot with an empty pointer").ActiveSlot == 1, "an empty pointer was followed");

            WritePointer(2);
            Check(Boot("boot with a good pointer").ActiveSlot == 2, "a good pointer was not followed");
        }

        // The menu's Continue goes through LoadSlotAsync on the loaded slot, right before the room
        // loads. It must only ever bring the pointer up to date: never swap or reread the save, and
        // not even rewrite a pointer that already names the slot.
        private static void ContinueRecordsThePointerOnlyWhenNeeded()
        {
            WriteSave(SaveFileIo.SlotPath(1), StartedSave(1, LegacyPlayedAt));
            WriteSave(SaveFileIo.SlotPath(2), StartedSave(2, Slot2PlayedAt));

            // Spelled the way this build never writes it, so a rewrite would show.
            const string handWritten = "{ \"LastSlot\": 2 }";
            File.WriteAllText(SaveFileIo.IndexPath, handWritten);

            GameSaveService service = Boot("boot on the pointer's slot");
            var slots = new SaveSlotService(service, new SaveCoordinator<GameSave>(service));
            GameSave loaded = service.CurrentSave;
            int slotChanges = 0;
            service.SlotChanged += () => slotChanges++;

            Check(service.ActiveSlot == 2, $"booted into slot {service.ActiveSlot}");
            Check(Complete(slots.LoadSlotAsync(2), "Continue on slot 2"), "Continue on slot 2 failed");
            Check(File.ReadAllText(SaveFileIo.IndexPath) == handWritten, "Continue rewrote a pointer that already named its slot");
            Check(ReferenceEquals(service.CurrentSave, loaded) && slotChanges == 0, "Continue swapped the loaded save");

            // A pointer that names no slot is replaced by one that does.
            File.WriteAllText(SaveFileIo.IndexPath, "not a pointer");
            GameSaveService garbled = Boot("boot with a garbled pointer");
            var garbledSlots = new SaveSlotService(garbled, new SaveCoordinator<GameSave>(garbled));
            Check(Complete(garbledSlots.LoadSlotAsync(1), "Continue after a garbled pointer"), "Continue after a garbled pointer failed");
            Check(ReadPointer() == 1, "Continue did not replace a garbled pointer");

            // Nothing to continue: a fresh game in the loaded slot is not offered, and nothing is written.
            UseFolder("continue_pointer_nothing");
            GameSaveService nothing = Boot("boot with no game at all");
            var nothingSlots = new SaveSlotService(nothing, new SaveCoordinator<GameSave>(nothing));
            Check(!Complete(nothingSlots.LoadSlotAsync(1), "Continue with no game"), "Continue loaded a game that was never started");
            Check(Directory.GetFiles(SaveFileIo.SaveDirectory).Length == 0, "Continue with no game wrote a file");
        }

        // The quit path writes on the main thread while an auto-save may still be writing the same
        // file on a worker. Whatever the timing, the newer of the two is what is left, whole, with no
        // temp file behind it - and a write that only gets going after a newer one landed is dropped.
        private static void ConcurrentWritesLeaveTheNewest()
        {
            string path = SaveFileIo.SlotPath(1);
            string backup = path + SaveFileIo.BackupSuffix;

            long older = SaveFileIo.TakeWriteTicket();
            long newer = SaveFileIo.TakeWriteTicket();
            SaveFileIo.WriteAtomic(path, "{\"who\":\"newer\"}", newer);

            ExpectLoggedProblems("older writes dropped because a newer one had already landed");
            SaveFileIo.WriteAtomic(path, "{\"who\":\"older\"}", older);
            Check(File.ReadAllText(path) == "{\"who\":\"newer\"}", "an older write landed over a newer one");

            // Raced for real: a big write on a worker thread - big enough to still be on the disk when
            // the other starts - and the quit path's on this one, started a little later each round
            // so it lands before, during and after the worker's.
            string padding = new string('x', 1 << 20);
            string previous = File.ReadAllText(path);

            for (int round = 0; round < 12; round++)
            {
                string workerContents = "{\"round\":" + round + ",\"who\":\"worker\",\"pad\":\"" + padding + "\"}";
                string mainContents = "{\"round\":" + round + ",\"who\":\"main\"}";
                long workerTicket = SaveFileIo.TakeWriteTicket();
                Exception workerFailure = null;

                using (var go = new ManualResetEventSlim(false))
                {
                    var worker = new Thread(() =>
                    {
                        try
                        {
                            go.Wait();
                            SaveFileIo.WriteAtomic(path, workerContents, workerTicket);
                        }
                        catch (Exception e)
                        {
                            workerFailure = e;
                        }
                    });

                    worker.Start();
                    go.Set();
                    Thread.Sleep(round % 4);
                    SaveFileIo.WriteAtomic(path, mainContents);
                    worker.Join();
                }

                Check(workerFailure == null, $"round {round}: the worker's write threw: {workerFailure?.Message}");
                Check(File.ReadAllText(path) == mainContents, $"round {round}: the newer write is not what was left");
                Check(!File.Exists(path + SaveFileIo.TempSuffix), $"round {round}: a temp file was left behind");

                // The worker either landed first (and is the backup now) or was dropped (and the
                // backup is what the file held before the round). Never a part of either.
                string kept = File.ReadAllText(backup);
                Check(kept == workerContents || kept == previous, $"round {round}: the backup is not a whole version");

                previous = mainContents;
            }
        }

        // The play-mode smoke test's hook: the environment variable moves every save file, and the
        // self-test's own override still wins over it. Only paths are worked out here - nothing is
        // read or written while the override is lifted.
        private static void EditorDirectoryVariableMovesTheSaveFolder()
        {
            string previousOverride = SaveFileIo.DirectoryOverride;
            string previousVariable = Environment.GetEnvironmentVariable(SaveFileIo.EditorDirectoryVariable);
            string folder = Path.Combine(_root, "from_environment");

            try
            {
                SaveFileIo.DirectoryOverride = null;
                Environment.SetEnvironmentVariable(SaveFileIo.EditorDirectoryVariable, " \"" + folder + "\" ");

                Check(SaveFileIo.SaveDirectory == folder, $"the variable gave the folder '{SaveFileIo.SaveDirectory}'");
                Check(SaveFileIo.SlotPath(2) == Path.Combine(folder, "gameSave_2.json"), "slot 2 is not in the variable's folder");
                Check(SaveFileIo.IndexPath == Path.Combine(folder, SaveFileIo.IndexFileName), "the pointer is not in the variable's folder");

                SaveFileIo.DirectoryOverride = previousOverride;
                Check(SaveFileIo.SaveDirectory == previousOverride, "the variable won over DirectoryOverride");
            }
            finally
            {
                Environment.SetEnvironmentVariable(SaveFileIo.EditorDirectoryVariable, previousVariable);
                SaveFileIo.DirectoryOverride = previousOverride;
            }
        }

        private static void MissingMainFileWithBackupIsRestored()
        {
            // Only this build's writer can leave a backup with no file beside it (a refused swap
            // whose direct write then failed too). The backup is the slot's game, not litter.
            WriteSave(SaveFileIo.SlotPath(2) + SaveFileIo.BackupSuffix, StartedSave(5, Slot2PlayedAt));
            WritePointer(2);

            ExpectLoggedProblems("a slot file missing beside its backup");
            GameSaveService service = Boot("boot with only a backup");
            Check(service.ActiveSlot == 2 && Marker(service.CurrentSave) == 5, "the lone backup was not loaded");
        }

        // A damaged file (a power cut's NUL bytes, say) whose good backup is held open by another
        // program at that moment. The backup is the slot's game, so the slot must be treated like a
        // file that could not be opened - passed over for the session, never given up: the pointer
        // stays on it, the next launch recovers it, and a new game written over it keeps the backup.
        private static void DamagedFileWithALockedBackupIsNotGivenUp()
        {
            string slot1 = SaveFileIo.SlotPath(1);
            string slot2 = SaveFileIo.SlotPath(2);
            string backup2 = slot2 + SaveFileIo.BackupSuffix;
            const string garbage = "\0\0\0\0\0\0\0\0";

            WriteSave(slot1, StartedSave(1, LegacyPlayedAt));
            File.WriteAllText(slot2, garbage);
            WriteSave(backup2, StartedSave(22, Slot2PlayedAt));
            WritePointer(2);
            byte[] backupBefore = File.ReadAllBytes(backup2);

            FileStream hold = HoldExclusively(backup2);
            if (hold == null)
            {
                Debug.LogWarning($"{LogPrefix} A file opened with FileShare.None does not keep this process out " +
                                 $"here; the damaged-file-with-locked-backup checks are skipped.");
                return;
            }

            GameSaveService service;
            SaveSlotRead<GameSave> lockedRead;
            SaveSlotSummary lockedSummary;
            try
            {
                ExpectLoggedProblems("a damaged last-played gameSave_2.json whose backup is held open at boot");
                service = Boot("boot with a damaged gameSave_2.json and a locked backup");
                lockedRead = Complete(service.ReadSlotAsync(2, preserveCorrupt: false), "ReadSlot(2) with the backup locked");
                var lockedSlots = new SaveSlotService(service, new SaveCoordinator<GameSave>(service));
                lockedSummary = Complete(lockedSlots.ReadSummariesAsync(), "ReadSummaries with the backup locked")[1];
            }
            finally
            {
                hold.Dispose();
            }

            Check(lockedRead.Status == SaveSlotReadStatus.Inaccessible,
                $"a damaged file beside a backup that could not be opened read as {lockedRead.Status}");
            Check(lockedSummary.Exists && !lockedSummary.IsReadable, "the slot is not shown as unreadable while its backup is held");
            Check(service.ActiveSlot == 1 && !service.IsActiveSlotDamaged && Marker(service.CurrentSave) == 1,
                $"boot took up slot {service.ActiveSlot} instead of falling back to slot 1");
            Check(ReadPointer() == 2, $"the pointer moved off the slot whose backup was only locked, to slot {ReadPointer()}");
            Check(File.Exists(slot2 + SaveFileIo.CorruptSuffix) && File.ReadAllText(slot2 + SaveFileIo.CorruptSuffix) == garbage,
                "boot did not keep the damaged file aside");
            Check(File.ReadAllBytes(backup2).SequenceEqual(backupBefore), "the locked backup changed");

            GameSaveService relaunch = Boot("relaunch once the backup is free");
            Check(relaunch.ActiveSlot == 2 && Marker(relaunch.CurrentSave) == 22 && !relaunch.IsActiveSlotDamaged,
                "the next launch did not recover slot 2's game from its backup");

            // --- The only slot: boot holds a stand-in, and a new game started in it once the backup
            // is free keeps that backup - the slot's real game - as the copy aside. Otherwise the
            // new game's write would swap the damaged file in as the backup, and the game would go.
            UseFolder("damaged_file_locked_backup_only_slot");
            slot1 = SaveFileIo.SlotPath(1);
            string backup1 = slot1 + SaveFileIo.BackupSuffix;
            File.WriteAllText(slot1, garbage);
            WriteSave(backup1, StartedSave(44, LegacyPlayedAt));
            backupBefore = File.ReadAllBytes(backup1);

            hold = HoldExclusively(backup1);
            Check(hold != null, "gameSave.json.bak could not be held");
            try
            {
                ExpectLoggedProblems("a damaged gameSave.json, the only slot, whose backup is held open at boot");
                service = Boot("boot with a damaged gameSave.json and a locked backup");
            }
            finally
            {
                hold.Dispose();
            }

            Check(service.ActiveSlot == 1 && service.IsActiveSlotDamaged && !service.CurrentSave.IsStarted(),
                "a damaged file with a locked backup is not held as a stand-in");

            var coordinator = new SaveCoordinator<GameSave>(service);
            ExpectLoggedProblems("writes refused over the slot whose backup was locked at boot");
            CheckEveryWriteLeavesAlone(service, coordinator, slot1, "the damaged gameSave.json whose backup was locked");
            Check(File.ReadAllBytes(backup1).SequenceEqual(backupBefore), "a refused write changed the backup");

            var slots = new SaveSlotService(service, coordinator);
            Check(Complete(slots.StartNewGameAsync(1, GameMode.Classic), "StartNewGame(1) over the stand-in"),
                "a new game over the damaged slot failed");
            Check(ReadSave(slot1).Mode == GameMode.Classic && !ReadSave(slot1).IsStarted(), "the new game did not reach gameSave.json");
            Check(File.Exists(slot1 + SaveFileIo.CorruptSuffix) && Marker(ReadSave(slot1 + SaveFileIo.CorruptSuffix)) == 44,
                "the good backup was overwritten by the new game without a copy kept aside");
        }

        // New Game over a slot the picker showed as unreadable, from the other slot. Which file is
        // the slot's game decides which copy is kept: a backup that is a save is the game every read
        // loads, and the new game's write is about to swap the damaged file in over it.
        private static void NewGameOverADamagedSlotKeepsItsBackup()
        {
            string slot2 = SaveFileIo.SlotPath(2);
            string backup2 = slot2 + SaveFileIo.BackupSuffix;
            const string garbage = "{\"PlayerStats\":{\"SessionsPlayed\":";
            const string garbageBackup = "{\"Album\":[{\"PageSetId\":";

            // --- Both damaged: no telling which is more recoverable, so both are kept.
            WriteLegacySave(SaveFileIo.SlotPath(1));
            File.WriteAllText(slot2, garbage);
            File.WriteAllText(backup2, garbageBackup);

            GameSaveService service = Boot("boot next to a gameSave_2.json and backup both damaged");
            var slots = new SaveSlotService(service, new SaveCoordinator<GameSave>(service));

            ExpectLoggedProblems("a new game over a gameSave_2.json whose backup is damaged too");
            SaveSlotSummary shown = Complete(slots.ReadSummariesAsync(), "ReadSummaries, both damaged")[1];
            Check(shown.Exists && !shown.IsReadable, "a slot with both files damaged is not shown as unreadable");
            Check(Complete(slots.StartNewGameAsync(2, GameMode.Classic), "StartNewGame(2), both damaged"),
                "a new game over a slot with both files damaged failed");
            Check(File.Exists(slot2 + SaveFileIo.CorruptSuffix) && File.ReadAllText(slot2 + SaveFileIo.CorruptSuffix) == garbage,
                "the damaged file was not kept aside");
            Check(File.Exists(slot2 + SaveFileIo.CorruptBackupSuffix)
                  && File.ReadAllText(slot2 + SaveFileIo.CorruptBackupSuffix) == garbageBackup,
                "the damaged backup was thrown away by the new game without a copy kept aside");
            Check(ReadSave(slot2).Mode == GameMode.Classic && !ReadSave(slot2).IsStarted(), "gameSave_2.json does not hold the new game");

            // --- A good backup, held open while the picker looked: the backup is the copy kept.
            UseFolder("new_game_over_damaged_slot_good_backup");
            slot2 = SaveFileIo.SlotPath(2);
            backup2 = slot2 + SaveFileIo.BackupSuffix;
            WriteLegacySave(SaveFileIo.SlotPath(1));
            File.WriteAllText(slot2, garbage);
            WriteSave(backup2, StartedSave(55, Slot2PlayedAt));

            service = Boot("boot next to a damaged gameSave_2.json with a good backup");
            slots = new SaveSlotService(service, new SaveCoordinator<GameSave>(service));

            FileStream hold = HoldExclusively(backup2);
            if (hold == null)
            {
                Debug.LogWarning($"{LogPrefix} A file opened with FileShare.None does not keep this process out " +
                                 $"here; the good-backup checks are skipped.");
                return;
            }

            try
            {
                ExpectLoggedProblems("the slot picker reading a damaged gameSave_2.json whose backup is held open");
                shown = Complete(slots.ReadSummariesAsync(), "ReadSummaries with the backup locked")[1];
            }
            finally
            {
                hold.Dispose();
            }

            Check(shown.Exists && !shown.IsReadable, "the slot is not shown as unreadable while its backup is held");
            Check(Complete(slots.StartNewGameAsync(2, GameMode.Discovery), "StartNewGame(2) over a good backup"),
                "a new game over a damaged slot with a good backup failed");
            Check(File.Exists(slot2 + SaveFileIo.CorruptSuffix) && Marker(ReadSave(slot2 + SaveFileIo.CorruptSuffix)) == 55,
                "the good backup was not the copy kept aside");
            Check(!File.Exists(slot2 + SaveFileIo.CorruptBackupSuffix), "a good backup was kept as a damaged one");
            Check(ReadSave(slot2).Mode == GameMode.Discovery, "gameSave_2.json does not hold the new game");
        }

        // Bookkeeping (a stamp re-applied every boot) that cannot be written must not hold New Game
        // and Load Game hostage to a file that cannot be written - but a real unsaved change still
        // stops the switch, however it is mixed with bookkeeping.
        private static void BookkeepingAloneNeverHoldsASwitchHostage()
        {
            string slot1 = SaveFileIo.SlotPath(1);
            string slot2 = SaveFileIo.SlotPath(2);
            string slot3 = SaveFileIo.SlotPath(3);
            WriteLegacySave(slot1);
            WriteSave(slot2, StartedSave(2, Slot2PlayedAt));

            GameSaveService service = Boot("boot before the bookkeeping switches");
            Check(service.ActiveSlot == 1, $"booted into slot {service.ActiveSlot}");
            GameSave original = service.CurrentSave;
            byte[] slot1Before = File.ReadAllBytes(slot1);

            int slotChanges = 0;
            service.SlotChanged += () => slotChanges++;

            // A write that got through would show.
            service.CurrentSave.Currencies[CurrencyType.SkillPoints] = 8;

            SaveCoordinator<GameSave> coordinator;
            SaveSlotService slots;

            File.SetAttributes(slot1, FileAttributes.ReadOnly);
            try
            {
                // A real change, then bookkeeping on top: still a real change to lose.
                coordinator = new SaveCoordinator<GameSave>(service);
                slots = new SaveSlotService(service, coordinator);
                coordinator.MarkDirty();
                coordinator.MarkBookkeepingDirty();

                ExpectLoggedProblems("leaving an unwritable slot with a real change and bookkeeping pending");
                Check(!Complete(slots.StartNewGameAsync(3, GameMode.Classic), "StartNewGame(3), real change then bookkeeping"),
                    "a new game went ahead although a real change could not be saved");
                Check(service.ActiveSlot == 1 && ReferenceEquals(service.CurrentSave, original) && slotChanges == 0,
                    "a refused new game changed the loaded save");
                Check(coordinator.HasUnsavedChanges, "a refused new game dropped the unsaved changes");
                Check(!File.Exists(slot3), "the new game was written although the switch was refused");

                // Bookkeeping, then a real change: the real change makes it essential.
                coordinator = new SaveCoordinator<GameSave>(service);
                slots = new SaveSlotService(service, coordinator);
                coordinator.MarkBookkeepingDirty();
                coordinator.MarkDirty();

                ExpectLoggedProblems("leaving an unwritable slot with bookkeeping and then a real change pending");
                Check(!Complete(slots.LoadSlotAsync(2), "LoadSlot(2), bookkeeping then real change"),
                    "a load went ahead although a real change could not be saved");
                Check(service.ActiveSlot == 1 && ReferenceEquals(service.CurrentSave, original) && slotChanges == 0,
                    "a refused load changed the loaded save");
                Check(coordinator.HasUnsavedChanges, "a refused load dropped the unsaved changes");

                // Bookkeeping whose own write failed is still only bookkeeping - until a real change.
                coordinator = new SaveCoordinator<GameSave>(service);
                slots = new SaveSlotService(service, coordinator);
                coordinator.MarkBookkeepingDirty();

                ExpectLoggedProblems("an auto-save of bookkeeping over an unwritable gameSave.json");
                Check(!Complete(coordinator.SaveNow(), "SaveNow of bookkeeping"), "a write to a read-only file reported success");
                Check(coordinator.HasUnsavedChanges, "a failed write of bookkeeping forgot it");

                coordinator.MarkDirty();
                ExpectLoggedProblems("leaving an unwritable slot after bookkeeping failed and a real change followed");
                Check(!Complete(slots.LoadSlotAsync(2), "LoadSlot(2), failed bookkeeping then real change"),
                    "a real change after failed bookkeeping did not stop the load");
                Check(service.ActiveSlot == 1 && slotChanges == 0, "a refused load changed the slot");

                // Nothing but bookkeeping: the load goes ahead without it, and the file is left alone.
                coordinator = new SaveCoordinator<GameSave>(service);
                slots = new SaveSlotService(service, coordinator);
                coordinator.MarkBookkeepingDirty();
                Check(!Complete(coordinator.SaveNow(), "SaveNow of bookkeeping again"), "a write to a read-only file reported success");

                ExpectLoggedProblems("leaving an unwritable slot with only bookkeeping pending, for a load");
                Check(Complete(slots.LoadSlotAsync(2), "LoadSlot(2), bookkeeping only"),
                    "a load was refused over bookkeeping alone");
                Check(service.ActiveSlot == 2 && Marker(service.CurrentSave) == 2 && slotChanges == 1,
                    $"the load left slot {service.ActiveSlot} active");
                Check(!coordinator.HasUnsavedChanges, "the loaded slot inherited the old slot's bookkeeping");
                Check(ReadPointer() == 2, $"pointer names slot {ReadPointer()}");
            }
            finally
            {
                File.SetAttributes(slot1, FileAttributes.Normal);
            }

            Check(File.ReadAllBytes(slot1).SequenceEqual(slot1Before), "a refused or skipped flush wrote slot 1");

            // The same for a new game, leaving slot 2.
            byte[] slot2Before = File.ReadAllBytes(slot2);
            File.SetAttributes(slot2, FileAttributes.ReadOnly);
            try
            {
                service.CurrentSave.Currencies[CurrencyType.SkillPoints] = 9;
                coordinator.MarkBookkeepingDirty();

                ExpectLoggedProblems("leaving an unwritable slot with only bookkeeping pending, for a new game");
                Check(Complete(slots.StartNewGameAsync(3, GameMode.Discovery), "StartNewGame(3), bookkeeping only"),
                    "a new game was refused over bookkeeping alone");
                Check(service.ActiveSlot == 3 && service.CurrentSave.Mode == GameMode.Discovery && slotChanges == 2,
                    $"the new game left slot {service.ActiveSlot} active");
                Check(!coordinator.HasUnsavedChanges, "the new game inherited the old slot's bookkeeping");
                Check(ReadSave(slot3).Mode == GameMode.Discovery, "the new game did not reach gameSave_3.json");
            }
            finally
            {
                File.SetAttributes(slot2, FileAttributes.Normal);
            }

            Check(File.ReadAllBytes(slot2).SequenceEqual(slot2Before), "a skipped flush wrote slot 2");

            // A successful write clears it: bookkeeping marked after that is bookkeeping again, not
            // a leftover real change.
            coordinator.MarkDirty();
            Check(Complete(coordinator.SaveNow(), "SaveNow on slot 3"), "saving slot 3 failed");
            Check(!coordinator.HasUnsavedChanges, "a successful write left the save marked");

            File.SetAttributes(slot3, FileAttributes.ReadOnly);
            try
            {
                coordinator.MarkBookkeepingDirty();
                ExpectLoggedProblems("leaving an unwritable slot 3 with only bookkeeping pending since its last write");
                Check(Complete(slots.LoadSlotAsync(1), "LoadSlot(1), bookkeeping only since the last write"),
                    "a real change already written still counted against the switch");
                Check(service.ActiveSlot == 1, $"the load left slot {service.ActiveSlot} active");
            }
            finally
            {
                File.SetAttributes(slot3, FileAttributes.Normal);
            }
        }

        // The A-to-Z warning's list of the other slots' saves. Asked for before boot has settled on
        // its slot, it must not read "the others" of slot 1 and keep them for the session; and a list
        // read for one active slot is no answer once another is active.
        private static void OtherSlotSavesWaitForBootAndFollowTheActiveSlot()
        {
            WriteSave(SaveFileIo.SlotPath(1), StartedSave(1, LegacyPlayedAt));
            WriteSave(SaveFileIo.SlotPath(2), StartedSave(2, Slot2PlayedAt));
            WriteSave(SaveFileIo.SlotPath(3), StartedSave(3, LegacyPlayedAt));
            WritePointer(2);

            // The scenes are set up before the save lands: the slot service exists, the save does not.
            var service = new GameSaveService();
            var slots = new SaveSlotService(service, new SaveCoordinator<GameSave>(service));

            IReadOnlyList<GameSave> early = Complete(slots.ReadOtherSlotSavesAsync(), "ReadOtherSlotSaves before boot");
            Check(early.Count == 0, $"{early.Count} other saves were read before boot knew its slot");
            Check(slots.OtherSlotSavesIfRead == null, "a read made before boot knew its slot was kept");

            Complete(service.Initialize(), "boot after the early read");
            Check(service.ActiveSlot == 2, $"booted into slot {service.ActiveSlot}");

            IReadOnlyList<GameSave> others = Complete(slots.ReadOtherSlotSavesAsync(), "ReadOtherSlotSaves after boot");
            Check(others.Select(save => Marker(save)).OrderBy(marker => marker).SequenceEqual(new long[] { 1, 3 }),
                "the other saves are not slots 1 and 3: " + string.Join(", ", others.Select(save => Marker(save))));
            Check(ReferenceEquals(slots.OtherSlotSavesIfRead, others), "the other slots' saves were not kept");

            // The active slot moves without the slot service doing it: the list kept is for the
            // wrong slot now, and counts as never read.
            service.ActivateSlot(1, ReadSave(SaveFileIo.SlotPath(1)));
            Check(slots.OtherSlotSavesIfRead == null, "a list read for slot 2 is still offered with slot 1 active");

            others = Complete(slots.ReadOtherSlotSavesAsync(), "ReadOtherSlotSaves after the slot moved");
            Check(others.Select(save => Marker(save)).OrderBy(marker => marker).SequenceEqual(new long[] { 2, 3 }),
                "the other saves are not slots 2 and 3: " + string.Join(", ", others.Select(save => Marker(save))));
        }

        // ---- Harness ----------------------------------------------------------------------------

        private static void RunCase(string name, Action body)
        {
            try
            {
                UseFolder(name);
                body();
                CheckFolderHygiene(_root);
                Debug.Log($"{LogPrefix} ok: {name}");
            }
            catch (Exception e)
            {
                _failures.Add($"{name}: {e.Message}");
                Debug.LogError($"{LogPrefix} FAILED {name}: {e}");
            }
        }

        // Every path is worked out from the override when it is asked for, so one taken before this
        // still names the previous folder: a case that moves on to a new folder takes its paths again.
        private static void UseFolder(string name)
        {
            string folder = Path.Combine(_root, name);
            Directory.CreateDirectory(folder);
            SaveFileIo.DirectoryOverride = folder;
        }

        // No write may leave a temp file behind, and every file the services create must either
        // match the Steam Auto-Cloud pattern gameSave*.json or be a helper that cannot match it.
        private static void CheckFolderHygiene(string folder)
        {
            foreach (string file in Directory.GetFiles(folder, "*", SearchOption.AllDirectories))
            {
                string name = Path.GetFileName(file);
                Check(!name.EndsWith(SaveFileIo.TempSuffix, StringComparison.Ordinal), $"a temp file was left behind: {name}");

                bool cloudFile = name.StartsWith(SaveFileIo.SlotFileStem, StringComparison.Ordinal)
                                 && name.EndsWith(SaveFileIo.SaveFileExtension, StringComparison.Ordinal);
                bool helper = name.EndsWith(SaveFileIo.BackupSuffix, StringComparison.Ordinal)
                              || name.EndsWith(SaveFileIo.CorruptSuffix, StringComparison.Ordinal);

                Check(cloudFile || helper, $"unexpected file: {name}");
            }
        }

        private static GameSaveService Boot(string what)
        {
            var service = new GameSaveService();
            Complete(service.Initialize(), what);
            Check(service.CurrentSave != null, $"{what}: no save after boot");
            return service;
        }

        private static void Complete(UniTask task, string what)
        {
            if (task.Status == UniTaskStatus.Pending)
            {
                _leftPending = true;
                throw new InvalidOperationException(
                    $"{what} did not finish synchronously - it is waiting on the player loop.");
            }

            task.GetAwaiter().GetResult();
        }

        private static T Complete<T>(UniTask<T> task, string what)
        {
            if (task.Status == UniTaskStatus.Pending)
            {
                _leftPending = true;
                throw new InvalidOperationException(
                    $"{what} did not finish synchronously - it is waiting on the player loop.");
            }

            return task.GetAwaiter().GetResult();
        }

        private static void Check(bool condition, string failure)
        {
            if (!condition)
                throw new InvalidOperationException(failure);
        }

        private static void ExpectLoggedProblems(string what)
        {
            Debug.Log($"{LogPrefix} Expected: the warnings/errors that follow are about {what}.");
        }

        // Every route by which a write reaches the disk, one after another, with the save changed in
        // memory so a write that did get through would show: the quit path, an auto-save's SaveNow,
        // a forced SaveNow (Pause -> Main Menu, the endgame record), and the save service itself.
        // The file must stay byte for byte what it was, and none of them may report a failure - a
        // failed flush would stop the player leaving the slot.
        private static void CheckEveryWriteLeavesAlone(
            GameSaveService service,
            SaveCoordinator<GameSave> coordinator,
            string path,
            string what)
        {
            byte[] before = File.ReadAllBytes(path);
            service.CurrentSave.Currencies[CurrencyType.SkillPoints] = 123;

            coordinator.MarkDirty();
            coordinator.SaveBlocking();
            Check(!coordinator.HasUnsavedChanges, $"the quit path reported a failure over {what}");
            Check(File.ReadAllBytes(path).SequenceEqual(before), $"the quit path wrote over {what}");

            coordinator.MarkDirty();
            Check(Complete(coordinator.SaveNow(), "SaveNow"), $"an auto-save over {what} reported a failure");
            Check(File.ReadAllBytes(path).SequenceEqual(before), $"an auto-save wrote over {what}");

            Check(Complete(coordinator.SaveNow(force: true), "SaveNow(force)"), $"a forced save over {what} reported a failure");
            Check(File.ReadAllBytes(path).SequenceEqual(before), $"a forced save wrote over {what}");

            service.SaveBlocking();
            Complete(service.Save(), "Save");
            Check(File.ReadAllBytes(path).SequenceEqual(before), $"the save service wrote over {what}");
            Check(!File.Exists(path + SaveFileIo.TempSuffix), $"a refused write left a temp file beside {what}");
        }

        // Holds a file the way another program can - open, sharing nothing - and hands back the
        // handle if that really keeps this process out, as it does on Windows. Null, with nothing
        // held, where it does not. Dispose the handle to let go; nothing here ever waits on it.
        private static FileStream HoldExclusively(string path)
        {
            var hold = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

            try
            {
                File.ReadAllText(path);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                return hold;
            }
            catch
            {
                hold.Dispose();
                throw;
            }

            hold.Dispose();
            return null;
        }

        // ---- Fixtures ---------------------------------------------------------------------------

        private static GameSave StartedSave(long marker, DateTime? lastPlayedAt)
        {
            GameSave save = new GameSaveService().CreateFreshSave();
            save.Currencies[CurrencyType.SkillPoints] = marker;
            save.PlayerStats.SessionsPlayed = 2;
            save.PlayerStats.LastPlayedAt = lastPlayedAt;
            return save;
        }

        // A save as a build from before slots and modes wrote it: started, finished, an impossible
        // tally to check the clamp, and no Mode or DiscoveredSets fields at all.
        private static void WriteLegacySave(string path)
        {
            GameSave legacy = StartedSave(LegacyMarker, LegacyPlayedAt);
            legacy.BuildVersion = "0.40";
            legacy.Album.Add(new AlbumPlacement { PageSetId = "Tokyo", Slot = 0, CardSetId = "Tokyo", CardNumber = 1 });
            legacy.PlayerStats.CorrectlyPlacedCards = 150;
            legacy.PlayerStats.TotalCards = 100;
            legacy.PlayerStats.PlaytimeSeconds = 3600d;
            legacy.Endgame = new EndgameSummary { Stats = legacy.PlayerStats.Clone(), CompletedAt = LegacyPlayedAt };
            legacy.AlphabeticalRun = AlphabeticalRunState.Unknown;

            JObject json = JObject.FromObject(legacy);
            json.Remove(nameof(GameSave.Mode));
            json.Remove(nameof(GameSave.DiscoveredSets));

            File.WriteAllText(path, json.ToString(Formatting.None));
        }

        private static void WriteSave(string path, GameSave save)
        {
            File.WriteAllText(path, JsonConvert.SerializeObject(save, Formatting.None));
        }

        private static GameSave ReadSave(string path)
        {
            GameSave save = JsonConvert.DeserializeObject<GameSave>(File.ReadAllText(path));
            Check(save != null, $"'{Path.GetFileName(path)}' holds no save");
            return save;
        }

        private static GameSave RoundTrip(GameSave save)
        {
            return JsonConvert.DeserializeObject<GameSave>(JsonConvert.SerializeObject(save, Formatting.None));
        }

        private static void WritePointer(int slot)
        {
            File.WriteAllText(SaveFileIo.IndexPath, SaveFileIo.SerializeIndex(slot));
        }

        private static int ReadPointer()
        {
            if (!File.Exists(SaveFileIo.IndexPath))
                return 0;

            SaveSlotIndex index = JsonConvert.DeserializeObject<SaveSlotIndex>(File.ReadAllText(SaveFileIo.IndexPath));
            return index == null ? 0 : index.LastSlot;
        }

        private static long Marker(GameSave save)
        {
            return save.Currencies != null && save.Currencies.TryGetValue(CurrencyType.SkillPoints, out long value)
                ? value
                : -1;
        }
    }
}
