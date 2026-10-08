using System;
using System.IO;
using TMPro;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Settings;
using UnityEditor.AddressableAssets.Settings.GroupSchemas;
using UnityEditor.Events;
using UnityEditor.Localization;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.Localization.Components;
using UnityEngine.UI;
using Vesolovsky.Core.Localization;
using Vesolovsky.Core.Services.Input;
using Vesolovsky.Core.UISystem.Animations;
using Vesolovsky.Core.UISystem.UIComponents;
using Vesolovsky.Game.Views.GameplayHud;
using Zenject;
using Object = UnityEngine.Object;

namespace Vesolovsky.Game.Views.Editor
{
    /// <summary>
    /// Builds the two pieces of UI the letters readout needs, from code, so they can be rebuilt the
    /// same way every time instead of being hand-assembled once and then drifting:
    /// <list type="bullet">
    /// <item><see cref="BuildArchiveView"/> - the shelf of letters, registered as the addressable
    /// "LetterArchiveView".</item>
    /// <item><see cref="BuildHudCounter"/> - the read/total readout on the gameplay HUD, under the
    /// hand's counter, with the hover hint and the press that opens the shelf.</item>
    /// <item><see cref="EnsureLetterIcon"/> - a placeholder envelope for that readout, drawn here
    /// because the project has no letter glyph small enough to use. Only ever written when the file
    /// is missing, so real art dropped in its place survives every rebuild.</item>
    /// </list>
    ///
    /// Every step is idempotent: objects are found by name under a known parent and only created
    /// when missing, and every property is written absolutely, so a second run changes nothing and
    /// never duplicates. Runnable from the menu (Vesolovsky/Build) or in batchmode with
    /// <c>-executeMethod Vesolovsky.Game.Views.Editor.LetterArchiveBuilder.BuildAll</c>.
    ///
    /// The shelf starts life as a copy of the confirmation popup, the same way the save-slots popup
    /// does, and for the same reason: that is where the root's Zenject context, the fade wiring and
    /// the leather button style come from, and all three are things that fail silently when written
    /// by hand. Only the view and installer components are swapped and the content rebuilt. Every
    /// label written from code keeps a font style event (so CJK languages get their own face) and
    /// has no LocalizeStringEvent (which would overwrite what the code writes). It follows the 16:9
    /// policy: the darkening covers the whole screen, everything else sits in an AspectFrame.
    /// </summary>
    public static class LetterArchiveBuilder
    {
        private const string LogPrefix = "[LetterArchiveBuilder]";

        // ---- paths ------------------------------------------------------------------------------

        private const string ConfirmPopupPrefab =
            "Assets/Modules/Shared/Game/Views/ConfirmationPopup/ConfirmationPopupView.prefab";

        public const string ArchivePrefab =
            "Assets/Modules/Unique/Game/Views/LetterArchive/LetterArchiveView.prefab";

        public const string HudPrefab =
            "Assets/Modules/Unique/Game/Views/GameplayHud/GameplayHudView.prefab";

        public const string LetterIconPng =
            "Assets/Modules/Unique/Game/Views/GameplayHud/Art/LetterIcon.png";

        public const string SettingsPrefab =
            "Assets/Modules/Shared/Game/Views/Settings/SettingsView.prefab";

        private const string ArchiveAddress = "LetterArchiveView";
        private const string ViewsGroup = "Views";

        private const string FontsRoot = "Assets/Modules/Shared/Game/CommonUI/Fonts/Montserrat";
        private const string BodyFont = FontsRoot + "/Montserrat-Regular SDF.asset";
        private const string SemiBoldFont = FontsRoot + "/Montserrat-SemiBold SDF.asset";
        private const string BoldFont = FontsRoot + "/Montserrat-Bold SDF.asset";

        private const string PanelSprite = "Assets/Modules/Unique/Game/Views/Upgrades/Art/UpgradesBG.png";
        private const string ButtonSprite = "Assets/Modules/Unique/Game/Views/CardAlbum/Art/Button.png";
        private const string GlowSprite = "Assets/Modules/Unique/Game/Views/CardAlbum/Art/ButtonInnerGlow.png";
        private const string LineSprite = "Assets/Modules/Unique/Game/Views/Pause/Art/LineSeparator.png";

        private const string FontsTable = "FontsTable";
        private const string StringsTable = "StringsLocalizationTable";

        // The Settings row that lets a player move the letters key. Its label is a static one, so
        // it reads from the string table by key - which has to be in the table before this runs.
        private const string LettersRowKey = "ID_SettingsView_LettersOpenClose";
        private const string LettersRowEnglish = "Letters open/close";

        // ---- the shelf's shape ------------------------------------------------------------------

        // One row per letter. Kept here rather than read off the enum because this is a prefab
        // shape, not a runtime count: the view warns at runtime if the two ever disagree, which is
        // the signal to re-run this builder.
        private const int RowCount = 14;

        // The shelf is a grid now, so these are the grid component's own numbers. Written once at
        // build time and then the designer's to drag: a rebuild puts these back, so anything moved in
        // the Inspector that should survive one is worth writing down here too.
        private const int Columns = 2;

        private const float PanelWidth = 1500f;
        private const float PanelHeight = 860f;
        private const float RowWidth = 690f;
        private const float RowHeight = 76f;
        private const float RowGap = 10f;
        private const float ColumnGap = 40f;

        // What the grid leaves clear: the title and the tally above, the Back button below.
        private const float RowsTop = 168f;
        private const float RowsBottom = 100f;
        private const float RowsSide = 40f;

        // ---- palette (taken from the confirmation popup and the album) ---------------------------

        private static readonly Color Gold = new Color(0.7647059f, 0.57254905f, 0.34509805f, 1f);
        private static readonly Color Brown = new Color(0.6f, 0.50980395f, 0.43529412f, 1f);
        private static readonly Color Beige = new Color(0.84705883f, 0.8117647f, 0.7647059f, 1f);

        // The HUD's own ink, straight off the hand counter's text and icon.
        private static readonly Color HudInk = new Color(0.6f, 0.50980395f, 0.43529412f, 1f);

        private enum Role
        {
            Body,
            BodySemiBold,
            BodyBold,
        }

        // =========================================================================================
        // Entry points
        // =========================================================================================

        [MenuItem("Vesolovsky/Build/Letters/Build All")]
        public static void BuildAll()
        {
            EnsureLetterIcon();
            BuildArchiveView();
            BuildHudCounter();
            BuildSettingsRow();
            AssetDatabase.SaveAssets();
            Debug.Log($"{LogPrefix} BUILD ALL OK");
        }

        [MenuItem("Vesolovsky/Build/Letters/Letter Archive View")]
        public static void BuildArchiveView()
        {
            if (!File.Exists(ArchivePrefab))
            {
                string directory = Path.GetDirectoryName(ArchivePrefab);
                if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
                    Directory.CreateDirectory(directory);

                if (!AssetDatabase.CopyAsset(ConfirmPopupPrefab, ArchivePrefab))
                    throw new InvalidOperationException($"Could not copy {ConfirmPopupPrefab} to {ArchivePrefab}.");

                AssetDatabase.ImportAsset(ArchivePrefab, ImportAssetOptions.ForceSynchronousImport);
                Debug.Log($"{LogPrefix} Created {ArchivePrefab} from the confirmation popup.");
            }

            GameObject root = PrefabUtility.LoadPrefabContents(ArchivePrefab);

            try
            {
                BuildArchiveContents(root);
                PrefabUtility.SaveAsPrefabAsset(root, ArchivePrefab, out bool saved);

                if (!saved)
                    throw new InvalidOperationException($"Saving {ArchivePrefab} failed.");
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }

            RegisterAddressable(ArchivePrefab, ArchiveAddress);
            Debug.Log($"{LogPrefix} LetterArchiveView built and registered as '{ArchiveAddress}'.");
        }

        [MenuItem("Vesolovsky/Build/Letters/HUD Letters Counter")]
        public static void BuildHudCounter()
        {
            EnsureLetterIcon();

            GameObject root = PrefabUtility.LoadPrefabContents(HudPrefab);

            try
            {
                BuildHudContents(root);
                PrefabUtility.SaveAsPrefabAsset(root, HudPrefab, out bool saved);

                if (!saved)
                    throw new InvalidOperationException($"Saving {HudPrefab} failed.");
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }

            Debug.Log($"{LogPrefix} GameplayHudView letters counter in place.");
        }

        // =========================================================================================
        // The shelf
        // =========================================================================================

        private static void BuildArchiveContents(GameObject root)
        {
            root.name = "LetterArchiveView";

            // ---- root components: the confirmation popup's view swapped for this one ----
            var oldView = root.GetComponent<ConfirmationPopupView>();
            if (oldView != null)
                Object.DestroyImmediate(oldView);

            var oldInstaller = root.GetComponent<ConfirmationPopupViewInstaller>();
            if (oldInstaller != null)
                Object.DestroyImmediate(oldInstaller);

            var view = GetOrAdd<LetterArchiveView>(root);
            var installer = GetOrAdd<LetterArchiveViewInstaller>(root);

            var context = root.GetComponent<GameObjectContext>();
            if (context == null)
                throw new InvalidOperationException("LetterArchiveView has no GameObjectContext.");

            var contextSo = new SerializedObject(context);
            SerializedProperty installers = contextSo.FindProperty("_monoInstallers");
            installers.arraySize = 1;
            installers.GetArrayElementAtIndex(0).objectReferenceValue = installer;
            contextSo.ApplyModifiedPropertiesWithoutUndo();

            Transform rootT = Need(root.transform, "Root");
            Transform visualT = Need(rootT, "Visual");
            var darkening = (RectTransform)Need(visualT, "Darkening");

            // ---- Visual: starts hidden, fades on unscaled time ----
            var visualGroup = GetOrAdd<CanvasGroup>(visualT.gameObject);
            visualGroup.alpha = 0f;
            visualGroup.interactable = true;
            visualGroup.blocksRaycasts = true;

            var fade = visualT.GetComponent<ViewFadeTween>();
            if (fade != null)
            {
                var fadeSo = new SerializedObject(fade);
                SetFloat(fadeSo, "openSettings.settings.duration", 0.22f);
                SetFloat(fadeSo, "closeSettings.settings.duration", 0.18f);
                SetBool(fadeSo, "openSettings.settings.useUnscaledTime", true);
                SetBool(fadeSo, "closeSettings.settings.useUnscaledTime", true);
                fadeSo.ApplyModifiedPropertiesWithoutUndo();
            }

            // ---- Darkening: full screen, OUTSIDE the frame, and the way out for a mouse ----
            Stretch(darkening, 0f, 0f, 0f, 0f);
            var darkImage = GetOrAdd<Image>(darkening.gameObject);
            darkImage.sprite = null;
            darkImage.color = new Color(0f, 0f, 0f, 0.80784315f);
            darkImage.raycastTarget = true;

            var backdropButton = GetOrAdd<Button>(darkening.gameObject);
            backdropButton.transition = Selectable.Transition.None;
            backdropButton.targetGraphic = darkImage;
            backdropButton.interactable = true;

            // Any click the copied popup had authored on its backdrop points at a component that is
            // no longer here. Cleared rather than left dangling: the view adds its own listener in
            // code, and a call to a destroyed target is an error waiting for a reason to matter.
            var backdropSo = new SerializedObject(backdropButton);
            SerializedProperty calls = backdropSo.FindProperty("m_OnClick.m_PersistentCalls.m_Calls");
            if (calls != null && calls.arraySize > 0)
            {
                calls.arraySize = 0;
                backdropSo.ApplyModifiedPropertiesWithoutUndo();
            }

            // The backdrop must never take the pad's selection: it is a full-screen button whose
            // whole job is to close, and a stick landing on it turns the next press into a dismissal.
            if (darkening.GetComponent<GamepadFocusIgnore>() == null)
                darkening.gameObject.AddComponent<GamepadFocusIgnore>();

            // ---- Frame (AspectFrame) beside the darkening; the copied panel moves into it ----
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

            // Pieces of the confirmation popup worth keeping: its header becomes the title, its
            // Cancel button becomes Back. The rest of its content goes.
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
            panel.sizeDelta = new Vector2(PanelWidth, PanelHeight);
            var panelImage = GetOrAdd<Image>(panel.gameObject);
            panelImage.sprite = LoadSprite(PanelSprite);
            panelImage.type = Image.Type.Sliced;
            panelImage.pixelsPerUnitMultiplier = 1.31f;
            panelImage.color = Color.white;
            panelImage.raycastTarget = true;

            // ---- Title ----
            RectTransform titleRt = FindChild(panel, "Title");
            if (titleRt == null)
                throw new InvalidOperationException("The copied popup has no Header to turn into the title.");

            titleRt.anchorMin = new Vector2(0f, 1f);
            titleRt.anchorMax = new Vector2(1f, 1f);
            titleRt.pivot = new Vector2(0.5f, 1f);
            titleRt.anchoredPosition = new Vector2(0f, -28f);
            titleRt.sizeDelta = new Vector2(-80f, 75f);

            var title = titleRt.GetComponent<VText>();
            if (title == null)
                throw new InvalidOperationException("The copied header has no VText.");

            StyleText(title, Role.Body, 50f, 24f, Brown, TextAlignmentOptions.Center, false, "LETTERS");
            title.fontStyle = FontStyles.UpperCase;
            title.margin = new Vector4(25f, 5f, 25f, 5f);
            EnsureFontEvent(title, Role.Body);
            RemoveStringEvent(title);

            Transform titleLine = titleRt.Find("Line");
            if (titleLine != null)
            {
                var lineImage = titleLine.GetComponent<Image>();
                if (lineImage != null)
                    lineImage.raycastTarget = false;
            }

            // ---- Counter, under the title ----
            RectTransform counterRt = EnsureChild(panel, "Counter");
            counterRt.anchorMin = new Vector2(0f, 1f);
            counterRt.anchorMax = new Vector2(1f, 1f);
            counterRt.pivot = new Vector2(0.5f, 1f);
            counterRt.anchoredPosition = new Vector2(0f, -104f);
            counterRt.sizeDelta = new Vector2(-120f, 48f);
            VText counter = Label(counterRt, Role.BodySemiBold, 32f, 20f, Gold,
                TextAlignmentOptions.Center, false, "Found 0 of 14");

            // ---- Back button (the copied Cancel button) ----
            RectTransform back = FindChild(panel, "BackButton");
            if (back == null)
                throw new InvalidOperationException("The copied popup has no CancelButton to turn into Back.");

            back.anchorMin = back.anchorMax = new Vector2(0.5f, 0f);
            back.pivot = new Vector2(0.5f, 0.5f);
            back.anchoredPosition = new Vector2(0f, 52f);
            back.sizeDelta = new Vector2(250f, 64f);
            back.localScale = Vector3.one;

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
            if (backButton == null)
                throw new InvalidOperationException("The Back button has no VButton.");

            Transform backGlow = back.Find("InnerGlow");
            if (backGlow != null)
            {
                var glowImage = backGlow.GetComponent<Image>();
                if (glowImage != null)
                    glowImage.raycastTarget = false;
            }

            // ---- The shelf itself ----
            //
            // A grid rather than fourteen authored places: how far apart the rows stand, how big each
            // one is and how much air is left round them are all things worth looking at and dragging,
            // and a layout group is where this project keeps that kind of decision.
            RectTransform shelf = EnsureChild(panel, "Rows");
            Stretch(shelf, RowsSide, RowsSide, RowsTop, RowsBottom);

            // The shape is written once, when the grid is first put there, and never again. Where
            // the rows sit and how far apart they stand is the whole reason this is a layout group
            // rather than fourteen authored places - so a rebuild must not walk over values somebody
            // has since dragged. The column count is the exception: the view reads the stick's idea
            // of "beside" off this same component, so that one has to stay the grid's own answer.
            bool fresh = shelf.GetComponent<GridLayoutGroup>() == null;
            var grid = GetOrAdd<GridLayoutGroup>(shelf.gameObject);

            if (fresh)
            {
                grid.cellSize = new Vector2(RowWidth, RowHeight);
                grid.spacing = new Vector2(ColumnGap, RowGap);
                grid.padding = new RectOffset(0, 0, 0, 0);
                grid.startCorner = GridLayoutGroup.Corner.UpperLeft;
                grid.startAxis = GridLayoutGroup.Axis.Horizontal;
                grid.childAlignment = TextAnchor.UpperCenter;
                grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
                grid.constraintCount = Columns;
            }

            var rows = new LetterArchiveRow[RowCount];
            for (int i = 0; i < RowCount; i++)
                rows[i] = BuildRow(shelf, back.gameObject, i);

            // Draw order inside the panel: title, counter, the shelf, Back on top.
            titleRt.SetSiblingIndex(0);
            counterRt.SetSiblingIndex(1);
            shelf.SetSiblingIndex(2);
            back.SetSiblingIndex(3);

            // ---- wire the view ----
            var so = new SerializedObject(view);
            SetRef(so, "root", rootT);
            SetBool(so, "stayHidden", false);
            SetArray(so, "rows", rows);
            SetRef(so, "rowsGrid", grid);
            SetInt(so, "columns", grid.constraintCount > 0 ? grid.constraintCount : Columns);
            SetRef(so, "titleText", title);
            SetRef(so, "counterText", counter);
            SetRef(so, "backButton", backButton);
            SetRef(so, "backdropButton", backdropButton);
            SetString(so, "titleLabel", "Letters");
            SetString(so, "counterFormat", "Found {0} of {1}");
            SetString(so, "unreadLabel", "Not found yet");
            SetString(so, "backLabel", "BACK");
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        /// <summary>
        /// One shelf row: the Back button's leather-and-glow style stretched into a wide row, with
        /// the signature on the left and the letter's title beside it. Cloned from Back the first
        /// time so the button, the hover glow and the press scale arrive already wired to each other.
        ///
        /// It carries no place of its own - the grid on its parent gives it one, and its size is the
        /// grid's cell. The only thing that matters here is the order it sits in among its siblings,
        /// which is the order the shelf lists the letters in.
        /// </summary>
        private static LetterArchiveRow BuildRow(RectTransform shelf, GameObject template, int index)
        {
            string name = $"Row_{index + 1:00}";
            RectTransform row = FindChild(shelf, name);

            if (row == null)
            {
                GameObject clone = Object.Instantiate(template, shelf, false);
                clone.name = name;
                row = (RectTransform)clone.transform;

                Transform copiedLabel = row.Find("Label");
                if (copiedLabel != null)
                    copiedLabel.name = "Signature";
            }

            // Only the order. Everywhere else this lands is the grid's business.
            row.SetSiblingIndex(index);
            row.localScale = Vector3.one;

            var background = GetOrAdd<Image>(row.gameObject);
            background.sprite = LoadSprite(ButtonSprite);
            background.type = Image.Type.Sliced;
            background.pixelsPerUnitMultiplier = 2.6f;
            background.color = Color.white;
            background.raycastTarget = true;

            var button = GetOrAdd<VButton>(row.gameObject);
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
            Image glow = Img(row, "InnerGlow", LoadSprite(GlowSprite), Image.Type.Sliced, 2.6f,
                new Color(Gold.r, Gold.g, Gold.b, 0.6f));
            Stretch(glow.rectTransform, 0f, 0f, 0f, 0f);
            glow.transform.SetSiblingIndex(0);

            var hover = GetOrAdd<ButtonHoverHighlight>(row.gameObject);
            var hoverSo = new SerializedObject(hover);
            SetRef(hoverSo, "button", button);
            SetRef(hoverSo, "highlight", glow);
            hoverSo.ApplyModifiedPropertiesWithoutUndo();

            var scale = GetOrAdd<HoverScaleEffect>(row.gameObject);
            var scaleSo = new SerializedObject(scale);
            SetRef(scaleSo, "scaleTarget", row);
            SetFloat(scaleSo, "highlightScale", 1.03f);
            SetFloat(scaleSo, "pressScale", 0.98f);
            scaleSo.ApplyModifiedPropertiesWithoutUndo();

            // ---- who signed it ----
            RectTransform signatureRt = EnsureChild(row, "Signature");
            signatureRt.anchorMin = new Vector2(0f, 0f);
            signatureRt.anchorMax = new Vector2(0f, 1f);
            signatureRt.pivot = new Vector2(0f, 0.5f);
            signatureRt.anchoredPosition = new Vector2(24f, 0f);
            signatureRt.sizeDelta = new Vector2(220f, -18f);
            signatureRt.SetSiblingIndex(1);
            VText signature = Label(signatureRt, Role.BodyBold, 24f, 15f, Gold,
                TextAlignmentOptions.Left, false, "The Gran Collector");
            signature.overflowMode = TextOverflowModes.Ellipsis;

            // ---- a line between the name and the words ----
            Image divider = Img(row, "Divider", LoadSprite(LineSprite), Image.Type.Sliced, 3f,
                new Color(Brown.r, Brown.g, Brown.b, 0.45f));
            divider.rectTransform.anchorMin = new Vector2(0f, 0.5f);
            divider.rectTransform.anchorMax = new Vector2(0f, 0.5f);
            divider.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            divider.rectTransform.anchoredPosition = new Vector2(256f, 0f);
            divider.rectTransform.sizeDelta = new Vector2(RowHeight - 26f, 8f);
            divider.rectTransform.localRotation = Quaternion.Euler(0f, 0f, 90f);
            divider.transform.SetSiblingIndex(2);

            // ---- what it is called ----
            RectTransform snippetRt = EnsureChild(row, "Snippet");
            snippetRt.anchorMin = new Vector2(0f, 0f);
            snippetRt.anchorMax = new Vector2(1f, 1f);
            snippetRt.pivot = new Vector2(0f, 0.5f);
            snippetRt.offsetMin = new Vector2(276f, 9f);
            snippetRt.offsetMax = new Vector2(-72f, -9f);
            snippetRt.SetSiblingIndex(3);
            VText snippet = Label(snippetRt, Role.BodySemiBold, 22f, 14f,
                new Color(Beige.r, Beige.g, Beige.b, 0.95f), TextAlignmentOptions.Left, false,
                "The Right Page");
            snippet.overflowMode = TextOverflowModes.Ellipsis;

            // ---- the mark on an empty shelf ----
            RectTransform lockedRt = EnsureChild(row, "LockedMark");
            lockedRt.anchorMin = new Vector2(1f, 0.5f);
            lockedRt.anchorMax = new Vector2(1f, 0.5f);
            lockedRt.pivot = new Vector2(1f, 0.5f);
            lockedRt.anchoredPosition = new Vector2(-22f, 0f);
            lockedRt.sizeDelta = new Vector2(44f, 44f);
            lockedRt.SetSiblingIndex(4);
            VText locked = Label(lockedRt, Role.BodyBold, 30f, 30f,
                new Color(Brown.r, Brown.g, Brown.b, 0.75f), TextAlignmentOptions.Center, false, "?");

            var rowComponent = GetOrAdd<LetterArchiveRow>(row.gameObject);
            var rowSo = new SerializedObject(rowComponent);
            SetRef(rowSo, "button", button);
            SetRef(rowSo, "signatureLabel", signature);
            SetRef(rowSo, "titleLabel", snippet);
            SetRef(rowSo, "lockedMark", locked.gameObject);
            SetRef(rowSo, "group", GetOrAdd<CanvasGroup>(row.gameObject));
            SetFloat(rowSo, "readAlpha", 1f);
            SetFloat(rowSo, "unreadAlpha", 0.45f);
            rowSo.ApplyModifiedPropertiesWithoutUndo();

            return rowComponent;
        }

        // =========================================================================================
        // The HUD readout
        // =========================================================================================

        private static void BuildHudContents(GameObject root)
        {
            Transform rootT = Need(root.transform, "Root");
            Transform visualT = Need(rootT, "Visual");
            var hand = (RectTransform)Need(visualT, "HandCardsAmountPanel");

            RectTransform panel = FindChild(visualT, "LettersAmountPanel");
            if (panel == null)
            {
                // Cloned from the hand's counter so the readout arrives with its font, its colour
                // and its tilted icon already matching the one it sits under.
                GameObject clone = Object.Instantiate(hand.gameObject, visualT, false);
                clone.name = "LettersAmountPanel";
                panel = (RectTransform)clone.transform;

                var copiedCounter = clone.GetComponent<HudHandCounter>();
                if (copiedCounter != null)
                    Object.DestroyImmediate(copiedCounter);

                Transform copiedText = panel.Find("HandCardsAmountText");
                if (copiedText != null)
                    copiedText.name = "LettersAmountText";

                Transform copiedIcon = panel.Find("CardsIcon");
                if (copiedIcon != null)
                    copiedIcon.name = "LettersIcon";

                Debug.Log($"{LogPrefix} Added LettersAmountPanel to the HUD, from the hand counter.");
            }

            // Directly under the hand's counter: same anchor, same size, one row down with a ten
            // pixel gap. Outside both of the HUD's layout groups, deliberately - the scene instance
            // overrides every rect inside those, and nothing here should join that list.
            panel.SetSiblingIndex(hand.GetSiblingIndex() + 1);
            panel.anchorMin = panel.anchorMax = panel.pivot = new Vector2(1f, 1f);
            panel.sizeDelta = hand.sizeDelta;
            panel.anchoredPosition = new Vector2(
                hand.anchoredPosition.x, hand.anchoredPosition.y - hand.sizeDelta.y - 10f);
            panel.localScale = Vector3.one;

            // ---- Content: what the pulse swells. The hint's mask is left out of it on purpose ----
            RectTransform content = EnsureChild(panel, "Content");
            Stretch(content, 0f, 0f, 0f, 0f);
            content.SetSiblingIndex(0);

            RectTransform text = FindChild(content, "LettersAmountText")
                                 ?? (RectTransform)Need(panel, "LettersAmountText");
            text.SetParent(content, false);
            text.anchorMin = new Vector2(1f, 0f);
            text.anchorMax = new Vector2(1f, 1f);
            text.pivot = new Vector2(1f, 0.5f);
            text.anchoredPosition = Vector2.zero;
            text.sizeDelta = new Vector2(112.8811f, 0f);

            var amount = text.GetComponent<VText>();
            if (amount == null)
                throw new InvalidOperationException("The letters readout has no VText.");

            amount.text = "0/14";
            amount.raycastTarget = false;

            // Overflow rather than the hand counter's Truncate: this number is two digits either
            // side of the slash in every language, and a truncated readout is worse than a wide one.
            amount.overflowMode = TextOverflowModes.Overflow;
            EnsureFontEvent(amount, Role.Body);
            RemoveStringEvent(amount);

            RectTransform iconRt = FindChild(content, "LettersIcon")
                                   ?? (RectTransform)Need(panel, "LettersIcon");
            iconRt.SetParent(content, false);
            var icon = iconRt.GetComponent<Image>();
            if (icon == null)
                throw new InvalidOperationException("The letters readout has no icon Image.");

            icon.sprite = LoadSprite(LetterIconPng);
            icon.color = HudInk;

            // The only raycast target in the whole readout, exactly as on the album button: the
            // cursor over a HUD graphic takes the world aim away with it, and a two-hundred pixel
            // wide dead patch over the floor of a game about picking cards off the floor is a
            // complaint waiting to happen. Ninety pixels of envelope is the price.
            icon.raycastTarget = true;

            // ---- the hover hint, sliding out to the left because the readout is top-right ----
            RectTransform mask = EnsureChild(panel, "LabelMask");
            mask.anchorMin = new Vector2(0f, 0.5f);
            mask.anchorMax = new Vector2(0f, 0.5f);
            mask.pivot = new Vector2(1f, 0.5f);
            mask.anchoredPosition = new Vector2(-6f, -12f);
            mask.sizeDelta = new Vector2(420f, 55f);
            mask.SetSiblingIndex(1);

            var maskImage = GetOrAdd<Image>(mask.gameObject);
            maskImage.sprite = null;
            maskImage.color = new Color(1f, 1f, 1f, 0f);
            maskImage.raycastTarget = false;
            GetOrAdd<RectMask2D>(mask.gameObject);

            RectTransform slider = EnsureChild(mask, "LabelText");
            slider.anchorMin = Vector2.zero;
            slider.anchorMax = Vector2.one;
            slider.pivot = new Vector2(0.5f, 0.5f);

            // Parked to the right of the mask, which is where the icon is - so it slides out
            // leftwards into the screen and is clipped away when it is not wanted. The authored
            // offsets ARE the hidden pose: HudSlideLabel captures them on Awake and slides both
            // edges home to zero to show the hint.
            slider.offsetMin = new Vector2(470f, 0f);
            slider.offsetMax = new Vector2(470f, 0f);

            VText hint = Label(slider, Role.Body, 29.26f, 18f, HudInk, TextAlignmentOptions.Right,
                false, "Letters [L]");
            hint.margin = new Vector4(0f, 0f, 10f, 0f);

            var slideLabel = GetOrAdd<HudSlideLabel>(mask.gameObject);
            var slideSo = new SerializedObject(slideLabel);
            SetRef(slideSo, "slider", slider);
            SetRef(slideSo, "text", hint);
            SetFloat(slideSo, "showDuration", 0.25f);
            SetFloat(slideSo, "hideDuration", 0.2f);
            slideSo.ApplyModifiedPropertiesWithoutUndo();

            // ---- the press ----
            var button = GetOrAdd<VButton>(panel.gameObject);
            button.transition = Selectable.Transition.ColorTint;
            button.targetGraphic = icon;
            ColorBlock colors = button.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(0.9607843f, 0.9607843f, 0.9607843f, 1f);
            colors.pressedColor = new Color(0.78431374f, 0.78431374f, 0.78431374f, 1f);
            colors.selectedColor = new Color(0.9607843f, 0.9607843f, 0.9607843f, 1f);
            colors.disabledColor = new Color(0.78431374f, 0.78431374f, 0.78431374f, 0.5019608f);
            colors.colorMultiplier = 1f;
            colors.fadeDuration = 0.1f;
            button.colors = colors;
            button.interactable = true;

            var hudButtonSo = new SerializedObject(button);
            SetBool(hudButtonSo, "antiSmasherEnabled", false);
            SetInt(hudButtonSo, "clickBlockTimeMS", 500);
            hudButtonSo.ApplyModifiedPropertiesWithoutUndo();

            // ---- the readout component ----
            var counter = GetOrAdd<HudLetterCounter>(panel.gameObject);
            var counterSo = new SerializedObject(counter);
            SetRef(counterSo, "text", amount);
            SetRef(counterSo, "target", content);
            SetRef(counterSo, "button", button);
            SetRef(counterSo, "label", slideLabel);
            SetRef(counterSo, "icon", icon);
            SetString(counterSo, "labelFormat", "Letters {0}");
            counterSo.ApplyModifiedPropertiesWithoutUndo();

            // ---- hand it to the view ----
            var view = root.GetComponent<GameplayHudView>();
            if (view == null)
                throw new InvalidOperationException("The HUD prefab has no GameplayHudView.");

            var viewSo = new SerializedObject(view);
            SetRef(viewSo, "letterCounter", counter);
            viewSo.ApplyModifiedPropertiesWithoutUndo();
        }

        // =========================================================================================
        // The Settings row
        // =========================================================================================

        /// <summary>
        /// Gives the letters key its row in Settings, under the Input tab.
        ///
        /// It needs one: the key is in <c>GameInputActions.RebindableActionNames</c>, and
        /// <see cref="SettingsView"/> binds its rows by walking the authored array rather than that
        /// list - so an action on the list with no row is live and re-bindable in code while being
        /// invisible and unreachable in the screen, with nothing in the log to say so. A player who
        /// wants the letters key somewhere else, or who simply wants to look up what opens the
        /// shelf, has to find it here.
        ///
        /// Cloned from the Upgrades row because it is the same kind of control - a screen the key
        /// opens and closes - so it arrives with the right width, the right buttons and the right
        /// font event. The rows sit in a vertical layout group, so the clone places itself.
        /// </summary>
        [MenuItem("Vesolovsky/Build/Letters/Settings Row")]
        public static void BuildSettingsRow()
        {
            GameObject root = PrefabUtility.LoadPrefabContents(SettingsPrefab);

            try
            {
                if (BuildSettingsRowContents(root))
                {
                    PrefabUtility.SaveAsPrefabAsset(root, SettingsPrefab, out bool saved);

                    if (!saved)
                        throw new InvalidOperationException($"Saving {SettingsPrefab} failed.");

                    Debug.Log($"{LogPrefix} Added the letters row to the Settings Input tab.");
                }
                else
                {
                    Debug.Log($"{LogPrefix} The Settings Input tab already has the letters row.");
                }
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        private static bool BuildSettingsRowContents(GameObject root)
        {
            var view = root.GetComponent<SettingsView>();
            if (view == null)
                throw new InvalidOperationException("The Settings prefab has no SettingsView.");

            var viewSo = new SerializedObject(view);
            SerializedProperty entries = Property(viewSo, "keyBindEntries");

            int templateIndex = -1;
            for (int i = 0; i < entries.arraySize; i++)
            {
                var entry = entries.GetArrayElementAtIndex(i).objectReferenceValue as KeyBindEntry;
                if (entry == null)
                    continue;

                if (entry.ActionName == GameInputActions.ToggleLetters)
                    return false;

                if (entry.ActionName == GameInputActions.ToggleUpgrades)
                    templateIndex = i;
            }

            if (templateIndex < 0)
                throw new InvalidOperationException(
                    "The Settings Input tab has no Upgrades row to copy the letters row from.");

            var template = (KeyBindEntry)entries.GetArrayElementAtIndex(templateIndex).objectReferenceValue;

            // Resolved before anything is built, so a missing translation stops this with a sentence
            // the reader can act on rather than leaving a row that silently shows its key name.
            long keyId = StringTableKeyId(LettersRowKey);

            GameObject clone = Object.Instantiate(template.gameObject, template.transform.parent, false);
            clone.name = "KeyBind_Letters";
            clone.transform.SetSiblingIndex(template.transform.GetSiblingIndex() + 1);

            var row = clone.GetComponent<KeyBindEntry>();
            if (row == null)
                throw new InvalidOperationException("The cloned Settings row has no KeyBindEntry.");

            var rowSo = new SerializedObject(row);
            SetString(rowSo, "actionName", GameInputActions.ToggleLetters);
            SetBool(rowSo, "infoOnly", false);
            rowSo.ApplyModifiedPropertiesWithoutUndo();

            var label = Property(rowSo, "actionLabel").objectReferenceValue as TMP_Text;
            if (label == null)
                throw new InvalidOperationException("The cloned Settings row has no action label.");

            label.text = LettersRowEnglish;

            // The label is a static one: the string event rewrites it on every language change, so
            // the English above is only what the editor shows. Pointed at the key by id, which is
            // how every other row in this screen carries its own.
            var stringEvent = label.GetComponent<LocalizeStringEvent>();
            if (stringEvent == null)
                throw new InvalidOperationException("The cloned Settings row's label has no LocalizeStringEvent.");

            var stringSo = new SerializedObject(stringEvent);
            SetString(stringSo, "m_StringReference.m_TableEntryReference.m_Key", string.Empty);
            Property(stringSo, "m_StringReference.m_TableEntryReference.m_KeyId").longValue = keyId;
            stringSo.ApplyModifiedPropertiesWithoutUndo();

            entries.InsertArrayElementAtIndex(templateIndex + 1);
            entries.GetArrayElementAtIndex(templateIndex + 1).objectReferenceValue = row;
            viewSo.ApplyModifiedPropertiesWithoutUndo();

            return true;
        }

        /// <summary>
        /// The string table's own id for a key. Thrown on rather than guessed at: the row carries
        /// the id, not the name, so a key the table has not seen yet would leave a row pointing at
        /// nothing in all thirteen languages.
        /// </summary>
        private static long StringTableKeyId(string key)
        {
            var collection = LocalizationEditorSettings.GetStringTableCollection(StringsTable);
            if (collection == null)
                throw new InvalidOperationException($"No string table collection named '{StringsTable}'.");

            var entry = collection.SharedData.GetEntry(key);
            if (entry == null)
            {
                throw new InvalidOperationException(
                    $"The string table has no '{key}' yet. Add it to Docs/LocalizationTranslations.csv " +
                    "and run Tools/Localization/10a - Import New Keys Only first, then re-run this.");
            }

            return entry.Id;
        }

        // =========================================================================================
        // The placeholder envelope
        // =========================================================================================

        /// <summary>
        /// Draws a plain envelope - a rounded outline with the flap folded into it - and imports it
        /// with the hand counter icon's settings, so the two sit together without anyone having to
        /// match them up.
        ///
        /// Written only when the file is missing. It is a placeholder standing in for art, and a
        /// rebuild must never paint over the real thing once that arrives.
        /// </summary>
        [MenuItem("Vesolovsky/Build/Letters/Letter Icon")]
        public static void EnsureLetterIcon()
        {
            if (File.Exists(LetterIconPng))
            {
                ApplyIconImportSettings();
                return;
            }

            string directory = Path.GetDirectoryName(LetterIconPng);
            if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
                Directory.CreateDirectory(directory);

            File.WriteAllBytes(LetterIconPng, DrawEnvelope(180));
            AssetDatabase.ImportAsset(LetterIconPng, ImportAssetOptions.ForceSynchronousImport);
            ApplyIconImportSettings();

            Debug.Log($"{LogPrefix} Drew a placeholder envelope at {LetterIconPng}. " +
                      "Replace the file with real art when there is some - it will not be overwritten.");
        }

        private static byte[] DrawEnvelope(int size)
        {
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false, false);
            var pixels = new Color32[size * size];

            // The body, in the middle of the square with a margin, in a 3:2 sort of shape - the one
            // every envelope glyph is. Measured in pixels of the finished image.
            float margin = size * 0.1f;
            float left = margin;
            float right = size - margin;
            float height = (right - left) * 0.68f;
            float bottom = (size - height) * 0.5f;
            float top = bottom + height;
            float stroke = size * 0.055f;
            float corner = size * 0.05f;

            // Supersampled, because the whole icon is strokes a couple of pixels wide and aliasing
            // on those is the difference between an envelope and a smudge.
            const int Samples = 3;
            float step = 1f / (Samples + 1);

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float covered = 0f;

                    for (int sy = 1; sy <= Samples; sy++)
                    {
                        for (int sx = 1; sx <= Samples; sx++)
                        {
                            float px = x + sx * step;
                            float py = y + sy * step;

                            if (Inside(px, py, left, right, bottom, top, stroke, corner))
                                covered++;
                        }
                    }

                    byte alpha = (byte)Mathf.RoundToInt(255f * covered / (Samples * Samples));
                    pixels[y * size + x] = new Color32(255, 255, 255, alpha);
                }
            }

            texture.SetPixels32(pixels);
            texture.Apply(false, false);

            byte[] png = texture.EncodeToPNG();
            Object.DestroyImmediate(texture);

            return png;
        }

        /// <summary>
        /// Whether a point lands on the envelope: on the rounded outline, or on one of the two
        /// folds of the flap that run from the top corners down to the middle of the top edge.
        /// </summary>
        private static bool Inside(float x, float y, float left, float right, float bottom,
            float top, float stroke, float corner)
        {
            float half = stroke * 0.5f;

            // The outline, as the shell of a rounded rectangle: inside the outer one and outside
            // the inner one.
            float outer = RoundedRectDistance(x, y, left, right, bottom, top, corner);
            float inner = RoundedRectDistance(x, y, left + stroke, right - stroke,
                bottom + stroke, top - stroke, Mathf.Max(0f, corner - stroke));

            if (outer <= 0f && inner >= 0f)
                return true;

            // Nothing outside the body can be part of the flap.
            if (outer > 0f)
                return false;

            float middleX = (left + right) * 0.5f;
            float foldBottom = top - (top - bottom) * 0.52f;

            return SegmentDistance(x, y, left + stroke, top - stroke, middleX, foldBottom) <= half
                   || SegmentDistance(x, y, right - stroke, top - stroke, middleX, foldBottom) <= half;
        }

        /// <summary>Signed distance to a rounded rectangle: negative inside, positive outside.</summary>
        private static float RoundedRectDistance(float x, float y, float left, float right,
            float bottom, float top, float corner)
        {
            float halfWidth = (right - left) * 0.5f;
            float halfHeight = (top - bottom) * 0.5f;
            float radius = Mathf.Min(corner, Mathf.Min(halfWidth, halfHeight));

            float dx = Mathf.Abs(x - (left + right) * 0.5f) - (halfWidth - radius);
            float dy = Mathf.Abs(y - (bottom + top) * 0.5f) - (halfHeight - radius);

            float outside = Mathf.Sqrt(Mathf.Max(dx, 0f) * Mathf.Max(dx, 0f)
                                       + Mathf.Max(dy, 0f) * Mathf.Max(dy, 0f));

            return outside + Mathf.Min(Mathf.Max(dx, dy), 0f) - radius;
        }

        private static float SegmentDistance(float x, float y, float ax, float ay, float bx, float by)
        {
            float vx = bx - ax;
            float vy = by - ay;
            float lengthSquared = vx * vx + vy * vy;

            if (lengthSquared <= Mathf.Epsilon)
                return Mathf.Sqrt((x - ax) * (x - ax) + (y - ay) * (y - ay));

            float t = Mathf.Clamp01(((x - ax) * vx + (y - ay) * vy) / lengthSquared);
            float px = ax + t * vx;
            float py = ay + t * vy;

            return Mathf.Sqrt((x - px) * (x - px) + (y - py) * (y - py));
        }

        /// <summary>The hand counter icon's import settings, so the two icons draw identically.</summary>
        private static void ApplyIconImportSettings()
        {
            var importer = AssetImporter.GetAtPath(LetterIconPng) as TextureImporter;
            if (importer == null)
                return;

            bool correct = importer.textureType == TextureImporterType.Sprite
                           && importer.spriteImportMode == SpriteImportMode.Single
                           && Mathf.Approximately(importer.spritePixelsPerUnit, 100f)
                           && importer.alphaIsTransparency
                           && importer.sRGBTexture
                           && importer.mipmapEnabled
                           && importer.maxTextureSize == 2048
                           && importer.filterMode == FilterMode.Bilinear
                           && importer.textureCompression == TextureImporterCompression.Compressed;

            // Re-imported only when something is actually off, so a rebuild on an untouched project
            // does not churn the asset.
            if (correct)
                return;

            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.spritePixelsPerUnit = 100f;
            importer.alphaIsTransparency = true;
            importer.sRGBTexture = true;
            importer.mipmapEnabled = true;
            importer.maxTextureSize = 2048;
            importer.filterMode = FilterMode.Bilinear;
            importer.textureCompression = TextureImporterCompression.Compressed;
            importer.SaveAndReimport();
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
        // Helpers (the save-slots builder's, so the two read the same)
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
            Property(so, path).objectReferenceValue = value;
        }

        private static void SetArray(SerializedObject so, string path, Object[] values)
        {
            SerializedProperty p = Property(so, path);
            p.arraySize = values.Length;

            for (int i = 0; i < values.Length; i++)
                p.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
        }

        private static void SetFloat(SerializedObject so, string path, float value) =>
            Property(so, path).floatValue = value;

        private static void SetInt(SerializedObject so, string path, int value) =>
            Property(so, path).intValue = value;

        private static void SetBool(SerializedObject so, string path, bool value) =>
            Property(so, path).boolValue = value;

        private static void SetString(SerializedObject so, string path, string value) =>
            Property(so, path).stringValue = value;

        private static SerializedProperty Property(SerializedObject so, string path)
        {
            SerializedProperty p = so.FindProperty(path);
            if (p == null)
                throw new InvalidOperationException($"{so.targetObject.GetType().Name} has no field '{path}'.");

            return p;
        }
    }
}
