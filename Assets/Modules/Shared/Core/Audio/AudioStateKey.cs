namespace Vesolovsky.Core.Audio
{
    public enum AudioStateKey
    {
        None = 0,
        Music_MainMenu = 757156,
        Music_Level = 315060,

        /// <summary>
        /// The credits roll. Left unauthored in the catalog the credits simply keep whatever was
        /// playing when they opened, which is what they have always done - the state exists so
        /// that scene can be given music of its own, not because it needs any.
        /// </summary>
        Music_Credits = 481293,
    }
}
