using PrimeTween;
using RoboRyanTron.SearchableEnum;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Vesolovsky.Core.Audio;
using Vesolovsky.Core.Services.Input;
using Zenject;

namespace Vesolovsky.Core.UISystem.UIComponents
{
    /// <summary>
    /// The same highlight <see cref="ButtonHoverHighlight"/> gives a VButton, for the things that
    /// can be clicked but are not buttons. The gamepad's focus lights it exactly as the cursor
    /// does - on a pad there is no cursor to rest on anything - and the two are tracked separately
    /// so a focused element under the cursor does not go dark when the cursor slides off.
    /// </summary>
    public class PointerHoverHighlight : MonoBehaviour,
        IPointerEnterHandler, IPointerExitHandler, IPointerDownHandler,
        ISelectHandler, IDeselectHandler, IGamepadFocusVisual
    {
        [Tooltip("The image that lights up. Its starting alpha is the lit alpha; it is dimmed to " +
                 "zero at start.")]
        [SerializeField] private Image highlight;

        [Tooltip("Faster in than out, so the button answers at once and settles gently.")]
        [SerializeField] private float fadeInDuration = 0.15f;
        [SerializeField] private float fadeOutDuration = 0.25f;
        [SerializeField, SearchableEnum] private Ease fadeEase = Ease.OutQuad;

        private float _litAlpha;
        private bool _hovered;
        private bool _focused;
        private Tween _tween;
        private IAudioService _audioService;

        [Inject]
        private void Inject(IAudioService audioService)
        {
            _audioService = audioService;
        }

        private void Awake()
        {
            if (highlight == null)
            {
                Debug.LogError($"[{nameof(PointerHoverHighlight)}] No highlight graphic assigned.", this);
                return;
            }

            _litAlpha = highlight.color.a;
            SetAlpha(0f);
        }

        public void OnPointerEnter(PointerEventData eventData)
        {
            _hovered = true;
            _audioService?.Play(AudioSFXKey.ButtonHover);
            Refresh();
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            _hovered = false;
            Refresh();
        }

        /// <summary>
        /// Silent unless the player is on a pad: the event system also selects on click, and
        /// without the guard every mouse click would leave this lit as though the cursor were
        /// still on it.
        /// </summary>
        public void OnSelect(BaseEventData eventData)
        {
            if (ActiveInputScheme.IsGamepad)
                SetGamepadFocused(true);
        }

        /// <summary>
        /// Not guarded, unlike <see cref="OnSelect"/>: the focus is often dropped precisely because
        /// the player reached for the mouse, and by then the scheme no longer reads as a pad.
        /// </summary>
        public void OnDeselect(BaseEventData eventData) => SetGamepadFocused(false);

        /// <summary>
        /// Lit from above, when the control actually holding the focus is a child of this. Selection
        /// events do not bubble the way pointer events do, so a highlight authored around a slider
        /// would otherwise never hear that the slider had been focused - see
        /// <see cref="IGamepadFocusVisual"/>.
        /// </summary>
        public void SetGamepadFocused(bool focused)
        {
            if (_focused == focused)
                return;

            _focused = focused;

            if (focused)
                _audioService?.Play(AudioSFXKey.ButtonHover);

            Refresh();
        }

        private void Refresh()
        {
            if (_hovered || _focused)
                FadeTo(_litAlpha, fadeInDuration);
            else
                FadeTo(0f, fadeOutDuration);
        }

        // These highlights sit on things the player can click but that are not VButtons, so they
        // owe the same click sound a button gives - on press, to match the buttons' responsiveness.
        public void OnPointerDown(PointerEventData eventData)
        {
            _audioService?.Play(AudioSFXKey.ButtonClick);
        }

        private void OnDisable()
        {
            _hovered = false;
            _focused = false;

            // Snapped off rather than left mid-fade: a button hidden while lit would come back lit.
            if (_tween.isAlive)
                _tween.Stop();

            if (highlight != null)
                SetAlpha(0f);
        }

        private void FadeTo(float alpha, float duration)
        {
            if (highlight == null)
                return;

            if (_tween.isAlive)
                _tween.Stop();

            if (Mathf.Approximately(highlight.color.a, alpha))
                return;

            _tween = Tween.Alpha(highlight, alpha, duration, fadeEase);
        }

        private void SetAlpha(float alpha)
        {
            Color color = highlight.color;
            color.a = alpha;
            highlight.color = color;
        }
    }
}
