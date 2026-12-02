using UnityEngine;
using UnityEngine.InputSystem;

namespace Vesolovsky.Core.UISystem.UIComponents
{
    /// <summary>
    /// Gives one UI layer a very slow drift, so a screen that never changes still feels like it is
    /// being looked at rather than printed.
    ///
    /// The main menu is drawn in screen space, so there is no camera to move - moving it would
    /// change nothing on screen. What sells the same effect is putting this on two or three layers
    /// with different amplitudes and different phases: the background wanders furthest, the cards
    /// in front of it wander less, and the difference between the two reads as depth. Layers with
    /// the same phase would slide together like one picture and the effect would be lost, which is
    /// why <see cref="phase"/> exists and why it should differ per layer.
    ///
    /// The motion is two sine waves per channel whose periods are in the golden ratio, so the
    /// pattern never comes back round to where it started within a session. No noise texture, no
    /// allocation, and it is exactly reproducible - the same second always looks the same.
    ///
    /// Runs on unscaled time, and writes only the properties whose amplitude is non-zero.
    /// </summary>
    [AddComponentMenu("Vesolovsky/UI/Idle Drift")]
    [RequireComponent(typeof(RectTransform))]
    public class IdleDrift : MonoBehaviour
    {
        [Header("Drift")]
        [Tooltip("How far the layer wanders, in UI units. Small: this is meant to be felt rather " +
                 "than seen. A full-screen background can take more than the content in front of " +
                 "it - that difference is where the depth comes from.")]
        [SerializeField] private Vector2 positionAmplitude = new Vector2(14f, 9f);

        [Tooltip("How far the layer rocks, in degrees. A fraction of one is plenty; past a degree " +
                 "or so a straight edge starts visibly tilting.")]
        [SerializeField] private float rotationAmplitude = 0.3f;

        [Tooltip("How much the layer breathes, as a fraction of its size. 0.004 is a 0.4% swell.")]
        [SerializeField] private float scaleAmplitude = 0.004f;

        [Header("Pace")]
        [Tooltip("Cycles per second of the slowest wave. This wants to be slower than it sounds - " +
                 "at 0.05 one pass takes twenty seconds, which is about right for something the " +
                 "player should never catch in the act.")]
        [SerializeField] private float speed = 0.05f;

        [Tooltip("Offsets this layer's waves from every other layer's. Give each layer its own " +
                 "number - anything will do, they just have to differ - or they all drift as one.")]
        [SerializeField] private float phase = 0f;

        [Header("Bleed")]
        [Tooltip("A constant enlargement applied on top of the authored scale, so a drifting " +
                 "full-screen background never pulls its own edge into view. 0.03 covers the " +
                 "default amplitudes; leave it at zero for anything that is not full-bleed.")]
        [SerializeField] private float oversize = 0f;

        [Header("Mouse")]
        [Tooltip("How far the layer leans towards the cursor, in UI units. Zero is off. Set it on " +
                 "each layer in the same proportion as the drift amplitudes and the parallax " +
                 "carries over to the mouse as well.")]
        [SerializeField] private Vector2 mouseLean = Vector2.zero;

        [Tooltip("How quickly the lean follows the cursor. Lower is heavier.")]
        [SerializeField] private float mouseSmoothing = 3f;

        private RectTransform _rect;

        private Vector2 _authoredPosition;
        private Quaternion _authoredRotation;
        private Vector3 _authoredScale;

        private Vector2 _lean;

        private void Awake()
        {
            _rect = (RectTransform)transform;

            _authoredPosition = _rect.anchoredPosition;
            _authoredRotation = _rect.localRotation;
            _authoredScale = _rect.localScale;
        }

        private void LateUpdate()
        {
            float time = Time.unscaledTime * speed * Mathf.PI * 2f;

            if (positionAmplitude != Vector2.zero || mouseLean != Vector2.zero)
            {
                UpdateLean();

                _rect.anchoredPosition = _authoredPosition + new Vector2(
                    Wave(time, phase) * positionAmplitude.x + _lean.x * mouseLean.x,
                    Wave(time * 0.83f, phase + 11.7f) * positionAmplitude.y + _lean.y * mouseLean.y);
            }

            if (rotationAmplitude != 0f)
            {
                _rect.localRotation = _authoredRotation * Quaternion.Euler(
                    0f, 0f, Wave(time * 0.61f, phase + 23.4f) * rotationAmplitude);
            }

            if (scaleAmplitude != 0f || oversize != 0f)
            {
                float swell = 1f + oversize + Wave(time * 0.47f, phase + 37.1f) * scaleAmplitude;
                _rect.localScale = _authoredScale * swell;
            }
        }

        /// <summary>
        /// Where the cursor sits on screen, as -1 to 1 from the centre, eased so the layer follows
        /// with some weight rather than sticking to the pointer. Held at centre when there is no
        /// mouse, so the layer settles rather than freezing wherever it last was.
        /// </summary>
        private void UpdateLean()
        {
            Vector2 target = Vector2.zero;
            Mouse mouse = Mouse.current;

            if (mouse != null && Screen.width > 0 && Screen.height > 0)
            {
                Vector2 position = mouse.position.ReadValue();

                target = new Vector2(
                    Mathf.Clamp(position.x / Screen.width * 2f - 1f, -1f, 1f),
                    Mathf.Clamp(position.y / Screen.height * 2f - 1f, -1f, 1f));
            }

            _lean = mouseSmoothing > 0f
                ? Vector2.Lerp(_lean, target, 1f - Mathf.Exp(-mouseSmoothing * Time.unscaledDeltaTime))
                : target;
        }

        /// <summary>
        /// Two sines an irrational ratio apart, so the sum has no period the eye can learn. Stays
        /// within -1 to 1.
        /// </summary>
        private static float Wave(float time, float seed)
        {
            return Mathf.Sin(time + seed) * 0.65f
                   + Mathf.Sin(time * 1.618f + seed * 2.4f) * 0.35f;
        }
    }
}
