using System;
using CardsChaos.Cards;
using PrimeTween;
using RoboRyanTron.SearchableEnum;
using UnityEngine;
using UnityEngine.Localization;
using UnityEngine.Localization.Settings;
using UnityEngine.UI;
using Vesolovsky.Core.UISystem.UIComponents;
using Vesolovsky.Core.Localization;
using Vesolovsky.Game.Localization;

namespace Vesolovsky.Game.Views.Album
{
    /// <summary>
    /// One set in the list down the album's left-hand side: its name, its icon, and how far
    /// through it the player is.
    ///
    /// The button knows which set it stands for and nothing about the album beyond that - which
    /// one is open, and what happens on a click, are the view's business.
    /// </summary>
    [AddComponentMenu("CardsChaos/Album/Set Button")]
    public class AlbumSetButton : MonoBehaviour
    {
        [SerializeField] private VButton button;
        [SerializeField] private VText setName;
        [SerializeField] private VText progressText;

        [Tooltip("The set's icon. Always shown.")]
        [SerializeField] private Image icon;

        [Tooltip("The darker copy that sits over the icon to give it depth. Always shown.")]
        [SerializeField] private Image iconInnerShadow;

        [Tooltip("Lights up on the open set and fades out again when another one is opened. " +
                 "This is the only thing marking which set the grid is currently showing.")]
        [SerializeField] private Image innerGlow;

        [Header("Selection glow")]
        [SerializeField, Range(0f, 1f)] private float selectedAlpha = 1f;

        [Tooltip("Faster in than out: the set the player just asked for should answer at once, " +
                 "while the one they left can afford to die down behind them.")]
        [SerializeField] private float fadeInDuration = 0.15f;
        [SerializeField] private float fadeOutDuration = 0.3f;
        [SerializeField, SearchableEnum] private Ease fadeEase = Ease.OutQuad;

        [Header("Hand pulse")]
        [Tooltip("What breathes while the player holds a card from this set - the \"Set sense\" " +
                 "upgrade. Best a parent holding both the icon and its inner shadow, so the two " +
                 "move together. Left empty it falls back to the icon alone.")]
        [SerializeField] private RectTransform pulseTarget;

        [Tooltip("Peak scale of the breath. Meant to be noticed out of the corner of the eye, not " +
                 "to pull the eye off the page - keep it small.")]
        [SerializeField] private Vector3 pulseScale = new Vector3(1.06f, 1.06f, 1f);

        [Tooltip("Seconds for one full breath in-and-out. Shared by every button, and the phase is " +
                 "read off the clock rather than counted from when each one started, so they all " +
                 "breathe together however many join in or drop out.")]
        [SerializeField] private float pulsePeriod = 1.1f;

        [Tooltip("The colour the icon takes while the set is being marked - the album's warm gold. " +
                 "Only the icon; the inner shadow keeps its own colour so the depth survives.")]
        [SerializeField] private Color pulseIconColor = new Color(0.765f, 0.573f, 0.345f, 1f);

        [Header("Discovered")]
        [Tooltip("Discovery games only. Seconds for the glow to come up when the category first " +
                 "appears; it goes back down over the same time. A one-off flash, not a badge - " +
                 "nothing is left marking the category once it has been noticed.")]
        [SerializeField, Min(0f)] private float discoveredFlashDuration = 0.3f;

        [Tooltip("The kick the whole row takes as it appears, alongside the flash.")]
        [SerializeField] private Vector3 discoveredPunch = new Vector3(0.08f, 0.08f, 0f);

        [SerializeField, Min(0f)] private float discoveredPunchDuration = 0.35f;

        private Action<AlbumSetButton> _clicked;

        // The player's "translate set names" setting, as it stood when this button was bound.
        private bool _translateName;
        private Tween _glowTween;

        // Whether this is the open set, as last stated by the album - so the one-off "discovered"
        // flash knows not to take the glow away from the set the spread is showing. NonSerialized
        // like the punch below: it is runtime state, and a row left "selected" by one play session
        // must not carry that into the next across a domain reload.
        [NonSerialized] private bool _selected;

        [NonSerialized] private Tween _punchTween;

        private bool _pulsing;

        // The icon's authored colour, captured before anything can tint it so the way back is
        // whatever the prefab was drawn with rather than an assumed white.
        private Color _iconRestColor = Color.white;

        private RectTransform PulseTarget =>
            pulseTarget != null ? pulseTarget
            : icon != null ? icon.rectTransform
            : null;

        /// <summary>The set this button opens. Null until <see cref="Bind"/> has run.</summary>
        public CardSetDefinition Set { get; private set; }

        /// <summary>
        /// Where a ring drawn "on this row" should sit - the icon, which is the part of the row the
        /// eye goes to first. The album's pad reorder fills its hold ring here. Falls back to the
        /// whole row when the prefab has neither a pulse target nor an icon.
        /// </summary>
        public RectTransform RingAnchor
        {
            get
            {
                RectTransform target = PulseTarget;
                return target != null ? target : (RectTransform)transform;
            }
        }

        /// <summary>
        /// Points the button at a set. <paramref name="translateName"/> carries the player's
        /// "translate set names" setting down from the album, which owns the settings service -
        /// a button on a prefab has no business asking for one of its own.
        /// </summary>
        public void Bind(CardSetDefinition set, Action<AlbumSetButton> clicked, bool translateName)
        {
            Set = set;
            _clicked = clicked;
            _translateName = translateName;

            ApplySetName();

            ApplyIcon(icon, set.Icon);
            ApplyIcon(iconInnerShadow, set.IconInnerShadow);

            button.Bind(OnClicked);
            SetSelected(false, immediately: true);
        }

        /// <summary>
        /// Re-states the "translate set names" setting and rewrites the name if it moved. The album
        /// calls this when the player changes the setting, so the list answers at once rather than
        /// on the next time it is opened.
        /// </summary>
        public void SetTranslateName(bool translateName)
        {
            if (_translateName == translateName) return;

            _translateName = translateName;
            ApplySetName();
        }

        /// <summary>
        /// Updates the "X / Y". Y is fixed by the set, so only the filed count is passed in.
        /// </summary>
        public void SetProgress(int filed)
        {
            if (Set == null)
            {
                Debug.LogError($"[{nameof(AlbumSetButton)}] Progress set before Bind.", this);
                return;
            }

            progressText.SetText($"{filed} / {Set.CardCount}");
        }

        public void SetSelected(bool selected, bool immediately = false)
        {
            _selected = selected;

            float target = selected ? selectedAlpha : 0f;

            if (_glowTween.isAlive)
                _glowTween.Stop();

            if (immediately)
            {
                SetGlowAlpha(target);
                return;
            }

            // Skipped rather than tweened to where it already is: PrimeTween warns about a
            // redundant end value, and rebuilding the set list re-asserts every button's state.
            if (Mathf.Approximately(innerGlow.color.a, target))
                return;

            _glowTween = Tween.Alpha(
                innerGlow, target, selected ? fadeInDuration : fadeOutDuration, fadeEase);
        }

        /// <summary>
        /// The one-time "you found this" a category gets as it appears in a Discovery game: the
        /// glow flashes up and back down, and the row gives a small kick. Returns how long that takes
        /// from now, delay included, so the album knows when its reveal is over.
        ///
        /// The flash rides on the same tween handle the selection glow uses, which is what keeps the
        /// two from fighting: opening this set mid-flash stops the flash and fades the glow up to
        /// stay, exactly as opening any set does. And it is skipped on the set that is already open,
        /// whose glow means "this is the spread you are looking at" and must not be blinked away.
        /// </summary>
        public float PlayDiscoveredHighlight(float delay)
        {
            delay = Mathf.Max(0f, delay);
            float flash = 0f;

            if (!_selected && innerGlow != null && discoveredFlashDuration > 0f)
            {
                if (_glowTween.isAlive)
                    _glowTween.Stop();

                SetGlowAlpha(0f);

                // Up and back down again as one tween, so a single Stop - from SetSelected - ends
                // the whole flash rather than leaving half of a sequence behind it.
                _glowTween = Tween.Alpha(
                    innerGlow, 0f, selectedAlpha, discoveredFlashDuration, Ease.OutQuad,
                    cycles: 2, cycleMode: CycleMode.Yoyo, startDelay: delay,
                    useUnscaledTime: true);

                flash = discoveredFlashDuration * 2f;
            }

            float punch = 0f;

            if (discoveredPunchDuration > 0f && discoveredPunch != Vector3.zero)
            {
                if (_punchTween.isAlive)
                    _punchTween.Stop();

                transform.localScale = Vector3.one;

                _punchTween = Tween.PunchScale(
                    transform, discoveredPunch, discoveredPunchDuration, startDelay: delay,
                    useUnscaledTime: true);

                punch = discoveredPunchDuration;
            }

            return delay + Mathf.Max(flash, punch);
        }

        /// <summary>
        /// Starts or stops the breath that marks a set the player is carrying a card from, and the
        /// gold the icon wears while it does. Stated rather than toggled - the view re-asserts every
        /// button whenever the hand changes - so asking for what is already running is a no-op.
        /// </summary>
        public void SetPulsing(bool pulsing)
        {
            if (_pulsing == pulsing)
                return;

            _pulsing = pulsing;

            if (icon != null)
                icon.color = pulsing ? pulseIconColor : _iconRestColor;

            if (!pulsing)
            {
                RectTransform target = PulseTarget;
                if (target != null)
                    target.localScale = Vector3.one;
            }
        }

        /// <summary>
        /// Drives the breath from the clock rather than from a tween started when this button began
        /// pulsing. That is the whole point: several sets light up at once and more join as the hand
        /// changes, and a tween each would have every one of them breathing on its own beat. Read off
        /// a shared time instead, they are in step by construction - including a button that starts
        /// halfway through a breath, which simply picks the wave up where everyone else is.
        ///
        /// Unscaled, so the album keeps breathing behind anything that stops the game clock.
        /// </summary>
        private void Update()
        {
            if (!_pulsing)
                return;

            RectTransform target = PulseTarget;
            if (target == null)
                return;

            float period = Mathf.Max(0.05f, pulsePeriod);

            // A raised cosine over the period: rests at 1, eases up to the peak at the half-way
            // point and back, which is the same shape a yoyoed InOutSine tween traces.
            float phase = (1f - Mathf.Cos(Time.unscaledTime / period * 2f * Mathf.PI)) * 0.5f;

            target.localScale = Vector3.LerpUnclamped(Vector3.one, pulseScale, phase);
        }

        private void OnClicked() => _clicked?.Invoke(this);

        private void SetGlowAlpha(float alpha)
        {
            Color color = innerGlow.color;
            color.a = alpha;
            innerGlow.color = color;
        }

        /// <summary>
        /// A set whose art has not been drawn yet has no sprite, and an Image with no sprite
        /// draws a solid white box. Switching the graphic off instead leaves an honest gap.
        /// </summary>
        private static void ApplyIcon(Image image, Sprite sprite)
        {
            image.sprite = sprite;
            image.enabled = sprite != null;
        }

        // Captured here rather than in Bind: the buttons are freshly instantiated each time the list
        // is built, so this is the prefab's own colour and never a tint left over from a past pulse.
        private void Awake()
        {
            if (icon != null)
                _iconRestColor = icon.color;
        }

        private void OnEnable()
        {
            LocalizationSettings.SelectedLocaleChanged += OnLocaleChanged;
        }

        private void OnDisable()
        {
            LocalizationSettings.SelectedLocaleChanged -= OnLocaleChanged;
        }

        private void OnDestroy()
        {
            if (_glowTween.isAlive)
                _glowTween.Stop();

            if (_punchTween.isAlive)
                _punchTween.Stop();
        }

        // The set list is built once when the album opens, so a language changed while it is on
        // screen would otherwise leave every button reading the old one until the album is reopened.
        private void OnLocaleChanged(Locale locale) => ApplySetName();

        /// <summary>
        /// Writes the set's name, English plus its translation where there is one - see
        /// <see cref="CardSetDisplayName"/>. Safe before <see cref="Bind"/>, so the locale callback
        /// does not have to care whether this button has been bound yet.
        /// </summary>
        private void ApplySetName()
        {
            if (Set == null || setName == null) return;

            setName.SetText(CardSetDisplayName.For(Set, _translateName));
        }
    }
}
