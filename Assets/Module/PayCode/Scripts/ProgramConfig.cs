using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Newtonsoft.Json;
using Sirenix.OdinInspector;
using UnityEngine;
using MTFrame.MTEvent;

namespace Config
{
    [Serializable]
    public class ProgramData
    {
        public bool 是否显示鼠标 = true;
        public int 分辨率X = 1920;
        public int 分辨率Y = 1080;
        public PaymentModel 收费模式;
        public float 费用 = 0.01f;
        public int ChoosePort = 8061;
        public int GamePort = 8060;
        public int PortConfigVersion;
        public float GameDuration = 60f;
        public float QuestionDuration = 10f;
    }

    public enum PaymentModel
    {
        免费模式,
        付费模式
    }

    /// <summary>选择端设置窗口。保存后重启本机 UDP，并同步 Game 端的端口和玩法时长。</summary>
    [DefaultExecutionOrder(-11000)]
    public class ProgramConfig : MonoSingle<ProgramConfig>
    {
        public ProgramData programData = new ProgramData();

        public int ChoosePort { get { return programData.ChoosePort; } }
        public int GamePort { get { return programData.GamePort; } }
        public float GameDuration { get { return programData.GameDuration; } }
        public float QuestionDuration { get { return programData.QuestionDuration; } }
        public bool IsSettingsVisible { get { return showSettings; } }

        private const string FileName = "ProgramConfig.txt";
        private string configPath;
        private bool showSettings;
        private bool settingsAcknowledged;
        private float nextSettingsSendTime;
        private string revision = Guid.NewGuid().ToString("N");
        // 修改 Game 目标端口后，短时间同时向修改前和修改后的端口发送，
        // 让仍监听旧端口的 Game 端有机会完成迁移。
        private int previousGamePort = -1;
        private string choosePortText;
        private string gamePortText;
        private string gameDurationText;
        private string questionDurationText;
        private string message = "";
        private Rect windowRect = new Rect(430f, 120f, 1060f, 760f);
        private GUIStyle settingsWindowStyle;
        private GUIStyle settingsTitleStyle;
        private GUIStyle settingsLabelStyle;
        private GUIStyle settingsInputStyle;
        private GUIStyle settingsButtonStyle;
        private GUIStyle settingsStatusStyle;
        private Texture2D settingsWindowBackground;

        protected override void Awake()
        {
            base.Awake();
            if (Instance != this) return;
            configPath = AESEncryption.GetFilePath(FileName);
            LoadData();
            RefreshFields();
        }

        private void OnEnable()
        {
            if (Instance != this) return;
            EventManager.AddListener(GenericEventEnumType.Message, nameof(SettingsData), OnSettingsMessage);
        }

        private void OnDisable()
        {
            EventManager.RemoveListener(GenericEventEnumType.Message, nameof(SettingsData), OnSettingsMessage);
        }

        private void Start()
        {
            Screen.SetResolution(programData.分辨率X, programData.分辨率Y, FullScreenMode.FullScreenWindow);
        }

        private void Update()
        {
            if (!showSettings || settingsAcknowledged || Time.realtimeSinceStartup < nextSettingsSendTime)
                return;

            nextSettingsSendTime = Time.realtimeSinceStartup + 1f;
            SendSettings();
        }

        private void LoadData()
        {
            try
            {
                string text = AESEncryption.ReadAllText(FileName);
#if UNITY_ANDROID
                if (string.IsNullOrWhiteSpace(text))
                {
                    string legacyAndroidPath = Path.Combine(Application.persistentDataPath, FileName);
                    string legacyRootAndroidPath = Path.Combine(AESEncryption.AndroidUrl, FileName);
                    if (File.Exists(legacyRootAndroidPath))
                        text = FileHandle.ReadAllText(legacyRootAndroidPath);
                    if (string.IsNullOrWhiteSpace(text) && File.Exists(legacyAndroidPath))
                        text = FileHandle.ReadAllText(legacyAndroidPath);
                }
#else
                if (string.IsNullOrWhiteSpace(text))
                {
                    string legacyStreamingAssetsPath = Path.Combine(Application.streamingAssetsPath, FileName);
                    if (File.Exists(legacyStreamingAssetsPath))
                        text = FileHandle.ReadAllText(legacyStreamingAssetsPath);
                }
#endif
                if (!string.IsNullOrWhiteSpace(text))
                    programData = FileHandle.DeserializeObject<ProgramData>(text, true);
                Normalize(programData);
                SaveData();
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[ProgramConfig] 读取选择端配置失败，使用默认值：" + exception.Message, this);
                programData = new ProgramData();
                Normalize(programData);
            }
        }

        private static void Normalize(ProgramData data)
        {
            if (data == null) throw new ArgumentException("配置不能为空。");

            // PortConfigVersion=1 的设备配置来自旧设置页，可能保存过 8061/8062 等未配对端口。
            // Game/Choose 的初始协议端口固定为 8061/8060，首次升级时统一迁移，后续版本保留玩家新设置。
            if (data.PortConfigVersion < 2)
            {
                data.ChoosePort = 8061;
                data.GamePort = 8060;
                data.PortConfigVersion = 2;
            }
            if (data.ChoosePort < 1 || data.ChoosePort > 65535) data.ChoosePort = 8061;
            if (data.GamePort < 1 || data.GamePort > 65535) data.GamePort = 8060;
            if (data.ChoosePort == data.GamePort)
            {
                if (data.ChoosePort == 8060) data.ChoosePort = 8061;
                else data.GamePort = 8060;
            }
            if (float.IsNaN(data.GameDuration) || float.IsInfinity(data.GameDuration) || data.GameDuration < 1f) data.GameDuration = 60f;
            if (float.IsNaN(data.QuestionDuration) || float.IsInfinity(data.QuestionDuration) || data.QuestionDuration < 1f) data.QuestionDuration = 10f;
        }

        private static void Validate(ProgramData data)
        {
            if (data == null) throw new ArgumentException("配置不能为空。");
            if (data.ChoosePort < 1 || data.ChoosePort > 65535 || data.GamePort < 1 || data.GamePort > 65535)
                throw new ArgumentException("端口必须是1～65535的整数。");
            if (data.ChoosePort == data.GamePort)
                throw new ArgumentException("Choose端和Game端必须使用不同端口。");
            if (float.IsNaN(data.GameDuration) || float.IsInfinity(data.GameDuration) || data.GameDuration < 1f)
                throw new ArgumentException("游戏全局时间必须至少1秒。");
            if (float.IsNaN(data.QuestionDuration) || float.IsInfinity(data.QuestionDuration) || data.QuestionDuration < 1f)
                throw new ArgumentException("下一题切换时间必须至少1秒。");
        }

        [Button("保存")]
        public void SaveData()
        {
            try
            {
                configPath = AESEncryption.GetFilePath(FileName);
                Normalize(programData);
                AESEncryption.WriteAllText(FileName, FileHandle.SerializeObject(programData, true));
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[ProgramConfig] 保存选择端配置失败：" + exception.Message, this);
            }
        }

        public void ShowSettings()
        {
            if (Instance != this) return;
            RefreshFields();
            showSettings = true;
            settingsAcknowledged = false;
            message = "";
            nextSettingsSendTime = 0f;
            SendSettings();
        }

        public void HideSettings()
        {
            showSettings = false;
        }

        private void OnSettingsMessage(EventParamete parameters)
        {
            if (parameters == null) return;
            SettingsData[] messages = parameters.GetParameter<SettingsData>();
            if (messages == null) return;

            foreach (SettingsData settings in messages)
            {
                if (settings == null || !settings.Acknowledgement || settings.Revision != revision) continue;
                if (settings.ChoosePort != programData.ChoosePort ||
                    settings.GamePort != programData.GamePort ||
                    Mathf.Abs(settings.GameDuration - programData.GameDuration) > 0.001f ||
                    Mathf.Abs(settings.QuestionDuration - programData.QuestionDuration) > 0.001f)
                    continue;

                settingsAcknowledged = true;
                previousGamePort = -1;
                message = IsEnglish ? "Game settings confirmed." : "Game端配置已确认。";
                return;
            }
        }

        private bool IsEnglish
        {
            get
            {
                return LanguageManger.Instance != null &&
                    LanguageManger.Instance.GetLanguageType() == LanguageType.英文;
            }
        }

        private string Localized(string chinese, string english)
        {
            return IsEnglish ? english : chinese;
        }

        private void SendSettings()
        {
            UDPSend sender = UDPSend.Instance;
            if (sender == null) return;

            SettingsData settings = new SettingsData
            {
                Version = 1,
                Revision = revision,
                ChoosePort = programData.ChoosePort,
                GamePort = programData.GamePort,
                GameDuration = programData.GameDuration,
                QuestionDuration = programData.QuestionDuration,
                Acknowledgement = false
            };

            HashSet<int> targetPorts = new HashSet<int>();
            if (programData.GamePort >= 1 && programData.GamePort <= 65535)
                targetPorts.Add(programData.GamePort);
            if (previousGamePort >= 1 && previousGamePort <= 65535)
                targetPorts.Add(previousGamePort);

            foreach (int targetPort in targetPorts)
                sender.TrySendToPort(ClassEnum.SettingsData, settings, targetPort);
        }

        private void OnGUI()
        {
            if (!showSettings) return;

            Matrix4x4 savedMatrix = GUI.matrix;
            Color savedColor = GUI.color;
            Color savedBackgroundColor = GUI.backgroundColor;
            Color savedContentColor = GUI.contentColor;

            try
            {
                float scale = Mathf.Min(Screen.width / 1920f, Screen.height / 1080f);
                if (scale <= 0f) return;

                EnsureSettingsStyles();
                GUI.color = Color.white;
                GUI.backgroundColor = Color.white;
                GUI.contentColor = Color.white;
                GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(scale, scale, 1f));
                windowRect = GUI.Window(GetInstanceID(), windowRect, DrawSettings, "", settingsWindowStyle);
            }
            finally
            {
                GUI.matrix = savedMatrix;
                GUI.color = savedColor;
                GUI.backgroundColor = savedBackgroundColor;
                GUI.contentColor = savedContentColor;
            }
        }

        private void EnsureSettingsStyles()
        {
            if (settingsWindowStyle != null) return;

            settingsWindowBackground = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            settingsWindowBackground.name = "ChooseSettingsWindowBackground";
            settingsWindowBackground.hideFlags = HideFlags.HideAndDontSave;
            settingsWindowBackground.SetPixel(0, 0, new Color(0.055f, 0.065f, 0.085f, 0.98f));
            settingsWindowBackground.Apply(false, true);

            settingsWindowStyle = new GUIStyle(GUI.skin.window)
            {
                padding = new RectOffset(36, 36, 24, 30),
                border = new RectOffset(0, 0, 0, 0)
            };

            GUIStyleState[] windowStates =
            {
                settingsWindowStyle.normal, settingsWindowStyle.hover,
                settingsWindowStyle.active, settingsWindowStyle.focused,
                settingsWindowStyle.onNormal, settingsWindowStyle.onHover,
                settingsWindowStyle.onActive, settingsWindowStyle.onFocused
            };
            foreach (GUIStyleState state in windowStates) state.background = settingsWindowBackground;

            settingsTitleStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 36,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter
            };
            settingsLabelStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 30,
                wordWrap = true,
                alignment = TextAnchor.MiddleLeft
            };
            settingsInputStyle = new GUIStyle(GUI.skin.textField)
            {
                fontSize = 34,
                alignment = TextAnchor.MiddleLeft,
                padding = new RectOffset(18, 18, 8, 8)
            };
            settingsButtonStyle = new GUIStyle(GUI.skin.button)
            {
                fontSize = 32,
                alignment = TextAnchor.MiddleCenter,
                padding = new RectOffset(20, 20, 12, 12)
            };
            settingsStatusStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 28,
                wordWrap = true,
                alignment = TextAnchor.MiddleLeft
            };

            GUIStyle[] textStyles =
            {
                settingsTitleStyle, settingsLabelStyle, settingsInputStyle,
                settingsButtonStyle, settingsStatusStyle
            };
            foreach (GUIStyle style in textStyles) SetSettingsTextColor(style);
        }

        private static void SetSettingsTextColor(GUIStyle style)
        {
            GUIStyleState[] states =
            {
                style.normal, style.hover, style.active, style.focused,
                style.onNormal, style.onHover, style.onActive, style.onFocused
            };
            foreach (GUIStyleState state in states) state.textColor = Color.white;
        }

        private void DrawSettings(int id)
        {
            GUILayout.Label(Localized("系统设置", "System Settings"), settingsTitleStyle, GUILayout.Height(64));
            GUILayout.Space(8);
            DrawField(Localized("Choose端监听端口", "Choose listen port"), ref choosePortText);
            DrawField(Localized("Game端监听端口", "Game listen port"), ref gamePortText);
            DrawField(Localized("游戏全局时间（秒）", "Game duration (seconds)"), ref gameDurationText);
            DrawField(Localized("下一题切换时间（秒）", "Question duration (seconds)"), ref questionDurationText);
            GUILayout.Label(
                string.IsNullOrEmpty(message)
                    ? Localized("修改后点击确定，配置会保存并发送到 Game 端。", "Click Apply to save and send settings to Game.")
                    : message,
                settingsStatusStyle,
                GUILayout.MinHeight(68));

            GUILayout.Space(8);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(Localized("确定", "Apply"), settingsButtonStyle, GUILayout.Height(72)))
                ConfirmFields();
            GUILayout.Space(20);
            if (GUILayout.Button(Localized("关闭", "Close"), settingsButtonStyle, GUILayout.Height(72)))
                HideSettings();
            GUILayout.EndHorizontal();
            GUI.DragWindow(new Rect(0, 0, 1060, 80));
        }

        private void DrawField(string label, ref string value)
        {
            GUILayout.Label(label, settingsLabelStyle, GUILayout.Height(42));
            value = GUILayout.TextField(value ?? "", 12, settingsInputStyle, GUILayout.Height(64));
            GUILayout.Space(10);
        }

        private void RefreshFields()
        {
            choosePortText = programData.ChoosePort.ToString(CultureInfo.InvariantCulture);
            gamePortText = programData.GamePort.ToString(CultureInfo.InvariantCulture);
            gameDurationText = programData.GameDuration.ToString(CultureInfo.InvariantCulture);
            questionDurationText = programData.QuestionDuration.ToString(CultureInfo.InvariantCulture);
        }

        private void ConfirmFields()
        {
            int choosePort;
            int gamePort;
            float gameDuration;
            float questionDuration;

            if (!int.TryParse(choosePortText, NumberStyles.Integer, CultureInfo.InvariantCulture, out choosePort) ||
                !int.TryParse(gamePortText, NumberStyles.Integer, CultureInfo.InvariantCulture, out gamePort) ||
                !float.TryParse(gameDurationText, NumberStyles.Float, CultureInfo.InvariantCulture, out gameDuration) ||
                !float.TryParse(questionDurationText, NumberStyles.Float, CultureInfo.InvariantCulture, out questionDuration))
            {
                message = Localized("端口必须是整数，时长必须是数字，小数点使用英文句号。", "Ports must be integers and durations must be numbers using a dot.");
                return;
            }

            ProgramData candidate = JsonConvert.DeserializeObject<ProgramData>(
                JsonConvert.SerializeObject(programData));
            candidate.ChoosePort = choosePort;
            candidate.GamePort = gamePort;
            candidate.GameDuration = gameDuration;
            candidate.QuestionDuration = questionDuration;

            try
            {
                Validate(candidate);
                int oldGamePort = UDPSend.Instance != null ? UDPSend.Instance.ServerPort : programData.GamePort;

                if (UDPReceive.Instance != null && !UDPReceive.Instance.RestartOnPort(candidate.ChoosePort))
                    throw new IOException(Localized("Choose端监听端口不可用。", "Choose listen port is unavailable."));
                if (UDPSend.Instance != null && !UDPSend.Instance.RestartOnPort(candidate.GamePort))
                    throw new IOException(Localized("Game端目标端口不可用。", "Game target port is unavailable."));

                previousGamePort = oldGamePort == candidate.GamePort ? -1 : oldGamePort;
                programData = candidate;
                revision = Guid.NewGuid().ToString("N");
                settingsAcknowledged = false;
                SaveData();
                RefreshFields();
                message = Localized("已保存，正在等待 Game 端确认。", "Saved. Waiting for Game confirmation.");
                nextSettingsSendTime = 0f;
                SendSettings();
            }
            catch (Exception exception)
            {
                message = Localized("应用失败：", "Apply failed: ") + exception.Message;
                Debug.LogWarning("[ProgramConfig] 选择端配置未能应用：" + exception.Message, this);
            }
        }

        private void OnDestroy()
        {
            if (settingsWindowBackground != null) Destroy(settingsWindowBackground);
        }
    }
}
