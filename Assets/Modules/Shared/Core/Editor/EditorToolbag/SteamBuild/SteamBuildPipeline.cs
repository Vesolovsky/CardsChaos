using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.Compilation;
using Debug = UnityEngine.Debug;

namespace Vesolovsky.Core.EditorToolbag.SteamBuild
{
    /// <summary>
    /// Build &amp; upload in steps: write the new version, build into ContentBuilder/content,
    /// strip the DoNotShip folders, stamp the app_build vdf, then hand over to steamcmd.
    ///
    /// The version is a const in BuildVersion.cs, so the player has to be built from
    /// recompiled scripts. Writing the file triggers a domain reload that wipes every
    /// static, which is why the pending step lives in SessionState and is picked up
    /// again by the InitializeOnLoad constructor on the other side of the reload.
    ///
    /// steamcmd runs in its own console window rather than in the background because
    /// it asks for the password and a Steam Guard code whenever the cached login expires.
    /// </summary>
    [InitializeOnLoad]
    public static class SteamBuildPipeline
    {
        private const string LOG_PREFIX = "[SteamBuild]";

        private const string STATE_KEY = "Vesolovsky.SteamBuild.State";
        private const string STATE_WAITING_FOR_COMPILE = "WaitingForCompile";
        private const string STATE_BUILDING = "Building";

        private const string NEW_VERSION_KEY = "Vesolovsky.SteamBuild.NewVersion";
        private const string PREVIOUS_VERSION_KEY = "Vesolovsky.SteamBuild.PreviousVersion";
        private const string PREVIOUS_BUNDLE_VERSION_KEY = "Vesolovsky.SteamBuild.PreviousBundleVersion";
        private const string STATUS_KEY = "Vesolovsky.SteamBuild.Status";
        private const string STATUS_IS_ERROR_KEY = "Vesolovsky.SteamBuild.StatusIsError";

        private const string DELETE_DO_NOT_SHIP_PREF = "Vesolovsky.SteamBuild.DeleteDoNotShip";
        private const string STEAM_LOGIN_PREF = "Vesolovsky.SteamBuild.SteamLogin";

        private static readonly Regex STEAM_LOGIN_FORMAT = new Regex(@"^[A-Za-z0-9_]+$", RegexOptions.Compiled);

        private static bool _compilationHadErrors;

        public static bool DeleteDoNotShip
        {
            get => EditorPrefs.GetBool(DELETE_DO_NOT_SHIP_PREF, true);
            set => EditorPrefs.SetBool(DELETE_DO_NOT_SHIP_PREF, value);
        }

        public static string SteamLogin
        {
            get => EditorPrefs.GetString(STEAM_LOGIN_PREF, "");
            set => EditorPrefs.SetString(STEAM_LOGIN_PREF, value.Trim());
        }

        public static bool IsSteamLoginValid => STEAM_LOGIN_FORMAT.IsMatch(SteamLogin);

        public static bool IsRunning => SessionState.GetString(STATE_KEY, "") != "";
        public static string Status => SessionState.GetString(STATUS_KEY, "");
        public static bool StatusIsError => SessionState.GetBool(STATUS_IS_ERROR_KEY, false);

        static SteamBuildPipeline()
        {
            if (SessionState.GetString(STATE_KEY, "") == STATE_WAITING_FOR_COMPILE)
            {
                EditorApplication.delayCall += ContinueAfterCompile;
            }
        }

        public static void Start(SteamBuildTarget target, string newVersion)
        {
            if (IsRunning)
            {
                return;
            }

            SessionState.SetString(NEW_VERSION_KEY, newVersion);
            SessionState.SetString(PREVIOUS_VERSION_KEY, target.CurrentVersion);
            SessionState.SetString(PREVIOUS_BUNDLE_VERSION_KEY, PlayerSettings.bundleVersion);

            if (newVersion == target.CurrentVersion)
            {
                // Nothing to recompile, so no reload is coming to continue from.
                PlayerSettings.bundleVersion = newVersion;
                SetStatus($"Building v{newVersion}...", false);
                SessionState.SetString(STATE_KEY, STATE_BUILDING);
                EditorApplication.delayCall += Build;
                return;
            }

            SetStatus($"Setting version to v{newVersion} and recompiling...", false);
            SessionState.SetString(STATE_KEY, STATE_WAITING_FOR_COMPILE);

            _compilationHadErrors = false;
            CompilationPipeline.assemblyCompilationFinished += OnAssemblyCompilationFinished;
            CompilationPipeline.compilationFinished += OnCompilationFinished;

            WriteVersion(target.VersionScriptPath, newVersion, newVersion);
        }

        /// <summary>
        /// Escape hatch for a pipeline stuck waiting on a reload that never came.
        /// </summary>
        public static void Reset()
        {
            CompilationPipeline.assemblyCompilationFinished -= OnAssemblyCompilationFinished;
            CompilationPipeline.compilationFinished -= OnCompilationFinished;
            SessionState.EraseString(STATE_KEY);
            SetStatus("Reset. The version in BuildVersion.cs was left as it is.", false);
        }

        private static void OnAssemblyCompilationFinished(string assembly, CompilerMessage[] messages)
        {
            _compilationHadErrors |= messages.Any(message => message.type == CompilerMessageType.Error);
        }

        private static void OnCompilationFinished(object _)
        {
            CompilationPipeline.assemblyCompilationFinished -= OnAssemblyCompilationFinished;
            CompilationPipeline.compilationFinished -= OnCompilationFinished;

            // On success the domain reloads right after this and the static constructor
            // carries on. On errors there is no reload, so this is the last chance to react.
            if (_compilationHadErrors)
            {
                Fail("Scripts failed to compile after changing the version. Nothing was built.", true);
            }
        }

        private static void ContinueAfterCompile()
        {
            if (EditorApplication.isCompiling || EditorApplication.isUpdating)
            {
                EditorApplication.delayCall += ContinueAfterCompile;
                return;
            }

            SessionState.SetString(STATE_KEY, STATE_BUILDING);
            Build();
        }

        private static void Build()
        {
            var target = SteamBuildTarget.Resolve();

            if (!target.IsValid)
            {
                Fail(target.Error, true);
                return;
            }

            var version = SessionState.GetString(NEW_VERSION_KEY, "");

            if (target.CurrentVersion != version)
            {
                Fail($"{target.VersionScriptPath} holds v{target.CurrentVersion}, expected v{version}.", true);
                return;
            }

            var scenes = EditorBuildSettings.scenes.Where(scene => scene.enabled).Select(scene => scene.path).ToArray();

            if (scenes.Length == 0)
            {
                Fail("No scenes are enabled in Build Settings.", true);
                return;
            }

            SetStatus($"Building v{version}...", false);

            try
            {
                ClearContentFolder();

                var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
                {
                    scenes = scenes,
                    locationPathName = Path.Combine(SteamBuildTarget.ContentPath, target.ExeName + ".exe"),
                    target = BuildTarget.StandaloneWindows64,
                    targetGroup = BuildTargetGroup.Standalone,
                    options = BuildOptions.None,
                });

                if (report.summary.result != BuildResult.Succeeded)
                {
                    Fail($"Build {report.summary.result.ToString().ToLowerInvariant()} with {report.summary.totalErrors} error(s). Check the console. Nothing was uploaded.", true);
                    return;
                }
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                Fail($"Build failed: {exception.Message}", true);
                return;
            }

            // From here on the content folder holds a finished build of the new version,
            // so failures keep the version and can be finished by hand.
            try
            {
                if (DeleteDoNotShip)
                {
                    DeleteDoNotShipFolders();
                }

                UpdateAppBuildVdf(target.AppBuildVdfPath, version);
                LaunchSteamCmd(target);
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                Fail($"v{version} was built into {SteamBuildTarget.ContentPath}, but the upload could not be started: {exception.Message}", false);
                return;
            }

            SessionState.EraseString(STATE_KEY);
            SetStatus($"v{version} built. Upload of {target.ProductName} is running in the steamcmd window.", false);
            Debug.Log($"{LOG_PREFIX} v{version} built into {SteamBuildTarget.ContentPath}, steamcmd started for AppID {target.AppId}.");
        }

        private static void Fail(string message, bool revertVersion)
        {
            SessionState.EraseString(STATE_KEY);

            if (revertVersion)
            {
                RevertVersion();
            }

            SetStatus(message, true);
            Debug.LogError($"{LOG_PREFIX} {message}");
            EditorUtility.DisplayDialog("Steam Build failed", message, "OK");
        }

        private static void RevertVersion()
        {
            var newVersion = SessionState.GetString(NEW_VERSION_KEY, "");
            var previousVersion = SessionState.GetString(PREVIOUS_VERSION_KEY, "");
            var previousBundleVersion = SessionState.GetString(PREVIOUS_BUNDLE_VERSION_KEY, "");
            var scriptPath = SteamBuildTarget.FindVersionScripts().FirstOrDefault();

            if (scriptPath == null || previousVersion == "" || previousVersion == newVersion)
            {
                PlayerSettings.bundleVersion = previousBundleVersion;
                return;
            }

            var match = SteamBuildTarget.VERSION_CONSTANT.Match(File.ReadAllText(scriptPath));

            if (match.Success && match.Groups[2].Value == newVersion)
            {
                WriteVersion(scriptPath, previousVersion, previousBundleVersion);
            }
        }

        private static void WriteVersion(string scriptPath, string version, string bundleVersion)
        {
            var source = ReadText(scriptPath, out var encoding);
            var updatedSource = SteamBuildTarget.VERSION_CONSTANT.Replace(source, match => match.Groups[1].Value + version + match.Groups[3].Value, 1);
            File.WriteAllText(scriptPath, updatedSource, encoding);

            PlayerSettings.bundleVersion = bundleVersion;
            AssetDatabase.SaveAssets();
            AssetDatabase.ImportAsset(scriptPath, ImportAssetOptions.ForceUpdate);
        }

        private static void ClearContentFolder()
        {
            var content = new DirectoryInfo(SteamBuildTarget.ContentPath);

            if (!content.Exists)
            {
                content.Create();
                return;
            }

            // Read-only files would make Delete throw halfway through.
            foreach (var file in content.EnumerateFiles("*", SearchOption.AllDirectories))
            {
                file.Attributes = FileAttributes.Normal;
            }

            foreach (var file in content.GetFiles())
            {
                file.Delete();
            }

            foreach (var directory in content.GetDirectories())
            {
                directory.Delete(true);
            }
        }

        /// <summary>
        /// Burst writes [Name]_BurstDebugInformation_DoNotShip, IL2CPP writes
        /// [Name]_BackUpThisFolder_ButDontShipItWithYourGame. Neither belongs on Steam.
        /// </summary>
        private static void DeleteDoNotShipFolders()
        {
            foreach (var directory in Directory.GetDirectories(SteamBuildTarget.ContentPath))
            {
                var name = Path.GetFileName(directory);

                if (name.EndsWith("DoNotShip", StringComparison.OrdinalIgnoreCase) ||
                    name.EndsWith("ButDontShipItWithYourGame", StringComparison.OrdinalIgnoreCase))
                {
                    Directory.Delete(directory, true);
                    Debug.Log($"{LOG_PREFIX} Deleted {name}.");
                }
            }
        }

        /// <summary>
        /// Paths in a vdf are relative to the vdf itself, and the scripts now sit one folder
        /// deeper per game, so ContentRoot and BuildOutput are rewritten as absolute paths.
        /// </summary>
        private static void UpdateAppBuildVdf(string vdfPath, string version)
        {
            var vdf = ReadText(vdfPath, out var encoding);

            vdf = SetVdfValue(vdf, "Desc", "v" + version);
            vdf = SetVdfValue(vdf, "ContentRoot", SteamBuildTarget.ContentPath + Path.DirectorySeparatorChar);
            vdf = SetVdfValue(vdf, "BuildOutput", SteamBuildTarget.OutputPath + Path.DirectorySeparatorChar);

            File.WriteAllText(vdfPath, vdf, encoding);
        }

        private static string SetVdfValue(string vdf, string key, string value)
        {
            var entry = new Regex($@"^([ \t]*""{Regex.Escape(key)}""[ \t]+"")[^""]*("")", RegexOptions.Multiline | RegexOptions.IgnoreCase);

            if (entry.IsMatch(vdf))
            {
                return entry.Replace(vdf, match => match.Groups[1].Value + value + match.Groups[2].Value, 1);
            }

            var blockStart = vdf.IndexOf('{');

            if (blockStart < 0)
            {
                throw new InvalidDataException("The app_build vdf has no AppBuild block.");
            }

            var newLine = vdf.Contains("\r\n") ? "\r\n" : "\n";
            return vdf.Insert(blockStart + 1, $"{newLine}    \"{key}\" \"{value}\"");
        }

        private static void LaunchSteamCmd(SteamBuildTarget target)
        {
            if (!IsSteamLoginValid)
            {
                throw new InvalidOperationException("Steam login is empty or contains characters other than letters, digits and underscores.");
            }

            var vdfPath = $@"..\scripts\{target.GameFolderName}\{Path.GetFileName(target.AppBuildVdfPath)}";
            var command = $"steamcmd.exe +login {SteamLogin} +run_app_build \"{vdfPath}\" +quit";

            // /s strips only the outer quotes, /k keeps the window open to read the result.
            Process.Start(new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/s /k \"{command}\"",
                WorkingDirectory = SteamBuildTarget.BuilderPath,
                UseShellExecute = true,
            });
        }

        private static string ReadText(string path, out Encoding encoding)
        {
            using var reader = new StreamReader(path, new UTF8Encoding(false), true);
            var text = reader.ReadToEnd();
            encoding = reader.CurrentEncoding;
            return text;
        }

        private static void SetStatus(string status, bool isError)
        {
            SessionState.SetString(STATUS_KEY, status);
            SessionState.SetBool(STATUS_IS_ERROR_KEY, isError);
        }
    }
}
