using System;
using UnityEngine;
using Vesolovsky.Core.Services.Input;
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
            if (currentBindingText == null)
                return;

            // A Steam Deck button glyph is an inline sprite and needs rich text.
            if (ControllerPrompts.IsGlyph(value))
                currentBindingText.richText = true;

            currentBindingText.SetText(string.IsNullOrWhiteSpace(value) ? "-" : value);
        }

        /// <summary>Turns the row's rebind and reset buttons on or off (off on a Steam Deck).</summary>
        public void SetRebindable(bool rebindable)
        {
            if (rebindButton != null)
                rebindButton.interactable = rebindable;

            if (resetButton != null)
                resetButton.interactable = rebindable;
        }
    }
}
