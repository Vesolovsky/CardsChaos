using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;

namespace Vesolovsky.Game.Services.Save
{
    /// <summary>
    /// The game's save slots: which one is being played, what is in each, and the two ways of
    /// changing that - starting a new game in a slot, or loading one.
    ///
    /// There is still exactly one save in memory at a time,
    /// <see cref="Vesolovsky.Core.Services.Save.ISaveService{T}.CurrentSave"/>, and it is always the
    /// active slot's. Everything that already reads the save keeps reading it there and needs to
    /// know nothing about slots. Changing slot replaces that save wholesale and is only ever done
    /// from the main menu, where no gameplay scene is alive to be holding on to the old one.
    ///
    /// Bound on the ProjectContext, beside the save service.
    /// </summary>
    public interface ISaveSlots
    {
        /// <summary>How many slots the game offers. Slots are numbered 1 to SlotCount.</summary>
        int SlotCount { get; }

        /// <summary>
        /// The slot whose save is loaded. Outside a New Game or Load Game in progress this is also
        /// the last-played slot - the one Continue picks up.
        /// </summary>
        int ActiveSlot { get; }

        /// <summary>The loaded game's mode. Classic while the save has not loaded yet.</summary>
        GameMode ActiveMode { get; }

        /// <summary>
        /// Raised on the main thread after the active slot changed, once the new slot's save is
        /// fully in place.
        /// </summary>
        event Action ActiveSlotChanged;

        /// <summary>
        /// What is in every slot, slot 1 first. The active slot is described from memory, the
        /// others are read from disk off the main thread. Never throws: a slot whose file cannot be
        /// read comes back with <see cref="SaveSlotSummary.IsReadable"/> false.
        /// </summary>
        UniTask<IReadOnlyList<SaveSlotSummary>> ReadSummariesAsync();

        /// <summary>
        /// Starts a fresh game of <paramref name="mode"/> in <paramref name="slot"/>, overwriting
        /// whatever was there, writes it to disk and records it as the last-played slot. A file in
        /// the slot that could not be read is copied aside (<c>.corrupt</c>) before it is
        /// overwritten.
        ///
        /// Returns false if the game could not be started - and then nothing has changed: the slot
        /// that was loaded before is still the loaded one, and no file was overwritten. Recording
        /// the last-played slot is the one step whose failure does not count: it is logged, and the
        /// call still returns true with the new game loaded and on disk (at worst the next launch
        /// opens the slot played before).
        /// </summary>
        UniTask<bool> StartNewGameAsync(int slot, GameMode mode, bool hiddenCards = false);

        /// <summary>
        /// Makes a slot holding a started game the loaded, last-played one. Returns false - with
        /// nothing changed - when the slot is empty, cannot be read, or the switch failed.
        /// </summary>
        UniTask<bool> LoadSlotAsync(int slot);

        /// <summary>
        /// Moves the loaded game on to another level: the level being left is put away as it
        /// stands and the one arrived at comes back as it was left, or fresh the first time. The
        /// result is written to the slot before it is loaded, and every cache over the save hears
        /// about it the way it hears about a slot change.
        ///
        /// Call it only with no room alive - the room's save contributors would otherwise capture
        /// the level being left into the level arrived at. Save the room first, leave it, then
        /// switch. Returns false, with nothing changed, if the switch could not be written.
        /// </summary>
        UniTask<bool> SwitchLevelAsync(int level);

        /// <summary>
        /// The saves in every slot other than the active one that hold a started game, parsed from
        /// disk, for the few checks that have to cover every save the player has (the A-to-Z
        /// warning before a language change). Read once and kept until the active slot changes.
        /// Never throws; an unreadable slot is simply left out.
        ///
        /// Ask only once boot has loaded the save. Until then the active slot is not known yet (it
        /// reads as slot 1 whatever the player last played), so this reads nothing, keeps nothing
        /// and returns an empty list - ask again once the save is in. The list kept is tagged with
        /// the active slot it was read for: should the active slot be anything else when it is next
        /// asked for, it counts as never read, and is read again.
        /// </summary>
        UniTask<IReadOnlyList<GameSave>> ReadOtherSlotSavesAsync();

        /// <summary>
        /// What <see cref="ReadOtherSlotSavesAsync"/> last kept, or null if it has not finished
        /// yet - or was read for a slot other than the active one, which counts as not read (and is
        /// dropped). For synchronous callers that ask for the read early and take whatever has
        /// arrived.
        /// </summary>
        IReadOnlyList<GameSave> OtherSlotSavesIfRead { get; }
    }

    /// <summary>
    /// One slot as the slot picker shows it. A plain snapshot: reading it again is the only way to
    /// see a change.
    /// </summary>
    public sealed class SaveSlotSummary
    {
        /// <summary>1-based.</summary>
        public int Slot;

        /// <summary>Whether this is the slot that is loaded right now.</summary>
        public bool IsActive;

        /// <summary>Whether there is a save in this slot at all - a file on disk, or the live save.</summary>
        public bool Exists;

        /// <summary>
        /// Whether the save could be read (its own file or its backup). False on a damaged file, or
        /// one that could not be opened at all (held by another program), which the picker shows
        /// as such: it can be overwritten by a new game but not loaded.
        ///
        /// True for a missing slot - there is nothing to fail to read - so "damaged" is
        /// <see cref="Exists"/> and not <see cref="IsReadable"/>, never this flag alone.
        /// </summary>
        public bool IsReadable;

        /// <summary>
        /// Whether the slot holds a started game - see <see cref="GameSaveFacts.IsStarted"/>. This
        /// is what "occupied" means. A save that exists but was never played is an empty slot.
        /// </summary>
        public bool IsStarted;

        public GameMode Mode;

        /// <summary>
        /// The latest any level was played. Null on a save written before this was recorded.
        /// </summary>
        public DateTime? LastPlayedAt;

        /// <summary>
        /// Cards correctly placed on every level reached so far, each level clamped to its own total.
        /// </summary>
        public int CardsCollected;

        /// <summary>
        /// Every card and duplicate there is to place on every level reached so far. Zero when the
        /// save has no count yet.
        /// </summary>
        public int TotalCards;

        /// <summary>Time played on every level, added together.</summary>
        public double PlaytimeSeconds;

        /// <summary>Whether the game in this slot has been finished (the final card filed).</summary>
        public bool IsCompleted;
    }
}
