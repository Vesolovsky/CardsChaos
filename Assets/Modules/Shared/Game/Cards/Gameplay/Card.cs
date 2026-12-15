using System.Collections;
using PrimeTween;
using UnityEngine;
using Vesolovsky.Core.Audio;
using Zenject;

namespace CardsChaos.Cards
{
    [RequireComponent(typeof(BoxCollider))]
    [RequireComponent(typeof(MeshFilter))]
    [RequireComponent(typeof(MeshRenderer))]
    [AddComponentMenu("CardsChaos/Card")]
    public class Card : MonoBehaviour
    {
        [SerializeField] private Color hoverColor = Color.white;

        // Only the rim sweeps the silhouette outwards, and its widest lateral component is
        // cos(18 degrees), so the ring on screen is a touch narrower than this number.
        [SerializeField] private float hoverWidth = 0.002f;

        [Tooltip("Smoothness while the card is in hand. The material value is restored on release.")]
        [SerializeField] private float heldSmoothness = 0f;

        [Tooltip("Texture LOD correction used only while the card is held or inspected. -0.415 " +
                 "compensates for importing a 3:2 source into the next power-of-two height; " +
                 "resting cards keep the material default of zero.")]
        [SerializeField, Range(-1f, 0f)] private float closeViewMipBias = -0.415f;

        [Tooltip("A conservative five-tap sharpen used only while this card is inspected. It is " +
                 "bounded in the shader and fades out at steep viewing angles to avoid halos " +
                 "and shimmer. Zero disables it completely.")]
        [SerializeField, Range(0f, 0.35f)] private float inspectSharpen = 0.18f;

        [Header("Inspect")]
        [Tooltip("Material look while this card is held up for inspection. CardSetBuilder " +
                 "writes these per variant from the measured brightness of the face, so " +
                 "edits here are overwritten by the next Build All Card Sets - retune the " +
                 "luminance constants in the builder instead.")]
        [SerializeField] private float inspectSmoothness = 0.5f;
        [SerializeField] private float inspectMetallic = 0.845f;

        [Tooltip("Perceived brightness of the face, 0 to 1, measured from the artwork at build " +
                 "time. Written by the same pass as the two values above; the close-up lighting " +
                 "reads it so a pale card is not lit as hard as a dark one.")]
        [SerializeField, Range(0f, 1f)] private float faceLuminance = 0.5f;

        private static readonly int SmoothnessId = Shader.PropertyToID("_Smoothness");
        private static readonly int MetallicId = Shader.PropertyToID("_Metallic");
        private static readonly int MipBiasId = Shader.PropertyToID("_MipBias");
        private static readonly int InspectSharpenId = Shader.PropertyToID("_InspectSharpen");
        private static readonly int GrayscaleId = Shader.PropertyToID("_Grayscale");
        private static readonly int EnvOcclusionId = Shader.PropertyToID("_EnvOcclusion");
        private static readonly int InspectFillId = Shader.PropertyToID("_InspectFill");
        private static readonly int GlossReductionId = Shader.PropertyToID("_CardGlossReduction");

        // Held (and piled) cards ride right in front of the camera and would otherwise clip into the
        // furniture. When a layer of this name exists they are moved onto it so an overlay camera can
        // draw them over the world; if the layer is absent the move is skipped and nothing changes.
        private const string HeldLayerName = "HeldCard";

        // A thrown card is thin and moving fast at a table of other thin cards - exactly the case
        // speculative contacts were found to tunnel through (see CardSetBuilder). Continuous
        // Dynamic sweeps instead, and it costs next to nothing here: only the handful of cards in
        // flight are simulated at all, since cards at rest have no Rigidbody.
        private const CollisionDetectionMode FlightCollision =
            CollisionDetectionMode.ContinuousDynamic;

        // Keep runtime-created bodies identical to the old authored Rigidbody. These values are
        // deliberately applied in one place so editor placement and runtime throws use the same
        // thin-card solver setup.
        private const float BodyMass = 0.005f;
        private const float BodyDrag = 0f;
        private const float BodyAngularDrag = 0.05f;
        private const int BodySolverIterations = 16;
        private const int BodySolverVelocityIterations = 4;
        private const float BodyMaxDepenetrationVelocity = 1f;

        // A card in flight touches down, then bounces and slides through a few more contacts before
        // it settles. Only the first contact hard enough to be heard gets a sound, so one throw is
        // one thwack rather than a rattle of every scrape on the way to rest. Tuned to the light,
        // slow thrown card; smaller taps (a card nudging another as it beds in) stay silent.
        private const float LandImpactSpeed = 0.25f;

        private IAudioService _audioService;

        private Rigidbody _body;
        private BoxCollider _collider;
        private MeshFilter _meshFilter;
        private MeshRenderer _renderer;
        private MaterialPropertyBlock _propertyBlock;

        // The card's own material, captured before anything can swap it for the grey twin, so the
        // way back is always the asset the prefab was authored with.
        private Material _authoredMaterial;
        private System.IDisposable _heldArtworkMipRequest;

        // The layer the card was authored on, restored whenever it leaves the hand.
        private int _defaultLayer;

        // The rendering layers the card was authored with, restored when the close-up ends. A
        // separate idea from the layer above: that one decides which camera draws the card, this
        // one decides which lights are allowed to reach it.
        private uint _defaultRenderingLayerMask;

        // How the card picks up reflections, restored when the close-up ends. See ApplyLightLayer.
        private UnityEngine.Rendering.ReflectionProbeUsage _defaultReflectionProbeUsage;

        // How a card in the player's hands is lit. One shared set of numbers for the whole room
        // rather than a copy on each of 1,500 prefabs, and optional like everything else injected
        // here: without it a card simply lights the way it did before any of this existed.
        private CardInspectSettings _closeUp;

        // How a hidden card looks and how it turns over. Optional like the rest of what is
        // injected here: without it a card can never be hidden, which is exactly what every
        // save that is not playing the hidden-card challenge wants.
        private CardHiddenLook _hiddenLook;

        // Set while the card is lying in the room with its face hidden. Not a visual flag the
        // shading pass can overrule - it is the stronger of the two, because the floor's grey wash
        // says "the album already has this one", which is the very thing being withheld.
        private bool _hidden;

        // Raised by AttachTo when a hidden card enters the hand, and spent by the hand when it
        // starts the flight. Two steps because the card knows it has been uncovered before anybody
        // knows how long the flight will take.
        [System.NonSerialized] private bool _revealPending;

        // Whether the player has had this card in their hands. One way only, and the reason the
        // hiding pass is safe to re-state for the whole room: a known card refuses to go back
        // under. NonSerialized like the rest of this - it is rebuilt from the save on load, and a
        // value surviving an edit-to-play reload would be a lie about a different session.
        [System.NonSerialized] private bool _known;

        // Waits for the card's own face to finish streaming in before the dissolve starts, so it
        // never turns over into a blurry card.
        [System.NonSerialized] private Coroutine _revealWait;

        // The burning cover currently over this card, while there is one. Only a handle for
        // telling whether the card is still turning over; the effect owns its own lifetime.
        [System.NonSerialized] private CardCoverBurn _burn;

        private Tween _positionTween;
        private Tween _rotationTween;
        // Runs only while a card is falling, and only ever for the handful in flight at once. It
        // waits for the body to fall asleep and then freezes it out of the simulation for good.
        private Coroutine _settleWatch;
        private Coroutine _restingBodyRemoval;

        // Cleared each time the card enters flight and set once the landing sound has played, so a
        // single flight only ever produces one impact sound however many contacts it bounces through.
        private bool _landSoundPlayed;

        // Height the current fall began at - the reference CardFallRecovery measures "fell out of
        // the level" against. Reset every time the card enters flight.
        private Vector3 _flightStart;

        public bool IsHeld { get; private set; }

        public bool IsInspected { get; private set; }

        /// <summary>
        /// Whether this card is drawn drained of colour while it is in hand - how a copy the player
        /// has already filed away is told apart from a card still worth keeping. Set from outside
        /// (see the duplicate service) and deliberately ignored while the card is inspected: a card
        /// held up close is being read, and the artwork is the point.
        /// </summary>
        public bool IsShaded { get; private set; }

        /// <summary>
        /// Whether this card is drawn drained of colour while it lies in the room - how a card whose
        /// album slot is already filled is picked out from across the floor, once "They sense
        /// more..." is claimed. The room's counterpart to <see cref="IsShaded"/>, and driven from
        /// outside by the floor shading service.
        ///
        /// The two never overlap: a card in hand is not on the floor, and picking one up clears
        /// this on the spot rather than waiting for the next pass.
        /// </summary>
        public bool IsFloorShaded { get; private set; }

        /// <summary>
        /// The house of cards this card was placed into, if any. Set by <see cref="CardHouse"/> and
        /// read by the hand on pickup, so lifting one card off a standing house brings the rest of
        /// it down. Runtime-only - never serialized - and cleared once the house has come down.
        /// </summary>
        public CardHouse House { get; set; }

        public float FaceLuminance => faceLuminance;

        public Mesh OutlineMesh => _meshFilter != null ? _meshFilter.sharedMesh : null;

        public MeshRenderer OutlineRenderer => _renderer;

        public Color OutlineColor => hoverColor;

        public float OutlineWidth => hoverWidth;

        /// <summary>
        /// Which card this is - set, number, face. Cached because the album asks every card in
        /// hand for it every time it redraws the pile.
        /// </summary>
        public CardIdentity Identity { get; private set; }

        private void Awake()
        {
            _body = GetComponent<Rigidbody>();
            _collider = GetComponent<BoxCollider>();
            _meshFilter = GetComponent<MeshFilter>();
            _renderer = GetComponent<MeshRenderer>();
            Identity = GetComponent<CardIdentity>();
            _defaultLayer = gameObject.layer;
            _defaultRenderingLayerMask = _renderer != null ? _renderer.renderingLayerMask : 1u;
            _defaultReflectionProbeUsage = _renderer != null
                ? _renderer.reflectionProbeUsage
                : UnityEngine.Rendering.ReflectionProbeUsage.BlendProbes;
            _authoredMaterial = _renderer != null ? _renderer.sharedMaterial : null;

            // Joined here, left in OnDestroy: the registry is how the room answers "does this card
            // have a second copy", which is what a duplicate box will and will not take.
            CardRegistry.Add(this);
        }

        // Optional: scene-placed cards are injected by the SceneContext and factory-spawned cards by
        // the container. A card that somehow misses injection simply plays no landing sound rather
        // than erroring - the sound is a flourish, never load-bearing.
        [Inject]
        private void Inject(
            [InjectOptional] IAudioService audioService,
            [InjectOptional] CardInspectSettings closeUp,
            [InjectOptional] CardHiddenLook hiddenLook)
        {
            _audioService = audioService;
            _closeUp = closeUp;
            _hiddenLook = hiddenLook;
        }

        private void Start()
        {
            // Runtime spawns enter flight explicitly through BeginFlight. Keep this fallback for
            // intentionally-authored dynamic cards, but do not restart a watch the factory already
            // created between Awake and this first frame. A legacy authored kinematic body is
            // retired here; a card already attached to the hand must retain its kinematic body.
            if (_body == null || _settleWatch != null || IsHeld)
                return;

            if (_body.isKinematic)
                EnterResting();
            else
                BeginFlight();
        }

        public void SetInspected(bool inspected)
        {
            if (IsInspected == inspected)
                return;

            // Held up to be read, the card is the whole subject - and the close-up aims its lamps
            // using the real face's measured brightness, which would be wrong for a cover. So the
            // turn finishes here rather than playing out under the reading light.
            if (inspected)
                FinishReveal();

            IsInspected = inspected;
            ApplyMaterialOverrides();
        }

        /// <summary>
        /// Raised when the grey wash goes on or off, so a second view of the same card - the album
        /// draws the hand as a flat pile of its own - can follow the room's card rather than work
        /// the rule out again for itself.
        /// </summary>
        public event System.Action<Card> ShadedChanged;

        /// <summary>Turns the in-hand grey wash on or off. See <see cref="IsShaded"/>.</summary>
        public void SetShaded(bool shaded)
        {
            if (IsShaded == shaded)
                return;

            IsShaded = shaded;
            ApplyMaterialOverrides();
            ShadedChanged?.Invoke(this);
        }

        /// <summary>
        /// Turns the on-the-floor grey wash on or off. See <see cref="IsFloorShaded"/>.
        ///
        /// Unlike the in-hand wash this swaps the material rather than pushing a property block:
        /// hundreds of cards can be greyed at once, and a property block on each of them would cost
        /// the room its batching. See <see cref="CardGreyMaterials"/>.
        /// </summary>
        public void SetFloorShaded(bool shaded)
        {
            if (IsFloorShaded == shaded)
                return;

            IsFloorShaded = shaded;
            ApplyFloorMaterial();
        }

        /// <summary>
        /// Whether this card is lying in the room with its face hidden, in a game being played as
        /// the hidden-card challenge. A hidden card shows one cover shared by the whole room, the
        /// same image whichever way up it landed, and gives away nothing about which card it is.
        /// </summary>
        public bool IsHidden => _hidden;

        /// <summary>
        /// Whether the player has had this card in their hands, and so knows what it is. One way
        /// only: a card that has been turned over stays turned over for the rest of the game, in
        /// the room, in a box, and across saving and loading.
        /// </summary>
        public bool IsKnown => _known;

        /// <summary>
        /// Records that this card is already known without animating anything - how a save puts
        /// the room back the way the player left it. Hiding is refused from here on, so the pass
        /// that hides the room can simply state its rule for every card and let the known ones
        /// decline.
        /// </summary>
        public void MarkKnown()
        {
            _known = true;
            SetHidden(false);
        }

        /// <summary>
        /// Whether the card is in the middle of turning over. Brief - a third of a second - but
        /// worth asking about, because for that moment the card is wearing its real artwork while
        /// still reading as hidden, and anything that draws the face another way would spoil it.
        /// </summary>
        public bool IsRevealing => _burn != null || _revealWait != null || _revealPending;

        /// <summary>
        /// Hides this card's face, or gives it back. Goes through the same single material writer
        /// the floor's grey wash uses, so there is exactly one place deciding what a card in the
        /// room is wearing and the two can never fight over the renderer.
        /// </summary>
        public void SetHidden(bool hidden)
        {
            // Nothing puts a card the player has already held back under the cover. Refused here
            // rather than guarded at every call site, so the room-wide pass can state its rule for
            // every card and the known ones simply decline.
            if (hidden && _known)
                return;

            if (_hidden == hidden)
                return;

            _hidden = hidden;
            ApplyFloorMaterial();
        }

        public void AttachTo(Transform parent)
        {
            // Picking a card up is what uncovers it, and this is the one road into the hand -
            // the ordinary pickup, the magnet, peeling one off the duplicates box, taking one back
            // out of the album and restoring a saved hand all arrive here. So the card stops being
            // hidden now, and the turn is left pending for whoever is about to fly it over.
            //
            // The swap back to the real artwork and the reveal starting at zero happen inside this
            // one call, before anything is drawn, so there is no frame in which the face is up and
            // the dissolve has not begun.
            _revealPending = _hidden;

            _known = true;

            // Deliberately still covered. Uncovering here is what made the reveal play out
            // backwards: the card arrived showing its real face, turned into the question mark
            // when the shell finally appeared, and only then burned. It stays hidden for the
            // whole flight and is uncovered in the same call that puts the burning shell in
            // front of it, so the swap is never drawn.

            // Off the floor and into the hand, where the in-hand wash decides the colour instead.
            // Cleared here rather than left to the next shading pass so there is no frame in which
            // a grey card is fanned out in front of the camera.
            SetFloorShaded(false);

            // Picked up before it had settled, the card must not freeze itself while in hand.
            StopSettleWatch();

            Rigidbody body = EnsureBody();

            IsHeld = true;
            RequestHeldArtworkMip();
            ApplyMaterialOverrides();

            // A card grabbed before it settled is still in a continuous mode, which is illegal on
            // a kinematic body - drop it to Discrete before freezing.
            body.collisionDetectionMode = CollisionDetectionMode.Discrete;
            body.isKinematic = true;
            body.useGravity = false;
            // Stays in the physics scene, but as a trigger. The mouse has to be able to find a
            // card in hand in order to select it, while a solid collider riding along in front
            // of the camera would shove the cards on the floor aside as the player walks.
            body.detectCollisions = true;
            _collider.isTrigger = true;
            // The hand drives the transform directly from Update. Leaving interpolation on
            // would have the body keep writing its own one-step-old pose over the tween,
            // which shows up as a card twitching in place.
            body.interpolation = RigidbodyInterpolation.None;

            transform.SetParent(parent, worldPositionStays: true);
        }

        public void MoveTo(Vector3 localPosition, Quaternion localRotation, float duration, Ease ease)
        {
            StopTweens();

            if (duration <= 0f)
            {
                transform.SetLocalPositionAndRotation(localPosition, localRotation);
                return;
            }

            // A relayout re-issues every slot, so most cards are asked to move to where they
            // already are. Those tweens animate nothing, spend a tween slot and make
            // PrimeTween warn about a redundant end value.
            if (transform.localPosition != localPosition)
                _positionTween = Tween.LocalPosition(transform, localPosition, duration, ease);

            if (transform.localRotation != localRotation)
                _rotationTween = Tween.LocalRotation(transform, localRotation, duration, ease);
        }

        /// <summary>
        /// Same as <see cref="MoveTo"/>, but bulged out along the way by <paramref name="arc"/>.
        ///
        /// Used by the card cycling from one end of the pile to the other: taken in a straight
        /// line it would slide through every card it is meant to be passing, and the whole point
        /// of the move is watching where the card went.
        /// </summary>
        public void ArcTo(Vector3 localPosition, Quaternion localRotation, Vector3 arc,
            float duration, Ease ease)
        {
            StopTweens();

            if (duration <= 0f)
            {
                transform.SetLocalPositionAndRotation(localPosition, localRotation);
                return;
            }

            Vector3 start = transform.localPosition;
            Vector3 control = (start + localPosition) * 0.5f + arc;
            Transform cardTransform = transform;

            // Quadratic bezier. The control point is only ever approached, never reached, so the
            // swing reads as softer than the offset suggests.
            _positionTween = Tween.Custom(0f, 1f, duration, t =>
            {
                float inverse = 1f - t;

                cardTransform.localPosition = inverse * inverse * start
                                              + 2f * inverse * t * control
                                              + t * t * localPosition;
            }, ease);

            if (transform.localRotation != localRotation)
                _rotationTween = Tween.LocalRotation(transform, localRotation, duration, ease);
        }

        /// <summary>
        /// Flies to a local pose on a quadratic arc and adds a temporary local tilt that is exactly
        /// zero at both ends. Unlike a physics throw this is deterministic and always lands flush;
        /// it is intended for transfers into authored slots such as a card container.
        ///
        /// <paramref name="turns"/> spins the card about its parent's upright axis on the way, the
        /// way a card sailing into place turns as it goes. Whole turns are the point: the spin is
        /// back where it started on landing, so it cannot leave the card square-but-backwards.
        /// </summary>
        public void FlyTo(
            Vector3 localPosition,
            Quaternion localRotation,
            Vector3 arc,
            Vector3 flourishEuler,
            float duration,
            Ease ease,
            int turns = 0)
        {
            StopTweens();

            if (duration <= 0f)
            {
                transform.SetLocalPositionAndRotation(localPosition, localRotation);
                return;
            }

            Vector3 startPosition = transform.localPosition;
            Quaternion startRotation = transform.localRotation;
            Transform cardTransform = transform;

            float spinDegrees = turns * 360f;

            // PrimeTween supplies the eased 0..1 value. The sine envelope gives the card a little
            // character in mid-air, then mathematically removes the extra tilt before it lands.
            _positionTween = Tween.Custom(0f, 1f, duration, t =>
            {
                cardTransform.localPosition = FlightPoint(startPosition, localPosition, arc, t);

                Quaternion directRotation = Quaternion.Slerp(startRotation, localRotation, t);
                float flourish = Mathf.Sin(t * Mathf.PI);
                Quaternion rotation = directRotation * Quaternion.Euler(flourishEuler * flourish);

                // Applied on the parent's side of the product, so the card turns about the slot's
                // upright axis - flat and face-up throughout - rather than tumbling end over end.
                cardTransform.localRotation = spinDegrees == 0f
                    ? rotation
                    : Quaternion.AngleAxis(spinDegrees * t, Vector3.up) * rotation;
            }, ease);
        }

        /// <summary>
        /// Where <see cref="FlyTo"/> puts the card at <paramref name="t"/> of the way through, in
        /// the same local space. Public so a caller can look along the path before committing to it
        /// - checking a curve the card does not actually follow would be worse than not checking.
        /// </summary>
        public static Vector3 FlightPoint(Vector3 start, Vector3 end, Vector3 arc, float t)
        {
            // Quadratic bezier. The control point is only ever approached, never reached, so the
            // sweep reads as softer than the offset suggests.
            Vector3 control = (start + end) * 0.5f + arc;
            float inverse = 1f - t;

            return inverse * inverse * start + 2f * inverse * t * control + t * t * end;
        }

        public void Release(Vector3 velocity, Vector3 angularVelocity)
        {
            StopTweens();

            bool wasShaded = IsShaded;
            IsHeld = false;
            IsInspected = false;
            IsShaded = false;
            ReleaseHeldArtworkMip();
            ApplyMaterialOverrides();

            if (wasShaded)
                ShadedChanged?.Invoke(this);

            transform.SetParent(null, worldPositionStays: true);

            BeginFlight();
            _body.velocity = velocity;
            _body.angularVelocity = angularVelocity;
            // It has been kinematic the whole time it sat in hand; without this the throw would
            // not take hold until physics next chose to wake the body on its own.
            _body.WakeUp();
        }

        /// <summary>
        /// Puts the body back into the simulation under the settings a falling card wants and
        /// starts watching for it to come to rest. Shared by a thrown card and by one that begins
        /// life in the air.
        /// </summary>
        public void BeginFlight()
        {
            Rigidbody body = EnsureBody();

            // A fresh flight is allowed one landing sound again.
            _landSoundPlayed = false;
            _flightStart = transform.position;

            body.detectCollisions = true;
            body.useGravity = true;
            body.isKinematic = false;
            _collider.isTrigger = false;
            // Set only once the body is dynamic again - a continuous mode is illegal on a
            // kinematic body and Unity warns if it is written while one still is.
            body.collisionDetectionMode = FlightCollision;
            body.interpolation = RigidbodyInterpolation.Interpolate;

            BeginSettleWatch();
        }

        /// <summary>
        /// Freezes the card where it stands without waiting for it to settle, for cards laid out by
        /// hand that are already at rest. Spares the scene hundreds of bodies waking on load only
        /// to fall straight back asleep.
        /// </summary>
        public void FreezeInPlace()
        {
            StopSettleWatch();

            // The save lays cards back where they were. One an older build lost below the floor
            // would be laid back there too, out of reach for good - so it is returned instead.
            // Left where it is when the level offers nowhere to put it - dropping it again from
            // the same spot would only lose it again.
            if (House == null && CardFallRecovery.IsLostAtRest(this) &&
                CardFallRecovery.TryGetReturnPoint(this, out Vector3 returnPoint))
            {
                ReturnToLevel(returnPoint, transform.position);
                BeginFlight();
                return;
            }

            EnterResting();
        }

        /// <summary>
        /// Lifts the card into the hovering state the Levitate skill drives: a kinematic body with
        /// no gravity, its settle watch stopped so it will not freeze itself while it floats, and a
        /// still-solid (non-trigger) collider so the ordinary floor pickup can take it out of the
        /// air. The caller owns the transform from here - the rise and the turn to the camera - the
        /// same way the hand drives a held card. Picking the card up (<see cref="AttachTo"/>) or
        /// letting it drop (<see cref="BeginFlight"/>) both take it back out of this state.
        /// </summary>
        public void BeginLevitate()
        {
            StopTweens();
            StopSettleWatch();

            Rigidbody body = EnsureBody();

            // Same order AttachTo uses: step off any continuous mode before going kinematic, since a
            // continuous mode is illegal on a kinematic body and Unity warns if one is left on it.
            body.collisionDetectionMode = CollisionDetectionMode.Discrete;
            body.isKinematic = true;
            body.useGravity = false;
            body.detectCollisions = true;
            // The transform is driven straight from Update (see LevitatingCard); interpolation would
            // fight that by writing its own one-step-old pose over it, the same twitch AttachTo avoids.
            body.interpolation = RigidbodyInterpolation.None;

            // Unlike a held card this stays a solid collider, not a trigger: it is still a card lying
            // in the room that the cursor picks up in the ordinary way, only raised off the table.
            _collider.isTrigger = false;
        }

        /// <summary>
        /// Forces the card back to the plain resting state - no body, solid non-trigger collider,
        /// not held or inspected, no leftover physics material - from whatever state it is in.
        /// Used to rebuild a collapsed house of cards for testing; unlike <see cref="FreezeInPlace"/>
        /// it also releases a held card and clears the slick material a collapse left behind.
        /// </summary>
        public void ResetToFrozen()
        {
            StopTweens();
            StopSettleWatch();

            if (_restingBodyRemoval != null)
            {
                StopCoroutine(_restingBodyRemoval);
                _restingBodyRemoval = null;
            }

            bool wasShaded = IsShaded;
            IsHeld = false;
            IsInspected = false;
            IsShaded = false;
            ReleaseHeldArtworkMip();
            ApplyMaterialOverrides();

            if (wasShaded)
                ShadedChanged?.Invoke(this);

            if (_collider != null)
            {
                _collider.isTrigger = false;
                _collider.sharedMaterial = null;
            }

            if (_body != null)
            {
                if (Application.isPlaying)
                    Destroy(_body);
                else
                    DestroyImmediate(_body);

                _body = null;
            }
        }

        /// <summary>
        /// Takes a card out of the simulation once it has come to rest. Its BoxCollider remains as
        /// an immovable static collider; only the few cards in flight retain a Rigidbody.
        /// </summary>
        private void EnterResting()
        {
            _settleWatch = null;

            if (_restingBodyRemoval != null)
            {
                StopCoroutine(_restingBodyRemoval);
                _restingBodyRemoval = null;
            }

            _collider.isTrigger = false;
            if (_body == null)
                return;

            Rigidbody body = _body;
            body.interpolation = RigidbodyInterpolation.None;
            // Step down off the continuous mode before freezing: it is illegal on a kinematic body.
            body.collisionDetectionMode = CollisionDetectionMode.Discrete;

            if (!body.isKinematic)
            {
                body.velocity = Vector3.zero;
                body.angularVelocity = Vector3.zero;
            }

            // Freeze immediately so the card cannot get one final physics step. Removing the body
            // is delayed through the interaction frame: if the player grabs this card in Update,
            // EnsureBody cancels the removal and safely reuses the already configured body.
            body.isKinematic = true;
            body.useGravity = false;

            if (Application.isPlaying && isActiveAndEnabled)
                _restingBodyRemoval = StartCoroutine(RemoveRestingBody(body));
            else
                RemoveRestingBodyImmediately(body);
        }

        private IEnumerator RemoveRestingBody(Rigidbody body)
        {
            yield return null;
            _restingBodyRemoval = null;

            if (body != null && _body == body && !IsHeld && body.isKinematic)
                RemoveRestingBodyImmediately(body);
        }

        private void RemoveRestingBodyImmediately(Rigidbody body)
        {
            if (_body == body)
                _body = null;

            if (Application.isPlaying)
                Destroy(body);
            else
                DestroyImmediate(body);
        }

        /// <summary>
        /// Returns the card's physics body, creating and tuning one only when the card is about to
        /// be held or simulated. Resting cards intentionally have only a static BoxCollider.
        /// </summary>
        public Rigidbody EnsureBody()
        {
            if (_restingBodyRemoval != null)
            {
                StopCoroutine(_restingBodyRemoval);
                _restingBodyRemoval = null;
            }

            if (_body == null)
                _body = GetComponent<Rigidbody>();

            if (_body == null)
            {
                _body = gameObject.AddComponent<Rigidbody>();
                // A newly added body starts in the cheapest safe state. BeginFlight opts it into
                // dynamics immediately when needed; AttachTo keeps it kinematic for hand motion.
                _body.collisionDetectionMode = CollisionDetectionMode.Discrete;
                _body.interpolation = RigidbodyInterpolation.None;
                _body.useGravity = false;
                _body.isKinematic = true;
            }

            _body.mass = BodyMass;
            _body.drag = BodyDrag;
            _body.angularDrag = BodyAngularDrag;
            _body.solverIterations = BodySolverIterations;
            _body.solverVelocityIterations = BodySolverVelocityIterations;
            _body.maxDepenetrationVelocity = BodyMaxDepenetrationVelocity;
            return _body;
        }

        private void RecoverFromFall()
        {
            Vector3 lostAt = transform.position;

            // Last resort when the level offers no box to return to: the spot the fall began - the
            // player's hand for a thrown card - which was in the room by definition.
            if (!CardFallRecovery.TryGetReturnPoint(this, out Vector3 target))
                target = _flightStart;

            ReturnToLevel(target, lostAt);

            if (_body != null)
            {
                _body.velocity = Vector3.zero;
                _body.angularVelocity = Vector3.zero;
                _body.WakeUp();
            }

            _flightStart = target;
            _landSoundPlayed = false;
        }

        /// <summary>
        /// Moves a card that left the level back to <paramref name="target"/>, lying flat at a
        /// random turn, face up, so it drops and settles like a card that was just put down.
        /// </summary>
        private void ReturnToLevel(Vector3 target, Vector3 lostAt)
        {
            StopTweens();

            // The face points along +Z, so pitch -90 lays the card face up (as CardSpawner does).
            Quaternion flat = Quaternion.Euler(-90f, Random.Range(0f, 360f), 0f);
            transform.SetParent(null, worldPositionStays: true);
            transform.SetPositionAndRotation(target, flat);

            if (_body != null)
            {
                _body.position = target;
                _body.rotation = flat;
            }

            Debug.LogWarning($"[{nameof(Card)}] '{name}' fell out of the level at {lostAt}; " +
                             $"returned to {target}.", this);
        }

        private void BeginSettleWatch()
        {
            StopSettleWatch();

            if (isActiveAndEnabled)
                _settleWatch = StartCoroutine(FreezeWhenAsleep());
        }

        private void StopSettleWatch()
        {
            if (_settleWatch == null)
                return;

            StopCoroutine(_settleWatch);
            _settleWatch = null;
        }

        private IEnumerator FreezeWhenAsleep()
        {
            var step = new WaitForFixedUpdate();

            // PhysX reports a body asleep only after it has held still for a stretch, so this
            // fires when the card has genuinely come to rest rather than between two bounces.
            while (_body != null && !_body.IsSleeping())
            {
                // A card that slipped through the floor never falls asleep - it just keeps
                // falling. Put it back in the room and let this same watch see it settle there.
                if (CardFallRecovery.IsLostInFlight(this, _flightStart.y))
                    RecoverFromFall();

                yield return step;
            }

            if (_body != null)
                EnterResting();
        }

        /// <summary>
        /// Puts held (and piled) cards on the <see cref="HeldLayerName"/> layer and every other card
        /// back on the layer it was authored with. Paired with an overlay camera that renders only
        /// that layer with the depth buffer cleared, this is what draws a card in hand over the room
        /// instead of letting the furniture clip through it. Held state is the trigger, so it rides
        /// along with the material overrides and cannot drift from them. Purely a rendering move that
        /// does nothing while the layer is absent, so the game plays identically until it is set up.
        /// </summary>
        private void ApplyRenderLayer()
        {
            int heldLayer = LayerMask.NameToLayer(HeldLayerName);
            if (heldLayer < 0)
                return;

            int target = IsHeld ? heldLayer : _defaultLayer;
            if (gameObject.layer != target)
                gameObject.layer = target;
        }

        /// <summary>
        /// Moves the card onto the close-up's rendering layer for as long as it is in the player's
        /// hands - held or inspected - and back onto the one it was authored with afterwards.
        ///
        /// This is what makes a card in hand look the same wherever the player is standing. A card
        /// in hand is pinned at a fixed angle to the camera, so as the player turns, the card turns
        /// with them underneath lights that do not: the key light slides across its face, and the
        /// room's shadows slide over it as well. Off the room's layer none of that reaches it any
        /// more, and what replaces it - the two lamps at the camera, and a flat fill - is carried
        /// along with the player and cannot change as they turn.
        ///
        /// Costs nothing: the mask is a per-draw constant, so unlike swapping a material it leaves
        /// the SRP Batcher alone. It is also inert unless a URP asset has Use Rendering Layers on.
        /// </summary>
        private void ApplyLightLayer()
        {
            if (_renderer == null)
                return;

            bool closeUp = (IsHeld || IsInspected) && _closeUp != null;

            uint target = closeUp
                ? 1u << _closeUp.RenderingLayer
                : _defaultRenderingLayerMask;

            if (_renderer.renderingLayerMask != target)
                _renderer.renderingLayerMask = target;

            // Rendering layers keep the room's lamps off a card in hand, but not the room's
            // reflection probes, which are picked by where the card is rather than by its layers.
            // A room with baked, box-projected probes - level 2 has one per room - then decided
            // how bright the close-up was by where the player stood: a card held up in a dark
            // corner, or outside a probe's box, reflected a black cubemap and read black. Off
            // hands it the scene's default reflection instead, the same one everywhere and the
            // same one a room without probes (level 1) always gave it.
            UnityEngine.Rendering.ReflectionProbeUsage usage = closeUp
                ? UnityEngine.Rendering.ReflectionProbeUsage.Off
                : _defaultReflectionProbeUsage;

            if (_renderer.reflectionProbeUsage != usage)
                _renderer.reflectionProbeUsage = usage;
        }

        /// <summary>
        /// Points the renderer at the grey twin of its material, or back at the authored one. The
        /// comparison keeps a re-assert from dirtying the renderer, which is what lets the shading
        /// pass simply state the answer for every card rather than work out which ones moved.
        /// </summary>
        private void ApplyFloorMaterial()
        {
            if (_renderer == null || _authoredMaterial == null)
                return;

            // What the card is wearing, before anything is said about the state it is in. One
            // material for every hidden card in the room, not one per card: the cover is the same
            // picture whoever is under it, so there is nothing to vary - and two thousand
            // renderers pointing at a single material is cheaper than the room is today, since
            // they stop naming two thousand different textures.
            Material worn = _hidden && _hiddenLook?.Material != null
                ? _hiddenLook.Material
                : _authoredMaterial;

            // And the grey wash goes over whichever of the two it is. Hiding a card changes what
            // it shows, never what the game does with it, so a hidden card the album has no
            // further use for greys exactly like a visible one - its cover greys. That costs one
            // more material for the whole room, since the grey twins are cached per original and
            // every hidden card shares the one cover.
            Material target = IsFloorShaded ? CardGreyMaterials.Grey(worn) : worn;

            if (target != null && _renderer.sharedMaterial != target)
                _renderer.sharedMaterial = target;
        }

        private void ApplyMaterialOverrides()
        {
            ApplyRenderLayer();
            ApplyLightLayer();

            // Clearing the block rather than zeroing values returns resting cards to the SRP
            // Batcher. Only the handful currently held or inspected carry per-renderer state.
            if (!IsHeld && !IsInspected)
            {
                _renderer.SetPropertyBlock(null);
                return;
            }

            // Rebuilt from scratch every time: whatever is left out falls back to the
            // material, which is how the card gets its normal smoothness back on release.
            _propertyBlock ??= new MaterialPropertyBlock();
            _propertyBlock.Clear();
            _propertyBlock.SetFloat(MipBiasId, closeViewMipBias);

            if (IsInspected)
            {
                // Under inspection the card is the whole point, so let it catch the light.
                _propertyBlock.SetFloat(SmoothnessId, inspectSmoothness);
                _propertyBlock.SetFloat(MetallicId, inspectMetallic);
                _propertyBlock.SetFloat(InspectSharpenId, inspectSharpen);

                // The other half of the same job the rendering layer does: the layer takes the
                // room's lamps off the card, this takes the room's ambient and its reflection of
                // the sky off it. Both are indirect light read through a world direction, and a
                // card this metallic mirrors the sky - sun disk included - straight at the player.
                ApplyCloseUpLook(_closeUp?.Inspected);
            }
            else if (IsHeld)
            {
                // Fanned out in hand a glossy card catches a specular sweep that sits right
                // on top of the artwork; matte it out until it is looked at or put down.
                _propertyBlock.SetFloat(SmoothnessId, heldSmoothness);

                // Matte and flat on to the player, so the room's light on a card in hand came down
                // to a single multiplier over the whole face - and that multiplier swung as the
                // player turned, which is all the darkening ever was. A constant in its place is
                // not a loss of shading; there was none to lose.
                ApplyCloseUpLook(_closeUp?.InHand);

                // Only in hand, and only outside the close-up: a shaded card goes back to full
                // colour the moment it is held up to be read.
                //
                // Unaffected by a turn in progress. It can run during one because the reveal is
                // read from a field on the card and written by this rebuild, rather than pushed
                // into the block from outside - so the wash restating itself mid-turn restates
                // the turn with it instead of wiping it.
                if (IsShaded)
                    _propertyBlock.SetFloat(GrayscaleId, 1f);
            }

            _renderer.SetPropertyBlock(_propertyBlock);
        }

        /// <summary>
        /// Writes one of the two close-up looks into the block being built. Null - no settings
        /// injected - leaves both properties out, and the card falls back to the material's own
        /// values, which is the lighting it had before any of this.
        /// </summary>
        private void ApplyCloseUpLook(CardCloseUpLook look)
        {
            if (look == null)
                return;

            _propertyBlock.SetFloat(EnvOcclusionId, look.EnvironmentLight);
            _propertyBlock.SetColor(InspectFillId, look.Fill);

            // The room's gloss reduction is aimed at a floor of coplanar cards catching the sun all
            // at once. A card in the player's hands has none of that problem and its own lighting
            // besides, so it keeps the gloss its material was authored with.
            _propertyBlock.SetFloat(GlossReductionId, 0f);
        }

        /// <summary>
        /// Starts loading mip zero as soon as the card enters the hand, rather than on the frame
        /// inspect opens. At most the hand-size number of fronts are pinned; the inspector can take
        /// a second reference without releasing this one when it closes.
        /// </summary>
        private void RequestHeldArtworkMip()
        {
            if (_heldArtworkMipRequest != null)
                return;

            _heldArtworkMipRequest = CardMipStreaming.RequestFullResolution(
                Identity != null ? Identity.ArtworkTexture : null);
        }

        private void ReleaseHeldArtworkMip()
        {
            _heldArtworkMipRequest?.Dispose();
            _heldArtworkMipRequest = null;
        }

        /// <summary>
        /// Turns a just-picked-up card over, if it was hidden. A no-op for every other card,
        /// which is what lets the hand call it on everything it takes without asking first - a
        /// hand restored from a save animates nothing, because a card you were already holding was
        /// turned over in the session that picked it up.
        /// </summary>
        /// <param name="flightDuration">
        /// How long the card has in the air. The turn is run slightly inside it so the card lands
        /// just as it finishes, rather than arriving and then changing in front of the player.
        /// </param>
        public void PlayReveal(float flightDuration)
        {
            if (!_revealPending)
                return;

            _revealPending = false;

            // Nothing to turn over into, or nowhere to run it: show the card and move on. The
            // flourish is never load-bearing - the card is uncovered either way.
            if (_hiddenLook == null || !isActiveAndEnabled)
            {
                FinishReveal();
                return;
            }

            StopReveal();

            _revealWait = StartCoroutine(RevealWhenArtworkIsReady(flightDuration));
        }

        /// <summary>
        /// Ends any turn in progress at once and leaves the card whole. Called wherever the card
        /// stops being a thing flying across the room and becomes a thing being looked at - the
        /// close-up, the album's flat pile - because the dissolve is a flourish on the way to the
        /// hand, not a state the rest of the game should have to understand.
        /// </summary>
        public void FinishReveal()
        {
            StopReveal();
            _revealPending = false;
        }

        private static void SetLayerRecursively(GameObject root, int layer)
        {
            root.layer = layer;

            foreach (Transform child in root.transform)
                SetLayerRecursively(child.gameObject, layer);
        }

        private void StopReveal()
        {
            if (_revealWait != null)
            {
                StopCoroutine(_revealWait);
                _revealWait = null;
            }

            // Left to finish rather than destroyed: the effect takes itself away once its
            // last embers have fallen, and tearing it out mid-burn would cut them off.
            _burn = null;
        }

        /// <summary>
        /// A card's own face streams in at full resolution only once something asks for it, and
        /// AttachTo has just asked. Turning over before it lands would dissolve to a blurry card
        /// and then sharpen, which reads as a glitch rather than a reveal - so the turn waits,
        /// usually for no frames at all, and gives up after a moment rather than withholding it.
        ///
        /// The wait has a second effect worth keeping: ten cards arriving together each start when
        /// their own texture lands, so a magnet reads as a ripple instead of ten cards snapping
        /// over on one frame.
        /// </summary>
        private IEnumerator RevealWhenArtworkIsReady(float flightDuration)
        {
            // Just the flight, and not even all of it. The slot tween eases out, so the card
            // is visually home well before its last fraction of a second; waiting for the clock
            // rather than for the eye put a pause between the card arriving and anything
            // happening, which is the one thing this is not allowed to have.
            //
            // Nothing else is waited on. An earlier version also held out for the card's own
            // texture to stream in, which was a second source of that pause and buys nothing:
            // the burn uncovers the card over seconds, behind a wall of flame.
            float wait = Mathf.Max(0f, flightDuration) * _hiddenLook.BurnStartsAt;

            for (float waited = 0f; waited < wait; waited += Time.deltaTime)
                yield return null;

            _revealWait = null;

            // Before the burn, not with it: the house rule is that the sound leads the picture.
            _audioService?.Play(AudioSFXKey.CardReveal, transform.position);

            SpawnBurn();
        }

        /// <summary>
        /// Puts the burning cover over the card and sets it going. The effect is a shell the shape
        /// of this card, sitting a fraction of a millimetre outside it and wearing the cover art;
        /// it clips itself away and the ordinary card is behind it the whole time. The card's own
        /// material is never touched for any of this.
        ///
        /// Does nothing when no effect has been authored - the card is uncovered either way.
        /// </summary>
        private void SpawnBurn()
        {
            if (_hiddenLook?.Burn == null)
                return;

            _burn = Instantiate(_hiddenLook.Burn, transform, worldPositionStays: false);
            _burn.transform.localPosition = Vector3.zero;
            _burn.transform.localRotation = Quaternion.identity;

            // Now, with the shell already in front of it: the card becomes itself underneath,
            // and the burn uncovers what was there all along. Both happen inside this one call,
            // so there is no frame in which the real face is showing with nothing over it.
            SetHidden(false);

            // Onto the card's own layer, which while it is held is the one a second, overlay
            // camera draws after everything else. Depth never came into it: the held cards are
            // simply drawn later, by someone else, so anything meant to appear with them has to
            // be drawn by that camera too.
            SetLayerRecursively(_burn.gameObject, gameObject.layer);

            // And lit the way the card is. A held card is moved onto the close-up's rendering
            // layer so the room's lamps stop reaching it; a shell left on the default layer would
            // be lit by a room the card it covers has already left.
            if (_renderer != null)
            {
                foreach (Renderer part in _burn.GetComponentsInChildren<Renderer>(true))
                {
                    part.renderingLayerMask = _renderer.renderingLayerMask;
                    part.reflectionProbeUsage = _renderer.reflectionProbeUsage;
                }
            }

            _burn.Begin(_hiddenLook);
        }

        /// <summary>Cancels the slot tweens so an external driver can own the transform.</summary>
        public void StopAnimation() => StopTweens();

        private void StopTweens()
        {
            if (_positionTween.isAlive)
                _positionTween.Stop();

            if (_rotationTween.isAlive)
                _rotationTween.Stop();
        }

        /// <summary>
        /// Plays the impact sound the first time a card in flight hits something hard enough to be
        /// heard. Only dynamic (in-flight) cards report collisions at all - held cards are kinematic
        /// triggers and resting cards have no body - so this cannot fire off a card sitting on the
        /// table; the flag then keeps the rest of the bounce quiet.
        /// </summary>
        private void OnCollisionEnter(Collision collision)
        {
            // Before the sound guard below, which stands down after the first thwack of a flight -
            // a card can well bounce once on the table and only then reach the house.
            TryTopple(collision);

            if (_landSoundPlayed || _audioService == null || IsHeld ||
                _body == null || _body.isKinematic)
                return;

            if (collision.relativeVelocity.magnitude < LandImpactSpeed)
                return;

            _landSoundPlayed = true;

            // Played from the contact point in 3D so the thwack comes from where the card actually
            // hit, off a pooled source parented to the audio root - never to this card - so it
            // survives the card being picked up or filed a moment later.
            _audioService.Play(AudioSFXKey.CardLand, collision.GetContact(0).point);
        }

        /// <summary>
        /// Hands a hit on a standing house of cards over to that house, so a card thrown at one
        /// brings it down the same way lifting a card out of it does. Only a card actually in
        /// flight can do this - a held card is a kinematic trigger and a resting one has no body,
        /// so neither reports collisions - and the house itself decides whether the blow was hard
        /// enough to matter.
        /// </summary>
        private void TryTopple(Collision collision)
        {
            if (IsHeld || _body == null || _body.isKinematic)
                return;

            if (!collision.collider.TryGetComponent(out Card struck) || struck.House == null)
                return;

            // The direction of the blow taken from where the two cards are rather than from the
            // contact normal, whose sign is not worth relying on, and flattened: a house is pushed
            // over sideways, never driven into the table.
            Vector3 direction = struck.transform.position - transform.position;
            direction.y = 0f;
            if (direction.sqrMagnitude < 0.0000001f)
                return;

            struck.House.OnStruck(struck, direction.normalized * collision.relativeVelocity.magnitude);
        }

        private void OnDestroy()
        {
            CardRegistry.Remove(this);
            ReleaseHeldArtworkMip();
            StopTweens();
            StopReveal();
        }
    }
}
