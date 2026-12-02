using UnityEngine;
using Zenject;

namespace Vesolovsky.Game.Letters
{
    /// <summary>
    /// Wires the readable-letters feature into the gameplay scene: the cursor driver that outlines
    /// and opens a letter, the read mode it opens into, and the collection that remembers which
    /// letters have been read.
    ///
    /// Add this component to the gameplay SceneContext (or list it under that context's Mono
    /// Installers), the same place the card and upgrade installers sit. It needs the save bindings
    /// (ISaveService&lt;GameSave&gt;, ISaveCoordinator), the input asset and the scene views service,
    /// all already provided to the scene container.
    /// </summary>
    public class LettersInstaller : MonoInstaller
    {
        [Tooltip("The letters' shared look, in one place: hover outline colour and width, plus the " +
                 "roster of authors (each with the name that signs their notes and their handwriting " +
                 "font).")]
        [SerializeField] private LetterSettings settings = new LetterSettings();

        public override void InstallBindings()
        {
            Container.BindInstance(settings).AsSingle();

            // NonLazy so its load-time pass runs and hides the letters a past session already read,
            // even though nothing resolves it directly.
            Container.BindInterfacesAndSelfTo<LetterCollection>().AsSingle().NonLazy();

            // NonLazy so it starts watching for milestones and restores the arrival queue on load
            // without anything resolving it.
            Container.BindInterfacesTo<LetterAppearanceService>().AsSingle().NonLazy();

            // Groups of letters that arrive as time passes in the story (LetterChapter parents in
            // the scene). NonLazy for the same reason; a scene with no chapters leaves it idle.
            Container.BindInterfacesTo<LetterChapters>().AsSingle().NonLazy();

            Container.BindInterfacesTo<LetterInspector>().AsSingle();
            Container.BindInterfacesTo<LetterInteractionController>().AsSingle();

            // Ahead of anything that hands the room back mid-frame. The skill wheel's pick releases
            // the room and the wheel ticks at the default order, so a controller reading Interact
            // after it would see the room free with that same press still reported - and open the
            // letter under the crosshair instead, marking it read and swallowing the pick. The card
            // controller sits at this order for the same reason.
            Container.BindExecutionOrder<LetterInteractionController>(-10);

            // NonLazy because it reads the key that opens the shelf. Nothing else has to resolve it
            // for that key to work - and the HUD, which does ask it for the count, only exists while
            // the HUD is loaded.
            Container.BindInterfacesTo<LetterArchive>().AsSingle().NonLazy();
        }
    }
}
