using System;
using System.Collections.Generic;
using System.Threading;
using CardsChaos.Cards;
using CardsChaos.Cards.Album;
using Cysharp.Threading.Tasks;
using Vesolovsky.Core.Services.Save;
using Vesolovsky.Game.Services.Progress;
using Vesolovsky.Game.Services.Save;
using Vesolovsky.Game.Services.Upgrades;
using Zenject;

namespace Vesolovsky.Game.Services.Achievements
{
    /// <summary>
    /// How the save's alphabetical run stands. Saved as a number, so the values must not be
    /// reordered.
    /// </summary>
    public enum AlphabeticalRunState
    {
        /// <summary>
        /// Not settled yet - what a save written before the run was tracked reads as. Resolved
        /// once, the first time the run is asked about, by <see cref="AlphabeticalRunWatch"/>.
        /// </summary>
        Unknown = 0,

        /// <summary>Every card so far went into the album in alphabetical order.</summary>
        Intact = 1,

        /// <summary>A card was filed out of order; this save can no longer earn the achievement.</summary>
        Broken = 2,
    }

    /// <summary>Whether this save is still filing the album strictly A to Z.</summary>
    public interface IAlphabeticalRun
    {
        /// <summary>
        /// True while every card ever filed went into the set the player was meant to be on. False
        /// the moment one did not - and false as well before the save is in, so nothing awards on
        /// a run that has not been read yet.
        /// </summary>
        bool IsIntact { get; }

        /// <summary>
        /// Whether anything has been filed into the album at all. An untouched album has a run
        /// that is intact and worth nothing, so there is nothing to warn anybody about.
        /// </summary>
        bool HasFiledAnything { get; }

        /// <summary>
        /// Whether the album as it stands could still be a run in progress under
        /// <paramref name="order"/> - that is, whether the sets already finished are still the
        /// first ones, and nothing past the set being worked on has been touched.
        ///
        /// This is what makes changing language cheap. The order moving does not have to cost the
        /// player the achievement: it only does when the cards already filed stop being a legal
        /// beginning. A player two sets in will usually find those two sets are still near the
        /// front and carry on none the wiser.
        /// </summary>
        bool SurvivesOrder(IReadOnlyList<CardSetDefinition> order);

    }

    /// <summary>
    /// Watches the album for the one thing the A-Z achievement asks: that a card is never filed
    /// into a set while an earlier set is still unfinished.
    ///
    /// The sets are the album's own A-to-Z order (<see cref="IAlbumSetOrder"/>), so what the player
    /// reads down the side of the album is exactly the order this asks for. Within a set the order
    /// is free - the rule is only about which set is being worked on. Duplicates never come into
    /// it: they go in a box, not the album.
    ///
    /// Only a card that lands in its own slot counts. A card dropped in a slot it does not belong
    /// in is a misfile the player can lift straight back out, and it has never been "filed" into
    /// anything.
    ///
    /// The run is a latch in the save rather than a state read back off the album, because the
    /// album cannot tell the difference between a collection built in order and one built at random
    /// and then finished. Once broken it stays broken for that save; only a new game starts a fresh
    /// run.
    ///
    /// Only a Classic game has a run. A Discovery album has no alphabetical order to follow - the
    /// player discovers the categories and arranges them as they like - so there the watch has
    /// nothing to watch, and the run reads as broken whatever the file says.
    /// </summary>
    public class AlphabeticalRunWatch : IAlphabeticalRun, IInitializable, IDisposable
    {
        private readonly ICardAlbum _album;
        private readonly IAlbumSetOrder _setOrder;
        private readonly ICollectionProgress _progress;
        private readonly ISaveService<GameSave> _saveService;
        private readonly ISaveCoordinator _saveCoordinator;

        private readonly CancellationTokenSource _loadCts = new CancellationTokenSource();

        // The collection's sets in the album's order, ids only. Rebuilt whenever the album's order
        // changes - which it now does, because the order follows the interface language and the
        // translate-set-names setting. It used to be built once, on the reasoning that the catalog
        // is authored content; the catalog still is, but the order over it is no longer fixed.
        private List<string> _orderedSetIds;

        [Inject]
        public AlphabeticalRunWatch(
            ICardAlbum album,
            IAlbumSetOrder setOrder,
            ICollectionProgress progress,
            ISaveService<GameSave> saveService,
            ISaveCoordinator saveCoordinator)
        {
            _album = album;
            _setOrder = setOrder;
            _progress = progress;
            _saveService = saveService;
            _saveCoordinator = saveCoordinator;
        }

        public bool IsIntact => State == AlphabeticalRunState.Intact;

        public void Initialize()
        {
            _album.CardPlaced += OnCardPlaced;

            // The order is not a constant any more - it follows the interface language and the
            // translate-set-names setting, so the run has to be re-read whenever it moves.
            _setOrder.Changed += OnOrderChanged;

            // Nothing can be filed before the save is in, so subscribing above is enough for the
            // watching itself. This is to settle an old save's run as soon as the file lands,
            // rather than leaving it to whoever asks first - and to hold the run against the order
            // the album is in now, which may not be the one it was last played in.
            ResolveWhenLoaded(_loadCts.Token).Forget();
        }

        public void Dispose()
        {
            _loadCts.Cancel();
            _loadCts.Dispose();

            _album.CardPlaced -= OnCardPlaced;
            _setOrder.Changed -= OnOrderChanged;
        }

        /// <summary>
        /// The album has been reordered - the language moved, or the translate-set-names setting
        /// did - so the cached order is stale and the run has to be re-examined against the new
        /// one.
        ///
        /// Breaking here rather than at the call site is deliberate. The settings screen warns the
        /// player beforehand as a courtesy, but the run must not depend on that warning having
        /// been shown: any path that reorders the album - a startup locale from the system's
        /// language, a future in-game control, a mod - lands here, and a run that no longer fits
        /// its order has to be given up wherever the change came from. The screen asks; this
        /// decides.
        ///
        /// A run that survives is stamped with the new order, so the next load knows it has
        /// already been held against it. A move back onto the order the run was last held against
        /// is not judged at all - see <see cref="AlphabeticalRunRule.IsJudgedOnReorder"/>.
        /// </summary>
        private void OnOrderChanged()
        {
            _orderedSetIds = null;

            if (State != AlphabeticalRunState.Intact)
                return;

            HoldAgainstCurrentOrder(onLoad: false);
        }

        public bool HasFiledAnything
        {
            get
            {
                foreach (string setId in OrderedSetIds)
                {
                    if (_album.CountCorrect(setId) > 0)
                        return true;
                }

                return false;
            }
        }

        /// <summary>
        /// The same rule <see cref="OnCardPlaced"/> enforces one card at a time, asked of the
        /// whole album at once: the finished sets have to be the first ones, and nothing past the
        /// set currently being worked on may have been started.
        ///
        /// It cannot tell an in-order album from one built at random and then completed - which is
        /// exactly why the run is a latch in the save rather than a state read back off the album.
        /// That is fine here, because this is only ever asked of a run the latch still calls
        /// intact. The question is not "was this built in order?" but "could what is here still be
        /// the beginning of this order?".
        /// </summary>
        public bool SurvivesOrder(IReadOnlyList<CardSetDefinition> order) =>
            AlphabeticalRunRule.SurvivesOrder(
                order,
                setId => _progress.IsSetCompleted(setId),
                setId => _album.CountCorrect(setId) > 0);

        /// <summary>
        /// Settles the run once the save is in, then holds it against the album's order as it
        /// stands now - if that order is not the one the run was last held against.
        ///
        /// That second half is for the save slots. The language is global, so switching it reorders
        /// the album of every slot - but only the slot being played has its run given up there and
        /// then, by <see cref="OnOrderChanged"/>. The others are not loaded and cannot be; their
        /// files still say "intact", stamped with an order that has since moved. This is where they
        /// catch up: the first time such a slot is played again, a run that no longer fits the
        /// order it finds is given up exactly as it would have been had it been the one on screen
        /// when the language changed. A player who switched back before loading it has cost it
        /// nothing, and finds it so.
        ///
        /// Only a run whose file records a different order is judged
        /// (<see cref="AlphabeticalRunRule.IsJudgedOnLoad"/>). Loading a game in the order it was
        /// left in asks nothing of it. And a save from before the order was recorded is stamped
        /// with the order it finds and not judged: its run may have been kept under an order the
        /// album no longer has (it was once sorted at runtime, by the machine's own culture), and
        /// it must not be failed against one it was never held to. Most such saves arrive here
        /// stamped already - the menu's guard puts the same unjudged stamp on the save the game
        /// boots onto (<see cref="SavedAlphabeticalRunGuard"/>), so it is in place before the
        /// player can go off to another slot - and this catches the rest: chiefly a save with no
        /// list of finished sets for the menu to judge by, stamped here by the same load that
        /// seeds that list, and the rare one whose stamp could not be written before the player
        /// left it for another slot.
        ///
        /// It cannot give up a run that is legitimately intact under the order it finds. The run
        /// is only ever kept intact while every card filed went in with every earlier set
        /// finished, which is exactly the shape the rule accepts. It is judged through the same
        /// album and progress tally as every card filed - both built from this save the first time
        /// they are read after it lands, so neither can be caught half-loaded while the other is
        /// not, and an old save missing its finished-set list is seeded exactly as the rest of the
        /// game sees it rather than read as having finished nothing. And it is only asked of a run
        /// already marked intact, so it can only ever give one up, never restore one.
        /// </summary>
        private async UniTaskVoid ResolveWhenLoaded(CancellationToken token)
        {
            bool canceled = await UniTask
                .WaitUntil(() => _saveService?.CurrentSave != null, cancellationToken: token)
                .SuppressCancellationThrow();

            if (canceled)
                return;

            if (State != AlphabeticalRunState.Intact)
                return;

            HoldAgainstCurrentOrder(onLoad: true);
        }

        /// <summary>
        /// Judges the run against the order the album is in now if
        /// <see cref="AlphabeticalRunRule"/> says it has to be, and records that order as the one
        /// the run was last held against - whether it survived or not, so the same order is never
        /// asked about twice. Only called with the run intact, and in a Classic game - a Discovery
        /// game's run reads as broken, so its file is never stamped.
        /// </summary>
        private void HoldAgainstCurrentOrder(bool onLoad)
        {
            GameSave save = _saveService.CurrentSave;
            if (save == null)
                return;

            // Read together, so the key stamped names the very order judged.
            IReadOnlyList<CardSetDefinition> order = _setOrder.GetOrderedSets();
            string key = _setOrder.CurrentOrderKey;

            string heldAgainst = save.AlphabeticalRunOrder;
            if (heldAgainst == key)
                return;

            bool judged = onLoad
                ? AlphabeticalRunRule.IsJudgedOnLoad(heldAgainst, key)
                : AlphabeticalRunRule.IsJudgedOnReorder(heldAgainst, key);

            if (judged && !SurvivesOrder(order))
                save.AlphabeticalRun = AlphabeticalRunState.Broken;

            save.AlphabeticalRunOrder = key;
            _saveCoordinator.MarkDirty();
        }

        /// <summary>
        /// The run as the save has it, settling an unrecorded one on the way.
        ///
        /// A save written before the run was tracked cannot say how its album was filled, so an
        /// album with anything at all in it is taken as broken. Only an untouched one keeps the
        /// run - which is the same thing the achievement asks for anyway: build it from the start,
        /// in order.
        ///
        /// A game that is not Classic has no run at all, and reads as broken. Such a game is
        /// created broken; this settles one that somehow is not - unrecorded, or marked intact -
        /// and writes it down, so the file says the same thing the game does. That matters beyond
        /// this build: an older build knows nothing of modes and would load a Discovery game as a
        /// Classic one, and it must find nothing there it could award the A-to-Z on.
        /// </summary>
        private AlphabeticalRunState State
        {
            get
            {
                GameSave save = _saveService.CurrentSave;
                if (save == null)
                    return AlphabeticalRunState.Unknown;

                if (save.Mode != GameMode.Classic)
                {
                    if (save.AlphabeticalRun != AlphabeticalRunState.Broken)
                    {
                        save.AlphabeticalRun = AlphabeticalRunState.Broken;
                        _saveCoordinator.MarkDirty();
                    }

                    return AlphabeticalRunState.Broken;
                }

                if (save.AlphabeticalRun != AlphabeticalRunState.Unknown)
                    return save.AlphabeticalRun;

                bool untouched = save.Album == null || save.Album.Count == 0;

                save.AlphabeticalRun = untouched
                    ? AlphabeticalRunState.Intact
                    : AlphabeticalRunState.Broken;

                _saveCoordinator.MarkDirty();
                return save.AlphabeticalRun;
            }
        }

        private void OnCardPlaced(CardRef card, bool correct)
        {
            // A misfile is not a filing. Only a card in its own slot - which is always a slot on
            // its own set's page - can move the run.
            if (!correct || State != AlphabeticalRunState.Intact)
                return;

            int index = OrderedSetIds.IndexOf(card.SetId);

            // A set outside the collection - the one-card endgame set - is no part of the A-to-Z
            // and cannot break it.
            if (index < 0)
                return;

            for (int i = 0; i < index; i++)
            {
                if (_progress.IsSetCompleted(OrderedSetIds[i]))
                    continue;

                BreakRun();
                return;
            }
        }

        private void BreakRun()
        {
            GameSave save = _saveService.CurrentSave;
            if (save == null)
                return;

            save.AlphabeticalRun = AlphabeticalRunState.Broken;
            _saveCoordinator.MarkDirty();
        }

        private List<string> OrderedSetIds
        {
            get
            {
                if (_orderedSetIds != null)
                    return _orderedSetIds;

                _orderedSetIds = new List<string>();
                foreach (CardSetDefinition set in _setOrder.GetOrderedSets())
                {
                    if (set != null && set.CountsTowardCollection)
                        _orderedSetIds.Add(set.SetId);
                }

                return _orderedSetIds;
            }
        }
    }
}
