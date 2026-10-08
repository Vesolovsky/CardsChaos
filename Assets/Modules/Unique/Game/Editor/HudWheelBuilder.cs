using System;
using TMPro;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.Localization;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.Localization.Components;
using UnityEngine.UI;
using Vesolovsky.Core.Localization;
using Vesolovsky.Core.Services.Input;
using Vesolovsky.Core.UISystem.UIComponents;
using Vesolovsky.Game.Services.Hud;
using Vesolovsky.Game.Views.GameplayHud;
using Object = UnityEngine.Object;

namespace Vesolovsky.Game.Views.Editor
{
    /// <summary>
    /// Builds the wheel of everything on the HUD, and the Settings rows that go with it:
    /// <list type="bullet">
    /// <item><see cref="BuildWheel"/> - the ring itself, authored into
    /// <c>GameplayHudView.prefab</c> as a sibling of the HUD's own Visual. Nine slots, placed by
    /// angle, never cloned at runtime.</item>
    /// <item><see cref="BuildSettingsRows"/> - the Input tab's rows for the wheel and for the letters
    /// shelf, the Gamepad tab's row for the wheel, and the Gamepad tab's Levitate row turned into one
    /// that says where Levitate went.</item>
    /// </list>
    ///
    /// Every step is idempotent: objects are found by name under a known parent and only created when
    /// missing, and every property is written absolutely, so a second run changes nothing and never
    /// duplicates. Runnable from the menu or in batchmode with
    /// <c>-executeMethod Vesolovsky.Game.Views.Editor.HudWheelBuilder.BuildAll</c>.
    ///
    /// WHY THE RING IS IN THE HUD PREFAB rather than a view of its own: a wheel is a flick, and a
    /// wheel that waits on an Addressables load before it appears is a wheel the player is already
    /// pushing the stick at. The HUD is authored into the gameplay scene and exists from the first
    /// frame of the room. That also means no ViewName entry, no factory case, no Addressables entry
    /// and no second Zenject context - four places this cannot go silently wrong.
    ///
    /// WHY IT IS A SIBLING OF <c>Visual</c> AND NOT A CHILD: Visual's CanvasGroup alpha belongs to the
    /// HUD's own fade animation. A wheel underneath it would be multiplied by that alpha and could
    /// never be brighter than the HUD it is supposed to dim.
    ///
    /// The Settings rows must be built AFTER <c>Tools/Localization/10a - Import New Keys Only</c> has
    /// run, because a row carries its label's string-table id rather than its key, and this resolves
    /// that id up front so a missing translation stops the build with a sentence instead of leaving a
    /// row that silently reads nothing.
    /// </summary>
    public static class HudWheelBuilder
    {
        private const string LogPrefix = "[HudWheelBuilder]";

        // ---- paths ------------------------------------------------------------------------------

        public const string HudPrefab =
            "Assets/Modules/Unique/Game/Views/GameplayHud/GameplayHudView.prefab";

        public const string SettingsPrefab =
            "Assets/Modules/Shared/Game/Views/Settings/SettingsView.prefab";

        private const string FontsRoot = "Assets/Modules/Shared/Game/CommonUI/Fonts/Montserrat";
        private const string BodyFont = FontsRoot + "/Montserrat-Regular SDF.asset";
        private const string SemiBoldFont = FontsRoot + "/Montserrat-SemiBold SDF.asset";
        private const string BoldFont = FontsRoot + "/Montserrat-Bold SDF.asset";

        // One slot of the ring, authored rather than built. Everything about how a slot looks lives
        // there; this file only decides how many there are and where they go.
        private const string SectorPrefab = "Assets/Modules/Shared/Game/CommonUI/Sector_Prefab.prefab";

        private const string HudArt = "Assets/Modules/Unique/Game/Views/GameplayHud/Art/";
        private const string LetterIconSprite = HudArt + "LetterIcon.png";
        private const string AlbumIconSprite = HudArt + "AlbumIcon.png";
        private const string UpgradesIconSprite = HudArt + "UpgradesIcon.png";
        private const string PileIconSprite = HudArt + "PileIcon.png";
        private const string HandIconSprite = HudArt + "CardHandIcon.png";

        private const string FontsTable = "FontsTable";
        private const string StringsTable = "StringsLocalizationTable";

        // ---- the rows this adds to Settings ------------------------------------------------------

        private const string WheelRowKey = "ID_SettingsView_WheelMenuOpenClose";
        private const string WheelRowEnglish = "Wheel menu open/close";
        private const string LettersRowKey = "ID_SettingsView_LettersOpenClose";
        private const string LettersRowEnglish = "Letters open/close";

        // Shown raw by the Settings screen through LocalizedText.Get, so this must match the CSV's
        // English column byte for byte - no trailing space.
        private const string LevitateInfoText = "In the wheel menu";

        // The start-of-game line that teaches the wheel's button. {0} is filled with that button's
        // glyph from the hint's own ActionName, so it reads R on a keyboard and Y on a pad with no
        // second string to write.
        private const string WheelHintText = "Press <b>{0}</b> to open the wheel menu";

        // The same settle the camera line uses. Only the session's first nudge waits one out, and
        // which hint that is depends on the player: behind the camera line this is ignored, and for
        // someone with mouse look on - who never sees the camera line - this is the one that lets
        // the scene settle. It is not a way to order the two; the queue plays them in turn by
        // itself, and a delay here is added to that wait rather than replacing it.
        private const float WheelHintStartDelay = 2f;
        private const float WheelHintHoldDuration = 4f;

        // ---- the ring's geometry ----------------------------------------------------------------

        // How many slots the ring can ever hold. The wheel shows only as many as the player owns, so
        // this is the number of sectors to author, not the number that will be on screen.
        private const int SlotCount = HudWheel.MaxSlots;

        // Only ever used when the presenter is first put on the wheel. After that these are the
        // designer's, dragged in the Inspector, and a rebuild leaves them exactly as it found them.
        private const float Radius = 250f;
        private const float SlotSize = 148f;

        // The circle in the middle that the pointer lands in to choose nothing. Built once, at the
        // size below, and then the designer's to resize - the wheel reads the zone off whatever size
        // it actually has, so what is drawn and what is tested are the same circle.
        private const float CancelZoneSize = 190f;
        private const float HubSize = 560f;

        // ---- palette (the HUD's own ink, and the album's gold) -----------------------------------

        private static readonly Color Gold = new Color(0.7647059f, 0.57254905f, 0.34509805f, 1f);
        private static readonly Color Beige = new Color(0.84705883f, 0.8117647f, 0.7647059f, 1f);

        private enum Role
        {
            Body,
            BodySemiBold,
            BodyBold,
        }

        // =========================================================================================
        // Entry points
        // =========================================================================================

        [MenuItem("Vesolovsky/Build/Hud Wheel/Build All")]
        public static void BuildAll()
        {
            BuildWheel();
            BuildWheelHint();
            BuildSettingsRows();
            AssetDatabase.SaveAssets();
            Debug.Log($"{LogPrefix} BUILD ALL OK");
        }

        [MenuItem("Vesolovsky/Build/Hud Wheel/Wheel")]
        public static void BuildWheel()
        {
            GameObject root = PrefabUtility.LoadPrefabContents(HudPrefab);

            try
            {
                BuildWheelContents(root);
                PrefabUtility.SaveAsPrefabAsset(root, HudPrefab, out bool saved);

                if (!saved)
                    throw new InvalidOperationException($"Saving {HudPrefab} failed.");
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }

            Debug.Log($"{LogPrefix} The wheel is in {HudPrefab}.");
        }

        [MenuItem("Vesolovsky/Build/Hud Wheel/Settings Rows")]
        public static void BuildSettingsRows()
        {
            GameObject root = PrefabUtility.LoadPrefabContents(SettingsPrefab);

            try
            {
                if (!BuildSettingsRowsContents(root))
                {
                    Debug.Log($"{LogPrefix} Settings already has every row the wheel needs.");
                    return;
                }

                PrefabUtility.SaveAsPrefabAsset(root, SettingsPrefab, out bool saved);

                if (!saved)
                    throw new InvalidOperationException($"Saving {SettingsPrefab} failed.");
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }

            Debug.Log($"{LogPrefix} Settings rows in place.");
        }

        // =========================================================================================
        // The ring
        // =========================================================================================

        private static void BuildWheelContents(GameObject hudRoot)
        {
            Transform rootT = Need(hudRoot.transform, "Root");
            var visual = (RectTransform)Need(rootT, "Visual");

            RectTransform wheel = EnsureChild(rootT, "Wheel");
            Stretch(wheel, 0f, 0f, 0f, 0f);

            // After Visual, never inside it: the wheel dims the HUD, so it draws over it, and
            // Visual's own CanvasGroup alpha is owned by the HUD's fade animation.
            wheel.SetSiblingIndex(visual.GetSiblingIndex() + 1);

            var group = GetOrAdd<CanvasGroup>(wheel.gameObject);

            // Authored visible, hidden at run time by the presenter's own Awake. The other way round
            // would leave the ring invisible in the prefab, and the radius and the slot size are
            // exactly the two things meant to be judged there with it in front of you.
            group.alpha = 1f;
            group.interactable = false;
            group.blocksRaycasts = false;

            // ---- the darkening, which is also what stops a click reaching the HUD behind ----
            Image scrim = Img(wheel, "Scrim", null, Image.Type.Simple, 1f, new Color(0f, 0f, 0f, 0.65f));
            Stretch(scrim.rectTransform, 0f, 0f, 0f, 0f);
            scrim.raycastTarget = true;
            scrim.transform.SetSiblingIndex(0);

            // ---- the hub ----
            RectTransform hub = EnsureChild(wheel, "Hub");
            Centre(hub, new Vector2(HubSize, HubSize));
            hub.SetSiblingIndex(1);

            // No wedge at the hub: the selected slot says so itself, with a border round its own
            // edge, which is the thing the eye is already on.
            RectTransform staleArc = FindChild(hub, "SelectionArc");
            if (staleArc != null)
                Object.DestroyImmediate(staleArc.gameObject);

            // The middle of the ring, drawn. Its size is the cancel zone the wheel tests against, so
            // the player can see where "nothing" is instead of having to find it. Made from the same
            // sector prefab, so it carries the ring's own look without a second thing to style - and
            // stripped of the component that would make it behave like a slot.
            RectTransform cancelZone = FindChild(hub, "CancelZone");
            if (cancelZone == null)
            {
                var asset = AssetDatabase.LoadAssetAtPath<GameObject>(SectorPrefab);
                if (asset == null)
                    throw new InvalidOperationException($"No sector prefab at {SectorPrefab}.");

                var instance = (GameObject)PrefabUtility.InstantiatePrefab(asset, hub);
                instance.name = "CancelZone";
                cancelZone = (RectTransform)instance.transform;
                Centre(cancelZone, new Vector2(CancelZoneSize, CancelZoneSize));

                // It is a place, not a choice: nothing selects it, so it carries no sector logic and
                // none of the words a slot would say.
                var sectorBehaviour = instance.GetComponent<HudWheelSector>();
                if (sectorBehaviour != null)
                    Object.DestroyImmediate(sectorBehaviour);

                foreach (string child in new[] { "Outline", "Ring", "Icon", "Label", "Countdown" })
                {
                    RectTransform unwanted = FindChild(cancelZone, child);
                    if (unwanted != null)
                        Object.DestroyImmediate(unwanted.gameObject);
                }

                Debug.Log($"{LogPrefix} Added the wheel's cancel circle. Resize it to taste - the " +
                          "wheel reads the zone off whatever size it has.");
            }

            cancelZone.SetSiblingIndex(0);

            RectTransform nameRt = EnsureChild(hub, "Name");
            Centre(nameRt, new Vector2(300f, 48f));
            nameRt.anchoredPosition = new Vector2(0f, 20f);
            VText hubName = Label(nameRt, Role.BodyBold, 30f, 18f, Gold,
                TextAlignmentOptions.Center, false, "Levitate");

            RectTransform detailRt = EnsureChild(hub, "Detail");
            Centre(detailRt, new Vector2(340f, 42f));
            detailRt.anchoredPosition = new Vector2(0f, -22f);
            VText hubDetail = Label(detailRt, Role.Body, 24f, 15f,
                new Color(Beige.r, Beige.g, Beige.b, 0.9f), TextAlignmentOptions.Center, false, "");

            // ---- the nine slots ----
            RectTransform sectorsRoot = EnsureChild(wheel, "Sectors");
            Centre(sectorsRoot, new Vector2(HubSize + SlotSize, HubSize + SlotSize));
            sectorsRoot.SetSiblingIndex(2);

            var sectors = new HudWheelSector[SlotCount];
            for (int i = 0; i < SlotCount; i++)
                sectors[i] = BuildSector(sectorsRoot, i);

            // ---- the presenter ----
            //
            // The references are rewritten on every run, because they name objects this builder makes
            // and must follow them. The three numbers are not: how big the ring is, how big a slot is
            // and how many to preview are things to look at and drag, and a rebuild that reset them
            // would undo exactly the work this builder exists to make possible. They are written only
            // when the component is first put there.
            bool freshPresenter = wheel.GetComponent<HudWheelPresenter>() == null;
            var presenter = GetOrAdd<HudWheelPresenter>(wheel.gameObject);
            var so = new SerializedObject(presenter);
            SetRef(so, "group", group);
            SetRef(so, "scrim", scrim);
            SetArray(so, "sectors", sectors);
            SetRef(so, "cancelZone", cancelZone);

            if (freshPresenter)
            {
                SetFloat(so, "radius", Radius);
                SetVector2(so, "sectorSize", new Vector2(SlotSize, SlotSize));
                SetInt(so, "previewCount", SlotCount);
            }

            SetRef(so, "hubName", hubName);
            SetRef(so, "hubDetail", hubDetail);
            SetRef(so, "lettersIcon", LoadSprite(LetterIconSprite));
            SetRef(so, "albumIcon", LoadSprite(AlbumIconSprite));
            SetRef(so, "upgradesIcon", LoadSprite(UpgradesIconSprite));
            SetRef(so, "pileIcon", LoadSprite(PileIconSprite));
            SetRef(so, "handIcon", LoadSprite(HandIconSprite));
            so.ApplyModifiedPropertiesWithoutUndo();

            // ---- hand it to the HUD, which only needs it to keep its labels down ----
            var view = hudRoot.GetComponent<GameplayHudView>();
            if (view == null)
                throw new InvalidOperationException("The HUD prefab has no GameplayHudView.");

            var viewSo = new SerializedObject(view);
            SetRef(viewSo, "wheel", presenter);
            viewSo.ApplyModifiedPropertiesWithoutUndo();
        }

        /// <summary>
        /// One slot of the ring: an instance of the authored sector prefab, and nothing else.
        ///
        /// Nothing inside it is written here. How a slot looks - its face, its border, its ring, the
        /// places its icon and its words sit - is the prefab's, so it can be opened and dragged like
        /// any other, and a change there reaches all nine at once. The only things decided here are
        /// which sector this is and where it sits among its siblings; the presenter does the rest at
        /// run time, because how many there are is not known until the player opens the wheel.
        ///
        /// A sector left over from the older builder - a plain object rather than an instance of the
        /// prefab - is thrown away and made again, so one rebuild carries the whole ring across.
        /// </summary>
        private static HudWheelSector BuildSector(RectTransform parent, int index)
        {
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(SectorPrefab);
            if (asset == null)
                throw new InvalidOperationException($"No sector prefab at {SectorPrefab}.");

            string name = $"Sector_{index:00}";
            RectTransform existing = FindChild(parent, name);

            if (existing != null && PrefabUtility.GetCorrespondingObjectFromSource(existing.gameObject) == null)
            {
                Object.DestroyImmediate(existing.gameObject);
                existing = null;
                Debug.Log($"{LogPrefix} Replaced the hand-built {name} with the sector prefab.");
            }

            if (existing == null)
            {
                var instance = (GameObject)PrefabUtility.InstantiatePrefab(asset, parent);
                existing = (RectTransform)instance.transform;
            }

            existing.gameObject.name = name;
            existing.SetSiblingIndex(index);
            existing.localScale = Vector3.one;
            existing.localRotation = Quaternion.identity;

            var sector = existing.GetComponent<HudWheelSector>();
            if (sector == null)
            {
                throw new InvalidOperationException(
                    $"{SectorPrefab} has no {nameof(HudWheelSector)} on its root.");
            }

            return sector;
        }

        // =========================================================================================
        // The hint that teaches the button
        // =========================================================================================

        /// <summary>
        /// Authors the start-of-game line that says which button opens the wheel.
        ///
        /// Appended, never inserted: the HUD stores each hint against its numeric id, so a hint put in
        /// the middle of the list is fine but an id put in the middle of the enum is not - and this
        /// list is the thing that would then be reading the wrong entries. The view raises it by id
        /// alongside the camera line; the delay authored here is what puts it after rather than over.
        /// </summary>
        [MenuItem("Vesolovsky/Build/Hud Wheel/Start Hint")]
        public static void BuildWheelHint()
        {
            GameObject root = PrefabUtility.LoadPrefabContents(HudPrefab);

            try
            {
                if (!BuildWheelHintContents(root))
                {
                    Debug.Log($"{LogPrefix} The HUD already has the wheel's start hint.");
                    return;
                }

                PrefabUtility.SaveAsPrefabAsset(root, HudPrefab, out bool saved);

                if (!saved)
                    throw new InvalidOperationException($"Saving {HudPrefab} failed.");
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }

            Debug.Log($"{LogPrefix} The wheel's start hint is authored on the HUD.");
        }

        private static bool BuildWheelHintContents(GameObject root)
        {
            var presenter = root.GetComponentInChildren<HudHint>(true);
            if (presenter == null)
                throw new InvalidOperationException("The HUD prefab has no HudHint.");

            var so = new SerializedObject(presenter);
            SerializedProperty hints = Property(so, "hints");

            var id = (int)HintId.OpenSkillWheel;

            for (int i = 0; i < hints.arraySize; i++)
            {
                SerializedProperty existing = hints.GetArrayElementAtIndex(i);
                if (existing.FindPropertyRelative("Id").intValue == id)
                    return false;
            }

            hints.InsertArrayElementAtIndex(hints.arraySize);
            SerializedProperty entry = hints.GetArrayElementAtIndex(hints.arraySize - 1);

            entry.FindPropertyRelative("Id").intValue = id;
            entry.FindPropertyRelative("Text").stringValue = WheelHintText;

            // One line for both devices: the glyph in {0} is resolved from the action, so the pad
            // reads its own button without a second string to translate.
            entry.FindPropertyRelative("TextGamepad").stringValue = string.Empty;
            entry.FindPropertyRelative("KeyboardNote").stringValue = string.Empty;
            entry.FindPropertyRelative("ActionName").stringValue = GameInputActions.ToggleSkillWheel;
            entry.FindPropertyRelative("SecondActionName").stringValue = string.Empty;
            entry.FindPropertyRelative("ThirdActionName").stringValue = string.Empty;
            entry.FindPropertyRelative("Icon").objectReferenceValue = null;
            entry.FindPropertyRelative("IconGamepad").objectReferenceValue = null;
            entry.FindPropertyRelative("StartDelay").floatValue = WheelHintStartDelay;
            entry.FindPropertyRelative("HoldDuration").floatValue = WheelHintHoldDuration;
            entry.FindPropertyRelative("OneTime").boolValue = true;
            entry.FindPropertyRelative("Disableable").boolValue = true;
            entry.FindPropertyRelative("Important").boolValue = false;

            so.ApplyModifiedPropertiesWithoutUndo();

            return true;
        }

        // =========================================================================================
        // Settings
        // =========================================================================================

        private static bool BuildSettingsRowsContents(GameObject root)
        {
            var view = root.GetComponent<SettingsView>();
            if (view == null)
                throw new InvalidOperationException("The Settings prefab has no SettingsView.");

            var so = new SerializedObject(view);
            SerializedProperty keyboard = Property(so, "keyBindEntries");
            SerializedProperty gamepad = Property(so, "gamepadKeyBindEntries");

            bool changed = false;

            // ---- Input tab: the wheel, and the letters shelf, which has been missing a row ----
            changed |= AddRow(
                keyboard, GameInputActions.ToggleUpgrades, GameInputActions.ToggleSkillWheel,
                "KeyBind_SkillWheel", WheelRowKey, WheelRowEnglish, infoOnly: false, infoText: null);

            changed |= AddRow(
                keyboard, GameInputActions.ToggleUpgrades, GameInputActions.ToggleLetters,
                "KeyBind_Letters", LettersRowKey, LettersRowEnglish, infoOnly: false, infoText: null);

            // ---- Gamepad tab: the wheel's button, reported rather than offered ----
            //
            // Info-only because the wheel is deliberately absent from GamepadRebindableActionNames:
            // it is how a pad reaches the album, the upgrades screen and the letters shelf, so a
            // player who moved it onto a taken button could be left with no way into any of them. An
            // editable row naming an action that is not in that list throws on every refresh.
            changed |= AddRow(
                gamepad, GameInputActions.ToggleUpgrades, GameInputActions.ToggleSkillWheel,
                "KeyBind_SkillWheel", WheelRowKey, WheelRowEnglish, infoOnly: true, infoText: null);

            // ---- Gamepad tab: Levitate has no pad button any more; say where it went ----
            changed |= MakeLevitateRowInformational(gamepad);

            if (changed)
                so.ApplyModifiedPropertiesWithoutUndo();

            return changed;
        }

        /// <summary>
        /// Clones a row in the same tab and points it at another action. Cloned rather than built so
        /// it arrives with the tab's own width, buttons, font event and leather, and inserted next to
        /// the row it was copied from so the list reads in a sensible order - the rows sit in a
        /// vertical layout group, so the clone places itself.
        /// </summary>
        private static bool AddRow(SerializedProperty entries, string templateAction,
            string actionName, string objectName, string labelKey, string labelEnglish,
            bool infoOnly, string infoText)
        {
            int templateIndex = -1;

            for (int i = 0; i < entries.arraySize; i++)
            {
                var existing = entries.GetArrayElementAtIndex(i).objectReferenceValue as KeyBindEntry;
                if (existing == null)
                    continue;

                if (existing.ActionName == actionName)
                    return false;

                if (existing.ActionName == templateAction)
                    templateIndex = i;
            }

            if (templateIndex < 0)
            {
                throw new InvalidOperationException(
                    $"No '{templateAction}' row in this tab to copy the '{actionName}' row from.");
            }

            var template = (KeyBindEntry)entries.GetArrayElementAtIndex(templateIndex).objectReferenceValue;

            // Resolved before anything is built, so a key the table has not seen yet stops this with
            // a sentence the reader can act on rather than leaving a row that reads nothing.
            long keyId = StringTableKeyId(labelKey);

            GameObject clone = Object.Instantiate(template.gameObject, template.transform.parent, false);
            clone.name = objectName;
            clone.transform.SetSiblingIndex(template.transform.GetSiblingIndex() + 1);

            var row = clone.GetComponent<KeyBindEntry>();
            if (row == null)
                throw new InvalidOperationException("The cloned Settings row has no KeyBindEntry.");

            var rowSo = new SerializedObject(row);
            SetString(rowSo, "actionName", actionName);
            SetBool(rowSo, "infoOnly", infoOnly);
            SetString(rowSo, "infoText", infoText ?? string.Empty);
            rowSo.ApplyModifiedPropertiesWithoutUndo();

            WriteRowLabel(rowSo, labelEnglish, keyId);

            entries.InsertArrayElementAtIndex(templateIndex + 1);
            entries.GetArrayElementAtIndex(templateIndex + 1).objectReferenceValue = row;

            return true;
        }

        /// <summary>
        /// Turns the pad's Levitate row into one that reports instead of offering a re-bind.
        ///
        /// It has to be both: removed from <c>GamepadRebindableActionNames</c> AND made info-only. An
        /// editable row naming an action with no binding on its device reaches
        /// <c>InputRebindDraft.GetEntry</c>, which throws - logged on every refresh in a shipped
        /// build, and on a press of Rebind it throws before the failure path is reachable and leaves
        /// the player in a prompt they cannot get out of. The info-only early-out is the one path
        /// that skips that lookup.
        /// </summary>
        private static bool MakeLevitateRowInformational(SerializedProperty entries)
        {
            for (int i = 0; i < entries.arraySize; i++)
            {
                var row = entries.GetArrayElementAtIndex(i).objectReferenceValue as KeyBindEntry;
                if (row == null || row.ActionName != GameInputActions.Levitate)
                    continue;

                if (row.IsInfoOnly && row.InfoText == LevitateInfoText)
                    return false;

                var so = new SerializedObject(row);
                SetBool(so, "infoOnly", true);
                SetString(so, "infoText", LevitateInfoText);
                so.ApplyModifiedPropertiesWithoutUndo();

                return true;
            }

            throw new InvalidOperationException("No Levitate row in the Gamepad tab.");
        }

        private static void WriteRowLabel(SerializedObject rowSo, string english, long keyId)
        {
            var label = Property(rowSo, "actionLabel").objectReferenceValue as TMP_Text;
            if (label == null)
                throw new InvalidOperationException("The cloned Settings row has no action label.");

            label.text = english;

            // Pointed at the key by its numeric id, which is how every other row in this screen
            // carries its own - writing the key as a string leaves the id at zero and the row blank.
            var stringEvent = label.GetComponent<LocalizeStringEvent>();
            if (stringEvent == null)
            {
                throw new InvalidOperationException(
                    "The cloned Settings row's label has no LocalizeStringEvent.");
            }

            var so = new SerializedObject(stringEvent);
            SetString(so, "m_StringReference.m_TableEntryReference.m_Key", string.Empty);
            Property(so, "m_StringReference.m_TableEntryReference.m_KeyId").longValue = keyId;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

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
        // Helpers (the other builders', so all three read the same)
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

        /// <summary>Centred on its parent at a fixed size - what everything on a ring wants.</summary>
        private static void Centre(RectTransform rt, Vector2 size)
        {
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = Vector2.zero;
            rt.sizeDelta = size;
            rt.localScale = Vector3.one;
            rt.localRotation = Quaternion.identity;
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

        private static void SetRef(SerializedObject so, string path, Object value) =>
            Property(so, path).objectReferenceValue = value;

        private static void SetArray(SerializedObject so, string path, Object[] values)
        {
            SerializedProperty p = Property(so, path);
            p.arraySize = values.Length;

            for (int i = 0; i < values.Length; i++)
                p.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
        }

        private static void SetFloat(SerializedObject so, string path, float value) =>
            Property(so, path).floatValue = value;

        private static void SetVector2(SerializedObject so, string path, Vector2 value) =>
            Property(so, path).vector2Value = value;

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
