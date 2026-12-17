using System.Collections.Generic;
using System.Threading;
using CardsChaos.Cards;
using Cysharp.Threading.Tasks;
using UnityEngine;
using Vesolovsky.Core.Services.Save;
using Vesolovsky.Core.Utils;
using Vesolovsky.Game.Services.Save;
using Zenject;

namespace Vesolovsky.Game.MainMenu
{
    /// <summary>
    /// The menu's card catalog: the cards of whichever level the loaded game is on, read at the
    /// moment they are asked for, and loaded in the background while the menu is up.
    ///
    /// The menu cannot pick one catalog when it is built. The save loads asynchronously, so at
    /// install time it may not be there yet - and a game that is not there reads as level 1, which
    /// left a level 2 game's album showing level 1's sets while the stats beside it were level 2's.
    /// A slot switched in the menu can change the level too. So every read goes to the catalog of
    /// the level <see cref="GameLevels.Of"/> gives for the current save.
    ///
    /// <para><b>Why the catalogs are not referenced by the scene.</b> A catalog references every
    /// card of its level - prefab, material and face - and a scene loads everything it references
    /// before its first frame. With both catalogs on the menu scene that was every card of both
    /// levels, gigabytes, all read before the menu could appear (106 s from the splash to the menu
    /// on a hard disk). So the catalogs are reached through <see cref="MenuCardCatalogLink"/>s in a
    /// Resources folder instead, and only a level whose cards are actually asked for is loaded. The
    /// room loads its own cards with its scene, behind its loading screen, as it always has.</para>
    ///
    /// <para><b>Why not in the background while the menu is up.</b> Unity runs asynchronous loads
    /// one after another on one loading thread, and the menu's own screens (Settings, the save
    /// slots, the album) and the language tables come in through Addressables on that same queue.
    /// A card load of a minute started behind the menu would have made every one of them wait for
    /// it - the menu up at once, but no screen opening. So nothing is loaded until asked for.</para>
    ///
    /// <para>Nothing that reads the catalog ever sees it half there or empty: a read before the
    /// cards are in loads them on the spot, a stall rather than a wrong answer (see
    /// <see cref="Current"/>). The menu's album waits for them without freezing the menu instead
    /// (<see cref="IsCurrentLoaded"/>, <see cref="WhenCurrentLoaded"/>), so the stall is left to
    /// rare paths - a language switch, or the first boot of a save whose A-to-Z run was never
    /// stamped with an order.</para>
    /// </summary>
    public class LoadedLevelCardCatalog : ICardCatalog, IMenuCardCatalogLoading
    {
        /// <summary>
        /// The links, by level: element 0 is level 1. Paths under a Resources folder, without the
        /// extension - see Assets/Modules/Unique/Game/MainMenu/Resources/MenuCardCatalogs.
        /// </summary>
        private static readonly string[] LinkPaths =
        {
            "MenuCardCatalogs/Level1",
            "MenuCardCatalogs/Level2",
        };

        private readonly ISaveService<GameSave> _saveService;

        // Per level, as LinkPaths: the asynchronous load once one was asked for (null until then),
        // and the catalog once it is in. A catalog stays held for as long as the menu is up, so a
        // slot switched back and forth is not read twice.
        private readonly ResourceRequest[] _requests = new ResourceRequest[LinkPaths.Length];
        private readonly CardCatalog[] _catalogs = new CardCatalog[LinkPaths.Length];

        // Stand-in for a link that could not be loaded at all - see CatalogOf. Made once, and the
        // failure is said once per level rather than on every one of the album's many reads.
        private CardCatalog _empty;
        private readonly bool[] _reported = new bool[LinkPaths.Length];

        [Inject]
        public LoadedLevelCardCatalog(ISaveService<GameSave> saveService)
        {
            _saveService = saveService;
        }

        /// <summary>The catalog of the level the loaded game is on; level 1's when unknown.</summary>
        public CardCatalog Current => CatalogOf(CurrentIndex);

        public IReadOnlyList<Card> Cards => Current.Cards;

        public IReadOnlyList<CardSetDefinition> Sets => Current.Sets;

        public Card GetRandom() => Current.GetRandom();

        public CardSetDefinition FindSet(string setId) => Current.FindSet(setId);

        /// <inheritdoc />
        public bool IsCurrentLoaded
        {
            get
            {
                int index = CurrentIndex;

                if (_catalogs[index] != null)
                    return true;

                ResourceRequest request = _requests[index];
                return request != null && request.isDone;
            }
        }

        /// <inheritdoc />
        public async UniTask WhenCurrentLoaded(CancellationToken token)
        {
            // Re-read every frame rather than once: a slot switched while waiting can move the
            // level, and it is that level's catalog the caller is about to read.
            await UniTask.WaitUntil(() =>
            {
                if (IsCurrentLoaded)
                    return true;

                StartLoading(CurrentIndex);
                return false;
            }, cancellationToken: token);
        }

        /// <summary>
        /// Which entry of <see cref="LinkPaths"/> the loaded game's level reads from. A level past
        /// the last link reads level 1's, exactly as an unknown level always has.
        /// </summary>
        private int CurrentIndex
        {
            get
            {
                int index = GameLevels.Of(_saveService?.CurrentSave) - GameLevels.First;
                return index >= 0 && index < LinkPaths.Length ? index : 0;
            }
        }

        /// <summary>Starts loading one level's catalog without stalling, once.</summary>
        private void StartLoading(int index)
        {
            if (_catalogs[index] != null || _requests[index] != null)
                return;

            ResourceRequest request = Resources.LoadAsync<MenuCardCatalogLink>(LinkPaths[index]);
            _requests[index] = request;

            if (request == null)
                return;

            LoadTiming.Track($"Menu cards of level {index + GameLevels.First}", request);

            // Asked for only by a screen that is waiting on it with the menu held still (the
            // album), so the load may have the frame, as a scene load behind a cover does.
            LoadingBoost.During(request);
        }

        /// <summary>
        /// One level's catalog, loaded now if it is not in yet. Reading
        /// <see cref="ResourceRequest.asset"/> of a load still under way finishes that load right
        /// here - a stall, never a wrong answer - and a level never asked for is loaded on the spot.
        /// </summary>
        private CardCatalog CatalogOf(int index)
        {
            CardCatalog catalog = _catalogs[index];
            if (catalog != null)
                return catalog;

            MenuCardCatalogLink link = _requests[index] != null
                ? _requests[index].asset as MenuCardCatalogLink
                : Resources.Load<MenuCardCatalogLink>(LinkPaths[index]);

            catalog = link != null ? link.Catalog : null;

            if (catalog != null)
            {
                _catalogs[index] = catalog;
                return catalog;
            }

            // Not expected in a build: the links are assets of the project. Said loudly, and a
            // later level falls back on level 1's cards rather than leave the album with nothing.
            if (!_reported[index])
            {
                _reported[index] = true;
                Debug.LogError($"[{nameof(LoadedLevelCardCatalog)}] No card catalog at Resources/" +
                               $"{LinkPaths[index]}; the menu's album for level " +
                               $"{index + GameLevels.First} cannot show its cards.");
            }

            if (index != 0)
                return CatalogOf(0);

            return _empty != null ? _empty : _empty = ScriptableObject.CreateInstance<CardCatalog>();
        }
    }

    /// <summary>
    /// Whether the menu's card catalog (<see cref="LoadedLevelCardCatalog"/>) has finished loading
    /// the loaded game's cards, so a screen that shows them can wait for that instead of stalling
    /// the menu while it is read.
    /// </summary>
    public interface IMenuCardCatalogLoading
    {
        /// <summary>Whether the loaded game's level has its cards in.</summary>
        bool IsCurrentLoaded { get; }

        /// <summary>Completes once <see cref="IsCurrentLoaded"/> holds, starting the load if needed.</summary>
        UniTask WhenCurrentLoaded(CancellationToken token);
    }
}
