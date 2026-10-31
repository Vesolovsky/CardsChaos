using System;
using System.Collections.Generic;
using System.IO;
using TMPro;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Settings;
using UnityEditor.AddressableAssets.Settings.GroupSchemas;
using UnityEditor.Events;
using UnityEditor.Localization;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.Localization.Components;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Vesolovsky.Core.Localization;
using Vesolovsky.Core.UISystem.Animations;
using Vesolovsky.Core.UISystem.UIComponents;
using Vesolovsky.Game.Services.Save;
using Vesolovsky.Game.Views.MainMenu;
using Zenject;
using Object = UnityEngine.Object;

namespace Vesolovsky.Game.Views.Editor
{
    /// <summary>
    /// Builds the UI the save-slots and Discovery-mode patch needs, from code, so the three pieces
    /// can be rebuilt the same way every time instead of being hand-assembled once and then drifting:
    /// <list type="bullet">
    /// <item><see cref="BuildSaveSlotsView"/> - the slot / mode popup the main menu opens for New Game
    /// and Load Game, registered as the addressable "SaveSlotsView".</item>
    /// <item><see cref="BuildAlbumDiscoveryUi"/> - the Discovery-only labels and the hold ring on the
    /// album prefab.</item>
    /// <item><see cref="AddLoadGameCard"/> - the Load Game card in the main menu scene.</item>
    /// </list>
    ///
    /// Every step is idempotent: objects are found by name under a known parent and only created
    /// when missing, and every property is written absolutely, so a second run changes nothing and
    /// never duplicates. Runnable from the menu (Vesolovsky/Build) or in batchmode with
    /// <c>-executeMethod Vesolovsky.Game.Views.Editor.SaveSlotsDiscoveryBuilder.BuildAll</c>.
    ///
    /// The popup starts life as a copy of the confirmation popup, which is where the root's Zenject
    /// context, the fade wiring and the leather button style come from; only the view and installer
    /// components are swapped and the content rebuilt. Every label written from code keeps a font
    /// style event (so CJK languages get their font) and has no LocalizeStringEvent (which would
    /// overwrite what the code writes). The popup follows the 16:9 policy: the darkening covers the
    /// whole screen, everything else sits in an AspectFrame.
    /// </summary>
    public static class SaveSlotsDiscoveryBuilder
    {
        private const string LogPrefix = "[SaveSlotsDiscoveryBuilder]";

        // ---- paths ------------------------------------------------------------------------------

        private const string ConfirmPopupPrefab = "Assets/Modules/Shared/Game/Views/ConfirmationPopup/ConfirmationPopupView.prefab";
        public const string SaveSlotsPrefab = "Assets/Modules/Unique/Game/Views/SaveSlots/SaveSlotsView.prefab";
        public const string AlbumPrefab = "Assets/Modules/Unique/Game/Views/CardAlbum/CardAlbumView.prefab";
        public const string MainMenuScene = "Assets/Modules/Unique/Game/MainMenu/MainMenu.unity";
        private const string CardButtonPrefab = "Assets/Modules/Unique/Game/Views/MainMenu/CardButton.prefab";

        private const string SaveSlotsAddress = "SaveSlotsView";
        private const string ViewsGroup = "Views";

        private const string FontsRoot = "Assets/Modules/Shared/Game/CommonUI/Fonts/Montserrat";
        private const string BodyFont = FontsRoot + "/Montserrat-Regular SDF.asset";
        private const string SemiBoldFont = FontsRoot + "/Montserrat-SemiBold SDF.asset";
        private const string BoldFont = FontsRoot + "/Montserrat-Bold SDF.asset";

        private const string PanelSprite = "Assets/Modules/Unique/Game/Views/Upgrades/Art/UpgradesBG.png";
        private const string ButtonSprite = "Assets/Modules/Unique/Game/Views/CardAlbum/Art/Button.png";
        private const string GlowSprite = "Assets/Modules/Unique/Game/Views/CardAlbum/Art/ButtonInnerGlow.png";
        private const string LineSprite = "Assets/Modules/Unique/Game/Views/Pause/Art/LineSeparator.png";
        private const string RoundedRectSprite = "Assets/Modules/Shared/Game/CommonUI/RoundedRect.png";
        public const string HoldRingSprite = "Assets/Modules/Unique/Game/Views/CardAlbum/Art/HoldRing.png";
        private const string ClassicPhoto = "Assets/Modules/Unique/Game/Views/MainMenu/Art/CardsEverywhere_1920x1080.png";
        private const string DiscoveryPhoto = "Assets/Modules/Unique/Game/Views/MainMenu/Art/CardsEverywhere_Steam_1.png";

        private const string StringsTable = "StringsLocalizationTable";
        private const string FontsTable = "FontsTable";
        private const string LoadGameKey = "ID_MainMenuView_LoadGame";
        private const string LoadGameEnglish = "<b>Load Game</b>";
        private const float FanSpacingForNineCards = 196f;
        private const float FanAngleForNineCards = 6f;

        // The album's category viewport ("Content") and its scrollbar, vertically, exactly as they
        // were authored before this patch (CardAlbumView.prefab at the commit before it): both have
        // their top edge 65.12 under the panel's top. Anchored y and size y rather than the offset,
        // so the values serialised are the original ones to the last digit. See BuildAlbumContents.
        private const float AuthoredContentY = -29.231812f;
        private const float AuthoredContentHeight = -71.7764f;
        private const float AuthoredScrollbarY = -25.060059f;
        private const float AuthoredScrollbarHeight = -80.119995f;

        // ---- palette (taken from the confirmation popup and the album) ----------------------------

        private static readonly Color Gold = new Color(0.7647059f, 0.57254905f, 0.34509805f, 1f);
        private static readonly Color Brown = new Color(0.6f, 0.50980395f, 0.43529412f, 1f);
        private static readonly Color Beige = new Color(0.84705883f, 0.8117647f, 0.7647059f, 1f);
        private static readonly Color Cream = new Color(0.95f, 0.92f, 0.86f, 1f);
        private static readonly Color SoftRed = new Color(0.86f, 0.45f, 0.37f, 1f);
        private static readonly Color BadgeInk = new Color(0.09f, 0.075f, 0.07f, 1f);

        private enum Role
        {
            Body,
            BodySemiBold,
            BodyBold,
        }

        // =========================================================================================
        // Entry points
        // =========================================================================================

        [MenuItem("Vesolovsky/Build/Save Slots + Discovery/Build All")]
        public static void BuildAll()
        {
            EnsureHoldRingImport();
            BuildSaveSlotsView();
            BuildAlbumDiscoveryUi();
            AddLoadGameCard();
            AssetDatabase.SaveAssets();
            Debug.Log($"{LogPrefix} BUILD ALL OK");
        }

        [MenuItem("Vesolovsky/Build/Save Slots + Discovery/Save Slots View")]
        public static void BuildSaveSlotsView()
        {
            if (!File.Exists(SaveSlotsPrefab))
            {
                if (!AssetDatabase.CopyAsset(ConfirmPopupPrefab, SaveSlotsPrefab))
                    throw new InvalidOperationException($"Could not copy {ConfirmPopupPrefab} to {SaveSlotsPrefab}.");

                AssetDatabase.ImportAsset(SaveSlotsPrefab, ImportAssetOptions.ForceSynchronousImport);
                Debug.Log($"{LogPrefix} Created {SaveSlotsPrefab} from the confirmation popup.");
            }

            GameObject root = PrefabUtility.LoadPrefabContents(SaveSlotsPrefab);

            try
            {
                BuildSaveSlotsContents(root);
                PrefabUtility.SaveAsPrefabAsset(root, SaveSlotsPrefab, out bool saved);

                if (!saved)
                    throw new InvalidOperationException($"Saving {SaveSlotsPrefab} failed.");
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }

            RegisterAddressable(SaveSlotsPrefab, SaveSlotsAddress);
            Debug.Log($"{LogPrefix} SaveSlotsView built and registered as '{SaveSlotsAddress}'.");
        }

        /// <summary>
        /// Adds the hidden-card challenge row to the two mode tiles, and nothing else.
        ///
        /// Separate from "Save Slots View" on purpose. That one rebuilds the whole popup from
        /// scratch - it destroys and re-adds components and re-creates every object at authored
        /// positions - so running it would throw away anything arranged by hand since. This adds
        /// one child per tile, wires three fields on the tile's own component, and leaves every
        /// other object, value and reference exactly as it found them. Running it twice is the
        /// same as running it once.
        /// </summary>
        [MenuItem("Vesolovsky/Build/Save Slots + Discovery/Hidden Cards Toggle (adds only)")]
        public static void BuildHiddenCardsToggle()
        {
            GameObject root = PrefabUtility.LoadPrefabContents(SaveSlotsPrefab);

            try
            {
                GameModeTile[] tiles = root.GetComponentsInChildren<GameModeTile>(true);
                if (tiles.Length == 0)
                    throw new InvalidOperationException(
                        $"{SaveSlotsPrefab} has no {nameof(GameModeTile)}; build the Save Slots " +
                        "View first, or check that this is the right prefab.");

                foreach (GameModeTile tile in tiles)
                {
                    BuildHiddenCardsRow((RectTransform)tile.transform, 9f,
                        out Toggle toggle, out VText label, out VText challenge);

                    var so = new SerializedObject(tile);
                    SetRef(so, "hiddenCardsToggle", toggle);
                    SetRef(so, "hiddenCardsLabel", label);
                    SetRef(so, "challengeLabel", challenge);
                    so.ApplyModifiedPropertiesWithoutUndo();

                    Debug.Log($"{LogPrefix} Hidden-cards row on '{tile.name}'.");
                }

                PrefabUtility.SaveAsPrefabAsset(root, SaveSlotsPrefab, out bool saved);

                if (!saved)
                    throw new InvalidOperationException($"Saving {SaveSlotsPrefab} failed.");
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }

            Debug.Log($"{LogPrefix} Hidden-cards toggle added to the mode tiles; nothing else touched.");
        }

        [MenuItem("Vesolovsky/Build/Save Slots + Discovery/Album Discovery UI")]
        public static void BuildAlbumDiscoveryUi()
        {
            EnsureHoldRingImport();

            GameObject root = PrefabUtility.LoadPrefabContents(AlbumPrefab);

            try
            {
                BuildAlbumContents(root);
                PrefabUtility.SaveAsPrefabAsset(root, AlbumPrefab, out bool saved);

                if (!saved)
                    throw new InvalidOperationException($"Saving {AlbumPrefab} failed.");
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }

            Debug.Log($"{LogPrefix} CardAlbumView Discovery UI built.");
        }

        [MenuItem("Vesolovsky/Build/Save Slots + Discovery/Main Menu Load Game Card")]
        public static void AddLoadGameCard()
        {
            Scene scene = EditorSceneManager.OpenScene(MainMenuScene, OpenSceneMode.Single);

            BuildLoadGameCard(scene);

            EditorSceneManager.MarkSceneDirty(scene);

            if (!EditorSceneManager.SaveScene(scene))
                throw new InvalidOperationException($"Saving {MainMenuScene} failed.");

            Debug.Log($"{LogPrefix} Load Game card in place in {MainMenuScene}.");
        }

        // =========================================================================================
        // Save slots popup
        // =========================================================================================

        private static void BuildSaveSlotsContents(GameObject root)
        {
            root.name = "SaveSlotsView";

            // ---- root components: the confirmation popup's view swapped for this one ----
            var oldView = root.GetComponent<ConfirmationPopupView>();
            if (oldView != null)
                Object.DestroyImmediate(oldView);

            var oldInstaller = root.GetComponent<ConfirmationPopupViewInstaller>();
            if (oldInstaller != null)
                Object.DestroyImmediate(oldInstaller);

            var view = GetOrAdd<SaveSlotsView>(root);
            var installer = GetOrAdd<SaveSlotsViewInstaller>(root);

            var context = root.GetComponent<GameObjectContext>();
            if (context == null)
                throw new InvalidOperationException("SaveSlotsView has no GameObjectContext.");

            var contextSo = new SerializedObject(context);
            SerializedProperty installers = contextSo.FindProperty("_monoInstallers");
            installers.arraySize = 1;
            installers.GetArrayElementAtIndex(0).objectReferenceValue = installer;
            contextSo.ApplyModifiedPropertiesWithoutUndo();

            Transform rootT = Need(root.transform, "Root");
            Transform visualT = Need(rootT, "Visual");
            var darkening = (RectTransform)Need(visualT, "Darkening");

            // ---- Visual: starts hidden, fades on unscaled time like the rest of the menu ----
            var visualGroup = GetOrAdd<CanvasGroup>(visualT.gameObject);
            visualGroup.alpha = 0f;
            visualGroup.interactable = true;
            visualGroup.blocksRaycasts = true;

            var fade = visualT.GetComponent<ViewFadeTween>();
            if (fade != null)
            {
                var fadeSo = new SerializedObject(fade);
                SetFloat(fadeSo, "openSettings.settings.duration", 0.25f);
                SetFloat(fadeSo, "closeSettings.settings.duration", 0.25f);
                SetBool(fadeSo, "openSettings.settings.useUnscaledTime", true);
                SetBool(fadeSo, "closeSettings.settings.useUnscaledTime", true);
                fadeSo.ApplyModifiedPropertiesWithoutUndo();
            }

            // ---- Darkening: full screen, OUTSIDE the frame ----
            Stretch(darkening, 0, 0, 0, 0);
            var darkImage = GetOrAdd<Image>(darkening.gameObject);
            darkImage.sprite = null;
            darkImage.color = new Color(0f, 0f, 0f, 0.80784315f);
            darkImage.raycastTarget = true;

            // ---- Frame (AspectFrame) beside the darkening; the old framed panel moves into it ----
            RectTransform frame = FindChild(visualT, "Frame");
            if (frame == null)
            {
                frame = NewChild(visualT, "Frame");
                Debug.Log($"{LogPrefix} Restructuring the copied confirmation popup.");
            }

            frame.SetSiblingIndex(darkening.GetSiblingIndex() + 1);
            frame.anchorMin = frame.anchorMax = frame.pivot = new Vector2(0.5f, 0.5f);
            frame.anchoredPosition = Vector2.zero;
            frame.sizeDelta = new Vector2(1920f, 1080f);
            GetOrAdd<AspectFrame>(frame.gameObject);

            RectTransform panel = FindChild(frame, "Panel");
            Transform copiedFrame = darkening.Find("Frame");

            if (panel == null && copiedFrame != null)
            {
                copiedFrame.SetParent(frame, false);
                copiedFrame.name = "Panel";
                panel = (RectTransform)copiedFrame;
            }
            else if (panel == null)
            {
                panel = NewChild(frame, "Panel");
            }

            // Pieces of the confirmation popup worth keeping: its header (with its line) becomes the
            // title, its Cancel button becomes Back. The rest of its content goes.
            Transform copiedContent = panel.Find("Content");
            if (copiedContent != null)
            {
                Transform header = copiedContent.Find("Header");
                if (header != null && panel.Find("Title") == null)
                {
                    header.SetParent(panel, false);
                    header.name = "Title";
                }

                Transform cancel = copiedContent.Find("ActionSection/Buttons/CancelButton");
                if (cancel != null && panel.Find("BackButton") == null)
                {
                    cancel.SetParent(panel, false);
                    cancel.name = "BackButton";
                }

                Object.DestroyImmediate(copiedContent.gameObject);
            }

            // ---- Panel ----
            panel.anchorMin = panel.anchorMax = panel.pivot = new Vector2(0.5f, 0.5f);
            panel.anchoredPosition = Vector2.zero;
            panel.sizeDelta = new Vector2(1500f, 860f);
            var panelImage = GetOrAdd<Image>(panel.gameObject);
            panelImage.sprite = LoadSprite(PanelSprite);
            panelImage.type = Image.Type.Sliced;
            panelImage.pixelsPerUnitMultiplier = 1.31f;
            panelImage.color = Color.white;
            panelImage.raycastTarget = true;

            // ---- Title (the copied header) ----
            RectTransform titleRt = FindChild(panel, "Title");
            if (titleRt == null)
                throw new InvalidOperationException("The copied popup has no Header to turn into the title.");

            titleRt.anchorMin = new Vector2(0f, 1f);
            titleRt.anchorMax = new Vector2(1f, 1f);
            titleRt.pivot = new Vector2(0.5f, 1f);
            titleRt.anchoredPosition = new Vector2(0f, -28f);
            titleRt.sizeDelta = new Vector2(-80f, 75f);
            var title = titleRt.GetComponent<VText>();
            StyleText(title, Role.Body, 50f, 24f, Brown, TextAlignmentOptions.Center, false,
                "<b>New Game</b>");
            title.fontStyle = FontStyles.UpperCase;
            title.margin = new Vector4(25f, 5f, 25f, 5f);
            title.raycastTarget = false;
            EnsureFontEvent(title, Role.Body);
            RemoveStringEvent(title);

            Transform titleLine = titleRt.Find("Line");
            if (titleLine != null)
            {
                var lineImage = titleLine.GetComponent<Image>();
                if (lineImage != null)
                    lineImage.raycastTarget = false;
            }

            // ---- Back button (the copied Cancel button) ----
            RectTransform back = FindChild(panel, "BackButton");
            if (back == null)
                throw new InvalidOperationException("The copied popup has no CancelButton to turn into Back.");

            back.anchorMin = back.anchorMax = new Vector2(0.5f, 0f);
            back.pivot = new Vector2(0.5f, 0.5f);
            back.anchoredPosition = new Vector2(0f, 78f);
            back.sizeDelta = new Vector2(250f, 70f);

            Transform backLabelT = back.Find("Label");
            if (backLabelT == null)
            {
                backLabelT = back.Find("VText");
                if (backLabelT != null)
                    backLabelT.name = "Label";
            }

            var backLabel = backLabelT != null ? backLabelT.GetComponent<VText>() : null;
            if (backLabel == null)
                throw new InvalidOperationException("The Back button has no label.");

            RemoveStringEvent(backLabel);
            EnsureFontEvent(backLabel, Role.Body);
            backLabel.text = "BACK";
            backLabel.raycastTarget = false;

            var backButton = back.GetComponent<VButton>();
            var backGlow = back.Find("InnerGlow");
            if (backGlow != null)
                backGlow.GetComponent<Image>().raycastTarget = false;

            // ---- Slots page ----
            RectTransform slotsPage = EnsureChild(panel, "SlotsPage");
            Stretch(slotsPage, 0f, 0f, 120f, 130f);
            var slotsGroup = GetOrAdd<CanvasGroup>(slotsPage.gameObject);
            slotsGroup.alpha = 1f;
            slotsGroup.interactable = true;
            slotsGroup.blocksRaycasts = true;
            slotsPage.gameObject.SetActive(true);

            VText slotsSubtitle = Subtitle(slotsPage, "Choose a save slot");

            RectTransform slotRow = EnsureChild(slotsPage, "SlotCards");
            // Everything under the subtitle; the row centres the cards in it.
            Stretch(slotRow, 0f, 0f, 48f, 0f);
            var rowGroup = GetOrAdd<CanvasGroup>(slotRow.gameObject);
            rowGroup.alpha = 1f;
            rowGroup.interactable = true;
            rowGroup.blocksRaycasts = true;
            Row(slotRow, 40f);

            var cards = new SaveSlotCard[3];
            for (int i = 0; i < cards.Length; i++)
                cards[i] = BuildSlotCard(slotRow, back.gameObject, i + 1);

            // ---- Modes page ----
            RectTransform modesPage = EnsureChild(panel, "ModesPage");
            Stretch(modesPage, 0f, 0f, 120f, 130f);
            var modesGroup = GetOrAdd<CanvasGroup>(modesPage.gameObject);
            modesGroup.alpha = 0f;
            modesGroup.interactable = true;
            modesGroup.blocksRaycasts = false;

            VText modesSubtitle = Subtitle(modesPage, "Choose a game mode");

            RectTransform tileRow = EnsureChild(modesPage, "Tiles");
            Stretch(tileRow, 0f, 0f, 48f, 0f);
            Row(tileRow, 48f);

            GameModeTile classic = BuildModeTile(tileRow, back.gameObject, "ModeTile_Classic",
                GameMode.Classic, ClassicPhoto);
            GameModeTile discovery = BuildModeTile(tileRow, back.gameObject, "ModeTile_Discovery",
                GameMode.Discovery, DiscoveryPhoto);
            classic.transform.SetSiblingIndex(0);
            discovery.transform.SetSiblingIndex(1);

            modesPage.gameObject.SetActive(false);

            // Draw order inside the panel: title, the two pages, Back on top.
            titleRt.SetSiblingIndex(0);
            slotsPage.SetSiblingIndex(1);
            modesPage.SetSiblingIndex(2);
            back.SetSiblingIndex(3);

            // ---- wire the view ----
            var so = new SerializedObject(view);
            SetRef(so, "root", rootT);
            SetBool(so, "stayHidden", false);
            SetRef(so, "titleLabel", title);
            SetRef(so, "slotsPage", slotsGroup);
            SetRef(so, "slotsSubtitleLabel", slotsSubtitle);
            SetRef(so, "slotCardsGroup", rowGroup);
            SetArray(so, "slotCards", cards);
            SetRef(so, "modesPage", modesGroup);
            SetRef(so, "modesSubtitleLabel", modesSubtitle);
            SetArray(so, "modeTiles", new Object[] { classic, discovery });
            SetRef(so, "backButton", backButton);
            SetRef(so, "backLabel", backLabel);
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        private static VText Subtitle(RectTransform page, string text)
        {
            RectTransform rt = EnsureChild(page, "Subtitle");
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.anchoredPosition = new Vector2(0f, 0f);
            rt.sizeDelta = new Vector2(-120f, 48f);
            rt.SetSiblingIndex(0);

            VText label = Label(rt, Role.Body, 32f, 20f, Brown, TextAlignmentOptions.Center, false, text);
            return label;
        }

        private static void Row(RectTransform row, float spacing)
        {
            var layout = GetOrAdd<HorizontalLayoutGroup>(row.gameObject);
            layout.spacing = spacing;
            layout.childAlignment = TextAnchor.MiddleCenter;
            layout.childControlWidth = false;
            layout.childControlHeight = false;
            layout.childForceExpandWidth = false;
            layout.childForceExpandHeight = false;
            layout.childScaleWidth = false;
            layout.childScaleHeight = false;
            layout.padding = new RectOffset(0, 0, 0, 0);
        }

        /// <summary>
        /// One slot card: the Back button's leather-and-glow style blown up to a card, with the
        /// slot's lines laid out top to bottom. Cloned from Back the first time so the button, the
        /// hover glow and the scale effect arrive already wired to each other.
        /// </summary>
        private static SaveSlotCard BuildSlotCard(RectTransform row, GameObject template, int slot)
        {
            string name = $"SlotCard_{slot}";
            RectTransform card = FindChild(row, name);

            if (card == null)
            {
                GameObject clone = Object.Instantiate(template, row, false);
                clone.name = name;
                card = (RectTransform)clone.transform;

                Transform copiedLabel = card.Find("Label");
                if (copiedLabel != null)
                    copiedLabel.name = "Title";
            }

            card.SetSiblingIndex(slot - 1);
            card.localScale = Vector3.one;
            card.anchorMin = card.anchorMax = new Vector2(0.5f, 0.5f);
            card.pivot = new Vector2(0.5f, 0.5f);
            card.sizeDelta = new Vector2(400f, 470f);

            var background = GetOrAdd<Image>(card.gameObject);
            background.sprite = LoadSprite(ButtonSprite);
            background.type = Image.Type.Sliced;
            background.pixelsPerUnitMultiplier = 2.6f;
            background.color = Color.white;
            background.raycastTarget = true;

            var button = GetOrAdd<VButton>(card.gameObject);
            button.transition = Selectable.Transition.ColorTint;
            button.targetGraphic = background;
            ColorBlock colors = button.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(0.96f, 0.96f, 0.96f, 1f);
            colors.pressedColor = new Color(0.78f, 0.78f, 0.78f, 1f);
            colors.selectedColor = new Color(0.96f, 0.96f, 0.96f, 1f);
            colors.disabledColor = new Color(0.55f, 0.55f, 0.55f, 0.55f);
            colors.colorMultiplier = 1f;
            colors.fadeDuration = 0.1f;
            button.colors = colors;
            button.interactable = true;
            var buttonSo = new SerializedObject(button);
            SetBool(buttonSo, "antiSmasherEnabled", true);
            SetInt(buttonSo, "clickBlockTimeMS", 300);
            buttonSo.ApplyModifiedPropertiesWithoutUndo();

            // Inner glow first, so every line draws over it.
            Image glow = Img(card, "InnerGlow", LoadSprite(GlowSprite), Image.Type.Sliced, 2.6f,
                new Color(Gold.r, Gold.g, Gold.b, 0.6f));
            Stretch(glow.rectTransform, 0f, 0f, 0f, 0f);
            glow.transform.SetSiblingIndex(0);

            var hover = GetOrAdd<ButtonHoverHighlight>(card.gameObject);
            var hoverSo = new SerializedObject(hover);
            SetRef(hoverSo, "button", button);
            SetRef(hoverSo, "highlight", glow);
            hoverSo.ApplyModifiedPropertiesWithoutUndo();

            var scale = GetOrAdd<HoverScaleEffect>(card.gameObject);
            var scaleSo = new SerializedObject(scale);
            SetRef(scaleSo, "scaleTarget", card);
            SetFloat(scaleSo, "highlightScale", 1.04f);
            SetFloat(scaleSo, "pressScale", 0.97f);
            scaleSo.ApplyModifiedPropertiesWithoutUndo();

            // ---- Title "SLOT 1" ----
            RectTransform titleRt = EnsureChild(card, "Title");
            titleRt.anchorMin = new Vector2(0f, 1f);
            titleRt.anchorMax = new Vector2(1f, 1f);
            titleRt.pivot = new Vector2(0.5f, 1f);
            titleRt.anchoredPosition = new Vector2(0f, -30f);
            titleRt.sizeDelta = new Vector2(-60f, 56f);
            titleRt.SetSiblingIndex(1);
            VText title = Label(titleRt, Role.BodyBold, 34f, 20f, Gold, TextAlignmentOptions.Center, false,
                $"Slot {slot}");
            title.fontStyle = FontStyles.UpperCase;
            title.characterSpacing = 8f;

            // ---- a line under the title ----
            Image line = Img(card, "TitleLine", LoadSprite(LineSprite), Image.Type.Sliced, 3f,
                new Color(Brown.r, Brown.g, Brown.b, 0.5f));
            line.rectTransform.anchorMin = new Vector2(0f, 1f);
            line.rectTransform.anchorMax = new Vector2(1f, 1f);
            line.rectTransform.pivot = new Vector2(0.5f, 1f);
            line.rectTransform.anchoredPosition = new Vector2(0f, -94f);
            line.rectTransform.sizeDelta = new Vector2(-70f, 8f);
            line.transform.SetSiblingIndex(2);

            // ---- the four lines of a slot holding a game ----
            RectTransform details = EnsureChild(card, "Details");
            Stretch(details, 32f, 32f, 128f, 104f);
            details.SetSiblingIndex(3);
            var detailsLayout = GetOrAdd<VerticalLayoutGroup>(details.gameObject);
            detailsLayout.childAlignment = TextAnchor.UpperCenter;
            detailsLayout.spacing = 12f;
            detailsLayout.padding = new RectOffset(0, 0, 0, 0);
            detailsLayout.childControlWidth = true;
            detailsLayout.childControlHeight = true;
            detailsLayout.childForceExpandWidth = true;
            detailsLayout.childForceExpandHeight = false;
            detailsLayout.childScaleWidth = false;
            detailsLayout.childScaleHeight = false;

            var detailColor = new Color(Beige.r, Beige.g, Beige.b, 0.8f);
            VText mode = Label(EnsureChild(details, "Mode"), Role.BodySemiBold, 34f, 20f, Cream,
                TextAlignmentOptions.Center, true, "Classic");
            VText lastPlayed = Label(EnsureChild(details, "LastPlayed"), Role.Body, 23f, 14f, detailColor,
                TextAlignmentOptions.Center, true, "Last played: 2026-10-05 21:37");
            VText progress = Label(EnsureChild(details, "Progress"), Role.Body, 23f, 14f, detailColor,
                TextAlignmentOptions.Center, true, "Cards collected 1500/1500");
            VText playtime = Label(EnsureChild(details, "Playtime"), Role.Body, 23f, 14f, detailColor,
                TextAlignmentOptions.Center, true, "Time played: 12h 34m");
            mode.transform.SetSiblingIndex(0);
            lastPlayed.transform.SetSiblingIndex(1);
            progress.transform.SetSiblingIndex(2);
            playtime.transform.SetSiblingIndex(3);

            // A little air between the mode and the facts under it.
            var modeElement = GetOrAdd<LayoutElement>(mode.gameObject);
            modeElement.minHeight = 58f;

            // ---- Completed badge ----
            RectTransform badge = EnsureChild(card, "CompletedBadge");
            badge.anchorMin = badge.anchorMax = new Vector2(0.5f, 0f);
            badge.pivot = new Vector2(0.5f, 0f);
            badge.anchoredPosition = new Vector2(0f, 38f);
            badge.sizeDelta = new Vector2(240f, 50f);
            badge.SetSiblingIndex(4);
            var badgeImage = GetOrAdd<Image>(badge.gameObject);
            badgeImage.sprite = LoadSprite(RoundedRectSprite);
            badgeImage.type = Image.Type.Sliced;
            badgeImage.pixelsPerUnitMultiplier = 5f;
            badgeImage.color = Gold;
            badgeImage.raycastTarget = false;

            RectTransform badgeLabelRt = EnsureChild(badge, "Label");
            Stretch(badgeLabelRt, 14f, 14f, 0f, 0f);
            VText badgeLabel = Label(badgeLabelRt, Role.BodyBold, 24f, 14f, BadgeInk,
                TextAlignmentOptions.Center, false, "Completed");
            badgeLabel.fontStyle = FontStyles.UpperCase;
            badgeLabel.characterSpacing = 6f;
            badge.gameObject.SetActive(false);

            // ---- Empty / Unreadable ----
            RectTransform emptyRt = EnsureChild(card, "Empty");
            Stretch(emptyRt, 36f, 36f, 120f, 70f);
            emptyRt.SetSiblingIndex(5);
            VText empty = Label(emptyRt, Role.Body, 30f, 18f, new Color(Brown.r, Brown.g, Brown.b, 0.9f),
                TextAlignmentOptions.Center, true, "Empty slot");

            RectTransform unreadableRt = EnsureChild(card, "Unreadable");
            Stretch(unreadableRt, 36f, 36f, 120f, 70f);
            unreadableRt.SetSiblingIndex(6);
            VText unreadable = Label(unreadableRt, Role.Body, 27f, 16f, SoftRed,
                TextAlignmentOptions.Center, true, "This save can't be read");
            unreadable.gameObject.SetActive(false);

            var slotCard = GetOrAdd<SaveSlotCard>(card.gameObject);
            var so = new SerializedObject(slotCard);
            SetRef(so, "button", button);
            SetRef(so, "titleLabel", title);
            SetRef(so, "detailsGroup", details.gameObject);
            SetRef(so, "modeLabel", mode);
            SetRef(so, "lastPlayedLabel", lastPlayed);
            SetRef(so, "progressLabel", progress);
            SetRef(so, "playtimeLabel", playtime);
            SetRef(so, "completedBadge", badge.gameObject);
            SetRef(so, "completedLabel", badgeLabel);
            SetRef(so, "emptyLabel", empty);
            SetRef(so, "unreadableLabel", unreadable);
            so.ApplyModifiedPropertiesWithoutUndo();

            // VButton's own optional text points at the title, as the button style expects one.
            var vbSo = new SerializedObject(button);
            SerializedProperty vbText = vbSo.FindProperty("text");
            if (vbText != null)
            {
                SerializedProperty enabled = vbText.FindPropertyRelative("enabled");
                SerializedProperty value = vbText.FindPropertyRelative("value");
                if (enabled != null) enabled.boolValue = true;
                if (value != null) value.objectReferenceValue = title;
                vbSo.ApplyModifiedPropertiesWithoutUndo();
            }

            return slotCard;
        }

        /// <summary>
        /// One mode tile: a framed photo with the mode's name on a bar along the bottom, and the
        /// darkening and bullet list GameModeTile fades in on hover or pad focus.
        /// </summary>
        private static GameModeTile BuildModeTile(RectTransform row, GameObject template, string name,
            GameMode mode, string photoPath)
        {
            RectTransform tile = FindChild(row, name);

            if (tile == null)
            {
                GameObject clone = Object.Instantiate(template, row, false);
                clone.name = name;
                tile = (RectTransform)clone.transform;

                Transform copiedLabel = tile.Find("Label");
                if (copiedLabel != null)
                    copiedLabel.name = "Name";

                Transform copiedGlow = tile.Find("InnerGlow");
                if (copiedGlow != null)
                    copiedGlow.name = "Glow";
            }

            tile.localScale = Vector3.one;
            tile.anchorMin = tile.anchorMax = new Vector2(0.5f, 0.5f);
            tile.pivot = new Vector2(0.5f, 0.5f);
            tile.sizeDelta = new Vector2(660f, 372f);

            // The frame: the leather button art, with the photo set into it.
            var frameImage = GetOrAdd<Image>(tile.gameObject);
            frameImage.sprite = LoadSprite(ButtonSprite);
            frameImage.type = Image.Type.Sliced;
            frameImage.pixelsPerUnitMultiplier = 4f;
            frameImage.color = Color.white;
            frameImage.raycastTarget = true;

            var button = GetOrAdd<VButton>(tile.gameObject);
            button.transition = Selectable.Transition.None;
            button.targetGraphic = frameImage;
            button.interactable = true;
            var buttonSo = new SerializedObject(button);
            SetBool(buttonSo, "antiSmasherEnabled", true);
            SetInt(buttonSo, "clickBlockTimeMS", 300);
            SerializedProperty vbText = buttonSo.FindProperty("text");
            if (vbText != null)
            {
                SerializedProperty enabled = vbText.FindPropertyRelative("enabled");
                SerializedProperty value = vbText.FindPropertyRelative("value");
                if (enabled != null) enabled.boolValue = false;
                if (value != null) value.objectReferenceValue = null;
            }
            buttonSo.ApplyModifiedPropertiesWithoutUndo();

            var mask = GetOrAdd<RectMask2D>(tile.gameObject);
            mask.padding = Vector4.zero;

            const float inset = 9f;

            Image photo = Img(tile, "Photo", LoadSprite(photoPath), Image.Type.Simple, 1f, Color.white);
            Stretch(photo.rectTransform, inset, inset, inset, inset);
            photo.preserveAspect = false;
            photo.transform.SetSiblingIndex(0);

            Image darkening = Img(tile, "Darkening", null, Image.Type.Simple, 1f, new Color(0f, 0f, 0f, 0f));
            Stretch(darkening.rectTransform, inset, inset, inset, inset);
            darkening.transform.SetSiblingIndex(1);

            Image nameBar = Img(tile, "NameBar", null, Image.Type.Simple, 1f, new Color(0f, 0f, 0f, 0.62f));
            nameBar.rectTransform.anchorMin = new Vector2(0f, 0f);
            nameBar.rectTransform.anchorMax = new Vector2(1f, 0f);
            nameBar.rectTransform.pivot = new Vector2(0.5f, 0f);
            nameBar.rectTransform.offsetMin = new Vector2(inset, inset);
            nameBar.rectTransform.offsetMax = new Vector2(-inset, inset + 72f);
            nameBar.transform.SetSiblingIndex(2);

            RectTransform nameRt = EnsureChild(tile, "Name");
            nameRt.anchorMin = new Vector2(0f, 0f);
            nameRt.anchorMax = new Vector2(1f, 0f);
            nameRt.pivot = new Vector2(0.5f, 0f);
            nameRt.offsetMin = new Vector2(inset + 20f, inset);
            nameRt.offsetMax = new Vector2(-inset - 20f, inset + 72f);
            nameRt.SetSiblingIndex(3);
            VText nameLabel = Label(nameRt, Role.BodyBold, 38f, 22f, Cream, TextAlignmentOptions.Center,
                false, mode == GameMode.Discovery ? "Discovery" : "Classic");
            nameLabel.fontStyle = FontStyles.UpperCase;
            nameLabel.characterSpacing = 10f;

            RectTransform descriptionRt = EnsureChild(tile, "Description");
            Stretch(descriptionRt, 44f, 40f, 30f, inset + 84f);
            descriptionRt.SetSiblingIndex(4);
            var description = GetOrAdd<CanvasGroup>(descriptionRt.gameObject);
            description.alpha = 0f;
            description.interactable = false;
            description.blocksRaycasts = false;

            RectTransform bulletsRt = EnsureChild(descriptionRt, "Bullets");
            Stretch(bulletsRt, 0f, 0f, 0f, 0f);
            VText bullets = Label(bulletsRt, Role.Body, 25f, 15f, Cream, TextAlignmentOptions.MidlineLeft,
                true, "•<indent=1.2em>Bullet</indent>");
            bullets.lineSpacing = 6f;
            bullets.paragraphSpacing = 14f;

            Image glow = Img(tile, "Glow", LoadSprite(GlowSprite), Image.Type.Sliced, 4f,
                new Color(Gold.r, Gold.g, Gold.b, 0.85f));
            Stretch(glow.rectTransform, 0f, 0f, 0f, 0f);
            glow.transform.SetSiblingIndex(5);

            var hover = GetOrAdd<ButtonHoverHighlight>(tile.gameObject);
            var hoverSo = new SerializedObject(hover);
            SetRef(hoverSo, "button", button);
            SetRef(hoverSo, "highlight", glow);
            hoverSo.ApplyModifiedPropertiesWithoutUndo();

            var scale = GetOrAdd<HoverScaleEffect>(tile.gameObject);
            var scaleSo = new SerializedObject(scale);
            SetRef(scaleSo, "scaleTarget", tile);
            SetFloat(scaleSo, "highlightScale", 1.03f);
            SetFloat(scaleSo, "pressScale", 0.98f);
            scaleSo.ApplyModifiedPropertiesWithoutUndo();

            BuildHiddenCardsRow(tile, inset,
                out Toggle hiddenCardsToggle, out VText hiddenCardsLabel,
                out VText challengeLabel);

            var tileComponent = GetOrAdd<GameModeTile>(tile.gameObject);
            var so = new SerializedObject(tileComponent);
            SetInt(so, "mode", (int)mode);
            SetRef(so, "button", button);
            SetRef(so, "photo", photo);
            SetRef(so, "darkening", darkening);
            SetFloat(so, "darkenedAlpha", 0.93f);
            SetRef(so, "nameLabel", nameLabel);
            SetRef(so, "description", description);
            SetRef(so, "bulletsLabel", bullets);
            SetRef(so, "hiddenCardsToggle", hiddenCardsToggle);
            SetRef(so, "hiddenCardsLabel", hiddenCardsLabel);
            SetRef(so, "challengeLabel", challengeLabel);
            so.ApplyModifiedPropertiesWithoutUndo();

            return tileComponent;
        }


        /// <summary>
        /// The hidden-card challenge row on one mode tile. Pulled out of the tile builder so
        /// it can be added on its own to a prefab somebody has since arranged by hand - see
        /// the "Hidden Cards Toggle" menu item, which adds this and touches nothing else.
        /// </summary>
        private static void BuildHiddenCardsRow(RectTransform tile, float inset,
            out Toggle hiddenCardsToggle, out VText hiddenCardsLabel, out VText challengeLabel)
        {
            // The hidden-card challenge, across the top of the photo. Always visible, unlike the
            // bullet list below it, which only fades in on hover: a warning the player has to
            // point at the tile to discover is not a warning.
            //
            // The Toggle sits on the row itself rather than on a little box inside it, and the
            // row's backing is its target graphic. That is what keeps the one dangerous thing
            // about putting a control on this tile from happening - the tile IS the Start button,
            // so a click that reaches it starts the game. Every label and image the helpers make
            // has its raycast turned off, so the backing is the only thing under the pointer
            // anywhere in the row, and it belongs to the toggle.
            RectTransform rowRt = EnsureChild(tile, "HiddenCardsRow");
            rowRt.anchorMin = new Vector2(0f, 1f);
            rowRt.anchorMax = new Vector2(1f, 1f);
            rowRt.pivot = new Vector2(0.5f, 1f);
            rowRt.offsetMin = new Vector2(inset + 12f, -(inset + 86f));
            rowRt.offsetMax = new Vector2(-(inset + 12f), -(inset + 10f));
            rowRt.SetSiblingIndex(4);

            var rowBacking = GetOrAdd<Image>(rowRt.gameObject);
            rowBacking.sprite = null;
            rowBacking.type = Image.Type.Simple;
            rowBacking.color = new Color(0f, 0f, 0f, 0.62f);
            rowBacking.raycastTarget = true;

            Image box = Img(rowRt, "Box", null, Image.Type.Simple, 1f,
                new Color(Cream.r, Cream.g, Cream.b, 0.22f));
            box.rectTransform.anchorMin = new Vector2(0f, 0.5f);
            box.rectTransform.anchorMax = new Vector2(0f, 0.5f);
            box.rectTransform.pivot = new Vector2(0f, 0.5f);
            box.rectTransform.anchoredPosition = new Vector2(14f, 0f);
            box.rectTransform.sizeDelta = new Vector2(34f, 34f);

            Image checkmark = Img(box.transform, "Checkmark", null, Image.Type.Simple, 1f, Gold);
            Stretch(checkmark.rectTransform, 8f, 8f, 8f, 8f);

            RectTransform hiddenCardsRt = EnsureChild(rowRt, "Label");
            hiddenCardsRt.anchorMin = new Vector2(0f, 0.5f);
            hiddenCardsRt.anchorMax = new Vector2(1f, 1f);
            hiddenCardsRt.offsetMin = new Vector2(60f, 0f);
            hiddenCardsRt.offsetMax = new Vector2(-10f, -4f);
            hiddenCardsLabel = Label(hiddenCardsRt, Role.Body, 23f, 14f, Cream,
                TextAlignmentOptions.MidlineLeft, false, "Cards don't show what they are until you pick them up");

            RectTransform challengeRt = EnsureChild(rowRt, "Challenge");
            challengeRt.anchorMin = new Vector2(0f, 0f);
            challengeRt.anchorMax = new Vector2(1f, 0.5f);
            challengeRt.offsetMin = new Vector2(60f, 4f);
            challengeRt.offsetMax = new Vector2(-10f, 0f);
            challengeLabel = Label(challengeRt, Role.BodyBold, 21f, 13f, SoftRed,
                TextAlignmentOptions.MidlineLeft, false, "Hard challenge");

            hiddenCardsToggle = GetOrAdd<Toggle>(rowRt.gameObject);
            hiddenCardsToggle.transition = Selectable.Transition.None;
            hiddenCardsToggle.targetGraphic = rowBacking;
            hiddenCardsToggle.graphic = checkmark;
            hiddenCardsToggle.isOn = false;

        }

        // =========================================================================================
        // Album
        // =========================================================================================

        private static void BuildAlbumContents(GameObject root)
        {
            Transform frame = Need(root.transform, "Root/Visual/Frame");
            Transform panel = Need(frame, "DefaultAlbumLayout/CategoriesPanel");
            Transform header = Need(panel, "CategoriesLabel");
            var content = (RectTransform)Need(panel, "Content");
            Transform scrollbar = panel.Find("Scrollbar Vertical");

            // ---- counter at the right end of the header row ----
            RectTransform counterRt = EnsureChild(panel, "CategoriesCounter");
            counterRt.anchorMin = counterRt.anchorMax = new Vector2(1f, 1f);
            counterRt.pivot = new Vector2(1f, 1f);
            counterRt.anchoredPosition = new Vector2(-5f, 0f);
            counterRt.sizeDelta = new Vector2(56f, 65.12f);
            var counter = GetOrAdd<TextMeshProUGUI>(counterRt.gameObject);
            StyleText(counter, Role.BodyBold, 15f, 0f, new Color(Gold.r, Gold.g, Gold.b, 0.85f),
                TextAlignmentOptions.MidlineRight, false, "3/50");
            EnsureFontEvent(counter, Role.BodyBold);
            RemoveStringEvent(counter);
            counterRt.gameObject.SetActive(false);

            // ---- the reorder hint, one line under the header ----
            RectTransform hintRt = EnsureChild(panel, "ReorderHint");
            hintRt.anchorMin = new Vector2(0f, 1f);
            hintRt.anchorMax = new Vector2(1f, 1f);
            hintRt.pivot = new Vector2(0.5f, 1f);
            hintRt.anchoredPosition = new Vector2(0f, -60f);
            hintRt.sizeDelta = new Vector2(-24f, 34f);
            var hint = GetOrAdd<TextMeshProUGUI>(hintRt.gameObject);
            StyleText(hint, Role.Body, 17f, 10f, new Color(Gold.r, Gold.g, Gold.b, 0.75f),
                TextAlignmentOptions.Center, true, "Click and hold to reorder categories");
            hint.lineSpacing = -12f;
            EnsureFontEvent(hint, Role.Body);
            RemoveStringEvent(hint);
            hintRt.gameObject.SetActive(false);

            // ---- the list itself stays exactly where Classic has always had it ----
            // The room for the hint is NOT made here. An earlier version of this builder moved the
            // viewport and its scrollbar down to 97 under the panel's top, in the prefab - which is
            // the Classic album's layout too, so every Classic player's list moved down with it.
            // CardAlbumView now makes that room at run time, in Discovery only (its Discovery List
            // Top Inset, 32 by default), on top of whatever the prefab says. So the prefab must say
            // Classic: these are the values the two rects were authored with before this patch
            // (65.12 under the top), written back whole so a prefab the old build already moved is
            // put right, and a second run changes nothing.
            SetVertical(content, AuthoredContentY, AuthoredContentHeight);
            if (scrollbar is RectTransform scrollbarRt)
                SetVertical(scrollbarRt, AuthoredScrollbarY, AuthoredScrollbarHeight);

            // ---- the empty state, over the top of the viewport (never inside Buttons) ----
            RectTransform emptyRt = EnsureChild(panel, "EmptyState");
            emptyRt.anchorMin = new Vector2(0f, 1f);
            emptyRt.anchorMax = new Vector2(1f, 1f);
            emptyRt.pivot = new Vector2(0.5f, 1f);
            emptyRt.anchoredPosition = new Vector2(0f, -110f);
            emptyRt.sizeDelta = new Vector2(-40f, 140f);
            var empty = GetOrAdd<TextMeshProUGUI>(emptyRt.gameObject);
            StyleText(empty, Role.Body, 22f, 0f, Beige, TextAlignmentOptions.Top, true,
                "Pick up a card to discover its category");
            EnsureFontEvent(empty, Role.Body);
            RemoveStringEvent(empty);
            emptyRt.gameObject.SetActive(false);

            header.SetSiblingIndex(0);
            counterRt.SetSiblingIndex(1);
            hintRt.SetSiblingIndex(2);
            content.SetSiblingIndex(3);
            emptyRt.SetSiblingIndex(4);
            if (scrollbar != null)
                scrollbar.SetSiblingIndex(5);

            // ---- the hold ring: last child of the frame, over everything and outside every mask ----
            RectTransform ringRt = EnsureChild(frame, "CategoryHoldRing");
            ringRt.anchorMin = ringRt.anchorMax = ringRt.pivot = new Vector2(0.5f, 0.5f);
            ringRt.anchoredPosition = Vector2.zero;
            ringRt.sizeDelta = new Vector2(64f, 64f);
            ringRt.SetAsLastSibling();
            var ring = GetOrAdd<Image>(ringRt.gameObject);
            ring.sprite = LoadSprite(HoldRingSprite);
            ring.type = Image.Type.Filled;
            ring.fillMethod = Image.FillMethod.Radial360;
            ring.fillOrigin = (int)Image.Origin360.Top;
            ring.fillClockwise = true;
            ring.fillAmount = 0f;
            ring.preserveAspect = true;
            ring.color = Gold;
            ring.raycastTarget = false;
            ringRt.gameObject.SetActive(false);

            var view = root.GetComponent<CardAlbumView>();
            if (view == null)
                throw new InvalidOperationException("CardAlbumView.prefab has no CardAlbumView.");

            var so = new SerializedObject(view);
            SetRef(so, "emptyStateLabel", empty);
            SetRef(so, "counterLabel", counter);
            SetRef(so, "reorderHintLabel", hint);
            SetRef(so, "holdRing", ring);
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        [MenuItem("Vesolovsky/Build/Save Slots + Discovery/Hold Ring Import Settings")]
        public static void EnsureHoldRingImport()
        {
            var importer = AssetImporter.GetAtPath(HoldRingSprite) as TextureImporter;
            if (importer == null)
            {
                Debug.LogError($"{LogPrefix} {HoldRingSprite} is missing - copy HoldRing.png there first.");
                return;
            }

            bool changed = false;

            void Set<T>(T current, T wanted, Action<T> apply)
            {
                if (EqualityComparer<T>.Default.Equals(current, wanted))
                    return;

                apply(wanted);
                changed = true;
            }

            Set(importer.textureType, TextureImporterType.Sprite, v => importer.textureType = v);
            Set(importer.spriteImportMode, SpriteImportMode.Single, v => importer.spriteImportMode = v);
            Set(importer.mipmapEnabled, false, v => importer.mipmapEnabled = v);
            Set(importer.alphaIsTransparency, true, v => importer.alphaIsTransparency = v);
            Set(importer.textureCompression, TextureImporterCompression.Uncompressed,
                v => importer.textureCompression = v);
            Set(importer.filterMode, FilterMode.Bilinear, v => importer.filterMode = v);
            Set(importer.wrapMode, TextureWrapMode.Clamp, v => importer.wrapMode = v);

            if (changed)
            {
                importer.SaveAndReimport();
                Debug.Log($"{LogPrefix} Re-imported {HoldRingSprite} as an uncompressed sprite.");
            }
        }

        // =========================================================================================
        // Main menu
        // =========================================================================================

        private static void BuildLoadGameCard(Scene scene)
        {
            MainMenuCardFan fan = null;

            foreach (GameObject sceneRoot in scene.GetRootGameObjects())
            {
                fan = sceneRoot.GetComponentInChildren<MainMenuCardFan>(true);
                if (fan != null)
                    break;
            }

            if (fan == null)
                throw new InvalidOperationException("MainMenu.unity has no MainMenuCardFan.");

            Transform cardsParent = fan.transform;
            MainMenuCard continueCard = null;
            var loadGameCards = new List<MainMenuCard>();

            foreach (MainMenuCard card in cardsParent.GetComponentsInChildren<MainMenuCard>(true))
            {
                if (card.transform.parent != cardsParent)
                    continue;

                if (card.Action == MainMenuAction.Continue)
                    continueCard = card;
                else if (card.Action == MainMenuAction.LoadGame)
                    loadGameCards.Add(card);
            }

            if (continueCard == null)
                throw new InvalidOperationException("The menu has no Continue card to copy.");

            // A previous half-finished run could have left a duplicate with the name but not yet
            // the action - adopt it rather than making another.
            if (loadGameCards.Count == 0)
            {
                Transform named = cardsParent.Find("LoadGame");
                if (named != null && named.GetComponent<MainMenuCard>() != null)
                    loadGameCards.Add(named.GetComponent<MainMenuCard>());
            }

            for (int i = 1; i < loadGameCards.Count; i++)
            {
                Debug.LogWarning($"{LogPrefix} Removing an extra Load Game card '{loadGameCards[i].name}'.");
                Object.DestroyImmediate(loadGameCards[i].gameObject);
            }

            MainMenuCard loadGame = loadGameCards.Count > 0 ? loadGameCards[0] : DuplicateCard(continueCard);
            GameObject loadGameGo = loadGame.gameObject;

            if (loadGameGo.name != "LoadGame")
            {
                loadGameGo.name = "LoadGame";
                PrefabUtility.RecordPrefabInstancePropertyModifications(loadGameGo);
            }

            loadGameGo.SetActive(continueCard.gameObject.activeSelf);
            PrefabUtility.RecordPrefabInstancePropertyModifications(loadGameGo);

            loadGame.transform.SetSiblingIndex(continueCard.transform.GetSiblingIndex() + 1);

            // ---- action ----
            var cardSo = new SerializedObject(loadGame);
            SetInt(cardSo, "action", (int)MainMenuAction.LoadGame);
            cardSo.ApplyModifiedProperties();

            // ---- label: the new key, English text serialized ----
            var labelRef = cardSo.FindProperty("label").objectReferenceValue as VText;
            if (labelRef == null)
                throw new InvalidOperationException("The Load Game card has no label.");

            StringTableCollection strings = LocalizationEditorSettings.GetStringTableCollection(StringsTable);
            if (strings == null)
                throw new InvalidOperationException($"No string table collection '{StringsTable}'.");

            long keyId = strings.SharedData.GetId(LoadGameKey);
            if (keyId == 0)
                throw new InvalidOperationException($"'{LoadGameKey}' is not in the string table - import the new keys first.");

            var stringEvent = labelRef.GetComponent<LocalizeStringEvent>();
            if (stringEvent == null)
                throw new InvalidOperationException("The Load Game card's label has no LocalizeStringEvent.");

            var eventSo = new SerializedObject(stringEvent);
            SerializedProperty tableName = eventSo.FindProperty("m_StringReference.m_TableReference.m_TableCollectionName");
            SerializedProperty entryKeyId = eventSo.FindProperty("m_StringReference.m_TableEntryReference.m_KeyId");
            SerializedProperty entryKey = eventSo.FindProperty("m_StringReference.m_TableEntryReference.m_Key");
            tableName.stringValue = "GUID:" + strings.SharedData.TableCollectionNameGuid.ToString("N");
            entryKeyId.longValue = keyId;
            entryKey.stringValue = string.Empty;
            eventSo.ApplyModifiedProperties();

            if (labelRef.GetComponent<LocalizeTMPFontStyleEvent>() == null)
                Debug.LogWarning($"{LogPrefix} The Load Game label has no LocalizeTMPFontStyleEvent.");

            // ---- icon: the Continue icon stands in until the card gets its own ----
            var iconRef = cardSo.FindProperty("icon").objectReferenceValue as Image;
            var continueSo = new SerializedObject(continueCard);
            var continueIcon = continueSo.FindProperty("icon").objectReferenceValue as Image;
            if (iconRef != null && continueIcon != null && iconRef.sprite != continueIcon.sprite)
            {
                var iconSo = new SerializedObject(iconRef);
                iconSo.FindProperty("m_Sprite").objectReferenceValue = continueIcon.sprite;
                iconSo.ApplyModifiedProperties();
            }

            // ---- the fan's list: right after Continue ----
            var fanSo = new SerializedObject(fan);
            SerializedProperty list = fanSo.FindProperty("cards");
            var ordered = new List<Object>();

            for (int i = 0; i < list.arraySize; i++)
            {
                Object entry = list.GetArrayElementAtIndex(i).objectReferenceValue;
                if (entry != null && entry != loadGame && !ordered.Contains(entry))
                    ordered.Add(entry);
            }

            int continueIndex = ordered.IndexOf(continueCard);
            if (continueIndex < 0)
                throw new InvalidOperationException("Continue is not in MainMenuCardFan.cards.");

            ordered.Insert(continueIndex + 1, loadGame);

            bool listChanged = list.arraySize != ordered.Count;
            if (!listChanged)
            {
                for (int i = 0; i < ordered.Count; i++)
                {
                    if (list.GetArrayElementAtIndex(i).objectReferenceValue != ordered[i])
                    {
                        listChanged = true;
                        break;
                    }
                }
            }

            if (listChanged)
            {
                list.arraySize = ordered.Count;
                for (int i = 0; i < ordered.Count; i++)
                    list.GetArrayElementAtIndex(i).objectReferenceValue = ordered[i];

                fanSo.ApplyModifiedProperties();
            }

            // A ninth card at the authored 204.4 px spacing and 7 degrees per card puts both end
            // cards on the very edges of a 16:9 (and 16:10) screen - the menu canvas has no aspect
            // frame and is 1920 wide on both - and the hover lift pushes them past it. 196 px keeps
            // every card label clear of its neighbour (the overlap equals the label's 20 px side
            // margin); one degree less lean pulls the tilted end cards back inside the screen.
            SerializedProperty spacing = fanSo.FindProperty("spacing");
            SerializedProperty angle = fanSo.FindProperty("anglePerCard");
            if (!Mathf.Approximately(spacing.floatValue, FanSpacingForNineCards) ||
                !Mathf.Approximately(angle.floatValue, FanAngleForNineCards))
            {
                spacing.floatValue = FanSpacingForNineCards;
                angle.floatValue = FanAngleForNineCards;
                fanSo.ApplyModifiedProperties();
            }

            // Written last: the string event can rewrite its label when its reference changes, and
            // the serialized text must be the English source, never a preview translation.
            var labelSo = new SerializedObject(labelRef);
            labelSo.FindProperty("m_text").stringValue = LoadGameEnglish;
            labelSo.ApplyModifiedProperties();

            PrefabUtility.RecordPrefabInstancePropertyModifications(loadGame.transform);

            Debug.Log($"{LogPrefix} Load Game card: '{loadGame.name}', sibling {loadGame.transform.GetSiblingIndex()}, " +
                      $"list index {ordered.IndexOf(loadGame)} of {ordered.Count}, key id {keyId}, " +
                      $"prefab instance {PrefabUtility.IsPartOfPrefabInstance(loadGameGo)} " +
                      $"({PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(loadGameGo)}).");
        }

        /// <summary>
        /// Duplicates a card the way Ctrl+D in the hierarchy does, which keeps the copy a prefab
        /// instance of CardButton (as the Feedback card is) instead of an unpacked lump. Falls back to
        /// a fresh CardButton instance with Continue's values copied over if that is unavailable.
        /// </summary>
        private static MainMenuCard DuplicateCard(MainMenuCard source)
        {
            Transform parent = source.transform.parent;
            var before = new HashSet<Transform>();
            foreach (Transform child in parent)
                before.Add(child);

            try
            {
                Selection.objects = new Object[] { source.gameObject };
                Unsupported.DuplicateGameObjectsUsingPasteboard();
            }
            catch (Exception exception)
            {
                Debug.LogWarning($"{LogPrefix} Pasteboard duplicate failed: {exception.Message}");
            }

            foreach (Transform child in parent)
            {
                if (before.Contains(child))
                    continue;

                var card = child.GetComponent<MainMenuCard>();
                if (card != null)
                {
                    Debug.Log($"{LogPrefix} Duplicated '{source.name}' through the pasteboard.");
                    return card;
                }
            }

            Debug.LogWarning($"{LogPrefix} Pasteboard duplicate produced nothing; instantiating CardButton instead.");

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(CardButtonPrefab);
            var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
            CopyValues(source.transform, instance.transform);
            return instance.GetComponent<MainMenuCard>();
        }

        /// <summary>
        /// Copies every plain value - and every reference to an asset - from one hierarchy to a
        /// matching one, component by component. References to scene objects are left as the
        /// destination has them, since they would point into the source.
        /// </summary>
        private static void CopyValues(Transform source, Transform destination)
        {
            Component[] from = source.GetComponents<Component>();
            Component[] to = destination.GetComponents<Component>();

            for (int i = 0; i < from.Length && i < to.Length; i++)
            {
                if (from[i] == null || to[i] == null || from[i].GetType() != to[i].GetType())
                    continue;

                var src = new SerializedObject(from[i]);
                var dst = new SerializedObject(to[i]);
                SerializedProperty it = src.GetIterator();
                bool enter = true;

                while (it.Next(enter))
                {
                    enter = true;
                    string path = it.propertyPath;

                    if (path == "m_GameObject" || path == "m_Script" || path == "m_Father" ||
                        path.StartsWith("m_Children") || path.StartsWith("m_PrefabInstance") ||
                        path.StartsWith("m_CorrespondingSourceObject") || path.StartsWith("m_PrefabAsset"))
                    {
                        enter = false;
                        continue;
                    }

                    if (it.propertyType == SerializedPropertyType.ObjectReference)
                    {
                        Object value = it.objectReferenceValue;
                        if (value == null || EditorUtility.IsPersistent(value))
                            dst.CopyFromSerializedProperty(it);

                        continue;
                    }

                    if (!it.hasChildren && it.propertyType != SerializedPropertyType.Generic)
                        dst.CopyFromSerializedProperty(it);
                }

                dst.ApplyModifiedProperties();
            }

            for (int i = 0; i < source.childCount && i < destination.childCount; i++)
                CopyValues(source.GetChild(i), destination.GetChild(i));
        }

        // =========================================================================================
        // Addressables
        // =========================================================================================

        private static void RegisterAddressable(string assetPath, string address)
        {
            AddressableAssetSettings settings = AddressableAssetSettingsDefaultObject.Settings;
            if (settings == null)
                throw new InvalidOperationException("No AddressableAssetSettings.");

            AddressableAssetGroup group = settings.FindGroup(ViewsGroup);
            if (group == null)
                group = settings.CreateGroup(ViewsGroup, false, false, false, null, typeof(BundledAssetGroupSchema));

            string guid = AssetDatabase.AssetPathToGUID(assetPath);
            AddressableAssetEntry entry = settings.FindAssetEntry(guid);

            if (entry != null && entry.parentGroup == group && entry.address == address)
                return;

            entry = settings.CreateOrMoveEntry(guid, group);
            entry.address = address;
            EditorUtility.SetDirty(settings);
            EditorUtility.SetDirty(group);
            settings.SetDirty(AddressableAssetSettings.ModificationEvent.EntryMoved, entry, true);
            AssetDatabase.SaveAssets();
        }

        // =========================================================================================
        // Helpers
        // =========================================================================================

        private static T GetOrAdd<T>(GameObject go) where T : Component
        {
            T component = go.GetComponent<T>();
            if (component == null)
                component = go.AddComponent<T>();

            return component;
        }

        private static Transform Need(Transform parent, string path)
        {
            Transform found = parent.Find(path);
            if (found == null)
                throw new InvalidOperationException($"'{parent.name}' has no '{path}'.");

            return found;
        }

        private static RectTransform FindChild(Transform parent, string name)
        {
            for (int i = 0; i < parent.childCount; i++)
            {
                Transform child = parent.GetChild(i);
                if (child.name == name)
                    return child as RectTransform;
            }

            return null;
        }

        private static RectTransform NewChild(Transform parent, string name)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = parent.gameObject.layer;
            go.transform.SetParent(parent, false);
            return (RectTransform)go.transform;
        }

        private static RectTransform EnsureChild(Transform parent, string name)
        {
            RectTransform found = FindChild(parent, name);
            return found != null ? found : NewChild(parent, name);
        }

        private static void Stretch(RectTransform rt, float left, float right, float top, float bottom)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.offsetMin = new Vector2(left, bottom);
            rt.offsetMax = new Vector2(-right, -top);
        }

        /// <summary>
        /// Writes a rect's vertical placement as raw anchored y and size y, leaving its horizontal
        /// placement, anchors and pivot alone - for putting back authored values exactly, which going
        /// through offsetMax (a sum the setter splits again) would only round-trip to within a hair.
        /// </summary>
        private static void SetVertical(RectTransform rt, float anchoredY, float sizeY)
        {
            rt.anchoredPosition = new Vector2(rt.anchoredPosition.x, anchoredY);
            rt.sizeDelta = new Vector2(rt.sizeDelta.x, sizeY);
        }

        private static Sprite LoadSprite(string path)
        {
            var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(path);
            if (sprite == null)
                throw new InvalidOperationException($"No sprite at {path}.");

            return sprite;
        }

        private static Image Img(Transform parent, string name, Sprite sprite, Image.Type type,
            float pixelsPerUnitMultiplier, Color color)
        {
            RectTransform rt = EnsureChild(parent, name);
            var image = GetOrAdd<Image>(rt.gameObject);
            image.sprite = sprite;
            image.type = type;
            image.pixelsPerUnitMultiplier = pixelsPerUnitMultiplier;
            image.color = color;
            image.raycastTarget = false;
            return image;
        }

        private static VText Label(RectTransform rt, Role role, float size, float minSize, Color color,
            TextAlignmentOptions alignment, bool wrap, string placeholder)
        {
            var label = GetOrAdd<VText>(rt.gameObject);
            StyleText(label, role, size, minSize, color, alignment, wrap, placeholder);
            EnsureFontEvent(label, role);
            RemoveStringEvent(label);
            return label;
        }

        private static void StyleText(TMP_Text text, Role role, float size, float minSize, Color color,
            TextAlignmentOptions alignment, bool wrap, string placeholder)
        {
            TMP_FontAsset font = LoadFont(role);
            text.font = font;
            text.fontSharedMaterial = font.material;
            text.fontSize = size;
            text.fontSizeMax = size;
            text.fontSizeMin = minSize > 0f ? minSize : size;
            text.enableAutoSizing = minSize > 0f;
            text.color = color;
            text.alignment = alignment;
            text.enableWordWrapping = wrap;
            text.overflowMode = TextOverflowModes.Overflow;
            text.richText = true;
            text.raycastTarget = false;
            text.fontStyle = FontStyles.Normal;
            text.characterSpacing = 0f;
            text.lineSpacing = 0f;
            text.paragraphSpacing = 0f;
            text.margin = Vector4.zero;
            text.text = placeholder;
        }

        private static TMP_FontAsset LoadFont(Role role)
        {
            string path = role switch
            {
                Role.BodySemiBold => SemiBoldFont,
                Role.BodyBold => BoldFont,
                _ => BodyFont,
            };

            var font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(path);
            if (font == null)
                throw new InvalidOperationException($"No font asset at {path}.");

            return font;
        }

        private static string FontKey(Role role) => "ID_Font_" + role;

        /// <summary>
        /// Gives a label its font-style event for a role, so CJK and Cyrillic languages swap in their
        /// own face. The listener is wired here too: the component does it in OnValidate, which is
        /// not guaranteed to run on a prefab opened in isolation.
        /// </summary>
        private static void EnsureFontEvent(TMP_Text text, Role role)
        {
            var fontEvent = GetOrAdd<LocalizeTMPFontStyleEvent>(text.gameObject);
            var so = new SerializedObject(fontEvent);
            SerializedProperty table = so.FindProperty("m_LocalizedAssetReference.m_TableReference.m_TableCollectionName");
            SerializedProperty keyId = so.FindProperty("m_LocalizedAssetReference.m_TableEntryReference.m_KeyId");
            SerializedProperty key = so.FindProperty("m_LocalizedAssetReference.m_TableEntryReference.m_Key");

            if (table != null && keyId != null && key != null)
            {
                table.stringValue = FontsTable;
                keyId.longValue = 0;
                key.stringValue = FontKey(role);
                so.ApplyModifiedPropertiesWithoutUndo();
            }
            else
            {
                fontEvent.AssetReference.TableReference = FontsTable;
                fontEvent.AssetReference.TableEntryReference = FontKey(role);
            }

            if (fontEvent.OnUpdateAsset.GetPersistentEventCount() == 0)
            {
                UnityEventTools.AddPersistentListener(fontEvent.OnUpdateAsset,
                    new UnityAction<TMPFontStyle>(fontEvent.Apply));
            }
        }

        private static void RemoveStringEvent(Component label)
        {
            var stringEvent = label.GetComponent<LocalizeStringEvent>();
            if (stringEvent != null)
                Object.DestroyImmediate(stringEvent);
        }

        private static void SetRef(SerializedObject so, string path, Object value)
        {
            SerializedProperty p = so.FindProperty(path);
            if (p == null)
                throw new InvalidOperationException($"{so.targetObject.GetType().Name} has no field '{path}'.");

            p.objectReferenceValue = value;
        }

        private static void SetArray(SerializedObject so, string path, IReadOnlyList<Object> values)
        {
            SerializedProperty p = so.FindProperty(path);
            if (p == null)
                throw new InvalidOperationException($"{so.targetObject.GetType().Name} has no field '{path}'.");

            p.arraySize = values.Count;
            for (int i = 0; i < values.Count; i++)
                p.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
        }

        private static void SetFloat(SerializedObject so, string path, float value)
        {
            SerializedProperty p = so.FindProperty(path);
            if (p == null)
                throw new InvalidOperationException($"{so.targetObject.GetType().Name} has no field '{path}'.");

            p.floatValue = value;
        }

        private static void SetInt(SerializedObject so, string path, int value)
        {
            SerializedProperty p = so.FindProperty(path);
            if (p == null)
                throw new InvalidOperationException($"{so.targetObject.GetType().Name} has no field '{path}'.");

            p.intValue = value;
        }

        private static void SetBool(SerializedObject so, string path, bool value)
        {
            SerializedProperty p = so.FindProperty(path);
            if (p == null)
                throw new InvalidOperationException($"{so.targetObject.GetType().Name} has no field '{path}'.");

            p.boolValue = value;
        }
    }
}
