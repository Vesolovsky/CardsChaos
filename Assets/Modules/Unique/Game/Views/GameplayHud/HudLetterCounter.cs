using System;
using PrimeTween;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Vesolovsky.Core.Localization;
using Vesolovsky.Core.UISystem.UIComponents;

namespace Vesolovsky.Game.Views.GameplayHud
{
    /// <summary>
    /// The "read / there are" readout for the letters, and the way into the shelf that holds them.
    ///
    /// It sits under the hand's counter and is built the same way on purpose - the same number pair,
    /// the same kick when it moves - because it answers the same kind of question: how much of this
    /// do I have, and how much is there. The letters had nothing like it, which is how a player
    /// could read eleven notes, never learn that there were fourteen, and never find out what they
    /// were missing.
    ///
    /// Two different animations, for two different moments. The kick is the hand counter's, for the
    /// number simply moving. The attention pulse is louder and only plays once the player has read
    /// a letter and put it down: that is the one moment they are wondering where what they just read
    /// has gone, and this is the thing that knows. It pops, pulses twice as it settles, and warms
    /// through a highlight colour on the way, so the eye is taken to the number rather than merely
    /// shown it.
    /// </summary>
    [AddComponentMenu("CardsChaos/HUD/Hud Letter Counter")]
    public class HudLetterCounter : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        [SerializeField] private TMP_Text text;

        [Tooltip("What the kick and the pulse move. Defaults to the text's own rect.")]
        [SerializeField] private RectTransform target;

        [Tooltip("The press that opens the shelf.")]
        [SerializeField] private VButton button;

        [Tooltip("The hover hint, the same slide-out the Album and Upgrades buttons use.")]
        [SerializeField] private HudSlideLabel label;

        [Tooltip("The hint, with {0} where the trigger key goes. On a pad, which has no key for " +
                 "this, the brackets fall away and the hint is just the word.")]
        [SerializeField] private string labelFormat = "Letters {0}";

        [Tooltip("Optional. The envelope beside the number, warmed through with it during the " +
                 "attention pulse.")]
        [SerializeField] private Graphic icon;

        [Header("Kick (count changed)")]
        [SerializeField] private Vector3 punchStrength = new Vector3(0.12f, 0.12f, 0f);
        [SerializeField] private float punchDuration = 0.3f;
        [SerializeField] private float punchFrequency = 3f;

        [Header("Attention (a letter was just read)")]
        [Tooltip("How big the readout swells at the top of the first pop.")]
        [SerializeField] private Vector3 attentionScale = new Vector3(1.28f, 1.28f, 1f);

        [Tooltip("How long the whole pulse lasts, pops and settle together.")]
        [SerializeField] private float attentionDuration = 1.1f;

        [Tooltip("How many times it swells. Each one is smaller than the last.")]
        [SerializeField] private int attentionPulses = 3;

        [Tooltip("What the number and the envelope warm to at the top of each swell.")]
        [SerializeField] private Color attentionColor = new Color(0.7647059f, 0.57254905f, 0.34509805f, 1f);

        [NonSerialized] private Tween _punch;
        [NonSerialized] private Tween _attention;

        [NonSerialized] private bool _hovered;
        [NonSerialized] private bool _revealed;
        [NonSerialized] private string _keyDisplay;

        // The pose and the colours the element rests at, captured before anything is played over
        // them and put back after. Captured once and lazily, so whatever a designer authors in the
        // prefab is what the readout returns to.
        [NonSerialized] private Vector3 _restScale;
        [NonSerialized] private Color _restTextColor;
        [NonSerialized] private Color _restIconColor;
        [NonSerialized] private bool _restCaptured;

        private RectTransform Target =>
            target != null ? target : text != null ? text.rectTransform : null;

        /// <summary>
        /// Wires the press and writes the hint with the given trigger-key text. The key display is
        /// passed in rather than resolved here so every HUD hint reads from the one input asset.
        /// </summary>
        public void Initialize(Action onClick, string keyDisplay)
        {
            SetKeyDisplay(keyDisplay);

            if (button != null && onClick != null)
                button.Bind(onClick);
        }

        public void SetKeyDisplay(string keyDisplay)
        {
            _keyDisplay = keyDisplay;

            if (label == null)
                return;

            // A pad has no key for this at all, and "Letters []" would be worse than "Letters".
            // Trimmed rather than switched on a second string, so there is one line to translate
            // and a language that puts the key first still reads properly.
            string hint = LocalizedText.Format(labelFormat, _keyDisplay ?? string.Empty);
            label.SetText(hint.Trim());
        }

        /// <summary>How many letters have been read, of how many there are.</summary>
        public void SetCounts(int read, int total)
        {
            if (text != null)
                text.SetText($"{read}/{total}");
        }

        /// <summary>The kick a moved count takes - the same one the hand counter gives.</summary>
        public void PlayPunch()
        {
            RectTransform t = Target;
            if (t == null)
                return;

            CaptureRest();

            // Not over the attention pulse: that one is already saying this, louder, and two tweens
            // on one scale would fight over it.
            if (_attention.isAlive)
                return;

            if (_punch.isAlive)
            {
                _punch.Stop();
                t.localScale = _restScale;
            }

            _punch = Tween.PunchScale(t, punchStrength, punchDuration, punchFrequency);
        }

        /// <summary>
        /// The louder one: played when the player has read a letter and closed it, so the number
        /// they should now be looking at is the thing that moves on screen.
        ///
        /// One tween rather than a sequence, driving the swell and the colour off the same wave, so
        /// there is a single handle to stop and the last frame of it lands exactly on the resting
        /// pose by arithmetic rather than by a restore that could be missed.
        /// </summary>
        public void PlayAttention()
        {
            RectTransform t = Target;
            if (t == null)
                return;

            CaptureRest();

            if (_punch.isAlive)
                _punch.Stop();

            if (_attention.isAlive)
                _attention.Stop();

            t.localScale = _restScale;
            ApplyColor(0f);

            int pulses = Mathf.Max(1, attentionPulses);
            float duration = Mathf.Max(0.1f, attentionDuration);
            Vector3 swollen = Vector3.Scale(_restScale, attentionScale);

            _attention = Tween.Custom(0f, 1f, duration, progress =>
            {
                if (t == null)
                    return;

                // Half-sines give the swells; the falling amplitude makes the first one the pop and
                // the rest the settle. Both ends of the ride are zero, which is the resting pose.
                float wave = Mathf.Abs(Mathf.Sin(progress * Mathf.PI * pulses));
                float fade = 1f - progress;
                float amount = wave * fade * fade;

                t.localScale = Vector3.LerpUnclamped(_restScale, swollen, amount);
                ApplyColor(amount);
            }, Ease.Linear);
        }

        /// <summary>
        /// Brings the hint out without a cursor, the way the other HUD buttons do - the pad holds
        /// one button and every label in the HUD comes out at once.
        /// </summary>
        public void SetLabelRevealed(bool revealed)
        {
            if (_revealed == revealed)
                return;

            _revealed = revealed;
            Refresh();
        }

        public void OnPointerEnter(PointerEventData eventData)
        {
            _hovered = true;
            Refresh();
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            _hovered = false;
            Refresh();
        }

        private void Refresh()
        {
            if (label == null)
                return;

            if (_hovered || _revealed)
                label.Show();
            else
                label.Hide();
        }

        private void CaptureRest()
        {
            if (_restCaptured)
                return;

            RectTransform t = Target;

            _restScale = t != null ? t.localScale : Vector3.one;
            _restTextColor = text != null ? text.color : Color.white;
            _restIconColor = icon != null ? icon.color : Color.white;
            _restCaptured = true;
        }

        private void ApplyColor(float amount)
        {
            if (text != null)
                text.color = Color.LerpUnclamped(_restTextColor, attentionColor, amount);

            if (icon != null)
                icon.color = Color.LerpUnclamped(_restIconColor, attentionColor, amount);
        }

        private void OnDestroy()
        {
            if (_punch.isAlive)
                _punch.Stop();

            if (_attention.isAlive)
                _attention.Stop();

            if (button != null)
                button.Unbind();
        }
    }
}
