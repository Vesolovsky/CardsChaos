using UnityEngine;
using Vesolovsky.Core.Services.Settings;
using Zenject;

namespace Vesolovsky.Core.Services
{
    /// <summary>
    /// Keeps the things pinned to the camera - the hand, the pile, the close-up - looking exactly
    /// the same whatever field of view the player has chosen.
    ///
    /// Widening the field of view moves everything on screen towards the centre and shrinks it, and
    /// that applies to a card held 20 cm from the lens as much as to the room behind it. The room is
    /// meant to change; the hand is not, because the player picked its position by feel and the
    /// cursor picks cards through the same projection.
    ///
    /// The correction is one number and it is exact. A point at (x, y, z) in camera space lands at
    /// (y / z) / tan(fov / 2) on screen, and covers an angle proportional to 1 / (z · tan(fov / 2)).
    /// Multiply only the depth by tan(reference / 2) / tan(chosen / 2) and both expressions fall
    /// back to what they were: the anchors keep their place on screen and their size, and only the
    /// room around them opens up. The sideways and vertical offsets are deliberately left alone -
    /// scaling those as well would move the hand.
    ///
    /// Nested anchors may all be listed. They are pure offsets along the same axes, so scaling each
    /// one's depth scales the total depth by the same factor.
    /// </summary>
    [AddComponentMenu("CardsChaos/Field Of View Compensation")]
    public class FieldOfViewCompensation : MonoBehaviour
    {
        [Tooltip("Everything parented to the camera that must not move when the field of view " +
                 "changes: the hand anchor, the pile anchor and the close-up anchor. Nested ones " +
                 "are fine - list them all.")]
        [SerializeField] private Transform[] anchors;

        [Tooltip("The camera that draws the cards in hand. A wide field of view pulls the anchors " +
                 "closer to the lens, and the close-up anchor is the nearest of them, so its near " +
                 "clip plane is dropped while the correction is in effect. Optional; without it " +
                 "the anchors still move, they may just be clipped at the widest settings.")]
        [SerializeField] private Camera heldCardsCamera;

        [Tooltip("The near clip plane to give that camera while the correction is pulling the " +
                 "anchors in. It only ever draws cards held in front of the lens, so it can afford " +
                 "to see much closer than the room camera does.")]
        [SerializeField] private float compensatedNearClip = 0.03f;

        private IGameSettingsService _settings;

        private Vector3[] _authoredPositions;
        private float _authoredNearClip;
        private bool _captured;

        [Inject]
        private void Inject([InjectOptional] IGameSettingsService settings)
        {
            _settings = settings;

            if (_settings == null)
                return;

            Apply(_settings.Current);
            _settings.Applied += Apply;
        }

        private void Awake() => Capture();

        private void OnDestroy()
        {
            if (_settings != null)
                _settings.Applied -= Apply;
        }

        /// <summary>
        /// The anchors as the scene was authored, taken before anything is written over them.
        /// Called from both Awake and injection because the order of those two is Zenject's to
        /// decide, and whichever runs first has to be the one that reads the untouched values.
        /// </summary>
        private void Capture()
        {
            if (_captured)
                return;

            _captured = true;

            _authoredPositions = new Vector3[anchors != null ? anchors.Length : 0];

            for (int i = 0; i < _authoredPositions.Length; i++)
            {
                if (anchors[i] != null)
                    _authoredPositions[i] = anchors[i].localPosition;
            }

            if (heldCardsCamera != null)
                _authoredNearClip = heldCardsCamera.nearClipPlane;
        }

        private void Apply(GameSettingsData settings)
        {
            Capture();

            float chosen = settings != null ? settings.FieldOfView : 0f;
            if (chosen <= 0f)
                return;

            float reference = GameSettingsData.DEFAULT_FIELD_OF_VIEW;
            float scale = Mathf.Tan(reference * 0.5f * Mathf.Deg2Rad)
                          / Mathf.Tan(chosen * 0.5f * Mathf.Deg2Rad);

            for (int i = 0; i < _authoredPositions.Length; i++)
            {
                Transform anchor = anchors[i];
                if (anchor == null)
                    continue;

                Vector3 authored = _authoredPositions[i];
                anchor.localPosition = new Vector3(authored.x, authored.y, authored.z * scale);
            }

            if (heldCardsCamera == null)
                return;

            // Only while the anchors are being pulled in. A narrower field of view pushes them
            // away instead, and there is no reason to hand the camera a near plane it does not need.
            heldCardsCamera.nearClipPlane = scale < 1f
                ? Mathf.Min(_authoredNearClip, Mathf.Max(0.001f, compensatedNearClip))
                : _authoredNearClip;
        }
    }
}
