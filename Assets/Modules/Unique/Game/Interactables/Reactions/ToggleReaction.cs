using UnityEngine;

namespace Vesolovsky.Game.Interactables
{
    /// <summary>
    /// Switches things on and off on every click - the candles blown out and lit again, a lamp,
    /// anything with two states. Objects are activated/deactivated, behaviours (a light, a looping
    /// spin) are enabled/disabled, all flipping together.
    ///
    /// Not saved: the room comes back in its authored state each session.
    /// </summary>
    [AddComponentMenu("CardsChaos/Prop Reactions/Toggle")]
    public class ToggleReaction : PropReaction
    {
        [Tooltip("Objects shown in the 'on' state and hidden in the 'off' state.")]
        [SerializeField] private GameObject[] objects = new GameObject[0];

        [Tooltip("Behaviours (lights, flickers, looping spins) enabled in the 'on' state.")]
        [SerializeField] private Behaviour[] behaviours = new Behaviour[0];

        [Tooltip("The state the room starts in.")]
        [SerializeField] private bool startOn = true;

        private bool _on;

        public bool IsOn => _on;

        public void Configure(GameObject[] toggledObjects, Behaviour[] toggledBehaviours, bool on)
        {
            objects = toggledObjects;
            behaviours = toggledBehaviours;
            startOn = on;
        }

        private void Awake() => Set(startOn);

        public override void Play() => Set(!_on);

        private void Set(bool on)
        {
            _on = on;

            foreach (GameObject toggled in objects)
            {
                if (toggled != null)
                    toggled.SetActive(on);
            }

            foreach (Behaviour toggled in behaviours)
            {
                if (toggled != null)
                    toggled.enabled = on;
            }
        }
    }
}
