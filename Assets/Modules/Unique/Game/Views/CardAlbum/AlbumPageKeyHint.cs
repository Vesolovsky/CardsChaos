using Vesolovsky.Core.Localization;
using Vesolovsky.Game.Localization;
using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.Localization;
using UnityEngine.Localization.Settings;
using Vesolovsky.Core.UISystem.UIComponents;

namespace Vesolovsky.Game.Views.Album
{
    /// <summary>
    /// Types the key that turns the page onto one of the album's paging labels for a moment, then
    /// types it back off.
    ///
    /// The label reads what it was authored to read - "Previous page" - all the time; this is only
    /// a nudge that the arrows at the edge of the spread have keys behind them, and it takes itself
    /// back down rather than leaving the label saying something longer for good. The key is drawn
    /// live from the binding, so a rebind is picked up with no authoring.
    ///
    /// Which side the key goes on is authored: it trails the words on the left-hand label and leads
    /// them on the right-hand one, so on both sides it sits on the outside, nearest its arrow.
    /// </summary>
    [AddComponentMenu("CardsChaos/Album/Album Page Key Hint")]
    public class AlbumPageKeyHint : MonoBehaviour
    {
        [Tooltip("The label to type onto. Must be the TypewriterText on the paging label itself - " +
                 "it types onto whatever that label already reads.")]
        [SerializeField] private TypewriterText typewriter;

        [Tooltip("What the key is wrapped in, with {0} where the key goes. The space is part of it: " +
                 "it is what separates the key from the words beside it.")]
        [SerializeField] private string keyFormat = " {0}";

        [Tooltip("On for a key that leads the line - \"[E] Next page\". Off for one that trails it - " +
                 "\"Previous page [Q]\".")]
        [SerializeField] private bool keyLeadsTheLine;

        [Tooltip("Seconds the key stays on the label, once it has finished typing itself in, " +
                 "before it starts typing itself back off. Ignored while Keep Key Shown is on.")]
        [SerializeField, Min(0f)] private float holdDuration = 2f;

        [Tooltip("On (the default) for a key that simply stays on the label. Off for the older " +
                 "behaviour, where it typed itself on for a moment and then away again.")]
        [SerializeField] private bool keepKeyShown = true;

        [Tooltip("Optional. What the label reads with no key on it. Left empty it keeps whatever " +
                 "the label was authored with, which is what it should normally do.")]
        [SerializeField] private string line;

        // What the label reads with nothing typed onto it, in English. Captured before anything is
        // typed, so the label always has its own words to go back to - and kept in English on
        // purpose: it is the key the string table is looked up by, so it must not drift with the
        // interface language. Translation happens where it is used, not here.
        private string _line;

        // The key currently sitting on the label, already wrapped in keyFormat, or empty while the
        // label carries only its own words. Kept so the line can be rebuilt in another language
        // without the key having to be announced again.
        private string _affix = string.Empty;

        // Which run is the current one. A run cancelled to make way for another only finds out on
        // the next frame, by which time the new one is already typing - so it checks whether it is
        // still the current one before putting the label back.
        private int _runId;

        private CancellationTokenSource _cts;

        /// <summary>
        /// The label's own words in the current language. Resolved on every use rather than cached,
        /// so switching language while the album is open changes what the label goes back to.
        /// </summary>
        private string Line => LocalizedText.Get(_line);

        private void Awake()
        {
            _line = !string.IsNullOrEmpty(line) ? line
                : typewriter != null ? typewriter.CurrentText
                : string.Empty;
        }

        /// <summary>
        /// Writes the label's own words in the current language, every time the spread comes up and
        /// again whenever the language changes.
        ///
        /// Without this the label is only ever written as a side effect of announcing the key, and
        /// that announcement is budgeted to the first few opens and skipped outright on a spread
        /// where these labels are not on screen. A player past their nudges - or one who opened the
        /// album onto the closing spread and paged back - would be left looking at the English the
        /// prefab was authored with, in every language, for the rest of the run.
        /// </summary>
        private void OnEnable()
        {
            LocalizationSettings.SelectedLocaleChanged += OnSelectedLocaleChanged;
            WriteLine();
        }

        private void OnDisable()
        {
            LocalizationSettings.SelectedLocaleChanged -= OnSelectedLocaleChanged;
        }

        // Skipped mid-announcement: that run is typing the key on or off character by character and
        // ends by writing the line itself, resolved fresh, so it already lands in the new language.
        private void OnSelectedLocaleChanged(Locale locale)
        {
            if (_cts == null)
                WriteLine();
        }

        /// <summary>Puts the line up with whatever key is currently on it kept where it was.</summary>
        private void WriteLine()
        {
            if (typewriter == null || string.IsNullOrEmpty(_line))
                return;

            string current = Line;

            typewriter.SetImmediate(string.IsNullOrEmpty(_affix)
                ? current
                : keyLeadsTheLine ? _affix + current : current + _affix);
        }

        /// <summary>
        /// Types the key on, holds it, and types it off again. Called each time the album opens,
        /// while it is still worth saying. A second call while one is still running takes over from
        /// it, so the label cannot end up with two keys on it.
        /// </summary>
        public void Announce(string keyDisplay)
        {
            if (typewriter == null || string.IsNullOrEmpty(keyDisplay))
                return;

            Cancel();

            // Held so a later language change can rebuild the line around the same key.
            _affix = LocalizedText.Format(keyFormat, keyDisplay);

            // The key is part of what the label says rather than something it announces, so it is
            // simply written on and left there. Still routed through here rather than authored into
            // the label, because what it says depends on the binding, which the player can change
            // and which is a different picture on a pad than on a keyboard.
            if (keepKeyShown)
            {
                _runId++;
                WriteLine();
                return;
            }

            _cts = CancellationTokenSource.CreateLinkedTokenSource(destroyCancellationToken);
            RunAsync(_affix, ++_runId, _cts.Token).Forget();
        }

        private async UniTaskVoid RunAsync(string affix, int runId, CancellationToken token)
        {
            try
            {
                float typed = typewriter.ShowAffix(Line, affix, keyLeadsTheLine);

                await UniTask.Delay(
                    TimeSpan.FromSeconds(typed + holdDuration), cancellationToken: token);

                float untyped = typewriter.HideAffix(Line, affix, keyLeadsTheLine);

                await UniTask.Delay(TimeSpan.FromSeconds(untyped), cancellationToken: token);
            }
            catch (OperationCanceledException)
            {
                // The album went away, or another announcement took over. Either way the label is
                // put back below.
            }
            finally
            {
                // Whatever happened - finished, cancelled, interrupted - the label is left reading
                // its own words with every character of them drawn. Not when another run has since
                // taken over: that one owns the label now.
                if (runId == _runId && typewriter != null)
                {
                    // The key has been typed back off, so nothing should put it back on: this is
                    // the transient mode, where the label ends up with its own words and no affix.
                    _affix = string.Empty;
                    typewriter.SetImmediate(Line);
                }
            }
        }

        private void Cancel()
        {
            if (_cts == null)
                return;

            _cts.Cancel();
            _cts.Dispose();
            _cts = null;
        }

        private void OnDestroy() => Cancel();
    }
}
