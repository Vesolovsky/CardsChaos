using System.Collections.Generic;
using UnityEngine;
using Vesolovsky.Core.Audio;
using Zenject;

namespace Vesolovsky.Game.Interactables
{
    /// <summary>
    /// A piece of the room the player can click just for the fun of it - the globe spins, the bell
    /// rings, the cauldron bubbles over. It lights up under the cursor with the same on-top outline
    /// a letter uses and answers the Interact action, but it never enters the hand, never opens a
    /// view and never takes the room: a click plays its reactions and the player carries on.
    ///
    /// What a click does is not written here. Each <see cref="PropReaction"/> on this object or its
    /// children is one effect (a spin, a swing, a puff of particles, a light switched on) and a
    /// click plays every one of them, so a prop is put together in the Inspector rather than coded.
    ///
    /// The collider the cursor hits may sit on this object or on any child. Keep the object NOT
    /// "Batching Static" - static batching swaps every mesh for the scene's combined mesh, which the
    /// outline cannot trace, and the moving parts have to stay movable anyway.
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("CardsChaos/Interactable Prop")]
    public class InteractableProp : MonoBehaviour
    {
        [Tooltip("Seconds after a click before the prop answers another one. Long enough that a " +
                 "frantic double click does not restart an animation halfway through.")]
        [SerializeField] private float cooldown = 0.6f;

        [Tooltip("Played from the prop's position on every click. None for a silent prop, or when " +
                 "a reaction brings its own sound.")]
        [SerializeField] private AudioSFXKey sound = AudioSFXKey.None;

        [Tooltip("Everything a click does, played together. Filled in by the level builder; left " +
                 "empty, every PropReaction on this object and its children is used.")]
        [SerializeField] private PropReaction[] reactions = new PropReaction[0];

        private IAudioService _audio;
        private float _readyAt;

        // The outline traces every mesh of the prop that is drawing right now - a prop is usually a
        // body plus a few moving parts, and an LOD Group leaves only the current level enabled.
        private readonly List<MeshRenderer> _renderers = new List<MeshRenderer>();
        private readonly List<Mesh> _meshes = new List<Mesh>();

        /// <summary>Every renderer of the prop, with <see cref="OutlineMeshes"/> at the same index.</summary>
        public IReadOnlyList<MeshRenderer> OutlineRenderers => _renderers;

        public IReadOnlyList<Mesh> OutlineMeshes => _meshes;

        /// <summary>Whether a click now would do anything, i.e. the cooldown has run out.</summary>
        public bool IsReady => Time.time >= _readyAt;

        [Inject]
        public void Construct([InjectOptional] IAudioService audioService)
        {
            _audio = audioService;
        }

        private void Awake()
        {
            foreach (MeshRenderer meshRenderer in GetComponentsInChildren<MeshRenderer>(includeInactive: true))
            {
                if (!meshRenderer.TryGetComponent(out MeshFilter filter) || filter.sharedMesh == null)
                    continue;

                _renderers.Add(meshRenderer);
                _meshes.Add(filter.sharedMesh);
            }

            if (reactions == null || reactions.Length == 0)
                reactions = GetComponentsInChildren<PropReaction>(includeInactive: true);
        }

        /// <summary>
        /// Plays the prop's reactions and its sound. Ignored while the cooldown from the last click
        /// is still running; returns whether the click was taken.
        /// </summary>
        public bool Interact()
        {
            if (!IsReady)
                return false;

            _readyAt = Time.time + cooldown;

            foreach (PropReaction reaction in reactions)
            {
                if (reaction != null && reaction.isActiveAndEnabled)
                    reaction.Play();
            }

            if (sound != AudioSFXKey.None)
                _audio?.Play(sound, transform.position);

            return true;
        }
    }
}
