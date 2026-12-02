using System.Collections.Generic;
using UnityEngine;

namespace Vesolovsky.Core.Services.Input
{
    /// <summary>
    /// Which screen currently owns the pad's focus outright.
    ///
    /// <see cref="GamepadUiNavigator"/> works out what is in front by looking at how things are
    /// drawn - the canvas order, then the hierarchy - which is the right answer for the ordinary
    /// case of one screen sitting over another. A popup is not that case. It is modal: while it is
    /// up, the screen behind it is not merely further back, it is not there at all, and answering
    /// "which of these is in front" by measuring is answering a question that already has an author.
    /// A popup that shares a canvas and a sorting order with the screen that opened it measures as
    /// a tie, and a tie leaves the selection sitting on a control the player can no longer see.
    ///
    /// So a modal simply says so. While one is up, nothing outside it may hold the focus, and when
    /// the modal has nothing of its own to focus - a rebind prompt, which is a line of text and no
    /// buttons - the focus is dropped rather than handed back to whatever is behind.
    ///
    /// A stack rather than a single field, because a popup can open over a popup: the settings
    /// screen's rebind prompt gives way to a conflict popup and then returns. Static for the same
    /// reason <see cref="ActiveInputScheme"/> is: the views that claim it are prefab components
    /// that no container instantiates.
    /// </summary>
    public static class GamepadModalFocus
    {
        private static readonly List<Transform> Claims = new List<Transform>();

        /// <summary>The modal in front, or null when the player is not inside one.</summary>
        public static Transform Current
        {
            get
            {
                // Walked from the top, dropping anything that has been destroyed on the way. A view
                // that is torn down without unloading - a scene change, a container disposing its
                // views - would otherwise leave a claim behind that nothing can ever release, and
                // the symptom of that is a menu where nothing at all can be selected.
                for (int i = Claims.Count - 1; i >= 0; i--)
                {
                    if (Claims[i] != null)
                        return Claims[i];

                    Claims.RemoveAt(i);
                }

                return null;
            }
        }

        public static bool IsActive => Current != null;

        public static void Claim(Transform root)
        {
            if (root == null || Claims.Contains(root))
                return;

            Claims.Add(root);
        }

        /// <summary>
        /// Gives the focus back. Safe to call for something that never claimed it, so a view is
        /// free to release on both an explicit close and its own teardown.
        /// </summary>
        public static void Release(Transform root)
        {
            if (root == null)
                return;

            Claims.Remove(root);
        }

        /// <summary>
        /// Whether a control is allowed to hold the focus right now: always, unless a modal is up,
        /// in which case only the controls inside it are.
        /// </summary>
        public static bool Allows(Transform candidate)
        {
            Transform modal = Current;
            if (modal == null)
                return true;

            if (candidate == null)
                return false;

            return candidate.IsChildOf(modal);
        }
    }
}
