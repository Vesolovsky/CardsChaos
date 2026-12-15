using Vesolovsky.Game.Services.Upgrades;
using Vesolovsky.Game.Upgrades;
using Zenject;

namespace Vesolovsky.Game.Services.Skills
{
    /// <summary>
    /// How much the claimed cooldown-reduction rewards shorten a skill's cooldown.
    ///
    /// The skill service owns the base cooldown (off the definition's level) and multiplies it by
    /// this; keeping the "which reward touches which skill" wiring here rather than in the service
    /// leaves the service generic - adding another reduction is a change to this one class.
    /// </summary>
    public interface ISkillCooldownModifiers
    {
        /// <summary>
        /// The factor to apply to <paramref name="id"/>'s base cooldown, 1 when nothing reduces it.
        /// Several reductions on one skill stack multiplicatively - each takes its cut of what the
        /// one before it left.
        /// </summary>
        float GetMultiplier(SkillId id);
    }

    public class SkillCooldownModifiers : ISkillCooldownModifiers
    {
        private readonly UpgradeCatalog _catalog;
        private readonly IUpgradeService _upgrades;

        [Inject]
        public SkillCooldownModifiers(UpgradeCatalog catalog, IUpgradeService upgrades)
        {
            _catalog = catalog;
            _upgrades = upgrades;
        }

        public float GetMultiplier(SkillId id)
        {
            // Traveler (and level 2's Globetrotter): every skill's cooldown is cut.
            float multiplier = Reduction(OneTimeUpgradeKind.AllSkillsCooldownReduction);

            // The per-skill cuts. A new one is another case here.
            switch (id)
            {
                case SkillId.HandSort:
                    multiplier *= Reduction(OneTimeUpgradeKind.HandSortCooldownReduction);
                    break;

                case SkillId.CardMagnet:
                    multiplier *= Reduction(OneTimeUpgradeKind.CardMagnetCooldownReduction);
                    break;

                case SkillId.SmartAlbumOpen:
                    multiplier *= Reduction(OneTimeUpgradeKind.SmartAlbumOpenCooldownReduction);
                    break;

                case SkillId.MuscleMemory:
                    multiplier *= Reduction(OneTimeUpgradeKind.MuscleMemoryCooldownReduction);
                    break;
            }

            return multiplier;
        }

        /// <summary>
        /// The factor the claimed rewards of one kind leave - see <see cref="OneTimeRewards.ReductionFactor"/>.
        /// Each reward's <see cref="OneTimeUpgradeDefinition.Value"/> is the fraction, so 0.2
        /// authored there means a 20% shorter cooldown.
        /// </summary>
        private float Reduction(OneTimeUpgradeKind kind) =>
            _upgrades.ReductionFactor(_catalog, kind);
    }
}
