using System.Collections.Generic;
using System.Threading;
using CardsChaos.Cards;
using Cysharp.Threading.Tasks;
using Vesolovsky.Core.Services.Save;
using Vesolovsky.Game.Services.Album;
using Vesolovsky.Game.Services.Save;

namespace Vesolovsky.Game.Services.Achievements
{
    /// <summary>
    /// A save's A-to-Z run as the file has it, for the places that have a save but no album to
    /// watch the run through: the main menu, where nothing of the game is loaded, and the other
    /// save slots, which are not loaded anywhere at all.
    ///
    /// A snapshot. What it needs from the album - which sets are finished, which have anything
    /// filed - is gathered once, when it is read, so a run asked several questions in a row (the
    /// settings screen asks whether it is worth protecting, then whether it survives, then whose it
    /// is) walks the album's rows once rather than once per set per question. Read it again to see
    /// a change.
    ///
    /// It never writes. Settling an unrecorded run, giving one up, or recording the order it was
    /// held against is done by whoever holds the save: the watch in a game, the menu's guard for
    /// the order changing under it - and for a run from before the order was recorded, as the game
    /// boots onto it. A slot nobody has loaded is not written to from here - it is
    /// held against the album's order the next time it is loaded, by the watch, like any other
    /// save, if that order is not the one it was last held against.
    /// </summary>
    public sealed class SavedAlphabeticalRun
    {
        private static readonly HashSet<string> NoSets = new HashSet<string>();

        // Set ids only. The rule asks "is this set finished?" and "has this set anything filed?"
        // once per set in the order - and leaves out the sets that do not count itself - so both
        // are a hash hit here rather than a walk of the album's rows.
        private readonly HashSet<string> _completedSets;
        private readonly HashSet<string> _filedSets;

        private SavedAlphabeticalRun(
            bool isStarted,
            bool isClassic,
            bool isIntact,
            string heldAgainst,
            bool canBeJudged,
            HashSet<string> completedSets,
            HashSet<string> filedSets)
        {
            IsStarted = isStarted;
            IsClassic = isClassic;
            IsIntact = isIntact;
            HeldAgainst = heldAgainst;
            CanBeJudged = canBeJudged;
            _completedSets = completedSets;
            _filedSets = filedSets;
        }

        /// <summary>See <see cref="GameSaveFacts.IsStarted"/>.</summary>
        public bool IsStarted { get; }

        /// <summary>
        /// Whether the game is a Classic one - the only mode with an alphabetical order for a run to
        /// follow. A Discovery game is created with its run already broken, so this is the second
        /// lock on the same door rather than the only one.
        /// </summary>
        public bool IsClassic { get; }

        /// <summary>See <see cref="IsIntactAsSaved"/>.</summary>
        public bool IsIntact { get; }

        /// <summary>
        /// The order the run was last held against - <c>GameSave.AlphabeticalRunOrder</c>. Null on
        /// a save from before it was recorded.
        /// </summary>
        public string HeldAgainst { get; }

        /// <summary>
        /// Whether the file can say which sets are finished, which the rule cannot do without. A
        /// save last played before finished sets were recorded has no list of them. The game seeds
        /// one from the page tally the first time such a save is loaded (<c>CollectionProgress</c>),
        /// but that takes the catalog's page counts, which nothing here has - and read as "nothing
        /// finished", every run that has got past its first set would look out of order, and be
        /// given up for a reorder it fits perfectly well.
        ///
        /// So such a run is never judged off the file: a reorder is let through for it, exactly as
        /// its next load lets through a run with no recorded order - which a save that old has not
        /// got either, since the order is recorded by the same load that seeds the list. The menu's
        /// guard records none for it, neither as the game boots nor when the order moves under it,
        /// so that stays true. It is watched card by card from that load on, like any other.
        /// </summary>
        public bool CanBeJudged { get; }

        /// <summary>Whether any card in the album is in its own slot.</summary>
        public bool HasFiledAnything => _filedSets.Count > 0;

        /// <summary>
        /// Whether this save has a run a reorder could cost it: a started Classic game, its run
        /// unbroken, and something already filed. An untouched album has nothing to lose, and a
        /// broken run has nothing left.
        /// </summary>
        public bool IsWorthProtecting => IsStarted && IsClassic && IsIntact && HasFiledAnything;

        /// <summary>
        /// Whether what is filed in this save could still be the beginning of a run under
        /// <paramref name="order"/>. The same rule the watch holds a live album to - see
        /// <see cref="AlphabeticalRunRule.SurvivesOrder"/> - asked of the save's rows.
        /// </summary>
        public bool SurvivesOrder(IReadOnlyList<CardSetDefinition> order) =>
            AlphabeticalRunRule.SurvivesOrder(order, IsSetComplete, HasAnyFiledIn);

        /// <summary>
        /// Whether the run would still be unbroken after this save is next loaded with the album
        /// in <paramref name="order"/> (keyed <paramref name="orderKey"/>) - the question the watch
        /// will ask of it then, answered now: judged only if
        /// <see cref="AlphabeticalRunRule.IsJudgedOnLoad"/> says it will be, and then by the same
        /// rule. For a slot that is not loaded, whose run is decided at its next load.
        /// </summary>
        public bool SurvivesLoadUnder(string orderKey, IReadOnlyList<CardSetDefinition> order) =>
            !AlphabeticalRunRule.IsJudgedOnLoad(HeldAgainst, orderKey) || PassesJudgement(order);

        /// <summary>
        /// Whether the run would still be unbroken after the album is reordered to
        /// <paramref name="order"/> (keyed <paramref name="orderKey"/>) with this save loaded - the
        /// question the menu's guard asks of the active slot's run the moment the order moves.
        /// See <see cref="AlphabeticalRunRule.IsJudgedOnReorder"/>.
        /// </summary>
        public bool SurvivesReorderTo(string orderKey, IReadOnlyList<CardSetDefinition> order) =>
            !AlphabeticalRunRule.IsJudgedOnReorder(HeldAgainst, orderKey) || PassesJudgement(order);

        // The rule, where the file can answer it - see CanBeJudged.
        private bool PassesJudgement(IReadOnlyList<CardSetDefinition> order) =>
            !CanBeJudged || SurvivesOrder(order);

        private bool IsSetComplete(string setId) => _completedSets.Contains(setId);

        private bool HasAnyFiledIn(string setId) => _filedSets.Contains(setId);

        /// <summary>
        /// Reads <paramref name="save"/>'s run. Null reads as a save with no game in it: not
        /// started, nothing filed, nothing worth protecting.
        /// </summary>
        public static SavedAlphabeticalRun Read(GameSave save)
        {
            if (save == null)
                return new SavedAlphabeticalRun(false, false, false, null, true, NoSets, NoSets);

            HashSet<string> completed = save.CompletedSets == null
                ? NoSets
                : new HashSet<string>(save.CompletedSets);

            HashSet<string> filed = NoSets;

            if (save.Album != null)
            {
                foreach (AlbumPlacement placement in save.Album)
                {
                    if (!IsCorrect(placement))
                        continue;

                    if (ReferenceEquals(filed, NoSets))
                        filed = new HashSet<string>();

                    filed.Add(placement.PageSetId);
                }
            }

            return new SavedAlphabeticalRun(
                save.IsStarted(),
                save.Mode == GameMode.Classic,
                IsIntactAsSaved(save),
                save.AlphabeticalRunOrder,
                save.CompletedSets != null,
                completed,
                filed);
        }

        /// <summary>
        /// Whether the save's run is unbroken, judging an unrecorded one the way the watch would
        /// settle it - an untouched album keeps the run, anything else has lost it - without writing
        /// the answer back. Settling a save's run is the watch's job, in the scene that can see the
        /// album; doing it from here would mean deciding something about a game that is not being
        /// played.
        /// </summary>
        public static bool IsIntactAsSaved(GameSave save)
        {
            if (save == null)
                return false;

            if (save.AlphabeticalRun != AlphabeticalRunState.Unknown)
                return save.AlphabeticalRun == AlphabeticalRunState.Intact;

            return save.Album == null || save.Album.Count == 0;
        }

        /// <summary>
        /// A filed card, as opposed to one dropped in the wrong slot: the same test
        /// <c>CardRef.BelongsAt</c> makes, spelled out against the saved row. A misfile is
        /// something the player can lift straight back out and has never been filed into anything.
        /// </summary>
        public static bool IsCorrect(AlbumPlacement placement) =>
            placement != null
            && !string.IsNullOrEmpty(placement.PageSetId)
            && placement.CardSetId == placement.PageSetId
            && placement.CardNumber == placement.Slot + 1;
    }

    /// <summary>
    /// The A-to-Z runs in every save slot but the active one, for the warning before a language
    /// change.
    ///
    /// They matter because the language is global and the album is listed in it: one switch
    /// reorders the album of every slot at once, not just the one being played. The active slot
    /// gives its run up on the spot. The others cannot - nothing of theirs is loaded - so they are
    /// held against the new order the next time they are, by the watch, if it is not the order
    /// their file says they were last held against. Either way the player should hear about it
    /// before the switch, not find out on loading a slot that the run they left there is gone.
    ///
    /// It counts every other slot's started Classic game, whatever the active slot holds - a
    /// Discovery game there has no run, but the switch reorders these all the same.
    ///
    /// The saves are read from disk off the main thread by the slot service, asked for early and
    /// taken as they arrive. Until they have, this knows of no other runs - which can only ever
    /// mean a warning not given. Nothing is decided from here: whether a run survives is decided at
    /// load, against the order the album is in then - and each run is asked here exactly the way
    /// that load will ask it (<see cref="SavedAlphabeticalRun.SurvivesLoadUnder"/>).
    ///
    /// "Other" is only known once the save is in. Until then the active slot is a default, not the
    /// slot boot is about to load, and a read asked for then would describe the wrong slots - the
    /// last-played one among them, judged from its stale file as if it were somebody else's game,
    /// and the one that really is another game left out and never warned about. So nothing is
    /// read before the save is in (<see cref="RequestReadWhenLoaded"/>), and every answer is
    /// checked against the slot it was asked for.
    /// </summary>
    public sealed class OtherSlotAlphabeticalRuns
    {
        private static readonly List<SavedAlphabeticalRun> None = new List<SavedAlphabeticalRun>();

        // Slots are numbered from 1, so this names none of them.
        private const int NotRequested = 0;

        private readonly ISaveSlots _saveSlots;
        private readonly ISaveService<GameSave> _saveService;

        // The active slot the last read was asked for - only ever a slot known to be the active
        // one, since nothing is asked before the save is in. What the service holds is only taken
        // while the active slot is still this one: a list read for another slot describes the
        // wrong saves - the one being played among them - and counts as no list at all.
        private int _requestedForSlot = NotRequested;

        // Reads asked for that have not come back. With none on the way and still nothing kept,
        // the last one came back empty-handed - it failed, or landed after the slot it was asked
        // for had changed - and only asking again can bring the other slots in.
        private int _readsInFlight;

        // The list the runs below were read from. The slot service keeps one list until the active
        // slot changes, so a different list - or none - is the signal that these are stale. Read
        // off the saves once per list rather than once per question, because the screen asks
        // several in a row and each would otherwise walk every row of two albums.
        private IReadOnlyList<GameSave> _readFrom;
        private List<SavedAlphabeticalRun> _runs;

        /// <param name="saveSlots">Null - no slot service - reads as having no other slots.</param>
        /// <param name="saveService">What says whether the save is in, and with it the active slot.</param>
        public OtherSlotAlphabeticalRuns(ISaveSlots saveSlots, ISaveService<GameSave> saveService)
        {
            _saveSlots = saveSlots;
            _saveService = saveService;
        }

        // The save service sets the active slot and the save together, at the end of boot, so a
        // save in place means the slot is the real one.
        private bool IsSaveIn => _saveService?.CurrentSave != null;

        /// <summary>
        /// Asks the slot service to read the other slots' saves. Fire and forget: the answer is
        /// picked up by whichever question comes after it lands. Call it as early as the answer
        /// could be wanted - the files are read off the main thread, but they still take a moment.
        ///
        /// Does nothing before the save is in - see the class summary. A caller that may run that
        /// early waits for it first (<see cref="RequestReadWhenLoaded"/>); a question asked that
        /// early is answered with no other runs, and asks again itself once the save is in.
        ///
        /// A later change of active slot needs no call: the next question notices it and asks
        /// again by itself. Deliberately not done on the slot service's change event - a slot only
        /// changes on the way into a game, and reading two more files in the middle of loading
        /// the room, for a menu that is about to be gone, would be a cost for nothing.
        /// </summary>
        public void RequestRead()
        {
            if (_saveSlots == null || !IsSaveIn)
                return;

            _requestedForSlot = _saveSlots.ActiveSlot;
            ReadAsync().Forget();
        }

        /// <summary>
        /// <see cref="RequestRead"/>, as soon as the save is in - at once if it already is. For a
        /// caller set up on its own schedule rather than the save's: the menu's scene services
        /// start before a cold boot has loaded the save, and a game scene entered straight from the
        /// editor can be set up before it too.
        /// </summary>
        public async UniTaskVoid RequestReadWhenLoaded(CancellationToken token)
        {
            if (_saveSlots == null)
                return;

            if (!IsSaveIn)
            {
                bool canceled = await UniTask
                    .WaitUntil(() => IsSaveIn, cancellationToken: token)
                    .SuppressCancellationThrow();

                if (canceled)
                    return;
            }

            RequestRead();
        }

        private async UniTaskVoid ReadAsync()
        {
            _readsInFlight++;

            try
            {
                // Kept by the service, and taken from there by the next question (Runs).
                await _saveSlots.ReadOtherSlotSavesAsync();
            }
            finally
            {
                _readsInFlight--;
            }
        }

        /// <summary>
        /// Whether any other slot has a run a reorder could cost it, with the album listing
        /// <paramref name="currentOrder"/> (keyed <paramref name="currentKey"/>) now.
        /// </summary>
        public bool AnyAtStake(string currentKey, IReadOnlyList<CardSetDefinition> currentOrder)
        {
            foreach (SavedAlphabeticalRun run in Runs)
            {
                if (IsAtStake(run, currentKey, currentOrder))
                    return true;
            }

            return false;
        }

        /// <summary>
        /// Whether every other slot's run that is at stake now would still be one after its next
        /// load with the album in <paramref name="order"/> (keyed <paramref name="key"/>).
        /// </summary>
        public bool AllSurvive(
            string currentKey,
            IReadOnlyList<CardSetDefinition> currentOrder,
            string key,
            IReadOnlyList<CardSetDefinition> order)
        {
            foreach (SavedAlphabeticalRun run in Runs)
            {
                if (IsAtStake(run, currentKey, currentOrder) && !run.SurvivesLoadUnder(key, order))
                    return false;
            }

            return true;
        }

        /// <summary>
        /// A run worth protecting that would also come through a load under the order the album
        /// is in now - one the player still has, as things stand.
        ///
        /// The second half is what the other slots need and the active one does not. The active
        /// run is given up the moment the order stops fitting it. Another slot's is only given up
        /// when that slot is next loaded, so after one switch it can sit on disk still marked
        /// unbroken but bound to be given up - lost already, unless the player switches back before
        /// loading it. Warning about it again on every later switch would be telling the player a
        /// second time about something the first warning already cost, and a switch to an order it
        /// does come through is a rescue, not a risk.
        ///
        /// Both halves are asked the way the load will ask them
        /// (<see cref="SavedAlphabeticalRun.SurvivesLoadUnder"/>), so the warning can never
        /// disagree with what happens. That includes a slot whose file still has no recorded
        /// order: its next load stamps it rather than judging it, so no switch can cost it the
        /// run, and it is never warned about. That is rare by design - the menu's guard stamps
        /// every run a player brings into this build as the game first boots onto it - and is left
        /// to a run the file cannot judge (<see cref="SavedAlphabeticalRun.CanBeJudged"/>), a file
        /// an older build has rewritten since (it drops the field), or a stamp that could not be
        /// written before the player moved to another slot (it is only bookkeeping, and does not
        /// hold the switch up), until the game next boots onto it.
        /// </summary>
        private static bool IsAtStake(
            SavedAlphabeticalRun run,
            string currentKey,
            IReadOnlyList<CardSetDefinition> currentOrder) =>
            run.IsWorthProtecting && run.SurvivesLoadUnder(currentKey, currentOrder);

        private List<SavedAlphabeticalRun> Runs
        {
            get
            {
                if (_saveSlots == null)
                    return None;

                if (_saveSlots.ActiveSlot != _requestedForSlot)
                {
                    // Never asked for this slot - nothing asked yet, or the active slot has changed
                    // since. Runs read off a list from before are the wrong slots' and are dropped,
                    // whether or not a list is still lying around: this slot's is asked for first,
                    // and only what the service holds after that is taken - its list for this slot
                    // if it already had one (handed back at once), or nothing until the read
                    // lands. Before the save is in nothing is asked, and this comes back here next
                    // time.
                    _readFrom = null;
                    _runs = null;

                    RequestRead();

                    if (_saveSlots.ActiveSlot != _requestedForSlot)
                        return None;
                }

                IReadOnlyList<GameSave> saves = _saveSlots.OtherSlotSavesIfRead;

                if (saves == null)
                {
                    _readFrom = null;
                    _runs = null;

                    // Still on its way - or it came back with nothing kept, and asking again is
                    // the only way the other slots will ever come in.
                    if (_readsInFlight == 0)
                        RequestRead();

                    return None;
                }

                if (_runs != null && ReferenceEquals(saves, _readFrom))
                    return _runs;

                var runs = new List<SavedAlphabeticalRun>(saves.Count);

                foreach (GameSave save in saves)
                {
                    // Belt and braces: the service only hands back started games, but "started"
                    // is the one test of whether there is a run at all, so it is not left to trust.
                    if (save != null && save.IsStarted())
                        runs.Add(SavedAlphabeticalRun.Read(save));
                }

                _readFrom = saves;
                _runs = runs;
                return runs;
            }
        }
    }
}
