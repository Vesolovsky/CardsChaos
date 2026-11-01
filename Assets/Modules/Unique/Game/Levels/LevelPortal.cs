using System;
using Cysharp.Threading.Tasks;
using PrimeTween;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using Vesolovsky.Core.Localization;
using Vesolovsky.Core.Services;
using Vesolovsky.Core.Services.Input;
using Vesolovsky.Core.UISystem.Services;
using Vesolovsky.Game.Services.Save;
using Vesolovsky.Game.Services.Stats;
using Vesolovsky.Game.Utils;
using Zenject;

namespace Vesolovsky.Game.Levels
{
    /// <summary>
    /// A way from one level to another. In level 1 it waits behind the door the letters came
    /// under: once the level is finished and the player has closed the album, the door swings open
    /// on it. In a later level it simply stands open, the way back.
    ///
    /// Walking up to it puts its line over it ("Go back in time"); Interact while aiming at it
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

        [Header("Prompt")]
        [SerializeField] private TMP_Text prompt;

        [Tooltip("Looked up in the string table, so it can be translated.")]
        [SerializeField] private string promptText = "Go back in time";

        [Tooltip("How close (metres, along the floor) the player has to come for the line to show.")]
        [SerializeField] private float promptDistance = 1.4f;

        [SerializeField] private float promptFadeSeconds = 0.35f;

        private const float MaxAimDistance = 6f;

        private ILevelTravel _travel;
        private IEndgameRecord _endgame;
        private ICameraService _camera;
        private IWorldInteractionLock _worldLock;
        private ISceneViewsService _views;
        private InputAction _interact;

        private bool _open;
        private bool _openPending;
        private bool _leaving;
        private float _promptAlpha;
        private Quaternion _doorClosed;

        public void Configure(int level, bool alwaysOpen, Transform doorToOpen, float openAngle,
            GameObject portalRoot, Collider aimCollider, TMP_Text line)
        {
            targetLevel = level;
            openFromStart = alwaysOpen;
            door = doorToOpen;
            doorOpenAngle = openAngle;
            portal = portalRoot;
            portalCollider = aimCollider;
            prompt = line;
        }

        [Inject]
        public void Construct(
            ILevelTravel travel,
            ICameraService cameraService,
            IWorldInteractionLock worldLock,
            IInputActions input,
            [InjectOptional] IEndgameRecord endgame,
            [InjectOptional] ISceneViewsService views)
        {
            _travel = travel;
            _camera = cameraService;
            _worldLock = worldLock;
            _interact = input?.Find(GameInputActions.Interact);
            _endgame = endgame;
            _views = views;
        }

        private void Awake()
        {
            if (door != null)
                _doorClosed = door.localRotation;

            if (portal != null)
                portal.SetActive(false);

            SetPrompt(0f);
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
            bool near = offset.magnitude <= promptDistance && WorldInteractionLock.RoomIsLive && !_worldLock.IsLocked;

            float step = promptFadeSeconds > 0f ? Time.deltaTime / promptFadeSeconds : 1f;
            SetPrompt(Mathf.MoveTowards(_promptAlpha, near ? 1f : 0f, step));
            FacePrompt(camera);

            if (near && _interact != null && _interact.WasPressedThisFrame() && IsAimedAt())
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
            SetPrompt(0f);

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

        private void SetPrompt(float alpha)
        {
            _promptAlpha = alpha;
            if (prompt == null)
                return;

            prompt.gameObject.SetActive(alpha > 0.001f);
            prompt.alpha = alpha;

            if (alpha > 0f)
                prompt.text = LocalizedText.Get(promptText);
        }

        private void FacePrompt(Camera camera)
        {
            if (prompt == null || _promptAlpha <= 0f)
                return;

            Vector3 forward = prompt.transform.position - camera.transform.position;
            forward.y = 0f;
            if (forward.sqrMagnitude > 1e-4f)
                prompt.transform.rotation = Quaternion.LookRotation(forward.normalized, Vector3.up);
        }
    }
}
