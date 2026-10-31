using UnityEngine;
using UnityEngine.InputSystem;
using Vesolovsky.Core.Services.Input;
using Zenject;

namespace CardsChaos.Cards
{
    public class CardsInstaller : MonoInstaller
    {
        [SerializeField] private CardCatalog catalog;
        [SerializeField] private CardHand hand;
        [SerializeField] private CardInspectSettings inspectSettings = new CardInspectSettings();

        [Tooltip("Optional. Left empty the close-up simply uses whatever light the room offers.")]
        [SerializeField] private CardInspectLight inspectLight;

        [Tooltip("How much of their authored gloss cards lying in the room give up. At 0.55 a card " +
                 "mirrors the sun where the angles line up, and because every card on the floor " +
                 "lies flat they all reach that angle in the same band of the screen at once - a " +
                 "stripe of blank white cards that slides across as the player turns. 0 leaves " +
                 "the materials exactly as authored, 1 makes them matte. Cards in the player's " +
                 "hands are lit by the close-up rig and ignore this.")]
        [SerializeField, Range(0f, 1f)] private float roomGlossReduction = 0.5f;

        [Tooltip("What a card shows before the player has picked it up, in a game being played " +
                 "as the hidden-card challenge, and the effect that burns that cover away when " +
                 "they do. Ignored entirely by every other game - a card is only ever hidden " +
                 "when that save says so.")]
        [SerializeField] private CardHiddenLook hiddenLook = new CardHiddenLook();

        [Tooltip("The game's one input schema - every rebindable key lives here. Read by the card " +
                 "table, the album, the upgrades screen, the skills and the HUD.")]
        [SerializeField] private InputActionAsset inputActions;

        private static readonly int GlossReductionId = Shader.PropertyToID("_CardGlossReduction");

        // Also from OnValidate, so the slider can be dragged while the game runs - and in edit
        // mode, so the scene view shows the same floor the player will see. Nothing sets it before
        // then, and an unset global reads as zero, which is the materials as authored.
        private void OnValidate() => ApplyRoomGloss();

        private void ApplyRoomGloss() => Shader.SetGlobalFloat(GlossReductionId, roomGlossReduction);

        public override void InstallBindings()
        {
            ApplyRoomGloss();

            // Taken by every card in the room, optionally - a card that misses injection simply
            // can never be hidden, which is the same answer every card gives in a game that is not
            // playing the challenge.
            if (hiddenLook != null)
                Container.BindInstance(hiddenLook).AsSingle();

            // Kept enabled for the whole scene and disposed with it. NonLazy so the enable happens
            // at startup rather than waiting for the first thing to read a key.
            if (inputActions != null)
                Container.BindInstance(inputActions);
            else
                Debug.LogError($"[{nameof(CardsInstaller)}] No {nameof(InputActionAsset)} assigned; " +
                               "gameplay keys will not fire.", this);

            Container.BindInterfacesTo<InputActions>().AsSingle().NonLazy();

            Container.Bind<ICardCatalog>().FromInstance(catalog).AsSingle();
            Container.Bind<CardHand>().FromInstance(hand).AsSingle();
            Container.BindInstance(inspectSettings).AsSingle();
            Container.Bind<ICardFactory>().To<CardFactory>().AsSingle();
            Container.BindInterfacesTo<CardOutlinePresenter>().AsSingle().NonLazy();

            // Bound only when it is actually there, so the inspector's optional dependency stays
            // unresolved rather than resolving to a null it would have to guard against anyway.
            if (inspectLight != null)
            {
                // Handed the layer here rather than serialised on the lamps, so the close-up's
                // rendering layer is written down once - on the settings above - and the lamps
                // cannot be left behind on a card that has stepped off the room's lights.
                inspectLight.FollowRenderingLayer(inspectSettings.RenderingLayer);
                Container.Bind<ICardInspectLight>().FromInstance(inspectLight).AsSingle();
            }

            // Keeps a menu selection alive on a pad and scrolls long panels. Bound per scene rather
            // than on the project context because it needs this scene's input asset; it stands
            // down by itself while the player is out in the room. NonLazy - nothing resolves it.
            Container.BindInterfacesTo<GamepadUiNavigator>().AsSingle().NonLazy();

            Container.BindInterfacesTo<CardInputController>().AsSingle();
            Container.BindInterfacesTo<CardInspector>().AsSingle();

            // The table has to see the inspector's state before the inspector can clear it,
            // otherwise the click that leaves the close-up also grabs a card.
            Container.BindExecutionOrder<CardInputController>(-10);
        }
    }
}
