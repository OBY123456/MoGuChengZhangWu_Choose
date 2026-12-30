using UnityEngine;

[CreateAssetMenu(fileName = "OBYFrameRuntimeSettings", menuName = "OBYFrame/Runtime Settings")]
public sealed class OBYFrameRuntimeSettings : ScriptableObject
{
    public const int DefaultTrialDurationMinutes = 30;
    // 换算为秒后仍需适配 TestModeRuntime.TrialDurationSeconds 的 int 类型。
    public const int MaxTrialDurationMinutes = int.MaxValue / 60;

    [Min(1)]
    public int pcFrameRate = 60;

    [Min(1)]
    public int androidFrameRate = 30;

    [Min(1)]
    public int trialDurationMinutes = DefaultTrialDurationMinutes;

    public LanguageType languageType = LanguageType.英文;

    // 授权设置只在 OBYFrame/Build Settings 编辑，随 Resources 一起打包。
    [HideInInspector] public Encryption.Authorization.UnauthorizedQRCodeMode qrCodeDisplayMode =
        Encryption.Authorization.UnauthorizedQRCodeMode.授权码加付款码;
    [HideInInspector] public string productCodeCN = string.Empty;
    [HideInInspector] public string productCodeEN = string.Empty;

    public static int NormalizeTrialDurationMinutes(int minutes)
    {
        return minutes <= 0 ? DefaultTrialDurationMinutes : Mathf.Min(minutes, MaxTrialDurationMinutes);
    }

    public int GetFrameRate(RuntimePlatform platform)
    {
        return platform == RuntimePlatform.Android ? Mathf.Max(1, androidFrameRate) : Mathf.Max(1, pcFrameRate);
    }
}
