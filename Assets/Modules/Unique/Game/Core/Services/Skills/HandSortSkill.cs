using System;
using System.Collections.Generic;
using CardsChaos.Cards;
using Vesolovsky.Game.Letters;
using Vesolovsky.Game.Upgrades;
using Zenject;

namespace Vesolovsky.Game.Services.Skills
{
    /// <summary>
    /// Tidies the cards in hand.
    ///
    /// Within a set the cards go in number order, lowest first. When the hand holds more than one
    /// set, the biggest run comes to the top and the rest follow in order of size - hold five of
    /// one set, three of another and two of a third, and the five are what is under the cursor
    /// when the sort finishes. That is the run most nearly worth filing, so it is the one put
    /// within reach. Ties between equal-sized runs are broken by set id, only so the result is
    /// stable rather than wandering from one press to the next.
    ///
    /// This is the one skill that also works inside the album, so it never checks the world lock -
    /// which is what the two close-up checks below are for. See <see cref="CanActivate"/>.
    /// </summary>
    public class HandSortSkill : ISkillHandler
    {
        private readonly CardHand _hand;
        private readonly ICardInspector _cardCloseUp;
        private readonly ILetterInspector _letterCloseUp;

        [Inject]
        public HandSortSkill(
            CardHand hand,
            [InjectOptional] ICardInspector cardCloseUp = null,
            [InjectOptional] ILetterInspector letterCloseUp = null)
        {
            _hand = hand;
            _cardCloseUp = cardCloseUp;
            _letterCloseUp = letterCloseUp;
        }

        public SkillId Id => SkillId.HandSort;

        /// <summary>
        /// Needs two cards to have anything to do, and a player who is not looking at one.
        ///
        /// Every other skill is kept out of a close-up by the world lock. This one deliberately
        /// looks past that lock so it keeps working inside the album, where tidying the hand is
        /// half the point of being there - and looking past the lock let it through the close-ups
        /// as well, which is not the same thing at all. Inside one the player is reading a single
        /// card or a letter; the hand they cannot see reshuffling behind it, possibly out from
        /// under the very card they are looking at, is not something any press should do.
        ///
        /// Asked of the close-ups directly rather than through <c>ISkillGate</c>: the gate is one
        /// shared flag, and a close-up opened inside the album would release the album's hold on it
        /// when it shut. The two questions here are the whole of what this skill needs, and asking
        /// them costs nothing.
        /// </summary>
        public bool CanActivate() => _hand.Cards.Count > 1 && !InsideACloseUp;

        /// <summary>Whether the player is currently reading one card, or a letter.</summary>
        private bool InsideACloseUp =>
            (_cardCloseUp != null && _cardCloseUp.IsInspecting)
            || (_letterCloseUp != null && _letterCloseUp.IsInspecting);

        public bool Activate(SkillDefinition definition, int level)
        {
            IReadOnlyList<Card> cards = _hand.Cards;
            if (cards.Count < 2)
                return false;

            // Gather the hand into runs, one per set, preserving nothing of the old order - the
            // sort below decides everything.
            var runs = new Dictionary<string, List<Card>>();
            foreach (Card card in cards)
            {
                string setId = card.Identity != null ? card.Identity.SetId : string.Empty;

                if (!runs.TryGetValue(setId, out List<Card> run))
                {
                    run = new List<Card>();
                    runs[setId] = run;
                }

                run.Add(card);
            }

            foreach (List<Card> run in runs.Values)
                run.Sort(CompareByNumber);

            // Biggest run first: index 0 is the top of the hand, so descending by size puts the
            // longest run where the player's hand already is.
            var ordered = new List<KeyValuePair<string, List<Card>>>(runs);
            ordered.Sort((a, b) =>
            {
                int bySize = b.Value.Count.CompareTo(a.Value.Count);
                return bySize != 0
                    ? bySize
                    : string.Compare(a.Key, b.Key, StringComparison.Ordinal);
            });

            var order = new List<Card>(cards.Count);
            foreach (KeyValuePair<string, List<Card>> run in ordered)
                order.AddRange(run.Value);

            _hand.Reorder(order);
            return true;
        }

        private static int CompareByNumber(Card a, Card b)
        {
            int na = a.Identity != null ? a.Identity.Number : 0;
            int nb = b.Identity != null ? b.Identity.Number : 0;
            return na.CompareTo(nb);
        }
    }
}
