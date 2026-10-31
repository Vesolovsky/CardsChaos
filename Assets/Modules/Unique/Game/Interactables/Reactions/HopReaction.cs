using PrimeTween;
using UnityEngine;

namespace Vesolovsky.Game.Interactables
{
    /// <summary>
    /// A little cartoon jump: the part squashes, springs up, turns as it goes and lands back on its
    /// spot - the wizard's hat coming alive for a moment. Always lands on the authored pose.
    /// </summary>
    [AddComponentMenu("CardsChaos/Prop Reactions/Hop")]
    public class HopReaction : PropReaction
    {
        [Tooltip("The part that jumps. Its pivot should be at its base, so the squash keeps it on " +
                 "the ground.")]
        [SerializeField] private Transform target;

        [Tooltip("How high it jumps, in metres.")]
        [SerializeField] private float height = 0.25f;

        [Tooltip("How far it turns around its up axis during the jump, in degrees.")]
        [SerializeField] private float twist = 360f;

        [Tooltip("Length of the whole jump, squash to landing, in seconds.")]
        [SerializeField] private float duration = 0.9f;

        private Vector3 _restPosition;
        private Quaternion _restRotation;
        private Vector3 _restScale;
        private bool _captured;
        private Tween _tween;

        public void Configure(Transform part, float jumpHeight, float twistDegrees, float seconds)
        {
            target = part;
            height = jumpHeight;
            twist = twistDegrees;
            duration = seconds;
        }

        private void Awake() => Capture();

        public override void Play()
        {
            if (target == null)
                return;

            Capture();
            _tween.Stop();

            Vector3 position = _restPosition;
            Quaternion rotation = _restRotation;
            Vector3 scale = _restScale;
            float jump = height;
            float turn = twist;

            // The part's own axis that points up in the world at rest - not always its Y, a model
            // straight from Blender keeps Z up below its root - so the twist and the squash follow
            // the part rather than its import settings.
            Vector3 up = target.InverseTransformDirection(Vector3.up);
            int upIndex = Mathf.Abs(up.x) > Mathf.Abs(up.y)
                ? (Mathf.Abs(up.x) > Mathf.Abs(up.z) ? 0 : 2)
                : (Mathf.Abs(up.y) > Mathf.Abs(up.z) ? 1 : 2);
            Vector3 upAxis = Vector3.zero;
            upAxis[upIndex] = Mathf.Sign(up[upIndex]);

            _tween = Tween.Custom(target, 0f, 1f, duration, (part, t) =>
            {
                // 0-0.2 squash, 0.2-0.9 airborne (parabola), 0.9-1 landing squash.
                float lift = 0f;
                float squash = 0f;

                if (t < 0.2f)
                {
                    squash = Mathf.Sin(t / 0.2f * Mathf.PI) * 0.25f;
                }
                else if (t < 0.9f)
                {
                    float a = (t - 0.2f) / 0.7f;
                    lift = 4f * a * (1f - a) * jump;
                    squash = -0.12f * Mathf.Sin(a * Mathf.PI);
                }
                else
                {
                    squash = Mathf.Sin((t - 0.9f) / 0.1f * Mathf.PI) * 0.15f;
                }

                float spin = Mathf.SmoothStep(0f, turn, Mathf.InverseLerp(0.2f, 0.9f, t));
                part.localPosition = position + part.parent.InverseTransformVector(Vector3.up) * lift;
                part.localRotation = rotation * Quaternion.AngleAxis(spin, upAxis);

                Vector3 stretch = Vector3.one * (1f + squash * 0.6f);
                stretch[upIndex] = 1f - squash;
                part.localScale = Vector3.Scale(scale, stretch);
            }, Ease.Linear);
        }

        private void Capture()
        {
            if (_captured || target == null)
                return;

            _restPosition = target.localPosition;
            _restRotation = target.localRotation;
            _restScale = target.localScale;
            _captured = true;
        }

        private void OnDisable()
        {
            _tween.Stop();
            if (!_captured || target == null)
                return;

            target.localPosition = _restPosition;
            target.localRotation = _restRotation;
            target.localScale = _restScale;
        }
    }
}
