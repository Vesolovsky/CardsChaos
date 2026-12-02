using System;
using UnityEngine;
using UnityEngine.InputSystem;
using Vesolovsky.Core.Services.Settings;
using Zenject;

namespace Vesolovsky.Core.Services.Input
{
    /// <summary>
    /// The moments the pad is allowed to speak. Deliberately few: rumble earns its keep by being
    /// rare, and a controller that buzzes at everything stops meaning anything.
    /// </summary>
    public enum RumbleId
    {
        /// <summary>
        /// Retired. Nothing plays this.
        ///
        /// Picking a card up is the single most common thing a player does in this game - it is
        /// most of what the game *is* - and a buzz on every one of them is the "controller that
        /// buzzes at everything" this list exists to avoid. It was authored barely-there for that
        /// reason, at no weight at all on the heavy motor, and so was among the buzzes nobody could
        /// feel; raising it to where it could be felt is what made it a nuisance. There is no
        /// setting between those two worth having, so it says nothing at all.
        ///
        /// Kept as an entry rather than deleted because this list is the design: "a card coming up
        /// is silent, and only a card refused speaks" is worth being able to read.
        /// </summary>
        CardPicked,

        /// <summary>A card dropped into the slot it belongs in.</summary>
        CardFiled,

        /// <summary>A whole page came together. The rarest of these, and the strongest.</summary>
        PageComplete,

        /// <summary>
        /// The game said no to a move the player committed to: a hand with no room for the card
        /// they reached for, a card filed in a slot it does not belong in, a skill there are no
        /// points for. One id for all of them on purpose - they are one message, and two refusals
        /// that felt different would read as two different things having gone wrong.
        /// </summary>
        Denied,

        /// <summary>A house of cards came down.</summary>
        HouseCollapse,

        /// <summary>Something arrived in the room - a letter, the closing card.</summary>
        Arrival,
    }

    public interface IRumble
    {
        /// <summary>
        /// Buzzes the pad, if the player is on one and has not switched rumble off. Silently does
        /// nothing otherwise, so callers never have to ask which.
        /// </summary>
        void Play(RumbleId id);

        /// <summary>Cuts any buzz immediately. For a scene handing over, or the game pausing.</summary>
        void Stop();
    }

    /// <summary>
    /// Drives the pad's two motors from a small table of one-shot buzzes.
    ///
    /// Each buzz starts at full strength and falls away over its own length, which is what reads as
    /// an impact rather than a vibration; a new one simply replaces whatever was still running,
    /// because two overlapping buzzes on one pair of motors is just a louder buzz and not a second
    /// event the player can pick out.
    ///
    /// Only ever touches the pad the player is actually holding - see
    /// <see cref="ActiveInputScheme.ActiveGamepad"/> - so a second pad, or Steam's XInput emulation
    /// sitting alongside a natively-read controller, is never left buzzing with nobody holding it.
    /// </summary>
    public class Rumble : IRumble, IInitializable, ITickable, IDisposable
    {
        private readonly struct Pattern
        {
            public readonly float Low;
            public readonly float High;
            public readonly float Duration;

            public Pattern(float low, float high, float duration)
            {
                Low = low;
                High = high;
                Duration = duration;
            }
        }

        // Low frequency is the heavy motor - weight and impact. High frequency is the light one -
        // texture and detail. Denied is deliberately all weight and no detail, so a refusal feels
        // blunt next to the crisp tick of a card being picked up.
        //
        // The numbers are higher and the buzzes longer than they read on paper, because a motor is
        // not a speaker. It has to physically spin up: below roughly a fifth of full power it does
        // not turn at all, and anything under about a tenth of a second is over before it has got
        // going. An earlier set of these was tuned as if the pad answered instantly - a tick at a
        // quarter power for fifty milliseconds - and produced no movement whatsoever.
        //
        // A second pass, this time against a player rather than against the theory. Two of these
        // were reliably felt and the rest were not, and the two that were - Denied and
        // HouseCollapse - are exactly the two whose heavy motor is at 0.8 or above and which run
        // for at least 0.18s. So that is the floor now: nothing sits under it, the light motor is
        // never asked to carry a buzz on its own (CardPicked used to have no weight at all, which
        // is why the one event that happens constantly was the one nobody could feel), and the
        // ordering between them is kept - a card picked up is still the lightest thing here and a
        // finished page still the heaviest.
        private static readonly Pattern[] Patterns =
        {
            new Pattern(0.45f, 0.55f, 0.18f), // CardPicked - retired, nothing plays it
            new Pattern(0.80f, 0.60f, 0.22f), // CardFiled
            new Pattern(1.00f, 0.90f, 0.50f), // PageComplete
            new Pattern(0.80f, 0.00f, 0.18f), // Denied
            new Pattern(1.00f, 0.70f, 0.35f), // HouseCollapse
            new Pattern(0.85f, 0.35f, 0.28f), // Arrival
        };

        /// <summary>
        /// How much of a buzz is spent falling away. The rest is held at full, which is the other
        /// half of why the old set was silent: strength was ramped down from the very first frame,
        /// so a short buzz never once asked the motor for its full power.
        /// </summary>
        private const float FallOffFraction = 0.4f;

        private readonly IGameSettingsService _settings;

        private Pattern _current;
        private float _remaining;
        private Gamepad _buzzing;

        [Inject]
        public Rumble([InjectOptional] IGameSettingsService settings = null)
        {
            _settings = settings;
        }

        // No settings service at all (a bare test scene) means rumble is on, the same default the
        // settings themselves carry.
        private bool Enabled => _settings == null || _settings.Current == null || _settings.Current.Vibration;

        public void Initialize()
        {
            ActiveInputScheme.Changed += OnSchemeChanged;
        }

        public void Dispose()
        {
            ActiveInputScheme.Changed -= OnSchemeChanged;
            Stop();
        }

        public void Play(RumbleId id)
        {
            if (!Enabled || !ActiveInputScheme.IsGamepad)
                return;

            int index = (int)id;
            if (index < 0 || index >= Patterns.Length)
            {
                Debug.LogError($"[{nameof(Rumble)}] No pattern for '{id}'.");
                return;
            }

            _current = Patterns[index];
            _remaining = _current.Duration;
        }

        public void Stop()
        {
            _remaining = 0f;

            if (_buzzing == null)
                return;

            // Told to the pad that was actually set going, not to whichever one is current now -
            // a pad unplugged mid-buzz must still be the one that gets the stop, if it is there.
            if (_buzzing.added)
                _buzzing.SetMotorSpeeds(0f, 0f);

            _buzzing = null;
        }

        public void Tick()
        {
            if (_remaining <= 0f)
            {
                if (_buzzing != null)
                    Stop();

                return;
            }

            Gamepad pad = ActiveInputScheme.ActiveGamepad;
            if (pad == null || !pad.added)
            {
                Stop();
                return;
            }

            // A buzz that started on one pad and would finish on another is stopped on the first,
            // so nothing is left running on a controller the player put down.
            if (_buzzing != null && !ReferenceEquals(_buzzing, pad))
                Stop();

            // Unscaled: the pause menu stops the clock, and a buzz that froze mid-way through
            // would sit on the motors until the game came back.
            _remaining -= Time.unscaledDeltaTime;

            // Held at full, then eased off over the last part of its length - an impact that stops
            // rather than a fade that starts the moment it begins.
            float left = _current.Duration > 0f
                ? Mathf.Clamp01(_remaining / _current.Duration)
                : 0f;

            float strength = left >= FallOffFraction ? 1f : left / FallOffFraction;

            _buzzing = pad;
            pad.SetMotorSpeeds(_current.Low * strength, _current.High * strength);
        }

        private void OnSchemeChanged(InputScheme scheme)
        {
            if (scheme != InputScheme.Gamepad)
                Stop();
        }
    }
}
