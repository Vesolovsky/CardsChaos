using CardsChaos.Cards;
using UnityEngine;
using UnityEngine.InputSystem;
using Vesolovsky.Core.Services.Input;
using Vesolovsky.Core.Services.Save;
using Vesolovsky.Game.Services.Achievements;
using Vesolovsky.Game.Services.Save;
using Vesolovsky.Game.Services.Stats;
using Vesolovsky.Game.Services.Upgrades;
using Zenject;

namespace Vesolovsky.Game.MainMenu
{
    /// <summary>
    /// The few pieces of the game the main menu needs on its own.
    ///
    /// Most of what the menu reads - the save, the album, audio, settings, the scene transition -
    /// already lives on the project context and is simply there. What is missing here is the
    /// handful of things the gameplay scene binds for itself, and that two of the menu's screens
    /// turn out to need:
    ///
    /// <list type="bullet">
    /// <item>The <b>card catalog</b>, because the album has to know what the sets are and what
    /// each card looks like before it can show a single one.</item>
    /// <item>The <b>input asset</b>, so the Settings screen can rebind keys from the menu rather
    /// than only from inside a game.</item>
    /// <item>A <b>saved-stats reader</b>, so the finished album's closing spread can put up the
    /// player's tally without the room's tracker being here to count it.</item>
    /// </list>
    ///
    /// Deliberately not bound: the hand, the card factory and the world lock. The album asks for
    /// all three optionally and reads their absence as "this is a display case", which is exactly
    /// what the menu's album is.
    /// </summary>
    public class MainMenuSceneInstaller : MonoInstaller
    {
        [Tooltip("The same catalog asset the gameplay scene uses. Without it the album opens empty.")]
        [SerializeField] private CardCatalog catalog;

        [Tooltip("The cards of each later level, by level: element 0 is level 2. A game that has " +
                 "gone through a portal shows that level's album from the menu.")]
        [SerializeField] private CardCatalog[] laterLevelCatalogs = new CardCatalog[0];

        [Tooltip("The game's input schema. Only needed so Settings can rebind keys from the menu; " +
                 "left empty the Settings screen simply offers nothing to rebind.")]
        [SerializeField] private InputActionAsset inputActions;

        /// <summary>
        /// The catalog of the level the loaded game is on. The menu is built after boot has loaded
        /// the save, so the level is known here; a slot switched in the menu goes straight into
        /// its room, which binds its own catalog.
        /// </summary>
        private CardCatalog CatalogForLoadedLevel()
        {
            var save = Container.Resolve<ISaveService<GameSave>>().CurrentSave;
            int index = GameLevels.Of(save) - GameLevels.Second;

            if (index >= 0 && index < laterLevelCatalogs.Length && laterLevelCatalogs[index] != null)
                return laterLevelCatalogs[index];

            return catalog;
        }

        public override void InstallBindings()
        {
            if (catalog != null)
            {
                // Worked out before the bind starts: it resolves the save service, and a resolve
                // in the middle of a binding statement finalizes that binding while it still has
                // no scope, which Zenject rejects - the whole menu context then fails to build.
                CardCatalog levelCatalog = CatalogForLoadedLevel();
                Container.Bind<ICardCatalog>().FromInstance(levelCatalog).AsSingle();

                // The album's set order, so the menu's album lists its sets in the same order the
                // game's does. Without it the view model falls back to catalog order, and the one
                // collection reads one way from the menu and another from the room. Inside this
                // guard because the order is over the catalog - there is nothing to order without.
                Container.BindInterfacesTo<AlbumSetOrder>().AsSingle().NonLazy();

                // And what the list shows, so the menu's display case of a Discovery game holds
                // only the sets that game has found, in the order its player arranged them - and
                // can be rearranged from here too. A Classic game reads the order above unchanged.
                // Inside the same guard for the same reason: it is a list of catalog sets.
                Container.BindInterfacesTo<AlbumSetList>().AsSingle().NonLazy();

                // And the A-to-Z run, read off the saves. The language dropdown on the menu's own
                // settings screen can cost the player a run just as surely as the one in the pause
                // menu - the loaded game's, and with save slots any other Classic game's too: it
                // has to warn first, and give the run up if they go ahead. NonLazy because the
                // giving-up half listens for the order changing rather than waiting to be asked.
                Container.BindInterfacesTo<SavedAlphabeticalRunGuard>().AsSingle().NonLazy();
            }
            else
            {
                Debug.LogError($"[{nameof(MainMenuSceneInstaller)}] No {nameof(CardCatalog)} " +
                               "assigned; the album opened from the menu will have no sets.", this);
            }

            if (inputActions != null)
            {
                Container.BindInstance(inputActions);
                Container.BindInterfacesTo<InputActions>().AsSingle().NonLazy();

                // The menu is all UI, so a pad needs something selected the whole time it is up.
                Container.BindInterfacesTo<GamepadUiNavigator>().AsSingle().NonLazy();
            }

            // Read-only by construction: nothing in this scene counts anything, it only reports
            // what the last session left behind.
            Container.BindInterfacesTo<SavedPlayerStats>().AsSingle();
        }
    }
}
