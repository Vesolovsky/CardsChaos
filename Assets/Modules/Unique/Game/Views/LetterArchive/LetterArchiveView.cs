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
    /// how many the player had. So the shelf is deliberately whole - fourteen rows, always - because
    /// the question it answers is "how many am I missing", and a list of only what you have found
    /// cannot answer it.
    ///
    /// The rows are authored, not built: there are exactly as many letters as the LetterId enum has
    /// entries, that number moves about once a year, and fourteen rows in the prefab are fourteen
    /// rows a designer can look at. They are placed by a grid layout group on their parent, so where
    /// they sit is something to drag in the Inspector rather than a number in this file. The view
    /// writes them and nothing else.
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

        // The row a note was last opened from, so closing the note hands the pad's selection back
        // to where the player left it rather than to the top of the shelf.
        [System.NonSerialized] private LetterArchiveRow _lastOpened;

        protected override void InitialViewSetup(IViewInitData viewInitData)
        {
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

            for (int i = 0; i < rows.Length; i++)
            {
                LetterArchiveRow row = rows[i];
                if (row == null)
                    continue;

                // A row with no letter behind it is switched off rather than drawn empty. It only
                // happens if the prefab and the enum disagree, which is a thing to notice in the
                // editor, not a hole to draw in the game.
                bool authored = i < entries.Count;
                row.gameObject.SetActive(authored);

                if (!authored)
                    continue;

                row.Apply(i, entries[i], unread);
                row.Clicked += OnRowClicked;
            }

            if (rows.Length < entries.Count)
            {
                Debug.LogWarning(
                    $"[{nameof(LetterArchiveView)}] {entries.Count} letters but only {rows.Length} " +
                    "rows in the prefab; the last ones cannot be shown. Re-run the archive builder.");
            }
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
            if (rows != null && index >= 0 && index < rows.Length)
                _lastOpened = rows[index];

            ViewModel.Open(index);
        }

        /// <summary>
        /// The row the pad starts on: the first letter the player has actually read, or Back when
        /// they have read none - landing the stick on a row that does nothing would read as the
        /// shelf being broken.
        /// </summary>
        private Selectable FirstFocus()
        {
            if (rows != null)
            {
                foreach (LetterArchiveRow row in rows)
                {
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
