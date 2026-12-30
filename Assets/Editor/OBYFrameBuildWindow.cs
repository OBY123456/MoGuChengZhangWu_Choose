#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.SceneManagement;
using QRCodeMode = Encryption.Authorization.UnauthorizedQRCodeMode;

internal sealed class OBYFrameBuildWindow : EditorWindow
{
    private const string LegacyProfilesKey = "OBYFrame.BuildProfiles";
    // EditorPrefs 在所有工程间共享。产品编号必须保存在当前工程自己的模板中。
    private static string ProfilesKey => LegacyProfilesKey + "." + Hash128.Compute(Application.dataPath);
    private const string DefaultProfileName = "Default";
    private const string AuthorizationScenePath = "Assets/Authorization/授权.unity";
    private const string MainScenePath = "Assets/Scenes/MainScene.unity";

    [Serializable]
    private sealed class Profile
    {
        public string name = DefaultProfileName;
        public LanguageType languageType;
        public string productName;
        public string version;
        public string packageName;
        public int pcFrameRate = 60;
        public int androidFrameRate = 30;
        public int trialDurationMinutes = OBYFrameRuntimeSettings.DefaultTrialDurationMinutes;
        public QRCodeMode qrCodeDisplayMode = QRCodeMode.授权码加付款码;
        public string productCodeCN;
        public string productCodeEN;
        public List<SceneEntry> scenes = new List<SceneEntry>();
    }

    [Serializable]
    private sealed class SceneEntry
    {
        public string path;
        public bool enabled = true;

        public SceneEntry() { }
        public SceneEntry(string scenePath, bool isEnabled)
        {
            path = scenePath;
            enabled = isEnabled;
        }
    }

    [Serializable]
    private sealed class ProfileStore
    {
        public List<Profile> profiles = new List<Profile>();
        public int selectedIndex;
        public bool hasProfileLanguages;
    }

    private readonly List<Profile> profiles = new List<Profile>();
    private Profile currentProfile;
    private int selectedProfileIndex;
    private Vector2 scrollPosition;
    private GUIStyle scenePathStyle;
    private string statusMessage;

    private const string RuntimeSettingsAssetPath = "Assets/Resources/OBYFrameRuntimeSettings.asset";

    [MenuItem("OBYFrame/Build Settings")]
    private static void Open()
    {
        GetWindow<OBYFrameBuildWindow>("OBYFrame打包设置");
    }

    private void OnEnable()
    {
        minSize = new Vector2(480f, 540f);
        LoadProfiles();
        if (profiles.Count == 0)
        {
            foreach (LanguageType language in new[] { LanguageType.中文, LanguageType.英文 })
            {
                Profile profile = CreateDefaultProfile();
                profile.name = language == LanguageType.中文 ? "中文版" : "英文版";
                profile.languageType = language;
                profiles.Add(profile);
            }
            selectedProfileIndex = GetRuntimeLanguage() == LanguageType.英文 ? 1 : 0;
            SaveProfiles();
        }

        selectedProfileIndex = Mathf.Clamp(selectedProfileIndex, 0, profiles.Count - 1);
        currentProfile = profiles[selectedProfileIndex];
        LanguageManger.languageType = currentProfile.languageType;
        EnsureProfileDefaults(currentProfile);
        if (string.Equals(currentProfile.name, DefaultProfileName, StringComparison.Ordinal))
        {
            currentProfile.scenes.Clear();
            foreach (EditorBuildSettingsScene scene in EditorBuildSettings.scenes)
            {
                currentProfile.scenes.Add(new SceneEntry(scene.path, scene.enabled));
            }
            SaveProfiles();
        }
        UpdateWindowTitle();
        Repaint();
    }

    private void OnGUI()
    {
        UpdateWindowTitle();
        if (currentProfile == null)
        {
            EditorGUILayout.HelpBox(Localize("没有可用的打包模板。"), MessageType.Error);
            if (GUILayout.Button(Localize("创建默认模板"))) OnEnable();
            return;
        }

        BuildTarget target = EditorUserBuildSettings.activeBuildTarget;
        bool isAndroid = target == BuildTarget.Android;
        EditorGUILayout.BeginHorizontal();
        GUILayout.Label("当前平台", GUILayout.Width(68));
        GUILayout.Label(target.ToString(), EditorStyles.boldLabel);
        GUILayout.FlexibleSpace();
        GUILayout.Label("框架语言", GUILayout.Width(68));
        LanguageType selectedLanguage = (LanguageType)EditorGUILayout.EnumPopup(currentProfile.languageType, GUILayout.Width(100));
        if (selectedLanguage != currentProfile.languageType)
        {
            currentProfile.languageType = selectedLanguage;
            ApplyProfileLanguage();
        }
        EditorGUILayout.EndHorizontal();
        DrawProfileToolbar();

        EditorGUILayout.Space(4);
        currentProfile.productName = EditorGUILayout.TextField(Localize("产品名字"), currentProfile.productName);
        currentProfile.version = EditorGUILayout.TextField(Localize("版本号"), currentProfile.version);
        if (isAndroid)
        {
            currentProfile.packageName = EditorGUILayout.TextField(Localize("包名"), currentProfile.packageName);
        }

        int configuredFrameRate = isAndroid ? currentProfile.androidFrameRate : currentProfile.pcFrameRate;
        int updatedFrameRate = EditorGUILayout.IntField(Localize("最高帧数"), configuredFrameRate);
        updatedFrameRate = Mathf.Clamp(updatedFrameRate, 1, 1000);
        if (isAndroid)
        {
            currentProfile.androidFrameRate = updatedFrameRate;
        }
        else
        {
            currentProfile.pcFrameRate = updatedFrameRate;
        }

        currentProfile.trialDurationMinutes = Mathf.Clamp(
            EditorGUILayout.IntField("试用时长（分钟）", currentProfile.trialDurationMinutes),
            1, OBYFrameRuntimeSettings.MaxTrialDurationMinutes);

        EditorGUILayout.Space(8);
        EditorGUILayout.LabelField("授权设置", EditorStyles.boldLabel);
        currentProfile.qrCodeDisplayMode = (QRCodeMode)EditorGUILayout.EnumPopup(
            "二维码显示模式", currentProfile.qrCodeDisplayMode);
        currentProfile.productCodeCN = EditorGUILayout.TextField("中文产品编号", currentProfile.productCodeCN);
        currentProfile.productCodeEN = EditorGUILayout.TextField("英文产品编号", currentProfile.productCodeEN);
        bool hasProductCode = HasActiveProductCode();
        if (!hasProductCode)
        {
            EditorGUILayout.HelpBox(currentProfile.languageType == LanguageType.英文
                ? "请填写英文产品编号后再应用或打包。"
                : "请填写中文产品编号后再应用或打包。", MessageType.Warning);
        }

        EditorGUILayout.Space(8);
        EditorGUILayout.LabelField(
            $"打包场景    共 {currentProfile.scenes.Count} 个，已勾选 {CountCheckedScenes()} 个", EditorStyles.boldLabel);
        EditorGUILayout.HelpBox(Localize("新增场景依次追加到末尾。保存后同步到 Build Settings，默认从授权场景启动。"), MessageType.Info);

        if (scenePathStyle == null)
        {
            scenePathStyle = new GUIStyle(EditorStyles.label);
#if UNITY_EDITOR_WIN && UNITY_6000_0_OR_NEWER && !UNITY_6000_1_OR_NEWER
            // 大量中文关卡名可能触发 Unity 6.0 内置回退字体图集断言。
            Font font = OBYFrameDocumentPreview.GetChineseFont();
            if (font != null) scenePathStyle.font = font;
#endif
        }
        scrollPosition = EditorGUILayout.BeginScrollView(scrollPosition, GUILayout.ExpandHeight(true));
        for (int row = 0; row < currentProfile.scenes.Count; row++)
        {
            int index = GetSceneIndexForRow(row);
            SceneEntry entry = currentProfile.scenes[index];
            EditorGUILayout.BeginHorizontal();
            entry.enabled = EditorGUILayout.Toggle(entry.enabled, GUILayout.Width(20));
            EditorGUILayout.LabelField(entry.path ?? string.Empty, scenePathStyle);
            if (GUILayout.Button(Localize("删除"), GUILayout.Width(52)))
            {
                currentProfile.scenes.RemoveAt(index);
                GUIUtility.ExitGUI();
            }
            EditorGUILayout.EndHorizontal();
        }
        GUILayout.FlexibleSpace();
        EditorGUILayout.EndScrollView();
        EditorGUILayout.Space(4);

        EditorGUILayout.BeginHorizontal();
        if (GUILayout.Button(Localize("添加当前场景")))
        {
            AddScene(SceneManager.GetActiveScene().path);
        }
        if (GUILayout.Button(Localize("从文件选择场景")))
        {
            string path = EditorUtility.OpenFilePanel(Localize("选择 Unity 场景"), Application.dataPath, "unity");
            if (!string.IsNullOrEmpty(path))
            {
                AddScene(FileUtil.GetProjectRelativePath(path));
            }
        }
        EditorGUILayout.EndHorizontal();

        EditorGUILayout.Space(8);
        if (!string.IsNullOrEmpty(statusMessage))
        {
            EditorGUILayout.HelpBox(statusMessage, MessageType.Info);
        }

        EditorGUILayout.BeginHorizontal();
        GUI.enabled = hasProductCode;
        if (GUILayout.Button(Localize("保存模板并应用场景")))
        {
            SaveCurrentProfile(true);
        }
        GUI.enabled = hasProductCode && HasEnabledScene();
        if (GUILayout.Button(Localize("开始打包")))
        {
            SaveCurrentProfile(true);
            Build(target);
        }
        GUI.enabled = true;
        EditorGUILayout.EndHorizontal();
    }

    private void SelectProfile(int index)
    {
        selectedProfileIndex = index;
        currentProfile = profiles[index];
        scrollPosition = Vector2.zero;
        statusMessage = null;
        ApplyProfileLanguage();
    }

    private void ApplyProfileLanguage()
    {
        LanguageManger.languageType = currentProfile.languageType;
        SaveProfiles();
        if (HasActiveProductCode()) SaveRuntimeSettings();
        Repaint();
    }

    private void DrawProfileToolbar()
    {
        EditorGUILayout.BeginHorizontal();
        string[] names = profiles.ConvertAll(profile => profile.name).ToArray();
        int newIndex = EditorGUILayout.Popup(Localize("打包模板"), selectedProfileIndex, names);
        if (newIndex != selectedProfileIndex)
        {
            SaveCurrentProfile(false);
            SelectProfile(newIndex);
        }

        if (GUILayout.Button(Localize("新建"), GUILayout.Width(48)))
        {
            SaveCurrentProfile(false);
            Profile profile = CreateDefaultProfile();
            profile.name = "Profile" + (profiles.Count + 1);
            profiles.Add(profile);
            SelectProfile(profiles.Count - 1);
        }
        if (GUILayout.Button(Localize("复制"), GUILayout.Width(48)))
        {
            Profile copy = CloneProfile(currentProfile);
            copy.name = currentProfile.name + "_Copy";
            profiles.Add(copy);
            SelectProfile(profiles.Count - 1);
        }
        GUI.enabled = profiles.Count > 1;
        if (GUILayout.Button(Localize("删除"), GUILayout.Width(48)))
        {
            profiles.RemoveAt(selectedProfileIndex);
            SelectProfile(Mathf.Clamp(selectedProfileIndex, 0, profiles.Count - 1));
        }
        GUI.enabled = true;
        EditorGUILayout.EndHorizontal();

        string newName = EditorGUILayout.TextField(Localize("模板名称"), currentProfile.name);
        if (!string.Equals(newName, currentProfile.name, StringComparison.Ordinal))
        {
            currentProfile.name = string.IsNullOrWhiteSpace(newName) ? "Profile" : newName.Trim();
        }
    }

    private int GetSceneIndexForRow(int row)
    {
        // 仅交换默认两行的显示位置，保留授权入口的构建索引和后续场景的添加顺序。
        List<SceneEntry> scenes = currentProfile.scenes;
        if (row < 2 && scenes.Count >= 2 &&
            scenes[0].path == AuthorizationScenePath && scenes[1].path == MainScenePath)
        {
            return 1 - row;
        }
        return row;
    }

    private void AddScene(string path)
    {
        if (string.IsNullOrEmpty(path) || !path.EndsWith(".unity", StringComparison.OrdinalIgnoreCase))
        {
            statusMessage = Localize("请选择有效的 Unity 场景。");
            return;
        }

        if (currentProfile.scenes.Exists(scene => string.Equals(scene.path, path, StringComparison.OrdinalIgnoreCase)))
        {
            statusMessage = Localize("场景已经在当前模板中。");
            return;
        }

        currentProfile.scenes.Add(new SceneEntry(path, true));
        scrollPosition.y = float.MaxValue;
        statusMessage = Localize("场景已添加。");
    }

    private bool HasActiveProductCode()
    {
        return !string.IsNullOrWhiteSpace(currentProfile.languageType == LanguageType.英文
            ? currentProfile.productCodeEN : currentProfile.productCodeCN);
    }

    private int CountCheckedScenes()
    {
        int count = 0;
        foreach (SceneEntry scene in currentProfile.scenes)
        {
            if (scene.enabled) count++;
        }
        return count;
    }

    private bool HasEnabledScene()
    {
        return currentProfile.scenes.Exists(scene => scene.enabled && !string.IsNullOrEmpty(scene.path));
    }

    private void SaveCurrentProfile(bool applyScenes)
    {
        if (currentProfile == null) return;
        currentProfile.name = string.IsNullOrWhiteSpace(currentProfile.name) ? DefaultProfileName : currentProfile.name.Trim();
        if (applyScenes)
        {
            PlayerSettings.companyName = "zhisheng";
            PlayerSettings.productName = currentProfile.productName;
            PlayerSettings.bundleVersion = currentProfile.version;
            if (EditorUserBuildSettings.activeBuildTarget == BuildTarget.Android)
            {
                PlayerSettings.SetApplicationIdentifier(UnityEditor.Build.NamedBuildTarget.Android, currentProfile.packageName);
            }

            SaveRuntimeSettings();

            List<EditorBuildSettingsScene> buildScenes = new List<EditorBuildSettingsScene>();
            foreach (SceneEntry scene in currentProfile.scenes)
            {
                if (string.IsNullOrEmpty(scene.path) || !File.Exists(Path.Combine(Directory.GetParent(Application.dataPath).FullName, scene.path))) continue;
                buildScenes.Add(new EditorBuildSettingsScene(scene.path, scene.enabled));
            }
            EditorBuildSettings.scenes = buildScenes.ToArray();
            AssetDatabase.SaveAssets();
            statusMessage = Localize("模板和 Build Settings 已保存。");
        }
        SaveProfiles();
    }

    private void Build(BuildTarget target)
    {
        if (!HasEnabledScene())
        {
            statusMessage = Localize("至少需要一个启用的打包场景。");
            return;
        }

        if (!OBYFrameProjectBootstrap.CanBuildWithInputSettings(target))
        {
            statusMessage = OBYFrameAndroidBuildValidation.InputError;
            return;
        }

        bool isWindows = target == BuildTarget.StandaloneWindows || target == BuildTarget.StandaloneWindows64;
        string extension = target == BuildTarget.Android ? "apk" : isWindows ? "exe" : string.Empty;
        string defaultDirectory = Directory.GetParent(Application.dataPath).FullName;
        string outputPath = EditorUtility.SaveFilePanel(
            Localize("选择输出路径"),
            defaultDirectory,
            currentProfile.productName,
            extension);
        if (string.IsNullOrEmpty(outputPath))
        {
            statusMessage = Localize("已取消打包。");
            return;
        }

        string requiredExtension = string.IsNullOrEmpty(extension) ? string.Empty : "." + extension;
        if (!string.IsNullOrEmpty(requiredExtension) && !outputPath.EndsWith(requiredExtension, StringComparison.OrdinalIgnoreCase))
        {
            outputPath += requiredExtension;
        }
        BuildReport report = BuildPipeline.BuildPlayer(EditorBuildSettings.scenes, outputPath, target, BuildOptions.None);
        statusMessage = Localize("打包结果") + " " + report.summary.result + "，" + Localize("输出") + " " + outputPath;
        Debug.Log("[OBYFrame] " + statusMessage);
        if (report.summary.result == BuildResult.Succeeded)
            EditorUtility.RevealInFinder(Path.GetFullPath(report.summary.outputPath));
    }

    private void LoadProfiles()
    {
        profiles.Clear();
        // 旧全局模板可能属于另一个产品，仅使用本项目的打包参数。
        bool migrateLanguages = false;
        string json = EditorPrefs.GetString(ProfilesKey, string.Empty);
        if (!string.IsNullOrEmpty(json))
        {
            try
            {
                ProfileStore store = JsonUtility.FromJson<ProfileStore>(json);
                if (store?.profiles != null)
                {
                    profiles.AddRange(store.profiles);
                    selectedProfileIndex = store.selectedIndex;
                    migrateLanguages = !store.hasProfileLanguages;
                }
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[OBYFrame] 读取打包模板失败：" + exception.Message);
            }
        }

        foreach (Profile profile in profiles)
        {
            if (profile.scenes == null) profile.scenes = new List<SceneEntry>();
            if (migrateLanguages)
            {
                // 旧模板没有语言字段。只在首次迁移时识别中英文模板，之后改名不改变语言。
                switch (profile.name)
                {
                    case "中文版": profile.languageType = LanguageType.中文; break;
                    case "英文版": profile.languageType = LanguageType.英文; break;
                    default: profile.languageType = GetRuntimeLanguage(); break;
                }
            }
            EnsureProfileDefaults(profile);
        }
        if (migrateLanguages && profiles.Count > 0) SaveProfiles();
    }

    private static LanguageType GetRuntimeLanguage()
    {
        var settings = AssetDatabase.LoadAssetAtPath<OBYFrameRuntimeSettings>(RuntimeSettingsAssetPath);
        return settings == null ? LanguageManger.languageType : settings.languageType;
    }

    private static void ReadAuthorizationDefaults(Profile profile)
    {
        var settings = AssetDatabase.LoadAssetAtPath<OBYFrameRuntimeSettings>(RuntimeSettingsAssetPath);
        if (settings == null) return;
        profile.qrCodeDisplayMode = settings.qrCodeDisplayMode;
        profile.productCodeCN = settings.productCodeCN;
        profile.productCodeEN = settings.productCodeEN;
    }

    private static void EnsureProfileDefaults(Profile profile)
    {
        if (profile == null) return;
        if (profile.pcFrameRate <= 0) profile.pcFrameRate = 60;
        if (profile.androidFrameRate <= 0) profile.androidFrameRate = 30;
        profile.trialDurationMinutes = OBYFrameRuntimeSettings.NormalizeTrialDurationMinutes(profile.trialDurationMinutes);
    }

    private void SaveRuntimeSettings()
    {
        OBYFrameRuntimeSettings settings = AssetDatabase.LoadAssetAtPath<OBYFrameRuntimeSettings>(RuntimeSettingsAssetPath);
        if (settings == null)
        {
            settings = ScriptableObject.CreateInstance<OBYFrameRuntimeSettings>();
            AssetDatabase.CreateAsset(settings, RuntimeSettingsAssetPath);
        }

        settings.pcFrameRate = currentProfile.pcFrameRate;
        settings.androidFrameRate = currentProfile.androidFrameRate;
        settings.trialDurationMinutes = currentProfile.trialDurationMinutes;
        settings.languageType = currentProfile.languageType;
        settings.qrCodeDisplayMode = currentProfile.qrCodeDisplayMode;
        settings.productCodeCN = currentProfile.productCodeCN?.Trim() ?? string.Empty;
        settings.productCodeEN = currentProfile.productCodeEN?.Trim() ?? string.Empty;
        EditorUtility.SetDirty(settings);
        AssetDatabase.SaveAssets();
    }

    private string Localize(string key)
    {
        return key;
    }

    private void UpdateWindowTitle()
    {
        titleContent = new GUIContent("OBYFrame打包设置");
    }

    private void SaveProfiles()
    {
        EditorPrefs.SetString(ProfilesKey, JsonUtility.ToJson(new ProfileStore
        {
            profiles = profiles,
            selectedIndex = selectedProfileIndex,
            hasProfileLanguages = true
        }));
    }

    private Profile CreateDefaultProfile()
    {
        Profile profile = new Profile { languageType = currentProfile?.languageType ?? GetRuntimeLanguage() };
        profile.productName = PlayerSettings.productName;
        profile.packageName = PlayerSettings.GetApplicationIdentifier(UnityEditor.Build.NamedBuildTarget.Android);
        profile.version = PlayerSettings.bundleVersion;
        ReadAuthorizationDefaults(profile);
        foreach (EditorBuildSettingsScene scene in EditorBuildSettings.scenes)
        {
            profile.scenes.Add(new SceneEntry(scene.path, scene.enabled));
        }
        if (profile.scenes.Count == 0)
        {
            profile.scenes.Add(new SceneEntry(AuthorizationScenePath, true));
            profile.scenes.Add(new SceneEntry("Assets/Game/选择页/选择页.unity", true));
        }
        return profile;
    }

    private static Profile CloneProfile(Profile source)
    {
        Profile copy = JsonUtility.FromJson<Profile>(JsonUtility.ToJson(source));
        if (copy.scenes == null) copy.scenes = new List<SceneEntry>();
        return copy;
    }
}
#endif
