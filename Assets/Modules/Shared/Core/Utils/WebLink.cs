using Steamworks;
using UnityEngine;
using Vesolovsky.Core.Services.Steam;

namespace Vesolovsky.Core
{
    /// <summary>
    /// Sends the player to a web page - the one place the game decides how.
    ///
    /// Through the Steam overlay when there is one to use, because the alternative on a Steam build
    /// is throwing a fullscreen game into the background to raise a browser behind it. Without Steam
    /// (a direct build, the editor, or a player who has switched the overlay off) it falls back to
    /// the browser, which is then the only way there is.
    /// </summary>
    public static class WebLink
    {
        /// <summary>
        /// Opens the page. An empty url is a no-op with a line in the log rather than a throw: a
        /// link that has not been filled in yet is an authoring state, not a crash.
        /// </summary>
        public static void Open(string url)
        {
            if (string.IsNullOrWhiteSpace(url))
            {
                Debug.LogWarning($"[{nameof(WebLink)}] Asked to open an empty address.");
                return;
            }

            // The static read rather than an injected ISteamService: this is called from components
            // dropped into prefabs that no context is guaranteed to inject, and whether Steam is
            // running is process state anyway.
            if (SteamService.IsRunning && SteamUtils.IsOverlayEnabled())
            {
                SteamFriends.ActivateGameOverlayToWebPage(url);
                return;
            }

            Application.OpenURL(url);
        }
    }
}
