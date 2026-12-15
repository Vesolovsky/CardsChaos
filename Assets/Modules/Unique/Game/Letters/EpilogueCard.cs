using PrimeTween;
using UnityEngine;
using UnityEngine.Events;

namespace Vesolovsky.Game.Letters
{
    /// <summary>
    /// Marks the one-card endgame set's card in the scene. The card is an ordinary <see cref="Card"/>
    /// authored active but out of reach behind the unenterable door, so the world save persists it
    /// like any card; this component carries the one-time "slide it into reach" cue.
    ///
    /// <see cref="LetterAppearanceService"/> calls <see cref="Release"/> once every counted card has
    /// been filed. Release slides the card by <see cref="slideOffset"/> - set that to the world-space
    /// move that carries it out from under the door into reach. Guarded so it fires at most once, and
    /// never re-slides on a reload where the card is already out. Hook extras (a sound, say) to
    /// <c>onRelease</c> if you want them.
    /// </summary>
    [AddComponentMenu("CardsChaos/Epilogue Card")]
    public class EpilogueCard : MonoBehaviour
    {
        [Tooltip("World-space move that carries the card from behind the door into reach. Set it to " +
                 "the direction and distance the card should slide out.")]
        [SerializeField] private Vector3 slideOffset = new Vector3(0f, 0f, 0.4f);

        [Tooltip("How long the slide takes, in seconds. 0 snaps it into place.")]
        [SerializeField] private float slideDuration = 1f;

        [SerializeField] private Ease slideEase = Ease.OutQuint;

        [Tooltip("Optional extras to fire alongside the slide - a sound, a particle burst.")]
        [SerializeField] private UnityEvent onRelease;

        private bool _released;

        // Where the scene authored the card - out of reach, waiting to be released. Noted before
        // the world save can move it, so a load can tell a card still waiting there from one that
        // has been out in the room.
        private Vector3 _authoredPosition;
        private Quaternion _authoredRotation;
        private bool _authoredPositionKnown;

        public bool IsReleased => _released;

        private void Awake()
        {
            _authoredPosition = transform.position;
            _authoredRotation = transform.rotation;
            _authoredPositionKnown = true;
        }

        /// <summary>Slides the card into reach. Safe to call more than once - only the first takes.</summary>
        public void Release()
        {
            if (_released)
                return;

            _released = true;

            // A card still waiting is always where the scene put it: nothing can reach it to move
            // it. But a save written while the scene had it somewhere else - an older build -
            // restores it to that old spot, and sliding out from there could leave it under the
            // floor. So the slide always starts from where this scene puts it.
            if (_authoredPositionKnown)
                transform.SetPositionAndRotation(_authoredPosition, _authoredRotation);

            if (slideOffset != Vector3.zero)
            {
                Vector3 target = transform.position + slideOffset;

                if (slideDuration > 0f)
                    Tween.Position(transform, target, slideDuration, slideEase);
                else
                    transform.position = target;
            }

            onRelease?.Invoke();
        }

        /// <summary>
        /// Marks the card already released without sliding it - used on load when the save says it
        /// was released in a past session, so the world save's restored pose stands as-is.
        ///
        /// Unless the card never made it out into the room: still exactly where the scene authored
        /// it, out of reach - the save was written before this card was placed in the scene (a level
        /// finished while it had no endgame card yet), so the world save has no pose of its own to
        /// restore - or caught part way along its slide by a save written in the moment it was
        /// moving, possibly still behind the door. Either way it is put straight where its release
        /// leaves it, without the slide, or the save would say "released" about a card nobody can
        /// reach.
        /// </summary>
        public void MarkReleasedSilently()
        {
            if (_released)
                return;

            _released = true;

            if (_authoredPositionKnown && slideOffset != Vector3.zero && IsOnItsWayOut())
                transform.SetPositionAndRotation(_authoredPosition + slideOffset, _authoredRotation);
        }

        // True while the card lies on the straight path from its authored spot to where the slide
        // ends, turned the way the scene authored it. A card that has been out in the room - picked
        // up, filed or dropped - can't end up like that: it would have to land within a millimetre
        // of that line and at the authored angle.
        private bool IsOnItsWayOut()
        {
            Vector3 travelled = transform.position - _authoredPosition;
            float along = Vector3.Dot(travelled, slideOffset) / slideOffset.sqrMagnitude;

            if (along < -SlideTolerance || along > 1f + SlideTolerance)
                return false;

            Vector3 offPath = travelled - slideOffset * Mathf.Clamp01(along);
            return offPath.sqrMagnitude < StillAuthoredSqr
                   && Quaternion.Angle(transform.rotation, _authoredRotation) < AuthoredAngleDegrees;
        }

        // Within a millimetre of the authored spot or slide path counts as never having left it.
        private const float StillAuthoredSqr = 0.001f * 0.001f;

        // How far, as a share of the slide, past either end of the path still counts as on it.
        private const float SlideTolerance = 0.01f;

        // A save stores the rotation as floats; anything this close is the authored rotation.
        private const float AuthoredAngleDegrees = 0.5f;
    }
}
