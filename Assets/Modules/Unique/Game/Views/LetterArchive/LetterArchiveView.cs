using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Vesolovsky.Core.Localization;
using Vesolovsky.Core.Services.Input;
using Vesolovsky.Core.UISystem;
using Vesolovsky.Core.UISystem.UIComponents;

namespace Vesolovsky.Game.Views
{
    /// <summary>
    /// Every letter in the game on one shelf: the ones the player has read, which they can take down
    /// and read again, and the ones still out there, which stand as empty rows.
    ///
    /// It exists because the letters had no readout of any kind. A note arrived, said so once, and
    /// after that there was nothing anywhere in the game that knew how many letters there were or
    /// how many the player had. So the shelf is deliberately whole - one row per letter of the level,
    /// always - because the question it answers is "how many am I missing", and a list of only what
    /// you have found cannot answer it.
    ///
    /// The rows are authored: fourteen in the prefab, the house's count, which a designer can look
    /// at. They are placed by a grid layout group on their parent, so where they sit is something to
    /// drag in the Inspector rather than a number in this file. A level with more letters than that
    /// (the apartment has sixteen) gets the missing rows cloned from the last authored one, and the
    /// grid is put inside a scrolling viewport with a slim scrollbar in the panel's side margin -
    /// see <see cref="FitShelfTo"/>. The house, which fits, is left exactly as authored.
    ///
    /// <code>
    /// LetterArchiveView     (GameObjectContext, Canvas, GraphicRaycaster, this, installer)
    ///   Root                (ViewTweenAnimation)
    ///     Visual            (CanvasGroup, ViewFadeTween)
    ///       Darkening       (Image + Button - closes, full screen, outside the frame)
    ///       Frame           (AspectFrame - the 16:9 lock)
    ///         Panel
    ///           Title       (VText)
    ///           Counter     (VText)
    ///           Rows        (GridLayoutGroup; 14 x LetterArchiveRow)
    ///           BackButton  (VButton)
    /// </code>
    /// </summary>
    public class LetterArchiveView : View<ILetterArchiveViewModel>
    {
        [Tooltip("One row per letter, in the order the story tells them. Placed by the " +
                 "grid layout group on their parent, so the spacing, the cell size and the padding " +
                 "are all authored there rather than here.")]
        [SerializeField] private LetterArchiveRow[] rows;

        [Tooltip("The grid that places the rows. The pad's navigation reads its column count, so " +
                 "changing the grid to three columns moves the stick's idea of 'beside' with it.")]
        [SerializeField] private GridLayoutGroup rowsGrid;

        [Tooltip("How many rows stand side by side. Only used when there is no grid above to ask - " +
                 "the grid is the authority, so the two can never drift apart.")]
        [SerializeField] private int columns = 2;

        [Header("Labels")]
        [SerializeField] private VText titleText;

        [Tooltip("The tally. Its format carries both numbers; see Counter Format.")]
        [SerializeField] private VText counterText;

        [SerializeField] private VButton backButton;

        [Tooltip("The full-screen dimmed backdrop. Clicking it closes the shelf, the same as Back.")]
        [SerializeField] private Button backdropButton;

        [SerializeField, TextArea] private string titleLabel = "Letters";

        [Tooltip("The tally, with {0} for how many have been read and {1} for how many there are.")]
        [SerializeField, TextArea] private string counterFormat = "Found {0} of {1}";

        [Tooltip("What an empty row reads. Says that a letter belongs there without saying a word " +
                 "about which one.")]
        [SerializeField, TextArea] private string unreadLabel = "Not found yet";

        [SerializeField, TextArea] private string backLabel = "BACK";

        [Header("Scrolling (only when a level has more letters than authored rows)")]
        [Tooltip("Width of the scrollbar line, in the panel's side margin to the right of the rows.")]
        [SerializeField, Min(1f)] private float scrollbarWidth = 4f;

        [Tooltip("Gap between the right edge of the rows and the scrollbar.")]
        [SerializeField, Min(0f)] private float scrollbarGap = 16f;

        [Tooltip("Room left around the rows inside the scrolling mask, so a row growing under the " +
                 "cursor is not clipped at the edge of the shelf.")]
        [SerializeField, Min(0f)] private float scrollBleed = 8f;

        [Tooltip("The scrollbar's track - the upgrades screen's gold, faint.")]
        [SerializeField] private Color scrollbarTrackColor = new Color(0.7647059f, 0.57254905f, 0.34509805f, 0.25f);

        [Tooltip("The scrollbar's handle - the upgrades screen's gold.")]
        [SerializeField] private Color scrollbarHandleColor = new Color(0.7647059f, 0.57254905f, 0.34509805f, 1f);

        // Set up only when the shelf needed it; null for a level whose letters all fit.
        [System.NonSerialized] private ScrollRect _scroll;

        // For each letter (by its index in the entries), the row it stands in; -1 when it has none.
        // The same as the index when the shelf is read across; different when it is read down its
        // columns, because the grid still places the rows across then down.
        [System.NonSerialized] private int[] _rowOfEntry = System.Array.Empty<int>();

        // The row a note was last opened from, so closing the note hands the pad's selection back
        // to where the player left it rather than to the top of the shelf.
        [System.NonSerialized] private LetterArchiveRow _lastOpened;

        protected override void InitialViewSetup(IViewInitData viewInitData)
        {
            FitShelfTo(ViewModel.Entries.Count);
            WriteRows();
            WriteLabels();

            if (backButton != null)
                backButton.Bind(ViewModel.RequestClose);

            if (backdropButton != null)
                backdropButton.onClick.AddListener(ViewModel.RequestClose);

            // Nothing re-writes these on a language change, and nothing has to: the shelf holds the
            // room while it is open, so the pause menu cannot be raised over it and the settings
            // screen - the only place the language can be changed - cannot be reached from here.
            ApplyNavigation();

            base.InitialViewSetup(viewInitData);
        }

        public override async UniTask Show(CancellationToken ct, bool immediately = false)
        {
            if (IsShown)
                return;

            // Claimed before the fade, as every screen that owns the pad outright does, so the HUD
            // and the room behind are never driveable for the frames this spends coming in.
            GamepadModalFocus.Claim(transform);

            // Always opens at the top of the shelf, where the story starts.
            if (_scroll != null)
            {
                _scroll.verticalNormalizedPosition = 1f;
                _scroll.velocity = Vector2.zero;
            }

            await base.Show(ct, immediately);

            if (this == null || !IsShown)
                return;

            Focus(FirstFocus());
        }

        public override async UniTask Hide(CancellationToken ct, bool immediately = false)
        {
            // Released as the shelf starts leaving rather than once it has gone: the room is the
            // player's again from the moment they have backed out.
            GamepadModalFocus.Release(transform);

            await base.Hide(ct, immediately);
        }

        private void WriteRows()
        {
            if (rows == null)
                return;

            IReadOnlyList<LetterArchiveEntry> entries = ViewModel.Entries;
            string unread = LocalizedText.Get(unreadLabel);

            _rowOfEntry = new int[entries.Count];
            for (int i = 0; i < _rowOfEntry.Length; i++)
                _rowOfEntry[i] = -1;

            for (int i = 0; i < rows.Length; i++)
            {
                LetterArchiveRow row = rows[i];
                if (row == null)
                    continue;

                int entry = EntryAt(i, entries.Count, out bool keepsPlace);

                // A row with no letter behind it is switched off rather than drawn empty. It only
                // happens if the prefab and the enum disagree, which is a thing to notice in the
                // editor, not a hole to draw in the game - or, on a shelf read down its columns,
                // below the end of a short last column. A gap in the middle of the grid keeps its
                // place instead, so the rows after it stay where they belong.
                if (entry < 0)
                {
                    if (keepsPlace)
                        row.ApplyBlank();
                    else
                        row.gameObject.SetActive(false);

                    continue;
                }

                row.gameObject.SetActive(true);
                row.Apply(entry, entries[entry], unread);
                row.Clicked += OnRowClicked;
                _rowOfEntry[entry] = i;
            }

            if (rows.Length < entries.Count)
            {
                Debug.LogWarning(
                    $"[{nameof(LetterArchiveView)}] {entries.Count} letters but only {rows.Length} " +
                    "rows; the last ones cannot be shown.");
            }
        }

        /// <summary>
        /// Which entry stands in the row at grid position <paramref name="slot"/> (the grid places
        /// rows across then down), or -1 for none.
        ///
        /// Read across, that is the slot itself. Read down the columns, the left column holds the
        /// first letters top to bottom and the next column carries on from there, so a player with
        /// every letter can read the story straight through. <paramref name="keepsPlace"/> says an
        /// empty slot has filled rows after it in the grid and must hold its space.
        /// </summary>
        private int EntryAt(int slot, int entryCount, out bool keepsPlace)
        {
            keepsPlace = false;

            if (!ViewModel.FillColumnsFirst)
                return slot < entryCount ? slot : -1;

            int columnCount = ColumnCount;
            int lineCount = Mathf.CeilToInt(entryCount / (float)columnCount);
            int line = slot / columnCount;
            int column = slot % columnCount;

            if (line >= lineCount)
                return -1;

            int entry = column * lineCount + line;
            if (entry < entryCount)
                return entry;

            // An empty cell on the last line is the grid's tail - nothing comes after it. Anywhere
            // above, the next line's rows would slide back into it.
            keepsPlace = line < lineCount - 1;
            return -1;
        }

        /// <summary>
        /// Makes the shelf hold <paramref name="letterCount"/> rows. Nothing happens when the
        /// authored rows already cover it - the house is drawn exactly as it was designed.
        ///
        /// Otherwise the missing rows are cloned from the last authored one (same look, same hover
        /// and press wiring - Instantiate re-points every reference inside the row at the copy), and
        /// the grid, which was sized for the authored rows, is moved into a scrolling viewport:
        ///
        /// <code>
        ///   Rows             (was the grid; now the scroll area, in the grid's old place and size)
        ///     Viewport       (RectMask2D, a little bigger than the area so hovered rows are not clipped)
        ///       Content      (the GridLayoutGroup + a ContentSizeFitter, grows with the rows)
        ///     Scrollbar      (slim, in the panel's side margin, hidden while everything fits)
        /// </code>
        ///
        /// The grid itself is not re-parented under a new object that takes its name, because the
        /// rows' positions and the pad's navigation are all read off the grid component - moving the
        /// rows to a new content object with a copy of its settings keeps every authored value.
        /// The pad needs nothing extra: the gamepad navigator scrolls whatever list the selection
        /// sits in so the selection stays on screen. The wheel scrolls smoothly; dragging is off, so
        /// pressing a row never turns into a scroll.
        /// </summary>
        private void FitShelfTo(int letterCount)
        {
            if (rows == null || rows.Length == 0 || letterCount <= rows.Length)
                return;

            LetterArchiveRow template = rows[rows.Length - 1];
            if (template == null || rowsGrid == null)
                return;

            var all = new List<LetterArchiveRow>(rows);
            for (int i = rows.Length; i < letterCount; i++)
            {
                LetterArchiveRow copy = Instantiate(template, template.transform.parent);
                copy.name = $"Row_{i + 1:00}";
                all.Add(copy);
            }

            rows = all.ToArray();

            var area = rowsGrid.transform as RectTransform;
            if (area == null)
                return;

            // Off before anything new is parented here: Destroy below only takes effect at the end
            // of the frame, and until then an enabled grid would lay the viewport and the scrollbar
            // out as two more cells. Its settings are still read off it below.
            rowsGrid.enabled = false;

            // The content: a new child that takes over the grid, and with it the rows.
            var contentObject = new GameObject("Content", typeof(RectTransform));
            contentObject.layer = area.gameObject.layer;

            var viewportObject = new GameObject("Viewport", typeof(RectTransform), typeof(RectMask2D),
                typeof(Image));
            viewportObject.layer = area.gameObject.layer;

            var viewport = (RectTransform)viewportObject.transform;
            viewport.SetParent(area, false);
            viewport.anchorMin = Vector2.zero;
            viewport.anchorMax = Vector2.one;
            viewport.pivot = new Vector2(0.5f, 0.5f);
            viewport.offsetMin = new Vector2(-scrollBleed, -scrollBleed);
            viewport.offsetMax = new Vector2(scrollBleed, scrollBleed);

            // Invisible, but it catches the wheel over the gaps between rows.
            var catcher = viewportObject.GetComponent<Image>();
            catcher.color = new Color(0f, 0f, 0f, 0f);
            catcher.raycastTarget = true;

            var content = (RectTransform)contentObject.transform;
            content.SetParent(viewport, false);
            content.anchorMin = new Vector2(0f, 1f);
            content.anchorMax = new Vector2(1f, 1f);
            content.pivot = new Vector2(0.5f, 1f);
            content.offsetMin = new Vector2(scrollBleed, 0f);
            content.offsetMax = new Vector2(-scrollBleed, 0f);
            content.anchoredPosition = Vector2.zero;

            GridLayoutGroup grid = contentObject.AddComponent<GridLayoutGroup>();
            grid.cellSize = rowsGrid.cellSize;
            grid.spacing = rowsGrid.spacing;
            grid.startCorner = rowsGrid.startCorner;
            grid.startAxis = rowsGrid.startAxis;
            grid.childAlignment = rowsGrid.childAlignment;
            grid.constraint = rowsGrid.constraint;
            grid.constraintCount = rowsGrid.constraintCount;

            // The bleed is room for the mask only: added to the top and bottom padding so the first
            // row sits exactly where the authored grid put it.
            RectOffset padding = rowsGrid.padding;
            grid.padding = new RectOffset(padding.left, padding.right,
                padding.top + Mathf.RoundToInt(scrollBleed), padding.bottom + Mathf.RoundToInt(scrollBleed));

            var fitter = contentObject.AddComponent<ContentSizeFitter>();
            fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            // In order, so the grid lays them out in the story's order.
            foreach (LetterArchiveRow row in rows)
            {
                if (row != null)
                    row.transform.SetParent(content, false);
            }

            int columnCount = ColumnCount;
            Destroy(rowsGrid);
            rowsGrid = grid;
            columns = columnCount;

            Scrollbar scrollbar = BuildScrollbar(area);

            // Added after the viewport and content exist: the scroll rect wants both on enable.
            var scroll = area.gameObject.AddComponent<NoDragScrollRect>();
            scroll.content = content;
            scroll.viewport = viewport;
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.inertia = true;
            scroll.decelerationRate = 0.135f;
            scroll.verticalScrollbar = scrollbar;
            scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
            scroll.verticalScrollbarSpacing = 0f;

            // The same wheel feel as every other long list in the game.
            area.gameObject.AddComponent<SmoothScroll>();

            LayoutRebuilder.ForceRebuildLayoutImmediate(content);
            scroll.verticalNormalizedPosition = 1f;

            _scroll = scroll;
        }

        /// <summary>
        /// A slim line just right of the rows, in the panel's side margin: a faint track with a gold
        /// handle, the same as the upgrades screen's. Not a stop for the pad - the stick moves
        /// between letters and the list follows - but the mouse can drag it.
        /// </summary>
        private Scrollbar BuildScrollbar(RectTransform area)
        {
            var barObject = new GameObject("Scrollbar", typeof(RectTransform), typeof(Image),
                typeof(Scrollbar));
            barObject.layer = area.gameObject.layer;

            var bar = (RectTransform)barObject.transform;
            bar.SetParent(area, false);
            bar.anchorMin = new Vector2(1f, 0f);
            bar.anchorMax = new Vector2(1f, 1f);
            bar.pivot = new Vector2(0f, 0.5f);
            bar.anchoredPosition = new Vector2(scrollbarGap, 0f);
            bar.sizeDelta = new Vector2(scrollbarWidth, 0f);

            var track = barObject.GetComponent<Image>();
            track.color = scrollbarTrackColor;

            var slidingObject = new GameObject("Sliding Area", typeof(RectTransform));
            slidingObject.layer = barObject.layer;
            var sliding = (RectTransform)slidingObject.transform;
            sliding.SetParent(bar, false);
            sliding.anchorMin = Vector2.zero;
            sliding.anchorMax = Vector2.one;
            sliding.offsetMin = Vector2.zero;
            sliding.offsetMax = Vector2.zero;

            var handleObject = new GameObject("Handle", typeof(RectTransform), typeof(Image));
            handleObject.layer = barObject.layer;
            var handle = (RectTransform)handleObject.transform;
            handle.SetParent(sliding, false);
            handle.offsetMin = Vector2.zero;
            handle.offsetMax = Vector2.zero;

            var handleImage = handleObject.GetComponent<Image>();
            handleImage.color = scrollbarHandleColor;

            var scrollbar = barObject.GetComponent<Scrollbar>();
            scrollbar.handleRect = handle;
            scrollbar.targetGraphic = handleImage;
            scrollbar.direction = Scrollbar.Direction.BottomToTop;
            scrollbar.navigation = new Navigation { mode = Navigation.Mode.None };

            return scrollbar;
        }

        private void WriteLabels()
        {
            titleText?.SetText(LocalizedText.Get(titleLabel));
            backButton?.SetText(LocalizedText.Get(backLabel));

            counterText?.SetText(
                LocalizedText.Format(counterFormat, ViewModel.ReadCount, ViewModel.TotalCount));
        }

        /// <summary>
        /// Puts the pad's selection back on the shelf after a note read off it has been closed.
        /// Unloading the note hands the focus to nothing, and a shelf a stick cannot move on reads
        /// as the game having locked up - so the row that was just read takes it back.
        /// </summary>
        public void RestoreFocus() => Focus(_lastOpened != null ? _lastOpened.Button : FirstFocus());

        private void OnRowClicked(int index)
        {
            int row = index >= 0 && index < _rowOfEntry.Length ? _rowOfEntry[index] : -1;
            if (rows != null && row >= 0 && row < rows.Length)
                _lastOpened = rows[row];

            ViewModel.Open(index);
        }

        /// <summary>
        /// The row the pad starts on: the first letter the player has actually read, in story order,
        /// or Back when they have read none - landing the stick on a row that does nothing would
        /// read as the shelf being broken.
        /// </summary>
        private Selectable FirstFocus()
        {
            if (rows != null)
            {
                foreach (int index in _rowOfEntry)
                {
                    LetterArchiveRow row = index >= 0 && index < rows.Length ? rows[index] : null;
                    if (row != null && row.IsRead && row.Button != null)
                        return row.Button;
                }
            }

            return backButton;
        }

        /// <summary>
        /// Wires the rows to each other and to Back, and to nothing else.
        ///
        /// Every link is explicit for the same reason the save-slots popup's are: Unity's automatic
        /// navigation measures distance, and the nearest thing to the bottom row of a shelf drawn over
        /// the room is a button on the HUD behind it. The modal claim already refuses that focus,
        /// which would leave the stick simply dead at the edge - so the edges are wired deliberately
        /// instead, and an unread row is stepped straight over, because it cannot be pressed.
        ///
        /// Read in grid order, left to right and then down, because that is the order the layout
        /// group places them in and so the order the player sees them.
        /// </summary>
        private void ApplyNavigation()
        {
            if (rows == null || rows.Length == 0)
                return;

            int columnCount = ColumnCount;
            int lineCount = Mathf.CeilToInt(rows.Length / (float)columnCount);

            // The first and last row that can be pressed, anywhere in the grid - not merely in the
            // left column. Taken per column, these were both null for a player whose read letters all
            // happened to sit on the right, and Back was then an explicit node with every direction
            // empty: the stick could get on to it and never get off again.
            Selectable firstPressable = null;
            Selectable lastPressable = null;

            for (int line = 0; line < lineCount; line++)
            {
                for (int column = 0; column < columnCount; column++)
                {
                    Selectable cell = CellAt(line, column, columnCount);
                    if (cell == null)
                        continue;

                    if (firstPressable == null)
                        firstPressable = cell;

                    lastPressable = cell;

                    Navigation navigation = cell.navigation;
                    navigation.mode = Navigation.Mode.Explicit;
                    navigation.selectOnLeft = Sideways(line, column, columnCount, lineCount, -1);
                    navigation.selectOnRight = Sideways(line, column, columnCount, lineCount, 1);
                    navigation.selectOnUp = Vertically(line, column, columnCount, -1, lineCount);
                    navigation.selectOnDown = Vertically(line, column, columnCount, 1, lineCount);
                    cell.navigation = navigation;
                }
            }

            if (backButton == null)
                return;

            Navigation back = backButton.navigation;
            back.mode = Navigation.Mode.Explicit;
            back.selectOnUp = lastPressable;
            back.selectOnDown = firstPressable;
            back.selectOnLeft = null;
            back.selectOnRight = null;
            backButton.navigation = back;
        }

        /// <summary>
        /// How many rows stand side by side. Asked of the grid that actually places them, so a
        /// designer who widens the shelf to three columns moves the stick's idea of "beside" with it
        /// and does not have to remember a second number.
        /// </summary>
        private int ColumnCount =>
            rowsGrid != null && rowsGrid.constraint == GridLayoutGroup.Constraint.FixedColumnCount
                ? Mathf.Max(1, rowsGrid.constraintCount)
                : Mathf.Max(1, columns);

        /// <summary>The button of the row at that place in the grid, or null when it cannot be pressed.</summary>
        private Selectable CellAt(int line, int column, int columnCount)
        {
            if (line < 0)
                return null;

            int index = line * columnCount + column;
            if (index < 0 || index >= rows.Length)
                return null;

            LetterArchiveRow row = rows[index];

            return row != null && row.IsRead && row.Button != null ? row.Button : null;
        }

        /// <summary>
        /// The nearest pressable row in the next column along, wrapping round the end of the row.
        ///
        /// Searched across lines, not only the one the player is on, and that is the fix rather than
        /// a nicety: the shelf fills left to right, so a player's read letters can easily all be in
        /// the right-hand column, and a sideways search confined to one line then found an unread row
        /// and gave up. Pushing left did nothing at all, and the only way across was up and down.
        ///
        /// Nearest by line, stepping outward from where they are, so the selection lands on the row
        /// beside them rather than at the top of the other column.
        /// </summary>
        private Selectable Sideways(int line, int column, int columnCount, int lineCount, int step)
        {
            for (int i = 1; i < columnCount; i++)
            {
                int next = ((column + step * i) % columnCount + columnCount) % columnCount;

                Selectable cell = NearestInColumn(next, line, columnCount, lineCount);
                if (cell != null)
                    return cell;
            }

            return null;
        }

        /// <summary>
        /// The pressable row in that column closest to a given line - the line itself first, then one
        /// away either side, then two, and so on. Null when the column holds nothing pressable.
        /// </summary>
        private Selectable NearestInColumn(int column, int line, int columnCount, int lineCount)
        {
            Selectable here = CellAt(line, column, columnCount);
            if (here != null)
                return here;

            for (int distance = 1; distance < lineCount; distance++)
            {
                Selectable above = CellAt(line - distance, column, columnCount);
                if (above != null)
                    return above;

                Selectable below = CellAt(line + distance, column, columnCount);
                if (below != null)
                    return below;
            }

            return null;
        }

        /// <summary>
        /// The next pressable row up or down the same column. Deliberately does not wrap: running off
        /// the end goes to Back, which is the one thing below the shelf and the way out of it.
        /// </summary>
        private Selectable Vertically(int line, int column, int columnCount, int step, int lineCount)
        {
            for (int next = line + step; next >= 0 && next < lineCount; next += step)
            {
                Selectable cell = CellAt(next, column, columnCount);

                if (cell != null)
                    return cell;
            }

            return backButton;
        }

        private static void Focus(Selectable target)
        {
            if (target == null || !ActiveInputScheme.IsGamepad || EventSystem.current == null)
                return;

            if (!target.gameObject.activeInHierarchy || !target.IsInteractable())
                return;

            EventSystem.current.SetSelectedGameObject(target.gameObject);
        }

        protected override void OnDestroy()
        {
            // Also here, because a view can be torn down without ever being hidden - the archive
            // service drops one that finished loading after its session ended - and a claim nothing
            // releases would leave every menu after it unselectable.
            GamepadModalFocus.Release(transform);

            if (backdropButton != null)
                backdropButton.onClick.RemoveListener(ViewModel.RequestClose);

            if (rows != null)
            {
                foreach (LetterArchiveRow row in rows)
                {
                    if (row != null)
                        row.Clicked -= OnRowClicked;
                }
            }

            base.OnDestroy();
        }
    }
}
