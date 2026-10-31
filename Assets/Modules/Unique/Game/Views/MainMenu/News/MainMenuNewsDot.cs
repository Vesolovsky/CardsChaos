using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Vesolovsky.Game.Views.MainMenu
{
    /// <summary>
    /// One dot under the news panel. Built from code by <see cref="MainMenuNewsDots"/>, never
    /// authored: the object carrying this is the hit area, with an invisible raycast target on it,
    /// and the circle itself is drawn by a child that takes no raycasts of its own. That way the
    /// thing a player has to hit is as wide as the gap between two dots rather than the twelve
    /// pixels of circle they can see.
    ///
    /// Deliberately not a <see cref="Selectable"/>. The dots answer the pointer, but the pad's
    /// focus must never land on them - every selectable thing above the card fan is something the
    /// first focus can take instead of a card, and a row of dots is the last place a player wants
    /// to find themselves. The pad pages the panel with the arrows instead.
    /// </summary>
    [AddComponentMenu("")]
    public class MainMenuNewsDot : MonoBehaviour,
        IPointerClickHandler,
        IPointerEnterHandler,
        IPointerExitHandler
    {
        /// <summary>This dot was clicked. The row passes it on; the carousel jumps there.</summary>
        public event Action<int> Clicked;

        /// <summary>The pointer arrived on this dot, or left it.</summary>
        public event Action<int, bool> Hovered;

        [NonSerialized] private Image _fill;
        [NonSerialized] private int _index;
        [NonSerialized] private bool _hovered;

        public int Index => _index;

        /// <summary>The pointer is on this dot. Read by the row when it draws the dots.</summary>
        public bool IsHovered => _hovered;

        public void Initialize(int index, Image fill)
        {
            _index = index;
            _fill = fill;
        }

        /// <summary>How this dot should look now. The row owns the colours, not the dot.</summary>
        public void Draw(Color colour, float scale)
        {
            if (_fill == null)
                return;

            _fill.color = colour;
            _fill.rectTransform.localScale = Vector3.one * scale;
        }

        /// <summary>
        /// A dot switched off while the pointer was on it never gets its exit, so the flag is
        /// cleared here as well - otherwise a shorter row would come back with a dot lit up.
        /// </summary>
        private void OnDisable() => _hovered = false;

        public void OnPointerClick(PointerEventData eventData)
        {
            if (eventData == null || eventData.button == PointerEventData.InputButton.Left)
                Clicked?.Invoke(_index);
        }

        public void OnPointerEnter(PointerEventData eventData)
        {
            _hovered = true;
            Hovered?.Invoke(_index, true);
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            _hovered = false;
            Hovered?.Invoke(_index, false);
        }
    }
}
