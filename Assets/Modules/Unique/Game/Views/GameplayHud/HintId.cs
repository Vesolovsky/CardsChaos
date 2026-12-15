namespace Vesolovsky.Game.Views.GameplayHud
{
    /// <summary>
    /// Names a hint the HUD can raise. Each id maps to one authored entry on the <see cref="HudHint"/>
    /// presenter - the code triggers a hint by its id and the presenter owns what it says and looks
    /// like, so adding a hint is authoring an entry and raising it by its id.
    /// </summary>
    public enum HintId
    {
        /// <summary>Shown once at the start: how to turn the camera.</summary>
        RotateCamera,

        /// <summary>Shown the first time the hand is filled to its last slot: how to throw one back down.</summary>
        ThrowCard,

        /// <summary>Shown the first time the hand holds more than one card: the wheel cycles them.</summary>
        CycleCards,

        /// <summary>
        /// Retired. A skill now says it is ready on its own HUD button, in the label that slides
        /// out from behind it - see <see cref="HudSkillButton"/>. Kept, along with the three below
        /// and <see cref="MuscleMemoryReady"/>, because the values are what the HUD prefab stores
        /// against its authored hints: taking one out would slide every hint after it onto the
        /// wrong id. Nothing raises them.
        /// </summary>
        CardMagnetReady,

        /// <summary>Retired - see <see cref="CardMagnetReady"/>.</summary>
        SmartAlbumOpenReady,

        /// <summary>Retired - see <see cref="CardMagnetReady"/>.</summary>
        HandSortReady,

        /// <summary>Retired - see <see cref="CardMagnetReady"/>.</summary>
        LevitateReady,

        /// <summary>Shown when a letter slides into the room. Always-on (not silenced by "Show hints").</summary>
        NewLetterArrived,

        /// <summary>Shown when the endgame card slides out, once the collection is complete. Always-on.</summary>
        FinalCardArrived,

        /// <summary>The duplicate box already contains this exact set-and-number.</summary>
        DuplicateAlreadyStored,

        /// <summary>This card exists only once, so it belongs in the album, not in the box.</summary>
        NotADuplicate,

        /// <summary>
        /// Levitate was cast with no set-mate of the selected card near enough to raise. New ids go
        /// on the end: the values are what the HUD prefab stores against its authored hints, so
        /// inserting one in the middle would slide every entry after it onto the wrong hint.
        /// </summary>
        LevitateNothingNearby,

        /// <summary>Retired - see <see cref="CardMagnetReady"/>.</summary>
        MuscleMemoryReady,

        /// <summary>
        /// Shown the first time a card is picked up: where that card is meant to end up. This is
        /// the first thing a new player needs, so it takes the moment the throw hint used to have.
        /// </summary>
        OpenAlbum,

        /// <summary>
        /// Shown when a task's condition has just been met, so the reward waiting in the upgrades
        /// screen is not left to be discovered. Raised by the task announcer beside the upgrade
        /// service, once per task.
        /// </summary>
        TaskFinished,

        /// <summary>
        /// Shown the first time a card the album does not need comes up off the floor: where a
        /// spare copy is meant to go. Raised by the duplicate service, which is the one place that
        /// knows a card in hand is a spare.
        /// </summary>
        StoreDuplicates,

        /// <summary>
        /// Shown the first time the cursor rests on a slot of the duplicate box while holding a
        /// card the box would take: which key files it. Raised by the box itself, at the moment its
        /// placement ghost appears.
        /// </summary>
        StoreDuplicateHere,

        /// <summary>
        /// Shown once at the start: which button opens the wheel of everything the HUD can do. It is
        /// the only way into the album, the upgrades screen and the letters shelf for a player on a
        /// pad or with mouse look on, so it is worth a line of its own at the beginning.
        ///
        /// On the end, like every id before it: the values are what the HUD prefab stores against its
        /// authored hints, so inserting one in the middle slides every entry after it onto the wrong
        /// hint.
        /// </summary>
        OpenSkillWheel,

        // Looking at an open level portal: the key that goes through it.
        EnterPortal,

        // The same, for a portal that leads back to an earlier level. Going on to the next level is
        // a trip back in time; coming back from it is a trip back to the future.
        EnterPortalToFuture,
    }
}
