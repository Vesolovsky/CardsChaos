using System;
using PrimeTween;
using UnityEngine;
using UnityEngine.UI;
using Vesolovsky.Core.UISystem.UIComponents;
using Vesolovsky.Game.Services.Hud;

namespace Vesolovsky.Game.Views.GameplayHud
{
    /// <summary>
    /// One slot of the wheel. It draws what it is handed and nothing else - which of them it is, and
    /// whether it can be taken, is the wheel's business.
    ///
    /// The states are the HUD skill button's, deliberately, so the ring and the row of buttons behind
    /// it can never disagree about whether a skill is ready. A slot the player does not own is not
    /// drawn dim here - it is not on the wheel at all; see <see cref="HudWheel"/>.
    ///
    /// <code>
    /// Sector_00          (HudWheelSector)
    ///   Outline          (Image - a little larger than the tile; the selection's border)
    ///   Tile             (Image - the slot's own face, drawn over the outline's middle)
    ///   Ring             (Image - Filled/Radial360, the cooldown)
    ///   Icon             (Image)
    ///   Label            (VText)
    ///   Countdown        (VText)
    /// </code>
    /// </summary>
    [AddComponentMenu("CardsChaos/HUD/Hud Wheel Sector")]
    public class HudWheelSector : MonoBehaviour
    {
        [Tooltip("The slot's face. Drawn over the outline, so only the outline's edge shows.")]
        [SerializeField] private Image tile;

        [Tooltip("The border that marks the selected slot. Switched on only while this one is " +
                 "picked out, and sized a little larger than the tile so it reads as an edge.")]
        [SerializeField] private Graphic outline;

        [Tooltip("The cooldown ring. Filled / Radial360, winding down as the wait runs out.")]
        [SerializeField] private Image ring;

        [SerializeField] private Image icon;
        [SerializeField] private VText label;

        [Tooltip("The seconds left on a cooldown, or how long a timed skill has to run.")]
        [SerializeField] private VText countdown;

        [Tooltip("What the selection grows and a refusal shakes. Defaults to this object's own rect.")]
        [SerializeField] private RectTransform scaleTarget;

        [Header("Not right now")]
        [Tooltip("How far back a slot that will not take is faded - no card in hand, a full hand, " +
                 "nothing to sort, a cooldown still running. Low enough to read as 'not this one' " +
                 "across the whole ring at a glance, which a gentle dim never did.")]
        [SerializeField] private float refusingAlpha = 0.28f;

        [Tooltip("What the icon and the words are tinted towards while the slot will not take. A " +
                 "colour as well as a fade, because on a dark tile a fade alone mostly disappears.")]
        [SerializeField] private Color refusingTint = new Color(0.35f, 0.33f, 0.32f, 1f);

        [Tooltip("The face of a slot that will not take. Flatter than the ready one, so the slot " +
                 "reads as switched off rather than merely further away.")]
        [SerializeField] private float refusingTileAlpha = 0.55f;

        [Header("Selection")]
        [SerializeField] private Vector3 selectedScale = new Vector3(1.12f, 1.12f, 1f);
        [SerializeField] private float selectDuration = 0.12f;

        [Header("Refusal")]
        [SerializeField] private Vector3 shakeStrength = new Vector3(5f, 5f, 0f);
        [SerializeField] private float shakeDuration = 0.18f;
        [SerializeField] private float shakeFrequency = 22f;

        [NonSerialized] private Tween _scale;
        [NonSerialized] private Tween _shake;
        [NonSerialized] private Vector3 _shakeRest;
        [NonSerialized] private bool _restCaptured;
        [NonSerialized] private bool _selected;

        // The last text written into each label. TMP's SetText has no equality check of its own and
        // rebuilds the mesh - auto-size solve included - on every call, so writing the same string
        // every frame costs a full rebuild per label and dirties the HUD's whole canvas with it.
        [NonSerialized] private string _writtenLabel;
        [NonSerialized] private string _writtenCountdown;

        // The colours the prefab was authored with, read once before anything is written over them,
        // so "available again" puts back exactly what the designer chose rather than a guess.
        [NonSerialized] private Color _restIcon;
        [NonSerialized] private Color _restLabel;
        [NonSerialized] private Color _restTile;
        [NonSerialized] private bool _restColoursCaptured;

        private RectTransform Target =>
            scaleTarget != null ? scaleTarget : transform as RectTransform;

        /// <summary>Writes the slot. Called every frame the wheel is up; cheap and allocation-free.</summary>
        public void Apply(HudWheelSlotInfo info, Sprite sprite, bool selected)
        {
            CaptureRestColours();

            bool available = info.State == HudWheelSlotState.Ready
                             || info.State == HudWheelSlotState.Active;

            if (icon != null)
            {
                if (sprite != null)
                    icon.sprite = sprite;

                icon.color = available
                    ? _restIcon
                    : Alpha(Color.Lerp(_restIcon, refusingTint, 0.75f), refusingAlpha);
            }

            if (tile != null)
            {
                tile.color = available
                    ? _restTile
                    : Alpha(_restTile, _restTile.a * refusingTileAlpha);
            }

            if (label != null)
            {
                if (_writtenLabel != info.Label)
                {
                    _writtenLabel = info.Label;
                    label.SetText(info.Label);
                }

                label.color = available
                    ? _restLabel
                    : Alpha(Color.Lerp(_restLabel, refusingTint, 0.6f), refusingAlpha);
            }

            if (countdown != null)
            {
                if (_writtenCountdown != info.Countdown)
                {
                    _writtenCountdown = info.Countdown;
                    countdown.SetText(info.Countdown);
                }

                countdown.gameObject.SetActive(info.Countdown.Length > 0);
            }

            if (ring != null)
            {
                bool winding = info.Fill > 0f;
                ring.gameObject.SetActive(winding);

                if (winding)
                    ring.fillAmount = info.Fill;
            }

            SetSelected(selected);
        }

        /// <summary>
        /// The flinch a slot gives when it will not take the press - the album slot's wrong-card shake
        /// and the skill button's not-ready shake, which are the same feeling and mean the same thing
        /// everywhere else in the game.
        /// </summary>
        public void PlayRefusal()
        {
            RectTransform target = Target;
            if (target == null)
                return;

            // Rest captured while still and put back before a re-triggered shake, so a flinch cut
            // short never leaves the slot adrift of its place on the ring.
            if (_shake.isAlive)
            {
                _shake.Stop();
                target.localPosition = _shakeRest;
            }
            else if (!_restCaptured)
            {
                _shakeRest = target.localPosition;
                _restCaptured = true;
            }
            else
            {
                target.localPosition = _shakeRest;
            }

            _shake = Tween.ShakeLocalPosition(
                target, shakeStrength, shakeDuration, shakeFrequency, useUnscaledTime: true);
        }

        /// <summary>
        /// Puts the slot back to how it looks when nothing is pointed at it, without animating. Used
        /// when the wheel is laid out again - in the editor, or on an open that found a different
        /// number of slots - so a sector does not come back carrying the last session's selection.
        /// </summary>
        public void ResetVisualState()
        {
            _selected = false;

            if (_scale.isAlive)
                _scale.Stop();

            RectTransform target = Target;
            if (target != null)
                target.localScale = Vector3.one;

            if (outline != null)
                outline.gameObject.SetActive(false);
        }

        private void SetSelected(bool selected)
        {
            if (_selected == selected)
                return;

            _selected = selected;

            if (outline != null)
                outline.gameObject.SetActive(selected);

            RectTransform target = Target;
            if (target == null)
                return;

            if (_scale.isAlive)
                _scale.Stop();

            _scale = Tween.Scale(
                target, selected ? selectedScale : Vector3.one, selectDuration, Ease.OutQuad,
                useUnscaledTime: true);
        }

        private void CaptureRestColours()
        {
            if (_restColoursCaptured)
                return;

            _restColoursCaptured = true;
            _restIcon = icon != null ? icon.color : Color.white;
            _restLabel = label != null ? label.color : Color.white;
            _restTile = tile != null ? tile.color : Color.white;
        }

        private static Color Alpha(Color color, float alpha)
        {
            color.a = alpha;
            return color;
        }

        private void OnDestroy()
        {
            if (_scale.isAlive)
                _scale.Stop();

            if (_shake.isAlive)
                _shake.Stop();
        }
    }
}
