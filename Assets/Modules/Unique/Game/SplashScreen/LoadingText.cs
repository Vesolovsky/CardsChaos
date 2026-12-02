using UnityEngine;
using Vesolovsky.Core.UISystem.UIComponents;

namespace Vesolovsky
{
    public class LoadingText : MonoBehaviour
    {
        [SerializeField] private VText _text;

        private float _timer = 0.4f;
        private int _currentNumberOfDots = 3;

        private void Update()
        {
            if (_text.isActiveAndEnabled == false) return;

            _timer -= Time.unscaledDeltaTime;
            if (_timer <= 0)
            {
                _timer = 0.4f;
                if(_currentNumberOfDots == 3)
                {
                    _currentNumberOfDots = 0;
                }
                else
                {
                    _currentNumberOfDots++;
                }
                
                _text.SetText($"Loading{GetNumberOfDotsText()}");
            }
        }

        private string GetNumberOfDotsText()
        {
            string dots = "";
            for(int i =  0; i < _currentNumberOfDots; i++)
            {
                dots += ".";
            }
            return dots;
        }
    }
}
