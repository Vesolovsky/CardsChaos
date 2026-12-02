using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.Localization.Settings;
using Vesolovsky.Core.Localization;
using Vesolovsky.Core.Services;
using Vesolovsky.Core.Services.Save;
using Vesolovsky.Game.Services.Save;
using Vesolovsky.Game.Services.Stats;
using Zenject;

namespace Vesolovsky.Game.Letters
{
    /// <summary>
    /// Lets time pass in the room: each <see cref="LetterChapter"/> is a group of letters that
    /// turns up once the level has moved far enough on, announced by a "time went by" beat
    /// (<see cref="TimeSkipOverlay"/>) that darkens the room while they appear.
    ///
    /// Nothing about it is saved. Whether a group is due is read straight off the level's own
    /// progress (the best count of correctly-filed cards, which never goes down) and off the letters
    /// read, both of which the save already keeps - so a reload simply puts back every group that
    /// was due, silently, and a group that comes due while the album or a letter is open waits and
    /// plays the moment the room is the player's again.
    ///
    /// A scene with no chapters (the house) is untouched: its letters keep arriving the way they
    /// always have, through <see cref="LetterAppearanceService"/>.
    /// </summary>
    public class LetterChapters : IInitializable, ITickable, IDisposable
    {
        private readonly ISaveService<GameSave> _saveService;
        private readonly LetterSettings _settings;
        private readonly ILetterCollection _collection;
        private readonly IPlayerStats _stats;
        private readonly IWorldInteractionLock _worldLock;

        private readonly CancellationTokenSource _loadCts = new CancellationTokenSource();
        private readonly List<LetterChapter> _chapters = new List<LetterChapter>();
        private readonly HashSet<LetterChapter> _arrived = new HashSet<LetterChapter>();
        private readonly List<LetterChapter> _due = new List<LetterChapter>();

        private bool _loaded;
        private bool _baselined;
        private TimeSkipOverlay _overlay;
        private IDisposable _worldHandle;

        [Inject]
        public LetterChapters(
            ISaveService<GameSave> saveService,
            LetterSettings settings,
            ILetterCollection collection,
            IPlayerStats stats,
            IWorldInteractionLock worldLock)
        {
            _saveService = saveService;
            _settings = settings;
            _collection = collection;
            _stats = stats;
            _worldLock = worldLock;
        }

        public void Initialize()
        {
            _chapters.AddRange(UnityEngine.Object.FindObjectsByType<LetterChapter>(
                FindObjectsInactive.Include, FindObjectsSortMode.None));

            if (_chapters.Count == 0)
                return;

            // Earliest first, so a load that is past several groups brings them back in story order
            // and a live jump over two at once announces the later one.
            _chapters.Sort((a, b) => a.Progress.CompareTo(b.Progress));

            // Every chaptered letter is placed switched on, where it lies; take them all out of the
            // room before the first frame, and bring back only what is due once the save is in.
            foreach (LetterChapter chapter in _chapters)
            {
                foreach (Letter letter in chapter.Letters)
                {
                    if (letter != null)
                        letter.gameObject.SetActive(false);
                }
            }

            WhenLoaded(_loadCts.Token).Forget();
        }

        private async UniTaskVoid WhenLoaded(CancellationToken token)
        {
            bool canceled = await UniTask
                .WaitUntil(() => _saveService?.CurrentSave != null, cancellationToken: token)
                .SuppressCancellationThrow();

            if (!canceled)
                _loaded = true;
        }

        public void Tick()
        {
            if (!_loaded || _overlay != null && _overlay.IsPlaying)
                return;

            // The level's card total is counted at session start; until it is in, no share of it
            // means anything, and the groups that start the level wait the few frames with it.
            if (_stats.TotalCards <= 0)
                return;

            CollectDue();

            if (!_baselined)
            {
                // Whatever is due the moment the room is ready was due before - the level start, or
                // a past session. It is simply there; announcing it would be news to nobody.
                _baselined = true;
                foreach (LetterChapter chapter in _due)
                    Arrive(chapter);

                return;
            }

            if (_due.Count == 0)
                return;

            // Not over the album, a panel or a letter being read: the beat waits for the room.
            if (_worldLock.IsLocked)
                return;

            LetterChapter announcing = null;
            foreach (LetterChapter chapter in _due)
            {
                if (chapter.Announces)
                    announcing = chapter;
            }

            if (announcing == null)
            {
                foreach (LetterChapter chapter in _due)
                    Arrive(chapter);

                return;
            }

            var arriving = new List<LetterChapter>(_due);
            foreach (LetterChapter chapter in arriving)
                _arrived.Add(chapter);

            PlaySkip(announcing, arriving);
        }

        private void CollectDue()
        {
            _due.Clear();

            int total = _stats.TotalCards;
            int reached = Mathf.Max(_stats.PeakCorrectlyPlaced, _stats.CorrectlyPlacedCards);

            foreach (LetterChapter chapter in _chapters)
            {
                if (chapter == null || _arrived.Contains(chapter))
                    continue;

                int needed = Mathf.CeilToInt(Mathf.Clamp01(chapter.Progress) * total);
                if (reached < needed)
                    continue;

                if (!AllRead(chapter.AfterReading))
                    continue;

                _due.Add(chapter);
            }
        }

        private bool AllRead(IReadOnlyList<LetterId> letters)
        {
            if (letters == null)
                return true;

            for (int i = 0; i < letters.Count; i++)
            {
                if (!_collection.IsCollected(letters[i]))
                    return false;
            }

            return true;
        }

        private void Arrive(LetterChapter chapter)
        {
            _arrived.Add(chapter);
            Reveal(chapter);
        }

        private void Reveal(LetterChapter chapter)
        {
            foreach (Letter letter in chapter.Letters)
            {
                if (letter != null && !_collection.IsCollected(letter.Id))
                    letter.gameObject.SetActive(true);
            }
        }

        private void PlaySkip(LetterChapter announcing, List<LetterChapter> arriving)
        {
            if (_overlay == null)
                _overlay = TimeSkipOverlay.Create(_settings.TimeSkipTimeFont, _settings.TimeSkipCaptionFont);

            // The room is held for the beat: the camera stops and nothing can be picked up while the
            // dark is up, the same as while a letter is being read.
            _worldHandle?.Dispose();
            _worldHandle = _worldLock.Acquire(this);

            // In a script the authored faces cannot draw (kana, hanzi) both lines take the
            // language's handwriting instead; elsewhere the authored ones stay.
            TMP_FontAsset localizedHand = LocalizedFonts.Handwriting();
            TMP_FontAsset captionOverride = NeedsOwnScript() ? localizedHand : null;

            _overlay.Play(
                LocalizedText.Get(announcing.TimeCaption),
                LocalizedText.Get(announcing.Caption),
                localizedHand,
                captionOverride,
                atDark: () =>
                {
                    foreach (LetterChapter chapter in arriving)
                        Reveal(chapter);
                },
                done: () =>
                {
                    _worldHandle?.Dispose();
                    _worldHandle = null;
                });
        }

        private static bool NeedsOwnScript()
        {
            if (!LocalizationSettings.HasSettings || LocalizationSettings.SelectedLocale == null)
                return false;

            string code = LocalizationSettings.SelectedLocale.Identifier.Code;
            return code.StartsWith("zh") || code.StartsWith("ja");
        }

        public void Dispose()
        {
            _loadCts.Cancel();
            _loadCts.Dispose();

            _worldHandle?.Dispose();
            _worldHandle = null;

            if (_overlay != null)
                UnityEngine.Object.Destroy(_overlay.gameObject);
        }
    }
}
