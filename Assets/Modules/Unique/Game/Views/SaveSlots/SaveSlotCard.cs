using System;
using System.Globalization;
using UnityEngine;
using UnityEngine.Localization;
using UnityEngine.Localization.Settings;
using UnityEngine.UI;
using Vesolovsky.Core.Localization;
using Vesolovsky.Core.UISystem.UIComponents;
using Vesolovsky.Game.Services.Save;
using Vesolovsky.Game.Services.Stats;

namespace Vesolovsky.Game.Views
{
    /// <summary>
    /// One save slot in the slot popup: what is in it, and the button that picks it.
    ///
    /// A slot is one of three things, and the card shows exactly one of them:
    /// <list type="bullet">
    /// <item>a game - its mode, when it was last played, how much of the collection is in, how
    /// long it has been played, and a badge once it is finished;</item>
    /// <item>empty - including a save that exists but was never played, which is what quitting
    /// from the menu leaves behind and is no game at all;</item>
    /// <item>damaged - a file that is there but cannot be read, said plainly so the player knows
    /// why a slot they remember filling has nothing to load.</item>
    /// </list>
    ///
    /// Whether the card can be clicked follows from what the popup is for. Starting a new game,
    /// every slot can be picked - an occupied or damaged one is asked about first, by the popup.
    /// Loading, only a slot holding a game can: an empty slot has nothing to load, and a damaged
    /// one cannot be loaded, so both are shown but stay inert.
    ///
    /// Every word on the card is written here in code - a slot number, a date, two counts - so no
    /// label on it may carry a LocalizeStringEvent, which would overwrite what this writes. Each
    /// label keeps its LocalizeTMPFontStyleEvent so the font follows the language. <see cref="Bind"/>
    /// only stores what to show; <see cref="Refresh"/> writes it, and runs again by itself when the
    /// language changes.
    ///
    /// Expected object layout - the root is this component and the button:
    /// <code>
    /// SlotCard            &lt;- Image + VButton + SaveSlotCard (+ ButtonHoverHighlight / HoverScaleEffect)
    ///   Title             &lt;- VText, "Slot 1"
    ///   Details           &lt;- shown only for a slot holding a game
    ///     Mode            &lt;- VText, "Classic"
    ///     LastPlayed      &lt;- VText
    ///     Progress        &lt;- VText, "Cards collected X/Y"
    ///     Playtime        &lt;- VText, "Time played: ..."
    ///   CompletedBadge    &lt;- shown once the game is finished
    ///     Label           &lt;- VText, "Completed"
    ///   Empty             &lt;- VText, "Empty slot"
    ///   Unreadable        &lt;- VText, "This save can't be read"
    /// </code>
    /// </summary>
    [AddComponentMenu("CardsChaos/Save Slots/Save Slot Card")]
    public class SaveSlotCard : MonoBehaviour
    {
        // The English is the string table's lookup key (see LocalizedText), so each of these has to
        // match its row's English column exactly. The four lines a slot shares with the menu and
        // the pause screen are the very same strings, so their translations come for free.
        private const string TitleFormat = "Slot {0}";
        private const string LastPlayedFormat = "Last played: {0:yyyy-MM-dd HH:mm}";
        private const string ProgressFormat = "Cards collected {0}/{1}";
        private const string PlaytimeFormat = "Time played: {0}";
        private const string CompletedText = "Completed";
        private const string EmptyText = "Empty slot";
        private const string UnreadableText = "This save can't be read";

        [Tooltip("The card's button - the whole card is the click target. The popup decides " +
                 "whether it can be clicked; leave it interactable in the prefab.")]
        [SerializeField] private VButton button;

        [Tooltip("\"Slot 1\". Written from code - no LocalizeStringEvent on this label.")]
        [SerializeField] private VText titleLabel;

        [Tooltip("Optional. The group holding the four lines below, shown only for a slot holding a " +
                 "game. Each line is also switched on and off on its own, so without a group the " +
                 "card still works.")]
        [SerializeField] private GameObject detailsGroup;

        [Tooltip("The game's mode - Classic or Discovery.")]
        [SerializeField] private VText modeLabel;

        [Tooltip("When the slot was last played. Hidden for a save from before that was recorded.")]
        [SerializeField] private VText lastPlayedLabel;

        [Tooltip("\"Cards collected X/Y\". Hidden for a save that has no count yet.")]
        [SerializeField] private VText progressLabel;

        [Tooltip("\"Time played: ...\". Hidden while the clock has nothing on it.")]
        [SerializeField] private VText playtimeLabel;

        [Tooltip("Shown on a finished game. Leave it inactive in the prefab.")]
        [SerializeField] private GameObject completedBadge;

        [Tooltip("Optional. The badge's own word, \"Completed\", written from code.")]
        [SerializeField] private VText completedLabel;

        [Tooltip("\"Empty slot\" - shown for a slot with no game in it.")]
        [SerializeField] private VText emptyLabel;

        [Tooltip("\"This save can't be read\" - shown for a slot whose file is damaged.")]
        [SerializeField] private VText unreadableLabel;

        /// <summary>The card was clicked. The popup decides what that means.</summary>
        public event Action<SaveSlotCard> Clicked;

        /// <summary>
        /// The pad's focus arrived on the card. Only ever raised on a pad - see
        /// <see cref="VButton.Selected"/> - and used by the popup to know where to send the focus
        /// back up to from the Back button.
        /// </summary>
        public event Action<SaveSlotCard> Focused;

        [NonSerialized] private SaveSlotSummary _summary;
        [NonSerialized] private SaveSlotsPurpose _purpose;
        [NonSerialized] private int _slot;
        [NonSerialized] private bool _hasContent;

        /// <summary>The slot this card stands for, 1-based. Zero until the popup has said.</summary>
        public int Slot => _slot;

        /// <summary>What was last read for this slot, or null while it is still being read.</summary>
        public SaveSlotSummary Summary => _summary;

        public bool HasSummary => _summary != null;

        public Selectable Button => button;

        /// <summary>A file that is there but could not be read, neither it nor its backup.</summary>
        public bool IsDamaged => _summary != null && _summary.Exists && !_summary.IsReadable;

        /// <summary>A slot holding a game that can be loaded.</summary>
        public bool IsOccupied => _summary != null && !IsDamaged && _summary.IsStarted;

        /// <summary>A slot with no game in it - no file, or a save that was never played.</summary>
        public bool IsEmpty => _summary != null && !IsDamaged && !_summary.IsStarted;

        /// <summary>
        /// Whether starting a new game here would erase something. A damaged file counts: it may
        /// well be a game the player cares about, and only the backup copy being unreadable too
        /// put it out of reach.
        /// </summary>
        public bool NeedsOverwriteConfirm => IsOccupied || IsDamaged;

        /// <summary>Whether the card answers clicks right now.</summary>
        public bool IsClickable => button != null && button.interactable && gameObject.activeSelf;

        private void Awake()
        {
            if (button != null)
            {
                button.Bind(OnClicked);
                button.Selected += OnSelected;
            }
            else
            {
                Debug.LogError($"[{nameof(SaveSlotCard)}] '{name}' has no {nameof(VButton)}, so it " +
                               "can never be picked.", this);
            }

            // Subscribed for the card's whole life rather than while it is enabled. The page it
            // sits on is switched off while the mode tiles are up, and a language changed then
            // would otherwise come back to a card still written in the old one.
            LocalizationSettings.SelectedLocaleChanged += OnSelectedLocaleChanged;
        }

        private void OnDestroy()
        {
            if (button != null)
                button.Selected -= OnSelected;

            LocalizationSettings.SelectedLocaleChanged -= OnSelectedLocaleChanged;
        }

        /// <summary>
        /// Puts the card in its "still reading" state: its number and nothing else, and not
        /// clickable. A card that showed "Empty slot" for the moment before its game was read
        /// would be telling the player their save had gone.
        /// </summary>
        public void ShowPending(int slot)
        {
            _slot = slot;
            _summary = null;
            _hasContent = true;

            Refresh();
        }

        /// <summary>Stores what the card is to show. Writes it straight away, through <see cref="Refresh"/>.</summary>
        public void Bind(SaveSlotSummary summary, SaveSlotsPurpose purpose)
        {
            if (summary == null)
                return;

            _summary = summary;
            _slot = summary.Slot;
            _purpose = purpose;
            _hasContent = true;

            Refresh();
        }

        /// <summary>
        /// Writes every line from what was stored, in the current language, and settles whether
        /// the card can be clicked. A line with nothing true to say is taken away rather than left
        /// blank or filled with a guess.
        /// </summary>
        public void Refresh()
        {
            if (!_hasContent)
                return;

            SetLine(titleLabel, LocalizedText.Format(TitleFormat, _slot));

            bool occupied = IsOccupied;

            if (detailsGroup != null)
                detailsGroup.SetActive(occupied);

            SetLine(modeLabel, occupied ? GameModeNames.Localized(_summary.Mode) : null);
            SetLine(lastPlayedLabel, occupied ? LastPlayedLine() : null);
            SetLine(progressLabel, occupied ? ProgressLine() : null);
            SetLine(playtimeLabel, occupied ? PlaytimeLine() : null);

            if (completedBadge != null)
                completedBadge.SetActive(occupied && _summary.IsCompleted);

            if (completedLabel != null)
                completedLabel.SetText(LocalizedText.Get(CompletedText));

            SetLine(emptyLabel, IsEmpty ? LocalizedText.Get(EmptyText) : null);
            SetLine(unreadableLabel, IsDamaged ? LocalizedText.Get(UnreadableText) : null);

            if (button != null)
                button.interactable = _summary != null
                                      && (_purpose == SaveSlotsPurpose.NewGame || occupied);
        }

        // Formatted invariantly, as the menu's Continue card is: every translation of this line
        // carries its own date pattern, and the player's regional settings must not re-punctuate it.
        private string LastPlayedLine()
        {
            if (!_summary.LastPlayedAt.HasValue)
                return null;

            return string.Format(CultureInfo.InvariantCulture,
                LocalizedText.Get(LastPlayedFormat), _summary.LastPlayedAt.Value);
        }

        private string ProgressLine()
        {
            if (_summary.TotalCards <= 0)
                return null;

            return string.Format(CultureInfo.InvariantCulture,
                LocalizedText.Get(ProgressFormat),
                Mathf.Clamp(_summary.CardsCollected, 0, _summary.TotalCards),
                _summary.TotalCards);
        }

        // Written exactly as the pause menu writes the same clock, so the two never quote one
        // save's playtime in two shapes.
        private string PlaytimeLine()
        {
            if (_summary.PlaytimeSeconds <= 0d)
                return null;

            return LocalizedText.Format(PlaytimeFormat, StatsFormat.Playtime(_summary.PlaytimeSeconds));
        }

        private static void SetLine(VText label, string text)
        {
            if (label == null)
                return;

            bool hasText = !string.IsNullOrEmpty(text);
            label.gameObject.SetActive(hasText);

            if (hasText)
                label.SetText(text);
        }

        private void OnClicked() => Clicked?.Invoke(this);

        private void OnSelected() => Focused?.Invoke(this);

        private void OnSelectedLocaleChanged(Locale locale) => Refresh();
    }
}
