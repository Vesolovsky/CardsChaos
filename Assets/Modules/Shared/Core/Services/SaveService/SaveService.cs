using System;
using System.Collections.Generic;
using System.IO;
using Cysharp.Threading.Tasks;
using Vesolovsky.Core.UISystem.Init;
using Newtonsoft.Json;
using UnityEngine;

namespace Vesolovsky.Core.Services.Save
{
    /// <summary>
    /// Loads, holds and writes the game's save, one slot at a time.
    ///
    /// There is only ever one save in memory, <see cref="CurrentSave"/>, and it belongs to
    /// <see cref="ActiveSlot"/>. A game with one slot (the default) behaves exactly as this did
    /// before slots existed: slot 1 is the original <c>gameSave.json</c>, and no pointer file is
    /// read or written. A game with more overrides <see cref="SlotCount"/> and the two hooks boot
    /// needs to pick a slot (<see cref="IsStartedSave"/>, <see cref="LastPlayedAtOf"/>); which
    /// slot gets loaded after boot is the game's slot service's business, through
    /// <see cref="ISaveSlotStore{T}"/>.
    /// </summary>
    public abstract class SaveService<T> : ISaveService<T>, ISaveSlotStore<T>, IAsyncInitializable
        where T : IGameSave
    {
        public event Action Saved;

        public event Action Cleared;

        public event Action Reloaded;

        public event Action SlotChanged;

        /// <summary>
        /// Slot 1's file - the original single save, <c>gameSave.json</c>. Kept under its old name
        /// for the editor tools; a property rather than a field now, so it follows
        /// <see cref="SaveFileIo.DirectoryOverride"/> instead of freezing the folder in at type load.
        /// </summary>
        public static string SAVED_FILE_PATH => SaveFileIo.SlotPath(1);

        private T _currentSave;
        private int _activeSlot = 1;
        private bool _isActiveSlotDamaged;

        // What the pointer file names, as far as this session knows (see RecordedLastSlot), and how
        // many writes of it have been asked for - so a write that lands after a later one was asked
        // for does not claim the file holds its slot.
        private int _recordedLastSlot;
        private int _lastSlotWrites;

        public T CurrentSave => _currentSave;

        public int ActiveSlot => _activeSlot;

        public int RecordedLastSlot => _recordedLastSlot;

        /// <summary>
        /// How many slots the game has. One by default, which keeps a game that never asked for
        /// slots on exactly the old single file - no pointer, no looking at other files.
        /// </summary>
        public virtual int SlotCount => 1;

        public bool IsActiveSlotDamaged => _isActiveSlotDamaged;

        /// <summary>
        /// Loads the last-played slot's save, or starts a new game in memory if there is none.
        ///
        /// Never throws. This runs inside the project context's initialization, which logs a failed
        /// step and then never finishes - every scene waits on it - so a save that could not be
        /// parsed used to freeze the game at boot for good. Now anything wrong with a file is
        /// answered here: its backup is tried, the damaged file is copied aside, and the worst case
        /// is a new game rather than no game - held in memory as a stand-in, never written over the
        /// file it stands in for (<see cref="IsActiveSlotDamaged"/>). <see cref="CurrentSave"/> is
        /// never null after this, which the wallet relies on the moment it initializes, straight
        /// after.
        /// </summary>
        public async UniTask Initialize()
        {
            try
            {
                await LoadAtBoot();
            }
            catch (Exception e)
            {
                // Every step below is tolerant on its own, so this is a bug rather than a bad file.
                // Nothing on disk has been written.
                Debug.LogError(
                    $"[{GetType().Name}] Loading the save failed unexpectedly; starting a new game in " +
                    $"memory for slot {_activeSlot}. Exception: {e}");
            }

            if (_currentSave == null)
            {
                _currentSave = CreateInitialSave();

                // Nobody knows what is in the slot's file, so the new game above is a stand-in, the
                // same as for a file that could not be read: if there is a file, nothing is written
                // over it. (A first write would only demote it to the backup; the second would
                // throw it away.) With no file at all there is nothing to lose.
                string path = SaveFileIo.SlotPath(_activeSlot);
                _isActiveSlotDamaged = File.Exists(path) || File.Exists(path + SaveFileIo.BackupSuffix);
            }
        }

        private async UniTask LoadAtBoot()
        {
            int slot = SlotCount > 1 ? await ReadLastSlotAtBoot() : 1;

            SaveSlotRead<T> read = await ReadSlotAtBoot(slot);
            T save = read.Save;
            bool damaged = !read.IsReadable;
            bool rewriteIndex = false;

            // The last-played slot holds no game - a crash between starting a new game there and
            // its first moment of play, or a pointer the cloud delivered ahead of the slot it names.
            // Continue would then have nothing to offer while a real game sits in another slot, so
            // the most recently played of those is taken up instead. The same goes for a slot whose
            // file could not be read: it becomes one of the other slots, and like them it is only
            // ever written by a new game the player starts in it.
            //
            // The pointer follows the slot taken up - except when the slot it names could only not
            // be opened. That file is most likely the player's newest game, held for a moment by an
            // antivirus scan or a sync client; moving the pointer off it would make every later
            // launch open the older game instead (and Auto-Cloud would carry that to the player's
            // other machines). So it is passed over for this session only, and the next launch reads
            // it again. A player who does carry on in the slot taken up has it recorded then: the
            // game's slot service writes the pointer when Continue is used.
            if (SlotCount > 1 && !IsStartedSave(save))
            {
                SaveSlotRead<T> fallback = await FindNewestStartedSlot(slot);
                if (fallback.Save != null)
                {
                    string why = read.Status == SaveSlotReadStatus.Inaccessible ? "could not be opened"
                        : !read.IsReadable ? "could not be read"
                        : "holds no started game";

                    rewriteIndex = read.Status != SaveSlotReadStatus.Inaccessible;

                    Debug.LogWarning(
                        $"[{GetType().Name}] Slot {slot} {why}; loading slot {fallback.Slot}, the most " +
                        $"recently played one, instead" +
                        (rewriteIndex ? "." : $" for this session - the next launch tries slot {slot} again."));

                    if (fallback.Status == SaveSlotReadStatus.RecoveredFromBackup)
                        SaveFileIo.PreserveCorrupt(SaveFileIo.SlotPath(fallback.Slot));

                    slot = fallback.Slot;
                    save = fallback.Save;
                    damaged = false;
                }
            }

            // No other started slot to fall back on. The new game held instead is a stand-in for the
            // session, never written over the file (see RefusesWriteOverDamagedSlot): a file that
            // was only locked reads fine next launch, and a damaged one stays as it is for recovery.
            if (damaged)
            {
                string why = read.Status == SaveSlotReadStatus.Inaccessible
                    ? "could not be opened (something else may be holding it)"
                    : "could not be read";

                Debug.LogWarning(
                    $"[{GetType().Name}] Slot {slot} {why}; a new game is held in its place, and nothing " +
                    $"is written over the file unless a new game is started in that slot.");
            }

            if (save == null) // no file on disk yet - the player's first game
                save = CreateInitialSave();
            else
                PrepareLoadedSave(save);

            _activeSlot = slot;
            _isActiveSlotDamaged = damaged;
            _currentSave = save;

            if (rewriteIndex)
                await WriteLastSlotAsync(slot);
        }

        /// <summary>
        /// Brings a save written by an older build up to what this one expects, in place.
        ///
        /// This is the seam that replaced "throw the save away whenever the build version moves".
        /// That was only ever tolerable before release: a shipped game cannot discard a player's
        /// progress to avoid dealing with an old file, and with cloud sync on it would discard the
        /// cloud copy too. Every format change from here on is a step inside this method.
        /// </summary>
        protected abstract void Migrate(T save);

        public async UniTask ReloadFromDisk()
        {
            // The active slot's own file, read the way the slot list reads one. A slot whose file
            // could not be read at boot is holding a stand-in game, and going back to "what is on
            // disk" means a fresh stand-in again - never the unreadable file itself.
            int slot = _activeSlot;
            SaveSlotRead<T> read = _isActiveSlotDamaged
                ? default
                : await ReadSlotAsync(slot, preserveCorrupt: false);

            T loaded = read.IsReadable ? read.Save : default;
            if (loaded == null)
                loaded = CreateInitialSave();
            else
                PrepareLoadedSave(loaded);

            // Swapped rather than copied into the old object: every reader goes through
            // CurrentSave, and a whole new object means no field of the discarded progress can
            // survive by being absent from an older file.
            await UniTask.SwitchToMainThread();

            // Another slot was taken up while the file was being read: what was read is not the
            // loaded game's any more.
            if (slot != _activeSlot)
                return;

            _currentSave = loaded;
            Reloaded?.Invoke();
        }

        protected abstract T CreateInitialSave();

        /// <summary>
        /// Whether a game has actually been started in <paramref name="save"/> (which may be null).
        /// Only asked when there is more than one slot, to tell a slot worth loading at boot from
        /// one that only holds a file. Any save at all counts by default.
        /// </summary>
        protected virtual bool IsStartedSave(T save) => save != null;

        /// <summary>
        /// When <paramref name="save"/> was last played, or null if the save does not know. Picks
        /// between several started slots at boot; null counts as the oldest.
        /// </summary>
        protected virtual DateTime? LastPlayedAtOf(T save) => null;

        public async UniTask Save()
        {
            // The live save is mutated in place by gameplay (wallet, album). Take an isolated deep
            // copy on the main thread first, so serializing it on a background thread cannot read a
            // half-changed object. Compact formatting keeps a save with hundreds of cards small.
            //
            // The destination is taken here too, beside the snapshot and before anything is
            // awaited. Read after the await it could already name another slot, and the old slot's
            // game would be written into the new slot's file. Its place among the writes is taken
            // here as well: if the quit path writes the same file before this one is done, this
            // older snapshot is the write that gives way.
            ThrowIfNothingLoaded();
            if (RefusesWriteOverDamagedSlot())
                return;

            var snapshot = (T)_currentSave.Clone();
            int slot = _activeSlot;
            string path = SaveFileIo.SlotPath(slot);
            long ticket = SaveFileIo.TakeWriteTicket();

            await SaveFileIo.RunOffMainThread(
                () => SaveFileIo.WriteAtomic(path, JsonConvert.SerializeObject(snapshot, Formatting.None), ticket));

            // The work above may leave us on a thread-pool thread; Saved listeners touch Unity
            // objects, so hand the continuation back to the main thread before raising it. (Inline
            // in the self-test, which never left it and has no player loop to come back through.)
            if (!SaveFileIo.InlineForTests)
                await UniTask.SwitchToMainThread();

            Saved?.Invoke();
        }

        public void SaveBlocking()
        {
            // The quit path. The live save is serialized straight to disk, with no copy: this runs on
            // the main thread, where everything that changes the save runs, so nothing can change it
            // while this blocks. A write can still be under way, though - an auto-save or a change
            // made in the menu, on its worker thread when the window was closed. SaveFileIo waits for
            // it and drops whichever of the two is older, so this one, taken last, is what stays on
            // disk. Atomic all the same: a quit is exactly when a power cut or a killed process is
            // most likely.
            ThrowIfNothingLoaded();
            if (RefusesWriteOverDamagedSlot())
                return;

            string json = JsonConvert.SerializeObject(_currentSave, Formatting.None);
            SaveFileIo.WriteAtomic(SaveFileIo.SlotPath(_activeSlot), json);

            Saved?.Invoke();
        }

        /// <summary>
        /// Wipes the in-memory save back to a new game and then says so.
        ///
        /// Not virtual, and the wiping itself is <see cref="ClearSaveData"/>: announcing the clear
        /// is not optional. A copy of the save held somewhere else that never hears about this is
        /// the finished game leaking into the new one, and that is a bug nobody sees until they
        /// are already several rooms into a game that thinks it has been won.
        ///
        /// It does not make a slot whose file could not be read writable again
        /// (<see cref="IsActiveSlotDamaged"/>): a new game over such a file is written into the slot
        /// deliberately, through <see cref="WriteSlotAsync"/> and <see cref="ActivateSlot"/>.
        /// </summary>
        public void ClearSave()
        {
            ClearSaveData();
            Cleared?.Invoke();
        }

        /// <summary>
        /// Resets the live save object in place, field by field. Called by <see cref="ClearSave"/>,
        /// which raises <see cref="Cleared"/> afterwards - so this only has to say what a new game
        /// looks like.
        /// </summary>
        protected abstract void ClearSaveData();

        // ---- Slots ----------------------------------------------------------------------------

        public UniTask<SaveSlotRead<T>> ReadSlotAsync(int slot, bool preserveCorrupt)
        {
            ValidateSlot(slot);

            // Worked out here on the main thread; the worker below only gets the string.
            string path = SaveFileIo.SlotPath(slot);
            return SaveFileIo.ReadOffMainThread(() => ReadSlotFile(slot, path, preserveCorrupt));
        }

        public UniTask<IReadOnlyList<SaveSlotRead<T>>> ReadSlotsAsync(IReadOnlyList<int> slots)
        {
            var targets = new List<KeyValuePair<int, string>>(slots.Count);
            for (int i = 0; i < slots.Count; i++)
            {
                ValidateSlot(slots[i]);
                targets.Add(new KeyValuePair<int, string>(slots[i], SaveFileIo.SlotPath(slots[i])));
            }

            return SaveFileIo.ReadOffMainThread(() => ReadSlotFiles(targets, preserveCorrupt: false));
        }

        public T CreateFreshSave()
        {
            return CreateInitialSave();
        }

        public void PrepareLoadedSave(T save)
        {
            // A migration step that throws must not cost the player the game it was migrating:
            // the save as it was read is still a far better thing to play than a new one.
            try
            {
                Migrate(save);
            }
            catch (Exception e)
            {
                Debug.LogError(
                    $"[{GetType().Name}] Migrating the loaded save failed; keeping it as it was read. " +
                    $"Exception: {e}");
            }
        }

        public async UniTask<bool> WriteSlotAsync(int slot, T save)
        {
            ValidateSlot(slot);
            if (save == null)
                throw new ArgumentNullException(nameof(save));

            // A copy, for the same reason Save takes one: the caller is free to start using the save
            // the moment this returns, and the worker must never be reading it while that happens.
            var snapshot = (T)save.Clone();
            string path = SaveFileIo.SlotPath(slot);
            long ticket = SaveFileIo.TakeWriteTicket();

            try
            {
                await SaveFileIo.RunOffMainThread(
                    () => SaveFileIo.WriteAtomic(path, JsonConvert.SerializeObject(snapshot, Formatting.None), ticket));

                return true;
            }
            catch (Exception e)
            {
                Debug.LogError($"[{GetType().Name}] Could not write slot {slot} to '{path}'. Exception: {e}");
                return false;
            }
        }

        public void ActivateSlot(int slot, T save)
        {
            ValidateSlot(slot);
            if (save == null)
                throw new ArgumentNullException(nameof(save));

            // Both together, in one main-thread step: a write captures the two side by side, so
            // there is no moment at which it could pair this slot with the other slot's game. And
            // the save is swapped for a loaded one, never through null - every reader treats null
            // as "still booting".
            _activeSlot = slot;
            _currentSave = save;
            _isActiveSlotDamaged = false;

            RaiseSlotChanged();
        }

        public async UniTask<bool> WriteLastSlotAsync(int slot)
        {
            ValidateSlot(slot);

            string path = SaveFileIo.IndexPath;
            string json = SaveFileIo.SerializeIndex(slot);
            long ticket = SaveFileIo.TakeWriteTicket();

            // Not known while the write is on its way. Once it has landed the file names this slot -
            // unless another write of the pointer was asked for meanwhile: that one is newer, so it
            // is what the file ends up holding, and it records itself.
            int write = ++_lastSlotWrites;
            _recordedLastSlot = 0;

            try
            {
                await SaveFileIo.RunOffMainThread(() => SaveFileIo.WriteAtomic(path, json, ticket));

                if (write == _lastSlotWrites)
                    _recordedLastSlot = slot;

                return true;
            }
            catch (Exception e)
            {
                Debug.LogError(
                    $"[{GetType().Name}] Could not record slot {slot} as the last played in '{path}'. " +
                    $"Exception: {e}");

                return false;
            }
        }

        // Listeners are called one at a time, each guarded: by the time this is raised the slot has
        // already changed, and one listener failing must neither stop the others from dropping
        // their stale copies nor look to the caller as though the change had not happened.
        private void RaiseSlotChanged()
        {
            Action handlers = SlotChanged;
            if (handlers == null)
                return;

            foreach (Delegate handler in handlers.GetInvocationList())
            {
                try
                {
                    ((Action)handler).Invoke();
                }
                catch (Exception e)
                {
                    Debug.LogException(e);
                }
            }
        }

        // A quit while the game is still booting reaches SaveBlocking before the save has loaded.
        // Serializing nothing writes the text "null" over the player's real file - which the next
        // launch then reads as no save at all. Refusing is the only safe answer: the file on disk is
        // still the game, untouched. The coordinator logs the refusal like any failed write.
        private void ThrowIfNothingLoaded()
        {
            if (_currentSave == null)
                throw new InvalidOperationException("There is no save loaded yet; nothing was written.");
        }

        // The active slot's file could not be read at boot, so what is loaded is a stand-in new game,
        // not that slot's game. Writing it would put a blank game over the player's real file: a
        // file that was only locked at boot is a perfectly good save, and a damaged one is still the
        // copy someone could recover by hand. (Each write keeps a backup, but only one - the second
        // write throws the real file away, and the quit path alone writes on every launch.) So
        // nothing is written, and the caller is not told it failed: the quit path, the auto-save and
        // a slot change's flush all come through here, and a slot change away from this slot - a new
        // game or a load elsewhere - must still go ahead. Only ActivateSlot lifts it.
        private bool RefusesWriteOverDamagedSlot()
        {
            if (!_isActiveSlotDamaged)
                return false;

            Debug.LogWarning(
                $"[{GetType().Name}] Slot {_activeSlot}'s file could not be read when the game started, so " +
                $"the new game held in its place is not written over it. Starting a new game in that " +
                $"slot replaces it; the next launch reads it again.");

            return true;
        }

        private void ValidateSlot(int slot)
        {
            if (slot < 1 || slot > SlotCount)
                throw new ArgumentOutOfRangeException(nameof(slot), slot, $"Slots are numbered 1 to {SlotCount}.");
        }

        // ---- Reading, tolerantly ----------------------------------------------------------------

        private async UniTask<int> ReadLastSlotAtBoot()
        {
            // Worked out on the main thread before anything is awaited, like every path here.
            string path = SaveFileIo.IndexPath;

            // No pointer is every player from before slots existed: slot 1, exactly as before. Which
            // is also what the missing file says to every later launch, so it counts as naming slot 1
            // (RecordedLastSlot) - Continue there leaves the folder as it is. A pointer that cannot be
            // read or names no slot leaves that unknown, so the next record replaces it.
            if (!File.Exists(path))
            {
                _recordedLastSlot = 1;
                return 1;
            }

            try
            {
                string text = await SaveFileIo.ReadAllTextAsync(path);
                if (SaveFileIo.TryParseIndex(text, SlotCount, out int slot))
                {
                    _recordedLastSlot = slot;
                    return slot;
                }

                Debug.LogWarning($"[{GetType().Name}] '{path}' does not name a slot; starting from slot 1.");
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[{GetType().Name}] Could not read '{path}' ({e.Message}); starting from slot 1.");
            }

            return 1;
        }

        // The boot read. The ordinary case - the file is there and parses - is the same read, on the
        // same frames, as before slots existed; only a missing, empty or broken file takes the
        // tolerant path, which is rare enough to run synchronously. A file the first read could not
        // open gets the short retries there, and if it still cannot be opened it is left alone
        // (Inaccessible) rather than taken for damaged.
        private async UniTask<SaveSlotRead<T>> ReadSlotAtBoot(int slot)
        {
            string path = SaveFileIo.SlotPath(slot);

            if (!File.Exists(path))
                return ReadSlotFile(slot, path, preserveCorrupt: true);

            string text;
            try
            {
                text = await SaveFileIo.ReadAllTextAsync(path);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[{GetType().Name}] Could not read '{path}' ({e.Message}); trying again.");
                return ReadSlotFile(slot, path, preserveCorrupt: true);
            }

            return Interpret(slot, path, text, preserveCorrupt: true);
        }

        private async UniTask<SaveSlotRead<T>> FindNewestStartedSlot(int excludedSlot)
        {
            var targets = new List<KeyValuePair<int, string>>();
            for (int slot = 1; slot <= SlotCount; slot++)
            {
                if (slot == excludedSlot)
                    continue;

                // Checked here rather than on a worker so a player who only has the one file - every
                // player a new build first meets - pays two existence checks rather than a frame.
                string path = SaveFileIo.SlotPath(slot);
                if (File.Exists(path) || File.Exists(path + SaveFileIo.BackupSuffix))
                    targets.Add(new KeyValuePair<int, string>(slot, path));
            }

            if (targets.Count == 0)
                return default;

            IReadOnlyList<SaveSlotRead<T>> reads =
                await SaveFileIo.ReadOffMainThread(() => ReadSlotFiles(targets, preserveCorrupt: false));

            SaveSlotRead<T> best = default;
            DateTime? bestPlayedAt = null;

            // Slot order, and only a strictly newer date replaces the pick: on a tie the lower slot
            // wins, and a save that does not know when it was played counts as the oldest.
            for (int i = 0; i < reads.Count; i++)
            {
                SaveSlotRead<T> read = reads[i];
                if (read.Save == null || !IsStartedSave(read.Save))
                    continue;

                DateTime? playedAt = LastPlayedAtOf(read.Save);
                bool newer = best.Save == null
                             || (playedAt.HasValue && (!bestPlayedAt.HasValue || playedAt.Value > bestPlayedAt.Value));

                if (!newer)
                    continue;

                best = read;
                bestPlayedAt = playedAt;
            }

            return best;
        }

        // Blocking. Runs on a worker (or inline in the self-test); the paths come in ready-made.
        private IReadOnlyList<SaveSlotRead<T>> ReadSlotFiles(
            List<KeyValuePair<int, string>> targets,
            bool preserveCorrupt)
        {
            var reads = new List<SaveSlotRead<T>>(targets.Count);
            for (int i = 0; i < targets.Count; i++)
                reads.Add(ReadSlotFile(targets[i].Key, targets[i].Value, preserveCorrupt));

            return reads;
        }

        /// <summary>
        /// Reads one slot's file, tolerating everything a file can do wrong. Blocking, safe on any
        /// thread, and never throws: what it found is in the result.
        ///
        /// - Missing: a slot with no save (unless the backup is there - see <see cref="FromBackup"/>).
        /// - Empty or whitespace: a slot with no save - again unless the backup is there. The
        ///   editor's Clear Save writes exactly that (and deletes the backup).
        /// - Cannot be opened, even after the retries: <see cref="SaveSlotReadStatus.Inaccessible"/>,
        ///   and nothing else is done - no copy aside, no backup read in its place.
        /// - Does not parse, or parses to nothing: the backup is tried. With
        ///   <paramref name="preserveCorrupt"/> the damaged file is copied to <c>.corrupt</c> first,
        ///   because whatever is loaded instead will be written over it. A backup that is there but
        ///   cannot be opened makes the slot Inaccessible, as if the file itself could not be.
        /// </summary>
        private SaveSlotRead<T> ReadSlotFile(int slot, string path, bool preserveCorrupt)
        {
            try
            {
                if (!File.Exists(path))
                    return FromBackup(slot, path, SaveSlotReadStatus.Missing, preserveCorrupt);

                string text;
                try
                {
                    text = SaveFileIo.ReadAllTextWithRetry(path);
                }
                catch (Exception e)
                {
                    // Not being able to open a file says nothing about what is in it, and it is far
                    // more often held by an antivirus scan or a sync client than broken. Taking it
                    // for damaged would load its backup - one write older - and the next write
                    // would put that over the real, newer file. So it is left exactly as it is, and
                    // the next read (the next launch, for the active slot) simply tries again.
                    Debug.LogWarning(
                        $"[{GetType().Name}] Could not open '{path}' ({e.Message}); it is left as it is " +
                        $"and will be read again next time.");

                    return new SaveSlotRead<T>(slot, SaveSlotReadStatus.Inaccessible, default);
                }

                return Interpret(slot, path, text, preserveCorrupt);
            }
            catch (Exception e)
            {
                Debug.LogError($"[{GetType().Name}] Reading slot {slot} failed unexpectedly: {e}");
                return new SaveSlotRead<T>(slot, SaveSlotReadStatus.Unreadable, default);
            }
        }

        private SaveSlotRead<T> Interpret(int slot, string path, string text, bool preserveCorrupt)
        {
            // Read like a missing file, backup and all - see FromBackup. The bare JSON literal
            // "null" counts as empty too: builds before slots existed wrote exactly that when the
            // player quit before the save had finished loading, and read it back as a fresh game.
            // It never held a game, so it must not now show up as a damaged slot.
            if (string.IsNullOrWhiteSpace(text) || text.Trim() == "null")
                return FromBackup(slot, path, SaveSlotReadStatus.Empty, preserveCorrupt);

            if (TryParse(text, out T save, out string error))
                return new SaveSlotRead<T>(slot, SaveSlotReadStatus.Loaded, save);

            Debug.LogWarning($"[{GetType().Name}] '{path}' could not be read ({error}); trying its backup.");
            return FromBackup(slot, path, SaveSlotReadStatus.Unreadable, preserveCorrupt);
        }

        /// <summary>
        /// The main file is no use; tries the one-write-older backup a successful atomic write
        /// leaves beside it. <paramref name="mainFile"/> is what the main file itself was:
        /// <see cref="SaveSlotReadStatus.Missing"/>, <see cref="SaveSlotReadStatus.Empty"/> (nothing
        /// but whitespace in it) or <see cref="SaveSlotReadStatus.Unreadable"/>.
        ///
        /// A missing or empty main file with a good backup beside it is also restored from the
        /// backup. Only a write that went wrong leaves such a pair - a swap refused half-way whose
        /// direct write then failed too, a direct write cut off after it had emptied the file, a
        /// power cut that kept the swap but not the data - and in that state the backup is the
        /// slot's game, not something to ignore. For the same reason such a backup that cannot be
        /// opened makes the slot <see cref="SaveSlotReadStatus.Inaccessible"/>, not empty: an empty
        /// slot may be written into, and a write into it would replace that backup for good. Only
        /// with no usable backup is the slot really Missing or Empty. (The editor's Clear Save
        /// deletes the backups, so a cleared slot still reads as empty.)
        ///
        /// The same goes beside a damaged main file: a backup that could not be opened makes the slot
        /// Inaccessible, not <see cref="SaveSlotReadStatus.Unreadable"/>. Unreadable is final - boot
        /// moves the last-played pointer off such a slot for good - while the backup may simply be
        /// the slot's game, held for a moment, and the next read recovers it.
        /// </summary>
        private SaveSlotRead<T> FromBackup(int slot, string path, SaveSlotReadStatus mainFile, bool preserveCorrupt)
        {
            string backupPath = path + SaveFileIo.BackupSuffix;
            T backup = default;
            bool hasBackup = false;
            bool backupUnopened = false;

            try
            {
                if (File.Exists(backupPath))
                {
                    string text = SaveFileIo.ReadAllTextWithRetry(backupPath);
                    hasBackup = !string.IsNullOrWhiteSpace(text) && TryParse(text, out backup, out _);
                }
            }
            catch (Exception e)
            {
                backupUnopened = true;
                Debug.LogWarning($"[{GetType().Name}] Could not read the backup '{backupPath}': {e.Message}");
            }

            // A backup that could not be opened is, beside a main file with no game of its own in
            // it, quite possibly the slot's game - held for a moment by an antivirus scan or a sync
            // client, like any file. So the slot is Inaccessible, whatever the main file was: never
            // taken for empty (a new game could be written into it without asking) nor for
            // unrecoverable (boot would move the pointer off it for good, and Auto-Cloud would carry
            // that to the player's other machines). The next read tries the backup again. A damaged
            // main file is still copied aside first, as it would be beside any other backup.
            if (backupUnopened)
            {
                if (mainFile == SaveSlotReadStatus.Unreadable && preserveCorrupt)
                    SaveFileIo.PreserveCorrupt(path);

                Debug.LogWarning(
                    $"[{GetType().Name}] '{path}' has no game of its own and its backup could not be " +
                    $"opened; the slot is left as it is and will be read again next time.");

                return new SaveSlotRead<T>(slot, SaveSlotReadStatus.Inaccessible, default);
            }

            // Nothing of its own in the main file, so nothing to copy aside either.
            if (mainFile != SaveSlotReadStatus.Unreadable)
            {
                if (!hasBackup)
                    return new SaveSlotRead<T>(slot, mainFile, default);

                string what = mainFile == SaveSlotReadStatus.Missing ? "is missing" : "is empty";
                Debug.LogWarning($"[{GetType().Name}] '{path}' {what}; its backup '{backupPath}' was read instead.");
                return new SaveSlotRead<T>(slot, SaveSlotReadStatus.RecoveredFromBackup, backup);
            }

            if (preserveCorrupt)
                SaveFileIo.PreserveCorrupt(path);

            if (hasBackup)
            {
                string keptAs = preserveCorrupt
                    ? " and the damaged file kept as '" + path + SaveFileIo.CorruptSuffix + "'"
                    : string.Empty;

                Debug.LogWarning(
                    $"[{GetType().Name}] '{path}' could not be read; its backup '{backupPath}' was read " +
                    $"instead{keptAs}.");

                return new SaveSlotRead<T>(slot, SaveSlotReadStatus.RecoveredFromBackup, backup);
            }

            if (preserveCorrupt)
            {
                Debug.LogError(
                    $"[{GetType().Name}] '{path}' cannot be read and has no usable backup. The damaged " +
                    $"file was kept as '{path}{SaveFileIo.CorruptSuffix}'.");
            }
            else
            {
                Debug.LogWarning($"[{GetType().Name}] '{path}' cannot be read and has no usable backup.");
            }

            return new SaveSlotRead<T>(slot, SaveSlotReadStatus.Unreadable, default);
        }

        // The one rule for "this file holds a save", shared with the copies kept aside before a slot
        // is overwritten (SaveFileIo.PreserveSlotGame), so the two can never disagree about a file.
        private static bool TryParse(string json, out T save, out string error)
        {
            return SaveFileIo.TryParseSave(json, out save, out error);
        }
    }
}
