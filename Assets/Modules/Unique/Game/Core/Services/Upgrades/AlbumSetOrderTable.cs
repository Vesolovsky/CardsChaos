using System.Collections.Generic;
using UnityEngine;

namespace Vesolovsky.Game.Services.Upgrades
{
    /// <summary>
    /// The baked album order, one list of set ids per language, read once off a text asset.
    ///
    /// The order is data rather than a sort made at runtime, and that is a deliberate trade. The
    /// album's order decides the A-to-Z achievement, and a runtime <c>string.Compare</c> would hand
    /// that decision to whatever collation the player's build happens to carry: two players in the
    /// same language could be shown different orders, and an engine upgrade could quietly reorder
    /// the album and kill a run in progress with nothing to warn them. Baked, the order is the same
    /// on every platform for ever, and a change to it shows up in a diff.
    ///
    /// Baking is also the only way Japanese can be right at all. A Japanese name beginning with a
    /// kanji sorts by code point rather than by how it is read, so the list came out in no order a
    /// Japanese reader would recognise. The bake sorts on authored readings instead - see
    /// <c>Docs/AlbumSetSortKeys.csv</c>.
    ///
    /// A language with no line here, or a set the bake has not seen, falls back to the English
    /// order. That is the right failure: a newly added set appears in a sensible place in every
    /// language until someone re-bakes, rather than vanishing from the list.
    /// </summary>
    public static class AlbumSetOrderTable
    {
        private const string LogPrefix = "[AlbumSetOrder]";

        /// <summary>In Resources, so nothing has to carry an inspector reference to it.</summary>
        private const string ResourcePath = "AlbumSetOrder";

        public const string SourceLocaleCode = "en";

        private static Dictionary<string, List<string>> _orders;

        /// <summary>
        /// The set ids for a language, in the order the album lists them - or English's order when
        /// that language was never baked. Never null; empty only if the asset itself is missing.
        /// </summary>
        public static IReadOnlyList<string> For(string localeCode)
        {
            EnsureLoaded();

            if (!string.IsNullOrEmpty(localeCode) && _orders.TryGetValue(localeCode, out List<string> order))
                return order;

            return _orders.TryGetValue(SourceLocaleCode, out List<string> english)
                ? english
                : new List<string>();
        }

        /// <summary>Drops the cache. For the editor, after a re-bake.</summary>
        public static void Clear() => _orders = null;

        private static void EnsureLoaded()
        {
            if (_orders != null)
                return;

            _orders = new Dictionary<string, List<string>>();

            var asset = Resources.Load<TextAsset>(ResourcePath);

            if (asset == null)
            {
                Debug.LogError(
                    $"{LogPrefix} No '{ResourcePath}' text asset in Resources - the album will " +
                    "fall back to sorting by English name. Run " +
                    "Tools/Localization/13 - Bake Album Set Order.");

                return;
            }

            foreach (string raw in asset.text.Split('\n'))
            {
                string line = raw.Trim();

                if (line.Length == 0 || line[0] == '#')
                    continue;

                int colon = line.IndexOf(':');
                if (colon <= 0)
                    continue;

                string code = line.Substring(0, colon).Trim();
                var ids = new List<string>();

                foreach (string id in line.Substring(colon + 1).Split(','))
                {
                    string trimmed = id.Trim();
                    if (trimmed.Length > 0)
                        ids.Add(trimmed);
                }

                if (ids.Count > 0)
                    _orders[code] = ids;
            }
        }
    }
}
