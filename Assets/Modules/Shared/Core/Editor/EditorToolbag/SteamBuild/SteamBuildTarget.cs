using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace Vesolovsky.Core.EditorToolbag.SteamBuild
{
    /// <summary>
    /// Works out which Steam game the open project is, straight from disk, so the same
    /// tool can live in every project without per-project setup.
    ///
    /// Every game has its own folder under ContentBuilder/scripts holding its
    /// app_build_[AppID].vdf. The folder is found by the AppID in the project's
    /// steam_appid.txt first, and by the product name with spaces and special
    /// characters stripped second ("Cards Everywhere!" -> CardsEverywhere). That
    /// stripped name is also the executable name, which has to match the launch
    /// options configured in Steamworks.
    /// </summary>
    public class SteamBuildTarget
    {
        public const string CONTENT_BUILDER_PATH = @"D:\SteamworksSDK\sdk\tools\ContentBuilder";

        public static readonly Regex VERSION_CONSTANT = new Regex(@"(CURRENT_VERSION\s*=\s*"")([^""]*)("")", RegexOptions.Compiled);

        private const string VERSION_SCRIPT_NAME = "BuildVersion.cs";

        private static readonly Regex APP_ID_ENTRY = new Regex(@"""AppID""\s+""(\d+)""", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        public static string ScriptsPath => Path.Combine(CONTENT_BUILDER_PATH, "scripts");
        public static string ContentPath => Path.Combine(CONTENT_BUILDER_PATH, "content");
        public static string OutputPath => Path.Combine(CONTENT_BUILDER_PATH, "output");
        public static string BuilderPath => Path.Combine(CONTENT_BUILDER_PATH, "builder");
        public static string SteamCmdPath => Path.Combine(BuilderPath, "steamcmd.exe");

        public string Error { get; private set; }
        public bool IsValid => Error == null;

        public string ProductName { get; private set; }
        public string ExeName { get; private set; }
        public string AppId { get; private set; }
        public string GameFolderName { get; private set; }
        public string AppBuildVdfPath { get; private set; }
        public string VersionScriptPath { get; private set; }
        public string CurrentVersion { get; private set; }

        public static SteamBuildTarget Resolve()
        {
            var target = new SteamBuildTarget();
            target.Error = target.ResolveInternal();
            return target;
        }

        private string ResolveInternal()
        {
            if (!Directory.Exists(CONTENT_BUILDER_PATH))
            {
                return $"Steamworks ContentBuilder not found at {CONTENT_BUILDER_PATH}. This tool only works on a machine with the Steamworks SDK installed there.";
            }

            if (!File.Exists(SteamCmdPath))
            {
                return $"steamcmd.exe not found at {SteamCmdPath}.";
            }

            if (!Directory.Exists(ScriptsPath))
            {
                return $"Scripts folder not found at {ScriptsPath}.";
            }

            ProductName = PlayerSettings.productName;
            ExeName = ToExeName(ProductName);

            if (string.IsNullOrEmpty(ExeName))
            {
                return $"Product name \"{ProductName}\" has no letters or digits to name the executable after.";
            }

            var projectAppId = ReadProjectAppId();
            var gameFolderError = FindGameFolder(projectAppId);

            if (gameFolderError != null)
            {
                return gameFolderError;
            }

            var appIdMatch = APP_ID_ENTRY.Match(File.ReadAllText(AppBuildVdfPath));

            if (!appIdMatch.Success)
            {
                return $"{AppBuildVdfPath} has no \"AppID\" entry.";
            }

            AppId = appIdMatch.Groups[1].Value;

            return FindVersionScript();
        }

        private string FindGameFolder(string projectAppId)
        {
            var gameFolders = Directory.GetDirectories(ScriptsPath);

            if (projectAppId != null)
            {
                var vdfName = $"app_build_{projectAppId}.vdf";

                foreach (var folder in gameFolders)
                {
                    var vdfPath = Path.Combine(folder, vdfName);

                    if (File.Exists(vdfPath))
                    {
                        GameFolderName = Path.GetFileName(folder);
                        AppBuildVdfPath = vdfPath;
                        return null;
                    }
                }
            }

            var namedFolder = gameFolders.FirstOrDefault(folder => string.Equals(Path.GetFileName(folder), ExeName, StringComparison.OrdinalIgnoreCase));

            if (namedFolder == null)
            {
                var appIdHint = projectAppId != null ? $"app_build_{projectAppId}.vdf in any game folder, or " : "";
                return $"No game folder in {ScriptsPath} matches this project. Looked for {appIdHint}a folder named {ExeName}.";
            }

            // GetFiles matches "*.vdf" against the first three characters of the extension,
            // so backups like app_build_1.vdf.bak have to be filtered out by hand.
            var appBuildFiles = Directory.GetFiles(namedFolder, "app_build_*.vdf")
                .Where(path => string.Equals(Path.GetExtension(path), ".vdf", StringComparison.OrdinalIgnoreCase))
                .ToArray();

            if (appBuildFiles.Length != 1)
            {
                return $"Expected exactly one app_build_*.vdf in {namedFolder}, found {appBuildFiles.Length}.";
            }

            GameFolderName = Path.GetFileName(namedFolder);
            AppBuildVdfPath = appBuildFiles[0];
            return null;
        }

        public static string[] FindVersionScripts()
        {
            return AssetDatabase.FindAssets("BuildVersion t:MonoScript", new[] { "Assets" })
                .Select(AssetDatabase.GUIDToAssetPath)
                .Where(path => Path.GetFileName(path) == VERSION_SCRIPT_NAME)
                .Where(path => VERSION_CONSTANT.IsMatch(File.ReadAllText(path)))
                .ToArray();
        }

        private string FindVersionScript()
        {
            var candidates = FindVersionScripts();

            if (candidates.Length != 1)
            {
                return $"Expected exactly one {VERSION_SCRIPT_NAME} with a CURRENT_VERSION constant under Assets, found {candidates.Length}.";
            }

            VersionScriptPath = candidates[0];
            CurrentVersion = VERSION_CONSTANT.Match(File.ReadAllText(VersionScriptPath)).Groups[2].Value;
            return null;
        }

        private static string ReadProjectAppId()
        {
            var path = Path.Combine(Directory.GetParent(Application.dataPath).FullName, "steam_appid.txt");

            if (!File.Exists(path))
            {
                return null;
            }

            var appId = File.ReadAllText(path).Trim();
            return appId.Length > 0 && appId.All(char.IsDigit) ? appId : null;
        }

        /// <summary>
        /// "Must be Feng Shui" -> MustBeFengShui, "Cards Everywhere!" -> CardsEverywhere.
        /// </summary>
        public static string ToExeName(string productName)
        {
            var exeName = new StringBuilder();

            foreach (var word in productName.Split((char[])null, StringSplitOptions.RemoveEmptyEntries))
            {
                var characters = word.Where(character => character < 128 && char.IsLetterOrDigit(character)).ToArray();

                if (characters.Length == 0)
                {
                    continue;
                }

                exeName.Append(char.ToUpperInvariant(characters[0]));
                exeName.Append(characters, 1, characters.Length - 1);
            }

            return exeName.ToString();
        }

        public static bool TryBumpVersion(string version, out string bumpedVersion)
        {
            if (decimal.TryParse(version, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value))
            {
                bumpedVersion = (value + 0.01m).ToString("0.00", CultureInfo.InvariantCulture);
                return true;
            }

            bumpedVersion = null;
            return false;
        }
    }
}
