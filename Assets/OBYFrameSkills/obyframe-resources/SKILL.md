---
name: obyframe-resources
description: 管理 OBYFrame 场景资源、共享配置和对象池，排查跨场景资源生命周期。
---

# obyframe-resources

> 工程内路径 `Assets/OBYFrameSkills/obyframe-resources/SKILL.md` · [模块索引](../README.md)

## 用途

区分场景引用、共享配置和频繁创建的临时对象。

## 资源归属

- 新游戏使用 `Assets/Game/<游戏场景名称>` 作为资源根目录。每个游戏一个文件夹，游戏专用资源按类型分别放入子文件夹，场景文件直接放在该游戏文件夹最外层。
- 资源类型目录按实际需要创建，常见目录包括 `Audio`、`Materials`、`Models`、`Prefabs`、`Scripts`、`Textures`、`UI` 和 `VFX`。不要把不同游戏的专用资源混放在同一目录。
- 场景专用的 UI、模型和特效优先由场景引用，随场景管理生命周期。
- 跨场景配置按资源名加载，例如 `Assets/Resources/OBYFrameRuntimeSettings.asset`。导入后检查资源路径及同名冲突。
- `ClickManager` 使用 `LeanPool.Spawn` 创建点击特效。配置正的存活时间时会通过 `LeanPool.Despawn` 延迟归还。

## 使用规则

对高频、短生命周期对象优先评估对象池。若接入项目另有加载系统，明确由谁持有引用、在何时释放以及归还对象前需要重置哪些状态。

## 常见错误

把场景资源挂到 DontDestroyOnLoad 对象、跨场景缓存失效对象、对象池对象没有归还。

场景放进单独的 `Scenes` 子文件夹、不同游戏共用一个资源类型目录、或将框架公共资源移动到游戏目录，都会破坏资源归属和后续迁移。新增资源前先确认它属于哪个游戏以及对应的资源类型。

## 测试

加载和卸载目标场景多次，确认无重复对象、无未释放纹理和无池对象泄漏。
