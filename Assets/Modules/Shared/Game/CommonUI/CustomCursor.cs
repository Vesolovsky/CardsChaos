using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using Vesolovsky.Core.Services;
using Vesolovsky.Core.Services.Input;

namespace Vesolovsky.Game.CommonUI
{
    /// <summary>
    /// Custom cursor drawn as a UI overlay that follows the mouse. We hide the OS cursor and move a
    /// RawImage to the pointer every frame instead of using Cursor.SetCursor: Unity's software cursor
    /// (ForceSoftware) can freeze / stop tracking the mouse depending on the render pipeline, and the
    /// hardware cursor is capped at ~32px and blurry. This overlay always follows the mouse, renders
    /// crisply, and can be any size. Put this on a persistent object (ProjectContext) and assign the
    /// texture; it survives scene loads because ProjectContext does.
    /// </summary>
    public class CustomCursor : MonoBehaviour
    {
        [SerializeField] private Texture2D cursorTexture;

        [Tooltip("On-screen cursor height in pixels; width scales to keep aspect ratio. Lower = smaller.")]
        [SerializeField] private float height = 32f;

        [Tooltip("Click point in texture pixels, measured from the top-left. For an arrow this is the tip.")]
        [SerializeField] private Vector2 hotspot = new Vector2(4, 3);

        [Header("Crosshair")]
        [Tooltip("The dot drawn in the middle of the screen while the player is on a pad, or on a " +
                 "mouse with the \"Mouse look\" option on. There is no cursor to move in either " +
                 "case, so the whole camera is the aim and this marks where it points. Left empty, " +
                 "they simply get no crosshair.")]
        [SerializeField] private Texture2D crosshairTexture;

        [Tooltip("On-screen crosshair height in pixels; width scales to keep aspect ratio.")]
        [SerializeField] private float crosshairHeight = 24f;

        [Tooltip("Logs each warp and how many frames Mouse.position took to agree with it. For " +
                 "diagnosing a cursor that still jumps; leave off otherwise.")]
        [SerializeField] private bool logWarpSettling;

        // How close the live reading has to get to the warp target to count as having caught up.
        // A couple of pixels, because the OS lands the pointer on a whole pixel and the position
        // asked for came from a float reading.
        private const float WarpSettleTolerance = 2f;

        // How long to keep drawing at a warp target that the live reading never agrees with. Only
        // a safety valve - the settle normally happens within a frame or two - but without it a
        // warp that the platform quietly refused would freeze the cursor in place for good.
        private const float WarpSettleTimeoutSeconds = 0.25f;

        private Canvas _canvas;
        private RectTransform _cursorRect;
        private RawImage _cursorImage;
        private RectTransform _crosshairRect;
        private RawImage _crosshairImage;
        private bool _hasFocus = true;

        /// <summary>
        /// Draws the pointer even while the player is on a pad. The album asks for this: there the
        /// cursor is still the thing being moved, it simply jumps between the slots rather than
        /// being carried. Everywhere else a pad shows the crosshair instead.
        /// </summary>
        public static bool ShowPointerOnGamepad { get; set; }

        /// <summary>
        /// Where to draw the pointer instead of reading the mouse. Set by a screen that moves the
        /// pointer itself - the album, which carries it from one card slot to the next rather than
        /// letting it wander. Null hands the pointer back to the mouse.
        /// </summary>
        public static Vector2? PointerOverridePosition { get; set; }

        // Where the pointer has been sent but Mouse.position does not yet say so. Null whenever the
        // live reading can simply be believed, which is almost always.
        private Vector2? _warpTarget;
        private float _warpAge;
        private int _warpFrames;

        private void Start()
        {
            if (cursorTexture == null)
            {
                Debug.LogWarning($"{nameof(CustomCursor)}: no cursor texture assigned; keeping the OS cursor.", this);
                return;
            }

            Cursor.visible = false;
            BuildCursor();
        }


        private void OnEnable() => PointerWarp.Warped += OnPointerWarped;

        private void OnDisable() => PointerWarp.Warped -= OnPointerWarped;

        private void OnDestroy()
        {
            Cursor.visible = true;
        }

        /// <summary>
        /// Something has sent the pointer somewhere - the camera drag putting it back where the
        /// player left it. Draw there from the next frame rather than waiting for the input system,
        /// which is a frame or two behind and until then still reports where the pointer used to be.
        /// </summary>
        private void OnPointerWarped(Vector2 position)
        {
            _warpTarget = position;
            _warpAge = 0f;
            _warpFrames = 0;
        }

        private void OnApplicationFocus(bool hasFocus)
        {
            _hasFocus = hasFocus;
        }

        private void LateUpdate()
        {
            if (_canvas == null)
                return;

            if (!_hasFocus)
            {
                if (_canvas.enabled)
                    _canvas.enabled = false;

                return;
            }

            // Other systems flip the OS cursor back on (e.g. CameraLookController.EndDrag restores
            // it); re-hide it every frame so ours stays the only cursor.
            Cursor.visible = false;

            Mouse mouse = Mouse.current;
            bool onGamepad = ActiveInputScheme.IsGamepad;

            // While a camera-look drag locks the pointer (CameraLookController) there is no real
            // pointer position to draw at - the OS has taken it away and the reading left behind
            // means nothing. The crosshair is a different matter: it is pinned to the middle of
            // the screen and needs no pointer at all, which is the whole point of it under mouse
            // look, where the lock is not a passing drag but how the game is being played.
            bool pointerUsable = Cursor.lockState == CursorLockMode.None;

            // The pointer belongs to the mouse, except where a screen has asked for it anyway -
            // the album, where a pad still moves a cursor, it just jumps between slots.
            bool showPointer = pointerUsable
                               && (mouse != null || PointerOverridePosition.HasValue)
                               && (!onGamepad || ShowPointerOnGamepad);

            // The crosshair is where a player with no cursor aims - a pad, or a mouse turning the
            // camera by itself - so it is on screen exactly while the room is the thing being aimed
            // at: not in the menu, which has no room, and not behind an open panel. It also stands
            // down wherever the pointer is being drawn instead.
            bool showCrosshair = (onGamepad || AimPoint.MouseLookActive)
                                 && !showPointer
                                 && _crosshairRect != null
                                 && WorldInteractionLock.RoomIsLive;

            if (showPointer)
            {
                _cursorRect.position = PointerOverridePosition.HasValue
                    ? PointerOverridePosition.Value
                    : ResolvePosition(mouse);
            }

            if (_cursorImage != null && _cursorImage.enabled != showPointer)
                _cursorImage.enabled = showPointer;

            if (_crosshairImage != null && _crosshairImage.enabled != showCrosshair)
                _crosshairImage.enabled = showCrosshair;

            bool anything = showPointer || showCrosshair;

            // Enabled only after the rects have been moved. The other order is what produced the
            // flicker: the canvas would light up and draw one frame at wherever it still sat.
            if (_canvas.enabled != anything)
                _canvas.enabled = anything;
        }

        /// <summary>
        /// Where to draw this frame: the live reading, unless the pointer has just been warped and
        /// that reading has not caught up.
        ///
        /// <see cref="Vesolovsky.Core.Services.CameraLookController"/> ends a camera drag by warping
        /// the pointer back to where the drag began. Mouse.position keeps reporting the old reading
        /// for a frame or two afterwards, and drawing that is the jump: the cursor appears wherever
        /// the pointer had drifted to under the lock, then snaps into place when the warp lands.
        ///
        /// Rather than guess when the reading is trustworthy - which is what an earlier attempt got
        /// wrong, because what the control reports under a lock is not the fixed value it looked
        /// like - the warp says where it went, and this simply draws there until the two agree.
        /// </summary>
        private Vector2 ResolvePosition(Mouse mouse)
        {
            Vector2 live = mouse.position.ReadValue();

            if (!_warpTarget.HasValue)
                return live;

            Vector2 target = _warpTarget.Value;
            _warpAge += Time.unscaledDeltaTime;
            _warpFrames++;

            bool settled = (live - target).sqrMagnitude <= WarpSettleTolerance * WarpSettleTolerance;
            bool gaveUp = _warpAge >= WarpSettleTimeoutSeconds;

            if (settled || gaveUp)
            {
                if (logWarpSettling)
                {
                    Debug.Log(
                        $"{nameof(CustomCursor)}: warp to {target} " +
                        $"{(settled ? "settled" : "TIMED OUT")} after {_warpFrames} frame(s), " +
                        $"{_warpAge * 1000f:F0} ms; live reads {live}.");
                }

                _warpTarget = null;
                return live;
            }

            // Still stale - draw where the pointer is going, not where it has been.
            return target;
        }

        private void BuildCursor()
        {
            if (cursorTexture == null)
                return;

            var canvasGo = new GameObject("CustomCursorCanvas");
            canvasGo.transform.SetParent(transform, false);

            _canvas = canvasGo.AddComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.sortingOrder = short.MaxValue; // draw above every other UI
            // Deliberately no GraphicRaycaster: the cursor must never intercept clicks.

            var imageGo = new GameObject("CursorImage");
            imageGo.transform.SetParent(canvasGo.transform, false);

            _cursorImage = imageGo.AddComponent<RawImage>();
            _cursorImage.texture = cursorTexture;
            _cursorImage.raycastTarget = false;

            _cursorRect = _cursorImage.rectTransform;

            float aspect = (float)cursorTexture.width / cursorTexture.height;
            _cursorRect.sizeDelta = new Vector2(height * aspect, height);

            // Pivot at the hotspot so the tip sits exactly on the mouse point. The hotspot uses a
            // top-left origin while RectTransform pivots are bottom-left, so the Y is flipped.
            _cursorRect.pivot = new Vector2(
                hotspot.x / cursorTexture.width,
                1f - hotspot.y / cursorTexture.height);

            BuildCrosshair(canvasGo.transform);
        }

        /// <summary>
        /// The pad's aim marker: pinned to the middle of the screen and never moved, because on a
        /// pad the middle of the screen is the aim - the player turns the whole camera to point at
        /// a card rather than carrying a cursor to it.
        /// </summary>
        private void BuildCrosshair(Transform parent)
        {
            if (crosshairTexture == null)
                return;

            var crosshairGo = new GameObject("CrosshairImage");
            crosshairGo.transform.SetParent(parent, false);

            _crosshairImage = crosshairGo.AddComponent<RawImage>();
            _crosshairImage.texture = crosshairTexture;
            _crosshairImage.raycastTarget = false;
            _crosshairImage.enabled = false;

            _crosshairRect = _crosshairImage.rectTransform;

            float aspect = (float)crosshairTexture.width / crosshairTexture.height;
            _crosshairRect.sizeDelta = new Vector2(crosshairHeight * aspect, crosshairHeight);

            // Anchored to the middle of the screen with its own middle, so it stays centred at any
            // resolution without anything having to move it per frame.
            _crosshairRect.anchorMin = new Vector2(0.5f, 0.5f);
            _crosshairRect.anchorMax = new Vector2(0.5f, 0.5f);
            _crosshairRect.pivot = new Vector2(0.5f, 0.5f);
            _crosshairRect.anchoredPosition = Vector2.zero;
        }
    }
}
