using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using UnityEngine;
using Vesolovsky.Core.Services.Settings;
using Zenject;

namespace Vesolovsky.Core.Services.Save
{
    /// <summary>
    /// Default <see cref="ISaveCoordinator"/>. Generic over the save type so this stays in
    /// Core and does not need to reference the game-specific save model; bind the closed
    /// type (e.g. <c>SaveCoordinator&lt;GameSave&gt;</c>) in the game installer.
    /// </summary>
    public class SaveCoordinator<T> : ISaveCoordinator, ITickable, IDisposable where T : IGameSave
    {
        private const float MIN_AUTO_SAVE_INTERVAL_SECONDS = 1f;
        private const float DEFAULT_AUTO_SAVE_INTERVAL_SECONDS = 300f;

        public event Action Saved;

        private readonly ISaveService<T> _saveService;
        private readonly IGameSettingsService _gameSettings;

        private readonly List<ISaveContributor> _contributors = new List<ISaveContributor>();

        private float _autoSaveIntervalSeconds = DEFAULT_AUTO_SAVE_INTERVAL_SECONDS;
        private float _secondsSinceLastAutoSave;
        private bool _isAutoSaveEnabled = true;
        private bool _isSaving;

        // Held by a slot change (BeginExclusiveAsync) from the moment the last write in flight has
        // landed until the new slot's save is in place. Nothing but the holder's own flush writes
        // while it is set.
        private bool _isExclusive;

        // Whether everything HasUnsavedChanges stands for is bookkeeping (MarkBookkeepingDirty) - the
        // one kind of unsaved change a slot change may leave behind when its flush fails. Never set
        // without HasUnsavedChanges: every place that clears that flag clears this one with it.
        private bool _onlyBookkeepingUnsaved;

        public bool HasUnsavedChanges { get; private set; }

        public bool SkipSaveOnQuit { get; set; }

        public bool IsAutoSaveEnabled
        {
            get => _isAutoSaveEnabled;
            set
            {
                if (_isAutoSaveEnabled == value) return;

                _isAutoSaveEnabled = value;
                _secondsSinceLastAutoSave = 0f;
            }
        }

        public float AutoSaveIntervalSeconds
        {
            get => _autoSaveIntervalSeconds;
            set => _autoSaveIntervalSeconds = Mathf.Max(MIN_AUTO_SAVE_INTERVAL_SECONDS, value);
        }

        [Inject]
        public SaveCoordinator(
            ISaveService<T> saveService,
            [InjectOptional] IGameSettingsService gameSettings = null)
        {
            _saveService = saveService;
            _gameSettings = gameSettings;

            if (_gameSettings == null)
                return;

            ApplySettings(_gameSettings.Current);
            _gameSettings.Applied += ApplySettings;
        }

        public void Dispose()
        {
            if (_gameSettings != null)
                _gameSettings.Applied -= ApplySettings;
        }

        /// <summary>
        /// Drives the auto-save timer. Uses unscaled time so a paused game (timeScale 0)
        /// still auto-saves.
        /// </summary>
        public void Tick()
        {
            if (_isAutoSaveEnabled == false) return;

            // Holding the timer while a write is in flight keeps Tick from queueing up extra
            // SaveNow calls behind the running one when a write takes longer than the interval.
            // A slot change holds it too: its save is about to be replaced, and the new one starts
            // a fresh interval when the change lets go.
            if (_isSaving || _isExclusive) return;

            _secondsSinceLastAutoSave += Time.unscaledDeltaTime;
            if (_secondsSinceLastAutoSave < _autoSaveIntervalSeconds) return;

            _secondsSinceLastAutoSave = 0f;

            if (HasUnsavedChanges == false) return;

            SaveNow().Forget();
        }

        public void MarkDirty()
        {
            HasUnsavedChanges = true;
            _onlyBookkeepingUnsaved = false;
        }

        public void MarkBookkeepingDirty()
        {
            // Only a clean save becomes bookkeeping-only. Anything already pending stays what it was:
            // more bookkeeping on top of a real change is still a real change to lose.
            if (!HasUnsavedChanges)
                _onlyBookkeepingUnsaved = true;

            HasUnsavedChanges = true;
        }

        // A write that failed puts back what it was writing, on top of whatever was marked while it
        // was on its way: bookkeeping stays bookkeeping only if that is all it was writing, and a real
        // change marked meanwhile is not downgraded by it.
        private void RemarkAfterFailedWrite(bool wasOnlyBookkeeping)
        {
            if (wasOnlyBookkeeping)
                MarkBookkeepingDirty();
            else
                MarkDirty();
        }

        private bool HasOnlyBookkeepingUnsaved => HasUnsavedChanges && _onlyBookkeepingUnsaved;

        public void AddContributor(ISaveContributor contributor)
        {
            if (contributor != null && !_contributors.Contains(contributor))
                _contributors.Add(contributor);
        }

        public void RemoveContributor(ISaveContributor contributor)
        {
            _contributors.Remove(contributor);
        }

        // Runs on the main thread, right before a write, so live state (the room, the skills) lands
        // in the save at one moment and off the per-frame path.
        private void CaptureContributors()
        {
            for (int i = 0; i < _contributors.Count; i++)
                _contributors[i]?.CaptureForSave();
        }

        public async UniTask<bool> SaveNow(bool force = false)
        {
            // A write is already running (auto-save, or a double-clicked save button).
            // Wait it out rather than interleaving two writes to the same file. Several callers can
            // be queued behind the same write, so every caller re-checks the lock before claiming
            // the writer. The clean check belongs after this wait: otherwise a caller can report
            // success while the active write is still in flight and may yet fail.
            //
            // A slot change in progress is waited out the same way, and the write then goes to
            // whichever slot is loaded once it is over - never half-way through the swap.
            while (_isSaving || _isExclusive)
                await UniTask.WaitUntil(() => !_isSaving && !_isExclusive);

            // The write we waited for may already have flushed everything. If it failed it marked
            // the state dirty again, so this caller will make the retry rather than report success.
            if (!force && !HasUnsavedChanges)
                return true;

            return await WriteNow();
        }

        // The write itself, shared by SaveNow and a slot change's flush. Claims the writer
        // synchronously, before its first await, so nothing can slip in between the caller's checks
        // and the write starting.
        private async UniTask<bool> WriteNow()
        {
            _isSaving = true;

            // Cleared before the await, not after: a mutation that happens while the write is
            // in flight re-marks the save as dirty instead of being swallowed by this write.
            bool writingOnlyBookkeeping = HasOnlyBookkeepingUnsaved;
            HasUnsavedChanges = false;
            _onlyBookkeepingUnsaved = false;

            try
            {
                // Capture on the main thread before Save takes its off-thread snapshot.
                CaptureContributors();
                await _saveService.Save();
                Saved?.Invoke();
                return true;
            }
            catch (Exception e)
            {
                RemarkAfterFailedWrite(writingOnlyBookkeeping);
                Debug.LogError($"Failed to write the save file. Changes are kept in memory and will be retried on the next save. Exception: {e}");
                return false;
            }
            finally
            {
                _isSaving = false;
            }
        }

        public async UniTask<ISaveExclusiveScope> BeginExclusiveAsync()
        {
            // Whatever is being written now was taken from the save that is loaded now, so it has
            // to land before that save can be swapped out for the next one. A second slot change
            // queues behind the first rather than interleaving with it.
            while (_isSaving || _isExclusive)
                await UniTask.WaitUntil(() => !_isSaving && !_isExclusive);

            _isExclusive = true;
            return new ExclusiveScope(this);
        }

        private UniTask<bool> FlushExclusive()
        {
            return HasUnsavedChanges ? WriteNow() : UniTask.FromResult(true);
        }

        private void ResetForNewSave()
        {
            HasUnsavedChanges = false;
            _onlyBookkeepingUnsaved = false;
            _secondsSinceLastAutoSave = 0f;
        }

        private void EndExclusive()
        {
            _isExclusive = false;
            _secondsSinceLastAutoSave = 0f;
        }

        // Neither _isSaving nor _isExclusive is waited on here: the quit path cannot await, and the
        // write it would wait for is on a worker thread. It does not need to - SaveFileIo makes this
        // write wait for that one's disk work and keeps whichever was taken last, which is this one.
        // A slot change caught half-way is safe too: the slot and its save change together, in one
        // main-thread step, so this writes the old slot's game into the old slot's file or the new
        // one's into the new.
        public void SaveBlocking()
        {
            bool writingOnlyBookkeeping = HasOnlyBookkeepingUnsaved;
            HasUnsavedChanges = false;
            _onlyBookkeepingUnsaved = false;

            try
            {
                CaptureContributors();
                _saveService.SaveBlocking();
                Saved?.Invoke();
            }
            catch (Exception e)
            {
                RemarkAfterFailedWrite(writingOnlyBookkeeping);
                Debug.LogError($"Failed to write the save file on quit. Exception: {e}");
            }
        }

        public async UniTask DiscardUnsavedChanges()
        {
            // Let a write that is already running land first, so it cannot finish after the
            // reload and put the discarded progress back on disk.
            if (_isSaving)
                await UniTask.WaitUntil(() => !_isSaving);

            await _saveService.ReloadFromDisk();

            HasUnsavedChanges = false;
            _secondsSinceLastAutoSave = 0f;
        }

        private void ApplySettings(GameSettingsData settings)
        {
            AutoSaveIntervalSeconds = settings.AutoSaveIntervalSeconds;
            IsAutoSaveEnabled = settings.AutoSave;
        }

        // The handle a slot change holds. Disposing it twice, or using it after, does nothing to the
        // coordinator: the holder releases it from a finally, and must never be able to release a
        // later holder's claim.
        private sealed class ExclusiveScope : ISaveExclusiveScope
        {
            private SaveCoordinator<T> _owner;

            public ExclusiveScope(SaveCoordinator<T> owner)
            {
                _owner = owner;
            }

            public UniTask<bool> FlushAsync()
            {
                if (_owner == null)
                    throw new ObjectDisposedException(nameof(ISaveExclusiveScope));

                return _owner.FlushExclusive();
            }

            public bool HasOnlyBookkeepingUnsaved
            {
                get
                {
                    if (_owner == null)
                        throw new ObjectDisposedException(nameof(ISaveExclusiveScope));

                    return _owner.HasOnlyBookkeepingUnsaved;
                }
            }

            public void ResetForNewSave()
            {
                if (_owner == null)
                    throw new ObjectDisposedException(nameof(ISaveExclusiveScope));

                _owner.ResetForNewSave();
            }

            public void Dispose()
            {
                if (_owner == null)
                    return;

                _owner.EndExclusive();
                _owner = null;
            }
        }
    }
}
