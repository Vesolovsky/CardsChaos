using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using Vesolovsky.Core.Services.Input;
using Vesolovsky.Core.UISystem;
using Vesolovsky.Core.UISystem.UIComponents;
using Zenject;

namespace Vesolovsky.Game.Views
{
    /// <summary>
    /// The shared yes/no (or just OK) question, stacked over whatever asked it.
    ///
    /// On a popup with a Decline button, B on a pad and Escape answer Decline - the same as every
    /// other layer in the game, where those two back out of whatever the player is inside. A popup
    /// without one (a notice with only OK, a rebind prompt with no buttons at all) ignores them:
    /// there is no "no" to give, and the screen that raised a rebind prompt reads its own way out.
    /// </summary>
    public class ConfirmationPopupView : View<IConfirmationPopupViewModel>, IPopup
    {
        [SerializeField] private VText titleText;
        [SerializeField] private VText descriptionText;
        [SerializeField] private VButton confirmButton;
        [SerializeField] private VButton declineButton;

        private InputAction _cancelAction;
        private InputAction _backAction;

        // Up, finished opening, and not yet answered - the only stretch in which B and Escape
        // count as Decline. Not while it is still fading in, so a press meant for the screen
        // behind cannot answer a question the player has not had a chance to read.
        [NonSerialized] private bool _acceptsBackOut;

        // One answer per question. Without it a second press while the popup fades out - a click
        // on the other button, or Escape after a click - would run the other callback as well, and
        // the screen that asked would be told both yes and no.
        [NonSerialized] private bool _answered;

        // The third answer, built from the Confirm button when the question asks for one.
        [NonSerialized] private VButton _alternateButton;

        private DiContainer _container;

        [Inject]
        private void InjectPopupInput(DiContainer container, [InjectOptional] IInputActions input)
        {
            _container = container;

            if (input == null)
                return;

            // Backing out, from either kind of hardware: Escape on the keyboard, B on a pad.
            _cancelAction = input.Find(GameInputActions.Cancel);
            _backAction = input.Find(GameInputActions.Back);
        }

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

            SetLabel(confirmButton, ViewModel.ConfirmLabel);
            SetLabel(declineButton, ViewModel.DeclineLabel);

            if ((ViewModel.Buttons & ConfirmationPopupButtons.Alternate) != 0)
                CreateAlternateButton();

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
            // The row in the order it stands on screen: Confirm, the alternate answer when there
            // is one, Decline. Each button points at its neighbours and the ends wrap round, so
            // no direction leads off the popup - with two buttons that is the same toggle as ever.
            var row = new System.Collections.Generic.List<VButton>(3);
            foreach (VButton button in new[] { confirmButton, _alternateButton, declineButton })
            {
                VButton active = ActiveOrNull(button);
                if (active != null)
                    row.Add(active);
            }

            row.Sort((a, b) => a.transform.GetSiblingIndex().CompareTo(b.transform.GetSiblingIndex()));

            for (int i = 0; i < row.Count; i++)
            {
                VButton left = row.Count > 1 ? row[(i + row.Count - 1) % row.Count] : null;
                VButton right = row.Count > 1 ? row[(i + 1) % row.Count] : null;
                ApplyNavigation(row[i], left, right);
            }
        }

        private static VButton ActiveOrNull(VButton button) =>
            button != null && button.gameObject.activeSelf ? button : null;

        private static void ApplyNavigation(Selectable target, Selectable left, Selectable right)
        {
            if (target == null)
                return;

            target.navigation = new Navigation
            {
                mode = Navigation.Mode.Explicit,
                selectOnLeft = left,
                selectOnRight = right,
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

            // Only if it is still up: a popup shut again mid-open comes back here too.
            _acceptsBackOut = IsShown;
        }

        public override async UniTask Hide(CancellationToken ct, bool immediately = false)
        {
            // Released as the popup starts leaving rather than once it has gone: the screen behind
            // is the player's again from the moment they have answered.
            GamepadModalFocus.Release(transform);

            _acceptsBackOut = false;

            await base.Hide(ct, immediately);
        }

        /// <summary>
        /// B and Escape as Decline.
        ///
        /// Read in LateUpdate on purpose. Every screen that can sit under this popup reads the same
        /// two buttons in its own Update and stands down while the popup is up - the pause menu
        /// counts it as an overlay, the settings screen while it holds it as its active popup, the
        /// save-slot popup while its question is open. Answering here, after all of those have run,
        /// means each of them has already seen the popup still standing on the frame of the press;
        /// answering in Update would race them, and whichever ran second could take the same press
        /// as its own and close itself behind the popup. By the next frame the press is spent.
        ///
        /// Only the popup in front answers: one stacked over another leaves the one underneath
        /// alone, because only the front one holds the modal claim.
        /// </summary>
        private void LateUpdate()
        {
            if (!_acceptsBackOut || _answered || ViewModel == null)
                return;

            if ((ViewModel.Buttons & ConfirmationPopupButtons.Decline) == 0)
                return;

            if (GamepadModalFocus.Current != transform)
                return;

            bool backOut = (_cancelAction != null && _cancelAction.WasPressedThisFrame())
                           || (_backAction != null && _backAction.WasPressedThisFrame());

            if (backOut)
                OnDeclineButton();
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
            if (!TryAnswer())
                return;

            ViewModel.Confirm();
            Unload().Forget();
        }

        /// <summary>
        /// The prefab carries two buttons. A third answer is a copy of the Confirm button dropped
        /// in after it - same look, same layout group, its own label and action. Built through the
        /// container so the copy gets its audio service like the original.
        /// </summary>
        private void CreateAlternateButton()
        {
            if (confirmButton == null)
                return;

            Transform row = confirmButton.transform.parent;
            GameObject copy = _container != null
                ? _container.InstantiatePrefab(confirmButton.gameObject, row)
                : Instantiate(confirmButton.gameObject, row);

            copy.name = "AlternateButton";
            copy.SetActive(true);
            copy.transform.SetSiblingIndex(confirmButton.transform.GetSiblingIndex() + 1);

            _alternateButton = copy.GetComponent<VButton>();
            _alternateButton.Bind(OnAlternateButton);
            SetLabel(_alternateButton, ViewModel.AlternateLabel);
        }

        private static void SetLabel(VButton button, string label)
        {
            if (button == null || string.IsNullOrEmpty(label))
                return;

            TMP_Text text = button.GetComponentInChildren<TMP_Text>(true);
            if (text != null)
                text.SetText(label);
        }

        private void OnAlternateButton()
        {
            if (!TryAnswer())
                return;

            ViewModel.Alternate();
            Unload().Forget();
        }

        private void OnDeclineButton()
        {
            if (!TryAnswer())
                return;

            ViewModel.Decline();
            Unload().Forget();
        }

        private bool TryAnswer()
        {
            if (_answered)
                return false;

            _answered = true;
            _acceptsBackOut = false;
            return true;
        }
    }
}
