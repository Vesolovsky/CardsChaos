using System;
using System.Collections.Generic;

namespace Vesolovsky.Game.Services.Save
{
    /// <summary>
    /// The player's tally over the whole game rather than over the level being played.
    ///
    /// Each level keeps a tally of its own (see <see cref="LevelProgress"/>), and everything inside
    /// a level - the pause menu, the album, the tasks - reads that one. A screen that speaks for the
    /// save as a whole does not: a save slot, or the closing spread at the end of the last level,
    /// is about everything the player has done, so it adds every level's tally together.
    ///
    /// Counts and distances are summed. The collection is summed too, each level clamped to its
    /// own total first, so a damaged tally on one level cannot spill over into another. The
    /// longest run of correct filings is the longest of any level - two runs on two collections are
    /// not one run. The last time played is the latest of them.
    /// </summary>
    public static class PlayerStatsTotals
    {
        /// <summary>
        /// Every level's tally added together, as a new block that nothing else holds.
        ///
        /// <paramref name="currentLevel"/> stands in for the level being played when given - the
        /// frozen ending, say, rather than the live counters that carried on after it. Left null,
        /// the save's own live tally is used.
        /// </summary>
        public static PlayerStatsData AllLevelsStats(this GameSave save, PlayerStatsData currentLevel = null)
        {
            var total = new PlayerStatsData();
            if (save == null)
                return total;

            Add(total, currentLevel ?? save.PlayerStats);

            if (save.Levels == null)
                return total;

            // The level being played is never in here - switching levels takes it out - but a
            // hand-edited or half-written save could carry it twice, and counting it twice would
            // double everything.
            int current = GameLevels.Of(save);
            foreach (KeyValuePair<int, LevelProgress> level in save.Levels)
            {
                if (level.Key != current && level.Value != null)
                    Add(total, level.Value.PlayerStats);
            }

            return total;
        }

        private static void Add(PlayerStatsData total, PlayerStatsData level)
        {
            if (level == null)
                return;

            total.CardsThrown += Math.Max(0L, level.CardsThrown);
            total.CardsPickedUp += Math.Max(0L, level.CardsPickedUp);
            total.SkillsUsed += Math.Max(0L, level.SkillsUsed);
            total.SessionsPlayed += Math.Max(0L, level.SessionsPlayed);
            total.PlaytimeSeconds += Math.Max(0d, level.PlaytimeSeconds);
            total.DistanceTraveled += Math.Max(0d, level.DistanceTraveled);
            total.DistanceSprinted += Math.Max(0d, level.DistanceSprinted);

            // The same clamp every screen puts on one level's count: never more filed than there are.
            int levelTotal = Math.Max(0, level.TotalCards);
            total.TotalCards += levelTotal;
            total.CorrectlyPlacedCards += Math.Clamp(level.CorrectlyPlacedCards, 0, levelTotal);

            total.PeakCorrectlyPlaced += Math.Max(0, level.PeakCorrectlyPlaced);
            total.PeakAlbumCorrect += Math.Max(0, level.PeakAlbumCorrect);
            total.PeakDuplicatesStored += Math.Max(0, level.PeakDuplicatesStored);

            total.CorrectPlacementStreak = Math.Max(total.CorrectPlacementStreak, level.CorrectPlacementStreak);
            total.PeakCorrectPlacementStreak = Math.Max(total.PeakCorrectPlacementStreak, level.PeakCorrectPlacementStreak);

            if (level.LastPlayedAt.HasValue
                && (!total.LastPlayedAt.HasValue || level.LastPlayedAt.Value > total.LastPlayedAt.Value))
                total.LastPlayedAt = level.LastPlayedAt;
        }
    }
}
