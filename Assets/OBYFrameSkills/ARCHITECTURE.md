# OBYFrame 架构

## 适配目标工程

框架由运行时模块、编辑器工具和 [开发文档](README.md) 组成。下文描述框架提供的默认行为。接入项目时，先核对目标工程的编辑器版本、依赖、目标平台和场景列表。兼容条件由对应脚本和实际可用的 API 决定，具体验证范围写入 [项目进度](PROJECT_STATUS.md)。

## 运行时模块

- `Assets/Authorization` 提供授权、付款二维码、语言、日志和测试模式。
- `AuthorizationIdentity` 为授权、付款和 MQTT 提供同一份设备、产品与语言信息。`DeviceIdStore` 读取服务端签发的设备码，Windows 通过软件盘和注册表恢复路径索引，Android 在应用专属目录和指定公共目录之间互相恢复设备码，授权记录仅保存在应用专属目录。设备身份、产品授权识别码和后台设备编码的分工见 [授权模块](obyframe-authorization/SKILL.md)。
- `Assets/Authorization/Scripts/UnityWebRequestAdapter.cs` 将授权模块的请求统一封装为 Unity `UnityWebRequest`，支持文本、JSON 和图片响应，默认超时 30 秒。
- `Assets/Projects/AScripts` 提供主系统、资源读取、UDP/TCP 通信和公共数据结构。
- `Assets/Module` 提供付款、触摸交互等可复用模块。
- `Assets/TouchScript` 提供 TUIO、OSC 和 WindowsTouch 相关运行库。按目标平台和处理器架构核对插件导入设置。

## 游戏资源布局

新游戏统一放在 `Assets/Game/<游戏场景名称>`。每个游戏文件夹按资源类型建立子文件夹，游戏专用的音频、材质、模型、Prefab、脚本、纹理、UI 和特效等资源分别归类保存。该游戏的 `.unity` 场景文件直接放在游戏文件夹最外层，不再单独创建场景子文件夹。

`Assets/Authorization`、`Assets/Projects`、`Assets/Module`、`Assets/Resources` 和其他框架公共目录继续按框架职责存放，不移动到单个游戏目录。调整场景路径后必须同步检查 `SceneName`、`EditorBuildSettings` 和打包模板中的场景列表。

## 编辑器模块

- `Assets/Editor/OBYFrameProjectBootstrap.cs` 在项目加载或导入后应用播放器默认值、清理模板资源、检查包冲突并初始化场景列表。Standalone 和 Android 默认均使用 IL2CPP。Android 最低 API 24、目标 API 29，默认方向为 Landscape Left。切换平台时分别检查两个目标。依赖安装条件和项目设置见 [导入适配](obyframe-project-bootstrap/SKILL.md)。
- 源工程的 `Tools/Prepare-OBYFrameImport.ps1` 在 Unity 首次编译框架前补齐 UPM 依赖，由分发者随资产包提供。Android 使用旧输入后端，两个默认场景用同一种 Standalone Input Module。
- `Assets/Editor/OBYFrameProjectRecords.cs` 管理 [框架文档目录](README.md) 中的两份项目记录。首次导入新工程后清空更新记录和交接信息，框架规范、架构和各模块 Skill 保留。文档初始化独立于应用项目默认设置的菜单。
- `Assets/Editor/OBYFrameBuildWindow.cs` 提供 `OBYFrame/Build Settings`。打包模板按工程路径分别保存在 `EditorPrefs`，独立维护框架语言、产品名、版本、Android 包名、平台帧率、试用时长、二维码显示模式、中英文产品编号和场景列表。试用时长按整分钟配置，同一模板的 PC 和 Android 共用。点击开始打包时通过 Unity 文件面板选择输出文件。
- 模板存储留在开发机，应用后的运行时参数保存在 `Assets/Resources/OBYFrameRuntimeSettings.asset`，可随框架导出。新工程需核对其所属产品和授权设置。开发流程使用 [开工清单](START_HERE.md) 和独立的 [GitHub 经验库](KNOWLEDGE.md)，两者不参与播放器运行。

## 场景流程

默认入口为 `Assets/Authorization/授权.unity`。授权成功或点击测试按钮后，授权脚本加载 `SceneName` 指向的场景。框架默认目标是 `Assets/Scenes/MainScene.unity`。调整场景时，同步核对目标名称、构建列表和打包模板。

`MainRuntimeBootstrap` 在主场景启动时应用 `OBYFrameRuntimeSettings` 的帧率上限，并创建独立的 `MyMqtt` 单例。Windows 和 Android 均添加 `RTuio`。Windows 播放器通过 `OpenZS` 启动交互程序，Windows 编辑器只挂载此组件。Android 播放器通过 `OpenAppTool.OpenPackage("io.zs.interact")` 启动交互程序。授权场景只准备授权数据，MQTT 在线心跳由主场景启动。
