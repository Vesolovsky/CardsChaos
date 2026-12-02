using UnityEngine;

namespace Vesolovsky.Game.Levels
{
    /// <summary>
    /// Where the player stands on arriving in this level through a portal: the camera is put on
    /// this object's position, turned to its heading and tilted to its pitch. Only a portal trip
    /// uses it (see <c>LevelArrival</c>); loading the level from the menu puts the player back where
    /// they last stood, and a level without one keeps that saved pose on arrival too.
    ///
    /// Put it at eye height, inside the room, facing in, clear of furniture by more than the
    /// camera's collision radius. Select it to see the eye and the view direction in the scene view.
    /// </summary>
    [AddComponentMenu("CardsChaos/Level Arrival Point")]
    [DisallowMultipleComponent]
    public class LevelArrivalPoint : MonoBehaviour
    {
        [Tooltip("Degrees the view looks down on arrival. Only honoured while free look is on; " +
                 "otherwise the camera keeps the tilt it was authored with.")]
        [SerializeField, Range(-80f, 80f)] private float pitch = 45f;

        public Vector3 Position => transform.position;

        public float Yaw => transform.eulerAngles.y;

        public float Pitch => pitch;

        public void Configure(float pitchDegrees) => pitch = pitchDegrees;

        private void OnDrawGizmos()
        {
            Gizmos.color = new Color(0.55f, 0.45f, 1f, 0.9f);
            Gizmos.DrawWireSphere(transform.position, 0.12f);

            Vector3 look = Quaternion.Euler(pitch, Yaw, 0f) * Vector3.forward;
            Gizmos.DrawLine(transform.position, transform.position + look * 0.6f);
        }
    }
}
