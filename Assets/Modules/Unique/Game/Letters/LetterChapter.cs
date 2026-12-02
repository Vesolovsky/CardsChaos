using System.Collections.Generic;
using UnityEngine;

namespace Vesolovsky.Game.Letters
{
    /// <summary>
    /// One stretch of time in the story: a group of letters that turn up in the room together, once
    /// the level has moved far enough on - "a week went by, and new letters appeared".
    ///
    /// Put it on an empty parent and put the group's letters under it, anywhere in the room: the
    /// group is simply every <see cref="Letter"/> below this object, so moving a letter to another
    /// stretch of time is moving it under another parent. Name the parent after its time, so the
    /// hierarchy reads as the story's calendar.
    ///
    /// The letters are placed switched ON, where they should lie - <see cref="LetterChapters"/>
    /// hides every chaptered letter as the level starts and brings each group back when it is due.
    /// A group with no caption arrives quietly; one with a caption darkens the screen and says how
    /// much time has passed while its letters appear.
    /// </summary>
    [AddComponentMenu("CardsChaos/Letter Chapter")]
    public class LetterChapter : MonoBehaviour
    {
        [Range(0f, 1f)]
        [Tooltip("How far into the level these letters appear: the share of the level's cards " +
                 "correctly filed (the best ever reached). 0 = from the start, 1 = every card filed, " +
                 "the same moment the level's final card is released.")]
        [SerializeField] private float progress;

        [Tooltip("Letters that must have been read before this group appears, on top of the " +
                 "progress above. Empty for none.")]
        [SerializeField] private List<LetterId> afterReading = new List<LetterId>();

        [Tooltip("The large line of the time skip, in English (translated through the string " +
                 "table), e.g. \"A week went by…\". Empty: no time line.")]
        [SerializeField] private string timeCaption;

        [Tooltip("The smaller line under it, in English, e.g. \"New letters have turned up in the " +
                 "apartment.\" With both lines empty the group appears with no message at all.")]
        [SerializeField] private string caption;

        public float Progress => progress;

        public IReadOnlyList<LetterId> AfterReading => afterReading;

        public string TimeCaption => timeCaption;

        public string Caption => caption;

        /// <summary>Whether arriving says anything on screen.</summary>
        public bool Announces => !string.IsNullOrEmpty(timeCaption) || !string.IsNullOrEmpty(caption);

        /// <summary>Every letter in this group - inactive ones included, as hidden ones are.</summary>
        public Letter[] Letters => GetComponentsInChildren<Letter>(includeInactive: true);
    }
}
