using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using Vesolovsky.Core.Services.Settings;
using Zenject;

namespace Vesolovsky.Core.Services.Input
{
    /// <summary>
    /// Makes the game's menus usable with a pad without a single prefab having to know about it.
    ///
    /// Unity's event system will happily move a selection around with the stick, but only from a
    /// selection that already exists - and nothing in this game ever set one, because a mouse has
    /// never needed it. This keeps one alive: whenever the player is on a pad and inside a panel,
    /// something is selected, and if whatever was selected goes away with the panel that owned it,
    /// the next one is found on the spot.
    ///
    /// Two things follow from that and are done here as well, because both are about the selection
    /// rather than about any one screen: a long list scrolls itself to keep the selection in view,
    /// and the right stick scrolls that same list freely.
    ///
    /// It deliberately stands down out in the room. The HUD's buttons are ordinary interactable
    /// buttons, so a keeper that simply looked for something to select would light one of them up
    /// and leave it lit - but on a pad the HUD is a read-out, not a menu: every skill already has
    /// its own button on the controller. <see cref="WorldInteractionLock.RoomIsLive"/> is exactly
    /// the question "is the player out in the room with nothing over it", so that is the switch.
    /// </summary>
    public class GamepadUiNavigator : IInitializable, ITickable, IDisposable
    {
        /// <summary>How much of the viewport to keep between the selection and the edge.</summary>
        private const float ScrollPadding = 0.12f;

        /// <summary>Viewport heights per second the right stick scrolls at full deflection.</summary>
        private const float StickScrollSpeed = 1.6f;

        private const float StickDeadzone = 0.2f;

        /// <summary>Fraction of a slider's range crossed per second at full deflection.</summary>
        private const float SliderTrimPerSecond = 0.25f;

        private readonly IGameSettingsService _settings;
        private readonly InputAction _scroll;

        private static readonly Vector3[] WorldCorners = new Vector3[4];
        private static readonly List<CanvasGroup> Groups = new List<CanvasGroup>();
        private static readonly List<IGamepadFocusVisual> FocusVisuals = new List<IGamepadFocusVisual>();
        private static readonly List<Canvas> Canvases = new List<Canvas>();

        // Selectable.allSelectablesArray builds a fresh array on every read, and this walks the
        // list every frame; the no-alloc form fills a buffer we keep instead.
        private static Selectable[] _selectableBuffer = new Selectable[64];

        private static int _frontOrderFrame = -1;
        private static long _frontOrderCached;

        private GameObject _lastSelected;
        private ScrollRect _scrollTarget;
        private bool _scrollIdle = true;

        /// <summary>
        /// Switched on by a screen that runs its own focus - the album, where the player moves a
        /// pointer between card slots rather than a selection between buttons.
        /// </summary>
        public static bool Suspended { get; set; }

        /// <summary>
        /// The same switch, for a UI that runs its own focus out in the ROOM - the skill wheel, which
        /// drives a ring by angle rather than a selection between buttons.
        ///
        /// Separate from <see cref="Suspended"/> on purpose, and not for tidiness. The album's cursor
        /// clears that one unconditionally every frame the album is shut, so a single write from
        /// anywhere else is undone within the same frame and re-asserting it per frame is only a coin
        /// flip over who wrote last. Two flags, one owner each, and no ordering to get right.
        /// </summary>
        public static bool SuspendedByRoomUi { get; set; }

        [Inject]
        public GamepadUiNavigator(
            [InjectOptional] IInputActions input = null,
            [InjectOptional] IGameSettingsService settings = null)
        {
            _settings = settings;
            _scroll = input?.Find(GameInputActions.UiScroll);
        }

        public void Initialize()
        {
            ApplyDeadzone(_settings?.Current);

            if (_settings != null)
                _settings.Applied += ApplyDeadzone;
        }

        public void Dispose()
        {
            if (_settings != null)
                _settings.Applied -= ApplyDeadzone;
        }

        /// <summary>
        /// The dead zone is a property of the sticks rather than of any one thing they drive, so it
        /// is set once on the input system itself and every stick reading in the game inherits it.
        /// </summary>
        private static void ApplyDeadzone(GameSettingsData settings)
        {
            if (settings == null)
                return;

            float deadzone = Mathf.Clamp(
                settings.GamepadDeadzone,
                GameSettingsData.MIN_GAMEPAD_DEADZONE,
                GameSettingsData.MAX_GAMEPAD_DEADZONE);

            InputSystem.settings.defaultDeadzoneMin = deadzone;
        }

        public void Tick()
        {
            EventSystem eventSystem = EventSystem.current;
            if (eventSystem == null)
                return;

            if (!ShouldRun())
            {
                // Nothing should be lit while the player is out in the room or driving a screen
                // that keeps its own focus. Dropping it here also covers the frame a panel closes
                // on, so a button never survives the panel it belonged to.
                if (ActiveInputScheme.IsGamepad && eventSystem.currentSelectedGameObject != null)
                    eventSystem.SetSelectedGameObject(null);

                SetChainFocused(_lastSelected, false);
                _lastSelected = null;
                return;
            }

            GameObject selected = eventSystem.currentSelectedGameObject;

            // Unity's automatic navigation looks for the nearest control in the direction pushed,
            // anywhere in the scene - it has no idea that a panel has opened in front of the screen
            // it is walking across. So pushing down the settings screen would step off it and onto
            // a main-menu card behind, which then lights up under a panel it is nowhere near.
            //
            // Rather than authoring explicit links on every control in the game, the selection is
            // simply not allowed to leave the frontmost surface: a step that lands behind it is
            // undone, and the control the player was on keeps the focus.
            if (IsUsable(selected) && !IsOnFrontSurface(selected))
            {
                selected = IsUsable(_lastSelected) && IsOnFrontSurface(_lastSelected)
                    ? _lastSelected
                    : FindFirstSelectable();

                eventSystem.SetSelectedGameObject(selected);
            }

            if (!IsUsable(selected))
            {
                // Back to where the player was, wherever that is still somewhere they can be. This
                // is not only the case of a screen closing under the selection: it is also every
                // way the selection can be taken somewhere it is not allowed - a step that lands
                // behind an open popup, most of all - and answering those by jumping to the top of
                // the screen would move the player twice for one push of the stick.
                selected = IsUsable(_lastSelected) && IsOnFrontSurface(_lastSelected)
                    ? _lastSelected
                    : FindFirstSelectable();

                if (selected == null)
                {
                    // Inside a modal with nothing of its own to focus - a rebind prompt, which is a
                    // line of text and no buttons - the selection has to actually go, not merely be
                    // passed over. What the event system still holds is a control on the screen
                    // behind, and Unity would go on walking it with the stick under a popup the
                    // player believes owns the pad.
                    // Only what is behind the modal, mind. A control inside it that has simply not
                    // finished fading in is not a candidate yet either, and dropping that would put
                    // the focus out again on the frame it was just given.
                    if (GamepadModalFocus.IsActive
                        && eventSystem.currentSelectedGameObject != null
                        && !GamepadModalFocus.Allows(eventSystem.currentSelectedGameObject.transform))
                    {
                        SetChainFocused(_lastSelected, false);
                        eventSystem.SetSelectedGameObject(null);
                    }

                    // Nothing worth selecting on this screen - but the stick should still scroll
                    // it. A panel that is all text and one list has nothing to focus and every
                    // reason to move.
                    _lastSelected = null;
                    TickStickScroll(null);
                    return;
                }

                eventSystem.SetSelectedGameObject(selected);
            }

            if (selected != _lastSelected)
            {
                SetChainFocused(_lastSelected, false);
                SetChainFocused(selected, true);

                _lastSelected = selected;
                ScrollIntoView(selected);
            }

            TickStickScroll(selected);
        }

        /// <summary>
        /// Lights, or puts out, every highlight sitting above the focused control.
        ///
        /// The control itself hears about the focus from the event system and needs nothing from
        /// here. What does need it is a highlight authored around the control - the row a slider
        /// sits in, say - because selection is delivered to one object and stops, while the pointer
        /// events those highlights were built for travel up the whole chain. Without this a pad
        /// player has no way to see that the row they are on is a slider they can push sideways,
        /// which the same row shows a mouse player for free. See <see cref="IGamepadFocusVisual"/>.
        /// </summary>
        private static void SetChainFocused(GameObject target, bool focused)
        {
            if (target == null)
                return;

            target.GetComponentsInParent(false, FocusVisuals);

            for (int i = 0; i < FocusVisuals.Count; i++)
                FocusVisuals[i]?.SetGamepadFocused(focused);

            FocusVisuals.Clear();
        }

        private bool ShouldRun()
        {
            return ActiveInputScheme.IsGamepad
                   && !Suspended
                   && !SuspendedByRoomUi
                   && !WorldInteractionLock.RoomIsLive;
        }

        /// <summary>
        /// Whether a control may hold the selection. Deliberately says nothing about where it is on
        /// screen, nor about whether it has finished fading in.
        ///
        /// Not about position, because the right stick scrolls a list without moving the selection:
        /// the selected row is expected to travel off the top of the viewport and stay selected
        /// while it is up there. Dropping it then is what made scrolling appear to pick things on
        /// its own, and the next press of a direction brings it back into view by itself.
        ///
        /// Not about the fade, because a dropdown list opens at zero alpha and eases up: the option
        /// focused on the frame the list opened would otherwise be dropped again before anybody
        /// could see it. Both of those only matter when choosing something to focus with nothing
        /// focused yet, which is <see cref="IsCandidate"/>.
        ///
        /// Scrollbars are refused outright, wherever they are. A Scrollbar handles move events
        /// itself - up and down change its value rather than stepping off it - so a focus that
        /// lands on one is a focus the player cannot get back off, and what they see is a list
        /// scrolling while nothing appears to be selected. Here they are a mouse affordance
        /// anyway: the right stick scrolls, and the list follows the focus by itself.
        ///
        /// A modal overrules all of it. While a popup is up, nothing outside it may hold the focus
        /// however it measures against the screen behind - see <see cref="GamepadModalFocus"/>.
        /// </summary>
        private static bool IsUsable(GameObject candidate)
        {
            if (candidate == null || !candidate.activeInHierarchy)
                return false;

            var selectable = candidate.GetComponent<Selectable>();

            return selectable != null
                   && selectable.IsActive()
                   && selectable.IsInteractable()
                   && selectable.navigation.mode != Navigation.Mode.None
                   && !(selectable is Scrollbar)
                   && !IsIgnored(selectable)
                   && GamepadModalFocus.Allows(selectable.transform);
        }

        /// <summary>
        /// Whether a control is worth <em>choosing</em> when there is nothing selected yet. Stricter
        /// than <see cref="IsUsable"/> by exactly one thing - it has to be somewhere the player can
        /// see - because a first pick landing off screen looks like the pad doing nothing.
        /// </summary>
        private static bool IsCandidate(Selectable selectable)
        {
            return selectable != null
                   && IsUsable(selectable.gameObject)
                   && IsVisible(selectable)
                   && IsOnScreen(selectable);
        }

        /// <summary>
        /// Whether anything that draws this control has been switched off. A canvas can be disabled
        /// to hide everything under it while leaving every object active, which is a perfectly
        /// ordinary way to park a screen - and one that leaves its buttons looking, to anything
        /// hunting for something to select, exactly like buttons on the screen in front.
        /// </summary>
        private static bool IsDrawn(Selectable selectable)
        {
            selectable.GetComponentsInParent(false, Canvases);

            for (int i = 0; i < Canvases.Count; i++)
            {
                if (Canvases[i] != null && !Canvases[i].enabled)
                    return false;
            }

            return true;
        }

        /// <summary>
        /// Whether the control has any real ink on screen. Read off the renderer rather than off
        /// the hierarchy, because it is the one number that already has every canvas group above
        /// the control folded into it - which is how a screen faded out to nothing is told apart
        /// from the one on top of it.
        /// </summary>
        private static bool HasVisibleGraphic(Selectable selectable)
        {
            Graphic graphic = selectable.targetGraphic;

            // Nothing to read - a control drawn entirely by its children, which the tests around
            // this one already cover.
            if (graphic == null || graphic.canvasRenderer == null)
                return true;

            return graphic.canvasRenderer.GetInheritedAlpha() > 0.01f;
        }

        /// <summary>
        /// Whether the control is actually somewhere the player can see. A faded-out panel is still
        /// active and its buttons are still interactable, so without this the focus can land on a
        /// screen that is on its way out - or on one parked off to the side waiting to slide in.
        /// </summary>
        private static bool IsOnScreen(Selectable selectable)
        {
            var rect = selectable.transform as RectTransform;
            if (rect == null)
                return true;

            rect.GetWorldCorners(WorldCorners);

            Canvas canvas = selectable.GetComponentInParent<Canvas>();
            Camera camera = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay
                ? canvas.worldCamera
                : null;

            float minX = float.MaxValue, maxX = float.MinValue;
            float minY = float.MaxValue, maxY = float.MinValue;

            for (int i = 0; i < WorldCorners.Length; i++)
            {
                Vector2 point = RectTransformUtility.WorldToScreenPoint(camera, WorldCorners[i]);
                minX = Mathf.Min(minX, point.x);
                maxX = Mathf.Max(maxX, point.x);
                minY = Mathf.Min(minY, point.y);
                maxY = Mathf.Max(maxY, point.y);
            }

            // Collapsed to nothing counts as hidden. A screen parked by being scaled to zero is
            // still sitting at its own position, so an overlap test alone would call it on screen.
            if (maxX - minX < 1f || maxY - minY < 1f)
                return false;

            return maxX > 0f && minX < Screen.width && maxY > 0f && minY < Screen.height;
        }

        /// <summary>
        /// Whether anything above it has hidden it. Selectable.IsInteractable already reads a
        /// group's interactable flag, but not its alpha - and a view mid-close is exactly a group
        /// at alpha zero with everything under it still switched on.
        ///
        /// Raycast blocking is deliberately not read, and that is worth spelling out because it
        /// looks like it belongs here. It is a mouse concept: a group stops taking raycasts while
        /// the pointer is not meant to hit it, which is not the same claim as "this is hidden". The
        /// main menu turns raycasts off across the whole fan while the cards are being dealt - the
        /// cards are on screen the entire time, they simply are not answering a cursor yet - and
        /// reading that as hidden left a pad player looking at seven perfectly visible cards none
        /// of which could be selected. Whether a control may be used at all is already answered,
        /// properly, by Selectable.IsInteractable.
        /// </summary>
        private static bool IsVisible(Selectable selectable)
        {
            selectable.GetComponentsInParent(false, Groups);

            bool faded = false;

            for (int i = 0; i < Groups.Count; i++)
            {
                CanvasGroup group = Groups[i];
                if (group == null)
                    continue;

                if (group.alpha <= 0.01f)
                {
                    faded = true;
                    break;
                }

                if (group.ignoreParentGroups)
                    break;
            }

            Groups.Clear();

            return !faded && IsDrawn(selectable) && HasVisibleGraphic(selectable);
        }

        /// <summary>
        /// Whether something has asked to be left out of this entirely. The HUD does: on a pad it
        /// is a read-out rather than a menu - every skill has its own button on the controller -
        /// but its buttons are ordinary interactable buttons, and while a panel is open over it
        /// they are still sitting there being findable.
        /// </summary>
        private static bool IsIgnored(Selectable selectable) =>
            selectable.GetComponentInParent<GamepadFocusIgnore>() != null;

        /// <summary>
        /// The best thing to select right now: whatever sits on the frontmost canvas, taken in the
        /// order Unity registered them, which for a panel that has just been switched on is the
        /// order it is authored in - so the first control down the screen is the one that lights.
        /// </summary>
        private static GameObject FindFirstSelectable()
        {
            // Two passes. The first settles which surface is in front, because a control on a panel
            // that has just opened must win over one on the screen behind it however they happen to
            // be ordered in the list.
            long frontOrder = FrontSortingOrder();
            if (frontOrder == long.MinValue)
                return null;

            int count = FillSelectableBuffer();

            // The second picks the control nearest the top of that surface, and the leftmost of
            // those - which is where a player looks first, and is the same answer every time
            // rather than whatever order Unity happened to register the controls in.
            Selectable best = null;
            Vector2 bestPoint = Vector2.zero;

            for (int i = 0; i < count; i++)
            {
                Selectable candidate = _selectableBuffer[i];
                if (!IsCandidate(candidate))
                    continue;

                if (SortingOrderOf(candidate) != frontOrder)
                    continue;

                Vector2 point = ScreenPointOf(candidate);

                if (best != null
                    && point.y <= bestPoint.y + 1f
                    && (point.y < bestPoint.y - 1f || point.x >= bestPoint.x))
                    continue;

                best = candidate;
                bestPoint = point;
            }

            return best != null ? best.gameObject : null;
        }

        /// <summary>
        /// Whether a control belongs to the screen that is actually in front. Anything on a lower
        /// surface is behind an open panel, whatever it looks like from the outside.
        /// </summary>
        private static bool IsOnFrontSurface(GameObject candidate)
        {
            if (candidate == null)
                return false;

            var selectable = candidate.GetComponent<Selectable>();
            if (selectable == null)
                return false;

            long front = FrontSortingOrder();

            // Nothing is a candidate anywhere - no surface to be in front of, so no reason to move.
            return front == long.MinValue || SortingOrderOf(selectable) >= front;
        }

        /// <summary>
        /// How far forward the frontmost screen with something worth selecting on it is drawn.
        /// </summary>
        private static long FrontSortingOrder()
        {
            // Worked out once a frame. Everything below walks every control in the scene, and the
            // answer cannot change within a frame.
            if (_frontOrderFrame == Time.frameCount)
                return _frontOrderCached;

            _frontOrderFrame = Time.frameCount;

            int count = FillSelectableBuffer();
            long front = long.MinValue;

            for (int i = 0; i < count; i++)
            {
                Selectable candidate = _selectableBuffer[i];
                if (!IsCandidate(candidate))
                    continue;

                long order = SortingOrderOf(candidate);
                if (order > front)
                    front = order;
            }

            _frontOrderCached = front;
            return front;
        }

        private static int FillSelectableBuffer()
        {
            int count = Selectable.allSelectableCount;

            if (_selectableBuffer.Length < count)
                _selectableBuffer = new Selectable[Mathf.NextPowerOfTwo(count)];

            return Selectable.AllSelectablesNoAlloc(_selectableBuffer);
        }

        private static Vector2 ScreenPointOf(Selectable selectable)
        {
            var rect = selectable.transform as RectTransform;
            if (rect == null)
                return Vector2.zero;

            Canvas canvas = selectable.GetComponentInParent<Canvas>();
            Camera camera = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay
                ? canvas.worldCamera
                : null;

            return RectTransformUtility.WorldToScreenPoint(camera, rect.position);
        }

        /// <summary>
        /// How far forward a control is drawn, as one comparable number.
        ///
        /// A canvas's sorting order settles it between canvases - which is how a popup on its own
        /// canvas gets in front of the screen that opened it. But a scene can perfectly well put
        /// every screen on one canvas, and this game's menu does: there the order is the hierarchy,
        /// because uGUI draws a later sibling over an earlier one. So the two are packed together,
        /// the sorting order first and the position in the hierarchy second, and one comparison
        /// answers "which of these is the player actually looking at" in both arrangements.
        /// </summary>
        private static long SortingOrderOf(Selectable selectable)
        {
            Canvas canvas = selectable.GetComponentInParent<Canvas>();

            while (canvas != null && !canvas.isRootCanvas && !canvas.overrideSorting)
            {
                Transform parent = canvas.transform.parent;
                canvas = parent != null ? parent.GetComponentInParent<Canvas>() : null;
            }

            int order = canvas != null ? canvas.sortingOrder : 0;
            int depth = canvas != null ? SiblingDepthUnder(canvas.transform, selectable.transform) : 0;

            return ((long)order << 32) + depth;
        }

        /// <summary>
        /// Which of the canvas's own children this control lives under. That child is the screen it
        /// belongs to, and its position among its siblings is the order the screens are drawn in.
        /// </summary>
        private static int SiblingDepthUnder(Transform canvas, Transform child)
        {
            Transform current = child;

            while (current != null && current.parent != null && current.parent != canvas)
                current = current.parent;

            return current != null && current.parent == canvas ? current.GetSiblingIndex() : 0;
        }

        /// <summary>
        /// Nudges the list the selection lives in so the selection is actually on screen. Without
        /// this the stick walks the focus off the bottom of a long screen - the upgrades list, the
        /// settings - and the player is left driving something they cannot see.
        /// </summary>
        private static void ScrollIntoView(GameObject selected)
        {
            if (selected == null)
                return;

            var scrollRect = selected.GetComponentInParent<ScrollRect>();
            if (scrollRect == null || !scrollRect.vertical || scrollRect.content == null
                || scrollRect.viewport == null)
                return;

            RectTransform content = scrollRect.content;
            RectTransform viewport = scrollRect.viewport;
            var target = selected.GetComponent<RectTransform>();
            if (target == null)
                return;

            float contentHeight = content.rect.height;
            float viewportHeight = viewport.rect.height;
            float scrollable = contentHeight - viewportHeight;

            // Nothing to scroll - the whole list already fits.
            if (scrollable <= 0f)
                return;

            // Where the target sits down the content, measured from the top, in content space.
            Vector3 targetInContent = content.InverseTransformPoint(target.position);
            float fromTop = (content.rect.yMax - targetInContent.y) - target.rect.height * 0.5f;

            float viewTop = (1f - scrollRect.verticalNormalizedPosition) * scrollable;
            float viewBottom = viewTop + viewportHeight;
            float padding = viewportHeight * ScrollPadding;

            float desiredTop = viewTop;

            if (fromTop - padding < viewTop)
                desiredTop = fromTop - padding;
            else if (fromTop + target.rect.height + padding > viewBottom)
                desiredTop = fromTop + target.rect.height + padding - viewportHeight;
            else
                return;

            float normalized = 1f - Mathf.Clamp01(desiredTop / scrollable);

            scrollRect.verticalNormalizedPosition = normalized;

            // The rect keeps coasting on whatever inertia it had; left alone it would immediately
            // undo the jump that has just been made.
            scrollRect.velocity = Vector2.zero;
        }

        /// <summary>
        /// Free scrolling on the right stick, for reading down a long screen without dragging the
        /// selection along with it.
        /// </summary>
        private void TickStickScroll(GameObject selected)
        {
            if (_scroll == null)
                return;

            Vector2 stick = _scroll.ReadValue<Vector2>();

            // Sideways on the right stick trims a slider. The directions already step it a notch at
            // a time, which is the right size for setting a volume - but a field of view or a look
            // sensitivity is a number the player wants to creep up on, and a notch is too coarse a
            // tool for that. Vertical still scrolls, so the two never get in each other's way.
            TickSliderTrim(selected, stick.x);

            float amount = stick.y;

            if (Mathf.Abs(amount) < StickDeadzone)
            {
                _scrollIdle = true;
                return;
            }

            // Resolved when the stick first goes over and then held for as long as it stays there.
            // Finding it involves a sweep of the scene, which is fine once per push and not fine
            // every frame of one.
            if (_scrollIdle || _scrollTarget == null || !_scrollTarget.isActiveAndEnabled)
            {
                _scrollIdle = false;
                _scrollTarget = ResolveScrollTarget(selected);
            }

            ScrollRect scrollRect = _scrollTarget;
            if (scrollRect == null)
                return;

            float scrollable = scrollRect.content.rect.height - scrollRect.viewport.rect.height;
            if (scrollable <= 0f)
                return;

            float step = amount * StickScrollSpeed * Time.unscaledDeltaTime
                         * (scrollRect.viewport.rect.height / scrollable);

            scrollRect.verticalNormalizedPosition =
                Mathf.Clamp01(scrollRect.verticalNormalizedPosition + step);

            scrollRect.velocity = Vector2.zero;
        }

        /// <summary>
        /// Creeps a focused slider along, far more finely than a press of a direction moves it.
        /// Crosses the whole range in about four seconds held right over, so the far end is still
        /// reachable without the player having to let go and use the directions instead.
        /// </summary>
        private static void TickSliderTrim(GameObject selected, float push)
        {
            if (selected == null || Mathf.Abs(push) < StickDeadzone)
                return;

            var slider = selected.GetComponent<Slider>();
            if (slider == null || !slider.IsInteractable())
                return;

            float range = slider.maxValue - slider.minValue;
            if (range <= 0f)
                return;

            // Squared, keeping the sign: easing the stick over is a hair's movement, pushing it
            // right over runs the length of the bar.
            float shaped = push * Mathf.Abs(push);

            slider.value = Mathf.Clamp(
                slider.value + shaped * range * SliderTrimPerSecond * Time.unscaledDeltaTime,
                slider.minValue,
                slider.maxValue);
        }

        /// <summary>
        /// Which list the stick should be moving.
        ///
        /// The one the selection is inside, when it is inside one - that is the list the player is
        /// working in. Otherwise the frontmost list on screen, because "scroll this screen" is what
        /// pushing the stick means to a player who has not touched anything yet, and making them
        /// select something first before the screen will move is a rule nobody would guess.
        /// </summary>
        private static ScrollRect ResolveScrollTarget(GameObject selected)
        {
            if (selected != null)
            {
                var fromSelection = selected.GetComponentInParent<ScrollRect>();
                if (IsScrollable(fromSelection))
                    return fromSelection;
            }

            ScrollRect[] all = UnityEngine.Object.FindObjectsOfType<ScrollRect>();
            ScrollRect best = null;
            int bestOrder = int.MinValue;

            for (int i = 0; i < all.Length; i++)
            {
                ScrollRect candidate = all[i];
                if (!IsScrollable(candidate))
                    continue;

                Canvas canvas = candidate.GetComponentInParent<Canvas>();
                int order = canvas != null ? canvas.rootCanvas.sortingOrder : 0;

                if (order <= bestOrder)
                    continue;

                bestOrder = order;
                best = candidate;
            }

            return best;
        }

        private static bool IsScrollable(ScrollRect scrollRect)
        {
            return scrollRect != null
                   && scrollRect.isActiveAndEnabled
                   && scrollRect.vertical
                   && scrollRect.content != null
                   && scrollRect.viewport != null
                   && scrollRect.content.rect.height > scrollRect.viewport.rect.height;
        }

    }
}
