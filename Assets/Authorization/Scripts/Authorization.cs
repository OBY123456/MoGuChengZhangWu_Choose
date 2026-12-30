using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using System.Globalization;
using UnityEngine;
using Newtonsoft.Json.Linq;
using UnityEngine.UI;
using ZXing;
using ZXing.QrCode;

namespace Encryption
{
    /// <summary>
    /// 授权与绑定
    /// </summary>
    public class Authorization : MonoBehaviour
    {
        /// <summary>
        /// 授权服务器地址
        /// </summary>
        private const string HttpSeverUrl = @"https://api.itaocow.com.cn/factory";

        /// <summary>
        /// 付款服务器地址
        /// </summary>
        private const string PaySeverUrl = @"https://api.itaocow.com.cn/youku";

        /// <summary>
        /// 获取订单接口，Post请求，需拼接PaySeverUrl
        /// </summary>
        private const string OrderUrl = @"/api/Order/CreateOrder";

        /// <summary>
        /// 轮询订单结果接口，Get请求，需拼接PaySeverUrl
        /// </summary>
        private const string OrderResultUrl = @"/api/Order/PollPayResult";

        /// <summary>
        /// 检查是否付过款，Post请求，需拼接PaySeverUrl
        /// </summary>
        private const string CheckPayUrl = @"/api/Order/CheckPaid";

        // 保留运行时读取入口，配置统一来自打包模板，不再由场景序列化。
        public UnauthorizedQRCodeMode QRCodeDisplayMode { get; private set; }
        public string ProductCode_CN { get; private set; }
        public string ProductCode_EN { get; private set; }

        [Header("是否显示授权日志")]
        public bool ShowAuthorizationLog = true;

        // 跨场景保留本次启动的身份，关闭域重载时也不继承上一次运行的数据。
        private static AuthorizationIdentity currentIdentity;
        public static AuthorizationIdentity CurrentIdentity => Application.isPlaying ? currentIdentity : null;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetIdentity() => currentIdentity = null;

        private LanguageType authorizationLanguage;
        private string authorizationProduct;
        private AuthorizationIdentity identity;
        private string HardwareCode => identity.HardwareCode;
        private string CurrentMachineKey => identity.MachineKey;
        private string CurrentDateKey => identity.DateKey;
        private string CurrentTimeKey => identity.TimeKey;
        private string CurrentGrantSourceKey => identity.GrantSourceKey;
        // 与 V4 记录同一作用域。保留原四项用于续授权，待绑定或已被后台拒绝时禁止离线使用。
        private string OfflineHoldKey => CurrentDateKey + ".Hold";
        // 与当前授权有效性分开。到期、切换二维码模式和解除离线限制都不清除此标记。
        private string GrantHistoryKey => CurrentDateKey + ".EverGranted";
        private bool hasGrantHistory;
        private bool offlineBlocked;
        private DateTime serverTime;
        private readonly System.Diagnostics.Stopwatch serverElapsed = new System.Diagnostics.Stopwatch();
        private (string code, string expiry, string time, GrantSourceType source) pendingGrant;
        private InvokeInfo checkInvoke;
        private bool bindingImagePending;
        private bool waitingForBinding;
        private bool refreshAfterPause;
        private int requestVersion;

        private bool Is显示绑定二维码 = false;
        private bool Is显示授权二维码 = false;

        [Header("授权二维码父物体")]
        private GameObject AuthorizationQRCodeParent;

        [Header("微信小程序码父物体")]
        private GameObject WeChatQRCodeParent;

        [Header("授权二维码")]
        public RawImage AuthorizationQRCode;

        [Header("二维码信息")]
        public Text AuthorizationQRText;

        [Header("微信小程序码")]
        public RawImage WeChatQRCode;

        [Header("小程序码信息")]
        public Text WeChatQRCodeText;

        [Header("网络提示")]
        public Text NetworkTipsText;

        [Header("版本号")]
        public Text VersionText;

        [Header("测试模式")]
        [SerializeField] private string testModeButtonText = "测试模式";
        private Button testModeButton;
        private readonly HashSet<HTTPRequest> pendingRequests = new HashSet<HTTPRequest>();
        private GameObject testModeButtonObject;

        [Header("跳转场景")]
        public string SceneName;

        private string machineCode = "未授权";
        private string currentOrderCode = string.Empty;
        private string currentOrderAmount = string.Empty;
        private string currentPayQrUrl = string.Empty;
        private bool isCreatingOrder = false;
        private HTTPRequest payPollRequest;

        // 付款成功后锁定授权二维码/付款码界面。
        // 主要用于拦截付款成功前已经发出的授权/绑定请求回调，
        // 防止这些旧回调在付款成功后又把授权二维码重新打开。
        private bool paymentSuccessConfirmed = false;

        // 防止授权流程在同一帧/短时间内重复触发场景加载。
        // 同时用于阻止目标场景就是当前场景时再次重载自己。
        private bool isSceneLoading = false;

        private InvokeInfo payPollInvoke = null;
        private InvokeInfo payRetryInvoke = null;
        private InvokeInfo networkRetryInvoke = null;
        private Texture2D payQrTexture;
        private RawImage payQrBackground;
        private int paymentVersion;
        private readonly HashSet<HTTPRequest> paymentRequests = new HashSet<HTTPRequest>();

        private bool HasPaymentInProgress => isCreatingOrder || payRetryInvoke != null || !string.IsNullOrEmpty(currentOrderCode);

        private bool CanDisplayPayment => !isSceneLoading && !paymentSuccessConfirmed && !localTimeInvalid
            && !authorizationGrantExpired && !paymentGrantExpired
            && (QRCodeDisplayMode == UnauthorizedQRCodeMode.付款码 || QRCodeDisplayMode == UnauthorizedQRCodeMode.授权码加付款码);

        //允许误差2小时
        private const int ErrorRange = 60 * 60 * 2;
        private const string GrantTimeFormat = "yyyy-MM-dd HH:mm:ss";
        private static readonly string[] GrantTimeFormats =
        {
            "yyyy-M-d H:m:s.FFFFFFF", "yyyy/M/d H:m:s.FFFFFFF", "yyyy-M-d", "yyyy/M/d"
        };

        private static readonly DateTime PermanentExpiry = new DateTime(2380, 12, 31);

        /// <summary>
        /// 检查状态-流程
        /// </summary>
        public enum CheckState
        {
            检查授权,
            检查绑定用户,
            检查是否设备合法性,
        }

        public enum UnauthorizedQRCodeMode
        {
            授权码,
            付款码,
            授权码加付款码,
        }

        private enum GrantSourceType
        {
            Unknown,
            Authorization,
            Payment,
        }

        private enum LocalAuthCheckContext
        {
            Online,
            Offline,
        }

        private bool authorizationGrantExpired = false;
        private bool paymentGrantExpired = false;
        private bool localTimeInvalid = false;
        private bool isFirstUnauthorizedDualQRCode = false;

        private void Awake()
        {
            ResetIdentity();
            var settings = Resources.Load<OBYFrameRuntimeSettings>("OBYFrameRuntimeSettings");
            if (settings != null)
            {
                QRCodeDisplayMode = settings.qrCodeDisplayMode;
                ProductCode_CN = settings.productCodeCN;
                ProductCode_EN = settings.productCodeEN;
            }
            authorizationLanguage = LanguageManger.Instance.GetLanguageType();
            authorizationProduct = authorizationLanguage == LanguageType.英文 ? ProductCode_EN : ProductCode_CN;

            AuthorizationQRCodeParent = AuthorizationQRCode.transform.parent.gameObject;
            WeChatQRCodeParent = WeChatQRCode.transform.parent.gameObject;
            payQrBackground = WeChatQRCodeParent.GetComponent<RawImage>();

            VersionText.text = "Version:" + Application.version;
            if (AuthorizationQRCodeParent != null) AuthorizationQRCodeParent.SetActive(false);
            if (WeChatQRCodeParent != null) WeChatQRCodeParent.SetActive(false);
            if (WeChatQRCodeText != null) WeChatQRCodeText.gameObject.SetActive(true);
        }

        private IEnumerator InitializeIdentity()
        {
            DeviceIdStore store;
            try
            {
                store = DeviceIdStore.ForCurrentPlatform();
            }
            catch (Exception e) when (DeviceIdStore.IsFileError(e))
            {
                SetText2("无法保存设备码，请检查存储权限和剩余空间后重启软件。");
                yield break;
            }

            string id = store.Read();
            if (id == null)
            {
#if UNITY_ANDROID && !UNITY_EDITOR
                // 首装或重装时，未获读取权限不能判定公共副本不存在。由 Unity 启动时的系统弹窗申请权限。
                if (!UnityEngine.Android.Permission.HasUserAuthorizedPermission(UnityEngine.Android.Permission.ExternalStorageRead))
                {
                    SetText2("请允许读取存储后重启软件，以恢复设备码。");
                    yield break;
                }
#endif
                SetText2("正在获取设备码...");
                for (int attempt = 0; attempt < 3 && id == null; attempt++)
                {
                    if (attempt > 0) yield return new WaitForSecondsRealtime(attempt);
                    if (isSceneLoading) yield break;
                    var request = new HTTPRequest(HttpSeverUrl + "/Factory/GetUniqueId", HTTPMethods.Get, (req, resp) =>
                    {
                        if (!isSceneLoading && IsHttpSuccess(req, resp))
                            id = DeviceIdStore.ParseResponse(resp.DataAsText);
                    });
                    request.SetHeader("Cache-Control", "no-cache, no-store");
                    TrackRequest(request);
                    while (!isSceneLoading && request.State == HTTPRequestStates.Processing) yield return null;
                    if (isSceneLoading || request.State == HTTPRequestStates.Aborted) yield break;
                }
                if (id == null)
                {
                    SetText2("无法获取设备码，请检查网络后重启软件。");
                    CreateTestModeButton();
                    yield break;
                }

                // 每次调用接口都会产生新号。写入失败只重试保存已经拿到的号码。
                bool saved = false;
                for (int attempt = 0; attempt < 3 && !saved; attempt++)
                {
                    if (attempt > 0) yield return new WaitForSecondsRealtime(0.5f);
                    if (isSceneLoading) yield break;
                    saved = store.Save(id);
                }
                if (!saved)
                {
                    SetText2("无法保存设备码，请检查存储权限和剩余空间后重启软件。");
                    yield break;
                }
                Text2Hide();
            }
            if (!AuthorizationIdentity.TryCreate(id, authorizationProduct, authorizationLanguage, out identity))
            {
                SetText2("产品编号不能为空");
                yield break;
            }
            currentIdentity = identity;
        }

        private IEnumerator Start()
        {
            if (string.IsNullOrWhiteSpace(authorizationProduct) || string.IsNullOrWhiteSpace(Application.productName))
            {
                SetText2("产品编号不能为空");
                yield break;
            }

            yield return InitializeIdentity();
            if (isSceneLoading || identity == null) yield break;
            try
            {
                // 旧版记录可能随后因二维码模式冲突或数据损坏而被清理。
                RestoreGrantHistory();
                ValidateLocalGrantSourceAgainstQRCodeDisplayMode();
                RefreshDebugMachineCodeFromLocal();
            }
            catch (Exception e) when (IsStorageError(e))
            {
                ShowStorageFailure();
                yield break;
            }

            bool hasGrantSource = HasLocalKey(CurrentGrantSourceKey);

            AuthorizationLog(
                "授权Key检查：Language=" + identity.Language +
                "，GrantSourceKey=" + CurrentGrantSourceKey +
                "，GrantSource=" + hasGrantSource +
                "，GrantSourceValue=" + (hasGrantSource ? GetLocalGrantSource().ToString() : "None") +
                "，DateKey=" + CurrentDateKey + "=" + HasLocalKey(CurrentDateKey) +
                "，TimeKey=" + CurrentTimeKey + "=" + HasLocalKey(CurrentTimeKey) +
                "，MachineKey=" + CurrentMachineKey + "=" + HasLocalKey(CurrentMachineKey));

            PrintLocalGrantDate();

            // 重要：
            // 启动时不再先用注册表判断是否进入游戏。
            // 只要网络请求能够正常完成，就必须以后台最新状态为准。
            // 只有连接失败或超时且未收到 HTTP 响应时，
            // 才允许使用当前语言的新版本地缓存进行离线验证。
            authorizationGrantExpired = false;
            paymentGrantExpired = false;
            localTimeInvalid = false;

            AuthorizationLog(
                "启动授权流程：Language=" + identity.Language +
                "，ProductCode=" + identity.ProductCode);

            CheckPaidOnStartup();
        }

        private void CreateTestModeButton()
        {
            if (!CanUseTestMode() || testModeButton != null) return;

            Canvas canvas = (AuthorizationQRCode != null
                ? AuthorizationQRCode.GetComponentInParent<Canvas>(true)
                : GetComponentInParent<Canvas>(true))?.rootCanvas;
            if (canvas == null)
            {
                AuthorizationLogWarning("未找到授权界面的根 Canvas，无法创建测试模式按钮。");
                return;
            }

            testModeButtonObject = new GameObject("TestModeButton", typeof(RectTransform), typeof(Image), typeof(Button));
            testModeButtonObject.layer = canvas.gameObject.layer;
            testModeButtonObject.transform.SetParent(canvas.transform, false);
            testModeButtonObject.transform.SetAsLastSibling();
            RectTransform rect = (RectTransform)testModeButtonObject.transform;
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0f);
            rect.anchoredPosition = new Vector2(0f, 24f);
            rect.sizeDelta = new Vector2(240f, 58f);

            Image image = testModeButtonObject.GetComponent<Image>();
            image.color = new Color(0.08f, 0.42f, 0.78f, 0.95f);
            image.raycastTarget = true;
            testModeButton = testModeButtonObject.GetComponent<Button>();
            testModeButton.targetGraphic = image;
            testModeButton.onClick.AddListener(StartTestMode);

            GameObject labelObject = new GameObject("Label", typeof(RectTransform), typeof(Text));
            labelObject.layer = testModeButtonObject.layer;
            labelObject.transform.SetParent(testModeButtonObject.transform, false);
            RectTransform labelRect = (RectTransform)labelObject.transform;
            labelRect.anchorMin = Vector2.zero;
            labelRect.anchorMax = Vector2.one;
            labelRect.offsetMin = Vector2.zero;
            labelRect.offsetMax = Vector2.zero;
            Text label = labelObject.GetComponent<Text>();
            label.font = AuthorizationQRText != null ? AuthorizationQRText.font : null;
            if (label.font == null) label.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            label.text = LanguageManger.Instance.GetValue(testModeButtonText);
            label.alignment = TextAnchor.MiddleCenter;
            label.color = Color.white;
            label.fontSize = 24;
            label.raycastTarget = false;
        }

        private void StartTestMode()
        {
            // 防止已排队的点击在授权回调之后启动试用。
            if (testModeButton == null || !testModeButton.isActiveAndEnabled ||
                !testModeButton.interactable || !CanUseTestMode()) return;
            if (string.IsNullOrWhiteSpace(SceneName) || !Application.CanStreamedLevelBeLoaded(SceneName))
            {
                SetText2("测试场景未加入打包场景列表");
                AuthorizationLogWarning("测试模式未启动，目标场景不可加载。");
                return;
            }

            testModeButton.interactable = false;
            HideAuthorizationAndPaymentQRCodes();
            TestModeRuntime.StartTrial();
            LoadTargetScene();
        }

        private bool Check设备合法授权(LocalAuthCheckContext context = LocalAuthCheckContext.Online)
        {
            try
            {
                GrantSourceType source = GetLocalGrantSource();
                if ((source == GrantSourceType.Unknown && (context == LocalAuthCheckContext.Online || HasLocalKey(CurrentGrantSourceKey))) ||
                    !IsGrantSourceAllowedByQRCodeDisplayMode(source) ||
                    !TryReadGrantField(CurrentMachineKey, out string code) || !IsValidMachineCode(code) ||
                    !TryReadGrantField(CurrentDateKey, out string date) || !TryRecordedTime(date, out DateTime expiry) ||
                    !TryReadGrantField(CurrentTimeKey, out string time) || !TryRecordedTime(time, out DateTime last))
                {
                    SetText2("本地授权数据异常，请重新联网验证。");
                    return false;
                }

                DateTime now = GetBeiJingTime();
                // 付款查询成功后设备查询也可能超时。此时仍有可信的时间，不能退回到快慢不一的系统钟。
                bool hasServerTime = serverElapsed.IsRunning;
                DateTime reference = hasServerTime ? CurrentServerTime : last;
                if (IsClockInvalid(now, reference, hasServerTime) ||
                    (context == LocalAuthCheckContext.Offline && IsClockInvalid(now, last, false)))
                {
                    ShowLocalTimeInvalid(context);
                    return false;
                }

                DateTime latest = hasServerTime ? reference : now;
                if (last > latest) latest = last;
                if (IsExpired(expiry, latest))
                {
                    if (context == LocalAuthCheckContext.Offline && !BlockOfflineGrant()) return false;
                    ClearClockWarning();
                    ShowGrantExpired(source);
                    return false;
                }
                // Android 可从备份恢复单个字段。解除限制前核对整份回读结果，防止混用不同批次的数据。
                if (context == LocalAuthCheckContext.Online &&
                    (code != pendingGrant.code || date != pendingGrant.expiry || time != pendingGrant.time ||
                     source != pendingGrant.source))
                {
                    SetText2("本地授权数据异常，请重新联网验证。");
                    return false;
                }
                if (context == LocalAuthCheckContext.Offline && (offlineBlocked || HasLocalKey(OfflineHoldKey)))
                {
                    if (localTimeInvalid) ShowLocalTimeInvalid(context);
                    else ShowNetworkError("请连接网络...");
                    return false;
                }

                ClearClockWarning();
                if (latest.Ticks / TimeSpan.TicksPerSecond > last.Ticks / TimeSpan.TicksPerSecond)
                    AESEncryption.PlayerSet(CurrentTimeKey, FormatTime(latest), HardwareCode);
                if (context == LocalAuthCheckContext.Online && HasLocalKey(OfflineHoldKey))
                {
                    DeleteLocalKey(OfflineHoldKey);
                    SaveLocalData();
                    offlineBlocked = false;
                }
                machineCode = code;
                DebugManager.Instance.AddData("设备编码", machineCode);
                return true;
            }
            catch (Exception e) when (IsStorageError(e))
            {
                ShowStorageFailure();
                return false;
            }
        }

        private bool TryReadGrantField(string key, out string value)
        {
            value = string.Empty;
            string verified = string.Empty;
            if (!HasLocalKey(key)) return false;
            AESEncryption.PlayerGet(key, HardwareCode, ref value, ref verified);
            return !string.IsNullOrWhiteSpace(value) && string.Equals(value, verified, StringComparison.Ordinal);
        }

        // 未带时区的接口时间为北京时间。保留 ISO 的偏移量，避免 JSON 按播放器所在时区转换。
        private static JObject ReadGrantResponse(string json)
        {
            return Newtonsoft.Json.JsonConvert.DeserializeObject<JObject>(json,
                new Newtonsoft.Json.JsonSerializerSettings { DateParseHandling = Newtonsoft.Json.DateParseHandling.None });
        }

        private static string FormatTime(DateTime value) => value.ToString(GrantTimeFormat, CultureInfo.InvariantCulture);

        private static bool TryGrantTime(string value, out DateTime time)
        {
            time = default;
            if (string.IsNullOrWhiteSpace(value)) return false;
            value = value.Trim().Replace('T', ' ');
            if (DateTime.TryParseExact(value, GrantTimeFormats, CultureInfo.InvariantCulture,
                DateTimeStyles.None, out time)) return true;

            if (value.EndsWith("Z", StringComparison.Ordinal)) value = value.Substring(0, value.Length - 1) + "+00:00";
            if (!DateTimeOffset.TryParseExact(value, "yyyy-M-d H:m:s.FFFFFFFzzz", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out DateTimeOffset instant) || instant.UtcDateTime > DateTime.MaxValue.AddHours(-8))
                return false;
            time = instant.UtcDateTime.AddHours(8);
            return true;
        }

        private static bool TryRecordedTime(string value, out DateTime time)
        {
            // 兼容旧版 DateTime.ToString() 写入的区域化时间，接口数据仍严格按协议解析。
            return TryGrantTime(value, out time) ||
                DateTime.TryParseExact(value, "G", CultureInfo.CurrentCulture, DateTimeStyles.AllowWhiteSpaces, out time) ||
                DateTime.TryParseExact(value, "G", CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out time);
        }

        private static bool IsClockInvalid(DateTime local, DateTime reference, bool online)
        {
            // 接口和记录按秒比较，避免毫秒差让恰好两小时的回拨通过。
            long seconds = reference.Ticks / TimeSpan.TicksPerSecond - local.Ticks / TimeSpan.TicksPerSecond;
            return seconds >= ErrorRange || (online && seconds <= -ErrorRange);
        }

        private DateTime CurrentServerTime
        {
            get
            {
                TimeSpan elapsed = serverElapsed.Elapsed;
                return DateTime.MaxValue - serverTime < elapsed ? DateTime.MaxValue : serverTime.Add(elapsed);
            }
        }

        // 同一次启动的付款、设备、绑定请求共享校时结果。缺少时间的响应不能覆盖已有基准。
        private bool TryGetOnlineTime(string nowDate, out DateTime reference)
        {
            DateTime local = GetBeiJingTime();
            reference = local;
            if (!string.IsNullOrWhiteSpace(nowDate))
            {
                if (!TryGrantTime(nowDate, out DateTime parsed))
                {
                    RetryInvalidResponse();
                    return false;
                }
                // 绑定接口可能返回较早的整秒时间，不能因此反复抹掉已等待的时长。
                if (!waitingForBinding || !serverElapsed.IsRunning || parsed > CurrentServerTime ||
                    IsClockInvalid(local, parsed, true))
                {
                    serverTime = parsed;
                    serverElapsed.Restart();
                }
            }

            if (serverElapsed.IsRunning) reference = CurrentServerTime;
            else
            {
                try
                {
                    if (TryReadGrantField(CurrentTimeKey, out string stored) &&
                        TryRecordedTime(stored, out DateTime last) && last > local)
                        reference = last;
                }
                catch (Exception e) when (IsStorageError(e))
                {
                    ShowStorageFailure();
                    return false;
                }
            }

            if (IsClockInvalid(local, reference, serverElapsed.IsRunning))
            {
                if (HasLocalGrantData() && !BlockOfflineGrant()) return false;
                ShowLocalTimeInvalid(LocalAuthCheckContext.Online);
                ScheduleStartupNetworkRetry();
                return false;
            }
            ClearClockWarning();
            return true;
        }

        private static string ResponseTime(JObject data, string serverDate)
        {
            string value = GetStringValue(data, "NowDate");
            return string.IsNullOrWhiteSpace(value) ? serverDate : value;
        }

        private static bool IsExpired(DateTime expiry, DateTime now) =>
            expiry != PermanentExpiry && expiry <= now;

        private void ClearClockWarning()
        {
            if (!localTimeInvalid) return;
            localTimeInvalid = false;
            Text2Hide();
        }

        private void ShowGrantExpired(GrantSourceType source)
        {
            if (source == GrantSourceType.Payment)
            {
                ShowPaymentGrantExpired();
                return;
            }
            authorizationGrantExpired = true;
            paymentGrantExpired = false;
            StopPaymentFlow(true);
            Is显示授权二维码 = false;
            SetText2("设备到期，请重新授权");
        }

        private void SetText1(string msg)
        {
            // 付款已经确认成功后，任何之前遗留的授权/绑定回调都不允许再打开授权二维码。
            if (isSceneLoading || paymentSuccessConfirmed)
            {
                HideAuthorizationAndPaymentQRCodes();
                return;
            }

            if (localTimeInvalid)
            {
                if (AuthorizationQRCodeParent != null) AuthorizationQRCodeParent.SetActive(false);
                if (WeChatQRCodeParent != null) WeChatQRCodeParent.SetActive(false);
                return;
            }

            if (AuthorizationQRCodeParent != null) AuthorizationQRCodeParent.SetActive(true);
            AuthorizationQRCode.gameObject.SetActive(true);
            Text2Hide();

            AuthorizationQRText.text = LanguageManger.Instance.GetValue(msg);
        }

        private void ShowNetworkError(string msg)
        {
            // 授权检查和付款并行。短暂断网时保留付款区的加载、重试或可扫码状态。
            if (CanDisplayPayment && HasPaymentInProgress)
            {
                Text2Hide();
                RefreshPaymentView();
                return;
            }
            SetText2(msg);
        }

        private void SetText2(string msg)
        {
            if (AuthorizationQRCodeParent != null) AuthorizationQRCodeParent.SetActive(false);
            if (WeChatQRCodeParent != null) WeChatQRCodeParent.SetActive(false);

            if (localTimeInvalid)
            {
                if (NetworkTipsText != null) NetworkTipsText.gameObject.SetActive(true);
                return;
            }

            if (NetworkTipsText != null)
            {
                NetworkTipsText.gameObject.SetActive(true);
                NetworkTipsText.text = LanguageManger.Instance.GetValue(msg);
            }
        }

        private void Text2Hide()
        {
            if (localTimeInvalid)
            {
                if (AuthorizationQRCodeParent != null) AuthorizationQRCodeParent.SetActive(false);
                if (WeChatQRCodeParent != null) WeChatQRCodeParent.SetActive(false);
                if (NetworkTipsText != null) NetworkTipsText.gameObject.SetActive(true);
                return;
            }

            if (NetworkTipsText != null && NetworkTipsText.gameObject.activeInHierarchy)
                NetworkTipsText.gameObject.SetActive(false);
        }

        private void Text1Hide()
        {
            if (AuthorizationQRCode.gameObject.activeInHierarchy)
                AuthorizationQRCode.gameObject.SetActive(false);
        }

        private void Check(CheckState checkState)
        {
            if (isSceneLoading || paymentSuccessConfirmed) return;
            CancelScheduledCheck();
            if (checkState == CheckState.检查是否设备合法性)
            {
                if (Check设备合法授权())
                {
                    if (pendingGrant.source == GrantSourceType.Payment) CompletePaymentSuccessUI();
                    LoadTargetScene();
                }
                else ScheduleStartupNetworkRetry();
                return;
            }

            checkInvoke = InvokeUtil.Instance.Run(() =>
            {
                checkInvoke = null;
                if (isSceneLoading || paymentSuccessConfirmed) return;
                if (checkState == CheckState.检查绑定用户) RequestBinding(machineCode, On检查绑定用户);
                else RequestMachineAuthorization(On检查设备授权);
            }, 1f);
        }

        private void CancelScheduledCheck()
        {
            if (checkInvoke == null) return;
            MonoSingle<InvokeUtil>.ExistingInstance?.Remove(checkInvoke);
            checkInvoke.Act = null;
            checkInvoke = null;
        }

        private void LoadTargetScene()
        {
            if (isSceneLoading)
            {
                AuthorizationLog("场景正在加载中，忽略重复的场景加载请求。Target=" + SceneName);
                return;
            }

            if (string.IsNullOrWhiteSpace(SceneName))
            {
                AuthorizationLogError("SceneName为空，无法进入目标场景。");
                return;
            }

            string currentSceneName =
                UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;

            if (string.Equals(
                currentSceneName,
                SceneName,
                StringComparison.Ordinal))
            {
                AuthorizationLog(
                    "当前已经处于目标场景，取消重复加载。Current=" +
                    currentSceneName +
                    "，Target=" +
                    SceneName);
                return;
            }

            // 从这里开始，后续所有回调都不能再次触发场景加载。
            isSceneLoading = true;
            CancelScheduledCheck();
            CancelPendingRequests();

            if (networkRetryInvoke != null)
            {
                MonoSingle<InvokeUtil>.ExistingInstance?.Remove(networkRetryInvoke);
                networkRetryInvoke = null;
            }

            // 停止付款轮询和付款重试，避免场景切换期间旧回调继续执行。
            StopPaymentFlow(true);

            AuthorizationLog(
                "授权验证通过，准备进入目标场景。Current=" +
                currentSceneName +
                "，Target=" +
                SceneName);

            UnityEngine.SceneManagement.SceneManager.LoadScene(SceneName);
        }

        private void On检查设备授权(string js, bool suc, string serverDate)
        {
            // 付款成功后，忽略付款成功前已经发出的授权请求回调。
            if (isSceneLoading || paymentSuccessConfirmed)
            {
                HideAuthorizationAndPaymentQRCodes();
                return;
            }

            if (suc)
            {
                try
                {
                    JObject pairs = ReadGrantResponse(js);

                    if (pairs?["Tag"]?.Type != JTokenType.Integer)
                    {
                        AuthorizationLogError("CheckMachineAuth返回中没有有效Tag。");
                        RetryInvalidResponse();
                        return;
                    }

                    int tag = (int)pairs.GetValue("Tag");
                    JToken data = pairs.GetValue("Data");

                    if (tag == 0)
                    {
                        string authorizationUrl = data?.Type == JTokenType.String ? data.ToString() : string.Empty;
                        if (HasLocalGrantData() && !BlockOfflineGrant()) return;
                        if (!TryGetOnlineTime(ResponseTime(pairs, serverDate), out DateTime responseTime)) return;
                        LogLocalKeySnapshot("收到Tag=0时");
                        AuthorizationLog("Tag=0保留历史记录，暂停离线授权。");

                        if (string.IsNullOrWhiteSpace(authorizationUrl) && QRCodeDisplayMode != UnauthorizedQRCodeMode.付款码)
                        {
                            RetryInvalidResponse();
                            return;
                        }
                        CreateTestModeButton();
                        HandleUnauthorizedQRCodeDisplay(authorizationUrl, responseTime);
                        if (!paymentGrantExpired) Check(CheckState.检查授权);
                        return;
                    }

                    if (tag != 1)
                    {
                        AuthorizationLogWarning("CheckMachineAuth返回未知Tag=" + tag + "");
                        RetryInvalidResponse();
                        return;
                    }

                    JObject authData = data as JObject;

                    if (authData == null)
                    {
                        AuthorizationLogError("CheckMachineAuth返回Tag=1，但Data不是对象");
                        RetryInvalidResponse();
                        return;
                    }

                    string authorizedMachineCode = GetStringValue(authData, "MachineCode");
                    string expiresDate = GetStringValue(authData, "ExpiresDate");
                    string nowDate = ResponseTime(authData, serverDate);

                    if (!IsValidMachineCode(authorizedMachineCode) || !TryGrantTime(expiresDate, out _) ||
                        !MatchesHardware(authData))
                    {
                        AuthorizationLogError("后台授权数据缺少MachineCode或ExpiresDate");
                        ShowNetworkError("服务器数据获取失败...");
                        ScheduleStartupNetworkRetry();
                        return;
                    }

                    // 已签发的授权即使到期、待绑定或需校时，也不能再试用。
                    RememberGrantHistory();
                    if (!TryGetOnlineTime(nowDate, out DateTime reference)) return;
                    if (!IsGrantSourceAllowedByQRCodeDisplayMode(GrantSourceType.Authorization))
                    {
                        AuthorizationLog("后台返回有效授权码授权，但当前QRCodeDisplayMode=" + QRCodeDisplayMode + "不包含授权码，以QRCodeDisplayMode为准，不使用该授权数据。");
                        DeleteAllLocalGrantData("后台授权来源与QRCodeDisplayMode冲突");
                        HandleUnauthorizedQRCodeDisplay(string.Empty, reference);
                        return;
                    }

                    // 付款也会让 CheckMachineAuth 返回 Tag=1。双码并行时先复查付款，保留正在轮询的订单。
                    if (QRCodeDisplayMode == UnauthorizedQRCodeMode.授权码加付款码 &&
                        HasPaymentInProgress)
                    {
                        RequestPaymentStatus(checkedAt => AcceptMachineAuthorization(authorizedMachineCode, expiresDate, checkedAt));
                        return;
                    }

                    AcceptMachineAuthorization(authorizedMachineCode, expiresDate, reference);
                }
                catch (Exception e)
                {
                    Is显示授权二维码 = false;
                    AuthorizationLogError("CheckMachineAuth解析错误：" + e.GetType().Name);
                    RetryInvalidResponse();
                }
            }
            else
            {
                Is显示授权二维码 = false;
                ScheduleStartupNetworkRetry();
            }
        }

        private void AcceptMachineAuthorization(string code, string expiresDate, DateTime reference)
        {
            if (paymentSuccessConfirmed || isSceneLoading) return;
            StopPaymentFlow(true);
            if (!SaveGrantData(code, expiresDate, reference, GrantSourceType.Authorization)) return;
            HideAuthorizationAndPaymentQRCodes();
            waitingForBinding = true;
            Check(CheckState.检查绑定用户);
        }

        /// <summary>
        /// 检查设备是否授权(app使用)
        /// </summary>
        /// <param name="cb">回调接收授权结果与请求状态。</param>
        /// <returns></returns>
        public void Check检查设备授权(Action<string, bool> cb) =>
            RequestMachineAuthorization((json, ok, _) => cb?.Invoke(json, ok));

        private void RequestMachineAuthorization(Action<string, bool, string> cb)
        {
            if (identity == null)
            {
                cb?.Invoke(string.Empty, false, null);
                return;
            }
            int version = requestVersion;
            string url =
                HttpSeverUrl +
                "/Factory/CheckMachineAuth?hardwareCode=" +
                Uri.EscapeDataString(HardwareCode);

            HTTPRequest request = new HTTPRequest(
                url,
                methodType: HTTPMethods.Get,
                (req, resp) =>
                {
                    if (version != requestVersion || isSceneLoading || paymentSuccessConfirmed) return;
                    if (resp?.StatusCode == 401 || resp?.StatusCode == 403) offlineBlocked = true;
                    switch (req.State)
                    {
                        case HTTPRequestStates.Finished:
                            if (localTimeInvalid) ShowLocalTimeInvalid(LocalAuthCheckContext.Online);

                            // Finished 说明请求已经到达服务器并收到响应。
                            // 这时不允许回退读取本地授权作为最终结果。
                            if (resp == null)
                            {
                                AuthorizationLogError(
                                    "CheckMachineAuth已Finished，但Response为空。");
                                ShowNetworkError("服务器数据获取失败...");
                                ScheduleStartupNetworkRetry();
                                return;
                            }

                            AuthorizationLog("Check检查设备授权，HTTP=" + resp.StatusCode);

                            if (resp.StatusCode < 200 || resp.StatusCode >= 300)
                            {
                                AuthorizationLogError(
                                    "CheckMachineAuth服务器返回异常HTTP=" +
                                    resp.StatusCode);
                                ShowNetworkError("服务器数据获取失败...");
                                ScheduleStartupNetworkRetry();
                                return;
                            }

                            if (string.IsNullOrWhiteSpace(resp.DataAsText))
                            {
                                AuthorizationLogError(
                                    "CheckMachineAuth服务器响应为空。");
                                ShowNetworkError("服务器数据获取失败...");
                                ScheduleStartupNetworkRetry();
                                return;
                            }

                            // 后台数据有效，以后台最新状态为准。
                            Text2Hide();
                            cb?.Invoke(resp.DataAsText, true, resp.ServerDate);
                            break;

                        case HTTPRequestStates.Error:
                        case HTTPRequestStates.ConnectionTimedOut:
                        case HTTPRequestStates.TimedOut:
                            AuthorizationLog(
                                "CheckMachineAuth网络失败，State=" +
                                req.State +
                                "，此时才允许读取本地注册表授权数据。");

                            HandleOfflineGrantFallback(
                                "CheckMachineAuth",
                                req.State);
                            break;

                        case HTTPRequestStates.InvalidResponse:
                            ShowNetworkError("服务器数据获取失败...");
                            ScheduleStartupNetworkRetry();
                            break;
                        case HTTPRequestStates.Aborted:
                            AuthorizationLog(
                                "CheckMachineAuth请求被取消，不读取本地授权。");
                            break;

                        default:
                            AuthorizationLogWarning(
                                "CheckMachineAuth未处理状态：" + req.State);
                            break;
                    }
                });

            request.SetHeader("accept", "*/*");
            SendRequest(request);
        }

        /// <summary>
        /// 检查设备是否绑定用户(app使用)
        /// </summary>
        /// <param name="machineCode">用户绑定获取的唯一编号</param>
        /// <param name="cb">回调函数 js，err </param>
        /// 返回结果对象的Tag==1，已经绑定 返回结果对象的Tag==0，未绑定，Data返回设备二维码图片连接
        /// <returns></returns>
        public void Check检查绑定用户(string machineCode, Action<string, bool> cb) =>
            RequestBinding(machineCode, (json, ok, _) => cb?.Invoke(json, ok));

        private void RequestBinding(string machineCode, Action<string, bool, string> cb)
        {
            if (identity == null)
            {
                cb?.Invoke(string.Empty, false, null);
                return;
            }
            int version = requestVersion;
            string url = HttpSeverUrl + "/Factory/CheckIsBind" + "?machineCode=" + Uri.EscapeDataString(machineCode ?? string.Empty);
            HTTPRequest request = new HTTPRequest(url, methodType: HTTPMethods.Get, (req, resp) =>
            {
                if (version != requestVersion || isSceneLoading || paymentSuccessConfirmed || req.State == HTTPRequestStates.Aborted) return;
                if (!IsHttpSuccess(req, resp) || string.IsNullOrWhiteSpace(resp.DataAsText))
                {
                    if (waitingForBinding && !CheckBindingDeadline(null)) return;
                    ShowNetworkError("请连接网络...");
                    Check(CheckState.检查绑定用户);
                    return;
                }
                cb?.Invoke(resp.DataAsText, true, resp.ServerDate);
            });
            request.SetHeader("accept", "*/*");
            SendRequest(request);
        }

        // 绑定可能持续多次轮询。服务端有新时间时重新校准，断网等待也计入有效期。
        private bool CheckBindingDeadline(string serverDate)
        {
            if (!TryGetOnlineTime(serverDate, out DateTime reference)) return false;
            if (TryGrantTime(pendingGrant.expiry, out DateTime expiry) && !IsExpired(expiry, reference)) return true;
            ShowGrantExpired(GrantSourceType.Authorization);
            ScheduleStartupNetworkRetry();
            return false;
        }

        private void EndBinding()
        {
            if (!waitingForBinding) return;
            waitingForBinding = false;
            CancelPendingRequests();
            bindingImagePending = false;
            Is显示绑定二维码 = false;
            if (AuthorizationQRCodeParent != null) AuthorizationQRCodeParent.SetActive(false);
        }

        // 休眠期间单调时钟可能暂停。恢复时重新查询，避免沿用暂停前的响应。已有订单继续原轮询。
        private void OnApplicationPause(bool paused)
        {
            if (isSceneLoading || identity == null) return;
            if (paused)
            {
                serverElapsed.Reset();
                if (!waitingForBinding && pendingRequests.Count == 0 && checkInvoke == null && !HasPaymentInProgress) return;
                if (payPollRequest != null)
                {
                    payPollRequest.Abort();
                    paymentRequests.Remove(payPollRequest);
                    payPollRequest = null;
                }
                CancelScheduledCheck();
                if (waitingForBinding) EndBinding();
                else CancelPendingRequests();
                refreshAfterPause = true;
            }
            else if (!paused && refreshAfterPause)
            {
                refreshAfterPause = false;
                if (HasPaymentInProgress && networkRetryInvoke == null)
                {
                    if (QRCodeDisplayMode == UnauthorizedQRCodeMode.授权码加付款码) Check(CheckState.检查授权);
                    PollPayResult();
                }
                else CheckPaidOnStartup();
            }
        }

        private void On检查绑定用户(string js, bool suc, string serverDate)
        {
            if (isSceneLoading || paymentSuccessConfirmed) return;
            try
            {
                JObject result = suc ? ReadGrantResponse(js) : null;
                JToken tag = result?["Tag"];
                if (result != null)
                {
                    string nowDate = ResponseTime(result, serverDate);
                    if (result["Data"] is JObject data) nowDate = ResponseTime(data, nowDate);
                    if (!CheckBindingDeadline(nowDate)) return;
                }
                if (tag?.Type == JTokenType.Integer && tag.ToString() == "1")
                {
                    Check(CheckState.检查是否设备合法性);
                    return;
                }
                if (tag?.Type == JTokenType.Integer && tag.ToString() == "0" &&
                    Uri.TryCreate(GetStringValue(result, "Data"), UriKind.Absolute, out Uri url) &&
                    (url.Scheme == Uri.UriSchemeHttp || url.Scheme == Uri.UriSchemeHttps))
                {
                    if (Is显示绑定二维码) SetText1("绑定用户");
                    else if (!bindingImagePending) DownPicTexture(url.AbsoluteUri, OnDownPicTexture);
                }
                else ShowNetworkError("服务器数据获取失败...");
            }
            catch (Newtonsoft.Json.JsonException)
            {
                ShowNetworkError("服务器数据获取失败...");
            }
            Check(CheckState.检查绑定用户);
        }

        private void DownPicTexture(string url, Action<Texture2D, bool> action)
        {
            // 下载失败由下一次绑定查询重试，避免请求启动失败时同步递归。
            bindingImagePending = true;
            int version = requestVersion;
            HTTPRequest request = new HTTPRequest(url, methodType: HTTPMethods.Get, (req, resp) =>
            {
                if (version != requestVersion) return;
                bindingImagePending = false;
                if (isSceneLoading || paymentSuccessConfirmed || req.State == HTTPRequestStates.Aborted) return;
                Texture2D texture = IsHttpSuccess(req, resp) ? resp.DataAsTexture2D : null;
                action?.Invoke(texture, texture != null);
                if (texture == null) ShowNetworkError("请连接网络...");
            }, downloadTexture: true);
            request.SetHeader("accept", "*/*");
            SendRequest(request);
        }

        private void OnDownPicTexture(Texture2D texture2D, bool suc)
        {
            Is显示绑定二维码 = suc;
            if (suc)
            {
                AuthorizationQRCode.texture = texture2D;
                SetText1("用户绑定设备");
            }
        }

        private void CreatCode(string url, string tips = "设备授权")
        {
            var rect = AuthorizationQRCode.rectTransform.rect;
            QrCodeEncodingOptions options = new QrCodeEncodingOptions();
            options.CharacterSet = "UTF-8";
            options.DisableECI = true;
            options.ErrorCorrection = ZXing.QrCode.Internal.ErrorCorrectionLevel.H;
            options.Width = (int)rect.width;
            options.Height = (int)rect.height;
            options.Margin = 1;
            BarcodeWriter writer = new BarcodeWriter();
            writer.Format = BarcodeFormat.QR_CODE;
            writer.Options = options;

            var Lastresult = url;
            var colors = writer.Write(Lastresult);

            var texture = new Texture2D((int)rect.width, (int)rect.height, TextureFormat.RGB24, false, false);
            texture.SetPixels32(colors);
            texture.Apply();
            AuthorizationQRCode.texture = texture;

            SetText1(tips);
        }

        private void HandleUnauthorizedQRCodeDisplay(string authorizationUrl, DateTime reference)
        {
            if (localTimeInvalid)
            {
                if (AuthorizationQRCodeParent != null) AuthorizationQRCodeParent.SetActive(false);
                if (WeChatQRCodeParent != null) WeChatQRCodeParent.SetActive(false);
                return;
            }

            if (paymentGrantExpired)
            {
                ShowPaymentGrantExpired();
                return;
            }

            bool hasGrantSource = HasLocalKey(CurrentGrantSourceKey);
            GrantSourceType source = hasGrantSource ? GetLocalGrantSource() : GrantSourceType.Unknown;
            isFirstUnauthorizedDualQRCode = !HasLocalGrantFields() && QRCodeDisplayMode == UnauthorizedQRCodeMode.授权码加付款码;

            bool localExpired = IsLocalGrantExpired(reference);
            if (source == GrantSourceType.Payment && localExpired)
            {
                ShowPaymentGrantExpired();
                ScheduleStartupNetworkRetry();
                return;
            }
            bool authorizationSourceExpired = source == GrantSourceType.Authorization ||
                (source == GrantSourceType.Unknown && localExpired);

            if (authorizationSourceExpired)
            {
                authorizationGrantExpired = true;

                StopPaymentFlow(true);

                if (WeChatQRCodeParent != null)
                {
                    WeChatQRCodeParent.SetActive(false);
                }

                AuthorizationLog("后台返回未授权，并且确认本地授权来源为Authorization，按授权过期处理，只显示授权二维码，禁止显示付款码。");

                if (!Is显示授权二维码 && !string.IsNullOrWhiteSpace(authorizationUrl))
                {
                    Is显示授权二维码 = true;
                    CreatCode(authorizationUrl, "设备到期，请重新授权");
                }
                else if (Is显示授权二维码)
                {
                    SetText1("设备到期，请重新授权");
                }

                return;
            }

            authorizationGrantExpired = false;

            bool showAuthorization = QRCodeDisplayMode == UnauthorizedQRCodeMode.授权码 || QRCodeDisplayMode == UnauthorizedQRCodeMode.授权码加付款码;
            bool showPayment = QRCodeDisplayMode == UnauthorizedQRCodeMode.付款码 || QRCodeDisplayMode == UnauthorizedQRCodeMode.授权码加付款码;

            if (showAuthorization)
            {
                string authorizationTips = isFirstUnauthorizedDualQRCode ? "授权码" : "设备授权";

                if (!Is显示授权二维码 && !string.IsNullOrWhiteSpace(authorizationUrl))
                {
                    Is显示授权二维码 = true;
                    CreatCode(authorizationUrl, authorizationTips);
                }
                else if (Is显示授权二维码)
                {
                    SetText1(authorizationTips);
                }
            }
            else
            {
                Is显示授权二维码 = false;

                if (AuthorizationQRCodeParent != null)
                {
                    AuthorizationQRCodeParent.SetActive(false);
                }
            }

            if (showPayment)
            {
                EnsurePaymentOrder();
            }
            else
            {
                isFirstUnauthorizedDualQRCode = false;
                StopPaymentFlow(true);

                if (WeChatQRCodeParent != null)
                {
                    WeChatQRCodeParent.SetActive(false);
                }
            }
        }

        private bool IsLocalGrantExpired(DateTime reference)
        {
            try
            {
                return TryReadGrantField(CurrentDateKey, out string value) &&
                    TryRecordedTime(value, out DateTime expiry) && IsExpired(expiry, reference);
            }
            catch (Exception e) when (IsStorageError(e))
            {
                return false;
            }
        }

        private GrantSourceType GetLocalGrantSource()
        {
            if (!HasLocalKey(CurrentGrantSourceKey)) return GrantSourceType.Unknown;

            string V1 = string.Empty;
            string V2 = string.Empty;

            try
            {
                AESEncryption.PlayerGet(CurrentGrantSourceKey, HardwareCode, ref V1, ref V2);
            }
            catch
            {
                return GrantSourceType.Unknown;
            }

            if (!V1.Equals(V2)) return GrantSourceType.Unknown;

            if (V1 == nameof(GrantSourceType.Payment)) return GrantSourceType.Payment;
            if (V1 == nameof(GrantSourceType.Authorization)) return GrantSourceType.Authorization;
            return GrantSourceType.Unknown;
        }

        private void CheckPaidOnStartup() => RequestPaymentStatus(null);

        // 双码复查回调只在服务端明确未付款时使用，启动检查仍走原有授权流程。
        private void RequestPaymentStatus(Action<DateTime> onUnpaid)
        {
            if (networkRetryInvoke != null)
            {
                MonoSingle<InvokeUtil>.ExistingInstance?.Remove(networkRetryInvoke);
                networkRetryInvoke = null;
            }

            string currentProductCode = identity.ProductCode;

            int version = requestVersion;
            string url = PaySeverUrl + CheckPayUrl + "?productCode=" + Uri.EscapeDataString(currentProductCode) + "&hardwareCode=" + Uri.EscapeDataString(HardwareCode);

            JObject body = new JObject();
            body["productCode"] = currentProductCode;
            body["hardwareCode"] = HardwareCode;

            HTTPRequest request = new HTTPRequest(url, HTTPMethods.Post, (req, resp) =>
            {
                if (version != requestVersion || paymentSuccessConfirmed || isSceneLoading) return;
                if (resp?.StatusCode == 401 || resp?.StatusCode == 403) offlineBlocked = true;
                LogPayHttp("CheckPaid", req, resp);

                switch (req.State)
                {
                    case HTTPRequestStates.Finished:
                        if (localTimeInvalid) ShowLocalTimeInvalid(LocalAuthCheckContext.Online);

                        if (resp == null)
                        {
                            AuthorizationLogError("CheckPaid已Finished，但Response为空。");
                            ShowNetworkError("服务器数据获取失败...");
                            ScheduleStartupNetworkRetry();
                            return;
                        }

                        if (resp.StatusCode < 200 || resp.StatusCode >= 300)
                        {
                            AuthorizationLogError("CheckPaid服务器返回异常HTTP=" + resp.StatusCode + "，不会回退本地授权。");
                            ShowNetworkError("服务器数据获取失败...");
                            ScheduleStartupNetworkRetry();
                            return;
                        }

                        if (string.IsNullOrWhiteSpace(resp.DataAsText))
                        {
                            AuthorizationLogError("CheckPaid请求成功，但后台返回内容为空。");
                            ShowNetworkError("服务器数据获取失败...");
                            ScheduleStartupNetworkRetry();
                            return;
                        }

                        try
                        {
                            JObject root = ReadGrantResponse(resp.DataAsText);
                            JObject data = root?["Data"] as JObject;
                            if (root?["Tag"]?.ToString() != "1" || data == null ||
                                !bool.TryParse(data["IsPaid"]?.ToString(), out bool isPaid))
                            {
                                RetryInvalidResponse();
                                return;
                            }

                            bool matched = MatchesHardware(data);
                            if (matched && (isPaid || GetBool(data, "HasPaidOrder"))) RememberGrantHistory();
                            bool machineValid = GetBool(data, "MachineValid");
                            bool canUsePayment = IsGrantSourceAllowedByQRCodeDisplayMode(GrantSourceType.Payment);
                            // 先处理已明确的付款状态，避免后续时间字段异常、重试又断网时复用旧付款记录。
                            if (canUsePayment && HasLocalGrantData() &&
                                (isPaid || !matched || GetLocalGrantSource() == GrantSourceType.Payment) &&
                                !BlockOfflineGrant()) return;
                            string code = GetStringValue(data, "MachineCode");
                            string expires = GetStringValue(data, "ExpiresDate");
                            bool validDate = TryGrantTime(expires, out DateTime expiry);

                            // 即使未付款，响应时间也适用于下一次设备查询、离线回退及双码复查。
                            string nowDate = ResponseTime(data, resp.ServerDate);
                            bool paidForDevice = canUsePayment && matched && isPaid;
                            DateTime reference = default;
                            // 未付款且没有时间时，先让设备查询提供校时机会，避免旧时间下限阻断在线恢复。
                            if ((paidForDevice || onUnpaid != null || !string.IsNullOrWhiteSpace(nowDate)) &&
                                !TryGetOnlineTime(nowDate, out reference)) return;

                            // 双码复查只能在明确未付款时提交普通授权，异常时继续原订单轮询。
                            if (onUnpaid != null)
                            {
                                if (!matched || (isPaid && (!machineValid || !IsValidMachineCode(code) || !validDate)))
                                {
                                    RetryInvalidResponse();
                                    return;
                                }
                                if (!isPaid)
                                {
                                    onUnpaid(reference);
                                    return;
                                }
                            }

                            if (paidForDevice)
                            {
                                if (machineValid && IsValidMachineCode(code) && validDate)
                                {
                                    AcceptPayment(code, expires, reference);
                                    return;
                                }
                                // 部分后台在付款到期时同时返回 MachineValid=false。
                                if (validDate && IsExpired(expiry, reference))
                                {
                                    if (!BlockOfflineGrant()) return;
                                    ClearClockWarning();
                                    ShowPaymentGrantExpired();
                                    ScheduleStartupNetworkRetry();
                                    return;
                                }
                            }

                            paymentGrantExpired = false;
                            RequestMachineAuthorization(On检查设备授权);
                        }
                        catch (Exception e)
                        {
                            AuthorizationLogError("CheckPaid返回解析错误，HTTP=" + resp.StatusCode + "，Error=" + e.GetType().Name);
                            ShowNetworkError("服务器数据获取失败...");
                            ScheduleStartupNetworkRetry();
                        }
                        break;

                    case HTTPRequestStates.Error:
                    case HTTPRequestStates.ConnectionTimedOut:
                    case HTTPRequestStates.TimedOut:
                        if (onUnpaid != null)
                        {
                            // 设备授权刚刚在线返回，复查超时不能改用旧缓存判定本次来源。
                            ScheduleStartupNetworkRetry();
                            return;
                        }
                        AuthorizationLog("CheckPaid网络请求失败，State=" + req.State + "，此时才使用本地付款/授权缓存。");
                        HandleOfflineGrantFallback("CheckPaid", req.State);
                        break;

                    case HTTPRequestStates.InvalidResponse:
                        ShowNetworkError("服务器数据获取失败...");
                        ScheduleStartupNetworkRetry();
                        break;
                    case HTTPRequestStates.Aborted:
                        AuthorizationLog("CheckPaid请求已取消，不按断网处理，也不读取本地授权。");
                        break;

                    default:
                        AuthorizationLogWarning("CheckPaid出现未处理状态：" + req.State);
                        break;
                }
            });

            SetPayHeaders(request, true);
            request.RawData = Encoding.UTF8.GetBytes(body.ToString(Newtonsoft.Json.Formatting.None));
            SendRequest(request);
        }

        private void RetryInvalidResponse()
        {
            ShowNetworkError("服务器数据获取失败...");
            ScheduleStartupNetworkRetry();
        }

        private bool MatchesHardware(JObject data)
        {
            JToken token = data["HardwareCode"];
            if (token == null || token.Type == JTokenType.Null) return true;
            if (token.Type != JTokenType.String) return false;
            string code = token.ToString();
            return string.IsNullOrWhiteSpace(code) || string.Equals(code, HardwareCode, StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsValidMachineCode(string code) =>
            !string.IsNullOrWhiteSpace(code) && code != "未授权" && !code.Contains("|");

        private void AcceptPayment(string code, string expires, DateTime reference)
        {
            CancelScheduledCheck();
            CancelPendingRequests();
            StopPaymentFlow(true);
            if (SaveGrantData(code, expires, reference, GrantSourceType.Payment))
                Check(CheckState.检查是否设备合法性);
        }

        private void ShowPaymentGrantExpired()
        {
            isFirstUnauthorizedDualQRCode = false;
            paymentGrantExpired = true;
            authorizationGrantExpired = false;
            StopPaymentFlow(true);

            if (AuthorizationQRCodeParent != null)
            {
                AuthorizationQRCodeParent.SetActive(false);
            }

            if (WeChatQRCodeParent != null)
            {
                WeChatQRCodeParent.SetActive(false);
            }

            SetText2("付款码授权日期到期，请联系相关人员");
            AuthorizationLog("付款码授权日期已到期，已关闭授权码和付款码，只显示NetworkTipsText。");
        }

        /// <summary>
        /// 仅用于日志，不参与有网络时的授权结果判断。
        /// </summary>
        private void PrintLocalGrantDate()
        {
            if (!HasLocalKey(CurrentDateKey))
            {
                AuthorizationLog("[本地授权数据] DateCode不存在。");
                return;
            }

            string v1 = string.Empty;
            string v2 = string.Empty;
            try
            {
                AESEncryption.PlayerGet(CurrentDateKey, HardwareCode, ref v1, ref v2);
                AuthorizationLog("[本地授权数据] ExpiresDate=" + v1 + "，校验一致=" + v1.Equals(v2) + "，当前北京时间=" + GetBeiJingTime().ToString("yyyy-MM-dd HH:mm:ss"));
            }
            catch (Exception e)
            {
                AuthorizationLogError("[本地授权数据] DateCode读取失败：" + e.Message);
            }
        }

        /// <summary>
        /// 只有连接失败或超时且未收到 HTTP 响应时才调用。
        /// 有网络且后台有响应时绝不走这里。
        /// </summary>
        private void HandleOfflineGrantFallback(
            string requestName,
            HTTPRequestStates state)
        {
            AuthorizationLog(
                "[离线兜底] Request=" + requestName +
                "，State=" + state);

            PrintLocalGrantDate();

            if (HasLocalGrantData())
            {
                if (Check设备合法授权(LocalAuthCheckContext.Offline))
                {
                    AuthorizationLog(
                        "[离线兜底] 本地授权验证通过，进入游戏。");

                    LoadTargetScene();
                    return;
                }

                if (localTimeInvalid)
                {
                    ShowLocalTimeInvalid(LocalAuthCheckContext.Offline);
                }
                else if (paymentGrantExpired)
                {
                    SetText2("付款码授权到期，请联系相关人员并连接网络");
                    AuthorizationLog("[离线兜底] 本地付款授权已经到期，当前无网络，显示付款授权到期联网提示。");
                }
                else if (authorizationGrantExpired)
                {
                    SetText2("授权码到期，请联系相关人员并连接网络");
                }

                AuthorizationLog(
                    "[离线兜底] 本地授权存在，但验证未通过。");
            }
            else
            {
                if (localTimeInvalid) ShowLocalTimeInvalid(LocalAuthCheckContext.Offline);
                else if (paymentGrantExpired) SetText2("付款码授权到期，请联系相关人员并连接网络");
                else if (authorizationGrantExpired) SetText2("授权码到期，请联系相关人员并连接网络");
                else ShowNetworkError("请连接网络...");

                CreateTestModeButton();
                AuthorizationLog(
                    "[离线兜底] 本地没有完整的DateCode / TimeCode / machineCode。");
            }

            ScheduleStartupNetworkRetry();
        }

        private bool HasLocalGrantFields() =>
            HasLocalKey(CurrentMachineKey) || HasLocalKey(CurrentDateKey) ||
            HasLocalKey(CurrentTimeKey) || HasLocalKey(CurrentGrantSourceKey);

        private void RestoreGrantHistory()
        {
            if (hasGrantHistory || identity == null) return;
            if (HasLocalKey(GrantHistoryKey) || HasLocalGrantFields() || HasLocalKey(OfflineHoldKey))
                RememberGrantHistory();
        }

        private void RememberGrantHistory()
        {
            if (hasGrantHistory) return;
            hasGrantHistory = true;
            if (testModeButtonObject != null) testModeButtonObject.SetActive(false);
            try
            {
                if (!HasLocalKey(GrantHistoryKey))
                    AESEncryption.PlayerSet(GrantHistoryKey, "1", HardwareCode);
            }
            catch (Exception e) when (IsStorageError(e))
            {
                // 本次仍关闭试用入口，正式授权继续按原流程校验。
                AuthorizationLogWarning("无法保存授权历史，已关闭本次测试模式入口。");
            }
        }

        private bool CanUseTestMode()
        {
            if (isSceneLoading || paymentSuccessConfirmed) return false;
            RestoreGrantHistory();
            return !hasGrantHistory;
        }

        private bool HasLocalGrantData()
        {
            return HasLocalKey(CurrentDateKey) &&
                   HasLocalKey(CurrentMachineKey) &&
                   HasLocalKey(CurrentTimeKey);
        }

        private void ScheduleStartupNetworkRetry()
        {
            if (isSceneLoading || paymentSuccessConfirmed) return;
            CancelScheduledCheck();
            EndBinding();
            if (networkRetryInvoke != null) InvokeUtil.Instance.Remove(networkRetryInvoke);
            networkRetryInvoke = InvokeUtil.Instance.Run(() =>
            {
                networkRetryInvoke = null;
                if (!isSceneLoading && !paymentSuccessConfirmed) CheckPaidOnStartup();
            }, 2f);
        }

        /// <summary>
        /// 只有“未付款 + 未授权”时才创建付款订单。已经有未完成订单时不会重复创建。
        /// </summary>
        private void EnsurePaymentOrder()
        {
            if (localTimeInvalid)
            {
                StopPaymentFlow(true);
                return;
            }

            if (paymentGrantExpired)
            {
                ShowPaymentGrantExpired();
                return;
            }

            if (authorizationGrantExpired)
            {
                StopPaymentFlow(true);
                return;
            }

            if (!CanDisplayPayment || identity == null) return;
            string currentProductCode = identity.ProductCode;

            if (string.IsNullOrWhiteSpace(currentProductCode))
            {
                StopPaymentFlow(true);
                if (WeChatQRCodeParent != null) WeChatQRCodeParent.SetActive(true);
                if (WeChatQRCode != null) WeChatQRCode.gameObject.SetActive(false);
                SetWeChatQRCodeText(LanguageManger.Instance.GetValue("产品编号不能为空"));
                return;
            }
            // 网络提示可能隐藏父节点。先按当前订单恢复画面，再决定是否需要创建订单。
            RefreshPaymentView();
            if (isCreatingOrder || payRetryInvoke != null || !string.IsNullOrWhiteSpace(currentOrderCode)) return;
            int version = ++paymentVersion;

            string url = PaySeverUrl + OrderUrl;
            JObject body = new JObject();
            body["productCode"] = currentProductCode;
            body["hardwareCode"] = HardwareCode;
            isCreatingOrder = true;

            HTTPRequest request = new HTTPRequest(url, HTTPMethods.Post, (req, resp) =>
            {
                if (version != paymentVersion || !CanDisplayPayment) return;
                isCreatingOrder = false;
                LogPayHttp("CreateOrder", req, resp);
                switch (req.State)
                {
                    case HTTPRequestStates.Finished:
                        if (!IsHttpSuccess(req, resp) || string.IsNullOrWhiteSpace(resp.DataAsText))
                        {
                            AuthorizationLogWarning("CreateOrder返回无效。HTTP=" + (resp?.StatusCode ?? 0));
                            SchedulePaymentRetry(EnsurePaymentOrder);
                            return;
                        }

                        try
                        {
                            JObject root = ReadGrantResponse(resp.DataAsText);
                            JObject data = root["Data"] as JObject;
                            if (data == null)
                            {
                                AuthorizationLogWarning("CreateOrder返回中没有Data。HTTP=" + resp.StatusCode);
                                SchedulePaymentRetry(EnsurePaymentOrder);
                                return;
                            }

                            currentOrderCode = GetStringValue(data, "OrderCode");
                            currentOrderAmount = GetFirstValue(data, "TotalAmount", "Amount", "PayAmount");
                            currentPayQrUrl = GetFirstValue(data, "QrCodeFullUrl", "QrCodeUrl");
                            if (string.IsNullOrWhiteSpace(currentOrderCode) || string.IsNullOrWhiteSpace(currentPayQrUrl))
                            {
                                AuthorizationLogError("CreateOrder没有返回OrderCode或付款小程序码地址。HTTP=" + resp.StatusCode);
                                ResetPaymentOrder(false);
                                SchedulePaymentRetry(EnsurePaymentOrder);
                                return;
                            }

                            Text2Hide();
                            DownloadPaymentQRCode(BuildPayResourceUrl(currentPayQrUrl));
                            StartPayPolling();
                        }
                        catch (Exception e)
                        {
                            AuthorizationLogWarning("CreateOrder解析错误，HTTP=" + resp.StatusCode + "，Error=" + e.GetType().Name);
                            ResetPaymentOrder(false);
                            SchedulePaymentRetry(EnsurePaymentOrder);
                        }
                        break;

                    case HTTPRequestStates.InvalidResponse:
                    case HTTPRequestStates.Error:
                    case HTTPRequestStates.ConnectionTimedOut:
                    case HTTPRequestStates.TimedOut:
                        AuthorizationLog("CreateOrder网络失败，State=" + req.State + "，2秒后重试。");
                        SchedulePaymentRetry(EnsurePaymentOrder);
                        break;

                    case HTTPRequestStates.Aborted:
                        AuthorizationLog("CreateOrder请求已取消，不按网络失败处理。");
                        break;

                    default:
                        AuthorizationLogWarning("CreateOrder出现未处理状态：" + req.State);
                        break;
                }
            });
            SetPayHeaders(request, true);
            request.RawData = Encoding.UTF8.GetBytes(body.ToString(Newtonsoft.Json.Formatting.None));
            SendPaymentRequest(request);
        }

        // 保留 HorizontalLayoutGroup 的占位。父节点自身是白底，不能只隐藏二维码子节点。
        private void RefreshPaymentView()
        {
            if (!CanDisplayPayment) return;
            bool ready = payQrTexture != null && WeChatQRCode != null;
            if (WeChatQRCode != null)
            {
                WeChatQRCode.texture = payQrTexture;
                WeChatQRCode.enabled = ready;
                WeChatQRCode.gameObject.SetActive(ready);
            }
            if (payQrBackground != null) payQrBackground.enabled = ready;

            var language = LanguageManger.Instance;
            if (ready)
            {
                string label = isFirstUnauthorizedDualQRCode ? language.GetValue("付款码") + ":" : language.GetValue("微信付款:");
                SetWeChatQRCodeText(label + FormatAmount(currentOrderAmount) + language.GetValue("元"));
            }
            else
            {
                SetWeChatQRCodeText(language.GetValue(payRetryInvoke == null ? "小程序码获取中..." : "付款码加载失败，正在重试..."));
            }
            if (WeChatQRCodeParent != null) WeChatQRCodeParent.SetActive(true);
        }

        private void DownloadPaymentQRCode(string url)
        {
            if (!CanDisplayPayment || string.IsNullOrWhiteSpace(currentOrderCode)) return;
            int version = paymentVersion;
            RefreshPaymentView();
            HTTPRequest request = new HTTPRequest(url, HTTPMethods.Get, (req, resp) =>
            {
                if (version != paymentVersion || !CanDisplayPayment || req.State == HTTPRequestStates.Aborted) return;
                LogPayHttp("DownloadPayQRCode", req, resp);
                Texture2D texture = null;
                if (IsHttpSuccess(req, resp) && resp.DownloadedBytes > 0)
                {
                    try { texture = resp.DataAsTexture2D; }
                    catch (Exception e) { AuthorizationLogWarning("付款码解码失败：" + e.GetType().Name); }
                }
                if (texture == null || texture.width <= 0 || texture.height <= 0)
                {
                    if (texture != null) Destroy(texture);
                    AuthorizationLogWarning("付款码图片不可用，2秒后重试当前订单的图片。");
                    SchedulePaymentRetry(() => DownloadPaymentQRCode(url));
                    return;
                }

                payQrTexture = texture;
                RefreshPaymentView();
                Text2Hide();
            }, downloadTexture: true);
            request.SetHeader("accept", "image/*");
            SendPaymentRequest(request);
        }

        private void StartPayPolling()
        {
            if (localTimeInvalid)
            {
                StopPaymentFlow(true);
                return;
            }

            if (payPollInvoke != null) MonoSingle<InvokeUtil>.ExistingInstance?.Remove(payPollInvoke);
            int version = paymentVersion;
            payPollInvoke = InvokeUtil.Instance.Run(() =>
            {
                if (version == paymentVersion && CanDisplayPayment) PollPayResult();
            }, 1f, 0);
            PollPayResult();
        }

        private void PollPayResult()
        {
            if (localTimeInvalid)
            {
                StopPaymentFlow(true);
                return;
            }

            if (authorizationGrantExpired)
            {
                StopPaymentFlow(true);
                return;
            }
            if (refreshAfterPause || !CanDisplayPayment || payPollRequest != null || string.IsNullOrWhiteSpace(currentOrderCode)) return;
            int version = paymentVersion;
            string orderCode = currentOrderCode;
            string url = PaySeverUrl + OrderResultUrl + "?orderCode=" + Uri.EscapeDataString(orderCode);
            HTTPRequest request = new HTTPRequest(url, HTTPMethods.Get, (req, resp) =>
            {
                if (req != payPollRequest || version != paymentVersion || orderCode != currentOrderCode || !CanDisplayPayment) return;
                payPollRequest = null;
                LogPayHttp("PollPayResult", req, resp);
                switch (req.State)
                {
                    case HTTPRequestStates.Finished:
                        if (!IsHttpSuccess(req, resp) || string.IsNullOrWhiteSpace(resp.DataAsText))
                        {
                            AuthorizationLogWarning("轮询返回无效，保留当前付款码。HTTP=" + (resp?.StatusCode ?? 0));
                            return;
                        }

                        Text2Hide();
                        try
                        {
                            JObject root = ReadGrantResponse(resp.DataAsText);
                            JObject data = root["Data"] as JObject;
                            if (data == null) return;
                            string status = GetStringValue(data, "Status");
                            if (string.Equals(status, "Pending", StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(status))
                            {
                                if (WeChatQRCodeParent != null && !WeChatQRCodeParent.activeSelf) RefreshPaymentView();
                                return;
                            }

                            if (string.Equals(status, "Expired", StringComparison.OrdinalIgnoreCase))
                            {
                                AuthorizationLog("付款订单已过期，重新创建付款订单。");
                                ResetPaymentOrder(true);
                                EnsurePaymentOrder();
                                return;
                            }

                            if (!string.Equals(status, "Success", StringComparison.OrdinalIgnoreCase) ||
                                (root["Tag"] != null && root["Tag"].ToString() != "1") ||
                                !MatchesHardware(data)) return;

                            // 与 CheckPaid 一致，已付款即关闭试用，正式放行仍需校验设备和期限。
                            RememberGrantHistory();
                            if (data["MachineValid"] != null && !GetBool(data, "MachineValid")) return;
                            string paidMachineCode = GetStringValue(data, "MachineCode");
                            string expiresDate = GetStringValue(data, "ExpiresDate");
                            if (!IsValidMachineCode(paidMachineCode) || !TryGrantTime(expiresDate, out _) ||
                                !IsGrantSourceAllowedByQRCodeDisplayMode(GrantSourceType.Payment)) return;

                            string nowDate = ResponseTime(data, resp.ServerDate);
                            CancelPendingRequests();
                            if (TryGetOnlineTime(nowDate, out DateTime reference))
                                AcceptPayment(paidMachineCode, expiresDate, reference);
                        }
                        catch (Exception e)
                        {
                            AuthorizationLogWarning("PollPayResult解析错误，HTTP=" + resp.StatusCode + "，Error=" + e.GetType().Name);
                        }
                        break;

                    case HTTPRequestStates.InvalidResponse:
                    case HTTPRequestStates.Error:
                    case HTTPRequestStates.ConnectionTimedOut:
                    case HTTPRequestStates.TimedOut:
                        AuthorizationLog("PollPayResult网络失败，State=" + req.State + "，保留付款码并等待下一次轮询。");
                        break;

                    case HTTPRequestStates.Aborted:
                        AuthorizationLog("PollPayResult请求已取消，不按网络失败处理。");
                        break;

                    default:
                        AuthorizationLogWarning("PollPayResult出现未处理状态：" + req.State);
                        break;
                }
            });
            SetPayHeaders(request, false);
            payPollRequest = request;
            SendPaymentRequest(request);
        }

        private void ShowLocalTimeInvalid(LocalAuthCheckContext context)
        {
            isFirstUnauthorizedDualQRCode = false;
            localTimeInvalid = true;
            StopPaymentFlow(true);

            if (AuthorizationQRCodeParent != null) AuthorizationQRCodeParent.SetActive(false);
            if (WeChatQRCodeParent != null) WeChatQRCodeParent.SetActive(false);

            string message = context == LocalAuthCheckContext.Offline ? "请联网并校准本地时间" : "请校准本地时间";

            if (NetworkTipsText != null)
            {
                NetworkTipsText.gameObject.SetActive(true);
                NetworkTipsText.text = LanguageManger.Instance.GetValue(message);
            }

            AuthorizationLog("[本地时间异常] Context=" + context + "，提示=" + message + "。NetworkTipsText保持显示，授权码和付款码保持隐藏。");
        }

        /// <summary>
        /// 判断授权来源是否被当前QRCodeDisplayMode允许。
        /// </summary>
        private bool IsGrantSourceAllowedByQRCodeDisplayMode(GrantSourceType source)
        {
            switch (source)
            {
                case GrantSourceType.Authorization:
                    return QRCodeDisplayMode == UnauthorizedQRCodeMode.授权码 || QRCodeDisplayMode == UnauthorizedQRCodeMode.授权码加付款码;

                case GrantSourceType.Payment:
                    return QRCodeDisplayMode == UnauthorizedQRCodeMode.付款码 || QRCodeDisplayMode == UnauthorizedQRCodeMode.授权码加付款码;

                default:
                    return true;
            }
        }

        /// <summary>
        /// 启动时检查本地GrantSource是否与QRCodeDisplayMode冲突。
        /// 冲突时以QRCodeDisplayMode为准，清理当前授权缓存，保留授权历史。
        /// </summary>
        private void ValidateLocalGrantSourceAgainstQRCodeDisplayMode()
        {
            if (!HasLocalKey(CurrentGrantSourceKey))
            {
                return;
            }

            GrantSourceType source = GetLocalGrantSource();

            if (source == GrantSourceType.Unknown)
            {
                AuthorizationLog("本地存在GrantSource，但无法确认授权来源，不执行QRCodeDisplayMode冲突清理。");
                return;
            }

            if (IsGrantSourceAllowedByQRCodeDisplayMode(source))
            {
                AuthorizationLog("本地GrantSource=" + source + "与QRCodeDisplayMode=" + QRCodeDisplayMode + "一致，保留本地授权数据。");
                return;
            }

            AuthorizationLog("本地GrantSource=" + source + "与QRCodeDisplayMode=" + QRCodeDisplayMode + "冲突，以QRCodeDisplayMode为准，清理当前授权缓存，保留授权历史。");
            DeleteAllLocalGrantData("GrantSource与QRCodeDisplayMode冲突");
        }

        /// <summary>
        /// 清理当前授权及离线限制，保留曾经授权的记录。
        /// </summary>
        private void DeleteAllLocalGrantData(string reason)
        {
            StopPaymentFlow(true);

            if (HasLocalKey(CurrentMachineKey)) DeleteLocalKey(CurrentMachineKey);
            if (HasLocalKey(OfflineHoldKey)) DeleteLocalKey(OfflineHoldKey);
            if (HasLocalKey(CurrentDateKey)) DeleteLocalKey(CurrentDateKey);
            if (HasLocalKey(CurrentTimeKey)) DeleteLocalKey(CurrentTimeKey);
            if (HasLocalKey(CurrentGrantSourceKey)) DeleteLocalKey(CurrentGrantSourceKey);

            SaveLocalData();

            machineCode = "未授权";
            authorizationGrantExpired = false;
            paymentGrantExpired = false;
            localTimeInvalid = false;
            isFirstUnauthorizedDualQRCode = false;

            DebugManager.Instance.AddData("设备编码", machineCode);
            AuthorizationLog("已清理当前授权缓存，保留授权历史：CurrentMachineKey、CurrentDateKey、CurrentTimeKey、CurrentGrantSourceKey。Reason=" + reason);
        }

        private static bool IsStorageError(Exception e) =>
            DeviceIdStore.IsFileError(e) || e is PlayerPrefsException || e is System.FormatException ||
            e is System.Security.Cryptography.CryptographicException;

        private void ShowStorageFailure()
        {
            offlineBlocked = true;
            SetText2("本地授权数据异常，请重新联网验证。");
            ScheduleStartupNetworkRetry();
        }

        private bool BlockOfflineGrant()
        {
            offlineBlocked = true;
            try
            {
                if (!HasLocalKey(OfflineHoldKey))
                    AESEncryption.PlayerSet(OfflineHoldKey, "1", HardwareCode);
                return true;
            }
            catch (Exception e) when (IsStorageError(e))
            {
                ShowStorageFailure();
                return false;
            }
        }

        // 先验证整份响应。写入过程中断或尚未通过绑定时，不能把新旧字段组合成离线授权。
        private bool SaveGrantData(string code, string expiresDate, DateTime reference, GrantSourceType source)
        {
            if (!IsValidMachineCode(code) || !TryGrantTime(expiresDate, out DateTime expiry))
            {
                RetryInvalidResponse();
                return false;
            }
            if (!BlockOfflineGrant()) return false;
            try
            {
                if (IsExpired(expiry, reference))
                {
                    ShowGrantExpired(source);
                    ScheduleStartupNetworkRetry();
                    return false;
                }

                isFirstUnauthorizedDualQRCode = false;
                paymentGrantExpired = false;
                authorizationGrantExpired = false;
                pendingGrant = (code, FormatTime(expiry), FormatTime(reference), source);
                AESEncryption.PlayerSet(CurrentDateKey, pendingGrant.expiry, HardwareCode);
                AESEncryption.PlayerSet(CurrentTimeKey, pendingGrant.time, HardwareCode);
                AESEncryption.PlayerSet(CurrentMachineKey, code, HardwareCode);
                AESEncryption.PlayerSet(CurrentGrantSourceKey, source.ToString(), HardwareCode);
                SaveLocalData();
                machineCode = code;
                DebugManager.Instance.AddData("设备编码", machineCode);
                return true;
            }
            catch (Exception e) when (IsStorageError(e))
            {
                ShowStorageFailure();
                return false;
            }
        }

        /// <summary>
        /// 付款成功后的统一UI收尾：
        /// 1. 停止付款轮询/重试并关闭付款码；
        /// 2. 同时关闭授权码；
        /// 3. 锁定付款成功状态，阻止之前已经发出的授权/绑定回调再次打开授权码。
        /// </summary>
        private void CompletePaymentSuccessUI()
        {
            paymentSuccessConfirmed = true;
            StopPaymentFlow(true);
            HideAuthorizationAndPaymentQRCodes();

            AuthorizationLog("付款成功，已同时关闭付款码和授权码，并阻止旧授权回调重新打开二维码。");
        }

        /// <summary>
        /// 同时隐藏授权二维码和付款二维码。
        /// </summary>
        private void HideAuthorizationAndPaymentQRCodes()
        {
            Is显示授权二维码 = false;
            isFirstUnauthorizedDualQRCode = false;

            if (AuthorizationQRCodeParent != null)
            {
                AuthorizationQRCodeParent.SetActive(false);
            }

            if (WeChatQRCodeParent != null)
            {
                WeChatQRCodeParent.SetActive(false);
            }
        }

        private void SendPaymentRequest(HTTPRequest request)
        {
            if (!CanDisplayPayment || identity == null) return;
            paymentRequests.Add(request);
            request.Send(() => paymentRequests.Remove(request));
        }

        private void StopPaymentFlow(bool hide)
        {
            ++paymentVersion;
            foreach (HTTPRequest request in paymentRequests) request.Abort();
            paymentRequests.Clear();
            if (payPollInvoke != null)
            {
                MonoSingle<InvokeUtil>.ExistingInstance?.Remove(payPollInvoke);
                payPollInvoke = null;
            }
            if (payRetryInvoke != null)
            {
                MonoSingle<InvokeUtil>.ExistingInstance?.Remove(payRetryInvoke);
                payRetryInvoke = null;
            }
            currentOrderCode = string.Empty;
            currentOrderAmount = string.Empty;
            currentPayQrUrl = string.Empty;
            isCreatingOrder = false;
            payPollRequest = null;
            if (WeChatQRCode != null)
            {
                WeChatQRCode.texture = null;
                WeChatQRCode.enabled = false;
                WeChatQRCode.gameObject.SetActive(false);
            }
            if (payQrBackground != null) payQrBackground.enabled = false;
            if (payQrTexture != null) Destroy(payQrTexture);
            payQrTexture = null;
            if (hide && WeChatQRCodeParent != null) WeChatQRCodeParent.SetActive(false);
        }

        private void ResetPaymentOrder(bool hide)
        {
            StopPaymentFlow(hide);
            if (!hide) RefreshPaymentView();
        }

        private void SchedulePaymentRetry(Action action)
        {
            if (!CanDisplayPayment) return;
            if (payRetryInvoke != null) InvokeUtil.Instance.Remove(payRetryInvoke);
            int version = paymentVersion;
            payRetryInvoke = InvokeUtil.Instance.Run(() =>
            {
                if (version != paymentVersion || !CanDisplayPayment) return;
                payRetryInvoke = null;
                action();
            }, 2f);
            RefreshPaymentView();
        }

        private void SetWeChatQRCodeText(string text)
        {
            if (WeChatQRCodeText == null) return;
            WeChatQRCodeText.gameObject.SetActive(true);
            WeChatQRCodeText.text = text;
        }

        private void SetPayHeaders(HTTPRequest request, bool hasBody)
        {
            request.SetHeader("accept", "*/*");
            if (hasBody) request.SetHeader("Content-Type", "application/json-patch+json");
        }

        private static bool IsHttpSuccess(HTTPRequest request, HTTPResponse response)
        {
            return request != null && request.State == HTTPRequestStates.Finished && response != null && response.StatusCode >= 200 && response.StatusCode < 300;
        }

        private static bool GetBool(JObject data, string key)
        {
            JToken token = data[key];
            bool value;
            return token != null && bool.TryParse(token.ToString(), out value) && value;
        }

        private static string GetStringValue(JObject data, string key)
        {
            JToken token = data[key];
            if (token == null || token.Type == JTokenType.Null) return string.Empty;
            if (!(token is JValue)) throw new Newtonsoft.Json.JsonException("字段类型错误：" + key);
            return token.ToString();
        }

        private static string GetFirstValue(JObject data, params string[] keys)
        {
            for (int i = 0; i < keys.Length; i++)
            {
                string value = GetStringValue(data, keys[i]);
                if (!string.IsNullOrWhiteSpace(value)) return value;
            }
            return string.Empty;
        }

        private static string FormatAmount(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return "--";
            decimal amount;
            if (decimal.TryParse(value, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out amount)) return amount.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
            return value.Trim();
        }

        private static string BuildPayResourceUrl(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return string.Empty;
            value = value.Trim().Replace("\\", "/");
            Uri absolute;
            if (Uri.TryCreate(value, UriKind.Absolute, out absolute) &&
                (absolute.Scheme == Uri.UriSchemeHttps || absolute.Scheme == Uri.UriSchemeHttp)) return absolute.AbsoluteUri;
            try { return new Uri(new Uri(PaySeverUrl + "/"), value.TrimStart('/')).AbsoluteUri; }
            catch { return value; }
        }

        private void LogPayHttp(string name, HTTPRequest request, HTTPResponse response)
        {
            AuthorizationLog(name + "，State=" + request.State + "，HTTP=" + (response?.StatusCode ?? 0));
        }

        private void SendRequest(HTTPRequest request)
        {
            if (identity == null || isSceneLoading) return;
            TrackRequest(request);
        }

        private void TrackRequest(HTTPRequest request)
        {
            pendingRequests.Add(request);
            request.Send(() => pendingRequests.Remove(request));
        }

        private void CancelPendingRequests()
        {
            ++requestVersion;
            foreach (HTTPRequest request in pendingRequests) request.Abort();
            pendingRequests.Clear();
        }

        private void OnDestroy()
        {
            isSceneLoading = true;
            if (testModeButton != null) testModeButton.onClick.RemoveListener(StartTestMode);
            if (testModeButtonObject != null) Destroy(testModeButtonObject);
            CancelScheduledCheck();
            CancelPendingRequests();
            if (networkRetryInvoke != null)
            {
                MonoSingle<InvokeUtil>.ExistingInstance?.Remove(networkRetryInvoke);
                networkRetryInvoke = null;
            }
            StopPaymentFlow(true);
            StopAllCoroutines();
        }

        private void Update()
        {
            if (Input.GetKeyDown(KeyCode.Escape))
            {
                Application.Quit();
            }
        }

        public DateTime GetBeiJingTime()
        {
            return DateTime.UtcNow.AddHours(8);
        }

        private void AuthorizationLog(string message)
        {
            if (!ShowAuthorizationLog) return;
            DebugManager.Log(message);
        }

        private void AuthorizationLogWarning(string message)
        {
            if (!ShowAuthorizationLog) return;
            DebugManager.LogWarning(message);
        }

        private void AuthorizationLogError(string message)
        {
            if (!ShowAuthorizationLog) return;
            DebugManager.LogError(message);
        }

        private void DeleteCorruptedLocalKey(string key, string reason)
        {
            if (string.IsNullOrWhiteSpace(key)) return;
            if (HasLocalKey(key))
            {
                DeleteLocalKey(key);
                SaveLocalData();
                AuthorizationLogError("本地授权Key确认异常，已删除该Key。Key=" + key + "，Reason=" + reason);
            }
        }

        /// <summary>
        /// 只要本地存在 machineCode，就优先读取并显示到 DebugManager。
        /// 该逻辑不依赖网络状态，也不依赖当前是否仍然处于有效授权状态。
        /// </summary>
        private void RefreshDebugMachineCodeFromLocal()
        {
            if (!HasLocalKey(CurrentMachineKey))
            {
                DebugManager.Instance.AddData("设备编码", machineCode);
                AuthorizationLog("[本地设备编码] machineCode不存在，当前显示=" + machineCode);
                return;
            }

            string v1 = string.Empty;
            string v2 = string.Empty;

            try
            {
                AESEncryption.PlayerGet(CurrentMachineKey, HardwareCode, ref v1, ref v2);
            }
            catch (Exception e)
            {
                AuthorizationLogError("[本地设备编码] machineCode读取/解密失败，Error=" + e.Message);
                DeleteCorruptedLocalKey(CurrentMachineKey, "machineCode读取或解密异常：" + e.Message);
                DebugManager.Instance.AddData("设备编码", machineCode);
                return;
            }

            if (IsValidMachineCode(v1) && v1 == v2)
            {
                machineCode = v1;
                DebugManager.Instance.AddData("设备编码", machineCode);
                AuthorizationLog("[本地设备编码] 已读取并显示 machineCode=" + machineCode + "，校验一致=" + v1.Equals(v2));
            }
            else
            {
                DebugManager.Instance.AddData("设备编码", machineCode);
                AuthorizationLog("[本地设备编码] machineCode内容为空，当前显示=" + machineCode);
            }
        }

        private void LogLocalKeySnapshot(string stage)
        {
            AuthorizationLog("[本地授权Key快照] Stage=" + stage + "，DateCode=" + HasLocalKey(CurrentDateKey) + "，TimeCode=" + HasLocalKey(CurrentTimeKey) + "，machineCode=" + HasLocalKey(CurrentMachineKey) + "，GrantSource=" + HasLocalKey(CurrentGrantSourceKey));
        }

        private static bool HasLocalKey(string key)
        {
#if UNITY_ANDROID
            return AESEncryption.AuthorizationExists(key);
#else
            return PlayerPrefs.HasKey(key);
#endif
        }

        private static void DeleteLocalKey(string key)
        {
#if UNITY_ANDROID
            AESEncryption.DeleteAuthorization(key);
#else
            PlayerPrefs.DeleteKey(key);
#endif
        }

        private static void SaveLocalData()
        {
#if UNITY_ANDROID
            // Android 授权值由 AESEncryption 以文件形式原子写入。
#else
            PlayerPrefs.Save();
#endif
        }
    }
}
