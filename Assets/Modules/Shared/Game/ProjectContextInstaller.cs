using UnityEngine;
using Vesolovsky.Core.Analytics;
using Vesolovsky.Core.Services.Input;
using Vesolovsky.Core.Services.Settings;
using Zenject;

namespace Vesolovsky.Game
{
    public class ProjectContextInstaller : MonoInstaller
    {
        [SerializeField] private SceneTransition sceneTransition;

        public override void InstallBindings()
        {
            Container.BindInterfacesAndSelfTo<GameSettingsService>()
                .AsSingle()
                .NonLazy();

            Container.BindInterfacesAndSelfTo<SceneTransition>()
                .FromInstance(sceneTransition)
                .AsSingle();

            // Both belong to the whole game rather than to any one scene: the scheme has to survive
            // the menu-to-room load with the player still holding the same thing, and the module
            // binder has to be there to catch each scene as it comes up. NonLazy because nothing
            // asks for either of them - they watch, they are not consulted.
            Container.BindInterfacesTo<InputSchemeDriver>().AsSingle().NonLazy();
            Container.BindInterfacesTo<UiInputModuleBinder>().AsSingle().NonLazy();
            Container.BindInterfacesTo<UiSelectionGuard>().AsSingle().NonLazy();

            // Project-wide so a buzz survives the load between the menu and the room, and so the
            // motors are always stopped by the same object that started them.
            Container.BindInterfacesTo<Rumble>().AsSingle().NonLazy();

            SignalBusInstaller.Install(Container);
            //Container.BindInterfacesAndSelfTo<UnityAnalyticsService>().AsSingle();
        }
    }
}
