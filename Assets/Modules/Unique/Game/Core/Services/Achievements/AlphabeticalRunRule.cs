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
    /// cannot even see. The other save slots are always the second kind - read off their files,
    /// wherever the screen is opened from (<see cref="SavedAlphabeticalRun"/>). Two sources, one
    /// rule - because the day they disagree is the day a player is told their run is safe and then
    /// loses it, or the other way round.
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

        /// <summary>
        /// Whether a run last held against the order <paramref name="heldAgainst"/> (see
        /// <c>GameSave.AlphabeticalRunOrder</c>) has to be judged again when its game is loaded with
        /// the album in the order <paramref name="orderKey"/>.
        ///
        /// Only when the order has moved since - the language was changed while another slot was
        /// being played. A run held against this very order was accepted under it, and every card
        /// filed since was watched under it; there is nothing new to ask.
        ///
        /// And never when no order was recorded - a save written before it was. Such a run was
        /// kept under whatever order the album had at the time, which for the oldest saves was a
        /// runtime sort by the machine's own culture that the baked order has since replaced.
        /// Failing it against an order it was never held to would take from a player an
        /// achievement they can still earn fairly from here on. It is stamped with the order it
        /// finds instead, and watched card by card from there like any other run.
        ///
        /// The exemption is for that first order and nothing after it. Such a run is stamped the
        /// first time the game boots onto it, before the player can reach another slot (the menu's
        /// <see cref="SavedAlphabeticalRunGuard"/>), so a language switched later from another slot
        /// is judged at its load - and warned about beforehand - like any other run's.
        /// </summary>
        public static bool IsJudgedOnLoad(string heldAgainst, string orderKey) =>
            heldAgainst != null && heldAgainst != orderKey;

        /// <summary>
        /// Whether a run last held against <paramref name="heldAgainst"/> has to be judged when the
        /// album is reordered to <paramref name="orderKey"/> while its save is the one loaded - in
        /// a game, or behind the main menu.
        ///
        /// Unlike on load, a run with no recorded order is judged here: the order is moving
        /// under it right now, which is what a run has always been given up over, recorded or
        /// not - and what the settings screen warned about before the switch. Only a move onto
        /// the very order it was last held against is waved through, because it has already been
        /// accepted under that one. That is also what keeps a run safe from a reorder announced
        /// when nothing actually moved.
        /// </summary>
        public static bool IsJudgedOnReorder(string heldAgainst, string orderKey) =>
            heldAgainst != orderKey;
    }
}
