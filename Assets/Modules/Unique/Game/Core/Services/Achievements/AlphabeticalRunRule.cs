using System;
using System.Collections.Generic;
using CardsChaos.Cards;

namespace Vesolovsky.Game.Services.Achievements
{
    /// <summary>
    /// The one rule the A-to-Z achievement rests on, in one place.
    ///
    /// It is asked in two situations that have nothing in common but the question. In a game the
    /// live album answers it; in the main menu the save file does, because there is no album there
    /// and the player still has to be able to change language without silently losing a run they
    /// cannot even see. Two callers, two sources, one rule - because the day they disagree is the
    /// day a player is told their run is safe and then loses it, or the other way round.
    /// </summary>
    public static class AlphabeticalRunRule
    {
        /// <summary>
        /// Whether an album could still be a run in progress under <paramref name="order"/>:
        /// the finished sets are the first ones, at most one set after them is part-filled, and
        /// nothing past that has been started.
        ///
        /// This is the state form of the rule the run is watched by card-at-a-time. It cannot tell
        /// an album built in order from one built at random and then completed - which is why the
        /// run is a latch in the save and not a state read back off the album - so it is only ever
        /// asked of a run the latch still calls intact. The question is not "was this built in
        /// order?" but "could what is here still be the beginning of this order?".
        /// </summary>
        public static bool SurvivesOrder(
            IReadOnlyList<CardSetDefinition> order,
            Func<string, bool> isComplete,
            Func<string, bool> hasAnyFiled)
        {
            if (order == null || isComplete == null || hasAnyFiled == null)
                return true;

            bool pastTheWorkingSet = false;

            foreach (CardSetDefinition set in order)
            {
                if (set == null || !set.CountsTowardCollection)
                    continue;

                if (isComplete(set.SetId))
                {
                    // A finished set behind an unfinished one cannot be part of a prefix.
                    if (pastTheWorkingSet)
                        return false;

                    continue;
                }

                // The first unfinished set is the one the player is allowed to be on. Everything
                // after it has to be untouched.
                if (!pastTheWorkingSet)
                {
                    pastTheWorkingSet = true;
                    continue;
                }

                if (hasAnyFiled(set.SetId))
                    return false;
            }

            return true;
        }
    }
}
