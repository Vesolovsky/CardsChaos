using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.TextCore;
using Vesolovsky.Core.UISystem.UIComponents;
using Vesolovsky.Game.Views;

namespace ClaudeRegression
{
    /// <summary>
    /// Checks for the 12-16 cosmetic batch (Piotr's answers to the review): the popup buttons keep
    /// their labels off the rim, the upgrades header keeps its two lines apart in every script, and
    /// the mirrored kitchen curtains of level 2 carry their collider on an unmirrored child with the
    /// same box as before. Each one measures what is on screen, so it reads the same on any tree.
    /// </summary>
    public static partial class ClaudeReg
    {
        /// <summary>Least room, in reference pixels, between a popup button's label and each side of the button.</summary>
        private const float PopupLabelSideRoom = 12f;

        /// <summary>Least room, in reference pixels, between the upgrades kicker's letters and the title's.</summary>
        private const float UpgradesHeaderGap = 4f;

        /// <summary>
        /// Every active button of a popup: how much room its label leaves on each side, as a share of
        /// the button's own width, so the hover scale on the focused button does not matter.
        /// </summary>
        private static void CheckPopupButtonRoom(ConfirmationPopupView popup, string code, string what)
        {
            if (popup == null)
                return;

            foreach (string which in new[] { "confirm", "alternate", "decline" })
            {
                VButton button = PopupButton(popup, which);
                if (button == null || !button.gameObject.activeInHierarchy)
                    continue;

                TMP_Text label = button.GetComponentInChildren<TMP_Text>(true);
                RectTransform rect = button.transform as RectTransform;
                if (label == null || rect == null)
                    continue;

                label.ForceMeshUpdate();
                float buttonWorld = WorldWidth(rect);
                float textWorld = label.textBounds.size.x * Mathf.Abs(label.transform.lossyScale.x);
                if (buttonWorld <= 0f)
                    continue;

                float side = (buttonWorld - textWorld) / 2f / buttonWorld * rect.rect.width;
                Check(side >= PopupLabelSideRoom,
                    $"[{code}] {what}: {which} '{label.text}' at {label.fontSize:0.#} px leaves {side:0.#} reference px on each side " +
                    $"of its {rect.rect.width:0} px button ({PopupLabelSideRoom:0} or more)");
            }
        }

        private static float WorldWidth(RectTransform rect)
        {
            var corners = new Vector3[4];
            rect.GetWorldCorners(corners);
            return Vector3.Distance(corners[0], corners[3]);
        }

        /// <summary>
        /// The upgrades header: the kicker ("UPGRADES") hangs from the top of the box the title
        /// stands on the bottom of. Measures the room between the lowest ink of the kicker and the
        /// highest ink of the title, from the glyphs' own metrics (no atlas padding).
        /// </summary>
        private static void CheckUpgradesHeaderGap(UpgradesView view, string code)
        {
            TMP_Text[] texts = view.GetComponentsInChildren<TMP_Text>(true);
            TMP_Text kicker = texts.FirstOrDefault(t => t.name == "UpgradesLabel");
            TMP_Text title = texts.FirstOrDefault(t => t.name == "SkillUpgradesLabel");
            if (!Check(kicker != null && title != null, $"[{code}] upgrades header labels found"))
                return;

            if (!InkRange(kicker, out float kickerBottom, out _) || !InkRange(title, out _, out float titleTop))
            {
                Note("NOTE", $"[{code}] upgrades header: no visible letters to measure");
                return;
            }

            // Both into the title's space, which is the canvas's reference pixels.
            float kickerBottomInTitle = title.transform.InverseTransformPoint(
                kicker.transform.TransformPoint(new Vector3(0f, kickerBottom, 0f))).y;
            float gap = kickerBottomInTitle - titleTop;

            Check(gap >= UpgradesHeaderGap,
                $"[{code}] upgrades header: {gap:0.#} reference px between the kicker's letters and the title's " +
                $"({UpgradesHeaderGap:0} or more; title {title.fontSize:0.#} px, kicker top margin {kicker.margin.y:0.#})");
        }

        private static bool InkRange(TMP_Text text, out float bottom, out float top)
        {
            text.ForceMeshUpdate();
            bottom = float.MaxValue;
            top = float.MinValue;

            TMP_TextInfo info = text.textInfo;
            for (int i = 0; i < info.characterCount; i++)
            {
                TMP_CharacterInfo c = info.characterInfo[i];
                if (!c.isVisible || c.textElement == null || c.textElement.glyph == null)
                    continue;

                GlyphMetrics metrics = c.textElement.glyph.metrics;
                float inkTop = c.baseLine + metrics.horizontalBearingY * c.scale;
                float inkBottom = inkTop - metrics.height * c.scale;
                top = Mathf.Max(top, inkTop);
                bottom = Mathf.Min(bottom, inkBottom);
            }

            return top > bottom;
        }

        // The prefab's own collider (SM_Kitchen_Curtain), which the mirrored instances drop for a child.
        private static readonly Vector3 CurtainBoxCenter = new Vector3(0.1705398f, -0.006853789f, 0.06748415f);
        private static readonly Vector3 CurtainBoxSize = new Vector3(2.0884404f, 0.8689819f, 0.078619435f);

        /// <summary>
        /// No box collider in the room sits under a negative scale (PhysX warns and forces the box
        /// positive), and the three mirrored kitchen curtains each keep the box the prefab gave them:
        /// the corners of the child's box, through the child's matrix, are the corners of the prefab's
        /// box through the mirrored curtain's matrix.
        /// </summary>
        private static void CheckCurtainColliders()
        {
            List<BoxCollider> negative = FindAll<BoxCollider>()
                .Where(b => b.gameObject.scene.IsValid() && b.gameObject.activeInHierarchy)
                .Where(b => b.transform.lossyScale.x < 0f || b.transform.lossyScale.y < 0f || b.transform.lossyScale.z < 0f)
                .ToList();
            Check(negative.Count == 0,
                $"No box collider under a negative scale in the room ({negative.Count}" +
                (negative.Count > 0 ? ": " + string.Join(", ", negative.Select(b => PathOf(b.transform))) : "") + ")");

            List<BoxCollider> curtainBoxes = FindAll<BoxCollider>()
                .Where(b => b.gameObject.scene.IsValid() && b.name == "CurtainCollider")
                .ToList();
            Check(curtainBoxes.Count == 3, $"Mirrored kitchen curtains with their collider on a child: {curtainBoxes.Count} of 3");

            foreach (BoxCollider box in curtainBoxes)
            {
                Transform curtain = box.transform.parent;
                if (curtain == null)
                    continue;

                Bounds was = BoxCorners(curtain, CurtainBoxCenter, CurtainBoxSize);
                Bounds now = BoxCorners(box.transform, box.center, box.size);
                float off = Vector3.Distance(was.min, now.min) + Vector3.Distance(was.max, now.max);

                Check(off < 0.0005f && box.enabled && !box.isTrigger && box.gameObject.activeInHierarchy,
                    $"{PathOf(curtain)}: collider box as before (now {F(now.center)} size {F(now.size)}, was {F(was.center)} size {F(was.size)}, " +
                    $"child scale {F(box.transform.lossyScale)})");
                Check(curtain.GetComponent<BoxCollider>() == null, $"{PathOf(curtain)}: no collider left on the mirrored curtain itself");
            }
        }

        private static Bounds BoxCorners(Transform frame, Vector3 center, Vector3 size)
        {
            Vector3 half = size * 0.5f;
            var bounds = new Bounds(frame.TransformPoint(center), Vector3.zero);
            for (int i = 0; i < 8; i++)
            {
                var sign = new Vector3((i & 1) == 0 ? -1f : 1f, (i & 2) == 0 ? -1f : 1f, (i & 4) == 0 ? -1f : 1f);
                bounds.Encapsulate(frame.TransformPoint(center + Vector3.Scale(half, sign)));
            }

            return bounds;
        }
    }
}
