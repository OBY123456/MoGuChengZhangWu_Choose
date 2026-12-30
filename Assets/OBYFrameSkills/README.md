# OBYFrame Skill 模块索引

**新项目从这里开始**　打开 [新项目开工](START_HERE.md)，复制第一段提示词给 Codex。经验仓库的地址、目录和读写流程见 [GitHub 经验库](KNOWLEDGE.md)。

## 工程内位置

在 Unity 的 Project 窗口打开 `Assets/OBYFrameSkills`。先从下表选择文档，再按任务查阅对应模块的 Skill。

| 文件 | 用途 | 完整框架首次导入新工程后 |
| --- | --- | --- |
| [START_HERE.md](START_HERE.md) | 开工提示词、选盘、工具安装、登录和验收 | 保留开工流程 |
| [KNOWLEDGE.md](KNOWLEDGE.md) | 独立经验仓库、检索、脱敏、提交及回读 | 保留经验库配置 |
| [AGENTS.md](AGENTS.md) | 开发标准和验证要求 | 保留框架规范 |
| [ARCHITECTURE.md](ARCHITECTURE.md) | 模块职责、依赖和启动流程 | 保留架构说明 |
| [EXPERIENCE.md](EXPERIENCE.md) | 可复用的经验、验收方法和经验库约定 | 保留通用经验 |
| [CHANGELOG.md](CHANGELOG.md) | 按日期记录本项目的功能更新和修复 | 文件保留，内容清空 |
| [PROJECT_STATUS.md](PROJECT_STATUS.md) | 记录本项目的进度、验证结果、待办和交接事项 | 文件保留，内容清空 |

## 导出和导入

选中整个 `Assets` 导出 `.unitypackage`。如果手动勾选资源，请同时包含 `Assets/OBYFrameSkills` 和 `Assets/Editor/OBYFrameProjectRecords.cs`。单独导出文档目录只会复制文档。

导入新的 Unity 6 工程前，关闭目标工程，使用与资产包一起提供的 `Prepare-OBYFrameImport.ps1`，传入 `-ProjectPath`。脚本备份清单并补齐缺少的依赖，不覆盖已选版本。完成后打开目标工程，再导入资产包。具体步骤见 [项目导入适配](obyframe-project-bootstrap/SKILL.md)。

新工程完成脚本编译和资源导入后，两份项目记录应为空。此后直接在这两个文件中记录新项目的情况。重新打开、重新编译和再次导入框架都会保留当前工程的记录。请保留随文档生成的 `.meta` 文件，它们标识记录所属的工程。

清空发生在接收工程中。原始包仍包含导出时的内容，对外分享前请检查项目记录中是否有不宜外发的信息。

## Skill 路径

| 模块 | Skill 文件路径 |
| --- | --- |
| [授权](obyframe-authorization/SKILL.md) | `Assets/OBYFrameSkills/obyframe-authorization/SKILL.md` |
| [核心](obyframe-core/SKILL.md) | `Assets/OBYFrameSkills/obyframe-core/SKILL.md` |
| [事件](obyframe-events/SKILL.md) | `Assets/OBYFrameSkills/obyframe-events/SKILL.md` |
| [输入与 TUIO](obyframe-input/SKILL.md) | `Assets/OBYFrameSkills/obyframe-input/SKILL.md` |
| [中英文框架](obyframe-localization/SKILL.md) | `Assets/OBYFrameSkills/obyframe-localization/SKILL.md` |
| [网络](obyframe-network/SKILL.md) | `Assets/OBYFrameSkills/obyframe-network/SKILL.md` |
| [项目导入适配](obyframe-project-bootstrap/SKILL.md) | `Assets/OBYFrameSkills/obyframe-project-bootstrap/SKILL.md` |
| [资源](obyframe-resources/SKILL.md) | `Assets/OBYFrameSkills/obyframe-resources/SKILL.md` |
| [场景](obyframe-scene/SKILL.md) | `Assets/OBYFrameSkills/obyframe-scene/SKILL.md` |
| [测试与校验](obyframe-testing/SKILL.md) | `Assets/OBYFrameSkills/obyframe-testing/SKILL.md` |
| [UI](obyframe-ui/SKILL.md) | `Assets/OBYFrameSkills/obyframe-ui/SKILL.md` |

## 接入新项目时检查什么

1. 从目标项目的 `ProjectSettings/ProjectVersion.txt` 读取编辑器版本，核对目标平台、编译环境、包清单及实际安装的依赖。
2. 按 [导入适配](obyframe-project-bootstrap/SKILL.md) 检查包冲突、场景顺序、输入模块、Touch 层和目标平台的播放器设置。导入脚本会应用框架默认值并清理部分模板资源，导入前核对可能被覆盖的内容。
3. 在 `OBYFrame/Build Settings` 设置框架语言、最高帧数、试用时长（分钟）、二维码显示模式和中英文产品编号。点击“保存模板并应用场景”或“开始打包”将配置写入 `Assets/Resources/OBYFrameRuntimeSettings.asset`。面板始终使用中文。
4. 按 [测试与校验](obyframe-testing/SKILL.md) 检查授权入口、主场景和平台服务。把实际验证环境和结果记入 [项目进度](PROJECT_STATUS.md)。

## 使用约定

通用文档描述框架行为、适用条件和验证方法。具体编辑器版本、依赖版本、机器路径及单个项目的进度只写入两份项目记录。框架模块发生变化时，更新对应的 `SKILL.md` 和验证步骤。

如开发工具从工程根目录读取指令，可在该工程的开发说明中引用 Assets/OBYFrameSkills/AGENTS.md。导入文档不会自动安装工具、登录 GitHub 或启动同步。
