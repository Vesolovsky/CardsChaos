using UnityEngine;
using UnityEngine.UI;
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
            if (plainFontButton != null)
            {
                plainFontButton.gameObject.SetActive(!certificate);

                if (!certificate)
                {
                    plainFontButton.onClick.AddListener(TogglePlainFont);
                    RefreshPlainFontLabel();
                }
            }

            base.InitialViewSetup(viewInitData);
        }

        /// <summary>
        /// Swaps this letter between the author's hand and a font anyone can read.
        ///
        /// Deliberately per letter and not remembered: every letter is opened in the hand it was
        /// written in, because that is half of who wrote it, and the plain font is there for the
        /// hands that turn out to be too much work. A player who wants it every time only has to
        /// press one button they are already looking at.
        /// </summary>
        private void TogglePlainFont()
        {
            _showingPlainFont = !_showingPlainFont;

            ApplyFont(bodyText, _authoredBodyFont);
            ApplyFont(signatureText, _authoredSignatureFont);

            RefreshPlainFontLabel();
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
            plainFontButtonLabel?.SetText(_showingPlainFont ? handwritingLabel : plainFontLabel);
        }

        protected override void OnDestroy()
        {
            if (plainFontButton != null)
                plainFontButton.onClick.RemoveListener(TogglePlainFont);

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
