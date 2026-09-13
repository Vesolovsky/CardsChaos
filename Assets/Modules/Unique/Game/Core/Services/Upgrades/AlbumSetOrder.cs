using System;
using System.Collections.Generic;
using CardsChaos.Cards;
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

        private List<CardSetDefinition> _current;

        // What the cached order was built for, so a settings-applied that changed something else
        // does not throw the album's list away for nothing.
        private string _cachedLocale;
        private bool _cachedTranslate;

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

        public IReadOnlyList<CardSetDefinition> GetOrderedSets()
        {
            string locale = CurrentLocale;
            bool translate = TranslateNames;

            if (_current != null && _cachedLocale == locale && _cachedTranslate == translate)
                return _current;

            _current = Build(locale, translate);
            _cachedLocale = locale;
            _cachedTranslate = translate;

            return _current;
        }

        public IReadOnlyList<CardSetDefinition> PreviewOrderedSets(
            string localeCode, bool translateNames) => Build(localeCode, translateNames);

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
            string code = translateNames && !string.IsNullOrEmpty(localeCode)
                ? localeCode
                : AlbumSetOrderTable.SourceLocaleCode;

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
            }

            return ordered;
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
            if (_current != null && _cachedLocale == CurrentLocale && _cachedTranslate == TranslateNames)
                return;

            _current = null;
            Changed?.Invoke();
        }
    }
}
