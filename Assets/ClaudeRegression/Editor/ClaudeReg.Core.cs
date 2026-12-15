using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Vesolovsky.Core.Services.Save;
using Object = UnityEngine.Object;

namespace ClaudeRegression
{
    /// <summary>
    /// Claude's play-mode regression harness. NOT meant for main: it lives on a claude/ branch only
    /// and is copied into a throwaway verification copy of the project to run there.
    ///
    /// <code>
    /// set CARDSCHAOS_SAVE_DIR=D:\throwaway\saves        (holding a COPY of the save files)
    /// Unity.exe -batchmode -projectPath D:\copy -logFile D:\out\unity.log
    ///           -executeMethod ClaudeRegression.ClaudeReg.Run -claudePlan pr28 -claudeOut D:\out
    ///           [-claudeTimeout 2400] [-claudeLocales en,de,ja] [-claudeRes 1920x1080,1280x800]
    ///           [-claudeSound]   (runs are muted unless this is given)
    /// </code>
    ///
    /// No -quit: it exits by itself with 0 when every check passed, 1 when any failed, 2 when it
    /// refused to start. Without -nographics, or no screenshot renders.
    ///
    /// Safety: refuses to start unless the save folder is redirected away from the real one and
    /// steam_appid.txt is absent (so Steam cannot start and no real achievement can unlock). The
    /// PlayerPrefs keys the game writes (settings, language, key bindings) are snapshotted at the
    /// start and written back at the end, because the editor shares them with the real editor.
    /// It never saves a scene or an asset.
    ///
    /// A plan is a list of play sessions; each one is a fresh play mode (fresh domain), so a plan
    /// can test what survives quitting and starting the game again.
    /// </summary>
    [InitializeOnLoad]
    public static partial class ClaudeReg
    {
        private const string Prefix = "[CLAUDEREG]";

        private const string K = "ClaudeReg.";
        private const string KeyActive = K + "Active";
        private const string KeyPlan = K + "Plan";
        private const string KeySession = K + "Session";
        private const string KeyStage = K + "Stage";
        private const string KeyStartedAt = K + "StartedAt";
        private const string KeyTimeout = K + "Timeout";
        private const string KeyFailures = K + "Failures";
        private const string KeyErrors = K + "Errors";
        private const string KeySteps = K + "Steps";
        private const string KeyOutDir = K + "OutDir";
        private const string KeySaveDir = K + "SaveDir";
        private const string KeyAbort = K + "Abort";
        private const string KeyPrefs = K + "Prefs";
        private const string KeyShotCounter = K + "ShotCounter";
        private const string KeyPeakMemory = K + "PeakMemoryMb";
        private const string KeyBag = K + "Bag.";

        private const int StagePrep = 1;
        private const int StagePlaying = 2;
        private const int StageLeaving = 3;
        private const int StageFinish = 4;
        private const int StageAbort = 99;

        private const string MainMenuScenePath = "Assets/Modules/Unique/Game/MainMenu/MainMenu.unity";

        // The PlayerPrefs the game writes. The editor shares them with the real editor.
        private static readonly string[] PrefKeys =
        {
            "GameSettings.V1",
            "selected-locale",
            "Vesolovsky.GameControls.BindingOverrides.v1",
        };

        private static readonly object FileGate = new object();

        // Per domain.
        private static readonly Stack<IEnumerator> Routine = new Stack<IEnumerator>();
        private static Waiter _waiter;
        private static bool _lastWaitOk;
        private static bool _routineRunning;
        private static Action _onRoutineDone;
        private static bool _sessionStartedInThisDomain;
        private static bool _exitRequested;
        private static double _exitRequestedAt;
        private static volatile string _context = "boot";
        private static bool _fatal;
        private static int _errorCount;

        // Duplicate-box save trouble, counted as the game logs it: two containers sharing an id
        // (TryFindById refuses both) and a boxed card that could not go back into its box on load.
        private static int _boxIdClashes;
        private static int _boxRestoreMisses;

        private static string _stepId;
        private static string _stepName;
        private static int _stepFailures;
        private static int _stepErrorsAtStart;

        private static readonly Dictionary<string, int> WarningCounts = new Dictionary<string, int>();

        static ClaudeReg()
        {
            if (!SessionState.GetBool(KeyActive, false))
                return;

            Hook();
        }

        /// <summary>
        /// Steamworks.NET's RedistInstall writes steam_appid.txt (480, Valve's Spacewar test app) into
        /// the project root on every domain load, entering play mode included, and the game's
        /// SteamService then starts Steam with it whenever the Steam client is running. In a run's
        /// process that copy is taken away again at once: Unity calls [InitializeOnLoadMethod] methods
        /// after the [InitializeOnLoad] class constructors, RedistInstall's among them, and before play
        /// mode loads its first scene. Any other content is left alone: the preflight refuses to start
        /// on it, and the Steam check in the first step stops a run that got that far.
        /// </summary>
        [InitializeOnLoadMethod]
        private static void RemoveRedistAppId()
        {
            if (!InRunProcess())
                return;

            DeleteRedistAppId();

            // Steamworks.NET 2025 writes the file from EditorApplication.delayCall, which runs after
            // this method, on the first editor update after the domain load. A delayCall added here
            // runs right after it in the same batch and takes it away again. The driver also looks
            // every second, so nothing else that writes it goes unnoticed for long.
            EditorApplication.delayCall += DeleteRedistAppId;
        }

        private static double _nextAppIdCheck;

        private static void DeleteRedistAppId()
        {
            // The working directory is where both RedistInstall and the Steam API look; it is the
            // project root in the editor, which is checked as well in case it ever is not.
            var folders = new List<string> { Directory.GetCurrentDirectory() };
            try
            {
                folders.Add(Directory.GetParent(Application.dataPath).FullName);
            }
            catch (Exception)
            {
                // No data path this early: the working directory is the one that counts.
            }

            foreach (string folder in folders.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    string path = Path.Combine(folder, "steam_appid.txt");
                    if (!File.Exists(path) || File.ReadAllText(path).Trim() != "480")
                        continue;

                    File.Delete(path);
                    Debug.Log($"{Prefix} Removed the steam_appid.txt (480) Steamworks.NET wrote in {folder}, so Steam cannot start in this run.");
                }
                catch (Exception e)
                {
                    Debug.LogWarning($"{Prefix} Could not remove steam_appid.txt from {folder}: {e.Message}");
                }
            }
        }

        /// <summary>
        /// Runs are silent by default, because Piotr works at the same PC while they run. The
        /// listener volume is held at zero from the first domain load of a run's process, so not even
        /// the menu music of the first frames is heard, and the driver holds it there every tick.
        /// Only the output is silenced: sources still play and clips still end, so nothing the game
        /// times by its sounds changes. Nothing is saved: the volume lives in the editor process
        /// only. -claudeSound leaves the sound on.
        /// </summary>
        [InitializeOnLoadMethod]
        private static void MuteForRun()
        {
            if (InRunProcess())
                HoldMute();
        }

        private static readonly bool KeepSound =
            Environment.GetCommandLineArgs().Any(a => string.Equals(a, "-claudeSound", StringComparison.OrdinalIgnoreCase));

        private static void HoldMute()
        {
            if (KeepSound)
                return;

            try
            {
                if (AudioListener.volume != 0f)
                    AudioListener.volume = 0f;
            }
            catch (Exception)
            {
                // No audio system to silence.
            }
        }

        /// <summary>This editor process was started for a run, or a run is under way in it.</summary>
        private static bool InRunProcess() =>
            SessionState.GetBool(KeyActive, false)
            || Environment.GetCommandLineArgs().Any(a => a == "ClaudeRegression.ClaudeReg.Run");

        // =========================================================================================
        // Plans
        // =========================================================================================

        private sealed class Plan
        {
            public string Name;
            public readonly List<Session> Sessions = new List<Session>();

            public Plan Add(string name, Func<IEnumerator> body, Action before = null, Action after = null)
            {
                Sessions.Add(new Session { Name = name, Body = body, Before = before, After = after });
                return this;
            }
        }

        private sealed class Session
        {
            public string Name;
            public Action Before;
            public Func<IEnumerator> Body;
            public Action After;
        }

        private static Plan CurrentPlan => BuildPlan(SessionState.GetString(KeyPlan, ""));

        // =========================================================================================
        // Entry point
        // =========================================================================================

        /// <summary>The -executeMethod entry point.</summary>
        public static void Run()
        {
            string outDir = Arg("-claudeOut")
                            ?? Path.Combine(Directory.GetParent(Application.dataPath).FullName, "Temp", "ClaudeReg");
            Directory.CreateDirectory(outDir);
            Directory.CreateDirectory(Path.Combine(outDir, "shots"));

            SessionState.SetString(KeyOutDir, outDir);
            foreach (string name in new[] { "results.txt", "errors.txt", "warnings.txt", "shots.txt" })
            {
                string path = Path.Combine(outDir, name);
                if (File.Exists(path))
                    File.Delete(path);
            }

            Application.logMessageReceivedThreaded += OnLog;
            _context = "preflight";

            string planName = Arg("-claudePlan") ?? "pr28";
            Note("INFO", $"Claude regression harness starting. Plan '{planName}'. Output: {outDir}");

            Plan plan = BuildPlan(planName);
            if (plan == null || plan.Sessions.Count == 0)
            {
                Note("ABORT", $"Unknown plan '{planName}'.");
                Debug.Log($"{Prefix} RESULT FAIL: unknown plan");
                EditorApplication.Exit(2);
                return;
            }

            string refusal = Preflight(out string saveDir);
            if (refusal != null)
            {
                Note("ABORT", "Refusing to start: " + refusal);
                Debug.Log($"{Prefix} RESULT FAIL: refused to start - {refusal}");
                EditorApplication.Exit(2);
                return;
            }

            float timeout = 2400f;
            if (float.TryParse(Arg("-claudeTimeout"), NumberStyles.Float, CultureInfo.InvariantCulture, out float t) && t > 0f)
                timeout = t;

            SnapshotPrefs();

            SessionState.SetString(KeyPlan, planName);
            SessionState.SetString(KeySaveDir, saveDir);
            SessionState.SetFloat(KeyStartedAt, (float)EditorApplication.timeSinceStartup);
            SessionState.SetFloat(KeyTimeout, timeout);
            SessionState.SetInt(KeyFailures, 0);
            SessionState.SetInt(KeyErrors, 0);
            SessionState.SetInt(KeyShotCounter, 0);
            SessionState.SetInt(KeyPeakMemory, 0);
            SessionState.SetString(KeySteps, string.Empty);
            SessionState.SetString(KeyAbort, string.Empty);
            SessionState.SetInt(KeySession, 0);
            SessionState.SetInt(KeyStage, StagePrep);
            SessionState.SetBool(KeyActive, true);

            Note("INFO", $"Plan '{planName}': {plan.Sessions.Count} session(s): " +
                         string.Join(" | ", plan.Sessions.Select(s => s.Name)));
            HoldMute();
            Note("INFO", KeepSound ? "Sound on (-claudeSound)." : $"Sound muted (listener volume {AudioListener.volume}).");

            Application.logMessageReceivedThreaded -= OnLog;
            Hook();
        }

        private static string Preflight(out string saveDir)
        {
            saveDir = null;

            string fromEnvironment = Environment.GetEnvironmentVariable(SaveFileIo.EditorDirectoryVariable);
            if (string.IsNullOrWhiteSpace(fromEnvironment))
                return $"{SaveFileIo.EditorDirectoryVariable} is not set.";

            fromEnvironment = fromEnvironment.Trim().Trim('"');
            if (!Directory.Exists(fromEnvironment))
                return $"{SaveFileIo.EditorDirectoryVariable} names a folder that does not exist: {fromEnvironment}";

            string real = Path.GetFullPath(Application.persistentDataPath).TrimEnd('\\', '/');
            string resolved = Path.GetFullPath(SaveFileIo.SaveDirectory).TrimEnd('\\', '/');

            if (string.Equals(resolved, real, StringComparison.OrdinalIgnoreCase))
                return "SaveFileIo resolves to the real persistent data folder.";

            if (resolved.StartsWith(real, StringComparison.OrdinalIgnoreCase))
                return "SaveFileIo resolves to a folder inside the real persistent data folder.";

            if (!string.Equals(resolved, Path.GetFullPath(fromEnvironment).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
                return $"SaveFileIo resolves to '{resolved}', not the env folder '{fromEnvironment}'.";

            if (!string.IsNullOrEmpty(SaveFileIo.DirectoryOverride))
                return "SaveFileIo.DirectoryOverride is set.";

            string projectRoot = Directory.GetParent(Application.dataPath).FullName;
            if (File.Exists(Path.Combine(projectRoot, "steam_appid.txt")))
                return "steam_appid.txt is a file in the project root - Steam would start.";

            if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("SteamAppId"))
                || !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("SteamGameId")))
                return "SteamAppId/SteamGameId is set in the environment.";

            saveDir = resolved;
            Note("INFO", $"Save folder: {resolved} (real: {real}).\n{ListFolder(resolved)}");
            return null;
        }

        // =========================================================================================
        // Driver plumbing
        // =========================================================================================

        private static void Hook()
        {
            Application.logMessageReceivedThreaded -= OnLog;
            Application.logMessageReceivedThreaded += OnLog;

            EditorApplication.update -= Tick;
            EditorApplication.update += Tick;
        }

        private static int Stage
        {
            get => SessionState.GetInt(KeyStage, 0);
            set => SessionState.SetInt(KeyStage, value);
        }

        private static int SessionIndex
        {
            get => SessionState.GetInt(KeySession, 0);
            set => SessionState.SetInt(KeySession, value);
        }

        private static string OutDir => SessionState.GetString(KeyOutDir, Path.GetTempPath());
        private static string SaveDir => SessionState.GetString(KeySaveDir, null);
        private static double Now => EditorApplication.timeSinceStartup;

        private static void Tick()
        {
            if (!SessionState.GetBool(KeyActive, false))
            {
                EditorApplication.update -= Tick;
                return;
            }

            HoldMute();

            if (Now >= _nextAppIdCheck)
            {
                _nextAppIdCheck = Now + 1.0;
                DeleteRedistAppId();
            }

            try
            {
                TickStages();
            }
            catch (Exception e)
            {
                Note("FAIL", $"Driver exception: {e}");
                Abort("driver exception: " + e.Message);
            }
        }

        private static void TickStages()
        {
            float startedAt = SessionState.GetFloat(KeyStartedAt, (float)Now);
            float timeout = SessionState.GetFloat(KeyTimeout, 2400f);

            if (Stage != StageAbort && Stage != StageFinish && Now - startedAt > timeout)
                Abort($"global timeout of {timeout:0} s in step {_stepId} ({_context})");

            Plan plan = CurrentPlan;
            int index = SessionIndex;
            Session session = plan != null && index >= 0 && index < plan.Sessions.Count ? plan.Sessions[index] : null;

            switch (Stage)
            {
                case StagePrep:
                    if (EditorApplication.isPlaying || EditorApplication.isPlayingOrWillChangePlaymode)
                        break;

                    if (session == null)
                    {
                        Stage = StageFinish;
                        break;
                    }

                    _context = $"prep of session {index + 1} '{session.Name}'";
                    try
                    {
                        session.Before?.Invoke();
                    }
                    catch (Exception e)
                    {
                        Note("FAIL", $"Session prep threw: {e}");
                        CountFailure();
                    }

                    EditorSceneManager.OpenScene(MainMenuScenePath, OpenSceneMode.Single);
                    _sessionStartedInThisDomain = false;
                    Stage = StagePlaying;
                    Note("INFO", $"Entering play mode: session {index + 1}/{plan.Sessions.Count} '{session.Name}'.");
                    EditorApplication.EnterPlaymode();
                    return;

                case StagePlaying:
                    if (EditorApplication.isPlaying && !_sessionStartedInThisDomain && session != null)
                    {
                        _sessionStartedInThisDomain = true;
                        _fatal = false;
                        _context = $"session {index + 1} '{session.Name}'";
                        StartRoutine(session.Body(), () =>
                        {
                            Stage = StageLeaving;
                            Note("INFO", $"Session {index + 1} '{session.Name}' done; leaving play mode.");
                            EditorApplication.ExitPlaymode();
                        });
                    }

                    break;

                case StageLeaving:
                    if (EditorApplication.isPlaying || EditorApplication.isPlayingOrWillChangePlaymode)
                        break;

                    FlushWarningCounts();
                    _context = $"after session {index + 1}";
                    try
                    {
                        session?.After?.Invoke();
                    }
                    catch (Exception e)
                    {
                        Note("FAIL", $"Between-sessions check threw: {e}");
                        CountFailure();
                    }

                    SessionIndex = index + 1;
                    Stage = plan != null && index + 1 < plan.Sessions.Count ? StagePrep : StageFinish;
                    return;

                case StageFinish:
                case StageAbort:
                    if (!EditorApplication.isPlaying && !EditorApplication.isPlayingOrWillChangePlaymode)
                    {
                        Finish();
                        return;
                    }

                    if (!_exitRequested)
                    {
                        _exitRequested = true;
                        _exitRequestedAt = Now;
                        EditorApplication.ExitPlaymode();
                    }
                    else if (Now - _exitRequestedAt > 60)
                    {
                        Note("FAIL", "Play mode would not exit; exiting the editor from play mode.");
                        Finish();
                    }

                    return;
            }

            StepRoutine();
        }

        private static void StartRoutine(IEnumerator routine, Action onDone)
        {
            Routine.Clear();
            Routine.Push(routine);
            _waiter = null;
            _routineRunning = true;
            _onRoutineDone = onDone;
        }

        private static void StepRoutine()
        {
            if (!_routineRunning)
                return;

            if (_waiter != null)
            {
                bool done;
                try
                {
                    done = _waiter.Condition();
                }
                catch (Exception e)
                {
                    done = false;
                    if (!_waiter.Threw)
                    {
                        _waiter.Threw = true;
                        Note("INFO", $"(wait '{_waiter.What}' condition threw: {e.GetType().Name}: {e.Message})");
                    }
                }

                if (done)
                {
                    _lastWaitOk = true;
                    _waiter = null;
                }
                else if (Now > _waiter.Deadline)
                {
                    _lastWaitOk = false;
                    if (!_waiter.Quiet)
                        Note("TIMEOUT", $"Waited {_waiter.Seconds:0.#} s for: {_waiter.What}");
                    _waiter = null;
                }
                else
                {
                    return;
                }
            }

            for (int guard = 0; guard < 200 && Routine.Count > 0; guard++)
            {
                IEnumerator top = Routine.Peek();
                bool moved;

                try
                {
                    moved = top.MoveNext();
                }
                catch (Exception e)
                {
                    Note("FAIL", $"Step {_stepId} threw: {e}");
                    CountFailure();
                    SessionState.SetString(KeySteps, SessionState.GetString(KeySteps, string.Empty) + $"{_stepId}=EXCEPTION; ");
                    _fatal = true;

                    // Unwind to the session body (depth 1): it goes on to its next Guarded step,
                    // which records itself as skipped because of the fatal flag.
                    while (Routine.Count > 1)
                        Routine.Pop();

                    if (Routine.Count == 1 && ReferenceEquals(Routine.Peek(), top))
                        Routine.Clear();

                    continue;
                }

                if (!_routineRunning || Routine.Count == 0 || !ReferenceEquals(Routine.Peek(), top))
                    return;

                if (!moved)
                {
                    Routine.Pop();
                    continue;
                }

                object yielded = top.Current;

                if (yielded is Waiter waiter)
                {
                    _waiter = waiter;
                    return;
                }

                if (yielded is IEnumerator nested)
                {
                    Routine.Push(nested);
                    continue;
                }

                return;
            }

            if (Routine.Count == 0 && _routineRunning)
            {
                _routineRunning = false;
                Action done = _onRoutineDone;
                _onRoutineDone = null;
                done?.Invoke();
            }
        }

        private sealed class Waiter
        {
            public Func<bool> Condition;
            public double Deadline;
            public float Seconds;
            public string What;
            public bool Threw;
            public bool Quiet;
        }

        private static Waiter Wait(Func<bool> condition, float seconds, string what, bool quiet = false)
        {
            return new Waiter
            {
                Condition = condition,
                Deadline = Now + seconds,
                Seconds = seconds,
                What = what,
                Quiet = quiet,
            };
        }

        private static Waiter Sleep(float seconds)
        {
            double until = Now + seconds;
            return new Waiter
            {
                Condition = () => Now >= until,
                Deadline = until + 3600,
                Seconds = seconds,
                What = "sleep",
            };
        }

        /// <summary>Waits a number of rendered frames (Time.frameCount), not editor ticks.</summary>
        private static Waiter Frames(int count)
        {
            int until = Time.frameCount + count;
            return new Waiter
            {
                Condition = () => Time.frameCount >= until,
                Deadline = Now + 30,
                Seconds = 30,
                What = $"{count} frame(s)",
            };
        }

        private static void Abort(string reason)
        {
            if (Stage == StageAbort)
                return;

            SessionState.SetString(KeyAbort, reason);
            Note("ABORT", reason);
            CountFailure();

            Stage = StageAbort;
            Routine.Clear();
            _routineRunning = false;
            _waiter = null;

            if (EditorApplication.isPlaying)
            {
                _exitRequested = true;
                _exitRequestedAt = Now;
                EditorApplication.ExitPlaymode();
            }
        }

        /// <summary>
        /// How much memory the editor holds right now, and the most this run has held. The game's own
        /// share is the textures and Unity's allocations; the process figure includes the editor.
        /// Logged at every step so a run that starves the machine (two Unity instances on 32 GB)
        /// shows where it grew.
        /// </summary>
        // Process.PrivateMemorySize64 reads 0 in the Windows editor (seen 12-15), so the counters
        // come straight from the OS there.
        [StructLayout(LayoutKind.Sequential)]
        private struct ProcessMemoryCountersEx
        {
            public uint cb;
            public uint PageFaultCount;
            public UIntPtr PeakWorkingSetSize;
            public UIntPtr WorkingSetSize;
            public UIntPtr QuotaPeakPagedPoolUsage;
            public UIntPtr QuotaPagedPoolUsage;
            public UIntPtr QuotaPeakNonPagedPoolUsage;
            public UIntPtr QuotaNonPagedPoolUsage;
            public UIntPtr PagefileUsage;
            public UIntPtr PeakPagefileUsage;
            public UIntPtr PrivateUsage;
        }

        [DllImport("kernel32.dll", EntryPoint = "K32GetProcessMemoryInfo")]
        private static extern bool GetProcessMemoryInfo(IntPtr process, ref ProcessMemoryCountersEx counters, uint size);

        [DllImport("kernel32.dll", EntryPoint = "GetCurrentProcess")]
        private static extern IntPtr CurrentProcessHandle();

        private static bool TryWindowsMemory(out long privateMb, out long workingSetMb, out long peakWorkingSetMb)
        {
            privateMb = workingSetMb = peakWorkingSetMb = -1;
            if (Application.platform != RuntimePlatform.WindowsEditor)
                return false;

            try
            {
                var counters = new ProcessMemoryCountersEx { cb = (uint)Marshal.SizeOf(typeof(ProcessMemoryCountersEx)) };
                if (!GetProcessMemoryInfo(CurrentProcessHandle(), ref counters, counters.cb))
                    return false;

                privateMb = (long)(counters.PrivateUsage.ToUInt64() >> 20);
                workingSetMb = (long)(counters.WorkingSetSize.ToUInt64() >> 20);
                peakWorkingSetMb = (long)(counters.PeakWorkingSetSize.ToUInt64() >> 20);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static string MemoryLine()
        {
            try
            {
                string workingSet = string.Empty;
                long priv;
                if (TryWindowsMemory(out long windowsPrivate, out long ws, out long peakWs))
                {
                    priv = windowsPrivate;
                    workingSet = $", working set {ws} MB (peak {peakWs} MB)";
                }
                else
                {
                    priv = System.Diagnostics.Process.GetCurrentProcess().PrivateMemorySize64 >> 20;
                }

                int peak = Math.Max(SessionState.GetInt(KeyPeakMemory, 0), (int)priv);
                SessionState.SetInt(KeyPeakMemory, peak);
                return $"process private {priv} MB (peak {peak} MB){workingSet}, Unity allocated {UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong() >> 20} MB, " +
                       $"reserved {UnityEngine.Profiling.Profiler.GetTotalReservedMemoryLong() >> 20} MB, managed {UnityEngine.Profiling.Profiler.GetMonoUsedSizeLong() >> 20} MB, " +
                       $"textures {Texture.currentTextureMemory >> 20} MB of {Texture.totalTextureMemory >> 20} MB";
            }
            catch (Exception e)
            {
                return "memory unreadable: " + e.GetType().Name + ": " + e.Message;
            }
        }

        private static void Finish()
        {
            _context = "finish";
            Note("MEM", "At the end: " + MemoryLine());

            RestorePrefs();

            string saveDir = SaveDir;
            if (saveDir != null && Directory.Exists(saveDir))
                Note("INFO", "Final save folder listing:\n" + ListFolder(saveDir));

            int failures = SessionState.GetInt(KeyFailures, 0);
            int errors = SessionState.GetInt(KeyErrors, 0) + Interlocked.Exchange(ref _errorCount, 0);
            string steps = SessionState.GetString(KeySteps, string.Empty);
            string abort = SessionState.GetString(KeyAbort, string.Empty);

            FlushWarningCounts();

            string verdict = failures == 0
                ? $"RESULT PASS ({errors} console error(s) - see errors.txt)"
                : $"RESULT FAIL: {failures} failed check(s), {errors} console error(s)" +
                  (string.IsNullOrEmpty(abort) ? string.Empty : "; aborted: " + abort);

            Note("RESULT", "Steps: " + steps);
            Note("RESULT", verdict);
            Debug.Log($"{Prefix} {verdict}");

            SessionState.SetBool(KeyActive, false);
            EditorApplication.update -= Tick;
            Application.logMessageReceivedThreaded -= OnLog;

            EditorApplication.Exit(failures == 0 ? 0 : 1);
        }

        // =========================================================================================
        // PlayerPrefs snapshot
        // =========================================================================================

        [Serializable]
        public sealed class PrefEntry
        {
            public string Key;
            public bool Exists;
            public string Value;
        }

        [Serializable]
        public sealed class PrefSnapshot
        {
            public List<PrefEntry> Entries = new List<PrefEntry>();
        }

        private static void SnapshotPrefs()
        {
            var snapshot = new PrefSnapshot();
            foreach (string key in PrefKeys)
            {
                bool exists = PlayerPrefs.HasKey(key);
                snapshot.Entries.Add(new PrefEntry
                {
                    Key = key,
                    Exists = exists,
                    Value = exists ? PlayerPrefs.GetString(key, string.Empty) : string.Empty,
                });
            }

            SessionState.SetString(KeyPrefs, JsonUtility.ToJson(snapshot));
            Note("INFO", "PlayerPrefs snapshot: " + string.Join(", ",
                snapshot.Entries.Select(e => $"{e.Key}={(e.Exists ? e.Value.Length + " chars" : "absent")}")));
        }

        private static void RestorePrefs()
        {
            string json = SessionState.GetString(KeyPrefs, string.Empty);
            if (string.IsNullOrEmpty(json))
                return;

            try
            {
                var snapshot = JsonUtility.FromJson<PrefSnapshot>(json);
                var changed = new List<string>();
                foreach (PrefEntry entry in snapshot.Entries)
                {
                    bool existsNow = PlayerPrefs.HasKey(entry.Key);
                    string now = existsNow ? PlayerPrefs.GetString(entry.Key, string.Empty) : null;

                    if (entry.Exists)
                    {
                        if (!existsNow || now != entry.Value)
                            changed.Add(entry.Key);
                        PlayerPrefs.SetString(entry.Key, entry.Value);
                    }
                    else if (existsNow)
                    {
                        changed.Add(entry.Key);
                        PlayerPrefs.DeleteKey(entry.Key);
                    }
                }

                PlayerPrefs.Save();
                Note("INFO", "PlayerPrefs restored to the snapshot" +
                             (changed.Count == 0 ? " (nothing had changed)." : $"; changed during the run: {string.Join(", ", changed)}."));
            }
            catch (Exception e)
            {
                Note("FAIL", "Could not restore PlayerPrefs: " + e);
                CountFailure();
            }
        }

        // =========================================================================================
        // Values carried between sessions
        // =========================================================================================

        private static string Bag(string key, string fallback = null)
        {
            string value = SessionState.GetString(KeyBag + key, "\u0000");
            return value == "\u0000" ? fallback : value;
        }

        private static void SetBag(string key, string value) => SessionState.SetString(KeyBag + key, value ?? string.Empty);

        private static int BagInt(string key, int fallback = -1) =>
            int.TryParse(Bag(key), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : fallback;

        private static void SetBag(string key, int value) => SetBag(key, value.ToString(CultureInfo.InvariantCulture));

        // =========================================================================================
        // Logging and checks
        // =========================================================================================

        private static void Append(string file, string text)
        {
            lock (FileGate)
            {
                try
                {
                    File.AppendAllText(Path.Combine(OutDir, file), text + Environment.NewLine, Encoding.UTF8);
                }
                catch (Exception)
                {
                    // Never let the log writer break the run.
                }
            }
        }

        private static void Note(string kind, string message)
        {
            string line = $"{DateTime.Now:HH:mm:ss.fff} [{kind}] {(string.IsNullOrEmpty(_stepId) ? "" : "S" + _stepId + " ")}{message}";
            Append("results.txt", line);
            Debug.Log($"{Prefix} {line}");
        }

        private static void OnLog(string condition, string stackTrace, LogType type)
        {
            if (condition != null && condition.StartsWith(Prefix, StringComparison.Ordinal))
                return;

            if (condition != null)
            {
                if (condition.Contains("More than one container uses id"))
                    Interlocked.Increment(ref _boxIdClashes);
                else if (condition.Contains("Could not restore") && condition.Contains("into container"))
                    Interlocked.Increment(ref _boxRestoreMisses);
            }

            string ctx = _context;

            switch (type)
            {
                case LogType.Error:
                case LogType.Exception:
                case LogType.Assert:
                    Interlocked.Increment(ref _errorCount);
                    Append("errors.txt",
                        $"----- {DateTime.Now:HH:mm:ss.fff} {type} during [{ctx}] (step {_stepId})\n{condition}\n{stackTrace}");
                    break;

                case LogType.Warning:
                    string first = condition ?? string.Empty;
                    int nl = first.IndexOf('\n');
                    if (nl >= 0)
                        first = first.Substring(0, nl);

                    lock (FileGate)
                    {
                        WarningCounts.TryGetValue(first, out int count);
                        WarningCounts[first] = count + 1;
                        if (count >= 3)
                            return;
                    }

                    Append("warnings.txt", $"----- {DateTime.Now:HH:mm:ss.fff} Warning during [{ctx}] (step {_stepId})\n{condition}");
                    break;

                case LogType.Log:
                    // Achievements without Steam say so in the log; collect them in one place.
                    if (condition != null && condition.Contains("Achievement earned"))
                        Append("achievements.txt", $"{DateTime.Now:HH:mm:ss.fff} [{ctx}] {condition}");
                    break;
            }
        }

        private static void FlushWarningCounts()
        {
            lock (FileGate)
            {
                var repeated = WarningCounts.Where(kv => kv.Value > 3).OrderByDescending(kv => kv.Value).ToList();
                if (repeated.Count > 0)
                {
                    var sb = new StringBuilder("----- repeated warnings in the last domain (count, first line):\n");
                    foreach (var kv in repeated)
                        sb.AppendLine($"{kv.Value,6}  {kv.Key}");

                    try
                    {
                        File.AppendAllText(Path.Combine(OutDir, "warnings.txt"), sb.ToString(), Encoding.UTF8);
                    }
                    catch (Exception)
                    {
                    }
                }

                WarningCounts.Clear();
            }

            // Errors are counted per domain; keep the running total in SessionState.
            SessionState.SetInt(KeyErrors, SessionState.GetInt(KeyErrors, 0) + Interlocked.Exchange(ref _errorCount, 0));
        }

        private static void CountFailure()
        {
            SessionState.SetInt(KeyFailures, SessionState.GetInt(KeyFailures, 0) + 1);
            _stepFailures++;
        }

        private static bool Check(bool condition, string what)
        {
            if (condition)
            {
                Note("PASS", what);
                return true;
            }

            Note("FAIL", what);
            CountFailure();
            return false;
        }

        /// <summary>Recorded for the report but not counted as a failure (a judgement call).</summary>
        private static void Observe(bool good, string what) => Note(good ? "OK" : "NOTE", what);

        private static void BeginStep(string id, string name)
        {
            _stepId = id;
            _stepName = name;
            _stepFailures = 0;
            _stepErrorsAtStart = _errorCount;
            _context = $"step {id}: {name}";
            Note("STEP", $"=== {id}. {name} ===");
        }

        private static void EndStep(string extra = null)
        {
            int errors = _errorCount - _stepErrorsAtStart;
            string verdict = _stepFailures == 0 ? "PASS" : $"FAIL({_stepFailures})";
            if (errors > 0)
                verdict += $"+{errors}err";
            Note("MEM", MemoryLine());
            Note("STEP", $"=== {_stepId}. {_stepName}: {verdict}{(extra == null ? "" : " - " + extra)} ===");
            SessionState.SetString(KeySteps, SessionState.GetString(KeySteps, string.Empty) + $"{_stepId}={verdict}; ");
        }

        private static void SkipStep(string id, string name, string why)
        {
            _stepId = id;
            _stepName = name;
            Note("STEP", $"=== {id}. {name}: SKIPPED ({why}) ===");
            SessionState.SetString(KeySteps, SessionState.GetString(KeySteps, string.Empty) + $"{id}=SKIPPED; ");
            CountFailure();
        }

        private static void Fatal(string why)
        {
            Note("FAIL", "FATAL: " + why);
            CountFailure();
            _fatal = true;
        }

        /// <summary>
        /// Runs a step unless an earlier one in this session could not reach its precondition.
        /// The step itself calls BeginStep/EndStep.
        /// </summary>
        private static IEnumerator Guarded(Func<IEnumerator> step, string id, string name)
        {
            if (_fatal)
            {
                SkipStep(id, name, "an earlier step could not reach its precondition");
                yield break;
            }

            yield return step();
        }

        // =========================================================================================
        // Files
        // =========================================================================================

        private static string SlotFile(int slot) =>
            Path.Combine(SaveDir, slot == 1 ? "gameSave.json" : $"gameSave_{slot}.json");

        private static string IndexFile => Path.Combine(SaveDir, SaveFileIo.IndexFileName);

        private static string SafeRead(string path)
        {
            try
            {
                return File.Exists(path) ? File.ReadAllText(path) : "(missing)";
            }
            catch (Exception e)
            {
                return "(unreadable: " + e.Message + ")";
            }
        }

        private static string ListFolder(string dir)
        {
            var sb = new StringBuilder();
            try
            {
                foreach (string file in Directory.GetFiles(dir).OrderBy(f => f, StringComparer.Ordinal))
                {
                    var info = new FileInfo(file);
                    sb.AppendLine($"  {info.Name,-36} {info.Length,10} B  {info.LastWriteTime:HH:mm:ss.fff}");
                }
            }
            catch (Exception e)
            {
                sb.AppendLine("  (cannot list: " + e.Message + ")");
            }

            return sb.ToString();
        }

        private static string Sha1(string path)
        {
            if (!File.Exists(path))
                return "(missing)";

            using (SHA1 sha = SHA1.Create())
            using (FileStream stream = File.OpenRead(path))
                return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
        }

        private static string Arg(string name)
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
                    return args[i + 1];
            }

            return null;
        }

        // =========================================================================================
        // Reflection
        // =========================================================================================

        private const BindingFlags AnyInstance =
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

        private static object Get(object target, string member)
        {
            if (target == null)
                throw new ArgumentNullException(nameof(target), $"reading '{member}'");

            for (Type type = target.GetType(); type != null; type = type.BaseType)
            {
                FieldInfo field = type.GetField(member, AnyInstance);
                if (field != null)
                    return field.GetValue(target);

                PropertyInfo property = type.GetProperty(member, AnyInstance);
                if (property != null && property.GetIndexParameters().Length == 0)
                    return property.GetValue(target);
            }

            throw new MissingMemberException(target.GetType().Name, member);
        }

        private static T GetOr<T>(object target, string member, T fallback)
        {
            try
            {
                return Get(target, member) is T value ? value : fallback;
            }
            catch (Exception)
            {
                return fallback;
            }
        }

        private static void Set(object target, string member, object value)
        {
            for (Type type = target.GetType(); type != null; type = type.BaseType)
            {
                FieldInfo field = type.GetField(member, AnyInstance);
                if (field != null)
                {
                    field.SetValue(target, value);
                    return;
                }

                PropertyInfo property = type.GetProperty(member, AnyInstance);
                if (property != null && property.CanWrite)
                {
                    property.SetValue(target, value);
                    return;
                }
            }

            throw new MissingMemberException(target.GetType().Name, member);
        }

        private static object Call(object target, string method, params object[] args)
        {
            if (target == null)
                throw new ArgumentNullException(nameof(target), $"calling '{method}'");

            for (Type type = target.GetType(); type != null; type = type.BaseType)
            {
                foreach (MethodInfo info in type.GetMethods(AnyInstance))
                {
                    if (info.Name != method || info.GetParameters().Length != (args?.Length ?? 0))
                        continue;

                    return info.Invoke(target, args);
                }
            }

            throw new MissingMethodException(target.GetType().Name, method);
        }

        private static object CallStatic(Type type, string method, params object[] args)
        {
            const BindingFlags flags = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            foreach (MethodInfo info in type.GetMethods(flags))
            {
                if (info.Name == method && info.GetParameters().Length == (args?.Length ?? 0))
                    return info.Invoke(null, args);
            }

            throw new MissingMethodException(type.Name, method);
        }

        private static List<T> FindAll<T>() where T : Object =>
            Object.FindObjectsOfType<T>(true).Where(o => o != null).ToList();

        private static T FindAny<T>() where T : Object => FindAll<T>().FirstOrDefault();

        private static string PathOf(Transform t)
        {
            var parts = new List<string>();
            for (; t != null; t = t.parent)
                parts.Add(t.name);
            parts.Reverse();
            return string.Join("/", parts);
        }

        private static string F(Vector3 v) =>
            string.Format(CultureInfo.InvariantCulture, "({0:0.###}, {1:0.###}, {2:0.###})", v.x, v.y, v.z);
    }
}
