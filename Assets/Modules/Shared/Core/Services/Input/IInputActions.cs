using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using UnityEngine;
using UnityEngine.InputSystem;
using Zenject;

namespace Vesolovsky.Core.Services.Input
{
    /// <summary>
    /// The game's one input schema. Gameplay, HUD hints and the settings screen all read the same
    /// asset through this service. Binding overrides are loaded before the asset is enabled and are
    /// persisted only when a rebind draft is explicitly applied.
    /// </summary>
    public interface IInputActions
    {
        event Action BindingsChanged;

        InputActionAsset Asset { get; }
        IReadOnlyList<GameInputBindingInfo> RebindableBindings { get; }

        InputAction Find(string actionName);
        bool TryGetBindingInfo(string actionName, out GameInputBindingInfo bindingInfo);
        string Display(string actionName);

        /// <summary>
        /// What an action reads on one particular kind of hardware, whatever the player is holding
        /// right now - which is what a settings screen showing both devices on their own tabs
        /// needs, and what <see cref="Display"/> deliberately does not give.
        ///
        /// Works for every action, not only the re-bindable ones, so a screen can also report the
        /// controls it does not let the player move. Empty when that action has no binding on that
        /// device at all.
        /// </summary>
        string DisplayFor(string actionName, InputScheme scheme);

        /// <summary>
        /// An action's binding PATH on one kind of hardware, effective path so a re-bind is included,
        /// or empty when it has none there. Where <see cref="DisplayFor"/> is for showing a control to
        /// the player, this is for comparing two of them - which the re-bind conflict check needs for
        /// the actions a player is not allowed to move and which therefore never appear in a draft.
        /// </summary>
        string PathFor(string actionName, InputScheme scheme);

        InputRebindDraft CreateRebindDraft();

        /// <summary>
        /// A draft over one kind of hardware's bindings. The keyboard and the pad are edited
        /// separately - they are separate lists on separate tabs, and a key taken on one has
        /// nothing to say about a button taken on the other.
        /// </summary>
        InputRebindDraft CreateRebindDraft(InputScheme scheme);

        IReadOnlyList<GameInputBindingInfo> RebindableFor(InputScheme scheme);

        /// <summary>
        /// Applies a complete draft, persists it and raises <see cref="BindingsChanged"/>. This is
        /// primarily called by <see cref="InputRebindDraft.Apply"/>.
        /// </summary>
        void ApplyBindingOverrides(IReadOnlyDictionary<Guid, string> effectivePathsByBindingId);
    }

    /// <summary>Stable action names shared by gameplay, HUD hints and the settings screen.</summary>
    public static class GameInputActions
    {
        public const string Throw = "Throw";
        public const string ToggleHand = "ToggleHand";
        public const string ToggleAlbum = "ToggleAlbum";
        public const string ToggleUpgrades = "ToggleUpgrades";
        public const string Sprint = "Sprint";
        public const string Interact = "Interact";
        public const string FlipCard = "FlipCard";
        public const string CardMagnet = "CardMagnet";
        public const string HandSort = "HandSort";
        public const string SmartAlbumOpen = "SmartAlbumOpen";
        public const string Levitate = "Levitate";
        public const string MuscleMemory = "MuscleMemory";
        public const string Zoom = "Zoom";

        /// <summary>
        /// Turning the album's pages from the keyboard. Only ever read while the album is open, so
        /// these two are free to sit on keys the room uses for nothing.
        /// </summary>
        public const string AlbumPreviousPage = "AlbumPreviousPage";

        public const string AlbumNextPage = "AlbumNextPage";

        /// <summary>
        /// Backing out of whatever the player is inside: a card close-up, the album, the upgrades
        /// screen, a rebind prompt - and, when none of them holds the room, raising the pause menu.
        /// Escape on the keyboard, Start on a pad.
        ///
        /// Deliberately absent from <see cref="RebindableActionNames"/>. It was never rebindable
        /// when it was a bare Escape read, every panel in the game leans on it to get out, and a
        /// player who bound it to something already taken would have no way back to the settings
        /// screen to undo that.
        /// </summary>
        public const string Cancel = "Cancel";

        /// <summary>
        /// Backing out of one layer without touching what is behind it - B on a pad. Where
        /// <see cref="Cancel"/> is read by everything that can be inside something,
        /// <see cref="Back"/> is read only by the layer that is actually open, so in the room it
        /// falls through to whatever else that button does.
        ///
        /// Gamepad only: on the keyboard Escape already backs out of everything, and there is no
        /// second key that would want to.
        /// </summary>
        public const string Back = "Back";

        /// <summary>
        /// Raising and dismissing the pause menu, and nothing else. Escape on the keyboard, where
        /// it has always shared the key with backing out; Start on a pad, where it does not - a pad
        /// has a button for backing out and a separate one for "menu", and using them the other way
        /// round is the sort of thing a player notices immediately.
        /// </summary>
        public const string Pause = "Pause";

        /// <summary>Stepping the album's set list. Gamepad only - the mouse clicks the set it wants.</summary>
        public const string AlbumCategoryPrevious = "AlbumCategoryPrevious";

        public const string AlbumCategoryNext = "AlbumCategoryNext";

        /// <summary>
        /// Picking up the album's open category to move it up or down the list - held, on a pad,
        /// until it lifts; pressed again to put it down. Only a Discovery game's list is the
        /// player's to arrange, so only there does it do anything.
        ///
        /// Gamepad only: a mouse simply presses and holds the row it wants to move. Deliberately
        /// left out of both re-bindable lists, like the two category steps above - it lives on Y,
        /// which in the album no re-bindable action uses, and the album's hint names it by glyph
        /// rather than by a binding the player could have moved.
        /// </summary>
        public const string AlbumCategoryMove = "AlbumCategoryMove";

        /// <summary>
        /// Opening the close-up on the card in hand. Gamepad only, and it exists because the pad
        /// aims down the middle of the screen: the hand is authored well below that, so a pad player
        /// can never look at their own cards and the mouse's "click the card you are holding" has
        /// no equivalent.
        /// </summary>
        public const string InspectCard = "InspectCard";

        /// <summary>Carrying a card across the hand - what the wheel does on a mouse.</summary>
        public const string HandStepUp = "HandStepUp";

        public const string HandStepDown = "HandStepDown";

        /// <summary>
        /// Held to bring out every HUD button's label at once, the way hovering brings out one.
        ///
        /// On a pad it shares its button with <see cref="ToggleHand"/>, which only answers a quick
        /// tap - which is why the pad's half of it is not re-bindable: the pair only works as a
        /// pair, and letting one of them move would break the other. On the keyboard it is a key
        /// of its own with nothing to share, and re-binds like anything else.
        /// </summary>
        public const string Info = "Info";

        /// <summary>
        /// Opening the letters shelf - every letter the player has read, and how many are still out
        /// there. Pressed again, or Escape, closes it.
        ///
        /// Keyboard only. On a pad there is no button left to give it - every one is spoken for -
        /// and the HUD's count, which is the other half of this, cannot be clicked without a cursor;
        /// reaching the shelf on a pad is the HUD focus mode's business, not a binding's.
        /// </summary>
        public const string ToggleLetters = "ToggleLetters";

        /// <summary>
        /// Opening the wheel of everything the HUD can do - the skills, the album, the upgrades
        /// screen, the letters shelf, the hand's pile and fan. Pressed again, or Escape, closes it.
        ///
        /// It exists because two audiences cannot reach the HUD with a pointer at all. A pad has no
        /// cursor, and the HUD is deliberately beyond the reach of the pad's focus. And a player with
        /// the mouse-look option on has no cursor either: the camera holds it for as long as the room
        /// is theirs. Both of them get the same wheel, on a button of their own.
        /// </summary>
        public const string ToggleSkillWheel = "ToggleSkillWheel";

        /// <summary>Walking the room. Gamepad only - the keyboard keeps its own WASD reading.</summary>
        public const string Move = "Move";

        /// <summary>Turning the camera. Gamepad only, for the same reason as <see cref="Move"/>.</summary>
        public const string Look = "Look";

        /// <summary>Scrolling a panel, and stepping the album's set list. Gamepad only.</summary>
        public const string UiScroll = "UiScroll";

        private static readonly string[] RebindableActionNamesInternal =
        {
            Throw,
            ToggleHand,
            ToggleAlbum,
            ToggleUpgrades,
            Sprint,
            Interact,
            FlipCard,
            CardMagnet,
            HandSort,
            SmartAlbumOpen,
            Levitate,
            MuscleMemory,
            Zoom,
            AlbumPreviousPage,
            AlbumNextPage,

            // Keyboard only. The pad's half of this shares a button with switching the hand and
            // must stay where it is; see Info.
            Info,

            // Keyboard only, because it has no pad binding at all to re-bind; see ToggleLetters.
            ToggleLetters,

            ToggleSkillWheel,
        };

        public static IReadOnlyList<string> RebindableActionNames { get; } =
            Array.AsReadOnly(RebindableActionNamesInternal);

        /// <summary>
        /// What a player may re-bind on a pad.
        ///
        /// The room's actions, plus the three that only exist on a pad: opening the close-up on a
        /// card, and the two shoulder buttons that carry a card across the hand. Everything else a
        /// pad does is deliberately absent - the sticks, which are movement and camera rather than
        /// buttons; backing out and the pause menu, which every screen leans on to get out; and
        /// bringing up the HUD labels, which shares its button with switching the hand and only
        /// works as a pair with it.
        ///
        /// Two more are absent for reasons of their own. The wheel's north button is the way a pad
        /// reaches everything the HUD can do, so moving it could leave a pad with no way into the
        /// album, the upgrades screen or the letters shelf at all. And Levitate has no pad binding
        /// left to move: the wheel took its button, and on a pad it is cast from the wheel. It keeps
        /// its own key on the keyboard, where it is re-bindable as it always was.
        /// </summary>
        private static readonly string[] GamepadRebindableActionNamesInternal =
        {
            Interact,
            Throw,
            InspectCard,
            ToggleHand,
            HandStepUp,
            HandStepDown,
            ToggleAlbum,
            ToggleUpgrades,
            Sprint,
            Zoom,
            FlipCard,
            CardMagnet,
            HandSort,
            SmartAlbumOpen,
            MuscleMemory,
            AlbumPreviousPage,
            AlbumNextPage,
        };

        public static IReadOnlyList<string> GamepadRebindableActionNames { get; } =
            Array.AsReadOnly(GamepadRebindableActionNamesInternal);

        /// <summary>The actions a given kind of hardware lets the player re-bind.</summary>
        public static IReadOnlyList<string> RebindableFor(InputScheme scheme) =>
            scheme == InputScheme.Gamepad ? GamepadRebindableActionNames : RebindableActionNames;

        /// <summary>
        /// Where each action is listened to. Written down here because it is the one thing the
        /// input asset cannot say for itself: every action in the game lives in one map, and which
        /// of them are awake at any moment is decided by the code that reads them.
        ///
        /// Kept alongside the reader it describes:
        /// <list type="bullet">
        /// <item><description><see cref="InputActionContext.Room"/> - CardInputController, the
        /// camera controllers, the skill buttons.</description></item>
        /// <item><description><see cref="InputActionContext.CloseUp"/> - CardInspector and
        /// LetterInspector, and the album's own close-up, which share their controls.</description></item>
        /// <item><description><see cref="InputActionContext.Album"/> - CardAlbumView and
        /// AlbumGamepadCursor, while the close-up over them is not up.</description></item>
        /// <item><description><see cref="InputActionContext.Upgrades"/> - UpgradesView.</description></item>
        /// </list>
        /// </summary>
        private static readonly Dictionary<string, InputActionContext> ContextsByAction =
            new Dictionary<string, InputActionContext>(StringComparer.Ordinal)
            {
                { Throw, InputActionContext.Room },
                { ToggleHand, InputActionContext.Room },
                { ToggleAlbum, InputActionContext.Room | InputActionContext.Album },
                { ToggleUpgrades, InputActionContext.Room | InputActionContext.Upgrades },
                { Sprint, InputActionContext.Room },
                { Zoom, InputActionContext.Room },
                { CardMagnet, InputActionContext.Room },
                { HandSort, InputActionContext.Room },
                { SmartAlbumOpen, InputActionContext.Room },
                { Levitate, InputActionContext.Room },
                { MuscleMemory, InputActionContext.Room },

                // Picking a card up, in the room and off the album's page.
                { Interact, InputActionContext.Room | InputActionContext.Album },

                // Opening the close-up, from the hand and from the album's page. Never read by the
                // close-up itself, which is why it may share a button with FlipCard.
                { InspectCard, InputActionContext.Room | InputActionContext.Album },

                // Turning a card over, and only ever inside the close-up that is showing it.
                { FlipCard, InputActionContext.CloseUp },

                { AlbumPreviousPage, InputActionContext.Album },
                { AlbumNextPage, InputActionContext.Album },

                // Read only by the album, so it may share Y with the wheel, which is the room's.
                { AlbumCategoryMove, InputActionContext.Album },

                // Walking the category list, read by the album and nowhere else. They ship on the
                // d-pad's up and down, which the room reads as Hand Sort and Muscle Memory, and that
                // pairing is only sound because these two are the album's alone.
                { AlbumCategoryPrevious, InputActionContext.Album },
                { AlbumCategoryNext, InputActionContext.Album },

                // Holding the HUD's labels out. Read by the room - CardInputController and the HUD -
                // and by nothing drawn over it.
                { Info, InputActionContext.Room },

                // The wheel of everything on the HUD, opened and closed from the room. Room rather
                // than a context of its own, which is what lets it share the pad's north button with
                // the album's category move - the arrangement Levitate had there before it.
                { ToggleSkillWheel, InputActionContext.Room },

                // Opening the letters shelf from the room, and closing it from inside - which is a
                // close-up over the room, like a letter or a card held up to the light.
                { ToggleLetters, InputActionContext.Room | InputActionContext.CloseUp },

                // Carrying a card across the hand, which the hand answers wherever it is drawn.
                { HandStepUp, InputActionContext.Everywhere },
                { HandStepDown, InputActionContext.Everywhere },

                // Deliberately absent, which reads as everywhere: Cancel and Back really are read
                // by every screen in the game and by the wheel out in the room, Pause is read both
                // to open the pause menu and to close it, and Move, Look and UiScroll are sticks no
                // button can collide with. They are listed here rather than in the table so the
                // next reader can tell a decision from an oversight.
            };

        /// <summary>
        /// Where an action can fire. An action nobody has written down counts as being live
        /// everywhere, so a newly added one conflicts with everything until someone says otherwise -
        /// the safe way round, since the cost of that is one binding refused and the cost of the
        /// other is two actions quietly answering the same button.
        /// </summary>
        public static InputActionContext ContextsOf(string actionName)
        {
            return actionName != null
                   && ContextsByAction.TryGetValue(actionName, out InputActionContext contexts)
                ? contexts
                : InputActionContext.Everywhere;
        }

        /// <summary>
        /// Whether two actions may sit on the same button. They may exactly when there is no moment
        /// in the game at which both are being read - the pad's Inspect Card and Flip Card being
        /// the case this exists for: one opens the close-up and the other only works inside it, so
        /// one button doing both is not a clash but the point.
        /// </summary>
        public static bool MayShareBinding(string actionName, string otherActionName)
        {
            if (string.Equals(actionName, otherActionName, StringComparison.Ordinal))
                return true;

            return (ContextsOf(actionName) & ContextsOf(otherActionName)) == InputActionContext.None;
        }
    }

    /// <summary>
    /// The parts of the game that read input, as a set of flags. Two actions clash only where their
    /// sets overlap; see <see cref="GameInputActions.MayShareBinding"/>.
    /// </summary>
    [Flags]
    public enum InputActionContext
    {
        None = 0,

        /// <summary>Out in the room with nothing over it.</summary>
        Room = 1 << 0,

        /// <summary>Inside a card or a letter close-up.</summary>
        CloseUp = 1 << 1,

        /// <summary>The album, while no close-up is up over it.</summary>
        Album = 1 << 2,

        /// <summary>The upgrades screen.</summary>
        Upgrades = 1 << 3,

        Everywhere = Room | CloseUp | Album | Upgrades,
    }

    /// <summary>A snapshot of one keyboard-and-mouse binding in the live input asset.</summary>
    public sealed class GameInputBindingInfo
    {
        public string ActionName { get; }
        public Guid BindingId { get; }
        public int BindingIndex { get; }
        public string DefaultPath { get; }
        public string EffectivePath { get; }

        public GameInputBindingInfo(
            string actionName,
            Guid bindingId,
            int bindingIndex,
            string defaultPath,
            string effectivePath)
        {
            ActionName = actionName;
            BindingId = bindingId;
            BindingIndex = bindingIndex;
            DefaultPath = defaultPath ?? string.Empty;
            EffectivePath = effectivePath ?? string.Empty;
        }
    }

    public class InputActions : IInputActions, IDisposable
    {
        private const string BindingOverridesPlayerPrefsKey =
            "Vesolovsky.GameControls.BindingOverrides.v1";
        private const string KeyboardMouseBindingGroup = "Keyboard&Mouse";
        private const string GamepadBindingGroup = "Gamepad";

        private readonly InputActionAsset _asset;
        private readonly List<GameInputBindingInfo> _rebindableBindings =
            new List<GameInputBindingInfo>();
        private readonly List<GameInputBindingInfo> _gamepadBindings =
            new List<GameInputBindingInfo>();
        private readonly ReadOnlyCollection<GameInputBindingInfo> _readOnlyRebindableBindings;
        private readonly ReadOnlyCollection<GameInputBindingInfo> _readOnlyGamepadBindings;

        public event Action BindingsChanged;

        public InputActionAsset Asset => _asset;
        public IReadOnlyList<GameInputBindingInfo> RebindableBindings => _readOnlyRebindableBindings;

        // Optional so a scene whose asset has not been assigned yet still builds - it just logs and
        // hands out no actions, rather than tripping the whole container on a null argument.
        public InputActions([InjectOptional] InputActionAsset asset)
        {
            _asset = asset;
            _readOnlyRebindableBindings = _rebindableBindings.AsReadOnly();
            _readOnlyGamepadBindings = _gamepadBindings.AsReadOnly();

            if (_asset == null)
            {
                Debug.LogError($"[{nameof(InputActions)}] No {nameof(InputActionAsset)} assigned; " +
                               "no gameplay input will fire.");
                return;
            }

            LoadSavedBindingOverrides();
            RefreshBindingInfo();
            _asset.Enable();

            // Every label in the game that names a key asks this service for the text, and every
            // one of them has to change the moment the player picks up a pad. They already redraw
            // on BindingsChanged - rebinding a key is the same problem - so the scheme switch is
            // reported the same way rather than through a second channel nobody is listening on.
            ActiveInputScheme.Changed += OnSchemeChanged;
            GamepadGlyphs.Changed += OnGlyphsChanged;
        }

        private void OnSchemeChanged(InputScheme scheme) => BindingsChanged?.Invoke();

        private void OnGlyphsChanged() => BindingsChanged?.Invoke();

        public InputAction Find(string actionName)
        {
            if (_asset == null)
                return null;

            InputAction action = _asset.FindAction(actionName);
            if (action == null)
                Debug.LogError($"[{nameof(InputActions)}] The input asset has no action '{actionName}'.");

            return action;
        }

        public bool TryGetBindingInfo(string actionName, out GameInputBindingInfo bindingInfo)
        {
            for (int i = 0; i < _rebindableBindings.Count; i++)
            {
                if (!string.Equals(
                        _rebindableBindings[i].ActionName,
                        actionName,
                        StringComparison.Ordinal))
                    continue;

                bindingInfo = _rebindableBindings[i];
                return true;
            }

            bindingInfo = null;
            return false;
        }

        public string Display(string actionName)
        {
            // Whatever the player is actually holding, and only that. Showing both at once - which
            // is what Unity does when asked for an action with two bindings - reads as "4 | Y" on a
            // keyboard, which is a worse answer than either half of it.
            if (ActiveInputScheme.IsGamepad)
            {
                string gamepadPath = FindGamepadPath(actionName);
                if (!string.IsNullOrEmpty(gamepadPath))
                    return GamepadGlyphs.Format(gamepadPath);

                // An action with no pad binding at all - the letters shelf, Levitate since the
                // wheel took its button. Falling through from here would reach the re-bindable list,
                // which is the KEYBOARD one, and answer a pad player with a keycap for a key they
                // may not even have. Nothing is the honest answer: a label built on this trims the
                // brackets away and reads as the bare phrase.
                return string.Empty;
            }

            if (!TryGetBindingInfo(actionName, out GameInputBindingInfo bindingInfo))
                return "?";

            // Keys are drawn as keycaps for the same reason buttons are drawn as buttons: a picture
            // of the thing under the player's finger is read faster than its name. Where the sheet
            // has no icon this falls back to the upper-case label these hints have always used;
            // settings drafts go through InputRebindDraft.GetDisplay(), which keeps Unity's own
            // friendly title casing and no glyphs, because that list is read rather than glanced at.
            return GamepadGlyphs.Format(bindingInfo.EffectivePath);
        }

        public string PathFor(string actionName, InputScheme scheme) =>
            FindPath(
                actionName,
                scheme == InputScheme.Gamepad ? GamepadBindingGroup : KeyboardMouseBindingGroup);

        public string DisplayFor(string actionName, InputScheme scheme)
        {
            string path = FindPath(
                actionName,
                scheme == InputScheme.Gamepad ? GamepadBindingGroup : KeyboardMouseBindingGroup);

            return string.IsNullOrEmpty(path) ? string.Empty : GamepadGlyphs.Format(path);
        }

        /// <summary>
        /// The path of an action's gamepad binding, or empty when it has none. See
        /// <see cref="FindPath"/>.
        /// </summary>
        private string FindGamepadPath(string actionName) =>
            FindPath(actionName, GamepadBindingGroup);

        /// <summary>
        /// An action's binding on one kind of hardware, as its effective path so a re-bind is
        /// included. Read off the asset rather than from the cached lists, which only ever held the
        /// re-bindable actions - and half of what this is asked about is the actions that are not.
        /// See <see cref="RefreshBindingInfo"/>.
        /// </summary>
        private string FindPath(string actionName, string group)
        {
            if (_asset == null || string.IsNullOrEmpty(actionName))
                return string.Empty;

            InputAction action = _asset.FindAction(actionName);
            if (action == null)
                return string.Empty;

            for (int i = 0; i < action.bindings.Count; i++)
            {
                InputBinding binding = action.bindings[i];
                if (binding.isComposite || binding.isPartOfComposite)
                    continue;

                if (BindingBelongsToGroup(binding.groups, group))
                    return binding.effectivePath;
            }

            return string.Empty;
        }

        public InputRebindDraft CreateRebindDraft() => CreateRebindDraft(InputScheme.KeyboardMouse);

        public InputRebindDraft CreateRebindDraft(InputScheme scheme)
        {
            return new InputRebindDraft(this, scheme);
        }

        public IReadOnlyList<GameInputBindingInfo> RebindableFor(InputScheme scheme) =>
            scheme == InputScheme.Gamepad ? _readOnlyGamepadBindings : _readOnlyRebindableBindings;

        public void ApplyBindingOverrides(IReadOnlyDictionary<Guid, string> effectivePathsByBindingId)
        {
            if (_asset == null)
                return;
            if (effectivePathsByBindingId == null)
                throw new ArgumentNullException(nameof(effectivePathsByBindingId));

            bool assetWasEnabled = _asset.enabled;
            if (assetWasEnabled)
                _asset.Disable();

            try
            {
                // Work from fresh binding data in case another system changed the asset after this
                // service was constructed.
                RefreshBindingInfo();

                // Both lists, because a draft only ever carries one kind of hardware and either can
                // be the one being applied. A binding id belongs to exactly one of them, so walking
                // both simply finds whichever it was.
                ApplyTo(_rebindableBindings, effectivePathsByBindingId);
                ApplyTo(_gamepadBindings, effectivePathsByBindingId);

                PlayerPrefs.SetString(
                    BindingOverridesPlayerPrefsKey,
                    _asset.SaveBindingOverridesAsJson());
                PlayerPrefs.Save();
                RefreshBindingInfo();
            }
            finally
            {
                if (assetWasEnabled)
                    _asset.Enable();
            }

            BindingsChanged?.Invoke();
        }

        public void Dispose()
        {
            ActiveInputScheme.Changed -= OnSchemeChanged;
            GamepadGlyphs.Changed -= OnGlyphsChanged;

            if (_asset != null)
                _asset.Disable();
        }

        private void LoadSavedBindingOverrides()
        {
            if (!PlayerPrefs.HasKey(BindingOverridesPlayerPrefsKey))
                return;

            string json = PlayerPrefs.GetString(BindingOverridesPlayerPrefsKey, string.Empty);
            if (string.IsNullOrWhiteSpace(json))
                return;

            try
            {
                // Must happen before Enable(), otherwise gameplay can observe one frame of defaults.
                _asset.LoadBindingOverridesFromJson(json);
            }
            catch (Exception exception)
            {
                Debug.LogWarning(
                    $"[{nameof(InputActions)}] Saved binding overrides could not be loaded and " +
                    $"will be ignored. {exception.Message}");
                PlayerPrefs.DeleteKey(BindingOverridesPlayerPrefsKey);
                PlayerPrefs.Save();
            }
        }

        private void RefreshBindingInfo()
        {
            Collect(_rebindableBindings, GameInputActions.RebindableActionNames,
                KeyboardMouseBindingGroup);

            Collect(_gamepadBindings, GameInputActions.GamepadRebindableActionNames,
                GamepadBindingGroup);
        }

        private void Collect(
            List<GameInputBindingInfo> into, IReadOnlyList<string> actionNames, string group)
        {
            into.Clear();
            if (_asset == null)
                return;

            for (int actionIndex = 0; actionIndex < actionNames.Count; actionIndex++)
            {
                string actionName = actionNames[actionIndex];
                InputAction action = _asset.FindAction(actionName);
                if (action == null)
                {
                    Debug.LogError(
                        $"[{nameof(InputActions)}] Rebindable action '{actionName}' is missing.");
                    continue;
                }

                if (!TryFindBinding(action, group, out int bindingIndex))
                {
                    Debug.LogError(
                        $"[{nameof(InputActions)}] Rebindable action '{actionName}' has no " +
                        $"'{group}' binding.");
                    continue;
                }

                InputBinding binding = action.bindings[bindingIndex];
                into.Add(new GameInputBindingInfo(
                    actionName,
                    binding.id,
                    bindingIndex,
                    binding.path,
                    binding.effectivePath));
            }
        }

        /// <summary>
        /// Writes whatever of a draft belongs to this list. A binding id belongs to exactly one
        /// kind of hardware, so both lists are offered the same dictionary and each takes its own.
        /// </summary>
        private void ApplyTo(
            List<GameInputBindingInfo> bindings,
            IReadOnlyDictionary<Guid, string> effectivePathsByBindingId)
        {
            for (int i = 0; i < bindings.Count; i++)
            {
                GameInputBindingInfo bindingInfo = bindings[i];
                if (!effectivePathsByBindingId.TryGetValue(bindingInfo.BindingId, out string path))
                    continue;

                InputAction action = _asset.FindAction(bindingInfo.ActionName);
                if (action == null || bindingInfo.BindingIndex >= action.bindings.Count)
                    continue;

                action.RemoveBindingOverride(bindingInfo.BindingIndex);

                string requestedPath = path ?? string.Empty;
                if (!string.Equals(
                        requestedPath,
                        bindingInfo.DefaultPath,
                        StringComparison.OrdinalIgnoreCase))
                {
                    // An empty override deliberately disables the binding and is displayed as '-'.
                    action.ApplyBindingOverride(bindingInfo.BindingIndex, requestedPath);
                }
            }
        }
        private static bool TryFindBinding(InputAction action, string group, out int bindingIndex)
        {
            for (int i = 0; i < action.bindings.Count; i++)
            {
                InputBinding binding = action.bindings[i];
                if (binding.isComposite || binding.isPartOfComposite)
                    continue;
                if (!BindingBelongsToGroup(binding.groups, group))
                    continue;

                bindingIndex = i;
                return true;
            }

            bindingIndex = -1;
            return false;
        }

        private static bool BindingBelongsToGroup(string groups, string expectedGroup)
        {
            if (string.IsNullOrEmpty(groups))
                return false;

            string[] bindingGroups = groups.Split(';');
            for (int i = 0; i < bindingGroups.Length; i++)
            {
                if (string.Equals(
                        bindingGroups[i].Trim(),
                        expectedGroup,
                        StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }
    }
}
