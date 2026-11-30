using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.TextCore;

namespace Vesolovsky.Core.Services.Input
{
    /// <summary>
    /// The Steam Deck button glyphs as an inline TextMesh Pro sprite asset, so any prompt string
    /// can carry a button the same way it carries a key name: "Press &lt;sprite=...&gt; to throw".
    ///
    /// The asset is built once, at first use, from one atlas texture in Resources - a fixed grid of
    /// square cells in the order of <see cref="CellNames"/>. Building it in code keeps the atlas a
    /// plain PNG that can be redrawn without re-slicing anything in the editor. If the texture or
    /// the TMP sprite shader is missing, <see cref="Tag"/> returns null and callers fall back to
    /// the key name, so a broken atlas can never put a raw tag on screen.
    /// </summary>
    public static class ControllerGlyphSprites
    {
        public const string AssetName = "SteamDeckGlyphs";

        private const string AtlasResourcePath = "ControllerGlyphs/SteamDeckGlyphs";
        private const int Columns = 8;
        private const int CellSize = 128;

        // TMP sizes an inline sprite to the font's ascent line. The buttons are drawn a little
        // larger than that so they still read at the Deck's 800p, where HUD text is ~19px tall.
        private const float GlyphScale = 1.15f;

        // Where the glyph's top sits above the baseline, as a share of its height. Chosen so the
        // button is centred on the capitals around it rather than standing on the baseline.
        private const float BearingYRatio = 0.81f;

        // Row-major from the top-left cell; must match the atlas image.
        private static readonly string[] CellNames =
        {
            ControllerGlyphNames.A, ControllerGlyphNames.B, ControllerGlyphNames.X, ControllerGlyphNames.Y,
            ControllerGlyphNames.L1, ControllerGlyphNames.R1, ControllerGlyphNames.L2, ControllerGlyphNames.R2,

            ControllerGlyphNames.L3, ControllerGlyphNames.R3, ControllerGlyphNames.L4, ControllerGlyphNames.R4,
            ControllerGlyphNames.L5, ControllerGlyphNames.R5, ControllerGlyphNames.View, ControllerGlyphNames.Menu,

            ControllerGlyphNames.DpadUp, ControllerGlyphNames.DpadRight, ControllerGlyphNames.DpadDown,
            ControllerGlyphNames.DpadLeft, ControllerGlyphNames.LeftStick, ControllerGlyphNames.RightStick,
            ControllerGlyphNames.LeftTrackpad, ControllerGlyphNames.RightTrackpad,
        };

        // Shoulder and trigger buttons are drawn wider than tall. Their glyph rect is cropped to the
        // drawn band (top offset and height within the cell, in pixels), so TMP gives them the same
        // height as the round buttons and lets them be wider, instead of shrinking them to fit a
        // square.
        private static readonly Dictionary<string, (int top, int height)> VerticalCrops =
            new Dictionary<string, (int top, int height)>
            {
                { ControllerGlyphNames.L1, (16, 96) },
                { ControllerGlyphNames.R1, (16, 96) },
                { ControllerGlyphNames.L2, (9, 110) },
                { ControllerGlyphNames.R2, (9, 110) },
                { ControllerGlyphNames.L4, (18, 92) },
                { ControllerGlyphNames.R4, (18, 92) },
                { ControllerGlyphNames.L5, (18, 92) },
                { ControllerGlyphNames.R5, (18, 92) },
            };

        private static TMP_SpriteAsset _asset;
        private static bool _attempted;

        /// <summary>
        /// The rich-text tag that draws a glyph inline, or null if the glyph is unknown or the
        /// sprite asset could not be built. The text it goes into needs rich text enabled.
        /// </summary>
        public static string Tag(string glyphName)
        {
            if (string.IsNullOrEmpty(glyphName) || Array.IndexOf(CellNames, glyphName) < 0)
                return null;

            if (!EnsureAsset())
                return null;

            return $"<sprite=\"{AssetName}\" name=\"{glyphName}\">";
        }

        private static bool EnsureAsset()
        {
            if (_asset != null)
                return true;

            // One attempt per session: if the atlas is missing the warning is logged once and every
            // prompt quietly keeps its key name.
            if (_attempted)
                return false;

            _attempted = true;

            try
            {
                _asset = Build();
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[{nameof(ControllerGlyphSprites)}] Could not build the glyph sprite asset: {e}");
                _asset = null;
            }

            return _asset != null;
        }

        private static TMP_SpriteAsset Build()
        {
            var atlas = Resources.Load<Texture2D>(AtlasResourcePath);
            if (atlas == null)
            {
                Debug.LogWarning($"[{nameof(ControllerGlyphSprites)}] No glyph atlas at Resources/{AtlasResourcePath}.");
                return null;
            }

            Shader shader = FindSpriteShader();
            if (shader == null)
            {
                Debug.LogWarning($"[{nameof(ControllerGlyphSprites)}] The TextMeshPro/Sprite shader is not available.");
                return null;
            }

            var material = new Material(shader) { name = AssetName + " Material" };
            material.SetTexture(ShaderUtilities.ID_MainTex, atlas);

            // TMP treats a sprite asset with a material but no version as a legacy (pre-1.1.0)
            // asset and "upgrades" it from its old sprite list - which would wipe the tables built
            // below. The version has no public setter, so it is stamped through the serializer
            // before the material goes on.
            var asset = ScriptableObject.CreateInstance<TMP_SpriteAsset>();
            JsonUtility.FromJsonOverwrite("{\"m_Version\":\"1.1.0\"}", asset);

            if (asset.version != "1.1.0")
            {
                Debug.LogWarning($"[{nameof(ControllerGlyphSprites)}] Could not stamp the sprite asset version.");
                UnityEngine.Object.Destroy(asset);
                return null;
            }

            asset.name = AssetName;
            asset.hideFlags = HideFlags.DontSave;
            asset.spriteSheet = atlas;
            asset.material = material;
            asset.hashCode = TMP_TextUtilities.GetSimpleHashCode(AssetName);
            asset.materialHashCode = TMP_TextUtilities.GetSimpleHashCode(material.name);

            int rows = Mathf.CeilToInt(CellNames.Length / (float)Columns);

            for (int i = 0; i < CellNames.Length; i++)
            {
                int column = i % Columns;
                int row = i / Columns;

                if ((column + 1) * CellSize > atlas.width || rows * CellSize > atlas.height)
                    throw new InvalidOperationException(
                        $"Atlas is {atlas.width}x{atlas.height}, too small for {CellNames.Length} cells of {CellSize}px.");

                (int top, int height) = VerticalCrops.TryGetValue(CellNames[i], out var crop)
                    ? crop
                    : (0, CellSize);

                // GlyphRect counts rows from the bottom of the texture; the atlas is laid out from
                // the top, the way it is drawn.
                int x = column * CellSize;
                int y = atlas.height - (row * CellSize + top + height);

                var metrics = new GlyphMetrics(
                    CellSize, height,
                    0f, height * BearingYRatio,
                    CellSize);

                var glyph = new TMP_SpriteGlyph(
                    (uint)i, metrics, new GlyphRect(x, y, CellSize, height), 1f, 0);

                asset.spriteGlyphTable.Add(glyph);
                asset.spriteCharacterTable.Add(new TMP_SpriteCharacter(0xFFFE, asset, glyph)
                {
                    name = CellNames[i],
                    scale = GlyphScale,
                });
            }

            asset.UpdateLookupTables();

            // Registered by name so "<sprite="SteamDeckGlyphs" ...>" resolves without a Resources
            // lookup and without touching the project's default sprite asset.
            MaterialReferenceManager.AddSpriteAsset(asset);
            return asset;
        }

        private static Shader FindSpriteShader()
        {
            // The default sprite asset ships in TMP's Resources, so its shader is always in the
            // build; Shader.Find is only the fallback.
            TMP_SpriteAsset fallback = TMP_Settings.defaultSpriteAsset;
            if (fallback != null && fallback.material != null && fallback.material.shader != null)
                return fallback.material.shader;

            return Shader.Find("TextMeshPro/Sprite");
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            _asset = null;
            _attempted = false;
        }
    }
}
