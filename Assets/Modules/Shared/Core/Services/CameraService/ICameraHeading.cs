namespace Vesolovsky.Core.Services
{
    /// <summary>
    /// Where the camera is pointed - the part of its rotation the player controls. Exposed so a
    /// loaded save can put the player back looking the way they left off. Roll is never part of it:
    /// it is pinned at zero every frame.
    /// </summary>
    public interface ICameraHeading
    {
        float Heading { get; }

        void SetHeading(float yawDegrees);

        /// <summary>
        /// Restores a whole aim from a save. The tilt is only taken while free look is on - with it
        /// off the shot keeps the tilt it was authored with, and a pitch left in an older save is
        /// ignored rather than applied to a camera the player can no longer tilt back.
        /// </summary>
        void SetAim(float yawDegrees, float pitchDegrees);
    }
}
