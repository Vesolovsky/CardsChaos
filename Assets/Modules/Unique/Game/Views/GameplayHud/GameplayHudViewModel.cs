using System;
using CardsChaos.Cards;
using UnityEngine.InputSystem;
using Vesolovsky.Core.Services.Input;
using Vesolovsky.Core.Services.Settings;
using Vesolovsky.Core.UISystem;
using Vesolovsky.Game.Letters;
using Vesolovsky.Game.Services.Hud;
using Vesolovsky.Game.Services.Skills;
using Vesolovsky.Game.Services.Upgrades;
using Vesolovsky.Game.Upgrades;
using Vesolovsky.Game.Views.GameplayHud;
using Zenject;

namespace Vesolovsky.Game.Views
{
    /// <summary>
    /// The HUD's link to the room's services. It counts nothing and animates nothing - it hands the
    /// view the hand to read, forwards a fire to the skill service and an open to the panel channel,
    /// and answers what a skill's state is so the view can draw it.
    ///
    /// Everything it needs is bound on the scene above it - the hand, the skills, the upgrade record
    /// - so the HUD stays a thin face over systems that already exist. The panel channel is optional
    /// so the HUD still builds in a scene without the upgrade system wired in.
    /// </summary>
    public class GameplayHudViewModel : ViewModel, IGameplayHudViewModel
    {
        private readonly CardHand _hand;
        private readonly ISkillService _skills;
        private readonly IUpgradeService _upgrades;
        private readonly UpgradeCatalog _catalog;
        private readonly IGameplayPanels _panels;
        private readonly IHudHints _hudHints;
        private readonly IInputActions _input;
        private readonly IGameSettingsService _settings;
        private readonly ILevitateTargeting _levitateTargeting;
        private readonly ILetterArchive _letters;

        public event Action SkillsChanged;
        public event Action BindingsChanged;
        public event Action HintsEnabledChanged;
        public event Action<SkillId> SkillActivated;
        public event Action<HintId> HintRaised;
        public event Action LettersChanged;
        public event Action LettersAttentionRequested;

        public CardHand Hand => _hand;

        // No settings service (a bare test scene, say) means hints are on - the same default the
        // settings themselves carry.
        public bool HintsEnabled => _settings == null || _settings.Current.ShowHints;

        // Off without a settings service, matching the setting's own default - the right-button
        // drag is what the game does until somebody asks for the other thing.
        public bool MouseLook => _settings != null && _settings.Current.MouseLook;

        [Inject]
        public GameplayHudViewModel(
            CardHand hand,
            ISkillService skills,
            IUpgradeService upgrades,
            UpgradeCatalog catalog,
            [InjectOptional] IGameplayPanels panels,
            [InjectOptional] IHudHints hudHints,
            [InjectOptional] IInputActions input,
            [InjectOptional] IGameSettingsService settings,
            [InjectOptional] ILevitateTargeting levitateTargeting,
            [InjectOptional] ILetterArchive letters)
        {
            _hand = hand;
            _skills = skills;
            _upgrades = upgrades;
            _catalog = catalog;
            _panels = panels;
            _hudHints = hudHints;
            _input = input;
            _settings = settings;
            _levitateTargeting = levitateTargeting;
            _letters = letters;

            _upgrades.Changed += OnUpgradesChanged;
            _skills.Activated += OnSkillActivated;

            if (_hudHints != null)
                _hudHints.Raised += OnHintRaised;

            if (_input != null)
                _input.BindingsChanged += OnBindingsChanged;

            if (_settings != null)
                _settings.Applied += OnSettingsApplied;

            if (_letters != null)
            {
                _letters.Changed += OnLettersChanged;
                _letters.ReadingFinished += OnLettersAttentionRequested;
            }
        }

        public void ToggleAlbum() => _panels?.ToggleAlbum();

        public void ToggleUpgrades() => _panels?.ToggleUpgrades();

        // Counted off the archive rather than the collection, so the readout and the shelf can
        // never disagree about how many letters the game has.
        public int LettersRead => _letters?.ReadCount ?? 0;

        public int LettersTotal => _letters?.TotalCount ?? 0;

        public void OpenLetterArchive() => _letters?.TryOpen();

        public void ToggleHandLayout() => _hand.ToggleLayout();

        // Owned means unlocked either way it can be: bought, or - for Levitate - its task claimed.
        // The skill service is the one place that folds those two together, so ask it rather than
        // read the level here, which would miss a task-unlocked skill.
        public bool IsSkillOwned(SkillId id) => _skills.IsUnlocked(id);

        public bool IsSkillReady(SkillId id) => _skills.IsReady(id);

        public bool ShouldPulseSkill(SkillId id)
        {
            // Only Levitate pulses, only while the skill is actually ready to fire, and only when
            // there is something near to raise. It is part of having the skill rather than a reward
            // on top of it, so nothing else gates it - the targeting is only polled for a button
            // that is on screen, which means only for a player who owns Levitate.
            if (id != SkillId.Levitate || _levitateTargeting == null)
                return false;

            return _skills.IsReady(id) && _levitateTargeting.HasTargets();
        }

        public bool IsSkillActive(SkillId id) => _skills.IsActive(id);

        public float GetSkillActiveRemaining(SkillId id) => _skills.GetActiveRemaining(id);

        public float GetSkillCooldownRemaining(SkillId id) => _skills.GetCooldownRemaining(id);

        public float GetSkillCooldownNormalized(SkillId id) => _skills.GetCooldownNormalized(id);

        public string GetSkillHudFormat(SkillId id, bool ready, string fallback)
        {
            SkillDefinition definition = _catalog.FindSkill(id);
            string own = definition == null
                ? null
                : ready ? definition.HudReadyFormat : definition.HudLabelFormat;

            return string.IsNullOrEmpty(own) ? fallback : own;
        }

        public string GetSkillKeyDisplay(SkillId id)
        {
            SkillDefinition definition = _catalog.FindSkill(id);
            InputActionReference reference = definition != null ? definition.ActivationAction : null;
            InputAction action = reference != null ? reference.action : null;

            if (action == null)
                return "?";

            // Asked for by name through the input service rather than off the action, because
            // GetBindingDisplayString has no idea which hardware the player is on and answers with
            // every binding at once - "4 | Y" on a keyboard, once the pad bindings exist.
            if (_input != null)
                return _input.Display(action.name);

            string display = action.GetBindingDisplayString().ToUpperInvariant();
            return string.IsNullOrWhiteSpace(display) ? "-" : display;
        }

        public string GetActionKeyDisplay(string actionName) =>
            _input != null ? _input.Display(actionName) : "?";

        public void TryActivateSkill(SkillId id) => _skills.TryActivate(id);

        public override void Dispose()
        {
            _upgrades.Changed -= OnUpgradesChanged;
            _skills.Activated -= OnSkillActivated;

            if (_hudHints != null)
                _hudHints.Raised -= OnHintRaised;

            if (_input != null)
                _input.BindingsChanged -= OnBindingsChanged;

            if (_settings != null)
                _settings.Applied -= OnSettingsApplied;

            if (_letters != null)
            {
                _letters.Changed -= OnLettersChanged;
                _letters.ReadingFinished -= OnLettersAttentionRequested;
            }

            base.Dispose();
        }

        // The upgrade service reports the definition that changed (or null for "assume all"); the
        // HUD only cares that something moved, so it re-reads every skill's owned state.
        private void OnUpgradesChanged(UpgradeDefinition _) => SkillsChanged?.Invoke();

        private void OnSkillActivated(SkillId id) => SkillActivated?.Invoke(id);

        private void OnHintRaised(HintId id) => HintRaised?.Invoke(id);

        private void OnBindingsChanged() => BindingsChanged?.Invoke();

        private void OnSettingsApplied(GameSettingsData _) => HintsEnabledChanged?.Invoke();

        private void OnLettersChanged() => LettersChanged?.Invoke();

        private void OnLettersAttentionRequested() => LettersAttentionRequested?.Invoke();
    }
}
