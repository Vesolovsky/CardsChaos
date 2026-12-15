using System;
using Cysharp.Threading.Tasks;
using PrimeTween;
using UnityEngine;
using UnityEngine.InputSystem;
using Vesolovsky.Core.Services;
using Vesolovsky.Core.Services.Input;
using Vesolovsky.Core.UISystem.Services;
using Vesolovsky.Game.Services.Hud;
using Vesolovsky.Game.Services.Save;
using Vesolovsky.Game.Services.Stats;
using Vesolovsky.Game.Utils;
using Vesolovsky.Game.Views.GameplayHud;
using Zenject;

namespace Vesolovsky.Game.Levels
{
    /// <summary>
    /// A way from one level to another. In level 1 it waits behind the door the letters came
    /// under: once the level is finished and the player has closed the album, the door swings open
    /// on it. In a later level it simply stands open, the way back.
    ///
    /// Looking at it from close by brings up the HUD hint ("Press E to go back in time" on the way
    /// to the next level, "... back to the future" on the way back); Interact while aiming at it
    /// starts the trip (see <see cref="ILevelTravel"/>), which saves the room, covers the screen
    /// and opens the other level's room.
    /// </summary>
    [AddComponentMenu("CardsChaos/Level Portal")]
    public class LevelPortal : MonoBehaviour
    {
        [Tooltip("The level this portal leads to.")]
        [SerializeField] private int targetLevel = GameLevels.Second;

        [Tooltip("Open from the start rather than once this level has been finished - the way back " +
                 "from a later level.")]
        [SerializeField] private bool openFromStart;

        [Header("Door")]
        [Tooltip("Optional. Swung open around its own pivot (the hinge) when the portal opens.")]
        [SerializeField] private Transform door;

        [Tooltip("Degrees around Y the door turns to open.")]
        [SerializeField] private float doorOpenAngle = -100f;

        [SerializeField] private float doorOpenSeconds = 1.6f;

        [Header("Portal")]
        [Tooltip("The portal itself - surface, particles, light. Hidden until the portal opens.")]
        [SerializeField] private GameObject portal;

        [Tooltip("What the player aims at to go through.")]
        [SerializeField] private Collider portalCollider;

        [SerializeField] private float portalAppearSeconds = 1.2f;

        [Header("Hint")]
        [Tooltip("How close (metres, along the floor) the player has to be for the hint to come up " +
                 "when they look at the portal.")]
        [SerializeField] private float promptDistance = 1.8f;

        [Tooltip("While the player keeps looking, the hint is raised again this often (seconds).")]
        [SerializeField] private float hintRepeatSeconds = 3f;

        private const float MaxAimDistance = 6f;

        private ILevelTravel _travel;
        private IEndgameRecord _endgame;
        private ICameraService _camera;
        private IWorldInteractionLock _worldLock;
        private ISceneViewsService _views;
        private IHudHints _hints;
        private InputAction _interact;

        private bool _open;
        private bool _openPending;
        private bool _leaving;
        private bool _wasAimed;
        private float _nextHintAt;
        private Quaternion _doorClosed;
        private HintId _hint = HintId.EnterPortal;

        public void Configure(int level, bool alwaysOpen, Transform doorToOpen, float openAngle,
            GameObject portalRoot, Collider aimCollider)
        {
            targetLevel = level;
            openFromStart = alwaysOpen;
            door = doorToOpen;
            doorOpenAngle = openAngle;
            portal = portalRoot;
            portalCollider = aimCollider;
            _hint = HintFor(targetLevel);
        }

        // The next level is the past, so the way back from it leads to the future. A scene that
        // is not a level's room (0) keeps the forward wording.
        private HintId HintFor(int level) =>
            GameLevels.OfScene(gameObject.scene.name) > level ? HintId.EnterPortalToFuture : HintId.EnterPortal;

        [Inject]
        public void Construct(
            ILevelTravel travel,
            ICameraService cameraService,
            IWorldInteractionLock worldLock,
            IInputActions input,
            [InjectOptional] IEndgameRecord endgame,
            [InjectOptional] ISceneViewsService views,
            [InjectOptional] IHudHints hints)
        {
            _hints = hints;
            _travel = travel;
            _camera = cameraService;
            _worldLock = worldLock;
            _interact = input?.Find(GameInputActions.Interact);
            _endgame = endgame;
            _views = views;
        }

        private void Awake()
        {
            _hint = HintFor(targetLevel);

            if (door != null)
                _doorClosed = door.localRotation;

            if (portal != null)
                portal.SetActive(false);
        }

        private void Start()
        {
            if (openFromStart || (_endgame != null && _endgame.IsRecorded))
            {
                Open(immediately: true);
                return;
            }

            if (_endgame != null)
                _endgame.Recorded += OnLevelFinished;
        }

        private void OnDestroy()
        {
            if (_endgame != null)
                _endgame.Recorded -= OnLevelFinished;
        }

        // The final card has just been filed. The album is up over the room and the finale is
        // playing; the door waits until the player has closed it and is back in the room to see.
        private void OnLevelFinished(EndgameSummary _) => _openPending = true;

        private void Update()
        {
            if (!_open)
            {
                if (_openPending && WorldInteractionLock.RoomIsLive && !_worldLock.IsLocked)
                    Open(immediately: false);

                return;
            }

            Camera camera = _camera?.MainCamera;
            if (camera == null || _leaving)
                return;

            Vector3 offset = transform.position - camera.transform.position;
            offset.y = 0f;
            bool near = offset.magnitude <= promptDistance * transform.lossyScale.x
                        && WorldInteractionLock.RoomIsLive && !_worldLock.IsLocked;
            bool aimed = near && IsAimedAt();

            // The hint comes up the moment the player looks at the portal, and again every few
            // seconds while they keep looking, so it is there whenever they are deciding.
            if (aimed && (!_wasAimed || Time.time >= _nextHintAt))
            {
                _hints?.Raise(_hint);
                _nextHintAt = Time.time + hintRepeatSeconds;
            }

            _wasAimed = aimed;

            if (aimed && _interact != null && _interact.WasPressedThisFrame())
                Leave().Forget();
        }

        private void Open(bool immediately)
        {
            _open = true;
            _openPending = false;

            if (door != null)
            {
                Quaternion target = _doorClosed * Quaternion.Euler(0f, doorOpenAngle, 0f);
                if (immediately || doorOpenSeconds <= 0f)
                    door.localRotation = target;
                else
                    Tween.LocalRotation(door, target, doorOpenSeconds, Ease.InOutCubic);
            }

            if (portal == null)
                return;

            portal.SetActive(true);
            if (immediately || portalAppearSeconds <= 0f)
                return;

            Vector3 scale = portal.transform.localScale;
            portal.transform.localScale = Vector3.Scale(scale, new Vector3(0.05f, 0.05f, 1f));
            Tween.Scale(portal.transform, scale, portalAppearSeconds, Ease.OutBack,
                startDelay: door != null ? doorOpenSeconds * 0.5f : 0f);
        }

        private bool IsAimedAt()
        {
            if (portalCollider == null)
                return true;

            Ray ray = _camera.SceenPointToRay(AimPoint.Screen);
            if (!Physics.Raycast(ray, out RaycastHit hit, MaxAimDistance, GameLayers.WorldPick,
                    QueryTriggerInteraction.Collide))
                return false;

            return hit.collider == portalCollider;
        }

        private async UniTaskVoid Leave()
        {
            if (_leaving || _travel == null || _travel.IsTravelling)
                return;

            _leaving = true;

            // Nothing else in the room answers while the trip is getting under way.
            IDisposable hold = _worldLock.Acquire(this);
            bool left = false;

            try
            {
                left = await _travel.TravelAsync(targetLevel, HideHud);
            }
            catch (Exception exception)
            {
                Debug.LogException(exception, this);
            }
            finally
            {
                // Only reached with this room still here when the trip never left it.
                if (!left && this != null)
                {
                    hold.Dispose();
                    _leaving = false;
                }
            }
        }

        private UniTask HideHud() => _views != null ? _views.HideScene() : UniTask.CompletedTask;
    }
}
