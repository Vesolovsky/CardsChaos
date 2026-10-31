using UnityEngine;

namespace Vesolovsky.Game.Interactables
{
    /// <summary>
    /// Fires particle systems - bubbles out of the cauldron, sparks up the chimney, sparkles off the
    /// spellbook. Each system plays once from the start (set its own emission to a burst, not a
    /// rate); a click mid-burst simply adds another burst.
    /// </summary>
    [AddComponentMenu("CardsChaos/Prop Reactions/Particle Burst")]
    public class ParticleBurstReaction : PropReaction
    {
        [Tooltip("The systems to fire. Each should be a one-shot burst that is not playing on awake.")]
        [SerializeField] private ParticleSystem[] systems = new ParticleSystem[0];

        public void Configure(params ParticleSystem[] bursts) => systems = bursts;

        public override void Play()
        {
            foreach (ParticleSystem system in systems)
            {
                if (system != null)
                    system.Play(withChildren: true);
            }
        }
    }
}
