using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Vesolovsky.Core.Services.Input;
using Vesolovsky.Core.UISystem;
using Vesolovsky.Core.UISystem.UIComponents;

namespace Vesolovsky.Game.Views
{
    public class ConfirmationPopupView : View<IConfirmationPopupViewModel>, IPopup
    {
        [SerializeField] private VText titleText;
        [SerializeField] private VText descriptionText;
        [SerializeField] private VButton confirmButton;
        [SerializeField] private VButton declineButton;

        protected override void InitialViewSetup(IViewInitData viewInitData)
        {
            // Through GlyphText: a popup that names a button - a rebind prompt saying how to back
            // out of it, a conflict popup naming the button that is already taken - draws that
            // button rather than spelling it out, and an inline glyph needs rich text switched on
            // for the label carrying it.
            if (titleText != null)
                GlyphText.Write(titleText, ViewModel.Title);

            if (descriptionText != null)
                GlyphText.Write(descriptionText, ViewModel.Description);

            bool showConfirm = (ViewModel.Buttons & ConfirmationPopupButtons.Confirm) != 0;
            bool showDecline = (ViewModel.Buttons & ConfirmationPopupButtons.Decline) != 0;

            if (confirmButton != null)
            {
                confirmButton.gameObject.SetActive(showConfirm);
                confirmButton.Bind(OnConfirmButton);
            }

            if (declineButton != null)
            {
                declineButton.gameObject.SetActive(showDecline);
                declineButton.Bind(OnDeclineButton);
            }

            LockNavigationToPopup();

            base.InitialViewSetup(viewInitData);
        }

        /// <summary>
        /// Wires the popup's buttons to each other and to nowhere else.
        ///
        /// Unity's automatic navigation searches the whole scene for the nearest control in the
        /// direction pushed and has no idea a popup is a popup. From the button nearer the middle
        /// the other one is nearest and it works; from the outer one the nearest thing that way is
        /// on the screen behind, and the stick walks straight off the popup onto a control the
        /// player cannot see. The focus keeper drags it back the same frame, which is a selection
        /// bouncing in and out and the hover sound firing over and over. This is why the settings
        /// screen already writes its own column, and it is what this popup was missing.
        ///
        /// Both horizontal directions go to the other button rather than only the one that points
        /// at it: with two buttons that is a toggle, whichever way the stick is pushed, and there
        /// is no direction that leads off the popup or that simply does nothing. Up and down are
        /// left empty - the buttons are a row.
        /// </summary>
        private void LockNavigationToPopup()
        {
            VButton confirm = ActiveOrNull(confirmButton);
            VButton decline = ActiveOrNull(declineButton);

            ApplyNavigation(confirm, decline);
            ApplyNavigation(decline, confirm);
        }

        private static VButton ActiveOrNull(VButton button) =>
            button != null && button.gameObject.activeSelf ? button : null;

        private static void ApplyNavigation(Selectable target, Selectable neighbour)
        {
            if (target == null)
                return;

            target.navigation = new Navigation
            {
                mode = Navigation.Mode.Explicit,
                selectOnLeft = neighbour,
                selectOnRight = neighbour,
                selectOnUp = null,
                selectOnDown = null,
            };
        }

        /// <summary>
        /// Takes the pad's focus for the popup and nothing else.
        ///
        /// A popup is modal, and the focus keeper cannot work that out by looking: this view shares
        /// a canvas and a sorting order with the screen that opened it, so "which of these is in
        /// front" measures as a tie and the selection stays on a control behind the popup - which
        /// is a pad that appears to have no way of pressing either button. Claimed before the open
        /// animation rather than after, so the screen behind is never driveable for the frames the
        /// popup spends fading in. See <see cref="GamepadModalFocus"/>.
        /// </summary>
        public override async UniTask Show(CancellationToken ct, bool immediately = false)
        {
            GamepadModalFocus.Claim(transform);

            await base.Show(ct, immediately);

            FocusDefaultButton();
        }

        public override async UniTask Hide(CancellationToken ct, bool immediately = false)
        {
            // Released as the popup starts leaving rather than once it has gone: the screen behind
            // is the player's again from the moment they have answered.
            GamepadModalFocus.Release(transform);

            await base.Hide(ct, immediately);
        }

        protected override void OnDestroy()
        {
            // Also here, because a view can be torn down without ever being hidden - a scene
            // change, a container disposing what it built - and a claim nothing releases would
            // leave every menu after it unselectable.
            GamepadModalFocus.Release(transform);

            base.OnDestroy();
        }

        /// <summary>
        /// Where the focus starts. The decline button wherever there is one, because these popups
        /// are asked before something that cannot be taken back - erasing a save, dropping unsaved
        /// settings, overwriting a binding - and the button a stray press lands on should be the
        /// one that changes nothing.
        /// </summary>
        private void FocusDefaultButton()
        {
            if (!ActiveInputScheme.IsGamepad || EventSystem.current == null)
                return;

            VButton target = PickFocusTarget();
            if (target == null)
                return;

            EventSystem.current.SetSelectedGameObject(target.gameObject);
        }

        private VButton PickFocusTarget()
        {
            if (declineButton != null && declineButton.gameObject.activeInHierarchy)
                return declineButton;

            if (confirmButton != null && confirmButton.gameObject.activeInHierarchy)
                return confirmButton;

            return null;
        }

        private void OnConfirmButton()
        {
            ViewModel.Confirm();
            Unload().Forget();
        }

        private void OnDeclineButton()
        {
            ViewModel.Decline();
            Unload().Forget();
        }
    }
}
