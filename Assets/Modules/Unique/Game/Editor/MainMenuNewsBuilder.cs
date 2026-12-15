using System;
using System.IO;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.Localization.Components;
using UnityEngine.UI;
using Vesolovsky.Core.Localization;
using Vesolovsky.Core.UISystem.UIComponents;
using Vesolovsky.Game.Views.MainMenu;

// The namespace the project's other builders use. Not Vesolovsky.Game.Editor: a namespace of that
// name makes the bare word "Editor" ambiguous for every file under Vesolovsky.Game that derives
// from UnityEditor.Editor, and the trailer tools do.
namespace Vesolovsky.Game.Views.Editor
{
    /// <summary>
    /// Builds the main menu's news panel: the branch in the prefab and the catalog asset that
    /// fills it.
    ///
    /// Additive and idempotent, like the project's other builders. It only ever creates objects
    /// that are missing under a known parent and writes their properties absolutely, so running
    /// it twice changes nothing - and, importantly, it touches nothing it did not make. The menu
    /// has been arranged by hand: the fan's spacing and arc are scene overrides, the cards carry
    /// per-card poses, and two IdleDrift components were added in the scene. None of that is in
    /// this builder's path.
    ///
    /// Two things it deliberately does NOT do. It does not parent anything under Cards, because
    /// MainMenuCardFan sets the draw order of everything under it and would shuffle a panel in
    /// with the cards. And it gives the panel no IViewAnimation: the view's installer binds that
    /// FromComponentInHierarchy().AsSingle(), so a second one anywhere in the prefab would stop
    /// the view's container resolving at all. The panel fades itself with a CanvasGroup instead.
    /// </summary>
    public static class MainMenuNewsBuilder
    {
        private const string Prefab =
            "Assets/Modules/Unique/Game/Views/MainMenu/MainMenuView.prefab";

        private const string Home = "Assets/Modules/Unique/Game/Views/MainMenu/News";
        private const string CatalogPath = Home + "/MainMenuNews.asset";

        private const string FontsRoot = "Assets/Modules/Shared/Game/CommonUI/Fonts/Montserrat";
        private const string BodyFont = FontsRoot + "/Montserrat-Regular SDF.asset";
        private const string BoldFont = FontsRoot + "/Montserrat-Bold SDF.asset";
        private const string FontsTable = "FontsTable";

        private const string CircleFill = "Assets/Modules/Shared/Game/CommonUI/CircleFill.png";
        private const string CircleNoFill = "Assets/Modules/Shared/Game/CommonUI/CircleNoFill.png";
        private const string RoundedRect = "Assets/Modules/Shared/Game/CommonUI/RoundedRect.png";

        private static readonly Color Cream = new Color(0.95f, 0.92f, 0.86f, 1f);

        // Top left: the only quarter of the menu with neither the card fan nor the game's title
        // in it. The fan hangs below and reaches about y +65 when a card is lifted; the logo
        // fills the upper right of the background art.
        private static readonly Vector2 PanelCorner = new Vector2(64f, -56f);
        private static readonly Vector2 PanelSize = new Vector2(440f, 288f);
        private const float ViewportHeight = 248f;   // 16:9 against the width
        private const float CaptionHeight = 78f;
        private const float ArrowSize = 44f;

        // The two the developer asked for. Written here so the asset arrives filled in rather
        // than empty; the pictures are theirs to drop in.
        private const string NewsUrl =
            "https://store.steampowered.com/news/app/5063140/view/702155125711437860?l=english";

        private const string NewsLine = "A new level with new cards is coming soon";

        private const string FengShuiUrl =
            "https://store.steampowered.com/app/4137830/Must_be_Feng_Shui/";

        private const string FengShuiLine =
            "See our cozy, relaxing game about arranging furniture";

        [MenuItem("Vesolovsky/Build/Main Menu News/Build All")]
        public static void BuildAll()
        {
            MainMenuNewsCatalog catalog = BuildCatalog();
            BuildPanel(catalog);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
        }

        // =========================================================================================
        // The catalog
        // =========================================================================================
        [MenuItem("Vesolovsky/Build/Main Menu News/Catalog Asset")]
        public static MainMenuNewsCatalog BuildCatalog()
        {
            var existing = AssetDatabase.LoadAssetAtPath<MainMenuNewsCatalog>(CatalogPath);
            if (existing != null)
            {
                Debug.Log($"[MainMenuNews] {CatalogPath} is already there - left alone, since it " +
                          "is the one file here that is the developer's to edit.");

                return existing;
            }

            Directory.CreateDirectory(Home);

            var catalog = ScriptableObject.CreateInstance<MainMenuNewsCatalog>();
            AssetDatabase.CreateAsset(catalog, CatalogPath);

            var so = new SerializedObject(catalog);
            SerializedProperty items = so.FindProperty("items");
            items.arraySize = 2;

            WriteItem(items.GetArrayElementAtIndex(0), NewsUrl, NewsLine);
            WriteItem(items.GetArrayElementAtIndex(1), FengShuiUrl, FengShuiLine);

            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(catalog);

            Debug.Log($"[MainMenuNews] Created {CatalogPath} with two entries. Drop a picture on " +
                      "each - an entry with no picture is skipped, so the panel stays empty " +
                      "until they are in.");

            return catalog;
        }

        private static void WriteItem(SerializedProperty item, string url, string line)
        {
            item.FindPropertyRelative("Image").objectReferenceValue = null;
            item.FindPropertyRelative("Url").stringValue = url;
            item.FindPropertyRelative("HoverLine").stringValue = line;
            item.FindPropertyRelative("Shown").boolValue = true;
        }

        // =========================================================================================
        // The panel
        // =========================================================================================
        [MenuItem("Vesolovsky/Build/Main Menu News/Panel")]
        public static void BuildPanelMenu() => BuildPanel(BuildCatalog());

        private static void BuildPanel(MainMenuNewsCatalog catalog)
        {
            GameObject root = PrefabUtility.LoadPrefabContents(Prefab);

            try
            {
                Transform visual = Need(root.transform, "Root/Visual");

                RectTransform panel = EnsureChild(visual, "News");
                panel.anchorMin = panel.anchorMax = new Vector2(0f, 1f);
                panel.pivot = new Vector2(0f, 1f);
                panel.anchoredPosition = PanelCorner;
                panel.sizeDelta = PanelSize;

                // Last, so it draws over the background and is never caught by the fan's own
                // reordering of its children.
                panel.SetAsLastSibling();

                var group = GetOrAdd<CanvasGroup>(panel.gameObject);
                group.alpha = 0f;
                group.interactable = false;
                group.blocksRaycasts = false;

                // ---- the window the tiles slide through -------------------------------------
                RectTransform viewport = EnsureChild(panel, "Viewport");
                viewport.anchorMin = new Vector2(0f, 1f);
                viewport.anchorMax = new Vector2(1f, 1f);
                viewport.pivot = new Vector2(0.5f, 1f);
                viewport.offsetMin = new Vector2(0f, -ViewportHeight);
                viewport.offsetMax = Vector2.zero;
                GetOrAdd<RectMask2D>(viewport.gameObject).padding = Vector4.zero;

                Image ghost = Img(viewport, "Ghost", null, Color.white);
                Stretch(ghost.rectTransform);
                ghost.preserveAspect = true;
                ghost.enabled = false;

                RectTransform tileRect = EnsureChild(viewport, "Tile");
                Stretch(tileRect);

                var tileBackground = GetOrAdd<Image>(tileRect.gameObject);
                tileBackground.sprite = LoadSprite(RoundedRect);
                tileBackground.type = Image.Type.Sliced;
                tileBackground.color = new Color(0f, 0f, 0f, 0.55f);
                tileBackground.raycastTarget = true;

                var tileButton = GetOrAdd<VButton>(tileRect.gameObject);
                tileButton.transition = Selectable.Transition.None;
                tileButton.targetGraphic = tileBackground;
                QuietButton(tileButton);

                Image photo = Img(tileRect, "Photo", null, Color.white);
                Stretch(photo.rectTransform);
                photo.preserveAspect = true;
                photo.enabled = false;

                // A strip over the foot of the picture rather than a band under it: the tile
                // cannot grow, and German and Russian run a good third longer than the English,
                // so the line needs a defined area it can shrink into.
                RectTransform captionRect = EnsureChild(tileRect, "Caption");
                captionRect.anchorMin = new Vector2(0f, 0f);
                captionRect.anchorMax = new Vector2(1f, 0f);
                captionRect.pivot = new Vector2(0.5f, 0f);
                captionRect.offsetMin = Vector2.zero;
                captionRect.offsetMax = new Vector2(0f, CaptionHeight);

                var caption = GetOrAdd<CanvasGroup>(captionRect.gameObject);
                caption.alpha = 0f;
                caption.interactable = false;
                caption.blocksRaycasts = false;

                Image captionBackground = GetOrAdd<Image>(captionRect.gameObject);
                captionBackground.sprite = null;
                captionBackground.color = new Color(0f, 0f, 0f, 0.72f);
                captionBackground.raycastTarget = false;

                RectTransform lineRect = EnsureChild(captionRect, "Line");
                Stretch(lineRect, 18f, 18f, 8f, 8f);
                VText line = Label(lineRect, BodyFont, "ID_Font_Body", 24f, 15f, Cream,
                    TextAlignmentOptions.Midline, true, NewsLine);

                var tile = GetOrAdd<MainMenuNewsTile>(tileRect.gameObject);
                var tileSo = new SerializedObject(tile);
                SetRef(tileSo, "button", tileButton);
                SetRef(tileSo, "photo", photo);
                SetRef(tileSo, "caption", caption);
                SetRef(tileSo, "line", line);
                tileSo.ApplyModifiedPropertiesWithoutUndo();

                // The tile scales itself; HoverScaleEffect logs an error when its target is left empty.
                var hover = GetOrAdd<HoverScaleEffect>(tileRect.gameObject);
                var hoverSo = new SerializedObject(hover);
                SetRef(hoverSo, "scaleTarget", tileRect);
                hoverSo.ApplyModifiedPropertiesWithoutUndo();

                // ---- the arrows ---------------------------------------------------------------
                VButton previous = Arrow(panel, "PrevArrow", "<", 4f);
                VButton next = Arrow(panel, "NextArrow", ">", PanelSize.x - ArrowSize - 4f);

                // ---- the dots -----------------------------------------------------------------
                RectTransform dotsRect = EnsureChild(panel, "Dots");
                dotsRect.anchorMin = new Vector2(0f, 0f);
                dotsRect.anchorMax = new Vector2(1f, 0f);
                dotsRect.pivot = new Vector2(0.5f, 0f);
                dotsRect.offsetMin = Vector2.zero;
                dotsRect.offsetMax = new Vector2(0f, 26f);

                var dots = GetOrAdd<MainMenuNewsDots>(dotsRect.gameObject);
                var dotsSo = new SerializedObject(dots);
                dotsSo.FindProperty("dot").objectReferenceValue = LoadSprite(CircleFill);
                dotsSo.ApplyModifiedPropertiesWithoutUndo();

                // ---- the panel itself ---------------------------------------------------------
                var carousel = GetOrAdd<MainMenuNewsCarousel>(panel.gameObject);
                var carouselSo = new SerializedObject(carousel);
                SetRef(carouselSo, "catalog", catalog);
                SetRef(carouselSo, "tile", tile);
                SetRef(carouselSo, "ghost", ghost);
                SetRef(carouselSo, "dots", dots);
                SetRef(carouselSo, "previousButton", previous);
                SetRef(carouselSo, "nextButton", next);
                SetRef(carouselSo, "group", group);
                carouselSo.ApplyModifiedPropertiesWithoutUndo();

                // ---- and the menu's own reference to it -----------------------------------------
                var view = root.GetComponent<MainMenuView>();
                if (view == null)
                    throw new InvalidOperationException("The prefab root has no MainMenuView.");

                var viewSo = new SerializedObject(view);
                SetRef(viewSo, "news", carousel);
                viewSo.ApplyModifiedPropertiesWithoutUndo();

                PrefabUtility.SaveAsPrefabAsset(root, Prefab, out bool saved);

                if (!saved)
                    throw new IOException($"Saving {Prefab} failed.");
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }

            Debug.Log("[MainMenuNews] Panel built under Root/Visual/News. Nothing under Cards " +
                      "was touched.");
        }

        private static VButton Arrow(RectTransform parent, string name, string glyph, float x)
        {
            RectTransform rect = EnsureChild(parent, name);
            rect.anchorMin = rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0f, 0.5f);
            rect.anchoredPosition = new Vector2(x, -ViewportHeight * 0.5f);
            rect.sizeDelta = new Vector2(ArrowSize, ArrowSize);

            var background = GetOrAdd<Image>(rect.gameObject);
            background.sprite = LoadSprite(CircleNoFill);
            background.color = new Color(0f, 0f, 0f, 0.55f);
            background.raycastTarget = true;

            var button = GetOrAdd<VButton>(rect.gameObject);
            button.transition = Selectable.Transition.None;
            button.targetGraphic = background;
            QuietButton(button);

            RectTransform labelRect = EnsureChild(rect, "Glyph");
            Stretch(labelRect);

            // Plain ASCII on purpose. A proper chevron is missing from some of the font assets
            // this project ships for CJK, and a missing glyph draws as a box.
            Label(labelRect, BoldFont, "ID_Font_BodyBold", 26f, 0f, Cream,
                TextAlignmentOptions.Center, false, glyph);

            return button;
        }

        /// <summary>
        /// VButton drives a label and an audio service of its own. The panel's buttons have no
        /// label to drive, and saying so stops it reaching for one that is not there.
        /// </summary>
        private static void QuietButton(VButton button)
        {
            var so = new SerializedObject(button);
            SerializedProperty text = so.FindProperty("text");

            if (text != null)
            {
                SerializedProperty enabled = text.FindPropertyRelative("enabled");
                SerializedProperty value = text.FindPropertyRelative("value");

                if (enabled != null)
                    enabled.boolValue = false;

                if (value != null)
                    value.objectReferenceValue = null;
            }

            so.ApplyModifiedPropertiesWithoutUndo();
        }

        // =========================================================================================
        // Small helpers, deliberately local to this builder
        // =========================================================================================
        private static Transform Need(Transform from, string path)
        {
            Transform found = from.Find(path);
            if (found == null)
                throw new InvalidOperationException(
                    $"{Prefab} has no '{path}'. The menu's layout has changed and this builder " +
                    "needs updating rather than guessing where to put things.");

            return found;
        }

        private static RectTransform EnsureChild(Transform parent, string name)
        {
            Transform found = parent.Find(name);

            if (found == null)
            {
                var go = new GameObject(name, typeof(RectTransform));
                go.transform.SetParent(parent, worldPositionStays: false);
                found = go.transform;
            }

            return (RectTransform)found;
        }

        private static T GetOrAdd<T>(GameObject go) where T : Component
        {
            T component = go.GetComponent<T>();
            return component != null ? component : go.AddComponent<T>();
        }

        private static void Stretch(RectTransform rect, float left = 0f, float right = 0f,
                                    float top = 0f, float bottom = 0f)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = new Vector2(left, bottom);
            rect.offsetMax = new Vector2(-right, -top);
        }

        private static Image Img(Transform parent, string name, Sprite sprite, Color colour)
        {
            RectTransform rect = EnsureChild(parent, name);
            var image = GetOrAdd<Image>(rect.gameObject);
            image.sprite = sprite;
            image.color = colour;
            image.raycastTarget = false;
            return image;
        }

        private static VText Label(RectTransform rect, string fontPath, string fontKey, float size,
                                   float minSize, Color colour, TextAlignmentOptions alignment,
                                   bool wrap, string placeholder)
        {
            var label = GetOrAdd<VText>(rect.gameObject);
            var font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(fontPath);

            if (font == null)
                throw new InvalidOperationException($"No font asset at {fontPath}.");

            label.font = font;
            label.fontSharedMaterial = font.material;
            label.fontSize = size;
            label.fontSizeMax = size;
            label.fontSizeMin = minSize > 0f ? minSize : size;
            label.enableAutoSizing = minSize > 0f;
            label.color = colour;
            label.alignment = alignment;
            label.enableWordWrapping = wrap;
            label.overflowMode = TextOverflowModes.Ellipsis;
            label.richText = true;
            label.raycastTarget = false;
            label.text = placeholder;

            EnsureFontEvent(label, fontKey);

            // The text is written from code, so a localize component on it would fight that.
            var stringEvent = label.GetComponent<LocalizeStringEvent>();
            if (stringEvent != null)
                UnityEngine.Object.DestroyImmediate(stringEvent);

            return label;
        }

        /// <summary>
        /// The font still follows the language, even though the words are written from code -
        /// the CJK locales swap the whole face.
        /// </summary>
        private static void EnsureFontEvent(TMP_Text text, string fontKey)
        {
            var fontEvent = GetOrAdd<LocalizeTMPFontStyleEvent>(text.gameObject);
            var so = new SerializedObject(fontEvent);

            SerializedProperty table =
                so.FindProperty("m_LocalizedAssetReference.m_TableReference.m_TableCollectionName");
            SerializedProperty keyId =
                so.FindProperty("m_LocalizedAssetReference.m_TableEntryReference.m_KeyId");
            SerializedProperty key =
                so.FindProperty("m_LocalizedAssetReference.m_TableEntryReference.m_Key");

            if (table == null || keyId == null || key == null)
                return;

            table.stringValue = FontsTable;
            keyId.longValue = 0;
            key.stringValue = fontKey;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void SetRef(SerializedObject so, string field, UnityEngine.Object value)
        {
            SerializedProperty property = so.FindProperty(field);

            if (property == null)
                throw new InvalidOperationException($"No serialized field '{field}'.");

            property.objectReferenceValue = value;
        }

        private static Sprite LoadSprite(string path)
        {
            var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(path);

            if (sprite == null)
                Debug.LogWarning($"[MainMenuNews] No sprite at {path}; left empty.");

            return sprite;
        }
    }
}
