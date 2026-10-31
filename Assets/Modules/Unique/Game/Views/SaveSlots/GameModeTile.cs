using System;
using System.Collections;
using System.Text;
using PrimeTween;
using RoboRyanTron.SearchableEnum;
using UnityEngine;
using UnityEngine.Localization;
using UnityEngine.Localization.Settings;
using TMPro;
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

        // Both always on the tile, not in the hover-only description: a warning the player only
        // meets by pointing at the thing it warns about has not warned anybody.
        private const string HiddenCardsText = "Cards don't show what they are until you pick them up";
        private const string ChallengeText = "Hard challenge";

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

        [Header("Cascade")]
        [Tooltip("The gap between one rule appearing and the next. Small - the list should read " +
                 "as arriving, not as being waited for.")]
        [SerializeField, Min(0f)] private float lineStagger = 0.045f;

        [Tooltip("How long one rule takes to settle.")]
        [SerializeField, Min(0.01f)] private float lineDuration = 0.16f;

        [Tooltip("How much larger a rule starts before it drops to size. This is the whole of " +
                 "the juice: a line that only fades reads as a fade, a line that settles reads " +
                 "as landing.")]
        [SerializeField, Range(1f, 1.8f)] private float linePopScale = 1.16f;

        [Tooltip("How long the hidden-cards row takes once the rules have finished.")]
        [SerializeField, Min(0.01f)] private float rowDuration = 0.2f;

        [SerializeField, Range(1f, 1.8f)] private float rowPopScale = 1.12f;

        [Header("The hidden-card challenge")]
        [Tooltip("Ticking this starts the game with every card in the room hidden until it is " +
                 "picked up. Optional: a tile without one simply cannot offer the challenge. It " +
                 "is a child of the tile and takes its own clicks, so ticking the box does not " +
                 "also start the game - which is the one thing that must be true of anything " +
                 "placed on a tile, since the tile itself is the Start button.")]
        [SerializeField] private Toggle hiddenCardsToggle;

        [Tooltip("What the box says. Written from code, so no LocalizeStringEvent on it.")]
        [SerializeField] private VText hiddenCardsLabel;

        [Tooltip("The warning that this is a hard way to play. Always visible, unlike the bullet " +
                 "list, which only appears on hover - a warning nobody sees until they point at " +
                 "the tile is not a warning. Written from code.")]
        [SerializeField] private VText challengeLabel;

        /// <summary>The tile was clicked. The popup decides what that means.</summary>
        public event Action<GameModeTile> Clicked;

        /// <summary>The pad's focus arrived on the tile. Only ever raised on a pad.</summary>
        public event Action<GameModeTile> Focused;

        /// <summary>
        /// Whether this tile would start its game with the cards hidden.
        ///
        /// Read from the box itself rather than kept in a field beside it. That is what makes a
        /// box ticked in the prefab count the moment the popup opens: there is no second copy of
        /// the answer needing to be initialised, and none to go stale. It also keeps the two
        /// tiles apart - each one describes the game it starts in full, so Discovery's box says
        /// nothing about Classic's.
        /// </summary>
        public bool HiddenCards => hiddenCardsToggle != null && hiddenCardsToggle.isOn;

        [NonSerialized] private bool _hovered;
        [NonSerialized] private bool _focused;
        [NonSerialized] private Tween _descriptionTween;
        [NonSerialized] private Tween _darkeningTween;

        // Added at runtime rather than authored, so tiles that have been arranged by hand are
        // not disturbed by needing a new component on them.
        [NonSerialized] private CanvasGroup _rowGroup;

        [NonSerialized] private Coroutine _cascade;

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

            // The row has to fade with the description now, and a CanvasGroup is the only way to
            // fade a Toggle and its labels as one thing. Added here rather than authored, so no
            // tile has to be rebuilt to gain it.
            if (hiddenCardsToggle != null)
            {
                _rowGroup = hiddenCardsToggle.GetComponent<CanvasGroup>()
                            ?? hiddenCardsToggle.gameObject.AddComponent<CanvasGroup>();
            }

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

            if (hiddenCardsLabel != null)
                hiddenCardsLabel.SetText(LocalizedText.Get(HiddenCardsText));

            if (challengeLabel != null)
                challengeLabel.SetText(LocalizedText.Get(ChallengeText));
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
            StopCascade();

            if (darkening != null)
                _darkeningTween = FadeGraphic(darkening, lit ? darkenedAlpha : 0f, duration);

            if (!lit)
            {
                // Out all together and quickly. A cascade on the way out would mean waiting to
                // stop looking at something, which nobody asked for.
                if (description != null)
                    _descriptionTween = FadeGroup(description, 0f, duration);

                SetRowShown(0f, rowPopScale);
                return;
            }

            // The group is opened at once and the lines carry the fade themselves, one after
            // another. Fading the group as well would be fading a fade.
            if (description != null)
                description.alpha = 1f;

            if (isActiveAndEnabled)
                _cascade = StartCoroutine(CascadeIn());
            else
                FinishCascadeInstantly();
        }

        /// <summary>
        /// The hidden-cards row arriving first, and then the rules one at a time, each dropping
        /// to size as it lands.
        ///
        /// Driven by moving the label's own vertices rather than by splitting the list into one
        /// object per line. That matters here: these tiles have been positioned by hand, and a
        /// layout group stacking separate labels would move what somebody already placed. This
        /// touches nothing but the mesh the text was going to build anyway.
        /// </summary>
        private IEnumerator CascadeIn()
        {
            SetRowShown(0f, rowPopScale);

            TMP_Text label = bulletsLabel;
            TMP_TextInfo info = null;
            TMP_MeshInfo[] authored = null;
            int lines = 0;

            if (label != null)
            {
                label.ForceMeshUpdate();

                info = label.textInfo;
                lines = Mathf.Max(1, info.lineCount);

                // The layout as TMP built it, kept aside so each frame scales from the original
                // rather than from the previous frame, which has already been scaled.
                authored = info.CopyMeshInfoVertexData();

                // Put the rules out of sight before anything is shown. Without this they would
                // be left standing from the last time the tile was lit, and the row would arrive
                // over a list that was already there - which is the opposite of arriving first.
                ApplyCascade(label, info, authored, lines, 0f);
            }

            for (float elapsed = 0f; elapsed < rowDuration; elapsed += Time.unscaledDeltaTime)
            {
                float settled = Settle(elapsed / rowDuration);
                SetRowShown(settled, Mathf.Lerp(rowPopScale, 1f, settled));
                yield return null;
            }

            SetRowShown(1f, 1f);

            if (label != null)
            {
                float total = (lines - 1) * lineStagger + lineDuration;

                for (float elapsed = 0f; elapsed < total; elapsed += Time.unscaledDeltaTime)
                {
                    ApplyCascade(label, info, authored, lines, elapsed);
                    yield return null;
                }

                ApplyCascade(label, info, authored, lines, total);
            }

            _cascade = null;
        }

        private void ApplyCascade(TMP_Text label, TMP_TextInfo info, TMP_MeshInfo[] authored,
                                  int lines, float time)
        {
            for (int line = 0; line < lines; line++)
            {
                TMP_LineInfo lineInfo = info.lineInfo[line];

                float settled = Settle(Mathf.Clamp01((time - line * lineStagger) / lineDuration));
                float scale = Mathf.Lerp(linePopScale, 1f, settled);
                var alpha = (byte)Mathf.RoundToInt(settled * 255f);

                // Grown from the line own left edge and its middle, so it settles downward and
                // inward and never leaves the margin the list is aligned to.
                var pivot = new Vector3(lineInfo.lineExtents.min.x,
                                        (lineInfo.ascender + lineInfo.descender) * 0.5f, 0f);

                int last = Mathf.Min(lineInfo.lastCharacterIndex, info.characterCount - 1);

                for (int c = lineInfo.firstCharacterIndex; c <= last; c++)
                {
                    TMP_CharacterInfo character = info.characterInfo[c];
                    if (!character.isVisible)
                        continue;

                    int mesh = character.materialReferenceIndex;
                    int vertex = character.vertexIndex;

                    Vector3[] moved = info.meshInfo[mesh].vertices;
                    Vector3[] original = authored[mesh].vertices;
                    Color32[] colours = info.meshInfo[mesh].colors32;

                    for (int corner = 0; corner < 4; corner++)
                    {
                        moved[vertex + corner] = pivot + (original[vertex + corner] - pivot) * scale;
                        colours[vertex + corner].a = alpha;
                    }
                }
            }

            label.UpdateVertexData(TMP_VertexDataUpdateFlags.Vertices
                                   | TMP_VertexDataUpdateFlags.Colors32);
        }

        /// <summary>Quick at first and easing to a stop - the shape of something landing.</summary>
        private static float Settle(float t)
        {
            t = Mathf.Clamp01(t);
            return 1f - (1f - t) * (1f - t);
        }

        private void SetRowShown(float alpha, float scale)
        {
            if (_rowGroup == null)
                return;

            _rowGroup.alpha = alpha;

            // It takes its own clicks as soon as it can be seen at all. The tile underneath is
            // the Start button, so a half-visible row letting a click through would start a game
            // when the player meant to tick a box.
            _rowGroup.blocksRaycasts = alpha > 0.01f;
            _rowGroup.interactable = alpha > 0.01f;
            _rowGroup.transform.localScale = Vector3.one * scale;
        }

        private void StopCascade()
        {
            if (_cascade == null)
                return;

            StopCoroutine(_cascade);
            _cascade = null;
        }

        /// <summary>
        /// Everything at once, for when there is nobody to watch it arrive - a tile lit while its
        /// page is switched off, which is how a pad focus can land.
        /// </summary>
        private void FinishCascadeInstantly()
        {
            if (bulletsLabel != null)
                bulletsLabel.ForceMeshUpdate();

            SetRowShown(1f, 1f);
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

            StopCascade();

            if (description != null)
                description.alpha = 0f;

            if (darkening != null)
                SetAlpha(darkening, 0f);

            SetRowShown(0f, rowPopScale);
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
