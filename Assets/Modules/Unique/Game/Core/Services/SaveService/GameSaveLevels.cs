using System.Collections.Generic;
using Vesolovsky.Core.Services.Wallet;
using Vesolovsky.Game.Services.Achievements;
using Vesolovsky.Game.Services.Album;

namespace Vesolovsky.Game.Services.Save
{
    /// <summary>
    /// The game's levels and the scenes they are played in. Level 1 is the house; level 2 the
    /// apartment, reached through the portal that opens once level 1 is finished.
    /// </summary>
    public static class GameLevels
    {
        public const int First = 1;
        public const int Second = 2;
        public const int Last = Second;

        /// <summary>Loaded for a moment between two levels, while the save is switched over.</summary>
        public const string TransitSceneName = "LevelTransit";

        public static bool IsLevel(int level) => level >= First && level <= Last;

        /// <summary>The level a save is on. Zero - a save from before levels - is level 1.</summary>
        public static int Of(GameSave save) => save == null || !IsLevel(save.CurrentLevel) ? First : save.CurrentLevel;

        /// <summary>Level 2's scene. It has to be in the build list - LevelFlowBuilder keeps it there.</summary>
        public const string Level2SceneName = "Level2ApartmentScene";

        public static string SceneName(int level) => level == Second ? Level2SceneName : "GameplayScene";

        /// <summary>The level a scene is played as, or 0 for a scene that is not a level's room.</summary>
        public static int OfScene(string sceneName)
        {
            for (int level = First; level <= Last; level++)
            {
                if (SceneName(level) == sceneName)
                    return level;
            }

            return 0;
        }
    }

    /// <summary>
    /// One level's own progress, kept aside while another level is being played. Each level is a
    /// game of its own - its own cards, album, letters and skills, all starting from nothing - so
    /// everything the room and the album read lives here per level. What belongs to the player
    /// rather than to a level (the mode they chose, whether they have learnt to flip a card,
    /// analytics) stays on the save itself.
    ///
    /// The level being played keeps its progress in the save's ordinary fields, exactly where it
    /// always lived, so nothing that reads the save has to know levels exist. Only a level that
    /// is not being played sits in here; <see cref="GameSaveLevelSwitch.SwitchedTo"/> swaps the two.
    /// </summary>
    public class LevelProgress
    {
        public Dictionary<CurrencyType, long> Currencies { get; set; }
        public List<AlbumPlacement> Album { get; set; }
        public Dictionary<string, int> UpgradeLevels { get; set; }
        public List<string> UnlockedOneTimeUpgrades { get; set; }
        public List<string> CompletedPages { get; set; }
        public List<string> CompletedSets { get; set; }
        public int SetOrderSeed { get; set; }
        public WorldState World { get; set; }
        public List<SkillCooldownState> SkillCooldowns { get; set; }
        public PlayerStatsData PlayerStats { get; set; }
        public List<string> CollectedLetters { get; set; }
        public List<string> PendingLetters { get; set; }
        public bool EpilogueCardReleased { get; set; }
        public EndgameSummary Endgame { get; set; }
        public AlphabeticalRunState AlphabeticalRun { get; set; }
        public string AlphabeticalRunOrder { get; set; }
        public List<string> DiscoveredSets { get; set; }

        public LevelProgress Clone()
        {
            // Through a scratch save so the copy rules live in one place - GameSave.Clone.
            var scratch = new GameSave();
            GameSaveLevelSwitch.Restore(scratch, this);
            var copy = new LevelProgress();
            GameSaveLevelSwitch.Stash((GameSave)scratch.Clone(), copy);
            return copy;
        }
    }

    public static class GameSaveLevelSwitch
    {
        /// <summary>
        /// A copy of the save moved over to <paramref name="level"/>: the level being left is put
        /// away with everything it had, and the level arrived at comes back as it was left - or,
        /// the first time, fresh, with nothing collected, read or learnt. The save itself is not
        /// touched, so it stays valid if the switch is abandoned.
        /// </summary>
        public static GameSave SwitchedTo(this GameSave save, int level, GameSave fresh)
        {
            var next = (GameSave)save.Clone();
            int from = GameLevels.Of(save);

            next.Levels ??= new Dictionary<int, LevelProgress>();
            if (from == level)
                return next;

            var leaving = new LevelProgress();
            Stash(next, leaving);
            next.Levels[from] = leaving;

            if (next.Levels.TryGetValue(level, out LevelProgress arriving) && arriving != null)
            {
                Restore(next, arriving);
                next.Levels.Remove(level);
            }
            else
            {
                Restore(next, FreshFor(next, fresh));
            }

            next.CurrentLevel = level;
            return next;
        }

        private static LevelProgress FreshFor(GameSave player, GameSave fresh)
        {
            var progress = new LevelProgress();
            Stash(fresh, progress);

            // The player's choice of game carries into every level.
            if (player.Mode == GameMode.Discovery)
            {
                progress.DiscoveredSets = new List<string>();
                progress.AlphabeticalRun = AlphabeticalRunState.Broken;
            }

            return progress;
        }

        internal static void Stash(GameSave save, LevelProgress progress)
        {
            progress.Currencies = save.Currencies;
            progress.Album = save.Album;
            progress.UpgradeLevels = save.UpgradeLevels;
            progress.UnlockedOneTimeUpgrades = save.UnlockedOneTimeUpgrades;
            progress.CompletedPages = save.CompletedPages;
            progress.CompletedSets = save.CompletedSets;
            progress.SetOrderSeed = save.SetOrderSeed;
            progress.World = save.World;
            progress.SkillCooldowns = save.SkillCooldowns;
            progress.PlayerStats = save.PlayerStats;
            progress.CollectedLetters = save.CollectedLetters;
            progress.PendingLetters = save.PendingLetters;
            progress.EpilogueCardReleased = save.EpilogueCardReleased;
            progress.Endgame = save.Endgame;
            progress.AlphabeticalRun = save.AlphabeticalRun;
            progress.AlphabeticalRunOrder = save.AlphabeticalRunOrder;
            progress.DiscoveredSets = save.DiscoveredSets;
        }

        internal static void Restore(GameSave save, LevelProgress progress)
        {
            save.Currencies = progress.Currencies;
            save.Album = progress.Album;
            save.UpgradeLevels = progress.UpgradeLevels;
            save.UnlockedOneTimeUpgrades = progress.UnlockedOneTimeUpgrades;
            save.CompletedPages = progress.CompletedPages;
            save.CompletedSets = progress.CompletedSets;
            save.SetOrderSeed = progress.SetOrderSeed;
            save.World = progress.World;
            save.SkillCooldowns = progress.SkillCooldowns;
            save.PlayerStats = progress.PlayerStats;
            save.CollectedLetters = progress.CollectedLetters;
            save.PendingLetters = progress.PendingLetters;
            save.EpilogueCardReleased = progress.EpilogueCardReleased;
            save.Endgame = progress.Endgame;
            save.AlphabeticalRun = progress.AlphabeticalRun;
            save.AlphabeticalRunOrder = progress.AlphabeticalRunOrder;
            save.DiscoveredSets = progress.DiscoveredSets;
        }
    }
}
