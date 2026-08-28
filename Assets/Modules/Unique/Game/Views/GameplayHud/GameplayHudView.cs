using CardsChaos.Cards;
using UnityEngine;
using UnityEngine.InputSystem;
using Vesolovsky.Core.Services.Input;
using Vesolovsky.Core.UISystem;
using Vesolovsky.Game.Views.GameplayHud;

namespace Vesolovsky.Game.Views
{
    /// <summary>
    /// The always-on overlay for the room: how full the hand is, the two screens the player can
    /// open, the pile/fan switch, and a row of skills. It owns none of what those things mean - it
    /// counts the hand the view model hands it, forwards a click, and draws state back.
    ///
    /// Each button is its own little component (see the Hud* behaviours); the view's job is only to
    /// hand each one what it needs and to translate the hand's comings and goings into the counter's
    /// kick, its flinch, and the hints it raises on the shared <see cref="HudHint"/> queue - camera
    /// rotation at the start, the album on the first pickup, the wheel once the hand holds more
    /// than one, and throwing once the hand is full.
    ///
    /// A skill coming off cooldown is not among them: each skill says that on its own button, in
    /// the label that slides out from behind it. See <see cref="HudSkillButton"/>.
    /// </summary>
    public class GameplayHudView : View<IGameplayHudViewModel>
    {
        // How long the reveal button has to be held before the labels come out. Long enough that a
        // tap - which switches the hand between its pile and its fan - never flashes them, short
        // enough that a deliberate hold still feels immediate.
        private const float LabelRevealDelay = 0.2f;

        [Header("Hand counter")]
        [SerializeField] private HudHandCounter handCounter;

        [Header("Screen buttons")]
        [SerializeField] private HudPanelButton albumButton;
        [SerializeField] private HudPanelButton upgradesButton;

        [Header("Hand switch")]
        [SerializeField] private HudHandSwitchButton handSwitchButton;

        [Header("Hints")]
        [SerializeField] private HudHint hint;

        [Header("Skills")]
        [SerializeField] private HudSkillButton[] skillButtons;

        private int _shownCount = -1;
        private int _shownMax = -1;
        private bool _wired;

        protected override void InitialViewSetup(IViewInitData viewInitData)
        {
            base.InitialViewSetup(viewInitData);

            if (albumButton != null)
                albumButton.Initialize(
                    ViewModel.ToggleAlbum, ViewModel.GetActionKeyDisplay(GameInputActions.ToggleAlbum));

            if (upgradesButton != null)
                upgradesButton.Initialize(
                    ViewModel.ToggleUpgrades, ViewModel.GetActionKeyDisplay(GameInputActions.ToggleUpgrades));

            if (handSwitchButton != null)
                handSwitchButton.Initialize(
                    ViewModel.Hand, ViewModel.ToggleHandLayout,
                    ViewModel.GetActionKeyDisplay(GameInputActions.ToggleHand));

            if (hint != null)
            {
                hint.Initialize(ViewModel.GetActionKeyDisplay);

                // Honour the "Show hints" setting before anything is raised, so a player who has it
                // off never sees even the first nudge.
                hint.SetEnabled(ViewModel.HintsEnabled);

                // First nudge of the session: how to turn the camera. Its own start delay (authored
                // on the hint) lets the scene settle before it drops in, so this only queues it.
                hint.Show(HintId.RotateCamera);
            }

            if (skillButtons != null)
            {
                foreach (HudSkillButton skill in skillButtons)
                {
                    if (skill != null)
                        skill.Initialize(ViewModel);
                }
            }

            RefreshCounts(punch: false);

            CardHand hand = ViewModel.Hand;
            if (hand != null)
            {
                hand.Changed += OnHandChanged;
                hand.PickUpRejected += OnPickUpRejected;
            }

            ViewModel.SkillsChanged += OnSkillsChanged;
            ViewModel.BindingsChanged += RefreshBindings;
            ViewModel.HintsEnabledChanged += OnHintsEnabledChanged;
            ViewModel.HintRaised += OnHintRaised;

            _wired = true;
        }

        // A scene service (e.g. a letter arriving) asked for a hint; put it on the shared queue.
        private void OnHintRaised(HintId id) => hint?.Show(id);

        private void OnHintsEnabledChanged() => hint?.SetEnabled(ViewModel.HintsEnabled);

        private InputAction _revealAction;
        private float _revealHeldFor;
        private bool _labelsRevealed;

        [Zenject.Inject]
        private void InjectHudInput([Zenject.InjectOptional] IInputActions input)
        {
            _revealAction = input?.Find(GameInputActions.RevealHudLabels);

            // On a pad the HUD is read, not operated - every skill on it has its own button on the
            // controller. Its buttons are still ordinary interactable buttons though, so without
            // this the focus keeper would find one behind an open panel and light it up. Added from
            // code so the prefab does not have to carry a component about a device.
            if (gameObject.GetComponent<GamepadFocusIgnore>() == null)
                gameObject.AddComponent<GamepadFocusIgnore>();
        }

        private void Update()
        {
            if (!_wired)
                return;

            // The max is the only count with no event behind it - the Extra Card Slot upgrade just
            // sets it - so it is polled. It moves seldom, and the check is a single int compare.
            if (ViewModel.Hand != null && ViewModel.Hand.SlotCount != _shownMax)
                RefreshCounts(punch: false);

            TickLabelReveal();
        }

        /// <summary>
        /// A pad has no cursor to rest on one button at a time, so instead it holds one button and
        /// every label in the HUD comes out together.
        ///
        /// The hold has to outlast <see cref="LabelRevealDelay"/> before anything appears, because
        /// the same physical button also switches the hand between its pile and its fan on a quick
        /// tap - without the wait, every one of those taps would flash the whole HUD. The delay is
        /// shorter than the labels' own slide, so a real hold still reads as instant.
        /// </summary>
        private void TickLabelReveal()
        {
            bool held = ActiveInputScheme.IsGamepad
                        && _revealAction != null
                        && _revealAction.IsPressed();

            if (held)
                _revealHeldFor += Time.unscaledDeltaTime;
            else
                _revealHeldFor = 0f;

            bool revealed = held && _revealHeldFor >= LabelRevealDelay;
            if (revealed == _labelsRevealed)
                return;

            _labelsRevealed = revealed;

            albumButton?.SetLabelRevealed(revealed);
            upgradesButton?.SetLabelRevealed(revealed);
            handSwitchButton?.SetLabelRevealed(revealed);

            if (skillButtons == null)
                return;

            foreach (HudSkillButton skill in skillButtons)
                skill?.SetLabelRevealed(revealed);
        }

        private void OnHandChanged()
        {
            CardHand hand = ViewModel.Hand;
            if (hand == null)
                return;

            int count = hand.Cards.Count;

            // Order-only changes - the wheel, a sort - leave the count where it was and should not
            // kick the readout. A real gain or loss does.
            bool countMoved = count != _shownCount;
            bool gained = count > _shownCount;

            RefreshCounts(punch: countMoved);

            // The very first card off the floor earns the album hint: a card in hand is the first
            // moment the album is worth opening, and filing it is the whole game. The presenter
            // only shows a one-time hint once, so raising it on every gain is harmless.
            if (gained)
                hint?.Show(HintId.OpenAlbum);

            // Throwing is taught when it first solves something - the hand filled to its last slot
            // and no room for the next card - rather than on the first pickup, where it was an
            // instruction with no problem behind it and crowded out the one lesson that mattered.
            // Measured against the hand's own capacity rather than a fixed five, so a player who
            // has bought a slot is taught when their hand is full rather than one card early.
            if (gained && hand.SlotCount > 0 && count >= hand.SlotCount)
                hint?.Show(HintId.ThrowCard);

            // The first time there is more than one card to choose between, teach the wheel. Same
            // deal - the presenter shows it once, so raising it whenever the hand is deep is fine.
            if (count > 1)
                hint?.Show(HintId.CycleCards);
        }

        private void OnPickUpRejected() => handCounter?.PlayShake();

        private void OnSkillsChanged()
        {
            if (skillButtons == null)
                return;

            foreach (HudSkillButton skill in skillButtons)
            {
                if (skill != null)
                    skill.RefreshOwned();
            }
        }

        private void RefreshBindings()
        {
            albumButton?.SetKeyDisplay(
                ViewModel.GetActionKeyDisplay(GameInputActions.ToggleAlbum));
            upgradesButton?.SetKeyDisplay(
                ViewModel.GetActionKeyDisplay(GameInputActions.ToggleUpgrades));
            handSwitchButton?.SetKeyDisplay(
                ViewModel.GetActionKeyDisplay(GameInputActions.ToggleHand));

            if (skillButtons == null)
                return;

            foreach (HudSkillButton skill in skillButtons)
                skill?.RefreshBinding();
        }

        private void RefreshCounts(bool punch)
        {
            CardHand hand = ViewModel.Hand;
            if (hand == null || handCounter == null)
                return;

            _shownCount = hand.Cards.Count;
            _shownMax = hand.SlotCount;

            handCounter.SetCounts(_shownCount, _shownMax);

            if (punch)
                handCounter.PlayPunch();
        }

        protected override void OnDestroy()
        {
            if (_wired && ViewModel != null && ViewModel.Hand != null)
            {
                ViewModel.Hand.Changed -= OnHandChanged;
                ViewModel.Hand.PickUpRejected -= OnPickUpRejected;
            }

            if (ViewModel != null)
            {
                ViewModel.SkillsChanged -= OnSkillsChanged;
                ViewModel.BindingsChanged -= RefreshBindings;
                ViewModel.HintsEnabledChanged -= OnHintsEnabledChanged;
                ViewModel.HintRaised -= OnHintRaised;
            }

            base.OnDestroy();
        }
    }
}
