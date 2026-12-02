using Vesolovsky.Core.Localization;
using Vesolovsky.Game.Localization;
using System;
using PrimeTween;
using RoboRyanTron.SearchableEnum;
using UnityEngine;
using Vesolovsky.Core.UISystem.UIComponents;

namespace Vesolovsky.Game.Views.Album
{
    /// <summary>
    /// The line that drops into the album's top panel to say a skill point has just been earned,
    /// breathes for a moment, and lifts back out the way it came.
    ///
    /// It knows nothing about where points come from or how many the player has - it is handed a
    /// number and says it. Everything it needs to get back to rest is read off the prefab at Awake,
    /// so where the line sits and how large it is stay authored in the Inspector: the animation
    /// only ever borrows it from there and puts it back.
    ///
    /// It lives hidden. There is no "shown" state to leave it in - the whole thing is one sequence
    /// from invisible to invisible - so nothing has to remember to clear it afterwards.
    /// </summary>
    [AddComponentMenu("CardsChaos/Album/Skill Point Label")]
    public class AlbumSkillPointLabel : MonoBehaviour
    {
        [Tooltip("The words themselves. Left empty it takes the VText on this object.")]
        [SerializeField] private VText label;

        [Header("Wording")]
        [Tooltip("What one point reads as. {0} is the number.")]
        [SerializeField] private string singularFormat = "+{0} Skill point!";

        [Tooltip("What several read as - a card that finishes a set pays for the page and the set " +
                 "together. {0} is the number.")]
        [SerializeField] private string pluralFormat = "+{0} Skill points!";

        [Header("Entrance")]
        [Tooltip("How far above its resting place the line starts, in UI units. The drop and the " +
                 "lift out share it, so it leaves exactly the way it arrived.")]
        [SerializeField] private float travelDistance = 40f;

        [Tooltip("Seconds for the drop, which is also the fade in - the two are one movement. " +
                 "Quick: this is a small piece of good news, not an announcement.")]
        [SerializeField] private float dropDuration = 0.22f;

        [SerializeField, SearchableEnum] private Ease dropEase = Ease.OutCubic;

        [Header("Hold")]
        [Tooltip("How far the line swells at the top of a breath. Small - it is already being " +
                 "read, and this is only to keep the eye on it.")]
        [SerializeField, Min(1f)] private float pulseScale = 1.07f;

        [Tooltip("Seconds for one half of a breath, out or back.")]
        [SerializeField, Min(0f)] private float pulseDuration = 0.32f;

        [Tooltip("How many full breaths the line takes before it leaves. Together with the " +
                 "duration above this is the whole time it stays up.")]
        [SerializeField, Min(1)] private int pulseCount = 2;

        [SerializeField, SearchableEnum] private Ease pulseEase = Ease.InOutSine;

        [Header("Exit")]
        [Tooltip("Seconds for the lift out, which is also the fade out. A little slower than the " +
                 "drop, so the line arrives sharply and leaves quietly.")]
        [SerializeField] private float riseDuration = 0.3f;

        [SerializeField, SearchableEnum] private Ease riseEase = Ease.InCubic;

        // Where the line sits and how large it is when it is being read - captured from the prefab
        // before anything animates, so the authored pose is the target rather than an assumed one.
        // NonSerialized because Unity keeps private fields across an edit-to-play domain reload,
        // and a pose captured in play mode has no business surviving into the next one.
        [NonSerialized] private Vector2 _restPosition;
        [NonSerialized] private Vector3 _restScale = Vector3.one;

        private Sequence _sequence;

        private RectTransform Rect => label != null ? label.rectTransform : null;

        /// <summary>
        /// Says that <paramref name="points"/> skill points have just been earned, from the top of
        /// the animation however far through a previous one it is. Interrupting rather than queuing
        /// is deliberate: two announcements in a row are two things the player just did, and the
        /// newer number is the one that is true.
        /// </summary>
        public void Announce(int points)
        {
            if (points <= 0 || label == null)
                return;

            // Nothing to show while the panel this sits in is switched off - the album shut, or the
            // closing spread up in place of the normal layout. Skipped rather than played unseen.
            if (!isActiveAndEnabled)
                return;

            Stop();

            label.SetText(LocalizedText.Format(points == 1 ? singularFormat : pluralFormat, points));

            RectTransform rect = Rect;
            Vector2 startPosition = _restPosition + new Vector2(0f, travelDistance);

            rect.anchoredPosition = startPosition;
            rect.localScale = _restScale;

            // Start and end values are both stated rather than taken from where the line happens to
            // be, so an announcement that cuts one short still plays in full from the top.
            _sequence = Sequence.Create(
                    Tween.UIAnchoredPosition(rect, startPosition, _restPosition, dropDuration, dropEase))
                .Group(Tween.Alpha(label, 0f, 1f, dropDuration, dropEase))
                .Chain(Tween.Scale(rect, _restScale, _restScale * pulseScale, pulseDuration,
                    pulseEase, cycles: pulseCount * 2, cycleMode: CycleMode.Yoyo))
                .Chain(Tween.UIAnchoredPosition(rect, _restPosition, startPosition, riseDuration, riseEase))
                .Group(Tween.Alpha(label, 1f, 0f, riseDuration, riseEase))
                .ChainCallback(this, self => self.SnapToRest());
        }

        private void Awake()
        {
            if (label == null)
                label = GetComponent<VText>();

            if (label == null)
            {
                Debug.LogError($"[{nameof(AlbumSkillPointLabel)}] No {nameof(VText)} to write to.", this);
                return;
            }

            _restPosition = label.rectTransform.anchoredPosition;
            _restScale = label.rectTransform.localScale;

            SnapToRest();
        }

        // Whatever switched the panel off is not going to switch it back on mid-breath, so the
        // sequence is dropped rather than left running against a line nobody can see.
        private void OnDisable()
        {
            Stop();
            SnapToRest();
        }

        private void OnDestroy() => Stop();

        private void Stop()
        {
            if (_sequence.isAlive)
                _sequence.Stop();
        }

        /// <summary>Back to invisible, in place and at size - the state the line spends its life in.</summary>
        private void SnapToRest()
        {
            if (label == null)
                return;

            RectTransform rect = label.rectTransform;
            rect.anchoredPosition = _restPosition;
            rect.localScale = _restScale;

            Color color = label.color;
            color.a = 0f;
            label.color = color;
        }
    }
}
