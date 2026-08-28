using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace Vesolovsky.Core.Services.Input
{
    /// <summary>
    /// Which picture stands for which button, authored by dragging the picture in.
    ///
    /// Two earlier attempts at this mapped bindings onto the sheet by position in the atlas and
    /// both got it wrong, in the same way: the packs list their icons in one order, Unity's slicer
    /// numbers them in another, and neither promises to agree with the other. A number that is
    /// nearly right shows the wrong button, which is worse than showing no button - the player is
    /// told to press something that does nothing.
    ///
    /// So the mapping is not computed at all any more. Each row holds the sprite itself, picked in
    /// the inspector where the picture is visible while choosing it, and matched at runtime by the
    /// sprite's own name. Nothing depends on how the atlas is ordered, and re-slicing it changes
    /// nothing as long as the sprites keep their names.
    ///
    /// The rows are filled in for you: right-click the asset and choose "Fill in the bindings" and
    /// every control the game binds appears with its path and the words to fall back on, leaving
    /// only the pictures to drag.
    /// </summary>
    [CreateAssetMenu(
        fileName = "InputGlyphSettings",
        menuName = "CardsChaos/Input Glyph Settings",
        order = 0)]
    public class InputGlyphSettings : ScriptableObject
    {
        /// <summary>The path this asset is loaded from. Must sit in a Resources folder.</summary>
        public const string ResourcePath = "InputGlyphSettings";

        [Serializable]
        public class GlyphBinding
        {
            [Tooltip("The Input System path this picture stands for. Filled in for you; leave it be.")]
            public string Path;

            [Tooltip("The picture. Drag the sliced sprite in from the atlas - the picker shows " +
                     "what each one looks like, which is the whole point of authoring it this way.")]
            public Sprite Sprite;

            [Tooltip("What to write when there is no picture: before the sheets are made, and for " +
                     "anywhere a picture cannot be drawn at all.")]
            public string Text;
        }

        [Serializable]
        public class DeviceGlyphs
        {
            [Tooltip("The TextMeshPro sprite asset built from this device's atlas.")]
            public TMP_SpriteAsset SpriteAsset;

            public List<GlyphBinding> Bindings = new List<GlyphBinding>();
        }

        [Header("Placement")]
        [Tooltip("How far up or down a glyph sits against the line of text, in ems - so it holds " +
                 "at any font size. Negative moves it down. Icons are square and sit on the " +
                 "baseline by default, which leaves them looking too high next to lowercase text; " +
                 "somewhere around -0.15 usually drops them onto the middle of the line.")]
        [Range(-1f, 1f)]
        public float VerticalOffset = -0.15f;

        [Tooltip("How far sideways a glyph is nudged, in ems, and this one is a correction rather " +
                 "than a taste. Slicing an atlas with the pivot in the middle of each cell - which " +
                 "is Unity's default - makes TextMeshPro draw every icon half its own width to the " +
                 "left of where it belongs, and leave a gap of the same size after it. Half an em " +
                 "puts it back. Set this to 0 if the atlas is re-sliced with the pivot at the left " +
                 "edge, which fixes it properly at the source.")]
        [Range(-1f, 1f)]
        public float HorizontalOffset = 0.5f;

        [Tooltip("How big a glyph is relative to the text around it. 1 is exactly the line height, " +
                 "which is usually a touch large for an icon sitting inside a sentence.")]
        [Range(0.25f, 3f)]
        public float Scale = 1f;

        [Header("Devices")]
        public DeviceGlyphs Xbox = new DeviceGlyphs();
        public DeviceGlyphs PlayStation = new DeviceGlyphs();
        public DeviceGlyphs KeyboardMouse = new DeviceGlyphs();

        /// <summary>
        /// Anything edited here - a picture swapped, the placement nudged - has already been
        /// worked into the strings the labels are showing, so those have to be thrown away.
        /// </summary>
        private void OnValidate()
        {
            GamepadGlyphs.Invalidate();
        }

        /// <summary>
        /// Adds a row for every control the game binds, keeping any picture already dragged in.
        /// Safe to run again after new bindings are added - it only ever adds what is missing.
        /// </summary>
        [ContextMenu("Fill in the bindings")]
        public void FillInBindings()
        {
            Fill(Xbox, PadBindings);
            Fill(PlayStation, PlayStationBindings);
            Fill(KeyboardMouse, KeyboardMouseBindings);

#if UNITY_EDITOR
            UnityEditor.EditorUtility.SetDirty(this);
#endif
        }

        private static void Fill(DeviceGlyphs device, (string Path, string Text)[] wanted)
        {
            device.Bindings ??= new List<GlyphBinding>();

            for (int i = 0; i < wanted.Length; i++)
            {
                (string path, string text) = wanted[i];

                if (device.Bindings.Exists(binding => binding != null && binding.Path == path))
                    continue;

                device.Bindings.Add(new GlyphBinding { Path = path, Text = text });
            }
        }

        /// <summary>
        /// Every button on a pad this game binds anything to, and what it is called in writing.
        /// The names are the Xbox ones, which is what the game's own notes and its store page use.
        /// </summary>
        private static readonly (string Path, string Text)[] PadBindings =
        {
            ("<Gamepad>/buttonSouth", "A"),
            ("<Gamepad>/buttonEast", "B"),
            ("<Gamepad>/buttonWest", "X"),
            ("<Gamepad>/buttonNorth", "Y"),
            ("<Gamepad>/leftShoulder", "LB"),
            ("<Gamepad>/rightShoulder", "RB"),
            ("<Gamepad>/leftTrigger", "LT"),
            ("<Gamepad>/rightTrigger", "RT"),
            ("<Gamepad>/leftStick", "Left Stick"),
            ("<Gamepad>/rightStick", "Right Stick"),
            ("<Gamepad>/leftStickPress", "L3"),
            ("<Gamepad>/rightStickPress", "R3"),
            ("<Gamepad>/start", "Start"),
            ("<Gamepad>/select", "Back"),
            ("<Gamepad>/dpad/up", "D-Pad Up"),
            ("<Gamepad>/dpad/down", "D-Pad Down"),
            ("<Gamepad>/dpad/left", "D-Pad Left"),
            ("<Gamepad>/dpad/right", "D-Pad Right"),
        };

        /// <summary>
        /// The same buttons under the names printed on a PlayStation pad. Only the fallback words
        /// differ - a player holding a DualSense is not looking for a button marked A.
        /// </summary>
        private static readonly (string Path, string Text)[] PlayStationBindings =
        {
            ("<Gamepad>/buttonSouth", "Cross"),
            ("<Gamepad>/buttonEast", "Circle"),
            ("<Gamepad>/buttonWest", "Square"),
            ("<Gamepad>/buttonNorth", "Triangle"),
            ("<Gamepad>/leftShoulder", "L1"),
            ("<Gamepad>/rightShoulder", "R1"),
            ("<Gamepad>/leftTrigger", "L2"),
            ("<Gamepad>/rightTrigger", "R2"),
            ("<Gamepad>/leftStick", "Left Stick"),
            ("<Gamepad>/rightStick", "Right Stick"),
            ("<Gamepad>/leftStickPress", "L3"),
            ("<Gamepad>/rightStickPress", "R3"),
            ("<Gamepad>/start", "Options"),
            ("<Gamepad>/select", "Create"),
            ("<Gamepad>/dpad/up", "D-Pad Up"),
            ("<Gamepad>/dpad/down", "D-Pad Down"),
            ("<Gamepad>/dpad/left", "D-Pad Left"),
            ("<Gamepad>/dpad/right", "D-Pad Right"),
        };
        /// <summary>
        /// The keyboard and mouse side. Every letter and digit is here rather than only the ones
        /// bound today, because any of them can be bound tomorrow by a player rebinding a key -
        /// and a key with no picture falls back to its name, which is a worse answer than a picture.
        /// </summary>
        private static readonly (string Path, string Text)[] KeyboardMouseBindings = BuildKeyboard();

        private static (string Path, string Text)[] BuildKeyboard()
        {
            var rows = new List<(string, string)>();

            // The ones the game binds today come first, so the list opens on the icons that
            // actually matter and the long tail sits below them.
            rows.Add(("<Mouse>/leftButton", "LMB"));
            rows.Add(("<Mouse>/rightButton", "RMB"));
            rows.Add(("<Mouse>/middleButton", "MMB"));
            rows.Add(("<Mouse>/scroll", "Wheel"));
            rows.Add(("<Mouse>/forwardButton", "Mouse 5"));
            rows.Add(("<Mouse>/backButton", "Mouse 4"));

            for (char letter = 'a'; letter <= 'z'; letter++)
                rows.Add(($"<Keyboard>/{letter}", char.ToUpperInvariant(letter).ToString()));

            for (int digit = 0; digit <= 9; digit++)
                rows.Add(($"<Keyboard>/{digit}", digit.ToString()));

            for (int function = 1; function <= 12; function++)
                rows.Add(($"<Keyboard>/f{function}", $"F{function}"));

            rows.Add(("<Keyboard>/tab", "Tab"));
            rows.Add(("<Keyboard>/space", "Space"));
            rows.Add(("<Keyboard>/escape", "Esc"));
            rows.Add(("<Keyboard>/enter", "Enter"));
            rows.Add(("<Keyboard>/backspace", "Backspace"));

            // Both the "either one" control and the two real keys. A rebind captures whichever key
            // was actually pressed, so a player who reaches for the right-hand shift is bound to
            // that one specifically and needs its own picture.
            rows.Add(("<Keyboard>/shift", "Shift"));
            rows.Add(("<Keyboard>/leftShift", "Left Shift"));
            rows.Add(("<Keyboard>/rightShift", "Right Shift"));
            rows.Add(("<Keyboard>/ctrl", "Ctrl"));
            rows.Add(("<Keyboard>/leftCtrl", "Left Ctrl"));
            rows.Add(("<Keyboard>/rightCtrl", "Right Ctrl"));
            rows.Add(("<Keyboard>/alt", "Alt"));
            rows.Add(("<Keyboard>/leftAlt", "Left Alt"));
            rows.Add(("<Keyboard>/rightAlt", "Right Alt"));
            rows.Add(("<Keyboard>/leftMeta", "Win"));
            rows.Add(("<Keyboard>/rightMeta", "Win"));
            rows.Add(("<Keyboard>/contextMenu", "Menu"));

            rows.Add(("<Keyboard>/upArrow", "Up"));
            rows.Add(("<Keyboard>/downArrow", "Down"));
            rows.Add(("<Keyboard>/leftArrow", "Left"));
            rows.Add(("<Keyboard>/rightArrow", "Right"));

            rows.Add(("<Keyboard>/capsLock", "Caps Lock"));
            rows.Add(("<Keyboard>/insert", "Insert"));
            rows.Add(("<Keyboard>/delete", "Delete"));
            rows.Add(("<Keyboard>/home", "Home"));
            rows.Add(("<Keyboard>/end", "End"));
            rows.Add(("<Keyboard>/pageUp", "Page Up"));
            rows.Add(("<Keyboard>/pageDown", "Page Down"));
            rows.Add(("<Keyboard>/numLock", "Num Lock"));
            rows.Add(("<Keyboard>/printScreen", "Print Screen"));
            rows.Add(("<Keyboard>/scrollLock", "Scroll Lock"));
            rows.Add(("<Keyboard>/pause", "Pause"));

            rows.Add(("<Keyboard>/backquote", "`"));
            rows.Add(("<Keyboard>/minus", "-"));
            rows.Add(("<Keyboard>/equals", "="));
            rows.Add(("<Keyboard>/leftBracket", "["));
            rows.Add(("<Keyboard>/rightBracket", "]"));
            rows.Add(("<Keyboard>/backslash", "\\"));
            rows.Add(("<Keyboard>/slash", "/"));
            rows.Add(("<Keyboard>/semicolon", ";"));
            rows.Add(("<Keyboard>/quote", "'"));
            rows.Add(("<Keyboard>/comma", ","));
            rows.Add(("<Keyboard>/period", "."));

            for (int digit = 0; digit <= 9; digit++)
                rows.Add(($"<Keyboard>/numpad{digit}", $"Num {digit}"));

            rows.Add(("<Keyboard>/numpadEnter", "Num Enter"));
            rows.Add(("<Keyboard>/numpadPlus", "Num +"));
            rows.Add(("<Keyboard>/numpadMinus", "Num -"));
            rows.Add(("<Keyboard>/numpadMultiply", "Num *"));
            rows.Add(("<Keyboard>/numpadDivide", "Num /"));
            rows.Add(("<Keyboard>/numpadPeriod", "Num ."));
            rows.Add(("<Keyboard>/numpadEquals", "Num ="));

            return rows.ToArray();
        }    }
}
