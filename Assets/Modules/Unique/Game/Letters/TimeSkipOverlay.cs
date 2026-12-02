using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Vesolovsky.Game.Letters
{
    /// <summary>
    /// The "time went by" beat between two stretches of the story: the room sinks into a warm dark,
    /// a handwritten line says how much time has passed, a quieter one says what changed, and the
    /// room comes back - with the new letters already lying where they belong. They are switched on
    /// at the darkest moment (<c>atDark</c>), so the player never sees them pop in.
    ///
    /// Built in code rather than as a view prefab: it is two lines of text on a dimmer, owned by one
    /// service, and has no input of its own. Its canvas sits above the HUD so the dark is whole.
    /// </summary>
    public class TimeSkipOverlay : MonoBehaviour
    {
        // Timeline, in seconds. Unscaled - nothing here should depend on a paused clock.
        private const float FadeIn = 1.1f;
        private const float TextIn = 1.0f;
        private const float Hold = 2.8f;
        private const float FadeOut = 1.2f;

        // A caption-only beat (no time line) is shorter and lighter: a nudge, not a chapter break.
        private const float QuietDim = 0.75f;
        private const float QuietHold = 2.0f;

        private const float FullDim = 0.94f;
        private const float Rise = 18f;

        private static readonly Color Dark = new Color(0.035f, 0.027f, 0.02f, 1f);
        private static readonly Color Ink = new Color(0.97f, 0.92f, 0.82f, 1f);
        private static readonly Color Soft = new Color(0.86f, 0.81f, 0.72f, 1f);

        private CanvasGroup _group;
        private Image _dim;
        private CanvasGroup _text;
        private RectTransform _textRect;
        private TextMeshProUGUI _time;
        private TextMeshProUGUI _caption;
        private Image _rule;

        private float _clock;
        private float _dimTarget;
        private float _hold;
        private bool _playing;
        private bool _darkReached;
        private Action _atDark;
        private Action _done;

        /// <summary>Whether a skip is on screen right now.</summary>
        public bool IsPlaying => _playing;

        /// <summary>Makes the overlay's own canvas, hidden until <see cref="Play"/>.</summary>
        public static TimeSkipOverlay Create(TMP_FontAsset timeFont, TMP_FontAsset captionFont)
        {
            var root = new GameObject("TimeSkipOverlay", typeof(RectTransform));
            var canvas = root.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 50;

            var scaler = root.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            var overlay = root.AddComponent<TimeSkipOverlay>();
            overlay.Build(timeFont, captionFont);
            root.SetActive(false);
            return overlay;
        }

        /// <summary>
        /// Plays one skip. <paramref name="atDark"/> runs once the screen is at its darkest,
        /// <paramref name="done"/> once it has cleared. An empty <paramref name="timeLine"/> plays the
        /// lighter caption-only version.
        /// </summary>
        public void Play(string timeLine, string caption, TMP_FontAsset timeFontOverride,
                         TMP_FontAsset captionFontOverride, Action atDark, Action done)
        {
            bool quiet = string.IsNullOrEmpty(timeLine);

            _time.text = timeLine ?? string.Empty;
            _time.gameObject.SetActive(!quiet);
            _rule.gameObject.SetActive(!quiet);
            _caption.text = caption ?? string.Empty;

            if (timeFontOverride != null) _time.font = timeFontOverride;
            if (captionFontOverride != null) _caption.font = captionFontOverride;

            // Without the big line the caption takes its place in the middle of the screen.
            _caption.rectTransform.anchoredPosition = quiet ? Vector2.zero : new Vector2(0f, -70f);
            _caption.fontSize = quiet ? 38f : 34f;

            _dimTarget = quiet ? QuietDim : FullDim;
            _hold = quiet ? QuietHold : Hold;
            _atDark = atDark;
            _done = done;
            _clock = 0f;
            _darkReached = false;
            _playing = true;

            Apply(0f, 0f, 0f);
            gameObject.SetActive(true);
        }

        private void Update()
        {
            if (!_playing)
                return;

            _clock += Time.unscaledDeltaTime;

            float textStart = FadeIn * 0.55f;
            float outStart = textStart + TextIn + _hold;
            float end = outStart + FadeOut;

            float dim = _clock < FadeIn
                ? EaseInOut(_clock / FadeIn)
                : 1f - EaseInOut((_clock - outStart) / FadeOut);

            float text = _clock < outStart
                ? EaseOut((_clock - textStart) / TextIn)
                : 1f - EaseInOut((_clock - outStart) / (FadeOut * 0.7f));

            float rise = EaseOut((_clock - textStart) / (TextIn + _hold * 0.5f));

            Apply(Mathf.Clamp01(dim) * _dimTarget, Mathf.Clamp01(text), rise);

            if (!_darkReached && _clock >= FadeIn)
            {
                _darkReached = true;
                Invoke(ref _atDark);
            }

            if (_clock >= end)
            {
                _playing = false;
                gameObject.SetActive(false);
                Invoke(ref _done);
            }
        }

        private void Apply(float dim, float text, float rise)
        {
            Color c = Dark;
            c.a = dim;
            _dim.color = c;
            _text.alpha = text;
            _textRect.anchoredPosition = new Vector2(0f, Mathf.Lerp(-Rise, 0f, Mathf.Clamp01(rise)));
        }

        private static void Invoke(ref Action action)
        {
            Action run = action;
            action = null;
            run?.Invoke();
        }

        private static float EaseOut(float t)
        {
            t = Mathf.Clamp01(t);
            return 1f - (1f - t) * (1f - t) * (1f - t);
        }

        private static float EaseInOut(float t)
        {
            t = Mathf.Clamp01(t);
            return t * t * (3f - 2f * t);
        }

        private void Build(TMP_FontAsset timeFont, TMP_FontAsset captionFont)
        {
            _group = gameObject.AddComponent<CanvasGroup>();
            _group.blocksRaycasts = false;
            _group.interactable = false;

            // The dimmer, with a soft vignette laid over it so the dark gathers at the edges.
            _dim = NewImage("Dim", transform);
            Stretch(_dim.rectTransform);
            _dim.raycastTarget = false;

            Image vignette = NewImage("Vignette", _dim.transform);
            Stretch(vignette.rectTransform);
            vignette.sprite = VignetteSprite();
            vignette.color = new Color(0f, 0f, 0f, 0.55f);
            vignette.raycastTarget = false;

            var textRoot = new GameObject("Text", typeof(RectTransform));
            textRoot.transform.SetParent(transform, false);
            _textRect = (RectTransform)textRoot.transform;
            _textRect.anchorMin = _textRect.anchorMax = new Vector2(0.5f, 0.5f);
            _textRect.sizeDelta = new Vector2(1500f, 400f);
            _text = textRoot.AddComponent<CanvasGroup>();

            // A soft pool of shade behind the words, so they read on a bright room as well as a dark one.
            Image backdrop = NewImage("Backdrop", _textRect);
            backdrop.rectTransform.sizeDelta = new Vector2(1700f, 520f);
            backdrop.rectTransform.anchoredPosition = new Vector2(0f, -10f);
            backdrop.sprite = PoolSprite();
            backdrop.color = new Color(Dark.r, Dark.g, Dark.b, 0.75f);

            _time = NewText("Time", _textRect, timeFont, 104f, Ink, new Vector2(0f, 46f), new Vector2(1500f, 170f));

            _rule = NewImage("Rule", _textRect);
            _rule.rectTransform.sizeDelta = new Vector2(260f, 2f);
            _rule.rectTransform.anchoredPosition = new Vector2(0f, -22f);
            _rule.sprite = RuleSprite();
            _rule.color = new Color(Ink.r, Ink.g, Ink.b, 0.55f);

            _caption = NewText("Caption", _textRect, captionFont, 34f, Soft, new Vector2(0f, -70f), new Vector2(1400f, 90f));
            _caption.characterSpacing = 4f;
        }

        private static Image NewImage(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            go.transform.SetParent(parent, false);
            return go.GetComponent<Image>();
        }

        private static TextMeshProUGUI NewText(string name, Transform parent, TMP_FontAsset font, float size,
                                               Color color, Vector2 position, Vector2 box)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer));
            go.transform.SetParent(parent, false);
            var label = go.AddComponent<TextMeshProUGUI>();
            if (font != null) label.font = font;
            label.fontSize = size;
            label.color = color;
            label.alignment = TextAlignmentOptions.Center;
            label.enableWordWrapping = true;
            label.raycastTarget = false;
            label.rectTransform.sizeDelta = box;
            label.rectTransform.anchoredPosition = position;
            return label;
        }

        private static void Stretch(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
        }

        // A radial falloff, clear in the middle and dark at the rim.
        private static Sprite VignetteSprite()
        {
            const int size = 128;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                name = "TimeSkipVignette",
            };

            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = (x + 0.5f) / size * 2f - 1f;
                    float dy = (y + 0.5f) / size * 2f - 1f;
                    float d = Mathf.Sqrt(dx * dx + dy * dy) / 1.41421f;
                    float a = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.25f, 1f, d));
                    pixels[y * size + x] = new Color32(255, 255, 255, (byte)(a * 255f));
                }
            }

            texture.SetPixels32(pixels);
            texture.Apply();
            return Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
        }

        // An ellipse of shade, dense in the middle and gone at the rim.
        private static Sprite PoolSprite()
        {
            const int size = 128;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                name = "TimeSkipPool",
            };

            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = (x + 0.5f) / size * 2f - 1f;
                    float dy = (y + 0.5f) / size * 2f - 1f;
                    float a = 1f - Mathf.SmoothStep(0f, 1f, Mathf.Sqrt(dx * dx + dy * dy));
                    pixels[y * size + x] = new Color32(255, 255, 255, (byte)(a * 255f));
                }
            }

            texture.SetPixels32(pixels);
            texture.Apply();
            return Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
        }

        // A thin line that fades out at both ends.
        private static Sprite RuleSprite()
        {
            const int width = 128;
            var texture = new Texture2D(width, 1, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                name = "TimeSkipRule",
            };

            var pixels = new Color32[width];
            for (int x = 0; x < width; x++)
            {
                float t = (x + 0.5f) / width;
                float a = Mathf.Sin(t * Mathf.PI);
                pixels[x] = new Color32(255, 255, 255, (byte)(a * a * 255f));
            }

            texture.SetPixels32(pixels);
            texture.Apply();
            return Sprite.Create(texture, new Rect(0, 0, width, 1), new Vector2(0.5f, 0.5f));
        }
    }
}
