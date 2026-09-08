using System;
using UnityEngine;
using Vesolovsky.Core.UISystem.UIComponents;

namespace Vesolovsky.Game.Views
{
    /// <summary>
    /// Connects one authored KeyBind row to an Input System action. Rows stay static in the prefab;
    /// only their displayed draft binding changes at runtime.
    ///
    /// A row can also be information rather than a control - see <see cref="IsInfoOnly"/>. Plenty
    /// of the game's controls are deliberately not the player's to move: Escape backs out of
    /// everything, WASD walks, the pad's Start pauses. Leaving them off the list entirely means a
    /// player reading it has no way to find out what they are, so they are listed the same way as
    /// the rest and simply cannot be pressed.
    /// </summary>
    public class KeyBindEntry : MonoBehaviour
    {
        [Tooltip("Exact Input System action name, e.g. Sprint or ToggleAlbum. May be left empty " +
                 "on an info row whose control is not an action at all - walking, the mouse wheel " +
                 "- which shows Info Text instead.")]
        [SerializeField] private string actionName;
        [SerializeField] private VButton rebindButton;
        [SerializeField] private VButton resetButton;
        [SerializeField] private VText actionLabel;
        [SerializeField] private VText currentBindingText;

        [Header("Info row")]
        [Tooltip("On for a row that only reports a control rather than offering to change it - " +
                 "the keys and buttons the game does not let the player move. Its rebind and reset " +
                 "buttons are switched off, so the row reads as something to know rather than " +
                 "something to press.")]
        [SerializeField] private bool infoOnly;

        [Tooltip("What an info row shows when it names no action, or when the action it names has " +
                 "no binding on this row's device - \"WASD\", \"Mouse wheel\", \"Right mouse " +
                 "button\". Ignored on an ordinary row.")]
        [SerializeField] private string infoText;

        public string ActionName => actionName;

        /// <summary>
        /// Whether this row reports a control instead of editing one. Set in the prefab, because
        /// which controls are the player's to move is a decision rather than something the row
        /// could work out - see GameInputActions.RebindableFor.
        /// </summary>
        public bool IsInfoOnly => infoOnly;

        /// <summary>What an info row falls back to when there is no binding to read. See above.</summary>
        public string InfoText => infoText;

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
            // An info row's buttons are switched off rather than left unwired: a dead button that
            // still looks pressable is worse than one that plainly is not, and this way a row
            // copied from an editable one and flipped to info cannot quietly keep offering a
            // rebind. Switched off here rather than in the prefab so the flag alone decides it.
            if (infoOnly)
            {
                SetInteractable(rebindButton, false);
                SetInteractable(resetButton, false);
                return;
            }

            if (rebindButton != null)
                rebindButton.Bind(() => rebind?.Invoke(this));

            if (resetButton != null)
                resetButton.Bind(() => reset?.Invoke(this));
        }

        private static void SetInteractable(VButton button, bool interactable)
        {
            if (button != null)
                button.interactable = interactable;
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
