using UnityEngine;

namespace Vesolovsky.Game.Interactables
{
    /// <summary>
    /// One thing an <see cref="InteractableProp"/> does when it is clicked. A prop plays all of its
    /// reactions together, so effects are combined by stacking components - a bell is a swing plus a
    /// sound, a cauldron a burst of bubbles plus a glow - instead of one script per prop.
    ///
    /// A reaction should cope with being played again before its last run has finished: the prop's
    /// cooldown keeps that rare, not impossible.
    /// </summary>
    public abstract class PropReaction : MonoBehaviour
    {
        public abstract void Play();
    }
}
