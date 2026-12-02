using Vesolovsky.Core.Localization;
using System;
using System.Collections.Generic;
using UniRx;
using UnityEngine;
using UnityEngine.UI;
using Vesolovsky.Core.Audio;
using Vesolovsky.Core.UISystem.UIComponents;
using Vesolovsky.Game.Upgrades;
using Zenject;

namespace Vesolovsky.Game.Views.Upgrades
{
    /// <summary>
    /// One row on the upgrades screen for a leveled upgrade - a permanent upgrade or a skill.
    ///
    /// It shows the upgrade's face and blurb, a track of diamonds for its levels, and a buy button
    /// whose cost updates as levels are bought. Buying is delegated to the view model; the row only
    /// asks and then redraws itself from the result, so the level track, the cost and the blurb -
    /// which quotes the numbers of the level being sold - stay honest without anything else having
    /// to refresh it.
    /// </summary>
    [AddComponentMenu("CardsChaos/Upgrades/Skill Item")]
    public class UpgradeSkillItem : MonoBehaviour
    {
        private const string PermanentLabel = "Permanent";
        private const string SkillLabel = "Skill";
        private const string CompletedLabel = "Completed";

        // What the buy button says once there is nothing left to buy.
        private const string MaxedButtonLabel = "Maxed out";

        // ...and what it says while there is a level left. Both are held here in English because
        // both are lookup keys, and a key has to be English to find anything.
        //
        // This used to be read off the label at bind time, which was a trap: a LocalizeStringEvent
        // on the button writes the translation into the prefab's own serialized text while the
        // editor previews a language, so the "English" being snapshotted could be "ULEPSZ" - a
        // string in no table, which then came back unchanged in every language forever. Reading it
        // from here means nothing the prefab holds can become the key.
        private const string UpgradeButtonLabel = "UPGRADE";

        // The dimmed alpha the buy label drops to once the upgrade is maxed - 64 of 255.
        private const float DimLabelAlpha = 64f / 255f;

        // The alpha the buy label drops to while the upgrade is affordable-but-not-yet - half, so
        // the button reads as out of reach without being switched fully off.
        private const float UnaffordableLabelAlpha = 0.5f;

        [Header("Info")]
        [SerializeField] private Image icon;
        [SerializeField] private VText typeLabel;
        [SerializeField] private VText nameText;
        [SerializeField] private VText descriptionText;
        [SerializeField] private VText levelText;

        [Header("Levels")]
        [Tooltip("The layout group the level diamonds spawn into.")]
        [SerializeField] private Transform skillLevelsContainer;
        [SerializeField] private UpgradeSkillLevel skillLevelPrefab;

        [Header("Buy")]
        [SerializeField] private VText costText;
        [SerializeField] private VButton upgradeButton;

        [Tooltip("The buy button's label. Dimmed once the upgrade is fully bought.")]
        [SerializeField] private VText upgradeButtonLabel;

        private readonly List<UpgradeSkillLevel> _levels = new List<UpgradeSkillLevel>();

        private IUpgradesViewModel _viewModel;
        private LeveledUpgradeDefinition _definition;
        private bool _isPermanent;
        private float _defaultLabelAlpha = 1f;
        private Action _onInsufficientPoints;
        private IAudioService _audioService;

        [Inject]
        private void Inject(IAudioService audioService)
        {
            _audioService = audioService;
        }

        public void Bind(IUpgradesViewModel viewModel, LeveledUpgradeDefinition definition,
            bool isPermanent, Action onInsufficientPoints)
        {
            _viewModel = viewModel;
            _definition = definition;
            _isPermanent = isPermanent;
            _onInsufficientPoints = onInsufficientPoints;

            ApplyIcon(icon, definition.Icon);

            if (upgradeButtonLabel != null)
                _defaultLabelAlpha = upgradeButtonLabel.color.a;

            BuildLevels(definition.MaxLevel);

            if (upgradeButton != null)
                upgradeButton.Bind(OnUpgradeClicked);

            // Re-checks affordability whenever the balance moves - buying one upgrade can put
            // another out of reach, and its button has to dim without the screen being reopened.
            _viewModel.SkillPoints
                .Subscribe(_ => RefreshButtonState())
                .AddTo(this);

            Refresh(animate: false);
        }

        /// <summary>Redraws the row from the view model. Animates the fill only after a purchase.</summary>
        public void Refresh(bool animate)
        {
            if (_viewModel == null || _definition == null)
                return;

            // Redrawn here rather than written once on bind, even though neither of these can change
            // while the row lives: the language can, and the screen re-reads every row on open.
            if (typeLabel != null)
                typeLabel.SetText(LocalizedText.Get(_isPermanent ? PermanentLabel : SkillLabel));

            if (nameText != null)
                nameText.SetText(LocalizedText.Get(_definition.DisplayName));

            int level = _viewModel.GetLevel(_definition);
            int max = _viewModel.GetMaxLevel(_definition);

            if (levelText != null)
                levelText.SetText(LocalizedText.Format("Level {0}/{1}", level, max));

            // Redrawn with the rest of the row, not just on bind: the blurb quotes the level being
            // sold, so buying one has to move its numbers on to the level after it.
            if (descriptionText != null)
                descriptionText.SetText(_viewModel.GetDescription(_definition));

            for (int i = 0; i < _levels.Count; i++)
            {
                bool owned = i < level;

                // Only the level a purchase just lit fades; the rest are already where they belong.
                bool animateThis = animate && owned && i == level - 1;
                _levels[i].SetFilled(owned, animateThis);
            }

            bool maxed = _viewModel.IsMaxed(_definition);

            if (costText != null)
                costText.SetText(maxed
                    ? LocalizedText.Get(CompletedLabel)
                    : LocalizedText.Format("Cost: {0} skill points", _viewModel.GetNextCost(_definition)));

            RefreshButtonState();
        }

        /// <summary>
        /// Draws the buy button for the balance right now: inert once the upgrade is maxed, dimmed
        /// to half while it cannot yet be afforded - though still clickable, so the click can flinch
        /// the header - and full when it can be bought.
        /// </summary>
        private void RefreshButtonState()
        {
            if (_viewModel == null || _definition == null)
                return;

            bool maxed = _viewModel.IsMaxed(_definition);
            bool affordable = _viewModel.CanAfford(_definition);

            if (upgradeButton != null)
                upgradeButton.interactable = !maxed;

            // The button stops offering something it cannot give: "Upgrade" is only honest while
            // there is a level left, and the blurb drops its own "Upgrade to" on the same edge.
            if (upgradeButtonLabel != null)
                upgradeButtonLabel.SetText(LocalizedText.Get(
                    maxed ? MaxedButtonLabel : UpgradeButtonLabel));

            float alpha = maxed
                ? DimLabelAlpha
                : (affordable ? _defaultLabelAlpha : UnaffordableLabelAlpha);

            SetLabelAlpha(alpha);
        }

        private void OnUpgradeClicked()
        {
            if (_viewModel == null || _definition == null || _viewModel.IsMaxed(_definition))
                return;

            // Clicking while short of points buys nothing; it flinches the header's count instead,
            // so the shortfall is felt rather than silently ignored.
            if (!_viewModel.CanAfford(_definition))
            {
                _onInsufficientPoints?.Invoke();
                return;
            }

            if (_viewModel.TryLevelUp(_definition))
            {
                _audioService?.Play(AudioSFXKey.RewardUnlock);
                Refresh(animate: true);
            }
        }

        private void BuildLevels(int count)
        {
            foreach (UpgradeSkillLevel level in _levels)
            {
                if (level != null)
                    Destroy(level.gameObject);
            }

            _levels.Clear();

            if (skillLevelPrefab == null || skillLevelsContainer == null)
            {
                Debug.LogError($"[{nameof(UpgradeSkillItem)}] Missing level prefab or container.", this);
                return;
            }

            for (int i = 0; i < count; i++)
            {
                UpgradeSkillLevel level = Instantiate(skillLevelPrefab, skillLevelsContainer);
                _levels.Add(level);
            }
        }

        private void SetLabelAlpha(float alpha)
        {
            if (upgradeButtonLabel == null)
                return;

            Color color = upgradeButtonLabel.color;
            color.a = alpha;
            upgradeButtonLabel.color = color;
        }

        /// <summary>An Image with no sprite draws a white box; switch it off instead.</summary>
        private static void ApplyIcon(Image image, Sprite sprite)
        {
            if (image == null)
                return;

            image.sprite = sprite;
            image.enabled = sprite != null;
        }
    }
}
