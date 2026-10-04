using UnityEngine;

namespace Vesolovsky.Game.Services.Progress
{
    /// <summary>
    /// Where Mira leaves the cards she rounds up for a player who cannot find the last of their
    /// collection. Put it on an empty object lying on a clear, flat surface the player can always
    /// reach - the settings screen tells the player where to look ("on the coffee table next to
    /// the TV"), so move that text with it if the spot ever moves.
    ///
    /// The cards are laid flat, face up, in a grid centred on this object: its up axis is the side
    /// the cards face, and its forward axis is where the top edge of each card points. Select the
    /// object to see the layout drawn in the scene view before trusting it with a real save.
    ///
    /// Without one in the scene the settings row stays hidden, so a room that has not been set up
    /// simply does not offer the help rather than moving cards to the world origin.
    /// </summary>
    [AddComponentMenu("CardsChaos/Missing Cards Drop Spot")]
    [DisallowMultipleComponent]
    public class MissingCardsDropSpot : MonoBehaviour
    {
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
