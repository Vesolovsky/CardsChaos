using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using Vesolovsky.Core.Localization;
using Vesolovsky.Core.Services;
using Vesolovsky.Core.Services.Input;
using Vesolovsky.Core.Services.Save;
using Vesolovsky.Core.UISystem;
using Vesolovsky.Core.UISystem.Services;
using Vesolovsky.Core.UISystem.UIComponents;
using Vesolovsky.Game.Localization;
using Vesolovsky.Game.Services.Save;
using Vesolovsky.Game.Services.Skills;
using Vesolovsky.Game.Views;
using Zenject;

namespace Vesolovsky.Game.Letters
{
    /// <summary>
    /// The shelf the player keeps their letters on: how many there are, how many they have read, and
    /// a way to read any of them again.
    /// </summary>
    public interface ILetterArchive
    {
        /// <summary>Whether the shelf is up right now.</summary>
        bool IsOpen { get; }

        /// <summary>How many letters the player has read.</summary>
        int ReadCount { get; }

        /// <summary>How many letters there are to find.</summary>
        int TotalCount { get; }

        /// <summary>Raised when <see cref="ReadCount"/> moves - a letter has been read.</summary>
        event Action Changed;

        /// <summary>
        /// Raised once the room is the player's again after they have read a letter they had not
        /// read before. The HUD's cue to point at its own count: this is the one moment the player
        /// is looking for somewhere to put what they just read.
        /// </summary>
        event Action ReadingFinished;

        /// <summary>Opens the shelf. False when it is already up, or when something else holds the room.</summary>
        bool TryOpen();

        void Close();
    }

    /// <summary>
    /// Opens the letters the player has already read, and says how many are still out there.
    ///
    /// It exists because the letters had no readout at all. One note arrives, says so once, and from
    /// then on nothing in the game knows how many letters there are - so a player who missed that
    /// one line had no way to find out they were missing anything. Half of the fix is the count on
    /// the HUD; this is the other half, the place that count leads to.
    ///
    /// Built in the shape of <see cref="LetterInspector"/>, which it sits beside: it holds the
    /// world-interaction lock while it is up, so the camera stops and cards cannot be picked up
    /// behind it, and it reads Escape and the pad's Back directly rather than through a focused
    /// button. Reading a letter from the shelf opens the same <see cref="LetterView"/> the room
    /// opens, over the shelf; backing out of that goes back to the shelf, not to the room.
    ///
    /// It is READ-ONLY about what has been read, and that is not an implementation detail. Nothing
    /// in here may call <see cref="ILetterCollection.MarkCollected"/> or <see cref="Letter.Collect"/>:
    /// a letter marked read from a list the player is only browsing would be a Steam achievement
    /// they never earned, and Steam does not take those back. Re-reading builds the view's init data
    /// from the letter and spawns the view itself for exactly that reason - going through
    /// <see cref="ILetterInspector.TryOpen"/> would mark it.
    /// </summary>
    public class LetterArchive : ITickable, ILetterArchive, IDisposable
    {
        /// <summary>
        /// The order the shelf stands in: the order <see cref="LetterId"/> declares them, which
        /// keeps each correspondent's notes together and ends on the certificate.
        ///
        /// Written out rather than read off the enum because <see cref="Enum.GetValues"/> hands back
        /// ids sorted by their number, and the numbers are arbitrary - sorted, the endgame
        /// certificate comes second and the opening letter fourth. Anything the enum has and this
        /// list does not is appended rather than dropped, so a letter added later still appears; put
        /// it in its place here to have it read in order.
        /// </summary>
        private static readonly LetterId[] ShelfOrder =
        {
            LetterId.TheGranCollector_WelcomeLetter,
            LetterId.TheGranCollector_UnderBigPileLetter,
            LetterId.TheGranCollector_TheRightPage,
            LetterId.TheGranCollector_GotCarriedAway,
            LetterId.TheGranCollector_LoveLetterHesitate,
            LetterId.TheGranCollector_LoveLetter,
            LetterId.TheGranCollector_WasThatMagic,
            LetterId.TheGranCollector_IrritatedProgress,
            LetterId.TheGranCollector_Admire,
            LetterId.Mira_WelcomeLetter,
            LetterId.Mira_IgnoreGrandCollector,
            LetterId.Mira_FinishTheCollection,
            LetterId.Mira_UniqueWands,
            LetterId.CertificateLetter,
        };

        // What the certificate's row is named. It is the one letter in the game authored with no
        // author, so without this its row would be the only blank one on the shelf - and it would
        // turn blank at the moment it is earned.
        private const string CertificateSignature = "Certificate";

        /// <summary>
        /// What each letter is called on the shelf.
        ///
        /// Titles rather than the letters' own opening lines, which is what the shelf showed first
        /// and could not do the one job a row has: several letters open on the same words - two of
        /// the Grand Collector's both begin "Mira," - so two rows read identically and the player had
        /// to open both to tell them apart.
        ///
        /// Here rather than on the Letter component in the scene, because a title is how the archive
        /// refers to a letter rather than part of the letter, and because the gameplay scene is the
        /// largest and most over-ridden file in the project - fourteen edits to it to carry fourteen
        /// strings is a poor trade. English, looked up by that English at read time like every other
        /// line the code writes.
        /// </summary>
        private static readonly Dictionary<LetterId, string> TitlesById =
            new Dictionary<LetterId, string>
            {
                { LetterId.TheGranCollector_WelcomeLetter, "The Challenge" },
                { LetterId.TheGranCollector_UnderBigPileLetter, "Where Are the Cards?" },
                { LetterId.TheGranCollector_TheRightPage, "The Right Page" },
                { LetterId.TheGranCollector_GotCarriedAway, "A Small Confession" },
                { LetterId.TheGranCollector_LoveLetterHesitate, "Forget This" },
                { LetterId.TheGranCollector_LoveLetter, "Do Not Read Into It" },
                { LetterId.TheGranCollector_WasThatMagic, "Was That Magic?" },
                { LetterId.TheGranCollector_IrritatedProgress, "How Irritating" },
                { LetterId.TheGranCollector_Admire, "Not Praise" },
                { LetterId.Mira_WelcomeLetter, "Patience, Not Magic" },
                { LetterId.Mira_IgnoreGrandCollector, "He Hates Being Ignored" },
                { LetterId.Mira_FinishTheCollection, "The Thousandth Card" },
                { LetterId.Mira_UniqueWands, "My Old Wands" },
                { LetterId.CertificateLetter, "The Collection, Restored" },
            };

        private readonly IWorldInteractionLock _worldLock;
        private readonly ILetterCollection _collection;
        private readonly LetterSettings _settings;
        private readonly ISceneViewsService _sceneViews;
        private readonly ISaveService<GameSave> _saveService;
        private readonly ISkillGate _skillGate;
        private readonly DynamicViewsCanvas _canvas;
        private readonly InputAction _toggle;
        private readonly InputAction _cancel;
        private readonly InputAction _back;
        private readonly InputAction _flip;

        private readonly Dictionary<LetterId, Letter> _lettersById = new Dictionary<LetterId, Letter>();
        private bool _found;

        private LetterArchiveView _view;
        private LetterView _letterView;
        private IDisposable _worldHandle;
        private int _openedFrame = -1;
        private int _letterOpenedFrame = -1;

        // Bumped on every open and close, for the shelf and for a letter read off it separately. A
        // view still loading when its session ends sees the number has moved and unloads itself on
        // arrival instead of appearing over whatever the player is looking at by then.
        private int _generation;
        private int _letterGeneration;

        // Set from a view's close callback (off the UI event), acted on in Tick so the close runs on
        // our own update rather than re-entrant inside the view's click handler.
        private bool _closeRequested;
        private bool _letterCloseRequested;

        // A note asked for off a row but not on screen yet. Set the moment it is asked for rather
        // than when the view lands, because the view lands a good fraction of a second later - the
        // spawn waits on Addressables and on the note's own fade - and in between the shelf's own
        // branch would read Escape and tear the whole shelf down, leaving the note to finish fading
        // in over a room that is live again.
        private bool _letterPending;

        // Whether the skills are being held off on our account. See SetSkillGate.
        private bool _skillGateHeld;

        // A letter the player had not read before has been read; the HUD gets pointed at its count
        // as soon as the room is theirs again - not while the note is still open over it.
        private bool _attentionPending;

        // The save the count was last reported against. The letters are read out of it, and it
        // arrives after the HUD has already asked once - so without this the readout would sit on
        // the zero it was built with for the whole session. A reference compare, because a new
        // game in another slot is a different object and has a different answer.
        private GameSave _countedSave;

        // The lock is the marker rather than the view, so a shelf still loading already counts as
        // open: the press that opened it must not be read again as a second open.
        public bool IsOpen => _worldHandle != null;

        public int TotalCount => Order.Count;

        public int ReadCount
        {
            get
            {
                int read = 0;
                foreach (LetterId id in Order)
                {
                    if (_collection.IsCollected(id))
                        read++;
                }

                return read;
            }
        }

        public event Action Changed;
        public event Action ReadingFinished;

        [Inject]
        public LetterArchive(
            IWorldInteractionLock worldLock,
            ILetterCollection collection,
            LetterSettings settings,
            ISceneViewsService sceneViews,
            ISaveService<GameSave> saveService,
            IInputActions input,
            [InjectOptional] ISkillGate skillGate,
            [InjectOptional] DynamicViewsCanvas canvas)
        {
            _worldLock = worldLock;
            _collection = collection;
            _settings = settings;
            _sceneViews = sceneViews;
            _saveService = saveService;
            _skillGate = skillGate;
            _canvas = canvas;
            _toggle = input.Find(GameInputActions.ToggleLetters);
            _cancel = input.Find(GameInputActions.Cancel);
            _back = input.Find(GameInputActions.Back);
            _flip = input.Find(GameInputActions.FlipCard);

            _collection.Collected += OnLetterCollected;
        }

        public bool TryOpen()
        {
            if (IsOpen)
                return false;

            // Refused rather than stacked when the album, the upgrades screen or a letter has the
            // room, the same way the upgrades screen refuses. There is no view stack to put it on.
            if (_worldLock.IsLocked)
                return false;

            _openedFrame = Time.frameCount;
            _closeRequested = false;

            _worldHandle = _worldLock.Acquire(this);

            // The world lock is not enough on its own. Hand Sort deliberately looks past it so it
            // goes on working inside the album, and asks instead whether a close-up is open - which
            // the shelf is not - so without the gate a press of Hand Sort behind the shelf would
            // re-stack the hand, spend its cooldown and play its sound, with nothing on screen to
            // say why.
            SetSkillGate(true);

            OpenArchiveAsync(++_generation, BuildEntries()).Forget();

            return true;
        }

        public void Close()
        {
            CloseLetter();

            _generation++;
            _closeRequested = false;

            if (_view != null)
            {
                _view.Unload().Forget();
                _view = null;
            }

            SetSkillGate(false);

            _worldHandle?.Dispose();
            _worldHandle = null;
        }

        public void Tick()
        {
            ReportCountWhenSaveArrives();

            // A letter read off the shelf is the layer in front: backing out of it goes back to the
            // shelf, and the pad's flip button swaps its font, exactly as in the room.
            if (_letterPending || _letterView != null || _letterCloseRequested)
            {
                TickLetter();
                return;
            }

            if (IsOpen)
            {
                if (Time.frameCount == _openedFrame)
                    return;

                if (_closeRequested || Cancelled() || Pressed(_toggle))
                    Close();

                return;
            }

            // Opening is read here rather than on the HUD so the key works whether or not the HUD's
            // count is on screen, and so there is one place that decides whether the shelf may open.
            if (Pressed(_toggle) && !_worldLock.IsLocked)
            {
                TryOpen();
                return;
            }

            RaiseAttentionWhenRoomIsFree();
        }

        public void Dispose()
        {
            _collection.Collected -= OnLetterCollected;

            _letterGeneration++;
            _generation++;
            _letterPending = false;

            if (_letterView != null)
            {
                _letterView.Unload().Forget();
                _letterView = null;
            }

            if (_view != null)
            {
                _view.Unload().Forget();
                _view = null;
            }

            SetSkillGate(false);

            _worldHandle?.Dispose();
            _worldHandle = null;
        }

        // --- The shelf ---

        private static IReadOnlyList<LetterId> Order => OrderCache.Value;

        /// <summary>
        /// The shelf order, with any id the enum has and <see cref="ShelfOrder"/> forgot appended, so
        /// a letter added later shows up somewhere rather than nowhere. Built once.
        /// </summary>
        private static class OrderCache
        {
            internal static readonly IReadOnlyList<LetterId> Value = Build();

            private static IReadOnlyList<LetterId> Build()
            {
                var order = new List<LetterId>(ShelfOrder);
                var known = new HashSet<LetterId>(ShelfOrder);

                foreach (LetterId id in (LetterId[])Enum.GetValues(typeof(LetterId)))
                {
                    if (known.Add(id))
                        order.Add(id);
                }

                return order;
            }
        }

        private LetterArchiveEntry[] BuildEntries()
        {
            IReadOnlyList<LetterId> order = Order;
            var entries = new LetterArchiveEntry[order.Count];

            for (int i = 0; i < order.Count; i++)
            {
                LetterId id = order[i];
                bool read = _collection.IsCollected(id);

                if (!read)
                {
                    // Nothing about an unread letter is handed to the view - not the author, not a
                    // single word of it. The row's job is to say that something belongs there.
                    entries[i] = new LetterArchiveEntry(string.Empty, string.Empty, isRead: false);
                    continue;
                }

                Letter letter = Find(id);
                entries[i] = letter != null
                    ? new LetterArchiveEntry(Signature(letter), Title(id), isRead: true)
                    : new LetterArchiveEntry(string.Empty, string.Empty, isRead: false);
            }

            return entries;
        }

        /// <summary>
        /// Who signed the note, on one line. The roster's display name can be two - Mira's carries
        /// her title under her name, in its own size - and a row has room for one.
        /// </summary>
        private string Signature(Letter letter)
        {
            // The certificate is signed by both of them and carries no author of its own, so the
            // roster has nothing to give. Named for what it is instead.
            if (letter.IsCertificate)
                return LocalizedText.Get(CertificateSignature);

            LetterAuthorInfo authorInfo = _settings?.GetAuthor(letter.Author);
            string name = authorInfo != null ? authorInfo.DisplayName : string.Empty;

            return FirstLine(LocalizedText.Get(name));
        }

        /// <summary>
        /// The first line of a value, trimmed. The roster's display name can be two - Mira's carries
        /// her title under her name, in its own size - and a row has room for one.
        /// </summary>
        private static string FirstLine(string value)
        {
            if (string.IsNullOrEmpty(value))
                return string.Empty;

            int breakAt = value.IndexOf('\n');
            string line = breakAt >= 0 ? value.Substring(0, breakAt) : value;

            return line.Trim();
        }

        /// <summary>
        /// What the letter is called. An id the title table has not been told about falls back to
        /// nothing rather than to the enum's own name, which is a developer's word and not a title.
        /// </summary>
        private static string Title(LetterId id) =>
            TitlesById.TryGetValue(id, out string title) ? LocalizedText.Get(title) : string.Empty;

        private async UniTaskVoid OpenArchiveAsync(int generation, LetterArchiveEntry[] entries)
        {
            if (_sceneViews == null || _canvas == null)
            {
                Debug.LogError(
                    $"[{nameof(LetterArchive)}] No DynamicViewsCanvas or scene views service; the " +
                    "letters shelf cannot be shown. Press Escape to hand the room back.");

                return;
            }

            var definition = new LetterArchiveViewDefinition
            {
                ViewModelInitData = new LetterArchiveViewModelInitData
                {
                    Entries = entries,
                    OpenRequested = OnRowOpenRequested,
                    CloseRequested = RequestClose,
                },
            };

            // AddView does not hand back the view it makes, so note which exist before the spawn and
            // take whichever one is new afterwards.
            var before = new HashSet<IView>(_sceneViews.LoadedViews);
            await _sceneViews.AddView(definition, _canvas.transform, throughQueue: false);

            LetterArchiveView created = null;
            foreach (IView view in _sceneViews.LoadedViews)
            {
                if (view is LetterArchiveView archiveView && !before.Contains(archiveView))
                {
                    created = archiveView;
                    break;
                }
            }

            if (created == null)
                return;

            // Closed while it was still loading - drop it.
            if (generation != _generation)
            {
                created.Unload().Forget();
                return;
            }

            _view = created;
        }

        private void RequestClose() => _closeRequested = true;

        // Tracked rather than written blind, so a gate we never raised is never lowered.
        private void SetSkillGate(bool blocked)
        {
            if (_skillGate == null || _skillGateHeld == blocked)
                return;

            _skillGateHeld = blocked;
            _skillGate.Blocked = blocked;
        }

        // --- A letter read off the shelf ---

        private void OnRowOpenRequested(int index)
        {
            IReadOnlyList<LetterId> order = Order;
            if (index < 0 || index >= order.Count || _letterView != null)
                return;

            LetterId id = order[index];

            // Browsing cannot make a letter read. Refused rather than guarded further up, so this
            // holds however the shelf is driven.
            if (!_collection.IsCollected(id))
                return;

            Letter letter = Find(id);
            if (letter == null)
                return;

            _letterOpenedFrame = Time.frameCount;
            _letterCloseRequested = false;
            _letterPending = true;

            OpenLetterAsync(++_letterGeneration, BuildLetterInitData(letter)).Forget();
        }

        /// <summary>
        /// The same note the room opens, built the same way - minus everything about the room. No
        /// mark, no collect, no second lock: the shelf already holds it.
        /// </summary>
        private LetterViewModelInitData BuildLetterInitData(Letter letter)
        {
            if (letter.IsCertificate)
            {
                return new LetterViewModelInitData(
                    string.Empty, string.Empty, null, isCertificate: true, RequestCloseLetter);
            }

            LetterAuthorInfo authorInfo = _settings?.GetAuthor(letter.Author);
            string signature = authorInfo != null ? authorInfo.DisplayName : string.Empty;
            TMP_FontAsset font = authorInfo != null ? authorInfo.Font : null;

            // The author's hand, unless the language cannot be written in it - the same swap the
            // room makes, for the same reason: AlexBrush has no kana and no hanzi.
            TMP_FontAsset localizedHand = LocalizedFonts.Handwriting();
            if (localizedHand != null)
                font = localizedHand;

            return new LetterViewModelInitData(
                LocalizedText.Get(letter.Body), signature, font, isCertificate: false,
                RequestCloseLetter);
        }

        private async UniTaskVoid OpenLetterAsync(int generation, LetterViewModelInitData initData)
        {
            if (_sceneViews == null || _canvas == null)
                return;

            var definition = new LetterViewDefinition { ViewModelInitData = initData };

            var before = new HashSet<IView>(_sceneViews.LoadedViews);
            await _sceneViews.AddView(definition, _canvas.transform, throughQueue: false);

            LetterView created = null;
            foreach (IView view in _sceneViews.LoadedViews)
            {
                if (view is LetterView letterView && !before.Contains(letterView))
                {
                    created = letterView;
                    break;
                }
            }

            if (created == null)
                return;

            if (generation != _letterGeneration)
            {
                created.Unload().Forget();
                return;
            }

            _letterPending = false;
            _letterView = created;
        }

        private void RequestCloseLetter() => _letterCloseRequested = true;

        private void TickLetter()
        {
            // The press that opened the note is still being reported this frame; ignore the frame
            // entirely so that same press cannot also be read as a close.
            if (Time.frameCount == _letterOpenedFrame)
                return;

            // Asked for but not on screen yet. Backing out now calls the note off and leaves the
            // shelf standing, rather than closing the shelf and letting the note arrive over a room
            // that is the player's again.
            if (_letterView == null)
            {
                if (_letterCloseRequested || Cancelled())
                    CloseLetter();

                return;
            }

            if (ActiveInputScheme.IsGamepad && Pressed(_flip))
            {
                _letterView.TogglePlainFont();
                return;
            }

            if (_letterCloseRequested || Cancelled())
                CloseLetter();
        }

        private void CloseLetter()
        {
            // Bumped first, so a note still on its way sees the number has moved and unloads itself
            // on arrival instead of appearing after the player has already backed out of it.
            _letterGeneration++;
            _letterCloseRequested = false;
            _letterPending = false;

            if (_letterView == null)
                return;

            _letterView.Unload().Forget();
            _letterView = null;

            // The shelf is the layer behind, and it is still up - give the pad its selection back,
            // which unloading the note does not do on its own.
            _view?.RestoreFocus();
        }

        // --- Counting ---

        private void OnLetterCollected(LetterId id)
        {
            Changed?.Invoke();

            // Only a letter read for the first time is worth pointing at, and only once the player
            // is back in the room - the note is still open over the HUD at this moment.
            _attentionPending = true;
        }

        /// <summary>
        /// Says the count has changed when the save the count comes from has. Nothing else can:
        /// loading a game does not raise <see cref="ILetterCollection.Collected"/> for the letters
        /// it already holds, so the only word the readout would ever get is the first one, taken
        /// before there was a save to read.
        /// </summary>
        private void ReportCountWhenSaveArrives()
        {
            GameSave save = _saveService?.CurrentSave;
            if (ReferenceEquals(save, _countedSave))
                return;

            _countedSave = save;
            Changed?.Invoke();
        }

        private void RaiseAttentionWhenRoomIsFree()
        {
            if (!_attentionPending || _worldLock.IsLocked)
                return;

            _attentionPending = false;
            ReadingFinished?.Invoke();
        }

        // --- Letters in the scene ---

        /// <summary>
        /// The letter with that id, found however it is standing - lying in the room, switched off
        /// because it has been read, or waiting its turn to arrive.
        ///
        /// The inactive-including overload, deliberately: every letter the shelf is for is switched
        /// off, so the other one would find none of them. Cached, because the walk is over the whole
        /// scene and the answer cannot change - letters are placed at author time and never spawned.
        /// </summary>
        private Letter Find(LetterId id)
        {
            if (!_found)
            {
                _found = true;

                Letter[] letters = UnityEngine.Object.FindObjectsByType<Letter>(
                    FindObjectsInactive.Include, FindObjectsSortMode.None);

                foreach (Letter letter in letters)
                {
                    if (letter != null)
                        _lettersById[letter.Id] = letter;
                }
            }

            return _lettersById.TryGetValue(id, out Letter found) ? found : null;
        }

        // --- Input ---

        private bool Cancelled() =>
            Pressed(_cancel) || ActiveInputScheme.IsGamepad && Pressed(_back);

        private static bool Pressed(InputAction action) =>
            action != null && action.WasPressedThisFrame();
    }
}
