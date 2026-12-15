using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using CardsChaos.Cards;
using CardsChaos.Cards.Album;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Localization.Settings;
using UnityEngine.UI;
using Vesolovsky.Core.Localization;
using Vesolovsky.Core.Services;
using Vesolovsky.Core.Services.Input;
using Vesolovsky.Core.Services.Settings;
using Vesolovsky.Core.UISystem.UIComponents;
using Vesolovsky.Game;
using Vesolovsky.Game.Letters;
using Vesolovsky.Game.Levels;
using Vesolovsky.Game.Services.Hud;
using Vesolovsky.Game.Services.Progress;
using Vesolovsky.Game.Services.Save;
using Vesolovsky.Game.Services.Stats;
using Vesolovsky.Game.Utils;
using Vesolovsky.Game.Views;
using Vesolovsky.Game.Views.Album;
using Vesolovsky.Game.Views.GameplayHud;
using Vesolovsky.Game.Views.MainMenu;
using Object = UnityEngine.Object;

namespace ClaudeRegression
{
    /// <summary>
    /// Checks for Piotr's level 2 decisions (PR #37): the portal's hint in each direction, where the
    /// final card waits and where its slide ends, each level's own album cover, where Mira leaves the
    /// cards she gathers, and the key row that names both skills. Every member PR #37 added is read
    /// by name, so the harness still compiles on a tree without it; those checks then only say so.
    /// </summary>
    public static partial class ClaudeReg
    {
        private static bool HasText(string text, string part) =>
            !string.IsNullOrEmpty(text) && !string.IsNullOrEmpty(part) && text.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0;

        private static string NoTags(string text) =>
            string.IsNullOrEmpty(text) ? string.Empty : Regex.Replace(text, "<[^>]*>", string.Empty).Trim();

        // =========================================================================================
        // The portal's hint: "back in time" on to the next level, "back to the future" back from it
        // =========================================================================================

        /// <summary>
        /// Stands the player in front of an open portal, looking at it, and reads the hint the HUD
        /// brings up: with the mouse, then (withPad) with a pad, which is unplugged again afterwards.
        /// The player is left standing there.
        /// </summary>
        private static IEnumerator PortalHintCheck(LevelPortal portal, int target, string label, bool withPad)
        {
            if (portal == null || _fatal)
                yield break;

            int here = RoomLevel;
            object hintId = GetOr<object>(portal, "_hint", null);
            if (hintId == null)
            {
                Note("INFO", $"{label}: this build's portal has one hint for both ways (no _hint; PR #37 is not in this tree)");
                yield break;
            }

            bool toFuture = here > target;
            string expectedId = toFuture ? "EnterPortalToFuture" : "EnterPortal";
            Check(hintId.ToString() == expectedId, $"{label}: the portal from level {here} to level {target} raises {hintId} (expected {expectedId})");

            HudHint hud = FindAll<HudHint>().FirstOrDefault(h => h.isActiveAndEnabled) ?? FindAny<HudHint>();
            object definition = HintDefinitionFor(hud, hintId.ToString());
            if (!Check(definition != null, $"{label}: the HUD has a hint authored for {hintId}"))
                yield break;

            string authored = GetOr<string>(definition, "Text", null);
            string authoredPad = GetOr<string>(definition, "TextGamepad", null);
            string phrase = toFuture ? "back to the future" : "back in time";
            Check(HasText(authored, phrase) && (string.IsNullOrWhiteSpace(authoredPad) || HasText(authoredPad, phrase)),
                $"{label}: {hintId} reads '{authored}', on a pad '{authoredPad}' (expected '... {phrase}')");
            Note("INFO", $"{label}: {hintId} always shown {!GetOr(definition, "Disableable", true)}, one-time {GetOr(definition, "OneTime", true)}, " +
                         $"'{LocalizedText.Get(authored)}' / '{LocalizedText.Get(authoredPad ?? string.Empty)}' in {LocalizationSettings.SelectedLocale?.Identifier.Code}");

            Camera cam = MainCamera();
            Collider aim = GetOr<Collider>(portal, "portalCollider", null);
            TMP_Text text = hud != null ? GetOr<TMP_Text>(hud, "text", null) : null;
            CanvasGroup group = hud != null ? GetOr<CanvasGroup>(hud, "group", null) : null;
            if (!Check(cam != null && aim != null && text != null && group != null,
                    $"{label}: camera, portal collider and hint display found ({cam != null}, {aim != null}, {text != null}, {group != null})"))
                yield break;

            float reach = GetOr(portal, "promptDistance", 1.8f) * portal.transform.lossyScale.x;
            if (!Check(PortalSpot(portal, aim, cam, reach, out Vector3 eye, out Vector3 point, out string why),
                    $"{label}: a free spot within {reach:0.0} m to look at the portal from ({why})"))
                yield break;

            yield return AimCamera(cam, new PadAim { Eye = eye, Point = point });
            QueueMouse(AimPoint.ScreenCentre, false);
            yield return Frames(3);

            // Hints play one after another, so a few raised just before (a task finished, say) go first.
            string expected = NoTags(LocalizedText.Get(authored));
            yield return Wait(() => group.alpha > 0.9f && HasText(NoTags(text.text), expected), 25f, "portal hint shown");
            bool shown = _lastWaitOk;
            if (!shown)
            {
                // Say what the portal and the HUD saw, then do what a player does anyway: move the
                // mouse onto the portal. Whether the hint comes then tells a still pointer from a
                // portal or a HUD that never answers.
                Note("INFO", $"{label}: no hint with the pointer put on the portal - {PortalHintState(portal, aim, cam, hud)}");
                Vector2 middle = AimPoint.ScreenCentre;
                yield return MouseTravel(middle + new Vector2(-60f, -30f), middle);
                yield return Wait(() => group.alpha > 0.9f && HasText(NoTags(text.text), expected), 12f, "portal hint after the mouse moved");
                Note("INFO", $"{label}: after moving the mouse onto the portal the hint {(_lastWaitOk ? "came up" : "still did not come up")} - " +
                             PortalHintState(portal, aim, cam, hud));
            }

            Check(shown, $"{label}: looking at the portal brings up '{NoTags(text.text)}' (expected '{expected}', alpha {group.alpha:0.00})");
            yield return Shot($"portal_hint_L{here}_to_L{target}", new Vector2Int(1280, 800));

            if (!withPad)
                yield break;

            yield return EnsurePadScheme("portal hint");
            // Waking the pad nudges the stick, which walks the camera a hair: back to the spot.
            yield return AimCamera(cam, new PadAim { Eye = eye, Point = point });
            string[] parts = LocalizedText.Get(string.IsNullOrWhiteSpace(authoredPad) ? authored : authoredPad)
                .Split(new[] { "{0}" }, StringSplitOptions.None)
                .Select(NoTags).Where(p => p.Length > 0).ToArray();
            yield return Wait(() => ActiveInputScheme.IsGamepad && group.alpha > 0.9f && parts.All(p => HasText(NoTags(text.text), p)),
                20f, "pad portal hint shown");
            Check(_lastWaitOk, $"{label}: on a pad the hint reads '{text.text}' (expected '{string.Join(" [button] ", parts)}'; button drawn {text.text.Contains("<sprite")})");
            yield return Shot($"portal_hint_pad_L{here}_to_L{target}", new Vector2Int(1280, 800));

            // Back on the mouse and keyboard with the pad unplugged, as every step after this expects.
            if (_pad != null && _pad.added)
                InputSystem.RemoveDevice(_pad);
            _pad = null;
            yield return Frames(3);
            Vector2 mid = AimPoint.ScreenCentre;
            yield return MouseTravel(mid + new Vector2(-60f, -30f), mid);
            yield return Wait(() => ActiveInputScheme.IsKeyboardMouse, 3f, "scheme back on the mouse", quiet: true);
            Check(ActiveInputScheme.IsKeyboardMouse, $"{label}: back on the mouse and keyboard after the pad");
        }

        /// <summary>Everything the portal's hint depends on, for a check that has to say why it failed.</summary>
        private static string PortalHintState(LevelPortal portal, Collider aim, Camera cam, HudHint hud)
        {
            var parts = new List<string>();
            try
            {
                Mouse mouse = Mouse.current;
                parts.Add(mouse == null
                    ? "Mouse.current none"
                    : $"Mouse.current #{mouse.deviceId} added {mouse.added}, {(DeviceBlock(mouse).Length == 0 ? "takes events" : DeviceBlock(mouse))}, at {mouse.position.ReadValue()}");
                parts.Add($"mice {InputSystem.devices.Count(d => d is Mouse)}, scheme {ActiveInputScheme.Current}, " +
                          $"mouse look {AimPoint.MouseLookActive}, pointer {AimPoint.HasPointer}");
                parts.Add($"aim {AimPoint.Screen} (middle {AimPoint.ScreenCentre}, screen {Screen.width}x{Screen.height})");
                parts.Add($"room live {WorldInteractionLock.RoomIsLive}");

                IWorldInteractionLock worldLock = SceneResolve<IWorldInteractionLock>();
                if (worldLock != null)
                {
                    string holders = GetOr<IEnumerable>(worldLock, "_holders", null) is IEnumerable held
                        ? string.Join(", ", held.Cast<object>().Select(h => GetOr<object>(h, "Owner", null)?.ToString() ?? "?"))
                        : "?";
                    parts.Add($"locked {worldLock.IsLocked} ({holders})");
                }

                if (cam != null && portal != null)
                {
                    Vector3 offset = portal.transform.position - cam.transform.position;
                    offset.y = 0f;
                    float reach = GetOr(portal, "promptDistance", 1.8f) * portal.transform.lossyScale.x;
                    parts.Add($"portal open {GetOr(portal, "_open", false)}, leaving {GetOr(portal, "_leaving", false)}, " +
                              $"aimed {GetOr(portal, "_wasAimed", false)}, next hint in {GetOr(portal, "_nextHintAt", 0f) - Time.time:0.0} s, " +
                              $"{offset.magnitude:0.00} m of {reach:0.00}");
                    Ray ray = cam.ScreenPointToRay(AimPoint.Screen);
                    parts.Add(Physics.Raycast(ray, out RaycastHit hit, 6f, GameLayers.WorldPick, QueryTriggerInteraction.Collide)
                        ? $"pointer ray hits '{hit.collider.name}'{(hit.collider == aim ? " (the portal)" : "")} at {hit.distance:0.00} m"
                        : "pointer ray hits nothing");
                    parts.Add($"camera {F(cam.transform.position)} looking {F(cam.transform.forward)}");
                }

                if (hud != null)
                {
                    int queued = GetOr<ICollection>(hud, "_queue", null)?.Count ?? -1;
                    string pending = GetOr<IEnumerable>(hud, "_pending", null) is IEnumerable waiting
                        ? string.Join("+", waiting.Cast<object>())
                        : "?";
                    parts.Add($"HUD hint active {hud.isActiveAndEnabled}, running {GetOr(hud, "_running", false)}, queued {queued}, " +
                              $"pending [{pending}], settled {GetOr(hud, "_settled", false)}, enabled {GetOr(hud, "_enabled", true)}, " +
                              $"teaching {GetOr(hud, "_teachingEnabled", true)}, suppressed {GetOr(hud, "_suppressed", false)}");
                }
            }
            catch (Exception e)
            {
                parts.Add($"({e.GetType().Name}: {e.Message})");
            }

            return string.Join("; ", parts);
        }

        private static object HintDefinitionFor(HudHint hud, string id)
        {
            if (hud == null || !(GetOr<object>(hud, "hints", null) is IEnumerable list))
                return null;

            foreach (object definition in list)
            {
                if (definition != null && GetOr<object>(definition, "Id", null)?.ToString() == id)
                    return definition;
            }

            return null;
        }

        /// <summary>
        /// Where a player looks at a portal from: close enough for the hint, where the camera's
        /// sphere fits, the room side first (nearest the arrival point), at a tilt the camera allows,
        /// with the portal's own collider the first thing the pick ray through the middle meets.
        /// </summary>
        private static bool PortalSpot(LevelPortal portal, Collider aim, Camera cam, float reach, out Vector3 eye, out Vector3 point, out string why)
        {
            eye = point = Vector3.zero;
            why = "no free spot";
            LookRange look = ReadLookRange(cam);
            CameraPanSettings pan = Resolve<CameraPanSettings>();
            float radius = pan != null ? Mathf.Max(0.01f, pan.CollisionRadius) : 0.15f;
            int mask = pan != null ? pan.CollisionMask.value : Physics.DefaultRaycastLayers;
            LevelArrivalPoint arrival = FindAny<LevelArrivalPoint>();
            Vector3 towards = arrival != null ? arrival.Position : cam.transform.position;
            Vector3 centre = portal.transform.position;
            Vector3 target = aim.bounds.center;
            float eyeY = cam.transform.position.y;

            var spots = new List<Vector3>();
            foreach (float r in new[] { 0.6f, 0.9f, 1.2f, 1.5f })
            {
                if (r > reach * 0.95f)
                    continue;

                for (int i = 0; i < 24; i++)
                {
                    float a = i * Mathf.PI * 2f / 24f;
                    spots.Add(new Vector3(centre.x + Mathf.Cos(a) * r, eyeY, centre.z + Mathf.Sin(a) * r));
                }
            }

            foreach (Vector3 spot in spots.OrderBy(s => HorizontalDistance(s, towards)))
            {
                if (Physics.CheckSphere(spot, radius, mask, QueryTriggerInteraction.Ignore))
                    continue;

                Vector3 flat = target - spot;
                flat.y = 0f;
                if (flat.sqrMagnitude < 0.0001f)
                    continue;

                float yaw = Mathf.Atan2(flat.x, flat.z) * Mathf.Rad2Deg;
                float pitch = Mathf.Clamp(PitchTo(spot, target), look.Min, look.Max);
                Vector3 dir = Quaternion.Euler(pitch, yaw, 0f) * Vector3.forward;
                if (!Physics.Raycast(spot, dir, out RaycastHit hit, 6f, GameLayers.WorldPick, QueryTriggerInteraction.Collide))
                {
                    why = $"from {F(spot)} the pick ray at tilt {pitch:0.#} meets nothing";
                    continue;
                }

                if (hit.collider != aim)
                {
                    why = $"from {F(spot)} the pick ray meets {DescribeCollider(hit.collider)} first";
                    continue;
                }

                eye = spot;
                point = hit.point;
                why = $"{F(spot)}, {HorizontalDistance(spot, centre):0.00} m from the portal, tilt {pitch:0.#} (allowed {look.Min:0.#}..{look.Max:0.#})";
                return true;
            }

            return false;
        }

        // =========================================================================================
        // The final card: where it waits, where it ends up, picked up for real, its close-up
        // =========================================================================================

        /// <summary>Before the collection completes: where the final card is, against where the scene puts it.</summary>
        private static void NoteWaitingFinalCard(string tag)
        {
            EpilogueCard waiting = FinalCardInRoom();
            if (waiting == null)
            {
                Note("INFO", "No final card in the room before the collection completes");
                return;
            }

            string at = F(waiting.transform.position);
            if (GetOr<object>(waiting, "_authoredPosition", null) is Vector3 authored)
                at += $" (the scene puts it at {F(authored)}, {(waiting.transform.position - authored).magnitude * 100f:0.0} cm away)";
            at += $", released {waiting.IsReleased}";
            SetBag(tag + ".epilogueBefore", at);
            Note("INFO", "The final card before the collection completes: " + at);
        }

        /// <summary>
        /// After the slide: it ended where the scene's spot plus the slide puts it (wherever an old
        /// save had left it), clear of the portal surface, and a pad can aim at it.
        /// </summary>
        private static void FinalCardPlacementChecks(string tag, EpilogueCard epilogue, Card card, Bounds bounds)
        {
            bool strict = RoomLevel == GameLevels.Second;
            Vector3 at = epilogue.transform.position;
            string before = Bag(tag + ".epilogueBefore", string.Empty);
            if (!string.IsNullOrEmpty(before))
                Note("INFO", $"Before the release the final card was at {before}");

            if (GetOr<object>(epilogue, "_authoredPosition", null) is Vector3 authored)
            {
                Vector3 slide = GetOr(epilogue, "slideOffset", Vector3.zero);
                Vector3 end = authored + slide;
                Check((at - end).magnitude < 0.02f,
                    $"The final card's slide ended where the scene puts it: {F(at)} (authored {F(authored)} + slide {F(slide)} = {F(end)}, {(at - end).magnitude * 100f:0.0} cm off)");
            }
            else
            {
                Note("INFO", "This build's final card does not keep its authored spot (PR #37 is not in this tree)");
            }

            foreach (LevelPortal portal in FindAll<LevelPortal>())
            {
                Collider surface = GetOr<Collider>(portal, "portalCollider", null);
                if (surface == null || !surface.enabled || !surface.gameObject.activeInHierarchy)
                {
                    Note("INFO", $"Portal to level {GetOr(portal, "targetLevel", -1)}: surface not up ({(surface == null ? "none" : "inactive")})");
                    continue;
                }

                Bounds p = surface.bounds;
                float dx = Mathf.Max(0f, Mathf.Max(p.min.x - bounds.max.x, bounds.min.x - p.max.x));
                float dz = Mathf.Max(0f, Mathf.Max(p.min.z - bounds.max.z, bounds.min.z - p.max.z));
                float gap = Mathf.Sqrt(dx * dx + dz * dz);
                string what = $"The final card lies clear of the portal surface to level {GetOr(portal, "targetLevel", -1)} ({gap * 100f:0.0} cm apart along the floor)";
                if (strict)
                    Check(!bounds.Intersects(p), what);
                else
                    Observe(!bounds.Intersects(p), what);
            }

            Camera cam = MainCamera();
            if (cam == null)
                return;

            Vector3? padEye = PadSpotFor(card, cam, out Vector3 padPoint, out string padWhy);
            if (strict)
                Check(padEye.HasValue, $"A pad can aim at the final card: {padWhy}");
            else
                Observe(padEye.HasValue, $"A pad can aim at the final card: {padWhy}");
            if (padEye.HasValue)
                PlaceShot($"{tag}_final_card_pad_view", padEye.Value, padPoint);
        }

        /// <summary>
        /// A free spot at eye height a step or two from the card, the room side first, from which the
        /// pad aims at it: within the camera's tilt and the card the first thing on the pick ray.
        /// </summary>
        private static Vector3? PadSpotFor(Card card, Camera cam, out Vector3 point, out string why)
        {
            point = card != null ? card.transform.position : Vector3.zero;
            BoxCollider box = card != null ? card.GetComponent<BoxCollider>() : null;
            if (box == null)
            {
                why = "the card has no box collider";
                return null;
            }

            LookRange look = ReadLookRange(cam);
            CameraPanSettings pan = Resolve<CameraPanSettings>();
            float radius = pan != null ? Mathf.Max(0.01f, pan.CollisionRadius) : 0.15f;
            int mask = pan != null ? pan.CollisionMask.value : Physics.DefaultRaycastLayers;
            float eyeY = cam.transform.position.y;
            point = TargetPoints(card, box)[0];
            LevelArrivalPoint arrival = FindAny<LevelArrivalPoint>();
            Vector3 towards = arrival != null ? arrival.Position : cam.transform.position;

            var spots = new List<Vector3>();
            foreach (float distance in new[] { 0.7f, 0.9f, 1.3f, 1.8f, 2.4f })
            {
                for (int k = 0; k < 16; k++)
                {
                    float a = k * Mathf.PI / 8f;
                    spots.Add(new Vector3(point.x + Mathf.Cos(a) * distance, eyeY, point.z + Mathf.Sin(a) * distance));
                }
            }

            string last = "no free spot";
            foreach (Vector3 spot in spots.OrderBy(s => HorizontalDistance(s, towards)))
            {
                if (Physics.CheckSphere(spot, radius, mask, QueryTriggerInteraction.Ignore))
                    continue;

                if (TryAimFrom(spot, point, card, look, out string w))
                {
                    why = $"from {F(spot)}, {HorizontalDistance(spot, point):0.00} m away, tilt {PitchTo(spot, point):0.#} (allowed {look.Min:0.#}..{look.Max:0.#})";
                    return spot;
                }

                last = $"{F(spot)}: {w}";
            }

            why = $"no free spot at eye height aims at it within the tilt {look.Min:0.#}..{look.Max:0.#} (last tried {last})";
            return null;
        }

        /// <summary>
        /// The player's own way: stand where a pad could aim at the card too, put the pointer on it
        /// and click. Leaves the card in the hand, or says why not.
        /// </summary>
        private static IEnumerator ClickFinalCard(Card card, CardHand hand)
        {
            Camera cam = MainCamera();
            if (!Check(cam != null && card != null && hand != null, "Camera, final card and hand for the click"))
                yield break;

            Vector3? eye = PadSpotFor(card, cam, out Vector3 point, out string why);
            if (!Check(eye.HasValue, $"A spot to pick the final card up from, where a pad could aim at it too: {why}"))
                yield break;

            yield return AimCamera(cam, new PadAim { Card = card, Eye = eye.Value, Point = point });
            yield return Sleep(0.8f);
            yield return Shot("level2_final_card_as_the_player_sees_it", new Vector2Int(1280, 800));

            Vector3 sp = cam.WorldToScreenPoint(point);
            Ray ray = cam.ScreenPointToRay(sp);
            bool any = Physics.Raycast(ray, out RaycastHit hit, 50f, GameLayers.WorldPick, QueryTriggerInteraction.Collide);
            string first = any ? DescribeCollider(hit.collider) : "(nothing)";

            QueueMouse(sp, false);
            yield return Frames(2);
            bool overUi = AimPoint.IsOverUi();
            QueueMouse(sp, true);
            yield return Frames(2);
            QueueMouse(sp, false);
            yield return Frames(3);
            yield return Wait(() => card.IsHeld, 2f, "final card in hand after the click", quiet: true);

            Check(card.IsHeld, $"Picked the final card up with a real click from {F(eye.Value)} (screen {sp.x:0},{sp.y:0}; first on the ray {first}; " +
                               $"pointer over UI {overUi}{(overUi ? " (" + UiUnder(sp) + ")" : "")}; hand {hand.Cards.Count}/{hand.SlotCount})");
        }

        /// <summary>The final card's front and back in the close-up, and its set's icon as imported.</summary>
        private static IEnumerator FinalCardCloseUp(Card card, CardHand hand, bool strict)
        {
            ICardInspector inspector = SceneResolve<ICardInspector>() ?? Resolve<ICardInspector>();
            if (inspector == null || hand == null || card == null || !card.IsHeld)
            {
                Observe(false, $"Final card close-up not taken (close-up {inspector != null}, in hand {card != null && card.IsHeld})");
                yield break;
            }

            hand.Select(card);
            QueueMouse(AimPoint.ScreenCentre, false);
            yield return Frames(2);
            bool opened = inspector.TryOpen();
            if (strict)
                Check(opened, "The final card opens in the close-up");
            else
                Observe(opened, "The final card opens in the close-up");

            if (opened)
            {
                yield return Sleep(1.6f);
                yield return Shot("final_card_closeup_front", new Vector2Int(1920, 1080));
                Set(inspector, "_showingBack", true);
                yield return Sleep(1.6f);
                yield return Shot("final_card_closeup_back", new Vector2Int(1920, 1080));
                inspector.Close();
                yield return Wait(() => !inspector.IsInspecting, 3f, "close-up closed", quiet: true);
                yield return Sleep(0.6f);
                Check(card.IsHeld, "The final card is back in the hand after the close-up");
            }

            ICardCatalog catalog = Resolve<ICardCatalog>();
            CardSetDefinition set = card.Identity != null ? catalog?.FindSet(card.Identity.SetId) : null;
            if (set != null)
            {
                Note("INFO", $"Final card set '{set.SetId}': name '{set.SetName}' ('{LocalizedText.Get(set.SetName)}' in {LocalizationSettings.SelectedLocale?.Identifier.Code}), " +
                             $"counts toward the collection {set.CountsTowardCollection}, icon '{(set.Icon != null ? set.Icon.name : "(none)")}', " +
                             $"inner shadow '{(set.IconInnerShadow != null ? set.IconInnerShadow.name : "(none)")}', face luminance {card.FaceLuminance:0.000}");
                DumpSprite($"set_icon_{set.SetId}", set.Icon);
                DumpSprite($"set_icon_shadow_{set.SetId}", set.IconInnerShadow);
            }
        }

        /// <summary>A sprite as imported, written next to the shots (copied through the GPU, so unreadable textures work).</summary>
        private static void DumpSprite(string name, Sprite sprite)
        {
            if (sprite == null || sprite.texture == null)
                return;

            RenderTexture previous = RenderTexture.active;
            RenderTexture rt = null;
            Texture2D copy = null;
            try
            {
                Texture2D source = sprite.texture;
                rt = RenderTexture.GetTemporary(source.width, source.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                Graphics.Blit(source, rt);
                RenderTexture.active = rt;
                Rect r = sprite.textureRect;
                copy = new Texture2D(Mathf.Max(1, (int)r.width), Mathf.Max(1, (int)r.height), TextureFormat.RGBA32, false);
                copy.ReadPixels(new Rect(r.x, r.y, r.width, r.height), 0, 0);
                copy.Apply();

                int counter = SessionState.GetInt(KeyShotCounter, 0) + 1;
                SessionState.SetInt(KeyShotCounter, counter);
                string file = $"{counter:000}_{Sanitize(name)}_{copy.width}x{copy.height}.png";
                Directory.CreateDirectory(Path.Combine(OutDir, "shots"));
                File.WriteAllBytes(Path.Combine(OutDir, "shots", file), copy.EncodeToPNG());
                Note("SHOT", $"{file} (sprite '{sprite.name}')");
            }
            catch (Exception e)
            {
                Note("INFO", $"(sprite '{name}' not written: {e.GetType().Name}: {e.Message})");
            }
            finally
            {
                RenderTexture.active = previous;
                if (rt != null)
                    RenderTexture.ReleaseTemporary(rt);
                if (copy != null)
                    Object.DestroyImmediate(copy);
            }
        }

        /// <summary>The closing spread's cover: the level 2 one on a level 2 save, level 1's own before that.</summary>
        private static void CheckCover(AlbumFinalCardLayout layout, string where)
        {
            if (layout == null || GetOr<object>(layout, "coversByLevel", null) == null)
            {
                Note("INFO", $"{where}: no cover per level in this build (PR #37 is not in this tree)");
                return;
            }

            Image cover = GetOr<Image>(layout, "cover", null);
            int level = GameLevels.Of(CurrentSave);
            string sprite = cover != null && cover.sprite != null ? cover.sprite.name : "(none)";
            bool level2Cover = sprite.IndexOf("Level2", StringComparison.OrdinalIgnoreCase) >= 0;
            Check(cover != null && (level >= GameLevels.Second ? level2Cover : !level2Cover),
                $"{where}: the cover is '{sprite}' on a level {level} save (expected {(level >= GameLevels.Second ? "the level 2 cover" : "level 1's own")})");
        }

        // =========================================================================================
        // pr29 7b: Mira's help on level 2 - two grids on the coffee table, or the rug while
        // unread letters lie on the table
        // =========================================================================================

        private static readonly string[] CoffeeTableLetters = { "Level2_DuplicatesSetAside", "Level2_TheFirstPages" };

        /// <summary>The same test the game makes before it moves a card (MissingCardsHelp.IsLoose).</summary>
        private static bool IsLooseCard(Card card)
        {
            if (card == null || card.Identity == null || !card.gameObject.activeInHierarchy)
                return false;
            if (card.IsHeld || card.IsInspected || card.House != null || CardStackContainer.IsStored(card))
                return false;
            if (card.GetComponent<Vesolovsky.Game.Services.Skills.LevitatingCard>() != null)
                return false;

            EpilogueCard epilogue = card.GetComponent<EpilogueCard>();
            return epilogue == null || epilogue.IsReleased;
        }

        /// <summary>
        /// The mira plan, on Piotr's level 2 save: into level 2, then Mira's help with ten cards
        /// missing - the rug in English and Russian, the coffee table in Polish and Spanish, and both
        /// popups in every other language.
        /// </summary>
        private static IEnumerator MiraSession()
        {
            yield return BootStep("1");
            yield return Guarded(EnterLevel2, "2", "Into level 2");
            yield return Guarded(Pr29MirasHelp, "7b", "Mira's help with ten cards missing: two grids on the coffee table, or the rug");
        }

        /// <summary>
        /// The mira1 plan: a new game on level 1, ten cards missing, Mira's help in every language
        /// the run names (one spot, on the coffee table by the TV).
        /// </summary>
        private static IEnumerator Mira1Session()
        {
            yield return BootStep("1");
            yield return Guarded(() => NewGameStep("2", "mira1.slot"), "2", "New Game in an empty slot (Classic)");
            yield return Guarded(Pr29MirasHelp, "3", "Mira's help on level 1 with ten cards missing: the coffee table by the TV");
        }

        private static IEnumerator Pr29MirasHelp()
        {
            // Level 2 (pr29, mira): two grids on the coffee table or the rug, by the letters lying
            // there. Level 1 (mira1, new game): the one spot on the coffee table by the TV.
            bool level2 = RoomLevel == GameLevels.Second;
            BeginStep(level2 ? "7b" : "3", level2
                ? "Mira's help with ten cards missing: two grids on the coffee table, or the rug"
                : "Mira's help on level 1 with ten cards missing: the coffee table by the TV");

            IMissingCardsHelp help = SceneResolve<IMissingCardsHelp>() ?? Resolve<IMissingCardsHelp>();
            ICardCatalog catalog = Resolve<ICardCatalog>();
            ICardAlbum album = Resolve<ICardAlbum>();
            IPlayerStats stats = Resolve<IPlayerStats>();
            List<MissingCardsDropSpot> spots = FindAll<MissingCardsDropSpot>()
                .Where(s => s.isActiveAndEnabled)
                .OrderBy(s => GetOr(s, "Order", 0)).ThenBy(s => s.name, StringComparer.Ordinal)
                .ToList();
            Note("INFO", "Drop spots: " + string.Join("; ", spots.Select(s =>
                $"{s.name} at {F(s.transform.position)}, order {GetOr(s, "Order", 0)}, capacity {GetOr(s, "Capacity", 0)}")));
            if (!Check(help != null && catalog != null && album != null && stats != null && spots.Count > 0,
                    $"Mira's help, catalog, album and stats bound; {spots.Count} drop spot(s)"))
            {
                EndStep();
                yield break;
            }

            string question = GetOr<string>(help, "QuestionText", null);
            string found = GetOr<string>(help, "FoundText", null);
            if (question == null)
            {
                Note("INFO", "This build's Mira says the same in every room (no QuestionText; PR #37 is not in this tree)");
            }
            else if (level2)
            {
                Check(HasText(question, "coffee table") && !question.Contains("TV"), $"Level 2's question names the coffee table and no TV: '{question}'");
                Check(HasText(found, "coffee table") && !found.Contains("TV"), $"Level 2's answer names the coffee table and no TV: '{found}'");
            }
            else
            {
                Check(HasText(question, "next to the TV"), $"Level 1's question still names the coffee table next to the TV: '{question}'");
                Check(HasText(found, "next to the TV"), $"Level 1's answer still names the coffee table next to the TV: '{found}'");
            }

            // Ten originals missing. Level 2: one card from each of nine sets, and the last card of
            // the last set, which pr29's step 8 files by hand. Level 1: one card from each of ten
            // sets, each lying loose (a new game's last card can stand in a house of cards).
            // Everything else filed, every duplicate boxed.
            int keepCount = level2 ? 9 : 10;
            CardSetDefinition lastSet = catalog.Sets.LastOrDefault(s => s != null && s.CountsTowardCollection && s.CardCount > 0);
            Cheats cheats = AddCheats();
            if (!Check(cheats != null && lastSet != null, $"Cheats ready; last counting set {lastSet?.SetId}"))
            {
                EndStep();
                yield break;
            }

            var keep = new List<CardRef>();
            foreach (CardSetDefinition set in catalog.Sets)
            {
                if (keep.Count >= keepCount)
                    break;
                if (set == null || !set.CountsTowardCollection || (level2 && set == lastSet))
                    continue;

                for (int slot = 0; slot < set.CardCount; slot++)
                {
                    var wanted = new CardRef(set.SetId, slot + 1);
                    if (album.GetPlacement(set.SetId, slot).IsValid)
                        continue;

                    Card lying = FindCard(wanted, includeHeld: false);
                    if (lying == null || !IsLooseCard(lying))
                        continue;

                    keep.Add(wanted);
                    break;
                }
            }

            Check(keep.Count == keepCount, $"{keepCount} cards left out, one from each of {keepCount} sets, each lying loose with its slot empty: {string.Join(", ", keep)}");

            EpilogueCard epilogue = FinalCardInRoom();
            Vector3 epilogueBefore = epilogue != null ? epilogue.transform.position : Vector3.zero;
            int lastSlot = lastSet.CardCount - 1;
            double t0 = Now;
            string setUpFailed = null;
            try
            {
                var sceneCards = (Dictionary<CardRef, Card>)Call(cheats, "BuildSceneCards");
                foreach (CardSetDefinition set in catalog.Sets)
                {
                    if (set == null || !set.CountsTowardCollection)
                        continue;

                    for (int slot = 0; slot < set.CardCount; slot++)
                    {
                        if (level2 && set == lastSet && slot == lastSlot)
                        {
                            if (album.GetPlacement(set.SetId, slot).IsValid)
                                album.Take(set.SetId, slot);
                            continue;
                        }

                        if (!keep.Contains(new CardRef(set.SetId, slot + 1)))
                            Call(cheats, "FileCorrect", set.SetId, slot, sceneCards);
                    }
                }

                object boxed = Call(cheats, "BoxDuplicatesTo", int.MaxValue);
                Note("TIMING", $"Filing all but ten and boxing the duplicates took {Now - t0:0.0} s ({boxed} in the boxes)");
            }
            catch (Exception e)
            {
                setUpFailed = $"{(e.InnerException ?? e).GetType().Name}: {(e.InnerException ?? e).Message}";
            }

            if (!Check(setUpFailed == null, $"Ten missing cards set up{(setUpFailed == null ? "" : " - threw " + setUpFailed)}"))
            {
                EndStep();
                yield break;
            }

            yield return Sleep(2f);

            int missing = stats.TotalCards - stats.CorrectlyPlacedCards;
            List<Card> loose = FindAll<Card>().Where(IsLooseCard).ToList();
            Note("INFO", $"Stats {stats.CorrectlyPlacedCards} / {stats.TotalCards}: {missing} missing; {loose.Count} loose in the room: " +
                         string.Join(", ", loose.Select(c => CardRef.From(c.Identity).ToString())));
            int wantedMissing = level2 ? keep.Count + 1 : keep.Count;
            Check(missing == wantedMissing, $"{wantedMissing} cards missing ({missing})");
            Check(loose.Count == missing, $"The cards lying loose are the missing ones ({loose.Count} loose, {missing} missing)");
            if (!Check(help.CanHelp, $"Mira offers her help with {missing} missing (up to 10)"))
            {
                EndStep();
                yield break;
            }

            string original = LocalizationSettings.SelectedLocale?.Identifier.Code;
            if (level2)
            {
                List<Letter> letters = FindAll<Letter>().Where(l => CoffeeTableLetters.Contains(l.Id.ToString())).ToList();
                Note("INFO", "Coffee table letters: " + string.Join("; ", letters.Select(l => $"{l.name} ({l.Id}) active {l.gameObject.activeSelf} at {F(l.transform.position)}")));
                Check(letters.Count == 2, $"Both coffee table letters are in the scene ({letters.Count})");
                var wasActive = letters.ToDictionary(l => l, l => l.gameObject.activeSelf);

                // The mira plan asks her again in more languages: a second ask gathers the same cards
                // from where the first one left them, and must lay them out the same way.
                bool everyLanguage = MiraPlan;

                // a) The two letters still unread on the coffee table: every card goes to the rug.
                foreach (Letter letter in letters)
                    letter.gameObject.SetActive(true);
                int[] toRug = spots.Select((s, i) => i == spots.Count - 1 ? loose.Count : 0).ToArray();
                foreach (string lang in everyLanguage ? new[] { "en", "ru" } : new[] { "en" })
                {
                    yield return SetLanguage(lang);
                    yield return AskMira("unread", lang, loose, spots, toRug, question, found, full: lang == "en");
                }

                // b) Both letters read: two grids on the coffee table, filled in order, the rug left empty.
                foreach (Letter letter in letters)
                    letter.gameObject.SetActive(false);
                int[] fill = ExpectedFill(spots, loose.Count);
                foreach (string lang in everyLanguage ? new[] { "pl", "es" } : new[] { "pl" })
                {
                    yield return SetLanguage(lang);
                    yield return AskMira("read", lang, loose, spots, fill, question, found, full: lang == "pl");
                }

                // c) The mira plan: both popups in every other language, the cards laid out again each time.
                if (everyLanguage)
                {
                    foreach (string lang in LocalesArg(AllLocales).Where(c => c != "en" && c != "ru" && c != "pl" && c != "es"))
                    {
                        yield return SetLanguage(lang);
                        yield return AskMira("read", lang, loose, spots, fill, question, found, full: false);
                    }
                }

                foreach (KeyValuePair<Letter, bool> kv in wasActive)
                    kv.Key.gameObject.SetActive(kv.Value);
            }
            else
            {
                // Level 1, one spot: every card on the coffee table by the TV, asked in every
                // language the run names (en first, with the room shots).
                int[] all = ExpectedFill(spots, loose.Count);
                foreach (string lang in LocalesArg(AllLocales))
                {
                    yield return SetLanguage(lang);
                    yield return AskMira("L1", lang, loose, spots, all, question, found, full: lang == "en");
                }
            }

            if (!string.IsNullOrEmpty(original))
                yield return SetLanguage(original);

            if (epilogue != null)
                Check((epilogue.transform.position - epilogueBefore).magnitude < 0.001f && !epilogue.IsReleased,
                    $"Mira leaves the waiting final card where it is ({F(epilogueBefore)} -> {F(epilogue.transform.position)}, released {epilogue.IsReleased})");

            EndStep();
        }

        /// <summary>How many cards each spot takes, filled in order up to its capacity; the last takes the rest.</summary>
        private static int[] ExpectedFill(List<MissingCardsDropSpot> spots, int count)
        {
            var fill = new int[spots.Count];
            int left = count;
            for (int i = 0; i < spots.Count && left > 0; i++)
            {
                int capacity = GetOr(spots[i], "Capacity", 0);
                int take = i == spots.Count - 1 || capacity <= 0 ? left : Mathf.Min(capacity, left);
                fill[i] = take;
                left -= take;
            }

            return fill;
        }

        /// <summary>The mira plan: Mira's help on its own, asked in every language.</summary>
        private static bool MiraPlan =>
            string.Equals(SessionState.GetString(KeyPlan, string.Empty).Trim(), "mira", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// How each language says "or right in front of it" in level 2's two Mira texts (PR #37 at
        /// 6796fb76): the cards can end up on the rug in front of the table, and the text says so.
        /// </summary>
        private static readonly Dictionary<string, string> MiraInFront = new Dictionary<string, string>
        {
            { "en", "in front of it" },
            { "pl", "przed nim" },
            { "de", "direkt davor" },
            { "es", "delante de ella" },
            { "fr", "juste devant" },
            { "it", "l\u00EC davanti" },
            { "ja", "\u3059\u3050\u524D" },
            { "nl", "vlak voor" },
            { "pt-BR", "logo \u00E0 frente dela" },
            { "pt-PT", "mesmo \u00E0 frente dela" },
            { "ru", "\u043F\u0435\u0440\u0435\u0434 \u043D\u0438\u043C" },
            { "tr", "hemen \u00F6n\u00FCne" },
            { "zh", "\u8336\u51E0\u524D" },
        };

        /// <summary>
        /// Level 2's text names the rug too ("or right in front of it"): a check in the mira plan,
        /// which runs on a tree that has the wording, and a note elsewhere.
        /// </summary>
        private static void CheckMiraNamesTheRug(string shown, string lang, string what)
        {
            if (RoomLevel != GameLevels.Second || !MiraInFront.TryGetValue(lang, out string words))
                return;

            bool names = shown.Contains(words);
            if (MiraPlan)
                Check(names, $"{what} also names the place in front of the table ('{words}')");
            else
                Note("INFO", $"{what} {(names ? "names" : "does not name")} the place in front of the table ('{words}')");
        }

        /// <summary>
        /// The popup's message as laid out: auto-size shrinks a text only when it does not fit, so a
        /// message drawn smaller than its full size, or cut, did not fit its box.
        /// </summary>
        private static void CheckPopupMessageSize(ConfirmationPopupView popup, string what)
        {
            TMP_Text body = popup != null ? GetOr<TMP_Text>(popup, "descriptionText", null) : null;
            if (body == null)
            {
                Note("INFO", $"{what}: the popup has no message text to measure");
                return;
            }

            body.ForceMeshUpdate();
            float fullSize = body.enableAutoSizing ? body.fontSizeMax : body.fontSize;
            float size = body.fontSize;
            int lines = body.textInfo != null ? body.textInfo.lineCount : -1;
            bool cut = body.isTextOverflowing || body.isTextTruncated;
            Rect box = body.rectTransform.rect;
            float room = box.height - body.margin.y - body.margin.w;
            string state = $"size {size:0.##} of {fullSize:0.##}{(body.enableAutoSizing ? " (auto-size)" : "")}, {lines} line(s), " +
                           $"{body.renderedHeight:0.#} px tall in {room:0.#} px of room (box {box.width:0.#}x{box.height:0.#}), " +
                           $"font {(body.font != null ? body.font.name : "none")}, cut {cut}";
            Note("FIT", $"{what}: {state}; lines '{string.Join("' / '", RenderedLines(body))}'");
            Check(!cut && size >= fullSize - 0.05f, $"{what} is whole at its full size: {state}");
        }

        /// <summary>A text as PopupTexts lists it: line breaks written out as \n.</summary>
        private static string AsListed(string text) => (text ?? string.Empty).Replace("\n", "\\n");

        /// <summary>The message's lines as drawn, each from its first character to its last.</summary>
        private static List<string> RenderedLines(TMP_Text body)
        {
            var lines = new List<string>();
            TMP_TextInfo info = body != null ? body.textInfo : null;
            if (info == null)
                return lines;

            for (int l = 0; l < info.lineCount && l < info.lineInfo.Length; l++)
            {
                TMP_LineInfo line = info.lineInfo[l];
                int first = Mathf.Max(0, line.firstCharacterIndex);
                int last = Mathf.Min(info.characterCount - 1, line.lastCharacterIndex);
                var chars = new List<char>();
                for (int c = first; c <= last; c++)
                    chars.Add(info.characterInfo[c].character);
                lines.Add(new string(chars.ToArray()).Trim());
            }

            return lines;
        }

        /// <summary>
        /// A translation that puts the count after a line break of its own (ja and zh, PR #39) has
        /// it drawn whole on the last line, not broken inside a word.
        /// </summary>
        private static void CheckCountLine(ConfirmationPopupView popup, string found, int count, string what)
        {
            string pattern = found != null ? LocalizedText.Get(found) : null;
            if (string.IsNullOrEmpty(pattern) || pattern.IndexOf('\n') < 0)
                return;

            string text = LocalizedText.Format(found, count);
            string tail = text.Substring(text.LastIndexOf('\n') + 1).Trim();
            List<string> lines = RenderedLines(popup != null ? GetOr<TMP_Text>(popup, "descriptionText", null) : null);
            string last = lines.Count > 0 ? lines[lines.Count - 1] : "(no lines)";
            Check(last == tail, $"{what}: the count stands whole on its own last line ('{last}', expected '{tail}'; {lines.Count} line(s))");
        }

        /// <summary>
        /// Pause, Settings, "Ask Mira", yes; then where the cards went, how they lie, whether every
        /// one of them can be aimed at, and shots (full: popups at two sizes and the room shots).
        /// </summary>
        private static IEnumerator AskMira(string label, string lang, List<Card> cards, List<MissingCardsDropSpot> spots, int[] expected,
            string question, string found, bool full = true)
        {
            string tag = $"[{label}/{lang}]";
            Vector2Int[] popupSizes = full
                ? new[] { new Vector2Int(1280, 800), new Vector2Int(1920, 1080) }
                : new[] { new Vector2Int(1280, 800) };

            yield return OpenPause();
            PauseView pause = FindAny<PauseView>();
            if (!Check(pause != null && pause.IsShown, $"{tag} Pause menu open"))
                yield break;

            Click(GetOr<VButton>(pause, "settingsButton", null));
            SettingsView settings = null;
            yield return Wait(() => (settings = FindAll<SettingsView>().FirstOrDefault(v => v.IsShown)) != null, 8, "settings shown");
            if (!Check(settings != null, $"{tag} Settings open over the pause menu"))
            {
                yield return LeaveSettingsAndPause(null, pause);
                yield break;
            }

            yield return Sleep(0.8f);
            VButton ask = GetOr<VButton>(settings, "missingCardsButton", null);
            if (!Check(ask != null && ask.gameObject.activeInHierarchy && ask.interactable, $"{tag} Settings offer Mira's help"))
            {
                yield return LeaveSettingsAndPause(settings, pause);
                yield break;
            }

            ScrollRect scroll = GetOr<ScrollRect>(settings, "settingsScrollRect", null);
            if (scroll != null)
            {
                scroll.verticalNormalizedPosition = 0f;
                Canvas.ForceUpdateCanvases();
            }

            yield return Sleep(0.4f);
            yield return Shot($"mira_row_{lang}", new Vector2Int(1280, 800));

            Check(Click(ask), $"{tag} Clicked 'Ask Mira'");
            ConfirmationPopupView popup = null;
            yield return Wait(() => (popup = ShownPopup()) != null, 8, "Mira's question");
            if (!Check(popup != null, $"{tag} Mira asks first"))
            {
                yield return LeaveSettingsAndPause(settings, pause);
                yield break;
            }

            yield return Sleep(0.6f);
            string asked = PopupTexts(popup);
            if (question != null)
                Check(asked.Contains(AsListed(LocalizedText.Get(question))), $"{tag} The question is this room's own: {asked}");
            if (lang == "en" && RoomLevel == GameLevels.Second)
                Check(asked.Contains("coffee table") && !asked.Contains("TV"), $"{tag} In English it names the coffee table and no TV");
            else if (lang == "en")
                Check(asked.Contains("coffee table next to the TV"), $"{tag} In English it names the coffee table next to the TV");
            CheckMiraNamesTheRug(asked, lang, $"{tag} The question");
            CheckPopupMessageSize(popup, $"{tag} The question's text");
            yield return Shot($"mira_question_{label}_{lang}", popupSizes);

            var before = cards.Where(c => c != null).ToDictionary(c => c, c => c.transform.position);
            Check(Click(PopupButton(popup, "confirm")), $"{tag} Answered yes");
            string title = LocalizedText.Get("Mira searched the room");
            ConfirmationPopupView answer = null;
            yield return Wait(() => (answer = ShownPopup()) != null && PopupTexts(answer).Contains(title), 10, "Mira's answer");
            if (Check(_lastWaitOk && answer != null, $"{tag} Mira answers"))
            {
                yield return Sleep(0.6f);
                string said = PopupTexts(answer);
                if (found != null)
                {
                    string expectedFound = AsListed(LocalizedText.Format(found, cards.Count));
                    Check(said.Contains(expectedFound), $"{tag} The answer is this room's own with the count: {said} (expected '{expectedFound}')");
                }

                CheckMiraNamesTheRug(said, lang, $"{tag} The answer");
                CheckPopupMessageSize(answer, $"{tag} The answer's text");
                CheckCountLine(answer, found, cards.Count, $"{tag} The answer");
                yield return Shot($"mira_found_{label}_{lang}", popupSizes);
                Click(PopupButton(answer, "confirm"));
                yield return Wait(() => !answer.IsShown || GetOr(answer, "_answered", false), 6, "answer closed", quiet: true);
            }

            yield return LeaveSettingsAndPause(settings, pause);
            yield return Sleep(1f);

            int moved = before.Count(kv => kv.Key != null && (kv.Key.transform.position - kv.Value).magnitude > 0.002f);
            Note("INFO", $"{tag} {moved} of {before.Count} cards moved");

            var counts = new int[spots.Count];
            var elsewhere = new List<string>();
            foreach (Card card in cards.Where(c => c != null))
            {
                int best = -1;
                float bestDistance = float.MaxValue;
                // In 3D: the rug lies right in front of the table, so along the floor a rug card in
                // the row nearest the table can be as close to a table spot as to the rug's own.
                for (int i = 0; i < spots.Count; i++)
                {
                    float d = Vector3.Distance(card.transform.position, spots[i].transform.position);
                    if (d < bestDistance)
                    {
                        bestDistance = d;
                        best = i;
                    }
                }

                if (best >= 0 && bestDistance < 0.35f && Mathf.Abs(card.transform.position.y - spots[best].transform.position.y) < 0.05f)
                    counts[best]++;
                else
                    elsewhere.Add($"{CardRef.From(card.Identity)} at {F(card.transform.position)}");
            }

            string per = string.Join(", ", spots.Select((s, i) => $"{s.name} {counts[i]}"));
            Check(counts.SequenceEqual(expected) && elsewhere.Count == 0,
                $"{tag} Cards per spot: {per} (expected {string.Join("/", expected)}){(elsewhere.Count == 0 ? "" : "; elsewhere: " + string.Join("; ", elsewhere))}");

            int notFlat = cards.Count(c => c != null && Vector3.Dot(c.transform.forward, Vector3.up) < 0.95f);
            Check(notFlat == 0, $"{tag} Every gathered card lies flat, face up ({notFlat} not)");

            var gaps = new List<string>();
            foreach (Card card in cards.Where(c => c != null))
            {
                Collider collider = card.GetComponent<Collider>();
                if (collider == null)
                    continue;

                Bounds b = collider.bounds;
                RaycastHit floor = Physics.RaycastAll(b.center + Vector3.up * 0.3f, Vector3.down, 1.5f, ~0, QueryTriggerInteraction.Ignore)
                    .OrderBy(h => h.distance)
                    .FirstOrDefault(h => h.collider != null && h.point.y <= b.max.y + 0.002f && h.collider.GetComponentInParent<Card>() == null);
                if (floor.collider == null)
                {
                    gaps.Add($"{CardRef.From(card.Identity)} over nothing");
                    continue;
                }

                float gap = b.min.y - floor.point.y;
                if (gap < -0.004f || gap > 0.01f)
                    gaps.Add($"{CardRef.From(card.Identity)} {gap * 1000f:0} mm above '{floor.collider.name}'");
            }

            Check(gaps.Count == 0, $"{tag} Every gathered card rests on the surface under it{(gaps.Count == 0 ? "" : ": " + string.Join("; ", gaps))}");

            // Every gathered card, not one per spot: the player has to be able to pick up each of
            // them, with the mouse (a pick ray from a free spot at eye height reaches it; another
            // card in the way only means that one comes first) and with a pad (within the
            // camera's tilt, the card itself the first thing on the ray).
            Camera cam = MainCamera();
            float eyeY = cam != null ? cam.transform.position.y : 0f;
            var mouseFrom = new Dictionary<Card, Vector3>();
            var noMouse = new List<string>();
            var noPad = new List<string>();
            var padReach = new List<float>();
            foreach (Card card in cards.Where(c => c != null))
            {
                Collider[] own = card.GetComponentsInChildren<Collider>(true);
                Vector3? seen = FindViewpoint(card.transform.position, eyeY, own, out string why);
                if (seen.HasValue)
                    mouseFrom[card] = seen.Value;
                else
                    noMouse.Add($"{CardRef.From(card.Identity)} at {F(card.transform.position)} ({why})");

                if (cam == null)
                    continue;

                Vector3? pad = PadSpotFor(card, cam, out Vector3 padPoint, out string padWhy);
                if (pad.HasValue)
                    padReach.Add(HorizontalDistance(pad.Value, padPoint));
                else
                    noPad.Add($"{CardRef.From(card.Identity)} at {F(card.transform.position)} ({padWhy})");
            }

            int total = cards.Count(c => c != null);
            Check(noMouse.Count == 0, $"{tag} The mouse can aim at all {total} gathered cards from a free spot at eye height" +
                                      (noMouse.Count == 0 ? "" : $"; {noMouse.Count} not: " + string.Join("; ", noMouse)));
            if (cam != null)
                Check(noPad.Count == 0, $"{tag} A pad can aim at all {total} gathered cards" +
                                        (padReach.Count == 0 ? "" : $" (from {padReach.Min():0.00}..{padReach.Max():0.00} m away)") +
                                        (noPad.Count == 0 ? "" : $"; {noPad.Count} not: " + string.Join("; ", noPad)));

            if (!full)
                yield break;

            // The room shots: each used spot from where the player stands, and the whole layout
            // from above at an angle.
            var used = new List<Vector3>();
            for (int i = 0; i < spots.Count; i++)
            {
                if (counts[i] == 0)
                    continue;

                Vector3 centre = spots[i].transform.position;
                used.Add(centre);
                Card middle = cards.Where(c => c != null).OrderBy(c => HorizontalDistance(c.transform.position, centre)).FirstOrDefault();
                if (middle != null && mouseFrom.TryGetValue(middle, out Vector3 eye))
                    PlaceShot($"mira_{label}_{lang}_eye_{spots[i].name}", eye, centre);
            }

            if (used.Count > 0)
            {
                Vector3 mid = used.Aggregate(Vector3.zero, (a, b) => a + b) / used.Count;
                Vector3 table = spots.Take(Mathf.Max(1, spots.Count - 1)).Select(s => s.transform.position).Aggregate(Vector3.zero, (a, b) => a + b) / Mathf.Max(1, spots.Count - 1);
                Vector3 look = (mid + table) * 0.5f;
                PlaceShot($"mira_{label}_{lang}_from_above", look + new Vector3(0.15f, 0.95f, -0.15f), look);
            }
        }

        private static IEnumerator LeaveSettingsAndPause(SettingsView settings, PauseView pause)
        {
            if (settings != null && settings.IsShown)
            {
                Click(GetOr<VButton>(settings, "closeButton", null));
                yield return Sleep(0.6f);
                ConfirmationPopupView popup = ShownPopup();
                if (popup != null)
                {
                    Note("INFO", $"Closing settings asked: {PopupTexts(popup)}");
                    Click(PopupButton(popup, "confirm"));
                }

                yield return Wait(() => !settings.IsShown, 6, "settings closed", quiet: true);
            }

            if (pause != null)
            {
                yield return Wait(() => pause.IsShown, 5, "pause menu back", quiet: true);
                if (pause.IsShown)
                    pause.Close();
                yield return Wait(() => !pause.IsShown, 5, "pause closed", quiet: true);
            }

            yield return Sleep(0.6f);
        }

        /// <summary>Level 1 keeps the old wording (the TV) and its one spot.</summary>
        private static void NoteMirasWording(string where)
        {
            IMissingCardsHelp help = SceneResolve<IMissingCardsHelp>() ?? Resolve<IMissingCardsHelp>();
            int spots = FindAll<MissingCardsDropSpot>().Count(s => s.isActiveAndEnabled);
            string question = help != null ? GetOr<string>(help, "QuestionText", null) : null;
            Note("INFO", $"{where}: Mira's help offered {help?.CanHelp}, {spots} drop spot(s), question '{question ?? "(one text for every room in this build)"}'");
            if (question != null && RoomLevel == GameLevels.First)
                Check(question.Contains("next to the TV") && spots == 1, $"{where}: Mira still leaves the cards on the coffee table next to the TV, on one spot ({spots})");
        }

        // =========================================================================================
        // pr29 2b: the upgrades screen at 1280x800 (the last row whole, its dash drawn)
        // =========================================================================================

        private static IEnumerator UpgradesGlance()
        {
            BeginStep("2b", "Upgrades screen, top and bottom, at 1280x800 and 1920x1080");
            IGameplayPanels panels = SceneResolve<IGameplayPanels>();
            if (!Check(panels != null, "Gameplay panels found"))
            {
                EndStep();
                yield break;
            }

            string original = LocalizationSettings.SelectedLocale?.Identifier.Code;
            var sizes = new[] { new Vector2Int(1280, 800), new Vector2Int(1920, 1080) };
            foreach (string code in new[] { "pl", "en" })
            {
                yield return SetLanguage(code);
                panels.ToggleUpgrades();
                UpgradesView view = null;
                yield return Wait(() => (view = FindAll<UpgradesView>().FirstOrDefault(v => v.IsShown)) != null, 5, "upgrades shown");
                if (!Check(view != null, $"[{code}] Upgrades screen shown"))
                    continue;

                yield return Sleep(0.8f);
                CheckNoRawText(view.gameObject, $"upgrades [{code}]");
                yield return Shot($"upgrades_{code}", sizes);
                ScrollRect scroll = view.GetComponentInChildren<ScrollRect>(true);
                if (scroll != null)
                {
                    scroll.verticalNormalizedPosition = 0f;
                    Canvas.ForceUpdateCanvases();
                    yield return Sleep(0.4f);
                    yield return Shot($"upgrades_bottom_{code}", sizes);
                    scroll.verticalNormalizedPosition = 1f;
                }

                panels.ToggleUpgrades();
                yield return Wait(() => !view.IsShown, 5, "upgrades closed", quiet: true);
                yield return Sleep(0.4f);
            }

            if (!string.IsNullOrEmpty(original))
                yield return SetLanguage(original);
            EndStep();
        }

        // =========================================================================================
        // settingsfit: Settings from the menu in every language, and the key row naming both skills
        // =========================================================================================

        private static IEnumerator SettingsFitSession()
        {
            yield return BootStep("1");
            yield return Guarded(SettingsFitAll, "2", "Settings in every language, every tab, and the Muscle memory / Clean sweep key row");
        }

        private static IEnumerator SettingsFitAll()
        {
            BeginStep("2", "Settings in every language, every tab, and the Muscle memory / Clean sweep key row");
            string original = LocalizationSettings.SelectedLocale?.Identifier.Code;
            List<string> codes = LocalesArg(AllLocales).ToList();
            if (codes.Remove("en"))
                codes.Insert(0, "en");

            Vector2Int[] sizes = string.IsNullOrWhiteSpace(Arg("-claudeRes"))
                ? new[] { new Vector2Int(1280, 800), new Vector2Int(1920, 1080) }
                : ShotSizes();

            foreach (string code in codes)
            {
                yield return SetLanguage(code);
                yield return Wait(MenuReady, 20, "menu ready", quiet: true);
                yield return UiSettings(code, sizes, inRoom: false);
                yield return Wait(MenuReady, 20, "menu ready", quiet: true);
                yield return KeyRowFits(code);
                yield return Wait(MenuReady, 20, "menu ready", quiet: true);
            }

            if (!string.IsNullOrEmpty(original))
                yield return SetLanguage(original);
            EndStep();
        }

        private static IEnumerator KeyRowFits(string code)
        {
            yield return ClickMenuCard(MainMenuAction.Settings, () => FindAll<SettingsView>().Any(v => v.IsShown));
            SettingsView settings = null;
            yield return Wait(() => (settings = FindAll<SettingsView>().FirstOrDefault(v => v.IsShown)) != null, 8, "settings shown");
            if (!Check(settings != null, $"[{code}] Settings open for the key rows"))
                yield break;

            yield return Sleep(0.6f);
            string wanted = LocalizedText.Get("Muscle memory / Clean sweep");
            foreach (string tabName in new[] { "inputTab", "gamepadTab" })
            {
                var tab = GetOr<SettingsTabButton>(settings, tabName, null);
                if (tab == null || !tab.gameObject.activeInHierarchy)
                {
                    Note("INFO", $"[{code}] {tabName} not shown");
                    continue;
                }

                if (!Click(tab.Button))
                    TryCall(settings, "SelectTab", Array.IndexOf(SettingsTabs, tabName));
                yield return Sleep(0.6f);

                List<TMP_Text> rows = settings.GetComponentsInChildren<TMP_Text>(false).Where(t => t.text == wanted).ToList();
                if (!Check(rows.Count > 0, $"[{code}] {tabName}: a key row reads '{wanted}'"))
                    continue;

                foreach (TMP_Text label in rows)
                {
                    label.ForceMeshUpdate();
                    float room = label.rectTransform.rect.width - label.margin.x - label.margin.z;
                    Check(!label.isTextTruncated && !label.isTextOverflowing && label.textInfo.lineCount == 1,
                        $"[{code}] {tabName}: '{wanted}' fits its row on one line ({label.preferredWidth:0} px wanted, {room:0} px of text room, " +
                        $"size {label.fontSize:0.#}, lines {label.textInfo.lineCount}, truncated {label.isTextTruncated})");
                }

                ScrollRect scroll = rows[0].GetComponentInParent<ScrollRect>();
                if (scroll != null)
                {
                    RectTransform viewport = scroll.viewport != null ? scroll.viewport : (RectTransform)scroll.transform;
                    for (int step = 10; step >= 0; step--)
                    {
                        scroll.verticalNormalizedPosition = step / 10f;
                        Canvas.ForceUpdateCanvases();
                        if (FullyInside(rows[0].rectTransform, viewport))
                            break;
                    }
                }

                yield return Sleep(0.3f);
                yield return Shot($"keyrow_{tabName.Replace("Tab", "")}_{code}", new Vector2Int(1280, 800));
                if (scroll != null)
                    scroll.verticalNormalizedPosition = 1f;
            }

            Click(GetOr<VButton>(settings, "closeButton", null));
            yield return Sleep(0.6f);
            ConfirmationPopupView popup = ShownPopup();
            if (popup != null)
            {
                Check(false, $"[{code}] Closing untouched settings asked: {PopupTexts(popup)}");
                Click(PopupButton(popup, "confirm"));
            }

            yield return Wait(() => !settings.IsShown, 6, "settings closed");
            yield return Sleep(0.4f);
        }
    }
}
