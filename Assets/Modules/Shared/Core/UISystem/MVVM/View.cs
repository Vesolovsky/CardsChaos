using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using Vesolovsky.Core.UISystem.Animations;
using Vesolovsky.Core.UISystem.Services;
using JetBrains.Annotations;
using RoboRyanTron.QuickButtons;
using UnityEngine;
using UnityEngine.Assertions;
using Zenject;
using System.Threading;
using Vesolovsky.Core.Audio;

namespace Vesolovsky.Core.UISystem
{
    public interface IPopup { }

    /// <summary>
    /// Base class for all views in the UI system, providing common functionality such as view initialization,
    /// showing/hiding animations, and managing nested views.
    /// </summary>
    /// <typeparam name="T">Type of the ViewModel associated with this view.</typeparam>
    [SelectionBase]
    public abstract class View<T> : MonoBehaviour, IView, IInitializable, IDisposable, IViewParent where T : IViewModel
    {
        [SerializeField] private QuickButton findRoot = new QuickButton("FindRoot");
        [SerializeField] private Transform root;
        [SerializeField] private bool stayHidden = false;
        
        protected ISceneViewsService SceneViewsService;
        protected IAudioService AudioService;
        protected T ViewModel;
        
        private IViewAnimation _viewAnimation;
        private IViewParent _parentView;

        private readonly List<IView> _nestedViews = new();

        public bool StayHidden => stayHidden;

        private bool _isShown = false;

        // The open or close animation currently running, so the other direction can take it over
        // instead of racing it. See PlayViewAnimation.
        private CancellationTokenSource _animationCts;

        public bool IsShown => _isShown;
        
        /// <summary>
        /// Ensures the root Transform is assigned, which is crucial for proper view functionality.
        /// </summary>
        protected virtual void Awake()
        {
            Assert.IsNotNull(root,
                $"The 'root' object in the view of type '{GetType().Name}' (GameObject: '{gameObject.name}') is missing. This is required for proper functionality.");
        }

        protected virtual void Start() { }
        protected virtual void OnEnable() { }
        protected virtual void OnDisable() { }
        protected virtual void OnDestroy()
        {
            // destroyCancellationToken has already cancelled whatever was running; this only
            // releases the source that was linked to it.
            _animationCts?.Dispose();
            _animationCts = null;
        }

        [Inject]
        public void Inject(
            T viewModel,
            ISceneViewsService sceneViewsService,
            [InjectOptional(Source = InjectSources.Local)] IViewAnimation viewAnimation,
            [InjectOptional(Source = InjectSources.Parent)] IViewParent parentView,
            IAudioService audioService)
        {
            ViewModel = viewModel;
            SceneViewsService = sceneViewsService;
            _viewAnimation = viewAnimation;
            _parentView = parentView;
            AudioService = audioService;
        }

        public void Initialize()
        {
            _parentView?.RegisterNestedView(this);
        }

        public virtual void Dispose()
        {
            SceneViewsService.UnregisterView(this);
            _parentView?.UnregisterNestedView(this);
        }

        /// <summary>
        /// Initializes the view and its ViewModel using the provided definition data.
        /// </summary>
        /// <param name="viewDefinition">The data required to initialize the view and ViewModel. For default use: <see cref="ViewDefaultDefinitionFactory"/></param>
        public async UniTask Initialize(IViewDefinition viewDefinition)
        {
            await ViewModel.Initialize(viewDefinition.ViewModelInitData);
            InitialViewSetup(viewDefinition.ViewInitData);

            SceneViewsService.RegisterView(this);
        }

        /// <summary>
        /// Sets up the view with initial values from the ViewModel before it is shown.
        /// </summary>
        protected virtual void InitialViewSetup(IViewInitData viewInitData)
        {
            // Custom setup logic for the view, using ViewModel and viewInitData
        }

        public void RegisterNestedView(IView view)
        {
            if (_nestedViews.Contains(view))
            {
                Debug.LogError($"Trying to register nested view of type: '{view.GetType()}' that was already registered before!");
                return;
            }
            _nestedViews.Add(view);
        }

        public void UnregisterNestedView(IView view)
        {
            if (!_nestedViews.Contains(view))
            {
                Debug.LogError($"Trying to unregister nested view of type: '{view.GetType()}' that is not in the nested views list!");
                return;
            }
            _nestedViews.Remove(view);
        }

        public virtual async UniTask Show(CancellationToken ct, bool immediately = false)
        {
            if (_isShown) return;

            // Set before the animation rather than after it. Held until the animation finished, a
            // view shut again mid-open would find itself still marked hidden, Hide would return
            // without doing anything, and the open animation would run on to completion - leaving
            // a panel visible that everything else believes is closed, and that no key can shut
            // because it is already, as far as the state is concerned, shut.
            _isShown = true;

            await PlayViewAnimation(open: true, ct, immediately);
        }

        public virtual async UniTask Hide(CancellationToken ct, bool immediately = false)
        {
            if(_isShown == false) return;

            _isShown = false;

            await PlayViewAnimation(open: false, ct, immediately);
        }

        /// <summary>
        /// Runs one of the two view animations, abandoning whichever one was still running.
        ///
        /// Opening and closing are opposite halves of the same tween, so two of them running at
        /// once fight over the same alpha and the loser wins whenever it happens to finish last.
        /// Cancelling the one in flight leaves the new direction starting from wherever the view
        /// currently is, which is exactly what a panel toggled quickly should do.
        /// </summary>
        private async UniTask PlayViewAnimation(bool open, CancellationToken ct, bool immediately)
        {
            if (_viewAnimation == null)
            {
                if (!immediately)
                {
                    string phase = open ? "open" : "hide";
                    Debug.Log(
                        $"Failed to play view '{GetType().Name}' (GameObject: '{gameObject.name}') {phase} animation because '{nameof(IViewAnimation)}' is not assigned. If that's not intended ensure it is injected and present in the view object.", gameObject);
                }

                return;
            }

            _animationCts?.Cancel();
            _animationCts?.Dispose();
            _animationCts = CancellationTokenSource.CreateLinkedTokenSource(destroyCancellationToken, ct);

            CancellationToken token = _animationCts.Token;

            try
            {
                if (open)
                    await _viewAnimation.Open(token, immediately);
                else
                    await _viewAnimation.Close(token, immediately);
            }
            catch (OperationCanceledException)
            {
                // Either the view is going away or the other direction took over. Both are ordinary
                // and both leave the state already written by the caller above.
            }
        }

        public async UniTask Unload(bool immediately = false)
        {
            await Hide(CancellationToken.None, immediately);
            
            Destroy(gameObject);
        }
        
        #region Editor
        [UsedImplicitly]
        private void FindRoot()
        {
            root = transform.Find("Root");
        }
        #endregion
    }
}
