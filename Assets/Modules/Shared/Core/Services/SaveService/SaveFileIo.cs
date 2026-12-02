using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json;
using UnityEngine;

namespace Vesolovsky.Core.Services.Save
{
    /// <summary>
    /// Where the save files live and how they are put on disk. Everything that touches a save
    /// file goes through here, so there is one answer to "what is slot 2 called" and one way of
    /// writing a file that a crash cannot leave half-written.
    ///
    /// The names are fixed by what is already out in the world. Slot 1 is <c>gameSave.json</c> -
    /// the file every player who ever launched the game already has, which Steam Auto-Cloud
    /// already carries between their machines, and which an older build reads. It is never
    /// renamed, moved or deleted. Further slots are <c>gameSave_2.json</c> and so on, and the
    /// last-played pointer is <c>gameSaveSlots.json</c>: every one of them matches the
    /// Auto-Cloud pattern <c>gameSave*.json</c>. The helper files (<see cref="TempSuffix"/>,
    /// <see cref="BackupSuffix"/>, <see cref="CorruptSuffix"/>, <see cref="CorruptBackupSuffix"/>)
    /// go on after the <c>.json</c>
    /// on purpose, so that same pattern can never pick them up: a half-written temp file or a
    /// damaged copy must not be uploaded over a good save on another machine.
    ///
    /// Game-agnostic: nothing here knows how many slots a game has or what is in a save.
    /// </summary>
    public static class SaveFileIo
    {
        public const string SlotFileStem = "gameSave";
        public const string SaveFileExtension = ".json";
        public const string IndexFileName = "gameSaveSlots.json";

        /// <summary>The next version of a file, written whole before it replaces the real one.</summary>
        public const string TempSuffix = ".tmp";

        /// <summary>The version a successful write replaced - one write older than the file.</summary>
        public const string BackupSuffix = ".bak";

        /// <summary>
        /// A copy of a file that could not be read, kept aside before anything is written over it,
        /// so a damaged save can still be looked at (or recovered by hand) after the game moved on.
        /// </summary>
        public const string CorruptSuffix = ".corrupt";

        /// <summary>
        /// A slot's backup kept aside beside the <see cref="CorruptSuffix"/> copy of its file, when a
        /// new game is written over a slot whose file is damaged and whose backup is not a save
        /// either (or could not be opened to tell). There is no knowing which of two damaged files is
        /// the more recoverable, and the new game's write throws the backup away, so both are kept.
        /// It ends in <see cref="CorruptSuffix"/> like the other copy, so Auto-Cloud's
        /// <c>gameSave*.json</c> can never pick it up either.
        /// </summary>
        public const string CorruptBackupSuffix = BackupSuffix + CorruptSuffix;

        // A save that cannot be opened is far more often a file held for a moment by something
        // else - an antivirus scan, the Steam client syncing it - than a broken one. A couple of
        // short retries tell the two apart before the game decides the file is lost.
        private const int READ_ATTEMPTS = 3;
        private const int READ_RETRY_DELAY_MS = 100;

        // Win32 ERROR_HANDLE_DISK_FULL and ERROR_DISK_FULL, as they arrive in an IOException's HResult.
        private const int ERROR_HANDLE_DISK_FULL = 39;
        private const int ERROR_DISK_FULL = 112;

        // A file this short may be nothing but whitespace, and is read to find out; anything longer
        // is a save (or the remains of one) without looking.
        private const int BLANK_CHECK_LIMIT = 4096;

        // What File.WriteAllText wrote with, kept exactly: UTF-8 with no byte order mark, and an
        // exception rather than a silently changed character for text that cannot be encoded.
        private static readonly UTF8Encoding FileEncoding = new UTF8Encoding(false, true);

        // Every write of a save file in this process goes through here, one at a time - see
        // WriteAtomic. Held only for the write's own disk work, never across an await.
        private static readonly object WriteGate = new object();

        // The newest ticket that has landed in each file, by path. Only touched under WriteGate.
        private static readonly Dictionary<string, long> LandedTickets = new Dictionary<string, long>(StringComparer.Ordinal);

        // Application.persistentDataPath may only be read on the main thread, and save files are
        // written from worker threads. Resolved once - always on the main thread, because every
        // path is worked out there before any work is handed off - and reused after.
        private static string _persistentDataPath;

        private static long _lastTicket;

#if UNITY_EDITOR
        /// <summary>
        /// Editor only: when this environment variable holds a folder, every save file is read from
        /// and written to that folder instead of the persistent data folder. It is the hook for a
        /// play-mode smoke test run against a throwaway save, which must never touch the developer's
        /// real one. An environment variable rather than a static so it survives the domain reload
        /// entering play mode does. <see cref="DirectoryOverride"/> still wins when set, and a build
        /// never looks: none of this is compiled into one.
        /// </summary>
        public const string EditorDirectoryVariable = "CARDSCHAOS_SAVE_DIR";

        // The folder the warning was last logged for, so it is said once rather than on every path.
        private static string _loggedEditorDirectory;
#endif

        /// <summary>
        /// Points every save file at another folder. For the editor self-test only, which must never
        /// touch the developer's real save; null (the default) means the platform's persistent data
        /// folder. Read whenever a path is worked out rather than cached, so setting it takes effect
        /// at once and clearing it puts everything back.
        /// </summary>
        public static string DirectoryOverride { get; set; }

        /// <summary>
        /// Runs every step that would normally go to a worker thread inline on the calling thread
        /// instead, and reads files synchronously. For the editor self-test only: a batch-mode
        /// <c>-executeMethod</c> call has no player loop to bring an awaited worker-thread step back
        /// to the main thread, so with this set every save operation finishes before it returns.
        /// Never set in a build - it would put every save write on the main thread.
        /// </summary>
        public static bool InlineForTests { get; set; }

        /// <summary>The folder every save file of this game lives in.</summary>
        public static string SaveDirectory
        {
            get
            {
                if (!string.IsNullOrEmpty(DirectoryOverride))
                    return DirectoryOverride;

#if UNITY_EDITOR
                string fromEnvironment = EditorDirectoryFromEnvironment();
                if (fromEnvironment != null)
                    return fromEnvironment;
#endif

                return _persistentDataPath ??= Application.persistentDataPath;
            }
        }

        /// <summary>The pointer file naming the last-played slot.</summary>
        public static string IndexPath => Path.Combine(SaveDirectory, IndexFileName);

        /// <summary>
        /// The file a slot is saved in. Slot 1 is the original <c>gameSave.json</c>, unchanged;
        /// slot n is <c>gameSave_n.json</c>. Main thread only (see <see cref="SaveDirectory"/>).
        /// </summary>
        public static string SlotPath(int slot)
        {
            if (slot < 1)
                throw new ArgumentOutOfRangeException(nameof(slot), slot, "Save slots are numbered from 1.");

            string fileName = slot == 1
                ? SlotFileStem + SaveFileExtension
                : $"{SlotFileStem}_{slot}{SaveFileExtension}";

            return Path.Combine(SaveDirectory, fileName);
        }

        /// <summary>
        /// Runs <paramref name="work"/> on a worker thread and comes back to the main thread
        /// afterwards (or runs it inline under <see cref="InlineForTests"/>). The work must not
        /// touch Unity objects or read a save gameplay is still changing; hand it a snapshot and
        /// paths worked out beforehand.
        /// </summary>
        public static UniTask RunOffMainThread(Action work)
        {
            if (!InlineForTests)
                return UniTask.RunOnThreadPool(work);

            try
            {
                work();
                return UniTask.CompletedTask;
            }
            catch (Exception e)
            {
                return UniTask.FromException(e);
            }
        }

        /// <summary>
        /// <see cref="RunOffMainThread"/> for work with a result.
        /// </summary>
        public static UniTask<TResult> ReadOffMainThread<TResult>(Func<TResult> work)
        {
            if (!InlineForTests)
                return UniTask.RunOnThreadPool(work);

            try
            {
                return UniTask.FromResult(work());
            }
            catch (Exception e)
            {
                return UniTask.FromException<TResult>(e);
            }
        }

        /// <summary>
        /// Reads a whole file without blocking the frame - the boot read, kept exactly as it always
        /// was so a single-slot player's start-up does not move. Synchronous under
        /// <see cref="InlineForTests"/>.
        /// </summary>
        public static async UniTask<string> ReadAllTextAsync(string path)
        {
            if (InlineForTests)
                return File.ReadAllText(path);

            return await File.ReadAllTextAsync(path);
        }

        /// <summary>
        /// Reads a whole file, retrying briefly while something else holds it. Blocking; meant for
        /// worker threads and for the rare recovery paths on the main thread.
        /// </summary>
        public static string ReadAllTextWithRetry(string path)
        {
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    return File.ReadAllText(path);
                }
                catch (IOException e) when (attempt < READ_ATTEMPTS
                                            && !(e is FileNotFoundException)
                                            && !(e is DirectoryNotFoundException))
                {
                    Thread.Sleep(READ_RETRY_DELAY_MS);
                }
            }
        }

        /// <summary>
        /// A write's place in the order writes were asked for. Take it on the main thread at the
        /// moment the write's contents are captured - beside the snapshot, before anything is handed
        /// to a worker thread - and pass it to <see cref="WriteAtomic(string,string,long)"/>.
        /// </summary>
        public static long TakeWriteTicket()
        {
            return Interlocked.Increment(ref _lastTicket);
        }

        /// <summary>
        /// <see cref="WriteAtomic(string,string,long)"/> for contents captured right now, by the
        /// calling thread. A write handed to a worker thread must not use this: its ticket, taken
        /// only once the worker gets round to it, would rank it ahead of a newer write the main
        /// thread made in the meantime. Take one with <see cref="TakeWriteTicket"/> beside the
        /// snapshot instead.
        /// </summary>
        public static void WriteAtomic(string path, string contents)
        {
            WriteAtomic(path, contents, TakeWriteTicket());
        }

        /// <summary>
        /// Writes <paramref name="contents"/> to <paramref name="path"/> so that at every moment
        /// the file on disk is either the old version or the new one, never a mix.
        ///
        /// The whole new version goes to <c>path.tmp</c> first, and is flushed through to the disk;
        /// only then does <see cref="File.Replace(string,string,string,bool)"/> swap it in, and the
        /// version it replaces is kept as <c>path.bak</c> - which is what a load falls back to if
        /// the main file ever cannot be read. The old way, truncating the file and writing it again,
        /// left a half-written save behind any crash or power cut mid-write, and the next launch then
        /// could not read it at all. (The flush is not optional: without it the swap can reach the
        /// disk before the data does, and a power cut then leaves an empty file under the real name.)
        ///
        /// Never worse than that old way. If the swap itself is refused (the file is held by
        /// something else, the folder does not allow it), the file is written directly as it
        /// always was. A full disk while writing the temp file is the one case handled differently:
        /// the file is rewritten in place (as it always was) only when the drive certainly has room
        /// for the whole of it. Otherwise the old way would have truncated the real save and then
        /// failed half-way through, so here the real file is left alone and the failure is thrown
        /// for the caller to retry.
        ///
        /// One write at a time, newest last. An auto-save, or a change made in the menu, can still be
        /// on its worker thread when the window is closed and the quit path writes the same file on
        /// the main thread. The two would share the temp file, and whichever finished last would win -
        /// quite possibly the older. So every write in the process takes one lock for its own disk
        /// work, and a write whose <paramref name="ticket"/> is older than one already landed in the
        /// same file is dropped, since the file already holds something newer: the quit path waits
        /// for a write in flight and its own is what is left on disk, and a write that had not even
        /// started yet is dropped when it does. The lock cannot deadlock: whoever holds it waits on
        /// nothing but the disk, and a lock cannot be held across an await, so the main thread never
        /// holds it while waiting on a worker.
        ///
        /// Blocking, and safe on any thread. Throws if the save could not be written by any means.
        /// </summary>
        public static void WriteAtomic(string path, string contents, long ticket)
        {
            lock (WriteGate)
            {
                if (LandedTickets.TryGetValue(path, out long landed) && landed > ticket)
                {
                    Debug.LogWarning(
                        $"[{nameof(SaveFileIo)}] A write to '{path}' was dropped: a newer one has already " +
                        $"been written there.");

                    return;
                }

                WriteAtomicNow(path, contents);
                LandedTickets[path] = ticket;
            }
        }

        // WriteAtomic's disk work. Only ever called under WriteGate.
        private static void WriteAtomicNow(string path, string contents)
        {
            string directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            string tempPath = path + TempSuffix;

            try
            {
                WriteDurably(tempPath, contents);
            }
            catch (Exception e) when (IsDiskFull(e))
            {
                TryDelete(tempPath);

                // A second copy did not fit, but rewriting the file in place may: truncating it
                // first frees its own space. Only tried when there is certainly room for the whole
                // new version - a direct write that ran out half-way would ruin the file the temp
                // write was protecting.
                if (!HasRoomToRewrite(path, contents))
                    throw;

                Debug.LogWarning(
                    $"[{nameof(SaveFileIo)}] No room for '{tempPath}' ({e.Message}); rewriting '{path}' in place.");

                WriteDirectly(path, contents, tempPath);
                return;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                Debug.LogWarning(
                    $"[{nameof(SaveFileIo)}] Could not write '{tempPath}' ({e.Message}); writing " +
                    $"'{path}' directly instead.");

                WriteDirectly(path, contents, tempPath);
                return;
            }

            try
            {
                if (File.Exists(path))
                    File.Replace(tempPath, path, path + BackupSuffix, true);
                else
                    File.Move(tempPath, path);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                // Some refusals leave the original renamed to the backup and the new version still
                // sitting in the temp file, so the direct write below is what puts a complete file
                // back under the real name either way.
                Debug.LogWarning(
                    $"[{nameof(SaveFileIo)}] Could not swap '{tempPath}' into place ({e.Message}); " +
                    $"writing '{path}' directly instead.");

                WriteDirectly(path, contents, tempPath);
            }
        }

        /// <summary>
        /// Copies a file that could not be read to <c>path.corrupt</c>, overwriting an older such
        /// copy. Best effort: a failure is logged and swallowed, because it must never stand in the
        /// way of the game starting.
        ///
        /// A missing file, or one with nothing but whitespace in it, is not copied: there is nothing
        /// in it to recover, and the copy would replace an older one that may hold something.
        /// </summary>
        public static void PreserveCorrupt(string path)
        {
            try
            {
                if (!HoldsNothing(path))
                    File.Copy(path, path + CorruptSuffix, true);
            }
            catch (Exception e)
            {
                Debug.LogWarning(
                    $"[{nameof(SaveFileIo)}] Could not keep a copy of the damaged file '{path}': {e.Message}");
            }
        }

        /// <summary>
        /// Keeps a copy of whatever holds a slot's game before a new game is written over a slot
        /// that could not be read, as <c>path.corrupt</c>: the file a read would take the game from.
        /// <list type="bullet">
        /// <item>The slot's file when it is a save (it was only locked when it was looked at) - its
        /// backup is just one write older.</item>
        /// <item>The backup when the file is missing or has nothing in it, and also when the file is
        /// damaged but the backup is a save. A read takes the game from the backup then, and the
        /// backup is exactly what the new game's write replaces: the swap turns the old file into
        /// the backup, so the one good copy would go and the damaged one would take its place.</item>
        /// <item>Otherwise, with both damaged (or the backup not even openable to tell), the file as
        /// <c>.corrupt</c> and the backup as <see cref="CorruptBackupSuffix"/>.</item>
        /// </list>
        /// "A save" is <see cref="TryParseSave{T}"/>, the same test every read makes, which is why
        /// this needs the save type. Blocking (it reads the files to tell); call it off the main
        /// thread. Best effort, like <see cref="PreserveCorrupt"/>: a copy that fails is logged, and
        /// never stops the other one or the new game.
        /// </summary>
        public static void PreserveSlotGame<T>(string path)
        {
            string backupPath = path + BackupSuffix;

            try
            {
                FileContents main = Inspect<T>(path);
                if (main == FileContents.Save)
                {
                    CopyAside(path, path + CorruptSuffix);
                    return;
                }

                FileContents backup = Inspect<T>(backupPath);
                if (main == FileContents.Nothing || backup == FileContents.Save)
                {
                    if (backup != FileContents.Nothing)
                        CopyAside(backupPath, path + CorruptSuffix);

                    return;
                }

                CopyAside(path, path + CorruptSuffix);

                if (backup != FileContents.Nothing)
                    CopyAside(backupPath, path + CorruptBackupSuffix);
            }
            catch (Exception e)
            {
                Debug.LogWarning(
                    $"[{nameof(SaveFileIo)}] Could not keep a copy of the game in '{path}' before it is " +
                    $"overwritten: {e.Message}");
            }
        }

        /// <summary>
        /// Reads a save file's text as a <typeparamref name="T"/>. False, with the reason, for text
        /// that does not parse or parses to nothing - the JSON literal <c>null</c>, or nothing but
        /// whitespace. The one test of "this file holds a save": every read of a slot makes it, and
        /// so does deciding which file to keep aside before one is overwritten.
        /// </summary>
        public static bool TryParseSave<T>(string json, out T save, out string error)
        {
            try
            {
                save = JsonConvert.DeserializeObject<T>(json);
                if (save == null)
                {
                    error = "the file holds no save";
                    return false;
                }

                error = null;
                return true;
            }
            catch (Exception e)
            {
                save = default;
                error = e.Message;
                return false;
            }
        }

        /// <summary>Deletes a file if it is there. Best effort; never throws.</summary>
        public static void TryDelete(string path)
        {
            try
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[{nameof(SaveFileIo)}] Could not delete '{path}': {e.Message}");
            }
        }

        /// <summary>The pointer file's contents for <paramref name="slot"/>.</summary>
        public static string SerializeIndex(int slot)
        {
            return JsonConvert.SerializeObject(new SaveSlotIndex { LastSlot = slot }, Formatting.None);
        }

        /// <summary>
        /// Reads the last-played slot out of the pointer file's text. False - with slot 1 - for
        /// anything that is not a slot between 1 and <paramref name="slotCount"/>: an empty file,
        /// one that does not parse, one naming a slot this build does not have. A pointer is only
        /// ever a preference, so a bad one is simply ignored.
        /// </summary>
        public static bool TryParseIndex(string text, int slotCount, out int slot)
        {
            slot = 1;

            if (string.IsNullOrWhiteSpace(text))
                return false;

            try
            {
                SaveSlotIndex index = JsonConvert.DeserializeObject<SaveSlotIndex>(text);
                if (index == null || index.LastSlot < 1 || index.LastSlot > slotCount)
                    return false;

                slot = index.LastSlot;
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static void WriteDirectly(string path, string contents, string tempPath)
        {
            try
            {
                WriteDurably(path, contents);
            }
            finally
            {
                TryDelete(tempPath);
            }
        }

        // Writes the whole file and has the OS put it on the disk before returning, so whatever is
        // done with the file next (the swap) cannot reach the disk ahead of its contents. Opened the
        // way File.WriteAllText opened it - created or truncated, shared for reading only - and the
        // text encoded before the file is touched, so text that cannot be encoded fails without
        // having emptied anything.
        private static void WriteDurably(string path, string contents)
        {
            byte[] bytes = FileEncoding.GetBytes(contents);

            using (var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read))
            {
                stream.Write(bytes, 0, bytes.Length);
                stream.Flush(true);
            }
        }

        // Missing, or nothing but whitespace in it: a file that reads as no save at all.
        private static bool HoldsNothing(string path)
        {
            var file = new FileInfo(path);
            if (!file.Exists || file.Length == 0)
                return true;

            return file.Length <= BLANK_CHECK_LIMIT && string.IsNullOrWhiteSpace(File.ReadAllText(path));
        }

        // What PreserveSlotGame finds in a file. Other is anything that is not a save: damaged, or
        // held by something else so it could not even be read to tell - kept aside all the same,
        // since nothing is known about it.
        private enum FileContents
        {
            Nothing,
            Save,
            Other,
        }

        private static FileContents Inspect<T>(string path)
        {
            try
            {
                if (HoldsNothing(path))
                    return FileContents.Nothing;

                return TryParseSave(ReadAllTextWithRetry(path), out T _, out string _)
                    ? FileContents.Save
                    : FileContents.Other;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                return FileContents.Other;
            }
        }

        // One copy kept aside, overwriting an older one. Logged and swallowed on failure, so a copy
        // that cannot be made never stands in the way of the next.
        private static void CopyAside(string source, string destination)
        {
            try
            {
                File.Copy(source, destination, true);
            }
            catch (Exception e)
            {
                Debug.LogWarning(
                    $"[{nameof(SaveFileIo)}] Could not keep a copy of '{source}' as '{destination}': {e.Message}");
            }
        }

#if UNITY_EDITOR
        // Read every time a path is worked out, like DirectoryOverride, so it can be set or cleared
        // without anything going stale. Null when the variable is not set (or blank).
        private static string EditorDirectoryFromEnvironment()
        {
            string value = Environment.GetEnvironmentVariable(EditorDirectoryVariable);
            if (string.IsNullOrWhiteSpace(value))
                return null;

            // Quotes around the folder are taken off: cmd's set keeps them as part of the value.
            value = value.Trim().Trim('"');
            if (value.Length == 0)
                return null;

            if (!string.Equals(value, _loggedEditorDirectory, StringComparison.Ordinal))
            {
                _loggedEditorDirectory = value;
                Debug.LogWarning(
                    $"[{nameof(SaveFileIo)}] {EditorDirectoryVariable} is set: every save file is read from " +
                    $"and written to '{value}' instead of the persistent data folder.");
            }

            return value;
        }
#endif

        // Free space plus what the file already takes up (a rewrite in place reuses it), against the
        // new version's size. Any doubt - the drive cannot be asked - answers no.
        private static bool HasRoomToRewrite(string path, string contents)
        {
            try
            {
                string fullPath = Path.GetFullPath(path);
                string root = Path.GetPathRoot(fullPath);
                if (string.IsNullOrEmpty(root))
                    return false;

                long existing = File.Exists(fullPath) ? new FileInfo(fullPath).Length : 0L;
                long needed = Encoding.UTF8.GetByteCount(contents);

                return new DriveInfo(root).AvailableFreeSpace + existing >= needed;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static bool IsDiskFull(Exception e)
        {
            if (!(e is IOException))
                return false;

            int code = e.HResult & 0xFFFF;
            return code == ERROR_DISK_FULL || code == ERROR_HANDLE_DISK_FULL;
        }
    }

    /// <summary>
    /// The pointer file, <c>gameSaveSlots.json</c>. Kept in a file beside the saves rather than in
    /// PlayerPrefs so Steam Auto-Cloud carries it to the player's other machines with them.
    /// </summary>
    public sealed class SaveSlotIndex
    {
        /// <summary>The slot that was played last - the one Continue opens. 1-based.</summary>
        public int LastSlot { get; set; }
    }
}
