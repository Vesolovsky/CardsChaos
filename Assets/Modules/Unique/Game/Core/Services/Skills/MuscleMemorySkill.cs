using UnityEngine;
using Vesolovsky.Core.Audio;
using Vesolovsky.Core.Services;
using CardsChaos.Cards;
using Vesolovsky.Game.Upgrades;
using Zenject;

namespace Vesolovsky.Game.Services.Skills
{
    /// <summary>
    /// Switches on the hand's memory for where a spare belongs: while it runs, a duplicate thrown
    /// with nothing aimed at flies itself into a duplicate box from wherever the player is
    /// standing, instead of landing on the floor.
    ///
    /// The skill itself does nothing at the moment it fires - there is no effect to play out, only
    /// a window to open - so the handler is little more than the length of that window. The window
    /// is run by the skill service (see <see cref="ITimedSkill"/>), and the throw is filed by the
    /// duplicate service, which asks whether this skill is active at the moment a card leaves the
    /// hand. Neither of them has to know about the other.
    ///
    /// Every level lengthens the window and shortens the wait behind it, so the two numbers a level
    /// carries are its seconds active (the definition's value) and its cooldown.
    ///
    /// Level 2 puts Clean Sweep on the same button - a definition with
    /// <see cref="SkillDefinition.FiresInstantly"/> set. It opens no window: it sends up to the
    /// level's value of spares from the hand straight to the box.
    /// </summary>
    public class MuscleMemorySkill : ISkillHandler, ITimedSkill
    {
        private readonly IWorldInteractionLock _worldLock;
        private readonly IAudioService _audioService;
        private readonly CardHand _hand;

        // Lazy because the duplicate service reads the skill service, which is built from the
        // handlers - this one included. Only Clean Sweep needs it, and only once it is used.
        private readonly LazyInject<IDuplicateCards> _duplicates;

        [Inject]
        public MuscleMemorySkill(
            IWorldInteractionLock worldLock,
            IAudioService audioService,
            CardHand hand,
            LazyInject<IDuplicateCards> duplicates)
        {
            _worldLock = worldLock;
            _audioService = audioService;
            _hand = hand;
            _duplicates = duplicates;
        }

        public SkillId Id => SkillId.MuscleMemory;

        // Nothing can be thrown while the album or a close-up holds the room, so a cast there would
        // burn the whole window on a room the player cannot reach. Unlike Hand Sort, this skill has
        // no use inside the album.
        public bool CanActivate() => !_worldLock.IsLocked;

        public bool Activate(SkillDefinition definition, int level)
        {
            if (definition != null && definition.FiresInstantly)
                return SweepHand(definition, level);

            _audioService?.Play(AudioSFXKey.SkillMuscleMemory);

            // Always a real cast: the window opens whether or not the player is holding a spare
            // right now, because what it is for is the throws still to come.
            return true;
        }

        public float GetActiveDuration(SkillDefinition definition, int level)
        {
            // Clean Sweep is over the moment it fires; there is no window to keep open.
            if (definition == null || definition.FiresInstantly)
                return 0f;

            return definition.GetValue(level);
        }

        /// <summary>
        /// Level 2's Clean Sweep: up to the level's value of spares in hand go to the box at once.
        /// A hand with no spare in it - or a box with no room - is not a cast, so no cooldown is
        /// spent on nothing.
        /// </summary>
        private bool SweepHand(SkillDefinition definition, int level)
        {
            IDuplicateCards duplicates = _duplicates?.Value;
            if (duplicates == null || _hand == null)
                return false;

            int max = Mathf.Max(1, Mathf.RoundToInt(definition.GetValue(level)));
            if (duplicates.StoreSparesFromHand(_hand, max) <= 0)
                return false;

            _audioService?.Play(AudioSFXKey.SkillMuscleMemory);
            return true;
        }
    }
}
