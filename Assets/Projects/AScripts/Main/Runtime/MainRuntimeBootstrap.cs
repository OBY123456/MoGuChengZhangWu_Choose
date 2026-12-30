using UnityEngine;
using Setting.Code;
using OBYTouch;

public sealed class MainRuntimeBootstrap : MonoBehaviour
{
    [SerializeField] private OBYFrameRuntimeSettings runtimeSettings;

    // 选择端只使用本机触摸，游戏端负责接收 TUIO 和启动交互程序。
    [SerializeField] private bool enableInteraction = true;

    private void Awake()
    {
        ApplyFrameRate();
        if (enableInteraction) AddPlatformServices();
        // MQTT 自己跨场景保留，使用独立对象避免把 MainRuntime 和交互组件一并保留。
        if (MyMqtt.ExistingInstance == null)
        {
            new GameObject(nameof(MyMqtt)).AddComponent<MyMqtt>();
        }
    }

#if UNITY_ANDROID && !UNITY_EDITOR
    private void Start()
    {
        if (!enableInteraction) return;
        // RTuio 会保留原来的主场景对象，重载时跳过即将销毁的副本。
        if (RTuio.Instance != null && RTuio.Instance.gameObject != gameObject) return;

        try
        {
            OpenAppTool.OpenPackage("io.zs.interact");
        }
        catch (AndroidJavaException exception)
        {
            Debug.LogWarning("无法打开安卓交互程序，继续运行主程序。" + exception.Message);
        }
    }
#endif

    private void ApplyFrameRate()
    {
        if (runtimeSettings == null)
        {
            runtimeSettings = Resources.Load<OBYFrameRuntimeSettings>("OBYFrameRuntimeSettings");
        }

        int frameRate = runtimeSettings == null ? GetDefaultFrameRate() : runtimeSettings.GetFrameRate(Application.platform);
        QualitySettings.vSyncCount = 0;
        Application.targetFrameRate = frameRate;
    }

    private static int GetDefaultFrameRate()
    {
        return Application.platform == RuntimePlatform.Android ? 30 : 60;
    }

    private void AddPlatformServices()
    {
        if (Application.platform == RuntimePlatform.WindowsPlayer || Application.platform == RuntimePlatform.WindowsEditor)
        {
            if (GetComponent<OpenZS>() == null) gameObject.AddComponent<OpenZS>();
            if (GetComponent<RTuio>() == null) gameObject.AddComponent<RTuio>();
            return;
        }

        if (Application.platform == RuntimePlatform.Android && GetComponent<RTuio>() == null)
        {
            gameObject.AddComponent<RTuio>();
        }
    }
}
