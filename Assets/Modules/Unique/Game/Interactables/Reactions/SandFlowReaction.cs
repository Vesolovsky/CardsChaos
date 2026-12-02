using PrimeTween;
using UnityEngine;

namespace Vesolovsky.Game.Interactables
{
    /// <summary>
    /// The hourglass's sand. Paired with a half-turn <see cref="SpinReaction"/>: after the glass has
    /// turned over, whichever heap is now on top drains and the one below fills, so every flip
    /// starts the hourglass running again. The two heaps swap roles on each click.
    /// </summary>
    [AddComponentMenu("CardsChaos/Prop Reactions/Sand Flow")]
    public class SandFlowReaction : PropReaction
    {
        [Tooltip("The heap that is at the bottom (full) in the authored pose.")]
        [SerializeField] private Transform heapA;

        [Tooltip("The heap that is at the top (nearly empty) in the authored pose.")]
        [SerializeField] private Transform heapB;

        [Tooltip("Wait before the sand starts to run - the length of the flip.")]
        [SerializeField] private float delay = 0.8f;

        [Tooltip("How long the sand takes to run through, in seconds.")]
        [SerializeField] private float runTime = 12f;

        [Tooltip("Scale of a heap when it has drained, relative to its full size.")]
        [SerializeField] private float emptyScale = 0.12f;

        private Vector3 _fullA;
        private Vector3 _fullB;
        private bool _aIsFull = true;
        private Sequence _sequence;

        public void Configure(Transform authoredBottom, Transform authoredTop, float flipSeconds, float seconds)
        {
            heapA = authoredBottom;
            heapB = authoredTop;
            delay = flipSeconds;
            runTime = seconds;
        }

        private void Awake()
        {
            if (heapA == null || heapB == null)
                return;

            // The authored top heap is drawn small; its full size is the bottom heap's.
            _fullA = heapA.localScale;
            _fullB = heapB.localScale;
            heapB.localScale = _fullB * emptyScale;
        }

        public override void Play()
        {
            if (heapA == null || heapB == null)
                return;

            _sequence.Stop();

            // The heap that was full ends up on top after the flip and drains; the other fills.
            Transform draining = _aIsFull ? heapA : heapB;
            Transform filling = _aIsFull ? heapB : heapA;
            Vector3 drainingFull = _aIsFull ? _fullA : _fullB;
            Vector3 fillingFull = _aIsFull ? _fullB : _fullA;
            _aIsFull = !_aIsFull;

            _sequence = Sequence.Create()
                .ChainDelay(delay)
                .Chain(Tween.Scale(draining, drainingFull * emptyScale, runTime, Ease.Linear))
                .Group(Tween.Scale(filling, fillingFull, runTime, Ease.Linear));
        }

        private void OnDisable() => _sequence.Stop();
    }
}
