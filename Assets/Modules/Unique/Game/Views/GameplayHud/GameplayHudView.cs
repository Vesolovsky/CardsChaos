using CardsChaos.Cards;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Localization;
using UnityEngine.Localization.Settings;
using UnityEngine.SceneManagement;
using Vesolovsky.Core.Services.Input;
using Vesolovsky.Core.UISystem;
using Vesolovsky.Game.Services.Save;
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
    /// than one, and throwing the first time a full hand refuses a card.
    ///
    /// A skill coming off cooldown is not among them: each skill says that on its own button, in
    /// the label that slides out from behind it. See <see cref="HudSkillButton"/>.
    /// </summary>
    public class GameplayHudView : View<IGameplayHudViewModel>
    {
        // How long the pad's reveal button has to be held before the labels come out. Long enough
        // that a tap - which switches the hand between its pile and its fan - never flashes them,
        // short enough that a deliberate hold still feels immediate. The keyboard's Info key shares
        // nothing and so waits for nothing.
        private const float LabelRevealDelay = 0.2f;

        [Header("Hand counter")]
        [SerializeField] private HudHandCounter handCounter;

        [Header("Letters counter")]
        [SerializeField] private HudLetterCounter letterCounter;

        [Header("Screen buttons")]
        [SerializeField] private HudPanelButton albumButton;
        [SerializeField] private HudPanelButton upgradesButton;

        [Header("Hand switch")]
        [SerializeField] private HudHandSwitchButton handSwitchButton;

        [Header("Hints")]
        [SerializeField] private HudHint hint;

        [Header("Skills")]
        [SerializeField] private HudSkillButton[] skillButtons;

        [Header("Wheel")]
        [Tooltip("Draws the wheel of everything on this HUD. Held here only so the labels can be " +
                 "kept down while it is up - the wheel itself is driven by a scene service.")]
        [SerializeField] private HudWheelPresenter wheel;

        private int _shownCount = -1;
        private int _shownMax = -1;
        private bool _hintsSuppressed;
        private int _shownLettersRead = -1;
        private int _shownLettersTotal = -1;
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

            if (letterCounter != null)
                letterCounter.Initialize(
                    ViewModel.OpenLetterArchive,
                    ViewModel.GetActionKeyDisplay(GameInputActions.ToggleLetters));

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

                // The controls are taught in the first level only. By the second the player has
                // turned the camera, opened the album and filed duplicates for hours, so those
                // nudges would only be noise; news about the room (a letter, a finished task)
                // still shows. Set before the two start-of-session hints below, which it drops.
                hint.SetTeachingEnabled(CurrentLevel() <= GameLevels.First);

                // First nudge of the session: how to turn the camera. Its own start delay (authored
                // on the hint) lets the scene settle before it drops in, so this only queues it.
                //
                // Skipped for a mouse player who has turned mouse look on: the hint teaches holding
                // the right button, and under that option there is no button to hold - the camera
                // follows the mouse, which teaches itself the first time they move it. A pad still
                // gets it, because its line is about the right stick and mouse look says nothing
                // about a pad.
                if (ActiveInputScheme.IsGamepad || !ViewModel.MouseLook)
                    hint.Show(HintId.RotateCamera);

                // And which button opens the wheel. Raised for everyone, not only the two audiences
                // that have no other way in: a keyboard player with a cursor can reach the HUD by
                // hand, but the wheel is faster and nothing else would ever tell them it is there.
                //
                // Queued right behind the camera line, which is all it takes to come second: hints
                // play one at a time, so this follows the camera one by the queue's own gap. Where
                // the camera line was skipped it comes first instead, and then it is this hint's
                // start delay that lets the scene settle.
                hint.Show(HintId.OpenSkillWheel);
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
            RefreshLetters(punch: false);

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
            ViewModel.LettersChanged += OnLettersChanged;
            ViewModel.LettersAttentionRequested += OnLettersAttentionRequested;

            // The hover labels carry translated words around their keys and are written in code,
            // so they need telling when the language changes: the language picker in Settings sets
            // the locale straight away, and nothing else would rewrite them until the next rebind
            // or device switch.
            LocalizationSettings.SelectedLocaleChanged += OnSelectedLocaleChanged;

            _wired = true;
        }

        /// <summary>
        /// The level this HUD is drawn over. Read off the scene the HUD sits in, or the active scene
        /// when it was spawned somewhere that is not a level's room. Anything unrecognised counts as
        /// the first level, so a test scene still teaches.
        /// </summary>
        private int CurrentLevel()
        {
            int level = GameLevels.OfScene(gameObject.scene.name);
            if (level == 0)
                level = GameLevels.OfScene(SceneManager.GetActiveScene().name);

            return level == 0 ? GameLevels.First : level;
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
            _revealAction = input?.Find(GameInputActions.Info);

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
            TickWheelSuppression();
        }

        /// <summary>
        /// Keeps the hints out of sight for as long as the wheel is up. The wheel fills the middle of
        /// the screen and names whatever is under the pointer there; a hint in the same place reads
        /// as a second sentence written over the first.
        /// </summary>
        private void TickWheelSuppression()
        {
            bool wheelShown = wheel != null && wheel.IsWheelShown;
            if (wheelShown == _hintsSuppressed)
                return;

            _hintsSuppressed = wheelShown;
            hint?.SetSuppressed(wheelShown);
        }

        /// <summary>
        /// Holding Info brings every label in the HUD out at once, the way resting the cursor on
        /// one button brings out its own. It exists for the pad, which has no cursor to rest
        /// anywhere, but a keyboard player asking what a button does is asking the same question -
        /// so the key answers it too.
        ///
        /// On a pad the hold has to outlast <see cref="LabelRevealDelay"/> before anything appears,
        /// because the same physical button also switches the hand between its pile and its fan on
        /// a quick tap - without the wait, every one of those taps would flash the whole HUD. The
        /// keyboard's key is its own, so there is nothing to wait for and the labels come straight
        /// out.
        /// </summary>
        private void TickLabelReveal()
        {
            // Not while the wheel is up. On a pad the button that brings the labels out is also the
            // button that backs out of things, so holding it to leave the wheel would otherwise slide
            // every label in the HUD out from behind the wheel's own scrim.
            bool held = _revealAction != null && _revealAction.IsPressed()
                        && (wheel == null || !wheel.IsWheelShown);

            if (held)
                _revealHeldFor += Time.unscaledDeltaTime;
            else
                _revealHeldFor = 0f;

            float delay = ActiveInputScheme.IsGamepad ? LabelRevealDelay : 0f;
            bool revealed = held && _revealHeldFor >= delay;
            if (revealed == _labelsRevealed)
                return;

            _labelsRevealed = revealed;

            albumButton?.SetLabelRevealed(revealed);
            upgradesButton?.SetLabelRevealed(revealed);
            handSwitchButton?.SetLabelRevealed(revealed);
            letterCounter?.SetLabelRevealed(revealed);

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

            // The first time there is more than one card to choose between, teach the wheel. Same
            // deal - the presenter shows it once, so raising it whenever the hand is deep is fine.
            if (count > 1)
                hint?.Show(HintId.CycleCards);
        }

        /// <summary>
        /// A card refused because the hand is already full. The counter flinches - and this is also
        /// the moment throwing is taught: the player has just reached for a card and been told no,
        /// which is the first time getting one back down is a problem worth solving. Taught at the
        /// refusal rather than when the last slot filled, where it was an instruction with nothing
        /// behind it yet.
        /// </summary>
        private void OnPickUpRejected()
        {
            handCounter?.PlayShake();
            hint?.Show(HintId.ThrowCard);
        }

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

        private void OnSelectedLocaleChanged(Locale locale)
        {
            if (_wired)
                RefreshBindings();
        }

        private void RefreshBindings()
        {
            albumButton?.SetKeyDisplay(
                ViewModel.GetActionKeyDisplay(GameInputActions.ToggleAlbum));
            upgradesButton?.SetKeyDisplay(
                ViewModel.GetActionKeyDisplay(GameInputActions.ToggleUpgrades));
            handSwitchButton?.SetKeyDisplay(
                ViewModel.GetActionKeyDisplay(GameInputActions.ToggleHand));
            letterCounter?.SetKeyDisplay(
                ViewModel.GetActionKeyDisplay(GameInputActions.ToggleLetters));

            if (skillButtons == null)
                return;

            foreach (HudSkillButton skill in skillButtons)
                skill?.RefreshBinding();
        }

        // A letter has been read: the number moved, so the readout re-counts and kicks. The louder
        // pulse is a separate moment - see OnLettersAttentionRequested - because this one fires
        // while the note is still open over the HUD.
        private void OnLettersChanged() => RefreshLetters(punch: true);

        /// <summary>
        /// The player has finished with a letter and the room is theirs again. The letters readout
        /// calls attention to itself: of everything on screen it is the only thing that knows where
        /// what they just read has gone, and how many are still out there to find.
        /// </summary>
        private void OnLettersAttentionRequested()
        {
            RefreshLetters(punch: false);
            letterCounter?.PlayAttention();
        }

        private void RefreshLetters(bool punch)
        {
            if (letterCounter == null)
                return;

            int read = ViewModel.LettersRead;
            int total = ViewModel.LettersTotal;

            bool moved = read != _shownLettersRead || total != _shownLettersTotal;

            _shownLettersRead = read;
            _shownLettersTotal = total;

            letterCounter.SetCounts(read, total);

            if (punch && moved)
                letterCounter.PlayPunch();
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
            LocalizationSettings.SelectedLocaleChanged -= OnSelectedLocaleChanged;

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
                ViewModel.LettersChanged -= OnLettersChanged;
                ViewModel.LettersAttentionRequested -= OnLettersAttentionRequested;
            }

            base.OnDestroy();
        }
    }
}
