using CardsChaos.Cards;
using UnityEngine;
using UnityEngine.InputSystem;
using Vesolovsky.Core.Services.Input;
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
        // No catalog fields: the catalogs are deliberately not referenced from this scene. A scene
        // loads everything it references before its first frame, and a catalog references every
        // card of its level - with both on the menu that was well over a minute of loading before
        // the menu appeared. LoadedLevelCardCatalog reaches them through Resources links instead.

        [Tooltip("The game's input schema. Only needed so Settings can rebind keys from the menu; " +
                 "left empty the Settings screen simply offers nothing to rebind.")]
        [SerializeField] private InputActionAsset inputActions;

        public override void InstallBindings()
        {
            // The loaded game's level, read on every ask rather than once here: the save may
            // not have finished loading when the menu is built (it then reads as level 1), and
            // a slot switched in the menu can be on another level. Its cards are loaded only
            // once something asks for them (see the class for why not before).
            Container.BindInterfacesTo<LoadedLevelCardCatalog>().AsSingle();

            // The album's set order, so the menu's album lists its sets in the same order the
            // game's does. Without it the view model falls back to catalog order, and the one
            // collection reads one way from the menu and another from the room.
            Container.BindInterfacesTo<AlbumSetOrder>().AsSingle().NonLazy();

            // And what the list shows, so the menu's display case of a Discovery game holds
            // only the sets that game has found, in the order its player arranged them - and
            // can be rearranged from here too. A Classic game reads the order above unchanged.
            Container.BindInterfacesTo<AlbumSetList>().AsSingle().NonLazy();

            // And the A-to-Z run, read off the saves. The language dropdown on the menu's own
            // settings screen can cost the player a run just as surely as the one in the pause
            // menu - the loaded game's, and with save slots any other Classic game's too: it
            // has to warn first, and give the run up if they go ahead. NonLazy because the
            // giving-up half listens for the order changing rather than waiting to be asked.
            Container.BindInterfacesTo<SavedAlphabeticalRunGuard>().AsSingle().NonLazy();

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
