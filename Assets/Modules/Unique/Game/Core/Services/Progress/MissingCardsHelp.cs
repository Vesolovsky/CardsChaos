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

        private readonly IPlayerStats _stats;
        private readonly ISaveCoordinator _saveCoordinator;

        private MissingCardsDropSpot _spot;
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
        public bool CanHelp => _stats.TotalCards > 0 && MissingCards <= Threshold && Spot != null;

        // The same numbers the pause screen puts in front of the player, so "10 left" here and there
        // always agree. TotalCards counts every original and its duplicate but not the epilogue set.
        private int MissingCards => Mathf.Max(0, _stats.TotalCards - _stats.CorrectlyPlacedCards);

        private MissingCardsDropSpot Spot
        {
            get
            {
                if (_spot != null)
                    return _spot;

                _spot = Object.FindFirstObjectByType<MissingCardsDropSpot>();

                if (_spot == null && !_warnedNoSpot)
                {
                    _warnedNoSpot = true;
                    Debug.LogWarning($"{LogPrefix} No {nameof(MissingCardsDropSpot)} in the scene; " +
                                     "the settings screen will not offer Mira's help.");
                }

                return _spot;
            }
        }

        public int GatherLooseCards()
        {
            MissingCardsDropSpot spot = Spot;
            if (spot == null || !CanHelp)
                return 0;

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

            for (int i = 0; i < lost.Count; i++)
                PlaceOnSpot(lost[i], spot.GetSlot(i, lost.Count, size));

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
