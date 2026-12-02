using System;
using System.Collections.Generic;

namespace Vesolovsky.Core.Services.Input
{
    /// <summary>
    /// The game's official Steam Deck controller configuration, written down from the game's side:
    /// which Deck control Steam Input turns into which key or mouse button.
    ///
    /// THIS TABLE MUST MATCH THE CONFIGURATION PUBLISHED IN STEAMWORKS (Steam Input settings for the
    /// app). Valve checks that the prompt on screen names the control that really performs the
    /// action, so change both together - see Docs/SteamDeck-ControllerConfig.md.
    ///
    /// Glyph names are the cells of the glyph atlas in <see cref="ControllerGlyphSprites"/>.
    /// </summary>
    public static class SteamDeckLayout
    {
        // Keyed by the normalized binding path (see Normalize). Only keys the official config maps
        // are listed; anything else - a key the player rebound to, say - falls back to its key name.
        private static readonly Dictionary<string, string> GlyphsByBinding =
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                // Pointer: the right trackpad moves the cursor, R2 (and a trackpad click) is the
                // left button, L2 the right button.
                { "<mouse>/leftbutton", ControllerGlyphNames.R2 },
                { "<mouse>/rightbutton", ControllerGlyphNames.L2 },

                // Face buttons.
                { "<keyboard>/space", ControllerGlyphNames.A },     // Flip card
                { "<keyboard>/escape", ControllerGlyphNames.B },    // Back / close
                { "<keyboard>/f", ControllerGlyphNames.X },         // Throw
                { "<keyboard>/b", ControllerGlyphNames.Y },         // Album

                // Shoulders, centre buttons and stick clicks.
                { "<keyboard>/u", ControllerGlyphNames.L1 },        // Upgrades
                { "<keyboard>/5", ControllerGlyphNames.R1 },        // Muscle memory
                { "<keyboard>/tab", ControllerGlyphNames.View },    // Hand layout
                { "<keyboard>/shift", ControllerGlyphNames.L3 },    // Sprint
                { "<keyboard>/z", ControllerGlyphNames.R3 },        // Zoom

                // D-pad: the four skills in their keyboard order, clockwise from up.
                { "<keyboard>/1", ControllerGlyphNames.DpadUp },    // Card magnet
                { "<keyboard>/2", ControllerGlyphNames.DpadRight }, // Hand sort
                { "<keyboard>/3", ControllerGlyphNames.DpadDown },  // Smart album open
                { "<keyboard>/4", ControllerGlyphNames.DpadLeft },  // Levitate
            };

        /// <summary>The Deck glyph for a keyboard/mouse binding path, or null when the config does not map it.</summary>
        public static string GlyphForBinding(string bindingPath)
        {
            string key = Normalize(bindingPath);
            if (key.Length == 0)
                return null;

            return GlyphsByBinding.TryGetValue(key, out string glyph) ? glyph : null;
        }

        /// <summary>The Deck glyph for a gesture prompt.</summary>
        public static string GlyphForGesture(InputGesture gesture)
        {
            switch (gesture)
            {
                // Native right stick - see CameraLookController. Dragging with L2 held on the
                // trackpad also still works, exactly as the right mouse button drag does.
                case InputGesture.RotateCamera:
                    return ControllerGlyphNames.RightStick;

                // The left trackpad is a scroll wheel in the official config.
                case InputGesture.CycleCards:
                    return ControllerGlyphNames.LeftTrackpad;

                case InputGesture.Move:
                    return ControllerGlyphNames.LeftStick;

                default:
                    return null;
            }
        }

        private static string Normalize(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                return string.Empty;

            string normalized = path.Trim().Replace(" ", string.Empty).ToLowerInvariant();

            switch (normalized)
            {
                case "<keyboard>/leftshift":
                case "<keyboard>/rightshift":
                    return "<keyboard>/shift";

                case "<keyboard>/digit1":
                    return "<keyboard>/1";
                case "<keyboard>/digit2":
                    return "<keyboard>/2";
                case "<keyboard>/digit3":
                    return "<keyboard>/3";
                case "<keyboard>/digit4":
                    return "<keyboard>/4";
                case "<keyboard>/digit5":
                    return "<keyboard>/5";

                default:
                    return normalized;
            }
        }
    }

    /// <summary>Names of the cells in the controller glyph atlas.</summary>
    public static class ControllerGlyphNames
    {
        public const string A = "a";
        public const string B = "b";
        public const string X = "x";
        public const string Y = "y";
        public const string L1 = "l1";
        public const string R1 = "r1";
        public const string L2 = "l2";
        public const string R2 = "r2";
        public const string L3 = "l3";
        public const string R3 = "r3";
        public const string L4 = "l4";
        public const string R4 = "r4";
        public const string L5 = "l5";
        public const string R5 = "r5";
        public const string View = "view";
        public const string Menu = "menu";
        public const string DpadUp = "dpad_up";
        public const string DpadRight = "dpad_right";
        public const string DpadDown = "dpad_down";
        public const string DpadLeft = "dpad_left";
        public const string LeftStick = "lstick";
        public const string RightStick = "rstick";
        public const string LeftTrackpad = "ltrackpad";
        public const string RightTrackpad = "rtrackpad";
    }
}
