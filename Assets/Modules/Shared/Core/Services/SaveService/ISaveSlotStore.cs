using System.Collections.Generic;
using Cysharp.Threading.Tasks;

namespace Vesolovsky.Core.Services.Save
{
    /// <summary>
    /// The save service's slot operations: reading any slot's file, writing a given save into a
    /// given slot, and swapping which slot is loaded.
    ///
    /// Kept apart from <see cref="ISaveService{T}"/>, which everything that reads the save
    /// depends on, because these are the operations that can put the wrong game in the wrong file.
    /// Only the game's slot service is meant to hold this, and it calls the write and swap
    /// operations only inside <see cref="ISaveCoordinator.BeginExclusiveAsync"/>, so no autosave
    /// or queued write can run between them. (It is also why the save type is not covariant here:
    /// these take a save in as well as hand one out.)
    /// </summary>
    public interface ISaveSlotStore<T> : ISaveService<T> where T : IGameSave
    {
        /// <summary>How many slots the game has. Slots are numbered 1 to SlotCount.</summary>
        int SlotCount { get; }

        /// <summary>
        /// True when the active slot's file could not be read at boot - damaged with no usable
        /// backup, or held by something else so it could not even be opened - and the game is
        /// holding a new game in memory in its place.
        ///
        /// While it is set, <see cref="ISaveService{T}.Save"/> and
        /// <see cref="ISaveService{T}.SaveBlocking"/> write nothing (they log and return): that new
        /// game is a stand-in, and writing it would put a blank game over the player's real file -
        /// which for a file that was only locked is a perfectly good save. Only
        /// <see cref="ActivateSlot"/> clears it, after a new game was deliberately written into the
        /// slot with <see cref="WriteSlotAsync"/> or another slot was loaded.
        /// </summary>
        bool IsActiveSlotDamaged { get; }

        /// <summary>
        /// Reads one slot's file off the main thread, the same tolerant way boot does: a missing or
        /// empty file is a slot with no save unless its backup holds one, an unreadable one falls
        /// back to its backup, and one that cannot be opened is reported as
        /// <see cref="SaveSlotReadStatus.Inaccessible"/> and otherwise left alone.
        /// <paramref name="preserveCorrupt"/> also copies a damaged file aside first - for reads
        /// that are about to load the slot, not for ones that only look. Never throws for a file
        /// problem; the result says what was found. The save in it is not migrated.
        /// </summary>
        UniTask<SaveSlotRead<T>> ReadSlotAsync(int slot, bool preserveCorrupt);

        /// <summary>
        /// Reads several slots in one trip off the main thread, without copying damaged files aside.
        /// For showing what is in the slots. Never throws for a file problem.
        /// </summary>
        UniTask<IReadOnlyList<SaveSlotRead<T>>> ReadSlotsAsync(IReadOnlyList<int> slots);

        /// <summary>A brand-new game, not yet in any slot and not yet written anywhere.</summary>
        T CreateFreshSave();

        /// <summary>
        /// Brings a save read by <see cref="ReadSlotAsync"/> up to this build, as boot does. Call on
        /// the main thread before <see cref="ActivateSlot"/>.
        /// </summary>
        void PrepareLoadedSave(T save);

        /// <summary>
        /// Writes <paramref name="save"/> into <paramref name="slot"/>'s file atomically (temp file,
        /// then swapped in, the old file kept as the backup). Does not change which slot is
        /// loaded. False - with the slot's old file still in place - if it could not be written.
        /// </summary>
        UniTask<bool> WriteSlotAsync(int slot, T save);

        /// <summary>
        /// Makes <paramref name="save"/> the loaded save and <paramref name="slot"/> the active slot
        /// in one step on the main thread, then raises <see cref="ISaveLifecycle.SlotChanged"/>.
        /// Writes nothing: the save is expected to be on disk already.
        /// </summary>
        void ActivateSlot(int slot, T save);

        /// <summary>
        /// Records <paramref name="slot"/> as the last-played slot in the pointer file. False if it
        /// could not be written; the slots themselves are unaffected either way.
        /// </summary>
        UniTask<bool> WriteLastSlotAsync(int slot);

        /// <summary>
        /// The slot the pointer file is known to name: what boot read from it - slot 1 when there is
        /// no pointer, which is what no pointer means - or what <see cref="WriteLastSlotAsync"/> last
        /// put there. Zero when that is not known: the pointer could not be read or named no slot,
        /// a write of it failed, or one is still on its way.
        ///
        /// Lets a caller that only wants the pointer to be right (Continue) leave it alone when it
        /// already is, rather than write it again on every visit to the menu. Boot does not always
        /// leave the pointer naming the loaded slot: a last-played slot that could not be opened is
        /// passed over for the session without moving the pointer off it.
        /// </summary>
        int RecordedLastSlot { get; }
    }

    /// <summary>What reading a slot's file found.</summary>
    public enum SaveSlotReadStatus
    {
        /// <summary>No file (and no backup) - a slot nothing was ever saved in.</summary>
        Missing = 0,

        /// <summary>
        /// A file with nothing in it, and no usable backup beside it. Read as a slot with no game in
        /// it - the editor's Clear Save empties slot 1 this way on purpose (and deletes the backup).
        /// An empty file next to a good backup is the remains of a write that went wrong, and reads
        /// as <see cref="RecoveredFromBackup"/>.
        /// </summary>
        Empty = 1,

        /// <summary>The file was read as it is.</summary>
        Loaded = 2,

        /// <summary>
        /// The file could not be read (or was missing, or empty) and its backup - one write older -
        /// was read instead.
        /// </summary>
        RecoveredFromBackup = 3,

        /// <summary>The file is there but neither it nor its backup could be read.</summary>
        Unreadable = 4,

        /// <summary>
        /// The file is there but could not be opened, even after a few short retries - held by
        /// something else (an antivirus scan, a sync client) or refused. Nothing is known about
        /// what is in it, so it is not treated as damaged: no copy is put aside, its backup is not
        /// read in its place, and nothing may be written over it. The next read simply tries again.
        ///
        /// Also what a slot is when its file holds no game of its own - missing, empty or damaged -
        /// and the backup that would stand in for it is there but could not be opened. That backup
        /// may well be the slot's game, so the slot is treated the same way (a damaged file beside
        /// it is still copied aside by a read that asks for that).
        /// </summary>
        Inaccessible = 5,
    }

    /// <summary>One slot's file as it was found on disk.</summary>
    public readonly struct SaveSlotRead<T> where T : IGameSave
    {
        public readonly int Slot;
        public readonly SaveSlotReadStatus Status;

        /// <summary>
        /// The save read, or null for <see cref="SaveSlotReadStatus.Missing"/>,
        /// <see cref="SaveSlotReadStatus.Empty"/>, <see cref="SaveSlotReadStatus.Unreadable"/> and
        /// <see cref="SaveSlotReadStatus.Inaccessible"/>.
        /// </summary>
        public readonly T Save;

        public SaveSlotRead(int slot, SaveSlotReadStatus status, T save)
        {
            Slot = slot;
            Status = status;
            Save = save;
        }

        /// <summary>Whether there is anything in the slot at all - a file, or a backup to fall back to.</summary>
        public bool Exists => Status != SaveSlotReadStatus.Missing;

        /// <summary>
        /// False only for a file that is there but cannot be read - damaged, or one that could not
        /// be opened at all. A missing or empty slot has nothing to fail to read, so it counts as
        /// readable; "damaged" is <see cref="Exists"/> and not this.
        /// </summary>
        public bool IsReadable => Status != SaveSlotReadStatus.Unreadable
                                  && Status != SaveSlotReadStatus.Inaccessible;
    }
}
