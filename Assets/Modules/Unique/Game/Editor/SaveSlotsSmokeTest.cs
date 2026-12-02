using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using CardsChaos.Cards;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json.Linq;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.Localization.Settings;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Vesolovsky.Core.Localization;
using Vesolovsky.Core.Services.Input;
using Vesolovsky.Core.Services.Save;
using Vesolovsky.Core.Services.Steam;
using Vesolovsky.Core.UISystem.UIComponents;
using Vesolovsky.Game.Services.Achievements;
using Vesolovsky.Game.Services.Hud;
using Vesolovsky.Game.Services.Save;
using Vesolovsky.Game.Services.Upgrades;
using Vesolovsky.Game.Views;
using Vesolovsky.Game.Views.Album;
using Vesolovsky.Game.Views.MainMenu;
using Zenject;
using Object = UnityEngine.Object;

namespace Vesolovsky.Game.SmokeTests
{
    /// <summary>
    /// End-to-end play-mode smoke test of save slots + Discovery mode, driven from batchmode:
    ///
    /// <code>
    /// set CARDSCHAOS_SAVE_DIR=D:\some\throwaway\folder   (holding a copy of a legacy gameSave.json)
    /// Unity.exe -batchmode -projectPath D:\MyProjects\CardsChaos -logFile log.txt
    ///           -executeMethod Vesolovsky.Game.SmokeTests.SaveSlotsSmokeTest.Run -smokeOut D:\out\folder
    /// </code>
    ///
    /// (no -quit: it exits on its own, 0 on SMOKE PASS, 1 on SMOKE FAIL, 2 when it refused to start).
    ///
    /// It plays the game the way a player would - menu cards, slot cards, mode tiles, the album
    /// toggle, the pause menu's Main Menu button - by clicking the real buttons, so the real view
    /// code runs. Cards are put in the hand through <see cref="CardHand.PickUp"/>, the call the
    /// room's own pickup ends in.
    ///
    /// <b>Inert unless invoked.</b> Everything hangs off a SessionState flag that only <see cref="Run"/>
    /// sets, and Run refuses to start unless <c>CARDSCHAOS_SAVE_DIR</c> points at a folder other than
    /// the persistent data folder - every save file of the run goes there, never to the real save -
    /// and unless <c>steam_appid.txt</c> in the project root is not a file (so Steam cannot start and
    /// no real achievement can be unlocked). It never saves a scene or an asset.
    ///
    /// Play mode reloads the domain, so the run is split into phases kept in SessionState:
    /// phase 1 is the first play session (steps 1-9a), phase 2 a fresh second one (step 9b).
    /// </summary>
    [InitializeOnLoad]
    public static class SaveSlotsSmokeTest
    {
        private const string Prefix = "[SMOKE]";

        private const string KeyActive = "SaveSlotsSmoke.Active";
        private const string KeyPhase = "SaveSlotsSmoke.Phase";
        private const string KeyStartedAt = "SaveSlotsSmoke.StartedAt";
        private const string KeyFailures = "SaveSlotsSmoke.Failures";
        private const string KeySteps = "SaveSlotsSmoke.Steps";
        private const string KeyOutDir = "SaveSlotsSmoke.OutDir";
        private const string KeySaveDir = "SaveSlotsSmoke.SaveDir";
        private const string KeyFixtureSha = "SaveSlotsSmoke.FixtureSha";
        private const string KeyAbortReason = "SaveSlotsSmoke.Abort";
        private const string KeyTimeout = "SaveSlotsSmoke.Timeout";

        private const int PhaseFirstSession = 1;
        private const int PhaseBetween = 15;
        private const int PhaseSecondSession = 2;
        private const int PhaseFinish = 25;
        private const int PhaseAbort = 99;

        private const string MainMenuScenePath = "Assets/Modules/Unique/Game/MainMenu/MainMenu.unity";
        private const string MainMenuSceneName = "MainMenu";
        private const string GameplaySceneName = "GameplayScene";

        // Every English string the feature writes from code, which must all be in the string table.
        private static readonly string[] FeatureStrings =
        {
            "<b>Load Game</b>", "Choose a save slot", "Slot {0}", "Empty slot", "This save can't be read",
            "Overwrite slot {0}?", "The game saved in this slot will be erased.", "Choose a game mode",
            "Classic", "Discovery", "Every category is in the album from the start",
            "Categories are listed alphabetically", "Every achievement can be earned",
            "The album starts with no categories",
            "Open the album with a card in hand to discover its category",
            "Arrange the categories in any order you like", "The A-to-Z achievement can't be earned",
            "Pick up a card to discover its category", "Click and hold to reorder categories",
            "Hold {0} to reorder categories", "{0} to place, {1} to cancel",
            "<b>New Game</b>", "Last played: {0:yyyy-MM-dd HH:mm}", "Cards collected {0}/{1}",
            "Time played: {0}", "Completed", "BACK",
        };

        private static readonly object FileGate = new object();

        // Per domain. The phase routine, the wait it is on, and what is being done (for the logs).
        private static readonly Stack<IEnumerator> Routine = new Stack<IEnumerator>();
        private static Waiter _waiter;
        private static bool _lastWaitOk;
        private static bool _routineRunning;
        private static Action _onRoutineDone;
        private static bool _phaseStartedInThisDomain;
        private static bool _exitRequested;
        private static double _exitRequestedAt;
        private static volatile string _context = "boot";
        private static bool _fatal;

        // Step bookkeeping (per domain; the summary is kept in SessionState).
        private static string _stepId;
        private static string _stepName;
        private static int _stepFailures;

        private static readonly Dictionary<string, int> WarningCounts = new Dictionary<string, int>();

        // Values carried between steps of the first session.
        private static readonly List<string> PickedSets = new List<string>();
        private static string _expectedOpenSet;

        static SaveSlotsSmokeTest()
        {
            if (!SessionState.GetBool(KeyActive, false))
                return;

            Hook();
        }

        // =========================================================================================
        // Entry point
        // =========================================================================================

        /// <summary>The -executeMethod entry point.</summary>
        public static void Run()
        {
            string outDir = CommandLineValue("-smokeOut")
                            ?? Path.Combine(Directory.GetParent(Application.dataPath).FullName, "Temp", "SaveSlotsSmoke");
            Directory.CreateDirectory(outDir);

            SessionState.SetString(KeyOutDir, outDir);
            ResetOutputFiles(outDir);

            Application.logMessageReceivedThreaded += OnLog;
            _context = "preflight";

            Note("INFO", $"Smoke test starting. Output: {outDir}");

            string refusal = Preflight(out string saveDir, out string fixtureSha);
            if (refusal != null)
            {
                Note("ABORT", "Refusing to start: " + refusal);
                Debug.Log($"{Prefix} SMOKE FAIL: refused to start - {refusal}");
                EditorApplication.Exit(2);
                return;
            }

            float timeout = 600f;
            if (float.TryParse(CommandLineValue("-smokeTimeout"), NumberStyles.Float, CultureInfo.InvariantCulture, out float t) && t > 0f)
                timeout = t;

            SessionState.SetString(KeySaveDir, saveDir);
            SessionState.SetString(KeyFixtureSha, fixtureSha);
            SessionState.SetFloat(KeyStartedAt, (float)EditorApplication.timeSinceStartup);
            SessionState.SetFloat(KeyTimeout, timeout);
            SessionState.SetInt(KeyFailures, 0);
            SessionState.SetString(KeySteps, string.Empty);
            SessionState.SetString(KeyAbortReason, string.Empty);
            SessionState.SetInt(KeyPhase, PhaseFirstSession);
            SessionState.SetBool(KeyActive, true);

            EditorSceneManager.OpenScene(MainMenuScenePath, OpenSceneMode.Single);

            Application.logMessageReceivedThreaded -= OnLog;
            Hook();

            Note("INFO", "Entering play mode (session 1).");
            EditorApplication.EnterPlaymode();
        }

        /// <summary>
        /// Everything that must hold before play mode is entered. Returns why not, or null.
        /// </summary>
        private static string Preflight(out string saveDir, out string fixtureSha)
        {
            saveDir = null;
            fixtureSha = null;

            string fromEnvironment = Environment.GetEnvironmentVariable(SaveFileIo.EditorDirectoryVariable);
            if (string.IsNullOrWhiteSpace(fromEnvironment))
                return $"{SaveFileIo.EditorDirectoryVariable} is not set.";

            fromEnvironment = fromEnvironment.Trim().Trim('"');
            if (!Directory.Exists(fromEnvironment))
                return $"{SaveFileIo.EditorDirectoryVariable} names a folder that does not exist: {fromEnvironment}";

            // The warning is said once per folder per domain; forget that it was said so resolving
            // the folder below says it again, into this run's log, where it can be confirmed.
            typeof(SaveFileIo).GetField("_loggedEditorDirectory", BindingFlags.NonPublic | BindingFlags.Static)
                ?.SetValue(null, null);

            string real = Path.GetFullPath(Application.persistentDataPath);
            string resolved = Path.GetFullPath(SaveFileIo.SaveDirectory);

            if (string.Equals(resolved.TrimEnd('\\', '/'), real.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
                return "SaveFileIo resolves to the real persistent data folder.";

            if (!string.Equals(resolved.TrimEnd('\\', '/'), Path.GetFullPath(fromEnvironment).TrimEnd('\\', '/'),
                    StringComparison.OrdinalIgnoreCase))
                return $"SaveFileIo resolves to '{resolved}', not the env folder '{fromEnvironment}'.";

            if (!string.IsNullOrEmpty(SaveFileIo.DirectoryOverride))
                return "SaveFileIo.DirectoryOverride is set.";

            if (!LogFileContains($"{SaveFileIo.EditorDirectoryVariable} is set"))
                return "The SaveFileIo env-var warning was not seen in the log.";

            string projectRoot = Directory.GetParent(Application.dataPath).FullName;
            if (File.Exists(Path.Combine(projectRoot, "steam_appid.txt")))
                return "steam_appid.txt is a file in the project root - Steam would start.";

            if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("SteamAppId"))
                || !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("SteamGameId")))
                return "SteamAppId/SteamGameId is set in the environment.";

            string slot1 = Path.Combine(resolved, "gameSave.json");
            if (!File.Exists(slot1))
                return "No gameSave.json fixture in the save folder.";

            if (File.Exists(Path.Combine(resolved, "gameSaveSlots.json")))
                return "The save folder already holds gameSaveSlots.json - the fixture must be a legacy save.";

            saveDir = resolved;
            fixtureSha = Sha1(slot1);

            Note("INFO", $"Save folder: {resolved} (real: {real}). Fixture sha1 {fixtureSha}.");
            return null;
        }

        private static bool _envWarningSeen;

        private static bool LogFileContains(string text)
        {
            // Resolving a path is what logs the warning; it was resolved in Preflight just above,
            // and OnLog marks it seen.
            return _envWarningSeen;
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

        private static int Phase
        {
            get => SessionState.GetInt(KeyPhase, 0);
            set => SessionState.SetInt(KeyPhase, value);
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

            try
            {
                TickPhases();
            }
            catch (Exception e)
            {
                Note("FAIL", $"Driver exception: {e}");
                Abort("driver exception: " + e.Message);
            }
        }

        private static void TickPhases()
        {
            float startedAt = SessionState.GetFloat(KeyStartedAt, (float)Now);
            float timeout = SessionState.GetFloat(KeyTimeout, 600f);

            if (Phase != PhaseAbort && Now - startedAt > timeout)
            {
                Abort($"global timeout of {timeout:0} s in step {_stepId} ({_context})");
            }

            switch (Phase)
            {
                case PhaseFirstSession:
                    if (EditorApplication.isPlaying && !_phaseStartedInThisDomain)
                    {
                        _phaseStartedInThisDomain = true;
                        StartRoutine(FirstSession(), () =>
                        {
                            Phase = PhaseBetween;
                            Note("INFO", "Session 1 done; leaving play mode.");
                            EditorApplication.ExitPlaymode();
                        });
                    }

                    break;

                case PhaseBetween:
                    if (!EditorApplication.isPlaying && !EditorApplication.isPlayingOrWillChangePlaymode)
                    {
                        _context = "between sessions";
                        BetweenSessions();
                        FlushWarningCounts();
                        _phaseStartedInThisDomain = false;
                        Phase = PhaseSecondSession;
                        Note("INFO", "Entering play mode (session 2, fresh domain).");
                        EditorApplication.EnterPlaymode();
                    }

                    break;

                case PhaseSecondSession:
                    if (EditorApplication.isPlaying && !_phaseStartedInThisDomain)
                    {
                        _phaseStartedInThisDomain = true;
                        StartRoutine(SecondSession(), () =>
                        {
                            Phase = PhaseFinish;
                            Note("INFO", "Session 2 done; leaving play mode.");
                            EditorApplication.ExitPlaymode();
                        });
                    }

                    break;

                case PhaseFinish:
                case PhaseAbort:
                    if (!EditorApplication.isPlaying && !EditorApplication.isPlayingOrWillChangePlaymode)
                    {
                        Finish();
                        return;
                    }

                    // Stuck in play mode after asking to leave: give it 60 s, then exit anyway.
                    if (_exitRequested && Now - _exitRequestedAt > 60)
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

                    // Unwind to the step's Guarded wrapper (depth 2), which moves on to the next
                    // step - and that one, seeing the fatal flag, records itself as skipped.
                    if (Routine.Count <= 2)
                        Routine.Clear();
                    else
                        while (Routine.Count > 2)
                            Routine.Pop();

                    continue;
                }

                // An Abort from inside the step tears the routine down under us.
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

        private static void Abort(string reason)
        {
            if (Phase == PhaseAbort)
                return;

            SessionState.SetString(KeyAbortReason, reason);
            Note("ABORT", reason);
            CountFailure();

            Phase = PhaseAbort;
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

        private static void Finish()
        {
            _context = "finish";

            string saveDir = SaveDir;
            if (saveDir != null && Directory.Exists(saveDir))
                Note("INFO", "Final save folder listing:\n" + ListFolder(saveDir));

            int failures = SessionState.GetInt(KeyFailures, 0);
            string steps = SessionState.GetString(KeySteps, string.Empty);
            string abort = SessionState.GetString(KeyAbortReason, string.Empty);

            FlushWarningCounts();

            string verdict = failures == 0
                ? "SMOKE PASS"
                : $"SMOKE FAIL: {failures} failed check(s){(string.IsNullOrEmpty(abort) ? string.Empty : "; aborted: " + abort)}";

            Note("RESULT", "Steps: " + steps);
            Note("RESULT", verdict);
            Debug.Log($"{Prefix} {verdict}");

            SessionState.SetBool(KeyActive, false);
            EditorApplication.update -= Tick;
            Application.logMessageReceivedThreaded -= OnLog;

            EditorApplication.Exit(failures == 0 ? 0 : 1);
        }

        // =========================================================================================
        // Logging and checks
        // =========================================================================================

        private static void ResetOutputFiles(string outDir)
        {
            foreach (string name in new[] { "smoke_results.txt", "smoke_errors.txt", "smoke_warnings.txt" })
            {
                string path = Path.Combine(outDir, name);
                if (File.Exists(path))
                    File.Delete(path);
            }
        }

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
            Append("smoke_results.txt", line);
            Debug.Log($"{Prefix} {line}");
        }

        private static void OnLog(string condition, string stackTrace, LogType type)
        {
            if (condition != null && condition.Contains(SaveFileIo.EditorDirectoryVariable + " is set"))
                _envWarningSeen = true;

            if (condition != null && condition.StartsWith(Prefix, StringComparison.Ordinal))
                return;

            string ctx = _context;

            switch (type)
            {
                case LogType.Error:
                case LogType.Exception:
                case LogType.Assert:
                    Append("smoke_errors.txt",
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

                    Append("smoke_warnings.txt", $"----- {DateTime.Now:HH:mm:ss.fff} Warning during [{ctx}] (step {_stepId})\n{condition}");
                    break;
            }
        }

        private static void FlushWarningCounts()
        {
            lock (FileGate)
            {
                var repeated = WarningCounts.Where(kv => kv.Value > 3).OrderByDescending(kv => kv.Value).ToList();
                if (repeated.Count == 0)
                    return;

                var sb = new StringBuilder("----- repeated warnings in the last domain (count, first line):\n");
                foreach (var kv in repeated)
                    sb.AppendLine($"{kv.Value,6}  {kv.Key}");

                try
                {
                    File.AppendAllText(Path.Combine(OutDir, "smoke_warnings.txt"), sb.ToString(), Encoding.UTF8);
                }
                catch (Exception)
                {
                }

                WarningCounts.Clear();
            }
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

        private static void BeginStep(string id, string name)
        {
            _stepId = id;
            _stepName = name;
            _stepFailures = 0;
            _context = $"step {id}: {name}";
            Note("STEP", $"=== {id}. {name} ===");
        }

        private static void EndStep(string extra = null)
        {
            string verdict = _stepFailures == 0 ? "PASS" : $"FAIL({_stepFailures})";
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

        // =========================================================================================
        // Session 1
        // =========================================================================================

        private static IEnumerator FirstSession()
        {
            _fatal = false;
            yield return Guarded("1", "Menu boot with the legacy save", Step1MenuBoot);
            yield return Guarded("2", "New Game opens the slot popup", Step2NewGamePopup);
            yield return Guarded("3", "Empty slot 2 -> Discovery tile -> room", Step3StartDiscovery);
            yield return Guarded("4", "Empty-hand album in Discovery", Step4EmptyAlbum);
            yield return Guarded("5", "Discover 3 sets from the hand", Step5Discover);
            yield return Guarded("6", "Reorder", Step6Reorder);
            yield return Guarded("7", "Save + pause-menu Main Menu", Step7SaveAndMenu);
            yield return Guarded("8", "Load Game -> slot 1 (Classic)", Step8LoadSlot1);
            yield return Guarded("9a", "Back to the menu, leave play mode", Step9aBackToMenu);
        }

        private static IEnumerator Guarded(string id, string name, Func<IEnumerator> step)
        {
            if (_fatal)
            {
                SkipStep(id, name, "an earlier step could not reach its precondition");
                yield break;
            }

            yield return step();
        }

        // ----- Step 1 ----------------------------------------------------------------------------

        private static IEnumerator Step1MenuBoot()
        {
            BeginStep("1", "Menu boot with the legacy save");

            yield return Wait(() => ProjectContext.HasInstance && SaveService != null && SaveService.CurrentSave != null,
                120, "ProjectContext + save loaded");
            if (!_lastWaitOk)
            {
                Fatal("the save never loaded");
                EndStep();
                yield break;
            }

            // Safety first: the save folder and Steam.
            string resolved = Path.GetFullPath(SaveFileIo.SaveDirectory).TrimEnd('\\', '/');
            if (!Check(string.Equals(resolved, SaveDir.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase),
                    $"SaveFileIo.SaveDirectory in play mode is the temp folder ({resolved})"))
            {
                Abort("save folder is not the temp folder in play mode");
                yield break;
            }

            ISteamService steam = ProjectContext.Instance.Container.TryResolve<ISteamService>();
            bool steamUp = steam != null && steam.IsInitialized;
            if (!Check(!steamUp, $"Steam is NOT initialized (service {(steam == null ? "unbound" : "bound")}, IsInitialized={steamUp})"))
            {
                Abort("Steam initialized - stopping before anything can unlock an achievement");
                yield break;
            }

            yield return Wait(() => MenuReady(), 120, "MainMenuView shown and fan dealt");
            if (!Check(_lastWaitOk, "Main menu is up and its fan dealt"))
            {
                Fatal("menu never came up");
                EndStep();
                yield break;
            }

            ISaveSlots slots = Slots;
            GameSave save = SaveService.CurrentSave;

            Check(slots.ActiveSlot == 1, $"ActiveSlot == 1 (is {slots.ActiveSlot})");
            Check(slots.ActiveMode == GameMode.Classic, $"ActiveMode == Classic (is {slots.ActiveMode})");
            Check(save.IsStarted(), "CurrentSave.IsStarted()");
            Check(save.Mode == GameMode.Classic && save.DiscoveredSets == null,
                $"save.Mode Classic, DiscoveredSets null (Mode={save.Mode}, DiscoveredSets={(save.DiscoveredSets == null ? "null" : save.DiscoveredSets.Count.ToString())})");

            MainMenuCardFan fan = FindAny<MainMenuCardFan>();
            MainMenuCard cont = fan.Find(MainMenuAction.Continue);
            MainMenuCard load = fan.Find(MainMenuAction.LoadGame);

            Check(cont != null && cont.IsShown, "Continue card visible");
            Check(load != null && load.IsShown, "Load Game card visible");

            List<MainMenuCard> shown = fan.ShownCards.ToList();
            int ci = shown.IndexOf(cont);
            Check(ci >= 0 && ci + 1 < shown.Count && shown[ci + 1] == load,
                "Load Game sits right after Continue in the fan (" + string.Join(", ", shown.Select(c => c.Action.ToString())) + ")");

            Note("INFO", $"Card lines: Continue='{SubLabel(cont)}', LoadGame='{SubLabel(load)}', Album='{SubLabel(fan.Find(MainMenuAction.Album))}'");
            Check(string.IsNullOrEmpty(SubLabel(load)) || !SubLabelShown(load), "Load Game card has no sub-line");

            // Give anything that might write at boot a moment to do it.
            yield return Sleep(2f);

            Check(!File.Exists(Path.Combine(SaveDir, SaveFileIo.IndexFileName)), "No gameSaveSlots.json written at boot");
            Check(Sha1(SlotFile(1)) == SessionState.GetString(KeyFixtureSha, ""), "gameSave.json unchanged at boot (sha1)");
            Check(Directory.GetFiles(SaveDir).Length == 1,
                "Only gameSave.json in the save folder at boot: " + string.Join(", ", Directory.GetFiles(SaveDir).Select(Path.GetFileName)));

            EndStep();
        }

        // ----- Step 2 ----------------------------------------------------------------------------

        private static IEnumerator Step2NewGamePopup()
        {
            BeginStep("2", "New Game opens the slot popup");

            MainMenuCardFan fan = FindAny<MainMenuCardFan>();
            double t0 = Now;

            yield return ClickMenuCard(fan, MainMenuAction.NewGame, () => SlotsView() != null);
            yield return Wait(() => SlotsViewReady(), 30, "SaveSlotsView shown, slots read");
            if (!Check(_lastWaitOk, $"SaveSlotsView up with slots read ({Now - t0:0.00} s after the click)"))
            {
                Fatal("slot popup never became ready");
                EndStep();
                yield break;
            }

            SaveSlotsView view = SlotsView();
            Check(((ISaveSlotsViewModel)GetViewModel(view)).Purpose == SaveSlotsPurpose.NewGame, "Purpose NewGame");

            SaveSlotCard[] cards = (SaveSlotCard[])Get(view, "slotCards");
            Check(cards != null && cards.Length == 3, $"3 slot cards (got {cards?.Length})");

            SaveSlotCard c1 = cards[0], c2 = cards[1], c3 = cards[2];
            Check(c1.HasSummary && c1.Summary.Slot == 1 && c1.IsOccupied && c1.Summary.Mode == GameMode.Classic && c1.Summary.IsActive,
                $"Slot 1 occupied Classic active ({Describe(c1.Summary)})");
            Check(c1.Summary.TotalCards > 0 && c1.Summary.CardsCollected == 149 && c1.Summary.PlaytimeSeconds > 2000,
                $"Slot 1 summary carries the legacy progress (collected {c1.Summary.CardsCollected}/{c1.Summary.TotalCards}, {c1.Summary.PlaytimeSeconds:0} s)");
            Check(c2.HasSummary && c2.IsEmpty && !c2.Summary.Exists, $"Slot 2 empty ({Describe(c2.Summary)})");
            Check(c3.HasSummary && c3.IsEmpty && !c3.Summary.Exists, $"Slot 3 empty ({Describe(c3.Summary)})");
            Check(c1.IsClickable && c2.IsClickable && c3.IsClickable, "All three slots clickable on New Game");

            Check(TextOf(Get(view, "titleLabel")) == LocalizedText.Get("<b>New Game</b>"),
                $"Title reads New Game ('{TextOf(Get(view, "titleLabel"))}')");

            foreach (SaveSlotCard card in cards)
                Note("INFO", $"Slot card {card.Slot} texts: {ActiveTexts(card.gameObject)}");

            CheckNoRawText(view.gameObject, "slot popup (slots page)");
            CheckFeatureStringsInTable();

            EndStep();
        }

        // ----- Step 3 ----------------------------------------------------------------------------

        private static IEnumerator Step3StartDiscovery()
        {
            BeginStep("3", "Empty slot 2 -> Discovery tile -> room");

            SaveSlotsView view = SlotsView();
            SaveSlotCard[] cards = (SaveSlotCard[])Get(view, "slotCards");

            Check(Click(cards[1].Button), "Clicked slot 2");
            yield return Wait(() => PageOf(view) == "Modes" && !(bool)Get(view, "_pageTransition"), 10, "modes page");
            if (!Check(_lastWaitOk, "Modes page shown, no overwrite question for an empty slot"))
            {
                Fatal("modes page never showed");
                EndStep();
                yield break;
            }

            Check(FindAll<ConfirmationPopupView>().All(p => !p.IsShown), "No confirmation popup for the empty slot");

            GameModeTile[] tiles = (GameModeTile[])Get(view, "modeTiles");
            foreach (GameModeTile tile in tiles)
            {
                string texts = ActiveTexts(tile.gameObject, includeInactive: true);
                Note("INFO", $"Tile {tile.Mode}: {texts}");
                Check(texts.Contains("\u2022"), $"Tile {tile.Mode} has bullet lines");
            }

            CheckNoRawText(view.gameObject, "slot popup (modes page)");

            GameModeTile discovery = tiles.FirstOrDefault(t => t.Mode == GameMode.Discovery);
            if (!Check(discovery != null, "Discovery tile exists"))
            {
                Fatal("no Discovery tile");
                EndStep();
                yield break;
            }

            Check(!File.Exists(SlotFile(2)), "Nothing written to slot 2 before the tile is clicked");

            double t0 = Now;
            Check(Click(discovery.Button), "Clicked the Discovery tile");

            yield return Wait(() => Slots.ActiveSlot == 2, 30, "ActiveSlot == 2");
            double tSwitch = Now - t0;
            Check(_lastWaitOk, $"Slot switch to 2 done in {tSwitch:0.000} s");

            yield return Wait(() => SceneLoaded(GameplaySceneName), 240, "GameplayScene loaded");
            double tScene = Now - t0;
            if (!Check(_lastWaitOk, $"GameplayScene loaded {tScene:0.0} s after the click"))
            {
                Fatal("gameplay scene never loaded");
                EndStep();
                yield break;
            }

            yield return Wait(() => RoomReady(), 120, "room ready (album view set up)");
            if (!Check(_lastWaitOk, $"Room ready {Now - t0:0.0} s after the click"))
            {
                Fatal("room never became ready");
                EndStep();
                yield break;
            }

            Note("TIMING", $"New Game slot 2 Discovery: switch {tSwitch:0.000} s, scene {tScene:0.0} s");

            GameSave save = SaveService.CurrentSave;
            Check(Slots.ActiveSlot == 2, "ActiveSlot == 2");
            Check(Slots.ActiveMode == GameMode.Discovery, $"ActiveMode Discovery (is {Slots.ActiveMode})");
            Check(save.Mode == GameMode.Discovery, "save.Mode Discovery");
            Check(save.AlphabeticalRun == AlphabeticalRunState.Broken, $"AlphabeticalRun Broken (is {save.AlphabeticalRun})");
            Check(save.DiscoveredSets != null, $"DiscoveredSets is a list (count {save.DiscoveredSets?.Count})");

            Check(File.Exists(SlotFile(2)), "gameSave_2.json exists");
            Check(File.Exists(IndexFile), "gameSaveSlots.json exists");
            Check(ReadIndex() == 2, $"gameSaveSlots.json LastSlot == 2 ({SafeRead(IndexFile)})");

            JObject s2 = ParseOrNull(SlotFile(2));
            Check(s2 != null && (int?)s2["Mode"] == 1 && (int?)s2["AlphabeticalRun"] == 2 && s2["DiscoveredSets"] is JArray,
                $"gameSave_2.json: Mode 1, AlphabeticalRun 2, DiscoveredSets array ({Brief(s2)})");

            CheckSlot1StillLegacy();

            Note("INFO", "Save folder now:\n" + ListFolder(SaveDir));
            EndStep();
        }

        /// <param name="playedSince">Slot 1 has been played in this run (step 8), so its clock
        /// and session count have legitimately moved on; only its collection must be the same.</param>
        private static void CheckSlot1StillLegacy(bool playedSince = false)
        {
            JObject fixture = ParseOrNull(FixturePath);
            JObject s1 = ParseOrNull(SlotFile(1));

            if (!Check(s1 != null, "gameSave.json (slot 1) parses"))
                return;

            if (fixture == null)
            {
                Note("INFO", "(no fixture copy to compare against)");
                return;
            }

            bool same = Sha1(SlotFile(1)) == SessionState.GetString(KeyFixtureSha, "");
            Note("INFO", $"gameSave.json byte-identical to the fixture: {same}");

            Check(((JArray)s1["Album"])?.Count == ((JArray)fixture["Album"])?.Count,
                $"slot 1 Album count same as fixture ({((JArray)s1["Album"])?.Count})");
            Check((int?)s1["PlayerStats"]?["CorrectlyPlacedCards"] == (int?)fixture["PlayerStats"]?["CorrectlyPlacedCards"],
                "slot 1 PlayerStats.CorrectlyPlacedCards same as fixture");
            double playtimeNow = (double?)s1["PlayerStats"]?["PlaytimeSeconds"] ?? -1;
            double playtimeFixture = (double?)fixture["PlayerStats"]?["PlaytimeSeconds"] ?? -2;
            if (playedSince)
                Check(playtimeNow >= playtimeFixture && playtimeNow < playtimeFixture + 3600,
                    $"slot 1 PlaytimeSeconds carried on from the fixture ({playtimeFixture:0.0} -> {playtimeNow:0.0})");
            else
                Check(Math.Abs(playtimeNow - playtimeFixture) < 0.01, $"slot 1 PlaytimeSeconds same as fixture ({playtimeNow:0.0})");
            Check(((JArray)s1["World"]?["GroundCards"])?.Count == ((JArray)fixture["World"]?["GroundCards"])?.Count,
                $"slot 1 World.GroundCards count same as fixture ({((JArray)s1["World"]?["GroundCards"])?.Count})");
            Check(((int?)s1["Mode"] ?? 0) == 0, $"slot 1 Mode absent or Classic ({s1["Mode"]})");
            Check(s1["DiscoveredSets"] == null || s1["DiscoveredSets"].Type == JTokenType.Null, "slot 1 has no DiscoveredSets");
        }

        // ----- Step 4 ----------------------------------------------------------------------------

        private static IEnumerator Step4EmptyAlbum()
        {
            BeginStep("4", "Empty-hand album in Discovery");

            CardHand hand = FindAny<CardHand>();
            if (!Check(hand != null, "CardHand found"))
            {
                Fatal("no hand");
                EndStep();
                yield break;
            }

            Note("INFO", $"Hand holds {hand.Cards.Count} card(s) at the start of the Discovery game; RoomIsLive={Vesolovsky.Core.Services.WorldInteractionLock.RoomIsLive}");
            Check(hand.Cards.Count == 0, "Hand empty at the start of a new game");

            CardAlbumView album = RoomAlbum();
            ICardAlbumViewModel vm = (ICardAlbumViewModel)GetViewModel(album);

            Check(vm.IsDiscovery, "Album VM IsDiscovery");

            yield return OpenAlbum(album, vm);
            if (!vm.IsOpen.Value)
            {
                Fatal("album would not open");
                EndStep();
                yield break;
            }

            List<AlbumSetButton> buttons = SetButtons(album);
            Check(buttons.Count == 0, $"0 category buttons (got {buttons.Count}: {Ids(buttons)})");

            int total = CollectionSetCount(vm);
            Check(vm.TotalCount == total && total > 0, $"TotalCount {vm.TotalCount} == collection sets {total}");

            TMP_Text empty = (TMP_Text)Get(album, "emptyStateLabel");
            TMP_Text counter = (TMP_Text)Get(album, "counterLabel");
            TMP_Text hint = (TMP_Text)Get(album, "reorderHintLabel");

            string locale = LocalizationSettings.SelectedLocale != null ? LocalizationSettings.SelectedLocale.Identifier.Code : "(none)";
            Note("INFO", $"Selected locale: {locale}");

            string expectedEmpty = LocalizedText.Get("Pick up a card to discover its category");
            Check(empty != null && empty.gameObject.activeInHierarchy, "Empty-state label active");
            Check(empty != null && empty.text == expectedEmpty, $"Empty-state text '{empty?.text}' == '{expectedEmpty}'");
            if (locale.StartsWith("en", StringComparison.OrdinalIgnoreCase))
                Check(empty != null && empty.text == "Pick up a card to discover its category", "Empty-state text is the English line");

            Check(counter != null && counter.gameObject.activeInHierarchy && counter.text == $"0/{total}",
                $"Counter '{counter?.text}' == '0/{total}'");
            Check(hint != null && hint.gameObject.activeInHierarchy && !string.IsNullOrWhiteSpace(hint.text),
                $"Reorder hint visible: '{hint?.text}'");

            object setName = Get(album, "setName");
            string header = setName == null ? "(none)" : (string)setName.GetType().GetProperty("CurrentText")?.GetValue(setName);
            string progress = TextOf(Get(album, "collectionProgressText"));
            string page = TextOf(Get(album, "pageText"));
            Check(string.IsNullOrEmpty(header) && string.IsNullOrEmpty(progress) && string.IsNullOrEmpty(page),
                $"Header placeholders cleared (set '{header}', progress '{progress}', page '{page}')");

            CheckNoRawText(album.gameObject, "Discovery album (empty)");

            yield return CloseAlbum(album, vm);
            EndStep();
        }

        // ----- Step 5 ----------------------------------------------------------------------------

        private static IEnumerator Step5Discover()
        {
            BeginStep("5", "Discover 3 sets from the hand");

            CardHand hand = FindAny<CardHand>();
            CardAlbumView album = RoomAlbum();
            ICardAlbumViewModel vm = (ICardAlbumViewModel)GetViewModel(album);
            IAlbumSetOrder order = SceneResolve<IAlbumSetOrder>();

            // Three loose floor cards from three different collection sets.
            var bySet = new Dictionary<string, CardsChaos.Cards.Card>();
            foreach (CardsChaos.Cards.Card card in FindAll<CardsChaos.Cards.Card>())
            {
                if (card == null || card.IsHeld || card.Identity == null || string.IsNullOrEmpty(card.Identity.SetId))
                    continue;
                if (card.House != null || card.GetComponentInParent<CardStackContainer>() != null)
                    continue;
                if (!card.gameObject.activeInHierarchy)
                    continue;

                CardSetDefinition set = vm.FindSet(card.Identity.SetId);
                if (set == null || !set.CountsTowardCollection || bySet.ContainsKey(set.SetId))
                    continue;

                bySet[set.SetId] = card;
            }

            Note("INFO", $"{bySet.Count} distinct collection sets lying loose in the room");
            if (!Check(bySet.Count >= 3, "At least 3 sets available on the floor"))
            {
                Fatal("not enough floor cards");
                EndStep();
                yield break;
            }

            // Spread out in the alphabetical order, then picked up C, A, B: the top of the hand is
            // then B, the middle one, which tells "opens the top card's set" from "opens the
            // first/last new row".
            List<string> alpha = order.GetOrderedSets().Where(s => s != null && bySet.ContainsKey(s.SetId)).Select(s => s.SetId).ToList();
            string a = alpha[0], b = alpha[alpha.Count / 2], c = alpha[alpha.Count - 1];
            PickedSets.Clear();
            PickedSets.AddRange(new[] { a, b, c });
            _expectedOpenSet = b;

            foreach (string setId in new[] { c, a, b })
            {
                CardsChaos.Cards.Card card = bySet[setId];
                bool picked = hand.PickUp(card);
                Check(picked, $"PickUp {card.name} (set {setId})");
                yield return Sleep(0.4f);
            }

            Check(hand.Cards.Count == 3, $"Hand holds 3 cards ({hand.Cards.Count})");
            string top = hand.Cards.Count > 0 ? hand.Cards[0].Identity.SetId : null;
            Check(top == b, $"Top hand card is set {b} (is {top})");

            int discoveredBefore = vm.DiscoveredCount;

            yield return OpenAlbum(album, vm);
            yield return WaitRevealDone(album);

            List<string> rows = SetButtons(album).Select(x => x.Set.SetId).ToList();
            Check(rows.SequenceEqual(new[] { a, b, c }), $"Rows appended alphabetically: [{string.Join(", ", rows)}] == [{a}, {b}, {c}]");

            List<string> saved = SaveService.CurrentSave.DiscoveredSets ?? new List<string>();
            Check(saved.SequenceEqual(new[] { a, b, c }), $"save.DiscoveredSets [{string.Join(", ", saved)}]");
            Check(discoveredBefore == 0 && vm.DiscoveredCount == 3, $"DiscoveredCount 0 -> {vm.DiscoveredCount}");

            AlbumSetButton open = (AlbumSetButton)Get(album, "_openSet");
            Check(open != null && open.Set.SetId == b, $"Open set is the top hand card's set {b} (is {open?.Set?.SetId})");

            TMP_Text empty = (TMP_Text)Get(album, "emptyStateLabel");
            TMP_Text counter = (TMP_Text)Get(album, "counterLabel");
            int total = vm.TotalCount;
            Check(empty == null || !empty.gameObject.activeInHierarchy, "Empty-state label hidden");
            Check(counter != null && counter.text == $"3/{total}", $"Counter '{counter?.text}' == '3/{total}'");

            foreach (AlbumSetButton row in SetButtons(album))
            {
                CanvasGroup group = row.GetComponent<CanvasGroup>();
                Check(group == null || group.alpha > 0.99f, $"Row {row.Set.SetId} fully revealed (alpha {(group == null ? 1f : group.alpha):0.00})");
            }

            yield return CloseAlbum(album, vm);
            yield return OpenAlbum(album, vm);
            yield return WaitRevealDone(album);

            rows = SetButtons(album).Select(x => x.Set.SetId).ToList();
            Check(rows.SequenceEqual(new[] { a, b, c }), $"Reopen: same 3 rows, no duplicates [{string.Join(", ", rows)}]");
            saved = SaveService.CurrentSave.DiscoveredSets ?? new List<string>();
            Check(saved.Count == 3 && saved.Distinct().Count() == 3, $"Reopen: DiscoveredSets still 3 distinct [{string.Join(", ", saved)}]");
            Check(((System.Collections.ICollection)Get(album, "_pendingReveal")).Count == 0, "Nothing left pending reveal");

            EndStep();
        }

        // ----- Step 6 ----------------------------------------------------------------------------

        private static IEnumerator Step6Reorder()
        {
            BeginStep("6", "Reorder");

            CardAlbumView album = RoomAlbum();
            ICardAlbumViewModel vm = (ICardAlbumViewModel)GetViewModel(album);

            if (!vm.IsOpen.Value)
            {
                yield return OpenAlbum(album, vm);
                yield return WaitRevealDone(album);
            }

            List<string> before = new List<string>(SaveService.CurrentSave.DiscoveredSets);
            string moved = before[before.Count - 1];

            bool ok = vm.MoveSet(moved, 0);
            List<string> after = new List<string>(SaveService.CurrentSave.DiscoveredSets);
            Check(ok, $"VM.MoveSet({moved}, 0) returned true");
            Check(after.Count == 3 && after[0] == moved && after.Skip(1).SequenceEqual(before.Take(2)),
                $"save.DiscoveredSets reordered [{string.Join(", ", before)}] -> [{string.Join(", ", after)}]");
            Check(Coordinator.HasUnsavedChanges, "Coordinator marked dirty by the move");
            Check(!vm.MoveSet(moved, 0), "Moving it to where it already is returns false");

            // The view list catches up on the next open.
            yield return CloseAlbum(album, vm);
            yield return OpenAlbum(album, vm);
            yield return WaitRevealDone(album);
            List<string> rows = SetButtons(album).Select(x => x.Set.SetId).ToList();
            Check(rows.SequenceEqual(after), $"Rows follow the save order on reopen [{string.Join(", ", rows)}]");

            // Optional: the real mouse hold-and-drag path, driven through the Input System.
            yield return TryMouseReorder(album, vm);

            yield return CloseAlbum(album, vm);
            EndStep();
        }

        private static IEnumerator TryMouseReorder(CardAlbumView album, ICardAlbumViewModel vm)
        {
            Mouse mouse = Mouse.current;
            Mouse added = null;
            if (mouse == null)
            {
                // Batchmode has no mouse; give the run a virtual one for the length of the gesture.
                added = InputSystem.AddDevice<Mouse>("SmokeTestMouse");
                mouse = added;
                SetMouse(mouse, Vector2.zero, false);
                yield return null;
                Note("INFO", $"Mouse reorder: added a virtual mouse (Mouse.current is it: {Mouse.current == added})");
            }

            try
            {
                IEnumerator gesture = MouseReorderGesture(album, mouse);
                while (gesture.MoveNext())
                    yield return gesture.Current;
            }
            finally
            {
                SetMouse(mouse, Vector2.zero, false);
                if (added != null)
                    InputSystem.RemoveDevice(added);
            }
        }

        private static IEnumerator MouseReorderGesture(CardAlbumView album, Mouse mouse)
        {
            if (!ActiveInputScheme.IsKeyboardMouse)
            {
                Note("OPTIONAL", $"Mouse reorder: INCONCLUSIVE - input scheme is {ActiveInputScheme.Current}");
                yield break;
            }

            var host = (IAlbumCategoryReorderHost)album;
            yield return Wait(() => host.MayReorder(), 3, "MayReorder", quiet: true);
            if (!_lastWaitOk)
            {
                Note("OPTIONAL", "Mouse reorder: INCONCLUSIVE - MayReorder stayed false");
                yield break;
            }

            List<AlbumSetButton> buttons = SetButtons(album);
            AlbumSetButton row = buttons[0];
            AlbumSetButton lastRow = buttons[buttons.Count - 1];
            string rowId = row.Set.SetId;
            List<string> before = new List<string>(SaveService.CurrentSave.DiscoveredSets);

            Vector2 from = ScreenCentre((RectTransform)row.transform);
            Vector2 to = ScreenCentre((RectTransform)lastRow.transform) + new Vector2(0f, -4f);

            object reorder = Get(album, "_reorder");
            string State() => Get(reorder, "_state").ToString();

            // Hover first, then press - the order a hand on a mouse does it in. If the UI input
            // module turns the press into a pointer-down on the row itself, nothing more is
            // needed; otherwise the press is delivered to the row the way the event system would.
            SetMouse(mouse, from, false);
            yield return null;
            yield return null;
            SetMouse(mouse, from, true);
            yield return null;
            yield return null;

            bool viaModule = State() != "Idle";
            if (!viaModule)
            {
                var ped = new PointerEventData(EventSystem.current)
                {
                    button = PointerEventData.InputButton.Left,
                    position = from,
                    pressPosition = from,
                };
                ExecuteEvents.Execute(row.gameObject, ped, ExecuteEvents.pointerDownHandler);
            }

            Note("INFO", $"Mouse reorder: pressed at {from} on {rowId} (pointer-down {(viaModule ? "from the UI input module" : "sent to the row")}); reorder state {State()}, mouse pressed reads {mouse.leftButton.isPressed}, scheme {ActiveInputScheme.Current}");

            // Keep the button down (re-asserted every tick) until the ring has filled and the row lifts.
            double holdUntil = Now + 2.0;
            yield return Wait(() =>
            {
                SetMouse(mouse, from, true);
                return State() == "MouseLifted" || Now > holdUntil;
            }, 3, "row lifted", quiet: true);

            string lifted = State();
            if (lifted != "MouseLifted")
            {
                SetMouse(mouse, from, false);
                Note("OPTIONAL", $"Mouse reorder: INCONCLUSIVE - row did not lift (state {lifted}, mouse pressed reads {mouse.leftButton.isPressed}, pos {mouse.position.ReadValue()})");
                yield return Sleep(0.5f);
                yield break;
            }

            Note("OPTIONAL", "Mouse reorder: row lifted after the hold: PASS");

            // Drag down to the last row over a few frames, then let go.
            for (int i = 1; i <= 10; i++)
            {
                Vector2 p = Vector2.Lerp(from, to, i / 10f);
                SetMouse(mouse, p, true);
                yield return null;
                yield return null;
            }

            yield return Sleep(0.3f);
            SetMouse(mouse, to, true);
            yield return null;
            SetMouse(mouse, to, false);

            yield return Wait(() => State() == "Idle", 3, "reorder settled", quiet: true);

            List<string> after = new List<string>(SaveService.CurrentSave.DiscoveredSets);
            List<string> rows = SetButtons(album).Select(x => x.Set.SetId).ToList();
            Note("INFO", $"Mouse reorder: [{string.Join(", ", before)}] -> [{string.Join(", ", after)}], rows [{string.Join(", ", rows)}], state {State()}");

            // Optional: reported, never counted towards the verdict.
            bool movedDown = after.Count == before.Count && after.IndexOf(rowId) > 0;
            Note("OPTIONAL", $"Mouse reorder: dragged row {rowId} moved down in the save: {(movedDown ? "PASS" : "FAIL")} (now at index {after.IndexOf(rowId)})");
            Note("OPTIONAL", $"Mouse reorder: view rows match the save after the drop: {(rows.SequenceEqual(after) ? "PASS" : "FAIL")}");
            Note("OPTIONAL", $"Mouse reorder: coordinator dirty after the drop: {Coordinator.HasUnsavedChanges}");
        }

        private static void SetMouse(Mouse mouse, Vector2 position, bool leftDown)
        {
            var state = new MouseState { position = position };
            if (leftDown)
                state = state.WithButton(MouseButton.Left, true);

            InputState.Change(mouse, state, InputUpdateType.Dynamic);
        }

        private static Vector2 ScreenCentre(RectTransform rect)
        {
            Canvas canvas = rect.GetComponentInParent<Canvas>();
            Canvas root = canvas != null ? canvas.rootCanvas : null;
            Camera cam = root != null && root.renderMode != RenderMode.ScreenSpaceOverlay ? root.worldCamera : null;
            return RectTransformUtility.WorldToScreenPoint(cam, rect.TransformPoint(rect.rect.center));
        }

        // ----- Step 7 ----------------------------------------------------------------------------

        private static IEnumerator Step7SaveAndMenu()
        {
            BeginStep("7", "Save + pause-menu Main Menu");

            bool? saved = null;
            SaveNowAsync(r => saved = r);
            yield return Wait(() => saved.HasValue, 30, "SaveNow");
            Check(saved == true, $"ISaveCoordinator.SaveNow() -> {saved}");

            List<string> inMemory = new List<string>(SaveService.CurrentSave.DiscoveredSets);
            JObject s2 = ParseOrNull(SlotFile(2));
            List<string> onDisk = (s2?["DiscoveredSets"] as JArray)?.Select(x => (string)x).ToList() ?? new List<string>();
            Check(onDisk.SequenceEqual(inMemory), $"gameSave_2.json DiscoveredSets [{string.Join(", ", onDisk)}] == memory");
            Check(File.Exists(SlotFile(2) + ".bak"), "gameSave_2.json.bak kept by the atomic write");

            double t0 = Now;
            yield return ReturnToMenuThroughPause();
            if (_fatal)
            {
                EndStep();
                yield break;
            }

            Note("TIMING", $"Room -> menu through the pause menu: {Now - t0:0.0} s");

            Check(Slots.ActiveSlot == 2, $"Menu: ActiveSlot 2 (is {Slots.ActiveSlot})");
            MainMenuCardFan fan = FindAny<MainMenuCardFan>();
            Check(fan.Find(MainMenuAction.Continue).IsShown, "Menu: Continue visible");
            Check(fan.Find(MainMenuAction.LoadGame).IsShown, "Menu: Load Game visible");

            GameSave save = SaveService.CurrentSave;
            string expectedAlbum = save.PlayerStats != null && save.PlayerStats.TotalCards > 0
                ? string.Format(CultureInfo.InvariantCulture, LocalizedText.Get("Cards collected {0}/{1}"),
                    Math.Clamp(save.PlayerStats.CorrectlyPlacedCards, 0, save.PlayerStats.TotalCards), save.PlayerStats.TotalCards)
                : string.Empty;
            string albumLine = SubLabelShown(fan.Find(MainMenuAction.Album)) ? SubLabel(fan.Find(MainMenuAction.Album)) : string.Empty;
            Check(albumLine == expectedAlbum, $"Menu Album card shows slot 2's line '{albumLine}' (expected '{expectedAlbum}')");
            Check(!albumLine.Contains("149/"), "Menu Album card does not show slot 1's 149 collected");

            string expectedContinue = save.PlayerStats?.LastPlayedAt != null
                ? string.Format(CultureInfo.InvariantCulture, LocalizedText.Get("Last played: {0:yyyy-MM-dd HH:mm}"), save.PlayerStats.LastPlayedAt.Value)
                : string.Empty;
            Check(SubLabel(fan.Find(MainMenuAction.Continue)) == expectedContinue,
                $"Continue line '{SubLabel(fan.Find(MainMenuAction.Continue))}' == slot 2's '{expectedContinue}'");

            // The display-case album shows slot 2's Discovery list in its order.
            yield return ClickMenuCard(fan, MainMenuAction.Album, () => FindAll<CardAlbumView>().Any(v => v.IsShown));
            yield return Wait(() => FindAll<CardAlbumView>().Any(v => v.IsShown) && Get(FindAll<CardAlbumView>().First(v => v.IsShown), "_isSetUp") is bool b && b,
                20, "menu album shown");
            if (Check(_lastWaitOk, "Menu display-case album opened"))
            {
                yield return Sleep(1f);
                CardAlbumView menuAlbum = FindAll<CardAlbumView>().First(v => v.IsShown);
                ICardAlbumViewModel mvm = (ICardAlbumViewModel)GetViewModel(menuAlbum);
                List<string> rows = SetButtons(menuAlbum).Select(x => x.Set.SetId).ToList();
                Check(mvm.IsReadOnly && mvm.IsDiscovery, $"Menu album read-only Discovery (ro {mvm.IsReadOnly}, disc {mvm.IsDiscovery})");
                Check(rows.SequenceEqual(save.DiscoveredSets), $"Menu album rows [{string.Join(", ", rows)}] == slot 2's DiscoveredSets");
                TMP_Text counter = (TMP_Text)Get(menuAlbum, "counterLabel");
                TMP_Text hint = (TMP_Text)Get(menuAlbum, "reorderHintLabel");
                Check(counter != null && counter.gameObject.activeInHierarchy && counter.text == $"3/{mvm.TotalCount}", $"Menu album counter '{counter?.text}'");
                Check(hint != null && hint.gameObject.activeInHierarchy, $"Menu album reorder hint visible '{hint?.text}'");
                CheckNoRawText(menuAlbum.gameObject, "menu album");

                VButton close = (VButton)Get(menuAlbum, "closeButton");
                Check(Click(close), "Clicked the menu album's close button");
                yield return Wait(() => menuAlbum == null || !menuAlbum.IsShown, 10, "menu album closed");
                Check(_lastWaitOk, "Menu album closed");
                yield return Sleep(0.5f);
            }

            EndStep();
        }

        // ----- Step 8 ----------------------------------------------------------------------------

        private static IEnumerator Step8LoadSlot1()
        {
            BeginStep("8", "Load Game -> slot 1 (Classic)");

            MainMenuCardFan fan = FindAny<MainMenuCardFan>();
            yield return ClickMenuCard(fan, MainMenuAction.LoadGame, () => SlotsView() != null);
            yield return Wait(() => SlotsViewReady(), 30, "SaveSlotsView (Load) ready");
            if (!Check(_lastWaitOk, "Load Game popup ready"))
            {
                Fatal("load popup never ready");
                EndStep();
                yield break;
            }

            SaveSlotsView view = SlotsView();
            Check(((ISaveSlotsViewModel)GetViewModel(view)).Purpose == SaveSlotsPurpose.LoadGame, "Purpose LoadGame");
            Check(TextOf(Get(view, "titleLabel")) == LocalizedText.Get("<b>Load Game</b>"), $"Title '{TextOf(Get(view, "titleLabel"))}'");

            SaveSlotCard[] cards = (SaveSlotCard[])Get(view, "slotCards");
            Check(cards[0].IsOccupied && cards[0].IsClickable && cards[0].Summary.Mode == GameMode.Classic, $"Slot 1 loadable Classic ({Describe(cards[0].Summary)})");
            Check(cards[1].IsOccupied && cards[1].IsClickable && cards[1].Summary.Mode == GameMode.Discovery && cards[1].Summary.IsActive,
                $"Slot 2 loadable Discovery, active ({Describe(cards[1].Summary)})");
            Check(cards[2].IsEmpty && !cards[2].IsClickable, $"Slot 3 empty and not clickable ({Describe(cards[2].Summary)})");
            foreach (SaveSlotCard card in cards)
                Note("INFO", $"Load popup slot {card.Slot}: {ActiveTexts(card.gameObject)}");
            CheckNoRawText(view.gameObject, "load popup");

            double t0 = Now;
            Check(Click(cards[0].Button), "Clicked slot 1");
            yield return Wait(() => Slots.ActiveSlot == 1, 30, "ActiveSlot == 1");
            double tSwitch = Now - t0;
            Check(_lastWaitOk, $"Slot switch to 1 done in {tSwitch:0.000} s");

            yield return Wait(() => SceneLoaded(GameplaySceneName), 240, "GameplayScene loaded (slot 1)");
            double tScene = Now - t0;
            if (!Check(_lastWaitOk, $"GameplayScene loaded {tScene:0.0} s after the click"))
            {
                Fatal("gameplay scene (slot 1) never loaded");
                EndStep();
                yield break;
            }

            yield return Wait(() => RoomReady(), 120, "room ready (slot 1)");
            Check(_lastWaitOk, $"Room ready {Now - t0:0.0} s after the click");
            Note("TIMING", $"Load Game slot 1: switch {tSwitch:0.000} s, scene {tScene:0.0} s");

            Check(Slots.ActiveMode == GameMode.Classic && SaveService.CurrentSave.Mode == GameMode.Classic, "Slot 1 is Classic");
            Check(ReadIndex() == 1, $"gameSaveSlots.json LastSlot == 1 ({SafeRead(IndexFile)})");

            yield return Sleep(2f);

            CardHand hand = FindAny<CardHand>();
            JObject fixture = ParseOrNull(FixturePath);
            int fixtureHeld = ((JArray)fixture?["World"]?["HeldCards"])?.Count ?? -1;
            int fixtureGround = ((JArray)fixture?["World"]?["GroundCards"])?.Count ?? -1;
            int loose = FindAll<CardsChaos.Cards.Card>().Count(c => c != null && !c.IsHeld && c.gameObject.activeInHierarchy);
            Check(hand.Cards.Count == fixtureHeld, $"Hand restored: {hand.Cards.Count} == fixture HeldCards {fixtureHeld}");
            Note("INFO", $"Cards in the room not held: {loose} (fixture GroundCards {fixtureGround}, album {SaveService.CurrentSave.Album?.Count})");

            CardAlbumView album = RoomAlbum();
            ICardAlbumViewModel vm = (ICardAlbumViewModel)GetViewModel(album);
            Check(!vm.IsDiscovery, "Album VM not Discovery");

            yield return OpenAlbum(album, vm);
            if (vm.IsOpen.Value)
            {
                yield return Sleep(1f);
                IAlbumSetOrder order = SceneResolve<IAlbumSetOrder>();
                List<string> expected = order.GetOrderedSets().Where(s => s != null && s.CountsTowardCollection).Select(s => s.SetId).ToList();
                List<string> rows = SetButtons(album).Select(x => x.Set.SetId).ToList();
                Check(rows.Count == CollectionSetCount(vm), $"Classic album lists every collection set ({rows.Count})");
                Check(rows.SequenceEqual(expected), "Classic album rows in IAlbumSetOrder (A-Z) order");
                Check(rows.Distinct().Count() == rows.Count, "No duplicate rows");

                foreach (string field in new[] { "emptyStateLabel", "counterLabel", "reorderHintLabel" })
                {
                    var label = (TMP_Text)Get(album, field);
                    Check(label == null || !label.gameObject.activeInHierarchy, $"Classic: {field} inactive");
                }

                Check(album.GetComponentsInChildren<AlbumCategoryRowGrip>(true).Length == 0, "Classic: no row carries a reorder grip");

                yield return CloseAlbum(album, vm);
            }

            EndStep();
        }

        // ----- Step 9a ---------------------------------------------------------------------------

        private static IEnumerator Step9aBackToMenu()
        {
            BeginStep("9a", "Back to the menu, leave play mode");

            double t0 = Now;
            yield return ReturnToMenuThroughPause();
            if (_fatal)
            {
                EndStep();
                yield break;
            }

            Note("TIMING", $"Room -> menu (slot 1): {Now - t0:0.0} s");

            MainMenuCardFan fan = FindAny<MainMenuCardFan>();
            Check(Slots.ActiveSlot == 1, $"Menu: ActiveSlot 1 (is {Slots.ActiveSlot})");
            Check(fan.Find(MainMenuAction.Continue).IsShown, "Menu: Continue visible");
            Check(Coordinator != null && !Coordinator.HasUnsavedChanges, "Nothing unsaved in the menu");

            EndStep();
        }

        // =========================================================================================
        // Between sessions, session 2
        // =========================================================================================

        private static void BetweenSessions()
        {
            _stepId = "9b";
            BeginStep("9b", "Save folder after quitting play mode");

            string dir = SaveDir;
            Note("INFO", "Save folder after session 1:\n" + ListFolder(dir));

            Check(File.Exists(SlotFile(1)) && ParseOrNull(SlotFile(1)) != null, "gameSave.json present and parses");
            Check(File.Exists(SlotFile(2)) && ParseOrNull(SlotFile(2)) != null, "gameSave_2.json present and parses");
            Check(File.Exists(IndexFile) && ReadIndex() == 1, $"gameSaveSlots.json present, LastSlot 1 ({SafeRead(IndexFile)})");
            Check(!File.Exists(SlotFile(3)), "No gameSave_3.json");
            Check(Directory.GetFiles(dir, "*.tmp").Length == 0, "No .tmp left behind");
            Check(Directory.GetFiles(dir, "*.corrupt").Length == 0, "No .corrupt files");
            Check(File.Exists(SlotFile(1) + ".bak"), "gameSave.json.bak exists");
            Check(File.Exists(SlotFile(2) + ".bak"), "gameSave_2.json.bak exists");

            foreach (string file in Directory.GetFiles(dir))
            {
                string name = Path.GetFileName(file);
                bool matchesCloud = name.StartsWith("gameSave", StringComparison.Ordinal) && name.EndsWith(".json", StringComparison.Ordinal);
                bool helper = name.EndsWith(".bak") || name.EndsWith(".tmp") || name.EndsWith(".corrupt");
                Check(matchesCloud ^ helper, $"{name}: {(matchesCloud ? "matches gameSave*.json" : "helper, does not match gameSave*.json")}");
            }

            JObject s2 = ParseOrNull(SlotFile(2));
            List<string> disc = (s2?["DiscoveredSets"] as JArray)?.Select(x => (string)x).ToList() ?? new List<string>();
            Check(disc.Count == 3, $"gameSave_2.json keeps 3 discovered sets [{string.Join(", ", disc)}]");
            Check((int?)s2?["Mode"] == 1 && (int?)s2?["AlphabeticalRun"] == 2, "gameSave_2.json still Discovery with the A-to-Z run Broken");

            CheckSlot1StillLegacy(playedSince: true);
            EndStep();
        }

        private static IEnumerator SecondSession()
        {
            BeginStep("9c", "Fresh play session boots into the last-played slot");

            yield return Wait(() => ProjectContext.HasInstance && SaveService != null && SaveService.CurrentSave != null,
                120, "save loaded (session 2)");
            if (!Check(_lastWaitOk, "Save loaded in session 2"))
            {
                EndStep();
                yield break;
            }

            ISteamService steam = ProjectContext.Instance.Container.TryResolve<ISteamService>();
            if (!Check(steam == null || !steam.IsInitialized, "Steam NOT initialized (session 2)"))
            {
                Abort("Steam initialized in session 2");
                yield break;
            }

            yield return Wait(() => MenuReady(), 120, "menu (session 2)");
            Check(_lastWaitOk, "Menu up in session 2");

            Check(Slots.ActiveSlot == 1, $"Boot lands on slot 1 (ActiveSlot {Slots.ActiveSlot})");
            Check(Slots.ActiveMode == GameMode.Classic, $"Mode Classic ({Slots.ActiveMode})");
            MainMenuCardFan fan = FindAny<MainMenuCardFan>();
            Check(fan != null && fan.Find(MainMenuAction.Continue).IsShown, "Continue visible");
            Check(fan != null && fan.Find(MainMenuAction.LoadGame).IsShown, "Load Game visible");
            Check((SaveService.CurrentSave.Album?.Count ?? 0) == 112, $"Slot 1 album has the legacy 112 placements ({SaveService.CurrentSave.Album?.Count})");

            yield return Sleep(1f);
            EndStep();
        }

        // =========================================================================================
        // Gameplay helpers
        // =========================================================================================

        private static IEnumerator ClickMenuCard(MainMenuCardFan fan, MainMenuAction action, Func<bool> appeared)
        {
            MainMenuCard card = fan.Find(action);
            if (card == null || card.FocusTarget == null)
            {
                Check(false, $"Menu card {action} exists");
                yield break;
            }

            var button = card.FocusTarget.GetComponent<Selectable>();

            for (int attempt = 1; attempt <= 3; attempt++)
            {
                yield return Wait(() => FanReady(fan), 15, "fan accepts clicks", quiet: true);
                bool clicked = Click(button);
                Note("INFO", $"Clicked menu card {action} (attempt {attempt}, accepted={clicked})");

                yield return Wait(appeared, 8, $"result of clicking {action}", quiet: attempt < 3);
                if (_lastWaitOk)
                    yield break;
            }
        }

        private static IEnumerator OpenAlbum(CardAlbumView album, ICardAlbumViewModel vm)
        {
            if (vm.IsOpen.Value)
                yield break;

            // The room must have been free on the previous frame for the toggle (see CardAlbumView.Toggle).
            yield return Sleep(0.3f);

            IGameplayPanels panels = SceneResolve<IGameplayPanels>();
            if (panels != null)
            {
                panels.ToggleAlbum();
                yield return Wait(() => vm.IsOpen.Value, 3, "album open through IGameplayPanels.ToggleAlbum", quiet: true);
            }

            if (!vm.IsOpen.Value)
            {
                Note("INFO", $"ToggleAlbum did not open the album (panels {(panels == null ? "unbound" : "bound")}, RoomIsLive {Vesolovsky.Core.Services.WorldInteractionLock.RoomIsLive}); trying the view model's Open()");
                vm.Open();
                yield return Wait(() => vm.IsOpen.Value, 3, "album open through vm.Open()");
            }

            Check(vm.IsOpen.Value, "Album opened");
            yield return Wait(() => album.IsShown, 10, "album view shown");
        }

        private static IEnumerator WaitRevealDone(CardAlbumView album)
        {
            yield return Wait(() =>
            {
                bool awaiting = (bool)Get(album, "_awaitingReveal");
                float endsAt = (float)Get(album, "_revealEndsAt");
                int pending = ((System.Collections.ICollection)Get(album, "_pendingReveal")).Count;
                return album.IsShown && !awaiting && pending == 0 && Time.unscaledTime >= endsAt;
            }, 15, "album open animation + reveal finished");

            yield return Sleep(0.25f);
        }

        private static IEnumerator CloseAlbum(CardAlbumView album, ICardAlbumViewModel vm)
        {
            if (!vm.IsOpen.Value)
                yield break;

            IGameplayPanels panels = SceneResolve<IGameplayPanels>();
            if (panels != null)
                panels.ToggleAlbum();
            else
                vm.Close();

            yield return Wait(() => !vm.IsOpen.Value, 3, "album closed", quiet: true);
            if (!_lastWaitOk)
            {
                vm.Close();
                yield return Wait(() => !vm.IsOpen.Value, 3, "album closed (vm.Close)");
            }

            yield return Wait(() => !album.IsShown, 10, "album hidden");
            yield return Sleep(0.3f);
        }

        private static IEnumerator ReturnToMenuThroughPause()
        {
            PauseView pause = FindAny<PauseView>();
            if (pause == null)
            {
                Fatal("no PauseView in the room");
                yield break;
            }

            pause.Open();
            yield return Wait(() => pause.IsShown, 10, "pause menu shown");
            Check(_lastWaitOk, "Pause menu opened");

            VButton mainMenu = (VButton)Get(pause, "mainMenuButton");
            Check(Click(mainMenu), "Clicked the pause menu's Main Menu button");

            ConfirmationPopupView popup = null;
            yield return Wait(() =>
            {
                popup = FindAll<ConfirmationPopupView>().FirstOrDefault(p => p.IsShown);
                return popup != null && (bool)Get(popup, "_acceptsBackOut");
            }, 15, "leave confirmation shown");

            if (!Check(_lastWaitOk && popup != null, "Leave confirmation popup up"))
            {
                Fatal("no leave confirmation");
                yield break;
            }

            Note("INFO", $"Leave confirmation texts: {ActiveTexts(popup.gameObject)}");
            Check(Click((VButton)Get(popup, "confirmButton")), "Clicked Confirm");

            yield return Wait(() => SceneLoaded(MainMenuSceneName), 120, "MainMenu scene loaded");
            if (!Check(_lastWaitOk, "Back in the MainMenu scene"))
            {
                Fatal("never got back to the menu");
                yield break;
            }

            yield return Wait(() => MenuReady(), 60, "menu ready after returning");
            Check(_lastWaitOk, "Menu ready after returning");
            yield return Sleep(0.5f);
        }

        private static async void SaveNowAsync(Action<bool> done)
        {
            try
            {
                bool result = await Coordinator.SaveNow();
                done(result);
            }
            catch (Exception e)
            {
                Note("FAIL", "SaveNow threw: " + e);
                done(false);
            }
        }

        // =========================================================================================
        // Lookups
        // =========================================================================================

        private static ISaveService<GameSave> SaveService =>
            ProjectContext.HasInstance ? ProjectContext.Instance.Container.TryResolve<ISaveService<GameSave>>() : null;

        private static ISaveSlots Slots => ProjectContext.Instance.Container.Resolve<ISaveSlots>();

        private static ISaveCoordinator Coordinator =>
            ProjectContext.HasInstance ? ProjectContext.Instance.Container.TryResolve<ISaveCoordinator>() : null;

        private static T SceneResolve<T>() where T : class
        {
            Scene active = SceneManager.GetActiveScene();
            foreach (SceneContext context in Object.FindObjectsOfType<SceneContext>())
            {
                if (context.gameObject.scene == active && context.Container != null)
                {
                    T found = context.Container.TryResolve<T>();
                    if (found != null)
                        return found;
                }
            }

            return null;
        }

        private static T FindAny<T>() where T : Object => FindAll<T>().FirstOrDefault();

        private static List<T> FindAll<T>() where T : Object =>
            Object.FindObjectsOfType<T>(true).Where(o => o != null).ToList();

        private static bool SceneLoaded(string name)
        {
            Scene scene = SceneManager.GetActiveScene();
            return scene.isLoaded && scene.name == name;
        }

        private static MainMenuView MenuView() => FindAll<MainMenuView>().FirstOrDefault(v => v.IsShown);

        private static bool MenuReady()
        {
            if (!SceneLoaded(MainMenuSceneName))
                return false;

            MainMenuView view = MenuView();
            if (view == null)
                return false;

            MainMenuCardFan fan = FindAny<MainMenuCardFan>();
            return fan != null && FanReady(fan);
        }

        private static bool FanReady(MainMenuCardFan fan)
        {
            if (fan == null || !fan.isActiveAndEnabled)
                return false;

            CanvasGroup group = fan.GetComponent<CanvasGroup>();
            return group == null || group.blocksRaycasts;
        }

        private static SaveSlotsView SlotsView() => FindAll<SaveSlotsView>().FirstOrDefault(v => v != null && !(bool)Get(v, "_closing"));

        private static bool SlotsViewReady()
        {
            SaveSlotsView view = SlotsView();
            return view != null && view.IsShown && (bool)Get(view, "_shownFully") && (bool)Get(view, "_slotsReady")
                   && !(bool)Get(view, "_pageTransition");
        }

        private static string PageOf(SaveSlotsView view) => Get(view, "_page").ToString();

        private static CardAlbumView RoomAlbum() =>
            FindAll<CardAlbumView>().FirstOrDefault(v => Get(v, "_readOnly") is bool ro && !ro);

        private static bool RoomReady()
        {
            if (!SceneLoaded(GameplaySceneName))
                return false;

            CardAlbumView album = RoomAlbum();
            if (album == null || GetViewModel(album) == null || !(Get(album, "_isSetUp") is bool setUp) || !setUp)
                return false;

            return FindAny<CardHand>() != null && FindAny<PauseView>() != null && SceneResolve<IGameplayPanels>() != null;
        }

        private static List<AlbumSetButton> SetButtons(CardAlbumView album) =>
            ((List<AlbumSetButton>)Get(album, "_setButtons")).Where(b => b != null).ToList();

        private static string Ids(IEnumerable<AlbumSetButton> buttons) =>
            string.Join(", ", buttons.Select(b => b.Set != null ? b.Set.SetId : "?"));

        private static int CollectionSetCount(ICardAlbumViewModel vm)
        {
            ICardCatalog catalog = SceneResolve<ICardCatalog>()
                                   ?? (ProjectContext.HasInstance ? ProjectContext.Instance.Container.TryResolve<ICardCatalog>() : null);
            return catalog == null ? -1 : catalog.Sets.Count(s => s != null && s.CountsTowardCollection);
        }

        // =========================================================================================
        // UI helpers
        // =========================================================================================

        /// <summary>
        /// A real click as the event system delivers it: refused by a disabled or inactive button,
        /// exactly like a player's would be.
        /// </summary>
        private static bool Click(Selectable selectable)
        {
            if (selectable == null || !selectable.IsActive() || !selectable.IsInteractable())
                return false;

            var data = new PointerEventData(EventSystem.current) { button = PointerEventData.InputButton.Left };
            ExecuteEvents.Execute(selectable.gameObject, data, ExecuteEvents.pointerClickHandler);
            return true;
        }

        private static string SubLabel(MainMenuCard card)
        {
            if (card == null)
                return null;

            return TextOf(Get(card, "subLabel"));
        }

        private static bool SubLabelShown(MainMenuCard card)
        {
            var label = Get(card, "subLabel") as Component;
            return label != null && label.gameObject.activeInHierarchy;
        }

        private static string TextOf(object label) => label is TMP_Text text ? text.text : null;

        private static string ActiveTexts(GameObject root, bool includeInactive = false)
        {
            return string.Join(" | ", root.GetComponentsInChildren<TMP_Text>(includeInactive)
                .Where(t => includeInactive || t.gameObject.activeInHierarchy)
                .Select(t => $"{t.name}='{t.text.Replace("\n", "\\n")}'"));
        }

        private static void CheckNoRawText(GameObject root, string where)
        {
            var bad = new List<string>();
            var hidden = new List<string>();
            foreach (TMP_Text text in root.GetComponentsInChildren<TMP_Text>(false))
            {
                if (!text.gameObject.activeInHierarchy)
                    continue;

                // A label faded fully out (a CanvasGroup at alpha 0 above it, or a transparent
                // colour) is not on screen - e.g. the close-up's flip hint, which keeps its
                // authored "{0}" until the close-up opens and formats it. Noted, not failed.
                if (!IsVisible(text))
                {
                    string h = text.text ?? string.Empty;
                    if (h.IndexOf("No translation found", StringComparison.OrdinalIgnoreCase) >= 0 || h.Contains("{0") || h.Contains("{1}"))
                        hidden.Add($"{text.name}='{h}'");
                    continue;
                }

                string s = text.text ?? string.Empty;
                if (s.IndexOf("No translation found", StringComparison.OrdinalIgnoreCase) >= 0
                    || s.Contains("{0") || s.Contains("{1}"))
                    bad.Add($"{text.name}='{s}'");
            }

            if (hidden.Count > 0)
                Note("INFO", $"Invisible (alpha 0) labels on the {where} still holding authored placeholders: {string.Join(" | ", hidden)}");

            Check(bad.Count == 0, $"No 'No translation found' / raw '{{0}}' on the {where}{(bad.Count == 0 ? "" : ": " + string.Join(" | ", bad))}");
        }

        private static bool IsVisible(TMP_Text text)
        {
            if (text.color.a <= 0.001f || text.alpha <= 0.001f)
                return false;

            for (Transform t = text.transform; t != null; t = t.parent)
            {
                CanvasGroup group = t.GetComponent<CanvasGroup>();
                if (group != null && group.alpha <= 0.001f)
                    return false;

                if (group != null && group.ignoreParentGroups)
                    break;
            }

            return true;
        }

        private static void CheckFeatureStringsInTable()
        {
            LocalizedText.Get("Classic");
            var map = typeof(LocalizedText).GetField("_englishToKey", BindingFlags.NonPublic | BindingFlags.Static)?.GetValue(null)
                as System.Collections.IDictionary;

            if (map == null)
            {
                Note("INFO", "(LocalizedText map not reachable; string table check skipped)");
                return;
            }

            var missing = FeatureStrings.Where(s => !map.Contains(s)).ToList();
            Check(missing.Count == 0, $"All {FeatureStrings.Length} feature strings have a string-table key{(missing.Count == 0 ? "" : "; missing: " + string.Join(" | ", missing))}");
        }

        // =========================================================================================
        // Files
        // =========================================================================================

        private static string SlotFile(int slot) =>
            Path.Combine(SaveDir, slot == 1 ? "gameSave.json" : $"gameSave_{slot}.json");

        private static string IndexFile => Path.Combine(SaveDir, SaveFileIo.IndexFileName);

        private static string FixturePath => CommandLineValue("-smokeFixture");

        private static int ReadIndex()
        {
            try
            {
                JObject index = ParseOrNull(IndexFile);
                return (int?)index?["LastSlot"] ?? -1;
            }
            catch (Exception)
            {
                return -1;
            }
        }

        private static JObject ParseOrNull(string path)
        {
            try
            {
                return path != null && File.Exists(path) ? JObject.Parse(File.ReadAllText(path)) : null;
            }
            catch (Exception)
            {
                return null;
            }
        }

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

        private static string Brief(JObject save)
        {
            if (save == null)
                return "null";

            return $"Mode={save["Mode"]}, Run={save["AlphabeticalRun"]}, Discovered={save["DiscoveredSets"]?.ToString(Newtonsoft.Json.Formatting.None)}, Album={(save["Album"] as JArray)?.Count}, World={(save["World"]?.Type == JTokenType.Null || save["World"] == null ? "null" : "set")}";
        }

        private static string Describe(SaveSlotSummary s)
        {
            if (s == null)
                return "null";

            return $"slot {s.Slot}: active {s.IsActive}, exists {s.Exists}, readable {s.IsReadable}, started {s.IsStarted}, " +
                   $"mode {s.Mode}, last {s.LastPlayedAt?.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) ?? "-"}, " +
                   $"{s.CardsCollected}/{s.TotalCards}, {s.PlaytimeSeconds:0} s, completed {s.IsCompleted}";
        }

        private static string ListFolder(string dir)
        {
            var sb = new StringBuilder();
            foreach (string file in Directory.GetFiles(dir).OrderBy(f => f, StringComparer.Ordinal))
            {
                var info = new FileInfo(file);
                sb.AppendLine($"  {info.Name,-28} {info.Length,9} B  {info.LastWriteTime:HH:mm:ss.fff}");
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

        private static string CommandLineValue(string name)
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

        private static object GetViewModel(object view) => Get(view, "ViewModel");

        private static object Get(object target, string member)
        {
            if (target == null)
                throw new ArgumentNullException(nameof(target), $"reading '{member}'");

            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

            for (Type type = target.GetType(); type != null; type = type.BaseType)
            {
                FieldInfo field = type.GetField(member, flags);
                if (field != null)
                    return field.GetValue(target);

                PropertyInfo property = type.GetProperty(member, flags);
                if (property != null && property.GetIndexParameters().Length == 0)
                    return property.GetValue(target);
            }

            throw new MissingMemberException(target.GetType().Name, member);
        }
    }
}
