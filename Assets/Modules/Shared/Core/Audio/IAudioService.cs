using UnityEngine;

namespace Vesolovsky.Core.Audio
{
    public interface IAudioService
    {
        uint Play(AudioSFXKey sfxKey, GameObject emitter = null);

        /// <summary>
        /// Plays a one-shot in 3D from a fixed world position, using the same pooled sources as the
        /// other overloads. The source is parented to the audio root, not to any scene object, so it
        /// is never destroyed out from under a still-playing clip and always returns to the pool -
        /// the way to give a transient like a card landing a spatial position without a per-object
        /// AudioSource.
        /// </summary>
        uint Play(AudioSFXKey sfxKey, Vector3 position);

        void Stop(uint playingId, int fadeMs = 0);

        /// <summary>
        /// Set a global State (e.g., Music/Gameplay snapshot). Use for coarse, mode-like changes
        /// such as MainMenu vs Level.
        /// </summary>
        void SetState(AudioStateKey stateKey);

        /// <summary>
        /// Smoothly muffles or un-muffles the mix by sweeping a low-pass filter over the music,
        /// without changing the track. Used by the pause menu to drop the sound "behind glass" while
        /// it is up. <see cref="IsMuffled"/> exposes the state so other muffled sources - the
        /// environmental ambient, which owns its own filter - can follow the same pause.
        /// </summary>
        void SetMuffled(bool muffled);

        /// <summary>Whether the mix is currently muffled (the pause menu is up).</summary>
        bool IsMuffled { get; }

        /// <summary>
        /// Rides the music volume to a level over a given time - 0 to take it away, 1 to bring it
        /// back. Used by the scene change: the wipe closing over the outgoing scene takes the music
        /// with it, and the wipe opening onto the new one brings whatever is playing there up.
        ///
        /// Separate from the pause menu's muffle, which is a filter rather than a level, so the two
        /// can happen at once without arguing. Separate from the volume settings too: this is a
        /// factor on top of them, so a fade never overwrites what the player chose.
        /// </summary>
        void FadeMusic(float target, float seconds);

        /// <summary>
        /// Moves the playlist on, so the scene being entered opens on a different piece than the
        /// one the player was just listening to. Dealing the set again when the last track of a
        /// round is passed, exactly as reaching the end of a track does.
        ///
        /// Does nothing when the music has only just started on this state - a scene that brings
        /// its own music has already given the player something new, and skipping again would mean
        /// the first track of that playlist was never heard. Does nothing for a single-track
        /// playlist either, there being nowhere to move to.
        /// </summary>
        void NextMusicTrack();
    }
}
