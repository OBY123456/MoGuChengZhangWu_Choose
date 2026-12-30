#if UNITY_EDITOR
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;

internal sealed class OBYFrameAndroidBuildValidation : IPreprocessBuildWithReport
{
    internal const string InputError = "Android 需要 Input Manager (Old)，且编辑器必须以同一输入模式启动。请保存工程，确认 Player Settings 中的 Active Input Handling 为 Input Manager (Old)，重启 Unity 后再打包。";

    public int callbackOrder => -100;

    public void OnPreprocessBuild(BuildReport report)
    {
        if (!OBYFrameProjectBootstrap.CanBuildWithInputSettings(report.summary.platform))
            throw new BuildFailedException(InputError);

#if UNITY_6000_0_OR_NEWER
        if (report.summary.platform == BuildTarget.Android && HasFrameworkActivityManifest() &&
            PlayerSettings.Android.applicationEntry != AndroidApplicationEntry.Activity)
        {
            throw new BuildFailedException("框架的 AndroidManifest.xml 使用 UnityPlayerActivity。请在 Player Settings 的 Application Entry Point 选择 Activity，再重新打包。");
        }
#endif
    }

    internal static bool HasFrameworkActivityManifest()
    {
        const string manifestPath = "Assets/Plugins/Android/AndroidManifest.xml";
        if (!File.Exists(manifestPath)) return false;
        string manifest = File.ReadAllText(manifestPath);
        return manifest.Contains("android:name=\"com.unity3d.player.UnityPlayerActivity\"") &&
            !manifest.Contains("android:name=\"com.unity3d.player.UnityPlayerGameActivity\"");
    }
}
#endif
