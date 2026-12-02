using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using Vesolovsky.Core.Services.Save;
using Vesolovsky.Game.Services.Hud;
using Vesolovsky.Game.Services.Progress;
using Vesolovsky.Game.Services.Save;
using Vesolovsky.Game.Services.Stats;
using Vesolovsky.Game.Upgrades;
using Vesolovsky.Game.Views.GameplayHud;
using Zenject;

namespace Vesolovsky.Game.Services.Upgrades
{
    /// <summary>
    /// Says on the HUD that a task has just been finished, so the reward waiting in the upgrades
    /// screen is not something the player only discovers next time they happen to open it.
    ///
    /// A task has no event of its own - it is a question asked of the collection tally, which is
    /// why the upgrades screen simply re-reads every row while it is open. So this watches the two
    /// things the tasks are counted in (finished pages and sets, and duplicates boxed) and, when
    /// something moves, asks which of the tasks still outstanding have just become claimable.
    ///
    /// Each task announces once, on the move that finished it. Tasks already finished when the room
    /// loads are taken as old news and stay quiet - walking back into a room should not replay every
    /// reward the player has not got round to claiming - and a task claimed simply drops off the
    /// list.
    /// </summary>
    public class TaskCompletionAnnouncer : IInitializable, IDisposable
    {
        private readonly UpgradeCatalog _catalog;
        private readonly IUpgradeService _upgrades;
        private readonly ICollectionProgress _progress;
        private readonly IPlayerStats _stats;
        private readonly IHudHints _hints;
        private readonly ISaveService<GameSave> _saveService;

        // The tasks still to be finished. Shrinks as they are announced or claimed, so once every
        // task is behind the player there is nothing left to re-check.
        private readonly List<OneTimeUpgradeDefinition> _outstanding =
            new List<OneTimeUpgradeDefinition>();

        private readonly CancellationTokenSource _loadCts = new CancellationTokenSource();

        private bool _subscribed;

        [Inject]
        public TaskCompletionAnnouncer(
            UpgradeCatalog catalog,
            IUpgradeService upgrades,
            ICollectionProgress progress,
            IPlayerStats stats,
            ISaveService<GameSave> saveService,
            [InjectOptional] IHudHints hints)
        {
            _catalog = catalog;
            _upgrades = upgrades;
            _progress = progress;
            _stats = stats;
            _saveService = saveService;
            _hints = hints;
        }

        public void Initialize() => WatchWhenLoaded(_loadCts.Token).Forget();

        public void Dispose()
        {
            _loadCts.Cancel();
            _loadCts.Dispose();

            if (!_subscribed)
                return;

            _progress.Changed -= OnProgressChanged;
            _stats.Changed -= OnProgressChanged;
        }

        private async UniTaskVoid WatchWhenLoaded(CancellationToken token)
        {
            // Which tasks are already done cannot be read before the save is in - every one of them
            // would read as untouched, and the first page the player finished would then announce
            // the lot.
            bool canceled = await UniTask
                .WaitUntil(() => _saveService?.CurrentSave != null, cancellationToken: token)
                .SuppressCancellationThrow();

            if (canceled)
                return;

            IReadOnlyList<OneTimeUpgradeDefinition> tasks = _catalog?.OneTimes;
            if (tasks != null)
            {
                foreach (OneTimeUpgradeDefinition task in tasks)
                {
                    // Claimed, or finished and waiting to be claimed: either way the player has
                    // already done it, and it is not news this session.
                    if (task == null || _upgrades.IsUnlocked(task) || _upgrades.CanClaim(task))
                        continue;

                    _outstanding.Add(task);
                }
            }

            // The page and set tally covers most of the tasks; the duplicate one is counted off the
            // stats, which the tally does not hear about.
            _progress.Changed += OnProgressChanged;
            _stats.Changed += OnProgressChanged;
            _subscribed = true;
        }

        private void OnProgressChanged()
        {
            // Walked backwards so a task can be taken off the list as it is dealt with.
            for (int i = _outstanding.Count - 1; i >= 0; i--)
            {
                OneTimeUpgradeDefinition task = _outstanding[i];

                if (task == null || _upgrades.IsUnlocked(task))
                {
                    _outstanding.RemoveAt(i);
                    continue;
                }

                if (!_upgrades.CanClaim(task))
                    continue;

                _outstanding.RemoveAt(i);

                // Two tasks finished by one card is still one thing to say: the hint queue refuses
                // to line the same hint up twice at once, so the second raise here is swallowed.
                _hints?.Raise(HintId.TaskFinished);
            }
        }
    }
}
