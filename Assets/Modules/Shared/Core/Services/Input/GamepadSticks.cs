using UnityEngine;
using UnityEngine.InputSystem;

namespace Vesolovsky.Core.Services.Input
{
    /// <summary>
    /// Reads the gamepad sticks for the camera, alongside the mouse and keyboard rather than
    /// instead of them.
    ///
    /// On a Steam Deck the official controller configuration hands the sticks to the game as a
    /// real gamepad while the right trackpad stays a mouse, so both arrive at once. Valve's mixed
    /// input check wants exactly that to work: the stick and the mouse each move the camera, and
    /// using one never locks out the other. The camera controllers therefore add the stick on top
    /// of whatever the mouse and keys did this frame.
    ///
    /// With no gamepad connected - or a desktop pad left resting on the desk - both reads are zero.
    /// </summary>
    public static class GamepadSticks
    {
        // On top of the Input System's own stick deadzone: a worn stick that never quite centres
        // must not drift the camera across the room while nobody is touching it.
        private const float Deadzone = 0.2f;

        /// <summary>Left stick, deadzoned and rescaled so the usable range still reaches 1.</summary>
        public static Vector2 Left => Read(Gamepad.current?.leftStick.ReadValue() ?? Vector2.zero);

        /// <summary>Right stick, deadzoned and rescaled so the usable range still reaches 1.</summary>
        public static Vector2 Right => Read(Gamepad.current?.rightStick.ReadValue() ?? Vector2.zero);

        private static Vector2 Read(Vector2 raw)
        {
            float magnitude = raw.magnitude;
            if (magnitude <= Deadzone)
                return Vector2.zero;

            // Radial, so a diagonal is not cut short, and rescaled from the deadzone edge so the
            // first movement past it starts from zero rather than jumping to a fifth of full speed.
            float scaled = Mathf.Clamp01((magnitude - Deadzone) / (1f - Deadzone));
            return raw / magnitude * scaled;
        }
    }
}
