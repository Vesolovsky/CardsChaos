using UnityEditor;
using Vesolovsky.Core.Services.Input;

namespace Vesolovsky.Core.Editor.SteamDeck
{
    /// <summary>
    /// Shows the Steam Deck button prompts in the editor, so the HUD, hints and the controls list
    /// can be checked without a Deck. Toggling during play switches the prompts live.
    /// </summary>
    public static class SteamDeckPromptPreviewMenu
    {
        private const string MenuPath = "Vesolovsky/Steam Deck/Preview Steam Deck Prompts";

        [MenuItem(MenuPath, priority = 0)]
        private static void Toggle()
        {
            bool enabled = !EditorPrefs.GetBool(ControllerPrompts.EditorPreviewPrefKey, false);
            EditorPrefs.SetBool(ControllerPrompts.EditorPreviewPrefKey, enabled);

            if (EditorApplication.isPlaying)
                ControllerPrompts.SetPreviewOverride(enabled ? true : (bool?)null);
        }

        [MenuItem(MenuPath, true)]
        private static bool ToggleValidate()
        {
            Menu.SetChecked(MenuPath, EditorPrefs.GetBool(ControllerPrompts.EditorPreviewPrefKey, false));
            return true;
        }
    }
}
