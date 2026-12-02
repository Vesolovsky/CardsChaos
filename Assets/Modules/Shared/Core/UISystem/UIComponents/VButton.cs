using System;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Vesolovsky.Core.Audio;
using Vesolovsky.Core.Services.Input;
using Vesolovsky.Core.Utils;
using Zenject;

namespace Vesolovsky.Core.UISystem.UIComponents
{
    [AddComponentMenu("Vesolovsky/UI/VButton", 0)]
    [SelectionBase]
    public class VButton : Button, IDisposable
    {
        public event Action PointerEnter;
        public event Action PointerExit;

        /// <summary>
        /// The button has taken the gamepad's focus. The counterpart to <see cref="PointerEnter"/>,
        /// and raised for the same reason: on a pad there is no cursor to land on a button, so
        /// whatever a hover would have lit up has to be lit by the focus instead.
        /// </summary>
        public event Action Selected;

        /// <summary>The focus has left. See <see cref="Selected"/>.</summary>
        public event Action Deselected;

        [SerializeField] Optional<VText> text;
        [SerializeField] private bool antiSmasherEnabled;
        [SerializeField] private int clickBlockTimeMS = 500;
        
        private UnityAction _currentAction;
        private bool _clicksBlocked = false;

        private IAudioService _audioService;

        [Inject]
        private void Inject(IAudioService audioService)
        {
            _audioService = audioService;
        }

        public void Bind(Action clickAction)
        {
            Unbind();
            _currentAction = new UnityAction(clickAction);
            onClick.AddListener(OnClickHandler);
        }

        public void Unbind()
        {
            if (_currentAction == null) return;

            onClick.RemoveListener(OnClickHandler);
            _currentAction = null;
        }

        public void SetText(string value)
        {
            if(text.Enabled == false || text.Value == null)
            {
                Debug.LogError($"Can't set text for a button object: '{gameObject.name}' as it's text is not enabled or is null.");
                return;
            }

            text.Value.SetText(value);
        }

        public override void OnPointerEnter(PointerEventData eventData)
        {
            base.OnPointerEnter(eventData);
            if(interactable)
            {
                _audioService.Play(AudioSFXKey.ButtonHover);
                PointerEnter?.Invoke();
            }
        }

        public override void OnPointerExit(PointerEventData eventData)
        {
            base.OnPointerExit(eventData);
            if (interactable)
            {
                PointerExit?.Invoke();
            }
        }

        /// <summary>
        /// Unity selects a button on any click as well, so this is deliberately silent unless the
        /// player is actually on a pad. Without that guard every mouse click would leave the button
        /// lit as though the cursor were still on it.
        /// </summary>
        public override void OnSelect(BaseEventData eventData)
        {
            base.OnSelect(eventData);

            if (!interactable || !ActiveInputScheme.IsGamepad)
                return;

            _audioService?.Play(AudioSFXKey.ButtonHover);
            Selected?.Invoke();
        }

        /// <summary>
        /// Not guarded, unlike <see cref="OnSelect"/>: the focus can be dropped by the player
        /// reaching for the mouse, and by then the scheme already reads as keyboard-and-mouse. A
        /// guard here would leave that last focused button lit for good.
        /// </summary>
        public override void OnDeselect(BaseEventData eventData)
        {
            base.OnDeselect(eventData);
            Deselected?.Invoke();
        }

        public override void OnPointerDown(PointerEventData eventData)
        {
            base.OnPointerDown(eventData);
            if (interactable)
            {
                // One click sound, on press rather than release - the button answers the instant it
                // is pushed, which reads as more responsive than waiting for the finger to lift.
                _audioService.Play(AudioSFXKey.ButtonClick);
            }
        }

        private void OnClickHandler()
        {
            if (!_clicksBlocked && _currentAction != null)
            {
                _currentAction.Invoke();

                if (antiSmasherEnabled)
                {
                    BlockButtonSmashing();
                }
            }
        }

        private async void BlockButtonSmashing()
        {
            _clicksBlocked = true;
            await UniTask.Delay(clickBlockTimeMS, cancellationToken: destroyCancellationToken).SuppressCancellationThrow();
            _clicksBlocked = false;
        }

        public void Dispose()
        {
            Unbind();
        }

        protected override void OnDestroy()
        {
            base.OnDestroy();
            Dispose();
        }
    }
}