using System;
using System.Collections.Generic;
using UnityEngine;
using Vesolovsky.Core.Services.Save;
using Vesolovsky.Core.Services.Wallet;
using Vesolovsky.Game.Services.Progress;
using Vesolovsky.Game.Services.Save;
using Vesolovsky.Game.Upgrades;
using Zenject;

namespace Vesolovsky.Game.Services.Upgrades
{
    /// <summary>
    /// The save-backed <see cref="IUpgradeService"/>.
    ///
    /// It works directly on the save's own dictionaries, the way <c>LocalWallet</c> and
    /// <c>LocalCardAlbum</c> do, so there is no second copy of the state to keep in step - reading
    /// a level reads the save, buying one writes it. Skill points are spent through the wallet,
    /// which is the one place the balance lives.
    /// </summary>
    public class UpgradeService : IUpgradeService
    {
        public event Action<UpgradeDefinition> Changed;

        private readonly IWalletService _wallet;
        private readonly ISaveService<GameSave> _saveService;
        private readonly ISaveCoordinator _saveCoordinator;
        private readonly ICollectionProgress _progress;
        private readonly UpgradeCatalog _catalog;

        [Inject]
        public UpgradeService(
            IWalletService wallet,
            ISaveService<GameSave> saveService,
            ISaveCoordinator saveCoordinator,
            ICollectionProgress progress,
            [InjectOptional] UpgradeCatalog catalog)
        {
            _wallet = wallet;
            _saveService = saveService;
            _saveCoordinator = saveCoordinator;
            _progress = progress;
            _catalog = catalog;
        }

        private GameSave Save => _saveService.CurrentSave;

        /// <summary>
        /// The level an upgrade is effectively at: what the save says for a bought one, or - for a
        /// task-unlocked upgrade - level 1 exactly while its task is claimed and 0 before. This is
        /// the one place the two ways an upgrade can be owned are folded into a single number, so
        /// every effect that reads a level gets the task-unlocked case without knowing about it.
        /// </summary>
        public int GetLevel(LeveledUpgradeDefinition definition)
        {
            if (definition == null)
                return 0;

            if (definition.IsTaskUnlocked)
                return IsUnlockedByTask(definition.UnlockedBy) ? 1 : 0;

            // Carried over from the level before (level 2's Move Speed and Extra Card Slot): the
            // level the player bought it to there, read from that level's part of the save.
            if (_catalog != null && _catalog.IsCarriedOver(definition))
                return CarriedLevel(definition);

            Dictionary<string, int> levels = Save?.UpgradeLevels;
            return levels != null && levels.TryGetValue(definition.Id, out int level) ? level : 0;
        }

        public bool CanLevelUp(LeveledUpgradeDefinition definition)
        {
            if (definition == null)
                return false;

            // Earned, not bought: there is no level to buy at any price, and the shop does not list
            // it. Guarded here as well so a stale row or a cheat cannot spend points on nothing.
            if (definition.IsTaskUnlocked)
                return false;

            // Not sold in this level; it is bought in the level it is carried over from.
            if (_catalog != null && _catalog.IsCarriedOver(definition))
                return false;

            int level = GetLevel(definition);
            if (level >= definition.MaxLevel)
                return false;

            return Balance >= definition.GetCost(level + 1);
        }

        public bool TryLevelUp(LeveledUpgradeDefinition definition)
        {
            if (!CanLevelUp(definition))
                return false;

            int nextLevel = GetLevel(definition) + 1;
            int cost = definition.GetCost(nextLevel);

            // Checked inside CanLevelUp already, but spending is the irreversible half, so it is
            // gated once more here rather than trusting the balance not to have moved.
            if (!TrySpend(cost))
                return false;

            Levels[definition.Id] = nextLevel;
            _saveCoordinator.MarkDirty();
            Changed?.Invoke(definition);
            return true;
        }

        public bool IsUnlocked(OneTimeUpgradeDefinition definition)
        {
            if (definition == null)
                return false;

            List<string> unlocked = Save?.UnlockedOneTimeUpgrades;
            return unlocked != null && unlocked.Contains(definition.Id);
        }

        public bool IsAvailable(OneTimeUpgradeDefinition definition)
        {
            if (definition == null)
                return false;

            return definition.Objective == null || definition.Objective.IsAvailable(_progress);
        }

        public bool CanClaim(OneTimeUpgradeDefinition definition)
        {
            if (definition == null || IsUnlocked(definition) || !IsAvailable(definition))
                return false;

            return definition.Objective != null && definition.Objective.IsSatisfied(_progress);
        }

        public bool TryClaim(OneTimeUpgradeDefinition definition)
        {
            if (!CanClaim(definition))
                return false;

            Unlocked.Add(definition.Id);
            _saveCoordinator.MarkDirty();
            Changed?.Invoke(definition);
            return true;
        }

        public void Refresh() => Changed?.Invoke(null);

        /// <summary>
        /// The level <paramref name="definition"/> was bought to in the level before this one,
        /// clamped to what the definition has. 0 in level 1 or when that level never bought it.
        /// </summary>
        private int CarriedLevel(LeveledUpgradeDefinition definition)
        {
            GameSave save = Save;
            if (save?.Levels == null)
                return 0;

            int previous = GameLevels.Of(save) - 1;
            if (!save.Levels.TryGetValue(previous, out LevelProgress progress)
                || progress?.UpgradeLevels == null
                || !progress.UpgradeLevels.TryGetValue(definition.Id, out int level))
            {
                return 0;
            }

            return Mathf.Clamp(level, 0, definition.MaxLevel);
        }

        /// <summary>
        /// Whether a task-unlocked upgrade's task - or another task handing out the same unlock -
        /// is claimed. Each level has its own task for an unlock like Levitate, and the upgrade
        /// names only one of them, so the rest are found by kind.
        /// </summary>
        private bool IsUnlockedByTask(OneTimeUpgradeDefinition task)
        {
            if (IsUnlocked(task))
                return true;

            return task != null && this.AnyUnlocked(_catalog, task.Kind);
        }

        /// <summary>
        /// Testing hook (see <see cref="IUpgradeService.DebugForceUnlock"/>): claims a one-time
        /// upgrade regardless of whether its task is done. Announces it like a real claim - so the
        /// skill-point payout and every read-live reward take effect - and does nothing when it is
        /// already claimed, so calling it twice never pays twice.
        /// </summary>
        public void DebugForceUnlock(OneTimeUpgradeDefinition definition)
        {
            if (definition == null || IsUnlocked(definition))
                return;

            Unlocked.Add(definition.Id);
            _saveCoordinator.MarkDirty();
            Changed?.Invoke(definition);
        }

        // Created lazily the same way the album builds its pages: the container assembles this
        // before the async save load, so the save's collections cannot be touched until something
        // actually reads or writes state, which only happens once the player is in the room.
        private Dictionary<string, int> Levels => Save.UpgradeLevels ??= new Dictionary<string, int>();

        private List<string> Unlocked => Save.UnlockedOneTimeUpgrades ??= new List<string>();

        private long Balance => _wallet.GetRealCurrencyBalance(CurrencyType.SkillPoints);

        private bool TrySpend(int cost)
        {
            if (cost < 0)
            {
                Debug.LogError($"[{nameof(UpgradeService)}] Refused a negative cost of {cost}.");
                return false;
            }

            if (Balance < cost)
                return false;

            // The wallet clamps at zero and would silently swallow an overspend; the balance check
            // above is what keeps a purchase honest, so this only ever subtracts what is there.
            _wallet.AddRealCurrency(CurrencyType.SkillPoints, -cost);
            return true;
        }
    }
}
