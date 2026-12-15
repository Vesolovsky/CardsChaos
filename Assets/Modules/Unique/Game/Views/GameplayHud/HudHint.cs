using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using PrimeTween;
using RoboRyanTron.SearchableEnum;
using TMPro;
using UnityEngine;
using Vesolovsky.Core.Localization;
using Vesolovsky.Game.Localization;
using Vesolovsky.Core.UISystem.UIComponents;
using Vesolovsky.Core.Services.Input;
using UnityEngine.UI;

namespace Vesolovsky.Game.Views.GameplayHud
{
    /// <summary>
    /// The one place HUD hints appear. Each hint is authored once - its words, an optional icon,
    /// optionally which key to name inside its text, and its own timing - under a <see cref="HintId"/>;
    /// the rest of the HUD raises a hint by that id and this shows it.
    ///
    /// Hints queue: raised one after another they play one after another, each fading in, holding
    /// for its own time, and fading out before the next takes the stage. Timing is per hint, so a
    /// "how to" can linger while a "ready" flashes by, and a hint can wait before it first shows.
    ///
    /// A hint is either a one-time teaching nudge - shown at most once a scene - or a recurring one
    /// that may play again each time it is raised (a letter arriving, a task being finished).
    /// Either way the same hint is never queued twice at once.
    /// </summary>
    [AddComponentMenu("CardsChaos/HUD/Hud Hint")]
    public class HudHint : MonoBehaviour
    {
        /// <summary>One authored hint: what it reads, an optional key and icon, and its own timing.</summary>
        [Serializable]
        public class HintDefinition
        {
            [Tooltip("The id the code raises this hint by.")]
            public HintId Id;

            [Tooltip("What the hint reads. Rich text is fine, so an inline <sprite> icon can sit " +
                     "right in it. Put {0} where a key should go and set Action Name below.")]
            [TextArea]
            public string Text;

            [Tooltip("Optional. What the hint reads while the player is on a gamepad. Only needed " +
                     "for a hint whose wording is about the mouse or keyboard itself - \"scroll " +
                     "the mouse wheel\" - which no {0} can rescue. Left empty, Text is used for " +
                     "both, which is right for every hint that names its key through {0}.")]
            [TextArea]
            public string TextGamepad;

            [Tooltip("Optional. A smaller second line under Text, shown only on keyboard and " +
                     "mouse - never on a pad. For pointing a mouse player at a setting that " +
                     "changes what the hint just taught (the camera hint names the mouse-look " +
                     "option). Plain words, no {0}: it is translated on its own, so adding one " +
                     "never changes Text's lookup.")]
            [TextArea]
            public string KeyboardNote;

            [Tooltip("Optional. A GameInputActions name whose current key is written into the {0} " +
                     "of Text - e.g. Throw. Leave empty for a hint that names no key.")]
            public string ActionName;

            [Tooltip("Optional. A second action, written into the {1} of Text. For a hint that " +
                     "names a pair rather than a single control - the two shoulder buttons that " +
                     "carry a card against the hand, say, which read as the two buttons themselves " +
                     "rather than as the words \"the shoulder buttons\".")]
            public string SecondActionName;

            [Tooltip("Optional. A third, written into the {2} of Text. Mostly for a hint whose " +
                     "keyboard line and gamepad line want different pictures - the keyboard one " +
                     "takes {2} and leaves {0} and {1} to the pad.")]
            public string ThirdActionName;

            [Tooltip("Optional. Shown in the icon slot beside the text; the slot is hidden for " +
                     "hints with none. An inline <sprite> in Text is the other way to carry an icon.")]
            public Sprite Icon;

            [Tooltip("Optional. Replaces Icon while the player is on a gamepad. A hint carrying a " +
                     "picture of a mouse wants no picture at all on a pad, so leaving this empty " +
                     "hides the icon rather than falling back to the mouse one.")]
            public Sprite IconGamepad;

            [Tooltip("Seconds to wait before the session's first hint fades in, so the scene can " +
                     "settle before the very first nudge. Only the first one waits: every hint " +
                     "after it follows the one before by Gap Duration alone, so two start-of-" +
                     "session hints play back to back instead of the second holding itself off. " +
                     "Worth setting on any hint that could come up first - which one that is " +
                     "depends on the player's settings.")]
            public float StartDelay;

            [Tooltip("Seconds the hint holds fully shown before it fades out. Per hint - a 'how to' " +
                     "can dwell while a quick 'ready' passes by.")]
            public float HoldDuration = 3.5f;

            [Tooltip("On for a one-time teaching nudge, shown at most once a scene; off for a hint " +
                     "that may recur, like a letter arriving or a task being finished.")]
            public bool OneTime = true;

            [Tooltip("On (the default) for a hint the 'Show hints' setting can silence - the teaching " +
                     "nudges. Off for a hint that must always show whatever the setting says, like a " +
                     "letter arriving or a task being finished.")]
            public bool Disableable = true;

            [Tooltip("On for a hint that matters more than the rest: it breathes gently the whole " +
                     "time it is up, which catches the eye of a player looking somewhere else. " +
                     "Use it sparingly - if every hint pulses, none of them stands out.")]
            public bool Important;
        }

        [Header("Display")]
        [Tooltip("Faded as one to show and hide the whole hint.")]
        [SerializeField] private CanvasGroup group;

        [SerializeField] private TMP_Text text;

        [Tooltip("Optional icon shown beside the text. Switched off for hints that carry none.")]
        [SerializeField] private Image icon;

        [Header("Hints")]
        [Tooltip("Every hint the HUD can raise, one entry per id.")]
        [SerializeField] private List<HintDefinition> hints = new List<HintDefinition>();

        [Header("Keyboard note")]
        [Tooltip("How big a hint's Keyboard Note line is next to the main line.")]
        [SerializeField, Range(0.4f, 1f)] private float keyboardNoteScale = 0.7f;

        [Tooltip("Seconds added to a hint's hold while its Keyboard Note is showing - a second " +
                 "line needs a moment longer to read. A pad never sees the note and never waits.")]
        [SerializeField, Min(0f)] private float keyboardNoteExtraHold = 2f;

        [Header("Fade")]
        [SerializeField] private float fadeInDuration = 0.4f;
        [SerializeField] private float fadeOutDuration = 0.5f;

        [Tooltip("Quiet gap between one hint fading out and the next fading in.")]
        [SerializeField] private float gapDuration = 0.3f;

        [Header("Important hints")]
        [Tooltip("What an important hint pulses. Left empty it pulses the whole hint - whatever " +
                 "object the CanvasGroup above is on.")]
        [SerializeField] private RectTransform pulseTarget;

        [Tooltip("How far an important hint swells at the top of its breath. Small: this is meant " +
                 "to be caught at the edge of vision, not to wave at the player.")]
        [SerializeField, Min(1f)] private float pulseScale = 1.05f;

        [Tooltip("Seconds for one half of the pulse - out, then back. Slow enough to read as " +
                 "breathing rather than as a flicker.")]
        [SerializeField, Min(0f)] private float pulseDuration = 0.6f;

        [SerializeField, SearchableEnum] private Ease pulseEase = Ease.InOutSine;

        private readonly Queue<HintDefinition> _queue = new Queue<HintDefinition>();

        // One-time hints already shown this scene, so they are never shown again.
        private readonly HashSet<HintId> _seen = new HashSet<HintId>();

        // Hints queued or on screen right now, so the same one is never lined up twice at once -
        // for a recurring hint this is the only guard, since it is not tracked in _seen.
        private readonly HashSet<HintId> _pending = new HashSet<HintId>();

        private Func<string, string> _keyDisplayResolver;
        private bool _running;
        private bool _enabled = true;
        private bool _teachingEnabled = true;

        // Whether something drawn over the HUD is asking the hint to stay out of sight. NonSerialized
        // for the same reason as the tween handles below: it is a moment, not a setting, and has no
        // business surviving an edit-to-play reload.
        [NonSerialized] private bool _suppressed;

        // Whether the session's first nudge has already played, so that only it waits out a
        // StartDelay. NonSerialized for the same reason as the rest here.
        [NonSerialized] private bool _settled;

        // NonSerialized because Unity keeps private fields across an edit-to-play domain reload,
        // and a live tween handle and a scale captured in a previous play session have no business
        // surviving into the next one.
        [NonSerialized] private Tween _pulse;
        [NonSerialized] private Vector3 _pulseRestScale = Vector3.one;
        [NonSerialized] private bool _pulseRestCaptured;

        /// <summary>
        /// Wires the way to turn an action name into its current key label, so a hint that names a
        /// key reads right and follows a rebind. Also parks the display hidden. Optional resolver -
        /// without it a hint that names a key just shows its text with the placeholder unfilled.
        /// </summary>
        public void Initialize(Func<string, string> keyDisplayResolver)
        {
            _keyDisplayResolver = keyDisplayResolver;

            if (group != null)
                group.alpha = 0f;

            SetIcon(null);
        }

        /// <summary>
        /// Turns hints on or off - the "Show hints" setting drives this. Turned off, nothing is
        /// raised and anything still queued is dropped; a hint already on screen fades out on its
        /// own as the queue stops feeding it. A one-time hint refused while off is not marked seen,
        /// so it can still teach its lesson if hints are turned back on and it is raised again.
        /// </summary>
        /// <summary>
        /// Puts the hint out of sight while something is drawn over the HUD - the wheel, which covers
        /// the same middle of the screen and would otherwise have two sentences on top of each other.
        ///
        /// Only the drawing: the queue, the timers and the one-time record are all left alone, so a
        /// hint that was up comes back when the wheel goes and a hint that was waiting still gets its
        /// turn. Deliberately NOT <see cref="SetEnabled"/>, which is the player's own "show hints"
        /// setting and drops queued hints on the floor - a hint dropped that way has already been
        /// written down as seen, so it would be spent without ever being read.
        /// </summary>
        public void SetSuppressed(bool suppressed) => _suppressed = suppressed;

        /// <summary>
        /// Turns the teaching nudges on or off for this scene - the one-time, disable-able hints
        /// that explain the controls: turning the camera, opening the album or the wheel, throwing,
        /// cycling the hand, filing a duplicate. A later level turns them off, because the player
        /// already learnt all of it in the first one.
        ///
        /// Everything else still plays: a letter arriving, a task finished, a card the box refuses
        /// - those are news about this room, not lessons. Set before the first hint is raised; a
        /// teaching hint already waiting is dropped too, so the order of the calls does not matter.
        /// </summary>
        public void SetTeachingEnabled(bool enabled)
        {
            _teachingEnabled = enabled;

            if (_teachingEnabled)
                return;

            var kept = new Queue<HintDefinition>();
            foreach (HintDefinition definition in _queue)
            {
                if (IsTeaching(definition))
                    _pending.Remove(definition.Id);
                else
                    kept.Enqueue(definition);
            }

            _queue.Clear();
            foreach (HintDefinition definition in kept)
                _queue.Enqueue(definition);
        }

        /// <summary>
        /// A hint that teaches a control: shown once, and silenced by "Show hints". The recurring
        /// and always-on hints are the room telling the player something has happened.
        /// </summary>
        private static bool IsTeaching(HintDefinition definition) =>
            definition.OneTime && definition.Disableable;

        // Held down here rather than by cancelling the fade, because the fade owns this alpha and two
        // things writing one value is the bug this avoids. The tween goes on running underneath and
        // takes the alpha back the moment the suppression lifts, at whatever point of its own it has
        // reached by then - which is exactly where the hint should be.
        private void LateUpdate()
        {
            if (_suppressed && group != null && group.alpha != 0f)
                group.alpha = 0f;
        }

        public void SetEnabled(bool enabled)
        {
            _enabled = enabled;

            if (_enabled)
                return;

            // Turning hints off drops the disable-able ones still waiting, but keeps any always-on
            // hint (Disableable == false, e.g. "New letter arrived") queued so it still plays.
            var kept = new Queue<HintDefinition>();
            foreach (HintDefinition definition in _queue)
            {
                if (definition.Disableable)
                    _pending.Remove(definition.Id);
                else
                    kept.Enqueue(definition);
            }

            _queue.Clear();
            foreach (HintDefinition definition in kept)
                _queue.Enqueue(definition);
        }

        /// <summary>
        /// Raises a hint. It joins the back of the queue and plays once it reaches the front. A
        /// one-time hint that has already been shown this scene does nothing; any hint already
        /// queued or on screen does nothing, so a burst never stacks the same hint up. With hints
        /// turned off nothing is raised at all.
        /// </summary>
        public void Show(HintId id)
        {
            // Raised while the scene is being torn down - the hand emptying as the room unloads,
            // say - after this has already been destroyed. There is nothing left to show it on,
            // and reaching for destroyCancellationToken below would throw.
            if (this == null)
                return;

            HintDefinition definition = Find(id);
            if (definition == null)
            {
                Debug.LogWarning($"[{nameof(HudHint)}] No hint is authored for id '{id}'.", this);
                return;
            }

            // A disable-able hint is silenced while "Show hints" is off; an always-on hint ignores
            // the setting and plays regardless.
            if (!_enabled && definition.Disableable)
                return;

            // A later level does not teach the controls again.
            if (!_teachingEnabled && IsTeaching(definition))
                return;

            if (definition.OneTime && _seen.Contains(id))
                return;

            // Already waiting or showing - do not line it up a second time.
            if (!_pending.Add(id))
                return;

            if (definition.OneTime)
                _seen.Add(id);

            _queue.Enqueue(definition);

            if (!_running)
                RunAsync(destroyCancellationToken).Forget();
        }

        private async UniTaskVoid RunAsync(CancellationToken ct)
        {
            _running = true;

            try
            {
                while (_queue.Count > 0)
                {
                    HintDefinition definition = _queue.Dequeue();
                    await PlayAsync(definition, ct);

                    // Off the pending list only once it has finished, so a recurring hint can be
                    // raised again for its next turn but never while this one is still up.
                    _pending.Remove(definition.Id);

                    if (_queue.Count > 0 && gapDuration > 0f)
                        await UniTask.Delay(TimeSpan.FromSeconds(gapDuration), cancellationToken: ct);
                }
            }
            catch (OperationCanceledException)
            {
                // The scene went away mid-hint; nothing to clean up.
            }
            finally
            {
                _running = false;
            }
        }

        private async UniTask PlayAsync(HintDefinition definition, CancellationToken ct)
        {
            // The settle belongs to the session's first nudge and to nothing after it. Which hint
            // that turns out to be is up to the player: the camera line for most, the wheel line
            // for someone with mouse look on, who never sees the camera one. Once the first has
            // played, the rest follow it by the queue's gap alone - a second start-of-session hint
            // sitting out its own delay here reads as the HUD having simply gone quiet.
            //
            // The wait is spent hidden, so nothing of the previous hint lingers during it.
            if (!_settled)
            {
                _settled = true;

                if (definition.StartDelay > 0f)
                    await UniTask.Delay(TimeSpan.FromSeconds(definition.StartDelay), cancellationToken: ct);
            }

            // Decided once, as the hint goes up, so the words on screen and the time they are
            // given always agree.
            string note = KeyboardNoteFor(definition);
            Apply(definition, note);

            if (group == null)
                return;

            await Tween.Alpha(group, 1f, fadeInDuration).WithCancellation(ct);

            try
            {
                if (definition.Important)
                    StartPulse();

                float hold = definition.HoldDuration + (note != null ? keyboardNoteExtraHold : 0f);
                if (hold > 0f)
                    await UniTask.Delay(TimeSpan.FromSeconds(hold), cancellationToken: ct);

                // The pulse is deliberately still running through the fade: stopping it first
                // would snap the hint back to size in full view, and the snap is the one part of
                // a breath nobody should see. Behind a finished fade it costs nothing.
                await Tween.Alpha(group, 0f, fadeOutDuration).WithCancellation(ct);
            }
            finally
            {
                StopPulse();
            }
        }

        /// <summary>
        /// Sets an important hint breathing. Infinite rather than a fixed number of beats: the
        /// hint holds for as long as it was authored to, and the pulse belongs to that whole time
        /// rather than to a count of its own.
        /// </summary>
        private void StartPulse()
        {
            Transform target = PulseTarget;
            if (target == null || pulseScale <= 1f || pulseDuration <= 0f)
                return;

            // Captured while the hint is at rest, then restored before any re-trigger, so a pulse
            // interrupted mid-breath never leaves the hint stuck a little large.
            StopPulse();

            if (!_pulseRestCaptured)
            {
                _pulseRestScale = target.localScale;
                _pulseRestCaptured = true;
            }

            _pulse = Tween.Scale(target, _pulseRestScale * pulseScale, pulseDuration, pulseEase,
                cycles: -1, cycleMode: CycleMode.Yoyo);
        }

        private void StopPulse()
        {
            if (_pulse.isAlive)
                _pulse.Stop();

            // Also reached from PlayAsync's finally when the scene unloads mid-hint and the wait is
            // cancelled. By then this object is destroyed, there is no scale left to put back, and
            // reading its transform would throw - turning a quiet cancel into an error.
            if (!_pulseRestCaptured || this == null)
                return;

            Transform target = PulseTarget;
            if (target != null)
                target.localScale = _pulseRestScale;
        }

        private void OnDestroy()
        {
            // The pulse loops forever; never leave it running on a hint that is gone.
            if (_pulse.isAlive)
                _pulse.Stop();
        }

        /// <summary>
        /// What breathes. The authored target when there is one, otherwise the object the hint is
        /// faded by - which is the hint as a whole, icon and words together.
        /// </summary>
        private Transform PulseTarget
        {
            get
            {
                if (pulseTarget != null)
                    return pulseTarget;

                return group != null ? group.transform : transform;
            }
        }

        private void Apply(HintDefinition definition, string note)
        {
            string line = Compose(definition);

            // Added after the key is written in, never before: the note is plain words, and keeping
            // it out of string.Format means a stray brace in it can never take the hint down.
            if (note != null)
                line += $"\n<size={Mathf.RoundToInt(keyboardNoteScale * 100f)}%>{note}</size>";

            GlyphText.Write(text, line);

            SetIcon(IconFor(definition));
        }

        /// <summary>
        /// The translated note shown under a hint on keyboard and mouse, or null - on a pad, or for a
        /// hint that has none. Looked up by its own English, apart from Text, so giving a hint a note
        /// never changes the key its main line is found by. Trimmed, because the lookup is an exact
        /// match and a stray newline pasted into the field would miss it in every language.
        /// </summary>
        private static string KeyboardNoteFor(HintDefinition definition)
        {
            if (ActiveInputScheme.IsGamepad || string.IsNullOrWhiteSpace(definition.KeyboardNote))
                return null;

            return LocalizedText.Get(definition.KeyboardNote.Trim());
        }

        /// <summary>
        /// A hint carrying a picture of a mouse has nothing to say to a player on a pad, so an
        /// icon authored for one kind of hardware is dropped rather than shown on the other. A hint
        /// with no gamepad icon simply loses its icon there.
        /// </summary>
        private static Sprite IconFor(HintDefinition definition)
        {
            return ActiveInputScheme.IsGamepad ? definition.IconGamepad : definition.Icon;
        }

        private string Compose(HintDefinition definition)
        {
            // Most hints name their key through {0} and read correctly on either kind of hardware
            // once that is filled in. The few whose wording is about the device itself - scrolling
            // a wheel, holding a mouse button - carry a second line for the pad.
            string body = ActiveInputScheme.IsGamepad
                          && !string.IsNullOrWhiteSpace(definition.TextGamepad)
                ? definition.TextGamepad
                : definition.Text ?? string.Empty;

            // Translated before the key is written in, never after: the table holds the sentence
            // with its {0} still in it, and a line with a key already substituted matches nothing.
            body = LocalizedText.Get(body);

            if (_keyDisplayResolver == null)
                return body;

            string first = Resolve(definition.ActionName);
            string second = Resolve(definition.SecondActionName);
            string third = Resolve(definition.ThirdActionName);

            // Both are always passed, whichever the line asks for - a line with no placeholder at
            // all comes back unchanged, and one naming a pair fills in both without the two texts
            // having to agree on how many they use. Guarded because a stray brace in an authored
            // line would otherwise take the hint down with it.
            try
            {
                return string.Format(body, first, second, third);
            }
            catch (FormatException exception)
            {
                Debug.LogError(
                    $"[{nameof(HudHint)}] Hint '{definition.Id}' has a line the key cannot be " +
                    $"written into: {exception.Message}", this);

                return body;
            }
        }

        /// <summary>
        /// What to write into one of the placeholders.
        ///
        /// Normally the name of an action, whose current binding is looked up and drawn. Prefixed
        /// with "glyph:" it is handed straight to the glyph table instead, which lets a line ask
        /// for a picture that is not a binding at all: the right mouse button being dragged to
        /// turn the camera is a gesture rather than a button, and there is no action to name for
        /// it - but there is a picture of it.
        ///
        /// A binding path works there too, so "glyph:&lt;Gamepad&gt;/rightStick" draws the stick
        /// without going through an action.
        /// </summary>
        private string Resolve(string actionName)
        {
            if (string.IsNullOrEmpty(actionName))
                return string.Empty;

            const string glyphPrefix = "glyph:";

            if (actionName.StartsWith(glyphPrefix, StringComparison.OrdinalIgnoreCase))
                return GamepadGlyphs.Format(actionName.Substring(glyphPrefix.Length));

            return _keyDisplayResolver(actionName);
        }

        private void SetIcon(Sprite sprite)
        {
            if (icon == null)
                return;

            icon.sprite = sprite;
            icon.enabled = sprite != null;
        }

        private HintDefinition Find(HintId id)
        {
            foreach (HintDefinition definition in hints)
            {
                if (definition != null && definition.Id == id)
                    return definition;
            }

            return null;
        }
    }
}
