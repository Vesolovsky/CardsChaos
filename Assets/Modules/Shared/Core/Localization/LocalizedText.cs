using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Localization;
using UnityEngine.Localization.Settings;
using UnityEngine.Localization.Tables;


namespace Vesolovsky.Core.Localization
{
    /// <summary>
    /// Translates a piece of authored English by looking it up in the string table, and hands back
    /// the English unchanged when there is nothing to hand back instead.
    ///
    /// This exists for the text a <c>LocalizeStringEvent</c> cannot reach: a hint's wording, a
    /// letter's body, an upgrade's description, and the dozen "{0}" format strings that components
    /// keep in serialized fields. All of it is authored English sitting in a prefab or an asset,
    /// and all of it is written to a label by code at a moment of the code's choosing - which is
    /// exactly why a component that assigns the label its own text cannot be used.
    ///
    /// The lookup is by the English text itself rather than by a key, so that nothing has to be
    /// re-authored: the prefab keeps the words it always had, and the call site becomes
    /// <c>LocalizedText.Get(labelFormat)</c>. That works because the table's English column is the
    /// same text - it was imported from these very fields - so this is the exact inverse of the
    /// scan that built the table.
    ///
    /// A string that is not in the table comes back as it went in. So a newly authored hint reads
    /// in English in every language until someone imports it, which is the right failure: visible,
    /// harmless, and obviously untranslated.
    /// </summary>
    public static class LocalizedText
    {
        private const string LogPrefix = "[LocalizedText]";

        /// <summary>
        /// English source text to the key holding it. Locale-independent - the English column does
        /// not change when the player switches language - so it is built once and kept.
        /// </summary>
        private static Dictionary<string, string> _englishToKey;

        /// <summary>
        /// Whether the warning below has already been logged. Deliberately not a "give up" flag:
        /// a caller can ask for a translation before localization has finished initializing - a
        /// label that writes its own words from <c>OnEnable</c> at scene load, say - and latching
        /// on that first miss would leave the whole session reading English with no way back. So
        /// every call retries; only the warning is once.
        /// </summary>
        private static bool _warned;

        /// <summary>
        /// The localized form of <paramref name="englishSource"/>, or the English itself when the
        /// table has nothing for it.
        ///
        /// Safe to call before localization has finished initializing and safe to call every frame -
        /// the table lookup is a dictionary hit once the map is built. Still worth hoisting out of
        /// a per-frame path if one ever needs it.
        /// </summary>
        public static string Get(string englishSource)
        {
            if (string.IsNullOrEmpty(englishSource)) return englishSource;
            if (!LocalizationSettings.HasSettings) return englishSource;

            EnsureMap();

            if (_englishToKey == null || !_englishToKey.TryGetValue(englishSource, out string key))
                return englishSource;

            StringTable table = LocalizationSettings.StringDatabase
                ?.GetTable(LocalizationTables.Strings);

            StringTableEntry entry = table?.GetEntry(key);
            string localized = entry?.GetLocalizedString();

            return string.IsNullOrEmpty(localized) ? englishSource : localized;
        }

        /// <summary>
        /// Convenience for the common shape: a format string from a serialized field, filled in
        /// with runtime values. Translating first and formatting second is the order that matters -
        /// the other way round would look up a string with the numbers already in it, which is
        /// never in the table.
        /// </summary>
        public static string Format(string englishFormat, params object[] args) =>
            string.Format(Get(englishFormat), args);

        /// <summary>
        /// Builds the reverse map from the English table, once.
        ///
        /// The English table is asked for by name rather than taken from the selected locale,
        /// because the whole point is to read English while the game is running in Japanese.
        /// </summary>
        private static void EnsureMap()
        {
            if (_englishToKey != null) return;

            Locale english = LocalizationSettings.AvailableLocales?.GetLocale("en");

            if (english == null)
            {
                Warn("No 'en' locale");
                return;
            }

            StringTable table = LocalizationSettings.StringDatabase
                ?.GetTable(LocalizationTables.Strings, english);

            if (table == null)
            {
                Warn("No English string table");
                return;
            }

            var map = new Dictionary<string, string>();

            foreach (StringTableEntry entry in table.Values)
            {
                if (entry == null || string.IsNullOrEmpty(entry.Value)) continue;

                // Two keys holding identical English would be a duplicate row - the import makes one
                // key per distinct string, so this only happens after a hand edit. First wins, and
                // either would translate the same words anyway.
                if (!map.ContainsKey(entry.Value))
                    map[entry.Value] = entry.Key;
            }

            _englishToKey = map;
        }

        /// <summary>
        /// Says once that the table could not be read. Once, because the usual reason is "not yet"
        /// and a caller in a per-open path would otherwise fill the console with the same line.
        /// </summary>
        private static void Warn(string reason)
        {
            if (_warned) return;

            _warned = true;
            Debug.LogWarning(
                $"{LogPrefix} {reason} - authored text is reading English. Harmless if this is " +
                "before localization has initialized; a lasting one means the table is missing.");
        }

        /// <summary>
        /// Drops the cached map. Only needed by the editor, where entering play mode with domain
        /// reload turned off would otherwise carry a map built against an older table.
        /// </summary>
        public static void Clear()
        {
            _englishToKey = null;
            _warned = false;
        }

#if UNITY_EDITOR
        [UnityEngine.RuntimeInitializeOnLoadMethod(
            UnityEngine.RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetOnEnterPlayMode() => Clear();
#endif
    }
}
