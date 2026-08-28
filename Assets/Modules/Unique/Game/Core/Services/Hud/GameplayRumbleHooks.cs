using System;
using CardsChaos.Cards;
using Vesolovsky.Core.Services.Input;
using Vesolovsky.Game.Views.GameplayHud;
using Zenject;

namespace Vesolovsky.Game.Services.Hud
{
    /// <summary>
    /// The one place that turns things happening in the room into a buzz of the pad.
    ///
    /// Gathered here rather than sprinkled through the systems that raise these events, because
    /// rumble is a presentation decision about the whole game - how often it is allowed to speak,
    /// and what each buzz is worth relative to the others - and that judgement is much easier to
    /// hold when the whole list is on one screen. Systems that already have the rumble to hand and
    /// answer a direct player action (picking a card up, being refused one) buzz for themselves;
    /// what lands here is everything that happens at a distance from the button that caused it.
    /// </summary>
    public class GameplayRumbleHooks : IInitializable, IDisposable
    {
        private readonly IRumble _rumble;
        private readonly IHudHints _hints;

        [Inject]
        public GameplayRumbleHooks(IRumble rumble, [InjectOptional] IHudHints hints = null)
        {
            _rumble = rumble;
            _hints = hints;
        }

        public void Initialize()
        {
            // Static, because a house is a scene object that collapses on its own and has nobody
            // holding it. Unsubscribed below, which matters in the editor: with the domain reload
            // skipped the event outlives the play session.
            CardHouse.Collapsed += OnHouseCollapsed;

            if (_hints != null)
                _hints.Raised += OnHintRaised;
        }

        public void Dispose()
        {
            CardHouse.Collapsed -= OnHouseCollapsed;

            if (_hints != null)
                _hints.Raised -= OnHintRaised;
        }

        private void OnHouseCollapsed(CardHouse house, HouseCollapseCause cause) =>
            _rumble.Play(RumbleId.HouseCollapse);

        /// <summary>
        /// Only the two hints that say something arrived in the room. The rest are advice, and
        /// advice that buzzes is nagging.
        /// </summary>
        private void OnHintRaised(HintId id)
        {
            if (id == HintId.NewLetterArrived || id == HintId.FinalCardArrived)
                _rumble.Play(RumbleId.Arrival);
        }
    }
}
