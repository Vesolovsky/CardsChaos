using System.Collections.Generic;
using PrimeTween;
using UnityEngine;
using Vesolovsky.Game.Utils;

namespace CardsChaos.Cards
{
    /// <summary>
    /// Keeps a solid piece of furniture - the duplicates box - from swallowing loose cards.
    ///
    /// A loose card is saved by its world pose and put back exactly there, frozen. So when the box
    /// is moved in an update, or a card somehow comes to rest where the box stands, the card loads
    /// inside the box's base or walls: out of sight, and out of reach, because every pick ray hits
    /// the box first. Every card must stay in plain view, so on each load the world restore asks
    /// this component to find such cards and lay them out beside the box instead.
    ///
    /// Only cards actually buried in the box's material count. A card thrown in loose and lying on
    /// the inner floor, or one leaning against the outside, is where a player can see and take it,
    /// and is left alone. The shape is described in this object's own space and drawn as a gizmo:
    /// the outer block, and the open cavity with its inner floor.
    /// </summary>
    [AddComponentMenu("CardsChaos/Card Clearance Volume")]
    [DisallowMultipleComponent]
    public class CardClearanceVolume : MonoBehaviour
    {
        [Header("Shape (this object's local space)")]
        [Tooltip("Lower corner of the whole block, in this object's local units. The long walls " +
                 "(along X) run its full length.")]
        [SerializeField] private Vector3 outerMin = new Vector3(-0.1632f, 0f, -0.1103f);

        [Tooltip("Upper corner of the whole block, in this object's local units.")]
        [SerializeField] private Vector3 outerMax = new Vector3(0.1632f, 0.1063f, 0.1103f);

        [Tooltip("Half size of the open cavity on X and Z, in local units: the inner faces of the " +
                 "end walls (X) and of the long walls (Z).")]
        [SerializeField] private Vector2 cavityHalfSize = new Vector2(0.1481f, 0.0998f);

        [Tooltip("How far the end walls' outer faces - and the base under them - sit in from the " +
                 "block's X ends, in local units. The long walls reach past them.")]
        [SerializeField, Min(0f)] private float endWallInset = 0.0046f;

        [Tooltip("Local height of the cavity's floor. Below it is solid base.")]
        [SerializeField] private float innerFloor = 0.0173f;

        [Tooltip("How far a card may sink into the material before it counts as stuck, in metres. " +
                 "Resting cards touch whatever they lie on, and that must not count.")]
        [SerializeField, Min(0f)] private float tolerance = 0.002f;

        [Header("Where stuck cards go")]
        [Tooltip("Optional. The centre of the grid stuck cards are laid out in: up is the side the " +
                 "cards face, forward is where their top edge points. Left empty, the offset and " +
                 "yaw below place the grid beside this object.")]
        [SerializeField] private Transform dropAnchor;

        [Tooltip("Grid centre in this object's local units, used when no anchor is set.")]
        [SerializeField] private Vector3 dropOffset = new Vector3(0.1733f, 0f, 0.2f);

        [Tooltip("Grid yaw relative to this object, in degrees, used when no anchor is set.")]
        [SerializeField] private float dropYaw = -90f;

        [SerializeField, Min(1)] private int columns = 3;
        [SerializeField, Min(1)] private int rows = 3;

        [Tooltip("Space left between neighbouring cards, in metres.")]
        [SerializeField, Min(0f)] private float gap = 0.012f;

        [Tooltip("Gap under a card that is put down, in metres, so it never starts inside what it " +
                 "lies on.")]
        [SerializeField, Min(0f)] private float lift = 0.001f;

        [Tooltip("A slot whose pile is higher than this above the grid is only used once every lower " +
                 "slot is taken, in metres.")]
        [SerializeField, Min(0f)] private float preferredPileHeight = 0.03f;

        // Card_Base's collider (width, height, thickness) - only for the gizmo preview.
        private static readonly Vector3 PreviewCardSize = new Vector3(0.063f, 0.0945f, 0.0035f);

        private static readonly Collider[] OverlapBuffer = new Collider[32];

        /// <summary>A loose card's box, taken once so the layout does not keep asking the transform.</summary>
        private struct CardBox
        {
            public Vector3[] Corners; // world space, 8
            public Vector3 Size;      // width, height, thickness in world metres
        }

        /// <summary>
        /// Moves every card in <paramref name="candidates"/> that is buried in this object into the
        /// grid beside it, and returns how many were moved. The caller decides which cards are
        /// loose - held, stored, filed and house cards must not be offered.
        /// </summary>
        public int Clear(IReadOnlyList<Card> candidates)
        {
            if (candidates == null || candidates.Count == 0)
                return 0;

            float reach = HorizontalReach();
            Vector3 centre = transform.position;

            var stuck = new List<Card>();
            var neighbours = new List<Card>();
            Pose frame = DropFrame();
            float gridReach = GridReach(PreviewCardSize) + 0.2f;

            foreach (Card card in candidates)
            {
                if (card == null)
                    continue;

                Vector3 p = card.transform.position;
                if (Flat(p - centre).sqrMagnitude <= reach * reach && IsStuck(card))
                {
                    stuck.Add(card);
                    continue;
                }

                if (Flat(p - frame.position).sqrMagnitude <= gridReach * gridReach)
                    neighbours.Add(card);
            }

            if (stuck.Count == 0)
                return 0;

            stuck.Sort(CompareForLayout);

            // What already lies around the grid, at its live pose. Cards placed by this pass join
            // it, so the next one can rest on them rather than inside them.
            var occupants = new List<CardBox>(neighbours.Count + stuck.Count);
            foreach (Card card in neighbours)
                occupants.Add(Measure(card));

            int moved = 0;
            foreach (Card card in stuck)
            {
                Vector3 size = Measure(card).Size;
                if (!TryFindSlot(frame, size, occupants, out Pose pose) &&
                    !(dropAnchor != null && TryFindSlot(DefaultFrame(), size, occupants, out pose)))
                {
                    Debug.LogError(
                        $"[{nameof(CardClearanceVolume)}] No room beside '{name}' for '{card.name}'; " +
                        "it stays where it was.", this);
                    continue;
                }

                SetDown(card, pose);
                occupants.Add(Measure(card));
                moved++;

                Debug.Log($"[{nameof(CardClearanceVolume)}] Moved '{card.name}' out of '{name}'.", card);
            }

            Debug.Log($"[{nameof(CardClearanceVolume)}] Moved {moved}/{stuck.Count} card(s) stuck in '{name}'.",
                this);
            return moved;
        }

        /// <summary>
        /// Whether the card sinks into the solid parts of this object - its base or its walls - by
        /// more than the tolerance. The open cavity is not solid, so a card lying loose in it is fine.
        /// </summary>
        public bool IsStuck(Card card)
        {
            if (card == null || !card.TryGetComponent(out BoxCollider box))
                return false;

            return Buries(WorldCorners(card.transform, box), tolerance);
        }

        private bool Buries(Vector3[] worldCorners, float worldTolerance)
        {
            var local = new Vector3[8];
            for (int i = 0; i < 8; i++)
                local[i] = transform.InverseTransformPoint(worldCorners[i]);

            float t = worldTolerance / LocalScale();

            foreach (Bounds slab in Slabs())
            {
                Vector3 min = slab.min + Vector3.one * t;
                Vector3 max = slab.max - Vector3.one * t;

                // Nothing rests against the underside - it stands on the floor - so the tolerance
                // is not spent there. A card lying flat under the box then counts by its whole
                // thickness, even if the box sits a hair above the floor.
                if (slab.min.y <= outerMin.y)
                    min.y = outerMin.y - 1f;
                if (min.x >= max.x || min.y >= max.y || min.z >= max.z)
                    continue;

                if (Overlaps(local, min, max))
                    return true;
            }

            return false;
        }

        // The solid parts: the base under the cavity floor, the two long walls running the block's
        // full length, and the two end walls set in between them.
        private IEnumerable<Bounds> Slabs()
        {
            float cx = cavityHalfSize.x;
            float cz = cavityHalfSize.y;
            float endMin = outerMin.x + endWallInset;
            float endMax = outerMax.x - endWallInset;

            yield return MinMax(new Vector3(endMin, outerMin.y, outerMin.z),
                new Vector3(endMax, innerFloor, outerMax.z));
            yield return MinMax(outerMin, new Vector3(outerMax.x, outerMax.y, -cz));
            yield return MinMax(new Vector3(outerMin.x, outerMin.y, cz), outerMax);
            yield return MinMax(new Vector3(endMin, outerMin.y, -cz), new Vector3(-cx, outerMax.y, cz));
            yield return MinMax(new Vector3(cx, outerMin.y, -cz), new Vector3(endMax, outerMax.y, cz));
        }

        private static Bounds MinMax(Vector3 min, Vector3 max)
        {
            var b = new Bounds();
            b.SetMinMax(min, max);
            return b;
        }

        /// <summary>
        /// Separating-axis test between a card's box (its 8 corners, already in this object's local
        /// space) and an axis-aligned block.
        /// </summary>
        private static bool Overlaps(Vector3[] corners, Vector3 min, Vector3 max)
        {
            var block = new Vector3[8];
            for (int i = 0; i < 8; i++)
            {
                block[i] = new Vector3(
                    (i & 1) == 0 ? min.x : max.x,
                    (i & 2) == 0 ? min.y : max.y,
                    (i & 4) == 0 ? min.z : max.z);
            }

            // Corner order from WorldCorners: bit 0 = x, bit 1 = y, bit 2 = z of the card.
            Vector3 cardX = corners[1] - corners[0];
            Vector3 cardY = corners[2] - corners[0];
            Vector3 cardZ = corners[4] - corners[0];

            Vector3[] blockAxes = { Vector3.right, Vector3.up, Vector3.forward };
            Vector3[] cardAxes = { cardX, cardY, cardZ };

            foreach (Vector3 axis in blockAxes)
            {
                if (Separated(axis, corners, block))
                    return false;
            }

            foreach (Vector3 axis in cardAxes)
            {
                if (axis.sqrMagnitude > 1e-12f && Separated(axis, corners, block))
                    return false;
            }

            foreach (Vector3 a in blockAxes)
            {
                foreach (Vector3 b in cardAxes)
                {
                    Vector3 axis = Vector3.Cross(a, b);
                    if (axis.sqrMagnitude > 1e-12f && Separated(axis, corners, block))
                        return false;
                }
            }

            return true;
        }

        private static bool Separated(Vector3 axis, Vector3[] a, Vector3[] b)
        {
            Project(axis, a, out float aMin, out float aMax);
            Project(axis, b, out float bMin, out float bMax);
            return aMax <= bMin || bMax <= aMin;
        }

        private static void Project(Vector3 axis, Vector3[] points, out float min, out float max)
        {
            min = float.PositiveInfinity;
            max = float.NegativeInfinity;
            foreach (Vector3 p in points)
            {
                float d = Vector3.Dot(p, axis);
                if (d < min) min = d;
                if (d > max) max = d;
            }
        }

        // --- Laying cards out ------------------------------------------------------------------------

        private bool TryFindSlot(Pose frame, Vector3 size, List<CardBox> occupants, out Pose best)
        {
            best = default;
            bool found = false;
            float bestRest = float.PositiveInfinity;
            bool bestPreferred = false;

            int count = columns * rows;
            for (int i = 0; i < count; i++)
            {
                Pose slot = Slot(frame, i, size);
                Vector3[] footprint = SlotFootprint(slot, size);

                // Rest on top of whatever already lies under this slot.
                float rest = frame.position.y;
                foreach (CardBox other in occupants)
                {
                    if (!OverlapsInPlan(footprint, other.Corners))
                        continue;

                    float top = float.NegativeInfinity;
                    foreach (Vector3 c in other.Corners)
                        top = Mathf.Max(top, c.y);
                    rest = Mathf.Max(rest, top);
                }

                Vector3 up = slot.rotation * Vector3.forward; // the card's face points up
                var pose = new Pose(slot.position + up * (rest - frame.position.y + size.z * 0.5f + lift),
                    slot.rotation);

                Vector3[] corners = PoseCorners(pose, size);
                if (Buries(corners, 0f) || HitsFurniture(pose, size))
                    continue;

                bool preferred = rest - frame.position.y <= preferredPileHeight;
                bool better = !found
                              || (preferred && !bestPreferred)
                              || (preferred == bestPreferred && rest < bestRest - 0.0001f);
                if (!better)
                    continue;

                found = true;
                best = pose;
                bestRest = rest;
                bestPreferred = preferred;
            }

            return found;
        }

        private Pose Slot(Pose frame, int index, Vector3 size)
        {
            int row = index / columns;
            int column = index % columns;

            float x = (column - (columns - 1) * 0.5f) * (size.x + gap);
            float z = ((rows - 1) * 0.5f - row) * (size.y + gap);

            Vector3 position = frame.position + frame.rotation * new Vector3(x, 0f, z);

            // The card mesh faces along its +Z and its top edge is its +Y, so this lays it face up
            // with its top pointing along the frame's forward - the same as Mira's drop spot.
            Quaternion rotation = Quaternion.LookRotation(
                frame.rotation * Vector3.up, frame.rotation * Vector3.forward);

            return new Pose(position, rotation);
        }

        private static Vector3[] SlotFootprint(Pose slot, Vector3 size)
        {
            Vector3 right = slot.rotation * Vector3.right * (size.x * 0.5f);
            Vector3 top = slot.rotation * Vector3.up * (size.y * 0.5f);
            return new[]
            {
                slot.position - right - top, slot.position + right - top,
                slot.position + right + top, slot.position - right + top,
            };
        }

        /// <summary>Whether two shapes overlap when seen from above (the XZ plane).</summary>
        private static bool OverlapsInPlan(Vector3[] rect, Vector3[] box)
        {
            var axes = new List<Vector2>(5);
            for (int i = 0; i < 2; i++)
            {
                Vector3 e = rect[i + 1] - rect[i];
                axes.Add(new Vector2(-e.z, e.x));
            }

            Vector3[] edges = { box[1] - box[0], box[2] - box[0], box[4] - box[0] };
            foreach (Vector3 e in edges)
            {
                var n = new Vector2(-e.z, e.x);
                if (n.sqrMagnitude > 1e-12f)
                    axes.Add(n);
            }

            foreach (Vector2 axis in axes)
            {
                ProjectPlan(axis, rect, out float aMin, out float aMax);
                ProjectPlan(axis, box, out float bMin, out float bMax);
                if (aMax <= bMin || bMax <= aMin)
                    return false;
            }

            return true;
        }

        private static void ProjectPlan(Vector2 axis, Vector3[] points, out float min, out float max)
        {
            min = float.PositiveInfinity;
            max = float.NegativeInfinity;
            foreach (Vector3 p in points)
            {
                float d = axis.x * p.x + axis.y * p.z;
                if (d < min) min = d;
                if (d > max) max = d;
            }
        }

        /// <summary>
        /// Whether a card put down at this pose would sit inside furniture. Cards and this object are
        /// ignored - cards are handled by resting on them, and this object by the shape test.
        /// </summary>
        private bool HitsFurniture(Pose pose, Vector3 size)
        {
            // A slightly smaller copy, raised off the surface it rests on, so touching that surface
            // is not a hit.
            Vector3 up = pose.rotation * Vector3.forward;
            Vector3 centre = pose.position + up * 0.002f;
            var half = new Vector3(size.x * 0.5f - 0.001f, size.y * 0.5f - 0.001f, size.z * 0.5f);

            int hits = Physics.OverlapBoxNonAlloc(
                centre, half, OverlapBuffer, pose.rotation,
                GameLayers.ExceptPlayerColliders(Physics.AllLayers),
                QueryTriggerInteraction.Ignore);

            for (int i = 0; i < hits; i++)
            {
                Collider hit = OverlapBuffer[i];
                if (hit == null || hit.transform.IsChildOf(transform))
                    continue;

                if (hit.GetComponentInParent<Card>() != null)
                    continue;

                return true;
            }

            return false;
        }

        /// <summary>
        /// Puts a card down the way loading a save does - out of any animation, off any parent, in
        /// its new pose, frozen - so a moved card is like any other card resting in the room.
        /// </summary>
        private static void SetDown(Card card, Pose pose)
        {
            card.StopAnimation();
            Tween.StopAll(card.transform);

            card.transform.SetParent(null, worldPositionStays: true);
            card.transform.SetPositionAndRotation(pose.position, pose.rotation);
            card.FreezeInPlace();
        }

        // --- Frames and measurements -----------------------------------------------------------------

        private Pose DropFrame() => dropAnchor != null
            ? new Pose(dropAnchor.position, dropAnchor.rotation)
            : DefaultFrame();

        private Pose DefaultFrame() => new Pose(
            transform.TransformPoint(dropOffset),
            transform.rotation * Quaternion.Euler(0f, dropYaw, 0f));

        private float GridReach(Vector3 size)
        {
            float w = columns * (size.x + gap);
            float h = rows * (size.y + gap);
            return Mathf.Sqrt(w * w + h * h) * 0.5f;
        }

        // How far from this object's pivot, across the floor, a buried card's centre can be.
        private float HorizontalReach()
        {
            float scale = LocalScale();
            float x = Mathf.Max(Mathf.Abs(outerMin.x), Mathf.Abs(outerMax.x)) * scale;
            float z = Mathf.Max(Mathf.Abs(outerMin.z), Mathf.Abs(outerMax.z)) * scale;
            return Mathf.Sqrt(x * x + z * z) + 0.1f;
        }

        private float LocalScale()
        {
            Vector3 s = transform.lossyScale;
            return Mathf.Max(Mathf.Abs(s.x), Mathf.Max(Mathf.Abs(s.y), Mathf.Abs(s.z)), 1e-6f);
        }

        private static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);

        private static CardBox Measure(Card card)
        {
            if (!card.TryGetComponent(out BoxCollider box))
                return new CardBox { Corners = new Vector3[8], Size = PreviewCardSize };

            Vector3 size = Vector3.Scale(box.size, card.transform.lossyScale);
            return new CardBox
            {
                Corners = WorldCorners(card.transform, box),
                Size = new Vector3(Mathf.Abs(size.x), Mathf.Abs(size.y), Mathf.Abs(size.z)),
            };
        }

        // Bit 0 picks x, bit 1 y, bit 2 z - Overlaps relies on this order for the card's edges.
        private static Vector3[] WorldCorners(Transform t, BoxCollider box)
        {
            var corners = new Vector3[8];
            Vector3 half = box.size * 0.5f;
            for (int i = 0; i < 8; i++)
            {
                var local = new Vector3(
                    (i & 1) == 0 ? -half.x : half.x,
                    (i & 2) == 0 ? -half.y : half.y,
                    (i & 4) == 0 ? -half.z : half.z);
                corners[i] = t.TransformPoint(box.center + local);
            }

            return corners;
        }

        private static Vector3[] PoseCorners(Pose pose, Vector3 size)
        {
            var corners = new Vector3[8];
            Vector3 half = size * 0.5f;
            for (int i = 0; i < 8; i++)
            {
                var local = new Vector3(
                    (i & 1) == 0 ? -half.x : half.x,
                    (i & 2) == 0 ? -half.y : half.y,
                    (i & 4) == 0 ? -half.z : half.z);
                corners[i] = pose.position + pose.rotation * local;
            }

            return corners;
        }

        // Set by set, in number order, so the layout reads the same way every time.
        private static int CompareForLayout(Card a, Card b)
        {
            // Unchanged by the hidden-card challenge, like the rest of the room's machinery: the
            // cards dug out from under the box are laid out the way they always were, and the
            // ones the player has not picked up yet are lying there still covered.
            int bySet = string.CompareOrdinal(a.Identity.SetId, b.Identity.SetId);
            return bySet != 0 ? bySet : a.Identity.Number.CompareTo(b.Identity.Number);
        }

        private void OnDrawGizmosSelected()
        {
            Matrix4x4 previous = Gizmos.matrix;

            Gizmos.matrix = transform.localToWorldMatrix;
            Gizmos.color = new Color(1f, 0.35f, 0.2f, 0.9f);
            foreach (Bounds slab in Slabs())
                Gizmos.DrawWireCube(slab.center, slab.size);

            Pose frame = DropFrame();
            for (int i = 0; i < columns * rows; i++)
            {
                Pose slot = Slot(frame, i, PreviewCardSize);
                Vector3 up = slot.rotation * Vector3.forward;
                var pose = new Pose(slot.position + up * (PreviewCardSize.z * 0.5f + lift), slot.rotation);

                bool blocked = Buries(PoseCorners(pose, PreviewCardSize), 0f);
                Gizmos.color = blocked ? Color.red : new Color(0.3f, 0.9f, 0.4f, 0.9f);
                Gizmos.matrix = Matrix4x4.TRS(pose.position, pose.rotation, Vector3.one);
                Gizmos.DrawWireCube(Vector3.zero, PreviewCardSize);
                Gizmos.DrawLine(Vector3.zero, new Vector3(0f, PreviewCardSize.y * 0.5f, 0f));
            }

            Gizmos.matrix = previous;
        }
    }
}
