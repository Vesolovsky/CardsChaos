using System.Collections.Generic;
using Vesolovsky.Game.Services.Save;

namespace Vesolovsky.Game.Letters
{
    /// <summary>
    /// Which letters belong to which level, in the order the shelf stands them in.
    ///
    /// Each level is a game of its own with its own read-letter list in the save, so the shelf, its
    /// count on the HUD and the "every letter read" achievement must only ever look at the letters
    /// of the level being played. Level 1 would otherwise count level 2's sixteen notes it can never
    /// find, and level 2 would show fourteen blank rows from the house.
    ///
    /// Written out rather than read off <see cref="LetterId"/>: the enum's values are arbitrary
    /// fixed numbers, so sorted they come out in no meaningful order. A new letter goes in its
    /// level's list here, where it should stand.
    /// </summary>
    public static class LetterShelf
    {
        /// <summary>The house: each correspondent's notes together, ending on the certificate.</summary>
        public static readonly IReadOnlyList<LetterId> Level1 = new[]
        {
            LetterId.TheGranCollector_WelcomeLetter,
            LetterId.TheGranCollector_UnderBigPileLetter,
            LetterId.TheGranCollector_TheRightPage,
            LetterId.TheGranCollector_GotCarriedAway,
            LetterId.TheGranCollector_LoveLetterHesitate,
            LetterId.TheGranCollector_LoveLetter,
            LetterId.TheGranCollector_WasThatMagic,
            LetterId.TheGranCollector_IrritatedProgress,
            LetterId.TheGranCollector_Admire,
            LetterId.Mira_WelcomeLetter,
            LetterId.Mira_IgnoreGrandCollector,
            LetterId.Mira_FinishTheCollection,
            LetterId.Mira_UniqueWands,
            LetterId.CertificateLetter,
        };

        /// <summary>
        /// The apartment, in the order the story reaches the player: the chapter each note arrives
        /// in (see the LetterChapter groups in the apartment scene), so a player with every letter
        /// reads them top to bottom as they came. Theo's note, the first one opened, stands first;
        /// the memories from before the break-in follow it.
        /// </summary>
        public static readonly IReadOnlyList<LetterId> Level2 = new[]
        {
            LetterId.Level2_FromTheo,
            LetterId.Level2_DuplicatesSetAside,
            LetterId.Level2_OldTimes,
            LetterId.Level2_ShowThemTheAlbum,
            LetterId.Level2_ThatOneCard,
            LetterId.Level2_ComingBack,
            LetterId.Level2_TheTableCanWait,
            LetterId.Level2_TheFirstPages,
            LetterId.Level2_OneMoreQuestion,
            LetterId.Level2_IHaveToTellYou,
            LetterId.Level2_HeKnewAllAlong,
            LetterId.Level2_IRemember,
            LetterId.Level2_TheReply,
            LetterId.Level2_TheLastMessage,
            LetterId.Level2_AllInPlace,
            LetterId.Level2_GrandCollector,
        };

        /// <summary>
        /// Whether the shelf of a level is read down its columns - the left column top to bottom,
        /// then the next - rather than across. The apartment's notes tell one story in order, so the
        /// player who has found them all can read them one after another the way a page is read.
        /// The house keeps its authored layout, across then down.
        /// </summary>
        public static bool ReadsDownColumns(int level) => level == GameLevels.Second;

        /// <summary>The shelf of a level; anything that is not level 2 is the house.</summary>
        public static IReadOnlyList<LetterId> For(int level) => level == GameLevels.Second ? Level2 : Level1;

        /// <summary>The shelf of the level a save is on.</summary>
        public static IReadOnlyList<LetterId> For(GameSave save) => For(GameLevels.Of(save));
    }
}
