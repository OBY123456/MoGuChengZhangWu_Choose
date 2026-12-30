---
name: obyframe-scene
description: 调整 OBYFrame 入口与目标场景，验证场景切换、帧率和平台服务初始化。
---

# obyframe-scene

> 工程内路径 `Assets/OBYFrameSkills/obyframe-scene/SKILL.md` · [模块索引](../README.md)

## 用途

定义场景切换和场景内资源生命周期的使用约定。

## 默认流程

授权脚本使用 `UnityEngine.SceneManagement.SceneManager.LoadScene(SceneName)`。默认入口为 `Assets/Authorization/授权.unity`，目标为 `Assets/Scenes/MainScene.unity`。项目更换目标场景时同步检查 `SceneName` 和构建列表。

新游戏的场景和专用资源放在 `Assets/Game/<游戏场景名称>`。场景文件直接放在该游戏文件夹最外层，音频、材质、模型、Prefab、脚本、纹理、UI 和特效等资源按类型放入子文件夹。不要为场景再创建单独的 `Scenes` 子文件夹。

打包场景标题显示当前模板中的总条数和已勾选条数。计数随列表编辑更新，保存时仍会过滤不存在的场景。列表占用窗口剩余高度，可单独滚动，底部操作保持可见。

打包窗口将默认两行显示为 MainScene、授权，新增场景按添加顺序排在末尾。实际构建顺序仍为授权、MainScene、后续场景。自定义列表若没有这对默认起始场景，窗口按模板原顺序显示。

主场景的 `Assets/Projects/AScripts/Main/Runtime/MainRuntimeBootstrap.cs` 应用帧率上限，并按平台添加交互组件。Windows 默认上限为 60 帧，Android 为 30 帧，以运行时设置为准。Windows 编辑器中挂载 `OpenZS` 不代表已验证外部程序启动，需在 Windows 播放器单独验证。

Android 播放器进入主场景时调用 `Assets/Projects/AScripts/ZS/OpenAppTool.cs` 的 `OpenPackage("io.zs.interact")`。更改交互程序包名时，同步更新 `Assets/Plugins/Android/AndroidManifest.xml` 的 `<queries>`，让 Android 11 及以上系统可查询该包的启动入口。

主场景同时创建独立的 `MyMqtt` 单例，使用授权流程取得的设备编码发送微信小程序在线心跳。重复加载主场景会复用该单例。试用模式只加载组件，跳过 MQTT 连接。

## 使用规则

场景专用资源、UI 和业务对象随场景加载和销毁。仅让需要持续工作的服务跨场景保留。若由网络消息触发切换，由业务脚本在主线程判断目标场景和加载时机。

## 检查项

SceneName 非空、目标场景已加入 Build Settings、场景中没有重复的持久化网络对象、场景卸载后无旧回调继续执行。

## 测试

从授权场景进入目标场景，返回或重新加载时检查单例数量和网络线程是否关闭。

- 连续添加两个场景，核对显示顺序、勾选和删除对应的行。保存重开后检查 Build Settings 的首个启用场景仍为预期入口。
- 在 Android 播放器检查已安装时能否打开交互程序、返回后是否重复拉起，以及未安装时主场景能否继续运行。
