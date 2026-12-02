using System;
using System.Collections.Generic;
using PrimeTween;
using RoboRyanTron.SearchableEnum;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Vesolovsky.Core.Services.Input;
using Vesolovsky.Core.UISystem.UIComponents;

namespace Vesolovsky.Game.Views.MainMenu
{
    /// <summary>
    /// The news panel on the main menu: one piece of news at a time, arrows either side that wrap
    /// around, and a row of dots saying where you are.
    ///
    /// There is one tile, not one per item. Stepping hands the tile the next piece of news and
    /// slides a copy of the outgoing picture out of the way beside it, which is why the whole
    /// panel costs two Images however long the catalog gets.
    ///
    /// Put the ghost inside the tile, beside the picture, and the frame holds still while the two
    /// pictures slide through it - the tile's mask clips both, so nothing is ever seen hanging
    /// outside the panel. See <see cref="MovingRect"/> for the other arrangement.
    ///
    /// It steps by itself after a while, and stops doing that the moment the cursor or the pad's
    /// focus is anywhere on the panel. A panel that moved while it was being read would be worse
    /// than one that never moved at all.
    ///
    /// The arrows are only there while the panel is being looked at. A menu sitting untouched is
    /// a picture, and two buttons hanging over it the whole time make it look like a web page; the
    /// moment the cursor arrives they fade in, and they leave again with it.
    /// </summary>
    [AddComponentMenu("CardsChaos/Main Menu/News Carousel")]
    public class MainMenuNewsCarousel : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        [Tooltip("Everything the panel can show, in order. One asset: add a row to add a piece " +
                 "of news, drag a row to move it.")]
        [SerializeField] private MainMenuNewsCatalog catalog;

        [Tooltip("The live tile.")]
        [SerializeField] private MainMenuNewsTile tile;

        [Tooltip("A second picture, used only during a step: the one being left behind, sliding " +
                 "out as the new one slides in. Author it with its raycast off.")]
        [SerializeField] private Image ghost;

        [Tooltip("The dots under the panel.")]
        [SerializeField] private MainMenuNewsDots dots;

        [Tooltip("Back one. Hidden when there is only one piece of news.")]
        [SerializeField] private VButton previousButton;

        [Tooltip("On one.")]
        [SerializeField] private VButton nextButton;

        [Tooltip("Faded as one, so the panel can arrive with the menu rather than being there " +
                 "before it.")]
        [SerializeField] private CanvasGroup group;

        [Header("Arrows")]
        [Tooltip("One CanvasGroup per arrow - or a single one on a parent holding both. Faded in " +
                 "while the panel is hovered or the pad is on it, and left alone entirely when " +
                 "nothing is wired here, in which case the arrows simply stay up as before.")]
        [SerializeField] private CanvasGroup[] arrowGroups = Array.Empty<CanvasGroup>();

        [SerializeField, Min(0f)] private float arrowFadeIn = 0.12f;

        [SerializeField, Min(0f)] private float arrowFadeOut = 0.18f;

        [SerializeField, SearchableEnum] private Ease arrowEase = Ease.OutQuad;

        [Header("Stepping")]
        [Tooltip("How long one slide takes.")]
        [SerializeField, Min(0.05f)] private float slideDuration = 0.32f;

        [SerializeField, SearchableEnum] private Ease slideEase = Ease.OutCubic;

        [Tooltip("Seconds between steps when nobody is touching the panel. Zero turns the " +
                 "automatic stepping off and leaves only the arrows.")]
        [SerializeField, Min(0f)] private float autoAdvance = 7f;

        [Tooltip("How long the panel takes to arrive once the menu has dealt its cards.")]
        [SerializeField, Min(0f)] private float fadeInDuration = 0.35f;

        /// <summary>A tile was clicked. The menu decides what opening it means.</summary>
        public event Action<MainMenuNewsItem> TileActivated;

        // Only the entries that can actually be drawn. Rebuilt from the catalog rather than
        // trusted: a row half filled in is a normal state for an asset somebody is editing.
        [NonSerialized] private readonly List<MainMenuNewsItem> _shown = new List<MainMenuNewsItem>();

        [NonSerialized] private int _index;
        [NonSerialized] private float _idleFor;
        [NonSerialized] private bool _stepping;
        [NonSerialized] private Tween _slide;
        [NonSerialized] private Tween _ghostSlide;
        [NonSerialized] private Tween _fade;
        [NonSerialized] private float _width;
        [NonSerialized] private RectTransform _movingRect;
        [NonSerialized] private bool _pointerOver;
        [NonSerialized] private bool _arrowsShown;
        [NonSerialized] private Tween[] _arrowFades;

        private void Awake()
        {
            if (previousButton != null)
                previousButton.Bind(Previous);

            if (nextButton != null)
                nextButton.Bind(Next);

            if (tile != null)
                tile.Clicked += OnTileClicked;

            if (dots != null)
                dots.Clicked += GoTo;

            if (ghost != null)
                ghost.enabled = false;

            _arrowFades = new Tween[arrowGroups != null ? arrowGroups.Length : 0];
            SnapArrows(false);
            WarnIfNoHoverArea();

            SnapHidden();
            Rebuild();
        }

        private void OnDestroy()
        {
            if (tile != null)
                tile.Clicked -= OnTileClicked;

            if (dots != null)
                dots.Clicked -= GoTo;

            StopTweens();
        }

        /// <summary>
        /// Raised for the tile and the arrows as well as for the panel itself - the event system
        /// hands an enter to every object above the one actually under the cursor. The panel still
        /// wants a raycast target of its own so the gaps between its parts count as being on it;
        /// see <see cref="WarnIfNoHoverArea"/>.
        /// </summary>
        public void OnPointerEnter(PointerEventData eventData) => _pointerOver = true;

        public void OnPointerExit(PointerEventData eventData) => _pointerOver = false;

        private void Update()
        {
            // The cursor on the panel, the caption lit, or the pad's focus somewhere inside it:
            // three ways of saying the panel is being looked at right now.
            bool engaged = _pointerOver || (tile != null && tile.Engaged) || FocusInside();

            ShowArrows(engaged && _shown.Count > 1);

            if (autoAdvance <= 0f || _shown.Count < 2 || _stepping)
                return;

            // Held while the panel is being looked at, and reset rather than paused - coming back
            // to a tile should give you the whole interval again, not whatever was left of it.
            if (engaged)
            {
                _idleFor = 0f;
                return;
            }

            _idleFor += Time.unscaledDeltaTime;

            if (_idleFor < autoAdvance)
                return;

            _idleFor = 0f;
            Step(1);
        }

        /// <summary>
        /// The pad is on something in the panel. Guarded by the scheme for the same reason
        /// <see cref="VButton.OnSelect"/> is: Unity selects on a mouse click too, and without the
        /// guard a click on the tile would leave the arrows up with the cursor long gone.
        /// </summary>
        private bool FocusInside()
        {
            if (!ActiveInputScheme.IsGamepad)
                return false;

            EventSystem events = EventSystem.current;
            GameObject selected = events != null ? events.currentSelectedGameObject : null;

            return selected != null && selected.transform.IsChildOf(transform);
        }

        /// <summary>
        /// Reads the catalog again and puts the panel back together. Called at startup and
        /// whenever the language changes, because the tile's line is written from code and
        /// nothing refreshes it by itself.
        /// </summary>
        public void Rebuild()
        {
            _shown.Clear();

            if (catalog != null)
            {
                foreach (MainMenuNewsItem item in catalog.Items)
                {
                    // A row with no picture is one somebody is still writing. Skipped rather than
                    // drawn, so an unfinished entry is invisible instead of being a blank tile.
                    if (item != null && item.Shown && item.Image != null)
                        _shown.Add(item);
                }
            }

            bool any = _shown.Count > 0;
            gameObject.SetActive(any);

            if (!any)
                return;

            _index = Mathf.Clamp(_index, 0, _shown.Count - 1);

            bool many = _shown.Count > 1;
            if (previousButton != null)
                previousButton.gameObject.SetActive(many);

            if (nextButton != null)
                nextButton.gameObject.SetActive(many);

            if (dots != null)
            {
                dots.SetCount(_shown.Count);
                dots.SetCurrent(_index);
            }

            if (tile != null)
                tile.Show(_shown[_index]);
        }

        /// <summary>Rewrites the line in the current language, without disturbing the step.</summary>
        public void Refresh() => tile?.Refresh();

        public void Next() => Step(1);

        public void Previous() => Step(-1);

        /// <summary>
        /// Goes straight to one piece of news - what a dot does. It slides the way the row reads:
        /// a dot left of the current one brings its news in from the left, however far round the
        /// catalog that is. The dots are laid out in a line, so that line is what a player reads
        /// the direction from - taking the shorter way round instead would send the panel right
        /// for a dot sitting plainly to the left.
        /// </summary>
        public void GoTo(int index)
        {
            if (index < 0 || index >= _shown.Count || index == _index)
                return;

            GoTo(index, index < _index ? -1 : 1);
        }

        /// <summary>
        /// Where the pad goes when it leaves the tile downward - a card in the fan. Wired by the
        /// menu once it knows which cards it is showing, because that depends on whether there
        /// is a game to continue.
        /// </summary>
        public void SetExitTarget(Selectable target)
        {
            if (tile == null || tile.Button == null)
                return;

            Navigation navigation = tile.Button.navigation;
            navigation.mode = Navigation.Mode.Explicit;
            navigation.selectOnLeft = previousButton;
            navigation.selectOnRight = nextButton;
            navigation.selectOnDown = target;
            tile.Button.navigation = navigation;

            Link(previousButton, right: tile.Button, down: target);
            Link(nextButton, left: tile.Button, down: target);
        }

        public void FadeIn()
        {
            if (group == null)
                return;

            StopFade();

            if (fadeInDuration <= 0f)
            {
                group.alpha = 1f;
                SetUsable(true);
                return;
            }

            SetUsable(true);
            _fade = Tween.Alpha(group, 1f, fadeInDuration, Ease.OutQuad, useUnscaledTime: true);
        }

        public void SnapHidden()
        {
            StopFade();

            // A panel put away under the cursor gets no exit, because it stops taking raycasts
            // the moment it is hidden. Cleared here so it cannot come back with its arrows up.
            _pointerOver = false;
            SnapArrows(false);

            if (group == null)
                return;

            group.alpha = 0f;
            SetUsable(false);
        }

        private void SetUsable(bool usable)
        {
            if (group == null)
                return;

            group.interactable = usable;
            group.blocksRaycasts = usable;
        }

        /// <summary>
        /// Fades the arrows in or out. They stop taking clicks on the way out as well as fading:
        /// an arrow that cannot be seen but can still be hit is a worse thing than no arrow.
        /// </summary>
        private void ShowArrows(bool shown)
        {
            if (_arrowsShown == shown || arrowGroups == null || arrowGroups.Length == 0)
                return;

            EnsureArrowFades();
            _arrowsShown = shown;

            float duration = shown ? arrowFadeIn : arrowFadeOut;
            float target = shown ? 1f : 0f;

            for (int i = 0; i < arrowGroups.Length; i++)
            {
                CanvasGroup arrows = arrowGroups[i];
                if (arrows == null)
                    continue;

                StopArrowFade(i);

                arrows.interactable = shown;
                arrows.blocksRaycasts = shown;

                if (duration <= 0f)
                {
                    arrows.alpha = target;
                    continue;
                }

                _arrowFades[i] = Tween.Alpha(arrows, target, duration, arrowEase,
                    useUnscaledTime: true);
            }
        }

        private void SnapArrows(bool shown)
        {
            if (arrowGroups == null)
                return;

            EnsureArrowFades();
            _arrowsShown = shown;

            for (int i = 0; i < arrowGroups.Length; i++)
            {
                CanvasGroup arrows = arrowGroups[i];
                if (arrows == null)
                    continue;

                StopArrowFade(i);
                arrows.alpha = shown ? 1f : 0f;
                arrows.interactable = shown;
                arrows.blocksRaycasts = shown;
            }
        }

        /// <summary>
        /// The arrows follow the cursor being on the panel, and the event system only says so for
        /// objects that take raycasts. Without a target covering the panel the arrows would answer
        /// the tile and themselves but not the space around them, which reads as a flicker - so
        /// this says it out loud rather than leaving it to be found in play.
        /// </summary>
        private void WarnIfNoHoverArea()
        {
            if (arrowGroups == null || arrowGroups.Length == 0)
                return;

            var hitArea = GetComponent<Graphic>();

            if (hitArea == null || !hitArea.raycastTarget)
                Debug.LogWarning($"[{nameof(MainMenuNewsCarousel)}] The panel itself takes no " +
                                 "raycasts, so the arrows will only show while the cursor is " +
                                 "exactly on the tile or an arrow. Add an Image to this object " +
                                 "with its colour fully transparent and Raycast Target on.", this);
        }

        private void OnTileClicked()
        {
            if (_shown.Count == 0)
                return;

            TileActivated?.Invoke(_shown[_index]);
        }

        private void Step(int by)
        {
            if (_shown.Count < 2)
                return;

            GoTo(((_index + by) % _shown.Count + _shown.Count) % _shown.Count, by);
        }

        /// <summary>One step to <paramref name="index"/>, sliding the way <paramref name="by"/> says.</summary>
        private void GoTo(int index, int by)
        {
            if (_shown.Count < 2 || _stepping || tile == null || index == _index)
                return;

            _idleFor = 0f;

            int from = _index;
            _index = index;

            if (dots != null)
                dots.SetCurrent(_index);

            MainMenuNewsItem leaving = _shown[from];
            tile.Show(_shown[_index]);

            Slide(by, leaving);
        }

        /// <summary>
        /// The picture being left slides out one way and the new one arrives from the other.
        /// Whatever moves is put back where it belongs at the end, so a step interrupted by
        /// anything leaves the panel where it should be rather than wherever the tween had got to.
        /// </summary>
        private void Slide(int by, MainMenuNewsItem leaving)
        {
            RectTransform moving = MovingRect();

            if (moving == null)
                return;

            _movingRect = moving;
            _width = moving.rect.width;

            if (_width <= 1f || slideDuration <= 0f)
            {
                moving.anchoredPosition = Vector2.zero;
                return;
            }

            StopSlides();
            _stepping = true;

            float away = by > 0 ? -_width : _width;

            if (ghost != null && leaving != null)
            {
                var ghostRect = (RectTransform)ghost.transform;
                ghost.sprite = leaving.Image;
                ghost.enabled = true;
                ghostRect.anchoredPosition = Vector2.zero;

                _ghostSlide = Tween.UIAnchoredPosition(ghostRect, new Vector2(away, 0f),
                    slideDuration, slideEase, useUnscaledTime: true);
            }

            moving.anchoredPosition = new Vector2(-away, 0f);

            _slide = Tween.UIAnchoredPosition(moving, Vector2.zero, slideDuration, slideEase,
                useUnscaledTime: true);

            _slide.OnComplete(this, static panel => panel.FinishStep(),
                warnIfTargetDestroyed: false);
        }

        private void FinishStep()
        {
            _stepping = false;

            if (ghost != null)
                ghost.enabled = false;

            if (_movingRect != null)
                _movingRect.anchoredPosition = Vector2.zero;
        }

        /// <summary>
        /// What actually slides.
        ///
        /// With the ghost sitting inside the tile beside the picture, the two pictures slide
        /// within a frame that stays where it is - and the tile's own mask then clips both, so
        /// neither is ever seen outside the panel and the one being left behind is already out of
        /// sight by the time it is switched off. That is the arrangement the panel wants.
        ///
        /// With the ghost anywhere else - beside the tile, the way the panel was first built - the
        /// whole tile slides instead, and the thing it slides through needs a mask of its own.
        /// </summary>
        private RectTransform MovingRect()
        {
            if (tile == null)
                return null;

            RectTransform photo = tile.PhotoRect;

            if (photo != null && ghost != null && ghost.transform.parent == photo.parent)
                return photo;

            return (RectTransform)tile.transform;
        }

        private static void Link(Selectable from, Selectable left = null, Selectable right = null,
                                 Selectable down = null)
        {
            if (from == null)
                return;

            Navigation navigation = from.navigation;
            navigation.mode = Navigation.Mode.Explicit;

            if (left != null)
                navigation.selectOnLeft = left;

            if (right != null)
                navigation.selectOnRight = right;

            if (down != null)
                navigation.selectOnDown = down;

            from.navigation = navigation;
        }

        private void StopTweens()
        {
            StopSlides();
            StopFade();
        }

        private void StopSlides()
        {
            if (_slide.isAlive)
                _slide.Stop();

            if (_ghostSlide.isAlive)
                _ghostSlide.Stop();
        }

        private void StopFade()
        {
            if (_fade.isAlive)
                _fade.Stop();
        }

        /// <summary>One slot per group, kept in step with the list in case it is edited in play.</summary>
        private void EnsureArrowFades()
        {
            if (_arrowFades == null || _arrowFades.Length != arrowGroups.Length)
                _arrowFades = new Tween[arrowGroups.Length];
        }

        private void StopArrowFade(int index)
        {
            if (_arrowFades == null || index >= _arrowFades.Length)
                return;

            if (_arrowFades[index].isAlive)
                _arrowFades[index].Stop();
        }
    }
}
