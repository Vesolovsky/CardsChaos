using UnityEngine;

namespace Vesolovsky.Core.Services.Input
{
    /// <summary>
    /// Marks a branch of the UI as none of the gamepad's business.
    ///
    /// It exists for the HUD. On a pad the HUD is a read-out rather than a menu - every skill on it
    /// already has its own button on the controller, and there is no cursor to click one with - but
    /// its buttons are perfectly ordinary interactable buttons, so anything hunting for something to
    /// select would find them, light one up, and leave it lit behind whatever panel is open.
    ///
    /// Added from code by the thing that wants to be left out, so no prefab has to carry it.
    /// </summary>
    [AddComponentMenu("")]
    public class GamepadFocusIgnore : MonoBehaviour
    {
    }
}
