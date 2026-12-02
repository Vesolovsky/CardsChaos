using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Vesolovsky.Core.UISystem.UIComponents;
using Vesolovsky.Game.Services.Save;
using Vesolovsky.Game.Views.MainMenu;
using Object = UnityEngine.Object;

namespace Vesolovsky.Game.Views.Editor
{
    /// <summary>
    /// Renders the save-slots popup, the album's Discovery pieces and the main menu to PNGs, for
    /// reviewing the built UI without entering Play mode - including in batchmode (run it without
    /// -nographics, or nothing renders).
    ///
    /// Each shot is staged in a new, never-saved scene: a camera rendering into a render texture and
    /// a Screen Space - Camera canvas scaled the way the game's Canvas Scaler would scale it
    /// (1920x1080, Expand), so the AspectFrame policy shows the same at every resolution. The menu
    /// shot opens MainMenu.unity and re-targets its canvas in memory; that scene is thrown away
    /// afterwards, never saved.
    ///
    /// Shots go to the folder after <c>-shotsDir</c> on the command line, else Temp/SaveSlotsShots.
    /// </summary>
    public static class SaveSlotsDiscoveryCapture
    {
        private const string LogPrefix = "[SaveSlotsDiscoveryCapture]";
        private const string ConfirmPopupPrefab = "Assets/Modules/Shared/Game/Views/ConfirmationPopup/ConfirmationPopupView.prefab";
        private const string MenuBackground = "Assets/Modules/Unique/Game/Views/MainMenu/Art/CardsEverywhere_1920x1080.png";

        [MenuItem("Vesolovsky/Build/Save Slots + Discovery/Capture Screenshots")]
        public static void CaptureAll()
        {
            string dir = ShotsDir();
            Directory.CreateDirectory(dir);

            int failures = 0;

            failures += Run("ref_confirm_popup", () => CaptureConfirmReference(dir));
            failures += Run("slots_newgame", () => CaptureSlots(dir, "slots_newgame_1920x1080", 1920, 1080,
                SaveSlotsPurpose.NewGame, SampleSummaries(false), false, hoverCard: 2));
            failures += Run("slots_loadgame", () => CaptureSlots(dir, "slots_loadgame_1920x1080", 1920, 1080,
                SaveSlotsPurpose.LoadGame, SampleSummaries(false), false, hoverCard: 0));
            failures += Run("slots_damaged", () => CaptureSlots(dir, "slots_loadgame_damaged_1920x1080", 1920, 1080,
                SaveSlotsPurpose.LoadGame, SampleSummaries(true), false, hoverCard: -1));
            failures += Run("modes", () => CaptureSlots(dir, "modes_hover_discovery_1920x1080", 1920, 1080,
                SaveSlotsPurpose.NewGame, SampleSummaries(false), true, hoverCard: 1));
            failures += Run("modes_classic", () => CaptureSlots(dir, "modes_hover_classic_1920x1080", 1920, 1080,
                SaveSlotsPurpose.NewGame, SampleSummaries(false), true, hoverCard: 0));
            failures += Run("slots_ultrawide", () => CaptureSlots(dir, "slots_newgame_2560x1080", 2560, 1080,
                SaveSlotsPurpose.NewGame, SampleSummaries(false), false, hoverCard: -1));
            failures += Run("slots_1610", () => CaptureSlots(dir, "slots_newgame_1280x800", 1280, 800,
                SaveSlotsPurpose.NewGame, SampleSummaries(false), false, hoverCard: -1));
            failures += Run("modes_1610", () => CaptureSlots(dir, "modes_hover_1280x800", 1280, 800,
                SaveSlotsPurpose.NewGame, SampleSummaries(false), true, hoverCard: 1));
            failures += Run("album_empty", () => CaptureAlbum(dir, "album_discovery_empty", rows: 0));
            failures += Run("album_rows", () => CaptureAlbum(dir, "album_discovery_rows", rows: 4));
            failures += Run("album_longtext", () => CaptureAlbum(dir, "album_discovery_longtext", rows: 2, longText: true));
            failures += Run("modes_longtext", () => CaptureSlots(dir, "modes_hover_longtext_1920x1080", 1920, 1080,
                SaveSlotsPurpose.NewGame, SampleSummaries(false), true, hoverCard: 1, longText: true));
            failures += Run("album_classic", () => CaptureAlbumClassic(dir, "album_classic_default"));
            failures += Run("menu", () => CaptureMainMenu(dir, "mainmenu_9cards"));

            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            Debug.Log($"{LogPrefix} CAPTURE DONE, {failures} failure(s), shots in {dir}");
        }

        /// <summary>Builds everything, then captures - one Unity launch for an iteration.</summary>
        public static void BuildAndCapture()
        {
            SaveSlotsDiscoveryBuilder.BuildAll();
            CaptureAll();
        }

        private static int Run(string name, Action action)
        {
            try
            {
                action();
                return 0;
            }
            catch (Exception exception)
            {
                Debug.LogError($"{LogPrefix} Shot '{name}' failed: {exception}");
                return 1;
            }
        }

        private static string ShotsDir()
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (args[i] == "-shotsDir")
                    return args[i + 1];
            }

            return Path.Combine(Directory.GetParent(Application.dataPath).FullName, "Temp", "SaveSlotsShots");
        }

        // =========================================================================================
        // Sample data
        // =========================================================================================

        private static SaveSlotSummary[] SampleSummaries(bool damagedThird)
        {
            return new[]
            {
                new SaveSlotSummary
                {
                    Slot = 1, IsActive = false, Exists = true, IsReadable = true, IsStarted = true,
                    Mode = GameMode.Classic, LastPlayedAt = new DateTime(2026, 10, 4, 21, 37, 0),
                    CardsCollected = 1500, TotalCards = 1500, PlaytimeSeconds = 45240, IsCompleted = true,
                },
                new SaveSlotSummary
                {
                    Slot = 2, IsActive = true, Exists = true, IsReadable = true, IsStarted = true,
                    Mode = GameMode.Discovery, LastPlayedAt = new DateTime(2026, 10, 5, 8, 12, 0),
                    CardsCollected = 312, TotalCards = 1500, PlaytimeSeconds = 11100, IsCompleted = false,
                },
                damagedThird
                    ? new SaveSlotSummary
                    {
                        Slot = 3, Exists = true, IsReadable = false, IsStarted = false,
                    }
                    : new SaveSlotSummary
                    {
                        Slot = 3, Exists = false, IsReadable = true, IsStarted = false,
                    },
            };
        }

        // =========================================================================================
        // Shots
        // =========================================================================================

        private static void CaptureConfirmReference(string dir)
        {
            Stage stage = NewStage(1920, 1080, Color.black, LoadSprite(MenuBackground));
            GameObject popup = Spawn(ConfirmPopupPrefab, stage.Canvas.transform);

            var view = popup.GetComponent<ConfirmationPopupView>();
            var so = new SerializedObject(view);
            ((TMP_Text)so.FindProperty("titleText").objectReferenceValue).text = "Start a new game?";
            ((TMP_Text)so.FindProperty("descriptionText").objectReferenceValue).text =
                "This will erase your current progress and start a new save. This cannot be undone.";

            Shoot(stage, popup, Path.Combine(dir, "ref_confirm_popup.png"));
        }

        private static void CaptureSlots(string dir, string file, int width, int height, SaveSlotsPurpose purpose,
            SaveSlotSummary[] summaries, bool modesPage, int hoverCard, bool longText = false)
        {
            Stage stage = NewStage(width, height, Color.black, LoadSprite(MenuBackground));
            GameObject popup = Spawn(SaveSlotsDiscoveryBuilder.SaveSlotsPrefab, stage.Canvas.transform);

            popup.transform.Find("Root/Visual").GetComponent<CanvasGroup>().alpha = 1f;

            var view = popup.GetComponent<SaveSlotsView>();
            var so = new SerializedObject(view);

            T Field<T>(string path) where T : Object => (T)so.FindProperty(path).objectReferenceValue;

            Field<VText>("titleLabel").text = Localized(purpose == SaveSlotsPurpose.NewGame
                ? "<b>New Game</b>"
                : "<b>Load Game</b>");
            Field<VText>("slotsSubtitleLabel").text = Localized("Choose a save slot");
            Field<VText>("modesSubtitleLabel").text = Localized("Choose a game mode");
            Field<VText>("backLabel").text = Localized("BACK");

            var slotsPage = Field<CanvasGroup>("slotsPage");
            var modes = Field<CanvasGroup>("modesPage");

            SerializedProperty cards = so.FindProperty("slotCards");
            for (int i = 0; i < cards.arraySize; i++)
            {
                var card = (SaveSlotCard)cards.GetArrayElementAtIndex(i).objectReferenceValue;
                card.Bind(summaries[i], purpose);

                bool hovered = !modesPage && i == hoverCard;
                SetGlow(card.transform.Find("InnerGlow"), hovered ? 0.6f : 0f);
                card.transform.localScale = hovered ? Vector3.one * 1.04f : Vector3.one;
            }

            SerializedProperty tiles = so.FindProperty("modeTiles");
            for (int i = 0; i < tiles.arraySize; i++)
            {
                var tile = (GameModeTile)tiles.GetArrayElementAtIndex(i).objectReferenceValue;
                tile.Refresh();

                var tileSo = new SerializedObject(tile);
                var photo = (Image)tileSo.FindProperty("photo").objectReferenceValue;
                var darkening = (Graphic)tileSo.FindProperty("darkening").objectReferenceValue;
                var description = (CanvasGroup)tileSo.FindProperty("description").objectReferenceValue;
                float darkened = tileSo.FindProperty("darkenedAlpha").floatValue;

                photo.enabled = photo.sprite != null;

                bool lit = modesPage && i == hoverCard;

                // A long translation (Spanish), written straight onto the labels the way the tile
                // builds its list, to check the description still fits its tile.
                if (longText && lit)
                {
                    var bullets = (TMP_Text)tileSo.FindProperty("bulletsLabel").objectReferenceValue;
                    var name = (TMP_Text)tileSo.FindProperty("nameLabel").objectReferenceValue;
                    name.text = tile.Mode == GameMode.Discovery ? "Descubrimiento" : "Clásico";
                    string[] lines = tile.Mode == GameMode.Discovery
                        ? new[]
                        {
                            "El álbum empieza sin categorías",
                            "Abre el álbum con una carta en la mano para descubrir su categoría",
                            "Ordena las categorías como prefieras",
                            "No se puede conseguir el logro «de A a Z»",
                        }
                        : new[]
                        {
                            "Todas las categorías están en el álbum desde el principio",
                            "Las categorías se ordenan alfabéticamente",
                            "Se pueden conseguir todos los logros",
                        };
                    bullets.text = string.Join("\n",
                        Array.ConvertAll(lines, l => "•<indent=1.2em>" + l + "</indent>"));
                }

                Color c = darkening.color;
                c.a = lit ? darkened : 0f;
                darkening.color = c;
                description.alpha = lit ? 1f : 0f;
                SetGlow(tile.transform.Find("Glow"), lit ? 0.85f : 0f);
                tile.transform.localScale = lit ? Vector3.one * 1.03f : Vector3.one;
            }

            slotsPage.gameObject.SetActive(!modesPage);
            slotsPage.alpha = 1f;
            modes.gameObject.SetActive(modesPage);
            modes.alpha = 1f;

            // The Back button's glow rests invisible, as ButtonHoverHighlight leaves it.
            SetGlow(Field<VButton>("backButton").transform.Find("InnerGlow"), 0f);

            Shoot(stage, popup, Path.Combine(dir, file + ".png"));
        }

        private static void CaptureAlbum(string dir, string file, int rows, bool longText = false)
        {
            Stage stage = NewStage(1920, 1080, new Color(0.16f, 0.13f, 0.11f), null);
            GameObject album = Spawn(SaveSlotsDiscoveryBuilder.AlbumPrefab, stage.Canvas.transform);
            PrepareAlbum(album);

            var view = album.GetComponent<CardAlbumView>();
            var so = new SerializedObject(view);

            var counter = (TMP_Text)so.FindProperty("counterLabel").objectReferenceValue;
            var hint = (TMP_Text)so.FindProperty("reorderHintLabel").objectReferenceValue;
            var empty = (TMP_Text)so.FindProperty("emptyStateLabel").objectReferenceValue;
            var ring = (Image)so.FindProperty("holdRing").objectReferenceValue;

            counter.gameObject.SetActive(true);
            counter.text = $"{rows}/50";
            hint.gameObject.SetActive(true);
            hint.text = Localized("Click and hold to reorder categories");
            empty.gameObject.SetActive(rows == 0);
            empty.text = Localized("Pick up a card to discover its category");

            if (longText)
            {
                // The longest header word (Dutch), a full counter, and the longest hint (Spanish).
                SetText(album.transform, "Root/Visual/Frame/DefaultAlbumLayout/CategoriesPanel/CategoriesLabel", "CATEGORIEËN");
                counter.text = "50/50";
                hint.text = "Haz clic y mantén pulsado para reordenar las categorías";
            }

            Transform panel = album.transform.Find("Root/Visual/Frame/DefaultAlbumLayout/CategoriesPanel");
            Transform buttons = panel.Find("Content/Buttons");
            Transform template = buttons.childCount > 0 ? buttons.GetChild(0) : null;

            string[] names = { "18 Wheels of Future Steel", "Birds of the Lake", "Cheese Board", "Deep Sea Lights" };

            if (template != null)
            {
                template.gameObject.SetActive(rows > 0);

                for (int i = 1; i < rows; i++)
                    Object.Instantiate(template.gameObject, buttons, false);

                for (int i = 0; i < rows && i < buttons.childCount; i++)
                {
                    Transform row = buttons.GetChild(i);
                    Transform setName = row.Find("SetName");
                    if (setName != null)
                        setName.GetComponent<TMP_Text>().text = names[i % names.Length];

                    SetGlow(row.Find("InnerGlow"), 0f);
                }
            }

            if (rows == 0)
            {
                // What ClearSetHeader leaves: no set name, no count, no page text.
                SetText(album.transform, "Root/Visual/Frame/DefaultAlbumLayout/CardsPanel/TopPanel/SetName", "");
                SetText(album.transform, "Root/Visual/Frame/DefaultAlbumLayout/CardsPanel/TopPanel/CardProgressText", "");
                SetText(album.transform, "Root/Visual/Frame/DefaultAlbumLayout/CardsPanel/BottomPanel/PageText", "");
            }

            // The ring, part-filled, where a held row would be.
            ring.gameObject.SetActive(true);
            ring.fillAmount = 0.65f;
            Canvas.ForceUpdateCanvases();
            LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)buttons);

            Vector3 at = rows > 1
                ? buttons.GetChild(1).position + new Vector3(60f * stage.Canvas.transform.lossyScale.x, 0f, 0f)
                : panel.TransformPoint(((RectTransform)panel).rect.center);
            ring.transform.position = at;

            Shoot(stage, album, Path.Combine(dir, file + ".png"));
        }

        private static void CaptureAlbumClassic(string dir, string file)
        {
            Stage stage = NewStage(1920, 1080, new Color(0.16f, 0.13f, 0.11f), null);
            GameObject album = Spawn(SaveSlotsDiscoveryBuilder.AlbumPrefab, stage.Canvas.transform);
            PrepareAlbum(album);
            Shoot(stage, album, Path.Combine(dir, file + ".png"));
        }

        private static void PrepareAlbum(GameObject album)
        {
            album.transform.Find("Root/Visual").GetComponent<CanvasGroup>().alpha = 1f;

            Transform inspect = album.transform.Find("Root/Visual/CardInspectPanel");
            if (inspect != null)
                inspect.gameObject.SetActive(false);

            Transform fader = album.transform.Find("Root/Visual/Fader");
            if (fader != null)
                fader.gameObject.SetActive(false);
        }

        private static void CaptureMainMenu(string dir, string file)
        {
            Scene scene = EditorSceneManager.OpenScene(SaveSlotsDiscoveryBuilder.MainMenuScene, OpenSceneMode.Single);

            Canvas canvas = null;
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                foreach (Canvas candidate in root.GetComponentsInChildren<Canvas>(true))
                {
                    if (candidate.isRootCanvas && candidate.GetComponentInChildren<MainMenuCardFan>(true) != null)
                    {
                        canvas = candidate;
                        break;
                    }
                }

                if (canvas != null)
                    break;
            }

            if (canvas == null)
                throw new InvalidOperationException("No menu canvas in MainMenu.unity.");

            const int width = 1920;
            const int height = 1080;

            var scaler = canvas.GetComponent<CanvasScaler>();
            if (scaler != null)
                scaler.enabled = false;

            var stage = new Stage(width, height, Color.black);
            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = stage.Camera;
            canvas.planeDistance = 100f;
            canvas.scaleFactor = Mathf.Min(width / 1920f, height / 1080f);
            stage.Canvas = canvas;

            MainMenuCardFan fan = canvas.GetComponentInChildren<MainMenuCardFan>(true);
            var fanSo = new SerializedObject(fan);
            SerializedProperty list = fanSo.FindProperty("cards");
            var names = new List<string>();

            for (int i = 0; i < list.arraySize; i++)
            {
                var card = list.GetArrayElementAtIndex(i).objectReferenceValue as MainMenuCard;
                if (card == null)
                {
                    names.Add("<null>");
                    continue;
                }

                card.SetShown(true);
                if (card.Action == MainMenuAction.LoadGame)
                    card.SetSubLabel(null);

                names.Add($"{card.name}({card.Action})");
            }

            Debug.Log($"{LogPrefix} Fan cards: {string.Join(", ", names)}");

            var group = fan.GetComponent<CanvasGroup>();
            if (group != null)
                group.alpha = 1f;

            fan.ApplyLayout();

            Shoot(stage, canvas.gameObject, Path.Combine(dir, file + ".png"));
        }

        // =========================================================================================
        // Staging and rendering
        // =========================================================================================

        private sealed class Stage
        {
            public readonly Camera Camera;
            public readonly RenderTexture Target;
            public Canvas Canvas;

            public Stage(int width, int height, Color clear)
            {
                var cameraGo = new GameObject("CaptureCamera");
                Camera = cameraGo.AddComponent<Camera>();
                Camera.clearFlags = CameraClearFlags.SolidColor;
                Camera.backgroundColor = clear;
                Camera.orthographic = true;
                Camera.nearClipPlane = 0.1f;
                Camera.farClipPlane = 1000f;
                Camera.transform.position = new Vector3(0f, 0f, -5000f);

                Target = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                Target.Create();
                Camera.targetTexture = Target;
            }
        }

        private static Stage NewStage(int width, int height, Color clear, Sprite background)
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var stage = new Stage(width, height, clear);

            var canvasGo = new GameObject("CaptureCanvas", typeof(RectTransform));
            var canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = stage.Camera;
            canvas.planeDistance = 100f;
            canvas.scaleFactor = Mathf.Min(width / 1920f, height / 1080f);
            stage.Canvas = canvas;

            if (background != null)
            {
                var bg = new GameObject("MenuBackground", typeof(RectTransform));
                bg.transform.SetParent(canvasGo.transform, false);
                var rt = (RectTransform)bg.transform;
                rt.anchorMin = Vector2.zero;
                rt.anchorMax = Vector2.one;
                rt.offsetMin = rt.offsetMax = Vector2.zero;
                var image = bg.AddComponent<Image>();
                image.sprite = background;
                image.raycastTarget = false;
            }

            return stage;
        }

        private static GameObject Spawn(string prefabPath, Transform parent)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            if (prefab == null)
                throw new InvalidOperationException($"No prefab at {prefabPath}.");

            var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
            var rt = (RectTransform)instance.transform;
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = rt.offsetMax = Vector2.zero;
            rt.localScale = Vector3.one;
            return instance;
        }

        private static readonly MethodInfo FrameInvalidate =
            typeof(AspectFrame).GetMethod("Invalidate", BindingFlags.Instance | BindingFlags.NonPublic);

        private static readonly MethodInfo FrameFit =
            typeof(AspectFrame).GetMethod("Fit", BindingFlags.Instance | BindingFlags.NonPublic);

        private static void Shoot(Stage stage, GameObject root, string path)
        {
            for (int pass = 0; pass < 3; pass++)
            {
                Canvas.ForceUpdateCanvases();

                foreach (AspectFrame frame in root.GetComponentsInChildren<AspectFrame>(true))
                {
                    FrameInvalidate?.Invoke(frame, null);
                    FrameFit?.Invoke(frame, null);
                }

                foreach (RectTransform rect in root.GetComponentsInChildren<RectTransform>(false))
                {
                    if (rect.GetComponent<LayoutGroup>() != null)
                        LayoutRebuilder.ForceRebuildLayoutImmediate(rect);
                }

                foreach (TMP_Text text in root.GetComponentsInChildren<TMP_Text>(false))
                    text.ForceMeshUpdate(false, true);
            }

            Canvas.ForceUpdateCanvases();
            stage.Camera.Render();

            RenderTexture previous = RenderTexture.active;
            RenderTexture.active = stage.Target;
            var texture = new Texture2D(stage.Target.width, stage.Target.height, TextureFormat.RGBA32, false);
            texture.ReadPixels(new Rect(0, 0, stage.Target.width, stage.Target.height), 0, 0);
            texture.Apply();
            RenderTexture.active = previous;

            File.WriteAllBytes(path, texture.EncodeToPNG());
            Object.DestroyImmediate(texture);

            LogOverflow(root, Path.GetFileName(path));
            Debug.Log($"{LogPrefix} Wrote {path}");
        }

        /// <summary>
        /// Lists every visible label whose text does not fit its rect, so a clipped or spilling
        /// line shows up in the log even where it is hard to spot in the picture.
        /// </summary>
        private static void LogOverflow(GameObject root, string shot)
        {
            foreach (TMP_Text text in root.GetComponentsInChildren<TMP_Text>(false))
            {
                if (string.IsNullOrEmpty(text.text) || !text.isActiveAndEnabled)
                    continue;

                Vector2 size = text.rectTransform.rect.size;
                Vector2 preferred = text.GetPreferredValues(text.text, text.enableWordWrapping ? size.x : 0f, 0f);
                bool tooWide = !text.enableWordWrapping && preferred.x > size.x + 1f;
                bool tooTall = text.textInfo != null && text.textInfo.lineCount > 0
                                                     && text.renderedHeight > size.y + 2f;
                bool truncated = text.isTextTruncated || text.isTextOverflowing;

                if (tooWide || tooTall || truncated)
                {
                    Debug.Log($"{LogPrefix} [{shot}] FIT '{HierarchyPath(text.transform)}' text='{text.text.Replace("\n", "\\n")}' " +
                              $"rect={size} preferred={preferred} rendered=({text.renderedWidth:0},{text.renderedHeight:0}) " +
                              $"fontSize={text.fontSize:0.#} auto={text.enableAutoSizing}");
                }
            }
        }

        private static string HierarchyPath(Transform t)
        {
            string path = t.name;
            while (t.parent != null && t.parent.GetComponent<Canvas>() == null)
            {
                t = t.parent;
                path = t.name + "/" + path;
            }

            return path;
        }

        private static void SetGlow(Transform glow, float alpha)
        {
            if (glow == null)
                return;

            var image = glow.GetComponent<Image>();
            if (image == null)
                return;

            Color c = image.color;
            c.a = alpha;
            image.color = c;
        }

        private static void SetText(Transform root, string path, string value)
        {
            Transform t = root.Find(path);
            if (t != null && t.GetComponent<TMP_Text>() != null)
                t.GetComponent<TMP_Text>().text = value;
        }

        private static string Localized(string english)
        {
            try
            {
                return Vesolovsky.Core.Localization.LocalizedText.Get(english);
            }
            catch (Exception exception)
            {
                Debug.LogWarning($"{LogPrefix} LocalizedText failed in edit mode: {exception.Message}");
                return english;
            }
        }

        private static Sprite LoadSprite(string path) => AssetDatabase.LoadAssetAtPath<Sprite>(path);
    }
}
