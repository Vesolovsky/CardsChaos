using System.Collections.Generic;
using UnityEngine;

namespace Vesolovsky.Game.Upgrades
{
    /// <summary>
    /// Every upgrade in the game, gathered in one asset the way <c>CardCatalog</c> gathers the
    /// sets. The upgrade service and the effect appliers read the game's upgrades from here rather
    /// than holding their own references, so adding an upgrade is a matter of authoring a
    /// definition and dropping it in a list.
    /// </summary>
    [CreateAssetMenu(menuName = "CardsChaos/Upgrades/Upgrade Catalog", fileName = "UpgradeCatalog")]
    public class UpgradeCatalog : ScriptableObject
    {
        [SerializeField] private List<PermanentUpgradeDefinition> permanents = new List<PermanentUpgradeDefinition>();
        [SerializeField] private List<SkillDefinition> skills = new List<SkillDefinition>();
        [SerializeField] private List<OneTimeUpgradeDefinition> oneTimes = new List<OneTimeUpgradeDefinition>();

        [Tooltip("Permanent upgrades this level does not sell but carries over, at the level the " +
                 "player bought them to in the level before. Level 2 takes Move Speed and Extra " +
                 "Card Slot this way. Not shown in the shop.")]
        [SerializeField] private List<PermanentUpgradeDefinition> carriedOver = new List<PermanentUpgradeDefinition>();

        [Tooltip("Level 1's catalog only: the catalog level 2 plays with. Empty means level 2 uses " +
                 "this one as well.")]
        [SerializeField] private UpgradeCatalog level2;

        // NonSerialized for the same reason CardCatalog guards its cache: Unity keeps private
        // serializable fields across domain reloads, so a lookup built in edit mode would leak
        // into play mode.
        [System.NonSerialized] private Dictionary<string, UpgradeDefinition> _byId;

        public IReadOnlyList<PermanentUpgradeDefinition> Permanents => permanents;

        public IReadOnlyList<SkillDefinition> Skills => skills;

        public IReadOnlyList<OneTimeUpgradeDefinition> OneTimes => oneTimes;

        /// <summary>See the field's tooltip: permanents read from the level before, never sold here.</summary>
        public IReadOnlyList<PermanentUpgradeDefinition> CarriedOver => carriedOver;

        /// <summary>
        /// The catalog a level plays with: level 2's own when one is set, this one otherwise - and
        /// for anything that is not a level, such as the main menu.
        /// </summary>
        public UpgradeCatalog ForLevel(int level) =>
            level == 2 && level2 != null ? level2 : this;

        /// <summary>Whether <paramref name="definition"/> is carried over rather than sold here.</summary>
        public bool IsCarriedOver(UpgradeDefinition definition) =>
            definition is PermanentUpgradeDefinition permanent && carriedOver.Contains(permanent);

        /// <summary>The definition with the given save id, or null when nothing matches.</summary>
        public UpgradeDefinition FindById(string id)
        {
            if (string.IsNullOrEmpty(id))
                return null;

            return ById.TryGetValue(id, out UpgradeDefinition def) ? def : null;
        }

        /// <summary>The permanent upgrade that drives a given effect, or null when none does.</summary>
        public PermanentUpgradeDefinition FindPermanent(PermanentUpgradeKind kind)
        {
            foreach (PermanentUpgradeDefinition def in permanents)
            {
                if (def != null && def.Kind == kind)
                    return def;
            }

            // A carried-over permanent still drives its effect here; it is only not for sale.
            foreach (PermanentUpgradeDefinition def in carriedOver)
            {
                if (def != null && def.Kind == kind)
                    return def;
            }

            return null;
        }

        /// <summary>The definition for a given skill, or null when it is not in the catalog.</summary>
        public SkillDefinition FindSkill(SkillId id)
        {
            foreach (SkillDefinition def in skills)
            {
                if (def != null && def.SkillId == id)
                    return def;
            }

            return null;
        }

        /// <summary>The one-time upgrade that unlocks a given effect, or null when none does.</summary>
        public OneTimeUpgradeDefinition FindOneTime(OneTimeUpgradeKind kind)
        {
            foreach (OneTimeUpgradeDefinition def in oneTimes)
            {
                if (def != null && def.Kind == kind)
                    return def;
            }

            return null;
        }

        /// <summary>
        /// Every one-time upgrade of a given kind, in catalog order - empty when there is none.
        /// Several can share a kind (see <see cref="OneTimeUpgradeKind"/>), which is why the reward
        /// appliers read this rather than <see cref="FindOneTime"/>.
        /// </summary>
        public IReadOnlyList<OneTimeUpgradeDefinition> FindOneTimes(OneTimeUpgradeKind kind)
        {
            return ByKind.TryGetValue(kind, out List<OneTimeUpgradeDefinition> defs)
                ? defs
                : NoOneTimes;
        }

        private static readonly List<OneTimeUpgradeDefinition> NoOneTimes =
            new List<OneTimeUpgradeDefinition>();

        // Cached for the same reason as the id lookup - the skills ask on every cast.
        [System.NonSerialized] private Dictionary<OneTimeUpgradeKind, List<OneTimeUpgradeDefinition>> _byKind;

        private Dictionary<OneTimeUpgradeKind, List<OneTimeUpgradeDefinition>> ByKind =>
            _byKind ??= BuildKindLookup();

        private Dictionary<OneTimeUpgradeKind, List<OneTimeUpgradeDefinition>> BuildKindLookup()
        {
            var lookup = new Dictionary<OneTimeUpgradeKind, List<OneTimeUpgradeDefinition>>();
            foreach (OneTimeUpgradeDefinition def in oneTimes)
            {
                if (def == null)
                    continue;

                if (!lookup.TryGetValue(def.Kind, out List<OneTimeUpgradeDefinition> defs))
                {
                    defs = new List<OneTimeUpgradeDefinition>();
                    lookup.Add(def.Kind, defs);
                }

                defs.Add(def);
            }

            return lookup;
        }

        private void OnDisable()
        {
            _byId = null;
            _byKind = null;
        }

        private Dictionary<string, UpgradeDefinition> ById => _byId ??= BuildLookup();

        private Dictionary<string, UpgradeDefinition> BuildLookup()
        {
            var lookup = new Dictionary<string, UpgradeDefinition>();

            AddAll(lookup, permanents);
            AddAll(lookup, carriedOver);
            AddAll(lookup, skills);
            AddAll(lookup, oneTimes);

            return lookup;
        }

        private void AddAll<T>(Dictionary<string, UpgradeDefinition> lookup, List<T> defs)
            where T : UpgradeDefinition
        {
            foreach (T def in defs)
            {
                if (def == null)
                    continue;

                if (!lookup.TryAdd(def.Id, def))
                {
                    Debug.LogError(
                        $"[{nameof(UpgradeCatalog)}] Two upgrades share the id '{def.Id}'; " +
                        $"'{def.name}' is the duplicate.", def);
                }
            }
        }
    }
}
