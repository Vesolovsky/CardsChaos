using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PrimeTween;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Vesolovsky.Core.Audio;
using Vesolovsky.Core.Services;
using Vesolovsky.Game.Init;
using Vesolovsky.Game.Interactables;
using Zenject;
using Object = UnityEngine.Object;

// The namespace the project's other builders use - see MainMenuNewsBuilder for why it is not
// Vesolovsky.Game.Editor.
namespace Vesolovsky.Game.Views.Editor
{
    /// <summary>
    /// Builds level 2, the wizard's study at the top of a tower: its materials, the import settings
    /// of its models, the room prefab with every prop, light, particle and clickable reaction, and
    /// a scene to walk around it in.
    ///
    /// The models come from Blender (Level2/Art/Models, one FBX per prop, moving parts on their own
    /// named pivots) and are dressed with materials made here from the house pack's hand-painted
    /// textures, so the study reads as the same game as the house. Pack furniture (bookshelf,
    /// tables, carpet, frames) is reused as it is.
    ///
    /// Rerunnable: materials are updated in place and the room is rebuilt from scratch, so a
    /// change to a layout number below is one menu click away. Hand edits to the room prefab are
    /// lost on a rebuild; tune the numbers here instead, or stop using the builder once the room
    /// is handed over to the Inspector.
    ///
    /// Level 2 has its own scene rather than living in GameplayScene. It carries just the camera
    /// rig, the light and the scene context the clickable props need - no cards, no save - so it
    /// can be played straight from the editor without touching level 1's progress.
    /// </summary>
    public static class Level2Builder
    {
        private const string Home = "Assets/Modules/Unique/Game/Level2";
        private const string ModelsDir = Home + "/Art/Models";
        private const string TexturesDir = Home + "/Art/Textures";
        private const string MaterialsDir = Home + "/Art/Materials";
        private const string PrefabPath = Home + "/Level2Environment.prefab";
        private const string ScenePath = Home + "/Level2Scene.unity";
        private const string GameplayScenePath = "Assets/Modules/Unique/Game/GameplayScene.unity";
        private const string PackPrefabs = "Assets/StylArts/StylizedHouseInterior/HDRP/Art/Prefabs/";
        private const string PackTextures = "Assets/StylArts/StylizedHouseInterior/HDRP/Art/Textures/";

        // Room geometry, in the models' metres: the floor is an octagon whose walls stand this far
        // from the centre. Wall directions are degrees around Y from local +Z (the door).
        private const float Apothem = 3.0f;
        private const float DoorWall = 0f, WindowSE = 45f, DeskWall = 90f, WindowNE = 135f;
        private const float FireWall = 180f, WindowNW = 225f, TableWall = 270f, ShelfWall = 315f;

        // Level 1 is furnished at about 0.8 of life size around a camera 0.68 m off the floor, so
        // the study is built life size and shrunk by the same factor.
        private const float RoomScale = 0.8f;
        private const float FloorY = -0.68f;

        [MenuItem("CardsChaos/Level 2/Build Environment")]
        public static void BuildAll()
        {
            ConvertVfxMaterials();
            Dictionary<string, Material> materials = BuildMaterials();
            ConfigureModels(materials);
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            GameObject room = BuildRoom(materials);
            BuildScene(room);
            Debug.Log("[Level2Builder] Level 2 built: " + ScenePath);
        }

        // ---------------------------------------------------------------- materials

        private sealed class MatSpec
        {
            public string Texture;
            public Color Color = Color.white;
            public float Tiling = 1f;
            public float Smoothness = 0.15f;
            public float Metallic;
            public Color Emission = Color.black;
            public bool Transparent;
            public bool Unlit;
        }

        private static readonly string Stone = TexturesDir + "/T_L2_Stone_D.png";
        private static readonly string Paint = TexturesDir + "/T_L2_Paint_D.png";
        private static readonly string Grain = TexturesDir + "/T_L2_WoodGrain_D.png";

        private static Dictionary<string, MatSpec> Specs() => new Dictionary<string, MatSpec>
        {
            ["L2_WoodFloor"] = new MatSpec { Texture = TexturesDir + "/T_L2_Floor_D.png", Tiling = 0.5f, Smoothness = 0.2f },
            ["L2_WallPlanks"] = new MatSpec { Texture = TexturesDir + "/T_L2_Floor_D.png", Color = new Color(1f, 0.84f, 0.68f), Tiling = 0.6f },
            ["L2_StoneFloor"] = new MatSpec { Texture = Stone, Color = new Color(0.70f, 0.60f, 0.50f), Tiling = 0.5f },
            ["L2_StoneFloorDark"] = new MatSpec { Texture = Stone, Color = new Color(0.52f, 0.53f, 0.62f), Tiling = 0.45f },
            ["L2_Carpet"] = new MatSpec { Texture = TexturesDir + "/T_L2_Carpet_D.png", Smoothness = 0.05f },
            ["L2_Wood"] = new MatSpec { Texture = Grain, Color = new Color(0.62f, 0.40f, 0.25f), Tiling = 2f },
            ["L2_WoodDark"] = new MatSpec { Texture = Grain, Color = new Color(0.36f, 0.23f, 0.15f), Tiling = 2f },
            ["L2_WoodLight"] = new MatSpec { Texture = Grain, Color = new Color(0.85f, 0.64f, 0.42f), Tiling = 2f },
            // Stone is modelled block by block now, so its materials are flat painted colour rather
            // than a picture of bricks.
            ["L2_Stone"] = new MatSpec { Texture = Paint, Color = new Color(0.66f, 0.63f, 0.62f) },
            ["L2_StoneDark"] = new MatSpec { Texture = Paint, Color = new Color(0.42f, 0.41f, 0.43f) },
            ["L2_StoneA"] = new MatSpec { Texture = Paint, Color = new Color(0.64f, 0.62f, 0.62f) },
            ["L2_StoneB"] = new MatSpec { Texture = Paint, Color = new Color(0.55f, 0.54f, 0.57f) },
            ["L2_StoneC"] = new MatSpec { Texture = Paint, Color = new Color(0.70f, 0.66f, 0.61f) },
            ["L2_PlankA"] = new MatSpec { Texture = Paint, Color = new Color(0.60f, 0.40f, 0.25f) },
            ["L2_PlankB"] = new MatSpec { Texture = Paint, Color = new Color(0.52f, 0.33f, 0.20f) },
            ["L2_PlankC"] = new MatSpec { Texture = Paint, Color = new Color(0.66f, 0.45f, 0.28f) },
            ["L2_FloorA"] = new MatSpec { Texture = Paint, Color = new Color(0.50f, 0.32f, 0.19f) },
            ["L2_FloorB"] = new MatSpec { Texture = Paint, Color = new Color(0.44f, 0.27f, 0.16f) },
            ["L2_FloorC"] = new MatSpec { Texture = Paint, Color = new Color(0.56f, 0.36f, 0.21f) },
            ["L2_FlagA"] = new MatSpec { Texture = Paint, Color = new Color(0.52f, 0.50f, 0.53f) },
            ["L2_FlagB"] = new MatSpec { Texture = Paint, Color = new Color(0.45f, 0.44f, 0.48f) },
            ["L2_FlagC"] = new MatSpec { Texture = Paint, Color = new Color(0.58f, 0.55f, 0.53f) },
            ["L2_WallCore"] = new MatSpec { Color = new Color(0.10f, 0.07f, 0.06f) },
            ["L2_Grout"] = new MatSpec { Color = new Color(0.13f, 0.12f, 0.14f) },
            ["L2_Banner"] = new MatSpec { Texture = Paint, Color = new Color(0.40f, 0.14f, 0.52f) },
            ["L2_GlobeMap"] = new MatSpec { Texture = TexturesDir + "/T_L2_GlobeMap.png", Smoothness = 0.35f },
            ["L2_RuneGlow"] = new MatSpec { Color = new Color(0.45f, 0.75f, 1f), Emission = new Color(0.35f, 0.7f, 1.2f) },
            ["L2_Synty"] = new MatSpec { Texture = "Assets/Modules/Unique/Game/Level2/Art/Synty/PolygonFarm_Texture_01_A.png", Smoothness = 0.1f },
            ["L2_Plaster"] = new MatSpec { Texture = Paint, Color = new Color(0.44f, 0.40f, 0.66f), Tiling = 0.5f },
            ["L2_Iron"] = new MatSpec { Texture = Paint, Color = new Color(0.17f, 0.17f, 0.20f), Metallic = 0.4f, Smoothness = 0.35f },
            ["L2_Brass"] = new MatSpec { Texture = Paint, Color = new Color(0.86f, 0.63f, 0.30f), Metallic = 0.6f, Smoothness = 0.5f, Tiling = 3f },
            ["L2_Copper"] = new MatSpec { Texture = Paint, Color = new Color(0.82f, 0.45f, 0.28f), Metallic = 0.6f, Smoothness = 0.5f, Tiling = 3f },
            ["L2_Gold"] = new MatSpec { Texture = Paint, Color = new Color(1f, 0.80f, 0.32f), Metallic = 0.7f, Smoothness = 0.55f, Tiling = 3f },
            ["L2_Glass"] = new MatSpec { Color = new Color(0.78f, 0.92f, 1f, 0.32f), Smoothness = 0.9f, Transparent = true },
            ["L2_Crystal"] = new MatSpec { Color = new Color(0.70f, 0.60f, 1f, 0.7f), Smoothness = 0.95f, Transparent = true, Emission = new Color(0.25f, 0.18f, 0.5f) },
            ["L2_Potion"] = new MatSpec { Color = new Color(0.35f, 0.95f, 0.40f), Smoothness = 0.7f, Emission = new Color(0.10f, 0.45f, 0.12f) },
            ["L2_PotionPurple"] = new MatSpec { Color = new Color(0.65f, 0.30f, 0.95f), Smoothness = 0.7f, Emission = new Color(0.28f, 0.08f, 0.45f) },
            ["L2_PotionBlue"] = new MatSpec { Color = new Color(0.30f, 0.60f, 1f), Smoothness = 0.7f, Emission = new Color(0.08f, 0.22f, 0.5f) },
            ["L2_PotionRed"] = new MatSpec { Color = new Color(1f, 0.30f, 0.30f), Smoothness = 0.7f, Emission = new Color(0.45f, 0.06f, 0.06f) },
            ["L2_Cloth"] = new MatSpec { Texture = Paint, Color = new Color(0.27f, 0.22f, 0.62f) },
            ["L2_ClothRed"] = new MatSpec { Texture = Paint, Color = new Color(0.66f, 0.16f, 0.17f) },
            ["L2_Paper"] = new MatSpec { Texture = Paint, Color = new Color(0.97f, 0.90f, 0.74f), Tiling = 2f },
            ["L2_Leather"] = new MatSpec { Texture = Paint, Color = new Color(0.47f, 0.22f, 0.13f) },
            ["L2_Sand"] = new MatSpec { Texture = Paint, Color = new Color(0.97f, 0.82f, 0.50f), Tiling = 4f },
            ["L2_Cork"] = new MatSpec { Texture = Grain, Color = new Color(0.75f, 0.56f, 0.36f), Tiling = 4f },
            ["L2_Wax"] = new MatSpec { Texture = Paint, Color = new Color(0.98f, 0.95f, 0.85f), Tiling = 4f },
            ["L2_Ocean"] = new MatSpec { Texture = Paint, Color = new Color(0.24f, 0.45f, 0.75f), Tiling = 3f },
            ["L2_Land"] = new MatSpec { Texture = Paint, Color = new Color(0.88f, 0.74f, 0.45f), Tiling = 3f },
            ["L2_Bone"] = new MatSpec { Texture = Paint, Color = new Color(0.93f, 0.89f, 0.78f) },
            ["L2_Ember"] = new MatSpec { Color = new Color(1f, 0.55f, 0.15f), Emission = new Color(4f, 1.3f, 0.25f) },
            ["L2_Rune"] = new MatSpec { Color = new Color(0.45f, 0.80f, 1f), Emission = new Color(0.3f, 0.6f, 0.9f) },
            ["L2_Sky"] = new MatSpec { Texture = TexturesDir + "/T_L2_NightSky.png", Unlit = true },
        };

        private static Dictionary<string, Material> BuildMaterials()
        {
            Directory.CreateDirectory(MaterialsDir);
            var result = new Dictionary<string, Material>();
            Shader lit = Shader.Find("Universal Render Pipeline/Lit");
            Shader unlit = Shader.Find("Universal Render Pipeline/Unlit");

            foreach (KeyValuePair<string, MatSpec> pair in Specs())
            {
                MatSpec spec = pair.Value;
                string path = $"{MaterialsDir}/{pair.Key}.mat";
                var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (mat == null)
                {
                    mat = new Material(spec.Unlit ? unlit : lit);
                    AssetDatabase.CreateAsset(mat, path);
                }

                mat.shader = spec.Unlit ? unlit : lit;
                Texture2D tex = spec.Texture != null ? AssetDatabase.LoadAssetAtPath<Texture2D>(spec.Texture) : null;
                mat.SetTexture("_BaseMap", tex);
                mat.SetTextureScale("_BaseMap", Vector2.one * spec.Tiling);
                mat.SetColor("_BaseColor", spec.Color);

                if (!spec.Unlit)
                {
                    mat.SetFloat("_Smoothness", spec.Smoothness);
                    mat.SetFloat("_Metallic", spec.Metallic);
                    bool emits = spec.Emission.maxColorComponent > 0f;
                    mat.SetColor("_EmissionColor", spec.Emission);
                    SetKeyword(mat, "_EMISSION", emits);
                    mat.globalIlluminationFlags = emits ? MaterialGlobalIlluminationFlags.RealtimeEmissive
                        : MaterialGlobalIlluminationFlags.EmissiveIsBlack;
                }

                SetTransparent(mat, spec.Transparent);

                // The sky is a cylinder seen from inside.
                if (spec.Unlit)
                    mat.SetFloat("_Cull", (float)CullMode.Off);
                EditorUtility.SetDirty(mat);
                result[pair.Key] = mat;
            }

            result["Particle"] = ParticleMaterial();
            AssetDatabase.SaveAssets();
            return result;
        }

        /// <summary>
        /// Polygon Arsenal ships for the built-in pipeline: its particles use the legacy particle
        /// shaders (magenta under URP) and its own unlit additive one. Every material it has is moved
        /// onto URP's particle shader, additive where it glowed and alpha blended where it did not,
        /// keeping its texture and tint. Safe to rerun: a material already on URP is left alone.
        /// </summary>
        private static void ConvertVfxMaterials()
        {
            Shader urp = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            foreach (string guid in AssetDatabase.FindAssets("t:Material", new[] { "Assets/Plugins/Polygon Arsenal" }))
            {
                var mat = AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(guid));
                if (mat == null || mat.shader == urp)
                    continue;

                string shaderName = mat.shader != null ? mat.shader.name : string.Empty;
                if (shaderName.StartsWith("Universal Render Pipeline"))
                    continue;

                if (shaderName.Contains("LitSurface"))
                {
                    // Solid bits of the effects (debris, orbs): plain URP Lit with their colour.
                    Texture solidTexture = mat.HasProperty("_MainTex") ? mat.GetTexture("_MainTex") : null;
                    Color solidColour = mat.HasProperty("_Color") ? mat.GetColor("_Color") : Color.white;
                    mat.shader = Shader.Find("Universal Render Pipeline/Lit");
                    mat.SetTexture("_BaseMap", solidTexture);
                    mat.SetColor("_BaseColor", solidColour);
                    EditorUtility.SetDirty(mat);
                    continue;
                }

                Texture texture = mat.HasProperty("_MainTex") ? mat.GetTexture("_MainTex") : null;
                Color tint = mat.HasProperty("_TintColor") ? mat.GetColor("_TintColor") * 2f
                    : mat.HasProperty("_Color") ? mat.GetColor("_Color") : Color.white;
                float glow = mat.HasProperty("_Glow") ? Mathf.Max(1f, mat.GetFloat("_Glow")) : 1f;
                bool additive = shaderName.Contains("Intense") || shaderName.Contains("Additive") || shaderName.Contains("Add") || shaderName.Contains("Rim");

                mat.shader = urp;
                mat.SetTexture("_BaseMap", texture);
                mat.SetColor("_BaseColor", tint * glow);
                mat.SetFloat("_Surface", 1f);
                mat.SetFloat("_Blend", additive ? 2f : 0f);
                mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
                mat.SetFloat("_DstBlend", additive ? (float)BlendMode.One : (float)BlendMode.OneMinusSrcAlpha);
                mat.SetFloat("_SrcBlendAlpha", additive ? 0f : 1f);
                mat.SetFloat("_DstBlendAlpha", additive ? 1f : (float)BlendMode.OneMinusSrcAlpha);
                mat.SetFloat("_ZWrite", 0f);
                mat.SetFloat("_Cull", (float)CullMode.Off);
                SetKeyword(mat, "_SURFACE_TYPE_TRANSPARENT", true);
                mat.SetOverrideTag("RenderType", "Transparent");
                mat.renderQueue = (int)RenderQueue.Transparent;
                EditorUtility.SetDirty(mat);
            }

            AssetDatabase.SaveAssets();
        }

        private static void SetTransparent(Material mat, bool transparent)
        {
            mat.SetFloat("_Surface", transparent ? 1f : 0f);
            mat.SetFloat("_Blend", 0f);
            mat.SetFloat("_SrcBlend", transparent ? (float)BlendMode.SrcAlpha : (float)BlendMode.One);
            mat.SetFloat("_DstBlend", transparent ? (float)BlendMode.OneMinusSrcAlpha : (float)BlendMode.Zero);
            mat.SetFloat("_SrcBlendAlpha", 1f);
            mat.SetFloat("_DstBlendAlpha", transparent ? (float)BlendMode.OneMinusSrcAlpha : (float)BlendMode.Zero);
            mat.SetFloat("_ZWrite", transparent ? 0f : 1f);
            SetKeyword(mat, "_SURFACE_TYPE_TRANSPARENT", transparent);
            mat.SetOverrideTag("RenderType", transparent ? "Transparent" : "Opaque");
            mat.renderQueue = transparent ? (int)RenderQueue.Transparent : -1;
            mat.SetShaderPassEnabled("ShadowCaster", !transparent);
        }

        private static Material ParticleMaterial()
        {
            string path = $"{MaterialsDir}/L2_ParticleAdditive.mat";
            Shader shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, path);
            }

            mat.shader = shader;
            mat.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(TexturesDir + "/T_L2_SoftDot.png"));
            mat.SetColor("_BaseColor", Color.white);
            mat.SetFloat("_Surface", 1f);
            mat.SetFloat("_Blend", 2f);
            mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            mat.SetFloat("_DstBlend", (float)BlendMode.One);
            mat.SetFloat("_SrcBlendAlpha", 0f);
            mat.SetFloat("_DstBlendAlpha", 1f);
            mat.SetFloat("_ZWrite", 0f);
            SetKeyword(mat, "_SURFACE_TYPE_TRANSPARENT", true);
            mat.SetOverrideTag("RenderType", "Transparent");
            mat.renderQueue = (int)RenderQueue.Transparent;
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static void SetKeyword(Material mat, string keyword, bool on)
        {
            if (on) mat.EnableKeyword(keyword);
            else mat.DisableKeyword(keyword);
        }

        // ---------------------------------------------------------------- models

        private static void ConfigureModels(Dictionary<string, Material> materials)
        {
            foreach (string guid in AssetDatabase.FindAssets("t:Model", new[] { ModelsDir }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (!(AssetImporter.GetAtPath(path) is ModelImporter importer))
                    continue;

                // The Z-up to Y-up turn stays on each model's root (see Model); the reactions below
                // are written against the Blender axes of the pivots under it.
                importer.bakeAxisConversion = true;
                importer.globalScale = 1f;
                importer.importCameras = false;
                importer.importLights = false;
                importer.importAnimation = false;
                importer.animationType = ModelImporterAnimationType.None;
                importer.materialImportMode = ModelImporterMaterialImportMode.ImportStandard;
                importer.materialLocation = ModelImporterMaterialLocation.InPrefab;

                foreach (KeyValuePair<string, Material> pair in materials)
                    importer.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), pair.Key), pair.Value);

                importer.SaveAndReimport();
            }
        }

        // ---------------------------------------------------------------- the room

        private static GameObject BuildRoom(Dictionary<string, Material> materials)
        {
            var root = new GameObject("Level2Environment");
            Transform r = root.transform;

            // --- architecture: POLYGON Dungeon's modular walls and tiles on a 5 m grid, shrunk so a
            // module is ModuleSize here. Hub in the middle, library to +Z with the great hall
            // beyond it, the lab to +X and the open observatory balcony to -X.
            var furniture = new List<GameObject>();
            GameObject Static(GameObject go)
            {
                furniture.Add(go);
                return go;
            }

            var shell = new GameObject("Architecture");
            shell.transform.SetParent(r, false);
            const float M = ModuleSize;
            var rooms = new[]
            {
                new Room("Hub", -1.5f, 1.5f, -1.5f, 1.5f),
                new Room("Library", -1.5f, 1.5f, 1.5f, 3.5f),
                new Room("Hall", -2.5f, 2.5f, 3.5f, 6.5f),
                new Room("Lab", 1.5f, 3.5f, -1.5f, 1.5f),
                new Room("Observatory", -3.5f, -1.5f, -1.5f, 1.5f) { Open = true },
            };
            BuildShell(shell.transform, rooms);
            MarkStatic(shell);

            GameObject sky = Model("SkyDome", r, Vector3.zero, 0f);
            foreach (Renderer x in sky.GetComponentsInChildren<Renderer>())
            {
                x.shadowCastingMode = ShadowCastingMode.Off;
                x.receiveShadows = false;
            }

            // --- tower room (hub): x, z -4.69..4.69, the fireplace in the middle of the south wall
            float hubEdge = 1.5f * M;
            GameObject hearth = Static(Dungeon("SM_Env_Wall_Fireplace_Alcove_01", r, ArchScale));
            hearth.transform.localRotation = Quaternion.identity;
            PlaceOnFloor(hearth, new Vector3(0f, 0f, -hubEdge - 0.45f));
            GameObject mantel = Static(Dungeon("SM_Env_Wall_Fireplace_Entrance_01", r, ArchScale));
            PlaceOnFloor(mantel, new Vector3(0f, 0f, -hubEdge + 0.25f));
            var fireAnchor = new GameObject("FireAnchor").transform;
            fireAnchor.SetParent(r, false);
            fireAnchor.localPosition = new Vector3(0f, 0.12f, -hubEdge - 0.2f);
            BuildHearth(hearth, fireAnchor, materials);

            GameObject rug = Static(Dungeon("SM_Prop_Rug_03", r, PropScale * 1.15f));
            PlaceOnFloor(rug, new Vector3(0f, 0f, 0.4f));
            float rugTop = Top(rug);

            BuildCauldron(Dungeon("SM_Prop_Cauldron_01", r, PropScale), new Vector3(0f, 0f, -2.2f), materials);
            BuildGlobe(Model("Globe", r, new Vector3(2.4f, 0f, -2.6f), -30f));
            BuildLectern(Model("Lectern", r, new Vector3(-2.5f, 0f, -2.7f), 43f), materials);

            foreach (float z in new[] { -1.2f, 1.2f })
                Against(Static(Dungeon(z < 0 ? "SM_Prop_Bookcase_01" : "SM_Prop_Bookcase_02", r, PropScale)), 270f, hubEdge, z, 0.15f, 180f);

            GameObject sideTable = Static(Dungeon("SM_Prop_Table_Round_01", r, PropScale));
            PlaceOnFloor(sideTable, new Vector3(3.3f, 0f, 2.8f));
            BuildGramophone(Model("Gramophone", r, OnSurface(Centre(sideTable), Top(sideTable)), 200f));
            BuildHat(Model("WizardHat", r, new Vector3(0.7f, rugTop, 0.9f), 25f));

            GameObject logs = Static(Synty("SM_Prop_Wood_Stack_01", r, materials));
            FitHeight(logs, 0.45f);
            PlaceOnFloor(logs, new Vector3(-2.0f, 0f, -4.0f));
            Static(Dungeon("SM_Prop_Candle_Stand_01_Preset", r, PropScale)).transform.localPosition = new Vector3(1.6f, 0f, -3.9f);
            Static(Dungeon("SM_Item_BookPile_01", r, PropScale)).transform.localPosition = new Vector3(-3.7f, 0f, 3.6f);
            AddLight(r, "HubFill", new Vector3(0f, 3.4f, 0f), new Color(1f, 0.82f, 0.62f), 0.7f, 10f, false);

            // --- library: x -4.69..4.69, z 4.69..10.94
            const float libZ0 = 4.69f, libZ1 = 10.94f;
            foreach (float z in new[] { 5.9f, 7.2f, 9.7f })
            {
                Against(Static(Dungeon(z > 9f ? "SM_Prop_Bookcase_03" : "SM_Prop_Bookcase_01", r, PropScale)), 270f, hubEdge, z, 0.15f, 180f);
                Against(Static(Dungeon(z > 9f ? "SM_Prop_Bookcase_03" : "SM_Prop_Bookcase_02", r, PropScale)), 90f, hubEdge, -z, 0.15f, 180f);
            }

            GameObject libRug = Static(Dungeon("SM_Prop_Rug_02", r, PropScale));
            libRug.transform.localRotation = Quaternion.Euler(0f, 90f, 0f) * libRug.transform.localRotation;
            PlaceOnFloor(libRug, new Vector3(0f, 0f, (libZ0 + libZ1) / 2f));

            GameObject readingTable = Static(Dungeon("SM_Prop_Table_01", r, PropScale));
            PlaceOnFloor(readingTable, new Vector3(-2.2f, 0f, 8.3f));
            float readTop = Top(readingTable);
            Vector3 readCentre = Centre(readingTable);
            Static(Dungeon("SM_Item_BookPile_01", r, PropScale)).transform.localPosition = OnSurface(readCentre + new Vector3(0.4f, 0f, 0f), readTop);
            Static(Dungeon("SM_Item_Inkwell_01", r, PropScale)).transform.localPosition = OnSurface(readCentre + new Vector3(-0.2f, 0f, 0.1f), readTop);
            Static(Dungeon("SM_Prop_Candles_02_Preset", r, PropScale)).transform.localPosition = OnSurface(readCentre + new Vector3(-0.6f, 0f, -0.1f), readTop);
            Static(Dungeon("SM_Prop_Stool_01", r, PropScale)).transform.localPosition = readCentre + new Vector3(0f, -readCentre.y, -0.9f);
            BuildChest(Dungeon("SM_Prop_Chest_02", r, PropScale), new Vector3(2.9f, 0f, 8.6f), -90f);
            AddLight(r, "LibraryFill", new Vector3(0f, 2.8f, 7.8f), new Color(1f, 0.82f, 0.6f), 0.8f, 8f, false);

            // --- great hall: x -7.81..7.81, z 10.94..20.31
            const float hallZ0 = 10.94f, hallZ1 = 20.31f, hallSide = 7.81f, hallMid = 15.6f;
            BuildSummoningCircle(Model("SummoningCircle", r, new Vector3(0f, 0.11f, hallMid), 0f), materials);
            foreach (float x in new[] { -3.6f, 3.6f })
            {
                foreach (float z in new[] { 12.6f, 18.6f })
                    Static(Dungeon("SM_Env_Pillar_Round_01", r, ArchScale)).transform.localPosition = new Vector3(x, 0f, z);

                BuildBrazier(Dungeon("SM_Prop_Brazier_01", r, PropScale), new Vector3(x * 0.62f, 0f, hallMid), materials);
            }

            foreach (float z in new[] { 13f, 18.2f })
            {
                Hang(Static(Dungeon("SM_Prop_Wall_Banner_03", r, ArchScale)), 270f, hallSide, z, 2.3f);
                Hang(Static(Dungeon("SM_Prop_Wall_Banner_03", r, ArchScale)), 90f, hallSide, -z, 2.3f);
            }

            GameObject statue = Static(Dungeon("SM_Env_Statue_02", r, ArchScale));
            statue.transform.localRotation = Quaternion.Euler(0f, 180f, 0f) * statue.transform.localRotation;
            PlaceOnFloor(statue, new Vector3(0f, 0f, hallZ1 - 1.0f));

            // The wizard's writing desk in the corner by the windows.
            GameObject desk = Static(Dungeon("SM_Prop_Table_01", r, PropScale));
            desk.transform.localRotation = Quaternion.Euler(0f, 90f, 0f) * desk.transform.localRotation;
            PlaceOnFloor(desk, new Vector3(-hallSide + 1.1f, 0f, hallZ1 - 2.6f));
            float deskTop = Top(desk);
            Vector3 deskCentre = Centre(desk);
            Static(Dungeon("SM_Prop_Stool_01", r, PropScale)).transform.localPosition = deskCentre + new Vector3(0.95f, -deskCentre.y, 0f);
            Static(Dungeon("SM_Item_BookPile_01", r, PropScale)).transform.localPosition = OnSurface(deskCentre + new Vector3(0f, 0f, 0.55f), deskTop);
            Static(Dungeon("SM_Prop_Candles_01_Preset", r, PropScale)).transform.localPosition = OnSurface(deskCentre + new Vector3(0.05f, 0f, -0.6f), deskTop);
            BuildCrystalBall(Model("CrystalBall", r, OnSurface(deskCentre, deskTop), 0f));

            foreach (float x in new[] { 4.6f, 6.0f })
                Against(Static(Dungeon("SM_Prop_Bookcase_02", r, PropScale)), 0f, hallZ1, x, 0.15f, 180f);

            // Stores by the way in.
            foreach ((string name, Vector3 at, float yaw) in new[]
                     {
                         ("SM_Prop_Barrel_01", new Vector3(6.6f, 0f, 11.9f), 0f),
                         ("SM_Prop_Barrel_03", new Vector3(5.8f, 0f, 11.7f), 30f),
                         ("SM_Prop_Crate_Wood_01", new Vector3(6.7f, 0f, 13.0f), 10f),
                         ("SM_Prop_Crate_Wood_04", new Vector3(-6.6f, 0f, 11.9f), -15f),
                     })
            {
                GameObject store = Static(Dungeon(name, r, PropScale));
                store.transform.localRotation = Quaternion.Euler(0f, yaw, 0f) * store.transform.localRotation;
                PlaceOnFloor(store, at);
            }

            AddLight(r, "HallFill", new Vector3(0f, 3.6f, hallMid), new Color(1f, 0.8f, 0.6f), 0.9f, 12f, false);
            Vfx("Environment/Fireflies/FireFliesPurple", r, new Vector3(0f, 1.6f, hallMid), 1.2f);

            // --- lab: x 4.69..10.94, z -4.69..4.69
            const float labX1 = 10.94f;
            GameObject table = Static(Model("Workbench", r, Vector3.zero, 0f));
            Against(table, 90f, labX1, 0f, 0.2f);
            float tableTop = Top(table);
            Vector3 tableCentre = Centre(table);
            Vector3 alongTable = Vector3.forward;
            Vector3 onTable = tableCentre + Vector3.left * 0.05f;
            BuildPotion(Model("PotionRound", r, OnSurface(onTable + alongTable * 0.62f, tableTop), 10f), "L2_Potion", materials);
            BuildPotion(Model("PotionTall", r, OnSurface(onTable + alongTable * 0.45f + Vector3.left * 0.1f, tableTop), 0f), "L2_PotionBlue", materials);
            BuildPotion(Model("PotionCone", r, OnSurface(onTable + alongTable * 0.28f, tableTop), 40f), "L2_PotionPurple", materials);
            BuildPotion(Model("PotionHeart", r, OnSurface(onTable + alongTable * 0.12f + Vector3.left * 0.12f, tableTop), -20f), "L2_PotionRed", materials);
            BuildHourglass(Model("Hourglass", r, OnSurface(onTable - alongTable * 0.25f, tableTop), 20f));
            BuildCandelabra(Model("Candelabra", r, OnSurface(onTable - alongTable * 0.6f, tableTop), 0f));

            GameObject bench2 = Static(Model("Workbench", r, Vector3.zero, 0f));
            Against(bench2, 0f, hubEdge, 7.4f, 0.2f);
            Vector3 bench2Centre = Centre(bench2);
            float bench2Top = Top(bench2);
            BuildAlembic(Model("Alembic", r, OnSurface(bench2Centre + new Vector3(-0.2f, 0f, -0.05f), bench2Top), 180f), materials);
            Static(Dungeon("SM_Item_Scale_01", r, PropScale)).transform.localPosition = OnSurface(bench2Centre + new Vector3(0.45f, 0f, 0f), bench2Top);
            foreach ((string name, float dx) in new[] { ("SM_Item_Jar_01", 0.2f), ("SM_Item_Potion_02", 0.68f) })
                Static(Dungeon(name, r, PropScale * 0.8f)).transform.localPosition = OnSurface(bench2Centre + new Vector3(dx, 0f, 0.1f), bench2Top);

            GameObject labBarrel = Dungeon("SM_Prop_Barrel_02", r, PropScale);
            PlaceOnFloor(labBarrel, new Vector3(10.0f, 0f, -3.8f));
            BuildBarrel(labBarrel);
            foreach ((string name, Vector3 at, float yaw) in new[]
                     {
                         ("SM_Prop_Barrel_01", new Vector3(9.1f, 0f, -3.9f), 40f),
                         ("SM_Prop_Crate_Wood_02", new Vector3(5.6f, 0f, -3.8f), 8f),
                         ("SM_Prop_Crate_Wood_05", new Vector3(7.0f, 0f, -3.9f), 0f),
                     })
            {
                GameObject store = Static(Dungeon(name, r, PropScale));
                store.transform.localRotation = Quaternion.Euler(0f, yaw, 0f) * store.transform.localRotation;
                PlaceOnFloor(store, at);
            }

            AddLight(r, "LabFill", new Vector3(7.8f, 2.8f, 0f), new Color(1f, 0.85f, 0.65f), 0.8f, 8f, false);

            // --- observatory: x -10.94..-4.69, z -4.69..4.69, a railing open to the night
            BuildTelescope(Model("Telescope", r, new Vector3(-9.3f, 0f, 3.0f), 90f));
            GameObject obsTable = Static(Dungeon("SM_Prop_Table_Round_01", r, PropScale));
            PlaceOnFloor(obsTable, new Vector3(-6.4f, 0f, 3.2f));
            BuildOrrery(Model("Orrery", r, OnSurface(Centre(obsTable), Top(obsTable)), 0f));
            GameObject obsTable2 = Static(Dungeon("SM_Prop_Table_Round_01", r, PropScale));
            PlaceOnFloor(obsTable2, new Vector3(-6.4f, 0f, -3.2f));
            BuildBell(Model("Bell", r, OnSurface(Centre(obsTable2), Top(obsTable2)), 90f));
            Static(Dungeon("SM_Prop_Stool_01", r, PropScale)).transform.localPosition = new Vector3(-8.4f, 0f, 2.2f);
            foreach (float z in new[] { 3.9f, -3.9f })
                Static(Dungeon("SM_Env_Stone_Lantern_01", r, PropScale)).transform.localPosition = new Vector3(-10.2f, 0f, z);
            Vfx("Environment/Fireflies/FireFliesBlue", r, new Vector3(-7.8f, 1.2f, 0f), 1f);
            AddLight(r, "ObservatoryMoon", new Vector3(-7.8f, 2.8f, 0f), new Color(0.55f, 0.65f, 1f), 0.8f, 9f, false);

            foreach (GameObject go in furniture)
            {
                MarkStatic(go);
                if (go.GetComponentInChildren<Collider>() == null)
                    BoxAround(go, Vector3.zero);
            }

            root.transform.localScale = Vector3.one * RoomScale;
            root.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
            root.transform.localPosition = new Vector3(0f, FloorY, 0f);

            ScaleLightRanges(root, RoomScale);
            foreach (ParticleSystem ps in root.GetComponentsInChildren<ParticleSystem>(true))
            {
                ParticleSystem.MainModule main = ps.main;
                main.scalingMode = ParticleSystemScalingMode.Hierarchy;
            }

            PrefabUtility.SaveAsPrefabAssetAndConnect(root, PrefabPath, InteractionMode.AutomatedAction);
            return root;
        }

        // ---------------------------------------------------------------- props

        private static void BuildPotion(GameObject potion, string liquidMaterial, Dictionary<string, Material> materials)
        {
            Renderer liquid = potion.GetComponentsInChildren<Renderer>().First(x => x.name.EndsWith("_Liquid"));
            liquid.sharedMaterial = materials[liquidMaterial];

            Prop(potion, AudioSFXKey.PropClink, 0.5f);
            potion.AddComponent<SwingReaction>().Configure(potion.transform, Vector3.forward, 14f, 3f, 1.3f);
        }

        private static void BuildCrystalBall(GameObject ball)
        {
            Renderer orb = Child(ball, "CrystalBall_Orb").GetComponent<Renderer>();
            Light light = AddLight(ball.transform, "CrystalLight", new Vector3(0f, 0.25f, 0f), new Color(0.65f, 0.5f, 1f), 0.6f, 2.2f, false);

            Prop(ball, AudioSFXKey.PropMagic, 1f);
            ball.AddComponent<GlowPulseReaction>().Configure(new[] { light }, new[] { orb },
                new Color(0.25f, 0.18f, 0.5f), new Color(2.5f, 1.8f, 6f), 5f, 0.17f, 2f);
        }

        private static void BuildHourglass(GameObject hourglass)
        {
            Transform pivot = Child(hourglass, "Hourglass_Pivot");
            Prop(hourglass, AudioSFXKey.PropWhoosh, 1f);
            hourglass.AddComponent<SpinReaction>().Configure(pivot, Vector3.right, 180f, 0.8f, Ease.InOutCubic);
            hourglass.AddComponent<SandFlowReaction>().Configure(
                Child(hourglass, "Hourglass_SandBottom"), Child(hourglass, "Hourglass_SandTop"), 0.8f, 10f);
        }

        private static void BuildCandelabra(GameObject candelabra)
        {
            Transform[] flames = Enumerable.Range(0, 3).Select(i => Child(candelabra, "Candelabra_FlameMesh" + i)).ToArray();
            Light light = AddLight(candelabra.transform, "CandleLight", new Vector3(0f, 0.48f, 0f), new Color(1f, 0.75f, 0.42f), 1.1f, 3f, false);
            LightFlicker flicker = light.gameObject.AddComponent<LightFlicker>();
            flicker.Configure(0.18f, 9f);

            foreach (Transform flame in flames)
                flame.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;

            Prop(candelabra, AudioSFXKey.PropWhoosh, 0.4f);
            candelabra.AddComponent<ToggleReaction>().Configure(
                flames.Select(x => x.gameObject).ToArray(), new Behaviour[] { light, flicker }, true);
        }

        private static void BuildOrrery(GameObject orrery)
        {
            Prop(orrery, AudioSFXKey.PropClink, 1.5f);
            float[] turns = { 360f, 540f, 720f, 1080f };
            for (int i = 0; i < 4; i++)
                orrery.AddComponent<SpinReaction>().Configure(Child(orrery, "Orrery_Arm" + i), Vector3.forward, turns[i], 2.6f, Ease.OutCubic);
        }

        private static void BuildBell(GameObject bell)
        {
            Prop(bell, AudioSFXKey.PropBell, 0.8f);
            bell.AddComponent<SwingReaction>().Configure(Child(bell, "Bell_Swing"), Vector3.right, 32f, 2.2f, 2.2f);
        }

        private static void BuildGlobe(GameObject globe)
        {
            Prop(globe, AudioSFXKey.PropWhoosh, 0.6f);
            globe.AddComponent<SpinReaction>().Configure(Child(globe, "Globe_Spin"), Vector3.forward, 720f, 2.4f, Ease.OutCubic);
        }

        private static void BuildTelescope(GameObject telescope)
        {
            Prop(telescope, AudioSFXKey.None, 1.2f);
            telescope.AddComponent<SpinReaction>().Configure(Child(telescope, "Telescope_Yaw"), Vector3.forward, 35f, 1.1f, Ease.InOutCubic, true);
            telescope.AddComponent<SwingReaction>().Configure(Child(telescope, "Telescope_Tilt"), Vector3.right, 6f, 1.2f, 1.5f);
        }

        private static void BuildLectern(GameObject lectern, Dictionary<string, Material> materials)
        {
            Transform page = Child(lectern, "Spellbook_FlipPivot");
            Renderer rune = Child(lectern, "Spellbook_Rune").GetComponent<Renderer>();

            // The page lies to one side of the spine; flip it towards whichever side lifts it off
            // the book rather than down through the lectern.
            Vector3 axis = Vector3.up;
            Renderer pageMesh = page.GetComponentInChildren<Renderer>();
            float restY = pageMesh.bounds.center.y;
            Quaternion rest = page.localRotation;
            page.localRotation = rest * Quaternion.AngleAxis(90f, axis);
            if (pageMesh.bounds.center.y < restY)
                axis = -axis;
            page.localRotation = rest;

            ParticleSystem sparkles = Particles(rune.transform, "Sparkles", materials, loop: false);
            Style(sparkles, new Vector2(0.6f, 1.2f), new Vector2(0.2f, 0.6f), new Vector2(0.02f, 0.05f),
                Gradient(new Color(0.7f, 0.9f, 1f), new Color(0.45f, 0.7f, 1f), new Color(0.6f, 0.4f, 1f)), -0.1f);
            ShapeCircle(sparkles, 0.12f);
            Burst(sparkles, 24);

            Prop(lectern, AudioSFXKey.PropPage, 0.8f);
            lectern.AddComponent<SpinReaction>().Configure(page, axis, 180f, 0.7f, Ease.InOutSine, true);
            lectern.AddComponent<GlowPulseReaction>().Configure(new Light[0], new[] { rune },
                new Color(0.3f, 0.6f, 0.9f), new Color(2f, 4f, 6f), 1f, 0f, 1.4f);
            lectern.AddComponent<ParticleBurstReaction>().Configure(sparkles);
        }

        private static void BuildGramophone(GameObject gramophone)
        {
            Child(gramophone, "Gramophone_Disc").gameObject.AddComponent<LoopSpin>().Configure(Vector3.forward, 120f);
            Prop(gramophone, AudioSFXKey.None, 1.5f);
            gramophone.AddComponent<NextMusicTrackReaction>();
            gramophone.AddComponent<SpinReaction>().Configure(Child(gramophone, "Gramophone_Crank"), Vector3.right, 720f, 1.2f, Ease.OutCubic);
            gramophone.AddComponent<SwingReaction>().Configure(Child(gramophone, "Gramophone_HornPivot"), Vector3.forward, 5f, 3f, 1f);
        }

        private static void BuildBarrel(GameObject barrel)
        {
            Prop(barrel, AudioSFXKey.PropClink, 0.8f);
            barrel.AddComponent<SwingReaction>().Configure(barrel.transform, Vector3.forward, 5f, 2.5f, 1.2f);
        }

        private static void BuildAlembic(GameObject alembic, Dictionary<string, Material> materials)
        {
            Renderer[] liquids = { Child(alembic, "AL_Liquid").GetComponent<Renderer>(), Child(alembic, "AL_RecvLiquid").GetComponent<Renderer>() };
            Transform flame = Child(alembic, "AL_Flame");
            flame.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
            Light light = AddLight(flame, "AlembicLight", new Vector3(0f, 0.08f, 0f), new Color(0.8f, 0.45f, 1f), 0.5f, 2f, false);
            light.gameObject.AddComponent<LightFlicker>().Configure(0.2f, 9f);

            ParticleSystem fumes = Particles(liquids[0].transform, "Fumes", materials, loop: false);
            Style(fumes, new Vector2(0.8f, 1.5f), new Vector2(0.15f, 0.45f), new Vector2(0.03f, 0.07f),
                Gradient(new Color(0.9f, 0.6f, 1f), new Color(0.7f, 0.35f, 1f), new Color(0.4f, 0.2f, 0.8f)), -0.04f);
            ShapeCircle(fumes, 0.03f);
            Burst(fumes, 22);

            Prop(alembic, AudioSFXKey.PropBubbles, 0.8f);
            alembic.AddComponent<ParticleBurstReaction>().Configure(fumes);
            alembic.AddComponent<GlowPulseReaction>().Configure(new[] { light }, liquids,
                new Color(0.28f, 0.08f, 0.45f), new Color(3f, 1f, 5f), 4f, 0.11f, 1.6f);
        }

        private static void BuildSummoningCircle(GameObject circle, Dictionary<string, Material> materials)
        {
            Transform glow = Child(circle, "SC_Glow");
            Renderer glowMesh = glow.GetComponentInChildren<Renderer>();
            glowMesh.shadowCastingMode = ShadowCastingMode.Off;
            Light light = AddLight(circle.transform, "CircleLight", new Vector3(0f, 0.4f, 0f), new Color(0.45f, 0.7f, 1f), 0.6f, 4f, false);

            ParticleSystem motes = Particles(circle.transform, "Motes", materials, loop: false);
            Style(motes, new Vector2(1.2f, 2.2f), new Vector2(0.4f, 1.1f), new Vector2(0.03f, 0.07f),
                Gradient(new Color(0.7f, 0.9f, 1f), new Color(0.45f, 0.7f, 1f), new Color(0.6f, 0.4f, 1f)), -0.05f);
            ShapeCircle(motes, 1.3f);
            Burst(motes, 60);

            Prop(circle, AudioSFXKey.PropMagic, 2f);
            circle.AddComponent<GlowPulseReaction>().Configure(new[] { light }, new[] { glowMesh },
                new Color(0.35f, 0.7f, 1.2f), new Color(2.5f, 4.5f, 8f), 6f, 0.12f, 2.4f);
            circle.AddComponent<ParticleBurstReaction>().Configure(motes);
        }

        private static void BuildHat(GameObject hat)
        {
            Prop(hat, AudioSFXKey.PropMagic, 1f);
            hat.AddComponent<HopReaction>().Configure(Child(hat, "WizardHat_Mesh"), 0.3f, 360f, 0.9f);
        }

        // ---------------------------------------------------------------- POLYGON Dungeon shell

        private const string DungeonDir = "Assets/PolygonDungeon/Prefabs";

        // The pack is built on a 5 m grid at life size. Its architecture is shrunk so a module is
        // ModuleSize here (the room is shrunk by RoomScale again on top), its props a little less
        // so furniture stays readable from the low camera.
        private const float ModuleSize = 3.125f;
        private const float ArchScale = ModuleSize / 5f;
        private const float PropScale = 0.75f;

        private static Dictionary<string, string> _dungeonPrefabs;

        private sealed class Room
        {
            public readonly string Name;
            public readonly float X0, X1, Z0, Z1;
            public bool Open;

            public Room(string name, float x0, float x1, float z0, float z1)
            {
                Name = name;
                X0 = x0; X1 = x1; Z0 = z0; Z1 = z1;
            }

            public bool Contains(float x, float z) => x > X0 && x < X1 && z > Z0 && z < Z1;
        }

        /// <summary>A POLYGON Dungeon prefab by name, at the given share of its life size.</summary>
        private static GameObject Dungeon(string name, Transform parent, float scale)
        {
            if (_dungeonPrefabs == null)
            {
                _dungeonPrefabs = new Dictionary<string, string>();
                foreach (string guid in AssetDatabase.FindAssets("t:Prefab", new[] { DungeonDir }))
                {
                    string path = AssetDatabase.GUIDToAssetPath(guid);
                    _dungeonPrefabs[Path.GetFileNameWithoutExtension(path)] = path;
                }
            }

            if (!_dungeonPrefabs.TryGetValue(name, out string prefabPath))
                throw new InvalidOperationException($"POLYGON Dungeon has no prefab {name}");

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
            go.transform.localPosition = Vector3.zero;
            go.transform.localScale = prefab.transform.localScale * scale;
            return go;
        }

        /// <summary>
        /// Floors, walls, windows, arches and railings for every room, one module per grid cell edge.
        /// An edge two rooms share is built once - an arch where the plan has a way through, a wall
        /// otherwise. The open room gets a railing instead of outside walls.
        /// </summary>
        private static void BuildShell(Transform parent, Room[] rooms)
        {
            const float M = ModuleSize;
            var doors = new HashSet<string> { Key(-0.5f, 1.5f, 0.5f, 1.5f), Key(-0.5f, 3.5f, 0.5f, 3.5f), Key(1.5f, -0.5f, 1.5f, 0.5f), Key(-1.5f, -0.5f, -1.5f, 0.5f) };
            string fireplace = Key(-0.5f, -1.5f, 0.5f, -1.5f);
            string[] walls = { "SM_Env_Wall_01", "SM_Env_Wall_03", "SM_Env_Wall_04", "SM_Env_Wall_01_Alt", "SM_Env_Wall_05" };
            string[] tiles = { "SM_Env_Tiles_01", "SM_Env_Tiles_02", "SM_Env_Tiles_03", "SM_Env_Tiles_04", "SM_Env_Tiles_06", "SM_Env_Tiles_08" };
            var built = new HashSet<string>();
            var rng = new System.Random(7);

            foreach (Room room in rooms)
            {
                // floor: one 5 m tile per cell, the hall's centre in carved rune tiles
                for (float x = room.X0; x < room.X1 - 0.01f; x += 1f)
                {
                    for (float z = room.Z0; z < room.Z1 - 0.01f; z += 1f)
                    {
                        bool centre = room.Name == "Hall" && Mathf.Abs(x + 0.5f) < 0.6f && Mathf.Abs(z + 0.5f - 5f) < 0.6f;
                        string tile = centre ? "SM_Env_Tiles_Ornate_01" : tiles[rng.Next(tiles.Length)];
                        GameObject floor = Dungeon(tile, parent, ArchScale);
                        floor.transform.localRotation = Quaternion.Euler(0f, 90f * rng.Next(4), 0f) * floor.transform.localRotation;
                        PlaceOnFloor(floor, new Vector3((x + 0.5f) * M, 0f, (z + 0.5f) * M), -0.06f);
                    }
                }

                // the four sides, cell by cell
                var edges = new List<(float ax, float az, float bx, float bz)>();
                for (float x = room.X0; x < room.X1 - 0.01f; x += 1f)
                {
                    edges.Add((x, room.Z0, x + 1f, room.Z0));
                    edges.Add((x, room.Z1, x + 1f, room.Z1));
                }

                for (float z = room.Z0; z < room.Z1 - 0.01f; z += 1f)
                {
                    edges.Add((room.X0, z, room.X0, z + 1f));
                    edges.Add((room.X1, z, room.X1, z + 1f));
                }

                foreach ((float ax, float az, float bx, float bz) in edges)
                {
                    string key = Key(ax, az, bx, bz);
                    if (!built.Add(key))
                        continue;

                    // Which side is outside: test a point just across the edge.
                    float mx = (ax + bx) / 2f, mz = (az + bz) / 2f;
                    float nx = az == bz ? 0f : 0.1f, nz = az == bz ? 0.1f : 0f;
                    bool otherSide = rooms.Any(o => o != room && (o.Contains(mx + nx, mz + nz) || o.Contains(mx - nx, mz - nz)));

                    string module;
                    if (doors.Contains(key))
                        module = "SM_Env_Wall_Archway_01";
                    else if (key == fireplace)
                        module = "SM_Env_Wall_Fireplace_Gap_01";
                    else if (room.Open && !otherSide)
                        module = "SM_Env_Railing_01";
                    else if (!otherSide && room.Name != "Hub" && rng.Next(3) == 0)
                        module = "SM_Env_Wall_Window_01";
                    else
                        module = walls[rng.Next(walls.Length)];

                    Vector3 a = new Vector3(ax * M, 0f, az * M), b = new Vector3(bx * M, 0f, bz * M);
                    Vector3 inside = new Vector3((room.X0 + room.X1) / 2f * M, 0f, (room.Z0 + room.Z1) / 2f * M);
                    PlaceModule(Dungeon(module, parent, ArchScale), a, b, inside);
                }
            }

            foreach (MeshFilter part in parent.GetComponentsInChildren<MeshFilter>())
            {
                if (part.GetComponent<Collider>() == null && part.GetComponentInParent<Collider>() == null)
                    part.gameObject.AddComponent<MeshCollider>();
            }
        }

        private static string Key(float ax, float az, float bx, float bz)
        {
            if (ax > bx || (Mathf.Approximately(ax, bx) && az > bz))
                (ax, az, bx, bz) = (bx, bz, ax, az);
            return string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:F1},{1:F1}-{2:F1},{3:F1}", ax, az, bx, bz);
        }

        /// <summary>
        /// Lays a wall-like module (pivot at one end, running 5 m along its -X) from a to b, with
        /// its +Z face - the decorated side - towards `inside`.
        /// </summary>
        private static void PlaceModule(GameObject module, Vector3 a, Vector3 b, Vector3 inside)
        {
            Quaternion authored = module.transform.localRotation;
            for (int attempt = 0; attempt < 2; attempt++)
            {
                Vector3 run = a - b;
                float yaw = Mathf.Atan2(run.z, -run.x) * Mathf.Rad2Deg;
                Quaternion turn = Quaternion.Euler(0f, yaw, 0f);
                Vector3 face = turn * Vector3.forward;
                if (attempt == 0 && Vector3.Dot(face, inside - (a + b) * 0.5f) < 0f)
                {
                    (a, b) = (b, a);
                    continue;
                }

                module.transform.localRotation = turn * authored;
                module.transform.localPosition = b;
                return;
            }
        }

        private static void BuildHearth(GameObject hearth, Transform anchor, Dictionary<string, Material> materials)
        {
            Light fire = AddLight(anchor, "FireLight", new Vector3(0f, 0.45f, 0.4f), new Color(1f, 0.55f, 0.22f), 3f, 7f, true);
            fire.gameObject.AddComponent<LightFlicker>().Configure(0.3f, 7f);
            Vfx("Environment/Fire/Big/FireBigRed", anchor, Vector3.zero, 0.5f);

            ParticleSystem sparks = Particles(anchor, "Sparks", materials, loop: false);
            Style(sparks, new Vector2(0.8f, 1.6f), new Vector2(1.2f, 2.6f), new Vector2(0.025f, 0.05f),
                Gradient(new Color(1f, 0.95f, 0.6f), new Color(1f, 0.6f, 0.15f), new Color(1f, 0.3f, 0.05f)), 0.15f);
            ShapeBox(sparks, new Vector3(0.6f, 0.05f, 0.2f));
            Burst(sparks, 40);

            Prop(hearth, AudioSFXKey.PropFire, 1.2f);
            hearth.AddComponent<GlowPulseReaction>().Configure(new[] { fire }, new Renderer[0],
                Color.black, Color.black, 2.2f, 0f, 1.6f);
            hearth.AddComponent<ParticleBurstReaction>().Configure(sparks);
        }

        private static void BuildCauldron(GameObject cauldron, Vector3 at, Dictionary<string, Material> materials)
        {
            PlaceOnFloor(cauldron, at);
            float top = Top(cauldron);
            var surface = new GameObject("Surface").transform;
            surface.SetParent(cauldron.transform.parent, false);
            surface.localPosition = new Vector3(at.x, top - 0.08f, at.z);
            surface.SetParent(cauldron.transform, true);

            Light glow = AddLight(surface, "CauldronLight", new Vector3(0f, 0.35f, 0f), new Color(0.55f, 1f, 0.6f), 0.6f, 2.6f, false);
            glow.gameObject.AddComponent<LightFlicker>().Configure(0.12f, 2f);
            Vfx("Environment/Bubbles/BubblesAcid", surface, Vector3.zero, 0.4f);

            ParticleSystem bubbles = Particles(surface, "Bubbles", materials, loop: false);
            Style(bubbles, new Vector2(0.9f, 1.6f), new Vector2(0.4f, 1.0f), new Vector2(0.05f, 0.12f),
                Gradient(new Color(0.7f, 1f, 0.7f), new Color(0.35f, 1f, 0.45f), new Color(0.2f, 0.7f, 0.3f)), -0.05f);
            ShapeCircle(bubbles, 0.25f);
            Burst(bubbles, 30);

            Prop(cauldron, AudioSFXKey.PropBubbles, 0.8f);
            cauldron.AddComponent<ParticleBurstReaction>().Configure(bubbles);
            cauldron.AddComponent<GlowPulseReaction>().Configure(new[] { glow }, new Renderer[0],
                Color.black, Color.black, 4f, 0.13f, 1.8f);
        }

        private static void BuildChest(GameObject chest, Vector3 at, float yaw)
        {
            chest.transform.localRotation = Quaternion.Euler(0f, yaw, 0f) * chest.transform.localRotation;
            PlaceOnFloor(chest, at);
            Prop(chest, AudioSFXKey.PropClink, 0.8f);

            // The pack's chests are one piece, so this one rattles - locked, and full of something.
            chest.AddComponent<SwingReaction>().Configure(chest.transform, Vector3.forward, 4f, 6f, 0.7f);
            GameObject sparkle = Vfx("Interactive/Sparkle/SparkleYellow", chest.transform, new Vector3(0f, 0.5f, 0f), 0.5f);
            foreach (ParticleSystem ps in sparkle.GetComponentsInChildren<ParticleSystem>(true))
            {
                ParticleSystem.MainModule main = ps.main;
                main.loop = false;
                main.playOnAwake = false;
            }

            chest.AddComponent<ParticleBurstReaction>().Configure(sparkle.GetComponentsInChildren<ParticleSystem>(true));
        }

        private static void BuildBrazier(GameObject brazier, Vector3 at, Dictionary<string, Material> materials)
        {
            PlaceOnFloor(brazier, at);
            var anchor = new GameObject("FireAnchor").transform;
            anchor.SetParent(brazier.transform.parent, false);
            anchor.localPosition = new Vector3(at.x, Top(brazier) - 0.05f, at.z);
            anchor.SetParent(brazier.transform, true);

            Light light = AddLight(anchor, "BrazierLight", new Vector3(0f, 0.35f, 0f), new Color(1f, 0.58f, 0.25f), 1.6f, 5f, false);
            LightFlicker flicker = light.gameObject.AddComponent<LightFlicker>();
            flicker.Configure(0.3f, 7f);
            GameObject flames = Vfx("Environment/Fire/Small/FireSmallRed", anchor, Vector3.zero, 0.45f);

            Prop(brazier, AudioSFXKey.PropFire, 0.6f);
            brazier.AddComponent<ToggleReaction>().Configure(new[] { flames }, new Behaviour[] { light, flicker }, true);
        }

        // ---------------------------------------------------------------- the scene

        private static void BuildScene(GameObject room)
        {
            Scene current = room.scene;
            Scene gameplay = EditorSceneManager.OpenScene(GameplayScenePath, OpenSceneMode.Additive);

            GameObject Copy(string name)
            {
                GameObject source = gameplay.GetRootGameObjects().FirstOrDefault(x => x.name == name);
                if (source == null)
                    throw new InvalidOperationException($"{name} is missing from {GameplayScenePath}");

                GameObject copy = Object.Instantiate(source);
                copy.name = name;
                SceneManager.MoveGameObjectToScene(copy, current);
                return copy;
            }

            GameObject camera = Copy("Main Camera");
            GameObject light = Copy("Directional Light");
            Copy("PostProcessingVolume");
            Copy("EventSystem");

            GameObject sourceContext = gameplay.GetRootGameObjects().First(x => x.name == "SceneContext");
            var sourceCameraInstaller = sourceContext.GetComponentInChildren<CameraServiceInstaller>(true);

            var contextObject = new GameObject("SceneContext");
            var context = contextObject.AddComponent<SceneContext>();
            contextObject.AddComponent<ContextInitializatorTrigger>();

            var installers = new GameObject("Installers");
            installers.transform.SetParent(contextObject.transform, false);
            var cameraInstaller = installers.AddComponent<CameraServiceInstaller>();
            EditorUtility.CopySerialized(sourceCameraInstaller, cameraInstaller);
            var cameraInstallerSo = new SerializedObject(cameraInstaller);
            cameraInstallerSo.FindProperty("mainCamera").objectReferenceValue = camera.GetComponent<MainCamera>();
            cameraInstallerSo.ApplyModifiedPropertiesWithoutUndo();
            var interactables = installers.AddComponent<InteractablesInstaller>();

            var contextSo = new SerializedObject(context);
            SerializedProperty list = contextSo.FindProperty("_monoInstallers");
            list.arraySize = 2;
            list.GetArrayElementAtIndex(0).objectReferenceValue = cameraInstaller;
            list.GetArrayElementAtIndex(1).objectReferenceValue = interactables;
            contextSo.ApplyModifiedPropertiesWithoutUndo();

            EditorSceneManager.CloseScene(gameplay, true);

            // Night: the sun becomes a low moon through the windows, the sky behind the open top is
            // a flat dark blue, and the room is lit mostly by its own fire, candles and magic.
            camera.transform.position = new Vector3(0f, 0f, -1.1f);
            camera.transform.rotation = Quaternion.Euler(45f, 0f, 0f);
            var cam = camera.GetComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.03f, 0.035f, 0.09f);

            var sun = light.GetComponent<Light>();
            sun.color = new Color(0.55f, 0.65f, 1f);
            sun.intensity = 0.35f;
            light.transform.rotation = Quaternion.Euler(38f, 225f, 0f);

            RenderSettings.skybox = null;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.30f, 0.32f, 0.52f);
            RenderSettings.ambientEquatorColor = new Color(0.26f, 0.22f, 0.32f);
            RenderSettings.ambientGroundColor = new Color(0.13f, 0.10f, 0.09f);
            RenderSettings.fog = false;

            EditorSceneManager.MarkSceneDirty(current);
            EditorSceneManager.SaveScene(current, ScenePath);
        }

        // ---------------------------------------------------------------- helpers

        private static GameObject Model(string name, Transform parent, Vector3 position, float yaw)
        {
            var model = AssetDatabase.LoadAssetAtPath<GameObject>($"{ModelsDir}/L2_{name}.fbx");
            if (model == null)
                throw new InvalidOperationException($"Model L2_{name}.fbx is missing from {ModelsDir}");

            var go = (GameObject)PrefabUtility.InstantiatePrefab(model, parent);
            go.name = name;
            go.transform.localPosition = position;

            // The FBX root carries the Z-up to Y-up turn; the parts below it keep Blender's axes, so
            // a pivot's Blender Z is its local forward here, X stays right and Y becomes up.
            go.transform.localRotation = Quaternion.Euler(0f, yaw, 0f) * model.transform.localRotation;
            go.transform.localScale = Vector3.one;
            return go;
        }

        private const string SyntyDir = Home + "/Art/Synty";

        /// <summary>A low-poly prop from the PolygonFarm pack, dressed in its one palette texture.</summary>
        private static GameObject Synty(string name, Transform parent, Dictionary<string, Material> materials)
        {
            var model = AssetDatabase.LoadAssetAtPath<GameObject>($"{SyntyDir}/{name}.fbx");
            if (model == null)
                throw new InvalidOperationException($"{name}.fbx is missing from {SyntyDir}");

            var go = (GameObject)PrefabUtility.InstantiatePrefab(model, parent);
            go.transform.localPosition = Vector3.zero;
            Recolour(go, materials["L2_Synty"]);
            return go;
        }

        private const string VfxDir = "Assets/Plugins/Polygon Arsenal/Prefabs/";

        /// <summary>
        /// An effect from Polygon Arsenal, placed at a point in the parent's room axes. Its
        /// particles follow the hierarchy's scale, so the room's own scale shrinks it to fit.
        /// </summary>
        private static GameObject Vfx(string path, Transform parent, Vector3 offset, float scale)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(VfxDir + path + ".prefab");
            if (prefab == null)
                throw new InvalidOperationException($"Effect {path} is missing from {VfxDir}");

            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
            Quaternion authored = prefab.transform.rotation;
            go.transform.position = parent.position + offset;
            go.transform.rotation = authored;
            go.transform.localScale = prefab.transform.localScale * scale;
            foreach (ParticleSystem ps in go.GetComponentsInChildren<ParticleSystem>(true))
            {
                ParticleSystem.MainModule main = ps.main;
                main.scalingMode = ParticleSystemScalingMode.Hierarchy;
            }

            // A few of the systems still point at Unity's built-in particle material, which URP
            // draws magenta. They get the room's own soft additive dot instead.
            var fallback = AssetDatabase.LoadAssetAtPath<Material>($"{MaterialsDir}/L2_ParticleAdditive.mat");
            foreach (ParticleSystemRenderer renderer in go.GetComponentsInChildren<ParticleSystemRenderer>(true))
            {
                if (!UsableUnderUrp(renderer.sharedMaterial))
                    renderer.sharedMaterial = fallback;
                if (renderer.trailMaterial != null && !UsableUnderUrp(renderer.trailMaterial))
                    renderer.trailMaterial = fallback;
            }

            return go;
        }

        private static bool UsableUnderUrp(Material material)
        {
            if (material == null || material.shader == null || !material.shader.isSupported)
                return false;

            string shader = material.shader.name;
            return !shader.StartsWith("Legacy Shaders") && !shader.StartsWith("Particles/") && shader != "Standard"
                   && !shader.Contains("InternalErrorShader");
        }

        private static GameObject Pack(string name, Transform parent)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PackPrefabs + name + ".prefab");
            if (prefab == null)
                throw new InvalidOperationException($"Pack prefab {name} is missing");

            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = Quaternion.identity;
            return go;
        }

        private static Transform Child(GameObject root, string name)
        {
            Transform found = root.GetComponentsInChildren<Transform>(true).FirstOrDefault(x => x.name == name);
            if (found == null)
                throw new InvalidOperationException($"{root.name} has no child {name}");
            return found;
        }

        /// <summary>Bounds of everything drawn under go, in the room root's space (built at identity).</summary>
        private static Bounds BoundsOf(GameObject go)
        {
            Renderer[] renderers = go.GetComponentsInChildren<Renderer>()
                .Where(x => !(x is ParticleSystemRenderer)).ToArray();
            if (renderers.Length == 0)
                return new Bounds(go.transform.position, Vector3.zero);

            Bounds b = renderers[0].bounds;
            foreach (Renderer x in renderers)
                b.Encapsulate(x.bounds);
            return b;
        }

        private static float Top(GameObject go) => BoundsOf(go).max.y;

        private static Vector3 Centre(GameObject go) => BoundsOf(go).center;

        private static Vector3 OnSurface(Vector3 point, float height) => new Vector3(point.x, height, point.z);

        private static void FitHeight(GameObject go, float height)
        {
            float current = BoundsOf(go).size.y;
            if (current > 1e-4f)
                go.transform.localScale *= height / current;
        }

        private static void FitWidth(GameObject go, float width)
        {
            Vector3 size = BoundsOf(go).size;
            float current = Mathf.Max(size.x, size.z);
            if (current > 1e-4f)
                go.transform.localScale *= width / current;
        }

        private static void PlaceOnFloor(GameObject go, Vector3 point, float height = 0f)
        {
            Bounds b = BoundsOf(go);
            go.transform.position += new Vector3(point.x - b.center.x, height - b.min.y, point.z - b.center.z);
        }

        private static Vector3 WallPoint(float wallDegrees, float distance) =>
            Quaternion.Euler(0f, wallDegrees, 0f) * Vector3.forward * distance;

        /// <summary>Stands go against a wall, its long side along it, facing the room's centre.</summary>
        private static void AlongWall(GameObject go, float wallDegrees, float gap, float turn = 0f)
        {
            Quaternion upright = go.transform.localRotation;
            Vector3 size = BoundsOf(go).size;

            // Turn it so the long side runs along the wall; `turn` fixes a model whose front is
            // its back.
            float extra = (size.x >= size.z ? 0f : 90f) + turn;
            go.transform.localRotation = Quaternion.Euler(0f, wallDegrees + 180f + extra, 0f) * upright;
            go.transform.position += new Vector3(0f, -BoundsOf(go).min.y, 0f);
            PushToWall(go, wallDegrees, gap);
        }

        /// <summary>
        /// Stands go against any straight wall: the wall faces the direction `wallDegrees` and its
        /// inner face lies `plane` metres out that way; `along` slides it sideways along the wall.
        /// </summary>
        private static GameObject Against(GameObject go, float wallDegrees, float plane, float along,
            float gap = 0.04f, float turn = 0f)
        {
            Quaternion upright = go.transform.localRotation;
            Vector3 size = BoundsOf(go).size;
            float extra = (size.x >= size.z ? 0f : 90f) + turn;
            go.transform.localRotation = Quaternion.Euler(0f, wallDegrees + 180f + extra, 0f) * upright;
            go.transform.position += new Vector3(0f, -BoundsOf(go).min.y, 0f);
            Slide(go, wallDegrees, plane - gap, along);
            return go;
        }

        /// <summary>Hangs go on any straight wall at a height (see <see cref="Against"/>).</summary>
        private static void Hang(GameObject go, float wallDegrees, float plane, float along, float height, float turn = 0f)
        {
            go.transform.localRotation = Quaternion.Euler(0f, wallDegrees + 180f + turn, 0f) * go.transform.localRotation;
            go.transform.position += new Vector3(0f, height - BoundsOf(go).center.y, 0f);
            Slide(go, wallDegrees, plane - 0.02f, along);
        }

        private static void Slide(GameObject go, float wallDegrees, float plane, float along)
        {
            Quaternion wall = Quaternion.Euler(0f, wallDegrees, 0f);
            Vector3 direction = wall * Vector3.forward;
            Vector3 tangent = wall * Vector3.right;
            Bounds b = BoundsOf(go);
            go.transform.position += new Vector3(-b.center.x, 0f, -b.center.z);
            b = BoundsOf(go);
            float reach = Mathf.Abs(direction.x) * b.extents.x + Mathf.Abs(direction.z) * b.extents.z;
            go.transform.position += direction * (plane - reach) + tangent * along;
        }

        private static void Recolour(GameObject go, Material material)
        {
            foreach (Renderer renderer in go.GetComponentsInChildren<Renderer>())
                renderer.sharedMaterials = Enumerable.Repeat(material, renderer.sharedMaterials.Length).ToArray();
        }

        /// <summary>Hangs go on a wall at a height, facing the room's centre.</summary>
        private static void OnWall(GameObject go, float wallDegrees, float height, float turn = 0f)
        {
            go.transform.localRotation = Quaternion.Euler(0f, wallDegrees + 180f + turn, 0f);
            Bounds b = BoundsOf(go);
            go.transform.position += new Vector3(0f, height - b.center.y, 0f);
            PushToWall(go, wallDegrees, 0.02f);
        }

        private static void PushToWall(GameObject go, float wallDegrees, float gap)
        {
            Vector3 direction = Quaternion.Euler(0f, wallDegrees, 0f) * Vector3.forward;
            Bounds b = BoundsOf(go);
            go.transform.position += new Vector3(-b.center.x, 0f, -b.center.z);
            b = BoundsOf(go);
            float reach = Mathf.Abs(direction.x) * b.extents.x + Mathf.Abs(direction.z) * b.extents.z;

            // Bounds of a turned object are loose on the diagonal walls; the corner they leave is
            // a few centimetres the eye does not miss.
            float distance = Apothem - gap - reach * (Mathf.Abs(direction.x) > 0.1f && Mathf.Abs(direction.z) > 0.1f ? 0.75f : 1f);
            go.transform.position += direction * distance;
        }

        private static void BoxAround(GameObject go, Vector3 extraCentre)
        {
            Bounds world = BoundsOf(go);
            var box = go.AddComponent<BoxCollider>();
            Transform t = go.transform;
            Vector3 min = Vector3.positiveInfinity, max = Vector3.negativeInfinity;
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = world.center + Vector3.Scale(world.extents,
                    new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                Vector3 local = t.InverseTransformPoint(corner);
                min = Vector3.Min(min, local);
                max = Vector3.Max(max, local);
            }

            box.center = (min + max) * 0.5f + extraCentre;
            box.size = Vector3.Max(max - min, Vector3.one * 0.1f);
        }

        private static void Prop(GameObject go, AudioSFXKey sound, float cooldown)
        {
            var prop = go.AddComponent<InteractableProp>();
            var so = new SerializedObject(prop);
            so.FindProperty("sound").intValue = (int)sound;
            so.FindProperty("cooldown").floatValue = cooldown;
            so.ApplyModifiedPropertiesWithoutUndo();
            BoxAround(go, Vector3.zero);
        }

        private static void MarkStatic(GameObject go)
        {
            foreach (Transform t in go.GetComponentsInChildren<Transform>(true))
                GameObjectUtility.SetStaticEditorFlags(t.gameObject, StaticEditorFlags.BatchingStatic
                    | StaticEditorFlags.OccluderStatic | StaticEditorFlags.OccludeeStatic
                    | StaticEditorFlags.ReflectionProbeStatic | StaticEditorFlags.ContributeGI);
        }

        private static Light AddLight(Transform parent, string name, Vector3 localPosition, Color color,
            float intensity, float range, bool shadows)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.position = parent.position + localPosition;
            var light = go.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = color;
            light.intensity = intensity;
            light.range = range;
            light.shadows = shadows ? LightShadows.Soft : LightShadows.None;
            light.lightmapBakeType = LightmapBakeType.Realtime;
            return light;
        }

        // Ranges above are in the room's life-size metres; the room is then shrunk.
        private static void ScaleLightRanges(GameObject root, float scale)
        {
            foreach (Light light in root.GetComponentsInChildren<Light>(true))
                light.range *= scale;
        }

        private static ParticleSystem Particles(Transform parent, string name, Dictionary<string, Material> materials, bool loop)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.position = parent.position;
            go.transform.rotation = Quaternion.LookRotation(Vector3.up);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            ParticleSystem.MainModule main = ps.main;
            main.loop = loop;
            main.playOnAwake = loop;
            main.duration = loop ? 2f : 0.5f;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 200;

            var renderer = go.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = materials["Particle"];
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;

            ParticleSystem.EmissionModule emission = ps.emission;
            emission.rateOverTime = 0f;
            return ps;
        }

        private static void Style(ParticleSystem ps, Vector2 lifetime, Vector2 speed, Vector2 size, Gradient color, float gravity)
        {
            ParticleSystem.MainModule main = ps.main;
            main.startLifetime = new ParticleSystem.MinMaxCurve(lifetime.x, lifetime.y);
            main.startSpeed = new ParticleSystem.MinMaxCurve(speed.x, speed.y);
            main.startSize = new ParticleSystem.MinMaxCurve(size.x, size.y);
            main.gravityModifier = gravity;

            ParticleSystem.ColorOverLifetimeModule col = ps.colorOverLifetime;
            col.enabled = true;
            col.color = color;

            ParticleSystem.SizeOverLifetimeModule sol = ps.sizeOverLifetime;
            sol.enabled = true;
            sol.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 1f, 1f, 0.3f));
        }

        private static Gradient Gradient(Color a, Color b, Color c)
        {
            var g = new Gradient();
            g.SetKeys(
                new[] { new GradientColorKey(a, 0f), new GradientColorKey(b, 0.5f), new GradientColorKey(c, 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.12f), new GradientAlphaKey(0.8f, 0.6f), new GradientAlphaKey(0f, 1f) });
            return g;
        }

        private static void ShapeBox(ParticleSystem ps, Vector3 size)
        {
            ParticleSystem.ShapeModule shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(size.x, size.z, size.y);
        }

        private static void ShapeCircle(ParticleSystem ps, float radius)
        {
            ParticleSystem.ShapeModule shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 8f;
            shape.radius = radius;
        }

        private static void Rate(ParticleSystem ps, float rate)
        {
            ParticleSystem.EmissionModule emission = ps.emission;
            emission.rateOverTime = rate;
        }

        private static void Burst(ParticleSystem ps, int count)
        {
            ParticleSystem.EmissionModule emission = ps.emission;
            emission.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)count) });
        }
    }
}
