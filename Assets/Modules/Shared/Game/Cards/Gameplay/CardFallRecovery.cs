using UnityEngine;

namespace CardsChaos.Cards
{
    /// <summary>
    /// The safety net under the room. A thin card moving fast can, very rarely, slip through a
    /// floor or out of a gap in the level and keep falling for ever - and a card that is gone is a
    /// card the album can never be finished without. This notices such a card and puts it back
    /// down next to the duplicates box, where the player already goes to file cards, so it can be
    /// picked up again.
    ///
    /// It needs nothing placed in the scene: the reference heights come from the point the card
    /// started falling from and from the duplicates box itself, so the same rule works on every
    /// level. Only cards in flight are ever checked (resting cards have no body and cannot fall),
    /// plus every card the save puts back on the ground, which also rescues cards an older build
    /// already lost below the floor.
    /// </summary>
    public static class CardFallRecovery
    {
        // A card counts as lost once it is this far below where its fall began. Cards are let go
        // at hand height, at most a couple of metres above the floor, so this is already well
        // under any floor the card could have been aimed at.
        private const float MaxDropBelowFlightStart = 4f;

        // For a card the save lays back on the ground there is no fall to measure from, so it is
        // measured against the duplicates box instead, which stands on the floor or on furniture.
        private const float MaxDropBelowDuplicatesBox = 3f;

        // Where beside the box the card is put back: just clear of the box's own bounds, with a
        // small scatter so several returned cards do not land as one exact pile.
        private const float BesideBoxGap = 0.12f;
        private const float Scatter = 0.06f;

        // The card is dropped from a little above the surface found beside the box, so it lands
        // and settles like any other card instead of appearing inside the furniture.
        private const float ProbeHeight = 0.3f;
        private const float ProbeDistance = 3f;
        private const float DropHeight = 0.2f;

        /// <summary>
        /// Whether a card in flight, which began its fall at <paramref name="flightStartY"/>, is
        /// now below anything it could legitimately be falling towards.
        /// </summary>
        public static bool IsLostInFlight(Card card, float flightStartY)
        {
            // Checked every physics step for each card in flight, so it stays a single compare.
            return card.transform.position.y < flightStartY - MaxDropBelowFlightStart;
        }

        /// <summary>
        /// Whether a card about to be laid to rest at its current position (a card the save puts
        /// back on the ground) lies below the level. False when the level has no duplicates box
        /// to measure from - without a reference height nothing is ever moved.
        /// </summary>
        public static bool IsLostAtRest(Card card)
        {
            CardStackContainer box = NearestBox(card.transform.position);
            if (box == null)
                return false;

            return card.transform.position.y < box.transform.position.y - MaxDropBelowDuplicatesBox;
        }

        /// <summary>
        /// A spot to put a lost card back down: on the surface beside the duplicates box nearest
        /// the player. False when the level has no box or nothing to land on was found beside it.
        /// </summary>
        public static bool TryGetReturnPoint(Card card, out Vector3 point)
        {
            point = default;

            Camera camera = Camera.main;
            Vector3 reference = camera != null ? camera.transform.position : card.transform.position;

            CardStackContainer box = NearestBox(reference);
            if (box == null)
                return false;

            Transform boxTransform = box.transform;
            Bounds boxBounds = BoxBounds(box);
            Vector3 boxPosition = boxBounds.center;

            // Beside the box on the side the player stands, so the returned card is in plain view
            // the next time they come to file cards. The box's forward is used when the player is
            // straight above it or there is no camera to ask.
            Vector3 towardPlayer = reference - boxPosition;
            towardPlayer.y = 0f;
            if (towardPlayer.sqrMagnitude < 1e-4f)
            {
                towardPlayer = boxTransform.forward;
                towardPlayer.y = 0f;
            }

            if (towardPlayer.sqrMagnitude < 1e-4f)
                towardPlayer = Vector3.forward;

            towardPlayer.Normalize();

            float clearance = Mathf.Max(boxBounds.extents.x, boxBounds.extents.z) + BesideBoxGap;
            Vector2 scatter = Random.insideUnitCircle * Scatter;
            Vector3 beside = boxPosition + towardPlayer * clearance + new Vector3(scatter.x, 0f, scatter.y);

            // Find what is actually under that spot - the floor, or the top of the furniture the
            // box stands on - so the card is dropped onto it rather than into it.
            // Probed from just above the box's top, so a shelf higher up is not mistaken for it.
            Vector3 probeOrigin = new Vector3(beside.x, boxBounds.max.y + ProbeHeight, beside.z);
            Collider own = card.GetComponent<Collider>();
            RaycastHit[] hits = Physics.RaycastAll(probeOrigin, Vector3.down, ProbeDistance,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);

            float nearest = float.PositiveInfinity;
            Vector3 landing = default;
            foreach (RaycastHit hit in hits)
            {
                if (hit.collider == own || hit.distance >= nearest)
                    continue;

                nearest = hit.distance;
                landing = hit.point;
            }

            if (float.IsPositiveInfinity(nearest))
                return false;

            point = landing + Vector3.up * DropHeight;
            return true;
        }

        private static CardStackContainer NearestBox(Vector3 reference)
        {
            CardStackContainer best = null;
            float bestDistance = float.PositiveInfinity;

            // The boxes keep their own list, so this costs nothing even when the save checks every
            // card it lays back on the ground.
            foreach (CardStackContainer candidate in CardStackContainer.All)
            {
                if (candidate == null || !candidate.isActiveAndEnabled)
                    continue;

                float distance = (candidate.transform.position - reference).sqrMagnitude;
                if (distance >= bestDistance)
                    continue;

                bestDistance = distance;
                best = candidate;
            }

            return best;
        }

        private static Bounds BoxBounds(CardStackContainer box)
        {
            Renderer[] renderers = box.GetComponentsInChildren<Renderer>();
            bool any = false;
            Bounds bounds = new Bounds(box.transform.position, Vector3.one * 0.4f);

            foreach (Renderer renderer in renderers)
            {
                // Cards filed in the box are its children too; they sit inside its bounds anyway,
                // and leaving them out keeps a full box from pushing the spot further away.
                if (!renderer.enabled || !renderer.gameObject.activeInHierarchy ||
                    renderer.GetComponent<Card>() != null)
                    continue;

                if (!any)
                {
                    bounds = renderer.bounds;
                    any = true;
                }
                else
                {
                    bounds.Encapsulate(renderer.bounds);
                }
            }

            return bounds;
        }
    }
}
