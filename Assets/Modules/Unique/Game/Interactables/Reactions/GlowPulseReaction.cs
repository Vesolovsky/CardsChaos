using PrimeTween;
using UnityEngine;

namespace Vesolovsky.Game.Interactables
{
    /// <summary>
    /// A flare of magic: the listed lights swell and fade back, and the listed renderers' emission
    /// brightens with them - the crystal ball's swirl, the cauldron's flash, the runes on the floor
    /// lighting up. Optionally shifts the colour as it goes, so each click looks a little different.
    ///
    /// Emission is driven through a property block, so the shared material is never touched; the
    /// material must have emission switched on for it to show.
    /// </summary>
    [AddComponentMenu("CardsChaos/Prop Reactions/Glow Pulse")]
    public class GlowPulseReaction : PropReaction
    {
        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

        [Tooltip("Lights that flare. Their authored intensity is the resting level.")]
        [SerializeField] private Light[] lights = new Light[0];

        [Tooltip("Renderers whose emission flares with the lights.")]
        [SerializeField] private Renderer[] glowRenderers = new Renderer[0];

        [Tooltip("Resting emission colour of the glow renderers (HDR).")]
        [ColorUsage(false, true)]
        [SerializeField] private Color restEmission = Color.black;

        [Tooltip("Emission colour at the peak of the flare (HDR).")]
        [ColorUsage(false, true)]
        [SerializeField] private Color peakEmission = Color.white;

        [Tooltip("Light intensity at the peak, as a multiple of each light's resting intensity.")]
        [SerializeField] private float peakIntensityMultiplier = 4f;

        [Tooltip("Hue shift applied to the lights' and the peak's colour on each click (0-1 of the " +
                 "colour wheel). 0 keeps one colour.")]
        [SerializeField] private float hueStepPerClick = 0f;

        [Tooltip("Rise and fall, in seconds.")]
        [SerializeField] private float duration = 1.6f;

        private float[] _restIntensity;
        private Color[] _restLightColor;
        private MaterialPropertyBlock _block;
        private float _hue;
        private Tween _tween;

        public void Configure(Light[] flareLights, Renderer[] renderers, Color rest, Color peak,
            float intensityMultiplier, float hueStep, float seconds)
        {
            lights = flareLights;
            glowRenderers = renderers;
            restEmission = rest;
            peakEmission = peak;
            peakIntensityMultiplier = intensityMultiplier;
            hueStepPerClick = hueStep;
            duration = seconds;
        }

        private void Awake()
        {
            _block = new MaterialPropertyBlock();
            _restIntensity = new float[lights.Length];
            _restLightColor = new Color[lights.Length];

            for (int i = 0; i < lights.Length; i++)
            {
                if (lights[i] == null)
                    continue;

                _restIntensity[i] = lights[i].intensity;
                _restLightColor[i] = lights[i].color;
            }

            Apply(0f);
        }

        public override void Play()
        {
            _tween.Stop();
            _hue = Mathf.Repeat(_hue + hueStepPerClick, 1f);

            // Up fast, down slow - a flare, not a blink.
            _tween = Tween.Custom(this, 0f, 1f, duration, (self, t) =>
            {
                float k = t < 0.2f ? t / 0.2f : 1f - Mathf.SmoothStep(0f, 1f, (t - 0.2f) / 0.8f);
                self.Apply(k);
            }, Ease.Linear);
        }

        private void Apply(float k)
        {
            Color peak = Shift(peakEmission, _hue);
            Color rest = Shift(restEmission, _hue);
            Color emission = Color.Lerp(rest, peak, k);

            foreach (Renderer glow in glowRenderers)
            {
                if (glow == null)
                    continue;

                glow.GetPropertyBlock(_block);
                _block.SetColor(EmissionColorId, emission);
                glow.SetPropertyBlock(_block);
            }

            for (int i = 0; i < lights.Length; i++)
            {
                if (lights[i] == null)
                    continue;

                lights[i].intensity = Mathf.Lerp(_restIntensity[i], _restIntensity[i] * peakIntensityMultiplier, k);
                lights[i].color = Shift(_restLightColor[i], _hue);
            }
        }

        private static Color Shift(Color color, float hue)
        {
            if (hue <= 0f)
                return color;

            Color.RGBToHSV(color, out float h, out float s, out float v);
            Color shifted = Color.HSVToRGB(Mathf.Repeat(h + hue, 1f), s, v, hdr: true);
            shifted.a = color.a;
            return shifted;
        }

        private void OnDisable() => _tween.Stop();
    }
}
