using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Vesolovsky.Core.Services.Input;

namespace Vesolovsky.Core.UISystem.UIComponents
{
    /// <summary>
    /// Makes an open dropdown reachable with a pad.
    ///
    /// TextMeshPro wires the list up properly once it is open - every option is a toggle and it
    /// gives them explicit up-and-down links to each other - but it never selects one. It has no
    /// need to: the options select themselves as the cursor passes over them, which is the only way
    /// a mouse was ever going to reach them. With no cursor there is nothing to pass over anything,
    /// so the focus stays on the closed-dropdown control behind the list, and the two symptoms
    /// follow from that one fact: up and down walk the settings rows behind the open list, and the
    /// cancel button never reaches the option that would have closed it, so it backs out of the
    /// whole screen instead.
    ///
    /// This picks the option that is currently chosen the moment the list opens, and hands the
    /// focus back to the dropdown when the list closes. Everything else - walking the options,
    /// choosing one, cancelling out - is TextMeshPro's own behaviour, which works from the moment
    /// something in the list is selected.
    ///
    /// Added from code beside the dropdown; see SettingsView.
    /// </summary>
    [AddComponentMenu("")]
    public class DropdownGamepadNavigation : MonoBehaviour
    {
        // The options themselves. TextMeshPro keeps its own item type protected, but every option
        // is a Toggle, which is the part that matters here - it is what takes the focus and what
        // carries the links to the options above and below it.
        private readonly List<Toggle> _options = new List<Toggle>();

        private TMP_Dropdown _dropdown;
        private bool _wasExpanded;

        /// <summary>True while this dropdown's list is open, whatever opened it.</summary>
        public bool IsExpanded => _dropdown != null && _dropdown.IsExpanded;

        private void Awake()
        {
            _dropdown = GetComponent<TMP_Dropdown>();

            if (_dropdown == null)
                Debug.LogError($"[{nameof(DropdownGamepadNavigation)}] No dropdown to drive.", this);
        }

        private void Update()
        {
            if (_dropdown == null)
                return;

            bool expanded = _dropdown.IsExpanded;
            if (expanded == _wasExpanded)
                return;

            _wasExpanded = expanded;

            // Only a pad needs any of this. A mouse is already pointing at whichever option it
            // means, and forcing a selection under it would fight the hover.
            if (!ActiveInputScheme.IsGamepad || EventSystem.current == null)
                return;

            if (expanded)
            {
                MakeSelectionVisible();
                SelectCurrentOption();
            }
            else
            {
                EventSystem.current.SetSelectedGameObject(gameObject);
            }
        }

        /// <summary>
        /// Makes the focused option actually look focused.
        ///
        /// Unity draws a control four ways - normal, highlighted, pressed, selected - and only
        /// hover uses "highlighted". "Selected" is the one a pad lands on, and it is left at
        /// Unity's own default, a shade four percent off white, on every dropdown in this game.
        /// The skinned hover colour is a clear gold. So the navigation was working the whole time
        /// and the list was scrolling to follow it; the option it had moved to simply looked
        /// exactly like every other option.
        ///
        /// Copying the hover colour onto the selected one is the same rule this game already
        /// follows everywhere else: what the focus lands on looks like what the cursor lands on.
        /// Done to the live options rather than the prefab, because they are built fresh each time
        /// the list opens.
        /// </summary>
        private void MakeSelectionVisible()
        {
            _dropdown.GetComponentsInChildren(false, _options);

            for (int i = 0; i < _options.Count; i++)
            {
                Toggle option = _options[i];
                if (option == null)
                    continue;

                ColorBlock colors = option.colors;
                if (colors.selectedColor != colors.highlightedColor)
                {
                    colors.selectedColor = colors.highlightedColor;
                    option.colors = colors;
                }

                SpriteState sprites = option.spriteState;
                if (sprites.highlightedSprite != null && sprites.selectedSprite == null)
                {
                    sprites.selectedSprite = sprites.highlightedSprite;
                    option.spriteState = sprites;
                }
            }

            _options.Clear();
        }

        /// <summary>
        /// Puts the focus on the option that is already chosen, so the list opens where the player
        /// left it rather than at the top - and so the list scrolls itself to that option, which is
        /// what the focus moving does everywhere else on the screen.
        /// </summary>
        private void SelectCurrentOption()
        {
            // Inactive excluded on purpose: the template the options are stamped from is a
            // switched-off child of the dropdown and is a Toggle itself.
            _dropdown.GetComponentsInChildren(false, _options);

            Toggle chosen = null;

            for (int i = 0; i < _options.Count; i++)
            {
                Toggle option = _options[i];
                if (option == null)
                    continue;

                // The first is the fallback, the one already ticked is the answer.
                if (chosen == null)
                    chosen = option;

                if (option.isOn)
                {
                    chosen = option;
                    break;
                }
            }

            if (chosen != null)
                EventSystem.current.SetSelectedGameObject(chosen.gameObject);

            _options.Clear();
        }
    }
}
