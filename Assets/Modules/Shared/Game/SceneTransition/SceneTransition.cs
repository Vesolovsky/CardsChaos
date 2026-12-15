using Cysharp.Threading.Tasks;
using PrimeTween;
using System.Collections.Generic;
using TMPro;
using TransitionsPlus;
using UnityEngine;
using UnityEngine.Serialization;
using Vesolovsky.Core.Audio;
using Vesolovsky.Core.Utils.Extensions;
using Zenject;

namespace Vesolovsky.Game
{
    public interface ISceneTransition
    {
        public UniTask FadeIn();
        public UniTask FadeOut();
    }

    /// <summary>
    /// The wipe that covers a scene change. It lives on the project context, so one instance
    /// carries the player from whichever scene they are leaving into whichever one is coming.
    ///
    /// A change is two halves of the same effect run in opposite directions: <see cref="FadeIn"/>
    /// closes the wipe over the outgoing scene, the load happens behind it, and
    /// <see cref="FadeOut"/> opens it back up onto the incoming one. Each half picks its own shape,
    /// so the screen can be swallowed by one thing and revealed by another rather than the second
    /// half always being the first one rewound.
    ///
    /// Everything about it is decoration, and decoration is never allowed to be the reason a
    /// player cannot get into the game: a shape that has gone missing from the project, or an
    /// animator that was never wired, makes the change plain rather than making it fail.
    /// </summary>
    //TODO: Add to the core
    public class SceneTransition : MonoBehaviour, ISceneTransition
    {
        [SerializeField] private TransitionAnimator transitionAnimator;

        [Tooltip("Shapes the wipe can close with, over the scene being left. One is picked at " +
                 "random per transition. Entries left empty - or pointing at an asset that is no " +
                 "longer in the project - are skipped.")]
        [FormerlySerializedAs("transitionShapes")]
        [SerializeField] private List<Sprite> closingShapes;

        [Tooltip("Shapes the wipe can open with, onto the scene being entered. Picked the same " +
                 "way. Leave this empty to keep the old behaviour: the opening reuses whatever " +
                 "shape the closing half picked, so the change reads as one movement played " +
                 "forwards and then backwards.")]
        [SerializeField] private List<Sprite> openingShapes;

        [SerializeField] private float fadeDuration = 1.0f;

        [Tooltip("Whether the music rides the wipe: down to silence as the screen closes over the " +
                 "old scene, back up as it opens onto the new one. Off leaves the music alone " +
                 "across the change.")]
        [SerializeField] private bool fadeMusic = true;

        [Tooltip("How much of the wipe the music fade takes. 1 matches it exactly; below that the " +
                 "music is gone before the screen is, which usually reads better - the ear " +
                 "notices the silence arriving early far less than it notices music cut off.")]
        [Range(0.1f, 1f)]
        [SerializeField] private float musicFadeShare = 0.8f;

        [Tooltip("Whether the new scene opens on the next track rather than carrying on with the " +
                 "one that was playing. On, a scene change is heard as well as seen. Off, the " +
                 "music simply dips and comes back where it left off.")]
        [SerializeField] private bool changeTrackOnSceneChange = true;

        [Header("Loading label")]
        [Tooltip("Text the \"Loading...\" line in the bottom-right corner is built from - the " +
                 "shared VText prefab, so it gets the localized font. Shown while the wipe has the " +
                 "screen covered. Left empty, scene changes go without the line.")]
        [SerializeField] private TMP_Text loadingLabelPrefab;

        [Tooltip("Seconds the screen has to stay covered before the line shows, so a quick load " +
                 "never flashes it.")]
        [SerializeField, Min(0f)] private float loadingLabelDelay = 0.3f;

        [SerializeField, Min(0.01f)] private float loadingLabelFade = 0.25f;

        [Tooltip("Seconds between one dot and the next.")]
        [SerializeField, Min(0.05f)] private float loadingLabelDotSeconds = 0.4f;

        [Tooltip("Font size in 1920x1080 reference pixels.")]
        [SerializeField, Min(26f)] private float loadingLabelFontSize = 34f;

        [SerializeField] private Color loadingLabelColor = new Color(0.97f, 0.92f, 0.82f, 0.9f);

        [Tooltip("Distance from the right and bottom edges, in reference pixels.")]
        [SerializeField] private Vector2 loadingLabelMargin = new Vector2(64f, 48f);

        // Optional: the transition is decoration and must work in a context with no audio at all.
        private IAudioService _audioService;

        private SceneLoadingLabel _loadingLabel;
        private bool _loadingLabelBuilt;

        [Inject]
        private void Inject([InjectOptional] IAudioService audioService)
        {
            _audioService = audioService;
        }

        // Reused rather than allocated per transition, and it is also what keeps a list with one
        // good shape among several broken ones from ever picking a broken one.
        private readonly List<Sprite> _usableShapes = new List<Sprite>();

        private bool _warnedAboutShapes;

        public async UniTask FadeIn()
        {
            // Started with the wipe rather than before it, so the music leaves at the same moment
            // the picture does. It keeps playing underneath at zero - the scene being entered may
            // well be on the same playlist, and taking it away outright would restart the track it
            // was halfway through.
            FadeMusicTo(0f);

            Sprite shape = PickShape(closingShapes);

            if (shape != null)
                ApplyShape(shape);
            else
                WarnAboutShapes();

            if (transitionAnimator == null)
            {
                WarnAboutAnimator();
                ShowLoadingLabel();
                return;
            }

            await Tween.Custom(
                startValue: 0,
                endValue: 1,
                duration: fadeDuration,
                onValueChange: v =>
                {
                    transitionAnimator.SetProgress(v);
                }
            );

            // Only once the wipe is closed: over a half-covered scene the line would just be noise.
            ShowLoadingLabel();
        }

        public async UniTask FadeOut()
        {
            // First thing, before anything here can return early: whatever happens to the wipe,
            // the line must never be left standing over the scene that has just opened.
            HideLoadingLabel();

            // A new scene opens on a new piece of music. The old track has already been faded to
            // silence by the closing half and is still sitting there at zero, so this steps the
            // playlist on first and then brings the next one up under the opening wipe.
            //
            // A scene that brought music of its own is left alone - see NextMusicTrack.
            NextMusicTrack();
            FadeMusicTo(1f);

            // No opening shape is a real setup rather than a mistake - it means "come back the way
            // you went in" - so unlike the closing half this says nothing when the list is empty.
            Sprite shape = PickShape(openingShapes);

            if (shape != null)
                ApplyShape(shape);

            if (transitionAnimator == null)
            {
                WarnAboutAnimator();
                return;
            }

            await Tween.Custom(
                startValue: 1,
                endValue: 0,
                duration: fadeDuration,
                onValueChange: v =>
                {
                    transitionAnimator.SetProgress(v);
                }
            );
        }

        private void ShowLoadingLabel()
        {
            // The label is decoration like the rest of this: a failure to build it must never be
            // what stops a scene change, so it is reported and the change carries on without it.
            try
            {
                if (!_loadingLabelBuilt)
                {
                    _loadingLabelBuilt = true;

                    // One above the wipe's own canvas, so the line sits on top of the black.
                    int sortingOrder = (transitionAnimator != null ? transitionAnimator.sortingOrder : 100) + 1;

                    _loadingLabel = SceneLoadingLabel.Create(transform, loadingLabelPrefab, sortingOrder,
                        loadingLabelFontSize, loadingLabelColor, loadingLabelMargin, loadingLabelDelay,
                        loadingLabelFade, loadingLabelDotSeconds);
                }

                if (_loadingLabel != null)
                    _loadingLabel.Show();
            }
            catch (System.Exception exception)
            {
                Debug.LogException(exception, this);
            }
        }

        private void HideLoadingLabel()
        {
            if (_loadingLabel != null)
                _loadingLabel.Hide();
        }

        private void FadeMusicTo(float target)
        {
            if (!fadeMusic || _audioService == null)
                return;

            _audioService.FadeMusic(target, fadeDuration * musicFadeShare);
        }

        private void NextMusicTrack()
        {
            if (!fadeMusic || !changeTrackOnSceneChange || _audioService == null)
                return;

            _audioService.NextMusicTrack();
        }

        /// <summary>
        /// Gives the wipe its shape for the half about to play. The profile is the animator's own,
        /// so this holds until the next half sets it again.
        /// </summary>
        private void ApplyShape(Sprite shape)
        {
            if (transitionAnimator == null)
                return;

            TransitionProfile profile = transitionAnimator.profile;
            if (profile == null)
                return;

            profile.shapeTexture = shape.texture;
            transitionAnimator.SetProfile(profile);
        }

        /// <summary>
        /// One usable shape out of a list, or null when the list offers none. Null is answered by
        /// simply not changing the shape, which is a plainer transition rather than no transition.
        /// </summary>
        private Sprite PickShape(List<Sprite> shapes)
        {
            _usableShapes.Clear();

            if (shapes != null)
            {
                foreach (Sprite shape in shapes)
                {
                    // A reference to an asset that has been deleted from the project reads as null
                    // here and only throws once something dereferences it - which is exactly what
                    // reading .texture off it used to do, taking the whole scene change down with
                    // it. Filtering first is what makes a dead entry merely a missing shape.
                    if (shape != null)
                        _usableShapes.Add(shape);
                }
            }

            return _usableShapes.Count > 0 ? _usableShapes.GetRandomElement() : null;
        }

        private void WarnAboutShapes()
        {
            if (_warnedAboutShapes)
                return;

            _warnedAboutShapes = true;

            Debug.LogWarning(
                $"[{nameof(SceneTransition)}] No usable shape in '{nameof(closingShapes)}' - " +
                "every entry is empty or points at an asset that is no longer in the project. " +
                "Scene changes still work; they just wipe with whatever shape the transition " +
                "profile already carries. Assign a sprite on the ProjectContext prefab to fix it.",
                this);
        }

        private void WarnAboutAnimator()
        {
            Debug.LogWarning(
                $"[{nameof(SceneTransition)}] No {nameof(TransitionAnimator)} assigned, so scene " +
                "changes happen with no wipe over them.", this);
        }
    }
}
