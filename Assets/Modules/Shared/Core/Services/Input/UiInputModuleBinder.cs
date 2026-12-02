using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.SceneManagement;
using Zenject;

namespace Vesolovsky.Core.Services.Input
{
    /// <summary>
    /// Points every scene's UI input module at this game's own copy of the UI actions.
    ///
    /// Unity's stock UI actions bind Navigate to the left stick, <b>the right stick</b> and the
    /// d-pad at once. The right stick is the camera out in the room and the scroll wheel inside a
    /// panel, so left as it is it would drag the menu selection around underneath whatever the
    /// player was actually doing with it. Our copy is the same asset with those four bindings taken
    /// out; nothing else about it differs, so keyboard and mouse behave exactly as before.
    ///
    /// Swapped at runtime rather than assigned in each scene, because the module's asset reference
    /// is a hidden serialised field and re-pointing it by hand in four scenes is four chances to
    /// miss one. The setter re-resolves every action by map and action name, which is why our copy
    /// keeps the map called "UI" and all ten action names unchanged.
    /// </summary>
    public class UiInputModuleBinder : IInitializable, System.IDisposable
    {
        /// <summary>Path under a Resources folder, so no scene or prefab has to carry a reference.</summary>
        private const string AssetResourcePath = "UIControls";

        private InputActionAsset _asset;
        private bool _moduleMissingReported;

        public void Initialize()
        {
            _asset = Resources.Load<InputActionAsset>(AssetResourcePath);

            if (_asset == null)
            {
                Debug.LogError(
                    $"[{nameof(UiInputModuleBinder)}] No input actions found at " +
                    $"Resources/{AssetResourcePath}. Menu navigation falls back to Unity's " +
                    "defaults, where the right stick also moves the selection.");
                return;
            }

            SceneManager.sceneLoaded += OnSceneLoaded;
            Apply();
        }

        public void Dispose()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode) => Apply();

        private void Apply()
        {
            if (_asset == null)
                return;

            // Found by type rather than through EventSystem.currentInputModule: that property is
            // only filled in on the event system's first update, which has not happened yet at the
            // moment a scene reports itself loaded.
            var module = Object.FindObjectOfType<InputSystemUIInputModule>(includeInactive: true);

            if (module == null)
            {
                // Only worth saying once: a scene with no input module at all is not a fault, and
                // repeating it on every load would bury real errors.
                if (!_moduleMissingReported)
                {
                    _moduleMissingReported = true;
                    Debug.LogWarning(
                        $"[{nameof(UiInputModuleBinder)}] Scene " +
                        $"'{SceneManager.GetActiveScene().name}' has no " +
                        $"{nameof(InputSystemUIInputModule)}; its UI keeps Unity's default actions.");
                }

                return;
            }

            if (module.actionsAsset == _asset)
                return;

            module.actionsAsset = _asset;
        }
    }
}
