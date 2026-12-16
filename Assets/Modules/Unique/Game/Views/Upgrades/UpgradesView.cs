using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using PrimeTween;
using UniRx;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Localization;
using UnityEngine.Localization.Settings;
using Vesolovsky.Core.Audio;
using Vesolovsky.Core.Services.Input;
using Vesolovsky.Core.UISystem;
using Vesolovsky.Core.UISystem.UIComponents;
using Vesolovsky.Game.Services.Hud;
using Vesolovsky.Game.Views.Upgrades;
using Zenject;

namespace Vesolovsky.Game.Views
{
    /// <summary>
    /// The upgrades screen: the skill-point count up top, a row per upgrade in the middle, and a
    /// back button that hides it again.
    ///
    /// The view spawns a skill row for each permanent upgrade and skill and a task row for each
    /// one-time upgrade, then leaves each row to talk to the view model on its own. Task rows are
    /// refreshed every time the screen opens - the only moment their progress can have moved, since
    /// nothing can be completed while the screen is up.
    /// </summary>
    public class UpgradesView : View<IUpgradesViewModel>
    {
        [Header("Header")]
        [SerializeField] private VText skillPointsText;
        [SerializeField] private VButton backButton;

        [Tooltip("The small word above the title (\"UPGRADES\"). It shares the title's box, aligned to its top.")]
        [SerializeField] private VText headerKicker;

        [Tooltip("The title (\"SKILL UPGRADES\"), aligned to the bottom of the box it shares with the kicker.")]
        [SerializeField] private VText headerTitle;

        [Tooltip("The title's size in Japanese and Chinese. Their glyphs stand about a third taller than " +
                 "Latin capitals at the same size, so at the authored size the title reached up into the " +
                 "kicker; at this one they are as tall as the capitals are in every other language.")]
        [SerializeField] private float cjkHeaderTitleSize = 38f;

        [Tooltip("How far the kicker moves up in Japanese and Chinese, in reference pixels, so the gap " +
                 "between the two lines matches the Latin one.")]
        [SerializeField] private float cjkHeaderKickerRaise = 1.5f;

        [Header("Content")]
        [Tooltip("The layout group the rows are spawned into.")]
        [SerializeField] private Transform contentLayoutGroup;

        [SerializeField] private UpgradeSkillItem skillItemPrefab;
        [SerializeField] private UpgradeTaskItem taskItemPrefab;

        [Header("Not-enough-points flinch")]
        [Tooltip("The same small wrong-slot shake the album gives a card put down where it does " +
                 "not belong. Played on the skill-point count when an unaffordable upgrade is clicked.")]
        [SerializeField] private Vector3 insufficientShakeStrength = new Vector3(5f, 5f, 0f);

        [SerializeField] private float insufficientShakeDuration = 0.18f;
        [SerializeField] private float insufficientShakeFrequency = 22f;

        private readonly List<UpgradeSkillItem> _skillItems = new List<UpgradeSkillItem>();
        private readonly List<UpgradeTaskItem> _taskItems = new List<UpgradeTaskItem>();

        private DiContainer _container;
        private IGameplayPanels _panels;
        private IInputActions _input;
        private IRumble _rumble;
        private InputAction _toggleAction;
        private InputAction _cancelAction;
        private InputAction _backAction;

        private Tween _skillPointsShake;
        private Vector3 _skillPointsShakeRest;
        private bool _skillPointsShakeRestCaptured;

        private float _authoredTitleSize;
        private Vector4 _authoredKickerMargin;
        private bool _headerAuthoredCaptured;

        [Inject]
        private void InjectContainer(
            DiContainer container,
            [InjectOptional] IGameplayPanels panels,
            [InjectOptional] IInputActions input,
            [InjectOptional] IRumble rumble = null)
        {
            _container = container;
            _panels = panels;
            _input = input;
            _rumble = rumble;
        }

        protected override void InitialViewSetup(IViewInitData viewInitData)
        {
            base.InitialViewSetup(viewInitData);

            if (skillPointsText != null)
                skillPointsText.Bind(ViewModel.SkillPoints);

            if (backButton != null)
                backButton.Bind(ViewModel.Close);

            FitHeaderToScript();
            BuildItems();

            // The HUD's upgrades button pulls the same lever the toggle key does.
            if (_panels != null)
                _panels.UpgradesToggleRequested += Toggle;

            if (_input != null)
                _toggleAction = _input.Find(GameInputActions.ToggleUpgrades);

                // Backing out, from either kind of hardware: Escape on the keyboard, Start on a pad.
                _cancelAction = _input.Find(GameInputActions.Cancel);
                _backAction = _input.Find(GameInputActions.Back);

            ViewModel.IsOpen
                .Subscribe(OnIsOpenChanged)
                .AddTo(this);

            // Every word on this screen is written by code - the rows format their own lines out of
            // the upgrade assets - so nothing here refreshes itself when the language changes.
            // Reopening would redraw them anyway; this covers a language changed while it is up.
            LocalizationSettings.SelectedLocaleChanged += OnSelectedLocaleChanged;
        }

        private void OnSelectedLocaleChanged(Locale locale)
        {
            FitHeaderToScript();
            RefreshItems();
        }

        /// <summary>
        /// Fits the two-line header to the script it is written in. The kicker hangs from the top
        /// of the box the title stands on the bottom of, and the room between them was set for
        /// Latin capitals. Japanese and Chinese glyphs stand about a third taller at the same size,
        /// so there the title reached up into the kicker: in those two languages the title gets the
        /// size that makes its glyphs as tall as the capitals elsewhere, and the kicker moves up a
        /// touch, which leaves about the Latin gap between the lines. Every other language gets the
        /// authored values back, so switching away from Japanese or Chinese undoes it.
        /// </summary>
        private void FitHeaderToScript()
        {
            if (headerTitle == null || headerKicker == null)
                return;

            if (!_headerAuthoredCaptured)
            {
                _authoredTitleSize = headerTitle.fontSize;
                _authoredKickerMargin = headerKicker.margin;
                _headerAuthoredCaptured = true;
            }

            bool cjk = IsWrittenInCjk();
            headerTitle.fontSize = cjk ? cjkHeaderTitleSize : _authoredTitleSize;

            // TMP margins run left, top, right, bottom: less top margin lifts the line.
            Vector4 kickerMargin = _authoredKickerMargin;
            if (cjk)
                kickerMargin.y -= cjkHeaderKickerRaise;

            headerKicker.margin = kickerMargin;
        }

        private static bool IsWrittenInCjk()
        {
            if (!LocalizationSettings.HasSettings || LocalizationSettings.SelectedLocale == null)
                return false;

            string code = LocalizationSettings.SelectedLocale.Identifier.Code;
            return !string.IsNullOrEmpty(code)
                   && (code.StartsWith("ja", System.StringComparison.OrdinalIgnoreCase)
                       || code.StartsWith("zh", System.StringComparison.OrdinalIgnoreCase));
        }

        protected override void OnDestroy()
        {
            LocalizationSettings.SelectedLocaleChanged -= OnSelectedLocaleChanged;

            if (_panels != null)
                _panels.UpgradesToggleRequested -= Toggle;

            if (_skillPointsShake.isAlive)
                _skillPointsShake.Stop();

            base.OnDestroy();
        }

        /// <summary>
        /// Flinches the skill-point count - the album's wrong-slot shake - to say a clicked upgrade
        /// costs more than the player has. The rest is captured while still and restored before a
        /// re-triggered shake, so a run of denied clicks never walks the label off its spot.
        /// </summary>
        private void PlayInsufficientPointsShake()
        {
            // The same refusal the room gives for a full hand, so "no" reads the same wherever the
            // game says it.
            _rumble?.Play(RumbleId.Denied);

            if (skillPointsText == null)
                return;

            Transform target = skillPointsText.transform;

            if (!_skillPointsShakeRestCaptured)
            {
                _skillPointsShakeRest = target.localPosition;
                _skillPointsShakeRestCaptured = true;
            }

            if (_skillPointsShake.isAlive)
            {
                _skillPointsShake.Stop();
                target.localPosition = _skillPointsShakeRest;
            }

            _skillPointsShake = Tween.ShakeLocalPosition(
                target, insufficientShakeStrength, insufficientShakeDuration, insufficientShakeFrequency);
        }

        private void Update()
        {
            if (ViewModel == null)
                return;

            if (_toggleAction != null && _toggleAction.WasPressedThisFrame())
            {
                Toggle();
                return;
            }

            // Cancel only ever closes, so it never fights other panels for the key. Back is the
            // pad's way of saying the same thing, and it is only read while this screen is up -
            // out in the room the same button belongs to the album.
            if (!ViewModel.IsOpen.Value)
                return;

            bool closePressed = (_cancelAction != null && _cancelAction.WasPressedThisFrame())
                                || (ActiveInputScheme.IsGamepad && _backAction != null
                                    && _backAction.WasPressedThisFrame());

            if (closePressed)
                ViewModel.Close();
        }

        /// <summary>Opens the screen if it is shut and shuts it if it is open - the U key and the
        /// HUD's upgrades button both land here.</summary>
        private void Toggle()
        {
            if (ViewModel == null)
                return;

            if (ViewModel.IsOpen.Value)
                ViewModel.Close();
            else
                ViewModel.Open();
        }

        private void BuildItems()
        {
            if (contentLayoutGroup == null || skillItemPrefab == null || taskItemPrefab == null)
            {
                Debug.LogError($"[{nameof(UpgradesView)}] Content parent or item prefabs not assigned.", this);
                return;
            }

            foreach (var permanent in ViewModel.Permanents)
            {
                if (permanent == null)
                    continue;

                UpgradeSkillItem item = _container.InstantiatePrefabForComponent<UpgradeSkillItem>(
                    skillItemPrefab, contentLayoutGroup);

                item.Bind(ViewModel, permanent, isPermanent: true, PlayInsufficientPointsShake);
                _skillItems.Add(item);
            }

            foreach (var skill in ViewModel.Skills)
            {
                if (skill == null)
                    continue;

                UpgradeSkillItem item = _container.InstantiatePrefabForComponent<UpgradeSkillItem>(
                    skillItemPrefab, contentLayoutGroup);

                item.Bind(ViewModel, skill, isPermanent: false, PlayInsufficientPointsShake);
                _skillItems.Add(item);
            }

            foreach (var oneTime in ViewModel.OneTimes)
            {
                if (oneTime == null)
                    continue;

                UpgradeTaskItem item = _container.InstantiatePrefabForComponent<UpgradeTaskItem>(
                    taskItemPrefab, contentLayoutGroup);

                item.Bind(ViewModel, oneTime);
                _taskItems.Add(item);
            }
        }

        private void OnIsOpenChanged(bool isOpen)
        {
            if (isOpen)
            {
                AudioService.Play(AudioSFXKey.UpgradesOpen);
                FitHeaderToScript();
                RefreshItems();
                Show(destroyCancellationToken).Forget();
            }
            else
            {
                Hide(destroyCancellationToken).Forget();
            }
        }

        /// <summary>
        /// Re-reads every row on open. Task rows may have moved since last time; skill rows will
        /// not have, but they are cheap to re-assert and it keeps the screen honest if points were
        /// spent elsewhere.
        /// </summary>
        private void RefreshItems()
        {
            foreach (UpgradeSkillItem item in _skillItems)
                item.Refresh(animate: false);

            foreach (UpgradeTaskItem item in _taskItems)
                item.Refresh();
        }
    }
}
