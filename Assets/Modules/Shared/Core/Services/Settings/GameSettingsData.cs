using System;
using UnityEngine;

namespace Vesolovsky.Core.Services.Settings
{
    /// <summary>
    /// Serializable snapshot of all player settings. Views should edit a clone and pass it to
    /// <see cref="IGameSettingsService.Apply"/> only after the player confirms the changes.
    /// </summary>
    [Serializable]
    public sealed class GameSettingsData
    {
        public const float MIN_MOUSE_SENSITIVITY = 0.01f;
        public const float MAX_MOUSE_SENSITIVITY = 1f;
        public const float DEFAULT_MOUSE_SENSITIVITY = 0.15f;
        public const float DEFAULT_AUTO_SAVE_INTERVAL_SECONDS = 300f;

        // Vertical field of view, in degrees, and it has to stay that way: the game is played
        // looking down at a floor of cards from close up, and a wide angle bends the near edge of
        // the room enough to make judging where a card will land harder than it should be. The
        // default is the angle the camera was framed with in the scene.
        public const float MIN_FIELD_OF_VIEW = 45f;
        public const float MAX_FIELD_OF_VIEW = 90f;
        public const float DEFAULT_FIELD_OF_VIEW = 60f;

        // How many cards one notch of the wheel carries. One is a card a notch, the way the game
        // has always behaved; below that a notch is only part of a card and several are needed to
        // move one, which is what a free-spinning wheel or a trackpad wants.
        public const float MIN_WHEEL_SENSITIVITY = 0.2f;
        public const float MAX_WHEEL_SENSITIVITY = 2f;
        public const float DEFAULT_WHEEL_SENSITIVITY = 1f;

        // How fast the right stick turns the camera, as a fraction of the fastest the game allows
        // (see CameraLookSettings.GamepadDegreesPerSecond). Its own setting rather than a share of
        // the mouse one because the two are not the same measurement at all: a mouse reports how far
        // the hand moved, a stick reports how hard it is being held, so one number cannot serve both.
        public const float MIN_GAMEPAD_SENSITIVITY = 0.1f;
        public const float MAX_GAMEPAD_SENSITIVITY = 1f;
        public const float DEFAULT_GAMEPAD_SENSITIVITY = 0.5f;

        // How far a stick has to leave the middle before the game listens. Worn sticks wander, and
        // a camera that drifts on its own while nobody is touching it is the result.
        public const float MIN_GAMEPAD_DEADZONE = 0.05f;
        public const float MAX_GAMEPAD_DEADZONE = 0.4f;
        public const float DEFAULT_GAMEPAD_DEADZONE = 0.125f;

        /// <summary>
        /// Quality level used as the default on Steam Deck. High Fidelity (the desktop default)
        /// runs 8x MSAA, 4096 shadow maps with 4 cascades and full-resolution SSAO, which the Deck
        /// cannot hold at a stable frame rate. Balanced keeps the same look (soft shadows, SSAO,
        /// HDR, 4x MSAA) at a fraction of the cost, and on a 7" 1280x800 screen the difference is
        /// hard to see.
        /// </summary>
        public const string STEAM_DECK_QUALITY_LEVEL_NAME = "Balanced";

        public float MouseSensitivity;
        public bool InvertMouseX;
        public bool InvertMouseY;

        /// <summary>
        /// Turn the camera by moving the mouse, with no button held.
        ///
        /// Off - the default, and how the game has always played - the room is looked around by
        /// dragging with the right button, and the cursor is the aim. On, the mouse is the camera
        /// the whole time: the pointer is taken away, a crosshair sits in the middle of the screen
        /// and whatever it covers is what a click picks up, which is exactly how a pad plays.
        ///
        /// Keyboard and mouse only. A pad has always worked the second way and has nothing to
        /// switch.
        /// </summary>
        public bool MouseLook;

        public float GamepadSensitivity;
        public bool InvertGamepadX;
        public bool InvertGamepadY;
        public float GamepadDeadzone;
        public bool Vibration;
        public float FieldOfView;
        public float WheelSensitivity;
        public bool AutoSave;
        public float AutoSaveIntervalSeconds;
        public bool ShowHints;

        /// <summary>
        /// Whether card set names are shown in the interface language instead of the English name
        /// printed on the cards themselves.
        ///
        /// Off by default, and deliberately so: the words on the card in the player's hand and the
        /// words on the album's set button are then the same words, which is how a collection is
        /// meant to be read. Turned on, the set button shows only the translation - a player who
        /// does not read English gains a list they can use, and gives up the direct match with the
        /// card. Neither is right for everyone, which is why it is a setting.
        /// </summary>
        public bool TranslateCardSetNames;

        public int QualityLevel;
        public FullScreenMode FullScreenMode;
        public int ResolutionWidth;
        public int ResolutionHeight;
        public int RefreshRate;
        public bool VSync;
        public int FpsLimit;

        public float MasterVolume;
        public float MusicVolume;
        public float SfxVolume;
        public float AmbientVolume;

        public static GameSettingsData CreateDefaults()
        {
            Resolution nativeResolution = Screen.currentResolution;
            int width = nativeResolution.width > 0 ? nativeResolution.width : Mathf.Max(1, Screen.width);
            int height = nativeResolution.height > 0 ? nativeResolution.height : Mathf.Max(1, Screen.height);
            int refreshRate = Mathf.RoundToInt((float)nativeResolution.refreshRateRatio.value);

            return new GameSettingsData
            {
                MouseSensitivity = DEFAULT_MOUSE_SENSITIVITY,
                InvertMouseX = false,
                InvertMouseY = false,

                // Off: holding the right button to look around is what the game has always done,
                // and an option that changes how the camera works should be asked for.
                MouseLook = false,
                GamepadSensitivity = DEFAULT_GAMEPAD_SENSITIVITY,
                InvertGamepadX = false,
                InvertGamepadY = false,
                GamepadDeadzone = DEFAULT_GAMEPAD_DEADZONE,
                Vibration = true,
                FieldOfView = DEFAULT_FIELD_OF_VIEW,
                WheelSensitivity = DEFAULT_WHEEL_SENSITIVITY,
                AutoSave = true,
                AutoSaveIntervalSeconds = DEFAULT_AUTO_SAVE_INTERVAL_SECONDS,
                ShowHints = true,
                // On by default now that the album sorts by the translated name: a player who
                // cannot read English gets a list in their own language, in their own alphabet,
                // and the A-to-Z achievement means the same thing to them as to anyone else. Only
                // a fresh install takes this - an existing player's stored value stands, so
                // nobody's album is reordered by an update.
                TranslateCardSetNames = true,

                QualityLevel = GetDefaultQualityLevel(),
                FullScreenMode = UnityEngine.FullScreenMode.FullScreenWindow,
                ResolutionWidth = width,
                ResolutionHeight = height,
                RefreshRate = Mathf.Max(1, refreshRate),
                VSync = true,
                FpsLimit = -1,

                MasterVolume = 1f,
                MusicVolume = 1f,
                SfxVolume = 1f,
                AmbientVolume = 1f
            };
        }

        /// <summary>
        /// The highest quality level on desktop; the Steam Deck level when running on a Deck.
        /// Only defaults are affected: a player who saved their own choice keeps it.
        /// </summary>
        private static int GetDefaultQualityLevel()
        {
            string[] names = QualitySettings.names;
            int highest = Mathf.Max(0, names.Length - 1);

            if (!SteamDeckDetector.IsSteamDeck)
                return highest;

            int deckLevel = Array.IndexOf(names, STEAM_DECK_QUALITY_LEVEL_NAME);
            return deckLevel >= 0 ? deckLevel : highest;
        }

        /// <summary>
        /// Field-by-field value comparison, used by the settings UI to tell whether a draft still
        /// matches the applied snapshot (i.e. whether there are unsaved changes).
        /// </summary>
        public bool ValueEquals(GameSettingsData other)
        {
            if (other == null)
                return false;

            return Mathf.Approximately(MouseSensitivity, other.MouseSensitivity)
                && InvertMouseX == other.InvertMouseX
                && InvertMouseY == other.InvertMouseY
                && MouseLook == other.MouseLook
                && Mathf.Approximately(GamepadSensitivity, other.GamepadSensitivity)
                && InvertGamepadX == other.InvertGamepadX
                && InvertGamepadY == other.InvertGamepadY
                && Mathf.Approximately(GamepadDeadzone, other.GamepadDeadzone)
                && Vibration == other.Vibration
                && Mathf.Approximately(FieldOfView, other.FieldOfView)
                && Mathf.Approximately(WheelSensitivity, other.WheelSensitivity)
                && AutoSave == other.AutoSave
                && Mathf.Approximately(AutoSaveIntervalSeconds, other.AutoSaveIntervalSeconds)
                && ShowHints == other.ShowHints
                && TranslateCardSetNames == other.TranslateCardSetNames
                && QualityLevel == other.QualityLevel
                && FullScreenMode == other.FullScreenMode
                && ResolutionWidth == other.ResolutionWidth
                && ResolutionHeight == other.ResolutionHeight
                && RefreshRate == other.RefreshRate
                && VSync == other.VSync
                && FpsLimit == other.FpsLimit
                && Mathf.Approximately(MasterVolume, other.MasterVolume)
                && Mathf.Approximately(MusicVolume, other.MusicVolume)
                && Mathf.Approximately(SfxVolume, other.SfxVolume)
                && Mathf.Approximately(AmbientVolume, other.AmbientVolume);
        }

        public GameSettingsData Clone()
        {
            return new GameSettingsData
            {
                MouseSensitivity = MouseSensitivity,
                InvertMouseX = InvertMouseX,
                InvertMouseY = InvertMouseY,
                MouseLook = MouseLook,
                GamepadSensitivity = GamepadSensitivity,
                InvertGamepadX = InvertGamepadX,
                InvertGamepadY = InvertGamepadY,
                GamepadDeadzone = GamepadDeadzone,
                Vibration = Vibration,
                FieldOfView = FieldOfView,
                WheelSensitivity = WheelSensitivity,
                AutoSave = AutoSave,
                AutoSaveIntervalSeconds = AutoSaveIntervalSeconds,
                ShowHints = ShowHints,
                TranslateCardSetNames = TranslateCardSetNames,

                QualityLevel = QualityLevel,
                FullScreenMode = FullScreenMode,
                ResolutionWidth = ResolutionWidth,
                ResolutionHeight = ResolutionHeight,
                RefreshRate = RefreshRate,
                VSync = VSync,
                FpsLimit = FpsLimit,

                MasterVolume = MasterVolume,
                MusicVolume = MusicVolume,
                SfxVolume = SfxVolume,
                AmbientVolume = AmbientVolume
            };
        }
    }
}
