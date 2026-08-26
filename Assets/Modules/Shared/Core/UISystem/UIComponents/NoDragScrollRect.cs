using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Vesolovsky.Core.UISystem.UIComponents
{
    /// <summary>
    /// A <see cref="ScrollRect"/> that cannot be scrolled by dragging its contents. The wheel and
    /// the scrollbar work exactly as they always did; pressing the list and pulling it does nothing.
    ///
    /// For a list whose contents are things to click rather than a surface to throw around - the
    /// album's set list, where every row is a button and a drag across it is far more likely to be
    /// a slightly sloppy click than a request to scroll.
    ///
    /// It has to be the ScrollRect itself rather than something sitting beside it: the event system
    /// picks one object to deliver a drag to and then delivers it to every handler on that object,
    /// so a component alongside a ScrollRect cannot take a drag away from it - it can only receive
    /// the same drag as well. Overriding is the only place the refusal fits.
    ///
    /// Drop-in for the stock component: it adds no fields of its own, so a ScrollRect swapped to
    /// this in the Inspector's debug view keeps every value it was authored with.
    /// </summary>
    [AddComponentMenu("Vesolovsky/UI/No Drag Scroll Rect")]
    public class NoDragScrollRect : ScrollRect
    {
        public override void OnBeginDrag(PointerEventData eventData)
        {
        }

        public override void OnDrag(PointerEventData eventData)
        {
        }

        public override void OnEndDrag(PointerEventData eventData)
        {
        }

        // OnInitializePotentialDrag is deliberately left as it is: all it does is stop whatever the
        // list was still gliding from the last wheel flick, which is exactly what a press on it
        // should do - and it is not scrolling.
    }
}
