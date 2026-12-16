using System;
using System.Collections.Generic;
using System.Threading;
using CardsChaos.Cards;
using Cysharp.Threading.Tasks;
using Vesolovsky.Core.Services.Achievements;
using Vesolovsky.Core.Services.Save;
using Vesolovsky.Game.Letters;
using Vesolovsky.Game.Services.Progress;
using Vesolovsky.Game.Services.Save;
using Vesolovsky.Game.Services.Stats;
using Vesolovsky.Game.Services.Upgrades;
using Vesolovsky.Game.Upgrades;
using Zenject;

namespace Vesolovsky.Game.Services.Achievements
{
    /// <summary>
    /// Watches the game for the conditions behind the achievements and awards them.
    ///
    /// Nothing here keeps state of its own. Every condition is a question asked of a service that
    /// already knows the answer and already persists it - the progress tally for finished sets, the
    /// player stats for the filed and boxed high-water marks, the upgrade service for claimed tasks
    /// and bought levels, the letter collection for what has been read, the alphabetical run for
    /// whether the album is still going in A-to-Z. The two that are moments rather than states - a
    /// house of cards coming down - ride the collapse event.
    ///
    /// That is why re-checking everything is safe and is in fact what happens on every load: Steam
    /// is the record of what has been earned, so a condition already met just reads back as earned
    /// and awards nothing. It is also what lets this ship after players already have saves - their
    /// existing progress is picked up the first time they launch the new build.
    ///
    /// The one thing written down is for the achievements that ask for everything on every level
    /// (<see cref="GameAchievements.AsksEveryLevel"/>): only the level being played can be asked,
    /// so each level that meets one is noted in the save
    /// (<see cref="GameSave.AchievementLevels"/>), and the achievement awards once every level is.
    /// That note is itself re-derived on every load of a level, so a save from before it existed
    /// catches up the first time each level is played. Nothing is ever taken back: an achievement
    /// already on the account stays earned whatever the levels say.
    /// </summary>
    public class AchievementTracker : IInitializable, IDisposable
    {
        private readonly IAchievementService _achievements;
        private readonly ISaveService<GameSave> _saveService;
        private readonly ISaveCoordinator _saveCoordinator;
        private readonly ICollectionProgress _progress;
        private readonly ICardCatalog _cardCatalog;
        private readonly IPlayerStats _stats;
        private readonly IUpgradeService _upgrades;
        private readonly UpgradeCatalog _upgradeCatalog;
        private readonly ILetterCollection _letters;
        private readonly IAlphabeticalRun _alphabeticalRun;

        private readonly CancellationTokenSource _loadCts = new CancellationTokenSource();

        private bool _subscribed;

        // The level this room plays, taken from the save once it is in. Fixed for the life of the
        // scene: a level switch reloads the room, and every per-level answer here is about this one.
        private int _level;

        [Inject]
        public AchievementTracker(
            IAchievementService achievements,
            ISaveService<GameSave> saveService,
            ICollectionProgress progress,
            ICardCatalog cardCatalog,
            IPlayerStats stats,
            IUpgradeService upgrades,
            UpgradeCatalog upgradeCatalog,
            IAlphabeticalRun alphabeticalRun,
            [InjectOptional] ILetterCollection letters,
            [InjectOptional] ISaveCoordinator saveCoordinator)
        {
            _achievements = achievements;
            _saveService = saveService;
            _progress = progress;
            _cardCatalog = cardCatalog;
            _stats = stats;
            _upgrades = upgrades;
            _upgradeCatalog = upgradeCatalog;
            _letters = letters;
            _alphabeticalRun = alphabeticalRun;
            _saveCoordinator = saveCoordinator;
        }

        public void Initialize()
        {
            // The house collapse is the one condition that can fire before the save is in - a house
            // knocked over in the first second of a session - so it is subscribed straight away
            // rather than behind the load. Awarding without a save is fine: it asks nothing of one.
            CardHouse.Collapsed += OnHouseCollapsed;

            SubscribeWhenLoaded(_loadCts.Token).Forget();
        }

        public void Dispose()
        {
            _loadCts.Cancel();
            _loadCts.Dispose();

            CardHouse.Collapsed -= OnHouseCollapsed;

            if (!_subscribed)
                return;

            _progress.SetCompleted -= OnSetCompleted;
            _stats.Changed -= OnStatsChanged;
            _upgrades.Changed -= OnUpgradesChanged;
            if (_letters != null) _letters.Collected -= OnLetterCollected;
        }

        private async UniTaskVoid SubscribeWhenLoaded(CancellationToken token)
        {
            // The save loads asynchronously and is not in at Zenject init time, the same as the
            // world restore and the letter collection - wait for it before reading any tally.
            bool canceled = await UniTask
                .WaitUntil(() => _saveService?.CurrentSave != null, cancellationToken: token)
                .SuppressCancellationThrow();

            if (canceled)
                return;

            _level = GameLevels.Of(_saveService.CurrentSave);

            // Checked against the catalog of the level being played: the set groups only on level 1,
            // whose sets they are, and each level's own endgame set.
            Func<string, bool> setExists = null;
            if (_cardCatalog != null)
                setExists = setId => _cardCatalog.FindSet(setId) != null;

            GameAchievements.Validate(_level, setExists);

            _progress.SetCompleted += OnSetCompleted;
            _stats.Changed += OnStatsChanged;
            _upgrades.Changed += OnUpgradesChanged;
            if (_letters != null) _letters.Collected += OnLetterCollected;
            _subscribed = true;

            // Catch up on everything this save already satisfies. Anything Steam has recorded is
            // skipped, so a returning player is not showered in toasts for old work; anything they
            // finished while Steam was closed, or before this build shipped, lands now.
            EvaluateCollections();
            EvaluateCounts();
            EvaluateLetters();
            EvaluateUpgrades();
        }

        // --- Live sources ---

        private void OnSetCompleted(string setId) => EvaluateCollections();

        private void OnStatsChanged() => EvaluateCounts();

        private void OnUpgradesChanged(UpgradeDefinition _) => EvaluateUpgrades();

        private void OnLetterCollected(LetterId _) => EvaluateLetters();

        private void OnHouseCollapsed(CardHouse house, HouseCollapseCause cause)
        {
            switch (cause)
            {
                case HouseCollapseCause.Levitate:
                    _achievements.Unlock(AchievementId.HouseByLevitate);
                    break;

                case HouseCollapseCause.StruckByCard:
                    _achievements.Unlock(AchievementId.HouseByThrow);
                    break;
            }
        }

        // --- Conditions ---

        /// <summary>
        /// The set-group achievements, the endgame card, and the A-Z. Each group asks for every one
        /// of its sets to be finished; the tally behind that is permanent, so a group once satisfied
        /// stays satisfied even if the player empties a page afterwards.
        /// </summary>
        private void EvaluateCollections()
        {
            foreach (KeyValuePair<AchievementId, string[]> group in GameAchievements.BySetGroup)
            {
                if (AreAllCompleted(group.Value))
                    Earn(group.Key);
            }

            // The whole collection, filed in the album's own A-to-Z order. The order half of it is
            // the run watch's business - it has been latching every card the player filed since the
            // save began; all this adds is that the collection is actually finished.
            if (IsClassicGame
                && _alphabeticalRun != null
                && _alphabeticalRun.IsIntact
                && IsCollectionComplete())
            {
                Earn(AchievementId.AlbumAlphabetical);
            }

            // The level's one-card endgame set. Filing its card is the last move in the level, which
            // is what this marks - not the "all cards filed" moment that slid the card out in the
            // first place.
            string endgameSetId = GameAchievements.EndgameSetId(_level);
            if (!string.IsNullOrEmpty(endgameSetId) && _progress.IsSetCompleted(endgameSetId))
                Earn(AchievementId.TheCollector);
        }

        /// <summary>
        /// Whether the game being played is a Classic one - the only mode the A-to-Z can be earned
        /// in. A Discovery album lists its categories in whatever order the player has put them,
        /// so "filled A to Z" would mean nothing there, or be free.
        ///
        /// The run is already broken in such a game - it is created that way, and the watch reads
        /// it so whatever the file says - so this is a second lock on the same door. It is here as
        /// well because this is the line that actually talks to Steam, and an achievement handed
        /// out by mistake is not one anybody can fairly take back from the player.
        /// </summary>
        private bool IsClassicGame
        {
            get
            {
                GameSave save = _saveService?.CurrentSave;
                return save != null && save.Mode == GameMode.Classic;
            }
        }

        private bool AreAllCompleted(string[] setIds)
        {
            foreach (string setId in setIds)
            {
                if (!_progress.IsSetCompleted(setId))
                    return false;
            }

            return setIds.Length > 0;
        }

        /// <summary>
        /// Whether every set that counts toward the collection is finished. Read off the catalog
        /// rather than a written-down list, so a set added or retired cannot leave this asking for
        /// a collection the game no longer has. The endgame set is left out: its card is the move
        /// that follows a finished collection, not part of one.
        /// </summary>
        private bool IsCollectionComplete()
        {
            bool any = false;

            foreach (CardSetDefinition set in _cardCatalog.Sets)
            {
                if (set == null || !set.CountsTowardCollection)
                    continue;

                any = true;

                if (!_progress.IsSetCompleted(set.SetId))
                    return false;
            }

            return any;
        }

        /// <summary>
        /// The counted milestones. Both are measured against high-water marks rather than the live
        /// count, so a milestone crossed and then walked back - a card lifted out, a box emptied -
        /// still counts, exactly as the tasks measured on the same numbers do.
        /// </summary>
        private void EvaluateCounts()
        {
            int filed = _stats.PeakAlbumCorrect;
            int boxed = _stats.PeakDuplicatesStored;

            // Every duplicate authored into the room, worked out from the catalog rather than
            // written down, so content added or removed cannot leave this asking for a number the
            // game can no longer reach.
            int allDuplicates = CardDuplicates.TotalQuota(_cardCatalog);

            Award(AchievementId.AlbumHundred, filed, GameAchievements.AlbumHundredTarget);
            Award(AchievementId.AlbumThousand, filed, GameAchievements.AlbumThousandTarget);
            Award(AchievementId.DuplicatesHundred, boxed, GameAchievements.DuplicatesHundredTarget);

            if (allDuplicates > 0)
                Award(AchievementId.AllDuplicates, boxed, allDuplicates);
        }

        /// <summary>
        /// Every letter of the level being played read. Each level keeps its own read list, so this
        /// asks only about this level's shelf; the other level's letters count through
        /// <see cref="Earn"/>, from when that level was played.
        /// </summary>
        private void EvaluateLetters()
        {
            if (_letters == null)
                return;

            IReadOnlyList<LetterId> shelf = LetterShelf.For(_level);
            if (shelf == null || shelf.Count == 0)
                return;

            foreach (LetterId id in shelf)
            {
                if (!_letters.IsCollected(id))
                    return;
            }

            Earn(AchievementId.AllLetters);
        }

        /// <summary>
        /// Every task claimed, and every buyable skill at its top level. Both read the upgrade
        /// service, which is the only thing that owns either answer.
        /// </summary>
        private void EvaluateUpgrades()
        {
            if (_upgradeCatalog == null)
                return;

            if (AreAllTasksClaimed())
                Earn(AchievementId.AllTasks);

            if (AreAllSkillsMaxed())
                Earn(AchievementId.AllSkillsMaxed);
        }

        private bool AreAllTasksClaimed()
        {
            IReadOnlyList<OneTimeUpgradeDefinition> tasks = _upgradeCatalog.OneTimes;
            if (tasks == null || tasks.Count == 0)
                return false;

            // Only the tasks of the level being played: the catalog holds every level's, and the
            // other level's cannot be done here, so counting them would make this unreachable.
            bool anyAvailable = false;
            foreach (OneTimeUpgradeDefinition task in tasks)
            {
                if (task == null || !_upgrades.IsAvailable(task))
                    continue;

                anyAvailable = true;
                if (!_upgrades.IsUnlocked(task))
                    return false;
            }

            return anyAvailable;
        }

        private bool AreAllSkillsMaxed()
        {
            IReadOnlyList<SkillDefinition> skills = _upgradeCatalog.Skills;
            if (skills == null || skills.Count == 0)
                return false;

            bool anyBuyable = false;

            foreach (SkillDefinition skill in skills)
            {
                // A task-unlocked skill is not bought and has nothing to max - it is either owned or
                // not, which is what the "every task claimed" achievement already covers. A skill
                // with no levels authored is not something the player can act on either.
                if (skill == null || skill.IsTaskUnlocked || skill.MaxLevel <= 0)
                    continue;

                anyBuyable = true;

                if (_upgrades.GetLevel(skill) < skill.MaxLevel)
                    return false;
            }

            return anyBuyable;
        }

        // --- Awarding ---

        /// <summary>
        /// The level being played has met this achievement's condition. Most achievements award on
        /// the spot. One that asks for every level is noted against this level in the save, and
        /// awards only once every level has met it - in either order, so whichever level is
        /// finished last is the one that awards it.
        /// </summary>
        private void Earn(AchievementId id)
        {
            if (!GameAchievements.AsksEveryLevel(id))
            {
                _achievements.Unlock(id);
                return;
            }

            // Only ever noted against the level this room is. A save that is no longer on it - one
            // swapped in under the room on its way out - is not this level's to speak for.
            GameSave save = _saveService?.CurrentSave;
            if (save == null || !_subscribed || GameLevels.Of(save) != _level)
                return;

            // Bookkeeping rather than a real change: the note is re-derived from this level's own
            // progress the next time it loads, so losing it to a failed write costs nothing.
            if (save.MarkLevelDone(id, _level))
                _saveCoordinator?.MarkBookkeepingDirty();

            if (save.IsEveryLevelDone(id))
                _achievements.Unlock(id);
        }

        /// <summary>
        /// Awards a counted achievement the moment its number is reached, and does nothing at all
        /// before then. Every achievement in the game is a single moment, never a running total -
        /// so a condition still short of its target is not news, and reporting it would put a
        /// notification on screen for every card the player files.
        /// </summary>
        private void Award(AchievementId id, int current, int required)
        {
            if (required <= 0 || current < required)
                return;

            Earn(id);
        }
    }
}
