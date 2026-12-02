using UnityEngine;

namespace Vesolovsky.Game.Interactables
{
    /// <summary>
    /// Makes a light breathe like a flame - candles, the hearth, the cauldron's glow. Smooth noise on
    /// top of the authored intensity, so the light is never still but never strobes either.
    /// Works alongside a <see cref="GlowPulseReaction"/>: the flicker scales whatever intensity the
    /// light has this frame relative to the last.
    /// </summary>
    [RequireComponent(typeof(Light))]
    [AddComponentMenu("CardsChaos/Ambient/Light Flicker")]
    public class LightFlicker : MonoBehaviour
    {
        [Tooltip("How far the intensity wanders, as a fraction of the authored value.")]
        [SerializeField, Range(0f, 1f)] private float amount = 0.25f;

        [Tooltip("How quickly it wanders.")]
        [SerializeField] private float speed = 6f;

        private Light _light;
        private float _seed;
        private float _lastFactor = 1f;

        public void Configure(float flickerAmount, float flickerSpeed)
        {
            amount = flickerAmount;
            speed = flickerSpeed;
        }

        private void Awake()
        {
            _light = GetComponent<Light>();
            _seed = Random.value * 100f;
        }

        private void OnDisable()
        {
            // Hand the light back at its unflickered level.
            if (_light != null && _lastFactor > 0f)
                _light.intensity /= _lastFactor;

            _lastFactor = 1f;
        }

        private void LateUpdate()
        {
            float noise = Mathf.PerlinNoise(_seed, Time.time * speed) * 2f - 1f;
            float factor = 1f + noise * amount;

            _light.intensity = _light.intensity / _lastFactor * factor;
            _lastFactor = factor;
        }
    }
}
