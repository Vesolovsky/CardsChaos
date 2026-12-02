using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Vesolovsky.Core.Utils
{
    /// <summary>
    /// Writes every long frame of a play session to the player log, with what was going on around
    /// it, so an "it sometimes drops" report can be pinned to a cause instead of guessed at.
    ///
    /// Off unless the game is started with <c>-hitchlog</c> (Steam: Properties, Launch Options).
    /// When it is off nothing is created and nothing runs, so players never pay for it. When it is
    /// on it adds one object that reads a few counters per frame and only formats text on a frame
    /// that was actually slow.
    ///
    /// Each slow frame is one "[Hitch]" line: its length, whether a garbage collection ran in it,
    /// what the texture streamer was doing (budget, wanted memory, loads in flight, uploads), the
    /// scene and where the camera stood. Every <see cref="SummarySeconds"/> a "[HitchSummary]" line
    /// gives the average FPS, the 1% low and the hitch count, so two builds can be put side by
    /// side. Grep Player.log for "[Hitch" to get all of it.
    /// </summary>
    public sealed class HitchLog : MonoBehaviour
    {
        private const string LaunchArgument = "-hitchlog";
        private const string Prefix = "[Hitch]";
        private const string SummaryPrefix = "[HitchSummary]";

        /// <summary>A frame this slow (under ~30 FPS) is reported on its own.</summary>
        private const float HitchSeconds = 1f / 30f;

        /// <summary>A frame this much slower than the running average is reported too.</summary>
        private const float HitchOverAverage = 2f;

        private const float SummarySeconds = 30f;

        /// <summary>Caps the log when something hitches every frame for minutes on end.</summary>
        private const int MaxLinesPerSummary = 40;

        private readonly List<float> _window = new List<float>(4096);
        private readonly StringBuilder _line = new StringBuilder(256);

        private float _average = 1f / 60f;
        private float _windowStartedAt;
        private int _windowHitches;
        private int _windowLines;
        private int _lastGcCount;
        private int _skipFrames;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!IsRequested())
                return;

            var host = new GameObject(nameof(HitchLog)) { hideFlags = HideFlags.HideInHierarchy };
            DontDestroyOnLoad(host);
            host.AddComponent<HitchLog>();

            Debug.Log($"{Prefix} Logging frames slower than {HitchSeconds * 1000f:0} ms " +
                      $"(quality '{QualityName()}', vSync {QualitySettings.vSyncCount}, " +
                      $"fps cap {Application.targetFrameRate}, " +
                      $"{Screen.width}x{Screen.height}, {SystemInfo.graphicsDeviceName}, " +
                      $"{SystemInfo.graphicsDeviceType}).");
        }

        private static bool IsRequested()
        {
            foreach (string argument in Environment.GetCommandLineArgs())
            {
                if (string.Equals(argument, LaunchArgument, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }

        private static string QualityName()
        {
            string[] names = QualitySettings.names;
            int level = QualitySettings.GetQualityLevel();
            return level >= 0 && level < names.Length ? names[level] : level.ToString();
        }

        private void OnEnable()
        {
            SceneManager.sceneLoaded += OnSceneLoaded;
            _lastGcCount = GC.CollectionCount(0);
            _windowStartedAt = Time.realtimeSinceStartup;
        }

        private void OnDisable()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            // The frames that carry a load are long by design and LoadTiming already measures
            // them; skipping a couple keeps the log about play, not about loading.
            _skipFrames = 3;
            Debug.Log($"{Prefix} Scene '{scene.name}' ({mode}) at {Time.realtimeSinceStartup:0.0} s");
        }

        private void Update()
        {
            float dt = Time.unscaledDeltaTime;
            int gcCount = GC.CollectionCount(0);
            int collections = gcCount - _lastGcCount;
            _lastGcCount = gcCount;

            if (_skipFrames > 0)
            {
                _skipFrames--;
                return;
            }

            _window.Add(dt);

            bool slow = dt >= HitchSeconds || dt >= _average * HitchOverAverage;
            if (slow && dt >= 1f / 50f)
            {
                _windowHitches++;
                if (_windowLines < MaxLinesPerSummary)
                {
                    _windowLines++;
                    LogHitch(dt, collections);
                }
            }
            else
            {
                // Only ordinary frames move the average, so one hitch does not hide the next.
                _average = Mathf.Lerp(_average, dt, 0.05f);
            }

            if (Time.realtimeSinceStartup - _windowStartedAt >= SummarySeconds)
                LogSummary();
        }

        private void LogHitch(float dt, int collections)
        {
            _line.Clear();
            _line.Append(Prefix).Append(' ')
                 .Append((dt * 1000f).ToString("0.0")).Append(" ms")
                 .Append(" (avg ").Append((_average * 1000f).ToString("0.0")).Append(" ms)")
                 .Append(" t=").Append(Time.realtimeSinceStartup.ToString("0.0"))
                 .Append(" frame=").Append(Time.frameCount)
                 .Append(" gc=").Append(collections)
                 .Append(" scene=").Append(SceneManager.GetActiveScene().name)
                 .Append(" timeScale=").Append(Time.timeScale.ToString("0.##"));

            AppendStreaming(_line);

            Camera camera = Camera.main;
            if (camera != null)
            {
                Transform t = camera.transform;
                Vector3 p = t.position;
                Vector3 e = t.eulerAngles;
                _line.Append(" cam=(").Append(p.x.ToString("0.0")).Append(',')
                     .Append(p.y.ToString("0.0")).Append(',').Append(p.z.ToString("0.0"))
                     .Append(") yaw=").Append(e.y.ToString("0"))
                     .Append(" pitch=").Append(e.x.ToString("0"));
            }

            Debug.Log(_line.ToString());
        }

        private static void AppendStreaming(StringBuilder line)
        {
            if (!QualitySettings.streamingMipmapsActive)
                return;

            const float mb = 1f / (1024f * 1024f);
            line.Append(" tex: budget=").Append(QualitySettings.streamingMipmapsMemoryBudget.ToString("0"))
                .Append("MB nonStreamed=").Append((Texture.nonStreamingTextureMemory * mb).ToString("0"))
                .Append("MB desired=").Append((Texture.desiredTextureMemory * mb).ToString("0"))
                .Append("MB target=").Append((Texture.targetTextureMemory * mb).ToString("0"))
                .Append("MB current=").Append((Texture.currentTextureMemory * mb).ToString("0"))
                .Append("MB loading=").Append(Texture.streamingTextureLoadingCount)
                .Append(" pending=").Append(Texture.streamingTexturePendingLoadCount)
                .Append(" uploads=").Append(Texture.streamingMipmapUploadCount);
        }

        private void LogSummary()
        {
            float seconds = Time.realtimeSinceStartup - _windowStartedAt;
            int frames = _window.Count;

            if (frames > 0)
            {
                float total = 0f;
                for (int i = 0; i < frames; i++)
                    total += _window[i];

                _window.Sort();
                int lowCount = Mathf.Max(1, frames / 100);
                float lowTotal = 0f;
                for (int i = frames - lowCount; i < frames; i++)
                    lowTotal += _window[i];

                _line.Clear();
                _line.Append(SummaryPrefix)
                     .Append(" last ").Append(seconds.ToString("0")).Append(" s:")
                     .Append(" avg ").Append((frames / total).ToString("0.0")).Append(" FPS,")
                     .Append(" 1% low ").Append((lowCount / lowTotal).ToString("0.0")).Append(" FPS,")
                     .Append(" worst ").Append((_window[frames - 1] * 1000f).ToString("0")).Append(" ms,")
                     .Append(" hitches ").Append(_windowHitches)
                     .Append(" scene=").Append(SceneManager.GetActiveScene().name);
                AppendStreaming(_line);
                Debug.Log(_line.ToString());
            }

            _window.Clear();
            _windowHitches = 0;
            _windowLines = 0;
            _windowStartedAt = Time.realtimeSinceStartup;
        }
    }
}
