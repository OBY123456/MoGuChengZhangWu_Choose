using System.Diagnostics;
using UnityEngine;

namespace Encryption
{
    /// <summary>
    /// 独立于授权网络流程的试用计时器。实例会跨场景保留。
    /// </summary>
    public sealed class TestModeRuntime : MonoBehaviour
    {
        private static TestModeRuntime instance;
        private readonly Stopwatch stopwatch = new Stopwatch();
        private int trialDurationSeconds;
        private bool running;

        /// <summary>试用开始时锁定本次时长，场景切换和重复点击不会重置倒计时。</summary>
        public static int TrialDurationSeconds => IsRunning ? instance.trialDurationSeconds : ReadDurationMinutes() * 60;

        private static int ReadDurationMinutes()
        {
            var settings = Resources.Load<OBYFrameRuntimeSettings>("OBYFrameRuntimeSettings");
            return settings == null
                ? OBYFrameRuntimeSettings.DefaultTrialDurationMinutes
                : OBYFrameRuntimeSettings.NormalizeTrialDurationMinutes(settings.trialDurationMinutes);
        }

        public static bool IsRunning
        {
            get { return instance != null && instance.running; }
        }

        public static void StartTrial()
        {
            EnsureInstance().BeginTrial();
        }

        private static TestModeRuntime EnsureInstance()
        {
            if (instance != null) return instance;

            GameObject runtimeObject = new GameObject("OBYFrame_TestModeRuntime");
            instance = runtimeObject.AddComponent<TestModeRuntime>();
            DontDestroyOnLoad(runtimeObject);
            return instance;
        }

        private void Awake()
        {
            if (instance != null && instance != this)
            {
                Destroy(gameObject);
                return;
            }

            instance = this;
            DontDestroyOnLoad(gameObject);
        }

        private void BeginTrial()
        {
            if (running) return;
            int minutes = ReadDurationMinutes();
            trialDurationSeconds = minutes * 60;
            running = true;
            stopwatch.Restart();
            UnityEngine.Debug.Log($"[OBYFrame] 测试模式已开始，试用时长 {minutes} 分钟。");
        }

        private void Update()
        {
            if (!running || stopwatch.Elapsed.TotalSeconds < trialDurationSeconds) return;

            running = false;
            stopwatch.Stop();
            UnityEngine.Debug.LogWarning("[OBYFrame] 测试模式已结束，正在关闭程序。");
            Application.Quit();
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#endif
        }
    }
}
