using System.Collections.Generic;
using UnityEngine;
using Vesolovsky.Game.Upgrades;

namespace Vesolovsky.Game.Services.Upgrades
{
    /// <summary>
    /// How the claimed one-time upgrades of one kind add up, in one place.
    ///
    /// A kind can be handed out by more than one task (see <see cref="OneTimeUpgradeKind"/>), so a
    /// reward applier never asks about "the" definition of its kind: it asks here, and every claimed
    /// definition of that kind counts. Unclaimed ones - including another level's, whose claims sit
    /// in that level's part of the save - contribute nothing.
    /// </summary>
    public static class OneTimeRewards
    {
        /// <summary>Whether any one-time upgrade of <paramref name="kind"/> is claimed.</summary>
        public static bool AnyUnlocked(
            this IUpgradeService upgrades, UpgradeCatalog catalog, OneTimeUpgradeKind kind)
        {
            foreach (OneTimeUpgradeDefinition def in Of(catalog, kind))
            {
                if (upgrades.IsUnlocked(def))
                    return true;
            }

            return false;
        }

        /// <summary>The claimed values of <paramref name="kind"/> added together; 0 when none is claimed.</summary>
        public static float SumUnlocked(
            this IUpgradeService upgrades, UpgradeCatalog catalog, OneTimeUpgradeKind kind)
        {
            float sum = 0f;
            foreach (OneTimeUpgradeDefinition def in Of(catalog, kind))
            {
                if (upgrades.IsUnlocked(def))
                    sum += def.Value;
            }

            return sum;
        }

        /// <summary>
        /// The largest claimed value of <paramref name="kind"/>, or 0 when none is claimed or every
        /// claimed one is authored at 0 - which the kinds that read this take as "keep the default".
        /// </summary>
        public static float MaxUnlocked(
            this IUpgradeService upgrades, UpgradeCatalog catalog, OneTimeUpgradeKind kind)
        {
            float max = 0f;
            foreach (OneTimeUpgradeDefinition def in Of(catalog, kind))
            {
                if (upgrades.IsUnlocked(def) && def.Value > max)
                    max = def.Value;
            }

            return max;
        }

        /// <summary>
        /// The cooldown factor the claimed reductions of <paramref name="kind"/> leave: each takes
        /// its fraction off what the one before it left, so 1 when none is claimed. Each fraction is
        /// clamped so a mis-authored one can only ever shorten, never lengthen or invert.
        /// </summary>
        public static float ReductionFactor(
            this IUpgradeService upgrades, UpgradeCatalog catalog, OneTimeUpgradeKind kind)
        {
            float factor = 1f;
            foreach (OneTimeUpgradeDefinition def in Of(catalog, kind))
            {
                if (upgrades.IsUnlocked(def))
                    factor *= Mathf.Clamp01(1f - def.Value);
            }

            return factor;
        }

        /// <summary>Whether <paramref name="changed"/> is a one-time upgrade of <paramref name="kind"/>.</summary>
        public static bool IsOfKind(UpgradeDefinition changed, OneTimeUpgradeKind kind) =>
            changed is OneTimeUpgradeDefinition oneTime && oneTime.Kind == kind;

        private static IReadOnlyList<OneTimeUpgradeDefinition> Of(
            UpgradeCatalog catalog, OneTimeUpgradeKind kind) =>
            catalog != null
                ? catalog.FindOneTimes(kind)
                : (IReadOnlyList<OneTimeUpgradeDefinition>)System.Array.Empty<OneTimeUpgradeDefinition>();
    }
}
