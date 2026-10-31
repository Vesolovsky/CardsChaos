using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using Vesolovsky.Core.Services;
using Vesolovsky.Core.Services.Input;
using Vesolovsky.Game.Utils;
using Zenject;

namespace Vesolovsky.Game.Interactables
{
    /// <summary>
    /// The cursor's side of an <see cref="InteractableProp"/>: it outlines whatever prop is under the
    /// pointer (the crosshair on a pad) and a press of Interact plays it. Same rules as the letters'
    /// controller - it stands aside whenever the room is not the player's (album, close-up, a letter
    /// open), while the camera's button is held, and while the pointer rests on HUD - and the same
    /// on-top two-pass outline, because props are furniture-sized meshes with their own materials.
    ///
    /// Only the first thing the ray hits counts, so a card lying on a prop takes the click for the
    /// card controller, and a prop never steals a pickup.
    /// </summary>
    public sealed class PropInteractionController : ITickable, ILateTickable
    {
        private const float MaxPickDistance = 50f;

        // Shared with the letters: same look, one pair of shaders (Letters/Resources).
        private const string MaskShaderResourcePath = "LetterOutlineMask";
        private const string FillShaderResourcePath = "LetterOutlineFill";

        private static readonly int OutlineColorId = Shader.PropertyToID("_OutlineColor");
        private static readonly int OutlineWidthId = Shader.PropertyToID("_OutlineWidth");

        private readonly ICameraService _cameraService;
        private readonly IWorldInteractionLock _worldLock;
        private readonly PropInteractionSettings _settings;
        private readonly InputAction _interact;

        private readonly Material _maskMaterial;
        private readonly Material _fillMaterial;
        private readonly MaterialPropertyBlock _properties = new MaterialPropertyBlock();

        private InteractableProp _hovered;

        [Inject]
        public PropInteractionController(
            ICameraService cameraService,
            IWorldInteractionLock worldLock,
            PropInteractionSettings settings,
            IInputActions input)
        {
            _cameraService = cameraService;
            _worldLock = worldLock;
            _settings = settings;
            _interact = input.Find(GameInputActions.Interact);

            _maskMaterial = LoadMaterial(MaskShaderResourcePath);
            _fillMaterial = LoadMaterial(FillShaderResourcePath);
        }

        private static Material LoadMaterial(string shaderResourcePath)
        {
            Shader shader = Resources.Load<Shader>(shaderResourcePath);
            if (shader == null)
            {
                Debug.LogError(
                    $"[{nameof(PropInteractionController)}] Resources/{shaderResourcePath}.shader is " +
                    "missing; hovered props cannot be outlined.");

                return null;
            }

            return new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
        }

        public void Tick()
        {
            Mouse mouse = Mouse.current;

            // Same stand-asides as the letters - see LetterInteractionController.Tick.
            if (_worldLock.IsLocked
                || (!ActiveInputScheme.IsGamepad && (mouse == null
                    || (!AimPoint.MouseLookActive && mouse.rightButton.isPressed))))
            {
                _hovered = null;
                return;
            }

            _hovered = AimPoint.IsOverUi() ? null : FindPropUnderCursor();

            if (_hovered != null && _interact != null && _interact.WasPressedThisFrame())
                _hovered.Interact();
        }

        public void LateTick()
        {
            InteractableProp prop = _hovered;

            if (_worldLock.IsLocked || prop == null || !prop.isActiveAndEnabled)
            {
                _hovered = null;
                return;
            }

            Camera camera = _cameraService.MainCamera;
            if (_maskMaterial == null || _fillMaterial == null || camera == null)
                return;

            IReadOnlyList<MeshRenderer> renderers = prop.OutlineRenderers;
            IReadOnlyList<Mesh> meshes = prop.OutlineMeshes;

            _properties.Clear();
            _properties.SetColor(OutlineColorId, _settings.HoverColor);
            _properties.SetFloat(OutlineWidthId, _settings.HoverWidth);

            // Every part's mask lands in the lower queue before any ring is drawn, so the stencil
            // holds the whole prop's silhouette and parts do not outline each other.
            for (int i = 0; i < renderers.Count; i++)
            {
                MeshRenderer source = renderers[i];
                Mesh mesh = meshes[i];

                if (source == null || mesh == null || !source.enabled || source.forceRenderingOff
                    || !source.gameObject.activeInHierarchy)
                    continue;

                int layer = source.gameObject.layer;
                if ((camera.cullingMask & (1 << layer)) == 0)
                    continue;

                Matrix4x4 matrix = source.localToWorldMatrix;

                for (int sub = 0; sub < mesh.subMeshCount; sub++)
                {
                    Graphics.DrawMesh(
                        mesh, matrix, _maskMaterial, layer, camera, sub, null,
                        ShadowCastingMode.Off, receiveShadows: false,
                        probeAnchor: null, lightProbeUsage: LightProbeUsage.Off);

                    Graphics.DrawMesh(
                        mesh, matrix, _fillMaterial, layer, camera, sub, _properties,
                        ShadowCastingMode.Off, receiveShadows: false,
                        probeAnchor: null, lightProbeUsage: LightProbeUsage.Off);
                }
            }
        }

        private InteractableProp FindPropUnderCursor()
        {
            Ray ray = _cameraService.SceenPointToRay(AimPoint.Screen);

            if (!Physics.Raycast(ray, out RaycastHit hit, MaxPickDistance, GameLayers.WorldPick,
                    QueryTriggerInteraction.Collide))
                return null;

            return hit.collider.GetComponentInParent<InteractableProp>();
        }
    }
}
