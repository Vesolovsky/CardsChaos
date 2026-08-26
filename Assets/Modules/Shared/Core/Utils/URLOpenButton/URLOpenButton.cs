using UnityEngine;
using Vesolovsky.Core.UISystem.UIComponents;

namespace Vesolovsky.Core
{
    //TODO: add to the core
    [RequireComponent(typeof(VButton))]
    public class URLOpenButton : MonoBehaviour
    {
        [SerializeField] private string URL = "";

        private VButton _button;

        private void Awake()
        {
            _button = GetComponent<VButton>();
        }

        private void Start()
        {
            _button.Bind(OpenURL);
        }
        // How a page is opened - overlay or browser - is WebLink's business, so every link in the
        // game goes the same way.
        private void OpenURL() => WebLink.Open(URL);
    }
}
