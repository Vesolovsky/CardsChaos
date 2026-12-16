using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using UnityEngine;
using Vesolovsky.Core.Services.Save;
using Vesolovsky.Game.Services.Achievements;
using Zenject;

namespace Vesolovsky.Game.Services.Save
{
    /// <summary>
    /// The game's <see cref="ISaveSlots"/>: three slots over the one save service.
    ///
    /// Every change of slot follows the same order, and the order is the point of this class:
    /// <list type="number">
    /// <item>Take the coordinator's exclusive scope, so no auto-save or queued write can land
    /// half-way through and the write in flight (if any) has finished.</item>
    /// <item>Write the slot being left if it has unsaved changes - its last changes belong in its
    /// own file, not in limbo. (Unless its file could not be read at boot: then nothing is written
    /// over it, and the slot can still be left. A write that fails stops the switch - unless all it
    /// failed to write was bookkeeping the next load redoes.)</item>
    /// <item>Put the incoming save on disk (a new game, after copying an unreadable file it replaces
    /// aside) or read it off disk (a load). If that fails, stop: nothing has changed, the old slot
    /// is still loaded and no file was overwritten.</item>
    /// <item>Swap the loaded save and the active slot in one step, which tells every cache on the
    /// project context to drop what it took from the old save.</item>
    /// <item>Record the slot as last played. A failure here is logged and nothing more: the game is
    /// already in place, and at worst the next launch opens the previous slot.</item>
    /// </list>
    ///
    /// Only ever used from the main menu - see <see cref="ISaveSlots"/>.
    /// </summary>
    public class SaveSlotService : ISaveSlots
    {
        public event Action ActiveSlotChanged;

        private readonly ISaveSlotStore<GameSave> _store;
        private readonly ISaveCoordinator _saveCoordinator;

        // Bumped every time the active slot changes. A read of the other slots that started before a
        // change describes the wrong set of slots by the time it lands, so it is handed back to its
        // caller but not kept.
        private int _activationCount;

        // The other slots' saves, and the active slot they were read for. The activation count
        // only hears about changes made here; the slot is checked as well, because the active slot
        // can also move under this service without one - boot settles on its slot after the scenes
        // that ask for this have already been set up, and before it does the store reports slot 1
        // whatever the pointer says. A list read for any slot but the active one describes the
        // wrong saves (the active slot's own disk copy among them, the real other slot missing),
        // so it is treated as never read.
        private IReadOnlyList<GameSave> _otherSlotSaves;
        private int _otherSlotSavesFor;

        // One new game or load at a time - and Continue's pointer write counts as one. The slot
        // picker never allows two, but a double click that slipped through must not start a second
        // switch behind the first one's back.
        private bool _isChangingSlot;

        // The slots the last ReadSummariesAsync described as unreadable - what the picker showed
        // the player - until the slot changes. A new game over one of them keeps a copy of the file
        // first even if it happens to read fine by then (it was only locked when the picker
        // looked), because the player agreed to erase a save they were told could not be read, not
        // the game it turned out to be.
        private readonly HashSet<int> _shownUnreadable = new HashSet<int>();

        [Inject]
        public SaveSlotService(ISaveSlotStore<GameSave> store, ISaveCoordinator saveCoordinator)
        {
            _store = store;
            _saveCoordinator = saveCoordinator;
        }

        public int SlotCount => _store.SlotCount;

        public int ActiveSlot => _store.ActiveSlot;

        public GameMode ActiveMode => _store.CurrentSave?.Mode ?? GameMode.Classic;

        public IReadOnlyList<GameSave> OtherSlotSavesIfRead => OtherSlotSavesForActiveSlot();

        public async UniTask<IReadOnlyList<SaveSlotSummary>> ReadSummariesAsync()
        {
            // Taken together before anything is awaited, so the active slot is described as it
            // was when the question was asked even if a switch were to land during the read.
            int activeSlot = ActiveSlot;
            GameSave activeSave = _store.CurrentSave;
            bool activeDamaged = _store.IsActiveSlotDamaged;

            var summaries = new List<SaveSlotSummary>(SlotCount);

            try
            {
                IReadOnlyList<SaveSlotRead<GameSave>> reads = await _store.ReadSlotsAsync(OtherSlots(activeSlot));
                int next = 0;

                for (int slot = 1; slot <= SlotCount; slot++)
                {
                    if (slot == activeSlot)
                    {
                        // A slot whose file could not be read at boot is holding a new game in memory
                        // in its place; it is shown as damaged rather than empty until something has
                        // been written over the damaged file.
                        summaries.Add(Describe(slot, true, true, !activeDamaged, activeSave));
                        continue;
                    }

                    SaveSlotRead<GameSave> read = reads[next++];
                    summaries.Add(Describe(slot, false, read.Exists, read.IsReadable, read.Save));
                }
            }
            catch (Exception e)
            {
                // ReadSlotsAsync does not throw for a file problem, so this is a bug. The picker still
                // gets a full set of slots - the ones that could not be described read as damaged,
                // which offers nothing to load and asks before anything is overwritten.
                Debug.LogError($"[{nameof(SaveSlotService)}] Reading the save slots failed: {e}");

                summaries.Clear();
                for (int slot = 1; slot <= SlotCount; slot++)
                {
                    summaries.Add(slot == activeSlot
                        ? Describe(slot, true, true, !activeDamaged, activeSave)
                        : Describe(slot, false, true, false, null));
                }
            }

            _shownUnreadable.Clear();
            for (int i = 0; i < summaries.Count; i++)
            {
                if (summaries[i].Exists && !summaries[i].IsReadable)
                    _shownUnreadable.Add(summaries[i].Slot);
            }

            return summaries;
        }

        public async UniTask<bool> StartNewGameAsync(int slot, GameMode mode, bool hiddenCards = false)
        {
            if (!IsSlot(slot) || !Enum.IsDefined(typeof(GameMode), mode))
            {
                Debug.LogError($"[{nameof(SaveSlotService)}] Cannot start a {mode} game in slot {slot}.");
                return false;
            }

            if (!TryBeginChange())
                return false;

            bool changed = false;

            try
            {
                using (ISaveExclusiveScope scope = await _saveCoordinator.BeginExclusiveAsync())
                {
                    // The loaded game's unsaved changes go to its own file first. Leaving it for
                    // another slot, they would otherwise be lost with the switch, so a failed write
                    // stops the switch. Overwriting the loaded slot itself, the write only means the
                    // backup the new game's write keeps is the old game as it last stood - worth
                    // having after an overwrite the player regrets, but not worth refusing the new
                    // game over.
                    //
                    // A loaded slot whose file could not be read at boot is never written by the
                    // flush (the save service leaves such a file alone and reports success), so
                    // leaving it for another slot always goes ahead and its file stays as it was.
                    // Nor does a flush that only failed to write bookkeeping stop it (see
                    // MayLeaveUnflushed).
                    bool flushed = await scope.FlushAsync();
                    if (!flushed && slot != _store.ActiveSlot && !MayLeaveUnflushed(scope, slot))
                        return false;

                    GameSave fresh = CreateNewGame(mode, hiddenCards);

                    await KeepCopyIfUnreadable(slot);

                    // On disk before it is loaded. If the slot cannot be written, the player must not
                    // find themselves playing a game that does not exist anywhere - and the game in
                    // the slot, if any, is still there.
                    if (!await _store.WriteSlotAsync(slot, fresh))
                        return false;

                    // A fresh object even when the slot is the loaded one, rather than wiping the
                    // loaded save in place: one path for every slot, and every project-context cache
                    // hears about it the same way.
                    scope.ResetForNewSave();
                    _store.ActivateSlot(slot, fresh);
                    changed = true;
                    OnActivated();
                }

                await RecordLastPlayed(slot);
                return true;
            }
            catch (Exception e)
            {
                Debug.LogError($"[{nameof(SaveSlotService)}] Starting a new game in slot {slot} failed: {e}");
                return changed;
            }
            finally
            {
                EndChange(changed);
            }
        }

        public async UniTask<bool> LoadSlotAsync(int slot)
        {
            if (!IsSlot(slot))
            {
                Debug.LogError($"[{nameof(SaveSlotService)}] There is no slot {slot} to load.");
                return false;
            }

            // Already loaded: Continue on it, in effect - and the menu's Continue does call this, right
            // before it loads the room. Nothing is read, flushed or swapped; only the pointer can be
            // out of date (boot passes over a last-played slot it could not open without moving the
            // pointer off it), and it is written only when it is. So for the ordinary Continue this
            // finishes at once and touches no file - a player with only the one old save still has
            // only that file afterwards. A write that is needed takes a frame or so and is not
            // waited on by anything else: nothing in a scene load reads the pointer.
            //
            // Held like a slot change while it writes, so it can never interleave with one: a
            // pointer written for the slot being left could otherwise land after the change's own.
            if (slot == ActiveSlot)
            {
                if (!_store.CurrentSave.IsStarted())
                    return false;

                if (!TryBeginChange())
                    return false;

                try
                {
                    if (_store.RecordedLastSlot != slot)
                        await RecordLastPlayed(slot);

                    return true;
                }
                finally
                {
                    EndChange(changed: false);
                }
            }

            if (!TryBeginChange())
                return false;

            bool changed = false;

            try
            {
                // Read before taking the scope: the slot's file is not the one any write touches,
                // and this keeps auto-saves free for as long as possible.
                SaveSlotRead<GameSave> read = await _store.ReadSlotAsync(slot, preserveCorrupt: true);
                if (!read.IsReadable || read.Save == null || !read.Save.IsStarted())
                {
                    Debug.LogWarning(
                        $"[{nameof(SaveSlotService)}] Slot {slot} holds no game that can be loaded " +
                        $"({read.Status}).");

                    return false;
                }

                using (ISaveExclusiveScope scope = await _saveCoordinator.BeginExclusiveAsync())
                {
                    if (!await scope.FlushAsync() && !MayLeaveUnflushed(scope, slot))
                        return false;

                    _store.PrepareLoadedSave(read.Save);

                    scope.ResetForNewSave();
                    _store.ActivateSlot(slot, read.Save);
                    changed = true;
                    OnActivated();
                }

                await RecordLastPlayed(slot);
                return true;
            }
            catch (Exception e)
            {
                Debug.LogError($"[{nameof(SaveSlotService)}] Loading slot {slot} failed: {e}");
                return changed;
            }
            finally
            {
                EndChange(changed);
            }
        }

        public async UniTask<bool> SwitchLevelAsync(int level)
        {
            GameSave current = _store.CurrentSave;
            if (!GameLevels.IsLevel(level) || current == null)
            {
                Debug.LogError($"[{nameof(SaveSlotService)}] Cannot move the game to level {level}.");
                return false;
            }

            if (!TryBeginChange())
                return false;

            bool changed = false;

            try
            {
                using (ISaveExclusiveScope scope = await _saveCoordinator.BeginExclusiveAsync())
                {
                    // Whatever is still unsaved belongs to the level being left. The room has gone
                    // by now, so this only settles what it already handed over.
                    if (!await scope.FlushAsync() && !MayLeaveUnflushed(scope, ActiveSlot))
                        return false;

                    int slot = _store.ActiveSlot;
                    GameSave next = _store.CurrentSave.SwitchedTo(level, _store.CreateFreshSave());

                    // On disk before it is loaded, like a new game: a player must never be playing a
                    // level the slot does not know they went to.
                    if (!await _store.WriteSlotAsync(slot, next))
                        return false;

                    scope.ResetForNewSave();
                    _store.ActivateSlot(slot, next);
                    changed = true;
                    OnActivated();
                }

                return true;
            }
            catch (Exception e)
            {
                Debug.LogError($"[{nameof(SaveSlotService)}] Moving to level {level} failed: {e}");
                return changed;
            }
            finally
            {
                EndChange(changed);
            }
        }

        public async UniTask<IReadOnlyList<GameSave>> ReadOtherSlotSavesAsync()
        {
            // Boot has not settled on its slot yet. Until it has, the store reports slot 1 whatever
            // the pointer says, so "the other slots" could be the wrong two - and a list read now
            // would be kept for the whole session. Nothing is read or kept; the caller asks again
            // once the save is in.
            if (_store.CurrentSave == null)
                return Array.Empty<GameSave>();

            IReadOnlyList<GameSave> kept = OtherSlotSavesForActiveSlot();
            if (kept != null)
                return kept;

            int activation = _activationCount;
            int activeSlot = ActiveSlot;

            try
            {
                IReadOnlyList<SaveSlotRead<GameSave>> reads = await _store.ReadSlotsAsync(OtherSlots(activeSlot));
                var saves = new List<GameSave>(reads.Count);

                for (int i = 0; i < reads.Count; i++)
                {
                    GameSave save = reads[i].Save;
                    if (reads[i].IsReadable && save != null && save.IsStarted())
                        saves.Add(save);
                }

                if (activation == _activationCount && activeSlot == ActiveSlot)
                {
                    _otherSlotSaves = saves;
                    _otherSlotSavesFor = activeSlot;
                }

                return saves;
            }
            catch (Exception e)
            {
                Debug.LogError($"[{nameof(SaveSlotService)}] Reading the other save slots failed: {e}");
                return Array.Empty<GameSave>();
            }
        }

        /// <summary>
        /// A new game of <paramref name="mode"/>, ready to be written.
        ///
        /// Discovery starts with an empty list of discovered sets - an empty list, not a missing
        /// one, which is how the album tells a Discovery game with nothing found yet from a Classic
        /// game. And it starts with the A-to-Z run already broken: that achievement is about filing
        /// in the album's alphabetical order, which a Discovery album does not have, so a Discovery
        /// game can never earn it - and saying so in the save keeps every place that judges the run
        /// honest even if one of them forgets to ask the mode.
        /// </summary>
        private GameSave CreateNewGame(GameMode mode, bool hiddenCards)
        {
            GameSave fresh = _store.CreateFreshSave();
            fresh.Mode = mode;

            // Orthogonal to the mode, and fixed for this game's lifetime the same way. Either mode
            // can be played with the cards hidden; the choice is made once, here.
            fresh.HiddenCards = hiddenCards;

            if (mode == GameMode.Discovery)
            {
                fresh.DiscoveredSets = new List<string>();
                fresh.AlphabeticalRun = AlphabeticalRunState.Broken;
            }

            return fresh;
        }

        /// <summary>
        /// Copies a slot's file to <c>.corrupt</c> before a new game is written over it, when that
        /// file could not be read - by boot (the loaded slot), by the picker, or now.
        ///
        /// The player did confirm erasing it. But "this save can't be read" is not "worthless": a
        /// damaged file may still be recovered by hand, and one that was only held by another
        /// program when it was looked at is a perfectly good game. The write keeps the old file as
        /// the backup as well, but only until the slot's next write - within minutes, on the first
        /// auto-save or quit. This copy stays. A slot that read fine needs none: the player saw
        /// what they were erasing.
        ///
        /// Best effort, like every copy kept aside: a file still locked cannot be copied (the write
        /// that follows will most likely be refused too, and then nothing changes). A slot whose file
        /// is missing, empty or damaged may keep its game in the backup - the very file the new
        /// game's write replaces - so the backup is kept aside too when it is what a read would
        /// take the game from (see <see cref="SaveFileIo.PreserveSlotGame{T}"/>).
        /// </summary>
        private async UniTask KeepCopyIfUnreadable(int slot)
        {
            bool unreadable = _shownUnreadable.Contains(slot);

            if (slot == _store.ActiveSlot)
            {
                // Boot's verdict, not a fresh read: a file locked then may well open now, and it is
                // still the save the player was shown as unreadable.
                unreadable |= _store.IsActiveSlotDamaged;
            }
            else if (!unreadable)
            {
                SaveSlotRead<GameSave> read = await _store.ReadSlotAsync(slot, preserveCorrupt: false);
                unreadable = read.Exists && !read.IsReadable;
            }

            if (!unreadable)
                return;

            // Worked out here, on the main thread; the copy itself never throws.
            string path = SaveFileIo.SlotPath(slot);
            await SaveFileIo.RunOffMainThread(() => SaveFileIo.PreserveSlotGame<GameSave>(path));
        }

        private async UniTask RecordLastPlayed(int slot)
        {
            // WriteLastSlotAsync logs its own failure. The switch has happened either way; at worst
            // the next launch opens the slot played before this one.
            await _store.WriteLastSlotAsync(slot);
        }

        // The kept list of the other slots' saves if it was read for the slot active now; otherwise
        // null, and the stale list is dropped (see _otherSlotSavesFor).
        private IReadOnlyList<GameSave> OtherSlotSavesForActiveSlot()
        {
            if (_otherSlotSaves != null && _otherSlotSavesFor != ActiveSlot)
            {
                _otherSlotSaves = null;
                _otherSlotSavesFor = 0;
            }

            return _otherSlotSaves;
        }

        /// <summary>
        /// Whether a slot change may go ahead although the flush of the slot it leaves failed: only
        /// when everything that flush failed to write is bookkeeping a later write redoes
        /// (<see cref="ISaveCoordinator.MarkBookkeepingDirty"/>). Leaving it unwritten loses nothing
        /// the player did - it is put back the next time the slot is loaded. Refusing would turn a
        /// file that cannot be written into a New Game and a Load Game that silently do nothing, and
        /// since the bookkeeping is re-applied on every launch, on every launch. A real unsaved
        /// change still stops the switch, exactly as before.
        /// </summary>
        private bool MayLeaveUnflushed(ISaveExclusiveScope scope, int slot)
        {
            if (!scope.HasOnlyBookkeepingUnsaved)
                return false;

            Debug.LogWarning(
                $"[{nameof(SaveSlotService)}] Slot {ActiveSlot} could not be written before leaving it for " +
                $"slot {slot}. Only bookkeeping that is redone when the slot is next loaded was unsaved, so " +
                $"the switch goes ahead without it.");

            return true;
        }

        private void OnActivated()
        {
            _activationCount++;
            _otherSlotSaves = null;
            _otherSlotSavesFor = 0;

            // What the picker showed is out of date once a slot has changed - the slot just written
            // is no longer unreadable - and the next picker reads the slots again anyway.
            _shownUnreadable.Clear();
        }

        private bool TryBeginChange()
        {
            if (_isChangingSlot)
            {
                Debug.LogWarning($"[{nameof(SaveSlotService)}] A slot change is already in progress.");
                return false;
            }

            _isChangingSlot = true;
            return true;
        }

        private void EndChange(bool changed)
        {
            _isChangingSlot = false;

            if (!changed)
                return;

            // After the exclusive scope is released and the pointer written, so a listener that
            // saves or reads the slots straight away finds everything settled.
            try
            {
                ActiveSlotChanged?.Invoke();
            }
            catch (Exception e)
            {
                Debug.LogException(e);
            }
        }

        private bool IsSlot(int slot)
        {
            return slot >= 1 && slot <= SlotCount;
        }

        private List<int> OtherSlots(int activeSlot)
        {
            var slots = new List<int>(SlotCount);
            for (int slot = 1; slot <= SlotCount; slot++)
            {
                if (slot != activeSlot)
                    slots.Add(slot);
            }

            return slots;
        }

        private static SaveSlotSummary Describe(int slot, bool isActive, bool exists, bool isReadable, GameSave save)
        {
            // A slot speaks for the whole game in it, not for the level it happens to be on, so its
            // time and cards are every level's added together. The level's own
            // tally stays where it is - the menu's Continue card, the pause menu and the album still
            // read that one.
            PlayerStatsData stats = save?.AllLevelsStats();

            // The same clamp the main menu's Continue line uses: a legacy or damaged tally must never
            // show more cards collected than there are.
            int totalCards = Math.Max(0, stats?.TotalCards ?? 0);

            return new SaveSlotSummary
            {
                Slot = slot,
                IsActive = isActive,
                Exists = exists,
                IsReadable = isReadable,
                IsStarted = isReadable && save.IsStarted(),
                Mode = save?.Mode ?? GameMode.Classic,
                LastPlayedAt = stats?.LastPlayedAt,
                CardsCollected = Math.Clamp(stats?.CorrectlyPlacedCards ?? 0, 0, totalCards),
                TotalCards = totalCards,
                PlaytimeSeconds = stats?.PlaytimeSeconds ?? 0d,
                IsCompleted = save?.Endgame != null,
            };
        }
    }
}
