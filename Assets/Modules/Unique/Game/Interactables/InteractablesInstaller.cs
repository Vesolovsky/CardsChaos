using UnityEngine;
using Zenject;

namespace Vesolovsky.Game.Interactables
{
    /// <summary>
    /// Wires the clickable room props (<see cref="InteractableProp"/>) into a gameplay scene: the
    /// cursor driver that outlines and plays them, and their shared look.
    ///
    /// Add this component to the gameplay SceneContext's Mono Installers, next to the
    /// LettersInstaller. It needs the camera service, the world-interaction lock and the input
    /// asset, all already in the scene container.
    /// </summary>
    public class InteractablesInstaller : MonoInstaller
    {
        [SerializeField] private PropInteractionSettings settings = new PropInteractionSettings();

        public override void InstallBindings()
        {
            Container.BindInstance(settings).AsSingle();
            Container.BindInterfacesTo<PropInteractionController>().AsSingle();

            // Ahead of anything that hands the room back mid-frame, like the letters and the cards -
            // see LettersInstaller for the skill-wheel race this avoids.
            Container.BindExecutionOrder<PropInteractionController>(-10);
        }
    }
}
