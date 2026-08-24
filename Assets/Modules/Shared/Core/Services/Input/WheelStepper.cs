using UnityEngine;

namespace Vesolovsky.Core.Services.Input
{
    /// <summary>
    /// Turns raw mouse wheel movement into whole card steps.
    ///
    /// Reading the wheel frame by frame and stepping on any movement at all is what made it feel
    /// twitchy: a free-spinning wheel or a precision trackpad sends a stream of small movements
    /// where a notched wheel sends one, and each of those was a whole card. Movement is accumulated
    /// here instead and only whole steps are handed out, so a flick of a free wheel carries the
    /// same number of cards a notch does.
    ///
    /// It also puts both readers of the wheel - the pile out in the room and the fan in the album -
    /// on one rule and one setting, rather than two places each deciding for themselves what a
    /// notch is worth.
    /// </summary>
    public sealed class WheelStepper
    {
        // Anything smaller is noise from a trackpad resting under a finger.
        private const float Epsilon = 0.01f;

        // Windows reports one detent as 120; the other backends report 1. Rather than ask which
        // platform this is, anything far too large to be a single-unit report is read as raw
        // counts and scaled down - both arrive here as "one notch is 1".
        private const float RawNotch = 120f;
        private const float RawThreshold = 10f;

        // A part-finished step is dropped once the wheel has been still this long. Without it, half
        // a notch left over from a flick a minute ago would make the next flick land early.
        private const float IdleReset = 0.4f;

        // More than this in a single frame is a wheel spun hard, and stepping every one of them
        // would stack the same sound on itself. The remainder is kept, so nothing is lost - it
        // simply arrives over the next frames.
        private const int MaxStepsPerFrame = 3;

        private float _accumulated;
        private float _lastMovementTime = float.NegativeInfinity;

        /// <summary>
        /// How many cards to move this frame, positive or negative, given this frame's raw wheel
        /// reading and how many cards the player wants a notch to be worth. Usually 0 or ±1.
        /// </summary>
        public int Read(float rawScroll, float sensitivity)
        {
            if (Mathf.Abs(rawScroll) < Epsilon)
            {
                if (Time.unscaledTime - _lastMovementTime > IdleReset)
                    _accumulated = 0f;

                return 0;
            }

            _lastMovementTime = Time.unscaledTime;

            float notches = Mathf.Abs(rawScroll) >= RawThreshold ? rawScroll / RawNotch : rawScroll;
            _accumulated += notches * Mathf.Max(sensitivity, 0.01f);

            // Truncation towards zero: the whole steps are taken and the fraction is carried, which
            // is what makes several small movements add up to exactly one card.
            int steps = (int)_accumulated;
            if (steps == 0)
                return 0;

            _accumulated -= steps;

            return Mathf.Clamp(steps, -MaxStepsPerFrame, MaxStepsPerFrame);
        }

        /// <summary>
        /// Throws away whatever part-step is being accumulated. For a reader that has just been
        /// handed the wheel, so it does not inherit a step half-built by the last one.
        /// </summary>
        public void Reset() => _accumulated = 0f;
    }
}
