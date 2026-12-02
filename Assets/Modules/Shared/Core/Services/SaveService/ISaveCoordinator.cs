using System;
using Cysharp.Threading.Tasks;

namespace Vesolovsky.Core.Services.Save
{
    /// <summary>
    /// Single entry point for persisting the game save.
    /// <para>
    /// Nothing else in the project should call <see cref="ISaveService{T}.Save"/> directly.
    /// Code that mutates <c>CurrentSave</c> calls <see cref="MarkDirty"/> instead; the actual
    /// write happens when the player asks for it (<see cref="SaveNow"/>) or on the optional
    /// auto-save timer. The one exception is the slot service, which writes slot files itself -
    /// and only ever inside <see cref="BeginExclusiveAsync"/>, so its writes and these never mix.
    /// </para>
    /// </summary>
    public interface ISaveCoordinator
    {
        /// <summary>
        /// True when <see cref="MarkDirty"/> or <see cref="MarkBookkeepingDirty"/> has been called
        /// since the last successful write.
        /// </summary>
        bool HasUnsavedChanges { get; }

        /// <summary>
        /// Raised after every successful write, on the main thread.
        /// </summary>
        event Action Saved;

        /// <summary>
        /// Enables/disables the auto-save timer. Enabled by default with a five-minute interval.
        /// </summary>
        bool IsAutoSaveEnabled { get; set; }

        /// <summary>
        /// Seconds between auto-save attempts. Applies from the next interval.
        /// Values below one second are clamped.
        /// </summary>
        float AutoSaveIntervalSeconds { get; set; }

        /// <summary>
        /// Flags the in-memory save as changed. Cheap - safe to call on every mutation.
        /// Does not touch the disk.
        /// </summary>
        void MarkDirty();

        /// <summary>
        /// <see cref="MarkDirty"/> for a change that is only bookkeeping a later write can safely
        /// redo - a stamp re-applied on every boot until one write gets it to disk, say. It sets
        /// <see cref="HasUnsavedChanges"/> exactly as <see cref="MarkDirty"/> does, so the auto-save
        /// and the quit path write it as usual.
        ///
        /// The one difference is a change of slot. Leaving a slot whose unsaved changes could not be
        /// written is normally refused - they would be lost with the switch. But when nothing except
        /// bookkeeping is pending, losing it costs nothing (it is redone the next time the slot is
        /// loaded), while refusing would hold every New Game and Load Game hostage to a file that
        /// cannot be written - on every launch, for a file that never can be. So the switch goes
        /// ahead then, with a warning. Any <see cref="MarkDirty"/> after this makes what is pending
        /// essential again until the next successful write; this never downgrades a real change
        /// that is already pending.
        /// </summary>
        void MarkBookkeepingDirty();

        /// <summary>
        /// Writes the save to disk.
        /// </summary>
        /// <param name="force">
        /// When false (default) the write is skipped if nothing was marked dirty.
        /// Pass true to write unconditionally - needed after <see cref="ISaveService{T}.ClearSave"/>,
        /// which mutates the save without going through <see cref="MarkDirty"/>.
        /// </param>
        /// <returns>
        /// True when the save was written (or a clean non-forced request needed no write); false
        /// when capture or persistence failed and the in-memory save remains dirty for a retry.
        /// Also true when the save service deliberately wrote nothing because the active slot's
        /// file could not be read at boot (<see cref="ISaveSlotStore{T}.IsActiveSlotDamaged"/>):
        /// that is not a failure to retry, and it must not stop a change to another slot.
        /// </returns>
        UniTask<bool> SaveNow(bool force = false);

        /// <summary>
        /// Captures contributors and writes synchronously. For the application-quit path, where an
        /// async write may not finish before the process exits. Always writes, dirty or not -
        /// except over a slot whose file could not be read at boot, which is left alone.
        /// </summary>
        void SaveBlocking();

        /// <summary>
        /// Throws away everything since the last write: the in-memory save goes back to the copy
        /// on disk and nothing is left marked dirty. For the player answering "don't save" on the
        /// way to the main menu with auto-save off. Call it once the room is on its way out - live
        /// gameplay keeps writing into the save while it runs.
        /// </summary>
        UniTask DiscardUnsavedChanges();

        /// <summary>
        /// Set when the player has already decided what happens to the save on this quit (saved
        /// it, or chose not to). The application-quit handler then leaves the file alone instead
        /// of writing the live room over that decision.
        /// </summary>
        bool SkipSaveOnQuit { get; set; }

        /// <summary>
        /// Registers a source of live runtime state (the room, the skills) to be captured into the
        /// save just before every write. Scene-scoped contributors register on load and must call
        /// <see cref="RemoveContributor"/> when their scene tears down.
        /// </summary>
        void AddContributor(ISaveContributor contributor);

        void RemoveContributor(ISaveContributor contributor);

        /// <summary>
        /// Takes the save for a change of slot: waits out any write in flight, then holds every
        /// other write off until the returned scope is disposed - the auto-save timer stops and
        /// <see cref="SaveNow"/> calls wait their turn, then run against whatever save is loaded
        /// once the scope is released.
        ///
        /// A slot change replaces the loaded save and writes files directly through
        /// <see cref="ISaveSlotStore{T}"/>. An auto-save landing in the middle of that would write
        /// whichever save happened to be loaded at that instant, and a dirty flag carried across it
        /// would make the new slot's first write about the old slot's changes. Only the slot
        /// service takes this. Disposing the scope always releases it and starts the auto-save
        /// interval over.
        /// </summary>
        UniTask<ISaveExclusiveScope> BeginExclusiveAsync();
    }

    /// <summary>
    /// Held for the length of a slot change. See <see cref="ISaveCoordinator.BeginExclusiveAsync"/>.
    /// </summary>
    public interface ISaveExclusiveScope : IDisposable
    {
        /// <summary>
        /// Writes the loaded save now if it has unsaved changes, capturing contributors first - the
        /// one write allowed while the scope is held, for the slot about to be left. True when the
        /// save is clean afterwards (or already was); false when the write failed, in which case
        /// the changes are still marked unsaved and the slot should not be left. A slot whose file
        /// could not be read at boot is not written at all and counts as clean, so it can always
        /// be left.
        /// </summary>
        UniTask<bool> FlushAsync();

        /// <summary>
        /// True when the save has unsaved changes and every one of them is bookkeeping
        /// (<see cref="ISaveCoordinator.MarkBookkeepingDirty"/>) that a later write redoes. After a
        /// failed <see cref="FlushAsync"/> this is what says the slot may be left anyway: nothing the
        /// player did is lost with it. False as soon as a real <see cref="ISaveCoordinator.MarkDirty"/>
        /// is among them.
        /// </summary>
        bool HasOnlyBookkeepingUnsaved { get; }

        /// <summary>
        /// Call immediately before the loaded save is replaced by another slot's. Forgets the
        /// outgoing save's unsaved-changes flag - those changes belonged to a save that is no longer
        /// loaded - and starts the auto-save interval over. Anything marked dirty after this is
        /// about the incoming save and is kept.
        ///
        /// Deliberately not done on dispose: a slot change that fails part-way leaves the old save
        /// loaded, and its unsaved changes must then stay marked.
        /// </summary>
        void ResetForNewSave();
    }
}
