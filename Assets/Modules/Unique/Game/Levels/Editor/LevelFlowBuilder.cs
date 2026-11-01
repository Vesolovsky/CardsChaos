using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CardsChaos.Cards;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Vesolovsky.Game.Interactables;
using Vesolovsky.Game.Levels;
using Vesolovsky.Game.MainMenu;
using Vesolovsky.Game.Services.Save;
using Zenject;
using Object = UnityEngine.Object;

// The namespace the project's other builders use - see MainMenuNewsBuilder for why it is not
// Vesolovsky.Game.Editor.
namespace Vesolovsky.Game.Views.Editor
{
    /// <summary>
    /// Wires the way between the levels: the portal prefab, the door in the house that opens on it
    /// once level 1 is finished, level 2's own gameplay scene with the portal back, the empty scene
    /// a trip passes through, the menu's level 2 album and the build list.
    ///
    /// Rerunnable. Level 2's gameplay scene is copied from level 1's only the first time - after
    /// that it is the level's own, and a rerun only replaces the parts it put there (the room, the
    /// portal back) and leaves everything else as it was found. In level 1 it touches the door and
    /// its own portal, nothing else.
    /// </summary>
    public static class LevelFlowBuilder
    {
        private const string Home = "Assets/Modules/Unique/Game/Levels";
        private const string ArtDir = Home + "/Art";
        private const string PortalPrefabPath = Home + "/LevelPortal.prefab";
        private const string TransitScenePath = Home + "/" + GameLevels.TransitSceneName + ".unity";

        private const string Level1ScenePath = "Assets/Modules/Unique/Game/GameplayScene.unity";
        private const string Level2ScenePath = "Assets/Modules/Unique/Game/Level2/Level2GameplayScene.unity";
        private const string MainMenuScenePath = "Assets/Modules/Unique/Game/MainMenu/MainMenu.unity";
        private const string Level2EnvironmentPath = "Assets/Modules/Unique/Game/Level2/Level2Environment.prefab";
        private const string Level2CatalogPath = "Assets/Modules/Unique/Game/Level2/Level2CardCatalog.asset";
        private const string ArchModelPath = "Assets/Modules/Unique/Game/Level2/Art/Models/L2_PortalArch.fbx";
        private const string FontPath = "Assets/Modules/Shared/Game/CommonUI/Fonts/Montserrat/Montserrat-Bold SDF.asset";

        private const string Level1DoorPath = "Enviro/Assets_Proxy_Door_Proxy_208";
        private const string Level1PortalName = "LevelPortal_ToLevel2";
        private const string Level2PortalName = "LevelPortal_ToLevel1";
        private const string Level2ArchName = "PortalArch";

        // Where level 2's way back stands: the far end of the observatory balcony, facing the tower.
        private static readonly Vector3 Level2PortalPosition = new Vector3(5.68f, -0.68f, 0f);

        // The prefab's opening is sized for the house's door (0.70 x 1.56); the arch's is 0.9 x 1.95.
        private const float Level2PortalScale = 1.25f;

        // Level 1 roots that are the house itself - its furniture, its cards, its letters - and so
        // have no place in the copy that becomes level 2.
        private static readonly string[] Level1OnlyRoots =
        {
            "Enviro", "EnviroCards", "Letters", "TrailerThingies", "EnviroAmbient", "Plane", "Floors",
            "FogOfWar", Level1PortalName,
        };

        [MenuItem("CardsChaos/Levels/Build Level Flow")]
        public static void BuildAll()
        {
            Level2Builder.BuildAll();

            BuildPortalPrefab();
            EnsureTransitScene();
            CardCatalog catalog = EnsureLevel2Catalog();
            BuildLevel2Scene(catalog);
            BuildLevel1Portal();
            WireMainMenu(catalog);
            EnsureBuildSettings();

            AssetDatabase.SaveAssets();
            Debug.Log("[LevelFlowBuilder] Level flow built.");
        }

        // ---------------------------------------------------------------- portal prefab

        private static void BuildPortalPrefab()
        {
            Directory.CreateDirectory(ArtDir);
            Material surface = PortalSurfaceMaterial();
            Material streak = ParticleMaterial("M_PortalStreak", "../../Level2/Art/Textures/T_L2_SoftDot.png",
                additive: true, tint: new Color(2.6f, 1.9f, 4.2f, 1f));
            Material sparkle = ParticleMaterial("M_PortalSparkle", "../../Level2/Art/Textures/T_L2_SoftDot.png",
                additive: true, tint: new Color(3f, 2.6f, 4f, 1f));

            var root = new GameObject("LevelPortal");
            var component = root.AddComponent<LevelPortal>();

            var portal = new GameObject("Portal");
            portal.transform.SetParent(root.transform, false);

            // Laid out for the house's door: an opening 0.70 wide and 1.56 tall, standing on the
            // floor. A little larger than that, so the surface tucks in under the frame and not a
            // sliver of the wall behind the door shows round it.
            const float width = 0.74f, height = 1.6f;
            var centre = new Vector3(0f, height / 2f, 0f);

            // The surface faces -Z: the room's side, wherever the portal is put.
            GameObject face = Quad("Surface", portal.transform, centre, new Vector3(width, height, 1f), surface);
            face.GetComponent<MeshRenderer>().sharedMaterial.SetFloat("_Aspect", width / height);

            // Streaks of light sucked in from the rim, spiralling as they go.
            ParticleSystem inward = PortalParticles(portal.transform, "Inflow", centre + new Vector3(0f, 0f, -0.03f), streak);
            ParticleSystem.MainModule main = inward.main;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.9f, 1.4f);
            main.startSpeed = 0f;
            main.startSize = new ParticleSystem.MinMaxCurve(0.012f, 0.03f);
            ParticleSystem.EmissionModule emission = inward.emission;
            emission.rateOverTime = 35f;
            ParticleSystem.ShapeModule shape = inward.shape;
            shape.shapeType = ParticleSystemShapeType.Circle;
            shape.radius = 0.5f;
            shape.radiusThickness = 0.15f;
            shape.scale = new Vector3(width * 0.95f, height * 0.95f, 1f);
            ParticleSystem.VelocityOverLifetimeModule velocity = inward.velocityOverLifetime;
            velocity.enabled = true;
            velocity.space = ParticleSystemSimulationSpace.Local;
            velocity.orbitalZ = new ParticleSystem.MinMaxCurve(2.2f, 3.2f);
            velocity.radial = new ParticleSystem.MinMaxCurve(-0.32f, -0.22f);
            velocity.x = velocity.y = velocity.z = new ParticleSystem.MinMaxCurve(0f);
            var inwardRenderer = inward.GetComponent<ParticleSystemRenderer>();
            inwardRenderer.renderMode = ParticleSystemRenderMode.Stretch;
            inwardRenderer.velocityScale = 0.12f;
            inwardRenderer.lengthScale = 2f;

            // And a few sparks drifting off the rim into the room.
            ParticleSystem sparks = PortalParticles(portal.transform, "Sparks", centre + new Vector3(0f, 0f, -0.05f), sparkle);
            main = sparks.main;
            main.startLifetime = new ParticleSystem.MinMaxCurve(1.2f, 2.4f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.05f, 0.18f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.01f, 0.025f);
            main.gravityModifier = -0.03f;
            emission = sparks.emission;
            emission.rateOverTime = 6f;
            shape = sparks.shape;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(width, height, 0.02f);
            shape.rotation = new Vector3(0f, 180f, 0f);

            var lightObject = new GameObject("PortalLight");
            lightObject.transform.SetParent(portal.transform, false);
            lightObject.transform.localPosition = centre + new Vector3(0f, 0f, -0.3f);
            var light = lightObject.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = new Color(0.45f, 0.5f, 1f);
            light.intensity = 0.9f;
            light.range = 3.2f;
            light.shadows = LightShadows.None;
            lightObject.AddComponent<LightFlicker>().Configure(0.12f, 2f);

            var collider = portal.AddComponent<BoxCollider>();
            collider.center = centre;
            collider.size = new Vector3(width, height, 0.12f);

            var promptObject = new GameObject("Prompt");
            promptObject.transform.SetParent(root.transform, false);
            promptObject.transform.localPosition = new Vector3(0f, height + 0.28f, 0f);
            var prompt = promptObject.AddComponent<TextMeshPro>();
            prompt.font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontPath);
            prompt.text = "Go back in time";
            prompt.fontSize = 1.4f;
            prompt.alignment = TextAlignmentOptions.Center;
            prompt.enableWordWrapping = false;
            prompt.color = new Color(1f, 0.93f, 0.78f);
            prompt.outlineWidth = 0.2f;
            prompt.outlineColor = new Color32(30, 15, 50, 255);
            prompt.rectTransform.sizeDelta = new Vector2(3f, 0.5f);

            component.Configure(GameLevels.Second, false, null, -100f, portal, collider, prompt);

            PrefabUtility.SaveAsPrefabAsset(root, PortalPrefabPath);
            Object.DestroyImmediate(root);
        }

        private static ParticleSystem PortalParticles(Transform parent, string name, Vector3 position, Material material)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = position;
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            ParticleSystem.MainModule main = ps.main;
            main.loop = true;
            main.playOnAwake = true;
            main.maxParticles = 400;
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            main.scalingMode = ParticleSystemScalingMode.Hierarchy;

            ParticleSystem.ColorOverLifetimeModule col = ps.colorOverLifetime;
            col.enabled = true;
            var gradient = new Gradient();
            gradient.SetKeys(
                new[] { new GradientColorKey(new Color(0.75f, 0.85f, 1f), 0f), new GradientColorKey(new Color(0.8f, 0.55f, 1f), 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.15f), new GradientAlphaKey(0.8f, 0.7f), new GradientAlphaKey(0f, 1f) });
            col.color = gradient;

            var renderer = go.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            return ps;
        }

        private static Material PortalSurfaceMaterial()
        {
            string path = $"{ArtDir}/M_PortalSurface.mat";
            Shader shader = Shader.Find("CardsChaos/Portal");
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, path);
            }

            mat.shader = shader;
            mat.SetTexture("_NoiseTex", AssetDatabase.LoadAssetAtPath<Texture2D>($"{ArtDir}/T_PortalNoise.png"));
            mat.SetTexture("_RuneTex", AssetDatabase.LoadAssetAtPath<Texture2D>($"{ArtDir}/T_PortalRunes.png"));

            // Quiet on purpose: a slow, dark blue-violet swirl with a soft light at its heart, one
            // faint ring of runes and a thin glowing edge. Only the edge and the very core reach
            // the bloom threshold.
            mat.SetColor("_CoreColor", new Color(1.2f, 1.05f, 1.9f));
            mat.SetColor("_ColorA", new Color(0.18f, 0.08f, 0.5f));
            mat.SetColor("_ColorB", new Color(0.05f, 0.22f, 0.6f));
            mat.SetColor("_DeepColor", new Color(0.02f, 0.01f, 0.06f));
            mat.SetColor("_RimColor", new Color(1.3f, 0.9f, 2.6f));
            mat.SetColor("_RuneColor", new Color(0.5f, 0.75f, 1.6f));
            mat.SetFloat("_RimWidth", 0.025f);
            mat.SetFloat("_Speed", 0.55f);
            mat.SetFloat("_Twist", 1.6f);
            mat.SetFloat("_Filaments", 0.22f);
            mat.SetVector("_RuneStrength", new Vector4(0.35f, 0f, 0f, 0f));
            mat.SetFloat("_CoreStrength", 0.7f);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static GameObject Quad(string name, Transform parent, Vector3 position, Vector3 scale, Material material)
        {
            GameObject quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            quad.name = name;
            Object.DestroyImmediate(quad.GetComponent<Collider>());
            quad.transform.SetParent(parent, false);
            quad.transform.localPosition = position;
            quad.transform.localScale = scale;
            var renderer = quad.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            return quad;
        }

        private static Material ParticleMaterial(string name, string texture, bool additive, Color? tint = null)
        {
            string path = $"{ArtDir}/{name}.mat";
            Shader shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, path);
            }

            mat.shader = shader;
            string texturePath = Path.GetFullPath(Path.Combine(ArtDir, texture)).Replace('\\', '/');
            texturePath = "Assets" + texturePath.Substring(Application.dataPath.Length);
            mat.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(texturePath));
            mat.SetColor("_BaseColor", tint ?? Color.white);
            mat.SetFloat("_Surface", 1f);
            mat.SetFloat("_Blend", additive ? 2f : 0f);
            mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            mat.SetFloat("_DstBlend", additive ? (float)BlendMode.One : (float)BlendMode.OneMinusSrcAlpha);
            mat.SetFloat("_SrcBlendAlpha", additive ? 0f : 1f);
            mat.SetFloat("_DstBlendAlpha", additive ? 1f : (float)BlendMode.OneMinusSrcAlpha);
            mat.SetFloat("_ZWrite", 0f);
            mat.SetFloat("_Cull", (float)CullMode.Off);
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.SetOverrideTag("RenderType", "Transparent");
            mat.renderQueue = (int)RenderQueue.Transparent;
            EditorUtility.SetDirty(mat);
            return mat;
        }

        // ---------------------------------------------------------------- scenes

        private static void EnsureTransitScene()
        {
            if (File.Exists(TransitScenePath))
                return;

            // Only ever seen behind the scene wipe; a black camera so nothing flashes if it is not.
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var cameraObject = new GameObject("Camera");
            var camera = cameraObject.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.black;
            camera.cullingMask = 0;
            EditorSceneManager.SaveScene(scene, TransitScenePath);
        }

        private static CardCatalog EnsureLevel2Catalog()
        {
            var catalog = AssetDatabase.LoadAssetAtPath<CardCatalog>(Level2CatalogPath);
            if (catalog != null)
                return catalog;

            // Level 2's cards are its own and are still to be made, so it starts with none.
            catalog = ScriptableObject.CreateInstance<CardCatalog>();
            AssetDatabase.CreateAsset(catalog, Level2CatalogPath);
            return catalog;
        }

        private static void BuildLevel2Scene(CardCatalog catalog)
        {
            if (!File.Exists(Level2ScenePath))
                AssetDatabase.CopyAsset(Level1ScenePath, Level2ScenePath);

            Scene scene = EditorSceneManager.OpenScene(Level2ScenePath, OpenSceneMode.Single);

            foreach (GameObject root in scene.GetRootGameObjects())
            {
                if (Level1OnlyRoots.Contains(root.name) || root.name == "Level2Environment"
                    || root.name == Level2PortalName || root.name == Level2ArchName)
                    Object.DestroyImmediate(root);
            }

            var environment = AssetDatabase.LoadAssetAtPath<GameObject>(Level2EnvironmentPath);
            PrefabUtility.InstantiatePrefab(environment, scene);

            // The arch on the balcony and the portal home inside it.
            var archModel = AssetDatabase.LoadAssetAtPath<GameObject>(ArchModelPath);
            var arch = (GameObject)PrefabUtility.InstantiatePrefab(archModel, scene);
            arch.name = Level2ArchName;
            arch.transform.position = Level2PortalPosition;
            arch.transform.rotation = Quaternion.Euler(0f, 90f, 0f) * archModel.transform.rotation;
            arch.transform.localScale = Vector3.one;
            foreach (MeshFilter part in arch.GetComponentsInChildren<MeshFilter>())
                part.gameObject.AddComponent<MeshCollider>();

            GameObject portal = Portal(scene, Level2PortalName,
                Level2PortalPosition + new Vector3(0f, 0.095f, 0f), Quaternion.Euler(0f, 90f, 0f));
            portal.transform.localScale = Vector3.one * Level2PortalScale;
            Configure(portal, GameLevels.First, true, null, 0f);

            // Night, as in the tower's own preview scene.
            GameObject Root(string name) => scene.GetRootGameObjects().FirstOrDefault(x => x.name == name);
            GameObject sun = Root("Directional Light");
            if (sun != null)
            {
                var light = sun.GetComponent<Light>();
                light.color = new Color(0.55f, 0.65f, 1f);
                light.intensity = 0.35f;
                sun.transform.rotation = Quaternion.Euler(38f, 225f, 0f);
            }

            GameObject secondSun = Root("Directional Light_01");
            if (secondSun != null)
                secondSun.SetActive(false);

            GameObject cameraRig = Root("Main Camera");
            if (cameraRig != null && cameraRig.TryGetComponent(out Camera camera))
            {
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = new Color(0.03f, 0.035f, 0.09f);
            }

            RenderSettings.skybox = null;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.30f, 0.32f, 0.52f);
            RenderSettings.ambientEquatorColor = new Color(0.26f, 0.22f, 0.32f);
            RenderSettings.ambientGroundColor = new Color(0.13f, 0.10f, 0.09f);
            RenderSettings.fog = false;

            // The two room fixtures of the card game, moved off the house's floor plan into the tower.
            Move(Root("DuplicatesBox"), new Vector3(0.95f, -0.68f, -1.95f));
            Move(Root("MissingCardDropSpot"), new Vector3(-0.9f, -0.38f, -0.4f));

            GameObject context = Root("SceneContext");
            if (context != null)
            {
                var cards = context.GetComponentInChildren<CardsInstaller>(true);
                if (cards != null)
                {
                    var so = new SerializedObject(cards);
                    so.FindProperty("catalog").objectReferenceValue = catalog;
                    so.ApplyModifiedPropertiesWithoutUndo();
                }

                AddInstaller<InteractablesInstaller>(context);
            }
            else
            {
                Debug.LogError("[LevelFlowBuilder] Level 2's scene has no SceneContext.");
            }

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
        }

        private static void BuildLevel1Portal()
        {
            Scene scene = EditorSceneManager.OpenScene(Level1ScenePath, OpenSceneMode.Single);

            foreach (GameObject root in scene.GetRootGameObjects())
            {
                if (root.name == Level1PortalName)
                    Object.DestroyImmediate(root);
            }

            GameObject door = GameObject.Find(Level1DoorPath);
            if (door == null)
            {
                Debug.LogError($"[LevelFlowBuilder] No door at '{Level1DoorPath}' in level 1; its portal is not built.");
                return;
            }

            // The door has to move now, so it can no longer be batched into the static house.
            foreach (Transform part in door.GetComponentsInChildren<Transform>(true))
                GameObjectUtility.SetStaticEditorFlags(part.gameObject, 0);

            // The door is set in a solid wall, so it swings into the room, like any door opening
            // towards the one who opened it - never through the wall behind. The room's side is where
            // the letters land after sliding in under it.
            Vector3 roomPoint = RoomSideOfDoor(scene, door.transform.position);
            Bounds closed = BoundsOf(door);
            Quaternion rest = door.transform.localRotation;
            float best = 95f, bestDistance = float.MaxValue;
            foreach (float angle in new[] { 95f, -95f })
            {
                door.transform.localRotation = rest * Quaternion.Euler(0f, angle, 0f);
                float distance = Vector3.Distance(Flat(BoundsOf(door).center), Flat(roomPoint));
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = angle;
                }
            }

            door.transform.localRotation = rest;

            // The portal fills the doorway, just proud of the wall the door was hung on.
            Vector3 away = Flat(closed.center) - Flat(roomPoint);
            Vector3 normal = Mathf.Abs(away.x) > Mathf.Abs(away.z) ? new Vector3(Mathf.Sign(away.x), 0f, 0f)
                : new Vector3(0f, 0f, Mathf.Sign(away.z));
            Vector3 position = new Vector3(closed.center.x, door.transform.position.y, closed.center.z) - normal * 0.04f;

            GameObject portal = Portal(scene, Level1PortalName, position, door.transform.rotation);
            Configure(portal, GameLevels.Second, false, door.transform, best);

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
        }

        private static void WireMainMenu(CardCatalog catalog)
        {
            Scene scene = EditorSceneManager.OpenScene(MainMenuScenePath, OpenSceneMode.Single);
            MainMenuSceneInstaller installer = scene.GetRootGameObjects()
                .SelectMany(x => x.GetComponentsInChildren<MainMenuSceneInstaller>(true)).FirstOrDefault();

            if (installer == null)
            {
                Debug.LogError("[LevelFlowBuilder] The main menu has no MainMenuSceneInstaller.");
                return;
            }

            var so = new SerializedObject(installer);
            SerializedProperty list = so.FindProperty("laterLevelCatalogs");
            list.arraySize = 1;
            list.GetArrayElementAtIndex(0).objectReferenceValue = catalog;
            so.ApplyModifiedPropertiesWithoutUndo();

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
        }

        private static void EnsureBuildSettings()
        {
            List<EditorBuildSettingsScene> scenes = EditorBuildSettings.scenes.ToList();
            foreach (string path in new[] { Level2ScenePath, TransitScenePath })
            {
                if (scenes.All(x => x.path != path))
                    scenes.Add(new EditorBuildSettingsScene(path, true));
            }

            EditorBuildSettings.scenes = scenes.ToArray();
        }

        // ---------------------------------------------------------------- helpers

        private static GameObject Portal(Scene scene, string name, Vector3 position, Quaternion rotation)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PortalPrefabPath);
            var portal = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            portal.name = name;
            portal.transform.SetPositionAndRotation(position, rotation);
            return portal;
        }

        private static void Configure(GameObject portal, int level, bool alwaysOpen, Transform door, float angle)
        {
            var component = portal.GetComponent<LevelPortal>();
            component.Configure(level, alwaysOpen, door, angle,
                portal.transform.Find("Portal").gameObject,
                portal.transform.Find("Portal").GetComponent<Collider>(),
                portal.GetComponentInChildren<TMP_Text>(true));
            PrefabUtility.RecordPrefabInstancePropertyModifications(component);
        }

        private static void AddInstaller<T>(GameObject context) where T : MonoInstaller
        {
            var sceneContext = context.GetComponent<SceneContext>();
            T installer = context.GetComponentInChildren<T>(true);
            if (installer == null)
                installer = context.AddComponent<T>();

            var so = new SerializedObject(sceneContext);
            SerializedProperty list = so.FindProperty("_monoInstallers");
            for (int i = 0; i < list.arraySize; i++)
            {
                if (list.GetArrayElementAtIndex(i).objectReferenceValue == installer)
                    return;
            }

            list.arraySize++;
            list.GetArrayElementAtIndex(list.arraySize - 1).objectReferenceValue = installer;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void Move(GameObject go, Vector3 position)
        {
            if (go != null)
                go.transform.position = position;
        }

        private static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);

        private static Vector3 RoomSideOfDoor(Scene scene, Vector3 door)
        {
            List<Vector3> landings = scene.GetRootGameObjects()
                .SelectMany(x => x.GetComponentsInChildren<Vesolovsky.Game.Letters.SlideInOnEnable>(true))
                .Select(x => x.transform.position)
                .Where(x => Vector3.Distance(Flat(x), Flat(door)) < 2f)
                .ToList();

            if (landings.Count == 0)
            {
                Debug.LogWarning("[LevelFlowBuilder] No letters slide in near the door; guessing the room is toward the camera's start.");
                return new Vector3(0.44f, 0f, -0.47f);
            }

            return landings.Aggregate(Vector3.zero, (sum, x) => sum + x) / landings.Count;
        }

        private static Bounds BoundsOf(GameObject go)
        {
            Renderer[] renderers = go.GetComponentsInChildren<Renderer>(true);
            Bounds b = renderers.Length > 0 ? renderers[0].bounds : new Bounds(go.transform.position, Vector3.zero);
            foreach (Renderer r in renderers)
                b.Encapsulate(r.bounds);
            return b;
        }
    }
}
