using UnityEngine;

namespace Vesolovsky.Game.Services.Upgrades
{
    /// <summary>
    /// How far the player can see clearly right now - the fog of war's clear circle, with Wider
    /// Vision already applied. Read live, so anything sized to it (Levitate's reach) follows the
    /// upgrade, and any retune of the revealer, without a second number to keep in step.
    /// Answered by <see cref="WiderVisionApplier"/>, which already holds the revealer.
    /// </summary>
    public interface IPlayerSight
    {
        /// <summary>
        /// Centre of the clear circle. Only X and Z mean anything: the fog is laid flat across the
        /// floor. It sits ahead of the camera, not under it - the revealer rides on the camera a
        /// little in front of the lens, so it slides forward as the view tilts up.
        /// </summary>
        Vector3 Center { get; }

        /// <summary>
        /// Horizontal distance from <see cref="Center"/> at which the fog begins; past it the
        /// revealer's soft edge greys out to full fog. Zero when there is no revealer.
        /// </summary>
        float ClearRadius { get; }
    }
}
