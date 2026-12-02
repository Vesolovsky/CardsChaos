namespace Vesolovsky.Core.Services.Input
{
    /// <summary>
    /// Something that lights up to show where the gamepad's focus is, and that lives further up the
    /// hierarchy than the control actually holding it.
    ///
    /// This exists because of an asymmetry in Unity's event system. Pointer enter and exit bubble:
    /// putting the cursor on a slider raises them on the slider, on the row around it and on
    /// everything above that, which is why a highlight authored on the row lights up on hover
    /// without anyone having to think about it. Selection does not bubble - it is delivered to the
    /// one object being selected and stops there - so exactly the same highlight stays dark when a
    /// pad focuses exactly the same slider.
    ///
    /// On a mouse that difference costs nothing: the player is pointing at the thing they mean, so
    /// the thing they mean is obviously the thing under the cursor. On a pad it costs the player the
    /// only signal telling them that the row they are on is a slider they can push sideways.
    ///
    /// <see cref="GamepadUiNavigator"/> walks the chain above the focused control and calls this, so
    /// a highlight anywhere over the control answers the focus the way it already answers the
    /// cursor - and nothing has to be re-authored to make that true.
    /// </summary>
    public interface IGamepadFocusVisual
    {
        void SetGamepadFocused(bool focused);
    }
}
