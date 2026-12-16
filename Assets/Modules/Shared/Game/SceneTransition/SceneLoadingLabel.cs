using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Vesolovsky.Core.Localization;

namespace Vesolovsky.Game
{
    /// <summary>
    /// The small "Loading..." line in the bottom-right corner while a scene change has the screen
    /// covered. A load that takes a while - level 2 in the editor, a slow disk - otherwise leaves the
    /// player looking at a black screen with nothing to say the game is still alive.
    ///
    /// Owned by <see cref="SceneTransition"/>, which raises it once the wipe has closed and lowers it
    /// as the wipe starts to open. It waits a moment before it shows, so a quick load that is over
    /// before anyone could read it never flashes it at all.
    ///
    /// Built in code on its own overlay canvas, one step above the transition's, so it sits on top
    /// of the black. The text itself is an instance of the shared VText prefab, which brings the
    /// localized font with it (the body font is swapped per language - CJK and Cyrillic included).
    /// Everything runs on unscaled time: a change started from a paused game still animates.
    /// </summary>
    public class SceneLoadingLabel : MonoBehaviour
    {
        private const string EnglishText = "Loading";
        private const int MaxDots = 3;

        private TMP_Text _label;
        private CanvasGroup _group;

        private float _delay;
        private float _fadeSeconds;
        private float _dotSeconds;

        private bool _wanted;
        private float _shownFor;
        private float _dotTimer;
        private int _dots;
        private readonly StringBuilder _builder = new StringBuilder(64);

        /// <summary>
        /// Builds the label under <paramref name="parent"/>, hidden. Returns null - and the scene
        /// change simply goes without it - if there is no text prefab to build it from.
        /// </summary>
        public static SceneLoadingLabel Create(Transform parent, TMP_Text textPrefab, int sortingOrder,
            float fontSize, Color color, Vector2 margin, float delay, float fadeSeconds, float dotSeconds)
        {
            if (textPrefab == null)
                return null;

            var root = new GameObject("SceneLoadingLabel", typeof(RectTransform));
            root.transform.SetParent(parent, false);

            var canvas = root.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = sortingOrder;

            // Same scaling as the game's own screens (1920x1080 reference), so the corner margin
            // and the size read the same as the rest of the UI on every resolution, the Deck's
            // 1280x800 included.
            var scaler = root.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;

            var group = root.AddComponent<CanvasGroup>();
            group.alpha = 0f;
            group.interactable = false;
            group.blocksRaycasts = false;

            TMP_Text label = Instantiate(textPrefab, root.transform, false);
            label.name = "Label";
            label.raycastTarget = false;

            // The shared VText prefab has rich text off, and the hidden dots below are an
            // <alpha> tag: without this the tag is printed as text.
            label.richText = true;
            label.text = string.Empty;
            label.fontSize = fontSize;
            label.enableAutoSizing = false;
            label.color = color;
            label.fontStyle = FontStyles.UpperCase;
            label.characterSpacing = 8f;
            label.alignment = TextAlignmentOptions.BottomRight;
            label.enableWordWrapping = false;
            label.overflowMode = TextOverflowModes.Overflow;

            RectTransform rect = label.rectTransform;
            rect.anchorMin = new Vector2(1f, 0f);
            rect.anchorMax = new Vector2(1f, 0f);
            rect.pivot = new Vector2(1f, 0f);
            rect.anchoredPosition = new Vector2(-margin.x, margin.y);
            rect.sizeDelta = new Vector2(700f, fontSize * 2f);

            var loading = root.AddComponent<SceneLoadingLabel>();
            loading._label = label;
            loading._group = group;
            loading._delay = Mathf.Max(0f, delay);
            loading._fadeSeconds = Mathf.Max(0.01f, fadeSeconds);
            loading._dotSeconds = Mathf.Max(0.05f, dotSeconds);

            root.SetActive(false);
            return loading;
        }

        /// <summary>The screen is covered: bring the label up once the delay has passed.</summary>
        public void Show()
        {
            _wanted = true;
            _shownFor = 0f;
            _dotTimer = 0f;
            _dots = MaxDots;
            _group.alpha = 0f;

            // Written as it goes up rather than once, so a language picked since the last load
            // reaches it.
            WriteText();

            gameObject.SetActive(true);
        }

        /// <summary>The screen is about to open: fade the label away (or never show it at all).</summary>
        public void Hide()
        {
            _wanted = false;

            if (_group.alpha <= 0f)
                gameObject.SetActive(false);
        }

        private void Update()
        {
            float dt = Time.unscaledDeltaTime;

            // A long load can stall a frame for seconds; clamped so the fade does not jump to full
            // the moment the stall ends but still plays as a fade.
            dt = Mathf.Min(dt, 0.1f);

            if (_wanted)
            {
                _shownFor += dt;
                if (_shownFor >= _delay)
                    _group.alpha = Mathf.MoveTowards(_group.alpha, 1f, dt / _fadeSeconds);
            }
            else
            {
                _group.alpha = Mathf.MoveTowards(_group.alpha, 0f, dt / _fadeSeconds);
                if (_group.alpha <= 0f)
                {
                    gameObject.SetActive(false);
                    return;
                }
            }

            _dotTimer += dt;
            if (_dotTimer >= _dotSeconds)
            {
                _dotTimer = 0f;
                _dots = _dots >= MaxDots ? 0 : _dots + 1;
                WriteText();
            }
        }

        /// <summary>
        /// "Loading" and its dots. The dots not yet shown are still written, only invisible, so
        /// the line keeps one width: right-aligned, a growing row of dots would otherwise push the
        /// word left and right in time with them.
        /// </summary>
        private void WriteText()
        {
            _builder.Clear();
            _builder.Append(LocalizedText.Get(EnglishText));
            _builder.Append('.', _dots);

            if (_dots < MaxDots)
            {
                _builder.Append("<alpha=#00>");
                _builder.Append('.', MaxDots - _dots);
            }

            _label.text = _builder.ToString();
        }
    }
}
