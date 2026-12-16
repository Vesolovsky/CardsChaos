using System;
using System.Collections.Generic;
using UnityEngine;
using Vesolovsky.Core;
using Vesolovsky.Core.Services.Save;
using Vesolovsky.Core.Services.Wallet;
using Vesolovsky.Game.Services.Achievements;
using Vesolovsky.Game.Services.Album;

namespace Vesolovsky.Game.Services.Save
{
    public class GameSave : IGameSave
    {
        public Dictionary<CurrencyType, long> Currencies { get; set; }
        public bool IsAnalyticsAllowed { get; set; }
        public bool IsFirstLaunch { get; set; }
        public string BuildVersion { get; set; }

        /// <summary>
        /// Every card the player has filed, flat. Null when read from a save written before the
        /// album existed, which <see cref="LocalCardAlbum"/> reads as an empty album.
        /// </summary>
        public List<AlbumPlacement> Album { get; set; }

        /// <summary>
        /// Purchased level of each permanent upgrade and skill, keyed by upgrade id. A missing key
        /// means level zero - not yet bought - so only touched upgrades take up room here.
        /// </summary>
        public Dictionary<string, int> UpgradeLevels { get; set; }

        /// <summary>
        /// The ids of one-time upgrades the player has claimed. One-time upgrades have no level;
        /// they are either claimed or not, and once claimed they stay claimed for good.
        /// </summary>
        public List<string> UnlockedOneTimeUpgrades { get; set; }

        /// <summary>
        /// Every album page the player has ever completed, as "setId#pageIndex". Kept as a
        /// permanent tally rather than recomputed from <see cref="Album"/> so a page rewards its
        /// skill point exactly once - emptying and refilling it must not pay out again.
        /// </summary>
        public List<string> CompletedPages { get; set; }

        /// <summary>
        /// The ids of every set the player has ever had complete - every card of it in its own
        /// slot at once. Kept beside the page tally rather than worked out from it: a page stays
        /// on that tally once it has been correct, so a set read off the pages would count as
        /// finished for a player who never had more than one page of it right at a time. Null on a
        /// save written before sets were recorded, which
        /// <see cref="Vesolovsky.Game.Services.Progress.CollectionProgress"/> fills in from the
        /// page tally so nothing already earned is taken back.
        /// </summary>
        public List<string> CompletedSets { get; set; }

        /// <summary>
        /// Seed for the album's default (unsorted) set order. Fixed once on first use and kept, so
        /// the shuffle looks random but does not reshuffle every time the album opens or the game
        /// is relaunched. Zero means "not chosen yet".
        /// </summary>
        public int SetOrderSeed { get; set; }

        /// <summary>
        /// The room as it was left: player pose, cards in hand, cards on the floor. Null on a save
        /// written before world state existed or on a fresh game, read as "use the authored scene".
        /// </summary>
        public WorldState World { get; set; }

        /// <summary>
        /// Skill cooldowns still running at save time. Skills that are ready are absent. Empty or
        /// null means every skill is off cooldown.
        /// </summary>
        public List<SkillCooldownState> SkillCooldowns { get; set; }

        /// <summary>
        /// The player's running tally - cards thrown, distance walked, time played, and the like.
        /// Null on a save written before stats existed, which the stats service reads as "start the
        /// counters from zero".
        /// </summary>
        public PlayerStatsData PlayerStats { get; set; }

        /// <summary>
        /// The ids of every letter the player has read. A letter is either read or not - once read it
        /// stays read and its object no longer appears in the room. Null on a save written before
        /// letters existed, which the letter collection reads as "nothing read yet".
        /// </summary>
        public List<string> CollectedLetters { get; set; }

        /// <summary>
        /// The queue of letters that have been triggered but not yet read, in arrival order - index 0
        /// is the one currently in the room, the rest wait behind it. Lets timed arrivals survive a
        /// quit mid-queue. Null/empty means nothing is waiting.
        /// </summary>
        public List<string> PendingLetters { get; set; }

        /// <summary>
        /// Whether the endgame card has been released (slid out) after every counted card was filed.
        /// Kept so it is not released twice and so a reload knows it is already out in the room.
        /// </summary>
        public bool EpilogueCardReleased { get; set; }

        /// <summary>
        /// Whether the player has ever turned a card over in the album's close-up. It is the one
        /// thing about that close-up nobody would guess, so until this is true every card opened
        /// carries a line naming the key - and the first flip puts that line away for good.
        ///
        /// Saved rather than counted per session because turning a card over is simple enough that
        /// nobody who has done it once needs telling again, and a nudge that came back every launch
        /// would read as the game not noticing. False on a save written before it was tracked,
        /// which costs such a player one more showing of a hint they can dismiss by flipping.
        /// </summary>
        public bool HasFlippedCard { get; set; }

        /// <summary>
        /// The closing tally, frozen at the moment the final card was filed, plus the date it
        /// happened. Null until the game has been finished - and null again on a new game.
        /// See <see cref="EndgameSummary"/> for why it is a copy rather than a live read.
        /// </summary>
        public EndgameSummary Endgame { get; set; }

        /// <summary>
        /// Whether this game is still being filed strictly A to Z - the A-Z achievement's one
        /// condition, latched here because the album cannot be asked after the fact how it was
        /// filled. <see cref="AlphabeticalRunState.Unknown"/> on a save written before it was
        /// tracked, which <see cref="Vesolovsky.Game.Services.Achievements.AlphabeticalRunWatch"/>
        /// settles once on load.
        /// </summary>
        public AlphabeticalRunState AlphabeticalRun { get; set; }

        /// <summary>
        /// The album order <see cref="AlphabeticalRun"/> was last held against, as
        /// <see cref="Vesolovsky.Game.Services.Upgrades.IAlbumSetOrder.CurrentOrderKey"/> names it
        /// (the language the album was alphabetical in). It is what lets a load tell "the order has
        /// moved since this run was last looked at" - the language was changed while another save
        /// slot was being played - from "same order as ever", so a run is only judged again when
        /// there is a new order to judge it against.
        ///
        /// Null on a save written before it was recorded, and on a new game. The watch stamps it
        /// the first time the game is loaded, without judging: a run kept under an older order -
        /// the album used to be sorted at runtime, by the machine's own culture - must not be put
        /// on trial against one it was never held to. Ignored in a Discovery game, which has no
        /// run.
        /// </summary>
        public string AlphabeticalRunOrder { get; set; }

        /// <summary>
        /// How this game is played. Fixed when the game is started and never changed after.
        /// <see cref="GameMode.Classic"/> on every save written before modes existed - see
        /// <see cref="GameMode"/> for why that has to be the zero value.
        /// </summary>
        public GameMode Mode { get; set; }

        /// <summary>
        /// Whether this game is being played as the hidden-card challenge: every card in the room
        /// shows one cover until it is picked up. Chosen alongside the mode when the game is
        /// started and never changed after, and orthogonal to it - either mode can be played this
        /// way, which is why it is a flag of its own rather than a third <see cref="GameMode"/>.
        ///
        /// False on every save written before the challenge existed, which a missing field reads
        /// as - the same rule <see cref="GameMode"/> relies on, and the one the polarity of the
        /// per-card flag is chosen around too.
        /// </summary>
        public bool HiddenCards { get; set; }

        /// <summary>
        /// <see cref="GameMode.Discovery"/> only: the ids of the sets the player has discovered, in
        /// the order the player has arranged them - top of the album's category list first. One
        /// list answers both "is it discovered?" and "where does it sit?". Null in a Classic game,
        /// whose list is every set in alphabetical order and is not the player's to arrange.
        /// </summary>
        public List<string> DiscoveredSets { get; set; }

        /// <summary>
        /// The level being played (see <see cref="GameLevels"/>). Every per-level field above
        /// belongs to this level; the others wait in <see cref="Levels"/>. Zero on a save from
        /// before levels, read as level 1.
        /// </summary>
        public int CurrentLevel { get; set; }

        /// <summary>
        /// Progress of the levels not being played, by level. Null or empty until the player first
        /// goes through a portal.
        /// </summary>
        public Dictionary<int, LevelProgress> Levels { get; set; }

        /// <summary>
        /// For the achievements that ask for something on every level (see
        /// <see cref="GameAchievements.AsksEveryLevel"/>): by Steam API name, the levels that have
        /// met the condition so far. Kept on the save rather than per level, so it stays put while
        /// the levels swap in and out of <see cref="Levels"/> - a level not being played cannot be
        /// asked, only remembered. Null on a save from before it existed; each level fills its own
        /// entries in again the first time it is loaded.
        /// </summary>
        public Dictionary<string, List<int>> AchievementLevels { get; set; }

        /// <summary>
        /// Deep copy for the off-thread write. Every collection is a fresh instance so the writer
        /// thread never shares one with gameplay code; the elements are safe to share because none
        /// of them (AlbumPlacement, the saved-card records) is mutated in place after it is created.
        /// </summary>
        public IGameSave Clone()
        {
            return new GameSave
            {
                Currencies = Currencies == null
                    ? null
                    : new Dictionary<CurrencyType, long>(Currencies),
                IsAnalyticsAllowed = IsAnalyticsAllowed,
                IsFirstLaunch = IsFirstLaunch,
                BuildVersion = BuildVersion,
                Album = Album == null ? null : new List<AlbumPlacement>(Album),
                UpgradeLevels = UpgradeLevels == null
                    ? null
                    : new Dictionary<string, int>(UpgradeLevels),
                UnlockedOneTimeUpgrades = UnlockedOneTimeUpgrades == null
                    ? null
                    : new List<string>(UnlockedOneTimeUpgrades),
                CompletedPages = CompletedPages == null ? null : new List<string>(CompletedPages),
                CompletedSets = CompletedSets == null ? null : new List<string>(CompletedSets),
                SetOrderSeed = SetOrderSeed,
                World = CloneWorld(World),
                SkillCooldowns = SkillCooldowns == null
                    ? null
                    : new List<SkillCooldownState>(SkillCooldowns),
                PlayerStats = PlayerStats?.Clone(),
                CollectedLetters = CollectedLetters == null
                    ? null
                    : new List<string>(CollectedLetters),
                PendingLetters = PendingLetters == null
                    ? null
                    : new List<string>(PendingLetters),
                EpilogueCardReleased = EpilogueCardReleased,
                HasFlippedCard = HasFlippedCard,
                Endgame = Endgame?.Clone(),
                AlphabeticalRun = AlphabeticalRun,
                AlphabeticalRunOrder = AlphabeticalRunOrder,
                Mode = Mode,
                HiddenCards = HiddenCards,
                DiscoveredSets = DiscoveredSets == null
                    ? null
                    : new List<string>(DiscoveredSets),
                CurrentLevel = CurrentLevel,
                Levels = CloneLevels(Levels),
                AchievementLevels = CloneAchievementLevels(AchievementLevels),
            };
        }

        private static Dictionary<int, LevelProgress> CloneLevels(Dictionary<int, LevelProgress> levels)
        {
            if (levels == null)
                return null;

            var copy = new Dictionary<int, LevelProgress>(levels.Count);
            foreach (KeyValuePair<int, LevelProgress> pair in levels)
                copy[pair.Key] = pair.Value?.Clone();

            return copy;
        }

        private static Dictionary<string, List<int>> CloneAchievementLevels(Dictionary<string, List<int>> levels)
        {
            if (levels == null)
                return null;

            var copy = new Dictionary<string, List<int>>(levels.Count);
            foreach (KeyValuePair<string, List<int>> pair in levels)
                copy[pair.Key] = pair.Value == null ? null : new List<int>(pair.Value);

            return copy;
        }

        private static WorldState CloneWorld(WorldState world)
        {
            if (world == null)
                return null;

            return new WorldState
            {
                CardInventoryRevision = world.CardInventoryRevision,
                PlayerPosition = world.PlayerPosition,
                PlayerRotation = world.PlayerRotation,
                HandLayout = world.HandLayout,
                HeldCards = world.HeldCards == null ? null : new List<SavedCard>(world.HeldCards),
                GroundCards = world.GroundCards == null
                    ? null
                    : new List<SavedGroundCard>(world.GroundCards),
            };
        }
    }

    public class GameSaveService : SaveService<GameSave>
    {
        /// <summary>
        /// How many save slots the game offers. Slot 1 is the original <c>gameSave.json</c>.
        /// Raising this later is safe - a new slot is simply an empty one - but lowering it would
        /// hide a slot a player may have a game in.
        /// </summary>
        public const int SLOT_COUNT = 3;

        public override int SlotCount => SLOT_COUNT;

        /// <summary>
        /// Boot's test for "is the last-played slot worth loading" - the same test the slot picker,
        /// Continue and the A-to-Z guard use, so boot can never land on a slot those call empty
        /// while another slot holds a game.
        /// </summary>
        protected override bool IsStartedSave(GameSave save) => save.IsStarted();

        protected override DateTime? LastPlayedAtOf(GameSave save) => save?.PlayerStats?.LastPlayedAt;

        protected override GameSave CreateInitialSave() => NewGame();

        /// <summary>A brand-new game, exactly as a fresh slot starts. Static so editor tools can make one.</summary>
        public static GameSave NewGame()
        {
            return new GameSave()
            {
                Currencies = new Dictionary<CurrencyType, long>()
                {
                    { CurrencyType.SkillPoints, 0 }
                },
                IsAnalyticsAllowed = false,
                IsFirstLaunch = true,
                BuildVersion = BuildVersion.CURRENT_VERSION,
                Album = new List<AlbumPlacement>(),
                UpgradeLevels = new Dictionary<string, int>(),
                UnlockedOneTimeUpgrades = new List<string>(),
                CompletedPages = new List<string>(),
                CompletedSets = new List<string>(),
                SetOrderSeed = 0,

                // Left null on a fresh game so the world apply keeps the authored scene untouched;
                // it is filled in the first time the room is captured for a save.
                World = null,
                SkillCooldowns = new List<SkillCooldownState>(),
                PlayerStats = new PlayerStatsData(),
                CollectedLetters = new List<string>(),
                PendingLetters = new List<string>(),
                EpilogueCardReleased = false,

                // Nobody has turned a card over yet, so the close-up still says how.
                HasFlippedCard = false,

                // No ending behind a game that has not been played.
                Endgame = null,

                // A game with an empty album has broken nothing yet, so it starts able to earn
                // the A-Z. Written explicitly rather than left at the enum's zero, which means
                // "a save from before this was tracked".
                AlphabeticalRun = AlphabeticalRunState.Intact,

                // Held against no order yet: the watch stamps the one the album is in the first
                // time the game is loaded - an empty album fits any order, so there is nothing to
                // judge until then.
                AlphabeticalRunOrder = null,

                // The game as it shipped, until the player starting a game picks otherwise.
                Mode = GameMode.Classic,
                HiddenCards = false,
                DiscoveredSets = null,

                // Every game starts in the house.
                CurrentLevel = GameLevels.First,
                Levels = null,
            };
        }

        /// <summary>
        /// Carries a save written by an older build forward.
        ///
        /// There is deliberately no back-filling of missing collections here. Every field added
        /// since the format began is read as "absent" by whichever service owns it, and each of
        /// those has its own considered answer for what an old save should mean:
        /// <see cref="Vesolovsky.Game.Services.Progress.CollectionProgress"/> seeds its page tally
        /// from what is already correctly filed, silently, so pages finished before there was a
        /// reward to earn do not suddenly pay one out; the stats block and the letter lists simply
        /// start empty. Filling those in from here would quietly override all of it.
        ///
        /// So all this does today is record which build last wrote the file. A future format change
        /// that genuinely needs work adds a step above the stamp, keyed off the version it reads.
        /// </summary>
        protected override void Migrate(GameSave save)
        {
            if (save.BuildVersion == BuildVersion.CURRENT_VERSION)
                return;

            // Future migrations go here, branching on the version the file is coming from, before
            // the stamp below moves it forward.

            string from = string.IsNullOrEmpty(save.BuildVersion) ? "(unknown)" : save.BuildVersion;
            Debug.Log(
                $"[{nameof(GameSaveService)}] Save written by build '{from}' carried forward to " +
                $"'{BuildVersion.CURRENT_VERSION}'.");

            save.BuildVersion = BuildVersion.CURRENT_VERSION;
        }

        /// <summary>
        /// Resets the in-memory save only. Persisting is the caller's job, via
        /// <see cref="Vesolovsky.Core.Services.Save.ISaveCoordinator.SaveNow"/>; telling everyone
        /// the save has been wiped is the base class's, which raises
        /// <see cref="Vesolovsky.Core.Services.Save.ISaveService{T}.Cleared"/> once this returns.
        /// </summary>
        protected override void ClearSaveData()
        {
            CurrentSave.Currencies[CurrencyType.SkillPoints] = 0;
            CurrentSave.Album?.Clear();
            CurrentSave.UpgradeLevels?.Clear();
            CurrentSave.UnlockedOneTimeUpgrades?.Clear();
            CurrentSave.CompletedPages?.Clear();
            CurrentSave.CompletedSets?.Clear();

            // Dropped so the next open picks a fresh shuffle rather than the order the wiped
            // collection was last seen in.
            CurrentSave.SetOrderSeed = 0;

            // Back to the authored scene and no running cooldowns.
            CurrentSave.World = null;
            CurrentSave.SkillCooldowns?.Clear();

            // A new game starts its tally over, the same as its wallet and album.
            CurrentSave.PlayerStats = new PlayerStatsData();

            // Every letter is unread again, so they all come back to the room on a fresh game.
            CurrentSave.CollectedLetters?.Clear();

            // No letters waiting, and the endgame card is back behind its door.
            CurrentSave.PendingLetters?.Clear();
            CurrentSave.EpilogueCardReleased = false;

            // A new game is a new player as far as the game knows, so the close-up teaches the
            // flip once more.
            CurrentSave.HasFlippedCard = false;

            // The ending belonged to the game that has just been thrown away. A new game has not
            // been finished, so it has no closing tally and no completion date - and when it is
            // finished, it will record its own.
            CurrentSave.Endgame = null;

            // An empty album has broken no order, so a new game may earn the A-Z however the last
            // one was filed - and it has not been held against any order yet, whichever one the
            // last game was.
            CurrentSave.AlphabeticalRun = AlphabeticalRunState.Intact;
            CurrentSave.AlphabeticalRunOrder = null;

            // The mode belonged to the game that has just been thrown away too. Whoever starts the
            // new one sets its own, after this.
            CurrentSave.Mode = GameMode.Classic;
            CurrentSave.HiddenCards = false;
            CurrentSave.DiscoveredSets = null;

            // And back to the first level, with no other level's progress kept anywhere.
            CurrentSave.CurrentLevel = GameLevels.First;
            CurrentSave.Levels = null;

            // Nor anything any level of it had done toward an achievement. What Steam has already
            // awarded stays awarded; the new game only starts its own way there.
            CurrentSave.AchievementLevels = null;
        }
    }
}
