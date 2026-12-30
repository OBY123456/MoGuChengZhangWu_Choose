#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.PackageManager;
using UnityEditor.PackageManager.Requests;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEditorInternal;
#if UNITY_2021_2_OR_NEWER
using ScriptingTarget = UnityEditor.Build.NamedBuildTarget;
#else
using ScriptingTarget = UnityEditor.BuildTargetGroup;
#endif

[InitializeOnLoad]
internal static class OBYFrameProjectBootstrap
{
    private const string PipelinePackage = "com.unity.pipeline";
    private const string PipelineVersion = "1.1.0";
    private const string NewtonsoftPackage = "com.unity.nuget.newtonsoft-json";
    private const string NewtonsoftVersion = "3.2.1";
    private const string VersionControlPackage = "com.unity.collab-proxy";
    private const string InputPackage = "com.unity.inputsystem";
    private const string StartupSceneMarkerPrefix = "OBYFrame.Bootstrap.StartupScene.";
    private const string AuthorizationScenePath = "Assets/Authorization/授权.unity";
    private const string UnitySampleScenePath = "Assets/Scenes/SampleScene.unity";
    private const int BothInputHandler = 2;
    private const int LegacyInputHandler = 0;
    private static bool packageRequestRunning;
    private static AddRequest pipelineRequest;
    private static RemoveRequest versionControlRemoval;
    private static bool versionControlRemovalFailed;
    private static BuildTarget lastBuildTarget;
    private static bool hasBuildTarget;
    private static bool importGuardRunning;
    private static int inputHandlerRetryCount;

    static OBYFrameProjectBootstrap()
    {
        EditorApplication.delayCall += ApplyAfterImport;
        EditorApplication.update += CheckActiveBuildTarget;
        AssemblyReloadEvents.beforeAssemblyReload += Unsubscribe;
    }

    private static void Unsubscribe()
    {
        AssemblyReloadEvents.beforeAssemblyReload -= Unsubscribe;
        EditorApplication.update -= CheckActiveBuildTarget;
        EditorApplication.update -= PollVersionControlRemoval;
        EditorApplication.update -= PollPipelineRequest;
        EditorApplication.delayCall -= ApplyAfterImport;
        EditorApplication.delayCall -= SetInputHandlerLast;
        EditorApplication.delayCall -= RunSelfCheck;
    }

    private static void CheckActiveBuildTarget()
    {
        BuildTarget activeTarget = EditorUserBuildSettings.activeBuildTarget;
        if (hasBuildTarget && activeTarget == lastBuildTarget) return;
        hasBuildTarget = true;
        lastBuildTarget = activeTarget;
        ApplyCurrentPlatformSettings();
        EditorApplication.delayCall += SetInputHandlerLast;
    }

    [MenuItem("OBYFrame/Apply Project Defaults")]
    private static void ApplyFromMenu()
    {
        ApplyAfterImport();
    }

    private static void ApplyAfterImport()
    {
        if (EditorApplication.isCompiling || EditorApplication.isUpdating)
        {
            EditorApplication.delayCall += ApplyAfterImport;
            return;
        }
        if (importGuardRunning) return;
        importGuardRunning = true;

        try
        {
            if (RemoveUnityVersionControlPackage()) return;
            EnsureNewtonsoftPackageIfSupported();
            ResolveEmbeddedPackageConflicts();
            EnsureBuildScenes();
            InitializeStartupScene();
            RemoveUnityTemplateAssets();
            EnsureTouchLayer();
            DisableD3D11FlipModel();
            EnsurePipelinePackageIfSupported();
            ApplyPlayerDefaults();
            ApplyCurrentPlatformSettings();

            // activeInputHandler 可能触发编辑器重启，必须最后写入。
            EditorApplication.delayCall += SetInputHandlerLast;
            EditorApplication.delayCall += RunSelfCheck;
        }
        finally
        {
            importGuardRunning = false;
        }
    }

    /// <summary>
    /// Framework packages can be imported into projects that already contain a copied package.
    /// A copied package with the same GUIDs as Package Manager assets makes Unity ignore the
    /// package and leaves the project in a partially loaded state. Archive embedded duplicates
    /// outside the project before Unity scans the package cache. The backup remains available for
    /// manual recovery without being part of the imported project.
    /// </summary>
    private static void ResolveEmbeddedPackageConflicts()
    {
        string packageCachePath = Path.Combine(ProjectRoot, "Library", "PackageCache");

        HashSet<string> packageNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        packageNames.Add(NewtonsoftPackage);
        AddManifestPackageNames(packageNames);
        if (Directory.Exists(packageCachePath))
        {
            foreach (string packageJson in Directory.GetFiles(packageCachePath, "package.json", SearchOption.AllDirectories))
            {
                string packageName = ReadPackageName(packageJson);
                if (!string.IsNullOrEmpty(packageName)) packageNames.Add(packageName);
            }
        }
        if (packageNames.Count == 0) return;

        bool archivedAny = false;
        string assetsPath = Path.Combine(ProjectRoot, "Assets");
        foreach (string packageJson in Directory.GetFiles(assetsPath, "package.json", SearchOption.AllDirectories))
        {
            string packageName = ReadPackageName(packageJson);
            if (string.IsNullOrEmpty(packageName) || !packageNames.Contains(packageName)) continue;

            string packageRoot = Path.GetDirectoryName(packageJson);
            if (string.IsNullOrEmpty(packageRoot)) continue;
            string normalizedRoot = packageRoot.Replace('/', '\\');
            string moduleRoot = Path.Combine(assetsPath, "Module").Replace('/', '\\') + "\\";
            string pluginsRoot = Path.Combine(assetsPath, "Plugins").Replace('/', '\\') + "\\";
            if (!normalizedRoot.StartsWith(moduleRoot, StringComparison.OrdinalIgnoreCase)
                && !normalizedRoot.StartsWith(pluginsRoot, StringComparison.OrdinalIgnoreCase))
            {
                Debug.LogWarning("[OBYFrame] 检测到与 Package Manager 同名的内置包，但未自动移动（保留项目覆盖）：" +
                    packageName + " @ " + ToAssetPath(packageRoot));
                continue;
            }

            if (ArchiveEmbeddedPackage(packageRoot, packageName)) archivedAny = true;
        }

        if (archivedAny) AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        int remainingConflicts = CountPackageGuidConflicts();
        if (remainingConflicts == 0)
        {
            Debug.Log("[OBYFrame] 包导入检查完成：未发现 Assets 与 Package Manager 的 GUID 冲突。");
        }
        else
        {
            Debug.LogError("[OBYFrame] 包导入检查发现 " + remainingConflicts +
                " 个 GUID 冲突。已自动处理可安全归档的内置包，其余冲突需要检查重复资源。");
        }
    }

    private static bool ArchiveEmbeddedPackage(string packageRoot, string packageName)
    {
        if (!Directory.Exists(packageRoot)) return false;
        string backupRoot = Path.Combine(Directory.GetParent(ProjectRoot).FullName,
            Path.GetFileName(ProjectRoot) + "_OBYFrameLegacyPackages");
        Directory.CreateDirectory(backupRoot);
        string safeName = packageName.Replace('/', '_').Replace('\\', '_').Replace(':', '_');
        string destination = Path.Combine(backupRoot, safeName);
        if (Directory.Exists(destination) || File.Exists(destination + ".meta"))
        {
            destination = Path.Combine(backupRoot, safeName + "_" + DateTime.Now.ToString("yyyyMMddHHmmss"));
        }

        string metaPath = packageRoot + ".meta";
        string destinationMeta = destination + ".meta";
        bool directoryMoved = false;
        bool metaMoved = false;
        try
        {
            Directory.Move(packageRoot, destination);
            directoryMoved = true;
            if (File.Exists(metaPath))
            {
                File.Move(metaPath, destinationMeta);
                metaMoved = true;
            }
            Debug.Log("[OBYFrame] 已归档与 Package Manager 冲突的内置包：" + packageName
                + "，备份位置：" + destination);
            return true;
        }
        catch (Exception exception)
        {
            try
            {
                if (metaMoved && !File.Exists(metaPath) && File.Exists(destinationMeta)) File.Move(destinationMeta, metaPath);
                if (directoryMoved && !Directory.Exists(packageRoot) && Directory.Exists(destination)) Directory.Move(destination, packageRoot);
            }
            catch (Exception rollbackException)
            {
                Debug.LogError("[OBYFrame] 冲突包归档回滚失败：" + rollbackException.Message);
            }
            Debug.LogError("[OBYFrame] 无法归档冲突内置包 " + packageName + "：" + exception.Message);
            return false;
        }
    }

    private static int CountPackageGuidConflicts()
    {
        string assetsPath = Path.Combine(ProjectRoot, "Assets");
        string packageCachePath = Path.Combine(ProjectRoot, "Library", "PackageCache");
        if (!Directory.Exists(assetsPath) || !Directory.Exists(packageCachePath)) return 0;

        Dictionary<string, string> assetGuids = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        HashSet<string> reportedAssetDuplicates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string metaPath in Directory.GetFiles(assetsPath, "*.meta", SearchOption.AllDirectories))
        {
            string guid = ReadMetaGuid(metaPath);
            if (string.IsNullOrEmpty(guid)) continue;
            string assetPath = ToAssetPath(metaPath.Substring(0, metaPath.Length - 5));
            string existingAssetPath;
            if (assetGuids.TryGetValue(guid, out existingAssetPath))
            {
                if (reportedAssetDuplicates.Add(guid))
                {
                    Debug.LogError("[OBYFrame] Assets 内部 GUID 冲突：" + existingAssetPath + " 与 "
                        + assetPath + " 使用相同 GUID " + guid + "。");
                }
                continue;
            }
            assetGuids.Add(guid, assetPath);
        }

        int conflicts = reportedAssetDuplicates.Count;
        foreach (string metaPath in Directory.GetFiles(packageCachePath, "*.meta", SearchOption.AllDirectories))
        {
            string guid = ReadMetaGuid(metaPath);
            string assetPath;
            if (string.IsNullOrEmpty(guid) || !assetGuids.TryGetValue(guid, out assetPath)) continue;
            conflicts++;
            Debug.LogError("[OBYFrame] Package GUID 冲突：" + assetPath + " 与 " +
                metaPath.Substring(ProjectRoot.Length + 1) + " 使用相同 GUID " + guid + "。");
        }
        return conflicts;
    }

    private static string ReadPackageName(string packageJsonPath)
    {
        try
        {
            string content = File.ReadAllText(packageJsonPath);
            Match match = Regex.Match(content, "\\\"name\\\"\\s*:\\s*\\\"([^\\\"]+)\\\"");
            return match.Success ? match.Groups[1].Value : string.Empty;
        }
        catch (Exception exception)
        {
            Debug.LogWarning("[OBYFrame] 读取包信息失败：" + packageJsonPath + "，" + exception.Message);
            return string.Empty;
        }
    }

    private static string ReadMetaGuid(string metaPath)
    {
        try
        {
            foreach (string line in File.ReadLines(metaPath))
            {
                Match match = Regex.Match(line, "^guid:\\s*([0-9a-fA-F]+)\\s*$");
                if (match.Success) return match.Groups[1].Value;
            }
        }
        catch (Exception exception)
        {
            Debug.LogWarning("[OBYFrame] 读取资源 GUID 失败：" + metaPath + "，" + exception.Message);
        }
        return string.Empty;
    }

    private static string ToAssetPath(string absolutePath)
    {
        string root = ProjectRoot.Replace('/', '\\').TrimEnd('\\') + "\\";
        string normalized = absolutePath.Replace('/', '\\');
        if (normalized.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            return normalized.Substring(root.Length).Replace('\\', '/');
        return normalized;
    }

    private static void ApplyPlayerDefaults()
    {
        PlayerSettings.SplashScreen.showUnityLogo = false;
        PlayerSettings.runInBackground = true;
        ApplyAndroidDefaults();
        PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARMv7 | AndroidArchitecture.ARM64;
        PersistProjectSettingsDefaults();
#if UNITY_6000_0_OR_NEWER
        if (OBYFrameAndroidBuildValidation.HasFrameworkActivityManifest() &&
            PlayerSettings.Android.applicationEntry != AndroidApplicationEntry.Activity)
        {
            PlayerSettings.Android.applicationEntry = AndroidApplicationEntry.Activity;
            AssetDatabase.SaveAssets();
        }
#endif
    }

    // unitypackage 不包含 ProjectSettings。即使导入时选中 PC，也要写入 Android 目标设置。
    private static void ApplyAndroidDefaults()
    {
        bool changed = false;
        if (PlayerSettings.Android.minSdkVersion != AndroidSdkVersions.AndroidApiLevel24)
        {
            PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel24;
            changed = true;
        }
        if (PlayerSettings.Android.targetSdkVersion != AndroidSdkVersions.AndroidApiLevel29)
        {
            PlayerSettings.Android.targetSdkVersion = AndroidSdkVersions.AndroidApiLevel29;
            changed = true;
        }
        if (PlayerSettings.defaultInterfaceOrientation != UIOrientation.LandscapeLeft)
        {
            PlayerSettings.defaultInterfaceOrientation = UIOrientation.LandscapeLeft;
            changed = true;
        }
        if (changed) AssetDatabase.SaveAssets();
    }

    private static void EnsureNewtonsoftPackageIfSupported()
    {
        if (!SupportsUnityPipeline()) return;
        string manifestPath = Path.Combine(ProjectRoot, "Packages", "manifest.json");
        if (!File.Exists(manifestPath)) return;
        if (AddPackageDependency(manifestPath, NewtonsoftPackage, NewtonsoftVersion))
        {
            Debug.Log("[OBYFrame] 已将 Newtonsoft Json 包加入 Package Manager 依赖，避免内置 DLL 冲突。");
            AssetDatabase.Refresh();
        }
    }

    private static bool AddPackageDependency(string manifestPath, string packageName, string version)
    {
        string source = File.ReadAllText(manifestPath);
        string quote = ((char)34).ToString();
        if (source.IndexOf(quote + packageName + quote, StringComparison.Ordinal) >= 0) return false;

        Match dependencies = Regex.Match(source, quote + "dependencies" + quote + "\\s*:\\s*\\{");
        if (!dependencies.Success) return false;
        string newline = source.IndexOf("\r\n", StringComparison.Ordinal) >= 0 ? "\r\n" : "\n";
        string insertion = newline + "    " + quote + packageName + quote + ": " + quote + version + quote + ",";
        string updated = source.Insert(dependencies.Index + dependencies.Length, insertion);
        if (string.Equals(source, updated, StringComparison.Ordinal)) return false;
        File.WriteAllText(manifestPath, updated);
        return true;
    }

    private static void AddManifestPackageNames(HashSet<string> packageNames)
    {
        string manifestPath = Path.Combine(ProjectRoot, "Packages", "manifest.json");
        if (!File.Exists(manifestPath)) return;
        string manifest = File.ReadAllText(manifestPath);
        Match dependencies = Regex.Match(manifest, "\"dependencies\"\\s*:\\s*\\{([\\s\\S]*?)\\}");
        if (!dependencies.Success) return;
        MatchCollection matches = Regex.Matches(dependencies.Groups[1].Value, "\"([^\"]+)\"\\s*:");
        foreach (Match match in matches) packageNames.Add(match.Groups[1].Value);
    }

    private static void PersistProjectSettingsDefaults()
    {
        string settingsPath = Path.Combine(ProjectRoot, "ProjectSettings", "ProjectSettings.asset");
        if (!File.Exists(settingsPath)) return;

        string settings = File.ReadAllText(settingsPath);
        string updated = settings;
        updated = Regex.Replace(updated, @"^ +m_ShowUnitySplashLogo:[^\r\n]*", "  m_ShowUnitySplashLogo: 0", RegexOptions.Multiline);
        updated = Regex.Replace(updated, @"^ +runInBackground:[^\r\n]*", "  runInBackground: 1", RegexOptions.Multiline);
        updated = Regex.Replace(updated, @"^ +AndroidTargetArchitectures:[^\r\n]*", "  AndroidTargetArchitectures: 3", RegexOptions.Multiline);
        if (!string.Equals(settings, updated, StringComparison.Ordinal))
        {
            File.WriteAllText(settingsPath, updated);
            AssetDatabase.Refresh();
        }
    }

    // 已发布项目保留完整的业务构建列表，不能用示例 MainScene 覆盖。
    private const string ProjectEntryPath = "Assets/Game/选择页/选择页.unity";

    private static void EnsureBuildScenes()
    {
        if (EditorBuildSettings.scenes.Length != 0) return;
        EditorBuildSettings.scenes = new[]
        {
            new EditorBuildSettingsScene(AuthorizationScenePath, true),
            new EditorBuildSettingsScene(ProjectEntryPath, true),
        };
    }

    private static void InitializeStartupScene()
    {
        if (Application.isBatchMode || EditorApplication.isPlayingOrWillChangePlaymode) return;
        string marker = StartupSceneMarkerPrefix + ProjectRoot;
        if (EditorPrefs.GetBool(marker, false)) return;
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(AuthorizationScenePath) == null) return;

        OpenAuthorizationSceneIfSafe();
        EditorPrefs.SetBool(marker, true);
    }

    private static bool OpenAuthorizationSceneIfSafe()
    {
        if (SceneManager.sceneCount != 1) return false;
        Scene current = SceneManager.GetActiveScene();
        if (!current.IsValid() || !current.isLoaded || current.isDirty) return false;

        bool isEmptyUntitled = string.IsNullOrEmpty(current.path) && current.rootCount == 0;
        bool isUnitySample = current.path == UnitySampleScenePath;
        if (!isEmptyUntitled && !isUnitySample) return false;

        return EditorSceneManager.OpenScene(AuthorizationScenePath, OpenSceneMode.Single).isLoaded;
    }

    private static void RemoveUnityTemplateAssets()
    {
        string[] files =
        {
            "Assets/Readme.asset",
            UnitySampleScenePath,
            "Assets/Settings/SampleSceneProfile.asset"
        };

        bool changed = false;

        // URP assets from the Unity template may point at SampleSceneProfile.
        // Point them to the framework's default volume profile before deleting the sample.
        string sampleGuid = AssetDatabase.AssetPathToGUID("Assets/Settings/SampleSceneProfile.asset");
        string defaultGuid = AssetDatabase.AssetPathToGUID("Assets/Settings/DefaultVolumeProfile.asset");
        if (!string.IsNullOrEmpty(sampleGuid) && !string.IsNullOrEmpty(defaultGuid))
        {
            foreach (string path in new[] { "Assets/Settings/PC_RPAsset.asset", "Assets/Settings/Mobile_RPAsset.asset" })
            {
                if (!File.Exists(Path.Combine(ProjectRoot, path))) continue;
                string content = File.ReadAllText(Path.Combine(ProjectRoot, path));
                string updated = content.Replace(sampleGuid, defaultGuid);
                if (!string.Equals(content, updated, StringComparison.Ordinal))
                {
                    File.WriteAllText(Path.Combine(ProjectRoot, path), updated);
                    changed = true;
                }
            }
        }

        foreach (string file in files)
        {
            // If an open scene could not be replaced safely, leave it on disk.
            if (file == UnitySampleScenePath && SceneManager.GetSceneByPath(file).IsValid()) continue;
            if (AssetDatabase.DeleteAsset(file)) changed = true;
        }

        string[] folders = { "Assets/TutorialInfo" };
        foreach (string folder in folders)
        {
            if (AssetDatabase.DeleteAsset(folder)) changed = true;
        }

        if (changed) AssetDatabase.Refresh();
    }

    private static bool RemoveUnityVersionControlPackage()
    {
        if (versionControlRemoval != null) return true;
        if (versionControlRemovalFailed) return false;

        foreach (UnityEditor.PackageManager.PackageInfo package in UnityEditor.PackageManager.PackageInfo.GetAllRegisteredPackages())
        {
            if (package.name != VersionControlPackage || !package.isDirectDependency) continue;
            // Let UPM update the lock file and coordinate the assembly reload.
            versionControlRemoval = Client.Remove(VersionControlPackage);
            EditorApplication.update += PollVersionControlRemoval;
            return true;
        }
        return false;
    }

    private static void PollVersionControlRemoval()
    {
        if (!versionControlRemoval.IsCompleted) return;
        EditorApplication.update -= PollVersionControlRemoval;
        if (versionControlRemoval.Status == StatusCode.Failure)
        {
            Debug.LogWarning("[OBYFrame] 无法移除 Unity Version Control：" + versionControlRemoval.Error.message);
            versionControlRemovalFailed = true;
        }
        else
        {
            Debug.Log("[OBYFrame] 已通过 Package Manager 移除 Unity Version Control 包。");
        }

        versionControlRemoval = null;
        EditorApplication.delayCall += ApplyAfterImport;
    }

    private static void EnsureTouchLayer()
    {
        UnityEngine.Object[] assets = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset");
        if (assets == null || assets.Length == 0) return;

        SerializedObject tagManager = new SerializedObject(assets[0]);
        SerializedProperty layers = tagManager.FindProperty("layers");
        if (layers == null || !layers.isArray) return;

        for (int index = 0; index < layers.arraySize; index++)
        {
            if (string.Equals(layers.GetArrayElementAtIndex(index).stringValue, "Touch", StringComparison.Ordinal)) return;
        }

        for (int index = 6; index < layers.arraySize; index++)
        {
            SerializedProperty layer = layers.GetArrayElementAtIndex(index);
            if (!string.IsNullOrEmpty(layer.stringValue)) continue;
            layer.stringValue = "Touch";
            tagManager.ApplyModifiedPropertiesWithoutUndo();
            AssetDatabase.SaveAssets();
            Debug.Log("[OBYFrame] 已自动添加 Unity Layer: Touch (" + index + ")");
            return;
        }
    }

    private static void DisableD3D11FlipModel()
    {
        PropertyInfo property = typeof(PlayerSettings).GetProperty("useFlipModelSwapchain", BindingFlags.Public | BindingFlags.Static);
        if (property != null && property.CanWrite && property.PropertyType == typeof(bool))
        {
            property.SetValue(null, false, null);
        }
    }

    private static void EnsurePipelinePackageIfSupported()
    {
        if (!SupportsUnityPipeline() || packageRequestRunning) return;
        string manifestPath = Path.Combine(ProjectRoot, "Packages", "manifest.json");
        if (!File.Exists(manifestPath)) return;
        string manifest = File.ReadAllText(manifestPath);
        if (manifest.IndexOf("\"" + PipelinePackage + "\"", StringComparison.Ordinal) >= 0) return;

        packageRequestRunning = true;
        pipelineRequest = Client.Add(PipelinePackage + "@" + PipelineVersion);
        EditorApplication.update -= PollPipelineRequest;
        EditorApplication.update += PollPipelineRequest;
    }

    private static void PollPipelineRequest()
    {
        if (pipelineRequest == null || !pipelineRequest.IsCompleted) return;
        EditorApplication.update -= PollPipelineRequest;
        packageRequestRunning = false;
        if (pipelineRequest.Status == StatusCode.Failure)
        {
            Debug.LogWarning("[OBYFrame] Unity Pipeline 自动安装失败：" + pipelineRequest.Error.message);
        }
        else
        {
            Debug.Log("[OBYFrame] 已自动安装 Unity Pipeline " + PipelineVersion);
            // Package Manager dependencies are resolved after Add completes. Re-run the
            // conflict guard on the next editor tick so copied packages are handled after
            // Newtonsoft Json has entered PackageCache.
            EditorApplication.delayCall += ApplyAfterImport;
        }
        pipelineRequest = null;
    }

    private static bool SupportsUnityPipeline()
    {
        int major;
        return int.TryParse(Application.unityVersion.Split('.')[0], out major) && major >= 6000;
    }

    private static void ApplyCurrentPlatformSettings()
    {
        if (EditorUserBuildSettings.activeBuildTarget == BuildTarget.Android)
            SetStaticProperty("UnityEditor.PlayerSettings+Android", "forceSDCardPermission", true);

        // 资产包不包含 ProjectSettings，导入时同时初始化两个平台。
        bool changed = EnsureIl2Cpp(ScriptingTarget.Standalone);
        changed |= EnsureIl2Cpp(ScriptingTarget.Android);
        if (changed) AssetDatabase.SaveAssets();
    }

    private static bool EnsureIl2Cpp(ScriptingTarget target)
    {
        try
        {
            if (PlayerSettings.GetScriptingBackend(target) == ScriptingImplementation.IL2CPP) return false;
            PlayerSettings.SetScriptingBackend(target, ScriptingImplementation.IL2CPP);
            return true;
        }
        catch (Exception exception)
        {
            Debug.LogWarning("[OBYFrame] 设置 " + target + " IL2CPP 失败：" + exception.Message);
            return false;
        }
    }

    private static void SetInputHandlerLast()
    {
        if (EditorApplication.isCompiling || EditorApplication.isUpdating)
        {
            if (inputHandlerRetryCount++ < 20) EditorApplication.delayCall += SetInputHandlerLast;
            return;
        }
        inputHandlerRetryCount = 0;
        SerializedProperty input = GetInputHandlerSetting();
        if (input == null)
        {
            Debug.LogWarning("[OBYFrame] 无法读取 Active Input Handling，请检查 Player Settings。");
            return;
        }

        if (input.intValue == LegacyInputHandler) return;

        input.intValue = LegacyInputHandler;
        input.serializedObject.ApplyModifiedPropertiesWithoutUndo();
        AssetDatabase.SaveAssets();
        Debug.Log("[OBYFrame] Active Input Handling 已设置为 " + DescribeInputHandler(LegacyInputHandler) + "。");
    }

    internal static bool CanBuildWithInputSettings(BuildTarget target)
    {
        if (target != BuildTarget.Android) return true;
        SerializedProperty input = GetInputHandlerSetting();
        return input != null && input.intValue == LegacyInputHandler && EditorUsesLegacyInputOnly;
    }

    private static bool EditorUsesLegacyInputOnly
    {
        get
        {
#if ENABLE_LEGACY_INPUT_MANAGER && !ENABLE_INPUT_SYSTEM
            return true;
#else
            return false;
#endif
        }
    }

    private static SerializedProperty GetInputHandlerSetting()
    {
        foreach (UnityEngine.Object asset in AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/ProjectSettings.asset"))
        {
            if (asset is PlayerSettings) return new SerializedObject(asset).FindProperty("activeInputHandler");
        }
        return null;
    }

    private static string DescribeInputHandler(int value)
    {
        switch (value)
        {
            case LegacyInputHandler: return "Input Manager (Old)";
            case 1: return "Input System Package (New)";
            case BothInputHandler: return "Both";
            default: return "Unknown";
        }
    }

    private static void RunSelfCheck()
    {
        string manifestPath = Path.Combine(ProjectRoot, "Packages", "manifest.json");
        string manifest = File.Exists(manifestPath) ? File.ReadAllText(manifestPath) : string.Empty;

        bool hasTouchLayer = false;
        foreach (string layer in InternalEditorUtility.layers)
        {
            if (string.Equals(layer, "Touch", StringComparison.Ordinal))
            {
                hasTouchLayer = true;
                break;
            }
        }

        string packageQuote = ((char)34).ToString();
        string pipelinePackageToken = packageQuote + PipelinePackage + packageQuote;
        string inputPackageToken = packageQuote + InputPackage + packageQuote;
        bool hasInputSystem = manifest.IndexOf(inputPackageToken, StringComparison.Ordinal) >= 0;
        bool hasPipeline = manifest.IndexOf(pipelinePackageToken, StringComparison.Ordinal) >= 0;
        int input = GetInputHandlerSetting()?.intValue ?? -1;
        // 新项目可能尚未序列化后端覆盖项，以 Unity 当前的有效设置为准。
        bool usesStandaloneIl2Cpp = PlayerSettings.GetScriptingBackend(ScriptingTarget.Standalone) == ScriptingImplementation.IL2CPP;
        bool usesAndroidIl2Cpp = PlayerSettings.GetScriptingBackend(ScriptingTarget.Android) == ScriptingImplementation.IL2CPP;
        bool noCollabProxy = manifest.IndexOf("com.unity.collab-proxy", StringComparison.Ordinal) < 0;
        bool scenesReady = EditorBuildSettings.scenes.Length >= 2
            && EditorBuildSettings.scenes[0].path == "Assets/Authorization/授权.unity"
            && EditorBuildSettings.scenes[1].path == ProjectEntryPath;

        Debug.Log("[OBYFrame] 导入自检：Touch=" + hasTouchLayer
            + "，Pipeline=" + (SupportsUnityPipeline() && hasPipeline)
            + "，UnityVersionControlRemoved=" + noCollabProxy
            + "，SceneListReady=" + scenesReady
            + "，InputSystem=" + hasInputSystem
            + "，InputHandling=" + DescribeInputHandler(input)
            + "，InputMatchesTarget=" + (input == LegacyInputHandler)
            + "，StandaloneIL2CPP=" + usesStandaloneIl2Cpp
            + "，AndroidIL2CPP=" + usesAndroidIl2Cpp
            + "，AndroidMinAPI=" + (int)PlayerSettings.Android.minSdkVersion
            + "，AndroidTargetAPI=" + (int)PlayerSettings.Android.targetSdkVersion
            + "，Orientation=" + PlayerSettings.defaultInterfaceOrientation
            + "，RunInBackground=" + PlayerSettings.runInBackground
            + "，AndroidArchitectures=" + PlayerSettings.Android.targetArchitectures);
    }
    private static void SetStaticProperty(string typeName, string propertyName, object value)
    {
        Type type = typeof(PlayerSettings).Assembly.GetType(typeName);
        PropertyInfo property = type == null ? null : type.GetProperty(propertyName, BindingFlags.Public | BindingFlags.Static);
        if (property == null || !property.CanWrite) return;
        try
        {
            property.SetValue(null, value, null);
        }
        catch (Exception exception)
        {
            Debug.LogWarning("[OBYFrame] 设置 Android 写入权限失败：" + exception.Message);
        }
    }

    private static string ProjectRoot
    {
        get { return Directory.GetParent(Application.dataPath).FullName; }
    }
}
#endif


