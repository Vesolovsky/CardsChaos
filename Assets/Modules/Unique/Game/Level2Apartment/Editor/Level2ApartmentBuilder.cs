using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CardsChaos.Cards;
using PrimeTween;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Vesolovsky.Core.Audio;
using Vesolovsky.Game.Interactables;
using Vesolovsky.Game.Services.Save;
using Zenject;
using Object = UnityEngine.Object;

// The namespace the project's other builders use - see MainMenuNewsBuilder for why it is not
// Vesolovsky.Game.Editor.
namespace Vesolovsky.Game.Views.Editor
{
    /// <summary>
    /// Builds the apartment version of level 2 out of nothing but level 1. Its own scene, next to the
    /// wizard's tower and independent of it: Level2ApartmentScene.unity.
    ///
    /// The scene starts as a copy of level 1, so the camera rig, the fog, the post-processing, the
    /// lights and the game's systems are level 1's own. Its furniture is level 1's too, moved as whole
    /// dressed groups - the kitchen with every can and egg on its counters, the dinner table as it was
    /// laid - with every override the objects had in level 1 intact. The walls, floors, moldings and
    /// ceilings come from Apt_Shell.fbx, which is cut in Blender from the house's own meshes.
    ///
    /// ApartmentPlan.json carries the floor plan out of Blender: the wall backing, where each group
    /// goes, the door frames. Rerunnable; each run rebuilds the scene from the base copy, so hand edits
    /// to Level2ApartmentScene.unity do not survive one - stop running this once the room is hand-tuned.
    /// </summary>
    public static class Level2ApartmentBuilder
    {
        private const string Home = "Assets/Modules/Unique/Game/Level2Apartment";
        private const string ShellPath = Home + "/Art/Apt_Shell.fbx";
        private const string ModulesPath = Home + "/Art/Apt_WallModules.fbx";
        private const string ModulePrefabs = Home + "/WallModules";
        private const string ModelPrefabs = Home + "/Models";
        private const string PlanPath = Home + "/ApartmentPlan.json";
        private const string BaseScenePath = Home + "/Level2ApartmentBase.unity";
        public const string ScenePath = Home + "/Level2ApartmentScene.unity";

        private const string Level1ScenePath = "Assets/Modules/Unique/Game/GameplayScene.unity";
        private const string CatalogPath = "Assets/Modules/Unique/Game/Level2/Level2CardCatalog.asset";
        private const string PackMaterials = "Assets/StylArts/StylizedHouseInterior/HDRP/Art/Materials/";
        private const string PackPrefabs = "Assets/StylArts/StylizedHouseInterior/HDRP/Art/Prefabs/";
        private const string LookPath = Home + "/ApartmentLook.json";
        private const string NewAssetsPath = Home + "/ApartmentNew.json";
        private const string TexturesDir = Home + "/Art/Textures";
        private const string MaterialsDir = Home + "/Art/Materials";

        private static readonly string[] ShellMaterials =
        {
            "M_Base_Mat_2", "M_Base_Mat_3", "M_Walls_Tile", "M_Wallpaper_A", "M_Kitchen_Wall", "M_Backsplash",
            "M_Molding_Trim", "M_Wood_Floor", "M_Bathroom_Floor_Tiles", "M_Popcorn_Ceiling",
        };

        // Level 1 roots with no place in a room that has no cards yet and is not the house.
        private static readonly string[] Level1OnlyRoots =
        {
            "EnviroCards", "Letters", "TrailerThingies", "Plane", "Floors", "LevelPortal_ToLevel2",
        };

        // Parts of the house that the shell replaces, or that only make sense in the house's plan.
        private static readonly string[] HouseParts =
        {
            "House_", "Crown_Molding", "Bathroom_Walls_Trim", "SkySphere",
        };

        [MenuItem("CardsChaos/Levels/Build Level 2 Apartment")]
        public static void Build()
        {
            Plan plan = JsonUtility.FromJson<Plan>(File.ReadAllText(PlanPath));

            Dictionary<string, Dictionary<string, Material>> look = BuildLook();
            NewAssets fresh = BuildNewAssets(look);
            ConfigureModelImport(ShellPath);
            ConfigureModelImport(ModulesPath);
            BuildModulePrefabs(plan, look);
            EnsureBaseScene();

            AssetDatabase.DeleteAsset(ScenePath);
            AssetDatabase.CopyAsset(BaseScenePath, ScenePath);
            Scene scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

            GameObject enviro = Root(scene, "Enviro");
            var apartment = new GameObject("Apartment");
            SceneManager.MoveGameObjectToScene(apartment, scene);

            GameObject shell = BuildShell(plan, apartment.transform);
            var children = new List<Transform>();
            foreach (Transform child in enviro.transform)
                children.Add(child);

            GameObject floorCollider = children.Select(c => c.gameObject).First(c => c.name == "FloorCollider");
            Transform frameSource = children.First(c => c.name == "Door_Frame_A_26");
            Transform doorSource = children.First(c => c.name == "Assets_Proxy_Door_Proxy_209");
            Transform backingSource = children.First(c => c.name == "Cube6");

            BuildBacking(plan, apartment.transform, backingSource);
            BuildFrames(plan, apartment.transform, frameSource, doorSource);

            var placed = new HashSet<Transform>();
            foreach (Group group in plan.groups)
                MoveGroup(group, children, placed, apartment.transform);

            BuildWindows(plan, children, placed, apartment.transform);
            BuildProps(plan, apartment.transform);
            BuildSolids(plan, apartment.transform);

            floorCollider.transform.SetParent(apartment.transform, true);
            floorCollider.transform.position = new Vector3(0.1f, floorCollider.transform.position.y, 0.95f);

            var leftOver = children.Where(c => c != null && !placed.Contains(c) && c.gameObject != floorCollider)
                .Select(c => c.name).ToArray();
            Debug.Log($"[Level2ApartmentBuilder] Moved {placed.Count} objects; dropped {leftOver.Length} " +
                      "(the house itself, its blockers, a few strays): " + string.Join(", ", leftOver));
            Object.DestroyImmediate(enviro);

            MoveFixture(Root(scene, "DuplicatesBox"), plan.boxPos);
            MoveFixture(Root(scene, "MissingCardDropSpot"), plan.dropPos);

            RemoveModels(apartment.transform);
            SwapModels(apartment.transform, look);
            DressRoundRugs(apartment.transform, fresh);
            StripDoorFrameColliders(apartment.transform);
            MakeClickable(apartment.transform);
            WireContext(scene);
            Relight(scene, apartment.transform);
            ApplyLook(apartment, look);
            BakeReflections(scene, apartment.transform);

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            AssetDatabase.SaveAssets();

            LogShellCheck(shell);
            Debug.Log("[Level2ApartmentBuilder] Built " + ScenePath);
        }

        // ---------------------------------------------------------------- shell

        private static void ConfigureModelImport(string path)
        {
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            var importer = (ModelImporter)AssetImporter.GetAtPath(path);
            importer.importAnimation = false;
            importer.importCameras = false;
            importer.importLights = false;
            importer.isReadable = false;
            importer.importNormals = ModelImporterNormals.Import;
            importer.importTangents = ModelImporterTangents.CalculateMikk;
            importer.materialImportMode = ModelImporterMaterialImportMode.ImportStandard;
            importer.materialLocation = ModelImporterMaterialLocation.InPrefab;

            foreach (string name in ShellMaterials)
            {
                var material = AssetDatabase.LoadAssetAtPath<Material>(PackMaterials + name + ".mat");
                if (material == null)
                {
                    Debug.LogError($"[Level2ApartmentBuilder] Missing pack material {name}.");
                    continue;
                }

                importer.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), name), material);
            }

            importer.SaveAndReimport();
        }

        // The kit for extending the room by hand: each prefab stands on the floor when placed at
        // y = plan.floorY, runs along +X from its origin and is as long as its name says, in world metres.
        private static void BuildModulePrefabs(Plan plan, Dictionary<string, Dictionary<string, Material>> look)
        {
            Directory.CreateDirectory(ModulePrefabs);

            var model = AssetDatabase.LoadAssetAtPath<GameObject>(ModulesPath);
            var instance = (GameObject)PrefabUtility.InstantiatePrefab(model);
            PrefabUtility.UnpackPrefabInstance(instance, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);

            var modules = new List<Transform>();
            foreach (Transform module in instance.transform)
                modules.Add(module);

            foreach (Transform module in modules)
            {
                var root = new GameObject(module.name);
                module.SetParent(root.transform, false);
                module.name = "Model";
                module.localPosition = new Vector3(0f, plan.rootY - plan.floorY, 0f);
                module.localRotation = Quaternion.identity;
                module.localScale = Vector3.one * plan.scale;

                // The file's empties keep an axis turn that their meshes undo; the meshes themselves
                // are already baked upright, so drop both.
                foreach (Transform part in module)
                {
                    part.localPosition = Vector3.zero;
                    part.localRotation = Quaternion.identity;
                    part.localScale = Vector3.one;
                }

                foreach (Transform part in root.GetComponentsInChildren<Transform>(true))
                    GameObjectUtility.SetStaticEditorFlags(part.gameObject, ShellFlags);

                AddModuleColliders(root);
                ApplyLook(root, look);
                PrefabUtility.SaveAsPrefabAsset(root, $"{ModulePrefabs}/{root.name}.prefab");
                Object.DestroyImmediate(root);
            }

            Object.DestroyImmediate(instance);
        }

        private static void AddModuleColliders(GameObject root)
        {
            Bounds bounds = BoundsOf(root);
            const float height = 2.2f;

            if (!root.name.EndsWith("_Doorway", StringComparison.Ordinal))
            {
                var whole = root.AddComponent<BoxCollider>();
                whole.center = new Vector3(bounds.center.x, height / 2f, bounds.center.z);
                whole.size = new Vector3(bounds.size.x, height, bounds.size.z);
                return;
            }

            // Either side of the opening and over it; level 1's door frame fits the gap.
            const float gap = 0.75f;
            const float headFromFloor = 1.73f;
            float side = (bounds.size.x - gap) / 2f;
            foreach (float x in new[] { bounds.min.x + side / 2f, bounds.max.x - side / 2f })
            {
                var jamb = root.AddComponent<BoxCollider>();
                jamb.center = new Vector3(x, height / 2f, bounds.center.z);
                jamb.size = new Vector3(side, height, bounds.size.z);
            }

            var head = root.AddComponent<BoxCollider>();
            head.center = new Vector3(bounds.center.x, (headFromFloor + height) / 2f, bounds.center.z);
            head.size = new Vector3(gap, height - headFromFloor, bounds.size.z);
        }

        private static GameObject BuildShell(Plan plan, Transform parent)
        {
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(ShellPath);
            var shell = (GameObject)PrefabUtility.InstantiatePrefab(model, parent);
            shell.name = "Apt_Shell";
            shell.transform.position = new Vector3(0f, plan.rootY, 0f);
            shell.transform.rotation = Quaternion.identity;
            shell.transform.localScale = Vector3.one * plan.scale;

            foreach (Transform part in shell.GetComponentsInChildren<Transform>(true))
                GameObjectUtility.SetStaticEditorFlags(part.gameObject, ShellFlags);

            return shell;
        }

        private const StaticEditorFlags ShellFlags =
            StaticEditorFlags.BatchingStatic | StaticEditorFlags.OccludeeStatic | StaticEditorFlags.OccluderStatic;

        private static void BuildBacking(Plan plan, Transform parent, Transform source)
        {
            var holder = new GameObject("Backing").transform;
            holder.SetParent(parent, false);

            // A unit of the cube at scale one, so sizes below are plain world sizes.
            GameObject probe = CloneInstance(source);
            probe.transform.SetParent(holder, false);
            probe.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            probe.transform.localScale = Vector3.one;
            Vector3 unit = BoundsOf(probe).size;
            Object.DestroyImmediate(probe);

            foreach (BackingCube cube in plan.cubes)
            {
                GameObject go = CloneInstance(source);
                go.name = cube.name;
                go.transform.SetParent(holder, false);
                go.transform.SetPositionAndRotation(new Vector3(cube.cx, cube.cy, cube.cz), Quaternion.identity);
                go.transform.localScale = new Vector3(cube.sx / unit.x, cube.sy / unit.y, cube.sz / unit.z);
                GameObjectUtility.SetStaticEditorFlags(go, ShellFlags);
            }
        }

        private static void BuildFrames(Plan plan, Transform parent, Transform frame, Transform door)
        {
            var holder = new GameObject("Doors").transform;
            holder.SetParent(parent, false);

            int index = 0;
            foreach (Spot spot in plan.frames)
            {
                GameObject copy = CloneInstance(frame);
                copy.name = "DoorFrame_" + index++;
                copy.transform.SetParent(holder, true);
                copy.transform.position = new Vector3(spot.x, frame.position.y, spot.z);
                copy.transform.rotation = Quaternion.Euler(0f, spot.yaw, 0f);
                copy.transform.localScale = frame.lossyScale;
            }

            GameObject open = CloneInstance(door);
            open.name = "BathroomDoor";
            open.transform.SetParent(holder, true);
            open.transform.position = new Vector3(plan.openDoor.x, door.position.y, plan.openDoor.z);
            open.transform.rotation = Quaternion.Euler(0f, plan.openDoor.yaw, 0f);
            open.transform.localScale = door.lossyScale;
        }

        // ---------------------------------------------------------------- moved furniture

        private static void MoveGroup(Group group, List<Transform> items, HashSet<Transform> placed, Transform parent)
        {
            var holder = new GameObject(group.name).transform;
            holder.SetParent(parent, false);

            foreach (Transform item in items.Where(i => !placed.Contains(i) && Selectable(i) && InRects(i, group.rects)).ToArray())
            {
                Move(item, group.yaw, group.dx, group.dz);
                item.SetParent(holder, true);
                placed.Add(item);
            }
        }

        private static void BuildWindows(Plan plan, List<Transform> items, HashSet<Transform> placed, Transform parent)
        {
            Transform[] window = items
                .Where(i => !placed.Contains(i) && (Selectable(i) || IsWindowGlow(i)) && InRects(i, new[] { plan.windowRect }))
                .ToArray();

            for (int i = 0; i < plan.windowCopies.Length; i++)
            {
                Copy spot = plan.windowCopies[i];
                var holder = new GameObject("window_" + i).transform;
                holder.SetParent(parent, false);

                foreach (Transform part in window)
                {
                    GameObject copy = CloneInstance(part);
                    copy.name = part.name;
                    copy.transform.SetPositionAndRotation(part.position, part.rotation);
                    copy.transform.localScale = part.lossyScale;
                    Move(copy.transform, spot.yaw, spot.dx, spot.dz);
                    copy.transform.SetParent(holder, true);
                }
            }

            var glowHolder = new GameObject("window_glows").transform;
            glowHolder.SetParent(parent, false);
            foreach (Copy spot in plan.glowCopies)
            {
                foreach (Transform part in window.Where(IsWindowGlow))
                {
                    GameObject copy = CloneInstance(part);
                    copy.name = part.name;
                    copy.transform.SetPositionAndRotation(part.position, part.rotation);
                    copy.transform.localScale = part.lossyScale;
                    Move(copy.transform, spot.yaw, spot.dx, spot.dz);
                    copy.transform.SetParent(glowHolder, true);
                }
            }

            foreach (Transform part in window)
                placed.Add(part);
        }

        // Things level 1's house does not have: the bathroom's fixtures, the new kitchen and its dressing.
        private static void BuildProps(Plan plan, Transform parent)
        {
            var holders = new Dictionary<string, Transform>();

            Transform HolderOf(string name)
            {
                if (holders.TryGetValue(name, out Transform found))
                    return found;

                var holder = new GameObject(name).transform;
                holder.SetParent(parent, false);
                holders[name] = holder;
                return holder;
            }

            foreach (Prop prop in plan.props)
            {
                bool own = prop.prefab.StartsWith("Apt_", StringComparison.Ordinal);
                string path = own ? $"{ModelPrefabs}/{prop.prefab}.prefab" : PackPrefabs + prop.prefab + ".prefab";
                var asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (asset == null)
                {
                    Debug.LogError($"[Level2ApartmentBuilder] Missing prefab {path}.");
                    continue;
                }

                var go = (GameObject)PrefabUtility.InstantiatePrefab(asset, HolderOf(prop.holder));
                go.transform.SetPositionAndRotation(new Vector3(prop.x, prop.y, prop.z), Quaternion.Euler(0f, prop.yaw, 0f));
                go.transform.localScale = new Vector3(prop.sx, prop.sy, prop.sz);
            }

            // The worktop, fillers, shelf and fridge were modelled in place.
            var fit = AssetDatabase.LoadAssetAtPath<GameObject>($"{ModelPrefabs}/Apt_KitchenFit.prefab");
            if (fit != null)
                PrefabUtility.InstantiatePrefab(fit, HolderOf("kitchen"));
        }

        private static void BuildSolids(Plan plan, Transform parent)
        {
            var holder = new GameObject("Solids").transform;
            holder.SetParent(parent, false);
            GameObjectUtility.SetStaticEditorFlags(holder.gameObject, ShellFlags);

            foreach (Solid solid in plan.solids)
            {
                var box = holder.gameObject.AddComponent<BoxCollider>();
                box.center = new Vector3((solid.x0 + solid.x1) / 2f, (solid.y0 + solid.y1) / 2f, (solid.z0 + solid.z1) / 2f);
                box.size = new Vector3(solid.x1 - solid.x0, solid.y1 - solid.y0, solid.z1 - solid.z0);
            }
        }

        // The models and textures level 1 does not have: Poly Haven's (CC0, softened in ph_textures.py) and
        // what was modelled for the kitchen. These are plain URP Lit, so they answer to ambient light too.
        private sealed class NewAssets
        {
            public readonly Dictionary<string, Material> Lit = new Dictionary<string, Material>();
        }

        private static NewAssets BuildNewAssets(Dictionary<string, Dictionary<string, Material>> look)
        {
            var result = new NewAssets();
            NewAssetFile file = JsonUtility.FromJson<NewAssetFile>(File.ReadAllText(NewAssetsPath));
            Directory.CreateDirectory(ModelPrefabs);

            foreach (LitMaterial entry in file.lit)
            {
                Material material = CreateLit(entry.name, entry.@base, entry.normal, entry.smooth, entry.metal, entry.color, entry.normalScale,
                    entry.mask, entry.tiling, entry.specular);
                result.Lit[entry.name] = material;
                if (!string.IsNullOrEmpty(entry.replaces))
                    look[entry.replaces] = new Dictionary<string, Material> { [""] = material };
            }

            foreach (NewModel model in file.models)
                BuildNewModel(model);

            return result;
        }

        private static void BuildNewModel(NewModel model)
        {
            string fbx = $"{Home}/Art/{model.model}.fbx";
            AssetDatabase.ImportAsset(fbx, ImportAssetOptions.ForceSynchronousImport);
            var importer = (ModelImporter)AssetImporter.GetAtPath(fbx);
            importer.importAnimation = false;
            importer.importCameras = false;
            importer.importLights = false;
            importer.importNormals = ModelImporterNormals.Import;
            importer.importTangents = ModelImporterTangents.CalculateMikk;
            importer.materialImportMode = ModelImporterMaterialImportMode.ImportStandard;
            importer.materialLocation = ModelImporterMaterialLocation.InPrefab;

            foreach (NewSlot slot in model.slots)
            {
                string name = slot.slot.Replace(".001", "").Replace(".002", "") + "_L2";
                Material material = CreateLit(name, slot.@base, slot.normal, slot.smooth, slot.metal, slot.color, 1f);
                importer.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), slot.slot), material);
            }

            importer.SaveAndReimport();

            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(fbx);
            var source = asset.GetComponentInChildren<MeshRenderer>();
            Mesh mesh = source.GetComponent<MeshFilter>().sharedMesh;

            var root = new GameObject(model.model);
            root.AddComponent<MeshFilter>().sharedMesh = mesh;
            root.AddComponent<MeshRenderer>().sharedMaterials = source.sharedMaterials;

            switch (model.model)
            {
                case "Apt_Armchair":
                case "Apt_DiningTable":
                    root.AddComponent<MeshCollider>().sharedMesh = mesh;
                    break;
                case "Apt_PH_Hutch":
                case "Apt_PH_Shelves":
                case "Apt_PH_PhoneClock":
                case "Apt_Toilet":
                case "Apt_RugTrellis":
                case "Apt_RugGeo":
                case "Apt_Kit_Dresser":
                case "Apt_DiningChair":
                    var box = root.AddComponent<BoxCollider>();
                    box.center = mesh.bounds.center;
                    box.size = mesh.bounds.size;
                    break;
                // The fitted units share the Solids colliders, so a card cannot get under them.
            }

            PrefabUtility.SaveAsPrefabAsset(root, $"{ModelPrefabs}/{model.model}.prefab");
            Object.DestroyImmediate(root);
        }

        private static Material CreateLit(string name, string basePath, string normalPath, float smoothness, float metallic, float[] color, float normalScale,
            string maskPath = null, float tiling = 0f, float specular = 0f)
        {
            Directory.CreateDirectory(MaterialsDir);
            var material = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = name };
            var scale = Vector2.one * (tiling > 0f ? tiling : 1f);

            Texture2D baseMap = LoadTexture(basePath, false);
            if (baseMap != null)
            {
                material.SetTexture("_BaseMap", baseMap);
                material.SetTextureScale("_BaseMap", scale);
            }

            if (color != null && color.Length == 3)
                material.SetColor("_BaseColor", new Color(color[0], color[1], color[2], 1f));

            Texture2D normalMap = LoadTexture(normalPath, true);
            if (normalMap != null)
            {
                material.SetTexture("_BumpMap", normalMap);
                material.SetFloat("_BumpScale", normalScale);
                material.EnableKeyword("_NORMALMAP");
            }

            // The baked parquet's smoothness and occlusion: the map's alpha is multiplied by _Smoothness.
            Texture2D mask = LoadTexture(maskPath, false, true);
            if (mask != null)
            {
                material.SetTexture("_MetallicGlossMap", mask);
                material.EnableKeyword("_METALLICSPECGLOSSMAP");
                material.SetTexture("_OcclusionMap", mask);
                material.SetFloat("_OcclusionStrength", 1f);
                material.EnableKeyword("_OCCLUSIONMAP");
            }

            material.SetFloat("_Smoothness", smoothness);
            material.SetFloat("_Metallic", metallic);
            if (specular > 0f)
            {
                material.SetFloat("_WorkflowMode", 0f);
                material.EnableKeyword("_SPECULAR_SETUP");
                material.SetColor("_SpecColor", new Color(specular, specular, specular, 1f));
            }

            string path = $"{MaterialsDir}/{name}.mat";
            var existing = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (existing != null)
            {
                EditorUtility.CopySerialized(material, existing);
                return existing;
            }

            AssetDatabase.CreateAsset(material, path);
            return material;
        }

        private static Texture2D LoadTexture(string path, bool normal, bool linear = false)
        {
            if (string.IsNullOrEmpty(path))
                return null;

            bool shared = path.StartsWith("FILE:", StringComparison.Ordinal);
            string full = shared ? path.Substring(5) : $"{TexturesDir}/{path}";
            AssetDatabase.ImportAsset(full, ImportAssetOptions.ForceSynchronousImport);
            if (AssetImporter.GetAtPath(full) is TextureImporter importer)
            {
                bool dirty = false;
                if (normal && importer.textureType != TextureImporterType.NormalMap)
                {
                    importer.textureType = TextureImporterType.NormalMap;
                    dirty = true;
                }

                if (linear && importer.sRGBTexture)
                {
                    importer.sRGBTexture = false;
                    dirty = true;
                }

                // This level's own textures keep their full size (the parquet is baked at 4k); shared ones are
                // left as their owners set them.
                if (!shared && importer.maxTextureSize < 4096)
                {
                    importer.maxTextureSize = 4096;
                    dirty = true;
                }

                // The camera looks along the floor at a slant; without this the parquet blurs a metre away.
                if (!shared && importer.anisoLevel < 8)
                {
                    importer.anisoLevel = 8;
                    dirty = true;
                }

                if (dirty)
                    importer.SaveAndReimport();
            }

            return AssetDatabase.LoadAssetAtPath<Texture2D>(full);
        }

        // ---------------------------------------------------------------- the apartment's own look

        // Copies of the pack's materials that use the repainted textures in Art/Textures. Level 1 keeps
        // the originals; only this scene's renderers are pointed at the copies. Source name to variant,
        // with the per-room wallpaper kept apart.
        private static Dictionary<string, Dictionary<string, Material>> BuildLook()
        {
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            Look look = JsonUtility.FromJson<Look>(File.ReadAllText(LookPath));
            Directory.CreateDirectory(MaterialsDir);

            var map = new Dictionary<string, Dictionary<string, Material>>();
            foreach (LookMaterial entry in look.materials)
            {
                var source = AssetDatabase.LoadAssetAtPath<Material>(PackMaterials + entry.source + ".mat");
                if (source == null)
                {
                    Debug.LogError($"[Level2ApartmentBuilder] Missing pack material {entry.source}.");
                    continue;
                }

                var variant = new Material(source) { name = entry.variant };
                foreach (string property in variant.GetTexturePropertyNames())
                {
                    Texture texture = variant.GetTexture(property);
                    if (texture == null)
                        continue;

                    LookTexture swap = entry.textures.FirstOrDefault(t => t.source == texture.name);
                    if (swap != null)
                        variant.SetTexture(property, AssetDatabase.LoadAssetAtPath<Texture2D>($"{TexturesDir}/{swap.target}.png"));
                }

                if (entry.hasColor)
                {
                    var color = new Color(entry.color.r, entry.color.g, entry.color.b, 1f);
                    if (variant.HasProperty("_BaseColor"))
                        variant.SetColor("_BaseColor", color);
                    if (variant.HasProperty("_Color"))
                        variant.SetColor("_Color", color);
                }

                string path = $"{MaterialsDir}/{entry.variant}.mat";
                var existing = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (existing != null)
                {
                    EditorUtility.CopySerialized(variant, existing);
                    variant = existing;
                }
                else
                {
                    AssetDatabase.CreateAsset(variant, path);
                }

                if (!map.TryGetValue(entry.source, out Dictionary<string, Material> rooms))
                    map[entry.source] = rooms = new Dictionary<string, Material>();
                rooms[entry.room ?? ""] = variant;
            }

            AssetDatabase.SaveAssets();
            return map;
        }

        private static void ApplyLook(GameObject root, Dictionary<string, Dictionary<string, Material>> look)
        {
            foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>(true))
            {
                string room = RoomOf(renderer.name);
                Material[] materials = renderer.sharedMaterials;
                bool changed = false;

                for (int i = 0; i < materials.Length; i++)
                {
                    if (materials[i] == null || !look.TryGetValue(materials[i].name, out Dictionary<string, Material> rooms))
                        continue;

                    if (rooms.TryGetValue(room, out Material variant) || rooms.TryGetValue("", out variant))
                    {
                        materials[i] = variant;
                        changed = true;
                    }
                }

                if (changed)
                    renderer.sharedMaterials = materials;
            }
        }

        // The rooms with a wallpaper of their own, from the shell piece's name. A doorway's reveals take
        // the wallpaper of the hall they open off.
        private static string RoomOf(string pieceName)
        {
            if (pieceName.StartsWith("Apt_Hall", StringComparison.Ordinal)
                || pieceName.StartsWith("Apt_KitchenHall", StringComparison.Ordinal))
                return "Hall";

            if (pieceName.StartsWith("Apt_Study", StringComparison.Ordinal)
                || pieceName.StartsWith("Apt_LivingStudy", StringComparison.Ordinal))
                return "Study";

            return "";
        }

        private static void Move(Transform item, float yaw, float dx, float dz)
        {
            Quaternion turn = Quaternion.Euler(0f, yaw, 0f);
            Vector3 position = turn * item.position;
            item.SetPositionAndRotation(new Vector3(position.x + dx, position.y, position.z + dz), turn * item.rotation);
        }

        private static bool Selectable(Transform item)
        {
            if (!item.gameObject.activeInHierarchy || HouseParts.Any(p => item.name.StartsWith(p, StringComparison.Ordinal)))
                return false;

            string prefab = SourceName(item.gameObject);
            if (prefab == "Cube" || prefab == "Plane")
                return false;

            return !item.name.StartsWith("Plane", StringComparison.Ordinal) || IsWindowGlow(item);
        }

        // The lit quad behind a window. It moves with the window; the other planes belong to the house.
        private static bool IsWindowGlow(Transform item)
        {
            return item.TryGetComponent(out Renderer renderer) && renderer.sharedMaterial != null
                && renderer.sharedMaterial.name == "M_Window_EM";
        }

        private static bool InRects(Transform item, Rect2[] rects)
        {
            Vector3 centre = BoundsOf(item.gameObject).center;
            return rects.Any(r => centre.x >= r.x0 && centre.x < r.x1 && centre.z >= r.z0 && centre.z < r.z1);
        }

        // The highest-detail level only, so an LOD's slightly different size cannot move an object across
        // a group's edge.
        private static Bounds BoundsOf(GameObject go)
        {
            Renderer[] renderers = go.GetComponentsInChildren<Renderer>(true)
                .Where(r => !r.name.Contains("_LOD") || r.name.EndsWith("_LOD0", StringComparison.Ordinal))
                .ToArray();

            if (renderers.Length == 0)
                return new Bounds(go.transform.position, Vector3.zero);

            Bounds bounds = renderers[0].bounds;
            foreach (Renderer renderer in renderers)
                bounds.Encapsulate(renderer.bounds);

            return bounds;
        }

        private static string SourceName(GameObject go)
        {
            if (!PrefabUtility.IsAnyPrefabInstanceRoot(go))
                return "";

            GameObject source = PrefabUtility.GetCorrespondingObjectFromSource(go);
            return source != null ? source.name : "";
        }

        // A copy that stays a prefab instance with the original's overrides, where it is one.
        private static GameObject CloneInstance(Transform source)
        {
            if (!PrefabUtility.IsAnyPrefabInstanceRoot(source.gameObject))
                return Object.Instantiate(source.gameObject);

            GameObject asset = PrefabUtility.GetCorrespondingObjectFromSource(source.gameObject);
            var copy = (GameObject)PrefabUtility.InstantiatePrefab(asset, source.gameObject.scene);
            PropertyModification[] overrides = PrefabUtility.GetPropertyModifications(source.gameObject);
            if (overrides != null)
                PrefabUtility.SetPropertyModifications(copy, overrides);

            // Components added on top of the prefab in the scene are not property overrides.
            foreach (Collider collider in source.GetComponents<Collider>())
            {
                if (copy.GetComponent(collider.GetType()) != null)
                    continue;

                Component added = copy.AddComponent(collider.GetType());
                EditorUtility.CopySerialized(collider, added);
            }

            return copy;
        }

        private static void MoveFixture(GameObject fixture, Vector3Data position)
        {
            if (fixture != null)
                fixture.transform.position = new Vector3(position.x, position.y, position.z);
        }

        // ---------------------------------------------------------------- reshaped models

        // Level 1's furniture reshaped in Blender, so the two levels do not visibly share their furniture.
        // Each keeps the original's UVs, so it wears the same painted materials, and stands in the
        // original's transform. Solid means a plain box collider: a card must not be able to slide under
        // a kitchen unit, where nothing could reach it, nor catch on a coat rack's curls.
        private static readonly (string pack, string model, bool solid)[] ModelSwapList =
        {
            ("SM_Desk", "Apt_Desk", false),
            ("SM_SmallTable_01", "Apt_CoffeeTable", false),
            ("SM_TableMin", "Apt_SideTable", false),
            ("SM_TableBasse_01", "Apt_PlainTable", false),
            ("SM_Rack", "Apt_Rack", true),
            ("SM_Carpet_03", "Apt_CarpetStripes", true),
            ("SM_Kitchen_Countertop_B", "Apt_Sink", false),
            // The bathroom's washbasin, its legs taken off (Piotr, 2026-11-11): it hangs on the wall.
            ("SM_Bathroom_Sink", "Apt_BathSink", false),
        };

        // Pack models the bathroom swaps anyway; it keeps the rest exactly as they are.
        private static readonly string[] BathroomSwaps = { "SM_Bathroom_Sink" };

        // Level 1's objects with no place here: the old kitchen, the TV and the radio. The armchairs are
        // replaced by a different model altogether, standing where they stood.
        private static readonly string[] RemovedModels =
        {
            "SM_Kitchen_Countertop_A", "SM_Kitchen_Countertop_C", "SM_Kitchen_Shelf_A", "SM_Stove_A", "SM_Fridge",
            "SM_TVSet", "SM_Radio",
            // Level 1's odd-shaped carpet; Apt_RugGeo lies in the hall instead.
            "SM_Carpet_04",
        };

        // Single objects of the old kitchen that would now be inside a new unit, or hang in front of one, and
        // level 1's rooster mats (the trellis runners take their place).
        private static readonly string[] RemovedObjects = { "Curtain_Towels_Curtain_A", "Trash_Can_2", "SM_Bottles_01", "Kitchen_Mat" };

        private static void RemoveModels(Transform apartment)
        {
            foreach (Transform item in apartment.GetComponentsInChildren<Transform>(true))
            {
                if (item != null && (RemovedModels.Contains(SourceName(item.gameObject))
                                     || RemovedObjects.Any(n => item.name.StartsWith(n, StringComparison.Ordinal))))
                    Object.DestroyImmediate(item.gameObject);
            }
        }

        private static void SwapModels(Transform apartment, Dictionary<string, Dictionary<string, Material>> look)
        {
            Directory.CreateDirectory(ModelPrefabs);

            foreach ((string pack, string model, bool solid) in ModelSwapList)
            {
                // The bathroom keeps the pack's models exactly as they are, its bath mat included.
                Transform[] instances = apartment.GetComponentsInChildren<Transform>(true)
                    .Where(t => SourceName(t.gameObject) == pack && (t.parent.name != "bathroom" || BathroomSwaps.Contains(pack))).ToArray();

                if (instances.Length == 0)
                {
                    Debug.LogWarning($"[Level2ApartmentBuilder] Nothing in the scene uses {pack}.");
                    continue;
                }

                GameObject prefab = BuildModelPrefab(model, solid, TopLevelMaterials(instances[0]), look);

                foreach (Transform old in instances)
                {
                    GameObject fresh = StandIn(prefab, old, model);

                    // An instance may wear other materials than its prefab: level 1's small table has the TV's.
                    var renderer = fresh.GetComponent<MeshRenderer>();
                    renderer.sharedMaterials = FitTo(renderer.GetComponent<MeshFilter>().sharedMesh, TopLevelMaterials(old));
                    Object.DestroyImmediate(old.gameObject);
                }

                Debug.Log($"[Level2ApartmentBuilder] {pack} -> {model}: {instances.Length} placed, " +
                          $"mesh size {prefab.GetComponent<MeshFilter>().sharedMesh.bounds.size}");
            }

            var chair = AssetDatabase.LoadAssetAtPath<GameObject>($"{ModelPrefabs}/Apt_Armchair.prefab");
            foreach (Transform old in apartment.GetComponentsInChildren<Transform>(true)
                         .Where(t => SourceName(t.gameObject) == "SM_LeatherCouch").ToArray())
            {
                StandIn(chair, old, "Apt_Armchair");
                Object.DestroyImmediate(old.gameObject);
            }
        }

        private static GameObject StandIn(GameObject prefab, Transform old, string name)
        {
            var fresh = (GameObject)PrefabUtility.InstantiatePrefab(prefab, old.parent);
            fresh.name = name + "_" + old.GetSiblingIndex();
            fresh.transform.SetPositionAndRotation(old.position, old.rotation);
            fresh.transform.localScale = old.localScale;
            fresh.layer = old.gameObject.layer;
            GameObjectUtility.SetStaticEditorFlags(fresh, GameObjectUtility.GetStaticEditorFlags(old.gameObject));
            return fresh;
        }

        // The round rugs keep level 1's mesh and get a pattern of their own.
        private static void DressRoundRugs(Transform apartment, NewAssets fresh)
        {
            Material[] patterns = { fresh.Lit["M_RugNavy_L2"], fresh.Lit["M_RugGreen_L2"] };
            int next = 0;

            foreach (Transform item in apartment.GetComponentsInChildren<Transform>(true)
                         .Where(t => SourceName(t.gameObject) == "SM_Carpet_01"))
            {
                Material pattern = patterns[next++ % patterns.Length];
                foreach (Renderer renderer in item.GetComponentsInChildren<Renderer>(true))
                    renderer.sharedMaterial = pattern;
            }
        }

        // A frame's box fills its doorway, so nothing, the player included, could walk through it.
        private static void StripDoorFrameColliders(Transform apartment)
        {
            foreach (Transform item in apartment.GetComponentsInChildren<Transform>(true)
                         .Where(t => SourceName(t.gameObject).StartsWith("SM_Door_Frame", StringComparison.Ordinal)).ToArray())
            {
                PrefabUtility.UnpackPrefabInstance(item.gameObject, PrefabUnpackMode.OutermostRoot, InteractionMode.AutomatedAction);
                foreach (Collider collider in item.GetComponentsInChildren<Collider>(true))
                    Object.DestroyImmediate(collider);
            }
        }

        // What the original draws with: its highest LOD's materials, slot by slot.
        private static Material[] TopLevelMaterials(Transform instance)
        {
            Renderer[] renderers = instance.GetComponentsInChildren<Renderer>(true);
            Renderer top = renderers.FirstOrDefault(r => r.name.EndsWith("_LOD0", StringComparison.Ordinal)) ?? renderers.FirstOrDefault();
            return top != null ? top.sharedMaterials : new Material[0];
        }

        private static Material[] FitTo(Mesh mesh, Material[] materials)
        {
            var fitted = new Material[mesh.subMeshCount];
            for (int i = 0; i < fitted.Length; i++)
                fitted[i] = i < materials.Length ? materials[i] : materials.LastOrDefault();

            return fitted;
        }

        private static GameObject BuildModelPrefab(string model, bool solid, Material[] materials,
            Dictionary<string, Dictionary<string, Material>> look)
        {
            string fbx = $"{Home}/Art/{model}.fbx";
            AssetDatabase.ImportAsset(fbx, ImportAssetOptions.ForceSynchronousImport);
            var importer = (ModelImporter)AssetImporter.GetAtPath(fbx);
            importer.importAnimation = false;
            importer.importCameras = false;
            importer.importLights = false;
            importer.importNormals = ModelImporterNormals.Import;
            importer.importTangents = ModelImporterTangents.CalculateMikk;
            importer.materialImportMode = ModelImporterMaterialImportMode.None;
            importer.SaveAndReimport();

            var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(fbx);
            var root = new GameObject(model);
            root.AddComponent<MeshFilter>().sharedMesh = mesh;
            root.AddComponent<MeshRenderer>().sharedMaterials = FitTo(mesh, materials);

            if (solid)
            {
                var box = root.AddComponent<BoxCollider>();
                box.center = mesh.bounds.center;
                box.size = Vector3.Max(mesh.bounds.size, Vector3.one * 0.01f);
            }
            else
            {
                root.AddComponent<MeshCollider>().sharedMesh = mesh;
            }

            ApplyLook(root, look);
            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, $"{ModelPrefabs}/{model}.prefab");
            Object.DestroyImmediate(root);
            return prefab;
        }

        // ---------------------------------------------------------------- clickable things

        private static void MakeClickable(Transform apartment)
        {
            foreach (Transform item in apartment.GetComponentsInChildren<Transform>(true))
            {
                switch (SourceName(item.gameObject))
                {
                    case "Apt_PH_PhoneClock":
                    {
                        // Stands where the old radio stood; it rings instead of changing the music.
                        item.gameObject.AddComponent<SwingReaction>().Configure(item, Vector3.forward, 4f, 7f, 0.8f);
                        Clickable(item, AudioSFXKey.PropBell);
                        break;
                    }
                    case "SM_Toaster":
                    {
                        item.gameObject.AddComponent<HopReaction>().Configure(item, 0.12f, 0f, 0.55f);
                        Clickable(item, AudioSFXKey.PropClink);
                        break;
                    }
                    case "SM_Clock_1":
                    {
                        item.gameObject.AddComponent<SwingReaction>().Configure(item, Vector3.forward, 14f, 2.2f, 2f);
                        Clickable(item, AudioSFXKey.PropBell);
                        break;
                    }
                    case "SM_Broom":
                    {
                        item.gameObject.AddComponent<SwingReaction>().Configure(item, Vector3.right, 6f, 1.6f, 1.6f);
                        Clickable(item, AudioSFXKey.PropWhoosh);
                        break;
                    }
                    case "SM_Door" when item.name == "BathroomDoor":
                    {
                        item.gameObject.AddComponent<SpinReaction>()
                            .Configure(item, Vector3.up, 85f, 0.7f, Ease.OutCubic, backAndForth: true);
                        Clickable(item, AudioSFXKey.PropWhoosh);
                        break;
                    }
                }
            }
        }

        private static void Clickable(Transform item, AudioSFXKey sound)
        {
            foreach (Transform part in item.GetComponentsInChildren<Transform>(true))
                GameObjectUtility.SetStaticEditorFlags(part.gameObject, 0);

            // The cursor needs something to hit; a few of these had no collider in the house.
            if (item.GetComponentInChildren<Collider>(true) == null)
            {
                Bounds world = BoundsOf(item.gameObject);
                var box = item.gameObject.AddComponent<BoxCollider>();
                box.center = item.InverseTransformPoint(world.center);
                Vector3 size = item.InverseTransformVector(world.size);
                box.size = new Vector3(Mathf.Abs(size.x), Mathf.Abs(size.y), Mathf.Abs(size.z));
            }

            var prop = item.gameObject.AddComponent<InteractableProp>();
            var so = new SerializedObject(prop);
            so.FindProperty("sound").intValue = (int)sound;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        // ---------------------------------------------------------------- scene set-up

        private static void EnsureBaseScene()
        {
            if (File.Exists(BaseScenePath))
                return;

            AssetDatabase.CopyAsset(Level1ScenePath, BaseScenePath);
            Scene scene = EditorSceneManager.OpenScene(BaseScenePath, OpenSceneMode.Single);

            foreach (GameObject root in scene.GetRootGameObjects())
            {
                if (Level1OnlyRoots.Contains(root.name))
                    Object.DestroyImmediate(root);
            }

            EditorSceneManager.SaveScene(scene);
        }

        private static void WireContext(Scene scene)
        {
            GameObject context = Root(scene, "SceneContext");
            if (context == null)
            {
                Debug.LogError("[Level2ApartmentBuilder] The scene has no SceneContext.");
                return;
            }

            var cards = context.GetComponentInChildren<CardsInstaller>(true);
            var catalog = AssetDatabase.LoadAssetAtPath<CardCatalog>(CatalogPath);
            if (cards != null && catalog != null)
            {
                var so = new SerializedObject(cards);
                so.FindProperty("catalog").objectReferenceValue = catalog;
                so.ApplyModifiedPropertiesWithoutUndo();
            }

            var sceneContext = context.GetComponent<SceneContext>();
            InteractablesInstaller installer = context.GetComponentInChildren<InteractablesInstaller>(true);
            if (installer == null)
                installer = context.AddComponent<InteractablesInstaller>();

            var contextSo = new SerializedObject(sceneContext);
            SerializedProperty list = contextSo.FindProperty("_monoInstallers");
            for (int i = 0; i < list.arraySize; i++)
            {
                if (list.GetArrayElementAtIndex(i).objectReferenceValue == installer)
                    return;
            }

            list.arraySize++;
            list.GetArrayElementAtIndex(list.arraySize - 1).objectReferenceValue = installer;
            contextSo.ApplyModifiedPropertiesWithoutUndo();
        }

        // Level 1's sun turned with the kitchen. The cabinets and tiles use a shader that answers only
        // to direct light, so they are bright only on faces turned to the sun; the kitchen has been
        // turned a quarter to the left, so the sun goes with it and the same faces stay lit. The
        // bathroom gets a lamp of its own, since two of its tiled walls can never face the sun.
        private static void Relight(Scene scene, Transform apartment)
        {
            foreach (string name in new[] { "Directional Light", "Directional Light_01" })
            {
                GameObject sun = Root(scene, name);
                if (sun != null)
                    sun.transform.rotation = Quaternion.Euler(0f, SunTurn, 0f) * sun.transform.rotation;
            }

            AddLamp(apartment, "BathroomLight", new Vector3(3.07f, 1.05f, -1.17f), 0.85f, 4.5f);

            // Those materials also turn black wherever a wall's shadow falls on them, and in level 1 no
            // cabinet stood in one. A soft fill keeps the kitchen units and the hall's dresser readable.
            AddLamp(apartment, "KitchenFill", new Vector3(-2.9f, 0.72f, -0.95f), 0.45f, 5.5f);
            AddLamp(apartment, "HallFill", new Vector3(0.6f, 1.0f, -1.2f), 0.35f, 3.5f);
        }

        private static void AddLamp(Transform parent, string name, Vector3 position, float intensity, float range)
        {
            var lamp = new GameObject(name).AddComponent<Light>();
            lamp.transform.SetParent(parent, false);
            lamp.transform.position = position;
            lamp.type = LightType.Point;
            lamp.color = new Color(1f, 0.93f, 0.78f);
            lamp.intensity = intensity;
            lamp.range = range;
            lamp.shadows = LightShadows.None;
        }

        private const float SunTurn = -90f;

        // ---------------------------------------------------------------- reflections

        // One box-projected probe per room, baked once here into a cubemap, so the glossy floors (the parquet,
        // the bathroom tiles) reflect the room they are in. At run time that is a single cubemap lookup per
        // pixel, the same work as reflecting the sky, so it costs next to nothing. Screen-space reflections
        // are not in this URP version, and planar ones would draw the scene twice.
        private static readonly (string name, float x0, float x1, float z0, float z1)[] ProbeRooms =
        {
            ("Kitchen", -6.0f, -0.3f, -3.0f, 0.66f),
            ("Hall", -0.16f, 1.33f, -3.0f, 0.66f),
            ("Living", -6.0f, 1.33f, 0.80f, 4.9f),
            ("Study", 1.47f, 6.2f, 0.80f, 4.9f),
            ("Bath", 1.47f, 4.67f, -3.0f, 0.66f),
        };

        private const float CeilingY = 1.32f;
        private const string ReflectionsDir = Home + "/Reflections";

        private static void BakeReflections(Scene scene, Transform apartment)
        {
            Directory.CreateDirectory(ReflectionsDir);
            var holder = new GameObject("ReflectionProbes").transform;
            holder.SetParent(apartment, false);

            // The fog of war is a play-time overlay; it must not end up in the rooms' reflections.
            GameObject fog = Root(scene, "FogOfWar");
            bool fogWasActive = fog != null && fog.activeSelf;
            if (fog != null)
                fog.SetActive(false);

            float floorY = -0.681f;
            foreach ((string name, float x0, float x1, float z0, float z1) in ProbeRooms)
            {
                var probe = new GameObject("Probe_" + name).AddComponent<ReflectionProbe>();
                probe.transform.SetParent(holder, false);
                probe.transform.position = new Vector3((x0 + x1) / 2f, floorY + 0.95f, (z0 + z1) / 2f);
                probe.center = new Vector3(0f, (CeilingY + floorY) / 2f - probe.transform.position.y, 0f);
                probe.size = new Vector3(x1 - x0, CeilingY - floorY, z1 - z0);
                probe.boxProjection = true;
                probe.blendDistance = 0.15f;
                probe.resolution = 256;
                probe.hdr = true;
                probe.mode = UnityEngine.Rendering.ReflectionProbeMode.Custom;
                probe.renderDynamicObjects = true;
                probe.nearClipPlane = 0.05f;
                // The baked rooms come out darker than they play (the pack's shader lights them by hand), so the
                // reflections are lifted; the bathroom's polished floor the most, for the soft mirror look.
                probe.intensity = name == "Bath" ? 2.4f : 1.4f;

                string path = $"{ReflectionsDir}/Probe_{name}.exr";
                if (Lightmapping.BakeReflectionProbe(probe, path))
                {
                    AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
                    probe.customBakedTexture = AssetDatabase.LoadAssetAtPath<Cubemap>(path);
                }
                else
                {
                    Debug.LogWarning($"[Level2ApartmentBuilder] Could not bake the {name} reflection probe.");
                }
            }

            if (fog != null)
                fog.SetActive(fogWasActive);
        }

        private static GameObject Root(Scene scene, string name) =>
            scene.GetRootGameObjects().FirstOrDefault(r => r.name == name);

        // Where a couple of known walls ended up, so a wrong export axis shows in the log, not in a render.
        private static void LogShellCheck(GameObject shell)
        {
            foreach (string name in new[] { "Apt_Living_N_Wall", "Apt_Kitchen_W_Wall", "Apt_Study_E_Wall" })
            {
                Transform part = shell.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == name);
                if (part != null && part.TryGetComponent(out Renderer renderer))
                    Debug.Log($"[Level2ApartmentBuilder] {name} bounds {renderer.bounds.center} size {renderer.bounds.size}");
            }
        }

        // ---------------------------------------------------------------- the plan's JSON

#pragma warning disable 0649
        [Serializable] private class Plan
        {
            public float scale, rootY, floorY;
            public BackingCube[] cubes;
            public Group[] groups;
            public Rect2 windowRect;
            public Copy[] windowCopies;
            public Spot[] frames;
            public Spot openDoor;
            public Vector3Data boxPos, dropPos;
            public Prop[] props;
            public Copy[] glowCopies;
            public Solid[] solids;
        }

        [Serializable] private class Prop { public string prefab, holder; public float x, y, z, yaw, sx, sy, sz; }
        [Serializable] private class Solid { public float x0, x1, y0, y1, z0, z1; }
        [Serializable] private class NewAssetFile { public NewModel[] models; public LitMaterial[] lit; }
        [Serializable] private class NewModel { public string model; public NewSlot[] slots; }
        [Serializable] private class NewSlot { public string slot, @base, normal; public float smooth, metal; public float[] color; }
        // mask: R metallic, G occlusion, A smoothness (URP Lit reads one texture for both slots); tiling 0 means 1.
        // specular > 0 switches to the specular workflow with that grey: a polished floor reflects more than
        // the 4% a plain dielectric does.
        [Serializable] private class LitMaterial { public string name, replaces, @base, normal, mask; public float smooth, metal, normalScale, tiling, specular; public float[] color; }
        [Serializable] private class Look { public LookMaterial[] materials; }

        [Serializable] private class LookMaterial
        {
            public string source, variant, room;
            public LookTexture[] textures;
            public bool hasColor;
            public LookColor color;
        }

        [Serializable] private class LookTexture { public string source, target; }
        [Serializable] private class LookColor { public float r, g, b; }

        [Serializable] private class BackingCube { public string name; public float cx, cy, cz, sx, sy, sz; }
        [Serializable] private class Group { public string name; public Rect2[] rects; public float yaw, dx, dz; }
        [Serializable] private class Rect2 { public float x0, x1, z0, z1; }
        [Serializable] private class Copy { public float yaw, dx, dz; }
        [Serializable] private class Spot { public float x, z, yaw; }
        [Serializable] private class Vector3Data { public float x, y, z; }
#pragma warning restore 0649
    }
}
