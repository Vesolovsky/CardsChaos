using System;
using UnityEngine.EventSystems;
using Zenject;

namespace Vesolovsky.Core.Services.Input
{
    /// <summary>
    /// Drops the menu selection the moment the player goes back to keyboard and mouse.
    ///
    /// The gamepad's focus is drawn - it lights a button the way a hover does - so it has to be let
    /// go of when it stops meaning anything. A player who leaves the pad focused on Resume and then
    /// reaches for the mouse would otherwise be looking at a lit button the cursor is nowhere near,
    /// and nothing would ever put it out: the event system only deselects when something else is
    /// selected instead.
    ///
    /// Driven off the scheme change rather than polled, so on keyboard and mouse this costs nothing
    /// and, in particular, never fights the selection Unity sets on an ordinary mouse click. That
    /// click still selects, exactly as it always did; it simply lights nothing, because the
    /// highlights only answer a focus taken while the player is on a pad.
    /// </summary>
    public class UiSelectionGuard : IInitializable, IDisposable
    {
        public void Initialize()
        {
            ActiveInputScheme.Changed += OnSchemeChanged;
        }

        public void Dispose()
        {
            ActiveInputScheme.Changed -= OnSchemeChanged;
        }

        private static void OnSchemeChanged(InputScheme scheme)
        {
            if (scheme != InputScheme.KeyboardMouse)
                return;

            EventSystem eventSystem = EventSystem.current;
            if (eventSystem == null || eventSystem.currentSelectedGameObject == null)
                return;

            eventSystem.SetSelectedGameObject(null);
        }
    }
}
