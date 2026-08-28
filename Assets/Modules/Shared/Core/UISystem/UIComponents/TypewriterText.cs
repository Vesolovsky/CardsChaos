using PrimeTween;
using TMPro;
using UnityEngine;

namespace Vesolovsky.Core.UISystem.UIComponents
{
    /// <summary>
    /// Reveals its text one character at a time, the way a line typed onto the screen appears.
    ///
    /// Driven by TMP's <see cref="TMP_Text.maxVisibleCharacters"/> rather than by building the
    /// string up character by character: the whole text is set once and laid out once, and only
    /// how much of it is drawn changes. That keeps the line from reflowing - a name built up
    /// letter by letter would re-wrap and jump around as it grew.
    ///
    /// The same trick types a piece onto a line that is already up without disturbing it - see
    /// <see cref="ShowAffix"/>.
    /// </summary>
    [RequireComponent(typeof(TMP_Text))]
    [AddComponentMenu("Vesolovsky/UI/Typewriter Text")]
    public class TypewriterText : MonoBehaviour
    {
        [Tooltip("Characters revealed per second. The line takes its length divided by this to " +
                 "type out in full.")]
        [SerializeField] private float charactersPerSecond = 30f;

        [Tooltip("The longest a reveal may run, however long the text - so a very long name still " +
                 "finishes promptly instead of crawling.")]
        [SerializeField] private float maxDuration = 1.5f;

        private TMP_Text _text;
        private Tween _tween;

        private TMP_Text Text => _text != null ? _text : _text = GetComponent<TMP_Text>();

        /// <summary>
        /// How long the last <see cref="Play"/> takes to type itself out. Depends on the line's
        /// length, so a caller that wants to hold a line for a while once it is readable has to
        /// ask rather than assume - a long line and a short one are not up for the same time.
        /// Zero after <see cref="SetImmediate"/>, which reveals nothing.
        /// </summary>
        public float RevealDuration { get; private set; }

        /// <summary>
        /// What the line reads right now, tags and all - however much of it is currently drawn.
        /// For a caller that wants to type something onto the line the label was authored with,
        /// rather than replacing it with a line of its own.
        /// </summary>
        public string CurrentText => Text.text;

        /// <summary>Sets the text and types it out from nothing.</summary>
        public void Play(string value)
        {
            StopTween();
            Write(value);

            // A previous affix reveal may have left part of the front hidden; this line is being
            // typed from its own beginning.
            Text.firstVisibleCharacter = 0;

            // Force the layout so the count is the glyphs TMP will actually draw, not the raw
            // string length - rich-text tags and combined characters make the two differ.
            Text.ForceMeshUpdate();
            int count = Text.textInfo.characterCount;

            if (count <= 0)
            {
                RevealDuration = 0f;
                Text.maxVisibleCharacters = 0;
                return;
            }

            float duration = charactersPerSecond > 0f
                ? Mathf.Min(maxDuration, count / charactersPerSecond)
                : 0f;

            RevealDuration = duration;

            if (duration <= 0f)
            {
                Text.maxVisibleCharacters = count;
                return;
            }

            Text.maxVisibleCharacters = 0;
            _tween = Tween.Custom(0f, count, duration,
                v => Text.maxVisibleCharacters = Mathf.CeilToInt(v));
        }

        /// <summary>Sets the text and shows all of it at once, no reveal.</summary>
        public void SetImmediate(string value)
        {
            StopTween();
            RevealDuration = 0f;
            Write(value);
            Text.firstVisibleCharacter = 0;
            Text.maxVisibleCharacters = int.MaxValue;
        }

        /// <summary>
        /// Types an extra piece onto a line that is already up, and returns how long that takes.
        ///
        /// The line itself does not move. The whole of it - body and affix together - is laid out
        /// once, and only how much of it is drawn changes, so a key label appearing beside "Next
        /// page" cannot shove "Next page" sideways as it grows. Which end the affix goes on is
        /// <paramref name="leading"/>: leading for "[E] Next page", trailing for "Previous page [Q]".
        ///
        /// The affix may carry rich text, including an inline button glyph: it is measured by
        /// laying it out and asking TextMeshPro how many characters that came to, rather than by
        /// the length of the string, so a tag counts as the one glyph it draws instead of as its
        /// thirty-odd characters of markup. The body may carry all the tags it likes.
        /// </summary>
        public float ShowAffix(string body, string affix, bool leading) =>
            PlayAffix(body, affix, leading, show: true);

        /// <summary>
        /// Types the affix back off again, character by character, and returns how long that takes.
        /// The exact reverse of <see cref="ShowAffix"/>, so the line reads as it was authored once
        /// this has finished.
        /// </summary>
        public float HideAffix(string body, string affix, bool leading) =>
            PlayAffix(body, affix, leading, show: false);

        /// <summary>
        /// Sets the text, switching rich text on first if the line carries an inline button glyph.
        /// A label typing out a prompt has no reason to have been authored with rich text on until
        /// the moment a glyph appears in it - see GlyphText.
        /// </summary>
        private void Write(string value)
        {
            GlyphText.Write(Text, value);
        }
        private float PlayAffix(string body, string affix, bool leading, bool show)
        {
            StopTween();

            body ??= string.Empty;
            affix ??= string.Empty;

            // The affix on its own first, purely to be counted. Its length as a string is not the
            // answer once it can carry a glyph - "<sprite=..>" is one drawn character and about
            // thirty written ones - so it is laid out and TextMeshPro is asked.
            Write(affix);
            Text.ForceMeshUpdate();
            int affixCount = Text.textInfo.characterCount;

            Write(leading ? affix + body : body + affix);

            // Laid out before anything is measured, for the same reason Play does it: the count has
            // to be the glyphs TMP will actually draw.
            Text.ForceMeshUpdate();

            int total = Text.textInfo.characterCount;
            affixCount = Mathf.Clamp(affixCount, 0, total);
            int bodyCount = total - affixCount;

            float duration = affixCount > 0 && charactersPerSecond > 0f
                ? Mathf.Min(maxDuration, affixCount / charactersPerSecond)
                : 0f;

            RevealDuration = duration;

            int from = show ? 0 : affixCount;
            int to = show ? affixCount : 0;

            if (duration <= 0f)
            {
                ApplyAffix(leading, bodyCount, affixCount, to);
                return 0f;
            }

            ApplyAffix(leading, bodyCount, affixCount, from);

            // Ceil going out and floor coming back, so the first character appears the instant the
            // reveal starts and the last one leaves the instant it is asked to.
            _tween = Tween.Custom(from, to, duration, v => ApplyAffix(
                leading, bodyCount, affixCount, show ? Mathf.CeilToInt(v) : Mathf.FloorToInt(v)));

            return duration;
        }

        /// <summary>
        /// Draws the line with the first <paramref name="shown"/> characters of the affix visible
        /// and the rest of it not. A leading affix is hidden from the front of the line, a trailing
        /// one from the back - either way the body is always drawn in full.
        /// </summary>
        private void ApplyAffix(bool leading, int bodyCount, int affixCount, int shown)
        {
            shown = Mathf.Clamp(shown, 0, affixCount);

            if (leading)
            {
                Text.maxVisibleCharacters = int.MaxValue;
                Text.firstVisibleCharacter = affixCount - shown;
            }
            else
            {
                Text.firstVisibleCharacter = 0;
                Text.maxVisibleCharacters = bodyCount + shown;
            }
        }

        private void StopTween()
        {
            if (_tween.isAlive)
                _tween.Stop();
        }

        private void OnDestroy() => StopTween();
    }
}
