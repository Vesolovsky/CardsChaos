using UnityEngine;
using Vesolovsky.Game.Services.Upgrades;

namespace Vesolovsky.Game.Services.Skills
{
    /// <summary>
    /// Editor-only visual aid for balancing Levitate's reach. Draws the reach as a wire ring on the
    /// ground, so the otherwise-invisible number is easy to judge in the scene. The ring is flat
    /// because that is exactly how targeting measures distance - horizontal (XZ), height ignored
    /// (see <see cref="LevitateTargeting"/>).
    ///
    /// With a Wider Vision Applier assigned, the ring is what targeting uses: the fog of war's
    /// clear circle plus the settings' fog edge reach - the authored level-0 circle in edit mode,
    /// the live one in play. Without one it draws the settings' fallback radius around this object;
    /// drop it on the main gameplay camera for that. It reads the values every redraw, so the ring
    /// follows them live. Gizmos never render in a build; this is a scene-view helper only.
    /// </summary>
    [AddComponentMenu("CardsChaos/Debug/Levitate Radius Gizmo")]
    public class LevitateRadiusGizmo : MonoBehaviour
    {
        [Tooltip("The same LevitateSettings asset wired on UpgradesInstaller.")]
        [SerializeField] private LevitateSettings settings;

        [Tooltip("The Wider Vision Applier on the FoWRevealer object. When set, the ring is drawn " +
                 "exactly where targeting measures: the fog's clear circle plus the settings' fog " +
                 "edge reach. Left empty, it draws the fallback radius around this object.")]
        [SerializeField] private WiderVisionApplier sight;

        [Tooltip("World Y the ring sits at - set it to the table/floor height so it reads as the " +
                 "reach across the room.")]
        [SerializeField] private float groundHeight;

        [Tooltip("Draw the ring only while this object is selected, to keep the scene view tidy.")]
        [SerializeField] private bool onlyWhenSelected;

        [SerializeField] private Color color = new Color(0.35f, 0.8f, 1f, 0.9f);

        private const int Segments = 64;

        private void OnDrawGizmos()
        {
            if (!onlyWhenSelected)
                Draw();
        }

        private void OnDrawGizmosSelected()
        {
            if (onlyWhenSelected)
                Draw();
        }

        private void Draw()
        {
            if (settings == null)
                return;

            bool followsFog = sight != null && sight.ClearRadius > 0f;
            float radius = followsFog ? sight.ClearRadius + settings.FogEdgeReach : settings.Radius;
            Vector3 origin = followsFog ? sight.Center : transform.position;

            if (radius <= 0f)
                return;

            Vector3 center = new Vector3(origin.x, groundHeight, origin.z);

            Gizmos.color = color;

            // A flat ring on the ground plane, matched to the horizontal distance targeting uses.
            Vector3 prev = center + new Vector3(radius, 0f, 0f);
            for (int i = 1; i <= Segments; i++)
            {
                float angle = i / (float)Segments * Mathf.PI * 2f;
                Vector3 next = center + new Vector3(
                    Mathf.Cos(angle) * radius, 0f, Mathf.Sin(angle) * radius);
                Gizmos.DrawLine(prev, next);
                prev = next;
            }

            // A dropline from the ring's measuring point down to its centre, so the ring reads as
            // "around here" rather than floating free.
            Gizmos.DrawLine(origin, center);
        }
    }
}
