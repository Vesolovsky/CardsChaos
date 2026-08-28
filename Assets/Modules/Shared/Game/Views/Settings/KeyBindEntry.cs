using System;
using UnityEngine;
using Vesolovsky.Core.UISystem.UIComponents;

namespace Vesolovsky.Game.Views
{
    /// <summary>
    /// Connects one authored KeyBind row to an Input System action. Rows stay static in the prefab;
    /// only their displayed draft binding changes at runtime.
    /// </summary>
    public class KeyBindEntry : MonoBehaviour
    {
        [Tooltip("Exact Input System action name, e.g. Sprint or ToggleAlbum.")]
        [SerializeField] private string actionName;
        [SerializeField] private VButton rebindButton;
        [SerializeField] private VButton resetButton;
        [SerializeField] private VText actionLabel;
        [SerializeField] private VText currentBindingText;

        public string ActionName => actionName;

        /// <summary>
        /// Where the pad's focus belongs for this row. A rebind prompt has no button of its own to
        /// focus, so while it is up nothing at all is selected; the screen needs to know what to
        /// put the focus back on afterwards, and it is the button they pressed to get there.
        /// </summary>
        public UnityEngine.UI.Selectable FocusTarget => rebindButton;
        public string DisplayName => actionLabel != null && !string.IsNullOrWhiteSpace(actionLabel.text)
            ? actionLabel.text
            : actionName;

        public void Bind(Action<KeyBindEntry> rebind, Action<KeyBindEntry> reset)
        {
            if (rebindButton != null)
                rebindButton.Bind(() => rebind?.Invoke(this));

            if (resetButton != null)
                resetButton.Bind(() => reset?.Invoke(this));
        }

        public void SetBindingText(string value)
        {
            // Through GlyphText because this row names a button, and a button is drawn rather than
            // spelled out - which needs rich text switched on for the label carrying it.
            GlyphText.Write(
                currentBindingText, string.IsNullOrWhiteSpace(value) ? "-" : value);
        }
    }
}
