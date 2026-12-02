using System.IO;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Vesolovsky.Core.EditorToolbag.SteamBuild
{
    public class SteamBuildWindow : EditorWindow
    {
        private static readonly Regex VERSION_FORMAT = new Regex(@"^[0-9A-Za-z][0-9A-Za-z._-]*$", RegexOptions.Compiled);

        private SteamBuildTarget _target;
        private string _versionOverride = "";
        private bool _wasRunning;

        [MenuItem("Vesolovsky/SteamBuild", false)]
        public static void Open()
        {
            var window = GetWindow<SteamBuildWindow>(false, "Steam Build");
            window.minSize = new Vector2(380f, 300f);
        }

        private void OnEnable()
        {
            _wasRunning = SteamBuildPipeline.IsRunning;
            RefreshTarget();
        }

        private void OnFocus()
        {
            RefreshTarget();
        }

        private void OnProjectChange()
        {
            RefreshTarget();
        }

        private void OnInspectorUpdate()
        {
            if (_wasRunning != SteamBuildPipeline.IsRunning)
            {
                _wasRunning = SteamBuildPipeline.IsRunning;
                RefreshTarget();
            }

            Repaint();
        }

        private void RefreshTarget()
        {
            _target = SteamBuildTarget.Resolve();
        }

        private void OnGUI()
        {
            if (_target == null)
            {
                RefreshTarget();
            }

            EditorGUILayout.Space();

            if (!_target.IsValid)
            {
                EditorGUILayout.HelpBox(_target.Error, MessageType.Warning);

                if (GUILayout.Button("Refresh"))
                {
                    RefreshTarget();
                }

                DrawStatus();
                return;
            }

            DrawTargetInfo();
            EditorGUILayout.Space();

            _versionOverride = EditorGUILayout.TextField(new GUIContent("Version override", "Leave empty to bump the current version by 0.01."), _versionOverride);

            EditorGUI.BeginChangeCheck();
            var deleteDoNotShip = EditorGUILayout.Toggle(new GUIContent("Delete DoNotShip folders", "Remove the *_DoNotShip folders Unity writes next to the build before uploading."), SteamBuildPipeline.DeleteDoNotShip);
            var steamLogin = EditorGUILayout.TextField(new GUIContent("Steam login", "Account name passed to steamcmd +login. Stored per machine."), SteamBuildPipeline.SteamLogin);

            if (EditorGUI.EndChangeCheck())
            {
                SteamBuildPipeline.DeleteDoNotShip = deleteDoNotShip;
                SteamBuildPipeline.SteamLogin = steamLogin;
            }

            var newVersion = ResolveNewVersion(out var versionError);

            using (new EditorGUI.DisabledScope(true))
            {
                EditorGUILayout.TextField("New version", newVersion != null ? "v" + newVersion : "-");
            }

            EditorGUILayout.Space();

            var blocker = versionError ?? GetBlocker();

            if (blocker != null)
            {
                EditorGUILayout.HelpBox(blocker, MessageType.Info);
            }

            if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.StandaloneWindows64)
            {
                EditorGUILayout.HelpBox($"Active platform is {EditorUserBuildSettings.activeBuildTarget}. The build will switch to Windows x64 first, which takes a while.", MessageType.Warning);
            }

            using (new EditorGUI.DisabledScope(blocker != null))
            {
                if (GUILayout.Button("Build & Upload to Steam", GUILayout.Height(36f)))
                {
                    // Building from inside OnGUI breaks the layout, so start on the next tick.
                    var target = _target;
                    EditorApplication.delayCall += () => StartBuild(target, newVersion);
                }
            }

            if (SteamBuildPipeline.IsRunning && GUILayout.Button("Reset stuck build"))
            {
                SteamBuildPipeline.Reset();
            }

            DrawStatus();
        }

        private void DrawTargetInfo()
        {
            using (new EditorGUI.DisabledScope(true))
            {
                EditorGUILayout.TextField("Game", _target.ProductName);
                EditorGUILayout.TextField("App ID", _target.AppId);
                EditorGUILayout.TextField("Build script", $"{_target.GameFolderName}/{Path.GetFileName(_target.AppBuildVdfPath)}");
                EditorGUILayout.TextField("Executable", _target.ExeName + ".exe");
                EditorGUILayout.TextField("Current version", "v" + _target.CurrentVersion);
            }
        }

        private void DrawStatus()
        {
            var status = SteamBuildPipeline.Status;

            if (status != "")
            {
                EditorGUILayout.Space();
                EditorGUILayout.HelpBox(status, SteamBuildPipeline.StatusIsError ? MessageType.Error : MessageType.None);
            }
        }

        private string ResolveNewVersion(out string error)
        {
            error = null;
            var versionOverride = _versionOverride.Trim().TrimStart('v', 'V');

            if (versionOverride != "")
            {
                if (VERSION_FORMAT.IsMatch(versionOverride))
                {
                    return versionOverride;
                }

                error = "Version override may only contain letters, digits, dots, dashes and underscores.";
                return null;
            }

            if (SteamBuildTarget.TryBumpVersion(_target.CurrentVersion, out var bumpedVersion))
            {
                return bumpedVersion;
            }

            error = $"Current version \"{_target.CurrentVersion}\" is not a number, so it can't be bumped. Enter a version override.";
            return null;
        }

        private static string GetBlocker()
        {
            if (SteamBuildPipeline.IsRunning)
            {
                return "A build is in progress.";
            }

            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                return "Exit play mode to build.";
            }

            if (EditorApplication.isCompiling || EditorApplication.isUpdating)
            {
                return "Waiting for Unity to finish compiling.";
            }

            if (EditorUtility.scriptCompilationFailed)
            {
                return "Fix the compile errors first.";
            }

            if (!SteamBuildPipeline.IsSteamLoginValid)
            {
                return "Enter the Steam login (letters, digits and underscores).";
            }

            return null;
        }

        private static void StartBuild(SteamBuildTarget target, string newVersion)
        {
            if (GetBlocker() != null)
            {
                return;
            }

            var confirmed = EditorUtility.DisplayDialog(
                "Build & Upload to Steam",
                $"Build {target.ProductName} v{newVersion} and upload it to Steam (AppID {target.AppId})?\n\n" +
                $"Everything in {SteamBuildTarget.ContentPath} will be deleted first.",
                "Build & Upload",
                "Cancel");

            if (!confirmed || !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            {
                return;
            }

            SteamBuildPipeline.Start(target, newVersion);
        }
    }
}
