using UnityEngine;

namespace Vesolovsky.Core.Audio
{
    /// <summary>
    /// No-op audio backend. Keeps UI audio hooks functional until a real
    /// implementation (FMOD, Wwise, Unity Audio) is bound instead.
    /// </summary>
    public class NullAudioService : IAudioService
    {
        public uint Play(AudioSFXKey sfxKey, GameObject emitter = null) => 0;
        public uint Play(AudioSFXKey sfxKey, Vector3 position) => 0;
        public void Stop(uint playingId, int fadeMs = 0) { }
        public void SetState(AudioStateKey stateKey) { }
        public void SetMuffled(bool muffled) { }
        public bool IsMuffled => false;
        public void FadeMusic(float target, float seconds) { }
        public void NextMusicTrack() { }
    }
}
