using UnityEngine;
using Vesolovsky.Core.Services.Settings;
using Vesolovsky.Game.Services.Achievements;
using Vesolovsky.Game.Services.Duplicates;
using Vesolovsky.Game.Services.Hidden;
using Vesolovsky.Game.Services.Hud;
using Vesolovsky.Game.Services.Pause;
using Vesolovsky.Game.Services.Progress;
using Vesolovsky.Game.Services.Save;
using Vesolovsky.Game.Services.Skills;
using Vesolovsky.Game.Services.Stats;
using Vesolovsky.Game.Upgrades;
using Zenject;

namespace Vesolovsky.Game.Services.Upgrades
{
    /// <summary>
    /// Wires the whole upgrade, progression and skill system into the gameplay scene.
    ///
    /// It belongs on the scene context: the effects reach into scene objects - the hand, the
    /// camera - while the state they read lives in the save, which the scene container resolves
    /// from its parent. The one thing to author is the catalog reference; everything else is code.
    /// </summary>
    public class UpgradesInstaller : MonoInstaller
    {
        [SerializeField] private UpgradeCatalog catalog;

        [Tooltip("Tuning for the Levitate skill - reach, rise, hover time, the pulse's poll rate.")]
        [SerializeField] private LevitateSettings levitateSettings;

        [Tooltip("Prints the running player-stat tally to the console for validation. " +
                 "Leave off for release builds.")]
        [SerializeField] private bool logPlayerStats;

        public override void InstallBindings()
        {
            if (catalog == null)
                Debug.LogError($"[{nameof(UpgradesInstaller)}] No {nameof(UpgradeCatalog)} assigned.", this);

            if (levitateSettings == null)
                Debug.LogError($"[{nameof(UpgradesInstaller)}] No {nameof(LevitateSettings)} assigned.", this);

            // Each level sells its own upgrades: the catalog assigned here is level 1's, and it
            // names level 2's. Picked by the scene this context lives in, so neither scene needs a
            // reference of its own.
            UpgradeCatalog levelCatalog = catalog != null
                ? catalog.ForLevel(GameLevels.OfScene(gameObject.scene.name))
                : null;

            Container.Bind<UpgradeCatalog>().FromInstance(levelCatalog).AsSingle();
            Container.Bind<LevitateSettings>().FromInstance(levitateSettings).AsSingle();

            // Collection progress before the service that reads it - and NonLazy, because it has to
            // be listening to the album from the start rather than waiting for something to ask.
            Container.BindInterfacesAndSelfTo<CollectionProgress>().AsSingle().NonLazy();
            Container.BindInterfacesAndSelfTo<UpgradeService>().AsSingle();

            // Pays out skill points for finished pages; NonLazy so it subscribes without prompting.
            Container.BindInterfacesAndSelfTo<SkillPointRewarder>().AsSingle().NonLazy();

            // Interfaces rather than the one: the order now follows the interface language and the
            // translate-set-names setting, so it has subscriptions to take out and put back.
            Container.BindInterfacesTo<AlbumSetOrder>().AsSingle().NonLazy();

            // What the album's category list actually shows: the order above, passed straight
            // through in a Classic game; the sets found so far, in the player's own order, in a
            // Discovery game. Beside the order rather than instead of it, because the A-to-Z watch
            // must go on reading the alphabetical order and never a list the player can rearrange.
            // NonLazy so it is already forwarding the order's changes before the album first asks.
            Container.BindInterfacesTo<AlbumSetList>().AsSingle().NonLazy();

            Container.Bind<IAlbumFocusRequest>().To<AlbumFocusRequest>().AsSingle();

            // The HUD's channel to open the album and upgrades screens. Bound here beside the
            // album focus request because both are scene-level lines between the HUD or a skill and
            // a screen that lives in its own context.
            Container.Bind<IGameplayPanels>().To<GameplayPanels>().AsSingle();

            // The reverse line: a scene service raising a HUD hint (e.g. the letter-arrival service
            // announcing "New letter arrived"). Bound beside the panels channel for the same reason.
            Container.Bind<IHudHints>().To<HudHints>().AsSingle();

            // The wheel of everything the HUD can do - the only way a pad, or a player with mouse
            // look on, reaches any of it. NonLazy because it reads the button that opens it; nothing
            // resolves it except the presenter that draws it, which only exists while the HUD does.
            Container.BindInterfacesTo<HudWheel>().AsSingle().NonLazy();

            // NonLazy: nothing resolves it, it only listens. Bound here rather than beside the card
            // table because the room's events it watches - the hint channel above, a house coming
            // down - are gathered on this context.
            Container.BindInterfacesTo<GameplayRumbleHooks>().AsSingle().NonLazy();

            // Read by the skill input, set by the upgrades view while it is open.
            Container.Bind<ISkillGate>().To<SkillGate>().AsSingle();

            // How the cooldown-reduction rewards shorten a skill's cooldown, and who can be levitated
            // for the skill and its HUD pulse. Both are read live where they matter.
            Container.Bind<ISkillCooldownModifiers>().To<SkillCooldownModifiers>().AsSingle();
            Container.Bind<ILevitateTargeting>().To<LevitateTargeting>().AsSingle();

            // How far the player can see - the fog revealer's clear circle with Wider Vision applied -
            // answered by the WiderVisionApplier on the FoWRevealer object. Levitate reads it live so
            // its reach ends where the fog begins. Taken optionally there, so a scene without the
            // applier only loses that link rather than failing to build the skills.
            Container.Bind<IPlayerSight>().FromComponentInHierarchy().AsSingle();

            // "Is the clock stopped" - set by the pause menu, read by anything that runs on game
            // time (currently the skill cooldowns).
            Container.Bind<IPauseState>().To<PauseState>().AsSingle();

            // What counts as a duplicate, and the grey wash on the cards in hand. NonLazy so it is
            // already listening to the album and the hand from the first frame - the card table
            // resolves it optionally and would otherwise never bring it into being.
            Container.BindInterfacesAndSelfTo<DuplicateCardService>().AsSingle().NonLazy();

            // The same idea for the cards still lying in the room, behind the "They sense more..."
            // reward. NonLazy for the same reason: nothing resolves it, and it has to be listening
            // for the first card the save drops into the scene.
            Container.BindInterfacesAndSelfTo<FloorDuplicateShading>().AsSingle().NonLazy();

            // The hidden-card challenge: which cards in the room are lying with their faces hidden.
            // NonLazy for the same reason as the two above - nothing resolves it, and it has to be
            // listening before the save drops the room in. In any game not playing the challenge
            // its pass returns on a single bool and never visits a card.
            Container.BindInterfacesAndSelfTo<HiddenCardMode>().AsSingle().NonLazy();

            // Each handler is registered as an ISkillHandler; the service takes them as a list.
            Container.BindInterfacesAndSelfTo<CardMagnetSkill>().AsSingle();
            Container.BindInterfacesAndSelfTo<SmartAlbumOpenSkill>().AsSingle();
            Container.BindInterfacesAndSelfTo<HandSortSkill>().AsSingle();
            Container.BindInterfacesAndSelfTo<LevitateSkill>().AsSingle();
            Container.BindInterfacesAndSelfTo<MuscleMemorySkill>().AsSingle();

            Container.BindInterfacesAndSelfTo<SkillService>().AsSingle();
            Container.BindInterfacesTo<SkillInputController>().AsSingle();

            // Reads the room back out of the save on load and writes it in before every save.
            // NonLazy so its load-time apply runs even though nothing resolves it directly.
            Container.BindInterfacesAndSelfTo<WorldSaveService>().AsSingle().NonLazy();

            // Internal progress tally - cards thrown, distance walked, time played, skills used.
            // NonLazy so it starts its clock and subscribes to the hand, skills and album the moment
            // the scene loads, rather than only when a stats screen first asks for the numbers.
            Container.BindInterfacesAndSelfTo<PlayerStatsService>()
                .AsSingle()
                .WithArguments(logPlayerStats)
                .NonLazy();

            // Passive-effect appliers. NonLazy so they subscribe to the upgrade service up front and
            // are ready for the startup push the bootstrap sends once the save is in.
            Container.BindInterfacesTo<CardSlotUpgradeApplier>().AsSingle().NonLazy();
            Container.BindInterfacesTo<SprintUpgradeApplier>().AsSingle().NonLazy();
            Container.BindInterfacesTo<MoveSpeedUpgradeApplier>().AsSingle().NonLazy();

            // The one reward that acts rather than is read: it pays out skill points on claim, so it
            // must be listening for that claim from the start.
            Container.BindInterfacesTo<SkillPointGrantApplier>().AsSingle().NonLazy();

            Container.BindInterfacesTo<UpgradeEffectsBootstrap>().AsSingle().NonLazy();

            // The one achievement condition that cannot be asked after the fact - whether the album
            // was filled A to Z - so it latches every card as it is filed. NonLazy: it has to be
            // watching from the first frame, before the first card can be filed.
            Container.BindInterfacesTo<AlphabeticalRunWatch>().AsSingle().NonLazy();

            // What the settings screen asks before it changes the language or the translate-set-
            // names setting, both of which reorder the album. Bound here rather than in the shared
            // settings installer because the run and the album's order are the game's, not the
            // screen's; the screen only sees the interface.
            Container.Bind<IAlphabeticalRunGuard>().To<AlphabeticalRunGuard>().AsSingle();

            // The settings screen's "ask Mira to help find the missing cards" row. Bound here for the
            // same reason as the guard above: the room and its cards are the game's, and the screen
            // only sees the interface - in the menu, where there is no room to search, nothing binds
            // it and the row stays hidden.
            Container.Bind<IMissingCardsHelp>().To<MissingCardsHelp>().AsSingle();

            // Announces a finished task on the HUD, so a player who is not in the upgrades screen
            // still hears that there is a reward waiting. NonLazy for the same reason.
            Container.BindInterfacesTo<TaskCompletionAnnouncer>().AsSingle().NonLazy();

            // Awards the Steam achievements. It belongs here rather than in an installer of its own
            // because every condition it watches is bound in this file or beside it - the progress
            // tally, the stats, the upgrade service - and it needs no authored settings, so a
            // separate component on the scene context would be one more thing to wire for nothing.
            // NonLazy: it has to be listening from the first frame, and nothing resolves it.
            Container.BindInterfacesTo<AchievementTracker>().AsSingle().NonLazy();
        }
    }
}
