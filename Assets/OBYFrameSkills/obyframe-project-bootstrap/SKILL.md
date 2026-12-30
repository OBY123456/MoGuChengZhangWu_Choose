---
name: obyframe-project-bootstrap
description: 将 OBYFrame 导入目标工程，核对包冲突、场景、输入、平台设置与项目记录初始化。
---

# obyframe-project-bootstrap

> 工程内路径 `Assets/OBYFrameSkills/obyframe-project-bootstrap/SKILL.md` · [模块索引](../README.md)

## 导入职责

接手新工程时先读 [开工准备](../START_HERE.md) 和 [经验库](../KNOWLEDGE.md)。检查工具、登录和依赖，再进入以下导入验证。开工文档及经验库配置随框架保留，不加入首次导入清空名单。

`Assets/Editor/OBYFrameProjectBootstrap.cs` 负责应用项目默认值、初始化构建场景、清理模板资源和检查依赖冲突。在已有工程中导入前，先核对包清单、项目设置和可能同名的模板资源。是否备份由开发者决定。菜单 `OBYFrame/Apply Project Defaults` 会重新执行适配逻辑。

## 首次导入前补齐依赖

资产包不会安装 UPM 依赖。如果首次编译提示 Newtonsoft.Json、Audio 或 Unity Web Request 类型缺失，导入脚本也可能无法初始化。关闭目标工程，在 PowerShell 中运行源工程的 `Tools/Prepare-OBYFrameImport.ps1` 或分发包附带的同名脚本。

```powershell
.\Prepare-OBYFrameImport.ps1 -ProjectPath 'D:\UnityProjects\MyProject'
```

脚本只向清单补充尚未声明的依赖，并把原清单备份到 `OBYFrameImportBackup`。已有版本、注册表和锁文件保持原样，由 Unity 重新解析依赖。也可以传 `-BackupDirectory` 指定备份目录。打开工程并等待包解析后再导入 `.unitypackage`。

## 项目记录

`Assets/Editor/OBYFrameProjectRecords.cs` 独立管理 `Assets/OBYFrameSkills/CHANGELOG.md` 和 `Assets/OBYFrameSkills/PROJECT_STATUS.md`。只有这两份记录使用资源导入器的 `userData` 保存来源工程标识。新工程首次导入后得到两个空文件。更新包时保留导入前本工程的记录。工程标识由 Unity 的 `PlayerSettings.productGUID.ToString("N")` 提供。直接复制 ProjectSettings.asset 的 productGUID 文本会因序列化顺序不同而误判工程。迁移已有工程时先让导入器生成本地标识，再写入记录并重新导入验证内容。不要在 `ApplyAfterImport` 中无条件清空文件，该方法也会在脚本重载和手动应用默认设置时执行。

详见 [文档索引](../README.md) 和 [导入验证](../obyframe-testing/SKILL.md)。

## 项目默认设置

1. 通过 UPM 请求移除直接安装的 Unity Version Control 包，并让 UPM 管理锁文件及依赖重载。
2. 满足脚本的自动安装条件时，检查并补充 `com.unity.nuget.newtonsoft-json` 直接依赖。检查重复包和 GUID 冲突。
3. 清理 Unity 模板的 `TutorialInfo`、`Readme.asset`、`SampleScene` 和示例配置。
4. 本项目只在构建列表为空时补入授权、选择页。已有列表保持原样。检查首场景、授权目标、打包模板和实际构建列表是否一致。新建工程时重新核对业务入口与场景清单。
   首次初始化时，如果编辑器只打开了空的 Untitled 或干净的 SampleScene，自动打开授权场景。已有场景、未保存改动和多场景编辑状态会保留。
5. 按名称检查 `Touch` 层，缺失时尝试使用空闲槽位。在编辑器提供对应属性时关闭 D3D11 flip model swapchain。
6. 满足自动安装条件且清单缺少 `com.unity.pipeline` 时，尝试通过 Package Manager 添加该包。
7. 应用播放器默认值。无论导入时使用哪个平台，都通过 PlayerSettings 分别为 Standalone 和 Android 设置 IL2CPP。Windows 使用与其他桌面平台共享的 Standalone 设置。`ApplyAndroidDefaults` 设置最低 API 24、目标 API 29 和默认方向 `Landscape Left`。默认方向使用 Unity 的共享移动端设置。当前目标为 Android 时再设置 External 写权限。
8. PC、Android 等目标统一使用 Input Manager (Old)。授权场景和主场景均使用 Standalone Input Module。仅用旧输入的工程无需安装 com.unity.inputsystem。目标模板已安装该包时，先核对脚本、场景、插件和其他包的依赖，再决定是否移除。切换输入模式后，等编辑器重新加载配置再打包。
9. 检查自检输出的 `AndroidMinAPI=24`、`AndroidTargetAPI=29` 和 `Orientation=LandscapeLeft`。API 29 用于现有侧载设备的传统存储兼容。切换到更高目标 API 前复测公共目录访问。

## 依赖和兼容性

- 自动添加 Newtonsoft Json 和 Pipeline 的条件见 `SupportsUnityPipeline()`，默认请求版本见 `NewtonsoftVersion` 和 `PipelineVersion`。实际结果以目标工程的包清单、锁文件和 Package Manager 为准。
- 未触发自动安装时，核对授权和网络代码需要的 Newtonsoft.Json 是否可用。Pipeline 用于编辑器自动化，框架运行时不依赖它。不可用时按 [测试与校验](../obyframe-testing/SKILL.md) 使用编辑器验证。
- 冲突检查只对符合条件的内置包尝试自动归档。查看 Console 中的归档路径和剩余冲突，单独复制的 DLL 需要另行核查。不要手动修改包缓存。
- 自检日志反映框架默认配置。若项目自定义了构建场景或未启用可选工具，结合实际需求判断各项结果。
- 导入后检查 `StandaloneIL2CPP=True` 和 `AndroidIL2CPP=True`。Windows 打包还需要对应版本的 Windows Build Support (IL2CPP)、MSVC x64/x86 编译工具和兼容的 Windows SDK。源工程的 `.vsconfig` 可供 Visual Studio Installer 参考，导出 Assets 时需另行说明这些依赖。
- Unity 报插件导入器版本过低时，在源工程用支持的编辑器重新序列化插件元数据，并核对 GUID 及支持的平台和架构。
- 框架的 Android 清单声明 `UnityPlayerActivity` 时，Unity 6 的 Application Entry Point 使用 `Activity`。APK 安装后若没有桌面入口，先核对最终清单中的 MAIN/LAUNCHER 活动是否启用，并在设备上解析该入口。
