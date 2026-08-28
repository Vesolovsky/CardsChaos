using PrimeTween;
using RoboRyanTron.SearchableEnum;
using UnityEngine;
using UnityEngine.UI;

namespace Vesolovsky.Core.UISystem.UIComponents
{
    /// <summary>
    /// Fades a highlight graphic in while the pointer is over a button and out again when it
    /// leaves - the same feel the album's set buttons have, made reusable.
    ///
    /// The highlight's authored alpha is the target it fades up to, read once at start, so the
    /// look is set on the prefab and not in numbers here. It hooks the button's own pointer
    /// events, which only fire while the button is interactable, so a disabled button never lights.
    ///
    /// The gamepad's focus lights the same graphic the same way - on a pad there is no cursor to
    /// rest on a button, so the focus is the hover. Both are tracked separately and the highlight
    /// is lit while either is on, so a focused button under the cursor does not go dark the moment
    /// the cursor slides off it.
    /// </summary>
    [AddComponentMenu("Vesolovsky/UI/Button Hover Highlight")]
    public class ButtonHoverHighlight : MonoBehaviour
    {
        [Tooltip("The button whose hover this follows.")]
        [SerializeField] private VButton button;

        [Tooltip("The image that lights up. Its starting alpha is the lit alpha; it is dimmed to " +
                 "zero at start.")]
        [SerializeField] private Image highlight;

        [Tooltip("Faster in than out, so the button answers at once and settles gently.")]
        [SerializeField] private float fadeInDuration = 0.15f;
        [SerializeField] private float fadeOutDuration = 0.25f;
        [SerializeField, SearchableEnum] private Ease fadeEase = Ease.OutQuad;

        private float _litAlpha;
        private bool _lastInteractable = true;
        private bool _hovered;
        private bool _focused;
        private Tween _tween;

        private bool ShouldBeLit => _hovered || _focused;

        private void Awake()
        {
            if (highlight == null)
            {
                Debug.LogError($"[{nameof(ButtonHoverHighlight)}] No highlight graphic assigned.", this);
                return;
            }

            _litAlpha = highlight.color.a;
            SetAlpha(0f);
        }

        private void OnEnable()
        {
            if (button == null)
            {
                Debug.LogError($"[{nameof(ButtonHoverHighlight)}] No button assigned.", this);
                return;
            }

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

            _hovered = false;
            _focused = false;

            // Snapped off rather than left mid-fade: a button hidden while lit would come back lit.
            if (_tween.isAlive)
                _tween.Stop();

            if (highlight != null)
                SetAlpha(0f);
        }

        private void Update()
        {
            if (button == null)
                return;

            if (button.interactable)
            {
                _lastInteractable = true;
                return;
            }

            // A button that goes disabled under the cursor never gets a pointer-exit, so the
            // highlight would stay lit; drop it the moment the button stops being interactable.
            if (_lastInteractable)
            {
                _lastInteractable = false;
                _hovered = false;
                _focused = false;
                FadeTo(0f, fadeOutDuration);
            }
        }

        private void OnPointerEnter()
        {
            _hovered = true;
            Refresh();
        }

        private void OnPointerExit()
        {
            _hovered = false;
            Refresh();
        }

        private void OnSelected()
        {
            _focused = true;
            Refresh();
        }

        private void OnDeselected()
        {
            _focused = false;
            Refresh();
        }

        private void Refresh()
        {
            if (ShouldBeLit)
                FadeTo(_litAlpha, fadeInDuration);
            else
                FadeTo(0f, fadeOutDuration);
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
