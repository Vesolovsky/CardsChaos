using Vesolovsky.Core.UISystem;
using Vesolovsky.Core.Services.Input;
using Vesolovsky.Core.Services.Settings;

namespace Vesolovsky.Game.Views
{ 
    public interface ISettingsViewModel : IViewModel
    {
        GameSettingsData Draft { get; }
        InputRebindDraft InputDraft { get; }

        /// <summary>The pad's own bindings. Edited on its own tab and applied with everything else.</summary>
        InputRebindDraft GamepadDraft { get; }

        /// <summary>True when the draft (settings or bindings) differs from the applied state.</summary>
        bool HasUnsavedChanges { get; }

        /// <summary>
        /// What one action reads on one kind of hardware, for a row that only reports a control
        /// rather than offering to change it. Answers for actions no draft covers - the ones the
        /// player may not re-bind - which is exactly what those rows are for. Empty when the action
        /// has no binding on that device.
        /// </summary>
        string GetBindingDisplay(string actionName, InputScheme scheme);

        void ResetGeneral();
        void ResetVideo();
        void ResetAudio();
        void ResetInput();

        void ResetGamepadInput();

        void ResetGamepad();
        void Apply();
    }
}
