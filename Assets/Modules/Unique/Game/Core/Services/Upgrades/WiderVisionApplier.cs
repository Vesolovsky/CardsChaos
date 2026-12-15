using FOW;
using UnityEngine;
using Vesolovsky.Game.Upgrades;
using Zenject;

namespace Vesolovsky.Game.Services.Upgrades
{
    /// <summary>
    /// Drives a fog-of-war revealer's view radius from the Wider Vision upgrade.
    ///
    /// Lives on the revealer object in the scene rather than in a plain service because it needs a
    /// direct reference to the <see cref="FogOfWarRevealer"/> to write, which is a scene object the
    /// container does not hold. The revealer's authored radius is the level-0 value, read once so
    /// it can be restored, and each bought level replaces it with that level's radius.
    ///
    /// It also answers <see cref="IPlayerSight"/>, which Levitate reads so its reach ends where
    /// the fog begins.
    /// </summary>
    [AddComponentMenu("CardsChaos/Upgrades/Wider Vision Applier")]
    public class WiderVisionApplier : MonoBehaviour, IPlayerSight
    {
        [Tooltip("The revealer whose ViewRadius this widens. Its authored radius is the starting, " +
                 "un-upgraded view.")]
        [SerializeField] private FogOfWarRevealer revealer;

        [Tooltip("The Wider Vision permanent upgrade definition.")]
        [SerializeField] private PermanentUpgradeDefinition definition;

        private IUpgradeService _upgrades;
        private UpgradeCatalog _catalog;
        private float _baseRadius;
        private bool _baseCaptured;

        // IPlayerSight. Read straight off the revealer rather than worked out from the level, so it
        // is the authored radius before the first push and the bought level's after, and it never
        // disagrees with what the fog is drawing. transform.position rather than the revealer's
        // eye position so the edit-time gizmo can read it too; the eye offset only moves Y anyway.
        public Vector3 Center => revealer != null ? revealer.transform.position : transform.position;
        public float ClearRadius => revealer != null ? revealer.ViewRadius : 0f;

        // Injected as a method so the reference is guaranteed set before it is used; the container
        // injects scene components during context startup, well before the upgrade state is pushed.
        [Inject]
        public void Construct(IUpgradeService upgrades, [InjectOptional] UpgradeCatalog catalog)
        {
            _upgrades = upgrades;
            _catalog = catalog;

            // The level's own Wider Vision when its catalog has one - level 2 sells its own, at
            // its own prices - and the one assigned here otherwise.
            PermanentUpgradeDefinition fromCatalog =
                catalog != null ? catalog.FindPermanent(PermanentUpgradeKind.WiderVision) : null;
            if (fromCatalog != null)
                definition = fromCatalog;
            _upgrades.Changed += OnChanged;
        }

        private void OnDestroy()
        {
            if (_upgrades != null)
                _upgrades.Changed -= OnChanged;
        }

        private void OnChanged(UpgradeDefinition changed)
        {
            if (changed == null
                || changed == definition
                || OneTimeRewards.IsOfKind(changed, OneTimeUpgradeKind.SightRadiusBonus))
                Apply();
        }

        private void Apply()
        {
            if (revealer == null || definition == null)
                return;

            // Captured on the first push rather than in Awake: nothing changes the radius before
            // then, so this reads the authored value, and injection timing versus Awake need not
            // be reasoned about.
            if (!_baseCaptured)
            {
                _baseRadius = revealer.ViewRadius;
                _baseCaptured = true;
            }

            int level = _upgrades.GetLevel(definition);
            float radius = level <= 0 ? _baseRadius : definition.GetValue(level);

            // Task rewards that push the fog back further ("Night vision") add on top of the level.
            radius += Mathf.Max(0f, _upgrades.SumUnlocked(_catalog, OneTimeUpgradeKind.SightRadiusBonus));

            revealer.ViewRadius = radius;
        }
    }
}
