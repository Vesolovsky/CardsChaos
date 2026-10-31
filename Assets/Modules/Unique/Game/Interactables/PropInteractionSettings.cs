using System;
using UnityEngine;

namespace Vesolovsky.Game.Interactables
{
    /// <summary>The clickable props' shared look, set once on the <see cref="InteractablesInstaller"/>.</summary>
    [Serializable]
    public class PropInteractionSettings
    {
        [Tooltip("Colour of the hover outline around a clickable prop.")]
        public Color HoverColor = new Color(1f, 0.92f, 0.7f, 1f);

        [Tooltip("Width of the hover outline, in world units. Props are furniture-sized, so this " +
                 "sits above the letters' width.")]
        public float HoverWidth = 0.012f;
    }
}
