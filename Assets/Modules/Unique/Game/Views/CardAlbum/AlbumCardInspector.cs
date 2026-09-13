using Vesolovsky.Core.Localization;
using Vesolovsky.Game.Localization;
using System;
using CardsChaos.Cards;
using CardsChaos.Cards.Album;
using PrimeTween;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Vesolovsky.Core.Services.Input;
using Vesolovsky.Core.UISystem.UIComponents;

namespace Vesolovsky.Game.Views.Album
{
    /// <summary>
    /// Opens a card up close, the way clicking one in hand does out in the room - but here it is
    /// a panel over the album rather than a card lifted off the table.
    ///
    /// This is a sub-mode of the album, not a view of its own: the album is already the modal
    /// thing holding the room still, and the inspect is one more layer over it. So there is no
    /// load and no context - the panel is part of the album prefab, switched on and off.
    /// </summary>
    public interface IAlbumCardInspector
    {
        bool IsOpen { get; }

        /// <summary>Opens the close-up on whatever card a source is holding.</summary>
        void Inspect(IAlbumCardSource source);
    }

    /// <summary>
    /// What the close-up needs to know about the one lesson it teaches, and where to report that
    /// it has landed. Small enough to be a pair of calls rather than a service: the album owns the
    /// answer - it lives in the save - and the close-up only asks.
    /// </summary>
    public interface IFlipHintState
    {
        /// <summary>
        /// What the flip key currently reads, or null/empty for "do not nudge at all" - which is
        /// how the album says the lesson is already learned, or that hints are switched off.
        /// </summary>
        string FlipKeyDisplay();

        /// <summary>Called the first time a card is turned over, and on every turn after it.</summary>
        void OnCardFlipped();
    }

    /// <summary>
    /// The close-up itself. It knows how to show one card and turn it over, and nothing about who
    /// asked or what happens next; the album drives it.
    ///
    /// Turning it over is the one thing about the close-up nobody would guess, so every card
    /// opened carries a line naming the key until the player turns one over - and from that first
    /// flip on, never again. See <see cref="IFlipHintState"/>.
    ///
    /// The card is flat, so it is turned over by squashing its width to nothing and back rather
    /// than by spinning it about its axis. A width-zero swap is what keeps the back the right way
    /// round - a real rotation past ninety degrees shows the front's mirror image, and no card
    /// back should read backwards. It also sits better on a flat card than a pseudo-3D turn that
    /// only ever looks like a squash on a flat canvas anyway.
    /// </summary>
    [AddComponentMenu("CardsChaos/Album/Card Inspector")]
    public class AlbumCardInspector : MonoBehaviour, IAlbumCardInspector
    {
        [Tooltip("The whole overlay. Faded in and out, and made to block raycasts so the album " +
                 "behind it is untouchable while a card is open. Needs a full-screen backdrop " +
                 "graphic under the card, or clicks fall straight through to the album.")]
        [SerializeField] private CanvasGroup group;

        [Tooltip("The card. This is the only thing that turns - centre and size it in the prefab.")]
        [SerializeField] private Image cardImage;

        [Header("Flip")]
        [Tooltip("How sharply the card turns over. Higher snaps; lower lets the turn read.")]
        [SerializeField] private float flipSpeed = 12f;

        [Header("Open / close")]
        [SerializeField] private float fadeDuration = 0.15f;

        [Tooltip("The card springs to full size as it opens, for a bit of pop.")]
        [SerializeField, Range(0.5f, 1f)] private float openScaleFrom = 0.9f;

        [Tooltip("How quickly the pop settles. Shares the flip's units.")]
        [SerializeField] private float openScaleSpeed = 16f;

        [Header("Flip hint")]
        [Tooltip("Optional. The line naming the flip key, shown on every card opened until the " +
                 "player turns one over and never again after that. Left empty the close-up " +
                 "simply never says which key turns a card over.")]
        [SerializeField] private CanvasGroup flipHintGroup;

        [Tooltip("The label inside the group above. What it reads is written here from the live " +
                 "binding, so a rebind - or a pad being picked up - needs no authoring.")]
        [SerializeField] private TMP_Text flipHintText;

        [Tooltip("What the nudge reads, with {0} where the key goes. It names both ways of " +
                 "turning a card over, because the card itself is clickable and the key works " +
                 "wherever the cursor is.")]
        [SerializeField, TextArea] private string flipHintFormat =
            "Click the card or press <b>{0}</b> to flip it.";

        [Tooltip("Optional. What the nudge reads on a gamepad, where there is no cursor to press " +
                 "the card with and only the button is left. Left empty the line above is used " +
                 "for both.")]
        [SerializeField, TextArea] private string flipHintFormatGamepad = "Press <b>{0}</b> to flip";

        [SerializeField, Min(0f)] private float flipHintFadeDuration = 0.25f;

        private Sprite _front;
        private Sprite _back;
        private CardArtworkResolver _artwork;
        private IFlipHintState _flipHint;
        private Camera _uiCamera;

        // Facing runs 0 (front) to 1 (back); the card's width is the cosine of it, so it pinches
        // to an edge at the half-way point where the sprite is swapped.
        private bool _showingBack;
        private float _facing;
        private float _openScale;
        private int _openedFrame = -1;
        private Tween _fadeTween;

        // NonSerialized because Unity keeps private fields across an edit-to-play domain reload,
        // and a live tween handle from a previous play session has no business surviving into the
        // next one. Same reasoning as the pulse handle on HudHint.
        [NonSerialized] private Sequence _flipHintSequence;
        private IDisposable _frontMipRequest;
        private IDisposable _backMipRequest;
        private int _mipRequestVersion;

        public bool IsOpen { get; private set; }

        /// <summary>
        /// True on the very frame the close-up opened. The opening click is still being reported
        /// that frame, and the album has to know not to read it again as a flip.
        /// </summary>
        public bool JustOpened => Time.frameCount == _openedFrame;

        /// <summary>
        /// Wires the artwork lookup and, optionally, the album's side of the flip nudge - what the
        /// key reads and where to report a flip. The key is asked for afresh on every open rather
        /// than read once, so a rebind, a pad being picked up, the "Show hints" setting and the
        /// lesson being learned all take effect with nothing to refresh.
        /// </summary>
        public void Initialize(CardArtworkResolver artwork, IFlipHintState flipHint = null)
        {
            _artwork = artwork;
            _flipHint = flipHint;

            SetFlipHintAlpha(0f);

            // The camera the card's screen rectangle is measured against - null under an overlay
            // canvas, which is what the containment test wants there.
            Canvas canvas = cardImage.canvas;
            _uiCamera = canvas != null && canvas.rootCanvas.renderMode != RenderMode.ScreenSpaceOverlay
                ? canvas.rootCanvas.worldCamera
                : null;

            // Starts closed and, above all, not blocking - an overlay left blocking raycasts over
            // the whole album would swallow every click meant for the cards behind it.
            IsOpen = false;
            group.alpha = 0f;
            group.blocksRaycasts = false;
            group.interactable = false;
        }

        /// <summary>
        /// Whether the cursor is over the open card, so the album can tell a flip (on the card)
        /// from a leave (off it). The card's counterpart to the world inspector's raycast.
        /// </summary>
        public bool IsPointerOverCard(Vector2 screenPosition)
        {
            return IsOpen && RectTransformUtility.RectangleContainsScreenPoint(
                cardImage.rectTransform, screenPosition, _uiCamera);
        }

        public void Inspect(IAlbumCardSource source)
        {
            if (source == null)
                return;

            Sprite front = source.Artwork;
            if (front == null)
                return;

            _front = front;
            _back = _artwork.ResolveBack(source.Card);
            RequestFullResolution();

            _showingBack = false;
            _facing = 0f;
            _openScale = openScaleFrom;
            cardImage.sprite = _front;
            ApplyTransform();

            _openedFrame = Time.frameCount;
            IsOpen = true;

            group.blocksRaycasts = true;
            group.interactable = true;

            // Opening the inspector must never wait on texture streaming. The visible page has
            // already requested its front artwork; both close-up faces are additionally pinned
            // above and can sharpen asynchronously without holding the interaction hostage.
            Fade(1f);

            ShowFlipHint();
        }

        /// <summary>Turns the card over. Ignored on the opening frame - see <see cref="JustOpened"/>.</summary>
        public void Flip()
        {
            if (!IsOpen || JustOpened || _back == null)
                return;

            _showingBack = !_showingBack;

            // The lesson has landed. The nudge leaves this card at once, and the album writes the
            // flip down so no card ever carries it again.
            HideFlipHint();
            _flipHint?.OnCardFlipped();
        }

        public void Close()
        {
            if (!IsOpen)
                return;

            IsOpen = false;

            // Dropped the instant it closes, so a fading-out overlay is already click-through and
            // the card underneath the cursor can be picked up straight away.
            group.blocksRaycasts = false;
            group.interactable = false;

            // The nudge rides the overlay's own fade out rather than being snapped away under it,
            // so it only has to stop animating. The next card opens with it reset either way -
            // ShowFlipHint clears the alpha before it decides whether to say anything.
            StopFlipHint();

            int requestVersion = _mipRequestVersion;
            Fade(0f, () =>
            {
                // A new inspect can interrupt the fade. Its requests belong to the new card and
                // must not be released by the completion callback left over from this close.
                if (!IsOpen && requestVersion == _mipRequestVersion)
                    ReleaseMipRequests();
            });
        }

        private void Update()
        {
            if (!IsOpen)
                return;

            float t = Time.deltaTime;

            // Framerate-independent approach, the same shape the room's inspector eases with.
            _facing = Mathf.Lerp(_facing, _showingBack ? 1f : 0f, 1f - Mathf.Exp(-flipSpeed * t));
            _openScale = Mathf.Lerp(_openScale, 1f, 1f - Mathf.Exp(-openScaleSpeed * t));

            // The sprite swaps at the pinch, where the card is edge-on and the change is hidden.
            Sprite facing = _facing < 0.5f ? _front : _back;
            if (facing != null && cardImage.sprite != facing)
                cardImage.sprite = facing;

            ApplyTransform();
        }

        private void ApplyTransform()
        {
            // Width is the cosine of the turn: full at either face, zero at the edge. Never
            // negative, so the back is drawn the right way round rather than mirrored.
            float width = Mathf.Abs(Mathf.Cos(_facing * Mathf.PI));
            cardImage.rectTransform.localScale = new Vector3(_openScale * width, _openScale, 1f);
        }

        /// <summary>
        /// Fades the flip nudge in with the card and leaves it up. It has no timer of its own: the
        /// one thing that takes it down is the player turning a card over, which is the moment it
        /// has taught what it is there to teach.
        ///
        /// Skipped for a card with no back to turn to, where the key would do nothing, and skipped
        /// whenever the album hands back no key - the lesson already learned in a past session, the
        /// player having hints switched off, or no input service to ask at all.
        /// </summary>
        private void ShowFlipHint()
        {
            StopFlipHint();
            SetFlipHintAlpha(0f);

            if (flipHintGroup == null || _back == null)
                return;

            string key = _flipHint?.FlipKeyDisplay();
            if (string.IsNullOrEmpty(key))
                return;

            GlyphText.Write(flipHintText, LocalizedText.Format(FlipHintFormat, key));

            _flipHintSequence = Sequence.Create()
                .Chain(Tween.Alpha(flipHintGroup, 1f, flipHintFadeDuration));
        }

        /// <summary>
        /// The line the nudge reads. A pad has no cursor to press the card with, so it gets the
        /// shorter one naming only its button - and falls back to the keyboard line where none
        /// was authored.
        /// </summary>
        private string FlipHintFormat
        {
            get
            {
                if (ActiveInputScheme.IsGamepad && !string.IsNullOrWhiteSpace(flipHintFormatGamepad))
                    return flipHintFormatGamepad;

                return flipHintFormat ?? string.Empty;
            }
        }

        /// <summary>Takes the nudge away, once the player has turned a card over themselves.</summary>
        private void HideFlipHint()
        {
            if (flipHintGroup == null)
                return;

            // Nothing showing and nothing on its way in - a card turned over once the lesson is
            // learned has no nudge to take away.
            if (!_flipHintSequence.isAlive && flipHintGroup.alpha <= 0f)
                return;

            StopFlipHint();
            _flipHintSequence = Sequence.Create()
                .Chain(Tween.Alpha(flipHintGroup, 0f, flipHintFadeDuration));
        }

        private void StopFlipHint()
        {
            if (_flipHintSequence.isAlive)
                _flipHintSequence.Stop();
        }

        private void SetFlipHintAlpha(float alpha)
        {
            if (flipHintGroup != null)
                flipHintGroup.alpha = alpha;
        }

        private void Fade(float alpha, Action onComplete = null)
        {
            if (_fadeTween.isAlive)
                _fadeTween.Stop();

            _fadeTween = onComplete == null
                ? Tween.Alpha(group, alpha, fadeDuration)
                : Tween.Alpha(group, alpha, fadeDuration).OnComplete(onComplete);
        }

        private void RequestFullResolution()
        {
            ReleaseMipRequests();
            _mipRequestVersion++;
            _frontMipRequest = CardMipStreaming.RequestFullResolution(_front);
            _backMipRequest = CardMipStreaming.RequestFullResolution(_back);
        }

        private void ReleaseMipRequests()
        {
            _frontMipRequest?.Dispose();
            _frontMipRequest = null;

            _backMipRequest?.Dispose();
            _backMipRequest = null;
        }

        private void OnDisable()
        {
            ReleaseMipRequests();
        }

        private void OnDestroy()
        {
            if (_fadeTween.isAlive)
                _fadeTween.Stop();

            StopFlipHint();
            ReleaseMipRequests();
        }
    }
}
