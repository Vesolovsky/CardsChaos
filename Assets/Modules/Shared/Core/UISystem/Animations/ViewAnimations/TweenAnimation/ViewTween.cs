using Cysharp.Threading.Tasks;
using PrimeTween;
using System.Threading;
using UnityEngine;

namespace Vesolovsky.Core.UISystem.Animations
{
    public abstract class ViewTween : MonoBehaviour, IViewTween
    {
        // The tween this part currently has running, so opening can put a close out of its misery
        // and the other way round.
        //
        // Cancelling the token is not enough on its own and this is the subtle part: a PrimeTween
        // tween is an IEnumerator, so awaiting it with a cancellation token only ever abandons the
        // await - the tween itself stays registered with PrimeTween and runs on to its end value.
        // A panel shut halfway through opening therefore had its open animation quietly finish
        // behind the close, and whichever wrote last won. Left visible on screen, that is a panel
        // the game believes is closed.
        private Tween _running;

        //TODO: FIX IN THE CORE
        protected virtual void Awake()
        {
            SetToClosedState();
        }

        public async UniTask PlayOpen(CancellationToken ct, bool immediately = false)
        {
            StopRunning();

            if (immediately)
            {
                SetToOpenedState();
                return;
            }

            await OpenAnimation(CancellationTokenSource.CreateLinkedTokenSource(destroyCancellationToken, ct).Token);
        }

        public async UniTask PlayClose(CancellationToken ct, bool immediately = false)
        {
            StopRunning();

            if (immediately)
            {
                SetToClosedState();
                return;
            }

            await CloseAnimation(CancellationTokenSource.CreateLinkedTokenSource(destroyCancellationToken, ct).Token);
        }

        /// <summary>
        /// Runs one tween as this part's animation: remembered so the opposite direction can stop
        /// it, then awaited. Subclasses hand their tween to this rather than awaiting it directly -
        /// see <see cref="_running"/> for what awaiting alone leaves behind.
        /// </summary>
        protected async UniTask Play(Tween tween, CancellationToken ct)
        {
            _running = tween;

            await tween.WithCancellation(ct);
        }

        private void StopRunning()
        {
            if (_running.isAlive)
                _running.Stop();

            _running = default;
        }

        protected abstract UniTask OpenAnimation(CancellationToken ct);
        protected abstract UniTask CloseAnimation(CancellationToken ct);

        protected abstract void SetToOpenedState();
        protected abstract void SetToClosedState();
    }
}
