using System;
using Cysharp.Threading.Tasks;

namespace Vesolovsky.Core.Services.Save
{
    /// <summary>
    /// The part of a save service that does not depend on what is in the save: which slot is
    /// loaded, and the two moments when the loaded save stops being the game it was.
    ///
    /// Split out of <see cref="ISaveService{T}"/> so code that never reads the save itself - the
    /// wallet's displayed balances, in the core - can still hear about those moments without the
    /// core having to know the game's save type.
    /// </summary>
    public interface ISaveLifecycle
    {
        /// <summary>
        /// Raised after <see cref="ISaveService{T}.ClearSave"/> has wiped the in-memory save, on
        /// the main thread.
        ///
        /// This exists for anything that keeps its own copy of something read out of the save. A
        /// clear empties <see cref="ISaveService{T}.CurrentSave"/> in place - it is the same object
        /// either side - so nothing can tell by looking at it that the game it was describing is
        /// gone. A service that built an index from the save at startup and then outlives the
        /// scene (the album does, on the project context) would carry the finished game's contents
        /// straight into the new one. Subscribe and throw the copy away.
        ///
        /// A clear is no longer the only way the loaded game changes - see <see cref="SlotChanged"/>,
        /// which every such copy has to hear as well.
        /// </summary>
        event Action Cleared;

        /// <summary>
        /// Raised on the main thread after <see cref="ISaveService{T}.CurrentSave"/> was replaced
        /// by a different save object - another slot's game, or a new game started in a slot.
        ///
        /// The other half of <see cref="Cleared"/>, and the more dangerous one: here the save is
        /// not even the same object any more, so a copy taken from the old one and written back
        /// later lands in the wrong slot's file - one player's album inside another game for good.
        /// Anything that answers <see cref="Cleared"/> by dropping a copy has to answer this the
        /// same way. The new save is fully loaded and in place before this is raised, and the
        /// save is never null in between. It only happens from the main menu, where no gameplay
        /// scene is alive to be holding on to the old one.
        /// </summary>
        event Action SlotChanged;

        /// <summary>
        /// The slot whose save is loaded, 1-based. Always 1 in a game with a single slot. Set at
        /// boot to the last-played slot, and changed only together with the save itself.
        /// </summary>
        int ActiveSlot { get; }

        /// <summary>
        /// Raised after <see cref="ISaveService{T}.ReloadFromDisk"/> has replaced the in-memory save
        /// with the active slot's copy on disk, on the main thread. Same reason to listen as
        /// <see cref="Cleared"/> and <see cref="SlotChanged"/>: anything holding its own index of
        /// the save has to throw it away and rebuild from the new one.
        /// </summary>
        event Action Reloaded;
    }

    public interface ISaveService<out T> : ISaveLifecycle where T : IGameSave
    {
        /// <summary>
        /// Writes the loaded save to the active slot's file, off the main thread. The slot and a
        /// snapshot of the save are both taken before the first await, so a write still in flight
        /// can never put one slot's game into another slot's file.
        ///
        /// Writes nothing, and does not fail, while the active slot's file could not be read at
        /// boot (<see cref="ISaveSlotStore{T}.IsActiveSlotDamaged"/>): the save loaded then is only
        /// a stand-in, and must never land on top of the player's real file.
        /// </summary>
        public UniTask Save();

        /// <summary>
        /// Writes the save synchronously. For the application-quit path, where the player loop will
        /// not run long enough to finish an async write before the process exits. Writes nothing
        /// over a slot whose file could not be read, the same as <see cref="Save"/>.
        /// </summary>
        public void SaveBlocking();

        public void ClearSave();

        /// <summary>
        /// Throws away every in-memory change since the last write and goes back to what is on
        /// disk (or to a fresh save, if nothing has been written yet). For the player saying
        /// "don't save" on the way out with auto-save off - without this the unsaved progress
        /// would still be in memory, and the next Continue or write would bring it back.
        /// <see cref="CurrentSave"/> is a new object afterwards; read it again rather than keeping it.
        /// </summary>
        public UniTask ReloadFromDisk();
        /// The active slot's save. Never null once the save service has initialized - a file that
        /// is missing or cannot be read is answered with a new game rather than with nothing.
        /// </summary>
        public T CurrentSave { get; }
    }
}
