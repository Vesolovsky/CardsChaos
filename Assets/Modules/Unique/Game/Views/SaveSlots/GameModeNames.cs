using Vesolovsky.Core.Localization;
using Vesolovsky.Game.Services.Save;

namespace Vesolovsky.Game.Views
{
    /// <summary>
    /// What each game mode is called on screen. One place, because the name is written in two:
    /// on the mode tile the player picks it from, and on every slot card that holds a game of it -
    /// and a mode called one thing when chosen and another when listed would read as two modes.
    ///
    /// The English is the lookup key for <see cref="LocalizedText"/>, so it has to match the
    /// string table's English column exactly.
    /// </summary>
    public static class GameModeNames
    {
        public static string English(GameMode mode)
        {
            switch (mode)
            {
                case GameMode.Classic:
                    return "Classic";

                case GameMode.Discovery:
                    return "Discovery";

                default:
                    // A mode added later and not named here yet still says something - its own
                    // identifier, in English - rather than nothing at all.
                    return mode.ToString();
            }
        }

        public static string Localized(GameMode mode) => LocalizedText.Get(English(mode));
    }
}
