using PrimeTween;
using UnityEngine;

namespace Vesolovsky.Game.Interactables
{
    /// <summary>
    /// Knocks a part so it rocks around an axis and settles back where it was - a bell swinging on
    /// its beam, a flask wobbling on the shelf, the telescope nodding on its mount. A damped sine:
    /// the first swing is <see cref="amplitude"/> degrees and each one after it is smaller.
    ///
    /// Always settles on the authored pose, so however often it is clicked the part never drifts.
    /// </summary>
    [AddComponentMenu("CardsChaos/Prop Reactions/Swing")]
    public class SwingReaction : PropReaction
    {
        [Tooltip("The part that rocks. Its pivot is the point it hangs or stands on.")]
        [SerializeField] private Transform target;

        [Tooltip("The axis it rocks around, in the part's parent space.")]
        [SerializeField] private Vector3 localAxis = Vector3.right;

        [Tooltip("Size of the first swing, in degrees.")]
        [SerializeField] private float amplitude = 20f;

        [Tooltip("Swings per second.")]
        [SerializeField] private float frequency = 1.6f;

        [Tooltip("How long until it is still again, in seconds.")]
        [SerializeField] private float duration = 2.5f;

        private Quaternion _rest;
        private bool _captured;
        private Tween _tween;

        public void Configure(Transform part, Vector3 axis, float degrees, float swingsPerSecond, float seconds)
        {
            target = part;
            localAxis = axis;
            amplitude = degrees;
            frequency = swingsPerSecond;
            duration = seconds;
        }

        private void Awake() => Capture();

        public override void Play()
        {
            if (target == null)
                return;

            Capture();
            _tween.Stop();

            Vector3 axis = localAxis.normalized;
            Quaternion rest = _rest;
            float twoPiF = 2f * Mathf.PI * frequency;
            float amp = amplitude;
            float length = duration;

            _tween = Tween.Custom(target, 0f, length, length, (part, t) =>
            {
                // Linear fade on top of the sine, so it reaches exactly zero at the end.
                float decay = 1f - t / length;
                float angle = amp * Mathf.Sin(twoPiF * t) * decay * decay;
                part.localRotation = Quaternion.AngleAxis(angle, axis) * rest;
            }, Ease.Linear);
        }

        private void Capture()
        {
            if (_captured || target == null)
                return;

            _rest = target.localRotation;
            _captured = true;
        }

        private void OnDisable()
        {
            _tween.Stop();
            if (_captured && target != null)
                target.localRotation = _rest;
        }
    }
}
