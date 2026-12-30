---
name: obyframe-testing
description: 按目标 Unity 工程的环境验证编译、导入、更新、授权与场景行为。
---

# obyframe-testing

> 工程内路径 `Assets/OBYFrameSkills/obyframe-testing/SKILL.md` · [模块索引](../README.md)

## 选择验证环境

从目标工程的 `ProjectSettings/ProjectVersion.txt` 读取 `m_EditorVersion`，用匹配的编辑器打开工程。核对构建目标、已安装的构建模块和包依赖。验证结果和未覆盖范围写入 [项目进度](../PROJECT_STATUS.md)。

## 编译和导入验收

1. 等待包解析、资源导入和脚本编译结束，检查 Console 的错误和新增警告。无法打开工程时记录具体原因，避免用上次成功编译的程序集代替本次验证。
2. 查看 [导入适配](../obyframe-project-bootstrap/SKILL.md) 的自检输出。核对 `Packages/manifest.json` 和可用的锁文件，检查缺失依赖、重复程序集和 GUID 冲突。只在适用时验证 Pipeline。
3. 核对 `ProjectSettings/TagManager.asset` 的 Touch 层、实际使用的输入模块和 `ProjectSettings/ProjectSettings.asset`。涉及 Android 时，检查有效的 IL2CPP 后端、目标架构和写入权限。
4. 对照 `ProjectSettings/EditorBuildSettings.asset` 和实际构建列表，确认入口与目标场景已启用。自定义场景列表需按项目预期核对。
5. 授权界面改动用从未授权的身份分别验证中英文按钮、点击和场景切换。确认查询中不会闪现按钮，授权后立即隐藏且旧点击无效，过期、断网、切换模式或重启后仍隐藏。平台服务要在对应目标平台复查，不能仅凭编辑器运行结果判定设备端通过。
6. 打包授权设置改动后，核对场景组件没有旧字段，模板复制、重开和应用后仍保留编号前导零，当前语言编号为空时拦截打包。检查运行时资产，并在隔离场景验证中英文各自选择的编号和三种二维码模式。恢复测试配置，不向真实后台发送测试订单。
7. 跨版本打包验收从源工程导出完整包，在独立的目标版本工程导入。Android 核对单一输入后端、场景输入模块、APK 构建结果及实际双架构文件。Windows 按下节验证。记录实机覆盖范围。
8. 补装 Android SDK 平台后，核对报错窗口识别的平台列表。处理旧缓存后从原工程的 Build 入口打包，按时间核对本次 BuildReport 和新增错误，检查 APK 的目标及编译 API。独立进程的构建记录与原窗口分开记录。

## Android 默认值、设备码与付款码

1. 在隔离工程先设置不同的 API 和竖屏。导入后检查最低 API 24、目标 API 29、Landscape Left，核对保存的项目设置和实际构建列表。
2. 使用测试产品，确认应用专属目录和指定公共目录的 `DeviceId.txt` 内容一致。分别移走其中一份后冷启动，检查自动恢复及零次取号。模拟损坏、两份冲突、拒绝读取权限和仅一处可写，再检查授权记录只在应用专属目录。
3. 在隔离场景模拟图片延迟、HTTP 错误、无内容、无法解码及超时。等待时无白底和金额，重试复用订单，成功后图片和金额同时出现。检查轮询断网、订单过期、旧回调晚到和场景退出。设备上另验显示、扫码和目录权限。

## Windows IL2CPP 验收

1. 在测试工程将 Standalone 设为 Mono，执行 `OBYFrame/Apply Project Defaults`，确认有效后端恢复为 IL2CPP。再次应用后检查后端、Android 架构和场景列表保持稳定。使用自定义 Build Profile 时核对其覆盖设置。
2. 用匹配的 Unity 编辑器向新目录构建 Windows x64 播放器。核对 BuildReport 的目标、结果和错误数。出现 `ToolchainNotFoundException` 时按 [开发经验](../EXPERIENCE.md) 排查本机工具链。
3. 核对 EXE 和 `GameAssembly.dll` 均为 x64，且 `<产品名>_Data/il2cpp_data/Metadata/global-metadata.dat` 非空。避免与历史 Mono 产物混放。另行记录启动、业务流程及热更新的实测范围。

## 文档预览测试

在 Windows 版 Unity 6.0 中选择框架目录下的 `KNOWLEDGE.md`、`PROJECT_STATUS.md` 和不同模块的 `SKILL.md`。确认 Inspector 实际重绘，中文可见，跨多页图集时没有新增 `kDontSaveInEditor` 断言。核对目录外文本仍为原生预览。脚本重载后复测。

## 项目记录导入测试

1. 在有历史记录的源工程中导出整个 `Assets`，确认源工程的更新记录和交接信息仍在。
2. 将包导入独立的新工程，等 Unity 完成编译。在 `Assets/OBYFrameSkills` 核对 `CHANGELOG.md` 和 `PROJECT_STATUS.md` 存在且均为 0 字节。核对开发规范、架构、经验、索引和各模块 Skill 与导出内容一致。
3. 在两个空文件中分别写入不同内容。重新打开工程、重新编译、导入同一框架包、再导入含编辑器脚本改动的更新包。每一步都核对两份记录和其他目录的同名文件是否保持原样。

## 可选的命令行验证

Unity CLI 和 Pipeline 可用时，在目标工程根目录使用支持的命令。重编译后等待状态为完成或无需更新，确认 `compilationFailed=false` 和 `consoleErrors=0`。

- `unity status --until-ready`
- `unity command editor status`
- `unity command script recompile`
- `unity command script recompile_status`
- `unity command console status`
- `unity command console get --level error`
- `unity command test list --mode editor`
- `unity projects verify .`

工具不可用时，直接在编辑器刷新资源，等待编译完成后检查 Console，并用项目已有的测试工具或手动操作完成相同的验收。仅列出测试名称不能代替运行测试。
