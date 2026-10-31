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
            ["L2_Wood"] = new MatSpec { Texture = Grain, Color = new Color(0.62f, 0.40f, 0.25f), Tiling = 2f },
            ["L2_WoodDark"] = new MatSpec { Texture = Grain, Color = new Color(0.36f, 0.23f, 0.15f), Tiling = 2f },
            ["L2_WoodLight"] = new MatSpec { Texture = Grain, Color = new Color(0.85f, 0.64f, 0.42f), Tiling = 2f },
            ["L2_Stone"] = new MatSpec { Texture = Stone, Color = new Color(0.78f, 0.74f, 0.70f), Tiling = 0.4f },
            ["L2_StoneDark"] = new MatSpec { Texture = Stone, Color = new Color(0.48f, 0.46f, 0.47f), Tiling = 0.6f },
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
                EditorUtility.SetDirty(mat);
                result[pair.Key] = mat;
            }

            result["Particle"] = ParticleMaterial();
            AssetDatabase.SaveAssets();
            return result;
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

            // --- architecture
            GameObject tower = Model("TowerRoom", r, Vector3.zero, 0f);
            MarkStatic(tower);
            Child(tower, "TowerRoom_Mesh").gameObject.AddComponent<MeshCollider>();
            BoxAround(Child(tower, "TowerRoom_Floor").gameObject, new Vector3(0f, -0.05f, 0f));
            foreach (Renderer sky in tower.GetComponentsInChildren<Renderer>().Where(x => x.name.Contains("Sky")))
                sky.shadowCastingMode = ShadowCastingMode.Off;

            // Nothing fills the arched doorway, so an invisible wall keeps the camera in the room.
            var door = new GameObject("DoorBlocker");
            door.transform.SetParent(r, false);
            door.transform.localPosition = new Vector3(0f, 1.2f, Apothem + 0.05f);
            door.AddComponent<BoxCollider>().size = new Vector3(1.8f, 2.4f, 0.3f);

            GameObject fireplace = Model("Fireplace", r, new Vector3(0f, 0f, -Apothem + 0.28f), 0f);

            // --- reused pack furniture
            GameObject carpet = Pack("SM_Carpet_01", r);
            FitWidth(carpet, 2.6f);
            PlaceOnFloor(carpet, new Vector3(0f, 0f, -0.3f));

            // New wooden pieces where the pack only has kitchen and diner furniture.
            GameObject table = Model("Workbench", r, Vector3.zero, 0f);
            AlongWall(table, TableWall, 0.08f);
            float tableTop = Top(table);

            GameObject desk = Pack("SM_Desk", r);
            FitHeight(desk, 0.8f);
            AlongWall(desk, DeskWall, 0.08f);
            float deskTop = Top(desk);

            GameObject chair = Model("Stool", r, Vector3.zero, 0f);
            PlaceOnFloor(chair, WallPoint(DeskWall, Apothem - 1.2f));

            GameObject shelf = Model("Bookcase", r, Vector3.zero, 0f);
            AlongWall(shelf, ShelfWall, 0.04f, 180f);

            GameObject sideTable = Model("SideTable", r, Vector3.zero, 0f);
            PlaceOnFloor(sideTable, new Vector3(1.3f, 0f, 2.3f));
            float sideTop = Top(sideTable);

            GameObject plant = Pack("SM_FlowersPlant_01", r);
            FitHeight(plant, 0.75f);
            PlaceOnFloor(plant, WallPoint(WindowNE, Apothem - 0.45f));

            GameObject broom = Pack("SM_Broom", r);
            FitHeight(broom, 1.35f);
            PlaceOnFloor(broom, new Vector3(1.25f, 0f, -2.55f));
            broom.transform.localRotation = Quaternion.Euler(0f, 30f, 12f);

            GameObject clock = Pack("SM_Clock", r);
            FitHeight(clock, 0.45f);
            OnWall(clock, DeskWall, 2.0f, 90f);

            GameObject frameA = Pack("SM_Frames_03", r);
            FitHeight(frameA, 0.6f);
            OnWall(frameA, TableWall, 1.9f);

            foreach (GameObject furniture in new[] { carpet, table, desk, chair, shelf, sideTable, plant, broom, clock, frameA })
            {
                MarkStatic(furniture);
                if (furniture.GetComponentInChildren<Collider>() == null && furniture != carpet)
                    BoxAround(furniture, Vector3.zero);
            }

            // Candles on the desk and the table; light only from the candelabra, the hearth and magic.
            Vector3 deskCentre = Centre(desk);
            Vector3 tableCentre = Centre(table);
            foreach (float along in new[] { 0.6f, 0.68f })
            {
                GameObject candle = Pack("SM_Candle", r);
                FitHeight(candle, along > 0.65f ? 0.13f : 0.2f);
                PlaceOnFloor(candle, deskCentre + new Vector3(-0.1f, 0f, along - (along > 0.65f ? 0.12f : 0f)), deskTop);
                MarkStatic(candle);
            }

            // --- clickable props
            BuildFireplace(fireplace, materials);

            GameObject cauldron = Model("Cauldron", r, new Vector3(0f, 0f, -1.45f), 0f);
            BuildCauldron(cauldron, materials);

            Vector3 alongTable = Quaternion.Euler(0f, TableWall, 0f) * Vector3.right;
            Vector3 onTable = tableCentre + Quaternion.Euler(0f, TableWall, 0f) * Vector3.back * 0.05f;
            BuildPotion(Model("PotionRound", r, OnSurface(onTable + alongTable * 0.62f, tableTop), 10f), "L2_Potion", materials);
            BuildPotion(Model("PotionTall", r, OnSurface(onTable + alongTable * 0.48f + Vector3.right * 0.1f, tableTop), 0f), "L2_PotionBlue", materials);
            BuildPotion(Model("PotionCone", r, OnSurface(onTable + alongTable * 0.32f, tableTop), 40f), "L2_PotionPurple", materials);
            BuildPotion(Model("PotionHeart", r, OnSurface(onTable + alongTable * 0.75f + Vector3.right * 0.12f, tableTop), -20f), "L2_PotionRed", materials);
            BuildCrystalBall(Model("CrystalBall", r, OnSurface(onTable - alongTable * 0.05f, tableTop), 0f));
            BuildHourglass(Model("Hourglass", r, OnSurface(onTable - alongTable * 0.45f + Vector3.right * 0.08f, tableTop), 20f));
            BuildCandelabra(Model("Candelabra", r, OnSurface(onTable - alongTable * 0.7f, tableTop), 0f));

            Vector3 alongDesk = Quaternion.Euler(0f, DeskWall, 0f) * Vector3.right;
            BuildOrrery(Model("Orrery", r, OnSurface(deskCentre - alongDesk * 0.25f, deskTop), 0f));
            BuildBell(Model("Bell", r, OnSurface(deskCentre + alongDesk * 0.3f, deskTop), DeskWall + 180f));

            BuildGlobe(Model("Globe", r, new Vector3(1.35f, 0f, -1.15f), -30f));
            BuildTelescope(Model("Telescope", r, WallPoint(WindowSE, Apothem - 1.0f), WindowSE + 180f));
            BuildLectern(Model("Lectern", r, new Vector3(-1.45f, 0f, -1.55f), 43f), materials);
            BuildGramophone(Model("Gramophone", r, OnSurface(Centre(sideTable), sideTop), 150f));
            BuildHat(Model("WizardHat", r, new Vector3(0.55f, 0f, 0.35f), 25f));

            // --- the room's own light: a cool night through the windows plus a dim warm fill
            AddLight(r, "MoonFill", new Vector3(0f, 3.6f, 0f), new Color(0.6f, 0.66f, 1f), 0.5f, 9f, false);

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

        private static void BuildFireplace(GameObject fireplace, Dictionary<string, Material> materials)
        {
            Transform anchor = Child(fireplace, "Fireplace_FireAnchor");
            Renderer embers = Child(fireplace, "Fireplace_Embers").GetComponent<Renderer>();

            Light fire = AddLight(anchor, "FireLight", new Vector3(0f, 0.35f, 0.35f), new Color(1f, 0.55f, 0.22f), 3f, 6f, true);
            fire.gameObject.AddComponent<LightFlicker>().Configure(0.3f, 7f);

            ParticleSystem flames = Particles(anchor, "Flames", materials, loop: true);
            Style(flames, new Vector2(0.5f, 0.85f), new Vector2(0.25f, 0.6f), new Vector2(0.18f, 0.32f),
                Gradient(new Color(1f, 0.9f, 0.4f), new Color(1f, 0.45f, 0.1f), new Color(0.6f, 0.1f, 0.05f)), -0.15f);
            ShapeBox(flames, new Vector3(0.6f, 0.02f, 0.2f));
            Rate(flames, 45f);

            ParticleSystem sparks = Particles(anchor, "Sparks", materials, loop: false);
            Style(sparks, new Vector2(0.8f, 1.6f), new Vector2(1.2f, 2.6f), new Vector2(0.025f, 0.05f),
                Gradient(new Color(1f, 0.95f, 0.6f), new Color(1f, 0.6f, 0.15f), new Color(1f, 0.3f, 0.05f)), 0.15f);
            ShapeBox(sparks, new Vector3(0.5f, 0.05f, 0.15f));
            Burst(sparks, 40);

            Prop(fireplace, AudioSFXKey.PropFire, 1.2f);
            fireplace.AddComponent<GlowPulseReaction>().Configure(new[] { fire }, new[] { embers },
                new Color(4f, 1.3f, 0.25f), new Color(12f, 4f, 0.8f), 2.2f, 0f, 1.6f);
            fireplace.AddComponent<ParticleBurstReaction>().Configure(sparks);
        }

        private static void BuildCauldron(GameObject cauldron, Dictionary<string, Material> materials)
        {
            Renderer liquid = Child(cauldron, "Cauldron_Liquid").GetComponent<Renderer>();
            Light glow = AddLight(cauldron.transform, "CauldronLight", new Vector3(0f, 0.85f, 0f), new Color(0.55f, 1f, 0.6f), 0.45f, 2.2f, false);
            glow.gameObject.AddComponent<LightFlicker>().Configure(0.12f, 2f);

            ParticleSystem simmer = Particles(liquid.transform, "Simmer", materials, loop: true);
            Style(simmer, new Vector2(0.8f, 1.4f), new Vector2(0.08f, 0.2f), new Vector2(0.03f, 0.07f),
                Gradient(new Color(0.6f, 1f, 0.6f), new Color(0.3f, 0.9f, 0.4f), new Color(0.2f, 0.6f, 0.3f)), -0.02f);
            ShapeCircle(simmer, 0.3f);
            Rate(simmer, 4f);

            ParticleSystem bubbles = Particles(liquid.transform, "Bubbles", materials, loop: false);
            Style(bubbles, new Vector2(0.9f, 1.6f), new Vector2(0.4f, 1.0f), new Vector2(0.05f, 0.12f),
                Gradient(new Color(0.7f, 1f, 0.7f), new Color(0.35f, 1f, 0.45f), new Color(0.2f, 0.7f, 0.3f)), -0.05f);
            ShapeCircle(bubbles, 0.3f);
            Burst(bubbles, 30);

            Prop(cauldron, AudioSFXKey.PropBubbles, 0.8f);
            cauldron.AddComponent<ParticleBurstReaction>().Configure(bubbles);
            cauldron.AddComponent<GlowPulseReaction>().Configure(new[] { glow }, new[] { liquid },
                new Color(0.10f, 0.45f, 0.12f), new Color(1f, 4f, 1.2f), 4f, 0.13f, 1.8f);
        }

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

        private static void BuildHat(GameObject hat)
        {
            Prop(hat, AudioSFXKey.PropMagic, 1f);
            hat.AddComponent<HopReaction>().Configure(Child(hat, "WizardHat_Mesh"), 0.3f, 360f, 0.9f);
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
