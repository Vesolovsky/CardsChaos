using System.Collections.Generic;
using CardsChaos.Cards;
using Vesolovsky.Core.Services.Save;
using Vesolovsky.Game.Services.Save;

namespace Vesolovsky.Game.MainMenu
{
    /// <summary>
    /// The menu's card catalog: the cards of whichever level the loaded game is on, read at the
    /// moment they are asked for.
    ///
    /// The menu cannot pick one catalog when it is built. The save loads asynchronously, so at
    /// install time it may not be there yet - and a game that is not there reads as level 1, which
    /// left a level 2 game's album showing level 1's sets while the stats beside it were level 2's.
    /// A slot switched in the menu can change the level too. So every read goes to the catalog of
    /// the level <see cref="GameLevels.Of"/> gives for the current save.
    /// </summary>
    public class LoadedLevelCardCatalog : ICardCatalog
    {
        private readonly ISaveService<GameSave> _saveService;
        private readonly CardCatalog _firstLevel;
        private readonly CardCatalog[] _laterLevels;

        public LoadedLevelCardCatalog(
            ISaveService<GameSave> saveService, CardCatalog firstLevel, CardCatalog[] laterLevels)
        {
            _saveService = saveService;
            _firstLevel = firstLevel;
            _laterLevels = laterLevels ?? new CardCatalog[0];
        }

        /// <summary>The catalog of the level the loaded game is on; level 1's when unknown.</summary>
        public CardCatalog Current
        {
            get
            {
                int index = GameLevels.Of(_saveService?.CurrentSave) - GameLevels.Second;

                if (index >= 0 && index < _laterLevels.Length && _laterLevels[index] != null)
                    return _laterLevels[index];

                return _firstLevel;
            }
        }

        public IReadOnlyList<Card> Cards => Current.Cards;

        public IReadOnlyList<CardSetDefinition> Sets => Current.Sets;

        public Card GetRandom() => Current.GetRandom();

        public CardSetDefinition FindSet(string setId) => Current.FindSet(setId);
    }
}
