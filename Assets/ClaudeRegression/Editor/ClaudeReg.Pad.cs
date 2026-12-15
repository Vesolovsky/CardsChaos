using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CardsChaos.Cards;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.UI;
using Vesolovsky.Core.Services;
using Vesolovsky.Core.Services.Input;
using Vesolovsky.Core.Services.Settings;
using Vesolovsky.Core.UISystem.UIComponents;
using Vesolovsky.Game.CommonUI;
using Vesolovsky.Game.Services.Hud;
using Vesolovsky.Game.Utils;
using Vesolovsky.Game.Views;
using Vesolovsky.Game.Views.Album;
using Object = UnityEngine.Object;

namespace ClaudeRegression
{
    /// <summary>
    /// The "pad" plan, on a new level 1 game: the Steam Deck work still holds after everything that
    /// came after it. A virtual pad moves the game onto it (prompts, crosshair), walks and turns the
    /// camera, picks cards up with the trigger, works the hand and the close-up, opens and backs out
    /// of every panel, and the mouse and keyboard keep working alongside it (Valve's "simultaneous
    /// gamepad and mouse input"). Last, the game is told it runs on a Deck: Deck glyphs everywhere
    /// and the Deck's default quality level.
    /// </summary>
    public static partial class ClaudeReg
    {
        private static Gamepad _pad;

        private static IEnumerator PadSession()
        {
            yield return BootStep("1");
            yield return Guarded(() => NewGameStep("2", "pad.slot"), "2", "New Game in an empty slot (Classic)");
            yield return Guarded(PadScheme, "3", "Pad picked up: scheme, prompts, crosshair");
            yield return Guarded(PadWalkLook, "4", "Pad: walking and turning");
            yield return Guarded(PadPickup, "5", "Pad: picking cards up with the trigger");
            yield return Guarded(PadHand, "6", "Pad: hand, close-up, back, throw");
            yield return Guarded(PadPanels, "7", "Pad: album, upgrades, wheel, pause");
            yield return Guarded(PadMixed, "8", "Mouse and keyboard alongside the pad");
            yield return Guarded(PadDeck, "9", "As on a Steam Deck: glyphs and default quality");
            yield return Guarded(PadLeave, "10", "Pad unplugged, back to the menu");
        }

        // =========================================================================================
        // The virtual pad
        // =========================================================================================

        private static Gamepad TestPad()
        {
            if (_pad == null || !_pad.added)
                _pad = InputSystem.AddDevice<Gamepad>("ClaudeRegPad");

            return _pad;
        }

        private static void QueuePad(Vector2 leftStick, Vector2 rightStick, float leftTrigger, float rightTrigger, params GamepadButton[] buttons)
        {
            var state = new GamepadState
            {
                leftStick = leftStick,
                rightStick = rightStick,
                leftTrigger = leftTrigger,
                rightTrigger = rightTrigger,
            };

            foreach (GamepadButton button in buttons)
                state = state.WithButton(button);

            InputSystem.QueueStateEvent(TestPad(), state);
        }

        private static void ReleasePad() => QueuePad(Vector2.zero, Vector2.zero, 0f, 0f);

        /// <summary>A short press of one button, the way a thumb does it.</summary>
        private static IEnumerator PadPress(GamepadButton button, int holdFrames = 3)
        {
            QueuePad(Vector2.zero, Vector2.zero, 0f, 0f, button);
            yield return Frames(holdFrames);
            ReleasePad();
            yield return Frames(3);
        }

        private static IEnumerator PadTrigger(bool right)
        {
            QueuePad(Vector2.zero, Vector2.zero, right ? 0f : 1f, right ? 1f : 0f);
            yield return Frames(3);
            ReleasePad();
            yield return Frames(3);
        }

        /// <summary>A small push of the left stick: enough for the game to notice the pad, too short to walk anywhere.</summary>
        private static IEnumerator PadNudge()
        {
            QueuePad(new Vector2(0f, 0.6f), Vector2.zero, 0f, 0f);
            yield return Frames(2);
            ReleasePad();
            yield return Frames(3);
        }

        private static IEnumerator EnsurePadScheme(string why)
        {
            if (ActiveInputScheme.IsGamepad && ActiveInputScheme.ActiveGamepad == _pad)
                yield break;

            yield return PadNudge();
            yield return Wait(() => ActiveInputScheme.IsGamepad, 3, "scheme on the pad", quiet: true);
            Check(ActiveInputScheme.IsGamepad, $"Back on the pad ({why})");
        }

        /// <summary>Mouse travel well past the 6 px the game takes as "the hand moved to the mouse".</summary>
        private static IEnumerator MouseTravel(Vector2 from, Vector2 to, int steps = 4)
        {
            Vector2 step = (to - from) / Mathf.Max(1, steps);
            for (int i = 0; i <= steps; i++)
            {
                QueueMouse(Vector2.Lerp(from, to, i / (float)steps), false, i == 0 ? Vector2.zero : step);
                yield return Frames(1);
            }

            yield return Frames(2);
        }

        private static IEnumerator MouseClickAt(Vector2 position)
        {
            QueueMouse(position, true);
            yield return Frames(2);
            QueueMouse(position, false);
            yield return Frames(3);
        }

        private static string Devices() => string.Join(", ", InputSystem.devices.Select(d => $"{d.layout}{(d == _pad ? "*" : "")}"));

        // =========================================================================================
        // What the screen shows on a pad
        // =========================================================================================

        /// <summary>
        /// Every visible label that carries a button glyph actually draws it: rich text on, no raw
        /// "&lt;sprite" left in the drawn text, at least one sprite in the mesh.
        /// </summary>
        private static int CheckGlyphLabels(string where, string sheet = null)
        {
            int carrying = 0;
            var broken = new List<string>();
            var wrongSheet = new List<string>();

            foreach (TMP_Text text in FindAll<TMP_Text>())
            {
                if (text == null || !text.gameObject.activeInHierarchy || !IsVisible(text) || !GlyphText.CarriesGlyph(text.text))
                    continue;

                Canvas canvas = text.canvas;
                if (canvas == null || canvas.rootCanvas.renderMode == RenderMode.WorldSpace)
                    continue;

                carrying++;
                text.ForceMeshUpdate();
                string parsed = text.GetParsedText() ?? string.Empty;
                int sprites = 0;
                for (int i = 0; i < text.textInfo.characterCount && i < text.textInfo.characterInfo.Length; i++)
                {
                    if (text.textInfo.characterInfo[i].elementType == TMP_TextElementType.Sprite)
                        sprites++;
                }

                if (!text.richText || parsed.IndexOf("<sprite", StringComparison.OrdinalIgnoreCase) >= 0 || sprites == 0)
                    broken.Add($"{PathOf(text.transform)} '{Short(text.text)}' (rich text {text.richText}, sprites drawn {sprites})");

                if (sheet != null && text.text.IndexOf(sheet, StringComparison.Ordinal) < 0)
                    wrongSheet.Add($"{PathOf(text.transform)} '{Short(text.text)}'");
            }

            Check(broken.Count == 0, $"{where}: every label with a button glyph draws it ({carrying} labels){(broken.Count == 0 ? "" : ": " + string.Join(" | ", broken.Take(8)))}");
            if (sheet != null && carrying > 0)
                Check(wrongSheet.Count == 0, $"{where}: every glyph comes from the {sheet} sheet{(wrongSheet.Count == 0 ? "" : ": " + string.Join(" | ", wrongSheet.Take(8)))}");

            return carrying;
        }

        /// <summary>The crosshair is up exactly when it should be. Null when the cursor overlay cannot be read.</summary>
        private static void CheckCrosshair(bool expected, string where)
        {
            CustomCursor cursor = FindAny<CustomCursor>();
            if (cursor == null)
            {
                Note("INFO", $"{where}: no CustomCursor to read the crosshair from");
                return;
            }

            if (!GetOr(cursor, "_hasFocus", true))
            {
                Note("INFO", $"{where}: the cursor overlay sees no window focus in batchmode, so it draws nothing; crosshair not checked");
                return;
            }

            var crosshair = GetOr<RawImage>(cursor, "_crosshairImage", null);
            var pointer = GetOr<RawImage>(cursor, "_cursorImage", null);
            if (crosshair == null)
            {
                Note("INFO", $"{where}: this cursor has no crosshair texture");
                return;
            }

            Check(crosshair.enabled == expected,
                $"{where}: crosshair {(crosshair.enabled ? "shown" : "hidden")}, pointer {(pointer != null && pointer.enabled ? "shown" : "hidden")} (expected crosshair {(expected ? "shown" : "hidden")})");
        }

        private static bool IsUnder(GameObject child, Component root) =>
            child != null && root != null && child.transform.IsChildOf(root.transform);

        // =========================================================================================
        // 3. Scheme, prompts, crosshair
        // =========================================================================================

        private static IEnumerator PadScheme()
        {
            BeginStep("3", "Pad picked up: scheme, prompts, crosshair");
            yield return DismissLetters();
            yield return Wait(() => WorldInteractionLock.RoomIsLive, 30, "room live", quiet: true);
            yield return Sleep(1f);

            IInputActions input = Resolve<IInputActions>();
            if (!Check(input != null, "IInputActions is bound"))
            {
                Fatal("no input service");
                EndStep();
                yield break;
            }

            // The mouse first, the way a desktop player starts.
            TestMouse();
            yield return MouseTravel(new Vector2(200f, 200f), new Vector2(260f, 230f));
            string kmInteract = input.Display(GameInputActions.Interact);
            Note("INFO", $"Before the pad: scheme {ActiveInputScheme.Current}, Interact reads '{kmInteract}', devices: {Devices()}");
            Note("INFO", $"Deck detected on this machine: {SteamDeckDetector.IsSteamDeck} (GPU '{SystemInfo.graphicsDeviceName}')");

            TestPad();
            yield return PadNudge();
            yield return Wait(() => ActiveInputScheme.IsGamepad, 3, "scheme on the pad");
            if (!Check(ActiveInputScheme.IsGamepad, $"Pushing the pad's stick moves the game onto the pad (devices: {Devices()})"))
            {
                Fatal("the game never noticed the virtual pad (simulated input may not reach the game in batchmode)");
                EndStep();
                yield break;
            }

            Check(ActiveInputScheme.ActiveGamepad == _pad, "The pad in use is the one that was pushed");
            Check(!AimPoint.HasPointer && AimPoint.Screen == AimPoint.ScreenCentre, "On the pad the aim is the middle of the screen");

            yield return Sleep(0.5f);
            string padInteract = input.Display(GameInputActions.Interact);
            Note("INFO", $"On the pad: Interact '{padInteract}', Throw '{input.Display(GameInputActions.Throw)}', Album '{input.Display(GameInputActions.ToggleAlbum)}', " +
                         $"Upgrades '{input.Display(GameInputActions.ToggleUpgrades)}', Wheel '{input.Display(GameInputActions.ToggleSkillWheel)}', Pause '{input.Display(GameInputActions.Pause)}'");
            Check(padInteract != kmInteract && input.PathFor(GameInputActions.Interact, InputScheme.Gamepad).IndexOf("rightTrigger", StringComparison.OrdinalIgnoreCase) >= 0,
                $"Prompts follow the pad (Interact reads '{padInteract}', was '{kmInteract}' on the mouse)");
            Observe(GlyphText.CarriesGlyph(padInteract), "Interact is drawn as a button picture on the pad");

            int labels = CheckGlyphLabels("Room on the pad");
            Observe(labels > 0, $"{labels} label(s) in the room show a pad button");
            CheckCrosshair(true, "Room on the pad");
            yield return Shot("pad_room_hud");

            EndStep();
        }

        // =========================================================================================
        // 4. Walking and turning
        // =========================================================================================

        private static IEnumerator PadWalkLook()
        {
            BeginStep("4", "Pad: walking and turning");
            yield return EnsurePadScheme("walk");

            Camera cam = MainCamera();
            ICameraHeading heading = Resolve<ICameraHeading>();
            if (!Check(cam != null && heading != null, "Camera and heading found"))
            {
                EndStep();
                yield break;
            }

            float moved = 0f;
            foreach (Vector2 dir in new[] { Vector2.up, Vector2.down, Vector2.left, Vector2.right })
            {
                Vector3 before = cam.transform.position;
                QueuePad(dir * 0.9f, Vector2.zero, 0f, 0f);
                yield return Sleep(0.7f);
                ReleasePad();
                yield return Sleep(0.5f);
                moved = HorizontalDistance(before, cam.transform.position);
                Note("INFO", $"Left stick {dir}: moved {moved:0.00} m to {F(cam.transform.position)}");
                if (moved > 0.15f)
                    break;
            }

            Check(moved > 0.15f, $"The left stick walks the camera ({moved:0.00} m in 0.7 s)");
            Check(ActiveInputScheme.IsGamepad, "Still on the pad after walking");

            float yaw0 = heading.Heading;
            QueuePad(Vector2.zero, new Vector2(0.9f, 0f), 0f, 0f);
            yield return Sleep(0.5f);
            ReleasePad();
            yield return Frames(3);
            float turned = Mathf.Abs(Mathf.DeltaAngle(yaw0, heading.Heading));
            Check(turned > 5f, $"The right stick turns the camera ({turned:0.#}° in 0.5 s)");

            float pitch0 = cam.transform.eulerAngles.x;
            QueuePad(Vector2.zero, new Vector2(0f, -0.9f), 0f, 0f);
            yield return Sleep(0.4f);
            ReleasePad();
            yield return Frames(3);
            float tilted = Mathf.Abs(Mathf.DeltaAngle(pitch0, cam.transform.eulerAngles.x));
            Observe(tilted > 1f, $"The right stick tilts the camera ({tilted:0.#}°)");

            // Face roughly where we started, so the next step finds the same cards around.
            QueuePad(Vector2.zero, new Vector2(-0.9f, 0f), 0f, 0f);
            yield return Sleep(0.5f);
            ReleasePad();
            yield return Frames(3);

            EndStep();
        }

        // =========================================================================================
        // 5. Picking up with the trigger
        // =========================================================================================

        private sealed class PadAim
        {
            public Card Card;
            public Vector3 Eye;
            public Vector3 Point;
            public bool Moved;
        }

        /// <summary>
        /// Floor cards the pad can aim at: from where the camera stands if possible, otherwise from a
        /// free spot a step or two away at eye height (the camera is put there). The card must be the
        /// first thing on the pick ray and inside the tilt the camera allows.
        /// </summary>
        private static List<PadAim> PadTargets(Camera cam, LookRange look, CameraPanSettings pan, int max)
        {
            var result = new List<PadAim>();
            Vector3 eye = cam.transform.position;
            List<Card> cards = FloorCards().OrderBy(c => HorizontalDistance(c.transform.position, eye)).Take(80).ToList();

            foreach (Card card in cards)
            {
                if (result.Count >= max)
                    break;

                BoxCollider box = card.GetComponent<BoxCollider>();
                if (box == null)
                    continue;

                Vector3 point = TargetPoints(card, box)[0];
                if (TryAimFrom(eye, point, card, look, out _))
                {
                    result.Add(new PadAim { Card = card, Eye = eye, Point = point });
                    continue;
                }

                // A free spot near the card, at the camera's height.
                bool found = false;
                foreach (float distance in new[] { 0.9f, 1.3f, 1.8f })
                {
                    for (int k = 0; k < 8 && !found; k++)
                    {
                        float a = k * Mathf.PI / 4f;
                        Vector3 spot = new Vector3(point.x + Mathf.Cos(a) * distance, eye.y, point.z + Mathf.Sin(a) * distance);
                        if (pan != null && Physics.CheckSphere(spot, Mathf.Max(0.01f, pan.CollisionRadius), pan.CollisionMask.value, QueryTriggerInteraction.Ignore))
                            continue;

                        if (TryAimFrom(spot, point, card, look, out _))
                        {
                            result.Add(new PadAim { Card = card, Eye = spot, Point = point, Moved = true });
                            found = true;
                        }
                    }

                    if (found)
                        break;
                }
            }

            return result;
        }

        private static bool TryAimFrom(Vector3 eye, Vector3 point, Card card, LookRange look, out string why)
        {
            why = null;
            if (HorizontalDistance(eye, point) > 3.5f)
            {
                why = "far";
                return false;
            }

            float pitch = PitchTo(eye, point);
            if (pitch < look.Min - 0.5f || pitch > look.Max + 0.5f)
            {
                why = $"tilt {pitch:0.#}";
                return false;
            }

            if (!RayReaches(eye, point, card, GameLayers.WorldPick, out bool direct, out string blocker) || !direct)
            {
                why = blocker ?? "another card first";
                return false;
            }

            return true;
        }

        private static IEnumerator AimCamera(Camera cam, PadAim aim)
        {
            cam.transform.position = aim.Eye;
            Vector3 d = aim.Point - aim.Eye;
            float yaw = Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
            float pitch = PitchTo(aim.Eye, aim.Point);
            object look = Resolve<ICameraHeading>();
            TryCall(look, "SetPose", yaw, pitch);
            yield return Frames(3);
        }

        private static IEnumerator PadPickup()
        {
            BeginStep("5", "Pad: picking cards up with the trigger");
            yield return EnsurePadScheme("pickup");

            IInputActions input = Resolve<IInputActions>();
            CardHand hand = FindAny<CardHand>();
            Camera cam = MainCamera();
            CameraPanSettings pan = Resolve<CameraPanSettings>();
            InputAction interact = input?.Find(GameInputActions.Interact);
            if (!Check(hand != null && cam != null && interact != null, $"Hand, camera and Interact found (hand {hand != null}, camera {cam != null}, interact {interact != null})"))
            {
                Fatal("no hand or camera");
                EndStep();
                yield break;
            }

            EmptyHand(hand);
            LookRange look = ReadLookRange(cam);
            List<PadAim> targets = PadTargets(cam, look, pan, 8);
            Note("INFO", $"{targets.Count} card(s) to aim at ({targets.Count(t => !t.Moved)} from where the camera stood)");

            int fired = 0;
            Action<InputAction.CallbackContext> onPerformed = _ => fired++;
            interact.performed += onPerformed;
            int picked = 0, tried = 0;
            try
            {
                foreach (PadAim aim in targets)
                {
                    if (picked >= 3)
                        break;
                    if (aim.Card == null || aim.Card.IsHeld)
                        continue;

                    yield return AimCamera(cam, aim);
                    Ray centre = cam.ScreenPointToRay(new Vector3(cam.pixelWidth * 0.5f, cam.pixelHeight * 0.5f, 0f));
                    bool onCard = Physics.Raycast(centre, out RaycastHit hit, 50f, GameLayers.WorldPick, QueryTriggerInteraction.Collide)
                                  && hit.collider.GetComponentInParent<Card>() == aim.Card;
                    if (!onCard)
                    {
                        Note("INFO", $"Aim at {Describe(aim.Card)} from {F(aim.Eye)} did not put it under the crosshair; skipped");
                        continue;
                    }

                    int before = hand.Cards.Count;
                    int f0 = fired;
                    tried++;
                    yield return PadTrigger(right: true);
                    yield return Wait(() => hand.Cards.Count > before, 1f, "card in hand", quiet: true);

                    if (hand.Cards.Count > before && aim.Card.IsHeld)
                    {
                        picked++;
                        continue;
                    }

                    Check(false, $"Right trigger at {Describe(aim.Card)} from {F(aim.Eye)}: not picked up (Interact performed {fired - f0}, scheme {ActiveInputScheme.Current}, " +
                                 $"room live {WorldInteractionLock.RoomIsLive}, hand {hand.Cards.Count}/{hand.SlotCount})");
                    ShootNow($"pad_pick_failed_{picked}_{tried}", 1280, 800, cam, true);
                }
            }
            finally
            {
                interact.performed -= onPerformed;
            }

            Check(picked > 0 && picked == tried, $"The right trigger picks up the card under the crosshair ({picked} of {tried})");
            if (picked > 0)
                yield return Shot("pad_holding_cards", new Vector2Int(1280, 800));

            EndStep();
        }

        // =========================================================================================
        // 6. Hand, close-up, back, throw
        // =========================================================================================

        private static IEnumerator PadHand()
        {
            BeginStep("6", "Pad: hand, close-up, back, throw");
            yield return EnsurePadScheme("hand");

            CardHand hand = FindAny<CardHand>();
            ICardInspector inspector = SceneResolve<ICardInspector>() ?? Resolve<ICardInspector>();
            CardAlbumView album = RoomAlbum();
            if (!Check(hand != null && inspector != null && album != null, $"Hand, close-up and album found ({hand != null}, {inspector != null}, {album != null})"))
            {
                EndStep();
                yield break;
            }

            if (hand.Cards.Count < 2)
            {
                Observe(false, $"Hand, close-up and throw on the pad not tried: needs two cards in hand, has {hand.Cards.Count}");
                EndStep();
                yield break;
            }

            // The view button: a tap switches the hand between its pile and its fan.
            CardHandLayout layout0 = hand.Layout;
            yield return PadPress(GamepadButton.Select, 2);
            yield return Sleep(0.4f);
            Check(hand.Layout != layout0, $"A tap of View switches the hand ({layout0} -> {hand.Layout})");
            if (hand.Layout != layout0)
            {
                yield return PadPress(GamepadButton.Select, 2);
                yield return Sleep(0.4f);
            }

            // The shoulders carry a card across the hand.
            Card selected0 = hand.SelectedCard;
            yield return PadPress(GamepadButton.RightShoulder);
            yield return Sleep(0.3f);
            Check(hand.SelectedCard != selected0, $"RB steps the hand ({Describe(selected0)} -> {Describe(hand.SelectedCard)})");
            yield return PadPress(GamepadButton.LeftShoulder);
            yield return Sleep(0.3f);
            Check(hand.SelectedCard == selected0, $"LB steps it back ({Describe(hand.SelectedCard)})");

            // A opens the close-up on the selected card, A again turns it over, B leaves - and the
            // B that leaves must not also open the album (B is the album out in the room).
            yield return PadPress(GamepadButton.South);
            yield return Wait(() => inspector.IsInspecting, 3, "close-up open");
            if (Check(inspector.IsInspecting, "A opens the close-up on the card in hand"))
            {
                yield return Sleep(0.8f);
                bool back0 = GetOr(inspector, "_showingBack", false);
                Check(!back0, "The A that opened the close-up did not also turn the card over");
                yield return PadPress(GamepadButton.South);
                yield return Sleep(0.8f);
                bool back1 = GetOr(inspector, "_showingBack", false);
                Check(back1 != back0, $"A inside the close-up turns the card over (showing back {back1})");
                yield return Shot("pad_closeup", new Vector2Int(1280, 800));
                CheckGlyphLabels("Close-up on the pad");

                yield return PadPress(GamepadButton.East);
                yield return Wait(() => !inspector.IsInspecting, 3, "close-up closed");
                Check(!inspector.IsInspecting, "B leaves the close-up");
                yield return Sleep(0.6f);
                bool albumOpened = AlbumVm(album).IsOpen.Value;
                Check(!albumOpened, "The B that left the close-up did not also open the album");
                if (albumOpened)
                    yield return CloseAlbum(album);
            }

            // LT throws the selected card.
            int count = hand.Cards.Count;
            yield return PadTrigger(right: false);
            yield return Wait(() => hand.Cards.Count < count, 2, "card thrown", quiet: true);
            Check(hand.Cards.Count == count - 1, $"LT throws the selected card ({count} -> {hand.Cards.Count})");
            yield return Sleep(1f);

            EndStep();
        }

        // =========================================================================================
        // 7. Panels
        // =========================================================================================

        private static IEnumerator PadPanels()
        {
            BeginStep("7", "Pad: album, upgrades, wheel, pause");
            yield return EnsurePadScheme("panels");

            CardAlbumView album = RoomAlbum();
            ICardAlbumViewModel vm = album != null ? AlbumVm(album) : null;
            if (!Check(vm != null, "Room album found"))
            {
                EndStep();
                yield break;
            }

            // Album: B opens it, the d-pad walks the set list and turns pages, B closes it.
            yield return Sleep(0.4f);
            yield return PadPress(GamepadButton.East);
            yield return Wait(() => vm.IsOpen.Value, 3, "album open");
            if (Check(vm.IsOpen.Value, "B opens the album"))
            {
                yield return Wait(() => album.IsShown, 10, "album shown", quiet: true);
                yield return Sleep(1.2f);
                Observe(CustomCursor.ShowPointerOnGamepad, "The album draws its pad cursor");
                AlbumSetButton set0 = GetOr<AlbumSetButton>(album, "_openSet", null);
                yield return PadPress(GamepadButton.DpadDown);
                yield return Sleep(0.6f);
                AlbumSetButton set1 = GetOr<AlbumSetButton>(album, "_openSet", null);
                Check(set1 != null && set1 != set0, $"D-pad down opens the next set ({set0?.Set?.SetId ?? "none"} -> {set1?.Set?.SetId ?? "none"})");
                yield return PadPress(GamepadButton.DpadUp);
                yield return Sleep(0.6f);
                Observe(GetOr<AlbumSetButton>(album, "_openSet", null) == set0 || set0 == null, "D-pad up goes back");
                yield return PadPress(GamepadButton.DpadRight);
                yield return Sleep(0.8f);
                CheckGlyphLabels("Album on the pad");
                yield return Shot("pad_album", new Vector2Int(1280, 800));

                yield return PadPress(GamepadButton.East);
                yield return Wait(() => !vm.IsOpen.Value, 3, "album closed");
                Check(!vm.IsOpen.Value, "B closes the album");
                yield return Wait(() => !album.IsShown, 10, "album hidden", quiet: true);
                yield return Sleep(0.6f);
            }

            // Upgrades: X opens, B closes - and that B must not open the album.
            yield return PadPress(GamepadButton.West);
            UpgradesView upgrades = null;
            yield return Wait(() => (upgrades = FindAll<UpgradesView>().FirstOrDefault(v => v.IsShown)) != null, 4, "upgrades shown");
            if (Check(upgrades != null, "X opens the upgrades screen"))
            {
                yield return Sleep(1f);
                CheckGlyphLabels("Upgrades on the pad");
                Observe(EventSystem.current != null && IsUnder(EventSystem.current.currentSelectedGameObject, upgrades),
                    $"The pad has a focused element on the upgrades screen ({(EventSystem.current?.currentSelectedGameObject != null ? PathOf(EventSystem.current.currentSelectedGameObject.transform) : "none")})");
                yield return Shot("pad_upgrades", new Vector2Int(1280, 800));
                yield return PadPress(GamepadButton.East);
                yield return Wait(() => !upgrades.IsShown, 4, "upgrades closed");
                Check(!upgrades.IsShown, "B closes the upgrades screen");
                yield return Sleep(0.6f);
                Check(!vm.IsOpen.Value, "The B that closed the upgrades did not also open the album");
                if (vm.IsOpen.Value)
                    yield return CloseAlbum(album);
            }

            // The wheel: Y opens it, B closes it.
            IHudWheel wheel = SceneResolve<IHudWheel>() ?? Resolve<IHudWheel>();
            if (wheel == null)
            {
                Note("INFO", "No IHudWheel in this room");
            }
            else
            {
                // The wheel is up for exactly as long as Y is held (HudWheel.TickOpen), so Y stays
                // down through the checks; B while it is still down cancels, letting go closes.
                yield return Sleep(0.4f);
                QueuePad(Vector2.zero, Vector2.zero, 0f, 0f, GamepadButton.North);
                yield return Wait(() => wheel.IsOpen, 3, "wheel open");
                if (Check(wheel.IsOpen, "Holding Y opens the HUD wheel"))
                {
                    yield return Sleep(0.8f);
                    CheckGlyphLabels("Wheel on the pad");
                    yield return Shot("pad_wheel", new Vector2Int(1280, 800));
                    QueuePad(Vector2.zero, Vector2.zero, 0f, 0f, GamepadButton.North, GamepadButton.East);
                    yield return Frames(3);
                    QueuePad(Vector2.zero, Vector2.zero, 0f, 0f, GamepadButton.North);
                    yield return Wait(() => !wheel.IsOpen, 3, "wheel closed");
                    Check(!wheel.IsOpen, "B closes the wheel while Y is still held");
                }

                ReleasePad();
                yield return Frames(3);
                yield return Wait(() => !wheel.IsOpen, 3, "wheel closed on letting go", quiet: true);
                Check(!wheel.IsOpen, "Letting go of Y leaves the wheel closed");
                yield return Sleep(0.6f);
                Check(!vm.IsOpen.Value, "The B that closed the wheel did not also open the album");
                if (vm.IsOpen.Value)
                    yield return CloseAlbum(album);
            }

            // Pause: Start opens it with something focused, the d-pad moves the focus, Start closes it.
            PauseView pause = FindAny<PauseView>();
            yield return Sleep(0.4f);
            yield return PadPress(GamepadButton.Start);
            yield return Wait(() => pause != null && pause.IsShown, 4, "pause shown");
            if (Check(pause != null && pause.IsShown, "Start opens the pause menu"))
            {
                yield return Sleep(0.8f);
                GameObject focus0 = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
                Check(IsUnder(focus0, pause), $"The pause menu has a focused button for the pad ({(focus0 != null ? PathOf(focus0.transform) : "none")})");
                yield return PadPress(GamepadButton.DpadDown);
                yield return Sleep(0.4f);
                GameObject focus1 = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
                Check(focus1 != null && focus1 != focus0 && IsUnder(focus1, pause), $"D-pad down moves the focus ({(focus1 != null ? focus1.name : "none")})");
                CheckGlyphLabels("Pause on the pad");
                yield return Shot("pad_pause", new Vector2Int(1280, 800));
                yield return PadPress(GamepadButton.Start);
                yield return Wait(() => !pause.IsShown, 4, "pause closed");
                Check(!pause.IsShown, "Start closes the pause menu");
                yield return Sleep(0.6f);
            }

            EndStep();
        }

        // =========================================================================================
        // 8. Mouse and keyboard alongside the pad
        // =========================================================================================

        private static IEnumerator PadMixed()
        {
            BeginStep("8", "Mouse and keyboard alongside the pad");
            yield return EnsurePadScheme("mixed");

            IInputActions input = Resolve<IInputActions>();
            Camera cam = MainCamera();
            CardHand hand = FindAny<CardHand>();
            CardAlbumView album = RoomAlbum();
            bool mouseLook = Settings?.Current?.MouseLook ?? false;

            // a) The hand goes to the mouse: the scheme follows the first real movement.
            Vector2 mid = new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);
            yield return MouseTravel(mid + new Vector2(-120f, -60f), mid + new Vector2(-40f, -20f));
            yield return Wait(() => ActiveInputScheme.IsKeyboardMouse, 2, "scheme back on the mouse");
            Check(ActiveInputScheme.IsKeyboardMouse, "Moving the mouse takes the game off the pad");
            if (input != null)
            {
                string now = input.Display(GameInputActions.Interact);
                string onPad = input.DisplayFor(GameInputActions.Interact, InputScheme.Gamepad);
                Check(now != onPad, $"Prompts follow the mouse (Interact reads '{now}', on the pad '{onPad}')");
            }

            CheckCrosshair(mouseLook, "Room on the mouse");

            // b) A mouse click right after playing on the pad picks up the card under the pointer,
            // not the one under the crosshair.
            if (hand != null && cam != null)
            {
                EmptyHand(hand);
                LookRange look = ReadLookRange(cam);
                PadAim aim = PadTargets(cam, look, Resolve<CameraPanSettings>(), 6).FirstOrDefault();
                if (aim == null)
                {
                    Note("INFO", "No card to click at from here; mouse pickup after the pad not tried");
                }
                else
                {
                    // On the pad first (the nudge walks a hair; let it settle before aiming).
                    yield return EnsurePadScheme("before the mouse click");
                    yield return Sleep(0.6f);
                    yield return AimCamera(cam, aim);

                    // Turn away a little, so the card sits off the crosshair.
                    ICameraHeading heading = Resolve<ICameraHeading>();
                    if (heading != null)
                    {
                        float pitch = Mathf.DeltaAngle(0f, cam.transform.eulerAngles.x);
                        TryCall(heading, "SetPose", heading.Heading - 6f, pitch);
                    }

                    yield return Frames(3);
                    Vector3 sp = cam.WorldToScreenPoint(aim.Point);

                    if (sp.z > 0f && cam.pixelRect.Contains(sp))
                    {
                        Ray ray = cam.ScreenPointToRay(sp);
                        bool rayOnCard = Physics.Raycast(ray, out RaycastHit hit, 50f, GameLayers.WorldPick, QueryTriggerInteraction.Collide)
                                         && hit.collider.GetComponentInParent<Card>() == aim.Card;
                        int before = hand.Cards.Count;
                        yield return MouseTravel((Vector2)sp + new Vector2(-60f, 25f), sp);
                        yield return MouseClickAt(sp);
                        yield return Wait(() => hand.Cards.Count > before, 1f, "card in hand", quiet: true);
                        if (rayOnCard)
                            Check(aim.Card.IsHeld, $"A mouse click right after the pad picks up the card under the pointer ({Describe(aim.Card)}; scheme {ActiveInputScheme.Current})");
                        else
                            Note("INFO", $"The pointer's ray does not hit {Describe(aim.Card)} after turning; click result: hand {before} -> {hand.Cards.Count}");
                    }
                    else
                    {
                        Note("INFO", $"{Describe(aim.Card)} is off screen after turning ({sp})");
                    }
                }
            }

            // c) A key while on the pad: B (the album) works straight away and takes the game to
            // the keyboard; Escape closes it.
            yield return EnsurePadScheme("before the keyboard");
            if (album != null)
            {
                yield return Sleep(0.4f);
                yield return PressKey(Key.B);
                yield return Wait(() => AlbumVm(album).IsOpen.Value, 3, "album open from the keyboard");
                Check(AlbumVm(album).IsOpen.Value, "The B key opens the album while the pad was in use");
                Check(ActiveInputScheme.IsKeyboardMouse, "The key took the game to the keyboard");
                yield return Sleep(1f);
                yield return PressKey(Key.Escape);
                yield return Wait(() => !AlbumVm(album).IsOpen.Value, 3, "album closed by Escape");
                Check(!AlbumVm(album).IsOpen.Value, "Escape closes the album");
                if (AlbumVm(album).IsOpen.Value)
                    yield return CloseAlbum(album);
                yield return Sleep(0.6f);
            }

            // d) A menu opened on the pad, answered with the mouse: Start, then a real click on Resume.
            yield return EnsurePadScheme("before the pause");
            PauseView pause = FindAny<PauseView>();
            yield return PadPress(GamepadButton.Start);
            yield return Wait(() => pause != null && pause.IsShown, 4, "pause shown");
            if (Check(pause != null && pause.IsShown, "Start opens the pause menu"))
            {
                yield return Sleep(0.8f);
                VButton resume = GetOr<VButton>(pause, "resumeButton", null);
                if (resume == null)
                {
                    Note("INFO", "No resume button to click");
                    pause.Close();
                }
                else
                {
                    Vector2 at = ScreenCentre((RectTransform)resume.transform);
                    yield return MouseTravel(at + new Vector2(-80f, -40f), at);
                    yield return MouseClickAt(at);
                    yield return Wait(() => !pause.IsShown, 3, "pause closed by the click", quiet: true);
                    if (!pause.IsShown)
                    {
                        Check(true, "A mouse click on Resume closes a pause menu opened on the pad");
                    }
                    else
                    {
                        Observe(false, $"A simulated mouse click on Resume at {at} did not reach the button in batchmode (UI under it: {UiUnder(at)}); closed it directly");
                        pause.Close();
                        yield return Wait(() => !pause.IsShown, 3, "pause closed");
                    }
                }

                yield return Sleep(0.6f);
            }

            EndStep();
        }

        // =========================================================================================
        // 9. As on a Steam Deck
        // =========================================================================================

        private static readonly FieldInfo DeckFlag =
            typeof(SteamDeckDetector).GetField("_isSteamDeck", BindingFlags.NonPublic | BindingFlags.Static);

        private static IEnumerator PadDeck()
        {
            BeginStep("9", "As on a Steam Deck: glyphs and default quality");

            IInputActions input = Resolve<IInputActions>();
            int desktopDefault = GameSettingsData.CreateDefaults().QualityLevel;
            if (!Check(DeckFlag != null && input != null, $"SteamDeckDetector keeps its answer in _isSteamDeck ({DeckFlag != null}); input service {input != null}"))
            {
                EndStep();
                yield break;
            }

            object original = DeckFlag.GetValue(null);
            try
            {
                DeckFlag.SetValue(null, true);
                GamepadGlyphs.Invalidate();
                yield return EnsurePadScheme("Deck");
                yield return Sleep(0.6f);

                string interact = input.Display(GameInputActions.Interact);
                string onMouse = input.DisplayFor(GameInputActions.Interact, InputScheme.KeyboardMouse);
                Note("INFO", $"Deck: Interact '{interact}', Throw '{input.Display(GameInputActions.Throw)}', Album '{input.Display(GameInputActions.ToggleAlbum)}', " +
                             $"Pause '{input.Display(GameInputActions.Pause)}'; the mouse's Interact '{onMouse}', Letters '{input.DisplayFor(GameInputActions.ToggleLetters, InputScheme.KeyboardMouse)}'");
                Check(interact.IndexOf(ControllerGlyphSprites.AssetName, StringComparison.Ordinal) >= 0, $"On a Deck the pad's prompts are Deck glyphs ('{interact}')");
                Check(onMouse.IndexOf(ControllerGlyphSprites.AssetName, StringComparison.Ordinal) >= 0,
                    $"On a Deck the mouse button the trackpad sends also reads as a Deck control ('{onMouse}')");

                int labels = CheckGlyphLabels("Room as on a Deck", ControllerGlyphSprites.AssetName);
                Observe(labels > 0, $"{labels} label(s) show Deck glyphs");
                yield return Shot("deck_room_hud", new Vector2Int(1280, 800));

                // The settings' controller tab and the pause menu, as a Deck player sees them.
                PauseView pause = FindAny<PauseView>();
                yield return PadPress(GamepadButton.Start);
                yield return Wait(() => pause != null && pause.IsShown, 4, "pause shown");
                if (pause != null && pause.IsShown)
                {
                    yield return Sleep(0.8f);
                    CheckGlyphLabels("Pause as on a Deck", ControllerGlyphSprites.AssetName);
                    yield return Shot("deck_pause", new Vector2Int(1280, 800));

                    Click(GetOr<VButton>(pause, "settingsButton", null));
                    SettingsView settings = null;
                    yield return Wait(() => (settings = FindAll<SettingsView>().FirstOrDefault(v => v.IsShown)) != null, 8, "settings shown");
                    if (Check(settings != null, "Settings open from the pause menu"))
                    {
                        yield return Sleep(0.8f);
                        foreach (string tabName in new[] { "gamepadTab", "inputTab" })
                        {
                            var tab = GetOr<SettingsTabButton>(settings, tabName, null);
                            if (tab == null || !tab.gameObject.activeInHierarchy)
                            {
                                Note("INFO", $"No {tabName} shown");
                                continue;
                            }

                            Click(tab.Button);
                            yield return Sleep(0.6f);
                            CheckGlyphLabels($"Settings {tabName} as on a Deck");
                            yield return Shot($"deck_settings_{tabName.Replace("Tab", "")}", new Vector2Int(1280, 800));
                        }

                        Click(GetOr<VButton>(settings, "closeButton", null));
                        yield return Sleep(0.6f);
                        ConfirmationPopupView popup = ShownPopup();
                        if (popup != null)
                        {
                            Check(false, $"Closing untouched settings asked: {PopupTexts(popup)}");
                            Click(PopupButton(popup, "confirm"));
                        }

                        yield return Wait(() => !settings.IsShown, 6, "settings closed");
                    }

                    if (pause.IsShown)
                        pause.Close();
                    yield return Wait(() => !pause.IsShown, 4, "pause closed");
                    yield return Sleep(0.5f);
                }

                // First-launch defaults on a Deck: the Balanced quality level.
                string[] names = QualitySettings.names;
                int deckDefault = GameSettingsData.CreateDefaults().QualityLevel;
                int balanced = Array.IndexOf(names, GameSettingsData.STEAM_DECK_QUALITY_LEVEL_NAME);
                Check(balanced >= 0 && deckDefault == balanced,
                    $"A first launch on a Deck defaults to '{GameSettingsData.STEAM_DECK_QUALITY_LEVEL_NAME}' (level {deckDefault} '{(deckDefault >= 0 && deckDefault < names.Length ? names[deckDefault] : "?")}', levels: {string.Join(", ", names)})");
                Check(desktopDefault == names.Length - 1, $"A desktop first launch defaults to the highest level ({desktopDefault} of {names.Length})");
            }
            finally
            {
                DeckFlag.SetValue(null, original);
                GamepadGlyphs.Invalidate();
            }

            yield return Frames(3);
            Note("INFO", $"Deck flag put back ({DeckFlag.GetValue(null) ?? "null"}); Interact reads '{input.Display(GameInputActions.Interact)}'");
            EndStep();
        }

        // =========================================================================================
        // 10. Unplugged, back to the menu
        // =========================================================================================

        private static IEnumerator PadLeave()
        {
            BeginStep("10", "Pad unplugged, back to the menu");
            yield return EnsurePadScheme("unplug");

            if (_pad != null && _pad.added)
                InputSystem.RemoveDevice(_pad);
            _pad = null;
            yield return Frames(3);
            Check(ActiveInputScheme.IsKeyboardMouse && ActiveInputScheme.ActiveGamepad == null, "Unplugging the pad hands the game back to the mouse and keyboard");
            CheckCrosshair(Settings?.Current?.MouseLook ?? false, "Room after unplugging");

            yield return ReturnToMenuThroughPause();
            EndStep();
        }
    }
}
