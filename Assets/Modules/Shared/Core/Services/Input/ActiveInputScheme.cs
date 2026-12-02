using System;
using UnityEngine;
using UnityEngine.InputSystem;
using Zenject;

namespace Vesolovsky.Core.Services.Input
{
    /// <summary>Which kind of hardware the player is currently playing on.</summary>
    public enum InputScheme
    {
        KeyboardMouse,
        Gamepad,
    }

    /// <summary>
    /// The one place that answers "what is the player holding right now".
    ///
    /// Deliberately static rather than injected, for the same reason <see cref="PointerWarp"/> is:
    /// the answer is read by plain UI components living on prefabs that no container instantiates -
    /// a hover highlight, a button, the cursor overlay - and threading a service through every one
    /// of them would cost far more than it buys. The state itself is owned by exactly one type,
    /// <see cref="InputSchemeDriver"/>, which is bound on the project context; nothing else may
    /// write it.
    ///
    /// The scheme starts as keyboard-and-mouse and only ever leaves it when a gamepad is actually
    /// used, so a machine with a pad plugged in but untouched still behaves exactly as it did
    /// before this existed.
    /// </summary>
    public static class ActiveInputScheme
    {
        private static InputScheme _current = InputScheme.KeyboardMouse;

        /// <summary>Raised after <see cref="Current"/> has already changed.</summary>
        public static event Action<InputScheme> Changed;

        public static InputScheme Current => _current;

        public static bool IsGamepad => _current == InputScheme.Gamepad;

        public static bool IsKeyboardMouse => _current == InputScheme.KeyboardMouse;

        /// <summary>
        /// The pad the player is actually using, or null when they are not on one. Kept here rather
        /// than read off <see cref="Gamepad.current"/> at each call site because "current" in the
        /// input system means "most recently updated", which a second pad - or Steam's XInput
        /// emulation sitting alongside a natively-read DualSense - can quietly take over.
        /// </summary>
        public static Gamepad ActiveGamepad { get; private set; }

        /// <summary>
        /// Whether any button on the pad in use was pushed this frame. For the two screens that
        /// are dismissed by "press anything" - the splash and the credits - where naming a button
        /// would be worse than accepting all of them.
        /// </summary>
        public static bool AnyButtonPressedThisFrame()
        {
            Gamepad pad = ActiveGamepad;
            if (pad == null || !pad.added)
                return false;

            return pad.buttonSouth.wasPressedThisFrame
                   || pad.buttonEast.wasPressedThisFrame
                   || pad.buttonWest.wasPressedThisFrame
                   || pad.buttonNorth.wasPressedThisFrame
                   || pad.leftShoulder.wasPressedThisFrame
                   || pad.rightShoulder.wasPressedThisFrame
                   || pad.leftStickButton.wasPressedThisFrame
                   || pad.rightStickButton.wasPressedThisFrame
                   || pad.startButton.wasPressedThisFrame
                   || pad.selectButton.wasPressedThisFrame
                   || pad.dpad.up.wasPressedThisFrame
                   || pad.dpad.down.wasPressedThisFrame
                   || pad.dpad.left.wasPressedThisFrame
                   || pad.dpad.right.wasPressedThisFrame
                   || pad.leftTrigger.wasPressedThisFrame
                   || pad.rightTrigger.wasPressedThisFrame;
        }

        internal static void Set(InputScheme scheme, Gamepad gamepad)
        {
            ActiveGamepad = scheme == InputScheme.Gamepad ? gamepad : null;

            if (_current == scheme)
                return;

            _current = scheme;
            Changed?.Invoke(scheme);
        }

        /// <summary>
        /// Puts the scheme back to keyboard-and-mouse without raising anything, and drops every
        /// listener. Only for a driver shutting down: static state outlives a play session when the
        /// editor is set to skip the domain reload, so without this the next session would start on
        /// a pad nobody is holding and shout at listeners that no longer exist.
        /// </summary>
        internal static void Reset()
        {
            _current = InputScheme.KeyboardMouse;
            ActiveGamepad = null;
            Changed = null;
        }
    }

    /// <summary>
    /// Watches both kinds of hardware and moves <see cref="ActiveInputScheme"/> to whichever one the
    /// player has just touched.
    ///
    /// Keyboard and mouse are tested first and win ties on purpose. Their activity is edge-shaped -
    /// a key pressed this frame, a button pressed this frame, a stretch of continuous mouse travel -
    /// so a player resting their hand on a pad's stick is never dragged back to the mouse by a
    /// pointer sitting still, while a player who lets go of the pad and reaches for the mouse gets
    /// the switch on the first real movement. Tested the other way round, a held stick would report
    /// activity every frame and the mouse could never take the scheme back.
    ///
    /// Mouse travel is accumulated across consecutive moving frames and thrown away the moment a
    /// frame reports no movement at all, so the trigger means "the hand moved" rather than "the
    /// pointer has drifted a pixel per hour".
    /// </summary>
    public class InputSchemeDriver : IInitializable, ITickable, IDisposable
    {
        /// <summary>Continuous pointer travel, in pixels, that counts as reaching for the mouse.</summary>
        private const float MouseTravelToSwitch = 6f;

        /// <summary>
        /// How far a stick has to be pushed to count as being used. Comfortably above the resting
        /// wander of a worn stick, which is what would otherwise hold the scheme on the pad forever.
        /// </summary>
        private const float StickThreshold = 0.35f;

        private const float TriggerThreshold = 0.35f;

        private const float ScrollThreshold = 0.01f;

        private float _mouseTravel;

        public void Initialize()
        {
            InputSystem.onDeviceChange += OnDeviceChange;
        }

        public void Dispose()
        {
            InputSystem.onDeviceChange -= OnDeviceChange;
            ActiveInputScheme.Reset();
        }

        public void Tick()
        {
            if (ReadKeyboardMouseActivity())
            {
                ActiveInputScheme.Set(InputScheme.KeyboardMouse, null);
                return;
            }

            Gamepad gamepad = FindActiveGamepad();
            if (gamepad != null)
                ActiveInputScheme.Set(InputScheme.Gamepad, gamepad);
        }

        /// <summary>
        /// A pad being unplugged mid-game hands the player straight back to keyboard and mouse -
        /// the glyphs, the cursor and the crosshair all follow the scheme, so there is nothing
        /// else to put right. Only the pad actually in use matters: a second pad disconnecting
        /// while the player holds the first one changes nothing.
        /// </summary>
        private void OnDeviceChange(InputDevice device, InputDeviceChange change)
        {
            if (change != InputDeviceChange.Removed && change != InputDeviceChange.Disconnected)
                return;

            if (device is Gamepad gamepad && ReferenceEquals(gamepad, ActiveInputScheme.ActiveGamepad))
                ActiveInputScheme.Set(InputScheme.KeyboardMouse, null);
        }

        private bool ReadKeyboardMouseActivity()
        {
            Keyboard keyboard = Keyboard.current;
            if (keyboard != null && keyboard.anyKey.wasPressedThisFrame)
                return true;

            Mouse mouse = Mouse.current;
            if (mouse == null)
                return false;

            if (mouse.leftButton.wasPressedThisFrame
                || mouse.rightButton.wasPressedThisFrame
                || mouse.middleButton.wasPressedThisFrame)
                return true;

            if (Mathf.Abs(mouse.scroll.ReadValue().y) > ScrollThreshold)
                return true;

            float travelled = mouse.delta.ReadValue().magnitude;
            if (travelled <= 0f)
            {
                // A still frame breaks the run. Only movement the player made in one go counts.
                _mouseTravel = 0f;
                return false;
            }

            _mouseTravel += travelled;
            if (_mouseTravel < MouseTravelToSwitch)
                return false;

            _mouseTravel = 0f;
            return true;
        }

        /// <summary>
        /// The pad the player is using, or null if none of them is being touched. The one already
        /// in use is asked first, so a player mid-game is never handed to a second pad that has
        /// merely woken up.
        /// </summary>
        private static Gamepad FindActiveGamepad()
        {
            Gamepad active = ActiveInputScheme.ActiveGamepad;
            if (active != null && active.added && IsBeingUsed(active))
                return active;

            var pads = Gamepad.all;
            for (int i = 0; i < pads.Count; i++)
            {
                if (IsBeingUsed(pads[i]))
                    return pads[i];
            }

            return null;
        }

        private static bool IsBeingUsed(Gamepad pad)
        {
            if (pad == null || !pad.added)
                return false;

            if (pad.leftStick.ReadValue().sqrMagnitude > StickThreshold * StickThreshold)
                return true;

            if (pad.rightStick.ReadValue().sqrMagnitude > StickThreshold * StickThreshold)
                return true;

            if (pad.leftTrigger.ReadValue() > TriggerThreshold)
                return true;

            if (pad.rightTrigger.ReadValue() > TriggerThreshold)
                return true;

            // Listed rather than walked with allControls: the walk allocates and touches every
            // axis on the pad, and this runs every frame of the game.
            return pad.buttonSouth.isPressed
                   || pad.buttonEast.isPressed
                   || pad.buttonWest.isPressed
                   || pad.buttonNorth.isPressed
                   || pad.leftShoulder.isPressed
                   || pad.rightShoulder.isPressed
                   || pad.leftStickButton.isPressed
                   || pad.rightStickButton.isPressed
                   || pad.startButton.isPressed
                   || pad.selectButton.isPressed
                   || pad.dpad.up.isPressed
                   || pad.dpad.down.isPressed
                   || pad.dpad.left.isPressed
                   || pad.dpad.right.isPressed;
        }
    }
}
