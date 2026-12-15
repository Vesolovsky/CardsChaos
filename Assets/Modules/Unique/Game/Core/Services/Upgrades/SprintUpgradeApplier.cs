using System;
using Vesolovsky.Core.Services;
using Vesolovsky.Game.Upgrades;
using Zenject;

namespace Vesolovsky.Game.Services.Upgrades
{
    /// <summary>
    /// Flips the camera's sprint on once a Sprint one-time upgrade is claimed, at that upgrade's speed.
    ///
    /// The camera controller only carries a bool; this is the seam that turns it, so the generic
    /// camera code in Core stays unaware that an upgrade is what decides it.
    /// </summary>
    public class SprintUpgradeApplier : IInitializable, IDisposable
    {
        private readonly CameraPanController _camera;
        private readonly IUpgradeService _upgrades;
        private readonly UpgradeCatalog _catalog;

        [Inject]
        public SprintUpgradeApplier(
            CameraPanController camera, IUpgradeService upgrades, UpgradeCatalog catalog)
        {
            _camera = camera;
            _upgrades = upgrades;
            _catalog = catalog;
        }

        public void Initialize()
        {
            _upgrades.Changed += OnChanged;
        }

        public void Dispose()
        {
            _upgrades.Changed -= OnChanged;
        }

        private void OnChanged(UpgradeDefinition changed)
        {
            if (changed == null || OneTimeRewards.IsOfKind(changed, OneTimeUpgradeKind.Sprint))
                Apply();
        }

        private void Apply()
        {
            _camera.SprintUnlocked = _upgrades.AnyUnlocked(_catalog, OneTimeUpgradeKind.Sprint);

            // A level's own sprint task may make it faster than the camera's authored multiplier
            // (level 2's "Sugar rush"); 0 - no claimed task carrying one - keeps the authored one.
            _camera.SprintMultiplierOverride =
                _upgrades.MaxUnlocked(_catalog, OneTimeUpgradeKind.Sprint);
        }
    }
}
