using System;
using System.Globalization;
using System.Threading;
using CardsChaos.Cards;
using CardsChaos.Cards.Album;
using Cysharp.Threading.Tasks;
using PrimeTween;
using RoboRyanTron.SceneReference;
using UnityEngine;
using UnityEngine.UI;
using Vesolovsky.Core.Localization;
using Vesolovsky.Core.Services.Save;
using Vesolovsky.Core.UISystem.UIComponents;
using Vesolovsky.Game.Services.Save;
using Vesolovsky.Game.Services.Stats;
using Zenject;

namespace Vesolovsky.Game.Views.Album
{
    /// <summary>
    /// The album's endgame state. It has one fixed slot for the final card and a run of stat lines
    /// that type themselves out one after another once that card is filed. Filing the card seals the
    /// album while the lines play; once the last one is down and the room saved, the album is the
    /// player's again - they can close it, or go on into the collection - and the level's portal
    /// opens in the room behind it.
    ///
    /// The last level is the exception: its finale is the end of the game, so instead of handing
    /// the album back it fades the screen out and rolls the credits, the way the game ended before
    /// it had a second level.
    ///
    /// It reuses the album's shared drag controller and card inspector, so the final card is dragged
    /// out of the hand and filed exactly like any other; only the layout around it differs.
    /// </summary>
    [AddComponentMenu("CardsChaos/Album/Final Card Layout")]
    public class AlbumFinalCardLayout : MonoBehaviour
    {
        [Header("Slot")]
        [Tooltip("The single fixed slot the final card is filed into.")]
        [SerializeField] private AlbumCardSlot slot;

        [Header("Stat lines, revealed in this order")]
        [SerializeField] private TypewriterText collectedCardsText;
        [SerializeField] private TypewriterText cardsPickedUpText;
        [SerializeField] private TypewriterText thrownCardsText;
        [SerializeField] private TypewriterText skillsUsedText;
        [SerializeField] private TypewriterText timePlayedText;
        [SerializeField] private TypewriterText sessionsPlayedText;
        [SerializeField] private TypewriterText distanceTraveledText;
        [SerializeField] private TypewriterText peakCorrectlyPlacedText;
        [SerializeField] private TypewriterText completionDateText;

        [Header("Timing")]
        [Tooltip("Seconds to wait after the final card lands before the first line types out.")]
        [SerializeField] private float startDelay = 1.5f;

        [Tooltip("Seconds between the start of one line and the next. Keep it above each line's own " +
                 "type-out time (set per line on the Typewriter Text) so the lines do not overlap.")]
        [SerializeField] private float betweenLines = 1.5f;

        [Header("Seal")]
        [Tooltip("A full-screen raycast blocker switched on the moment the card is filed, so nothing " +
                 "in the album can be touched for the rest of the finale.")]
        [SerializeField] private GameObject sealBlocker;

        [Header("Ending")]
        [Tooltip("Full-screen image faded up at the end of the last level's finale; the Credits " +
                 "scene loads once it is fully opaque. Its alpha is driven from here. Kept hidden " +
                 "on every other level, whose finale hands the album back instead.")]
        [SerializeField] private Image fader;

        [Tooltip("Seconds the fade to the Credits scene takes.")]
        [SerializeField] private float fadeDuration = 1.5f;

        [Tooltip("Rolled at the end of the last level's finale. Earlier levels never load it: " +
                 "their finale hands the album back and the portal leads on.")]
        [SerializeField] private SceneReference creditsScene;

        [Header("Cover")]
        [Tooltip("The closing spread's cover image. Its sprite is swapped for the current level's " +
                 "own from the list below.")]
        [SerializeField] private Image cover;

        [Tooltip("One cover per level, first level first. A level past the end of the list shows " +
                 "the last one; an empty entry leaves the image as it is.")]
        [SerializeField] private Sprite[] coversByLevel;

        [Header("Looking back")]
        [Tooltip("Only present when the album is opened from the main menu after the game has " +
                 "been finished: it shuts this closing spread and hands the player through to the " +
                 "collection itself. Never shown during the finale, where the ending has not " +
                 "happened yet.")]
        [SerializeField] private VButton seeCollectionButton;

        [Tooltip("Optional, and only used on that same finished spread: a button over the final " +
                 "card, so a pad can select the card and open its close-up. Put it on a " +
                 "transparent child of the slot rather than on the slot itself, so a mouse click " +
                 "reaches one handler rather than two. Left empty, the card is mouse-only.")]
        [SerializeField] private VButton finalCardButton;

        private IPlayerStats _stats;
        private IEndgameRecord _endgameRecord;
        private ISaveCoordinator _saveCoordinator;
        private ISaveService<GameSave> _saveService;
        private AlbumDragController _drag;
        private IAlbumCardInspector _inspector;
        private Action _seeCollection;
        private bool _initialized;
        private bool _sealed;

        // Optional so the album still builds in an isolated UI test scene with no save behind it;
        // the lines then simply come from the live stats, as they used to.
        [Inject]
        private void Inject(
            [InjectOptional] IEndgameRecord endgameRecord,
            [InjectOptional] ISaveCoordinator saveCoordinator,
            [InjectOptional] ISaveService<GameSave> saveService)
        {
            _endgameRecord = endgameRecord;
            _saveCoordinator = saveCoordinator;
            _saveService = saveService;
        }

        /// <summary>True from the moment the final card is filed - the album may no longer be closed.</summary>
        public bool IsSealed => _sealed;

        /// <summary>
        /// This spread's one slot, but only while it is actually waiting for the final card: the
        /// spread is up, the card has not been filed yet, and this is the finale rather than the
        /// menu's memento of it. Null otherwise.
        ///
        /// It exists for the pad, whose pointer moves between fixed places rather than freely (see
        /// <see cref="AlbumGamepadCursor"/>). This slot sits outside the page strip and the strip
        /// is hidden while this spread is up, so without somewhere to aim, the final card could be
        /// picked up and never put down. The memento is deliberately left out: nothing can be filed
        /// there, and anchoring the pointer on it would stand the button navigator down over the
        /// one screen whose only control is a button.
        /// </summary>
        public AlbumCardSlot AwaitingSlot =>
            slot != null && slot.IsEmpty && !_sealed && _drag != null && isActiveAndEnabled
                ? slot
                : null;

        /// <summary>
        /// Wires the fixed slot to the album's shared drag and inspector and clears the lines. Safe
        /// to call on every open; only the first takes. The stats service may be null (the finale
        /// then reads zeros) since it comes from the scene the album is opened in.
        /// </summary>
        public void Initialize(
            AlbumDragController drag, IAlbumCardInspector inspector, CardSetDefinition endgameSet,
            IPlayerStats stats, Action seeCollection = null)
        {
            ApplyCover();

            if (_initialized)
                return;

            _initialized = true;
            _drag = drag;
            _inspector = inspector;
            _seeCollection = seeCollection;
            _stats = stats;

            if (fader != null)
                fader.gameObject.SetActive(false);

            if (slot != null && endgameSet != null)
                slot.Initialize(drag, inspector, endgameSet.SetId, 0, endgameSet);

            ClearLines();

            if (sealBlocker != null)
                sealBlocker.SetActive(false);

            // The ending has not happened yet; there is nothing to look back on.
            if (seeCollectionButton != null)
                seeCollectionButton.gameObject.SetActive(false);

            // Nor anything to select. During the finale the card is in the player's hand and the
            // pad drives this screen with the album's own pointer, which reaches the slot itself;
            // a button over it would only take the drop away from the slot underneath.
            if (finalCardButton != null)
                finalCardButton.gameObject.SetActive(false);

            if (_drag != null)
                _drag.CardFiledCorrectly += OnCardFiledCorrectly;
        }

        /// <summary>
        /// The same spread, but as a memento rather than as a finale: opened from the main menu
        /// once the game has been finished, with the final card already in its slot and the tally
        /// already written out.
        ///
        /// Nothing types itself and nothing fades to the credits. Those beats were the ending, and
        /// the ending has been had - replaying it every time the player looks at their album would
        /// cheapen it and, worse, make them sit through it. The one thing this spread does that
        /// the finale does not is offer a way onward, into the collection itself.
        /// </summary>
        public void ShowCompleted(
            AlbumDragController drag,
            IAlbumCardInspector inspector,
            CardSetDefinition endgameSet,
            CardRef finalCard,
            Sprite artwork,
            IPlayerStats stats,
            Action seeCollection)
        {
            // Claims the same one-shot guard as the finale: whichever of the two set this layout
            // up owns it for the life of the album.
            _initialized = true;
            _stats = stats;

            ApplyCover();

            // Deliberately not subscribed to CardFiledCorrectly. There is no card to file here,
            // and the finale must not be able to fire a second time from a menu.
            _drag = null;

            if (slot != null && endgameSet != null)
            {
                slot.Initialize(drag, inspector, endgameSet.SetId, 0, endgameSet);

                if (finalCard.IsValid)
                    slot.Fill(finalCard, artwork);
            }

            WriteLines();

            if (sealBlocker != null)
                sealBlocker.SetActive(false);

            // The card is worth a closer look on the spread that keeps it, and this is the only
            // screen in the album where a pad cannot simply point at it: there is nothing to file
            // here, so the album's pointer stands down and the button navigator has the screen. A
            // button over the card gives it a place in that navigation, opening the same close-up
            // a click on the card does.
            if (finalCardButton != null)
            {
                finalCardButton.gameObject.SetActive(true);
                finalCardButton.Bind(() => inspector?.Inspect(slot));
            }

            // The fader is the last step of the finale. Left on it would sit over the album as an
            // opaque sheet the moment this spread is closed.
            if (fader != null)
                fader.gameObject.SetActive(false);

            if (seeCollectionButton == null)
            {
                Debug.LogWarning($"[{nameof(AlbumFinalCardLayout)}] No See Collection button " +
                                 "assigned, so the finished album has no way through to the " +
                                 "collection. Escape still closes it.", this);

                return;
            }

            seeCollectionButton.gameObject.SetActive(true);
            seeCollectionButton.Bind(() => seeCollection?.Invoke());
        }

        private void OnCardFiledCorrectly(AlbumCardSlot filled)
        {
            // Only the final card landing in this layout's own slot begins the finale.
            if (_sealed || filled != slot)
                return;

            _sealed = true;

            if (sealBlocker != null)
                sealBlocker.SetActive(true);

            // Written down now, not at the end of the reveal: this is the instant the game was
            // finished, and leaving it until the credits would risk losing the ending to a quit
            // mid-finale.
            //
            // The tally is settled by this point. Filing a card writes the album first, which
            // raises ICardAlbum.PageChanged - the album's contents changed, not a page turned -
            // and the stats tracker recounts the collection there and then. Only afterwards does
            // the dropped card fly to its slot, and this fires when it lands, a good tenth of a
            // second and several frames later.
            _endgameRecord?.Record();

            RunSequence(destroyCancellationToken).Forget();
        }

        private async UniTaskVoid RunSequence(CancellationToken token)
        {
            if (await Wait(startDelay, token))
                return;

            foreach ((TypewriterText Text, string Value) line in BuildLines())
            {
                line.Text?.Play(line.Value);

                if (await Wait(betweenLines, token))
                    return;
            }

            // The finished room, settled on disk before the album is handed back - or, on the last
            // level, before Credits replaces the room and takes its save contributors with it. The
            // earlier write made by LocalEndgameRecord protects a quit during the reveal; this one
            // closes the finale. A failed write is reported but does not keep the player sealed in.
            bool saved = true;
            if (_saveCoordinator != null && !await _saveCoordinator.SaveNow(force: true))
            {
                saved = false;
                Debug.LogError(
                    $"[{nameof(AlbumFinalCardLayout)}] Could not save the completed room; the " +
                    "album is handed back rather than leaving for the credits, and the next save " +
                    "will try again.",
                    this);
            }

            if (token.IsCancellationRequested)
                return;

            // The last level's finale ends the game: fade out and roll the credits. Only with the
            // room safely on disk - leaving for Credits after a failed write would throw away the
            // last stretch of play, so the album is handed back instead and the room stays.
            if (saved && EndsTheGame && TryFadeToCredits())
                return;

            OnSequenceComplete();
        }

        /// <summary>
        /// Whether this finale is the end of the game rather than of one level: true on the last
        /// level, whose finale rolls the credits. Earlier levels hand the album back and their
        /// portal leads on. Read off the save's level, so it holds in whichever room the album was
        /// built in; with no save behind the album (an isolated UI test) it is handed back.
        /// </summary>
        private bool EndsTheGame
        {
            get
            {
                GameSave save = _saveService?.CurrentSave;
                return save != null && GameLevels.Of(save) >= GameLevels.Last;
            }
        }

        /// <summary>
        /// Each level's album closes on a cover of its own: the one for the save's level, read the
        /// same way as <see cref="EndsTheGame"/>. With no save behind the album (an isolated UI
        /// test) that is the first level's.
        /// </summary>
        private void ApplyCover()
        {
            if (cover == null || coversByLevel == null || coversByLevel.Length == 0)
                return;

            int level = GameLevels.Of(_saveService?.CurrentSave);
            int index = Mathf.Clamp(level - GameLevels.First, 0, coversByLevel.Length - 1);

            if (coversByLevel[index] != null)
                cover.sprite = coversByLevel[index];
        }

        /// <summary>
        /// Fades the screen out and loads the Credits scene, the album staying sealed throughout.
        /// False, with nothing started, when there is no Credits scene to go to - the caller then
        /// hands the album back, which leaves the player in a working room rather than sealed in.
        /// </summary>
        private bool TryFadeToCredits()
        {
            if (creditsScene == null || string.IsNullOrEmpty(creditsScene.SceneName))
            {
                Debug.LogError(
                    $"[{nameof(AlbumFinalCardLayout)}] No Credits scene assigned; handing the " +
                    "album back instead of ending the game.",
                    this);

                return false;
            }

            if (fader == null)
            {
                Debug.LogWarning(
                    $"[{nameof(AlbumFinalCardLayout)}] No fader assigned; loading Credits directly.",
                    this);

                return LoadCredits();
            }

            fader.gameObject.SetActive(true);

            // Start clear whatever the authored alpha, so the fade always runs from transparent.
            Color color = fader.color;
            color.a = 0f;
            fader.color = color;

            Tween.Alpha(fader, 1f, fadeDuration)
                .OnComplete(() =>
                {
                    if (LoadCredits())
                        return;

                    // Nowhere to go after all: lift the black and give the album back.
                    fader.gameObject.SetActive(false);
                    OnSequenceComplete();
                });

            return true;
        }

        private bool LoadCredits()
        {
            try
            {
                creditsScene.LoadScene();
                return true;
            }
            catch (SceneReference.SceneLoadException exception)
            {
                Debug.LogException(exception, this);
                return false;
            }
        }

        /// <summary>
        /// The finale is over and the game is the player's again: the seal comes off, so the album
        /// closes like any other time, and the spread offers the way on into the collection, as
        /// the finished album from the main menu does. Closing it is what opens the portal.
        /// </summary>
        private void OnSequenceComplete()
        {
            _sealed = false;

            if (sealBlocker != null)
                sealBlocker.SetActive(false);

            if (finalCardButton != null && _inspector != null)
            {
                finalCardButton.gameObject.SetActive(true);
                finalCardButton.Bind(() => _inspector?.Inspect(slot));
            }

            if (seeCollectionButton != null && _seeCollection != null)
            {
                seeCollectionButton.gameObject.SetActive(true);
                seeCollectionButton.Bind(() => _seeCollection?.Invoke());
            }
        }

        /// <summary>
        /// The closing tally, in the order it is revealed.
        ///
        /// Once the game has an ending on record, every line comes from it and from nowhere else -
        /// these are the numbers the game finished on, and the live counters carrying on afterwards
        /// (the playtime clock never stops) must not be able to rewrite them. Only a game with no
        /// ending recorded falls back to the live tally: the finale playing for the very first
        /// time, where the ending has just been written and the two agree anyway, and old saves
        /// finished before any of this was kept.
        ///
        /// The last level's spread closes the whole game, so its tally is the whole game's: every
        /// level added together (see <see cref="PlayerStatsTotals"/>). The completion date stays
        /// that level's own - it is the day the game was finished.
        /// </summary>
        private (TypewriterText Text, string Value)[] BuildLines()
        {
            EndgameSummary ending = _endgameRecord?.Summary;

            IPlayerStats s = EndsTheGame
                ? new PlayerStatsSnapshot(WholeGameStats(ending))
                : ending != null ? new PlayerStatsSnapshot(ending.Stats) : _stats;
            DateTime completedAt = ending?.CompletedAt ?? DateTime.Now;

            return new (TypewriterText Text, string Value)[]
            {
                // Each line is looked up whole and then filled in, so a language can put the number
                // wherever its own grammar wants it rather than always after a colon. The units
                // themselves - km, m, h, min - are left as symbols in every language.
                (collectedCardsText, LocalizedText.Format(
                    "Collected cards: {0}/{1}", s?.CorrectlyPlacedCards ?? 0, s?.TotalCards ?? 0)),
                (cardsPickedUpText, LocalizedText.Format(
                    "Cards picked up: {0}", s?.CardsPickedUp ?? 0L)),
                (thrownCardsText, LocalizedText.Format("Cards thrown: {0}", s?.CardsThrown ?? 0L)),
                (skillsUsedText, LocalizedText.Format("Skills used: {0}", s?.SkillsUsed ?? 0L)),
                (timePlayedText, LocalizedText.Format(
                    "Playtime: {0}", StatsFormat.Playtime(s?.PlaytimeSeconds ?? 0d))),
                (sessionsPlayedText, LocalizedText.Format(
                    "Sessions played: {0}", s?.SessionsPlayed ?? 0L)),
                (distanceTraveledText, LocalizedText.Format(
                    "Distance traveled: {0}", FormatDistance(s?.DistanceTraveled ?? 0d))),
                (peakCorrectlyPlacedText, LocalizedText.Format(
                    "Longest correctly placed streak: {0}", s?.PeakCorrectPlacementStreak ?? 0)),
                // Keep the stored completion date culture-independent. Each localized label can
                // still place and punctuate this already-formatted value naturally.
                (completionDateText, LocalizedText.Format(
                    "Completion date: {0}",
                    completedAt.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture))),
            };
        }

        /// <summary>
        /// Every level's tally for the last level's spread: the one frozen with the ending, or - on
        /// an ending recorded before that was kept, or none recorded at all - the levels added up
        /// as they stand, with this level's own frozen tally in place of its live one when there is
        /// one. Only called when <see cref="EndsTheGame"/>, so there is a save to read.
        /// </summary>
        private PlayerStatsData WholeGameStats(EndgameSummary ending)
        {
            if (ending?.AllLevelsStats != null)
                return ending.AllLevelsStats;

            return _saveService.CurrentSave.AllLevelsStats(ending?.Stats);
        }

        /// <summary>Puts every line up at once, fully typed - no reveal.</summary>
        private void WriteLines()
        {
            foreach ((TypewriterText Text, string Value) line in BuildLines())
                line.Text?.SetImmediate(line.Value);
        }

        private void ClearLines()
        {
            SetEmpty(collectedCardsText);
            SetEmpty(cardsPickedUpText);
            SetEmpty(thrownCardsText);
            SetEmpty(skillsUsedText);
            SetEmpty(timePlayedText);
            SetEmpty(sessionsPlayedText);
            SetEmpty(distanceTraveledText);
            SetEmpty(peakCorrectlyPlacedText);
            SetEmpty(completionDateText);
        }

        private static void SetEmpty(TypewriterText text) => text?.SetImmediate(string.Empty);

        private static string FormatDistance(double units)
        {
            int total = Mathf.Max(0, (int)units);
            return $"{total / 1000}km {total % 1000}m";
        }

        private static async UniTask<bool> Wait(float seconds, CancellationToken token)
        {
            return await UniTask.Delay(TimeSpan.FromSeconds(seconds), cancellationToken: token)
                .SuppressCancellationThrow();
        }

        private void OnDestroy()
        {
            if (_drag != null)
                _drag.CardFiledCorrectly -= OnCardFiledCorrectly;
        }
    }
}
