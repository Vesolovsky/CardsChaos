using System;
using UnityEngine;
using UnityEngine.InputSystem;
using Vesolovsky.Core.Services.Input;
using Vesolovsky.Core.Services.Settings;
using Zenject;

namespace Vesolovsky.Core.Services
{
    [System.Serializable]
    public class CameraLookSettings
    {
        [Tooltip("Degrees turned per pixel of mouse movement while the right button is down.")]
        public float Sensitivity = 0.15f;

        public bool Invert = false;

        [Tooltip("Turn the camera with the bare mouse, no button held - the player's \"Mouse " +
                 "look\" option, mirrored here at runtime. Not to be confused with Free Look " +
                 "below, which is about whether the view tilts at all rather than about what " +
                 "turns it.")]
        public bool MouseLook = false;

        [Header("Gamepad")]
        [Tooltip("Degrees per second the right stick turns the view at its fastest, before the " +
                 "player''s own sensitivity setting scales it down. A stick reports how hard it is " +
                 "held rather than how far a hand moved, so it is measured in speed and the mouse " +
                 "number above cannot stand in for it.")]
        public float GamepadDegreesPerSecond = 260f;

        [Tooltip("How much of the stick''s travel is spent on slow, fine turns. 1 is a straight " +
                 "response; higher bends the curve so the middle of the stick is gentler and the " +
                 "edge is still quick, which is what aiming a crosshair at a card wants.")]
        [Range(1f, 3f)] public float GamepadResponseCurve = 2f;

        [Tooltip("Turn speed as a fraction of the maximum above. Overwritten by the player''s " +
                 "setting at runtime.")]
        [Range(0.1f, 1f)] public float GamepadSensitivity = 0.5f;

        public bool GamepadInvert = false;

        public bool GamepadInvertVertical = false;

        [Header("Look up")]
        [Tooltip("Whether the drag tilts the view as well as turning it. Off is the older " +
                 "behaviour: yaw only, on whatever tilt the shot was posed with in the scene.")]
        public bool FreeLook = true;

        [Tooltip("Vertical sensitivity as a fraction of the horizontal one. Below 1 makes the " +
                 "tilt calmer than the turn, which suits a game played looking down at a floor.")]
        public float VerticalSensitivity = 0.8f;

        [Tooltip("Invert the vertical axis only - the horizontal one has its own toggle above.")]
        public bool InvertVertical = false;

        [Tooltip("How far above the tilt the shot was framed with the player may lift the view, " +
                 "in degrees. This is the peek up from the floor, not a free camera: the scene " +
                 "is posed looking down, so 45 is exactly the horizon and less stops short of it.")]
        [Range(0f, 89f)]
        public float LookUpRange = 30f;

        [Tooltip("How far below the authored tilt the view may be pushed, in degrees. Small on " +
                 "purpose - the floor is already most of the frame, and nothing down there is " +
                 "worth a steeper angle.")]
        [Range(0f, 89f)]
        public float LookDownRange = 15f;
    }

    /// <summary>
    /// Aims the camera while the right mouse button is held - or, with the player's "Mouse look"
    /// option on, with the bare mouse the whole time, the way a pad already turns with its stick.
    /// Both are the same drag underneath: one that begins on a button press, and one that begins
    /// the moment the room is the player's and only ends when something takes it away.
    ///
    /// The heading is always the player's. The tilt is a lease rather than a gift: while
    /// <see cref="CameraLookSettings.FreeLook"/> is on the player may lift the view a set number of
    /// degrees off the tilt the shot was framed with and push it a smaller number back down, and
    /// that window travels with the authored tilt rather than with the horizon. It is a peek up
    /// from the floor - enough to see who is in the room and what is on the walls - not a free
    /// camera. With the option off the authored tilt is captured once and held for the whole game,
    /// which is how the camera turned before looking up was tried.
    ///
    /// Roll is pinned at zero either way - the room is read at a glance off a floor covered in
    /// cards, and a horizon that tips would not help with that.
    ///
    /// The pointer is needed for picking cards, so it is only taken for the length of the drag
    /// and put back exactly where it was let go of. Under mouse look there is no cursor to put
    /// back and the aim moves to the middle of the screen instead - see
    /// <see cref="AimPoint.MouseLookActive"/>, which is how everything else finds that out.
    /// </summary>
    public class CameraLookController : IInitializable, ITickable, IDisposable, ICameraHeading,
        ICameraPoseOverride
    {
        // The steepest the view may ever end up, whatever the ranges are set to. Short of vertical
        // both ways; see ClampPitch.
        private const float MinPitch = -85f;
        private const float MaxPitch = 85f;

        private readonly ICameraService _cameraService;
        private readonly IWorldInteractionLock _worldLock;
        private readonly CameraLookSettings _settings;
        private readonly IGameSettingsService _gameSettings;

        // Optional: the camera rig is expected to work in a scene with no zoom bound at all, and
        // without one every turn is simply at full sensitivity.
        private readonly ICameraZoom _zoom;
        private readonly InputAction _look;

        private float _yaw;
        private float _pitch;
        private bool _dragging;
        private Vector2 _restorePosition;

        // The tilt the scene was framed with, kept aside so turning free look back off puts the
        // shot where it was authored instead of leaving it wherever the player last looked.
        private float _authoredPitch;

        // What the free look option read the last time it was acted on, so the switch can be
        // noticed while the game is running.
        private bool _freeLookApplied;

        // Whether the OS cursor was on before the drag hid it. Restored rather than forced back on,
        // because a game drawing its own cursor (CustomCursor) keeps the OS one off for good, and
        // switching it on even for the frame before that is undone flashes the hardware pointer at
        // the centre of the screen - the very place the lock left it.
        private bool _restoreCursorVisible;

        [Inject]
        public CameraLookController(
            ICameraService cameraService,
            IWorldInteractionLock worldLock,
            CameraLookSettings settings,
            [InjectOptional] ICameraZoom zoom = null,
            [InjectOptional] IGameSettingsService gameSettings = null,
            [InjectOptional] IInputActions input = null)
        {
            _cameraService = cameraService;
            _worldLock = worldLock;
            _settings = settings;
            _zoom = zoom;
            _gameSettings = gameSettings;
            _look = input?.Find(GameInputActions.Look);

            if (_gameSettings == null)
                return;

            ApplySettings(_gameSettings.Current);
            _gameSettings.Applied += ApplySettings;
        }

        public void Dispose()
        {
            if (_gameSettings != null)
                _gameSettings.Applied -= ApplySettings;

            // The room can be left with the pointer still taken, and Cursor.lockState is an OS-level
            // setting that outlives the scene that set it - so a controller that took the pointer
            // has to give it back on the way out or the next scene has no cursor at all.
            //
            // Mouse look is what makes this reachable. It holds the pointer for as long as the room
            // is the player's rather than for the length of a button press, and the way out through
            // the pause menu hands the room back (PauseView.Close) before it loads the menu scene -
            // so the hold is re-taken for the few frames the fade and the load last, and nothing
            // afterwards was ever going to release it. An ordinary right-button drag cannot get
            // here: it ends when the button comes up.
            //
            // A no-op when the pointer was not taken, which is every gamepad session and every
            // drag that ended normally.
            EndDrag(Mouse.current);

            // Unconditional because this one is a static, and the cost of leaving it set is every
            // later screen believing the player has no cursor. Same reasoning as
            // WorldInteractionLock.Dispose.
            AimPoint.MouseLookActive = false;
        }

        public void Initialize()
        {
            Camera camera = _cameraService.MainCamera;
            if (camera == null)
                return;

            // The tilt the shot was framed with in the editor is where every session starts, and
            // with free look off it is the tilt for the whole game.
            Vector3 euler = camera.transform.eulerAngles;

            _authoredPitch = Normalize(euler.x);
            _pitch = _authoredPitch;
            _yaw = euler.y;
            _freeLookApplied = _settings.FreeLook;

            Apply(camera);
        }

        public void Tick()
        {
            Camera camera = _cameraService.MainCamera;

            if (camera == null)
                return;

            Mouse mouse = Mouse.current;

            // The suppression flag counts as held: a room UI that has handed the room back but is
            // still finishing - the skill wheel, between a pick and performing it - must not have the
            // camera re-open a drag and turn on the residue of the flick that picked.
            if (_worldLock.IsLocked || WorldInteractionLock.MouseLookSuppressed)
            {
                if (mouse != null)
                    EndDrag(mouse);

                return;
            }

            // Toggling the option in the inspector mid-play is how it gets judged, so react to the
            // switch itself: turning free look off leaves the view wherever it was last dragged,
            // and the authored tilt has to be put back. Only on the switch, never every frame -
            // the trailer tools pose the camera through SetPose and that pose has to hold.
            if (_freeLookApplied != _settings.FreeLook)
            {
                _freeLookApplied = _settings.FreeLook;

                if (!_freeLookApplied)
                {
                    _pitch = _authoredPitch;
                    Apply(camera);
                }
            }

            if (ActiveInputScheme.IsGamepad)
            {
                // A drag the player left open by putting the mouse down mid-turn would keep the
                // pointer locked away for as long as they stayed on the pad.
                if (mouse != null)
                    EndDrag(mouse);

                TickGamepadLook(camera);
                return;
            }

            if (mouse == null)
                return;

            if (_settings.MouseLook)
            {
                // No button to wait for: the room is the player's, so the camera is too. The drag
                // is simply opened and left open - the early return above closes it again the
                // moment a panel takes the room, which is what hands the cursor back.
                if (!_dragging)
                    BeginDrag(mouse);
            }
            // Only a fresh press starts a drag. Right button also leaves the close-up, and
            // without this the button still being down afterwards would swing the camera round
            // as a parting gift.
            else if (mouse.rightButton.wasPressedThisFrame)
            {
                BeginDrag(mouse);
            }
            else if (_dragging && !mouse.rightButton.isPressed)
            {
                // Also how a drag left open by switching the option off mid-look is closed.
                EndDrag(mouse);
            }

            if (!_dragging)
                return;

            Vector2 delta = mouse.delta.ReadValue();
            if (delta == Vector2.zero)
                return;

            // Slowed in proportion to how far the view is zoomed in: a narrowed view covers less
            // room per degree, so at full sensitivity the same flick of the hand would swing it
            // right past whatever the player leaned in to look at.
            float sensitivity = _settings.Sensitivity * (_zoom?.LookScale ?? 1f);
            _yaw += (_settings.Invert ? -delta.x : delta.x) * sensitivity;

            if (_settings.FreeLook && delta.y != 0f)
            {
                // Unity counts pitch positive downward, so pushing the mouse away has to subtract.
                float step = -delta.y * sensitivity * _settings.VerticalSensitivity;

                _pitch = ClampPitch(_pitch + (_settings.InvertVertical ? -step : step));
            }

            Apply(camera);
        }

        /// <summary>
        /// Turning with the right stick. Nothing is held down and the pointer is never taken away:
        /// on a pad the camera is simply always the player's to move, the way it is in any other
        /// game played with one.
        ///
        /// A stick reports a rate rather than a distance, so the turn is per second and has to be
        /// scaled by the frame time - unlike the mouse path above, where the delta is already the
        /// distance travelled since the last frame. The response curve spends most of the stick's
        /// travel on slow turns, which is what lining a crosshair up on a card needs; the edge of
        /// the stick still whips round.
        /// </summary>
        private void TickGamepadLook(Camera camera)
        {
            if (_look == null)
                return;

            Vector2 stick = _look.ReadValue<Vector2>();
            if (stick == Vector2.zero)
                return;

            float speed = _settings.GamepadDegreesPerSecond
                          * Mathf.Clamp01(_settings.GamepadSensitivity)
                          * (_zoom?.LookScale ?? 1f)
                          * Time.deltaTime;

            float x = Curve(stick.x) * speed;
            _yaw += _settings.GamepadInvert ? -x : x;

            if (_settings.FreeLook && !Mathf.Approximately(stick.y, 0f))
            {
                // Pushing the stick away from the player looks up, so the sign is flipped the same
                // way the mouse path flips it - Unity counts pitch positive downward.
                float step = -Curve(stick.y) * speed;

                _pitch = ClampPitch(_pitch + (_settings.GamepadInvertVertical ? -step : step));
            }

            Apply(camera);
        }

        /// <summary>
        /// Bends the stick's travel so the middle is gentle and the edge is not, keeping the sign.
        /// </summary>
        private float Curve(float value)
        {
            float shaped = Mathf.Pow(Mathf.Abs(value), Mathf.Max(1f, _settings.GamepadResponseCurve));
            return value < 0f ? -shaped : shaped;
        }

        public float Heading => _yaw;

        /// <summary>
        /// Points the camera at a heading and leaves the tilt where it is.
        /// </summary>
        public void SetHeading(float yawDegrees)
        {
            _yaw = yawDegrees;

            Camera camera = _cameraService.MainCamera;
            if (camera != null)
                Apply(camera);
        }

        /// <summary>
        /// Restores where the player was looking when they saved. The tilt is only taken while free
        /// look is on: with it off the authored tilt captured in <see cref="Initialize"/> is the
        /// tilt for the whole game, and a pitch left in a save from a free-look session would
        /// otherwise strand the camera at an angle the player can no longer correct.
        /// </summary>
        public void SetAim(float yawDegrees, float pitchDegrees)
        {
            if (_settings.FreeLook)
                _pitch = ClampPitch(Normalize(pitchDegrees));

            SetHeading(yawDegrees);
        }

        /// <summary>
        /// Takes the tilt as well as the heading, for a tool that has posed the camera itself and
        /// needs this controller to agree with where the camera now is - see
        /// <see cref="ICameraPoseOverride"/>. Unclamped, so a shot framed steeper than the player
        /// is allowed to look holds until the next drag pulls it back into range.
        /// </summary>
        public void SetPose(float yawDegrees, float pitchDegrees)
        {
            _pitch = Normalize(pitchDegrees);
            SetHeading(yawDegrees);
        }

        private void Apply(Camera camera)
        {
            camera.transform.rotation = Quaternion.Euler(_pitch, _yaw, 0f);
        }

        private void ApplySettings(GameSettingsData settings)
        {
            _settings.Sensitivity = settings.MouseSensitivity;
            _settings.Invert = settings.InvertMouseX;
            _settings.InvertVertical = settings.InvertMouseY;
            _settings.MouseLook = settings.MouseLook;
            _settings.GamepadSensitivity = settings.GamepadSensitivity;
            _settings.GamepadInvert = settings.InvertGamepadX;
            _settings.GamepadInvertVertical = settings.InvertGamepadY;
        }

        /// <summary>
        /// Holds the tilt inside the window the authored shot allows around itself. The two ranges
        /// are read fresh every time so they can be dragged in the inspector while the game runs,
        /// and the hard limits are there so a range typed in carelessly cannot tip the view past
        /// vertical, where the horizon would pass overhead and walking would lose its forward.
        /// </summary>
        private float ClampPitch(float pitch)
        {
            float highest = Mathf.Max(_authoredPitch - _settings.LookUpRange, MinPitch);
            float lowest = Mathf.Min(_authoredPitch + _settings.LookDownRange, MaxPitch);

            return Mathf.Clamp(pitch, highest, lowest);
        }

        /// <summary>
        /// Folds a euler angle into -180..180, where a tilt upward reads as a negative number.
        /// Transform eulers come back in 0..360, and clamping one of those against a range written
        /// around eye level would read a camera posed looking slightly up as looking far down.
        /// </summary>
        private static float Normalize(float degrees)
        {
            degrees %= 360f;

            if (degrees > 180f)
                degrees -= 360f;
            else if (degrees < -180f)
                degrees += 360f;

            return degrees;
        }

        private void BeginDrag(Mouse mouse)
        {
            if (_dragging)
                return;

            // Where the pointer goes back to. A drag borrows it from wherever the player was
            // pointing; mouse look never had it pointing anywhere, so it comes back to the middle
            // of the screen - under the crosshair the player has been aiming with.
            _restorePosition = _settings.MouseLook
                ? AimPoint.ScreenCentre
                : mouse.position.ReadValue();

            _restoreCursorVisible = Cursor.visible;
            _dragging = true;

            // Says the aim has moved to the middle of the screen, which is only true of the option -
            // an ordinary right-button drag suspends the aim rather than moving it, and the cursor
            // it was using is handed straight back when the button comes up.
            AimPoint.MouseLookActive = _settings.MouseLook;

            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }

        private void EndDrag(Mouse mouse)
        {
            if (!_dragging)
                return;

            _dragging = false;
            AimPoint.MouseLookActive = false;

            Cursor.lockState = CursorLockMode.None;

            // Put back exactly what was there before, not an unconditional "on" - see the field.
            Cursor.visible = _restoreCursorVisible;

            // No mouse to put back is only reachable from Dispose, where handing the pointer back
            // to the OS is the part that matters and there is nothing left to warp.
            if (mouse == null)
                return;

            // Unlocking drops the pointer in the middle of the screen. Put it back on the card
            // the player was about to click before they decided to look around first.
            mouse.WarpCursorPosition(_restorePosition);

            // The warp only reaches Mouse.position a frame or two later. Saying where it went lets
            // a custom cursor draw there at once instead of drawing the stale reading first and
            // then jumping - see PointerWarp.
            PointerWarp.Announce(_restorePosition);
        }
    }
}
