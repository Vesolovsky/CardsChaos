using System;
using UnityEngine;
using UnityEngine.EventSystems;

namespace Vesolovsky.Game.Views.Album
{
    /// <summary>
    /// Lets the mouse pick a category row up: hands the press and the release on that row to the
    /// album's <see cref="AlbumCategoryReorder"/>, which decides whether it was a click or a hold.
    ///
    /// Added by code, and only to the rows of a Discovery album - never authored on the prefab.
    /// A Classic list is not the player's to arrange, and this component changes how a press on a
    /// row behaves even when it does nothing (see below), so a Classic row must never carry it.
    ///
    /// It has to sit on the row itself, and it has to claim the drag even though it never uses
    /// one. The set list scrolls inside a <see cref="Vesolovsky.Core.UISystem.UIComponents.NoDragScrollRect"/>,
    /// and without a drag handler of its own the row lets the event system hand any drag up to
    /// that list - which then tells the row the press is over the moment the pointer has wandered a
    /// few pixels. A hold that is ended by the hand trembling is not a hold. With the drag claimed
    /// here, the press stays the row's until the button actually comes up, and a release on the row
    /// is still a click.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class AlbumCategoryRowGrip : MonoBehaviour, IPointerDownHandler, IPointerUpHandler,
        IBeginDragHandler, IDragHandler, IEndDragHandler
    {
        // Runtime wiring, never authored. NonSerialized so an edit-to-play domain reload cannot hand
        // a stale controller from a previous session to a freshly built row.
        [NonSerialized] private AlbumCategoryReorder _reorder;
        [NonSerialized] private AlbumSetButton _button;

        /// <summary>Points the grip at the album's reorder and at the row it belongs to.</summary>
        public void Attach(AlbumCategoryReorder reorder, AlbumSetButton button)
        {
            _reorder = reorder;
            _button = button;
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            if (_reorder != null && _button != null)
                _reorder.OnRowPointerDown(_button, eventData);
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            if (_reorder != null && _button != null)
                _reorder.OnRowPointerUp(_button, eventData);
        }

        // Claimed and deliberately left empty: owning the drag is the whole point (see the class
        // comment). Where a lifted row goes is read straight off the mouse by the reorder, every
        // frame, so it keeps following while the list scrolls under a pointer that is not moving -
        // which drag events, only sent when the pointer moves, could not do.
        public void OnBeginDrag(PointerEventData eventData)
        {
        }

        public void OnDrag(PointerEventData eventData)
        {
        }

        public void OnEndDrag(PointerEventData eventData)
        {
        }
    }
}
