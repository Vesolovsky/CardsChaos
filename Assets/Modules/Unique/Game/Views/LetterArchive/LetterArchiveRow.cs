using System;
using UnityEngine;
using UnityEngine.Serialization;
using Vesolovsky.Core.UISystem.UIComponents;

namespace Vesolovsky.Game.Views
{
    /// <summary>
    /// One shelf in the archive. Read, it names who wrote the letter and what the letter is called,
    /// and can be pressed to read it again; unread, it is the same shelf standing empty - the player
    /// can see that something belongs there and that they have not found it.
    ///
    /// The row holds no opinion about what happens when it is pressed; it reports the press with its
    /// own index and the view decides. The words for an empty shelf are handed in rather than
    /// authored here, so all fourteen rows say it the same way and there is one string to translate.
    ///
    /// <code>
    /// Row                (VButton, CanvasGroup, LetterArchiveRow)
    ///   Background       (Image)
    ///   Signature        (VText)
    ///   Title            (VText)
    ///   LockedMark       (Image - shown only while the letter is unread)
    /// </code>
    /// </summary>
    [AddComponentMenu("CardsChaos/Letters/Letter Archive Row")]
    public class LetterArchiveRow : MonoBehaviour
    {
        [Tooltip("The press. Switched off while the letter is unread - there is nothing to open.")]
        [SerializeField] private VButton button;

        [Tooltip("Who signed the letter, on one line.")]
        [SerializeField] private VText signatureLabel;

        [Tooltip("What the letter is called.")]
        [FormerlySerializedAs("snippetLabel")]
        [SerializeField] private VText titleLabel;

        [Tooltip("Optional. Shown only while the letter has not been read - a seal, a question " +
                 "mark, whatever reads as 'still out there'.")]
        [SerializeField] private GameObject lockedMark;

        [Tooltip("Optional. Fades the whole row back while the letter is unread.")]
        [SerializeField] private CanvasGroup group;

        [SerializeField] private float readAlpha = 1f;
        [SerializeField] private float unreadAlpha = 0.45f;

        [NonSerialized] private int _index = -1;

        [NonSerialized] private bool _bound;

        /// <summary>Raised with this row's index when the player presses it.</summary>
        public event Action<int> Clicked;

        /// <summary>Whether this row stands for a letter that can be opened.</summary>
        public bool IsRead { get; private set; }

        /// <summary>The row's own button, so the view can hand the pad its first selection.</summary>
        public VButton Button => button;

        /// <summary>
        /// Writes the row. Called once when the archive opens; the list does not change while it is
        /// up, because reading a letter from here cannot make a letter appear.
        /// </summary>
        public void Apply(int index, LetterArchiveEntry entry, string unreadText)
        {
            _index = index;
            IsRead = entry != null && entry.IsRead;

            signatureLabel?.SetText(IsRead ? entry.Signature : unreadText);
            titleLabel?.SetText(IsRead ? entry.Title : string.Empty);

            if (lockedMark != null)
                lockedMark.SetActive(!IsRead);

            if (group != null)
                group.alpha = IsRead ? readAlpha : unreadAlpha;

            if (button == null)
                return;

            button.interactable = IsRead;

            // Bound once and left bound: the click forwards an index that is written before this,
            // so rebinding on every write would only churn the listener list.
            if (_bound)
                return;

            button.Bind(Raise);
            _bound = true;
        }

        /// <summary>
        /// Makes the row an invisible gap that still holds its place in the grid: a shelf read down
        /// its columns can have a cell with no letter in the middle of the layout (the end of a short
        /// last column), and switching that row off would let the grid close the gap and pull every
        /// later row out of place. Without a canvas group to fade, the row is switched off instead.
        /// </summary>
        public void ApplyBlank()
        {
            _index = -1;
            IsRead = false;

            if (button != null)
                button.interactable = false;

            if (group == null)
            {
                gameObject.SetActive(false);
                return;
            }

            group.alpha = 0f;
            group.interactable = false;
            group.blocksRaycasts = false;
        }

        private void Raise() => Clicked?.Invoke(_index);

        private void OnDestroy()
        {
            if (_bound && button != null)
                button.Unbind();

            _bound = false;
        }
    }
}
