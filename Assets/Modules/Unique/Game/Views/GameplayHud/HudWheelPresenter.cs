using System;
using PrimeTween;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using Vesolovsky.Core.Services.Input;
using Vesolovsky.Core.UISystem.UIComponents;
using Vesolovsky.Game.Localization;
using Vesolovsky.Game.Services.Hud;
using Vesolovsky.Game.Upgrades;
using Zenject;

namespace Vesolovsky.Game.Views.GameplayHud
{
    /// <summary>
    /// Draws the wheel. It owns no state about what the wheel means - it asks <see cref="IHudWheel"/>
    /// every frame it is up and paints the answer.
    ///
    /// It lives in the HUD prefab rather than being a view of its own, and that is the one decision
    /// worth defending: a wheel is a flick, and a wheel that has to wait on an Addressables load
    /// before it appears is a wheel the player is already pushing the stick at. The HUD is authored
    /// into the gameplay scene and exists from the first frame of the room, so this is on screen the
    /// frame after the press, on any disk.
    ///
    /// It sits as a SIBLING of the HUD's <c>Visual</c>, never a child: Visual's CanvasGroup alpha
    /// belongs to the HUD's own fade animation, and a wheel underneath it could never be brighter
    /// than the HUD it dims.
    ///
    /// <b>The ring is laid out from code, not authored.</b> How many slots there are depends on what
    /// the player owns, so the places cannot be fixed in the prefab - and the angles the slots are
    /// drawn at have to be the angles the stick is read with, or the wheel takes the wrong one. The
    /// layout re-runs in the editor whenever Radius or Sector Size changes, and <b>Lay Out Wheel</b>
    /// on this component's context menu does it on demand, so both can be judged without pressing
    /// play.
    ///
    /// <code>
    /// Wheel              (RectTransform, CanvasGroup, HudWheelPresenter)
    ///   Scrim            (Image - full screen, raycastTarget on, darkens the room and the HUD)
    ///   Hub              (Name / Detail)
    ///   Sectors          (Sector_00 .. Sector_08, placed by angle)
    /// </code>
    /// </summary>
    [AddComponentMenu("CardsChaos/HUD/Hud Wheel Presenter")]
    [ExecuteAlways]
    public class HudWheelPresenter : MonoBehaviour, IHudWheelPresenter
    {
        [Tooltip("Faded in and out with the wheel. Its own group, not the HUD's.")]
        [SerializeField] private CanvasGroup group;

        [Tooltip("The full-screen darkening behind the ring. Keep its Raycast Target ON: it is what " +
                 "stops a mouse clicking a HUD button straight through the wheel.")]
        [SerializeField] private Graphic scrim;

        [Tooltip("Every slot the ring can ever hold, in the wheel's own order. Only as many as the " +
                 "player can actually use are switched on; the rest wait here.")]
        [SerializeField] private HudWheelSector[] sectors;

        [Header("Layout")]
        [Tooltip("How far from the hub the slots sit, in 1920x1080 units. Changing this re-lays the " +
                 "ring out straight away, without entering play mode.")]
        [SerializeField] private float radius = 250f;

        [Tooltip("How big one slot is drawn. Also live in the editor.")]
        [SerializeField] private Vector2 sectorSize = new Vector2(148f, 148f);

        [Tooltip("How many slots to show while nothing is running, so the ring can be judged in the " +
                 "editor. The game ignores it: there, the count is whatever the player owns.")]
        [SerializeField, Range(1, HudWheel.MaxSlots)] private int previewCount = HudWheel.MaxSlots;

        [Header("Hub")]
        [Tooltip("The circle in the middle. Its size IS the zone that chooses nothing: the pointer " +
                 "inside it picks no slice, and letting go there shuts the wheel. EVERYTHING outside " +
                 "it belongs to one slice or another, all the way out - so keep this small enough " +
                 "that there is a wheel left around it.")]
        [SerializeField] private RectTransform cancelZone;

        [SerializeField] private VText hubName;

        [Tooltip("The second line: why a slot will not take, or how long it has left.")]
        [SerializeField] private VText hubDetail;

        [Header("Icons for the slots that are not skills")]
        [Tooltip("The skills take their icons from the upgrade catalog, so only these four are here.")]
        [SerializeField] private Sprite lettersIcon;

        [SerializeField] private Sprite albumIcon;
        [SerializeField] private Sprite upgradesIcon;

        [Tooltip("Shown while the hand is a pile - the slot offers the fan.")]
        [SerializeField] private Sprite pileIcon;

        [Tooltip("Shown while the hand is a fan - the slot offers the pile.")]
        [SerializeField] private Sprite handIcon;

        [Header("Fade")]
        [SerializeField] private float openDuration = 0.22f;
        [SerializeField] private float closeDuration = 0.18f;

        [NonSerialized] private IHudWheel _wheel;
        [NonSerialized] private UpgradeCatalog _catalog;
        [NonSerialized] private Tween _fade;
        [NonSerialized] private bool _registered;
        [NonSerialized] private int _laidOutFor = -1;

        // How close the live reading has to come to a warp's target before it is believed again, and
        // how long it is given to get there.
        private const float WarpSettleTolerance = 2f;
        private const float WarpSettleTimeoutSeconds = 0.25f;

        // Used only when no cancel circle is wired, so the wheel still has a middle to let go in.
        private const float FallbackCancelRadius = 90f;

        // The last text written into each hub line. TMP's SetText has no equality check of its own
        // and rebuilds the mesh, auto-size solve included, on every call.
        [NonSerialized] private string _writtenHubName;
        [NonSerialized] private string _writtenHubDetail;

        // Where the pointer has just been sent, while the control it is read from still reports the
        // old place. Warping does not update Mouse.position for a frame or two, and under mouse look
        // the camera warps it to the middle of the screen the moment the wheel takes the room - so
        // without this the wheel would aim at wherever the cursor used to be and pick a slot the
        // player never pointed at. The project's own mechanism for this; the custom cursor uses it
        // the same way.
        [NonSerialized] private Vector2 _warpTarget;
        [NonSerialized] private bool _warpPending;
        [NonSerialized] private float _warpAnnouncedAt;

        /// <summary>
        /// Whether the wheel is on screen. Read by the HUD, which keeps its own labels down while it
        /// is - on a pad the button that brings them out is also the button that leaves the wheel.
        /// </summary>
        public bool IsWheelShown => _wheel != null && _wheel.IsOpen;

        // Registered here rather than in OnEnable, and the object is never switched off. Both for the
        // same reason: the wheel refuses to open when nothing is registered to draw it, so a presenter
        // that deactivated itself while closed would unregister itself and the wheel could never open
        // again. The group carries the hiding instead - alpha zero and raycasts off, which is also
        // what keeps the scrim from swallowing clicks over the whole screen while it is down.
        [Inject]
        private void Construct([InjectOptional] IHudWheel wheel, [InjectOptional] UpgradeCatalog catalog)
        {
            _wheel = wheel;
            _catalog = catalog;

            Register();
        }

        private void Awake()
        {
            LayOut(PreviewCount);

            if (Application.isPlaying)
                Hide();
        }

        private void OnEnable() => PointerWarp.Warped += OnPointerWarped;

        private void OnDisable() => PointerWarp.Warped -= OnPointerWarped;

        private void OnPointerWarped(Vector2 position)
        {
            _warpTarget = position;
            _warpPending = true;
            _warpAnnouncedAt = Time.unscaledTime;
        }

        /// <summary>
        /// Where the mouse is on the wheel, measured from the middle.
        ///
        /// Measured against the rect the slices are actually placed around, so the middle the wheel
        /// tests from is the middle they are drawn around - the two cannot drift apart however the
        /// hub is nudged. Through <see cref="RectTransformUtility"/> rather than by subtracting
        /// screen centres, because the wheel is drawn in 1920x1080 units on a scaled canvas and the
        /// middle circle is sized in those same units; measured any other way, the circle the player
        /// sees and the circle the wheel tests would be two different circles on every resolution but
        /// one.
        /// </summary>
        public bool TryGetPointerOffset(out Vector2 offset)
        {
            offset = Vector2.zero;

            // No pointer to read: the camera still has it, which is the frame the wheel opened on
            // under mouse look.
            if (Cursor.lockState != CursorLockMode.None)
                return false;

            Mouse mouse = Mouse.current;
            if (mouse == null)
                return false;

            RectTransform rect = RingRoot;
            if (rect == null)
                return false;

            Vector2 screen = mouse.position.ReadValue();

            if (_warpPending)
            {
                // Believed again as soon as the reading agrees with where the pointer was sent, OR as
                // soon as the player has plainly taken over, OR after a moment either way.
                //
                // That last one is not belt and braces. A player already moving the mouse when the
                // warp lands never produces a reading within a hair of the target, so waiting only for
                // agreement waits for ever - and the wheel then aims at one spot whatever they do.
                // The custom cursor carries the same timeout for the same reason.
                bool settled =
                    (screen - _warpTarget).sqrMagnitude <= WarpSettleTolerance * WarpSettleTolerance
                    || mouse.delta.ReadValue().sqrMagnitude > 0f
                    || Time.unscaledTime - _warpAnnouncedAt >= WarpSettleTimeoutSeconds;

                if (settled)
                    _warpPending = false;
                else
                    screen = _warpTarget;
            }

            Canvas canvas = rect.GetComponentInParent<Canvas>();
            Camera camera = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay
                ? canvas.worldCamera
                : null;

            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(
                    rect, screen, camera, out Vector2 local))
                return false;

            offset = local;

            return true;
        }

        /// <summary>
        /// What the slices are placed around - their own parent, so the middle the pointer is measured
        /// from is the middle they were laid out from. Falls back to the whole wheel, which is centred
        /// on the screen, when there are no slices to ask.
        /// </summary>
        private RectTransform RingRoot
        {
            get
            {
                if (sectors != null && sectors.Length > 0 && sectors[0] != null)
                {
                    var parent = sectors[0].transform.parent as RectTransform;
                    if (parent != null)
                        return parent;
                }

                return transform as RectTransform;
            }
        }

        /// <summary>
        /// How far from the middle still counts as choosing nothing. Taken from the circle drawn
        /// there, so what the player sees and what the wheel tests are the same circle by
        /// construction, and resizing it is how the zone is tuned.
        ///
        /// The SMALLER half-extent, not the larger: a circle authored a few units off square should
        /// shrink the zone rather than grow it past its own edge.
        /// </summary>
        public float CancelRadius =>
            cancelZone != null
                ? Mathf.Min(cancelZone.rect.width, cancelZone.rect.height) * 0.5f
                : FallbackCancelRadius;

        private void OnDestroy()
        {
            Unregister();

            if (_fade.isAlive)
                _fade.Stop();
        }

        public void SetWheelVisible(bool visible)
        {
            if (!visible)
            {
                // Drawn once more on the way out, with the selection already cleared, so the slot that
                // was just taken shrinks back under the fade instead of being frozen enlarged and
                // reappearing that way on the next open.
                Draw();

                if (group == null)
                    return;

                if (_fade.isAlive)
                    _fade.Stop();

                // Raycasts go first, on the frame of the close rather than at the end of the fade: the
                // room is the player's again now, and a scrim still swallowing clicks for the next
                // fifth of a second would eat the first card they reach for.
                group.blocksRaycasts = false;
                group.interactable = false;

                _fade = Tween.Alpha(group, 0f, closeDuration, Ease.InCubic, useUnscaledTime: true);
                return;
            }

            // How many slices there are depends on what the player owns, and that can have changed
            // since the last time the wheel was up.
            LayOut(_wheel != null ? _wheel.SlotCount : PreviewCount);

            if (group == null)
                return;

            if (_fade.isAlive)
                _fade.Stop();

            group.blocksRaycasts = true;
            group.interactable = true;

            // Drawn before the fade starts, so the first frame the player sees is already right rather
            // than one frame of the last session's selection.
            Draw();

            // Unscaled, because the wheel is feedback and does not ride the game clock.
            _fade = Tween.Alpha(group, 1f, openDuration, Ease.OutCubic, useUnscaledTime: true);
        }

        private void Hide()
        {
            if (group == null)
                return;

            group.alpha = 0f;
            group.blocksRaycasts = false;
            group.interactable = false;
        }

        private void Update()
        {
            if (!Application.isPlaying)
                return;

            if (_wheel != null && _wheel.IsOpen)
                Draw();
        }

        // =========================================================================================
        // Layout
        // =========================================================================================

        private int PreviewCount =>
            sectors == null || sectors.Length == 0
                ? 0
                : Mathf.Clamp(previewCount, 1, sectors.Length);

        /// <summary>
        /// Lays the wheel out for a given number of slices: the first that many are switched on and
        /// spread evenly round the middle, the rest are switched off and wait.
        ///
        /// Zero is straight up and the wheel runs clockwise, which is why x is Sin and y is Cos -
        /// <see cref="HudWheel"/> reads the angle with Atan2(x, y) for exactly the same reason, and
        /// its step comes from the same count. These are one convention written in two places, and
        /// they are the first thing to check if the wheel ever takes the wrong slice.
        /// </summary>
        private void LayOut(int count)
        {
            if (sectors == null || sectors.Length == 0)
                return;

            count = Mathf.Clamp(count, 0, sectors.Length);
            float step = 360f / Mathf.Max(1, count);

            for (int i = 0; i < sectors.Length; i++)
            {
                HudWheelSector sector = sectors[i];
                if (sector == null)
                    continue;

                bool shown = i < count;

                if (sector.gameObject.activeSelf != shown)
                    sector.gameObject.SetActive(shown);

                if (!shown)
                    continue;

                sector.ResetVisualState();

                var rt = sector.transform as RectTransform;
                if (rt == null)
                    continue;

                float radians = i * step * Mathf.Deg2Rad;

                rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
                rt.sizeDelta = sectorSize;
                rt.anchoredPosition = new Vector2(Mathf.Sin(radians), Mathf.Cos(radians)) * radius;
            }

            _laidOutFor = count;
        }

        /// <summary>
        /// Lays the wheel out again from the values on this component. On the context menu so the
        /// radius and the slice size can be judged in the prefab, with the wheel in front of you,
        /// rather than by entering play mode and opening it.
        /// </summary>
        [ContextMenu("Lay Out Wheel")]
        private void LayOutFromInspector() =>
            LayOut(Application.isPlaying && _wheel != null ? _wheel.SlotCount : PreviewCount);

        private void OnValidate()
        {
            // Only while nothing is running: in play the count belongs to the wheel, and re-laying the
            // wheel out underneath an open one would throw the selection away mid-flick.
            if (Application.isPlaying)
                return;

            radius = Mathf.Max(0f, radius);
            sectorSize = new Vector2(Mathf.Max(1f, sectorSize.x), Mathf.Max(1f, sectorSize.y));

            LayOut(PreviewCount);
        }

        // =========================================================================================
        // Drawing
        // =========================================================================================

        private void Draw()
        {
            if (_wheel == null || sectors == null)
                return;

            int count = _wheel.SlotCount;

            // The ring changed shape since it was last laid out - a skill bought between two opens.
            // One int compare, and it costs a frame of a wrong ring to skip it.
            if (count != _laidOutFor)
                LayOut(count);

            int selected = _wheel.Selected;
            int drawn = Mathf.Min(sectors.Length, count);

            for (int i = 0; i < drawn; i++)
            {
                HudWheelSector sector = sectors[i];
                if (sector == null)
                    continue;

                sector.Apply(_wheel.Describe(i), SpriteFor(_wheel.Slot(i)), i == selected);
            }

            if (count > sectors.Length)
            {
                Debug.LogWarning(
                    $"[{nameof(HudWheelPresenter)}] The wheel has {count} slots but the prefab has " +
                    $"{sectors.Length} sectors; the rest cannot be shown. Re-run the wheel builder.");
            }

            if (hubName != null)
            {
                string name = _wheel.HubName;
                if (_writtenHubName != name)
                {
                    _writtenHubName = name;
                    hubName.SetText(name);
                }
            }

            // Through GlyphText because this line can carry a button rather than a word. Switched off
            // entirely when there is nothing to say: an empty label still takes its room in the hub,
            // and the hub is small enough that the hole shows.
            if (hubDetail != null)
            {
                string detail = _wheel.HubDetail;
                if (_writtenHubDetail != detail)
                {
                    _writtenHubDetail = detail;
                    GlyphText.Write(hubDetail, detail);
                }

                bool hasDetail = !string.IsNullOrEmpty(detail);
                if (hubDetail.gameObject.activeSelf != hasDetail)
                    hubDetail.gameObject.SetActive(hasDetail);
            }
        }

        private Sprite SpriteFor(HudWheelSlot slot)
        {
            switch (slot.Action)
            {
                case HudWheelAction.Skill:
                    SkillDefinition definition = _catalog != null ? _catalog.FindSkill(slot.Skill) : null;
                    return definition != null ? definition.Icon : null;

                case HudWheelAction.Letters:
                    return lettersIcon;

                case HudWheelAction.Album:
                    return albumIcon;

                case HudWheelAction.Upgrades:
                    return upgradesIcon;

                case HudWheelAction.HandLayout:
                    // The icon shows what the hand is now and the label offers the other one, the same
                    // way round as the HUD's own switch - so a Tab press before the wheel opened is
                    // reflected rather than stale.
                    return _wheel != null && _wheel.HandIsFan ? handIcon : pileIcon;

                default:
                    return null;
            }
        }

        // =========================================================================================
        // The wheel's register
        // =========================================================================================

        private void Register()
        {
            if (_registered || _wheel == null)
                return;

            _registered = true;
            _wheel.Register(this);
            _wheel.Refused += OnRefused;
        }

        private void Unregister()
        {
            if (!_registered || _wheel == null)
                return;

            _registered = false;
            _wheel.Refused -= OnRefused;

            // The wheel closes itself when the last presenter goes - which is what leaving the room
            // for the main menu with the wheel up does. Told here rather than left to be noticed.
            _wheel.Unregister(this);
        }

        private void OnRefused(int index)
        {
            if (sectors != null && index >= 0 && index < sectors.Length)
                sectors[index]?.PlayRefusal();
        }
    }
}
