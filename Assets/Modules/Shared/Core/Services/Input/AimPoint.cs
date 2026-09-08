using UnityEngine;
using UnityEngine.InputSystem;

namespace Vesolovsky.Core.Services.Input
{
    /// <summary>
    /// Where in the room the player is pointing.
    ///
    /// On keyboard and mouse that is the cursor, exactly as it always was. On a pad there is no
    /// cursor at all - the player aims the whole camera and picks up whatever they are looking at -
    /// so it is the middle of the screen, where the crosshair is drawn.
    ///
    /// The "Mouse look" option puts a mouse in the pad's position: the pointer is locked away and
    /// the camera turns with the bare mouse, so the aim moves to the middle of the screen too. See
    /// <see cref="MouseLookActive"/> - everything written here about a pad is then true of a mouse
    /// as well, which is why that one flag is enough to switch all of it over.
    ///
    /// Static for the same reason <see cref="ActiveInputScheme"/> is: it is read from both injected
    /// services and plain components, and it owns no state worth a container entry.
    /// </summary>
    public static class AimPoint
    {
        /// <summary>
        /// Whether the camera is turning with the bare mouse right now - the "Mouse look" option,
        /// while the room is the player's and they are actually on a mouse. Set by
        /// <see cref="Vesolovsky.Core.Services.CameraLookController"/>, which is the one thing that
        /// takes the pointer, and cleared the moment it gives it back - so a panel that opens over
        /// the room hands the cursor and everything that reads it straight back.
        ///
        /// Not the setting itself: the setting says how the player wants to play, this says whether
        /// there is a pointer on screen at this moment, and only the second one is a question the
        /// aim can answer from.
        /// </summary>
        public static bool MouseLookActive { get; set; }

        /// <summary>
        /// Whether there is a real pointer behind the aim. False on a pad, and the signal that a
        /// caller's pointer-flavoured reasoning does not apply: nothing can be "under the cursor"
        /// when the player has no cursor to put anywhere.
        /// </summary>
        public static bool HasPointer =>
            !ActiveInputScheme.IsGamepad && !MouseLookActive && Mouse.current != null;

        /// <summary>
        /// The screen position being aimed at. Falls back to the middle of the screen whenever
        /// there is no mouse to read, which is also what a pad wants, so a caller never has to
        /// handle a missing device itself.
        /// </summary>
        public static Vector2 Screen
        {
            get
            {
                if (!HasPointer)
                    return ScreenCentre;

                return Mouse.current.position.ReadValue();
            }
        }

        public static Vector2 ScreenCentre =>
            new Vector2(UnityEngine.Screen.width * 0.5f, UnityEngine.Screen.height * 0.5f);

        /// <summary>
        /// Whether a UI element sits under the pointer and should be given the click instead of the
        /// room. Always false on a pad: the HUD is not clickable there - every skill has its own
        /// button on the controller - and the mouse, wherever it was last left, must not go on
        /// blocking pickups from underneath a HUD button nobody is pointing at. The same holds
        /// under mouse look, where the pointer is locked away and is nowhere at all.
        /// </summary>
        public static bool IsOverUi()
        {
            if (!HasPointer)
                return false;

            UnityEngine.EventSystems.EventSystem eventSystem =
                UnityEngine.EventSystems.EventSystem.current;

            return eventSystem != null && eventSystem.IsPointerOverGameObject();
        }
    }
}
