using System.Collections.Generic;
using CardsChaos.Cards;
using CardsChaos.Cards.Album;
using UnityEngine;
using Vesolovsky.Core.Audio;
using Vesolovsky.Core.Services;
using Vesolovsky.Game.Services.Upgrades;
using Vesolovsky.Game.Upgrades;
using Zenject;

namespace Vesolovsky.Game.Services.Skills
{
    /// <summary>
    /// Pulls floor cards of the selected card's set into the hand.
    ///
    /// Cards the album still needs come first, the nearest of them first; duplicates - a card
    /// already filed, or one whose other copy is in the hand or already on its way - only fill the
    /// slots left over. It never takes more than the hand has room for - asked for three with one
    /// slot free, it brings one. Picking a card up already flies it in from wherever it lay, so the
    /// pull needs no animation of its own; it just claims the cards and lets the hand draw them in.
    /// The "Helping Hands" task, once claimed, lets it reach for one card more.
    /// </summary>
    public class CardMagnetSkill : ISkillHandler
    {
        private readonly CardHand _hand;
        private readonly ICameraService _cameraService;
        private readonly IWorldInteractionLock _worldLock;
        private readonly IUpgradeService _upgrades;
        private readonly IAudioService _audioService;
        private readonly OneTimeUpgradeDefinition _bonus;

        // Optional so the skill still builds without an album; with none, only the hand and the
        // pull itself decide which floor cards are duplicates.
        private readonly ICardAlbum _album;

        [Inject]
        public CardMagnetSkill(
            CardHand hand, ICameraService cameraService, IWorldInteractionLock worldLock,
            IUpgradeService upgrades, UpgradeCatalog catalog, IAudioService audioService,
            [InjectOptional] ICardAlbum album)
        {
            _hand = hand;
            _cameraService = cameraService;
            _worldLock = worldLock;
            _upgrades = upgrades;
            _audioService = audioService;
            _album = album;
            _bonus = catalog.FindOneTime(OneTimeUpgradeKind.CardMagnetBonus);
        }

        public SkillId Id => SkillId.CardMagnet;

        public bool CanActivate()
        {
            // Not while the album (or a close-up) holds the room, and only when there is a card to
            // read a set from and somewhere to put what is pulled.
            return !_worldLock.IsLocked && _hand.SelectedCard != null && _hand.FreeSlots > 0;
        }

        public bool Activate(SkillDefinition definition, int level)
        {
            Card selected = _hand.SelectedCard;
            if (selected == null || selected.Identity == null)
                return false;

            string setId = selected.Identity.SetId;
            int want = Mathf.RoundToInt(definition.GetValue(level)) + BonusCards();
            int pull = Mathf.Min(want, _hand.FreeSlots);
            if (pull <= 0)
                return false;

            List<Card> targets = FindTargets(setId, pull);

            int pulled = 0;
            foreach (Card card in targets)
            {
                if (_hand.PickUp(card))
                    pulled++;
            }

            if (pulled > 0)
                _audioService?.Play(AudioSFXKey.SkillCardMagnet);

            return pulled > 0;
        }

        /// <summary>
        /// Extra cards the "Helping Hands" reward adds to the pull once claimed - its authored value,
        /// or none while it is not owned. Read live so claiming it takes effect on the next magnet.
        /// </summary>
        private int BonusCards()
        {
            if (_bonus == null || !_upgrades.IsUnlocked(_bonus))
                return 0;

            return Mathf.Max(0, Mathf.RoundToInt(_bonus.Value));
        }

        /// <summary>
        /// Up to <paramref name="count"/> floor cards of the set to pull, in the order to pick them
        /// up. Cards the album still needs are chosen first, nearest first; duplicates only fill
        /// what is left, nearest first too. The duplicates are picked up first, so the last card to
        /// land - the one the hand selects - is one the album wants whenever there is one.
        /// </summary>
        private List<Card> FindTargets(string setId, int count)
        {
            List<Card> nearest = FindNearest(setId);

            // Every card already in hand counts as that card's copy being taken care of, so another
            // copy on the floor is a duplicate - the same rule that greys a spare in hand.
            var covered = new HashSet<CardRef>();
            foreach (Card held in _hand.Cards)
            {
                if (held != null)
                    covered.Add(CardRef.From(held.Identity));
            }

            var needed = new List<Card>(count);
            foreach (Card card in nearest)
            {
                if (needed.Count >= count)
                    break;

                CardRef key = CardRef.From(card.Identity);
                if (!IsNeeded(key, covered))
                    continue;

                needed.Add(card);

                // Once one copy is on its way, the other copy on the floor is a duplicate too.
                if (key.IsValid)
                    covered.Add(key);
            }

            var duplicates = new List<Card>(count - needed.Count);
            foreach (Card card in nearest)
            {
                if (needed.Count + duplicates.Count >= count)
                    break;

                if (!needed.Contains(card))
                    duplicates.Add(card);
            }

            duplicates.AddRange(needed);
            return duplicates;
        }

        /// <summary>
        /// Whether the album still wants this card: it is not filed yet and no copy of it is already
        /// in hand or chosen for this pull. A card without a readable identity is treated as wanted,
        /// which is how every card was treated before the album was asked at all.
        /// </summary>
        private bool IsNeeded(CardRef key, HashSet<CardRef> covered)
        {
            if (!key.IsValid)
                return true;

            if (covered.Contains(key))
                return false;

            return _album == null || !_album.Contains(key);
        }

        /// <summary>
        /// Every floor card of the set, closest to the camera first. A full scene scan, but the
        /// skill fires seconds apart at most, so it is far cheaper than keeping a live registry of
        /// every card in step through pickups, throws and filing.
        /// </summary>
        private List<Card> FindNearest(string setId)
        {
            Vector3 eye = _cameraService.MainCamera != null
                ? _cameraService.MainCamera.transform.position
                : Vector3.zero;

            var candidates = new List<Card>();
            foreach (Card card in Object.FindObjectsByType<Card>(FindObjectsSortMode.None))
            {
                if (card == null || card.IsHeld || CardStackContainer.IsStored(card) ||
                    card.Identity == null || card.Identity.SetId != setId)
                    continue;

                // Hidden cards included, deliberately: the magnet reaches them exactly as it
                // always has, and each one turns over as it arrives in the hand like any other
                // card picked up. Hiding changes what a card shows, not what the skills can do
                // with it.

                candidates.Add(card);
            }

            candidates.Sort((a, b) =>
            {
                float da = (a.transform.position - eye).sqrMagnitude;
                float db = (b.transform.position - eye).sqrMagnitude;
                return da.CompareTo(db);
            });

            return candidates;
        }
    }
}
