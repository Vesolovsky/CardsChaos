using PrimeTween;
using UnityEngine;

namespace CardsChaos.Cards
{
    /// <summary>
    /// A card's cover, burning away.
    ///
    /// The shell is a hollow copy of the card's own shape wearing the cover art, sitting a fraction
    /// of a millimetre outside the card. The burn shader clips it away pixel by pixel rather than
    /// fading it, so what is behind it shows through the hole - and what is behind it is the
    /// ordinary card, in its ordinary material, which never changed. When the shell is gone the
    /// card is simply there, and this object removes itself.
    ///
    /// Written rather than using the shader pack's own BurnController, for reasons that are about
    /// this game rather than about that script:
    ///
    /// It drives the burn through a <see cref="MaterialPropertyBlock"/>. BurnController reads
    /// <c>renderer.material</c>, which allocates a material per object - here that would be one
    /// allocation and one destruction per card picked up, for a collection of fifteen hundred.
    /// A block on a handful of short-lived objects is the model this project already uses for the
    /// cards in a player's hand.
    ///
    /// And it moves the embers in LOCAL space. BurnController takes the emitter's world position
    /// once and walks it towards a world-space end point, which is right for something burning on
    /// a table and wrong for a card flying into a hand that follows the camera - the embers would
    /// be left behind in mid-air.
    ///
    /// The shader, its material, the particle system and the ember material are all the pack's own.
    /// </summary>
    [AddComponentMenu("CardsChaos/Cards/Card Cover Burn")]
    public class CardCoverBurn : MonoBehaviour
    {
        [Tooltip("The shell wearing the cover. Its material is the pack's burn shader; this is " +
                 "what gets clipped away.")]
        [SerializeField] private Renderer shell;

        [Tooltip("The embers coming off the burning edge. The pack's own system, moved up the " +
                 "card as the burn climbs it.")]
        [SerializeField] private ParticleSystem embers;

        [Tooltip("Where the embers finish, in this object's own space - the card's top edge. The " +
                 "emitter travels from its authored position to here across the burn.")]
        [SerializeField] private Transform endPoint;

        [Tooltip("The float on the burn material that says how far along it is. The pack's shader " +
                 "calls it _burnAmount.")]
        [SerializeField] private string burnProperty = "_burnAmount";

        [Tooltip("Past 1 the last few pixels are still clinging on, so the burn is driven a little " +
                 "beyond it to be sure the shell is gone before it is taken away.")]
        [SerializeField, Min(1f)] private float burnOvershoot = 1.5f;

        [Tooltip("A moment before the embers start, so the first of them come off an edge that " +
                 "is already alight rather than off an untouched card.")]
        [SerializeField, Range(0f, 0.5f)] private float emberStartDelay = 0.08f;

        [Tooltip("How far through the burn the embers stop being emitted. The last of them are " +
                 "still falling as the card appears, which is what carries the effect out.")]
        [SerializeField, Range(0.1f, 1f)] private float emberStopAt = 0.92f;

        private static MaterialPropertyBlock _block;

        private int _burnId;
        private Vector3 _emberStart;

        [System.NonSerialized] private Tween _burn;

        /// <summary>
        /// Starts the burn and takes this object away when it is done. Safe to call on a prefab
        /// instance that was just spawned; everything it needs is on the prefab.
        /// </summary>
        public void Begin(CardHiddenLook look)
        {
            float duration = look.Duration;
            Ease pace = look.Pace;

            if (shell == null)
            {
                Debug.LogError($"[{nameof(CardCoverBurn)}] No shell renderer, so there is nothing " +
                               "to burn. Removing the effect rather than leaving it on the card.",
                               this);
                Destroy(gameObject);
                return;
            }

            _burnId = Shader.PropertyToID(burnProperty);
            _emberStart = embers != null ? embers.transform.localPosition : Vector3.zero;

            // Multipliers rather than values: the pack's own curves and ranges are left alone
            // and simply run faster, thicker or shorter. Read from the look every time, so they
            // can be dragged while the game is running.
            if (embers != null)
            {
                ParticleSystem.MainModule main = embers.main;
                ParticleSystem.EmissionModule emission = embers.emission;

                // Relative to whatever the pack authored, never instead of it. Simulation speed
                // in particular is an absolute value and not a multiplier: the pack sets it to
                // 1.5, and writing a "multiplier" of 1 straight into it quietly slowed the whole
                // system by a third with no way to get the original back. Each burn runs on a
                // fresh instance of the prefab, so the values read here are always the authored
                // ones and multiplying them is exact.
                main.simulationSpeed *= Mathf.Max(0.01f, look.EmberSpeed);
                main.startLifetime = Scale(main.startLifetime, Mathf.Max(0.01f, look.EmberLife));
                emission.rateOverTime = Scale(emission.rateOverTime, Mathf.Max(0f, look.EmberRate));
            }

            SetBurn(0f);
            StopEmbers();

            _burn = Tween.Custom(
                this,
                startValue: 0f,
                endValue: burnOvershoot,
                duration: Mathf.Max(0.01f, duration),
                onValueChange: static (burn, value) => burn.Step(value),
                ease: pace);

            _burn.OnComplete(this, static burn => burn.Finish(), warnIfTargetDestroyed: false);
        }

        /// <summary>
        /// Scales one of the pack's authored curves without changing its shape. Written out per
        /// mode because the convenient "multiplier" properties are not multipliers on a curve
        /// that randomises between two constants - they rewrite the upper bound and leave the
        /// lower one where it was, which silently narrows a range somebody chose.
        /// </summary>
        private static ParticleSystem.MinMaxCurve Scale(ParticleSystem.MinMaxCurve curve, float by)
        {
            switch (curve.mode)
            {
                case ParticleSystemCurveMode.Constant:
                    return new ParticleSystem.MinMaxCurve(curve.constant * by);

                case ParticleSystemCurveMode.TwoConstants:
                    return new ParticleSystem.MinMaxCurve(curve.constantMin * by,
                                                          curve.constantMax * by);

                default:
                    // A real curve keeps its shape; its multiplier is the right handle.
                    ParticleSystem.MinMaxCurve scaled = curve;
                    scaled.curveMultiplier *= by;
                    return scaled;
            }
        }

        private void Step(float value)
        {
            SetBurn(value);

            // Measured against the burn rather than against the clock, so slowing the effect down
            // slows the embers with it and they never run ahead of the edge making them.
            float through = value / Mathf.Max(0.0001f, burnOvershoot);

            if (embers == null)
                return;

            if (through >= emberStartDelay && through < emberStopAt)
            {
                if (!embers.isEmitting)
                    embers.Play();

                embers.transform.localPosition = endPoint != null
                    ? Vector3.Lerp(_emberStart, endPoint.localPosition, through)
                    : _emberStart;
            }
            else if (through >= emberStopAt)
            {
                StopEmbers();
            }
        }

        private void SetBurn(float value)
        {
            // Shared across every card burning at once: the block is only a carrier, read and
            // cleared by SetPropertyBlock on the spot.
            _block ??= new MaterialPropertyBlock();

            shell.GetPropertyBlock(_block);
            _block.SetFloat(_burnId, value);
            shell.SetPropertyBlock(_block);
        }

        private void StopEmbers()
        {
            if (embers != null && embers.isEmitting)
                embers.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        }

        /// <summary>
        /// The shell has gone. The object stays for as long as the last embers are still in the
        /// air - they are the part that carries the effect past the card appearing - and only
        /// then takes itself away.
        /// </summary>
        private void Finish()
        {
            if (shell != null)
                shell.enabled = false;

            StopEmbers();

            if (embers == null)
            {
                Destroy(gameObject);
                return;
            }

            ParticleSystem.MainModule main = embers.main;
            Destroy(gameObject, main.startLifetime.constantMax + main.startDelay.constantMax);
        }

        private void OnDestroy()
        {
            if (_burn.isAlive)
                _burn.Stop();
        }
    }
}
