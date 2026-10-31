using System.IO;
using UnityEditor;
using UnityEngine;

namespace CardsChaos.Cards.Editor
{
    /// <summary>
    /// Builds the burning cover out of the Deadleaf burn pack, without touching the pack.
    ///
    /// Everything that makes the effect - the shader, its material preset, the particle system and
    /// the embers' material - is theirs, copied out and retuned for a playing card. What is ours is
    /// the shape it burns and the script that drives it.
    ///
    /// THE SHAPE is the part that needs explaining. Their shader samples its one texture on UV0
    /// only, while the game's card mesh carries front coordinates in UV0, back coordinates in UV1
    /// and a front/back flag in vertex colour, and the card shader picks between them as it draws.
    /// Put their material on the card mesh untouched and the back of the card shows the FRONT
    /// artwork, mirrored - which on a big gold question mark is not subtle, and a hidden card
    /// really can be lying face down when it is picked up. So the shell is a copy of the card mesh
    /// with UV1 written into UV0 on the back half, and inflated along its normals so it encloses
    /// the card rather than fighting it for the same pixels.
    /// </summary>
    public static class CardBurnBuilder
    {
        private const string Pack = "Assets/DeadleafGames/UltimateDissolveandBurnShaderToolKit";
        private const string PackPrefab = Pack + "/Prefabs/DirectionBurn/PF_DirectionBurn_Fire.prefab";
        private const string PackBurnMaterial = Pack + "/Components/Materials/HeightBurn/Mat_Burn_Fire.mat";

        private const string Home = "Assets/Modules/Shared/Game/Cards/Hidden";
        private const string Art = Home + "/Art";
        private const string ShellPath = Art + "/CardCoverShellMesh.asset";
        private const string BurnMaterialPath = Art + "/M_Card_CoverBurn.mat";
        private const string PrefabPath = Home + "/CardBurn.prefab";

        private const string CardMeshPath = "Assets/Modules/Shared/Game/Cards/Base/Art/CardMesh.asset";
        private const string CoverTexturePath = "Assets/Modules/Shared/Game/Cards/Base/Art/CardHidden.png";

        // Enough to clear the card's own surface at every angle without reading as a gap. The card
        // is 2.5 mm thick, so a transform scale would separate the faces by microns; pushing each
        // vertex along its own normal separates them by this everywhere, rim included.
        private const float ShellThickness = 0.0004f;

        // Where the pack puts its emitter and where it sends it, on the demo cube. Their burn
        // descends, so the embers start above the cube and finish below it; both are scaled to
        // the card so the travel is the same journey at a different size.
        private static readonly Vector3 PackEmberStart = new Vector3(0f, -0.661f, 0f);
        private static readonly Vector3 PackEmberEnd = new Vector3(0f, 1.169f, 0f);

        [MenuItem("Vesolovsky/Build/Hidden Cards/Burn Effect")]
        public static void Build()
        {
            Directory.CreateDirectory(Art);

            Mesh shell = BuildShell();
            Material burn = BuildBurnMaterial(shell);
            BuildPrefab(shell, burn);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            Debug.Log($"[CardBurn] Built {PrefabPath}. Drop it on the CardsInstaller's " +
                      "Hidden Look > Burn.");
        }

        // =========================================================================================
        // The shell
        // =========================================================================================
        private static Mesh BuildShell()
        {
            var card = AssetDatabase.LoadAssetAtPath<Mesh>(CardMeshPath);
            if (card == null)
                throw new FileNotFoundException($"No card mesh at {CardMeshPath}.");

            Vector3[] positions = card.vertices;
            Vector3[] normals = card.normals;
            Color[] colors = card.colors;
            Vector2[] uv0 = card.uv;
            Vector2[] uv1 = card.uv2;

            if (colors == null || colors.Length != positions.Length)
                throw new InvalidDataException(
                    "The card mesh has no vertex colours, which is what says whether a vertex is " +
                    "on the front or the back. Rebuild the card mesh before this.");

            if (uv1 == null || uv1.Length != positions.Length)
                throw new InvalidDataException("The card mesh has no second UV set.");

            int rewritten = 0;
            for (int i = 0; i < positions.Length; i++)
            {
                // The card mesh encodes the face in vertex colour R: 1 on the front, 0 on the back,
                // and between the two across the rim. Anything below half belongs to the back and
                // has to read its own coordinates, or the cover comes out mirrored there.
                if (colors[i].r < 0.5f)
                {
                    uv0[i] = uv1[i];
                    rewritten++;
                }

                positions[i] += normals[i] * ShellThickness;
            }

            if (rewritten == 0)
                throw new InvalidDataException(
                    "No back-facing vertices found, so the cover would be mirrored on the back of " +
                    "every card. The vertex-colour convention has changed; fix this test first.");

            var shell = new Mesh
            {
                name = "CardCoverShellMesh",
                indexFormat = card.indexFormat,
                vertices = positions,
                normals = normals,
                tangents = card.tangents,
                colors = colors,
                uv = uv0,
                uv2 = uv1,
                triangles = card.triangles,
            };

            shell.RecalculateBounds();

            Mesh existing = AssetDatabase.LoadAssetAtPath<Mesh>(ShellPath);
            if (existing != null)
            {
                EditorUtility.CopySerialized(shell, existing);
                Object.DestroyImmediate(shell);
                shell = existing;
                EditorUtility.SetDirty(shell);
            }
            else
            {
                AssetDatabase.CreateAsset(shell, ShellPath);
            }

            Debug.Log($"[CardBurn] Shell: {positions.Length} vertices, {rewritten} of them on the " +
                      $"back and re-mapped; object-space half-height {shell.bounds.extents.y:F5} m.");

            return shell;
        }

        // =========================================================================================
        // The material
        // =========================================================================================
        private static Material BuildBurnMaterial(Mesh shell)
        {
            // Copied fresh EVERY run, never patched in place. Patching is how this went wrong
            // once already: values written by an earlier version of this builder stayed in the
            // asset after the lines that wrote them were deleted, so the file on disk kept
            // settings nothing in the project asked for any more. Re-copying makes the result
            // exactly "the pack's preset, plus the changes below" whatever was there before.
            AssetDatabase.DeleteAsset(BurnMaterialPath);

            if (!AssetDatabase.CopyAsset(PackBurnMaterial, BurnMaterialPath))
                throw new IOException($"Could not copy {PackBurnMaterial}.");

            AssetDatabase.ImportAsset(BurnMaterialPath, ImportAssetOptions.ForceSynchronousImport);

            var material = AssetDatabase.LoadAssetAtPath<Material>(BurnMaterialPath);
            var cover = AssetDatabase.LoadAssetAtPath<Texture2D>(CoverTexturePath);

            if (cover == null)
                throw new FileNotFoundException($"No cover artwork at {CoverTexturePath}.");

            // ONLY what the effect cannot work without on a card. Everything else - the
            // direction, the noise, the burn and charred colours, the edge widths, the cube's
            // own normal, gloss, occlusion and emission maps - is left exactly as the pack
            // authored it, so this is their effect and not an impression of it.
            //
            // (The noise needs no rescaling even though the card is twenty times smaller than
            // their demo cube: it is sampled on UV0, which runs 0..1 on both, so 2.79 cells
            // across a cube is 2.79 cells across a card.)
            material.SetTexture("_Base_Tex", cover);

            // The pack's own maps belong to its demo cube, and one of them is not subtle: its
            // emission map is a glowing cyan ring, which rendering the pack's prefab makes
            // obvious. Left in place every card would wear it. The emission colour has to go
            // with the map, because the shader's default when the map is empty is WHITE, and
            // white times the preset's cyan is a cyan card.
            material.SetTexture("_Normal_Tex", null);
            material.SetTexture("_MetallicSmooth", null);
            material.SetTexture("_AmbientOcclusion_Tex", null);
            material.SetTexture("_Emission_Tex", null);
            material.SetColor("_EmissionColor", Color.black);

            // The burn is measured along object-space position against a fixed window, so how
            // WIDE the molten band looks is set by the ratio between the object and that window -
            // not by the window alone. The preset measures a two-unit cube across a three-unit
            // window; copying its +/-1.5 onto a card would leave the mask barely moving, and
            // setting the window to the card's exact size would make the band half again too
            // narrow. So the pack's own ratio is measured and applied.
            float ratio = PackWindowRatio();
            float half = shell.bounds.size.y * ratio * 0.5f;
            material.SetFloat("_ProjectionMin", -half);
            material.SetFloat("_ProjectionMax", half);

            // The one deliberate departure from the pack: their burn descends, ours climbs.
            material.SetVector("_Direction", new Vector4(0f, 1f, 0f, 0f));

            material.SetFloat("_burnAmount", 0f);

            EditorUtility.SetDirty(material);
            return material;
        }


        /// <summary>
        /// How many of the demo object's own heights the pack's projection window spans. Matching
        /// this is what makes the molten band the same fraction of a card as it is of their cube;
        /// it is the difference between their effect and a thin line that looks nothing like it.
        /// </summary>
        private static float PackWindowRatio()
        {
            var preset = AssetDatabase.LoadAssetAtPath<Material>(PackBurnMaterial);
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PackPrefab);

            if (preset == null || prefab == null)
                throw new FileNotFoundException("The burn pack is not where this builder expects it.");

            float window = preset.GetFloat("_ProjectionMax") - preset.GetFloat("_ProjectionMin");

            foreach (MeshFilter filter in prefab.GetComponentsInChildren<MeshFilter>(true))
            {
                if (filter.sharedMesh == null)
                    continue;

                float height = filter.sharedMesh.bounds.size.y;
                if (height > 0.0001f)
                {
                    Debug.Log($"[CardBurn] Pack: object {height:F4} tall measured across a " +
                              $"{window:F4} window - a ratio of {window / height:F3}.");
                    return window / height;
                }
            }

            throw new InvalidDataException("The pack prefab has no mesh to measure.");
        }

        // =========================================================================================
        // The prefab
        // =========================================================================================
        private static void BuildPrefab(Mesh shell, Material burn)
        {
            // Fresh every run, for the same reason as the material above.
            AssetDatabase.DeleteAsset(PrefabPath);

            if (!AssetDatabase.CopyAsset(PackPrefab, PrefabPath))
                throw new IOException($"Could not copy {PackPrefab}.");

            AssetDatabase.ImportAsset(PrefabPath, ImportAssetOptions.ForceSynchronousImport);

            GameObject root = PrefabUtility.LoadPrefabContents(PrefabPath);

            try
            {
                root.name = "CardBurn";

                // The pack's own driver and its logging listener. Ours replaces both - see
                // CardCoverBurn for why.
                foreach (MonoBehaviour behaviour in root.GetComponentsInChildren<MonoBehaviour>(true))
                {
                    if (behaviour == null)
                        continue;

                    string type = behaviour.GetType().Name;
                    if (type == "BurnController" || type == "BurnEventListener")
                        Object.DestroyImmediate(behaviour);
                }

                Transform listenerHost = root.transform.Find("Burn");
                if (listenerHost != null)
                    Object.DestroyImmediate(listenerHost.gameObject);

                Transform meshChild = Need(root.transform, "Mesh");
                meshChild.localPosition = Vector3.zero;
                meshChild.localRotation = Quaternion.identity;
                meshChild.localScale = Vector3.one;

                var filter = meshChild.GetComponent<MeshFilter>();
                filter.sharedMesh = shell;

                var renderer = meshChild.GetComponent<MeshRenderer>();
                renderer.sharedMaterials = new[] { burn };
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                renderer.receiveShadows = false;

                // The particles are the pack's, untouched except for size. Their system is
                // built around a two-unit demo cube, so everything - the emitter box, the
                // speeds, the flake sizes - is scaled by the one ratio between that cube and a
                // card, and their own scaling mode (Local) makes the transform scale do it.
                // Their emitter position and its destination are scaled by the same ratio, so
                // the embers travel the card exactly as they travel the cube.
                Transform embersChild = Need(root.transform, "Particle System");
                var embers = embersChild.GetComponent<ParticleSystem>();

                const float PackHalfHeight = 1f;   // the demo cube is two units tall
                float ratio = shell.bounds.extents.y / PackHalfHeight;

                embersChild.localScale = Vector3.one * ratio;
                embersChild.localPosition = PackEmberStart * ratio;

                Transform endPoint = Need(root.transform, "ParticleBurnEndPoint");
                endPoint.localPosition = PackEmberEnd * ratio;

                var drive = root.GetComponent<CardCoverBurn>() ?? root.AddComponent<CardCoverBurn>();
                var so = new SerializedObject(drive);
                so.FindProperty("shell").objectReferenceValue = renderer;
                so.FindProperty("embers").objectReferenceValue = embers;
                so.FindProperty("endPoint").objectReferenceValue = endPoint;
                so.ApplyModifiedPropertiesWithoutUndo();

                PrefabUtility.SaveAsPrefabAsset(root, PrefabPath, out bool saved);

                if (!saved)
                    throw new IOException($"Saving {PrefabPath} failed.");
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        private static Transform Need(Transform parent, string name)
        {
            Transform found = parent.Find(name);
            if (found == null)
                throw new FileNotFoundException(
                    $"The copied pack prefab has no '{name}' child. The pack's layout has changed; " +
                    "this builder needs updating rather than guessing.");

            return found;
        }
    }
}
