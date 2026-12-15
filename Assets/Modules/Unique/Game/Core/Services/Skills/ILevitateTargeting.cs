using System.Collections.Generic;
using CardsChaos.Cards;
using UnityEngine;
using Vesolovsky.Core.Services;
using Vesolovsky.Game.Services.Upgrades;
using Vesolovsky.Game.Upgrades;
using Zenject;

namespace Vesolovsky.Game.Services.Skills
{
    /// <summary>
    /// Finds the floor cards Levitate can raise: set-mates of the selected card lying within the
    /// player's clear view - the fog of war's clear circle, which Wider Vision widens - and not
    /// already in the air or in hand.
    ///
    /// Both the skill (which raises them) and the HUD pulse (which only asks whether any are there)
    /// read from here, so the two never disagree about what counts as a target. The pulse asks every
    /// frame, so <see cref="HasTargets"/> is cached for a short poll interval rather than scanning
    /// the room each time.
    /// </summary>
    public interface ILevitateTargeting
    {
        /// <summary>
        /// Every raisable set-mate in the player's clear view, nearest first and capped by the
        /// settings' max.
        /// Empty when nothing selected or nothing qualifies. Allocates a fresh list for the caller.
        /// </summary>
        List<Card> FindTargets();

        /// <summary>
        /// Whether at least one card could be raised right now. Cached for the settings' poll
        /// interval so the pulse can ask it every frame without re-scanning the room.
        /// </summary>
        bool HasTargets();
    }

    public class LevitateTargeting : ILevitateTargeting
    {
        private readonly CardHand _hand;
        private readonly ICameraService _cameraService;
        private readonly LevitateSettings _settings;

        // The fog's clear circle. Optional so a scene without a revealer to follow still has a
        // working skill - it falls back to the settings' radius around the camera.
        private readonly IPlayerSight _sight;

        // Read for the card count: a level's Levitate task can raise more than the settings' own.
        private readonly IUpgradeService _upgrades;
        private readonly UpgradeCatalog _catalog;

        private float _cachedAt = float.NegativeInfinity;
        private bool _cachedHasTargets;

        [Inject]
        public LevitateTargeting(
            CardHand hand,
            ICameraService cameraService,
            LevitateSettings settings,
            [InjectOptional] IPlayerSight sight,
            [InjectOptional] IUpgradeService upgrades,
            [InjectOptional] UpgradeCatalog catalog)
        {
            _hand = hand;
            _cameraService = cameraService;
            _settings = settings;
            _sight = sight;
            _upgrades = upgrades;
            _catalog = catalog;
        }

        public List<Card> FindTargets()
        {
            var targets = new List<Card>();

            if (!TryGetContext(out string setId, out Vector3 center, out float radius))
                return targets;

            float radiusSqr = radius * radius;

            // Walked off the registry rather than swept out of the scene: the registry already
            // holds every card there is, and FindObjectsByType would allocate an array of the
            // room's whole card list - a thousand-odd entries - to find the handful in reach.
            CardRegistry.ForEach((_, card) =>
            {
                if (IsEligible(card, setId, center, radiusSqr))
                    targets.Add(card);
            });

            targets.Sort((a, b) =>
                HorizontalSqrDistance(a, center).CompareTo(HorizontalSqrDistance(b, center)));

            int max = MaxCards();
            if (max > 0 && targets.Count > max)
                targets.RemoveRange(max, targets.Count - max);

            return targets;
        }

        /// <summary>
        /// How many cards one cast raises: the settings' count, unless the claimed Levitate task
        /// carries a larger one of its own (level 2's "Stronger potion").
        /// </summary>
        private int MaxCards()
        {
            int max = _settings.MaxCards;

            // 0 in the settings already means no cap; nothing to raise above that.
            if (max <= 0 || _upgrades == null)
                return max;

            int rewarded = Mathf.RoundToInt(
                _upgrades.MaxUnlocked(_catalog, OneTimeUpgradeKind.UnlockLevitate));

            return Mathf.Max(max, rewarded);
        }

        public bool HasTargets()
        {
            // Unscaled so the pulse keeps polling at its own rate even while the game clock is
            // stopped for the pause menu; the scan does not care about game time.
            float now = Time.unscaledTime;
            if (now - _cachedAt < _settings.TargetPollInterval)
                return _cachedHasTargets;

            _cachedAt = now;
            _cachedHasTargets = AnyTarget();
            return _cachedHasTargets;
        }

        private bool AnyTarget()
        {
            if (!TryGetContext(out string setId, out Vector3 center, out float radius))
                return false;

            float radiusSqr = radius * radius;

            // The pulse asks this several times a second for as long as Levitate is owned, so it
            // stops at the first card that qualifies and never touches the scene graph.
            return CardRegistry.Any(card => IsEligible(card, setId, center, radiusSqr));
        }

        /// <summary>
        /// The set to match and the reach to measure it in, or false when there is nothing selected
        /// to read a set from.
        /// </summary>
        private bool TryGetContext(out string setId, out Vector3 center, out float radius)
        {
            setId = null;
            center = Vector3.zero;
            radius = 0f;

            Card selected = _hand.SelectedCard;
            if (selected == null || selected.Identity == null)
                return false;

            setId = selected.Identity.SetId;
            GetReach(out center, out radius);

            return !string.IsNullOrEmpty(setId);
        }

        /// <summary>
        /// Where reach is measured from and how far it goes. Normally the fog of war's own clear
        /// circle plus a sliver of its soft edge, so Levitate stops where the fog begins and grows
        /// with Wider Vision on its own. Only a scene with no revealer to follow falls back to the
        /// settings' fixed radius around the camera.
        /// </summary>
        private void GetReach(out Vector3 center, out float radius)
        {
            // ClearRadius is asked before Center on purpose: _sight is a plain C# reference, so a
            // destroyed applier still reads as non-null here, and ClearRadius is what goes through
            // Unity's own null check on the revealer and bows out with zero.
            if (_sight != null && _sight.ClearRadius > 0f)
            {
                center = _sight.Center;
                radius = _sight.ClearRadius + _settings.FogEdgeReach;
                return;
            }

            center = _cameraService.MainCamera != null
                ? _cameraService.MainCamera.transform.position
                : Vector3.zero;
            radius = _settings.Radius;
        }

        private static bool IsEligible(Card card, string setId, Vector3 center, float radiusSqr)
        {
            if (card == null || card.IsHeld || CardStackContainer.IsStored(card) ||
                card.Identity == null || card.Identity.SetId != setId)
                return false;

            // Hidden cards included, deliberately: Levitate raises them exactly as it always has,
            // and a raised card simply floats with its cover showing until the player takes one,
            // which is when it turns over. Hiding changes what a card shows, not what it is.

            // A card holding up a house of cards is fair game: raising it collapses the house, the
            // same as lifting it by hand would (see LevitatingCard.Begin). So it stays a target.

            // A card already floating is not a fresh target - re-casting must not re-raise it, and
            // the pulse should go quiet once everything nearby is already up.
            if (card.GetComponent<LevitatingCard>() != null)
                return false;

            return HorizontalSqrDistance(card, center) <= radiusSqr;
        }

        /// <summary>
        /// Distance on the floor plane, so the radius reads as "how far across the room" and does
        /// not shrink or grow with how high the camera happens to sit above the table - the same
        /// flat measure the fog uses.
        /// </summary>
        private static float HorizontalSqrDistance(Card card, Vector3 center)
        {
            Vector3 delta = card.transform.position - center;
            delta.y = 0f;
            return delta.sqrMagnitude;
        }
    }
}
