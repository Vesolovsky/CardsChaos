using System.Collections.Generic;
using System.Linq;
using System.Text;
using TMPro;
using UnityEngine;
using Vesolovsky.Game.Views.MainMenu;

namespace ClaudeRegression
{
    public static partial class ClaudeReg
    {
        /// <summary>
        /// Text on a main menu card that a neighbouring card is drawn over. The fan overlaps its
        /// cards on purpose, middle card on top; a line that runs into the strip under the next
        /// card loses its end (12-15: the last digit of Continue's "last played" time sat under
        /// Load Game). Measured per character against the faces of the cards drawn after it.
        /// </summary>
        /// <param name="cam">The camera the canvases render through, or null for screen-space overlay.</param>
        private static void FindCoveredMenuText(Camera cam, List<string> fit)
        {
            foreach (MainMenuCardFan fan in FindAll<MainMenuCardFan>())
            {
                if (fan == null || !fan.isActiveAndEnabled)
                    continue;

                List<MainMenuCard> cards = fan.GetComponentsInChildren<MainMenuCard>(false)
                    .Where(c => c != null && c.isActiveAndEnabled)
                    .ToList();

                foreach (MainMenuCard card in cards)
                {
                    Transform holder = card.transform;
                    var above = new List<(MainMenuCard Card, RectTransform Face)>();
                    foreach (MainMenuCard other in cards)
                    {
                        if (other == card || other.transform.parent != holder.parent
                                          || other.transform.GetSiblingIndex() <= holder.GetSiblingIndex())
                            continue;

                        RectTransform face = other.FocusTarget != null ? other.FocusTarget.transform as RectTransform : null;
                        if (face != null && face.gameObject.activeInHierarchy)
                            above.Add((other, face));
                    }

                    if (above.Count == 0)
                        continue;

                    foreach (TMP_Text text in card.GetComponentsInChildren<TMP_Text>(false))
                    {
                        if (text == null || !text.isActiveAndEnabled || string.IsNullOrWhiteSpace(text.text))
                            continue;

                        text.ForceMeshUpdate();
                        TMP_TextInfo info = text.textInfo;
                        int visible = 0;
                        int covered = 0;
                        var hidden = new StringBuilder();
                        string by = null;

                        for (int i = 0; i < info.characterCount; i++)
                        {
                            TMP_CharacterInfo ch = info.characterInfo[i];
                            if (!ch.isVisible)
                                continue;

                            visible++;
                            float midY = (ch.bottomLeft.y + ch.topRight.y) * 0.5f;
                            bool hit = false;

                            // Either edge of the glyph as well as its middle: a digit with its far
                            // side under the next card already reads as cut.
                            foreach (float t in new[] { 0.15f, 0.5f, 0.85f })
                            {
                                Vector3 world = text.transform.TransformPoint(
                                    new Vector3(Mathf.Lerp(ch.bottomLeft.x, ch.topRight.x, t), midY, 0f));
                                Vector2 screen = RectTransformUtility.WorldToScreenPoint(cam, world);
                                foreach ((MainMenuCard Card, RectTransform Face) over in above)
                                {
                                    if (!RectTransformUtility.RectangleContainsScreenPoint(over.Face, screen, cam))
                                        continue;

                                    hit = true;
                                    by = over.Card.Action.ToString();
                                    break;
                                }

                                if (hit)
                                    break;
                            }

                            if (hit)
                            {
                                covered++;
                                hidden.Append(ch.character);
                            }
                        }

                        if (covered > 0)
                        {
                            string shown = text.GetParsedText().Replace("\n", " / ").Replace("\r", string.Empty);
                            fit.Add($"covered: menu card {card.Action}, text '{shown}' (size {text.fontSize:0.#}) - " +
                                    $"{covered} of {visible} characters ('{hidden}') under card {by}");
                        }
                    }
                }
            }
        }

        /// <summary>The same check on the live menu, without a screenshot.</summary>
        private static void ReportCoveredMenuText(string where)
        {
            var found = new List<string>();
            try
            {
                FindCoveredMenuText(null, found);
            }
            catch (System.Exception e)
            {
                Note("INFO", $"(menu card cover check failed at {where}: {e.GetType().Name}: {e.Message})");
                return;
            }

            if (found.Count == 0)
            {
                Observe(true, $"Menu cards ({where}): no card text is under a neighbouring card");
                return;
            }

            foreach (string line in found)
                Observe(false, $"Menu cards ({where}): {line}");
        }
    }
}
