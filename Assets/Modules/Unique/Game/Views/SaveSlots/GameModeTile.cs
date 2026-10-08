using System;
using System.Text;
using PrimeTween;
using RoboRyanTron.SearchableEnum;
using UnityEngine;
using UnityEngine.Localization;
using UnityEngine.Localization.Settings;
using UnityEngine.UI;
using Vesolovsky.Core.Localization;
using Vesolovsky.Core.UISystem.UIComponents;
using Vesolovsky.Game.Services.Save;

namespace Vesolovsky.Game.Views
{
    /// <summary>
    /// One game mode on the slot popup's second page: a photo with the mode's name on it, and a
    /// click - or A - that starts the game in that mode at once. There is no separate Start button;
    /// the tile is the choice.
    ///
    /// What the mode actually means is kept off the tile until the player shows interest: while the
    /// cursor is on it, or the pad's focus is, the photo darkens and a short list of what is
    /// different fades in over it. Hover and focus are tracked apart and the description stays up
    /// while either holds, the same way <see cref="ButtonHoverHighlight"/> does - a focused tile
    /// must not go dark the moment a cursor slides off it. On a pad the tile the focus starts on
    /// shows its description straight away; on a mouse nothing shows until the cursor arrives.
    ///
    /// The description is built here rather than authored, one bullet per line with a hanging
    /// indent, so a line long enough to wrap lines up under its own text instead of under the
    /// bullet. The bullet glyph has to come from the Body font role: the Display face has no U+2022
    /// and would draw a box. The fades run on unscaled time, like everything else in the menu.
    ///
    /// Expected object layout - the root is this component and the button:
    /// <code>
    /// ModeTile            &lt;- Image (raycast target) + VButton + GameModeTile (+ HoverScaleEffect)
    ///   Photo             &lt;- Image, the mode's picture, stretched over the tile
    ///   Darkening         &lt;- Image, black, stretched; authored at alpha 0
    ///   Name              &lt;- VText, the mode's name, always visible (Display role is fine)
    ///   Description       &lt;- CanvasGroup, authored at alpha 0, interactable and raycasts off
    ///     Bullets         &lt;- VText, Body font role, rich text on
    /// </code>
    /// </summary>
    [AddComponentMenu("CardsChaos/Save Slots/Game Mode Tile")]
    public class GameModeTile : MonoBehaviour
    {
        // The English is the string table's lookup key (see LocalizedText), so each line has to
        // match its row's English column exactly.
        private static readonly string[] ClassicBullets =
        {
            "Every category is in the album from the start",
            "Categories are listed alphabetically",
            "Every achievement can be earned",
        };

        private static readonly string[] DiscoveryBullets =
        {
            "The album starts with no categories",
            "Open the album with a card in hand to discover its category",
            "Arrange the categories in any order you like",
            "The A-to-Z achievement can't be earned",
        };

        // A bullet, then the rest of the line indented past it. TMP's indent holds for every
        // wrapped line until it is closed, which is what gives the list its hanging indent, and it
        // is measured from the start of the line - so how wide the bullet is never moves the text.
        //
        // The bullet is set in bold. Montserrat's regular U+2022 is 0.15em across, which at the
        // tile's size reads as a stray middle dot; the bold one is 0.25em, a proper bullet, and
        // still sits on the middle of the x-height. Bold rather than a <size> tag: a bigger size
        // raises the ascender and descender of the whole line it is on, which pushes each
        // bullet's first line away from its own wrapped lines and makes the spacing uneven (and
        // auto-size then shrinks everything to fit). Montserrat Bold has exactly Regular's line
        // metrics, so nothing moves. It is still the Body font: TMP takes the bold from Regular's
        // own weight table - the same face the BodyBold role uses - and a Body font with no bold
        // weight (the CJK ones) gets TMP's faux bold, a slightly fuller dot.
        private const string BulletOpen = "<b>\u2022</b><indent=1.2em>";
        private const string BulletClose = "</indent>";

        [Tooltip("Which mode this tile starts. One tile per mode; the popup starts the pad's " +
                 "focus on Classic.")]
        [SerializeField, SearchableEnum] private GameMode mode = GameMode.Classic;

        [Tooltip("The tile's button - the whole tile is the click target.")]
        [SerializeField] private VButton button;

        [Tooltip("Optional. The mode's picture. Switched off when it has no sprite, so a tile still " +
                 "waiting for its art does not draw a white box.")]
        [SerializeField] private Image photo;

        [Tooltip("Laid over the photo and faded up while the tile is hovered or focused, so the " +
                 "description reads over any picture. Author it black at alpha 0.")]
        [SerializeField] private Graphic darkening;

        [Tooltip("How dark the photo goes behind the description: the darkening's alpha while lit.")]
        [SerializeField, Range(0f, 1f)] private float darkenedAlpha = 0.7f;

        [Tooltip("The mode's name, always shown. Written from code - no LocalizeStringEvent on " +
                 "this label.")]
        [SerializeField] private VText nameLabel;

        [Tooltip("Faded in while the tile is hovered or focused. Author it at alpha 0, with " +
                 "interactable and blocks raycasts off.")]
        [SerializeField] private CanvasGroup description;

        [Tooltip("The bullet list, written from code. Must use the Body font role - the Display " +
                 "font has no bullet glyph. No LocalizeStringEvent on this label.")]
        [SerializeField] private VText bulletsLabel;

        [Tooltip("Faster in than out, so the tile answers at once and settles gently.")]
        [SerializeField] private float fadeInDuration = 0.18f;

        [SerializeField] private float fadeOutDuration = 0.25f;

        [SerializeField, SearchableEnum] private Ease fadeEase = Ease.OutQuad;

        /// <summary>The tile was clicked. The popup decides what that means.</summary>
        public event Action<GameModeTile> Clicked;

        /// <summary>The pad's focus arrived on the tile. Only ever raised on a pad.</summary>
        public event Action<GameModeTile> Focused;

        [NonSerialized] private bool _hovered;
        [NonSerialized] private bool _focused;
        [NonSerialized] private Tween _descriptionTween;
        [NonSerialized] private Tween _darkeningTween;

        public GameMode Mode => mode;

        public Selectable Button => button;

        private bool ShouldBeLit => _hovered || _focused;

        private void Awake()
        {
            if (button != null)
                button.Bind(OnClicked);
            else
                Debug.LogError($"[{nameof(GameModeTile)}] '{name}' has no {nameof(VButton)}, so " +
                               "its mode can never be picked.", this);

            // An Image with no sprite draws a white rectangle, which on a tile reads as a broken
            // picture rather than as no picture.
            if (photo != null)
                photo.enabled = photo.sprite != null;

            SnapOff();

            // For the tile's whole life rather than while it is enabled: the page it sits on is
            // switched off whenever the slots are up, and a language changed then would otherwise
            // leave it in the old one.
            LocalizationSettings.SelectedLocaleChanged += OnSelectedLocaleChanged;
            Refresh();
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

            // Snapped off rather than left mid-fade: the page is switched off once it has faded
            // out, and a tile hidden while lit would come back lit with nobody pointing at it.
            SnapOff();
        }

        private void OnDestroy()
        {
            LocalizationSettings.SelectedLocaleChanged -= OnSelectedLocaleChanged;
            StopTweens();
        }

        /// <summary>Writes the name and the bullet list in the current language.</summary>
        public void Refresh()
        {
            if (nameLabel != null)
                nameLabel.SetText(GameModeNames.Localized(mode));

            if (bulletsLabel != null)
                bulletsLabel.SetText(BuildBullets(mode));
        }

        private static string BuildBullets(GameMode gameMode)
        {
            string[] lines = gameMode == GameMode.Discovery ? DiscoveryBullets : ClassicBullets;

            var builder = new StringBuilder();

            for (int i = 0; i < lines.Length; i++)
            {
                if (i > 0)
                    builder.Append('\n');

                builder.Append(BulletOpen)
                    .Append(LocalizedText.Get(lines[i]))
                    .Append(BulletClose);
            }

            return builder.ToString();
        }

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

            Focused?.Invoke(this);
        }

        private void OnDeselected()
        {
            _focused = false;
            ApplyLit();
        }

        private void ApplyLit()
        {
            bool lit = ShouldBeLit;
            float duration = lit ? fadeInDuration : fadeOutDuration;

            StopTweens();

            if (description != null)
                _descriptionTween = FadeGroup(description, lit ? 1f : 0f, duration);

            if (darkening != null)
                _darkeningTween = FadeGraphic(darkening, lit ? darkenedAlpha : 0f, duration);
        }

        private Tween FadeGroup(CanvasGroup group, float alpha, float duration)
        {
            if (duration <= 0f || Mathf.Approximately(group.alpha, alpha))
            {
                group.alpha = alpha;
                return default;
            }

            return Tween.Alpha(group, alpha, duration, fadeEase, useUnscaledTime: true);
        }

        private Tween FadeGraphic(Graphic graphic, float alpha, float duration)
        {
            if (duration <= 0f || Mathf.Approximately(graphic.color.a, alpha))
            {
                SetAlpha(graphic, alpha);
                return default;
            }

            return Tween.Alpha(graphic, alpha, duration, fadeEase, useUnscaledTime: true);
        }

        /// <summary>Puts the tile back to rest at once - photo clear, description gone.</summary>
        private void SnapOff()
        {
            _hovered = false;
            _focused = false;

            StopTweens();

            if (description != null)
                description.alpha = 0f;

            if (darkening != null)
                SetAlpha(darkening, 0f);
        }

        private void StopTweens()
        {
            if (_descriptionTween.isAlive)
                _descriptionTween.Stop();

            if (_darkeningTween.isAlive)
                _darkeningTween.Stop();
        }

        private static void SetAlpha(Graphic graphic, float alpha)
        {
            Color color = graphic.color;
            color.a = alpha;
            graphic.color = color;
        }

        private void OnClicked() => Clicked?.Invoke(this);

        private void OnSelectedLocaleChanged(Locale locale) => Refresh();
    }
}
