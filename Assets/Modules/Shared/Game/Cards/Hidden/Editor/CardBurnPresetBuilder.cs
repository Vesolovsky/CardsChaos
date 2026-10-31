using System.IO;
using UnityEditor;
using UnityEngine;

namespace CardsChaos.Cards.Editor
{
    /// <summary>
    /// Builds the burn pack's other presets as card-sized prefabs, for comparing them.
    ///
    /// Deliberately not the same thing as <see cref="CardBurnBuilder"/>. That one builds the
    /// effect the game actually uses and makes a few deliberate choices about it - the burn
    /// climbs rather than descends, and the demo cube's own normal, gloss, occlusion and
    /// emission maps are taken off so the cube's glowing cyan ring does not end up on every
    /// card. This one makes none of those choices. Each preset arrives exactly as its author
    /// left it, including its direction and all of its maps, because the point is to see what
    /// they actually look like and not what somebody else thought of them.
    ///
    /// Two things still have to change or there is nothing to look at:
    ///   - the base texture becomes the card's cover, or the card wears the demo cube's skin;
    ///   - the projection window is scaled to the card, because the burn is measured along
    ///     object-space position and the preset's window is sized for a two-unit cube - left
    ///     alone, the mask barely moves and the whole thing vanishes in a single frame.
    /// The particle system is scaled by the same ratio for the same reason: at the pack's size
    /// a single ember would be most of a playing card.
    ///
    /// Nothing inside the pack is written to. Everything here is a copy.
    /// </summary>
    public static class CardBurnPresetBuilder
    {
        private const string Pack = "Assets/DeadleafGames/UltimateDissolveandBurnShaderToolKit";
        private const string PackPrefabs = Pack + "/Prefabs/DirectionBurn";

        private const string Home = "Assets/Modules/Shared/Game/Cards/Hidden";
        private const string Art = Home + "/Art";
        private const string ShellPath = Art + "/CardCoverShellMesh.asset";
        private const string CoverTexturePath =
            "Assets/Modules/Shared/Game/Cards/Base/Art/CardHidden.png";

        private static readonly string[] Presets = { "Dark", "Magic", "SciFi" };

        [MenuItem("Vesolovsky/Build/Hidden Cards/Burn Presets For Comparison")]
        public static void Build()
        {
            var shell = AssetDatabase.LoadAssetAtPath<Mesh>(ShellPath);
            if (shell == null)
                throw new FileNotFoundException(
                    $"No shell mesh at {ShellPath}. Run 'Hidden Cards/Burn Effect' once first - " +
                    "it builds the card-shaped mesh these all share.");

            var cover = AssetDatabase.LoadAssetAtPath<Texture2D>(CoverTexturePath);
            if (cover == null)
                throw new FileNotFoundException($"No cover artwork at {CoverTexturePath}.");

            foreach (string preset in Presets)
                BuildOne(preset, shell, cover);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            Debug.Log($"[CardBurnPresets] Built {Presets.Length} presets. Swap one into the " +
                      "CardsInstaller's Hidden Look > Burn to try it.");
        }

        private static void BuildOne(string preset, Mesh shell, Texture2D cover)
        {
            string packPrefab = $"{PackPrefabs}/PF_DirectionBurn_{preset}.prefab";
            if (AssetDatabase.LoadAssetAtPath<GameObject>(packPrefab) == null)
            {
                Debug.LogWarning($"[CardBurnPresets] No {packPrefab} - skipped.");
                return;
            }

            string prefabPath = $"{Home}/CardBurn_{preset}.prefab";

            // Rebuilt from the pack every run rather than patched, so what is on disk is always
            // "the preset, plus the two changes below" however many times this has been run.
            AssetDatabase.DeleteAsset(prefabPath);

            if (!AssetDatabase.CopyAsset(packPrefab, prefabPath))
                throw new IOException($"Could not copy {packPrefab}.");

            AssetDatabase.ImportAsset(prefabPath, ImportAssetOptions.ForceSynchronousImport);

            GameObject root = PrefabUtility.LoadPrefabContents(prefabPath);

            try
            {
                root.name = $"CardBurn_{preset}";

                // The pack's own driver and its logging listener; ours replaces both.
                foreach (MonoBehaviour behaviour in root.GetComponentsInChildren<MonoBehaviour>(true))
                {
                    if (behaviour == null)
                        continue;

                    string type = behaviour.GetType().Name;
                    if (type == "BurnController" || type == "BurnEventListener")
                        Object.DestroyImmediate(behaviour);
                }

                // Found by what it does rather than by what it is called: the presets do not all
                // lay their children out the same way, and the burning surface is simply the one
                // whose material has the property the shader burns on.
                Renderer shellRenderer = null;
                foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
                {
                    if (r is ParticleSystemRenderer)
                        continue;

                    if (r.sharedMaterial != null && r.sharedMaterial.HasProperty("_burnAmount"))
                    {
                        shellRenderer = r;
                        break;
                    }
                }

                if (shellRenderer == null)
                {
                    Debug.LogWarning($"[CardBurnPresets] {preset}: nothing in the prefab carries " +
                                     "_burnAmount - skipped.");
                    return;
                }

                Material material = CopyMaterial(shellRenderer.sharedMaterial, preset, shell, cover);
                shellRenderer.sharedMaterials = new[] { material };
                shellRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                shellRenderer.receiveShadows = false;

                var filter = shellRenderer.GetComponent<MeshFilter>();
                if (filter != null)
                    filter.sharedMesh = shell;

                shellRenderer.transform.localPosition = Vector3.zero;
                shellRenderer.transform.localRotation = Quaternion.identity;
                shellRenderer.transform.localScale = Vector3.one;

                // Everything positional in the pack is in units of its demo object, so one ratio
                // rescales the lot. Measured off the same mesh the material's window is measured
                // off, so the two cannot drift apart.
                float ratio = shell.bounds.size.y / PackObjectHeight();

                ParticleSystem embers = null;
                foreach (ParticleSystem ps in root.GetComponentsInChildren<ParticleSystem>(true))
                {
                    embers = ps;
                    ParticleSystem.MainModule main = ps.main;
                    main.playOnAwake = false;

                    // Their own authored offset, scaled - not moved to somewhere I think is
                    // better. Whichever way this preset burns, its embers still travel the way
                    // its author sent them.
                    ps.transform.localPosition *= ratio;
                    ps.transform.localScale *= ratio;
                    break;
                }

                Transform endPoint = root.transform.Find("ParticleBurnEndPoint");
                if (endPoint != null)
                    endPoint.localPosition *= ratio;

                var drive = root.GetComponent<CardCoverBurn>() ?? root.AddComponent<CardCoverBurn>();
                var so = new SerializedObject(drive);
                so.FindProperty("shell").objectReferenceValue = shellRenderer;
                so.FindProperty("embers").objectReferenceValue = embers;
                so.FindProperty("endPoint").objectReferenceValue = endPoint;
                so.ApplyModifiedPropertiesWithoutUndo();

                PrefabUtility.SaveAsPrefabAsset(root, prefabPath, out bool saved);

                if (!saved)
                    throw new IOException($"Saving {prefabPath} failed.");

                Debug.Log($"[CardBurnPresets] {preset}: direction " +
                          $"{material.GetVector("_Direction")} as authored, object scale " +
                          $"{ratio:F4}, window {material.GetFloat("_ProjectionMin"):F4} to " +
                          $"{material.GetFloat("_ProjectionMax"):F4}");
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        private static Material CopyMaterial(Material source, string preset, Mesh shell,
                                             Texture2D cover)
        {
            string path = $"{Art}/M_Card_CoverBurn_{preset}.mat";
            AssetDatabase.DeleteAsset(path);

            string sourcePath = AssetDatabase.GetAssetPath(source);
            if (!AssetDatabase.CopyAsset(sourcePath, path))
                throw new IOException($"Could not copy {sourcePath}.");

            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);

            // The only two changes. Everything else - direction, noise, colours, every map -
            // is the preset exactly as its author left it.
            material.SetTexture("_Base_Tex", cover);

            float window = source.GetFloat("_ProjectionMax") - source.GetFloat("_ProjectionMin");
            float packHeight = PackObjectHeight();
            float half = shell.bounds.size.y * (window / packHeight) * 0.5f;

            material.SetFloat("_ProjectionMin", -half);
            material.SetFloat("_ProjectionMax", half);
            material.SetFloat("_burnAmount", 0f);

            EditorUtility.SetDirty(material);
            return material;
        }

        /// <summary>
        /// The height of the object every DirectionBurn preset was authored against, read from
        /// the pack rather than written down, so it stays right if they ever change the demo.
        /// </summary>
        private static float PackObjectHeight()
        {
            var reference = AssetDatabase.LoadAssetAtPath<GameObject>(
                PackPrefabs + "/PF_DirectionBurn_Fire.prefab");

            foreach (MeshFilter filter in reference.GetComponentsInChildren<MeshFilter>(true))
            {
                if (filter.sharedMesh != null && filter.sharedMesh.bounds.size.y > 0.0001f)
                    return filter.sharedMesh.bounds.size.y;
            }

            throw new InvalidDataException("No mesh to measure in the pack's reference prefab.");
        }

    }
}
