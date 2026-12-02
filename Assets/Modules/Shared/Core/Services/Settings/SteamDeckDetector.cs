using System;
using Steamworks;
using UnityEngine;
using Vesolovsky.Core.Services.Steam;

namespace Vesolovsky.Core.Services.Settings
{
    /// <summary>
    /// Tells whether the game is running on a Steam Deck, so first-launch video defaults can be
    /// picked for its hardware instead of a desktop PC's.
    ///
    /// The game ships as a Windows build and runs on the Deck through Proton, so there is no
    /// platform define to lean on. Two independent signals are checked, either one is enough:
    /// the Steamworks API (authoritative, but only when Steam came up) and the Deck's APU name as
    /// the graphics driver reports it (covers launches where Steam did not initialize).
    ///
    /// The SteamDeck=1 environment variable is deliberately not used: SteamOS sets it on other
    /// SteamOS devices too (e.g. the Steam Machine), which already run the desktop defaults well.
    ///
    /// For testing on a PC, launch with <c>-steamdeck</c> to force the Deck defaults.
    /// The result is computed once and cached for the session.
    /// </summary>
    public static class SteamDeckDetector
    {
        private const string FORCE_COMMAND_LINE_ARG = "-steamdeck";

        // "AMD Custom GPU 0405" is the LCD Deck, "0932" the OLED one; under Proton the Mesa driver
        // name ("RADV VANGOGH") is usually appended. Van Gogh is a Deck-only APU.
        private static readonly string[] DeckGpuNameMarkers = { "VANGOGH", "AMD Custom GPU 0405", "AMD Custom GPU 0932" };

        private static bool? _isSteamDeck;

        public static bool IsSteamDeck => _isSteamDeck ??= Detect();

        private static bool Detect()
        {
            if (HasForceArgument())
            {
                Debug.Log($"[{nameof(SteamDeckDetector)}] Steam Deck defaults forced by {FORCE_COMMAND_LINE_ARG}.");
                return true;
            }

            string reason = DetectReason();
            if (reason == null)
                return false;

            Debug.Log($"[{nameof(SteamDeckDetector)}] Running on Steam Deck ({reason}).");
            return true;
        }

        private static string DetectReason()
        {
            if (IsDeckBySteamApi())
                return "Steamworks";

            if (IsDeckByGpuName())
                return $"GPU '{SystemInfo.graphicsDeviceName}'";

            return null;
        }

        private static bool IsDeckBySteamApi()
        {
            if (!SteamService.IsRunning)
                return false;

            try
            {
                return SteamUtils.IsSteamRunningOnSteamDeck();
            }
            catch (Exception exception)
            {
                Debug.LogWarning($"[{nameof(SteamDeckDetector)}] Steamworks Deck check failed: {exception.Message}");
                return false;
            }
        }

        private static bool IsDeckByGpuName()
        {
            string gpuName = SystemInfo.graphicsDeviceName;
            if (string.IsNullOrEmpty(gpuName))
                return false;

            foreach (string marker in DeckGpuNameMarkers)
            {
                if (gpuName.IndexOf(marker, StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }

            return false;
        }

        private static bool HasForceArgument()
        {
            try
            {
                foreach (string arg in Environment.GetCommandLineArgs())
                {
                    if (string.Equals(arg, FORCE_COMMAND_LINE_ARG, StringComparison.OrdinalIgnoreCase))
                        return true;
                }
            }
            catch (Exception)
            {
                // Some platforms do not expose the command line; nothing to force then.
            }

            return false;
        }
    }
}
