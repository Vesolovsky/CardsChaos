namespace Vesolovsky.Core.Audio
{
    public enum AudioSFXKey
    {
        None = 0,

        // UI
        ButtonClick = 482612,
        ButtonHover = 293815,

        // Cards in the room
        CardPickUp = 210447,
        CardThrow = 634829,
        CardLand = 517063,
        HandToPile = 405176,
        HandToFan = 862051,
        CardScroll = 486203,
        CardSelectFan = 372918,

        // The moment a hidden card turns over on its way to the hand. Only ever heard in a game
        // being played as the hidden-card challenge, and at most once per card for the whole game.
        CardReveal = 395174,

        // Player
        Footstep = 319688,

        // Panels
        AlbumOpen = 728394,
        UpgradesOpen = 574210,
        PauseOpen = 668931,

        // A category appearing in the album for the first time, in a Discovery game. One per
        // category, so a handful found together sound as a run rather than as one event.
        AlbumCategoryDiscovered = 284961,

        // Album filing
        AlbumCardCorrect = 741529,
        AlbumCardWrong = 158360,
        AlbumPageChange = 611240,
        AlbumPageComplete = 833517,
        AlbumSetComplete = 259806,

        // Skills
        SkillCardMagnet = 447093,
        SkillLevitate = 780162,
        SkillMuscleMemory = 526804,

        // Progression
        RewardUnlock = 903472,

        // Clickable props in the level 2 wizard's study, one per kind of reaction
        PropBell = 617394,
        PropBubbles = 248063,
        PropClink = 935271,
        PropPage = 372640,
        PropWhoosh = 581936,
        PropFire = 164827,
        PropMagic = 729158,
    }
}
