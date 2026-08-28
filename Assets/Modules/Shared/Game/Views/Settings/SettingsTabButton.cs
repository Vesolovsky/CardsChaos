using System;
using UnityEngine;
using UnityEngine.UI;
using Vesolovsky.Core.UISystem.UIComponents;

namespace Vesolovsky.Game.Views
{
    /// <summary>Inspector-friendly wiring for one button in the Settings tab strip.</summary>
    public class SettingsTabButton : MonoBehaviour
    {
        [SerializeField] private VButton button;
        [Tooltip("The existing Highlight child from TabButton.prefab.")]
        [SerializeField] private GameObject highlight;
        [Tooltip("The matching General/Video/Input/Audio tab root.")]
        [SerializeField] private GameObject content;

        /// <summary>The tab's scrollable group, so the shared ScrollRect can follow the active tab.</summary>
        public RectTransform ContentRect => content != null ? content.transform as RectTransform : null;

        /// <summary>
        /// The tab's own button. Handed out so the view can take it out of the gamepad's navigation
        /// entirely - the tabs are changed with the shoulder buttons, and a stick that could also
        /// step sideways onto them would give the player two ways to do one thing and a way to lose
        /// the focus out of the list they were reading.
        /// </summary>
        public Selectable Button => button;

        public void Bind(Action clicked)
        {
            if (button != null)
                button.Bind(clicked);
        }

        public void SetSelected(bool selected)
        {
            if (highlight != null)
                highlight.SetActive(selected);

            if (content != null)
                content.SetActive(selected);
        }
    }
}
