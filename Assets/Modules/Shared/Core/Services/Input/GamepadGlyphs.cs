using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem.DualShock;

namespace Vesolovsky.Core.Services.Input
{
    /// <summary>
    /// What a binding looks like on screen: the button drawn inline where a picture has been
    /// authored for it, and its name in writing where one has not.
    ///
    /// The pictures come from <see cref="InputGlyphSettings"/>, where each one was chosen by
    /// looking at it. Nothing here works anything out from the order of the atlas - two earlier
    /// versions did, and both showed the wrong button, because the pack's own ordering and Unity's
    /// slicer do not have to agree. The sprite is matched by its own name, so re-slicing the atlas
    /// changes nothing.
    ///
    /// Which set is drawn follows the hardware, read fresh each time because a pad can be swapped
    /// mid-game. With no settings asset, or before any picture has been dragged in, every label
    /// reads exactly as it did before glyphs existed.
    ///
    /// Nothing here adds styling of its own beyond placing the glyph on the line. The labels and
    /// the authored hint lines already wrap the key in whatever they want it to look like.
    /// </summary>
    public static class GamepadGlyphs
    {
        private static InputGlyphSettings _settings;
        private static bool _settingsLoaded;

        /// <summary>
        /// Resolved sprite tags, keyed by binding path and device. Building one means a walk of
        /// the settings and a name lookup in the sheet, and the same handful of bindings are asked
        /// for on every label, every time a scheme changes.
        /// </summary>
        private static readonly Dictionary<string, string> Resolved =
            new Dictionary<string, string>();

        private static InputGlyphSettings Settings
        {
            get
            {
                if (_settingsLoaded)
                    return _settings;

                _settingsLoaded = true;
                _settings = Resources.Load<InputGlyphSettings>(InputGlyphSettings.ResourcePath);

                Register(_settings);

                return _settings;
            }
        }

        /// <summary>
        /// Introduces the sheets to TextMeshPro by name.
        ///
        /// A &lt;sprite="Name"&gt; tag is resolved by asking TextMeshPro for a sheet with that
        /// name, and left to itself it only knows the ones sitting in a Resources folder. Saying so
        /// up front means the sheets can live wherever they are most convenient - beside the atlases
        /// they were built from - and only the settings asset has to be somewhere findable.
        /// </summary>
        private static void Register(InputGlyphSettings settings)
        {
            if (settings == null)
                return;

            Register(settings.Xbox?.SpriteAsset);
            Register(settings.PlayStation?.SpriteAsset);
            Register(settings.KeyboardMouse?.SpriteAsset);
        }

        private static void Register(TMP_SpriteAsset sheet)
        {
            if (sheet == null)
                return;

            int hashCode = TMP_TextUtilities.GetSimpleHashCode(sheet.name);

            if (!MaterialReferenceManager.TryGetSpriteAsset(hashCode, out _))
                MaterialReferenceManager.AddSpriteAsset(hashCode, sheet);
        }

        /// <summary>
        /// Throws away what has been resolved so far. For the editor, where the settings asset can
        /// be edited while the game is running and the labels should answer the change.
        /// </summary>
        /// <summary>
        /// Raised when what a binding looks like has changed. The labels already redraw on this
        /// signal for a rebound key, so tuning the placement in the inspector goes down the same
        /// path - without it the sliders appear to do nothing until something else happens to
        /// make a label rebuild itself.
        /// </summary>
        public static event System.Action Changed;

        public static void Invalidate()
        {
            Resolved.Clear();
            _settings = null;
            _settingsLoaded = false;

            Changed?.Invoke();
        }

        /// <summary>How a binding reads on screen.</summary>
        public static string Format(string bindingPath)
        {
            if (string.IsNullOrWhiteSpace(bindingPath))
                return "-";

            // On a Steam Deck every prompt names the Deck's own control, drawn from the Deck sheet -
            // for a pad binding (Steam handing the game the Deck as a gamepad) and for a key or
            // mouse button the official Steam Input configuration puts on a Deck control alike, so
            // touching the trackpad never turns the prompts back into keys. Anything the Deck has
            // no control for keeps its ordinary prompt below.
            string deck = SteamDeckGlyph(bindingPath);
            if (deck != null)
                return deck;

            bool pad = bindingPath.TrimStart().StartsWith("<Gamepad>", System.StringComparison.OrdinalIgnoreCase);

            // Only a pad has two possible answers for one path, so only a pad needs the family in
            // the key. Keeping it out for everything else halves the table.
            bool playStation = pad && ActiveInputScheme.ActiveGamepad is DualShockGamepad;
            string key = playStation ? "ps:" + bindingPath : bindingPath;

            if (Resolved.TryGetValue(key, out string cached))
                return cached;

            string resolved = Resolve(bindingPath, pad, playStation);
            Resolved[key] = resolved;

            return resolved;
        }

        private static string SteamDeckGlyph(string bindingPath)
        {
            if (!Vesolovsky.Core.Services.Settings.SteamDeckDetector.IsSteamDeck)
                return null;

            string name = SteamDeckLayout.GlyphForAnyBinding(bindingPath);
            return name != null ? ControllerGlyphSprites.Tag(name) : null;
        }

        /// <summary>
        /// The words alone, never a picture. For a log line, and for the rebinding list, which is
        /// read rather than glanced at and wants the key spelled out.
        /// </summary>
        public static string FormatText(string bindingPath)
        {
            if (string.IsNullOrWhiteSpace(bindingPath))
                return "-";

            InputGlyphSettings settings = Settings;

            if (settings != null)
            {
                bool pad = bindingPath.TrimStart().StartsWith("<Gamepad>", System.StringComparison.OrdinalIgnoreCase);
                bool playStation = pad && ActiveInputScheme.ActiveGamepad is DualShockGamepad;

                InputGlyphSettings.GlyphBinding binding =
                    Find(DeviceFor(settings, pad, playStation), bindingPath);

                if (binding != null && !string.IsNullOrWhiteSpace(binding.Text))
                    return binding.Text;
            }

            return InputBindingDisplay.Format(bindingPath);
        }

        private static string Resolve(string bindingPath, bool pad, bool playStation)
        {
            InputGlyphSettings settings = Settings;
            if (settings == null)
                return Fallback(bindingPath);

            InputGlyphSettings.DeviceGlyphs device = DeviceFor(settings, pad, playStation);
            InputGlyphSettings.GlyphBinding binding = Find(device, bindingPath);

            if (binding == null)
                return Fallback(bindingPath);

            string tag = Tag(device, binding.Sprite, settings);

            if (tag != null)
                return tag;

            return !string.IsNullOrWhiteSpace(binding.Text)
                ? binding.Text
                : Fallback(bindingPath);
        }

        /// <summary>
        /// The inline tag for one picture, placed on the line.
        ///
        /// A sprite sits on the baseline by default, which for a square icon leaves it riding above
        /// the lowercase letters around it. The vertical offset drops it onto the middle of the
        /// line and is written in ems, so it holds at whatever size the label is set to. Both
        /// numbers live on the settings asset, so getting the placement right is one field to drag
        /// rather than an edit here.
        /// </summary>
        private static string Tag(
            InputGlyphSettings.DeviceGlyphs device, Sprite sprite, InputGlyphSettings settings)
        {
            if (sprite == null || device.SpriteAsset == null)
                return null;

            // By name, because that is the one thing the sprite and the sheet's entry are
            // guaranteed to agree on however the atlas was sliced or ordered.
            int index = device.SpriteAsset.GetSpriteIndexFromName(sprite.name);
            if (index < 0)
            {
                Debug.LogWarning(
                    $"[{nameof(GamepadGlyphs)}] '{device.SpriteAsset.name}' has no sprite called " +
                    $"'{sprite.name}'. The sprite asset and the picture picked in the glyph " +
                    "settings come from different atlases.");

                return null;
            }

            string glyph = $"<sprite=\"{device.SpriteAsset.name}\" index={index}>";

            if (!Mathf.Approximately(settings.Scale, 1f))
                glyph = $"<size={Number(settings.Scale * 100f)}%>{glyph}</size>";

            // Pushed right, then the pen pulled back by the same amount. The push is what puts a
            // centre-pivot icon back over the space it was given; pulling the pen back afterwards
            // is what stops that push from also widening the line, so the icon ends up occupying
            // exactly its own advance and the words around it close up properly.
            if (!Mathf.Approximately(settings.HorizontalOffset, 0f))
            {
                glyph = $"<space={Number(settings.HorizontalOffset)}em>{glyph}" +
                        $"<space={Number(-settings.HorizontalOffset)}em>";
            }

            if (!Mathf.Approximately(settings.VerticalOffset, 0f))
                glyph = $"<voffset={Number(settings.VerticalOffset)}em>{glyph}</voffset>";

            return glyph;
        }

        /// <summary>
        /// A number the way TextMeshPro reads one, which is not the way this machine writes one.
        ///
        /// Its tag parser takes a dot as the decimal separator and treats a comma as the end of the
        /// number - it stops there and keeps whatever it has. On any machine set to a locale that
        /// writes decimals with a comma, which is most of Europe, a half would be written "0,5" and
        /// arrive as 0. Whole numbers came through fine, so the setting looked like it worked at
        /// the ends of its range and did nothing in between.
        /// </summary>
        private static string Number(float value) =>
            value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);

        private static InputGlyphSettings.DeviceGlyphs DeviceFor(
            InputGlyphSettings settings, bool pad, bool playStation)
        {
            if (!pad)
                return settings.KeyboardMouse;

            return playStation ? settings.PlayStation : settings.Xbox;
        }

        private static InputGlyphSettings.GlyphBinding Find(
            InputGlyphSettings.DeviceGlyphs device, string bindingPath)
        {
            if (device?.Bindings == null)
                return null;

            for (int i = 0; i < device.Bindings.Count; i++)
            {
                InputGlyphSettings.GlyphBinding binding = device.Bindings[i];

                if (binding != null
                    && string.Equals(binding.Path, bindingPath, System.StringComparison.OrdinalIgnoreCase))
                    return binding;
            }

            return null;
        }

        /// <summary>Exactly how these labels read before glyphs existed: the short name, capitalised.</summary>
        private static string Fallback(string bindingPath) =>
            InputBindingDisplay.Format(bindingPath).ToUpperInvariant();
    }
}
