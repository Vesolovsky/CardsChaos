using UnityEngine;

namespace Vesolovsky.Game.Utils
{
    /// <summary>
    /// The one place that knows about the player-only blocker layer, and the masks that have to
    /// leave it out.
    ///
    /// Looked up by name rather than written down as a number, the same way <c>Card</c> finds its
    /// held-card layer: a layer index is a project setting nobody edits on purpose, and a hard-coded
    /// 7 quietly becomes the wrong layer the first time somebody reorders the list.
    /// </summary>
    public static class GameLayers
    {
        /// <summary>
        /// Colliders that stop the player walking somewhere and do nothing else at all.
        ///
        /// The room has things the player is meant to walk around rather than over, whose visible
        /// geometry is too low to stop anybody - the camera sweeps at eye height, so a knee-high
        /// mesh is simply stepped over. They carry a second, invisible collider tall enough to meet
        /// that sweep, and it lives on this layer.
        ///
        /// Only the player may ever notice one. Cards do not collide with them - that is the layer
        /// collision matrix, cleared for this whole row - and no pick ray sees them, which is what
        /// <see cref="WorldPick"/> is for. Without that second half an invisible wall would swallow
        /// every click meant for the floor behind it: a card lying past one could not be picked up
        /// and a letter past one could not be read.
        /// </summary>
        public const string PlayerColliderName = "PlayerCollider";

        // Not yet looked up. Distinct from -1, which is the answer "this project has no such layer"
        // and is a perfectly ordinary one to cache.
        private const int Unresolved = -2;

        // Cached because this is read by a ray cast on every frame the player moves the cursor, and
        // NameToLayer is a string lookup. Layers cannot change while the game is running.
        private static int _playerCollider = Unresolved;

        /// <summary>
        /// What a pick ray may hit: everything the engine's default mask covers, less the
        /// player-only blockers.
        /// </summary>
        public static int WorldPick => ExceptPlayerColliders(Physics.DefaultRaycastLayers);

        /// <summary>
        /// Takes the blocker layer back out of a mask - including one authored in the inspector,
        /// where "Everything" is a reasonable thing to tick and would otherwise quietly pull the
        /// blockers in. Returns the mask untouched in a project that has no such layer.
        /// </summary>
        public static int ExceptPlayerColliders(int mask)
        {
            int layer = PlayerCollider;
            return layer >= 0 ? mask & ~(1 << layer) : mask;
        }

        /// <summary>
        /// The blocker layer's index, or -1 where the project has none - which is not a fault. A
        /// scene that has never needed a blocker simply has nothing to leave out, and everything
        /// here goes on behaving exactly as it did before the layer existed.
        /// </summary>
        public static int PlayerCollider
        {
            get
            {
                if (_playerCollider == Unresolved)
                    _playerCollider = LayerMask.NameToLayer(PlayerColliderName);

                return _playerCollider;
            }
        }

        /// <summary>
        /// Looks the layer up again with each run of the game. Statics outlive a play session in
        /// the editor when domain reloading is switched off, so a layer added between two presses
        /// of Play would otherwise still read as missing.
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Forget() => _playerCollider = Unresolved;
    }
}
