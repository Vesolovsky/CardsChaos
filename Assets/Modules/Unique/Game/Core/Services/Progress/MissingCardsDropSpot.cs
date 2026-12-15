using UnityEngine;

namespace Vesolovsky.Game.Services.Progress
{
    /// <summary>
    /// Where Mira leaves the cards she rounds up for a player who cannot find the last of their
    /// collection. Put it on an empty object lying on a clear, flat surface the player can always
    /// reach. The settings screen tells the player where to look with the two texts on the spot
    /// ("on the coffee table next to the TV"), so a room whose spot is somewhere else says so there.
    ///
    /// The cards are laid flat, face up, in a grid centred on this object: its up axis is the side
    /// the cards face, and its forward axis is where the top edge of each card points. Select the
    /// object to see the layout drawn in the scene view before trusting it with a real save.
    ///
    /// A surface too small or too cluttered for one grid can take several spots: they are filled
    /// in <see cref="Order"/>, each up to its <see cref="Capacity"/>, and the last one takes the
    /// rest. A spot an unread letter is lying on is passed over, unless it is the last, so put
    /// the last one where no letter lies. The texts are read from the first.
    ///
    /// Without one in the scene the settings row stays hidden, so a room that has not been set up
    /// simply does not offer the help rather than moving cards to the world origin.
    /// </summary>
    [AddComponentMenu("CardsChaos/Missing Cards Drop Spot")]
    [DisallowMultipleComponent]
    public class MissingCardsDropSpot : MonoBehaviour
    {
        /// <summary>What the settings screen asks first when the spot does not say otherwise.</summary>
        public const string DefaultQuestionText =
            "Mira will gather every card still lying loose in the room and leave them " +
            "on the coffee table next to the TV. Cards in your hand, in the album and in " +
            "the duplicates box stay where they are.";

        /// <summary>What the settings screen answers when the spot does not say otherwise.</summary>
        public const string DefaultFoundText =
            "Mira left the cards she found on the coffee table next to the TV. Cards found: {0}";

        // A card's collider: width, height, thickness. Only for the scene-view preview - the real
        // layout measures the cards it is given.
        private static readonly Vector3 PreviewCardSize = new Vector3(0.063f, 0.0945f, 0.0035f);

        [Tooltip("How many cards sit side by side before a new row starts.")]
        [SerializeField, Min(1)] private int columns = 5;

        [Tooltip("Space left between neighbouring cards, in metres.")]
        [SerializeField, Min(0f)] private float gap = 0.012f;

        [Tooltip("Extra height above this object's surface, in metres, so a card never starts " +
                 "buried in the table it is put on.")]
        [SerializeField, Min(0f)] private float lift = 0.001f;

        [Tooltip("How many card outlines the scene view previews. Editor only.")]
        [SerializeField, Min(1)] private int previewCount = 10;

        [Tooltip("Only for a room with more than one spot: how many cards this one takes before " +
                 "the next is used. 0 for no limit. The last spot always takes whatever is left, " +
                 "and is used even if an unread letter lies on it, so keep it clear of letters.")]
        [SerializeField, Min(0)] private int capacity;

        [Tooltip("Only for a room with more than one spot: they are filled lowest first.")]
        [SerializeField] private int order;

        [Tooltip("What the settings screen asks before Mira gathers the cards; it has to say where " +
                 "she leaves them. English, translated through the string table, so a new wording " +
                 "needs an entry there in every language. Read from the first spot only.")]
        [SerializeField, TextArea] private string questionText = DefaultQuestionText;

        [Tooltip("What the settings screen says once she has, with {0} for how many cards she " +
                 "found. Translated the same way. Read from the first spot only.")]
        [SerializeField, TextArea] private string foundText = DefaultFoundText;

        /// <summary>How many cards this spot takes before the next one is used; 0 for no limit.</summary>
        public int Capacity => capacity;

        /// <summary>Where this spot comes when a room has several: lowest first.</summary>
        public int Order => order;

        /// <summary>The English question the settings screen asks, naming where the cards go.</summary>
        public string QuestionText => string.IsNullOrWhiteSpace(questionText) ? DefaultQuestionText : questionText;

        /// <summary>The English answer, with {0} for the number of cards found.</summary>
        public string FoundText => string.IsNullOrWhiteSpace(foundText) ? DefaultFoundText : foundText;

        /// <summary>
        /// The world pose for card <paramref name="index"/> of <paramref name="count"/>, each of
        /// size <paramref name="cardSize"/> (width, height, thickness). Rows fill from the far side
        /// towards the near one, and a short last row is centred rather than left-aligned.
        /// </summary>
        public Pose GetSlot(int index, int count, Vector3 cardSize)
        {
            int perRow = Mathf.Max(1, columns);
            count = Mathf.Max(1, count);
            index = Mathf.Clamp(index, 0, count - 1);

            int rows = (count + perRow - 1) / perRow;
            int row = index / perRow;
            int column = index % perRow;
            int inThisRow = row == rows - 1 ? count - row * perRow : perRow;

            float x = (column - (inThisRow - 1) * 0.5f) * (cardSize.x + gap);
            float z = ((rows - 1) * 0.5f - row) * (cardSize.y + gap);
            var local = new Vector3(x, cardSize.z * 0.5f + lift, z);

            // Rotation times offset rather than TransformPoint: the spot's scale is not meant to
            // stretch the layout, only its position and orientation place it.
            Vector3 position = transform.position + transform.rotation * local;

            // The card mesh faces along its +Z and its top edge is its +Y, so this lays it face up
            // with the top pointing along the spot's forward.
            Quaternion rotation = Quaternion.LookRotation(transform.up, transform.forward);

            return new Pose(position, rotation);
        }

        /// <summary>
        /// The world-space box that <paramref name="count"/> cards laid out by <see cref="GetSlot"/>
        /// cover, from the surface this spot lies on up to <paramref name="height"/> above it - for
        /// checking that nothing else is lying there first.
        /// </summary>
        public Bounds GetLayoutBounds(int count, Vector3 cardSize, float height)
        {
            int perRow = Mathf.Max(1, columns);
            count = Mathf.Max(1, count);

            int rows = (count + perRow - 1) / perRow;
            int across = Mathf.Min(count, perRow);

            float halfWidth = (across * cardSize.x + (across - 1) * gap) * 0.5f;
            float halfDepth = (rows * cardSize.y + (rows - 1) * gap) * 0.5f;

            var bounds = new Bounds(transform.position, Vector3.zero);
            for (int corner = 0; corner < 8; corner++)
            {
                var local = new Vector3(
                    (corner & 1) == 0 ? -halfWidth : halfWidth,
                    (corner & 2) == 0 ? 0f : height,
                    (corner & 4) == 0 ? -halfDepth : halfDepth);

                bounds.Encapsulate(transform.position + transform.rotation * local);
            }

            return bounds;
        }

        private void OnDrawGizmosSelected()
        {
            Matrix4x4 previous = Gizmos.matrix;
            Gizmos.color = new Color(1f, 0.8f, 0.2f, 0.9f);

            for (int i = 0; i < previewCount; i++)
            {
                Pose slot = GetSlot(i, previewCount, PreviewCardSize);
                Gizmos.matrix = Matrix4x4.TRS(slot.position, slot.rotation, Vector3.one);
                Gizmos.DrawWireCube(Vector3.zero, PreviewCardSize);

                // A tick along the top edge, so which way the cards will read is visible too.
                Gizmos.DrawLine(Vector3.zero, new Vector3(0f, PreviewCardSize.y * 0.5f, 0f));
            }

            Gizmos.matrix = previous;
        }
    }
}
