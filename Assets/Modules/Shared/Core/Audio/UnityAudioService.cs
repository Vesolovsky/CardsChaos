using System;
using System.Collections.Generic;
using UnityEngine;
using Vesolovsky.Core.Services.Settings;
using Zenject;
using Object = UnityEngine.Object;

namespace Vesolovsky.Core.Audio
{
    public sealed class UnityAudioService : IAudioService, IInitializable, ITickable, IDisposable
    {
        private const string RootName = "[Audio] UnityAudioService";
        private const string SfxSourceName = "SFX Source";
        private const string MusicSourceName = "Music Source";
        private const float DefaultMinDistance = 1f;
        private const float DefaultMaxDistance = 30f;

        // The music low-pass sweeps between "off" (well above hearing, so it colours nothing) and a
        // muffled cutoff that reads as the music dropping behind glass while the pause menu is up.
        private const float MusicLowPassOpen = 22000f;
        private const float MusicLowPassMuffled = 300f;

        // Framerate-independent exponential approach for the muffle sweep, run on unscaled time so it
        // still animates while the pause menu has the game clock stopped.
        private const float MusicLowPassSmoothing = 9f;

        // Seconds a track takes to come up at its start and to go back down at its end, so one
        // piece gives way to the next rather than stopping dead and being barged in on. Short
        // enough to read as two pieces of music meeting rather than as a crossfade.
        private const float MusicTrackFadeSeconds = 2f;

        private sealed class SfxPlayback
        {
            public AudioSource Source;
            public float BaseVolume;
            public float FadeDuration;
            public float FadeElapsed;
            public float FadeStartFactor = 1f;
            public float FadeFactor = 1f;
        }

        private readonly UnityAudioCatalog _catalog;
        private readonly IGameSettingsService _gameSettings;
        private readonly Dictionary<uint, SfxPlayback> _activeSfx = new Dictionary<uint, SfxPlayback>();
        private readonly Stack<AudioSource> _sfxPool = new Stack<AudioSource>();
        private readonly List<uint> _finishedSfx = new List<uint>();

        // Keys already reported as having no clip, so a sound that fires often - a footstep, a card
        // landing - complains once and then stays quiet rather than filling the console every frame.
        private readonly HashSet<AudioSFXKey> _missingSfxReported = new HashSet<AudioSFXKey>();

        // The same courtesy for music states: a scene left without music of its own says so once
        // rather than on every visit. See SetState and OpenPlaylistOn.
        private readonly HashSet<AudioStateKey> _missingMusicStatesReported = new HashSet<AudioStateKey>();
        private readonly HashSet<AudioStateKey> _badOpeningTracksReported = new HashSet<AudioStateKey>();

        private GameObject _root;
        private AudioSource _musicSource;
        private AudioLowPassFilter _musicLowPass;
        private float _musicLowPassTarget = MusicLowPassOpen;
        private AudioMusicKey _currentMusicKey;

        // Which state put that key on. Held alongside the key because two states may share one set
        // of tracks and still be two separate arrivals - see SetState.
        private AudioStateKey _currentMusicState;

        // The tracks the current state plays, the order this round through them was dealt in, and
        // how far down that order we are. The order is held rather than re-rolled per track so
        // every track is heard once before any repeats - see ShuffleMusicOrder.
        private List<AudioClip> _musicPlaylist;
        private readonly List<int> _musicOrder = new List<int>();
        private int _musicTrack;

        // The track that is playing, or played last. Only so the next deal can avoid opening on it.
        private int _lastMusicIndex = -1;

        // Whether the playlist has just been dealt for a state that asked for it. Read once by
        // NextMusicTrack, so a scene that brings its own music is not skipped past its first track.
        private bool _musicStartedFresh;

        // A track that has been asked to play but has not been heard from yet. The music streams
        // from disk, so a source is opened asynchronously and reports itself not playing for the
        // first frames after Play - which is the same thing a finished track reports. Without this
        // the difference cannot be told, and see AdvanceMusicPlaylist for what that costs.
        private bool _musicStarting;

        // How far up the track playing right now is, by its own position: nothing at the very start
        // and the very end, all the way up everywhere in between. A separate factor from the fade
        // below rather than the same one, because they answer to different things - this one to the
        // music itself, that one to the screen - and either can be underway without the other.
        private float _trackFade = 1f;

        // A factor on top of the volume settings, ridden by FadeMusic when a scene change wipes
        // the screen. One means the music is at whatever the player set it to.
        private float _musicFade = 1f;
        private float _musicFadeTarget = 1f;
        private float _musicFadeSpeed;

        private float _musicBaseVolume = 1f;
        private float _masterVolume = 1f;
        private float _musicVolume = 1f;
        private float _sfxVolume = 1f;
        private uint _nextPlayingId = 1;
        private bool _initialized;
        private bool _disposed;

        public UnityAudioService(
            UnityAudioCatalog catalog,
            [InjectOptional] IGameSettingsService gameSettings = null)
        {
            _catalog = catalog;
            _gameSettings = gameSettings;
        }

        public void Initialize()
        {
            EnsureInitialized();

            if (_catalog == null)
            {
                Debug.LogWarning(
                    $"[{nameof(UnityAudioService)}] No {nameof(UnityAudioCatalog)} is assigned " +
                    "to AudioInstaller. Audio playback will stay silent until a catalog is wired.");
            }

            if (_gameSettings != null)
            {
                ApplySettings(_gameSettings.Current);
                _gameSettings.Applied += ApplySettings;
            }
        }

        public uint Play(AudioSFXKey sfxKey, GameObject emitter = null)
        {
            if (!TryResolveSfx(sfxKey, out var clip, out var baseVolume, out var pitch))
                return 0;

            return StartSfx(AcquireSfxSource(emitter, null), clip, baseVolume, pitch);
        }

        public uint Play(AudioSFXKey sfxKey, Vector3 position)
        {
            if (!TryResolveSfx(sfxKey, out var clip, out var baseVolume, out var pitch))
                return 0;

            return StartSfx(AcquireSfxSource(null, position), clip, baseVolume, pitch);
        }

        /// <summary>
        /// Resolves a key's clip, volume and pitch, reporting a missing clip once, and makes sure the
        /// audio objects exist. False means nothing should play - the caller returns 0.
        /// </summary>
        private bool TryResolveSfx(AudioSFXKey sfxKey, out AudioClip clip, out float baseVolume, out float pitch)
        {
            clip = null;
            baseVolume = 0f;
            pitch = 1f;

            if (_disposed || sfxKey == AudioSFXKey.None)
                return false;

            if (_catalog == null || !_catalog.TryGetSfx(sfxKey, out clip, out baseVolume, out pitch))
            {
                // The game carries on silently for this key; the error just flags the gap so the
                // clip can be wired in later. Reported once per key so it never floods the console.
                if (_missingSfxReported.Add(sfxKey))
                    Debug.LogError(
                        $"[{nameof(UnityAudioService)}] No audio clip for SFX key '{sfxKey}'. " +
                        $"Add it to the {nameof(UnityAudioCatalog)}.");

                return false;
            }

            EnsureInitialized();
            return true;
        }

        private uint StartSfx(AudioSource source, AudioClip clip, float baseVolume, float pitch)
        {
            source.clip = clip;
            source.pitch = pitch;
            source.volume = CalculateSfxVolume(baseVolume, 1f);

            var playingId = NextPlayingId();
            _activeSfx.Add(playingId, new SfxPlayback
            {
                Source = source,
                BaseVolume = baseVolume,
            });

            source.Play();
            return playingId;
        }

        public void Stop(uint playingId, int fadeMs = 0)
        {
            if (playingId == 0 || !_activeSfx.TryGetValue(playingId, out var playback))
                return;

            if (fadeMs <= 0 || playback.Source == null)
            {
                ReleaseSfx(playingId);
                return;
            }

            playback.FadeDuration = fadeMs / 1000f;
            playback.FadeElapsed = 0f;
            playback.FadeStartFactor = playback.FadeFactor;
        }

        public bool IsMuffled { get; private set; }

        public void SetMuffled(bool muffled)
        {
            if (_disposed)
                return;

            EnsureInitialized();

            IsMuffled = muffled;

            // Only the target moves here; Tick sweeps the actual cutoff toward it, so the muffle
            // eases in and out rather than snapping the moment the menu opens or closes.
            _musicLowPassTarget = muffled ? MusicLowPassMuffled : MusicLowPassOpen;
        }

        public void FadeMusic(float target, float seconds)
        {
            if (_disposed)
                return;

            EnsureInitialized();

            _musicFadeTarget = Mathf.Clamp01(target);

            // Linear and timed rather than an exponential approach: a fade tied to a wipe has to
            // arrive when the wipe does, and an exponential one never quite arrives at all.
            _musicFadeSpeed = seconds > 0f ? 1f / seconds : 0f;

            if (_musicFadeSpeed <= 0f)
            {
                _musicFade = _musicFadeTarget;
                RefreshMusicVolume();
            }
        }

        /// <summary>
        /// Walks the fade factor to wherever <see cref="FadeMusic"/> last pointed it. Volume is
        /// only written while it is actually moving, so an untouched mix costs nothing.
        /// </summary>
        private void UpdateMusicFade()
        {
            if (Mathf.Approximately(_musicFade, _musicFadeTarget))
                return;

            _musicFade = _musicFadeSpeed > 0f
                ? Mathf.MoveTowards(_musicFade, _musicFadeTarget,
                    _musicFadeSpeed * Time.unscaledDeltaTime)
                : _musicFadeTarget;

            RefreshMusicVolume();
        }

        /// <summary>
        /// Rides the music up as a track starts and back down as it runs out, so the playlist reads
        /// as one piece giving way to the next rather than as a cut.
        ///
        /// Read off the playing position rather than run as a timer of its own. The position is the
        /// one thing that already knows where in the track we are, so there is no second clock to
        /// start, stop, or find out of step with a track that was skipped, restarted, or never
        /// started at all - and a fade that is simply a function of where we are cannot be left
        /// half-applied by any of those.
        ///
        /// Only ever for a playlist. A single track is looped by the source itself and its join is
        /// meant to be seamless; dipping it every time round would put a hole in the one piece of
        /// music written not to have one.
        /// </summary>
        private void UpdateTrackFade()
        {
            float target = 1f;

            if (_musicSource != null && _musicPlaylist != null && _musicPlaylist.Count > 1)
            {
                AudioClip clip = _musicSource.clip;

                if (clip == null || !_musicSource.isPlaying)
                {
                    // Between tracks, or waiting on one to open. Held down, so whatever comes next
                    // is always come up to rather than cutting in at full volume.
                    target = 0f;
                }
                else
                {
                    // A track shorter than its two fades would never reach full volume, so for one
                    // that short the fade gives way rather than the music.
                    float fade = Mathf.Min(MusicTrackFadeSeconds, clip.length * 0.25f);
                    float position = _musicSource.time;

                    // How far into the nearer end of the track we are, as none-to-all of a fade.
                    float progress = fade <= 0f
                        ? 1f
                        : Mathf.Clamp01(Mathf.Min(position, clip.length - position) / fade);

                    // An S-curve rather than a straight ramp. A linear one is heard leaving full
                    // volume and heard arriving at silence, because at both ends the change is
                    // largest against what is left; this eases out of the one and into the other.
                    target = Mathf.SmoothStep(0f, 1f, progress);
                }
            }

            // Written only while it is actually moving: through the body of a track both ends are
            // far away, the factor sits at one, and the mix is left alone.
            if (Mathf.Approximately(_trackFade, target))
                return;

            _trackFade = target;
            RefreshMusicVolume();
        }

        public void NextMusicTrack()
        {
            if (_disposed)
                return;

            EnsureInitialized();

            // The scene being entered brought its own music, so it is already a different piece
            // than the player was listening to; skipping on top of that would swallow the first
            // track of the new playlist every time.
            if (_musicStartedFresh)
            {
                _musicStartedFresh = false;
                return;
            }

            if (_musicPlaylist == null || _musicPlaylist.Count < 2)
                return;

            _musicTrack++;

            if (_musicTrack >= _musicOrder.Count)
                ShuffleMusicOrder();

            PlayCurrentTrack();
        }

        public void SetState(AudioStateKey stateKey)
        {
            if (_disposed)
                return;

            EnsureInitialized();

            if (stateKey == AudioStateKey.None)
            {
                StopMusic();
                return;
            }

            if (_catalog == null)
                return;

            // Said out loud rather than passed over. A state with nothing behind it in the catalog
            // leaves whatever was playing exactly as it was, which reads in game as "the music
            // simply does not start here" - and that is a hard thing to go looking for.
            //
            // Once per state, though. A scene the author has deliberately left without music of
            // its own would otherwise say so every time it is opened, and a warning that repeats
            // is a warning nobody reads.
            if (!_catalog.TryGetMusic(
                    stateKey, out var musicKey, out var clips, out var baseVolume, out var opening))
            {
                if (_missingMusicStatesReported.Add(stateKey))
                {
                    Debug.LogWarning(
                        $"[{nameof(UnityAudioService)}] The audio catalog has no music for state " +
                        $"'{stateKey}'. Whatever is playing carries on through it until that state " +
                        "is given a music key.");
                }

                return;
            }

            // Already on this state: the playlist keeps its place rather than starting over. Coming
            // back from the pause menu should not send the player back to track one. A track still
            // opening counts as playing here, or a state re-entered inside that window would deal
            // the playlist again and lose the place after all.
            //
            // The state and not the music key, so two states pointed at one key - a menu and the
            // credits sharing a set of tracks, each opening on a different one of them - are still
            // two arrivals, and each gets its own opening track.
            if (_currentMusicState == stateKey && (_musicSource.isPlaying || _musicStarting))
            {
                _musicBaseVolume = baseVolume;
                RefreshMusicVolume();
                return;
            }

            _musicSource.Stop();
            _currentMusicState = stateKey;
            _currentMusicKey = musicKey;
            _musicBaseVolume = baseVolume;
            _musicPlaylist = clips;
            _musicStartedFresh = true;
            ShuffleMusicOrder();

            // Only this first deal. Once the round has been played out the state's later shuffles
            // are free, so a player who stays put does not hear the same piece open every round.
            OpenPlaylistOn(stateKey, opening);

            RefreshMusicVolume();
            PlayCurrentTrack();
        }

        /// <summary>
        /// Brings the state's authored opening track to the front of the deal it has just been
        /// given, so a scene greets the player with the same piece every time they arrive.
        ///
        /// Swapped to the front rather than lifted out and re-inserted: what is behind it is still
        /// a fair shuffle either way, and the swap cannot disturb the deal's contents.
        ///
        /// A clip that is not one of the state's own tracks is refused rather than played. The
        /// field sets which of the listed tracks comes first; it is not a second way of putting a
        /// track into a playlist, and a clip that has drifted out of the list - renamed, replaced,
        /// moved to another key - is a mistake worth naming rather than a track worth inventing.
        /// </summary>
        private void OpenPlaylistOn(AudioStateKey stateKey, AudioClip opening)
        {
            if (opening == null || _musicPlaylist == null || _musicOrder.Count == 0)
                return;

            int clipIndex = _musicPlaylist.IndexOf(opening);
            if (clipIndex < 0)
            {
                if (_badOpeningTracksReported.Add(stateKey))
                {
                    Debug.LogWarning(
                        $"[{nameof(UnityAudioService)}] State '{stateKey}' is set to open on " +
                        $"'{opening.name}', which is not one of the tracks under its music key. " +
                        "The playlist will open wherever the shuffle puts it.");
                }

                return;
            }

            int position = _musicOrder.IndexOf(clipIndex);
            if (position <= 0)
                return;

            (_musicOrder[0], _musicOrder[position]) = (_musicOrder[position], _musicOrder[0]);
        }

        /// <summary>
        /// Deals the playlist into a fresh random order.
        ///
        /// A shuffled bag rather than a random pick per track: every track is played once before
        /// any of them is played twice, which is the difference between "random" and what a
        /// listener actually wants from random. Picking freely each time would let one track come
        /// up three times in an evening while another never did.
        ///
        /// The one seam a bag has is its edges - the last track of one deal can be dealt first in
        /// the next, and back to back it sounds like a bug rather than chance - so the new deal
        /// swaps its opening track away when it matches the one just finished.
        /// </summary>
        private void ShuffleMusicOrder()
        {
            _musicOrder.Clear();
            _musicTrack = 0;

            if (_musicPlaylist == null || _musicPlaylist.Count == 0)
                return;

            int lastPlayed = _lastMusicIndex;

            for (int i = 0; i < _musicPlaylist.Count; i++)
                _musicOrder.Add(i);

            // Fisher-Yates, so every ordering is equally likely and no track is ever dropped.
            for (int i = _musicOrder.Count - 1; i > 0; i--)
            {
                int swap = UnityEngine.Random.Range(0, i + 1);
                (_musicOrder[i], _musicOrder[swap]) = (_musicOrder[swap], _musicOrder[i]);
            }

            if (_musicOrder.Count > 1 && _musicOrder[0] == lastPlayed)
            {
                int swap = UnityEngine.Random.Range(1, _musicOrder.Count);
                (_musicOrder[0], _musicOrder[swap]) = (_musicOrder[swap], _musicOrder[0]);
            }
        }

        /// <summary>
        /// Puts the track the shuffled order is pointing at on the source and starts it.
        ///
        /// A playlist of one is looped by the source itself, which is what music here has always
        /// done and is the only way to get a seam-free repeat. Several tracks cannot loop that way -
        /// the source would repeat the one track forever - so they run once each and <see cref="Tick"/>
        /// moves on when the source falls silent.
        /// </summary>
        private void PlayCurrentTrack()
        {
            if (_musicSource == null || _musicPlaylist == null || _musicPlaylist.Count == 0)
                return;

            if (_musicOrder.Count != _musicPlaylist.Count)
                ShuffleMusicOrder();

            _musicTrack = Mathf.Clamp(_musicTrack, 0, _musicOrder.Count - 1);
            _lastMusicIndex = _musicOrder[_musicTrack];

            _musicSource.loop = _musicPlaylist.Count == 1;
            _musicSource.clip = _musicPlaylist[_lastMusicIndex];
            _musicSource.Play();

            // Asked for, not yet heard. Cleared the moment the source reports itself playing.
            _musicStarting = true;
        }

        /// <summary>
        /// Steps on when the current track ends, and deals the playlist again once the last track
        /// of this round has played - so the whole set is heard, in a different order each time
        /// round. A single looping track never falls silent, so it never reaches this.
        ///
        /// "Ended" is read as the source having fallen silent, and that reading is only safe once a
        /// track is known to have started. The music streams from disk and opens in the background,
        /// so for the first frames after Play the source is silent because it has not begun yet -
        /// indistinguishable, from here, from a track that has run out. Taken at face value the
        /// playlist would step on, and step on again, and be through every track it has in a
        /// handful of frames. So a track asked for is waited on until it is heard.
        /// </summary>
        private void AdvanceMusicPlaylist()
        {
            if (_musicSource == null)
                return;

            AudioClip clip = _musicSource.clip;
            if (clip == null)
                return;

            if (_musicStarting)
            {
                if (_musicSource.isPlaying)
                {
                    _musicStarting = false;
                }
                else if (clip.loadState != AudioDataLoadState.Failed)
                {
                    // Still opening. Nothing to decide until it is either playing or given up on.
                    return;
                }
                else
                {
                    // A track that cannot be read is stepped over rather than left holding the
                    // playlist silent for the rest of the session.
                    Debug.LogError(
                        $"[{nameof(UnityAudioService)}] Music track '{clip.name}' failed to load. " +
                        "Skipping to the next one.");

                    _musicStarting = false;
                }
            }

            // A single track is looped by the source itself and never falls silent, so there is
            // never anything to step on to. Asked after the wait above so the flag is still
            // cleared for it - left set, it would tell SetState a track was mid-open forever.
            if (_musicPlaylist == null || _musicPlaylist.Count < 2)
                return;

            if (_musicSource.isPlaying)
                return;

            // Whatever the last state change started has now played itself out, so it is no longer
            // the track a scene change is asked not to skip past.
            _musicStartedFresh = false;

            _musicTrack++;

            if (_musicTrack >= _musicOrder.Count)
                ShuffleMusicOrder();

            PlayCurrentTrack();
        }

        public void Tick()
        {
            if (_disposed)
                return;

            UpdateMusicLowPass();
            UpdateMusicFade();
            AdvanceMusicPlaylist();

            // After the step, so a track started this frame is already being come up to rather
            // than spending its first frame at full volume.
            UpdateTrackFade();

            if (_activeSfx.Count == 0)
                return;

            _finishedSfx.Clear();

            foreach (var pair in _activeSfx)
            {
                var playback = pair.Value;
                if (playback.Source == null)
                {
                    _finishedSfx.Add(pair.Key);
                    continue;
                }

                if (playback.FadeDuration > 0f)
                {
                    playback.FadeElapsed += Time.unscaledDeltaTime;
                    var progress = Mathf.Clamp01(playback.FadeElapsed / playback.FadeDuration);
                    playback.FadeFactor = Mathf.Lerp(playback.FadeStartFactor, 0f, progress);
                    playback.Source.volume = CalculateSfxVolume(playback.BaseVolume, playback.FadeFactor);

                    if (progress >= 1f)
                    {
                        _finishedSfx.Add(pair.Key);
                        continue;
                    }
                }

                if (!playback.Source.isPlaying)
                    _finishedSfx.Add(pair.Key);
            }

            for (var index = 0; index < _finishedSfx.Count; index++)
                ReleaseSfx(_finishedSfx[index]);
        }

        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;

            if (_gameSettings != null)
                _gameSettings.Applied -= ApplySettings;

            foreach (var playback in _activeSfx.Values)
            {
                if (playback.Source != null)
                    Object.Destroy(playback.Source.gameObject);
            }

            _activeSfx.Clear();
            _sfxPool.Clear();
            _finishedSfx.Clear();

            if (_root != null)
                Object.Destroy(_root);

            _root = null;
            _musicSource = null;
            _musicLowPass = null;
        }

        private void EnsureInitialized()
        {
            if (_initialized || _disposed)
                return;

            _initialized = true;
            _root = new GameObject(RootName);
            Object.DontDestroyOnLoad(_root);

            var musicObject = new GameObject(MusicSourceName);
            musicObject.transform.SetParent(_root.transform, false);
            _musicSource = musicObject.AddComponent<AudioSource>();
            ConfigureCommonSource(_musicSource);
            _musicSource.loop = true;
            _musicSource.spatialBlend = 0f;

            // Sits idle above hearing so it colours nothing until the pause menu sweeps it down.
            _musicLowPass = musicObject.AddComponent<AudioLowPassFilter>();
            _musicLowPass.cutoffFrequency = MusicLowPassOpen;
            _musicLowPass.lowpassResonanceQ = 1f;
            _musicLowPassTarget = MusicLowPassOpen;
        }

        /// <summary>
        /// Hands out a pooled SFX source configured for one of three modes: 2D (no emitter, no
        /// position), 3D tracking a scene object (<paramref name="emitter"/>), or 3D at a fixed
        /// world point (<paramref name="position"/>). The positional mode parents to the audio root
        /// rather than to a scene object, so the source is never destroyed with a transient like a
        /// thrown card and always makes it back to the pool.
        /// </summary>
        private AudioSource AcquireSfxSource(GameObject emitter, Vector3? position)
        {
            AudioSource source = null;
            while (_sfxPool.Count > 0 && source == null)
                source = _sfxPool.Pop();

            if (source == null)
            {
                var sourceObject = new GameObject(SfxSourceName);
                source = sourceObject.AddComponent<AudioSource>();
            }

            source.gameObject.SetActive(true);
            source.transform.SetParent(emitter != null ? emitter.transform : _root.transform, false);

            // Reset the local offset a pooled source may carry, then place it: an emitter or the root
            // sits it at their origin, a bare position moves it out to that world point.
            source.transform.localPosition = Vector3.zero;
            if (position.HasValue)
                source.transform.position = position.Value;

            ConfigureCommonSource(source);
            source.loop = false;
            source.spatialBlend = emitter != null || position.HasValue ? 1f : 0f;
            source.dopplerLevel = 0f;
            source.rolloffMode = AudioRolloffMode.Logarithmic;
            source.minDistance = DefaultMinDistance;
            source.maxDistance = DefaultMaxDistance;
            return source;
        }

        private void ReleaseSfx(uint playingId)
        {
            if (!_activeSfx.TryGetValue(playingId, out var playback))
                return;

            _activeSfx.Remove(playingId);
            var source = playback.Source;
            if (source == null)
                return;

            source.Stop();
            source.clip = null;
            source.transform.SetParent(_root.transform, false);
            source.gameObject.SetActive(false);
            _sfxPool.Push(source);
        }

        private void StopMusic()
        {
            if (_musicSource != null)
            {
                _musicSource.Stop();
                _musicSource.clip = null;
            }

            _currentMusicKey = AudioMusicKey.None;
            _currentMusicState = AudioStateKey.None;
            _musicBaseVolume = 1f;
            _musicStarting = false;
            _musicPlaylist = null;
            _musicOrder.Clear();
            _musicTrack = 0;

            // Deliberately kept: coming back to the same music later should not open on the track
            // it was last stopped on.
        }

        private void RefreshAllVolumes()
        {
            RefreshMusicVolume();
            RefreshSfxVolumes();
        }

        private void RefreshMusicVolume()
        {
            if (_musicSource != null)
                _musicSource.volume = Mathf.Clamp01(
                    _musicBaseVolume * _musicVolume * _masterVolume * _musicFade * _trackFade);
        }

        private void RefreshSfxVolumes()
        {
            foreach (var playback in _activeSfx.Values)
            {
                if (playback.Source != null)
                    playback.Source.volume = CalculateSfxVolume(playback.BaseVolume, playback.FadeFactor);
            }
        }

        private float CalculateSfxVolume(float baseVolume, float fadeFactor)
        {
            return Mathf.Clamp01(baseVolume * _sfxVolume * _masterVolume * fadeFactor);
        }

        private void UpdateMusicLowPass()
        {
            if (_musicLowPass == null)
                return;

            float current = _musicLowPass.cutoffFrequency;
            if (Mathf.Approximately(current, _musicLowPassTarget))
                return;

            float step = 1f - Mathf.Exp(-MusicLowPassSmoothing * Time.unscaledDeltaTime);
            float next = Mathf.Lerp(current, _musicLowPassTarget, step);

            // Snap the last sliver so the cutoff actually lands on the target and Tick can leave it
            // alone rather than chasing it forever a fraction of a hertz short.
            if (Mathf.Abs(next - _musicLowPassTarget) < 1f)
                next = _musicLowPassTarget;

            _musicLowPass.cutoffFrequency = next;
        }

        private void ApplySettings(GameSettingsData settings)
        {
            _masterVolume = Mathf.Clamp01(settings.MasterVolume);
            _musicVolume = Mathf.Clamp01(settings.MusicVolume);
            _sfxVolume = Mathf.Clamp01(settings.SfxVolume);
            RefreshAllVolumes();
        }

        private uint NextPlayingId()
        {
            uint playingId;
            do
            {
                playingId = _nextPlayingId++;
                if (_nextPlayingId == 0)
                    _nextPlayingId = 1;
            }
            while (playingId == 0 || _activeSfx.ContainsKey(playingId));

            return playingId;
        }

        private static void ConfigureCommonSource(AudioSource source)
        {
            source.playOnAwake = false;
            source.mute = false;
            source.bypassEffects = false;
            source.bypassListenerEffects = false;
            source.bypassReverbZones = false;
            source.pitch = 1f;
            source.panStereo = 0f;
            source.priority = 128;
        }
    }
}
