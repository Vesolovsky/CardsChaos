using Vesolovsky.Core.Localization;
using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.Localization.Settings;
using UnityEngine.UI;
using Vesolovsky.Core.Services.Input;
using Vesolovsky.Core.UISystem;
using Vesolovsky.Core.UISystem.UIComponents;

namespace Vesolovsky.Game.Views
{
    public class LetterView : View<ILetterViewModel>
    {
        [Tooltip("The body of the note - the environmental story.")]
        [SerializeField] private VText bodyText;

        [Tooltip("The signature line - who left the letter.")]
        [SerializeField] private VText signatureText;

        [Tooltip("Everything that makes up a normal note (paper, body, signature). Hidden in the " +
                 "endgame certificate state.")]
        [SerializeField] private GameObject normalContentRoot;

        [Tooltip("The endgame Certificate object. Shown only when a certificate letter is opened; " +
                 "hidden for a normal letter.")]
        [SerializeField] private GameObject certificateRoot;

        [Tooltip("The full-screen dimmed backdrop. Clicking it closes the letter, the same as Escape. " +
                 "Any Button works (put one on the darkening image); the letter itself sits on top " +
                 "and swallows clicks, so only the backdrop dismisses.")]
        [SerializeField] private Button backdropButton;

        [Header("Legibility")]
        [Tooltip("Optional. Swaps this letter between the author's handwriting and a plain " +
                 "reading font - some hands are hard work, and a player who cannot read one " +
                 "should not be locked out of the story. Only this letter: the next one opens in " +
                 "its author's hand again.")]
        [SerializeField] private Button plainFontButton;

        [Tooltip("Optional label on that button, so it can read 'Plain text' one way and " +
                 "'Handwriting' the other.")]
        [SerializeField] private VText plainFontButtonLabel;

        [SerializeField, TextArea] private string plainFontLabel = "Plain text";
        [SerializeField, TextArea] private string handwritingLabel = "Handwriting";

        [Tooltip("The plain reading font. Left empty, the letter falls back to whatever font the " +
                 "body and signature were authored with in this prefab, which is a readable one " +
                 "by definition - it is what the note looks like before an author's hand is " +
                 "written over it.")]
        [SerializeField] private TMPro.TMP_FontAsset plainFont;

        // The fonts the two labels were authored with, captured before anything is written over
        // them, so the plain state can be reached with no font assigned at all.
        private TMPro.TMP_FontAsset _authoredBodyFont;
        private TMPro.TMP_FontAsset _authoredSignatureFont;

        private bool _showingPlainFont;

        // Whether this letter offers the swap at all, decided once when it opens. A pad reaches
        // TogglePlainFont through LetterInspector rather than through the button, so the guard
        // there reads this same answer instead of working it out a second time.
        private bool _canSwapFont;

        protected override void InitialViewSetup(IViewInitData viewInitData)
        {
            bool certificate = ViewModel.IsCertificate;

            _authoredBodyFont = bodyText != null ? bodyText.font : null;
            _authoredSignatureFont = signatureText != null ? signatureText.font : null;

            if (normalContentRoot != null)
                normalContentRoot.SetActive(!certificate);

            if (certificateRoot != null)
                certificateRoot.SetActive(certificate);

            // A normal letter fills its note in the author's hand; the certificate carries a fixed
            // message baked into its own object, so nothing is written into it here.
            if (!certificate)
            {
                // A letter is handwritten, so the whole note takes the author's font - body and
                // signature alike. Drop the body's font line if you would rather keep the body in a
                // plain reading font and only the signature in the author's hand.
                ApplyText(bodyText, ViewModel.Body, ViewModel.Font);
                ApplyText(signatureText, ViewModel.Signature, ViewModel.Font);
            }

            if (backdropButton != null)
                backdropButton.onClick.AddListener(ViewModel.RequestClose);

            // Nothing to make legible on the certificate - it carries its own fixed message in a
            // font of its own, and there is no author's hand to swap out of.
            _canSwapFont = !certificate && PlainFontSuitsLanguage();

            if (plainFontButton != null)
            {
                plainFontButton.gameObject.SetActive(_canSwapFont);

                if (_canSwapFont)
                {
                    plainFontButton.onClick.AddListener(TogglePlainFont);
                    RefreshPlainFontLabel();
                }
            }

            TakeGamepadFocusAwayFromTheNote();

            base.InitialViewSetup(viewInitData);
        }

        /// <summary>
        /// Puts an open letter beyond the reach of the pad's focus, in both directions.
        ///
        /// On a pad this note has no cursor on it: the letter is driven by
        /// <see cref="Letters.LetterInspector"/>, which reads the buttons directly - the flip
        /// button swaps the font, Back and Start close. Its two controls are still perfectly
        /// ordinary buttons though, and the backdrop is one of them: a full-screen button whose
        /// whole job is to close the letter when a mouse clicks it. Left findable, the focus keeper
        /// lands on it and the one press that swaps the font is also a press of Submit on the
        /// backdrop - the letter changes font and shuts in the same frame, which is exactly how
        /// this was reported.
        ///
        /// Two halves, because either one alone leaves the other hole open. The marker keeps the
        /// focus off the note's own controls; the modal claim keeps it off everything behind the
        /// note, which is where it would otherwise go looking next - and a button lit up somewhere
        /// under an open letter, answering a button press the player thinks is turning a page, is
        /// the worse of the two bugs.
        /// </summary>
        private void TakeGamepadFocusAwayFromTheNote()
        {
            if (GetComponent<GamepadFocusIgnore>() == null)
                gameObject.AddComponent<GamepadFocusIgnore>();

            GamepadModalFocus.Claim(transform);
        }

        public override async UniTask Hide(CancellationToken ct, bool immediately = false)
        {
            GamepadModalFocus.Release(transform);

            await base.Hide(ct, immediately);
        }

        /// <summary>
        /// Swaps this letter between the author's hand and a font anyone can read.
        ///
        /// Deliberately per letter and not remembered: every letter is opened in the hand it was
        /// written in, because that is half of who wrote it, and the plain font is there for the
        /// hands that turn out to be too much work. A player who wants it every time only has to
        /// press one button they are already looking at.
        /// </summary>
        /// <summary>
        /// Swaps between the author's hand and a plain reading font - what the button on the note
        /// does. Public so a pad, which has no cursor to put on that button, can ask for the same
        /// thing from its own button.
        /// </summary>
        public void TogglePlainFont()
        {
            // Guarded here rather than only where the button is built, because the pad reaches this
            // through LetterInspector's flip button instead of through the button at all.
            if (!_canSwapFont)
                return;

            _showingPlainFont = !_showingPlainFont;

            ApplyFont(bodyText, _authoredBodyFont);
            ApplyFont(signatureText, _authoredSignatureFont);

            RefreshPlainFontLabel();
        }

        /// <summary>
        /// Whether the plain reading font can stand in for the handwriting in the current language.
        ///
        /// Not in Japanese or Chinese: there the letter is already drawn in a clear localized hand,
        /// and the plain font is a Latin and Cyrillic face with no kana or hanzi of its own. Every
        /// other language is written in a script that face draws in full, so a hand that is hard
        /// to read gets the same way out as in English. Asked by locale code rather than through
        /// <see cref="LocalizedFonts.NeedsLocalizedFont"/>, which answers a different question -
        /// whether the handwriting itself has to change - and is true for every language but English.
        /// </summary>
        private static bool PlainFontSuitsLanguage()
        {
            if (!LocalizationSettings.HasSettings || LocalizationSettings.SelectedLocale == null)
                return true;

            string code = LocalizationSettings.SelectedLocale.Identifier.Code;
            if (string.IsNullOrEmpty(code))
                return true;

            return !code.StartsWith("ja", StringComparison.OrdinalIgnoreCase)
                   && !code.StartsWith("zh", StringComparison.OrdinalIgnoreCase);
        }

        private void ApplyFont(VText text, TMPro.TMP_FontAsset authoredFont)
        {
            if (text == null)
                return;

            TMPro.TMP_FontAsset target = _showingPlainFont
                ? plainFont != null ? plainFont : authoredFont
                : ViewModel.Font;

            if (target != null)
                text.font = target;
        }

        private void RefreshPlainFontLabel()
        {
            plainFontButtonLabel?.SetText(
                LocalizedText.Get(_showingPlainFont ? handwritingLabel : plainFontLabel));
        }

        protected override void OnDestroy()
        {
            if (plainFontButton != null)
                plainFontButton.onClick.RemoveListener(TogglePlainFont);

            // Also here: a letter can be torn down without ever being hidden - the inspector drops
            // a view that finished loading after its session ended - and a claim nothing releases
            // would leave every menu after it unselectable.
            GamepadModalFocus.Release(transform);

            base.OnDestroy();
        }

        private static void ApplyText(VText text, string value, TMPro.TMP_FontAsset font)
        {
            if (text == null)
                return;

            if (font != null)
                text.font = font;

            text.SetText(value);
        }
    }
}
