using System;
using Steamworks;
using UnityEngine;
using Vesolovsky.Core.Services.Steam;

namespace Vesolovsky.Core.Services.Input
{
    /// <summary>Which family of button prompts the game is showing right now.</summary>
    public enum PromptStyle
    {
        /// <summary>Key caps and mouse buttons - "[F]", "[RMB]".</summary>
        KeyboardMouse,

        /// <summary>Steam Deck button glyphs, drawn inline from <see cref="ControllerGlyphSprites"/>.</summary>
        SteamDeck,
    }

    /// <summary>
    /// Decides whether prompts name keys or Steam Deck buttons, and turns a binding into the text a
    /// prompt shows.
    ///
    /// The game reads keyboard and mouse only. On a Steam Deck, Steam Input turns the Deck's buttons
    /// into those keys through the game's official controller configuration, so the game cannot
    /// tell from the input itself that a button rather than a key was pressed - every Deck press
    /// arrives as a key. Valve's Verified check asks that a Deck player never sees keyboard or
    /// mouse prompts, so on a Deck prompts show the Deck button that the official configuration
    /// maps onto each key (<see cref="SteamDeckLayout"/>), for the whole session. Moving the
    /// trackpad (which Steam presents as a mouse) never flips the prompts back to keys - Valve
    /// calls that out as a failure on its own.
    ///
    /// Everywhere else prompts stay exactly as they were.
    /// </summary>
    public static class ControllerPrompts
    {
        // Set by the Steam client on a Steam Deck (also in desktop mode), and the fallback for the
        // rare start where Steamworks has not come up yet.
        private const string SteamDeckEnvironmentVariable = "SteamDeck";

        // Lets the Deck prompts be checked on a desktop build: start it with -steamdeckprompts.
        private const string ForceDeckCommandLineFlag = "-steamdeckprompts";

        private static bool _detected;
        private static bool _environmentChecked;
        private static bool _environmentSaysDeck;
        private static bool _isSteamDeck;
        private static bool? _editorOverride;

        /// <summary>Raised when the prompt style changes, so anything showing a prompt redraws it.</summary>
        public static event Action StyleChanged;

        public static PromptStyle Style
        {
            get
            {
                if (_editorOverride.HasValue)
                    return _editorOverride.Value ? PromptStyle.SteamDeck : PromptStyle.KeyboardMouse;

                return IsSteamDeck ? PromptStyle.SteamDeck : PromptStyle.KeyboardMouse;
            }
        }

        public static bool UsesControllerGlyphs => Style != PromptStyle.KeyboardMouse;

        /// <summary>True on Steam Deck hardware, in Game Mode and desktop mode alike.</summary>
        public static bool IsSteamDeck
        {
            get
            {
                // Asked again until Steam has answered once: the first prompt can be built before
                // the Steam session is up, and an early "no" must not stick for the whole session.
                if (!_detected)
                    Detect();

                return _isSteamDeck;
            }
        }

        /// <summary>
        /// Editor/QA switch to preview the Deck prompts on a desktop. Pass null to go back to
        /// detecting the hardware. Raises <see cref="StyleChanged"/>.
        /// </summary>
        public static void SetPreviewOverride(bool? showSteamDeckPrompts)
        {
            PromptStyle before = Style;
            _editorOverride = showSteamDeckPrompts;

            if (Style != before)
                StyleChanged?.Invoke();
        }

        /// <summary>
        /// The prompt for one keyboard-or-mouse binding path, e.g. "&lt;Keyboard&gt;/f". On a Deck this
        /// is an inline glyph; otherwise (or for a key the Deck configuration does not map, such as
        /// one the player rebound themselves) it is null and the caller shows the key as before.
        /// </summary>
        public static string ControllerGlyphForBinding(string bindingPath)
        {
            if (!UsesControllerGlyphs)
                return null;

            string glyph = SteamDeckLayout.GlyphForBinding(bindingPath);
            return glyph != null ? ControllerGlyphSprites.Tag(glyph) : null;
        }

        /// <summary>
        /// The glyph for a gesture rather than a key - turning the camera, cycling the hand - or null
        /// when the keyboard/mouse prompts are showing.
        /// </summary>
        public static string ControllerGlyphForGesture(InputGesture gesture)
        {
            if (!UsesControllerGlyphs)
                return null;

            string glyph = SteamDeckLayout.GlyphForGesture(gesture);
            return glyph != null ? ControllerGlyphSprites.Tag(glyph) : null;
        }

        /// <summary>
        /// Fills a label format such as "Album [{0}]" with a prompt. Key names keep their brackets;
        /// a button glyph is already a drawn button, so the brackets around it are dropped -
        /// "Album [B]" becomes "Album (Y)", not "Album [(Y)]".
        /// </summary>
        public static string FormatLabel(string format, string prompt)
        {
            if (string.IsNullOrEmpty(format))
                return string.Empty;

            if (IsGlyph(prompt))
            {
                format = format
                    .Replace("<b>[{0}]</b>", "{0}")
                    .Replace("[{0}]", "{0}");
            }

            return string.Format(format, prompt);
        }

        /// <summary>Whether a prompt string is an inline glyph (and so needs rich text on).</summary>
        public static bool IsGlyph(string prompt) =>
            !string.IsNullOrEmpty(prompt) && prompt.IndexOf("<sprite", StringComparison.Ordinal) >= 0;

        private static void Detect()
        {
            bool steamAnswered = false;

            try
            {
                if (SteamService.IsRunning)
                {
                    _isSteamDeck = SteamUtils.IsSteamRunningOnSteamDeck();
                    steamAnswered = true;
                }
            }
            catch (Exception e)
            {
                // Steamworks missing on this platform; the environment check below still works.
                Debug.LogWarning($"[{nameof(ControllerPrompts)}] Steam Deck check failed: {e.Message}");
            }

            if (!_isSteamDeck)
            {
                // Read once: neither changes while the game runs, and this can be asked often
                // before Steam has answered.
                if (!_environmentChecked)
                {
                    _environmentSaysDeck =
                        Environment.GetEnvironmentVariable(SteamDeckEnvironmentVariable) == "1" ||
                        HasCommandLineFlag(ForceDeckCommandLineFlag);
                    _environmentChecked = true;
                }

                _isSteamDeck = _environmentSaysDeck;
            }

            // A positive answer is final; a negative one is final only once Steam itself said so.
            _detected = _isSteamDeck || steamAnswered;

            if (_detected && _isSteamDeck)
                Debug.Log($"[{nameof(ControllerPrompts)}] Steam Deck detected - showing Deck button prompts.");
        }

        private static bool HasCommandLineFlag(string flag)
        {
            try
            {
                foreach (string argument in Environment.GetCommandLineArgs())
                {
                    if (string.Equals(argument, flag, StringComparison.OrdinalIgnoreCase))
                        return true;
                }
            }
            catch (Exception)
            {
                // No command line on this platform.
            }

            return false;
        }

        /// <summary>EditorPrefs key behind the "Preview Steam Deck prompts" menu toggle.</summary>
        public const string EditorPreviewPrefKey = "CardsChaos.PreviewSteamDeckPrompts";

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            // Enter Play Mode without a domain reload keeps statics; start every session fresh.
            _detected = false;
            _isSteamDeck = false;
            _environmentChecked = false;
            _environmentSaysDeck = false;
            StyleChanged = null;
            _editorOverride = null;

#if UNITY_EDITOR
            // Picked up before any scene loads, so the HUD is built with Deck prompts from its
            // first frame when previewing.
            if (UnityEditor.EditorPrefs.GetBool(EditorPreviewPrefKey, false))
                _editorOverride = true;
#endif
        }
    }

    /// <summary>Prompts that name a motion rather than one key.</summary>
    public enum InputGesture
    {
        /// <summary>Turning the camera - right mouse button and drag on a keyboard.</summary>
        RotateCamera,

        /// <summary>Cycling the cards in the hand - the mouse wheel on a keyboard.</summary>
        CycleCards,

        /// <summary>Walking - WASD on a keyboard.</summary>
        Move,
    }
}
