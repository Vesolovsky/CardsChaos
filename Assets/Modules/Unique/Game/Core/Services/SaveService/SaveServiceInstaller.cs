using Vesolovsky.Core.Services.Save;
using Vesolovsky.Game.Services.Album;
using Vesolovsky.Game.Services.Save;
using Vesolovsky.Game.Services.Stats;
using Zenject;

namespace Vesolovsky.Core.Services
{
    public class SaveServiceInstaller : MonoInstaller
    {
        public override void InstallBindings()
        {
            Container.BindInterfacesAndSelfTo<GameSaveService>().AsSingle();
            Container.BindInterfacesAndSelfTo<SaveCoordinator<GameSave>>().AsSingle();

            // Beside the save it switches: the slot picker in the main menu changes slots, and the
            // A-to-Z warning in either scene reads the other slots, so this has to outlive scenes.
            // Not an async initializable - boot already loaded the last-played slot before anything
            // could ask this for one.
            Container.BindInterfacesAndSelfTo<SaveSlotService>().AsSingle();

            // The portals between levels. The room that starts a trip is gone before it ends, so
            // the trip is carried by something that outlives scenes.
            Container.BindInterfacesAndSelfTo<LevelTravel>().AsSingle();

            // Persistent (ProjectContext) so it catches the quit whatever scene is loaded. Its own
            // GameObject; nothing to wire in the Inspector.
            Container.Bind<ApplicationSaveHandler>()
                .FromNewComponentOnNewGameObject()
                .AsSingle()
                .NonLazy();

            // The album is nothing but a view over the save, so it is bound where the save is
            // rather than with the scene that happens to draw it. Filed cards outlive the
            // gameplay scene.
            Container.BindInterfacesAndSelfTo<LocalCardAlbum>().AsSingle();

            // Same reasoning: a finished game's closing tally is written into the save and read
            // back from the main menu long after the room it happened in is gone.
            Container.BindInterfacesAndSelfTo<LocalEndgameRecord>().AsSingle();
        }
    }
}
