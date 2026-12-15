using Vesolovsky.Core.Localization;
using Vesolovsky.Game.Localization;
using PrimeTween;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Vesolovsky.Core.UISystem.UIComponents;
using Vesolovsky.Game.Upgrades;

namespace Vesolovsky.Game.Views.GameplayHud
{
    /// <summary>
    /// One skill on the HUD: fires it on click, hides itself until the player owns it, and while it
    /// cools down draws the wind-down two ways at once - a ring that fills as the cooldown runs and
    /// a countdown the player reads by hovering.
    ///
    /// A skill the player has not bought is simply not here - the whole object switches off. Owned,
    /// it fires only when ready; on cooldown the button goes dim and un-clickable, and clicking it
    /// anyway flinches the ring to say "not yet". The moment it comes back it gives the little kick
    /// that says so.
    ///
    /// It also announces itself: a skill the player has actually used slides its label out for a
    /// moment as the cooldown ends, saying it is ready and which key casts it. That used to be a
    /// hint on the shared HUD queue, which put a skill's private business in the one place the game
    /// teaches from; here it is said where the player would look for it. The announcement is only
    /// ever a nudge - hovering during it hands the label straight back to the normal hover text and
    /// it stops timing out.
    /// </summary>
    [AddComponentMenu("CardsChaos/HUD/Hud Skill Button")]
    public class HudSkillButton : MonoBehaviour,
        IPointerEnterHandler, IPointerExitHandler, IPointerClickHandler
    {
        [Tooltip("Which skill this button fires and reads its state from.")]
        [SerializeField] private SkillId skillId;

        [SerializeField] private VButton button;

        [Tooltip("The radial-filled ring. Empty when the cooldown starts, full when it ends.")]
        [SerializeField] private Image circleFill;

        [SerializeField] private HudSlideLabel label;

        [Tooltip("What the little ready-kick scales. Usually the ring.")]
        [SerializeField] private RectTransform readyPunchTarget;

        [Tooltip("The hint when ready, with {0} where the trigger key goes. e.g. \"Card magnet {0}\".")]
        [SerializeField] private string labelFormat = "Card magnet {0}";

        [Header("Ready announcement")]
        [Tooltip("What the label says for a moment when the skill comes off cooldown, with {0} " +
                 "where the trigger key goes - e.g. \"Card Magnet is ready <b>{0}</b>\". Left " +
                 "empty it announces itself with the hover text above.")]
        [SerializeField] private string readyAnnouncementFormat;

        [Tooltip("Seconds the announcement stays out before it slides away again. It is a nudge, " +
                 "not a message - long enough to catch, short enough not to sit there.")]
        [SerializeField, Min(0f)] private float readyAnnouncementDuration = 2f;

        [Header("Ready kick")]
        [Tooltip("The kick the ring takes the moment the skill comes off cooldown. Kept the same " +
                 "as the album's progress kick so the HUD and the album feel of a piece.")]
        [SerializeField] private Vector3 readyPunch = new Vector3(0.12f, 0.12f, 0f);

        [SerializeField] private float readyPunchDuration = 0.3f;
        [SerializeField] private float readyPunchFrequency = 3f;

        [Header("Not-ready flinch")]
        [Tooltip("The flinch the ring gives when the skill is clicked before it is ready - the same " +
                 "shake the album slot gives a card that does not belong.")]
        [SerializeField] private Vector3 notReadyShake = new Vector3(5f, 5f, 0f);

        [SerializeField] private float notReadyShakeDuration = 0.18f;
        [SerializeField] private float notReadyShakeFrequency = 22f;

        [Header("Attention pulse")]
        [Tooltip("What the attention pulse scales while it plays - best a dedicated glow or icon, so " +
                 "it does not tug the cooldown ring or fight the button's hover scale. Leave empty " +
                 "to switch the pulse off; its logic still runs, it just shows nothing. Only " +
                 "Levitate pulses today - see the view model's ShouldPulseSkill.")]
        [SerializeField] private RectTransform pulseTarget;

        [Tooltip("Peak scale of the attention pulse.")]
        [SerializeField] private Vector3 pulseScale = new Vector3(1.12f, 1.12f, 1f);

        [Tooltip("Seconds for one full pulse in-and-out.")]
        [SerializeField] private float pulsePeriod = 0.9f;

        [Header("Active window")]
        [Tooltip("Switched on for exactly as long as a timed skill (Muscle memory) is doing its " +
                 "work, and off again while it merely cools down - a glow or a ring behind the " +
                 "icon. Leave empty for a skill that acts in one go; the button then behaves " +
                 "exactly as it always did.")]
        [SerializeField] private GameObject activeIndicator;

        [Tooltip("The label while the skill is switched on, with {0} where the seconds left go. " +
                 "Only used by a skill that has an active window.")]
        [SerializeField] private string activeLabelFormat = "Active - {0}";

        private IGameplayHudViewModel _viewModel;

        // The hover text: the level's definition may name the skill differently from the button.
        private string LabelFormat => _viewModel != null
            ? _viewModel.GetSkillHudFormat(skillId, ready: false, fallback: labelFormat)
            : labelFormat;
        private bool _hovered;
        private bool _wasReady;
        private bool _wasActive;
        private int _shownSeconds = -1;

        // Set when the player fires this skill, spent when it announces itself ready. So a skill
        // sitting ready since the room loaded, or one just unlocked, says nothing - only one the
        // player has used and waited for calls out.
        private bool _armed;

        // The announcement on screen right now, and the unscaled moment it slides away. Unscaled
        // because it is feedback rather than anything happening in the room, like the pulse below.
        private bool _announcing;
        private bool _revealed;
        private float _announceUntil;

        private Tween _punch;
        private Tween _shake;
        private Vector3 _shakeRest;

        private Tween _pulse;
        private bool _pulsing;

        private RectTransform PunchTarget =>
            readyPunchTarget != null ? readyPunchTarget
            : circleFill != null ? circleFill.rectTransform
            : null;

        public void Initialize(IGameplayHudViewModel viewModel)
        {
            _viewModel = viewModel;

            // Heard here rather than polled: a cooldown running out is something this button can
            // see for itself, but whether the player ever cast the skill is not.
            _viewModel.SkillActivated += OnSkillActivated;

            RefreshOwned();
        }

        // Only this button's own skill arms it; the HUD raises the event for every skill there is.
        private void OnSkillActivated(SkillId id)
        {
            if (id == skillId)
                _armed = true;
        }

        /// <summary>
        /// Shows or hides the whole button by whether the skill is owned, and squares the ring and
        /// interactability to its current cooldown. Called on wire-up and whenever an upgrade is
        /// bought.
        /// </summary>
        public void RefreshOwned()
        {
            bool owned = _viewModel != null && _viewModel.IsSkillOwned(skillId);

            if (gameObject.activeSelf != owned)
                gameObject.SetActive(owned);

            if (!owned)
            {
                // A skill that just went un-owned (a cleared save, say) must not be left mid-pulse,
                // nor mid-announcement with a line about a skill the player no longer has.
                StopPulse();
                EndAnnouncement();

                // Nothing is owed to a skill that is not owned: whatever was armed belonged to the
                // game that has just been thrown away.
                _armed = false;
                return;
            }

            _wasReady = _viewModel.IsSkillReady(skillId);
            _wasActive = _viewModel.IsSkillActive(skillId);

            if (button != null)
                button.interactable = _wasReady;

            ApplyFill();
            ApplyActiveIndicator();
            RefreshLabel();
        }

        public void RefreshBinding()
        {
            if (_viewModel != null && _viewModel.IsSkillReady(skillId))
                RefreshLabel();
        }

        private void Update()
        {
            if (_viewModel == null)
                return;

            ApplyFill();

            bool ready = _viewModel.IsSkillReady(skillId);
            if (ready != _wasReady)
            {
                _wasReady = ready;

                if (button != null)
                    button.interactable = ready;

                if (ready)
                {
                    PlayReadyPunch();

                    // A used skill has earned its call-out. Not while the cursor is already on the
                    // button: the hover text says the same thing, and it would be talked over.
                    bool announce = _armed && !_hovered;
                    _armed = false;

                    if (announce)
                        StartAnnouncement();
                }
                else
                {
                    // Cast again while it was still announcing itself - the line is no longer true,
                    // so it goes rather than sitting out its two seconds.
                    EndAnnouncement();
                }

                // The label flips between the name and the countdown on this same edge, but only
                // matters while it is actually out; hidden, the next hover rebuilds it.
                if (_hovered)
                    RefreshLabel();
            }

            if (_announcing && Time.unscaledTime >= _announceUntil)
                EndAnnouncement();

            // The window closing is its own edge: the skill is not ready either side of it, so the
            // check above never sees it, and the label has to stop saying "active".
            bool active = _viewModel.IsSkillActive(skillId);
            if (active != _wasActive)
            {
                _wasActive = active;
                ApplyActiveIndicator();

                // Forces the next countdown tick to redraw: the number is about to mean a different
                // thing, and it may well be the same number it already shows.
                _shownSeconds = -1;
            }

            // The countdown only has to keep up while the player is watching it.
            if (!ready && _hovered)
                UpdateCountdown();

            UpdatePulse();
        }

        /// <summary>
        /// Shows the active marker for exactly as long as a timed skill is doing its work. A button
        /// with nothing wired here - every skill that acts in one go - is left entirely alone.
        /// </summary>
        private void ApplyActiveIndicator()
        {
            if (activeIndicator == null)
                return;

            bool active = _viewModel != null && _viewModel.IsSkillActive(skillId);
            if (activeIndicator.activeSelf != active)
                activeIndicator.SetActive(active);
        }

        /// <summary>
        /// Runs the attention pulse exactly while the view model says this skill wants noticing - a
        /// ready Levitate with set-mates nearby - and stops it the moment that stops being true.
        /// </summary>
        private void UpdatePulse()
        {
            bool shouldPulse = _viewModel != null && _viewModel.ShouldPulseSkill(skillId);

            if (shouldPulse)
                StartPulse();
            else
                StopPulse();
        }

        private void StartPulse()
        {
            if (_pulsing || pulseTarget == null)
                return;

            _pulsing = true;

            // A gentle, endless in-and-out. Unscaled so it keeps breathing even if something ever
            // slows the game clock; the pulse is pure feedback and does not ride game time.
            _pulse = Tween.Scale(
                pulseTarget, pulseScale, Mathf.Max(0.05f, pulsePeriod * 0.5f), Ease.InOutSine,
                cycles: -1, cycleMode: CycleMode.Yoyo, useUnscaledTime: true);
        }

        private void StopPulse()
        {
            if (!_pulsing)
                return;

            _pulsing = false;

            if (_pulse.isAlive)
                _pulse.Stop();

            if (pulseTarget != null)
                pulseTarget.localScale = Vector3.one;
        }

        public void OnPointerEnter(PointerEventData eventData)
        {
            _hovered = true;

            // The cursor takes the label over from any announcement: it now reads what hovering
            // always shows, and it stays out until the cursor leaves rather than timing out.
            _announcing = false;

            RefreshLabel();

            if (label != null)
                label.Show();
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            _hovered = false;
            _announcing = false;

            if (!_revealed && label != null)
                label.Hide();
        }

        /// <summary>See <see cref="HudPanelButton.SetLabelRevealed"/>.</summary>
        public void SetLabelRevealed(bool revealed)
        {
            if (_revealed == revealed)
                return;

            _revealed = revealed;

            if (label == null)
                return;

            if (_revealed)
            {
                // Whatever the label was in the middle of saying - a cooldown, a "ready" - is
                // replaced by what the button is for, which is the question the player is asking
                // by holding the button down.
                _announcing = false;
                RefreshLabel();
                label.Show();
                return;
            }

            if (!_hovered)
                label.Hide();
        }

        /// <summary>
        /// Slides the label out to say the skill is ready and which key casts it, for a moment.
        /// Only ever reached from the frame the cooldown ends on, for a skill the player has used.
        /// </summary>
        private void StartAnnouncement()
        {
            if (label == null)
                return;

            // A button with no announcement authored says the same thing its hover text does,
            // which is already the skill's name and its key - so there is always something to say.
            string hover = LabelFormat;
            string format = _viewModel.GetSkillHudFormat(
                skillId,
                ready: true,
                fallback: string.IsNullOrEmpty(readyAnnouncementFormat) ? null : readyAnnouncementFormat);
            if (string.IsNullOrEmpty(format))
                format = hover;

            label.SetText(LocalizedText.Format(format, _viewModel.GetSkillKeyDisplay(skillId)));

            // The countdown must not believe it has already drawn whatever number comes next.
            _shownSeconds = -1;

            _announcing = true;
            _announceUntil = Time.unscaledTime + readyAnnouncementDuration;

            label.Show();
        }

        /// <summary>
        /// Takes the announcement back down. A no-op when none is up, and it leaves a hovered label
        /// alone - the cursor has already taken it over.
        /// </summary>
        private void EndAnnouncement()
        {
            if (!_announcing)
                return;

            _announcing = false;

            if (!_hovered && !_revealed && label != null)
                label.Hide();
        }

        // The click is read here rather than off the button because a skill on cooldown is left
        // un-interactable, and an un-interactable button never raises its own click - but the flinch
        // is the whole point of clicking it too early, so the press still has to be heard.
        public void OnPointerClick(PointerEventData eventData)
        {
            if (eventData.button != PointerEventData.InputButton.Left || _viewModel == null)
                return;

            if (_viewModel.IsSkillReady(skillId))
                _viewModel.TryActivateSkill(skillId);
            else
                PlayNotReadyShake();
        }

        private void ApplyFill()
        {
            if (circleFill == null)
                return;

            // Normalized is one when the cooldown starts and zero when it ends; the ring shows the
            // opposite, filling up as the wait runs down.
            circleFill.fillAmount = 1f - _viewModel.GetSkillCooldownNormalized(skillId);
        }

        private void RefreshLabel()
        {
            if (label == null)
                return;

            if (_viewModel.IsSkillReady(skillId))
            {
                label.SetText(LocalizedText.Format(LabelFormat, _viewModel.GetSkillKeyDisplay(skillId)));
                _shownSeconds = -1;
            }
            else
            {
                UpdateCountdown();
            }
        }

        /// <summary>
        /// The number under the cursor while the skill cannot be fired. A timed skill counts its
        /// own window down first and says so, then falls back to the plain cooldown behind it - so
        /// the label reads "still working" and "still waiting" as two different things rather than
        /// running one long number through both.
        /// </summary>
        private void UpdateCountdown()
        {
            if (label == null)
                return;

            bool active = _viewModel.IsSkillActive(skillId);

            int seconds = Mathf.CeilToInt(active
                ? _viewModel.GetSkillActiveRemaining(skillId)
                : _viewModel.GetSkillCooldownRemaining(skillId));

            if (seconds == _shownSeconds)
                return;

            _shownSeconds = seconds;
            string time = FormatCooldown(seconds);
            label.SetText(active ? LocalizedText.Format(activeLabelFormat, time) : time);
        }

        // 1:30 over a minute, just the seconds under it.
        private static string FormatCooldown(int totalSeconds)
        {
            if (totalSeconds >= 60)
            {
                int minutes = totalSeconds / 60;
                int seconds = totalSeconds % 60;
                return $"{minutes}:{seconds:00}";
            }

            return totalSeconds.ToString();
        }

        private void PlayReadyPunch()
        {
            RectTransform target = PunchTarget;
            if (target == null)
                return;

            if (_punch.isAlive)
            {
                _punch.Stop();
                target.localScale = Vector3.one;
            }

            _punch = Tween.PunchScale(target, readyPunch, readyPunchDuration, readyPunchFrequency);
        }

        private void PlayNotReadyShake()
        {
            RectTransform target = PunchTarget;
            if (target == null)
                return;

            // Rest captured while still and restored before a re-triggered shake, so a mashed button
            // whose flinch is cut short never leaves the ring adrift.
            if (_shake.isAlive)
            {
                _shake.Stop();
                target.localPosition = _shakeRest;
            }
            else
            {
                _shakeRest = target.localPosition;
            }

            _shake = Tween.ShakeLocalPosition(target, notReadyShake, notReadyShakeDuration, notReadyShakeFrequency);
        }

        private void OnDestroy()
        {
            if (_viewModel != null)
                _viewModel.SkillActivated -= OnSkillActivated;

            if (_punch.isAlive)
                _punch.Stop();

            if (_shake.isAlive)
                _shake.Stop();

            if (_pulse.isAlive)
                _pulse.Stop();
        }
    }
}
