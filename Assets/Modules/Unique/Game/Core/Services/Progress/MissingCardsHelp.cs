using System.Collections.Generic;
using CardsChaos.Cards;
using Cysharp.Threading.Tasks;
using PrimeTween;
using UnityEngine;
using Vesolovsky.Core.Services.Save;
using Vesolovsky.Core.Services.Settings;
using Vesolovsky.Game.Letters;
using Vesolovsky.Game.Services.Skills;
using Vesolovsky.Game.Services.Stats;
using Zenject;

namespace Vesolovsky.Game.Services.Progress
{
    /// <summary>
    /// Mira's help for a player stuck a few cards short of the collection: every card still lying
    /// loose in the room is gathered onto the <see cref="MissingCardsDropSpot"/>.
    ///
    /// A card can be lost for good - thrown hard enough to slip through the floor, or wedged into
    /// the furniture - and nothing else in the game would ever bring it back. This is the way back.
    ///
    /// Only offered near the end, once <see cref="Threshold"/> or fewer cards are missing. By then
    /// the filed cards are in the album and the boxed duplicates are in the box, so the cards still
    /// lying around are exactly the ones the player is looking for, and gathering all of them
    /// cannot undo any tidying the player cares about.
    ///
    /// A card is left where it is when it is not lost: in the hand, in a box (including one still
    /// flying into it - it is parented to the box from the start of the flight), standing in a house
    /// of cards, held up by Levitate, or the epilogue card still waiting behind its door.
    /// </summary>
    public class MissingCardsHelp : IMissingCardsHelp
    {
        /// <summary>How few cards have to be missing before Mira offers to help.</summary>
        public const int Threshold = 10;

        private const string LogPrefix = "[" + nameof(MissingCardsHelp) + "]";

        // How far above a drop spot's surface a letter still counts as lying on it: letters rest on
        // the surface, or a little above it.
        private const float LetterClearance = 0.05f;

        private readonly IPlayerStats _stats;
        private readonly ISaveCoordinator _saveCoordinator;

        private readonly List<MissingCardsDropSpot> _spots = new List<MissingCardsDropSpot>();
        private bool _warnedNoSpot;

        [Inject]
        public MissingCardsHelp(IPlayerStats stats, ISaveCoordinator saveCoordinator)
        {
            _stats = stats;
            _saveCoordinator = saveCoordinator;
        }

        // TotalCards is zero until the stats have been read from the save - nothing is known to be
        // missing yet, so there is nothing to offer. The count is checked before the drop spot so a
        // room without one is only searched for it once the row could actually appear.
        public bool CanHelp => _stats.TotalCards > 0 && MissingCards <= Threshold && Spots.Count > 0;

        // The first spot names the place for the whole room - with several spots they share one
        // surface. The defaults are only for the moment no spot is found, when no row is shown.
        public string QuestionText =>
            Spots.Count > 0 ? Spots[0].QuestionText : MissingCardsDropSpot.DefaultQuestionText;

        public string FoundText =>
            Spots.Count > 0 ? Spots[0].FoundText : MissingCardsDropSpot.DefaultFoundText;

        // The same numbers the pause screen puts in front of the player, so "10 left" here and there
        // always agree. TotalCards counts every original and its duplicate but not the epilogue set.
        private int MissingCards => Mathf.Max(0, _stats.TotalCards - _stats.CorrectlyPlacedCards);

        /// <summary>
        /// Every drop spot in the room, in the order they are filled. Looked up once and again only
        /// if one of them has gone, so the search does not run every time the settings screen asks.
        /// </summary>
        private List<MissingCardsDropSpot> Spots
        {
            get
            {
                if (_spots.Count > 0 && _spots.TrueForAll(spot => spot != null))
                    return _spots;

                _spots.Clear();
                _spots.AddRange(Object.FindObjectsByType<MissingCardsDropSpot>(
                    FindObjectsInactive.Exclude,
                    FindObjectsSortMode.None));

                // By their authored order, then by name, so the same room always fills the same way.
                _spots.Sort((a, b) =>
                {
                    int byOrder = a.Order.CompareTo(b.Order);
                    return byOrder != 0 ? byOrder : string.CompareOrdinal(a.name, b.name);
                });

                if (_spots.Count == 0 && !_warnedNoSpot)
                {
                    _warnedNoSpot = true;
                    Debug.LogWarning($"{LogPrefix} No {nameof(MissingCardsDropSpot)} in the scene; " +
                                     "the settings screen will not offer Mira's help.");
                }

                return _spots;
            }
        }

        public int GatherLooseCards()
        {
            if (!CanHelp)
                return 0;

            List<MissingCardsDropSpot> spots = Spots;

            var lost = new List<Card>();
            foreach (Card card in Object.FindObjectsByType<Card>(
                         FindObjectsInactive.Exclude,
                         FindObjectsSortMode.None))
            {
                if (IsLoose(card))
                    lost.Add(card);
            }

            if (lost.Count == 0)
            {
                Debug.Log($"{LogPrefix} No loose cards left in the room; " +
                          $"{MissingCards} still missing from the collection.");
                return 0;
            }

            // Set by set, in number order, so the layout reads the same way every time it is asked.
            // Unchanged by the hidden-card challenge: Mira lays the cards out exactly as she
            // always has, and the ones the player has not picked up yet are simply lying there
            // still covered.
            lost.Sort((a, b) =>
            {
                int bySet = string.CompareOrdinal(a.Identity.SetId, b.Identity.SetId);
                return bySet != 0 ? bySet : a.Identity.Number.CompareTo(b.Identity.Number);
            });

            // One size for the whole grid, the largest there is, so no two cards can overlap.
            Vector3 size = Vector3.zero;
            foreach (Card card in lost)
                size = Vector3.Max(size, CardSize(card));

            // Each spot in turn takes as many as it holds; the last takes the rest, so no card is
            // ever left out. A room with one spot lays everything out on it, as it always has.
            // A spot with an unread letter lying on it is passed over - cards laid there would sink
            // into the letter or hide under it - except the last, which is never skipped.
            List<Bounds> letters = UnreadLetterBounds();

            int placed = 0;
            for (int s = 0; s < spots.Count && placed < lost.Count; s++)
            {
                MissingCardsDropSpot spot = spots[s];
                int left = lost.Count - placed;
                bool last = s == spots.Count - 1;
                int take = last || spot.Capacity <= 0 ? left : Mathf.Min(spot.Capacity, left);

                if (!last && IsCovered(spot.GetLayoutBounds(take, size, LetterClearance), letters))
                {
                    Debug.Log($"{LogPrefix} An unread letter is lying on {spot.name}; using the next spot.");
                    continue;
                }

                for (int i = 0; i < take; i++)
                    PlaceOnSpot(lost[placed + i], spot.GetSlot(i, take, size));

                placed += take;
            }

            // Written straight away rather than left to the next auto-save: auto-save can be switched
            // off, and a player who asked for help should not lose it to a crash before quitting.
            _saveCoordinator.MarkDirty();
            _saveCoordinator.SaveNow().Forget();

            Debug.Log($"{LogPrefix} Mira gathered {lost.Count} loose card(s) onto the drop spot; " +
                      $"{MissingCards} still missing from the collection.");

            return lost.Count;
        }

        private static bool IsLoose(Card card)
        {
            if (card == null || card.Identity == null)
                return false;

            if (card.IsHeld || card.IsInspected)
                return false;

            // A house of cards clears House on every member the moment it falls, so a card that
            // still has one is standing in a whole house, in plain view.
            if (card.House != null)
                return false;

            if (CardStackContainer.IsStored(card))
                return false;

            if (card.GetComponent<LevitatingCard>() != null)
                return false;

            // The epilogue card is authored active behind a door the player cannot open, and slides
            // out only once the collection is done. Before then it is not lost, it is waiting.
            if (card.TryGetComponent(out EpilogueCard epilogue) && !epilogue.IsReleased)
                return false;

            return true;
        }

        /// <summary>
        /// Puts a card down exactly the way loading a save does - out of any animation, off any
        /// parent, in its new pose, frozen - so a gathered card is indistinguishable from any other
        /// card resting in the room.
        /// </summary>
        private static void PlaceOnSpot(Card card, Pose pose)
        {
            card.StopAnimation();

            // StopAnimation only reaches the card's own tweens. The epilogue card's slide out from
            // under the door is driven by another component; left running, it would carry the card
            // straight back off the spot once the game is unpaused.
            Tween.StopAll(card.transform);

            card.transform.SetParent(null, worldPositionStays: true);
            card.transform.SetPositionAndRotation(pose.position, pose.rotation);
            card.FreezeInPlace();
        }

        // Every letter still lying in the room. One that has not arrived yet, or has been read, is
        // switched off and so not found.
        private static List<Bounds> UnreadLetterBounds()
        {
            var bounds = new List<Bounds>();
            foreach (Letter letter in Object.FindObjectsByType<Letter>(
                         FindObjectsInactive.Exclude,
                         FindObjectsSortMode.None))
            {
                if (letter.TryGetComponent(out Collider collider) && collider.enabled)
                    bounds.Add(collider.bounds);
            }

            return bounds;
        }

        private static bool IsCovered(Bounds layout, List<Bounds> letters)
        {
            foreach (Bounds letter in letters)
            {
                if (layout.Intersects(letter))
                    return true;
            }

            return false;
        }

        private static Vector3 CardSize(Card card)
        {
            var box = card.GetComponent<BoxCollider>();
            if (box == null)
                return Vector3.zero;

            Vector3 size = Vector3.Scale(box.size, card.transform.lossyScale);
            return new Vector3(Mathf.Abs(size.x), Mathf.Abs(size.y), Mathf.Abs(size.z));
        }
    }
}
