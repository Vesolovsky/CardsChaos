using UnityEngine;
using Vesolovsky.Core.Audio;
using Zenject;

namespace Vesolovsky.Game.Interactables
{
    /// <summary>
    /// The gramophone's job: a click moves the game's music on to the next piece of the playlist.
    /// The music is the room's own, so the gramophone plays it rather than a second tune on top.
    /// </summary>
    [AddComponentMenu("CardsChaos/Prop Reactions/Next Music Track")]
    public class NextMusicTrackReaction : PropReaction
    {
        private IAudioService _audio;

        [Inject]
        public void Construct([InjectOptional] IAudioService audioService)
        {
            _audio = audioService;
        }

        public override void Play() => _audio?.NextMusicTrack();
    }
}
