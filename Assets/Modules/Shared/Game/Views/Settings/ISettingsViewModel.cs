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

        void ResetGeneral();
        void ResetVideo();
        void ResetAudio();
        void ResetInput();

        void ResetGamepadInput();

        void ResetGamepad();
        void Apply();
    }
}
