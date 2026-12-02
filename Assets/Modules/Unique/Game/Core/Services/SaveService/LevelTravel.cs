using System;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.SceneManagement;
using Vesolovsky.Core.Services.Save;
using Zenject;

namespace Vesolovsky.Game.Services.Save
{
    /// <summary>
    /// Whether the room now opening was reached through a portal rather than loaded from the menu.
    /// Set by <see cref="LevelTravel"/> just before it opens the level it switched to, and taken -
    /// once - by the room's restore, which then stands the player at the level's arrival point
    /// (see <c>LevelArrivalPoint</c>) instead of where they last stood in it.
    /// </summary>
    public static class LevelArrival
    {
        private static bool _pending;

        internal static void MarkPending() => _pending = true;

        /// <summary>True once after a portal trip; false on every other load.</summary>
        public static bool Consume()
        {
            bool pending = _pending;
            _pending = false;
            return pending;
        }
    }

    /// <summary>Takes the player from the level they are in to another one, through a portal.</summary>
    public interface ILevelTravel
    {
        /// <summary>True from the moment a trip starts until the next level is on screen.</summary>
        bool IsTravelling { get; }

        /// <summary>
        /// Saves the room, covers the screen, leaves the room, moves the save over to
        /// <paramref name="level"/> and opens that level's room. <paramref name="beforeLeaving"/>
        /// runs once the room is saved and before the screen is covered - the HUD going away.
        /// Returns false if the trip never left the room (the save failed, or a trip was already
        /// under way); once the room is gone the trip always ends in a room, the one it started
        /// from if the save could not be switched.
        /// </summary>
        UniTask<bool> TravelAsync(int level, Func<UniTask> beforeLeaving = null);
    }

    /// <summary>
    /// Lives on the project context: the room that starts a trip is destroyed half way through it.
    ///
    /// The room is left for an empty scene before the save is switched, never switched under it:
    /// the room's save contributors would otherwise capture the level being left into the level
    /// arrived at. The same reason the slot picker only ever runs in the main menu.
    /// </summary>
    public class LevelTravel : ILevelTravel
    {
        private readonly ISaveSlots _slots;
        private readonly ISaveCoordinator _saveCoordinator;
        private readonly ISaveService<GameSave> _saveService;
        private readonly ISceneTransition _transition;

        public bool IsTravelling { get; private set; }

        [Inject]
        public LevelTravel(
            ISaveSlots slots,
            ISaveCoordinator saveCoordinator,
            ISaveService<GameSave> saveService,
            [InjectOptional] ISceneTransition transition)
        {
            _slots = slots;
            _saveCoordinator = saveCoordinator;
            _saveService = saveService;
            _transition = transition;
        }

        public async UniTask<bool> TravelAsync(int level, Func<UniTask> beforeLeaving = null)
        {
            if (IsTravelling || !GameLevels.IsLevel(level))
                return false;

            IsTravelling = true;

            try
            {
                int from = GameLevels.Of(_saveService.CurrentSave);

                // The room as the player leaves it, while its contributors are still there to say.
                if (_saveCoordinator != null && !await _saveCoordinator.SaveNow(force: true))
                {
                    Debug.LogError($"[{nameof(LevelTravel)}] Could not save the room; staying in it.");
                    return false;
                }

                if (beforeLeaving != null)
                    await beforeLeaving();

                if (_transition != null)
                    await _transition.FadeIn();

                await Load(GameLevels.TransitSceneName);

                bool switched = await _slots.SwitchLevelAsync(level);
                if (!switched)
                    Debug.LogError($"[{nameof(LevelTravel)}] Could not move the save to level {level}; " +
                                   $"going back to level {from}.");

                // Only a trip that arrived somewhere new stands the player at that level's arrival
                // point; falling back to the room just left keeps them where they were in it.
                LevelArrival.Consume();
                if (switched)
                    LevelArrival.MarkPending();

                await Load(GameLevels.SceneName(switched ? level : from));

                if (_transition != null)
                    await _transition.FadeOut();

                return true;
            }
            finally
            {
                IsTravelling = false;
            }
        }

        private static async UniTask Load(string sceneName)
        {
            AsyncOperation operation = SceneManager.LoadSceneAsync(sceneName, LoadSceneMode.Single);
            if (operation == null)
                throw new InvalidOperationException($"Scene '{sceneName}' is not in the build settings.");

            await UniTask.WaitUntil(() => operation.isDone);
        }
    }
}
