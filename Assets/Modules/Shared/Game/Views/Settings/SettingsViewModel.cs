using Vesolovsky.Core.UISystem;
using Vesolovsky.Core.Services.Input;
using Vesolovsky.Core.Services.Settings;
using Zenject;

namespace Vesolovsky.Game.Views
{ 
    public class SettingsViewModel : ViewModel, ISettingsViewModel
    {
        private readonly IGameSettingsService _settings;

        // Kept, not just read once in the constructor: the read-only rows on the two input tabs
        // ask it what a control the player cannot move currently reads.
        private readonly IInputActions _inputActions;

        public GameSettingsData Draft { get; private set; }
        public InputRebindDraft InputDraft { get; }
        public InputRebindDraft GamepadDraft { get; }

        // Current returns a fresh defensive copy, so comparing the draft against it tells us whether
        // anything is still waiting to be applied.
        public bool HasUnsavedChanges =>
            !Draft.ValueEquals(_settings.Current)
            || (InputDraft?.IsDirty ?? false)
            || (GamepadDraft?.IsDirty ?? false);

        [Inject]
        public SettingsViewModel(
            IGameSettingsService settings,
            [InjectOptional] IInputActions inputActions)
        {
            _settings = settings;
            _inputActions = inputActions;
            Draft = settings.Current;
            InputDraft = inputActions?.CreateRebindDraft(InputScheme.KeyboardMouse);
            GamepadDraft = inputActions?.CreateRebindDraft(InputScheme.Gamepad);
        }

        public string GetBindingDisplay(string actionName, InputScheme scheme) =>
            _inputActions?.DisplayFor(actionName, scheme) ?? string.Empty;

        /// <summary>
        /// Everything the General tab still owns. The mouse settings moved off it onto the tab that
        /// holds the keyboard bindings, where a player looking for how their mouse behaves will
        /// look - so they reset with that tab rather than with this one.
        /// </summary>
        public void ResetGeneral()
        {
            GameSettingsData defaults = GameSettingsData.CreateDefaults();
            Draft.AutoSave = defaults.AutoSave;
            Draft.AutoSaveIntervalSeconds = defaults.AutoSaveIntervalSeconds;
            Draft.ShowHints = defaults.ShowHints;
            Draft.TranslateCardSetNames = defaults.TranslateCardSetNames;
        }

        public void ResetVideo()
        {
            GameSettingsData defaults = GameSettingsData.CreateDefaults();
            Draft.FieldOfView = defaults.FieldOfView;
            Draft.QualityLevel = defaults.QualityLevel;
            Draft.FullScreenMode = defaults.FullScreenMode;
            Draft.ResolutionWidth = defaults.ResolutionWidth;
            Draft.ResolutionHeight = defaults.ResolutionHeight;
            Draft.RefreshRate = defaults.RefreshRate;
            Draft.VSync = defaults.VSync;
            Draft.FpsLimit = defaults.FpsLimit;
        }

        public void ResetAudio()
        {
            GameSettingsData defaults = GameSettingsData.CreateDefaults();
            Draft.MasterVolume = defaults.MasterVolume;
            Draft.MusicVolume = defaults.MusicVolume;
            Draft.SfxVolume = defaults.SfxVolume;
            Draft.AmbientVolume = defaults.AmbientVolume;
        }

        /// <summary>
        /// The keyboard-and-mouse tab: its bindings and the way the mouse itself behaves. The pad
        /// has the same pairing on its own tab; see <see cref="ResetGamepad"/>.
        /// </summary>
        public void ResetInput()
        {
            GameSettingsData defaults = GameSettingsData.CreateDefaults();

            Draft.MouseSensitivity = defaults.MouseSensitivity;
            Draft.InvertMouseX = defaults.InvertMouseX;
            Draft.InvertMouseY = defaults.InvertMouseY;
            Draft.MouseLook = defaults.MouseLook;
            Draft.WheelSensitivity = defaults.WheelSensitivity;

            InputDraft?.ResetAll();
        }

        /// <summary>Puts every pad binding back to what the game shipped with.</summary>
        public void ResetGamepadInput()
        {
            GamepadDraft?.ResetAll();
        }

        /// <summary>
        /// The pad tab's own reset: the bindings and the four numbers beside them. Separate from
        /// the mouse settings on the General tab, because a player who has tuned one has no reason
        /// to lose the other.
        /// </summary>
        public void ResetGamepad()
        {
            GameSettingsData defaults = GameSettingsData.CreateDefaults();

            Draft.GamepadSensitivity = defaults.GamepadSensitivity;
            Draft.InvertGamepadX = defaults.InvertGamepadX;
            Draft.InvertGamepadY = defaults.InvertGamepadY;
            Draft.GamepadDeadzone = defaults.GamepadDeadzone;
            Draft.Vibration = defaults.Vibration;

            ResetGamepadInput();
        }

        public void Apply()
        {
            // Input and regular settings share the same Apply boundary, but keep separate storage:
            // Input System owns binding override JSON, while this service owns the settings JSON.
            InputDraft?.Apply();
            GamepadDraft?.Apply();
            _settings.Apply(Draft);
            Draft = _settings.Current;
        }

        public override void Dispose()
        {
            InputDraft?.Dispose();
            GamepadDraft?.Dispose();
            base.Dispose();
        }

    }
}
