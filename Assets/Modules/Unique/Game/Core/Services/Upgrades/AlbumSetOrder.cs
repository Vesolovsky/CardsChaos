using System;
using System.Collections.Generic;
using CardsChaos.Cards;
using UnityEngine;
using UnityEngine.Localization.Settings;
using Vesolovsky.Core.Services.Settings;
using Zenject;

namespace Vesolovsky.Game.Services.Upgrades
{
    /// <summary>
    /// The <see cref="IAlbumSetOrder"/>: the album lists its sets A to Z, in the language the
    /// player is reading them in.
    ///
    /// It used to sort on <c>SetName</c> with the machine's own culture, which was wrong twice
    /// over - it ordered translated names by English rules, and it ordered them by *the operating
    /// system's* language rather than the game's. Both are gone: the order comes from
    /// <see cref="AlbumSetOrderTable"/>, baked per language, and the only decisions left here are
    /// which language to ask for and when the answer has changed.
    ///
    /// A set the bake has not seen - one added since - goes to the end rather than disappearing,
    /// and is reported once so it is fixed rather than lived with.
    /// </summary>
    public class AlbumSetOrder : IAlbumSetOrder, IInitializable, IDisposable
    {
        private readonly ICardCatalog _catalog;
        private readonly IGameSettingsService _gameSettings;

        // Sets already reported as missing from the bake, keyed "locale:setId", so the warning is
        // said once rather than on every rebuild of the order.
        private static readonly HashSet<string> ReportedUnbaked = new HashSet<string>();

        private List<CardSetDefinition> _current;

        // The language the cached order was built in, so a settings-applied that changed something
        // else does not throw the album's list away for nothing. Only Reconsider moves the cache on
        // to a new language - reading it must not (see GetOrderedSets). The translate setting needs
        // no key of its own: CurrentLocale already folds it in, and it is all Build depends on.
        private string _cachedLocale;

        // The key of the cached order (see CurrentOrderKey). Set beside _current, from the same
        // reading of the language and the setting, so the key and the list it names can never come
        // from two different moments.
        private string _currentKey;

        // The catalog's set list the cached order was built from. The game's catalog never changes
        // under it, but the main menu's follows the loaded game's level (LoadedLevelCardCatalog),
        // and an order of one level's sets must not be handed out for another level's album.
        private IReadOnlyList<CardSetDefinition> _builtFrom;

        [Inject]
        public AlbumSetOrder(ICardCatalog catalog, [InjectOptional] IGameSettingsService gameSettings)
        {
            _catalog = catalog;
            _gameSettings = gameSettings;
        }

        public event Action Changed;

        public void Initialize()
        {
            LocalizationSettings.SelectedLocaleChanged += OnLocaleChanged;

            if (_gameSettings != null)
                _gameSettings.Applied += OnSettingsApplied;
        }

        public void Dispose()
        {
            LocalizationSettings.SelectedLocaleChanged -= OnLocaleChanged;

            if (_gameSettings != null)
                _gameSettings.Applied -= OnSettingsApplied;
        }

        /// <summary>
        /// The order as it was last announced: built on the first ask, then kept until
        /// <see cref="Reconsider"/> drops it. Deliberately not rebuilt here when the language or the
        /// setting has moved.
        ///
        /// It used to be, and that swallowed the Changed the album rebuilds on. The album view hears
        /// the same locale-changed and settings-applied events this service does, and its handlers
        /// read the order (the set name under the hand pile is looked up through it). Nothing
        /// guarantees which handler runs first, and when the view's did, that read quietly rebuilt
        /// the cache for the new language, Reconsider found nothing to announce, and the set buttons
        /// renamed themselves in the new language while standing in the old order - whenever a card
        /// was in hand. The A-to-Z watch missed the reorder the same way.
        /// </summary>
        public IReadOnlyList<CardSetDefinition> GetOrderedSets()
        {
            if (_current != null && ReferenceEquals(_builtFrom, _catalog.Sets))
                return _current;

            _builtFrom = _catalog.Sets;
            _cachedLocale = CurrentLocale;

            bool translateNames = TranslateNames;
            _currentKey = OrderKey(_cachedLocale, translateNames);
            _current = Build(_cachedLocale, translateNames);

            return _current;
        }

        public IReadOnlyList<CardSetDefinition> PreviewOrderedSets(
            string localeCode, bool translateNames) => Build(localeCode, translateNames);

        /// <summary>
        /// The key of the order <see cref="GetOrderedSets"/> hands out - settling that order first
        /// if nobody has asked for it yet, so the two always describe the same list.
        /// </summary>
        public string CurrentOrderKey
        {
            get
            {
                GetOrderedSets();
                return _currentKey;
            }
        }

        public string PreviewOrderKey(string localeCode, bool translateNames) =>
            OrderKey(localeCode, translateNames);

        /// <summary>
        /// The language whose baked order <see cref="Build"/> reads - and so the order's key. One
        /// place for it, so the key a run is stamped with can never name a different list from
        /// the one it was judged against.
        /// </summary>
        private static string OrderKey(string localeCode, bool translateNames) =>
            translateNames && !string.IsNullOrEmpty(localeCode)
                ? localeCode
                : AlbumSetOrderTable.SourceLocaleCode;

        /// <summary>
        /// The language the order is taken in. English while the names are shown in English -
        /// there is no sense ordering English words by Japanese rules.
        /// </summary>
        private string CurrentLocale =>
            TranslateNames
                ? LocalizationSettings.SelectedLocale?.Identifier.Code ?? AlbumSetOrderTable.SourceLocaleCode
                : AlbumSetOrderTable.SourceLocaleCode;

        private bool TranslateNames =>
            _gameSettings?.Current != null && _gameSettings.Current.TranslateCardSetNames;

        private List<CardSetDefinition> Build(string localeCode, bool translateNames)
        {
            string code = OrderKey(localeCode, translateNames);

            IReadOnlyList<string> baked = AlbumSetOrderTable.For(code);

            var bySetId = new Dictionary<string, CardSetDefinition>();
            foreach (CardSetDefinition set in _catalog.Sets)
            {
                if (set != null && !string.IsNullOrEmpty(set.SetId))
                    bySetId[set.SetId] = set;
            }

            var ordered = new List<CardSetDefinition>(bySetId.Count);

            foreach (string setId in baked)
            {
                if (bySetId.TryGetValue(setId, out CardSetDefinition set))
                {
                    ordered.Add(set);
                    bySetId.Remove(setId);
                }
            }

            // Whatever the bake did not name. Sorted by set id purely so the tail is stable rather
            // than in catalog order, which is an authoring accident.
            if (bySetId.Count > 0)
            {
                var leftovers = new List<CardSetDefinition>(bySetId.Values);
                leftovers.Sort((a, b) => string.CompareOrdinal(a.SetId, b.SetId));
                ordered.AddRange(leftovers);

                ReportUnbaked(leftovers, code);
            }

            return ordered;
        }

        /// <summary>
        /// Says which sets the bake has never seen, once per set and language, so a newly added
        /// set is noticed in the Console rather than quietly sitting at the end of the album.
        /// </summary>
        private static void ReportUnbaked(List<CardSetDefinition> leftovers, string code)
        {
            var fresh = new List<string>();

            foreach (CardSetDefinition set in leftovers)
            {
                if (ReportedUnbaked.Add(code + ":" + set.SetId))
                    fresh.Add(set.SetId);
            }

            if (fresh.Count == 0)
                return;

            Debug.LogWarning(
                $"[AlbumSetOrder] {fresh.Count} set(s) missing from the baked album order for " +
                $"'{code}', listed at the end instead of A to Z: {string.Join(", ", fresh)}. Add " +
                "their Japanese reading to Docs/AlbumSetSortKeys.csv and their translations to " +
                "Docs/LocalizationTranslations.csv, then run Tools/Localization/13 - Bake Album " +
                "Set Order.");
        }

        private void OnLocaleChanged(UnityEngine.Localization.Locale locale) => Reconsider();

        private void OnSettingsApplied(GameSettingsData settings) => Reconsider();

        /// <summary>
        /// Re-reads which order applies and tells everyone only if it actually moved. The album
        /// rebuilds its whole set list on this, and the A-to-Z watch re-reads the run against it,
        /// so a spurious raise is not free.
        /// </summary>
        private void Reconsider()
        {
            if (_current != null && _cachedLocale == CurrentLocale)
                return;

            _current = null;
            Changed?.Invoke();
        }
    }
}
