using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Vesolovsky.Game.Upgrades
{
    /// <summary>
    /// A skill: a leveled upgrade the player triggers on purpose and then waits out a cooldown
    /// before triggering again. Buying the first level unlocks it; later levels sharpen it -
    /// usually a shorter cooldown, sometimes a stronger effect - through <see cref="Level"/>.
    ///
    /// A skill can also be earned rather than bought, by naming the task that unlocks it in
    /// <see cref="LeveledUpgradeDefinition.UnlockedBy"/>.
    /// </summary>
    [CreateAssetMenu(
        menuName = "CardsChaos/Upgrades/Skill",
        fileName = "Skill")]
    public class SkillDefinition : LeveledUpgradeDefinition
    {
        [Serializable]
        public struct Level
        {
            [Tooltip("Skill points to buy this level.")]
            public int cost;

            [Tooltip("The effect strength at this level. Meaning is per-skill - Card Magnet reads " +
                     "it as how many cards to pull, Muscle Memory as how many seconds it stays " +
                     "active; skills whose only change is the cooldown leave it at zero.")]
            public float value;

            [Tooltip("Seconds before the skill can be used again after this level fires it.")]
            public float cooldown;
        }

        [Tooltip("Which skill this is. Pairs the definition with the handler that carries it out.")]
        [SerializeField] private SkillId skillId;

        [Tooltip("The action that fires the skill. Its binding, from the game's input asset, is both " +
                 "what the keyboard reads and the key the HUD shows in the skill's hint.")]
        [SerializeField] private InputActionReference activationAction;

        [Tooltip("The levels, lowest first. Level 1 both unlocks the skill and is its first use.")]
        [SerializeField] private List<Level> levels = new List<Level>();

        [Tooltip("Muscle Memory only. Off: using it opens a window of 'value' seconds in which " +
                 "thrown duplicates fly to the box. On (level 2's Clean Sweep): using it sends up " +
                 "to 'value' duplicates from the hand to the box at once.")]
        [SerializeField] private bool firesInstantly;

        [Tooltip("Optional. The HUD button's hover text for this skill, with {0} where the key goes. " +
                 "Empty keeps the text authored on the HUD button - set it when a level gives a " +
                 "skill slot a skill of a different name.")]
        [SerializeField] private string hudLabelFormat;

        [Tooltip("Optional. The HUD's 'ready' announcement, with {0} where the key goes. Empty " +
                 "keeps the HUD button's own.")]
        [SerializeField] private string hudReadyFormat;

        public SkillId SkillId => skillId;

        /// <summary>See the field's tooltip: whether this Muscle Memory variant acts at once.</summary>
        public bool FiresInstantly => firesInstantly;

        /// <summary>The HUD hover text to use instead of the button's own, or empty.</summary>
        public string HudLabelFormat => hudLabelFormat;

        /// <summary>The HUD ready announcement to use instead of the button's own, or empty.</summary>
        public string HudReadyFormat => hudReadyFormat;

        public InputActionReference ActivationAction => activationAction;

        public override int MaxLevel => levels.Count;

        public override int GetCost(int level) =>
            IsValidLevel(level) ? levels[level - 1].cost : 0;

        public override float GetValue(int level) =>
            IsValidLevel(level) ? levels[level - 1].value : 0f;

        /// <summary>The cooldown the skill starts when fired at <paramref name="level"/>.</summary>
        public float GetCooldown(int level) =>
            IsValidLevel(level) ? levels[level - 1].cooldown : 0f;

        private bool IsValidLevel(int level)
        {
            if (level >= 1 && level <= levels.Count)
                return true;

            Debug.LogError($"[{nameof(SkillDefinition)}] '{Id}' has no level {level}.", this);
            return false;
        }
    }
}
