using Vesolovsky.Core.Localization;
using PrimeTween;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Vesolovsky.Core.Audio;
using Vesolovsky.Core.Services.Input;
using Vesolovsky.Core.UISystem.UIComponents;
using Vesolovsky.Game.Upgrades;
using VInspector;
using Zenject;

namespace Vesolovsky.Game.Views.Upgrades
{
    /// <summary>
    /// One row for a one-time upgrade. It has two faces, held on separate canvas groups: the task
    /// - what to finish and how far along - and, once claimed, a trimmed skill face for the ability
    /// it granted.
    ///
    /// While the task is unmet the task face is up and the skill face hidden. Finishing the task
    /// lights the Unlock button; claiming it fades the task out and the ability in. On a later open
    /// an already-claimed upgrade simply shows its skill face from the start.
    /// </summary>
    [AddComponentMenu("CardsChaos/Upgrades/Task Item")]
    public class UpgradeTaskItem : MonoBehaviour
    {
        private const string ProgressLabel = "Progress";
        private const string CompletedLabel = "Completed";

        [Header("Info")]
        [SerializeField] private Image icon;

        [Header("Faces")]
        [SerializeField] private CanvasGroup taskItemsGroup;
        [SerializeField] private CanvasGroup skillItemsGroup;

        [Header("Task")]
        [Tooltip("The task face's heading. Was a fixed \"HOW TO UNLOCK\" label; now names the " +
                 "ability the task grants, taken from the upgrade's Display Name.")]
        [SerializeField] private VText unlockTitle;

        [SerializeField] private VText unlockTaskDescription;
        [SerializeField] private VText remainingText;

        [Tooltip("The progress bar fill. Anchored from the left; its width is scaled to the ratio.")]
        [SerializeField] private RectTransform fill;

        [SerializeField] private VText progressText;
        [SerializeField] private VButton unlockButton;

        [Header("Unlocked ability (trimmed skill face)")]
        [SerializeField] private VText abilityName;
        [SerializeField] private VText abilityDescription;

        [Header("Animation")]
        [SerializeField] private float fadeDuration = 0.35f;

        private IUpgradesViewModel _viewModel;
        private OneTimeUpgradeDefinition _definition;
        private float _fullFillWidth;
        private Tween _claimTween;
        private IAudioService _audioService;

        [Inject]
        private void Inject(IAudioService audioService)
        {
            _audioService = audioService;
        }

        public void Bind(IUpgradesViewModel viewModel, OneTimeUpgradeDefinition definition)
        {
            _viewModel = viewModel;
            _definition = definition;

            // The icon is left as the prefab placeholder here on purpose - it is only swapped to the
            // ability's own icon once the upgrade is unlocked (see Refresh and PlayUnlockAnimation).

            if (fill != null)
                _fullFillWidth = fill.sizeDelta.x;

            if (unlockButton != null)
                unlockButton.Bind(OnUnlockClicked);

            Refresh();
        }

        /// <summary>Reads the task's state and snaps the row to it. Called each time the screen opens.</summary>
        public void Refresh()
        {
            if (_viewModel == null || _definition == null)
                return;

            StopClaimTween();

            // Both faces name the ability: the task heading tells the player what finishing the
            // task earns, and the skill face names it again once claimed. Written on every refresh
            // rather than once on bind, so a language changed between two opens reaches them.
            if (unlockTitle != null)
                unlockTitle.SetText(LocalizedText.Get(_definition.DisplayName));

            if (abilityName != null)
                abilityName.SetText(LocalizedText.Get(_definition.DisplayName));

            if (abilityDescription != null)
                abilityDescription.SetText(LocalizedText.Get(_definition.Description));

            UpgradeTaskProgress progress = _viewModel.GetTaskProgress(_definition);

            if (progress.IsUnlocked)
            {
                // Already claimed on an earlier open: show the ability face and its own icon outright.
                SetTaskShown(false);
                ApplyIcon(icon, _definition.Icon);
                SetIconAlpha(1f);
                return;
            }

            // Still locked: the task face is up and the icon stays the placeholder, fully visible.
            SetTaskShown(true);
            SetIconAlpha(1f);

            if (unlockTaskDescription != null)
                unlockTaskDescription.SetText(progress.Description);

            if (remainingText != null)
                remainingText.SetText(progress.RemainingText);

            SetFill(progress.FillRatio);

            if (progressText != null)
                progressText.SetText(LocalizedText.Get(
                    progress.IsComplete ? CompletedLabel : ProgressLabel));

            // The Unlock button only exists once the task is done; before that its object is off.
            if (unlockButton != null)
            {
                unlockButton.gameObject.SetActive(progress.IsComplete);
                unlockButton.interactable = progress.IsComplete;
            }
        }

        private void OnUnlockClicked()
        {
            if (_viewModel.TryClaim(_definition))
                PlayUnlockAnimation();
        }

        /// <summary>
        /// Testing button: claims this row's task with its sets unfinished, so its reward can be
        /// tried without building them. Only works in Play mode, once the row is bound to a task;
        /// it grants the reward and plays the same unlock animation a real claim does.
        /// </summary>
        [Button]
        private void DebugForceUnlock()
        {
            if (_viewModel == null || _definition == null)
                return;

            if (_viewModel.DebugForceClaim(_definition))
                PlayUnlockAnimation();
        }

        /// <summary>
        /// Fades the task face out - the icon along with it - then swaps in the ability's icon and
        /// fades the ability face and that new icon in together.
        /// </summary>
        private void PlayUnlockAnimation()
        {
            StopClaimTween();

            // Before the Unlock button stops being pressable, because that is what the pad is
            // standing on. See HandOverGamepadFocus.
            HandOverGamepadFocus();

            _audioService?.Play(AudioSFXKey.RewardUnlock);

            if (unlockButton != null)
                unlockButton.interactable = false;

            if (taskItemsGroup != null)
                taskItemsGroup.blocksRaycasts = false;

            _claimTween = Tween.Custom(1f, 0f, fadeDuration, FadeOutTaskAndIcon)
                .OnComplete(() =>
                {
                    if (taskItemsGroup != null)
                        taskItemsGroup.interactable = false;

                    // The placeholder has faded out; put the ability's icon in, hidden, so it rises
                    // together with the ability face.
                    ApplyIcon(icon, _definition.Icon);
                    SetIconAlpha(0f);

                    if (skillItemsGroup != null)
                        skillItemsGroup.blocksRaycasts = true;

                    // Kept in the same field so a teardown mid-fade stops whichever half is running.
                    _claimTween = Tween.Custom(0f, 1f, fadeDuration, FadeInSkillAndIcon);
                }, warnIfTargetDestroyed: false);
        }

        /// <summary>
        /// Moves the pad's selection to the row above this one, just before claiming takes this row's
        /// own button away.
        ///
        /// Without it the player is thrown to the top of the list. The focus keeper drops a selection
        /// that has stopped being pressable and, finding nothing else to prefer, takes the first
        /// control in the panel - which scrolls the whole list up and away from the reward that has
        /// just appeared, so the one thing the player wants to look at is the one thing they have to
        /// scroll back down to find.
        ///
        /// The row above rather than below, because the list grows downwards and the row above is
        /// already on screen; the selection barely moves and the view stays where it was. Falls
        /// forward only if this row is the first one.
        ///
        /// Pad only. A mouse does not carry a selection around, and moving one it cannot see would
        /// scroll the list under the player's cursor for no reason.
        /// </summary>
        private void HandOverGamepadFocus()
        {
            if (!ActiveInputScheme.IsGamepad)
                return;

            EventSystem events = EventSystem.current;
            if (events == null)
                return;

            GameObject selected = events.currentSelectedGameObject;

            // Only if the pad is actually standing on this row. Claiming from a mouse click, or with
            // the selection somewhere else entirely, is none of our business.
            if (selected == null || !selected.transform.IsChildOf(transform))
                return;

            Selectable next = NeighbourSelectable(-1) ?? NeighbourSelectable(1);
            if (next != null)
                events.SetSelectedGameObject(next.gameObject);
        }

        /// <summary>
        /// The nearest pressable control in a sibling row, walking away from this one in the given
        /// direction. Null when there is none that way.
        /// </summary>
        private Selectable NeighbourSelectable(int step)
        {
            Transform parent = transform.parent;
            if (parent == null)
                return null;

            for (int i = transform.GetSiblingIndex() + step; i >= 0 && i < parent.childCount; i += step)
            {
                Transform sibling = parent.GetChild(i);
                if (!sibling.gameObject.activeInHierarchy)
                    continue;

                foreach (Selectable candidate in sibling.GetComponentsInChildren<Selectable>())
                {
                    if (candidate != null && candidate.IsActive() && candidate.IsInteractable())
                        return candidate;
                }
            }

            return null;
        }

        private void SetTaskShown(bool taskShown)
        {
            SetGroup(taskItemsGroup, taskShown);
            SetGroup(skillItemsGroup, !taskShown);
        }

        private static void SetGroup(CanvasGroup group, bool shown)
        {
            if (group == null)
                return;

            group.alpha = shown ? 1f : 0f;
            group.blocksRaycasts = shown;
            group.interactable = shown;
        }

        private void SetFill(float ratio)
        {
            if (fill == null)
                return;

            fill.sizeDelta = new Vector2(_fullFillWidth * Mathf.Clamp01(ratio), fill.sizeDelta.y);
        }

        private void FadeOutTaskAndIcon(float alpha)
        {
            if (taskItemsGroup != null)
                taskItemsGroup.alpha = alpha;

            SetIconAlpha(alpha);
        }

        private void FadeInSkillAndIcon(float alpha)
        {
            if (skillItemsGroup != null)
                skillItemsGroup.alpha = alpha;

            SetIconAlpha(alpha);
        }

        private void SetIconAlpha(float alpha)
        {
            if (icon == null)
                return;

            Color color = icon.color;
            color.a = alpha;
            icon.color = color;
        }

        private void StopClaimTween()
        {
            if (_claimTween.isAlive)
                _claimTween.Stop();
        }

        private static void ApplyIcon(Image image, Sprite sprite)
        {
            if (image == null)
                return;

            image.sprite = sprite;
            image.enabled = sprite != null;
        }

        private void OnDestroy() => StopClaimTween();
    }
}
