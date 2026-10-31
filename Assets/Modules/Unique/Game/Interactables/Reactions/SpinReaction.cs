using PrimeTween;
using UnityEngine;

namespace Vesolovsky.Game.Interactables
{
    /// <summary>
    /// Turns a part around one of its own axes and lets it coast to a stop - the globe given a
    /// push, the orrery's arms sent round, the hourglass flipped over (half a turn).
    ///
    /// Each click turns the part on from wherever it is, so the turns add up rather than snapping
    /// back to the authored pose. A click that arrives mid-turn starts the next turn from the angle
    /// reached so far.
    /// </summary>
    [AddComponentMenu("CardsChaos/Prop Reactions/Spin")]
    public class SpinReaction : PropReaction
    {
        [Tooltip("The part that turns. Its pivot is the point it turns around.")]
        [SerializeField] private Transform target;

        [Tooltip("The axis to turn around, in the part's own space.")]
        [SerializeField] private Vector3 localAxis = Vector3.up;

        [Tooltip("How far one click turns the part, in degrees. 180 flips it, 360 is one full turn; " +
                 "negative turns the other way.")]
        [SerializeField] private float degrees = 360f;

        [Tooltip("How long the turn takes, in seconds.")]
        [SerializeField] private float duration = 1.5f;

        [SerializeField] private Ease ease = Ease.OutCubic;

        [Tooltip("Turn back the other way on every second click, so a part with two rest poses " +
                 "(a book's page) swings between them instead of going all the way round.")]
        [SerializeField] private bool alternate;

        private Tween _tween;
        private bool _reversed;

        public void Configure(Transform part, Vector3 axis, float turnDegrees, float seconds, Ease turnEase,
            bool backAndForth = false)
        {
            target = part;
            localAxis = axis;
            degrees = turnDegrees;
            duration = seconds;
            ease = turnEase;
            alternate = backAndForth;
        }

        public override void Play()
        {
            if (target == null)
                return;

            _tween.Stop();

            Quaternion from = target.localRotation;
            Vector3 axis = localAxis.normalized;
            float turn = _reversed ? -degrees : degrees;

            if (alternate)
                _reversed = !_reversed;

            _tween = Tween.Custom(target, 0f, turn, duration,
                (part, angle) => part.localRotation = from * Quaternion.AngleAxis(angle, axis), ease);
        }

        private void OnDisable() => _tween.Stop();
    }
}
