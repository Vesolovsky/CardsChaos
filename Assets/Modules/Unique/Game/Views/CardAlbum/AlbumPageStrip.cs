using System;
using System.Collections.Generic;
using CardsChaos.Cards;
using CardsChaos.Cards.Album;
using PrimeTween;
using RoboRyanTron.SearchableEnum;
using UnityEngine;
using UnityEngine.UI;
using Vesolovsky.Core.Audio;
using VInspector;
using Zenject;

namespace Vesolovsky.Game.Views.Album
{
    /// <summary>
    /// The open set's pages, laid end to end in one long strip that slides left and right behind
    /// a window.
    ///
    /// Every page of the set is built at once. The largest set in the game is fifty cards, which
    /// is five pages and a few hundred UI objects - nothing next to what recycling ten slots
    /// underneath a running tween would cost in bugs, with a drag possibly in flight over the
    /// very slots being renumbered.
    ///
    /// Pages are positioned by anchor rather than by measured width: page i is anchored to the
    /// slice [i, i+1] of the strip, so it is exactly one window wide whatever the window turns
    /// out to be, and nothing has to wait for a layout pass before it can be placed.
    /// </summary>
    [AddComponentMenu("CardsChaos/Album/Page Strip")]
    public class AlbumPageStrip : MonoBehaviour
    {
        [Tooltip("The window the strip slides behind. Gets a RectMask2D so the pages either " +
                 "side of the current one are clipped away.")]
        [SerializeField] private RectTransform viewport;

        [Tooltip("The strip itself, stretched to fill the window. This is what moves. It must " +
                 "not carry a layout group - the pages place themselves.")]
        [SerializeField] private RectTransform content;

        [Tooltip("An empty page: a stretched RectTransform with the grid layout on it. The grid " +
                 "wants two fixed rows, which with ten slots to a page gives five columns.")]
        [SerializeField] private RectTransform pagePrefab;

        [SerializeField] private AlbumCardSlot slotPrefab;

        [Tooltip("Cards to a page. Changing this changes what the grid on the page prefab has " +
                 "to be set to.")]
        [SerializeField] private int slotsPerPage = 10;

        [Header("Paging")]
        [SerializeField] private float pageDuration = 0.45f;
        [SerializeField, SearchableEnum] private Ease pageEase = Ease.OutQuint;

        [Header("Completion")]
        [Tooltip("Seconds between one slot's swell and the next when a page is completed. Small - " +
                 "the ripple should run across the page quickly, not crawl.")]
        [SerializeField] private float completionStagger = 0.06f;

        [Tooltip("The light album knock each slot gives as it settles back - the correct-placement " +
                 "shake, but far gentler.")]
        [SerializeField] private Vector3 completionShakeStrength = new Vector3(1.2f, 1.2f, 0f);

        [SerializeField] private float completionShakeDuration = 0.14f;
        [SerializeField] private float completionShakeFrequency = 20f;

        private readonly List<RectTransform> _pages = new List<RectTransform>();
        private readonly List<AlbumCardSlot> _slots = new List<AlbumCardSlot>();

        private DiContainer _container;
        private IAudioService _audioService;
        private AlbumDragController _drag;
        private IAlbumCardInspector _inspector;
        private ICardAlbum _album;
        private CardArtworkResolver _artwork;
        private CardSetDefinition _set;
        private Tween _slideTween;
        private bool _fullResolutionEnabled;

        /// <summary>Raised after the page index changes, so the paging buttons can re-enable.</summary>
        public event Action PageChanged;

        public int PageIndex { get; private set; }

        public int PageCount { get; private set; }

        public bool CanGoNext => PageIndex < PageCount - 1;

        public bool CanGoPrevious => PageIndex > 0;

        /// <summary>Guarded, because a zero here divides by zero rather than showing nothing.</summary>
        private int SlotsPerPage => Mathf.Max(1, slotsPerPage);

        [Inject]
        private void Inject(DiContainer container, IAudioService audioService)
        {
            _container = container;
            _audioService = audioService;
        }

        public void Initialize(
            AlbumDragController drag, IAlbumCardInspector inspector, ICardAlbum album,
            CardArtworkResolver artwork)
        {
            _drag = drag;
            _inspector = inspector;
            _album = album;
            _artwork = artwork;

            EnsureViewportClips();
        }

        /// <summary>
        /// Swaps the strip over to a set and jumps to its first page. Pages and slots are reused
        /// across sets - only their contents change - so flipping down the set list does not
        /// churn through a few hundred objects each time.
        /// </summary>
        public void Show(CardSetDefinition set)
        {
            // A set switch repopulates every reusable slot. Drop the previous page's pins first
            // so filling an off-screen page does not briefly request its new textures at mip zero.
            SetFullResolutionPages(-1);
            _set = set;
            PageCount = Mathf.Max(1, Mathf.CeilToInt(set.CardCount / (float)SlotsPerPage));

            EnsurePages(PageCount);
            EnsureSlots(PageCount * SlotsPerPage);

            for (int i = 0; i < _slots.Count; i++)
            {
                AlbumCardSlot slot = _slots[i];

                // The slots past the end of a short set are padding: they hold the grid's shape
                // and take no cards. See AlbumCardSlot.IsUsable.
                if (i >= set.CardCount)
                {
                    slot.MakeUnused();
                    continue;
                }

                slot.Initialize(_drag, _inspector, set.SetId, i, set);
                RefreshSlot(i);
            }

            GoToPage(0, immediately: true);
        }

        /// <summary>
        /// Takes the strip off every set: no pages, no slots, nothing to page through. For a
        /// Discovery album whose list was first built before the save had loaded - as a full Classic
        /// list, because nothing yet said otherwise - and turns out not to include the set it had
        /// opened. Leaving that set's pages up would show the player a category they have not found.
        ///
        /// The pages and slots are only switched off, not destroyed; the next <see cref="Show"/>
        /// switches them back on, the same reuse every set switch relies on.
        /// </summary>
        public void ShowNothing()
        {
            SetFullResolutionPages(-1);

            if (_slideTween.isAlive)
                _slideTween.Stop();

            _set = null;
            PageCount = 0;
            PageIndex = 0;

            for (int i = 0; i < _pages.Count; i++)
                _pages[i].gameObject.SetActive(false);

            PageChanged?.Invoke();
        }

        /// <summary>
        /// Re-reads every slot of the open set from the album, leaving the page position alone.
        /// Used when the album opens, so cards filed in a previous session (which only land in the
        /// save after the async load) show up even though the strip was first built empty.
        /// </summary>
        /// <summary>
        /// The usable slots of the spread currently on screen, in reading order. For the pad, which
        /// walks a focus across them one at a time; a mouse simply points at the one it wants and
        /// never needs the list.
        /// </summary>
        public void CollectVisibleSlots(System.Collections.Generic.List<AlbumCardSlot> into)
        {
            if (into == null)
                return;

            into.Clear();

            int start = PageIndex * SlotsPerPage;
            int end = Mathf.Min(start + SlotsPerPage, _slots.Count);

            for (int i = start; i < end; i++)
            {
                AlbumCardSlot slot = _slots[i];
                if (slot != null && slot.IsUsable && slot.gameObject.activeInHierarchy)
                    into.Add(slot);
            }
        }

        public void RefreshAllSlots()
        {
            for (int i = 0; i < _slots.Count; i++)
                RefreshSlot(i);
        }

        /// <summary>Redraws one slot from what the album says is in it.</summary>
        public void RefreshSlot(int slotIndex)
        {
            if (_set == null || slotIndex < 0 || slotIndex >= _slots.Count)
                return;

            AlbumCardSlot slot = _slots[slotIndex];
            if (!slot.IsUsable)
                return;

            CardRef card = _album.GetPlacement(_set.SetId, slotIndex);

            if (card.IsValid)
                slot.Fill(card, _artwork.Resolve(card));
            else
                slot.Clear();
        }

        [Zenject.Inject]
        private void InjectRumble([Zenject.InjectOptional] Vesolovsky.Core.Services.Input.IRumble rumble)
        {
            _rumble = rumble;
        }

        private Vesolovsky.Core.Services.Input.IRumble _rumble;

        /// <summary>
        /// Called when a card lands in its own slot. When that placement was the one that
        /// completed its page - every usable slot now holding its own card - the page celebrates.
        /// </summary>
        public void OnCardFiledCorrectly(AlbumCardSlot slot)
        {
            if (slot == null)
                return;

            // The thunk of a card landing where it belongs. Played first so that the page's own
            // buzz below replaces it on the card that closes a page: one pair of motors can only
            // say one thing at a time, and what that card should say is "the page is done".
            _rumble?.Play(Vesolovsky.Core.Services.Input.RumbleId.CardFiled);

            int page = slot.SlotIndex / SlotsPerPage;
            if (IsPageComplete(page))
                PlayCompletion(page);

            // Finishing the last card of a whole set is the bigger moment, and rides on top of the
            // page-completion above when that same card also closed its page.
            if (IsSetComplete())
                _audioService?.Play(AudioSFXKey.AlbumSetComplete);
        }

        /// <summary>Whether every usable slot on a page holds the card that belongs in it.</summary>
        private bool IsPageComplete(int page)
        {
            int start = page * SlotsPerPage;
            int end = Mathf.Min(start + SlotsPerPage, _slots.Count);

            for (int i = start; i < end; i++)
            {
                if (_slots[i].IsUsable && !_slots[i].HoldsCorrectCard)
                    return false;
            }

            return true;
        }

        /// <summary>Whether every usable slot in the open set - across all its pages - is filled correctly.</summary>
        private bool IsSetComplete()
        {
            for (int i = 0; i < _slots.Count; i++)
            {
                if (_slots[i] != null && _slots[i].IsUsable && !_slots[i].HoldsCorrectCard)
                    return false;
            }

            return true;
        }

        /// <summary>
        /// The reward for finishing a page: each slot swells and settles in turn, and each one, as
        /// it lands back, gives the album a very light knock - a ripple of little breaths running
        /// across the completed page.
        /// </summary>
        private void PlayCompletion(int page)
        {
            // The rarest thing that happens in this screen, and the strongest buzz in the game.
            _rumble?.Play(Vesolovsky.Core.Services.Input.RumbleId.PageComplete);

            _audioService?.Play(AudioSFXKey.AlbumPageComplete);

            int start = page * SlotsPerPage;
            int end = Mathf.Min(start + SlotsPerPage, _slots.Count);

            int order = 0;
            for (int i = start; i < end; i++)
            {
                if (!_slots[i].IsUsable)
                    continue;

                _slots[i].PlayPop(order * completionStagger, OnPopSettled);
                order++;
            }
        }

        private void OnPopSettled() =>
            _drag.PlayShake(completionShakeStrength, completionShakeDuration, completionShakeFrequency);

        /// <summary>Runs the completion celebration on the open page, for the album's test button.</summary>
        public void PlayCompletionEffect() => PlayCompletion(PageIndex);

        /// <summary>Runs the completion celebration on the open page, to test it without filling a set.</summary>
        [Button]
        private void TestCompletion() => PlayCompletionEffect();

        public void GoToNextPage() => GoToPage(PageIndex + 1);

        public void GoToPreviousPage() => GoToPage(PageIndex - 1);

        /// <summary>
        /// Slides to a page. Out-of-range indices are ignored rather than wrapped: there is no
        /// page before the first one, and pretending there is would fake a set the player has
        /// already reached the end of.
        /// </summary>
        public void GoToPage(int index, bool immediately = false)
        {
            if (index < 0 || index >= PageCount)
                return;

            int previousPage = PageIndex;
            PageIndex = index;

            // Only a real turn is heard: the immediate jumps - opening a set, Smart Album Open
            // landing on a page - are not the player flicking through, so they stay silent.
            if (!immediately && previousPage != index)
                _audioService?.Play(AudioSFXKey.AlbumPageChange);

            if (_slideTween.isAlive)
                _slideTween.Stop();

            // Read now rather than cached: the window is free to have been resized since the
            // last turn of the page.
            var target = new Vector2(-index * content.rect.width, content.anchoredPosition.y);

            if (immediately || pageDuration <= 0f || content.anchoredPosition == target)
            {
                content.anchoredPosition = target;
                SetFullResolutionPages(index);
            }
            else
            {
                // Both pages are visible while the strip crosses the viewport. Keep both sharp,
                // then release the one that has moved behind the mask.
                SetFullResolutionPages(previousPage, index);

                int destination = index;
                _slideTween = Tween.UIAnchoredPosition(content, target, pageDuration, pageEase)
                    .OnComplete(() =>
                    {
                        if (PageIndex == destination)
                            SetFullResolutionPages(destination);
                    });
            }

            PageChanged?.Invoke();
        }

        /// <summary>
        /// The album keeps all pages populated for reliable dragging and paging, but only its
        /// visible page needs full-size streamed card art. Closing the album releases even that.
        /// </summary>
        public void SetFullResolutionEnabled(bool enabled)
        {
            if (_fullResolutionEnabled == enabled)
                return;

            _fullResolutionEnabled = enabled;
            SetFullResolutionPages(enabled ? PageIndex : -1);
        }

        private void SetFullResolutionPages(int first, int second = -1)
        {
            for (int i = 0; i < _slots.Count; i++)
            {
                if (_slots[i] == null)
                    continue;

                int page = i / SlotsPerPage;
                bool visible = _fullResolutionEnabled && (page == first || page == second);
                _slots[i].SetFullResolution(visible);
            }
        }

        private void EnsurePages(int count)
        {
            while (_pages.Count < count)
            {
                RectTransform page = _container.InstantiatePrefabForComponent<RectTransform>(
                    pagePrefab, content);

                int index = _pages.Count;

                // Anchored to its own slice of the strip: page 0 covers [0,1] - exactly the
                // window - page 1 covers [1,2] and sits immediately off its right edge.
                page.anchorMin = new Vector2(index, 0f);
                page.anchorMax = new Vector2(index + 1f, 1f);
                page.offsetMin = Vector2.zero;
                page.offsetMax = Vector2.zero;

                _pages.Add(page);
            }

            for (int i = 0; i < _pages.Count; i++)
                _pages[i].gameObject.SetActive(i < count);
        }

        private void EnsureSlots(int count)
        {
            while (_slots.Count < count)
            {
                RectTransform page = _pages[_slots.Count / SlotsPerPage];

                AlbumCardSlot slot = _container.InstantiatePrefabForComponent<AlbumCardSlot>(
                    slotPrefab, page);

                _slots.Add(slot);
            }

            for (int i = 0; i < _slots.Count; i++)
                _slots[i].gameObject.SetActive(i < count);
        }

        /// <summary>
        /// Without a mask the strip draws all five pages across the whole album at once, which is
        /// unmistakable but leaves the view unusable. Adding it is cheap and reversible, so the
        /// mask is put on and the omission reported rather than only reported.
        /// </summary>
        private void EnsureViewportClips()
        {
            if (viewport.TryGetComponent(out RectMask2D _))
                return;

            viewport.gameObject.AddComponent<RectMask2D>();

            Debug.LogWarning(
                $"[{nameof(AlbumPageStrip)}] '{viewport.name}' had no {nameof(RectMask2D)}, so " +
                "one was added at runtime. Add it to the prefab - the pages either side of the " +
                "open one are only hidden by that mask.", viewport);
        }

        private void OnDestroy()
        {
            if (_slideTween.isAlive)
                _slideTween.Stop();

            SetFullResolutionPages(-1);
        }
    }
}
