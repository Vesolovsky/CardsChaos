using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using Vesolovsky.Core.Audio;
using Zenject;

namespace Vesolovsky.Game.Views.MainMenu
{
    /// <summary>
    /// The row of dots under the news panel: which of the tiles is up, and a way straight to any
    /// of the others.
    ///
    /// Built from one sprite rather than two: the current dot is drawn full and a little larger,
    /// the rest faded and smaller. That is enough to read at a glance and it means there is no
    /// second asset to keep in step with the first.
    ///
    /// The dots answer the pointer and carry no <see cref="Selectable"/>, which is the whole
    /// point: every selectable thing above the card fan is something the pad's first focus can
    /// land on instead of a card, so the mouse gets to use the dots and the pad pages the panel
    /// with the arrows. See <see cref="MainMenuNewsDot"/> for how one dot is put together.
    /// </summary>
    [AddComponentMenu("CardsChaos/Main Menu/News Dots")]
    public class MainMenuNewsDots : MonoBehaviour
    {
        [Tooltip("The dot. One sprite for both states - a plain filled circle.")]
        [SerializeField] private Sprite dot;

        [Tooltip("How wide one dot is drawn when it is not the current one.")]
        [SerializeField, Min(1f)] private float size = 12f;

        [Tooltip("How much larger the current one is.")]
        [SerializeField, Range(1f, 2.5f)] private float currentScale = 1.45f;

        [Tooltip("How much larger a dot gets under the cursor, so it reads as something you can " +
                 "click. The current one keeps its own size.")]
        [SerializeField, Range(1f, 2.5f)] private float hoverScale = 1.25f;

        [Tooltip("Centre to centre.")]
        [SerializeField, Min(1f)] private float spacing = 24f;

        [Tooltip("How wide the invisible clickable square around each dot is. Capped at the " +
                 "spacing, so two dots can never fight over the same click.")]
        [SerializeField, Min(1f)] private float hitSize = 26f;

        [SerializeField] private Color currentColour = new Color(0.95f, 0.92f, 0.86f, 1f);

        [SerializeField] private Color otherColour = new Color(0.95f, 0.92f, 0.86f, 0.38f);

        /// <summary>A dot was clicked. The carousel decides what going there means.</summary>
        public event Action<int> Clicked;

        [NonSerialized] private readonly List<MainMenuNewsDot> _dots = new List<MainMenuNewsDot>();

        [NonSerialized] private int _current = -1;

        [NonSerialized] private IAudioService _audioService;

        // Null whenever nothing injected this - the panel is built by an editor builder and can be
        // looked at outside a running container - so every use of it is guarded.
        [Inject]
        private void Inject(IAudioService audioService)
        {
            _audioService = audioService;
        }

        private void OnDestroy()
        {
            foreach (MainMenuNewsDot view in _dots)
            {
                if (view == null)
                    continue;

                view.Clicked -= OnDotClicked;
                view.Hovered -= OnDotHovered;
            }
        }

        /// <summary>
        /// Makes the row hold exactly this many dots. Kept between calls rather than rebuilt, so
        /// stepping through the news does not churn objects - the count only ever changes when
        /// the catalog does.
        /// </summary>
        public void SetCount(int count)
        {
            count = Mathf.Max(0, count);

            while (_dots.Count < count)
                _dots.Add(CreateDot(_dots.Count));

            for (int i = 0; i < _dots.Count; i++)
            {
                if (_dots[i] != null)
                    _dots[i].gameObject.SetActive(i < count);
            }

            Layout(count);

            // A single piece of news has nothing to page between, so the row says nothing.
            gameObject.SetActive(count > 1);

            SetCurrent(Mathf.Clamp(_current, 0, Mathf.Max(0, count - 1)));
        }

        public void SetCurrent(int index)
        {
            _current = index;
            Draw();
        }

        private void Draw()
        {
            for (int i = 0; i < _dots.Count; i++)
            {
                MainMenuNewsDot view = _dots[i];
                if (view == null || !view.gameObject.activeSelf)
                    continue;

                bool here = i == _current;

                // Hovering lights a dot the way the current one is lit, which is the plainest way
                // of saying "this is the one you would land on".
                bool lit = view.IsHovered && !here;

                view.Draw(here || lit ? currentColour : otherColour,
                    here ? currentScale : lit ? hoverScale : 1f);
            }
        }

        private void OnDotClicked(int index)
        {
            if (index == _current)
                return;

            _audioService?.Play(AudioSFXKey.ButtonClick);
            Clicked?.Invoke(index);
        }

        private void OnDotHovered(int index, bool hovered)
        {
            // The current dot leads nowhere, so it answers silently - a click sound for a click
            // that does nothing is worse than no sound at all.
            if (hovered && index != _current)
                _audioService?.Play(AudioSFXKey.ButtonHover);

            Draw();
        }

        private MainMenuNewsDot CreateDot(int index)
        {
            var go = new GameObject($"Dot{index}", typeof(RectTransform), typeof(Image),
                typeof(MainMenuNewsDot));

            var rect = (RectTransform)go.transform;
            rect.SetParent(transform, worldPositionStays: false);
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);

            // The object itself is the hit area, invisible and raycast on; the circle is the child
            // below. A dot drawn at twelve pixels is far too small a thing to ask a player to hit.
            var hit = go.GetComponent<Image>();
            hit.color = Color.clear;
            hit.raycastTarget = true;

            var fillGo = new GameObject("Fill", typeof(RectTransform), typeof(Image));
            var fillRect = (RectTransform)fillGo.transform;
            fillRect.SetParent(rect, worldPositionStays: false);
            fillRect.anchorMin = fillRect.anchorMax = fillRect.pivot = new Vector2(0.5f, 0.5f);
            fillRect.anchoredPosition = Vector2.zero;

            var fill = fillGo.GetComponent<Image>();
            fill.sprite = dot;
            fill.raycastTarget = false;
            fill.preserveAspect = true;

            var view = go.GetComponent<MainMenuNewsDot>();
            view.Initialize(index, fill);
            view.Clicked += OnDotClicked;
            view.Hovered += OnDotHovered;

            return view;
        }

        /// <summary>Centred on the row, whatever the count.</summary>
        private void Layout(int count)
        {
            float start = -(count - 1) * spacing * 0.5f;
            float hit = Mathf.Min(hitSize, spacing);

            for (int i = 0; i < count && i < _dots.Count; i++)
            {
                MainMenuNewsDot view = _dots[i];
                if (view == null)
                    continue;

                var rect = (RectTransform)view.transform;
                rect.anchoredPosition = new Vector2(start + i * spacing, 0f);
                rect.sizeDelta = new Vector2(hit, hit);

                if (rect.childCount > 0 && rect.GetChild(0) is RectTransform fill)
                    fill.sizeDelta = new Vector2(size, size);
            }
        }
    }
}
