using Cysharp.Threading.Tasks;
using RoboRyanTron.QuickButtons;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using TNRD;
using UnityEngine;

namespace Vesolovsky.Core.UISystem.Animations
{
    public class ViewTweenAnimation : MonoBehaviour, IViewAnimation
    {
        [SerializeField] private List<SerializableInterface<IViewTween>> openViewAnimationParts;
        [SerializeField] private List<SerializableInterface<IViewTween>> closeViewAnimationParts;

        [SerializeField] private QuickButton OpenButton = new QuickButton("Open", CancellationToken.None, false);
        [SerializeField] private QuickButton CloseButton = new QuickButton("Close", CancellationToken.None, false);

        private bool _isOpening = false;
        private bool _isClosing = false;

        // Both flags are cleared in a finally, and that matters more than it looks: a view shut
        // while it was still opening cancels the open, the await throws, and a flag left standing
        // there would refuse every open the view was ever asked for afterwards - a panel that
        // simply stops appearing, for the rest of the session.
        public async UniTask Open(CancellationToken ct, bool immediately = false)
        {
            if (_isOpening) return;
            _isOpening = true;

            try
            {
                List<UniTask> openTasks = new();

                foreach(var animationPart in  openViewAnimationParts)
                {
                    openTasks.Add(animationPart.Value.PlayOpen(ct, immediately));
                }

                await UniTask.WhenAll(openTasks);
            }
            finally
            {
                _isOpening = false;
            }
        }

        public async UniTask Close(CancellationToken ct, bool immediately = false)
        {
            if (_isClosing) return;
            _isClosing = true;

            try
            {
                List<UniTask> closeTasks = new();

                foreach (var animationPart in closeViewAnimationParts)
                {
                    closeTasks.Add(animationPart.Value.PlayClose(ct, immediately));
                }

                await UniTask.WhenAll(closeTasks);
            }
            finally
            {
                _isClosing = false;
            }
        }
    }
}
