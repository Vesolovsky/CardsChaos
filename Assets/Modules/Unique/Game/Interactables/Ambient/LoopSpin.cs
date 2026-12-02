using UnityEngine;

namespace Vesolovsky.Game.Interactables
{
    /// <summary>
    /// Keeps a part turning steadily while enabled - the record on the gramophone, a slowly
    /// drifting crystal core. Switch it on and off with a <see cref="ToggleReaction"/>.
    /// </summary>
    [AddComponentMenu("CardsChaos/Ambient/Loop Spin")]
    public class LoopSpin : MonoBehaviour
    {
        [Tooltip("The axis to turn around, in the object's own space.")]
        [SerializeField] private Vector3 localAxis = Vector3.up;

        [Tooltip("Degrees per second.")]
        [SerializeField] private float speed = 90f;

        public void Configure(Vector3 axis, float degreesPerSecond)
        {
            localAxis = axis;
            speed = degreesPerSecond;
        }

        private void Update()
        {
            transform.localRotation *= Quaternion.AngleAxis(speed * Time.deltaTime, localAxis);
        }
    }
}
