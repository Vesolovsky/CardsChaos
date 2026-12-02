using System;
using PrimeTween;
using RoboRyanTron.SearchableEnum;
using UnityEngine;
using UnityEngine.UI;
using Vesolovsky.Core.Localization;
using Vesolovsky.Core.UISystem.UIComponents;

namespace Vesolovsky.Game.Views.MainMenu
{
    /// <summary>
    /// The one tile the news panel is showing. The carousel hands it a different piece of news
    /// rather than building a tile per item: only one is ever on screen, so only one exists.
    ///
    /// Hover and focus are tracked apart and the caption stays up while either holds, the same
    /// way <see cref="GameModeTile"/> does it - a tile the pad has landed on must not go dark
    /// because a cursor slid off it somewhere else.
    ///
    /// Expected object layout - the root is this component and the button:
    /// <code>
    /// Tile          &lt;- Image (raycast target) + VButton + MainMenuNewsTile (+ HoverScaleEffect)
    ///   Photo       &lt;- Image, the news picture, stretched
    ///   Caption     &lt;- CanvasGroup, authored at alpha 0, interactable and raycasts off
    ///     Line      &lt;- VText, Body font role
    /// </code>
    /// </summary>
    [AddComponentMenu("CardsChaos/Main Menu/News Tile")]
    public class MainMenuNewsTile : MonoBehaviour
    {
        [Tooltip("The whole tile is the click target.")]
        [SerializeField] private VButton button;

        [Tooltip("Optional. The news picture. Switched off when the item carries none, so a tile " +
                 "waiting for its art does not draw a white box.")]
        [SerializeField] private Image photo;

        [Tooltip("Faded in while the tile is hovered or focused. Author it at alpha 0, with " +
                 "interactable and blocks raycasts off.")]
        [SerializeField] private CanvasGroup caption;

        [Tooltip("The line itself, written from code - so no LocalizeStringEvent on it.")]
        [SerializeField] private VText line;

        [SerializeField] private float fadeInDuration = 0.16f;

        [SerializeField] private float fadeOutDuration = 0.22f;

        [SerializeField, SearchableEnum] private Ease fadeEase = Ease.OutQuad;

        /// <summary>The tile was clicked. The carousel decides what that means.</summary>
        public event Action Clicked;

        /// <summary>
        /// The cursor or the pad is on the tile. The carousel holds its automatic step while this
        /// is true: a tile that slid away while it was being read would be the one unforgivable
        /// thing about a panel that moves by itself.
        /// </summary>
        public bool Engaged => _hovered || _focused;

        [NonSerialized] private bool _hovered;
        [NonSerialized] private bool _focused;
        [NonSerialized] private Tween _captionTween;
        [NonSerialized] private MainMenuNewsItem _item;

        public Selectable Button => button;

        private void Awake()
        {
            if (button != null)
                button.Bind(OnClicked);
            else
                Debug.LogError($"[{nameof(MainMenuNewsTile)}] No {nameof(VButton)}, so the tile " +
                               "can never be opened.", this);

            SnapOff();
        }

        private void OnEnable()
        {
            if (button == null)
                return;

            button.PointerEnter += OnPointerEnter;
            button.PointerExit += OnPointerExit;
            button.Selected += OnSelected;
            button.Deselected += OnDeselected;
        }

        private void OnDisable()
        {
            if (button != null)
            {
                button.PointerEnter -= OnPointerEnter;
                button.PointerExit -= OnPointerExit;
                button.Selected -= OnSelected;
                button.Deselected -= OnDeselected;
            }

            SnapOff();
        }

        private void OnDestroy() => StopTween();

        /// <summary>
        /// Puts a piece of news on the tile. Safe to call with null - the tile simply shows
        /// nothing, which is what a panel with no news to show looks like.
        /// </summary>
        public void Show(MainMenuNewsItem item)
        {
            _item = item;

            if (photo != null)
            {
                photo.sprite = item?.Image;
                photo.enabled = photo.sprite != null;
            }

            Refresh();
        }

        /// <summary>Rewrites the line in the current language.</summary>
        public void Refresh()
        {
            if (line == null)
                return;

            string english = _item != null ? _item.HoverLine : null;
            line.SetText(string.IsNullOrEmpty(english) ? string.Empty : LocalizedText.Get(english));
        }

        public MainMenuNewsItem Item => _item;

        /// <summary>
        /// The picture itself, for the carousel to slide when the frame around it is to stay put.
        /// Null when the tile has no picture to move.
        /// </summary>
        public RectTransform PhotoRect => photo != null ? photo.rectTransform : null;

        private void OnClicked() => Clicked?.Invoke();

        private void OnPointerEnter()
        {
            _hovered = true;
            ApplyLit();
        }

        private void OnPointerExit()
        {
            _hovered = false;
            ApplyLit();
        }

        private void OnSelected()
        {
            _focused = true;
            ApplyLit();
        }

        private void OnDeselected()
        {
            _focused = false;
            ApplyLit();
        }

        private void ApplyLit()
        {
            if (caption == null)
                return;

            bool lit = Engaged;
            float duration = lit ? fadeInDuration : fadeOutDuration;
            float target = lit ? 1f : 0f;

            StopTween();

            if (duration <= 0f || Mathf.Approximately(caption.alpha, target))
            {
                caption.alpha = target;
                return;
            }

            _captionTween = Tween.Alpha(caption, target, duration, fadeEase, useUnscaledTime: true);
        }

        /// <summary>
        /// Snapped rather than left mid-fade: the panel is hidden while the menu deals its cards,
        /// and a tile put away while lit would come back lit with nobody pointing at it.
        /// </summary>
        private void SnapOff()
        {
            _hovered = false;
            _focused = false;

            StopTween();

            if (caption != null)
                caption.alpha = 0f;
        }

        private void StopTween()
        {
            if (_captionTween.isAlive)
                _captionTween.Stop();
        }
    }
}
